using System.Buffers.Binary;
using FiestaLab.Content;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// Native Zone.c so_charpassivedata (62398–62402): 103E, ushort count,
// then count ushort passive IDs. The native length includes the two-byte opcode.
public static class ZoneStarterSkillsCodec
{
    public static IReadOnlyList<FiestaPacket> Encode(OwnedCharacter character,
        CombatCharacterState state, StarterSkillCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(catalog);
        var kit = character.StarterKit;
        if (kit is null || character.Appearance is null || !character.Appearance.IsValid() ||
            kit.Class != character.Appearance.Class || character.CharacterId <= 0 ||
            character.CharacterId != state.Route.CharacterId ||
            (state.ExperienceBand is null && state.State.Progress.Experience != 0))
            throw new InvalidDataException("Unsupported initial skill projection");

        var skills = state.LearnedPassiveSkills is { } passiveIds
            ? new StarterSkillSet(state.LearnedSkills ?? Array.Empty<ushort>(),passiveIds)
            : catalog.Classify(state.LearnedSkills ?? kit.SkillIds);
        // FiestaLib: 10-byte header, 12-byte skill record.
        var active = new byte[10 + skills.Active.Count * 12];
        active[1] = 3; // one part: start and end
        BinaryPrimitives.WriteUInt16LittleEndian(active.AsSpan(2), (ushort)skills.Active.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(active.AsSpan(4), (uint)character.CharacterId);
        BinaryPrimitives.WriteUInt16LittleEndian(active.AsSpan(8), (ushort)skills.Active.Count);
        for (int i = 0; i < skills.Active.Count; i++)
        {
            int at=10+i*12;
            BinaryPrimitives.WriteUInt16LittleEndian(active.AsSpan(at),skills.Active[i]);
            BinaryPrimitives.WriteUInt16LittleEndian(active.AsSpan(at+6),
                state.Empowerments?.GetValueOrDefault(skills.Active[i])??0);
        }
        // Cooldown and mastery retain the existing projection; empowerment is per learned rank.
        var passive = new byte[2 + skills.Passive.Count * 2];
        BinaryPrimitives.WriteUInt16LittleEndian(passive, (ushort)skills.Passive.Count);
        for (int i = 0; i < skills.Passive.Count; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(passive.AsSpan(2 + i * 2), skills.Passive[i]);
        return Array.AsReadOnly(new[]
        {
            new FiestaPacket(0x103D, active),
            new FiestaPacket(0x103E, passive)
        });
    }
}
