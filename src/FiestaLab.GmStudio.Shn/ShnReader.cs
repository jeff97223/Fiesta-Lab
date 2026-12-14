using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace FiestaLab.GmStudio.Shn;

// NA2016 framing: CDataReader::Read / Encription; independently observed in
// SHN Editor and Collab. Original files are never opened for writing.
public sealed record ShnColumn(int Position, string Name, uint TypeCode, int Width,
    string Interpretation, ReadOnlyMemory<byte> RawName);

public sealed record ShnCell(ShnColumn Column, ReadOnlyMemory<byte> Raw)
{
    // Match historical catalogue projection: only code 22 was signed.
    // Codes 20/21 also have signed interpretations in SHN Editor / Collab;
    // retain bytes and expose the alternative explicitly rather than altering the catalogue.
    public object Value(Encoding? textEncoding = null, bool signedArrays = false)
    {
        var b = Raw.Span;
        return Column.Interpretation switch
        {
            "text" => DecodeText(b, textEncoding),
            "float32" => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(b)),
            "int32" => BinaryPrimitives.ReadInt32LittleEndian(b),
            "uint8" when signedArrays && Column.TypeCode == 20 => unchecked((sbyte)b[0]),
            "uint16" when signedArrays && Column.TypeCode == 21 => BinaryPrimitives.ReadInt16LittleEndian(b),
            "uint8" => b[0],
            "uint16" => BinaryPrimitives.ReadUInt16LittleEndian(b),
            "uint32" => BinaryPrimitives.ReadUInt32LittleEndian(b),
            _ => Convert.ToHexString(b)
        };
    }

    // Python historical cp1252 projection preserved undefined bytes as C1 controls.
    // Use an explicit mapping to keep that behavior independent of OS/code page.
    internal static string DecodeText(ReadOnlySpan<byte> bytes, Encoding? encoding = null)
    {
        int nul = bytes.IndexOf((byte)0);
        if (nul >= 0) bytes = bytes[..nul];
        if (encoding is not null) return encoding.GetString(bytes);
        const string c1 = "\u20ac\u0081\u201a\u0192\u201e\u2026\u2020\u2021\u02c6\u2030\u0160\u2039\u0152\u008d\u017d\u008f\u0090\u2018\u2019\u201c\u201d\u2022\u2013\u2014\u02dc\u2122\u0161\u203a\u0153\u009d\u017e\u0178";
        var chars = new char[bytes.Length];
        for (int i = 0; i < bytes.Length; i++)
            chars[i] = bytes[i] is >= 0x80 and <= 0x9f ? c1[bytes[i] - 0x80] : (char)bytes[i];
        return new string(chars);
    }
}

public sealed record ShnRow(int Position, int FileOffset, int Length, IReadOnlyList<ShnCell> Cells);
public sealed record ShnTable(string Source, string Sha256, uint Mode, uint DataHeader,
    int DefaultRowLength, ReadOnlyMemory<byte> OriginalHeader,
    IReadOnlyList<ShnColumn> Columns, IReadOnlyList<ShnRow> Rows);

public static class ShnReader
{
    // Explicit resource limits, not format claims. Fail with a useful error rather than OOM.
    public const int DefaultMaxFileBytes = 256 * 1024 * 1024;
    public const long DefaultMaxCells = 10_000_000;
    private const int HeaderSize = 52, CipherOffset = 36, ColumnSize = 56;

    public static ShnTable ReadFile(string path, int maxFileBytes = DefaultMaxFileBytes,
        long maxCells = DefaultMaxCells)
    {
        using var file = File.OpenRead(path);
        if (file.Length < HeaderSize || file.Length > maxFileBytes)
            throw Invalid(path, "file length outside configured limits");
        var bytes = new byte[checked((int)file.Length)];
        file.ReadExactly(bytes);
        if (file.ReadByte() != -1) throw Invalid(path, "file changed while reading");
        return ReadOwned(bytes, path, maxCells);
    }

    public static ShnTable Read(ReadOnlySpan<byte> input, string source = "<memory>",
        int maxFileBytes = DefaultMaxFileBytes, long maxCells = DefaultMaxCells)
    {
        if (input.Length < HeaderSize || input.Length > maxFileBytes)
            throw Invalid(source, "file length outside configured limits");
        return ReadOwned(input.ToArray(), source, maxCells);
    }

