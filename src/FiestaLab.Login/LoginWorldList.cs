using System.Text;
using FiestaLibReloaded.Networking;

namespace FiestaLab.Login;

public sealed record LoginWorld(byte Number, string Name, byte Status);

/// <summary>NA2016 candidate wire layout; no authentication decision or network send.</summary>
public static class LoginWorldList
{
    // Pinata user.ex and both archived Shine user_nc.go/auxiliar.go:
    // count byte, followed by number byte, 16 ASCII bytes, status byte.
    public static FiestaPacket Encode(IReadOnlyList<LoginWorld> worlds, bool refresh = false)
    {
        ArgumentNullException.ThrowIfNull(worlds);
        if (worlds.Count > byte.MaxValue) throw new ArgumentOutOfRangeException(nameof(worlds));
        var payload = new byte[1 + 18 * worlds.Count];
        payload[0] = (byte)worlds.Count;
        var numbers = new HashSet<byte>();
        for (int i = 0; i < worlds.Count; i++)
        {
            var world = worlds[i];
            if (world is null || string.IsNullOrEmpty(world.Name) || world.Name.Length > 16 ||
                world.Name.Any(c => c < 0x20 || c > 0x7e) || world.Status > 10 ||
                !numbers.Add(world.Number))
                throw new ArgumentException("Invalid or duplicate world entry.", nameof(worlds));
            int offset = 1 + 18 * i;
            payload[offset] = world.Number;
            Encoding.ASCII.GetBytes(world.Name.AsSpan(), payload.AsSpan(offset + 1, 16));
            payload[offset + 17] = world.Status;
        }
        return new FiestaPacket(refresh ? (ushort)0x0C1C : (ushort)0x0C0A, payload);
    }
}
