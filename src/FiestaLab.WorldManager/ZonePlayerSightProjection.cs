using System.Buffers.Binary;
using FiestaLab.Content;
using FiestaLab.Core;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

public sealed record PlayerSightCandidate(CombatRoute Route,byte[] Record,
    ActiveTbCurse? Curse,long RemainingTicks);

// Per-viewer authoritative differential; not a world-wide broadcast.
// Map and generation changes invalidate previous display identities.
public sealed class ZonePlayerSightProjection
{
    private CombatRoute? viewer;
    private readonly Dictionary<ushort,PlayerSightCandidate> advertised=new();
    private readonly HashSet<ushort> moving=new();
    internal bool HasPeer(CombatRoute route)=>advertised.TryGetValue(route.Identity.Handle,out var peer)&&peer.Route==route;

    private static FiestaPacket Remove(ushort handle)
    {
        var body=new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(body,handle);
        return new(0x1C0E,body);
    }

    private static PursuitPoint Point(byte[] record)=>new(
        checked((int)BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(22))),
        checked((int)BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(26))));

    public IReadOnlyList<FiestaPacket> Sync(CombatRoute current,IReadOnlyList<PlayerSightCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        if(current.Identity.Handle is 0 or ushort.MaxValue || current.Identity.Session<=0)
            throw new InvalidDataException("Invalid player sight viewer");
        var next=new Dictionary<ushort,PlayerSightCandidate>();
        foreach(var candidate in candidates)
        {
            var route=candidate.Route;
            ushort handle=route.Identity.Handle;
            if(route.MapId!=current.MapId || route.CharacterId==current.CharacterId ||
                handle==current.Identity.Handle || handle is 0 or ushort.MaxValue ||
                route.Identity.Session<=0 || candidate.Record.Length!=ZonePlayerSightCodec.ElementSize ||
                BinaryPrimitives.ReadUInt16LittleEndian(candidate.Record)!=handle ||
                !next.TryAdd(handle,candidate with {Record=candidate.Record.ToArray()}))
                throw new InvalidDataException("Invalid or duplicate player sight candidate");
            if(candidate.Curse is {} curse && (curse.StateIndex is <0 or >=0x318 ||
                candidate.RemainingTicks<=0 || candidate.RemainingTicks>42_949_680 || curse.Strength is <1 or >39 ||
                (candidate.Record[ZonePlayerSightCodec.StateBitsOffset+curse.StateIndex/8]&(1<<(curse.StateIndex%8)))==0))
                throw new InvalidDataException("Invalid player sight curse");
        }
        // A newly loaded map owns a new client scene; old-map deletes are inappropriate.
        bool fresh=viewer!=current;
        var packets=new List<FiestaPacket>();
        if(fresh)moving.Clear();
        if(!fresh)
            foreach(var old in advertised.OrderBy(p=>p.Key))
                if(!next.TryGetValue(old.Key,out var candidate) || candidate.Route!=old.Value.Route)
                {
                    packets.Add(Remove(old.Key));moving.Remove(old.Key);
                }
        var added=next.Values.Where(c=>fresh ||
            !advertised.TryGetValue(c.Route.Identity.Handle,out var old) || old.Route!=c.Route)
            .OrderBy(c=>c.Route.Identity.Handle).ToArray();
        packets.AddRange(ZonePlayerSightCodec.EncodeBatch(added.Select(c=>c.Record).ToArray()));
        // Entry record already contains the state bit; follow it with duration/strength.
        foreach(var candidate in added)
            if(candidate.Curse is {} curse)
                packets.Add(ZoneAbnormalStateCodec.Brief(candidate.Route.Identity.Handle,curse.StateIndex,
                    ZoneAbnormalStateCodec.RemainingMilliseconds(candidate.RemainingTicks),curse.Strength));
        if(!fresh)
            foreach(var candidate in next.Values.OrderBy(c=>c.Route.Identity.Handle))
            {
                ushort handle=candidate.Route.Identity.Handle;
                if(!advertised.TryGetValue(handle,out var old) || old.Route!=candidate.Route) continue;
                var from=Point(old.Record);var to=Point(candidate.Record);
                if(from!=to)
                {
                    long dx=(long)to.X-from.X,dy=(long)to.Y-from.Y;
                    packets.Add(ZoneMobMotionCodec.Move(handle,from,to,dx*dx+dy*dy>9));
                    moving.Add(handle);
                }
                else if(moving.Remove(handle))packets.Add(ZoneMobMotionCodec.Stop(handle,to));
                if(old.Curse==candidate.Curse) continue;
                if(old.Curse is {} removed && (candidate.Curse is null || candidate.Curse.Value.StateIndex!=removed.StateIndex))
                    packets.Add(ZoneAbnormalStateCodec.Reset(handle,removed.StateIndex));
                if(candidate.Curse is {} active)
                {
                    if(old.Curse is null || old.Curse.Value.StateIndex!=active.StateIndex)
                        packets.Add(ZoneAbnormalStateCodec.Set(handle,active.StateIndex));
                    packets.Add(ZoneAbnormalStateCodec.Brief(handle,active.StateIndex,
                        ZoneAbnormalStateCodec.RemainingMilliseconds(candidate.RemainingTicks),active.Strength));
                }
            }
        advertised.Clear();
        foreach(var pair in next)advertised.Add(pair.Key,pair.Value);
        viewer=current;
        return packets.AsReadOnly();
    }
}