    private static ShnTable ReadOwned(byte[] data, string source, long maxCells)
    {
        string sha = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        byte[] originalHeader = data.AsSpan(0, CipherOffset).ToArray();
        uint mode = U32(data, 28);
        if (U32(data, 32) != data.Length) throw Invalid(source, "declared file size mismatch");
        if (mode == 1) Crypt(data.AsSpan(CipherOffset));
        else if (mode != 0) throw Invalid(source, $"unsupported data mode {mode}");
        uint header = U32(data, 36), records = U32(data, 40), defaultLength = U32(data, 44),
            columnCount = U32(data, 48);
        if (columnCount > (data.Length - HeaderSize) / ColumnSize)
            throw Invalid(source, "column descriptors exceed file");
        if (defaultLength is < 2 or > ushort.MaxValue)
            throw Invalid(source, "invalid default row length");
        int p = HeaderSize + checked((int)columnCount * ColumnSize);
        if (records > (data.Length - p) / 2 || records > maxCells ||
            (long)records * columnCount > maxCells)
            throw Invalid(source, "record/cell count exceeds available data or configured limit");

        var columns = new ShnColumn[(int)columnCount];
        long computed = 2;
        for (int i = 0; i < columns.Length; i++)
        {
            int offset = HeaderSize + i * ColumnSize;
            uint type = U32(data, offset + 48), width = U32(data, offset + 52);
            if (width > ushort.MaxValue || (type == 26 && width != 1))
                throw Invalid(source, $"column {i + 1}: invalid width {width}");
            computed += width;
            var rawName = data.AsMemory(offset, 48);
            columns[i] = new ShnColumn(i + 1, ShnCell.DecodeText(rawName.Span), type,
                (int)width, Interpretation(type, (int)width), rawName);
        }
        if (computed != defaultLength) throw Invalid(source, "default row length differs from schema");
        var rows = new ShnRow[(int)records];
        for (int i = 0; i < rows.Length; i++)
        {
            if (data.Length - p < 2) throw Invalid(source, $"row {i + 1}: missing length");
            int length = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(p, 2));
            if (length < 2 || length > data.Length - p)
                throw Invalid(source, $"row {i + 1}: invalid length {length}");
            int end = p + length, cursor = p + 2;
            var cells = new ShnCell[columns.Length];
            foreach (var col in columns)
            {
                int count;
                if (col.TypeCode == 26)
                {
                    int nul = data.AsSpan(cursor, end - cursor).IndexOf((byte)0);
                    if (nul < 0) throw Invalid(source, $"row {i + 1}, column {col.Position}: missing NUL");
                    count = nul + 1;
                }
                else count = col.Width;
                if (count > end - cursor)
                    throw Invalid(source, $"row {i + 1}, column {col.Position}: exceeds row boundary");
                cells[col.Position - 1] = new ShnCell(col, data.AsMemory(cursor, count));
                cursor += count;
            }
            if (cursor != end) throw Invalid(source, $"row {i + 1}: unconsumed bytes");
            rows[i] = new ShnRow(i + 1, p, length, Array.AsReadOnly(cells));
            p = end;
        }
        if (p != data.Length) throw Invalid(source, "trailing bytes after last record");
        return new ShnTable(source, sha, mode, header, (int)defaultLength, originalHeader,
            Array.AsReadOnly(columns), Array.AsReadOnly(rows));
    }

    private static string Interpretation(uint type, int width) => (type, width) switch
    {
        (9 or 10 or 24, _) or (26, 1) => "text",
        (5, 4) => "float32",
        (22, 4) => "int32",
        (1 or 12 or 20, 1) => "uint8",
        (2 or 21, 2) => "uint16",
        (3 or 11, 4) => "uint32",
        _ => "raw-unverified"
    };

    private static uint U32(byte[] data, int p) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p, 4));
    private static InvalidDataException Invalid(string source, string why) => new($"{source}: {why}");

    // Same backwards XOR recurrence in NA2016, SHN Editor and Collab.
    internal static void Crypt(Span<byte> payload)
    {
        byte key = unchecked((byte)payload.Length);
        for (int i = payload.Length - 1; i >= 0; i--)
        {
            payload[i] ^= key;
            key = unchecked((byte)(((i & 15) + 85) ^ (i * 11) ^ key ^ 170));
        }
    }
}
