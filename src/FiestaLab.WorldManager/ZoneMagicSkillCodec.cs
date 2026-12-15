using System.Buffers.Binary;
using FiestaLab.Core;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

public readonly record struct ZoneObjectSkillRequest(ushort SkillId, ushort TargetHandle);
public readonly record struct ZoneFieldSkillRequest(ushort SkillId,uint X,uint Y);
public readonly record struct ZoneSkillDamageTarget(ushort Handle,ushort HpOrder,PlayerHitResult Hit);

// Candidate layouts: NA2016 five-byte header (FiestaLib and pinata-re),
// later nine-byte header (inspected Fiesta2 H/C exports). Keep them distinct.
// Neither is claimed verified by a live client test.
public static class ZoneMagicSkillCodec
{
    public static bool TryReadRequest(FiestaPacket packet, out ZoneObjectSkillRequest request)
    {
        request = default;
        if (packet.Opcode != 0x2440 || packet.Payload.Length != 4) return false;
        var body = packet.Payload.Span;
        request = new(BinaryPrimitives.ReadUInt16LittleEndian(body),
            BinaryPrimitives.ReadUInt16LittleEndian(body[2..]));
        return true;
    }

    // Zone.h PROTO_NC_BAT_SKILLBASH_FLD_CAST_REQ: u16 skill, u32 X, u32 Y.
    // Decode only; no field cast is authorized by this codec.
    public static bool TryReadFieldRequest(FiestaPacket packet,out ZoneFieldSkillRequest request)
    {
        request=default;
        if(packet.Opcode!=0x2441||packet.Payload.Length!=10)return false;
        var body=packet.Payload.Span;
        request=new(BinaryPrimitives.ReadUInt16LittleEndian(body),
            BinaryPrimitives.ReadUInt32LittleEndian(body[2..]),
            BinaryPrimitives.ReadUInt32LittleEndian(body[6..]));
        return true;
    }

    // Zone.c 305163–305216; Zone.h 3966131–3966252.
    // The client confirms the sequence at offsets 10 (owner) and 12 (peer).
    // 2443 is the distinct trap path, not the normal sequenced field start.
    public static FiestaPacket EncodeFieldStart(ZoneFieldSkillRequest request,ushort sequence)
    {
        var body=new byte[12];
        WriteFieldStart(body,request,sequence);
        return new FiestaPacket(0x2450,body);
    }

    public static FiestaPacket EncodePeerFieldStart(ushort caster,ZoneFieldSkillRequest request,ushort sequence)
    {
        var body=new byte[14];
        BinaryPrimitives.WriteUInt16LittleEndian(body,caster);
        WriteFieldStart(body.AsSpan(2),request,sequence);
        return new FiestaPacket(0x2451,body);
    }

    public static FiestaPacket ProjectPeerFieldStart(FiestaPacket packet,ushort caster)
    {
        if(packet.Opcode!=0x2450||packet.Payload.Length!=12)throw new InvalidDataException("Invalid field start");
        var body=new byte[14];
        BinaryPrimitives.WriteUInt16LittleEndian(body,caster);
        packet.Payload.Span.CopyTo(body.AsSpan(2));
        return new FiestaPacket(0x2451,body);
    }

