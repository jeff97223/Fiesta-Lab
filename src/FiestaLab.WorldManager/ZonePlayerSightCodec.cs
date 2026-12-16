using System.Buffers.Binary;
using System.Text;
using FiestaLab.Content;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// Native packed PROTO_NC_BRIEFINFO_LOGINCHARACTER_CMD. This first slice
// encodes only standing, living, plain-equipped characters; no session
// broadcast or admission side effects. Caller owns mode and direction.
public static class ZonePlayerSightCodec
{
    public const int ElementSize=235;
    public const int StateBitsOffset=91;
    public const int StateBitsSize=99;
    // Native Zone.c exchanger allows 28 packed player records per packet.
    public const int BatchSize=28;

    public static byte[] EncodeRecord(OwnedCharacter character,CombatCharacterState state,
        CharacterInventory inventory,byte mode,byte direction,InventoryItemCatalog? catalog=null)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(inventory);
        if(character.Appearance is not {} appearance || !appearance.IsValid() ||
            character.CharacterId!=state.Route.CharacterId || state.Route.Identity.Handle is 0 or ushort.MaxValue ||
            character.Name.Length is <1 or >=20 || !character.Name.All(char.IsAsciiLetterOrDigit) ||
            state.Position.X<0 || state.Position.Y<0 || state.State.Hp<=0 || mode>3 || direction>=180)
            throw new InvalidDataException("Unsupported plain character sight");
        var worn=inventory.Cells.Where(c=>c.Box==8).ToArray();
        if(worn.Any(c=>!PlainEquipmentLayout.IsSlot(c.Slot) || c.Lot!=1 || c.ItemId==ushort.MaxValue) ||
            worn.Select(c=>c.Slot).Distinct().Count()!=worn.Length ||
            worn.Count(c=>PlainEquipmentLayout.IsWeapon(c,catalog))>1)
            throw new InvalidDataException("Unsupported visible equipment");
        var body=new byte[ElementSize];
        BinaryPrimitives.WriteUInt16LittleEndian(body,state.Route.Identity.Handle);
        Encoding.ASCII.GetBytes(character.Name.AsSpan(),body.AsSpan(2,20));
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(22),(uint)state.Position.X);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(26),(uint)state.Position.Y);
        body[30]=direction;body[31]=state.RideHandle.HasValue?(byte)6:mode;body[32]=appearance.Class;
        body[33]=(byte)((appearance.Gender<<7)|(appearance.Class<<2)|appearance.Race);
        body[34]=appearance.Hair;body[35]=appearance.HairColor;body[36]=appearance.Face;
        // 20 u16 item IDs followed by 3 upgrade bytes in a 45-byte shape union.
        body.AsSpan(37,40).Fill(0xff);
        foreach(var cell in worn.Where(c=>PlainEquipmentLayout.AvatarIndex(c.Slot)>=0))
            BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(37+2*PlainEquipmentLayout.AvatarIndex(cell.Slot)),cell.ItemId);
        if(state.RideHandle is ushort ride)BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(80),ride);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(82),ushort.MaxValue); // no polymorph
        body[84]=0xff; // no stop emoticon
        if(state.TbCurse is {} curse)
        {
            if(curse.StateIndex is <0 or >=0x318 || state.TbCurseRemainingTicks<=0)
                throw new InvalidDataException("Invalid visible abnormal state");
            body[StateBitsOffset+curse.StateIndex/8]|=(byte)(1<<(curse.StateIndex%8));
        }
        if(state.AbnormalStates is {} states)foreach(var effect in states)
        {
            if(effect.StateIndex is <0 or >=0x318||effect.ExpiresAt<=state.StateClock)throw new InvalidDataException("Invalid player abnormal state");
            body[StateBitsOffset+effect.StateIndex/8]|=(byte)(1<<(effect.StateIndex%8));
        }
        // Neutral P1 title, guild, animation, mount, minimon fields.
        body[194]=2; // character type
        body[197]=state.ExperienceBand?.Level ?? state.Level ?? (byte)1;
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(230),ushort.MaxValue);
        body[233]=2; // no KQ team (same ordinary field convention as mobs)
        return body;
    }

    public static FiestaPacket EncodeArrival(ReadOnlySpan<byte> record)
    {
        ValidateRecord(record);
        return new(0x1C06,record.ToArray());
    }

    public static IReadOnlyList<FiestaPacket> EncodeBatch(IReadOnlyList<byte[]> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        var handles=new HashSet<ushort>();
        foreach(var record in records)
        {
            ValidateRecord(record);
            if(!handles.Add(BinaryPrimitives.ReadUInt16LittleEndian(record)))
                throw new InvalidDataException("Duplicate visible player handle");
        }
        var packets=new List<FiestaPacket>();
        foreach(var batch in records.Chunk(BatchSize))
        {
            var body=new byte[1+batch.Length*ElementSize];
            body[0]=(byte)batch.Length;
            for(int i=0;i<batch.Length;i++)batch[i].CopyTo(body,1+i*ElementSize);
            packets.Add(new(0x1C07,body));
        }
        return packets.AsReadOnly();
    }

    private static void ValidateRecord(ReadOnlySpan<byte> record)
    {
        if(record.Length!=ElementSize || BinaryPrimitives.ReadUInt16LittleEndian(record) is 0 or ushort.MaxValue)
            throw new InvalidDataException("Invalid player brief record");
    }
}
