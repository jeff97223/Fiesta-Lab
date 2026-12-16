using System.Buffers.Binary;
using FiestaLab.Content;
using FiestaLab.EmuZone;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// Initial P1 compatibility projection, not the complete gameplay parameter model.
// The source reference also uses zero placeholders for unimplemented parameters.
public static class ZoneMapLoadCodec
{
    public const int ParameterSize = 232;
    public const int AckSize = 2 + ParameterSize + 8;

    public static FiestaPacket EncodeAck(OwnedCharacter character, CombatCharacterState state)
    {
        ArgumentNullException.ThrowIfNull(character);
        var kit = character.StarterKit;
        if (kit is null || !kit.IsValid() || character.Appearance is null ||
            !character.Appearance.IsValid() || kit.Class != character.Appearance.Class ||
            character.CharacterId != state.Route.CharacterId ||
            state.Route.Identity.Handle == 0 ||
            state.State.MaxHp <= 0 || state.State.Hp < 0 ||
            state.State.Hp > state.State.MaxHp ||
            state.State.Progress.Experience < 0 ||
            (state.ExperienceBand is null && state.State.Progress.Experience != 0) ||
            (state.Spirit is CharacterSpirit spirit && !spirit.IsValid) ||
            state.Position.X < 0 || state.Position.Y < 0)
            throw new InvalidDataException("Unsupported initial map load profile");

        var body = new byte[AckSize];
        BinaryPrimitives.WriteUInt16LittleEndian(body, state.Route.Identity.Handle);
        // Parameter offsets relative to the 232-byte block: EXP bounds 0..15,
        // stat pairs 16..143, maxima 144..167, remaining parameters 168..231.
        if (state.ExperienceBand is CharacterExperienceBand band)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(body.AsSpan(2,8), (ulong)band.PreviousExperience);
            BinaryPrimitives.WriteUInt64LittleEndian(body.AsSpan(10,8), (ulong)band.NextExperience);
        }
        if (state.ClassStats is CharacterClassStats stats)
        {
            // Zone.c so_fill_CHAR_PARAMETER_DATA copies PureCharParam and Total.
            // "change" is the total, not a delta to add to base. WIS is a
            // reserved position not populated by this native player function.
            int[] values = [stats.Strength, stats.Constitution, stats.Dexterity,
                stats.Intelligence, 0, stats.MentalPower];
            var effective=(state.EquipmentParameters??default).EffectiveClass(stats,state.ParameterLayers);
            int[] totals=[effective.Strength,effective.Constitution,effective.Dexterity,
                effective.Intelligence,0,effective.MentalPower];
            for(int i=0;i<values.Length;i++)
            {
                BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(18+i*8,4),values[i]);
                BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(22+i*8,4),totals[i]);
            }
        }
        if (state.EquipmentParameters is CharacterEquipmentParameters gear)
        {
            // Pure weapon/armour slots remain zero. These are native Total
            // cluster values, not the result of a damage or accuracy roll.
            int[] values = [gear.WcMin, gear.WcMax, gear.Ac, gear.TotalAim, ProjectEvasion(state,gear),
                gear.MaMin, gear.MaMax, gear.Mr, gear.MagicAim, gear.MagicEvasion];
            for (int i = 0; i < values.Length; i++)
                BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(70 + i * 8, 4), values[i]);
        }
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(146,4), (uint)state.State.MaxHp);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(150,4), (uint)(state.Spirit?.Maximum ?? kit.Sp));
        // Other parameter fields remain explicitly provisional zeros in P1.
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(234,4), (uint)state.Position.X);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(238,4), (uint)state.Position.Y);
        return new FiestaPacket(0x1802, body);
    }

    // LEVELUP has the same 232-byte parameter block as MAPLOGIN_ACK.
    public static FiestaPacket EncodeLevelUp(OwnedCharacter character, CombatCharacterState state, ushort mobHandle)
    {
        if (state.ExperienceBand is not CharacterExperienceBand band || mobHandle == 0)
            throw new InvalidDataException("Missing level-up projection");
        var map = EncodeAck(character, state);
        var body = new byte[3 + ParameterSize];
        body[0] = band.Level;
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(1), mobHandle);
        map.Payload.Span.Slice(2, ParameterSize).CopyTo(body.AsSpan(3));
        return new FiestaPacket(0x240C, body);
    }

    // Native plain weapon (1C05) and armour (1C03) appearances.
    public static IReadOnlyList<FiestaPacket> EncodeInitialEquipment(OwnedCharacter character,
        CombatCharacterState state, CharacterInventory inventory,InventoryItemCatalog? catalog=null)
    {
        _ = EncodeAck(character, state);
        ArgumentNullException.ThrowIfNull(inventory);
        var worn = inventory.Cells.Where(c => c.Box == 8).ToArray();
        if (worn.Any(c => !PlainEquipmentLayout.IsSlot(c.Slot) || c.Lot != 1 || c.ItemId == ushort.MaxValue) ||
            worn.Count(c=>PlainEquipmentLayout.IsWeapon(c,catalog))>1)
            throw new InvalidDataException("Unsupported equipment appearance layout");
        ushort handle = state.Route.Identity.Handle;
        var packets = new List<FiestaPacket>(30);
        // Original client refresh clears each equipment slot before showing the worn items.
        for (byte slot = 1; slot <= 29; slot++)
        {
            var body = new byte[3];
            BinaryPrimitives.WriteUInt16LittleEndian(body, handle);
            body[2] = slot;
            packets.Add(new FiestaPacket(0x1C04, body));
        }
        foreach (var cell in worn.Where(c=>PlainEquipmentLayout.AvatarIndex(c.Slot)>=0))
            packets.Add(EncodeWornAppearance(handle,cell,catalog));
        return packets.AsReadOnly();
    }

    public static FiestaPacket EncodeWornAppearance(ushort handle,CharacterItemCell cell,InventoryItemCatalog? catalog=null)
    {
        if(cell.Box!=8 || cell.Lot!=1 || PlainEquipmentLayout.AvatarIndex(cell.Slot)<0)
            throw new InvalidDataException("Invalid plain worn cell");
        bool weapon=PlainEquipmentLayout.IsWeapon(cell,catalog);
        // Native armour: handle, item ID, upgrade, equipment slot.
        // Weapon adds title ID and title level.
        var body=new byte[weapon?9:6];
        BinaryPrimitives.WriteUInt16LittleEndian(body,handle);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2),cell.ItemId);
        body[5]=(byte)cell.Slot;
        if(weapon)BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(6),ushort.MaxValue);
        return new FiestaPacket(weapon?(ushort)0x1C05:(ushort)0x1C03,body);
    }

    public static FiestaPacket EncodeInitialMovementSpeed(OwnedCharacter character,
        CombatCharacterState state,CharacterMovementSpeed? speed=null)
    {
        _ = EncodeAck(character, state);
        return EncodeMovementSpeed(speed??CharacterMovementSpeed.Normal);
    }

    public static FiestaPacket EncodeMovementSpeed(CharacterMovementSpeed speed)
    {
        var body = new byte[4];
        BinaryPrimitives.WriteUInt16LittleEndian(body,speed.Walk);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2),speed.Run);
        return new FiestaPacket(0x203E,body);
    }

    // Native c_compare emits Total cluster values with wire stat IDs,
    // including the gap at WIS (04). Client User::ChangeParam overwrites
    // its base fields with these values. Use the same parameter snapshot as
    // MAPLOGIN_ACK / LEVELUP, not another independently calculated profile.
    public static FiestaPacket EncodeParameterRefresh(OwnedCharacter character, CombatCharacterState state)
    {
        var map = EncodeAck(character, state);
        var block = map.Payload.Span.Slice(2, ParameterSize);
        byte[] flags = { 0x10,0x11,0x24,0x12,0x13,0x14,0x15,0x16,0x17,0x18,0x19,0x1A,0x1B,
                         0x00,0x01,0x02,0x03,0x05,0x06,0x07,0x08,0x09,0x0A,0x0B,0x0C,0x0D,0x0E,0x0F };
        var displayed=state.EquipmentParameters is {} gear?ProjectDisplayed(state,gear):null;
        var parameters = new byte[1 + 5 * flags.Length];
        parameters[0] = (byte)flags.Length;
        for (int i = 0; i < flags.Length; i++)
        {
            int offset = 1 + 5 * i;
            byte flag = flags[i];
            parameters[offset] = flag;
            int source = flag switch
            {
                0x10 => 144, // maximum HP, not current
                0x11 => 148, // maximum SP, not current
                0x24 => 152, // maximum LP (not implemented)
                <= 0x0F => 20 + 8 * flag, // Total, after the 4-byte PureCharParam
                _ => -1 // free-stat derived fields 12..1B remain inactive until P1-03
            };
            uint value = displayed is not null&&flag is >=6 and <=13?(uint)displayed[flag-6]:
                source < 0 ? (uint)state.FreeEffects.AtFlag(flag) : BinaryPrimitives.ReadUInt32LittleEndian(block.Slice(source, 4));
            BinaryPrimitives.WriteUInt32LittleEndian(parameters.AsSpan(offset + 1, 4), value);
        }
        return new FiestaPacket(0x1035, parameters);
    }

    // MAPLOGIN carries the compatibility cluster. BASEPARAMCHANGE
    // uses the engagement-derived fields populated by NotifyParameterChange.
    public static int[] ProjectDisplayed(CombatCharacterState state,CharacterEquipmentParameters gear)
    {
        if(state.ClassStats is not {} natural)
            return [gear.WcMin,gear.WcMax,gear.Ac,gear.TotalAim,ProjectEvasion(state,gear),gear.MaMin,gear.MaMax,gear.Mr];
        var stats=gear.EffectiveClass(natural);var free=state.FreeEffects;
        return EmuZoneDamage.ProjectDisplayedParameters(stats.Level,stats.Strength,stats.Constitution,stats.Dexterity,
            stats.Intelligence,stats.MentalPower,gear.WcMin,gear.WcMax,gear.Ac,gear.Aim,gear.Evasion,
            gear.MaMin,gear.MaMax,gear.Mr,free.Wc,free.Ac,free.Aim,free.Evasion,free.Ma,free.Mr,
            gear.Grade.HitRateDelta,gear.Grade.BlockRateDelta,state.ParameterLayers.ToCombatLayers(),
            state.AbnormalStates is {Count:>0}?0:state.TbCurse?.TbDelta??0,gear.PassiveEvasion);
    }

    // Zone.c 210395–210402 and 333978–333979: displayed TB is the
    // engagement accessor (including its floor) plus free DEX, not gear TB.
    // Older isolated fixtures lacking class data retain their plain gear values.
    public static int ProjectEvasion(CombatCharacterState state,CharacterEquipmentParameters gear)
    {
        if(state.ClassStats is not {} stats)
        {
            if(state.TbCurse is not null) throw new InvalidDataException("Missing class data for cursed TB");
            return checked(gear.Evasion+gear.PassiveEvasion);
        }
        return checked((int)EmuZoneDamage.EffectiveEvasion(stats.Level,gear.EffectiveClass(stats).Dexterity,gear.Evasion,
            state.FreeEffects.Evasion,state.AbnormalStates is {Count:>0}?0:state.TbCurse?.TbDelta??0,
            1000+gear.Grade.BlockRateDelta,state.ParameterLayers.ToCombatLayers(),gear.PassiveEvasion));
    }

    public static FiestaPacket EncodeEvasionRefresh(int value)
    {
        if(value<0) throw new ArgumentOutOfRangeException(nameof(value));
        var body=new byte[6];
        body[0]=1;body[1]=0x0A;
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(2),value);
        return new FiestaPacket(0x1035,body);
    }

    // Native Cluster::c_compare: emit only changed Total fields. A zero is
    // a real replacement value when the last contribution is removed.
    // The supported plain gear layer cannot modify natural primary stats,
    // free point allocations, current HP/SP, or their maxima.
    public static FiestaPacket? EncodeEquipmentParameterChange(
        CharacterEquipmentParameters before,CharacterEquipmentParameters after,CombatCharacterState? state=null)
    {
        var changes=new List<(byte Flag,int Old,int New)>();
        void Add(byte flag,int oldValue,int newValue)
        {
            if(oldValue!=newValue)changes.Add((flag,oldValue,newValue));
        }
        if(state is {} current)
        {
            // Callers supply raw equipment snapshots for preflight; the
            // permanent passive layer is unchanged across this exchange.
            if(current.EquipmentParameters is {} parameters)
            {
                var permanent=new PermanentPassive(parameters.PassiveIntelligence,parameters.PassiveEvasion);
                before=before.WithPassive(permanent);
                after=after.WithPassive(permanent);
            }
            if(current.ClassStats is {} natural)
            {
                var old=before.EffectiveClass(natural,current.ParameterLayers);var next=after.EffectiveClass(natural,current.ParameterLayers);
                Add(0,old.Strength,next.Strength);Add(1,old.Constitution,next.Constitution);
                Add(2,old.Dexterity,next.Dexterity);Add(3,old.Intelligence,next.Intelligence);
                Add(5,old.MentalPower,next.MentalPower);
            }
            int hpDelta=after.GradeHp-before.GradeHp,spDelta=after.GradeSp-before.GradeSp;
            if(current.ClassStats is {} basis&&current.ParameterLayers.ChangesResourceMaximums)
            {
                var oldMax=before.ResourceMaximums(basis,current.FreeEffects,current.ParameterLayers);
                var nextMax=after.ResourceMaximums(basis,current.FreeEffects,current.ParameterLayers);
                hpDelta=nextMax.Hp-oldMax.Hp;spDelta=nextMax.Sp-oldMax.Sp;
            }
            Add(0x10,current.State.MaxHp,checked(current.State.MaxHp+hpDelta));
            if(current.Spirit is {} sp)Add(0x11,sp.Maximum,checked(sp.Maximum+spDelta));
        }
        int[] oldValues=[before.WcMin,before.WcMax,before.Ac,before.TotalAim,before.Evasion,
            before.MaMin,before.MaMax,before.Mr,before.MagicAim,before.MagicEvasion];
        int[] newValues=[after.WcMin,after.WcMax,after.Ac,after.TotalAim,after.Evasion,
            after.MaMin,after.MaMax,after.Mr,after.MagicAim,after.MagicEvasion];
        if(state is {} frame)
        {
            ProjectDisplayed(frame,before).CopyTo(oldValues,0);
            ProjectDisplayed(frame,after).CopyTo(newValues,0);
        }
        for(int i=0;i<newValues.Length;i++)Add((byte)(6+i),oldValues[i],newValues[i]);
        if(changes.Count==0)return null;
        var body=new byte[1+5*changes.Count];body[0]=(byte)changes.Count;
        int offset=1;
        foreach(var change in changes)
        {
            body[offset]=change.Flag;
            BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(offset+1,4),change.New);
            offset+=5;
        }
        return new FiestaPacket(0x1035,body);
    }

    // Final parameter refresh after the client confirms its initial map load.
    public static IReadOnlyList<FiestaPacket> EncodeInitialRefresh(OwnedCharacter character,
        CombatCharacterState state)
    {
        var parameters = EncodeParameterRefresh(character, state);
        uint hp = (uint)state.State.Hp;
        uint sp = (uint)(state.Spirit?.Current ?? character.StarterKit!.Sp);
        var health = new byte[6];
        BinaryPrimitives.WriteUInt32LittleEndian(health, hp);
        BinaryPrimitives.WriteUInt16LittleEndian(health.AsSpan(4), 1);
        var spirit = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(spirit, sp);
        var packets=new List<FiestaPacket>{parameters,new(0x240E,health),new(0x240F,spirit)};
        if(state.FreeRemaining is byte remain)packets.Add(new(0x105B,new[]{remain}));
        packets.Add(new(0x245F,new byte[4]));
        return packets.AsReadOnly();
    }

    public static bool IsLoadComplete(FiestaPacket packet) =>
        packet.Opcode == 0x1803 && packet.Payload.IsEmpty;
}
