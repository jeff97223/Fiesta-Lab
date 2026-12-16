using FiestaLab.Core;
using FiestaLibReloaded.Networking;
using System.Diagnostics;
using System.Threading.Channels;
using FiestaLab.Content;

namespace FiestaLab.WorldManager;

/// <summary>One independent command consumer and metronome per prepared map.
/// The only shared timing input is a monotonic epoch; no global tick owner.
/// Network I/O is never part of a map command. Cross-map commits take ordered
/// map gates so the existing synchronous source/destination transaction is atomic.</summary>
public sealed class MapActorRuntime : IAsyncDisposable
{
    private sealed record Work(Action Execute,Action Cancel);
    private sealed record Subscriber(Action<int,MapCombatTick> Tick,Action<CombatRoute,IReadOnlyList<FiestaPacket>>? PeerCombat,
        Action<int,long>? Movement,Action<CombatRoute>? MovementChanged,Action<int>? MobMotionChanged);
    private static long nextDiagnosticEpoch;
    private sealed class Actor(int id)
    {
        public readonly long DiagnosticEpoch=Interlocked.Increment(ref nextDiagnosticEpoch);
        public readonly int Id=id;
        public readonly object Gate=new();
        public readonly Channel<Work> Commands=Channel.CreateBounded<Work>(
            new BoundedChannelOptions(1024){SingleReader=true,SingleWriter=false,FullMode=BoundedChannelFullMode.Wait});
        public readonly Dictionary<long,Subscriber> Subscribers=new();
        public int Now;
        public long NextSubscriber;
        public Task Loop=Task.CompletedTask;
    }

    private readonly CatalogCombatWorld world;
    private readonly Dictionary<int,Actor> actors;
    private readonly Actor[] ordered;
    private readonly Stopwatch epoch=new();
    private readonly CancellationTokenSource stop=new();
    private readonly Action<int>? afterTick;

    public MapActorRuntime(CatalogCombatWorld world,Action<int>? afterTick=null)
    {
        this.world=world??throw new ArgumentNullException(nameof(world));
        this.afterTick=afterTick;
        world.PrepareRegisteredMaps();
        ordered=world.RegisteredMaps.Select(id=>new Actor(id)).ToArray();
        actors=ordered.ToDictionary(a=>a.Id);
        if(ordered.Length==0)throw new ArgumentException("No prepared map",nameof(world));
        epoch.Start();
        foreach(var actor in ordered)actor.Loop=Task.Run(()=>RunAsync(actor));
    }

    public long DiagnosticEpoch(int mapId)=>actors[mapId].DiagnosticEpoch;
    public int NowTenths(int mapId)=>Volatile.Read(ref actors[mapId].Now);
    internal long MovementNowMilliseconds=>epoch.ElapsedMilliseconds;

