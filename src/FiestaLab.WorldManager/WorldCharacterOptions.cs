using System.Buffers.Binary;
using System.Text;
using FiestaLab.Content;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// Local character options; selection and subsequent reads share the same defaults.
public static class WorldCharacterOptions
{
    internal static FiestaPacket EncodeDefaultOption(ushort opcode)
    {
        int length = opcode switch
        {
            0x7005 => 25, 0x700D => 393, 0x700F => 309,
            0x7032 or 0x7033 or 0x7034 => 2,
            _ => throw new ArgumentOutOfRangeException(nameof(opcode))
        };
        var body = new byte[length];
        if (opcode is 0x7005 or 0x700D) body[0] = 1;
        return new FiestaPacket(opcode, body);
    }

    public static FiestaPacket EncodePrisonInfo(OwnedCharacter character)
    {
        ArgumentNullException.ThrowIfNull(character);
        if (character.Prison is not { } prison)
            return new FiestaPacket(0x7C07, new byte[]{0xB1,0x0D,0,0});
        if (!prison.IsValid()) throw new InvalidDataException("Invalid persisted prison status");
        var body = new byte[84];
        BinaryPrimitives.WriteUInt16LittleEndian(body, 0x0DB0);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2), prison.Minutes);
        Encoding.ASCII.GetBytes(prison.Reason.AsSpan(), body.AsSpan(4,16));
        Encoding.ASCII.GetBytes(prison.Remark.AsSpan(), body.AsSpan(20,64));
        return new FiestaPacket(0x7C07, body);
    }

    // Native NC_MISC_HEARTBEAT_REQ/ACK are distinct, empty-body packets.
    // An ACK is consumed without producing another ACK.
    internal static bool TryHeartbeat(FiestaPacket packet, out FiestaPacket? response)
    {
        response = null;
        if (!packet.Payload.IsEmpty) return false;
        if (packet.Opcode == 0x0805) return true;
        if (packet.Opcode != 0x0804) return false;
        response = new FiestaPacket(0x0805, Array.Empty<byte>());
        return true;
    }

    // Legacy SET_*_CMD bodies are fixed-length opaque preferences.
    // Native handlers forward to CharDB without a client ACK. P1 has no
    // persisted preference store: consume only the verified shapes, never
    // invent an ACK or apply a write to an unrelated character in the lobby.
    public static bool IsLegacyWrite(FiestaPacket packet) => packet.Opcode switch
    {
        0x7010 => packet.Payload.Length == 1024, // SHORTCUTDATA
        0x7011 => packet.Payload.Length == 24,   // SHORTCUTSIZE
        0x7012 => packet.Payload.Length == 60,   // VIDEO
        0x7013 => packet.Payload.Length == 1,    // SOUND
        0x7014 => packet.Payload.Length == 64,   // GAME
        0x7015 => packet.Payload.Length == 392,  // WINDOWPOS
        0x7016 => packet.Payload.Length == 308,  // KEYMAPPING
        _ => false
    };

    internal static bool TryReply(OwnedCharacter character, WorldKqRefresh kq, FiestaPacket request,
        out FiestaPacket? response)
    {
        if (TryHeartbeat(request, out response) || IsLegacyWrite(request) || kq.TryHandle(request, out response))
            return true;
        response = Reply(character, request);
        return response is not null;
    }

    // Only structurally verified secondary preferences may be consumed without
    // persistence. Unknown gameplay commands and malformed bodies still fail.
    internal static void DiagnoseGameplay(FiestaPacket packet,Action<string>? diagnostic)
    {
        if(IsLegacyWrite(packet))
        {
            diagnostic?.Invoke($"WorldGameplay: event=OptionWriteConsumed; opcode=0x{packet.Opcode:X4}; length={packet.Payload.Length}; persisted=false");
            diagnostic?.Invoke($"WorldGameplay: event=UnsupportedWorldPacketIgnored; opcode=0x{packet.Opcode:X4}; length={packet.Payload.Length}; reason=LegacyPreferenceNotPersisted");
        }
        else if(packet.Opcode==0x541D)
            diagnostic?.Invoke("WorldGameplay: event=FriendPointAck; count=0");
    }

    internal static FiestaPacket? Reply(OwnedCharacter character, FiestaPacket request)
    {
        if (!request.Payload.IsEmpty) return null;
        return request.Opcode switch
        {
            0x7001 => EncodeDefaultOption(0x700F),
            0x7004 => EncodeDefaultOption(0x7005),
            0x700C => EncodeDefaultOption(0x700D),
            0x7C06 => EncodePrisonInfo(character),
            // NC_FRIEND_POINT_REQ: the friend-point economy is not implemented.
            // New local characters have no earned balance; no award or spend path.
            0x541D => new FiestaPacket(0x541E,new byte[2]),
            _ => null
        };
    }
}

// P1: no active KQ schedules or membership system. Native refresh sends the
// server clock once, then only non-empty list deltas. An empty schedule has
// no deltas; do not fabricate an empty ADD_ACK or send the clock repeatedly.
// This state belongs to one World session and survives the reader handoff.
internal sealed class WorldKqRefresh
{
    private bool timeSent;

    internal bool TryHandle(FiestaPacket request, out FiestaPacket? response)
    {
        response = null;
        if (request.Opcode != 0x581B || !request.Payload.IsEmpty) return false;
        if (timeSent) return true;

        // PROTO_NC_KQ_LIST_TIME_ACK: signed time32 and nine signed tm fields.
        var instant = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var local = instant.LocalDateTime;
        int[] fields =
        {
            checked((int)instant.ToUnixTimeSeconds()),
            local.Second, local.Minute, local.Hour, local.Day,
            local.Month - 1, local.Year - 1900, (int)local.DayOfWeek,
            local.DayOfYear - 1, TimeZoneInfo.Local.IsDaylightSavingTime(instant) ? 1 : 0
        };
        var body = new byte[40];
        for (int i = 0; i < fields.Length; i++)
            BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(i * 4), fields[i]);
        response = new FiestaPacket(0x581C, body);
        timeSent = true;
        return true;
    }
}

// One World reader during initial loading; no simulation access or Zone admission.
internal static class WorldLoadingTransport
{
    internal static async Task RunAsync(FiestaConnection world, OwnedCharacter character, WorldKqRefresh kq,
        CancellationToken stop, CancellationToken lifetime, Action abort, Action<string> diagnostic)
    {
        try
        {
            for (int count = 0; count < 64; count++)
            {
                if (stop.IsCancellationRequested) return;
                FiestaPacket packet;
                try { packet = await world.ReadPacketAsync(stop); }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
                diagnostic($"WorldLoading: event=PacketReceived; opcode=0x{packet.Opcode:X4}; length={packet.Payload.Length}");
                if (!WorldCharacterOptions.TryReply(character, kq, packet, out var response))
                    throw new InvalidDataException("Unexpected World loading request");
                if (WorldCharacterOptions.IsLegacyWrite(packet))
                    diagnostic($"WorldLoading: event=OptionWriteConsumed; opcode=0x{packet.Opcode:X4}; length={packet.Payload.Length}; persisted=false");
                if (response is null) continue;
                // Finish any response already started before relinquishing the socket.
                using var writeDeadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
                writeDeadline.CancelAfter(TimeSpan.FromSeconds(5));
                await world.WritePacketAsync(response, writeDeadline.Token);
            }
            if (!stop.IsCancellationRequested)
                throw new InvalidDataException("World loading request limit exceeded");
        }
        catch
        {
            abort();
            throw;
        }
    }
}