    private static void WriteFieldStart(Span<byte> body,ZoneFieldSkillRequest request,ushort sequence)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(body,request.SkillId);
        BinaryPrimitives.WriteUInt32LittleEndian(body[2..],request.X);
        BinaryPrimitives.WriteUInt32LittleEndian(body[6..],request.Y);
        BinaryPrimitives.WriteUInt16LittleEndian(body[10..],sequence);
    }

    // Native sds_Finish broadcasts even when the target list is empty.
    // Keep this explicit: existing object/batch callers still require a nonempty list.
    public static FiestaPacket EncodeEmptyFieldDamageNa2016(ushort caster,ushort sequence)
    {
        var body=new byte[5];
        BinaryPrimitives.WriteUInt16LittleEndian(body,sequence);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2),caster);
        return new FiestaPacket(0x2452,body);
    }

    public static FiestaPacket EncodeStart(ZoneObjectSkillRequest request, ushort sequence)
    {
        var body = new byte[6];
        BinaryPrimitives.WriteUInt16LittleEndian(body, request.SkillId);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2), request.TargetHandle);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(4), sequence);
        return new FiestaPacket(0x244E, body);
    }

    public static FiestaPacket EncodeAbort(ushort caster)
    {
        var body=new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(body,caster);
        return new FiestaPacket(0x2438,body);
    }

    public static FiestaPacket EncodeCastSuccess() => new FiestaPacket(0x2435, Array.Empty<byte>());

    // Error selected by the trusted server; the protocol carries a ushort, not a local Outcome enum.
    public static FiestaPacket EncodeCastFailure(ushort error)
    {
        var body = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(body, error);
        return new FiestaPacket(0x2434, body);
    }

    public static FiestaPacket EncodeSpirit(uint remaining)
    {
        var body = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(body, remaining);
        return new FiestaPacket(0x240F, body);
    }

    // One target; native enchant/resist bits are projected separately from damage.
    // Domain hit already resolved. Sequence and HP order belong to the server.
    public static FiestaPacket EncodeDamage(ushort caster, ZoneObjectSkillRequest request,
        ushort sequence, ushort hpOrder, PlayerHitResult hit) =>
        EncodeDamageVariant(caster, request, sequence, hpOrder, hit, true);

    public static FiestaPacket EncodeDamageNa2016(ushort caster, ZoneObjectSkillRequest request,
        ushort sequence, ushort hpOrder, PlayerHitResult hit) =>
        EncodeDamageNa2016(caster,sequence,new[]{new ZoneSkillDamageTarget(request.TargetHandle,hpOrder,hit)});

    // Native sds_Finish (Zone.c 42987-43094): five-byte header, byte count,
    // contiguous fourteen-byte results. A single target is the same layout.
    public static FiestaPacket EncodeDamageNa2016(ushort caster,ushort sequence,IReadOnlyList<ZoneSkillDamageTarget> targets)
    {
        if(targets.Count is <1 or >255||targets.Select(t=>t.Handle).Distinct().Count()!=targets.Count)
            throw new InvalidDataException("Invalid skill target batch");
        var body=new byte[5+14*targets.Count];
        BinaryPrimitives.WriteUInt16LittleEndian(body,sequence);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2),caster);
        body[4]=(byte)targets.Count;
        for(int i=0;i<targets.Count;i++)
        {
            var t=targets[i];
            WriteDamageRecord(body.AsSpan(5+14*i,14),t.Handle,t.HpOrder,t.Hit);
        }
        return new FiestaPacket(0x2452,body);
    }

    // Observer-specific projection of the native 5+14*N result. Validate
    // the whole envelope and source before reading records. Unknown targets
    // are not advertised by a combat packet; preserve original order and HP
    // order for visible targets. Explicit empty native results remain valid.
    public static FiestaPacket? ProjectPeerDamageNa2016(FiestaPacket packet,ushort caster,Func<ushort,bool> knownTarget)
    {
        var b=packet.Payload.Span;
        if(packet.Opcode!=0x2452||b.Length<5||b.Length!=5+14*b[4]||
            BinaryPrimitives.ReadUInt16LittleEndian(b[2..])!=caster)return null;
        if(b[4]==0)return packet;
        var seen=new HashSet<ushort>();
        var filtered=new byte[b.Length];
        b[..5].CopyTo(filtered);
        int count=0;
        for(int i=0;i<b[4];i++)
        {
            var record=b.Slice(5+14*i,14);
            ushort handle=BinaryPrimitives.ReadUInt16LittleEndian(record);
            if(!seen.Add(handle))return null;
            if(knownTarget(handle))record.CopyTo(filtered.AsSpan(5+14*count++,14));
        }
        // Do not turn a nonempty object result with no known recipients into
        // a fabricated empty field result.
        if(count==0)return null;
        if(count==b[4])return packet;
        filtered[4]=(byte)count;
        return new FiestaPacket(0x2452,filtered[..(5+14*count)]);
    }

    private static FiestaPacket EncodeDamageVariant(ushort caster, ZoneObjectSkillRequest request,
        ushort sequence, ushort hpOrder, PlayerHitResult hit, bool extendedHeader)
    {
        int offset=extendedHeader?9:5;
        var body=new byte[offset+14];
        BinaryPrimitives.WriteUInt16LittleEndian(body,sequence);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2),caster);
        body[4]=1;
        if(extendedHeader)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(5),request.SkillId);
            BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(7),request.TargetHandle);
        }
        WriteDamageRecord(body.AsSpan(offset,14),request.TargetHandle,hpOrder,hit);
        return new FiestaPacket(0x2452,body);
    }

    private static void WriteDamageRecord(Span<byte> body,ushort handle,ushort hpOrder,PlayerHitResult hit)
    {
        if (hit.AppliedDamage < 0 || hit.Health.MaxHp <= 0 ||
            hit.Health.Hp < 0 || hit.Health.Hp > hit.Health.MaxHp ||
            hit.Killed != !hit.Health.Alive ||
            (hit.Missed && (hit.AppliedDamage != 0 || hit.Killed))||
            hit.RecoveredHp<0||hit.SupportTarget is {} support&&(support.Handle!=handle||hit.AppliedDamage!=0||hit.Killed||hit.Missed)||
            hit.SupportTarget is null&&(hit.IsHealing||hit.RecoveredHp!=0)||!hit.IsHealing&&hit.RecoveredHp!=0)
            throw new InvalidDataException("Invalid skill result");
        BinaryPrimitives.WriteUInt16LittleEndian(body,handle);
        body[2] = (byte)((hit.SupportTarget.HasValue?(hit.IsHealing?0x10:0):hit.Missed ? 4 : 1) | (hit.SkillStatus switch
        {
            SkillStatusOutcome.None=>0,
            SkillStatusOutcome.Applied=>0x20,
            SkillStatusOutcome.Resisted=>0x40,
            (SkillStatusOutcome.Applied|SkillStatusOutcome.Resisted)=>0x60,
            _=>throw new InvalidDataException("Unknown skill effect result")
        }));
        body[3] = hit.Killed ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteUInt32LittleEndian(body[4..], (uint)(hit.IsHealing?hit.RecoveredHp:hit.AppliedDamage));
        BinaryPrimitives.WriteUInt32LittleEndian(body[8..], (uint)hit.Health.Hp);
        BinaryPrimitives.WriteUInt16LittleEndian(body[12..], hpOrder);
    }

    public static FiestaPacket EncodeBlast(ushort caster, ushort skillId, ushort sequence)
    {
        var body = new byte[6];
        BinaryPrimitives.WriteUInt16LittleEndian(body, sequence);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2), caster);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(4), skillId);
        return new FiestaPacket(0x2457, body);
    }
}
