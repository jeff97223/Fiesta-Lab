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

    internal static FiestaPacket? Reply(OwnedCharacter character, FiestaPacket request)
    {
        if (!request.Payload.IsEmpty) return null;
        return request.Opcode switch
        {
            0x7001 => EncodeDefaultOption(0x700F),
            0x7004 => EncodeDefaultOption(0x7005),
            0x700C => EncodeDefaultOption(0x700D),
            0x7C06 => EncodePrisonInfo(character),
            _ => null
        };
    }
}

// One World reader during initial loading; no simulation access or Zone admission.
internal static class WorldLoadingTransport
{
    internal static async Task RunAsync(FiestaConnection world, OwnedCharacter character,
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
                FiestaPacket? response;
                if (!WorldCharacterOptions.TryHeartbeat(packet, out response))
                {
                    response = WorldCharacterOptions.Reply(character, packet);
                    if (response is null)
                        throw new InvalidDataException("Unexpected World loading request");
                }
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
