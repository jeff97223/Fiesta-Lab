using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;

namespace FiestaLab.Diagnostics;

public sealed record DiagnosticOptions(string RootDirectory,int Capacity=8192,long RotationBytes=25L*1024*1024,
    long RetentionBytes=2L*1024*1024*1024,TimeSpan? RetentionAge=null,TimeSpan? StopTimeout=null,
    bool EchoLegacy=false)
{
    public static DiagnosticOptions FromEnvironment()=>new(
        Environment.GetEnvironmentVariable("FIESTALAB_LOG_DIR") is {Length:>0} directory?directory:
            Path.Combine(AppContext.BaseDirectory,"Logs"),
        EchoLegacy:Environment.GetEnvironmentVariable("FIESTALAB_LOGIN_DIAGNOSTICS")=="1");
}

public sealed class DiagnosticCollector:IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions=new()
    {
        PropertyNamingPolicy=JsonNamingPolicy.SnakeCaseLower,
        Converters={new JsonStringEnumConverter<DiagnosticLevel>()}
    };
    private readonly DiagnosticOptions options;
    private readonly DiagnosticComponent host;
    private readonly Channel<DiagnosticEvent> queue;
    private readonly CancellationTokenSource abort=new();
    private readonly Task worker;
    private readonly Func<string,Stream> open;
    private readonly Func<CancellationToken,Task>? beforeConsume;
    private readonly Action<string> emergency;
    private readonly long start=Stopwatch.GetTimestamp();
    private readonly long[] dropped=new long[Enum.GetValues<DiagnosticCategory>().Length];
    private long written,sequence;
    private int stopping,degraded,activeEnqueues;
    internal Task Completion=>worker;
    public Guid RunId {get;}=Guid.NewGuid();
    public string RunDirectory {get;}
    public long WrittenEventsCount=>Interlocked.Read(ref written);
    public long DroppedEventsCount
    {
        get {long total=0;for(int i=0;i<dropped.Length;i++)total+=Interlocked.Read(ref dropped[i]);return total;}
    }
    public long DroppedEvents(DiagnosticCategory category)=>Enum.IsDefined(category)?Interlocked.Read(ref dropped[(int)category]):0;
    public bool IsDegraded=>Volatile.Read(ref degraded)!=0;

    public static DiagnosticCollector Start(DiagnosticComponent host,DiagnosticOptions? options=null)=>
        new(host,options??DiagnosticOptions.FromEnvironment(),null,null,null);

    internal DiagnosticCollector(DiagnosticComponent host,DiagnosticOptions options,Func<string,Stream>? open,
        Func<CancellationToken,Task>? beforeConsume,Action<string>? emergency)
    {
        if(!Enum.IsDefined(host)||options.Capacity<=0||options.RotationBytes<=0||options.RetentionBytes<0||
            options.RetentionAge is {} age&&age<TimeSpan.Zero||options.StopTimeout is {} timeout&&timeout<=TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(options));
        this.options=options;this.host=host;this.beforeConsume=beforeConsume;
        this.open=open??(path=>new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read,
            64*1024,FileOptions.Asynchronous|FileOptions.SequentialScan));
        this.emergency=emergency??Console.Error.WriteLine;
        // Path resolution and all I/O belong to startup/worker, not emitters.
        RunDirectory=Path.Combine(options.RootDirectory,RunRetention.RunName(DateTime.UtcNow,RunId));
        queue=Channel.CreateBounded<DiagnosticEvent>(new BoundedChannelOptions(options.Capacity)
        {SingleReader=true,SingleWriter=false,FullMode=BoundedChannelFullMode.Wait,AllowSynchronousContinuations=false});
        worker=Task.Run(ConsumeAsync);
    }

    // Only a fixed vocabulary and scalar allowlist cross this public boundary.
    // No API accepts arbitrary event strings or raw protocol bytes.
    public bool Emit(DiagnosticSignal signal,DiagnosticComponent component,
        IReadOnlyDictionary<string,object?>? data=null,long? characterRef=null,int? mapId=null,ushort? opcode=null,string? outcome=null)
    {
        if(!Enum.IsDefined(signal)||!Enum.IsDefined(component))return false;
        var category=signal switch
        {
            DiagnosticSignal.AdmissionUnavailable or DiagnosticSignal.LoginSelectionEnded or DiagnosticSignal.LoginSessionCancelled=>DiagnosticCategory.Admission,
            DiagnosticSignal.AutosaveFailed=>DiagnosticCategory.Persistence,
            DiagnosticSignal.GameplayEnded=>DiagnosticCategory.Gameplay,
            DiagnosticSignal.NetworkFailed or DiagnosticSignal.SessionFailed=>DiagnosticCategory.Transport,
            DiagnosticSignal.MapPrepared=>DiagnosticCategory.Lifecycle,
            _=>DiagnosticCategory.Lifecycle
        };
        var level=signal switch
        {
            DiagnosticSignal.ProtocolRefused or DiagnosticSignal.PreparationFailed or DiagnosticSignal.ConfigurationRefused or
                DiagnosticSignal.AutosaveFailed or DiagnosticSignal.SessionFailed or DiagnosticSignal.NetworkFailed=>DiagnosticLevel.Error,
            DiagnosticSignal.AdmissionUnavailable=>DiagnosticLevel.Warning,_=>DiagnosticLevel.Info
        };
        return Enqueue(Create(level,category,component,"Host",signal.ToString(),opcode:opcode,
            outcome:LegacyDiagnostic.SafeOutcome(outcome),characterRef:characterRef,mapId:mapId,data:DiagnosticPrivacy.Filter(data)),category);
    }

    public void ReportLegacy(string message)
    {
        var safe=LegacyDiagnostic.Parse(message,host);
        _=Enqueue(Create(safe.Level,safe.Category,safe.Component,safe.Phase,safe.Message,
            opcode:safe.Opcode,length:safe.Length,outcome:safe.Outcome,reason:safe.Reason,data:safe.Data),safe.Category);
    }

    // Metadata-only boundary: no packet body, account name or ticket argument.
    public Guid? RecordPacket(DiagnosticComponent component,Guid connectionId,Guid? sessionId,
        int localPort,long packetIndex,bool received,ushort opcode,int payloadLength,Guid? traceId=null,Guid? parentEventId=null,
        int? mapId=null,long? mapEpoch=null,IReadOnlyDictionary<string,object?>? data=null)
    {
        if(component is not (DiagnosticComponent.Login or DiagnosticComponent.WorldManager or DiagnosticComponent.Zone)||
            localPort is <1 or >65535||packetIndex<=0||payloadLength is <0 or >65533)return null;
        var item=Create(DiagnosticLevel.Diagnostic,DiagnosticCategory.Transport,component,"Framing",
            received?"packet.received":"packet.write_completed",opcode:opcode,length:payloadLength,mapId:mapId,
            data:DiagnosticPrivacy.Filter(data)) with {ConnectionId=connectionId,SessionId=sessionId,LocalPort=localPort,
                PacketIndex=packetIndex,TraceId=traceId,ParentEventId=parentEventId};
        return Enqueue(item,DiagnosticCategory.Transport)?item.EventId:null;
    }

    public void RecordSessionBinding(DiagnosticComponent component,Guid connectionId,Guid sessionId,int localPort)
    {
        if(component is not (DiagnosticComponent.Login or DiagnosticComponent.WorldManager or DiagnosticComponent.Zone))return;
        _=Enqueue(Create(DiagnosticLevel.Info,DiagnosticCategory.Transport,component,"Admission","connection.session_bound")
            with {ConnectionId=connectionId,SessionId=sessionId,LocalPort=localPort},DiagnosticCategory.Transport);
    }

    private DiagnosticEvent Create(DiagnosticLevel level,DiagnosticCategory category,DiagnosticComponent component,
        string phase,string message,ushort? opcode=null,int? length=null,string? outcome=null,string? reason=null,
        long? characterRef=null,int? mapId=null,IReadOnlyDictionary<string,object?>? data=null)=>
        new(1,RunId,Environment.ProcessId,Guid.NewGuid(),0,
            DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'",CultureInfo.InvariantCulture),
            Stopwatch.GetElapsedTime(start).Ticks/10,level,category.ToString(),component.ToString(),phase,
            null,null,characterRef,mapId,null,opcode,null,length,outcome,reason,null,message,data);

    private bool Enqueue(DiagnosticEvent item,DiagnosticCategory category)
    {
        if(Volatile.Read(ref stopping)!=0)return false;
        Interlocked.Increment(ref activeEnqueues);
        try
        {
            if(Volatile.Read(ref stopping)!=0)return false;
            if(queue.Writer.TryWrite(item))return true;
            Interlocked.Increment(ref dropped[(int)category]);return false;
        }
        finally{Interlocked.Decrement(ref activeEnqueues);}
    }

    private void CountLost(DiagnosticEvent item)
    {
        if(Enum.TryParse<DiagnosticCategory>(item.Category,out var category))
            Interlocked.Increment(ref dropped[(int)category]);
    }

    private void Degrade()
    {
        if(Interlocked.Exchange(ref degraded,1)!=0)return;
        try{emergency("FiestaLab.Diagnostics: journalisation degradee; evenements possiblement perdus.");}
        catch(Exception e) when(e is not OutOfMemoryException){}
    }

    private async Task ConsumeAsync()
    {
        var ct=abort.Token;
        DiagnosticEvent? inFlight=null;
        try
        {
            Directory.CreateDirectory(options.RootDirectory);
            var purge=RunRetention.Purge(options.RootDirectory,DateTime.UtcNow,options.RetentionBytes,
                options.RetentionAge??TimeSpan.FromDays(14));
            Directory.CreateDirectory(RunDirectory);
            await using(var events=new RotatingLog(RunDirectory,"events","jsonl",options.RotationBytes,open))
            await using(var server=new RotatingLog(RunDirectory,"server","log",options.RotationBytes,open))
            await using(var errors=new RotatingLog(RunDirectory,"errors","log",options.RotationBytes,open))
            {
                events.EnsureOpen();server.EnsureOpen();errors.EnsureOpen();
                async ValueTask Write(DiagnosticEvent e)
                {
                    inFlight=e;
                    e=e with {RunSequence=++sequence};
                    await events.WriteLineAsync(JsonSerializer.Serialize(e,JsonOptions),ct);
                    string context=e.ConnectionId?.ToString("N")??"-";
                    string session=e.SessionId?.ToString("N")??"-";
                    string line=$"[{e.TimestampUtc}] [{e.Level}] [{e.Component}] [{context}/{session}] {e.Message}";
                    if(e.Phase!="Unspecified")line+=" phase="+e.Phase;
                    if(e.LocalPort is int port)line+=" local_port="+port.ToString(CultureInfo.InvariantCulture);
                    if(e.PacketIndex is long index)line+=" packet_index="+index.ToString(CultureInfo.InvariantCulture);
                    if(e.TraceId is Guid trace)line+=" trace_id="+trace.ToString("N");
                    if(e.Opcode is ushort op)line+=$" opcode=0x{op:X4}";
                    if(e.PayloadLength is int len)line+=" length="+len.ToString(CultureInfo.InvariantCulture);
                    if(e.Outcome is {} outcome)line+=" outcome="+outcome;
                    if(e.ReasonCode is {} reason)line+=" reason="+reason;
                    if(e.CharacterRef is long character)line+=" character_ref="+character.ToString(CultureInfo.InvariantCulture);
                    if(e.MapId is int map)line+=" map_id="+map.ToString(CultureInfo.InvariantCulture);
                    if(e.Data is {} data)line+=" "+string.Join(" ",data.Select(kv=>kv.Key+"="+Convert.ToString(kv.Value,CultureInfo.InvariantCulture)));
                    await server.WriteLineAsync(line,ct);
                    if(e.Level is DiagnosticLevel.Warning or DiagnosticLevel.Error)await errors.WriteLineAsync(line,ct);
                    Interlocked.Increment(ref written);inFlight=null;
                    // Legacy console echo is opt-in and happens here, never on a socket/actor.
                    if(e.Level==DiagnosticLevel.Error||
                        options.EchoLegacy&&e.Category!=DiagnosticCategory.Lifecycle.ToString())
                    {
                        try{Console.Error.WriteLine(line);}catch(Exception ex) when(ex is not OutOfMemoryException){}
                    }
                }
                async Task Flush()
                {
                    await events.FlushAsync(ct);await server.FlushAsync(ct);await errors.FlushAsync(ct);
                }
                await Write(Create(DiagnosticLevel.Info,DiagnosticCategory.Lifecycle,host,"Host","run.started"));
                await Write(Create(purge.Errors>0?DiagnosticLevel.Warning:DiagnosticLevel.Info,DiagnosticCategory.Diagnostics,
                    DiagnosticComponent.Diagnostics,"Retention","retention.purge",data:DiagnosticPrivacy.Filter(
                        new Dictionary<string,object?>{{"purged_runs",purge.Runs},{"purged_bytes",purge.Bytes},
                            {"purge_errors",purge.Errors},{"retained_bytes",purge.RetainedBytes}})));
                if(beforeConsume is not null)await beforeConsume(ct);
                await Flush();
                while(await queue.Reader.WaitToReadAsync(ct))
                {
                    int batch=0;
                    while(batch++<128&&queue.Reader.TryRead(out var item))await Write(item);
                    await Flush();
                }
                // An emitter already inside TryWrite when Complete won the race
                // must finish accounting before the final snapshot. New writes
                // after stopping are refused, not part of this run.
                while(Volatile.Read(ref activeEnqueues)!=0)await Task.Delay(1,ct);
                var totals=new Dictionary<string,object?>{{"written_events",WrittenEventsCount},{"dropped_events",DroppedEventsCount}};
                foreach(var category in Enum.GetValues<DiagnosticCategory>())
                    totals["dropped_"+category.ToString().ToLowerInvariant()]=DroppedEvents(category);
                await Write(Create(DroppedEventsCount>0?DiagnosticLevel.Warning:DiagnosticLevel.Info,
                    DiagnosticCategory.Lifecycle,host,"Host","run.stopped",data:DiagnosticPrivacy.Filter(totals)));
                await Flush();
            }
            ct.ThrowIfCancellationRequested();
            // The marker is written only after successful drain and disposal of all files.
            string pendingMarker=Path.Combine(RunDirectory,".completed.tmp");
            await File.WriteAllTextAsync(pendingMarker,"completed\n",ct);
            ct.ThrowIfCancellationRequested();
            File.Move(pendingMarker,Path.Combine(RunDirectory,".completed"));
        }
        catch(Exception e) when(e is not OutOfMemoryException)
        {
            Degrade();queue.Writer.TryComplete();
            if(inFlight is not null)CountLost(inFlight);
            while(queue.Reader.TryRead(out var item))CountLost(item);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if(Interlocked.Exchange(ref stopping,1)==0)queue.Writer.TryComplete();
        if(await Task.WhenAny(worker,Task.Delay(options.StopTimeout??TimeSpan.FromSeconds(2)))==worker)
            await worker;
        else
        {
            // Do not wait on a stalled disk or blocked writer. No completed marker
            // in a failed/timed-out run, and the worker owns disposal of its streams.
            Degrade();_ = abort.CancelAsync();
        }
    }
}
