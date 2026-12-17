using System.Buffers.Binary;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// P1 read-only projections and inert UI requests on an already loaded Zone.
// No item, quest, merchant, NPC, account or admission state is changed here.
internal static class ZoneSecondaryRequests
{
    internal static bool TryRewardInventory(FiestaPacket packet, out IReadOnlyList<FiestaPacket> reply)
    {
        reply = Array.Empty<FiestaPacket>();
        if (packet.Opcode != 0x302C || packet.Payload.Length != 2) return false;
        int page = BinaryPrimitives.ReadUInt16LittleEndian(packet.Payload.Span);
        // Native DB request uses unsigned 16-bit start/end slots, 24 per page.
        // Do not allow the native arithmetic to wrap into an unrelated page.
        if (page * 24 + 23 > ushort.MaxValue) return false;

        // No reward-storage entries exist in P1. Native irs_FillBufferItem
        // initializes count to zero, returns itemarray - count (1 for empty),
        // and so_ply_FillRewardInven uses returned length + 3 (opcode included).
        // Thus 4 bytes including opcode; zero the extra byte deterministically.
        reply = new[] { new FiestaPacket(0x302D, new byte[] { 0, 0 }) };
        return true;
    }

    // A name in the opcode index is not evidence of direction, valid
    // payload or allowed phase. Defer only these reviewed empty Zone requests.
    // Zone.c 230472–230571: inventory sort has no request fields, 304B result.
    // Fiesta.c 128490–128501: client 2027 length 2 including opcode.
    // Zone.c 69627–69775: enter tent is a real state change. No fake success.
    internal static bool IsDeferredGameplayOpcode(ushort opcode) => opcode is 0x304A or 0x2027 or 0x202A;

    internal static IReadOnlyList<FiestaPacket> DeferredResponse(ushort opcode) => opcode switch
    {
        // The sort engine was not started. Do not send 30A8 (native start).
        0x304A => new[]{new FiestaPacket(0x304B,new byte[]{0xAA,0x30})},
        // No tent state in P1. Native unavailable-mode refusal (Zone.c
        // 69670–69675, 69827–69829), not a successful create/fold.
        0x2027 => new[]{new FiestaPacket(0x2028,new byte[]{0x82,0x0A})},
        0x202A => new[]{new FiestaPacket(0x202B,new byte[]{0x82,0x0A})},
        _ => Array.Empty<FiestaPacket>()
    };

    // Only explicitly identified client UI requests with exact native shapes.
    // These are dropped, not acknowledged as completed; no fake data or actions.
    internal static bool IsIgnorable(FiestaPacket packet) => packet.Opcode switch
    {
        0x201C => packet.Payload.Length == 2, // NC_ACT_NPCMENUOPEN_REQ: mobid
        // Recognized but not yet implemented inventory operations. Consume
        // only the native request shape, without acknowledgement or mutation.
        0x301C => packet.Payload.Length == 8, // NC_ITEM_DEPOSIT_REQ: cen
        0x301E => packet.Payload.Length == 8, // NC_ITEM_WITHDRAW_REQ: cen
        0x3020 => packet.Payload.Length == 2, // NC_ITEM_CHARGEDINVENOPEN_REQ: page
        0x3028 => packet.Payload.Length == 1, // NC_ITEM_OPENSTORAGEPAGE_REQ: page
        0x4416 => packet.Payload.Length == 2, // NC_QUEST_READ_REQ: nQuestID
        _ => false
    };
}