    public async ValueTask<T> InvokeAsync<T>(int mapId,Func<T> operation,CancellationToken ct,
        Func<int?>? destinationMap=null)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ct.ThrowIfCancellationRequested();
        var actor=actors[mapId];
        var completion=new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        await actor.Commands.Writer.WriteAsync(new Work(()=>
        {
            if(ct.IsCancellationRequested){completion.TrySetCanceled(ct);return;}
            if(stop.IsCancellationRequested){completion.TrySetCanceled(stop.Token);return;}
            try{completion.TrySetResult(Execute(actor,operation,destinationMap,advanceMobClock:true));}
            catch(Exception e){completion.TrySetException(e);}
        },()=>completion.TrySetCanceled()),ct);
        // Once accepted, observe completion even on cancellation: caller must
        // not release its session while a command can still mutate it.
        return await completion.Task;
    }

    public async ValueTask<IAsyncDisposable> SubscribeAsync(int mapId,Action<int,MapCombatTick> tick,
        CancellationToken ct,Action<CombatRoute,IReadOnlyList<FiestaPacket>>? peerCombat=null,
        Action<int,long>? movement=null,Action<CombatRoute>? movementChanged=null,Action<int>? mobMotionChanged=null)
    {
        ArgumentNullException.ThrowIfNull(tick);
        var actor=actors[mapId];
        long id=await InvokeAsync(mapId,()=>
        {
            long key=checked(++actor.NextSubscriber);
            actor.Subscribers.Add(key,new(tick,peerCombat,movement,movementChanged,mobMotionChanged));
            return key;
        },ct);
        return new Subscription(this,mapId,id);
    }

    private sealed class Subscription(MapActorRuntime runtime,int mapId,long id):IAsyncDisposable
    {
        private int disposed;
        public async ValueTask DisposeAsync()
        {
            if(Interlocked.Exchange(ref disposed,1)!=0)return;
            try
            {
                await runtime.InvokeAsync(mapId,()=>runtime.actors[mapId].Subscribers.Remove(id),CancellationToken.None);
            }
            catch(ChannelClosedException){}
            catch(OperationCanceledException){}
        }
    }

    private T Execute<T>(Actor actor,Func<T> operation,Func<int?>? destinationMap,bool advanceMobClock=false)
    {
        T Run()
        {
            if(advanceMobClock)AdvanceMobClock(actor,epoch.ElapsedMilliseconds);
            return operation();
        }
        Actor? destination=null;
        if(destinationMap is not null)
        {
            // The source actor remains the only consumer of this session command;
            // resolve the trusted destination before taking both map gates.
            int? id;
            lock(actor.Gate)id=world.InMap(actor.Id,destinationMap);
            if(id is int target&&target!=actor.Id)actors.TryGetValue(target,out destination);
        }
        if(destination is null)
        {
            lock(actor.Gate)return world.InMap(actor.Id,Run);
        }
        // Two-map transfer is a single synchronous transaction, ordered by map
        // ID. Other maps remain independent; no global tick or simulation lock.
        var first=actor.Id<destination.Id?actor:destination;
        var second=ReferenceEquals(first,actor)?destination:actor;
        lock(first.Gate)lock(second.Gate)return world.InMap(actor.Id,Run);
    }

    // Called only inside the source actor command/tick, never by a reader.
    internal void PublishCombat(CombatRoute source,IReadOnlyList<FiestaPacket> packets)
    {
        foreach(var subscriber in actors[source.MapId].Subscribers.Values.ToArray())
            subscriber.PeerCombat?.Invoke(source,packets);
    }

    internal void PublishMovementChanged(CombatRoute source)
    {
        foreach(var subscriber in actors[source.MapId].Subscribers.Values.ToArray())
            subscriber.MovementChanged?.Invoke(source);
    }

    private void AdvanceMobClock(Actor actor,long nowMilliseconds)
    {
        if(world.AdvanceMobMovement(actor.Id,nowMilliseconds))
            foreach(var subscriber in actor.Subscribers.Values.ToArray())subscriber.MobMotionChanged?.Invoke(actor.Id);
    }
    private void TickCore(Actor actor,int now)
    {
        var frame=world.TickMap(actor.Id,now,fineMobMovement:true);
        Volatile.Write(ref actor.Now,now);
        foreach(var subscriber in actor.Subscribers.Values.ToArray())subscriber.Tick(now,frame);
        afterTick?.Invoke(actor.Id);
    }

    private void Pulse(Actor actor,long nowMilliseconds,bool initial=false)
    {
        Execute(actor,()=>
        {
            // Advance every player's authoritative position before combat uses
            // the map snapshot. No socket writes inside the actor.
            AdvanceMobClock(actor,nowMilliseconds);
            foreach(var subscriber in actor.Subscribers.Values.ToArray())
                subscriber.Movement?.Invoke(actor.Id,nowMilliseconds);
            int now=checked((int)(nowMilliseconds/100));
            if(initial||now>actor.Now)TickCore(actor,now);
            return true;
        },null);
    }

    private async Task RunAsync(Actor actor)
    {
        var ct=stop.Token;
        Exception? error=null;
        using var timer=new PeriodicTimer(TimeSpan.FromMilliseconds(PlayerMovementClock.PulseMilliseconds));
        try
        {
            Pulse(actor,0,true);
            Task<bool> tick=timer.WaitForNextTickAsync(ct).AsTask();
            Task<bool> ready=actor.Commands.Reader.WaitToReadAsync(ct).AsTask();
            while(!ct.IsCancellationRequested)
            {
                await Task.WhenAny(tick,ready);
                ct.ThrowIfCancellationRequested();
                if(tick.IsCompleted)
                {
                    if(!await tick)break;
                    Pulse(actor,epoch.ElapsedMilliseconds);
                    tick=timer.WaitForNextTickAsync(ct).AsTask();
                }
                if(ready.IsCompleted)
                {
                    if(!await ready)break;
                    // Recheck the metronome after each bounded slice.
                    for(int i=0;i<64&&!tick.IsCompleted&&actor.Commands.Reader.TryRead(out var work);i++)
                        work.Execute();
                    ready=actor.Commands.Reader.WaitToReadAsync(ct).AsTask();
                }
            }
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){}
        catch(Exception e){error=e;throw;}
        finally
        {
            actor.Commands.Writer.TryComplete(error);
            while(actor.Commands.Reader.TryRead(out var work))work.Cancel();
        }
    }

    public async ValueTask DisposeAsync()
    {
        stop.Cancel();
        try{await Task.WhenAll(ordered.Select(a=>a.Loop));}
        finally{stop.Dispose();}
    }
}
