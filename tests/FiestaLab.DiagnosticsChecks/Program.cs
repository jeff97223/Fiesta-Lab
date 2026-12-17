using System.Diagnostics;
using System.Text.Json;
using FiestaLab.Diagnostics;

int count=0;
void Check(bool ok,string name)
{
    if(!ok)throw new InvalidOperationException("FAIL: "+name);
    count++;Console.WriteLine("PASS: "+name);
}
var root=Directory.CreateTempSubdirectory("fiesta-diagnostics-checks-");
try
{
    static JsonElement[] Read(string dir)=>Directory.GetFiles(dir,"events_*.jsonl").Order(StringComparer.Ordinal)
        .SelectMany(File.ReadLines).Select(line=>{using var doc=JsonDocument.Parse(line);return doc.RootElement.Clone();}).ToArray();
    string concurrent=Path.Combine(root.FullName,"concurrent");
    var collector=DiagnosticCollector.Start(DiagnosticComponent.ServerHost,new(concurrent,Capacity:8192,RotationBytes:4096,StopTimeout:TimeSpan.FromSeconds(15)));
    Parallel.For(0,8,thread=>
    {
        for(int i=0;i<100;i++)
            if(!collector.Emit(DiagnosticSignal.Listening,DiagnosticComponent.ServerHost,
                new Dictionary<string,object?>{{"count",thread*100+i}}))throw new InvalidOperationException("Unexpected queue saturation");
    });
    collector.ReportLegacy("ZoneGameplay: event=PacketReceived; opcode=0x2441; length=10");
    collector.ReportLegacy("WorldEntry: phase=Admission; end=Rejected");
    await collector.DisposeAsync();
    var records=Read(collector.RunDirectory);
    Check(records.Length==805&&records.Select(r=>r.GetProperty("run_sequence").GetInt64()).SequenceEqual(Enumerable.Range(1,805).Select(x=>(long)x)),
        "concurrent producers preserve complete records and a strict single-writer run sequence");
    Check(records.Select(r=>r.GetProperty("event_id").GetGuid()).Distinct().Count()==records.Length&&
        records.All(r=>r.GetProperty("schema_version").GetInt32()==1&&r.GetProperty("run_id").GetGuid()==collector.RunId&&
            r.GetProperty("monotonic_elapsed_us").GetInt64()>=0&&r.GetProperty("timestamp_utc").GetString()!.EndsWith("Z",StringComparison.Ordinal)),
        "schema identity, timestamps and monotonic clock present");
    var eventFiles=Directory.GetFiles(collector.RunDirectory,"events_*.jsonl");
    Check(eventFiles.Length>1&&eventFiles.All(p=>new FileInfo(p).Length<=4096)&&
        Directory.GetFiles(collector.RunDirectory,"server_*.log").All(p=>new FileInfo(p).Length<=4096)&&
        Directory.GetFiles(collector.RunDirectory,"errors_*.log").All(p=>new FileInfo(p).Length<=4096),
        "rotation is measured in UTF-8 bytes and every JSON line parses");
    Check(File.Exists(Path.Combine(collector.RunDirectory,".completed"))&&records[^1].GetProperty("message").GetString()=="run.stopped"&&
        records[^1].GetProperty("data").GetProperty("written_events").GetInt64()==804&&collector.DroppedEventsCount==0,
        "graceful drain and final event count before run.stopped");
    string errorText=string.Concat(Directory.GetFiles(collector.RunDirectory,"errors_*.log").Select(File.ReadAllText));
    Check(errorText.Contains("outcome=Rejected",StringComparison.Ordinal)&&!errorText.Contains("PacketReceived",StringComparison.Ordinal),
        "errors stream only contains warning and error events");
    var packet=records.Single(r=>r.GetProperty("opcode").ValueKind==JsonValueKind.Number);
    Check(packet.GetProperty("opcode").GetInt32()==0x2441&&packet.GetProperty("payload_length").GetInt32()==10,
        "legacy protocol metadata captured without payload");

    string retention=Path.Combine(root.FullName,"retention");Directory.CreateDirectory(retention);
    string Finished(int days,int size,bool pinned=false,bool done=true)
    {
        var dir=Path.Combine(retention,RunRetention.RunName(DateTime.UtcNow.AddDays(-days),Guid.NewGuid()));
        Directory.CreateDirectory(dir);File.WriteAllBytes(Path.Combine(dir,"events_0001.jsonl"),new byte[size]);
        if(done){string marker=Path.Combine(dir,".completed");File.WriteAllText(marker,"");File.SetLastWriteTimeUtc(marker,DateTime.UtcNow.AddDays(-days));}
        if(pinned)File.WriteAllText(Path.Combine(dir,".pin"),"");
        return dir;
    }
    string aged=Finished(15,100),oldest=Finished(4,100),recent=Finished(1,100),pin=Finished(20,100,true),active=Finished(30,100,done:false);
    string unrelated=Path.Combine(retention,"unrelated");Directory.CreateDirectory(unrelated);
    var purge=RunRetention.Purge(retention,DateTime.UtcNow,200,TimeSpan.FromDays(14));
    Check(purge.Runs==2&&!Directory.Exists(aged)&&!Directory.Exists(oldest)&&Directory.Exists(recent)&&Directory.Exists(pin)&&
        Directory.Exists(active)&&Directory.Exists(unrelated),"age and cumulative size retention protects pinned, unfinished and unrelated directories");

    var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var saturated=new DiagnosticCollector(DiagnosticComponent.ServerHost,new(Path.Combine(root.FullName,"saturation"),Capacity:2,
        StopTimeout:TimeSpan.FromSeconds(5)),null,ct=>gate.Task.WaitAsync(ct),null);
    Check(saturated.Emit(DiagnosticSignal.Listening,DiagnosticComponent.Zone)&&saturated.Emit(DiagnosticSignal.Listening,DiagnosticComponent.Zone)&&
        !saturated.Emit(DiagnosticSignal.AutosaveFailed,DiagnosticComponent.Zone)&&
        saturated.DroppedEvents(DiagnosticCategory.Persistence)==1&&saturated.DroppedEventsCount==1,
        "bounded queue rejects immediately and records loss by category");
    gate.SetResult();await saturated.DisposeAsync();
    var stopped=Read(saturated.RunDirectory)[^1];
    Check(stopped.GetProperty("data").GetProperty("dropped_persistence").GetInt64()==1&&
        stopped.GetProperty("data").GetProperty("dropped_events").GetInt64()==1,"final summary includes lost category totals");

    int warnings=0;
    using var diskGate=new ManualResetEventSlim();
    var opening=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var fault=new DiagnosticCollector(DiagnosticComponent.LoginHost,new(Path.Combine(root.FullName,"fault"),Capacity:4),
        _=>{opening.TrySetResult();diskGate.Wait(TimeSpan.FromSeconds(5));throw new IOException("fake disk full");},
        null,_=>Interlocked.Increment(ref warnings));
    await opening.Task.WaitAsync(TimeSpan.FromSeconds(5));
    try
    {
        Check(await Task.Run(()=>fault.Emit(DiagnosticSignal.Listening,DiagnosticComponent.Login))
            .WaitAsync(TimeSpan.FromSeconds(2)),"a blocked disk open does not block the emitter");
    }
    finally{diskGate.Set();}
    await fault.DisposeAsync();
    Check(fault.IsDegraded&&warnings==1&&fault.DroppedEventsCount==1&&!File.Exists(Path.Combine(fault.RunDirectory,".completed")),
        "disk failure degrades once, counts the discarded queue and never marks failed run complete");
    var never=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var timed=new DiagnosticCollector(DiagnosticComponent.LoginHost,new(Path.Combine(root.FullName,"timeout"),StopTimeout:TimeSpan.FromMilliseconds(50)),
        null,ct=>never.Task.WaitAsync(ct),_=>{});
    var clock=Stopwatch.StartNew();await timed.DisposeAsync();
    Check(timed.IsDegraded&&clock.Elapsed<TimeSpan.FromSeconds(2)&&!File.Exists(Path.Combine(timed.RunDirectory,".completed")),
        "bounded shutdown returns on stalled consumer");
    never.TrySetResult(); // let its own worker dispose streams before cleanup
    await timed.Completion.WaitAsync(TimeSpan.FromSeconds(5));

    string secrets=Path.Combine(root.FullName,"privacy");
    var privacy=DiagnosticCollector.Start(DiagnosticComponent.LoginHost,new(secrets,StopTimeout:TimeSpan.FromSeconds(5)));
    const string password="password-FAKE-Secret-001",ticket="ticket-FAKE-Secret-002",key="key-FAKE-Secret-003";
    privacy.ReportLegacy("LoginSelection: phase=Authentication; end=AccountRejected; password="+password);
    privacy.ReportLegacy("PasswordField: "+password);
    privacy.ReportLegacy("ZoneEntry: phase=Provider; event=Waiting; ticket="+ticket);
    privacy.ReportLegacy("LoginSelection: phase=Authentication; end="+key);
    privacy.ReportLegacy("ZoneGameplay: event=PacketReceived; opcode=0x2441; length=10\r\n"+ticket);
    var mutable=new Dictionary<string,object?>{{"password",password},{"ticket",ticket},{"count",7},{"accepted",true},
        {"local_port",key},{"payload",new byte[]{1,2,3}},{"map_count",new Dictionary<string,object?>{{"secret",key}}}};
    privacy.Emit(DiagnosticSignal.Listening,DiagnosticComponent.Login,mutable,outcome:key);mutable["count"]=999;
    privacy.ReportLegacy("LoginSelection: phase=Authentication; end=AccountRejected");
    privacy.ReportLegacy("ZoneGameplay: event=Chat; disposition=LaboratoryCommandRejected; reason=ItemNotFound");
    privacy.ReportLegacy("ZoneInitialLoad: phase=FinalWrite; end=Completed");
    privacy.ReportLegacy("ZoneGameplay: event=Chat; disposition=LaboratoryItemGranted");
    privacy.ReportLegacy("ZoneGameplay: event=Chat; disposition=LaboratoryLinkStarted");
    privacy.ReportLegacy("ZoneGameplay: event=KnownGameplayRequestDeferred; opcode=0x304A; length=0");
    privacy.ReportLegacy("ZoneSight: event=Initial; map="+key+"; x=-5; y=24; radius=10000; mobsProjected=1; npcsProjected=2; npcsWithinRadius=2; npcsCatalog=3");
    privacy.ReportLegacy("ZoneSight: event=Gate; map=RouN; argument="+ticket);
    privacy.ReportLegacy("ZoneInitialLoad: event=MapChanged; map_id=149");
    privacy.ReportLegacy("ZoneInitialLoad: event=MapChanged; map_id=149; raw="+key);
    privacy.ReportLegacy("ZoneGameplay: event=Chat; disposition=LaboratoryItemGranted; command="+password);
    privacy.RecordPreparationIssue(PreparationStage.PortalRuntime,new InvalidDataException("C:\\private\\Shine: "+ticket),
        fatal:false,mapId:149,targetMapId:150,linkId:12);
    privacy.RecordPreparationIssue(PreparationStage.MapRuntime,new InvalidOperationException("wrapper",
        new FileNotFoundException("File not found "+password)),fatal:true,mapId:149);
    await privacy.DisposeAsync();
    var all=string.Join("\n",Directory.GetFiles(privacy.RunDirectory).Select(File.ReadAllText));
    Check(!all.Contains(password,StringComparison.Ordinal)&&!all.Contains(ticket,StringComparison.Ordinal)&&!all.Contains(key,StringComparison.Ordinal)&&
        !all.Contains("PasswordField",StringComparison.Ordinal),
        "strict allowlist drops secrets, unknown messages, raw data and later dictionary mutations");
    var safeRecords=Read(privacy.RunDirectory);
    Check(safeRecords.Count(r=>r.GetProperty("message").GetString()=="legacy.redacted")==8&&
        safeRecords.Single(r=>r.GetProperty("message").GetString()=="Listening").GetProperty("data").GetProperty("count").GetInt64()==7&&
        safeRecords.Any(r=>r.GetProperty("outcome").ValueKind==JsonValueKind.String&&r.GetProperty("outcome").GetString()=="AccountRejected"),
        "redacted events remain countable and safe admission outcomes survive");
    Check(safeRecords.Any(r=>r.GetProperty("outcome").ValueKind==JsonValueKind.String&&
        r.GetProperty("outcome").GetString()=="LaboratoryCommandRejected"&&
        r.GetProperty("reason_code").GetString()=="ItemNotFound"),
        "known laboratory chat decision survives without the chat or command argument");
    Check(safeRecords.Any(r=>r.GetProperty("message").GetString()=="zone.initial_load_completed")&&
        safeRecords.Any(r=>r.GetProperty("outcome").GetString()=="LaboratoryItemGranted")&&
        safeRecords.Any(r=>r.GetProperty("outcome").GetString()=="LaboratoryLinkStarted")&&
        safeRecords.Any(r=>r.GetProperty("message").GetString()=="ZoneGameplay.KnownGameplayRequestDeferred"),
        "Zone load, structured laboratory confirmations and nonfatal gameplay gap retain only allowlisted metadata");
    var sight=safeRecords.Single(r=>r.GetProperty("message").GetString()=="zone.initial_sight");
    var change=safeRecords.Single(r=>r.GetProperty("message").GetString()=="zone.map_changed");
    Check(sight.GetProperty("data").GetProperty("npcs_catalog").GetInt64()==3&&
        change.GetProperty("map_id").GetInt32()==149&&
        safeRecords.Any(r=>r.GetProperty("message").GetString()=="laboratory.item_granted")&&
        safeRecords.Any(r=>r.GetProperty("message").GetString()=="laboratory.link_started")&&
        !all.Contains("x=-5",StringComparison.Ordinal)&&!all.Contains("private",StringComparison.Ordinal),
        "initial sight and map change retain bounded counts or ID, never raw target, chat or player coordinates");
    var skipped=safeRecords.Single(r=>r.GetProperty("message").GetString()=="protocol.gap");
    var failed=safeRecords.Single(r=>r.GetProperty("message").GetString()=="PreparationFailed");
    string errors=string.Join("\n",Directory.GetFiles(privacy.RunDirectory,"errors_*.log").Select(File.ReadAllText));
    Check(skipped.GetProperty("gap_kind").GetString()=="MISSING_DATA"&&
        skipped.GetProperty("reason_code").GetString()=="PortalRuntime"&&skipped.GetProperty("map_id").GetInt32()==149&&
        skipped.GetProperty("data").GetProperty("target_map_id").GetInt64()==150&&
        skipped.GetProperty("data").GetProperty("link_id").GetInt64()==12&&
        failed.GetProperty("exception_type").GetString()=="FileNotFoundException"&&
        failed.GetProperty("exception_message").GetString()=="A required data file was not found."&&
        errors.Contains("link_id=12",StringComparison.Ordinal)&&errors.Contains("exception_type=FileNotFoundException",StringComparison.Ordinal),
        "secondary and fatal preparation errors reach JSONL and error logs with context and sanitized causes");
    Check(NativeOpcodeNames.Count==2814&&NativeOpcodeNames.Find(0x7004)=="NC_CHAR_OPTION_GET_SHORTCUTSIZE_REQ"&&
        NativeOpcodeNames.Find(0x7C06)=="NC_PRISON_GET_REQ"&&NativeOpcodeNames.Find(0xFFFF) is null,
        "native opcode index contains 2814 exact client enum values");
    var observe=DiagnosticCollector.Start(DiagnosticComponent.ServerHost,new(Path.Combine(root.FullName,"obs2"),StopTimeout:TimeSpan.FromSeconds(5)));
    var connectionId=Guid.NewGuid();var sessionId=Guid.NewGuid();var traceId=Guid.NewGuid();
    observe.RecordSessionBinding(DiagnosticComponent.Zone,connectionId,sessionId,9011);
    var parent=observe.RecordPacket(DiagnosticComponent.Zone,connectionId,sessionId,9011,1,true,0x2441,10,traceId);
    var context=new DiagnosticContext(connectionId,sessionId,9011,traceId,parent,149,1,7);
    observe.RecordDecision(DiagnosticDecision.SkillRejected,DiagnosticComponent.Zone,context,DiagnosticGap.RULE_REJECTED,
        DiagnosticReason.CastRefused,0x2441,new Dictionary<string,object?>{{"map_tick",7},{"caster_handle",8000}});
    observe.RecordDecision(DiagnosticDecision.ProtocolGap,DiagnosticComponent.Zone,context,DiagnosticGap.UNKNOWN_OPCODE,
        DiagnosticReason.NoHandler,0xFFFF);
    observe.RecordDecision(DiagnosticDecision.ProtocolGap,DiagnosticComponent.Zone,context,DiagnosticGap.UNKNOWN_OPCODE,
        DiagnosticReason.NoHandler,0xFFFF);
    observe.RecordPacket(DiagnosticComponent.Zone,connectionId,sessionId,9011,2,false,0x2018,22,mobMotion:true);
    observe.RecordPacket(DiagnosticComponent.Zone,connectionId,sessionId,9011,3,false,0x2018,22);
    observe.ReportLegacy("ZoneInitialLoad: phase=Read; event=PacketReceived; opcode=0x2026; length=0");
    observe.ReportLegacy("ZoneInitialLoad: phase=Read; end=DeadlineExpired");
    observe.ReportLegacy("ZoneInitialLoad: phase=Read; event=Waiting; count=34");
    observe.TryMarkConsole("&mark lag combat "+password+"\r\n"+ticket);
    await observe.DisposeAsync();
    var obs=Read(observe.RunDirectory);
    Check(obs.Single(r=>r.GetProperty("message").GetString()=="packet.received").GetProperty("opcode_name").GetString()=="NC_BAT_SKILLBASH_FLD_CAST_REQ"&&
        obs.Single(r=>r.GetProperty("message").GetString()=="skill.rejected").GetProperty("parent_event_id").GetGuid()==parent,
        "canonical packet has native name and decision parent");
    string summary=File.ReadAllText(Path.Combine(observe.RunDirectory,"run-summary.md"));
    string csv=File.ReadAllText(Path.Combine(observe.RunDirectory,"unsupported.csv"));
    Check(summary.Contains("RULE_REJECTED",StringComparison.Ordinal)&&summary.Contains("UNKNOWN_OPCODE",StringComparison.Ordinal)&&
        summary.Contains("lag combat",StringComparison.Ordinal)&&csv.Contains("UNKNOWN_OPCODE",StringComparison.Ordinal)&&
        csv.Split('\n').Count(l=>l.Contains("UNKNOWN_OPCODE",StringComparison.Ordinal))==1&&
        !csv.Contains("RULE_REJECTED",StringComparison.Ordinal)&&!summary.Contains(password,StringComparison.Ordinal)&&
        !summary.Contains(ticket,StringComparison.Ordinal),"summaries distinguish rule refusals and aggregate gaps; marker note is filtered");
    Check(obs.Single(r=>r.GetProperty("message").GetString()=="incident.marker").GetProperty("level").GetString()=="Warning"&&
        File.ReadAllText(Path.Combine(observe.RunDirectory,"errors_0001.log")).Contains("incident.marker",StringComparison.Ordinal),
        "incident marker is a warning in the error view");
    string humanLog=File.ReadAllText(Path.Combine(observe.RunDirectory,"server_0001.log"));
    Check(obs.Count(r=>r.GetProperty("message").GetString()=="packet.write_completed")==2&&
        humanLog.Split('\n').Count(l=>l.Contains("opcode=0x2018",StringComparison.Ordinal))==1&&
        humanLog.Contains("packet_index=3",StringComparison.Ordinal),
        "mob motion write stays structured but unclassified player write stays in the server log");
    Check(obs.Any(r=>r.GetProperty("message").GetString()=="ZoneInitialLoad.PacketReceived"&&r.GetProperty("opcode").GetInt32()==0x2026)&&
        obs.Any(r=>r.GetProperty("message").GetString()=="ZoneInitialLoad.ended"&&r.GetProperty("outcome").GetString()=="DeadlineExpired")&&
        obs.Count(r=>r.GetProperty("message").GetString()=="legacy.redacted")==1,
        "native initial load progress and failure stay visible; nonnative fields remain redacted");
    Console.WriteLine($"{count} OBS diagnostics checks passed");
}
finally {root.Delete(recursive:true);}
