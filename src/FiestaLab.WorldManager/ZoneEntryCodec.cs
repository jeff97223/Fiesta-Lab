using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

public sealed record ZoneLoginRequest(ushort WorldHandle, string CharacterName, ReadOnlyMemory<byte> Checksums);

// Wire codec only; parsing is not authentication or permission to enter the map.
public static class ZoneEntryCodec
{
    public const int ChecksumCount = 49;
    public const int ChecksumBytes = ChecksumCount * 32;

    public static bool TryReadSelection(FiestaPacket packet, out byte slot)
    {
        slot = 0;
        if (packet.Opcode != 0x1001 || packet.Payload.Length != 1 || packet.Payload.Span[0] > 5)
            return false;
        slot = packet.Payload.Span[0];
        return true;
    }

    // Endpoint supplied by the trusted server's map routing configuration.
    public static FiestaPacket SelectionAck(IPAddress zoneAddress, ushort zonePort)
    {
        ArgumentNullException.ThrowIfNull(zoneAddress);
        if (zoneAddress.AddressFamily != AddressFamily.InterNetwork || zonePort == 0 ||
            zoneAddress.Equals(IPAddress.Any) || zoneAddress.Equals(IPAddress.Broadcast))
            throw new ArgumentException("Expected a concrete IPv4 Zone endpoint");
        var data = new byte[18];
        Encoding.ASCII.GetBytes(zoneAddress.ToString().AsSpan(), data.AsSpan(0, 16));
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(16), zonePort);
        return new FiestaPacket(0x1003, data);
    }

    public static bool TryReadMapLogin(FiestaPacket packet, out ZoneLoginRequest? request)
    {
        request = null;
        if (packet.Opcode != 0x1801 || packet.Payload.Length != 22 + ChecksumBytes)
            return false;
        var body = packet.Payload.Span;
        ushort handle = BinaryPrimitives.ReadUInt16LittleEndian(body);
        var name = body.Slice(2, 20);
        int end = name.IndexOf((byte)0);
        if (end < 0) end = name.Length;
        if (handle == 0 || end is < 1 or > 16) return false; // current local roster policy
        for (int i = 0; i < end; i++)
            if (!char.IsAsciiLetterOrDigit((char)name[i])) return false;
        for (int i = end; i < name.Length; i++)
            if (name[i] != 0) return false;
        var checksums = body[22..];
        foreach (byte value in checksums)
            if (!IsLowerHex(value)) return false;
        request = new ZoneLoginRequest(handle, Encoding.ASCII.GetString(name[..end]), checksums.ToArray());
        return true;
    }

    internal static bool IsLowerHex(byte value) =>
        value is >= (byte)'0' and <= (byte)'9' or >= (byte)'a' and <= (byte)'f';
}
