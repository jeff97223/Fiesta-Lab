using System.Buffers.Binary;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// P1 solo ordinary chat. No command execution, item-link authority, title/Lua
// triggers, custom chat effects or multi-peer broadcast are implemented here.
internal static class ZoneChatTransport
{
    internal static string Handle(FiestaPacket packet, ushort sender,
        out IReadOnlyList<FiestaPacket> reply)
    {
        reply = Array.Empty<FiestaPacket>();
        var body = packet.Payload.Span;
        // PROTO_NC_ACT_CHAT_REQ: itemLinkDataCount, len, content.
        // Native so_Chat appends 0x67 bytes per linked item after text.
        // A bad chat is dropped (not a session/state-changing operation).
        if (packet.Opcode != 0x2001 || body.Length < 2)
            return "DroppedMalformed";
        int links = body[0], length = body[1];
        if (body.Length != 2 + length + links * 0x67)
            return "DroppedMalformed";
        if (length == 0) return "DroppedEmpty";
        // Never run native ampersand commands or accept client-authored links.
        if (body[2] == (byte)'&') return "DroppedCommand";
        if (links != 0) return "DroppedItemLinks";
        var text = body.Slice(2, length);
        if (text.IndexOf((byte)0) >= 0) return "DroppedMalformed";

        // PROTO_NC_ACT_SOMEONECHAT_CMD: link count, sender handle, len,
        // flags (GMColor bit 0 clear, chatwin bit 1 set), default colors, text.
        // Native ordinary local chat includes the sender; P1 has one peer.
        var response = new byte[7 + length];
        BinaryPrimitives.WriteUInt16LittleEndian(response.AsSpan(1), sender);
        response[3] = (byte)length;
        response[4] = 2;
        text.CopyTo(response.AsSpan(7));
        reply = new[] { new FiestaPacket(0x2002, response) };
        return "LocalChatSent";
    }
}
