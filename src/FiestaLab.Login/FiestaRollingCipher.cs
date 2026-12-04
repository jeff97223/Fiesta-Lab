using FiestaLibReloaded.Networking;

namespace FiestaLab.Login;

/// <summary>Stateful legacy Fiesta transport transform, one instance per connection direction.
/// The externally supplied protocol table is version-specific. This is not a security or authentication provider.</summary>
public sealed class FiestaRollingCipher : IFiestaStreamCipher
{
    public const int TableSize = 499;
    private readonly byte[] table;
    private int position;

    public FiestaRollingCipher(ReadOnlySpan<byte> protocolTable, ushort seed)
    {
        if (protocolTable.Length != TableSize)
            throw new ArgumentException("Expected a 499-byte protocol table.", nameof(protocolTable));
        if (seed >= TableSize)
            throw new ArgumentOutOfRangeException(nameof(seed));
        table = protocolTable.ToArray();
        position = seed;
    }

    public void Transform(Span<byte> data)
    {
        for (int i = 0; i < data.Length; i++)
        {
            data[i] ^= table[position];
            position++;
            if (position == TableSize) position = 0;
        }
    }
}
