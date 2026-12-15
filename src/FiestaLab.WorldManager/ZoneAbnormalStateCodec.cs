using System.Buffers.Binary;
using FiestaLab.Content;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// Zone.c packet lengths include the two-byte opcode, FiestaPacket payloads do not.
// ABSTATEINDEX is the native enum index, not the public AbState.shn ID.
public static class ZoneAbnormalStateCodec
{
    private static void ValidateIndex(int index)
    {
        if(index is <0 or >=0x318) throw new ArgumentOutOfRangeException(nameof(index));
    }

    private static byte[] HandleIndex(ushort handle,int index,int size)
    {
        ValidateIndex(index);
        if(handle==0) throw new ArgumentOutOfRangeException(nameof(handle));
        var body=new byte[size];
        BinaryPrimitives.WriteUInt16LittleEndian(body,handle);
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(2),index);
        return body;
    }

    // Zone.c 6699–6704 / 6776–6781, packed native body.
    public static FiestaPacket Set(ushort handle,int index)=>new(0x2427,HandleIndex(handle,index,6));
    public static FiestaPacket Reset(ushort handle,int index)=>new(0x2428,HandleIndex(handle,index,6));

    // Zone.c 6832–6836: fresh effect vs login/no-effect information.
    public static FiestaPacket Inform(int index,uint milliseconds,bool effect)
    {
        ValidateIndex(index);
        var body=new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(body,index);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(4),milliseconds);
        return new(effect?(ushort)0x2429:(ushort)0x242A,body);
    }

    // Zone.c 10129–10143 / Zone.h 1529028: packed native 13-byte
    // PROTO_NC_BAT_DOTDAMAGE_CMD body. State is an enum index, not public ID.
    public static FiestaPacket PeriodicDamage(ushort handle,int stateIndex,int damage,int remainingHp,ushort hpOrder)
    {
        if(damage is <1 or >ushort.MaxValue)throw new ArgumentException("Invalid periodic damage");
        return PeriodicResource(handle,stateIndex,damage,remainingHp,hpOrder);
    }
    // Zone.c 13757–13770 uses the identical 243C body, with damage=0.
    public static FiestaPacket PeriodicHeal(ushort handle,int stateIndex,int remainingHp,ushort hpOrder)
    {
        if(remainingHp<=0)throw new ArgumentException("Recovery cannot revive");
        return PeriodicResource(handle,stateIndex,0,remainingHp,hpOrder);
    }
    private static FiestaPacket PeriodicResource(ushort handle,int stateIndex,int damage,int remainingHp,ushort hpOrder)
    {
        ValidateIndex(stateIndex);
        if(handle==0||remainingHp<0)throw new ArgumentException("Invalid periodic resource");
        var body=new byte[13];
        BinaryPrimitives.WriteUInt16LittleEndian(body,handle);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(2),(uint)remainingHp);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(6),(ushort)damage);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(8),(ushort)stateIndex);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(10),hpOrder);
        return new(0x243C,body);
    }

    // Zone.c 6717–6722; ABSTATE_INFORMATION is three dwords.
    public static FiestaPacket Brief(ushort handle,int index,uint milliseconds,uint strength)
    {
        if(strength is <1 or >39) throw new ArgumentOutOfRangeException(nameof(strength));
        var body=HandleIndex(handle,index,14);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(6),milliseconds);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(10),strength);
        return new(0x1C18,body);
    }

    // aeo_InformAfterLogin rounds remaining tenths up to whole seconds.
    public static uint RemainingMilliseconds(long ticks)
    {
        if(ticks is <=0 or >42_949_680) throw new ArgumentOutOfRangeException(nameof(ticks));
        return checked((uint)(((ticks+9)/10)*1000));
    }
}

// Owner-session differential projection only. Other nearby players require
// their own visibility exchange; do not broadcast packets to unrelated maps.
public sealed class ZoneOwnedCurseProjection
{
    private CombatRoute? route;
    private ActiveTbCurse? sent;
    private readonly Dictionary<int,ActiveAbnormalState> genericSent=new();
    public IReadOnlyList<FiestaPacket> SyncStates(CombatRoute current,IReadOnlyList<ActiveAbnormalState> states,long now,bool initial=false)
    {
        bool fresh=route!=current||initial;
        if(fresh)genericSent.Clear();
        var packets=new List<FiestaPacket>();var next=states.ToDictionary(s=>s.StateIndex);
        foreach(var old in genericSent.Values)if(!next.ContainsKey(old.StateIndex))packets.Add(ZoneAbnormalStateCodec.Reset(current.Identity.Handle,old.StateIndex));
        foreach(var state in states)
            if(!genericSent.TryGetValue(state.StateIndex,out var old)||old!=state)
            {
                var ms=ZoneAbnormalStateCodec.RemainingMilliseconds(state.ExpiresAt-now);
                packets.Add(ZoneAbnormalStateCodec.Inform(state.StateIndex,ms,!fresh));
                packets.Add(ZoneAbnormalStateCodec.Brief(current.Identity.Handle,state.StateIndex,ms,state.Strength));
            }
        genericSent.Clear();foreach(var s in next)genericSent.Add(s.Key,s.Value);route=current;
        return packets.AsReadOnly();
    }
    public IReadOnlyList<FiestaPacket> Sync(CombatRoute current,ActiveTbCurse? active,long remainingTicks,
        bool initial=false)
    {
        bool freshRoute=route!=current || initial;
        var previous=freshRoute?null:sent;
        var packets=new List<FiestaPacket>();
        if(previous is {} old && (active is null || active.Value.StateIndex!=old.StateIndex))
            packets.Add(ZoneAbnormalStateCodec.Reset(current.Identity.Handle,old.StateIndex));
        if(active is {} state && previous!=active)
        {
            uint ms=ZoneAbnormalStateCodec.RemainingMilliseconds(remainingTicks);
            packets.Add(ZoneAbnormalStateCodec.Inform(state.StateIndex,ms,!freshRoute));
            packets.Add(ZoneAbnormalStateCodec.Brief(current.Identity.Handle,state.StateIndex,ms,state.Strength));
        }
        route=current;
        sent=active;
        return packets.AsReadOnly();
    }
}
