using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FiestaLab.GmStudio.Shn;

var json = new JsonSerializerOptions { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };
try
{
    if (args.Length == 0 || args[0] == "self-test")
    {
        RunChecks();
        return 0;
    }
    if (args.Length < 2 || args[0] is not ("inspect" or "dump"))
        throw new ArgumentException("Usage: self-test | inspect file.shn | dump file.shn [encoding]");
    Encoding? encoding = null;
    if (args.Length == 3)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        encoding = Encoding.GetEncoding(args[2], EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }
    else if (args.Length != 2) throw new ArgumentException("Unexpected arguments");
    var table = ShnReader.ReadFile(args[1]);
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        table.Source, table.Sha256, table.Mode, table.DataHeader, table.DefaultRowLength,
        Records = table.Rows.Count,
        Columns = table.Columns.Select(c => new { c.Position, c.Name, c.TypeCode, c.Width, c.Interpretation }),
        UnverifiedColumns = table.Columns.Count(c => c.Interpretation == "raw-unverified")
    }, json));
    if (args[0] == "dump")
        foreach (var row in table.Rows)
            Console.WriteLine(JsonSerializer.Serialize(row.Cells.Select(c => c.Value(encoding) is float f ? (object)(double)f : c.Value(encoding)).ToArray(), json));
    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

static void RunChecks()
{
    int passed = 0;
    void Check(bool success, string name)
    {
        if (!success) throw new Exception($"FAILED: {name}");
        passed++;
    }
    void Reject(byte[] b, string name)
    {
        try { _ = ShnReader.Read(b); }
        catch (InvalidDataException) { passed++; return; }
        throw new Exception($"FAILED: {name} accepted");
    }

    // Fixture is independently assembled; column names intentionally duplicate.
    byte[] plain = Fixture();
    byte[] snapshot = plain.ToArray();
    var t = ShnReader.Read(plain);
    Check(plain.SequenceEqual(snapshot), "input unchanged");
    Check(t.Mode == 0 && t.Rows.Count == 1 && t.Columns.Count == 7, "plain mode and shape");
    Check(t.Columns[0].Name == t.Columns[1].Name && t.Columns[1].Position == 2, "duplicate names retained");
    var c = t.Rows[0].Cells;
    Check(c[0].Value() is ushort id && id == 1250, "ID");
    Check(c[1].Value() is string text && text == "ShortBow", "fixed text");
    Check(c[2].Value() is string variable && variable == "A\u2019B", "variable string cp1252");
    Check(c[3].Value() is int signed && signed == -10, "signed int32");
    Check(c[4].Value() is byte historical && historical == 255, "historical unsigned");
    Check(c[4].Value(signedArrays: true) is sbyte alt && alt == -1, "alternative signed");
    Check(c[5].Value() is string unknown && unknown == "AABBCC" &&
        c[5].Column.Interpretation == "raw-unverified", "unknown raw");
    Check(c[6].Value() is float fl && fl == 1.5f, "float");
    Check(c[2].Raw.Span.SequenceEqual(new byte[] { 65, 0x92, 66, 0 }), "raw variable bytes");
    Check(t.Columns[2].Name == "" && t.Columns[2].RawName.Length == 48, "blank name");
    var encrypted = plain.ToArray();
    Set32(encrypted, 28, 1);
    // Reference recurrence written independently of production helper.
    int key = (encrypted.Length - 36) % 256;
    for (int p = encrypted.Length - 1; p >= 36; p--)
    {
        encrypted[p] = (byte)(encrypted[p] ^ key);
        int i = p - 36;
        key = ((i % 16 + 85) ^ (i * 11) ^ key ^ 170) % 256;
    }
    var enc = ShnReader.Read(encrypted);
    Check(enc.Mode == 1 && enc.Rows[0].Cells.Select(x => x.Value()).SequenceEqual(c.Select(x => x.Value())), "encrypted mode");
    Check(enc.Sha256 != t.Sha256, "hash original encrypted bytes");
    byte[] bad = plain.ToArray(); Set32(bad, 28, 2); Reject(bad, "unknown mode");
    bad = plain.ToArray(); Set32(bad, 32, 0); Reject(bad, "file length mismatch");
    bad = plain.ToArray(); Set32(bad, 48, uint.MaxValue); Reject(bad, "column count");
    bad = plain.ToArray(); Set32(bad, 40, uint.MaxValue); Reject(bad, "record count");
    bad = plain.ToArray(); Set32(bad, 44, 2); Reject(bad, "schema length");
    bad = plain.ToArray(); bad[52 + 7 * 56] = 1; Reject(bad, "row too short");
    bad = plain[..^1]; Set32(bad, 32, (uint)bad.Length); Reject(bad, "truncated row");
    bad = plain.Concat(new byte[] { 1 }).ToArray(); Set32(bad, 32, (uint)bad.Length); Reject(bad, "trailing bytes");
    // Make variable field lack a terminator within the row.
    bad = plain.ToArray(); int start = 52 + 7 * 56 + 2 + 2 + 12;
    Array.Fill(bad, (byte)0x41, start, bad.Length - start); Reject(bad, "unterminated string");
    try { _ = ShnReader.Read(plain, maxCells: 1); throw new Exception("FAILED: cell limit"); }
    catch (InvalidDataException) { passed++; }
    Console.WriteLine($"PASS {passed} synthetic SHN checks");
}

static void Set32(byte[] bytes, int p, uint v) =>
    BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(p, 4), v);

static byte[] Fixture()
{
    var columns = new (string Name, uint Type, uint Width)[]
    {
        ("Same", 2, 2), ("Same", 9, 12), ("", 26, 1), ("Signed", 22, 4),
        ("ByteArray", 20, 1), ("Unknown", 28, 3), ("Float", 5, 4)
    };
    using var stream = new MemoryStream();
    using var w = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
    w.Write(new byte[36]);
    w.Write(0u); w.Write(1u); w.Write(2u + columns.Aggregate(0u, (s, x) => s + x.Width));
    w.Write((uint)columns.Length);
    foreach (var col in columns)
    {
        byte[] name = new byte[48]; Encoding.ASCII.GetBytes(col.Name).CopyTo(name, 0);
        w.Write(name); w.Write(col.Type); w.Write(col.Width);
    }
    w.Write((ushort)(2 + 2 + 12 + 4 + 4 + 1 + 3 + 4));
    w.Write((ushort)1250);
    var fixedText = new byte[12]; Encoding.ASCII.GetBytes("ShortBow").CopyTo(fixedText, 0); w.Write(fixedText);
    w.Write(new byte[] { 65, 0x92, 66, 0 }); w.Write(-10); w.Write((byte)255);
    w.Write(new byte[] { 0xaa, 0xbb, 0xcc }); w.Write(1.5f);
    w.Flush();
    byte[] result = stream.ToArray(); Set32(result, 32, (uint)result.Length); return result;
}
