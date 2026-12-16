using System.Buffers.Binary;
using FiestaLab.Content;
using FiestaLab.Core;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

public readonly record struct PeerMovementIntent(PursuitPoint Goal,bool Running,ushort Speed);

public sealed record PlayerSightCandidate(CombatRoute Route,byte[] Record,
    ActiveTbCurse? Curse,long RemainingTicks)
{
    public IReadOnlyList<ActiveAbnormalState>? States {get;init;}
    public long StateClock {get;init;}
    public PeerMovementIntent? Motion {get;init;}
    public PlayerReinforcedMotion? ForcedMotion {get;init;}
    public long ForcedRevision {get;init;}
}

// Per-viewer authoritative differential; not a world-wide broadcast.
// Map and generation changes invalidate previous display identities.
public sealed class ZonePlayerSightProjection
{
    private CombatRoute? viewer;
    private readonly Dictionary<ushort,PlayerSightCandidate> advertised=new();
    private readonly HashSet<ushort> moving=new();
    // Only the visible plain equipment slots already encoded by 1C07.
    // The brief contains public item IDs, never private bag cells or options.
    private static readonly (ushort Slot,int Offset)[] VisibleEquipment=
        Enumerable.Range(1,29).Where(slot=>PlainEquipmentLayout.IsSlot(slot)&&PlainEquipmentLayout.AvatarIndex(slot)>=0)
        .Select(slot=>((ushort)slot,37+2*PlainEquipmentLayout.AvatarIndex(slot))).ToArray();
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

    public IReadOnlyList<FiestaPacket> Sync(CombatRoute current,IReadOnlyList<PlayerSightCandidate> candidates,InventoryItemCatalog? catalog=null)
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
            if(candidate.States is {} states)
            {
                foreach(var state in states)packets.Add(ZoneAbnormalStateCodec.Brief(candidate.Route.Identity.Handle,state.StateIndex,ZoneAbnormalStateCodec.RemainingMilliseconds(state.ExpiresAt-candidate.StateClock),state.Strength));
            }
            else if(candidate.Curse is {} curse)
                packets.Add(ZoneAbnormalStateCodec.Brief(candidate.Route.Identity.Handle,curse.StateIndex,
                    ZoneAbnormalStateCodec.RemainingMilliseconds(candidate.RemainingTicks),curse.Strength));
        foreach(var candidate in added)
            if(candidate.ForcedMotion is {} forced)
            {
                packets.Add(ZoneMobMotionCodec.Reinforced(candidate.Route.Identity.Handle,Point(candidate.Record),forced.Plan));
                moving.Remove(candidate.Route.Identity.Handle);
            }
            else if(candidate.Motion is {} initialMotion&&initialMotion.Goal!=Point(candidate.Record))
            {
                packets.Add(ZoneMobMotionCodec.Move(candidate.Route.Identity.Handle,Point(candidate.Record),initialMotion.Goal,initialMotion.Running,initialMotion.Speed));
                moving.Add(candidate.Route.Identity.Handle);
            }
        if(!fresh)
            foreach(var candidate in next.Values.OrderBy(c=>c.Route.Identity.Handle))
            {
                ushort handle=candidate.Route.Identity.Handle;
                if(!advertised.TryGetValue(handle,out var old) || old.Route!=candidate.Route) continue;
                bool wasRiding=old.Record[31]==6,riding=candidate.Record[31]==6;
                if(riding&&(!wasRiding||!old.Record.AsSpan(80,2).SequenceEqual(candidate.Record.AsSpan(80,2))))
                    packets.Add(ZoneClassicRideCodec.PeerOn(handle,BinaryPrimitives.ReadUInt16LittleEndian(candidate.Record.AsSpan(80))));
                else if(wasRiding&&!riding)packets.Add(ZoneClassicRideCodec.PeerOff(handle));
                var from=Point(old.Record);var to=Point(candidate.Record);
                if(candidate.ForcedRevision!=old.ForcedRevision&&candidate.ForcedRevision>0)
                    packets.Add(ZoneMobMotionCodec.CancelSkill(handle));
                if(candidate.ForcedMotion is {} forced)
                {
                    if(old.ForcedMotion!=forced)
                        packets.Add(ZoneMobMotionCodec.Reinforced(handle,to,forced.Plan));
                    moving.Remove(handle);
                }
                else if(old.ForcedMotion.HasValue||candidate.ForcedRevision!=old.ForcedRevision&&candidate.ForcedRevision>0)
                {
                    packets.Add(ZoneMobMotionCodec.Stop(handle,to));moving.Remove(handle);
                }
                else if(candidate.Motion is {} motion&&motion.Goal!=to)
                {
                    if(old.Motion!=motion||!moving.Contains(handle))
                        packets.Add(ZoneMobMotionCodec.Move(handle,to,motion.Goal,motion.Running,motion.Speed));
                    moving.Add(handle);
                }
                else if(old.Motion.HasValue)
                {
                    packets.Add(ZoneMobMotionCodec.Stop(handle,to));
                    moving.Remove(handle);
                }
                else if(from!=to)
                {
                    // Keep the historical step projection for legacy fixtures and
                    // authoritative movement not driven by a published path.
                    long dx=(long)to.X-from.X,dy=(long)to.Y-from.Y;
                    packets.Add(ZoneMobMotionCodec.Move(handle,from,to,dx*dx+dy*dy>9));
                    moving.Add(handle);
                }
                else if(moving.Remove(handle))packets.Add(ZoneMobMotionCodec.Stop(handle,to));
                // Native so_ply_EquipmentChange emits public 1C03/04/05
                // for visible gear. Use the same authoritative brief snapshot
                // that a newly arriving observer receives, and emit only changes.
                foreach(var (slot,offset) in VisibleEquipment)
                {
                    ushort previous=BinaryPrimitives.ReadUInt16LittleEndian(old.Record.AsSpan(offset));
                    ushort currentItem=BinaryPrimitives.ReadUInt16LittleEndian(candidate.Record.AsSpan(offset));
                    if(previous==currentItem)continue;
                    if(currentItem==ushort.MaxValue)
                    {
                        var body=new byte[3];
                        BinaryPrimitives.WriteUInt16LittleEndian(body,handle);
                        body[2]=(byte)slot;
                        packets.Add(new FiestaPacket(0x1C04,body));
                    }
                    else packets.Add(ZoneMapLoadCodec.EncodeWornAppearance(handle,
                        new CharacterItemCell(8,slot,currentItem,1),catalog));
                }
                if(candidate.States is {} states)
                {
                    var previous=(old.States??Array.Empty<ActiveAbnormalState>()).ToDictionary(s=>s.StateIndex);
                    var nextStates=states.ToDictionary(s=>s.StateIndex);
                    foreach(var state in previous.Values)if(!nextStates.ContainsKey(state.StateIndex))packets.Add(ZoneAbnormalStateCodec.Reset(handle,state.StateIndex));
                    foreach(var state in states)if(!previous.TryGetValue(state.StateIndex,out var prior)||prior!=state)
                    {
                        if(!previous.ContainsKey(state.StateIndex))packets.Add(ZoneAbnormalStateCodec.Set(handle,state.StateIndex));
                        packets.Add(ZoneAbnormalStateCodec.Brief(handle,state.StateIndex,ZoneAbnormalStateCodec.RemainingMilliseconds(state.ExpiresAt-candidate.StateClock),state.Strength));
                    }
                    continue;
                }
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
