using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

public enum GameplayCommandChannel { World, Zone }
public enum GameplayPostResult { Queued, Closed, Full, Invalid }
public readonly record struct QueuedGameplayCommand(WorldSessions.Session Session,
    GameplayCommandChannel Channel, FiestaPacket Packet);

/// <summary>Bounded ingress for authenticated, loaded gameplay scenes.
/// Network producers may only post copied packets; the serial simulation
/// owner alone registers, removes and drains. Never await network I/O
/// inside the synchronous dispatch callback.</summary>
public sealed class GameplayCommandMailbox
{
    private readonly object gate=new();
    private readonly Dictionary<WorldSessions.Session,Source> sources=new();
    private readonly LinkedList<Source> ready=new();
    private readonly int maxSessions,perSession,maxPayload;
    private bool draining;

    public GameplayCommandMailbox(int maxSessions=128,int perSession=32,int maxPayload=8192)
    {
        if(maxSessions is <1 or >128 || perSession is <1 or >256 ||
            maxPayload is <1 or >65535)throw new ArgumentOutOfRangeException();
        this.maxSessions=maxSessions;this.perSession=perSession;this.maxPayload=maxPayload;
    }

    public sealed class Source
    {
        internal readonly WorldSessions.Session Session;
        internal readonly object Scene;
        internal readonly Queue<QueuedGameplayCommand> Pending=new();
        internal LinkedListNode<Source>? ReadyNode;
        internal Source(WorldSessions.Session session,object scene)
        {Session=session;Scene=scene;}
    }

    // Only the trusted serial owner may create an ingress source.
    public Source Register(WorldSessions.Session session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var scene=session.LoadedSceneIdentity ??
            throw new InvalidOperationException("Gameplay source requires a loaded scene");
        lock(gate)
        {
            if(sources.ContainsKey(session) || sources.Count>=maxSessions)
                throw new InvalidOperationException("Duplicate or exhausted gameplay source");
            var source=new Source(session,scene);
            sources.Add(session,source);
            return source;
        }
    }

    // Called by the network producer. No world/session state is read here.
    public GameplayPostResult TryPost(Source source,GameplayCommandChannel channel,FiestaPacket packet)
    {
        ArgumentNullException.ThrowIfNull(source);
        if(channel is not (GameplayCommandChannel.World or GameplayCommandChannel.Zone) ||
            packet.Payload.Length>maxPayload)return GameplayPostResult.Invalid;
        lock(gate)
        {
            if(!sources.TryGetValue(source.Session,out var current) || !ReferenceEquals(current,source))
                return GameplayPostResult.Closed;
            if(source.Pending.Count>=perSession)return GameplayPostResult.Full;
            source.Pending.Enqueue(new(source.Session,channel,new FiestaPacket(packet.Opcode,packet.Payload.ToArray())));
            source.ReadyNode??=ready.AddLast(source);
            return GameplayPostResult.Queued;
        }
    }

    // Owner-only: disconnect or reload retires all pending packets from this scene.
    public void Unregister(Source source)
    {
        ArgumentNullException.ThrowIfNull(source);
        lock(gate)
        {
            if(!sources.TryGetValue(source.Session,out var current) || !ReferenceEquals(current,source))return;
            sources.Remove(source.Session);
            source.Pending.Clear();
            if(source.ReadyNode is {} node)ready.Remove(node);
            source.ReadyNode=null;
        }
    }

    // Round-robin across ready sessions, FIFO within each session.
    // The budget counts dequeued commands even when a scene became stale.
    // No queue lock is held during domain execution.
    public int Drain(int budget,Action<QueuedGameplayCommand> dispatch)
    {
        if(budget<=0)throw new ArgumentOutOfRangeException(nameof(budget));
        ArgumentNullException.ThrowIfNull(dispatch);
        if(draining)throw new InvalidOperationException("Reentrant gameplay drain");
        draining=true;
        try
        {
            int examined=0;
            while(examined<budget)
            {
                Source source;
                QueuedGameplayCommand command;
                lock(gate)
                {
                    if(ready.First is not {} node)break;
                    source=node.Value;
                    ready.RemoveFirst();
                    source.ReadyNode=null;
                    command=source.Pending.Dequeue();
                    if(source.Pending.Count>0)source.ReadyNode=ready.AddLast(source);
                }
                examined++;
                if(!ReferenceEquals(source.Session.LoadedSceneIdentity,source.Scene))
                {
                    Unregister(source);
                    continue;
                }
                dispatch(command);
            }
            return examined;
        }
        finally{draining=false;}
    }
}
