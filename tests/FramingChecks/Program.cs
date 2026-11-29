using FiestaLibReloaded.Networking;

// Synthetic traffic only. No network or game data. Nonzero exit = regression gate failed.
int passed = 0, failed = 0;
void Check(string name, Action check)
{
    try { check(); Console.WriteLine($"PASS {name}"); passed++; }
    catch (Exception e) { Console.WriteLine($"FAIL {name}: {e.GetType().Name}: {e.Message}"); failed++; }
}
void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
const ushort op = 0x12AB;
FiestaPacket Make(int len) => new(op, Enumerable.Range(0, len - 2).Select(i => (byte)(i % 251)).ToArray());
void Roundtrip(byte[] bytes, FiestaPacket expected)
{
    using var stream = new MemoryStream(bytes);
    using var conn = new FiestaConnection(stream);
    var actual = conn.ReadPacket();
    Require(actual.Opcode == expected.Opcode, "opcode mismatch");
    Require(actual.Payload.Span.SequenceEqual(expected.Payload.Span), "payload mismatch");
    Require(stream.Position == stream.Length, "trailing bytes after frame");
}
foreach (var len in new[] {2, 254, 255, 256, 257, 511, 512, 65535})
{
    Check($"ToBytes -> reader ({len})", () => { var pkt = Make(len); Roundtrip(pkt.ToBytes(), pkt); });
    Check($"Connection -> reader ({len})", () => {
        var pkt = Make(len);
        using var stream = new MemoryStream();
        using var conn = new FiestaConnection(stream);
        conn.WritePacket(pkt);
        Roundtrip(stream.ToArray(), pkt);
    });
}
Check("ToBytes rejects oversized 65536", () => {
    try { _ = Make(65536).ToBytes(); }
    catch (ArgumentException) { return; }
    catch (InvalidDataException) { return; }
    throw new InvalidOperationException("oversized frame accepted");
});
Check("Connection rejects oversized 65536", () => {
    using var stream = new MemoryStream(); using var conn = new FiestaConnection(stream);
    try { conn.WritePacket(Make(65536)); }
    catch (ArgumentException) { Require(stream.Length == 0, "partial write"); return; }
    catch (InvalidDataException) { Require(stream.Length == 0, "partial write"); return; }
    throw new InvalidOperationException("oversized frame accepted");
});
Check("reader rejects truncated payload", () => {
    using var stream = new MemoryStream(new byte[] { 4, 0xAB, 0x12, 0x42 });
    using var conn = new FiestaConnection(stream);
    try { _ = conn.ReadPacket(); }
    catch (EndOfStreamException) { return; }
    catch (InvalidDataException) { return; }
    throw new InvalidOperationException("truncated frame accepted");
});
Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
