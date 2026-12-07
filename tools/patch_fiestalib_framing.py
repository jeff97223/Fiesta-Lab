"""M009: apply a minimal, version-locked patch to the public Apache-2.0 source.
Original author: IkaronClaude (FiestaLib-Reloaded). Changes: Fiesta Lab.
No game files, network connections, or third-party executables are used here.
"""
from pathlib import Path
import subprocess

root = Path(".upstream/FiestaLib-Reloaded")
src = root / "src/FiestaLibReloaded.Networking"
revision = "06f1fe8a553d9d3d75f4e8233ad5ba1cc85c98ca"
assert subprocess.check_output(["git", "-C", str(root), "rev-parse", "HEAD"], text=True).strip() == revision
def replace_once(text, old, new):
    if text.count(old) != 1:
        raise RuntimeError(f"Patch context not unique: {old!r}")
    return text.replace(old, new, 1)

packet = src / "FiestaPacket.cs"
connection = src / "FiestaConnection.cs"
expected = {packet: "e4187a1f513f8acd97bcb6111355324aa2c6aa9b", connection: "0e51d238e4154147e09ce0d456fe1e88df7fe53b"}
for path, sha in expected.items():
    actual = subprocess.check_output(["git", "hash-object", str(path)], text=True).strip()
    if actual != sha:
        raise RuntimeError(f"Unexpected input blob: {path}: {actual}")

p = packet.read_text(encoding="utf-8")
c = connection.read_text(encoding="utf-8")
p = replace_once(p, "        var opcodeAndPayloadLen = 2 + Payload.Length;", """        if (Payload.Length > ushort.MaxValue - 2)
            throw new ArgumentOutOfRangeException(nameof(Payload), "Packet body exceeds 65535 bytes");
        var opcodeAndPayloadLen = 2 + Payload.Length;""")
p = replace_once(p, "if (opcodeAndPayloadLen < 255)", "if (opcodeAndPayloadLen <= 255)")
p = replace_once(p, """            ms.WriteByte((byte)(opcodeAndPayloadLen >> 8));
            ms.WriteByte((byte)(opcodeAndPayloadLen & 0xFF));""", """            ms.WriteByte((byte)(opcodeAndPayloadLen & 0xFF));
            ms.WriteByte((byte)(opcodeAndPayloadLen >> 8));""")
c = replace_once(c, "        var opcodeAndPayloadLen = 2 + packet.Payload.Length;", """        if (packet.Payload.Length > ushort.MaxValue - 2)
            throw new ArgumentOutOfRangeException(nameof(packet), "Packet body exceeds 65535 bytes");
        var opcodeAndPayloadLen = 2 + packet.Payload.Length;""")
# M026: independently select RX/TX transforms without changing the existing constructor.
# The historical client handshake is plaintext server-to-client, with an observed
# XOR transform on the first client-to-server packet. Other packets remain unverified.
c = replace_once(c, "    private readonly IFiestaStreamCipher _cipher;", """    private readonly IFiestaStreamCipher _receiveCipher;
    private readonly IFiestaStreamCipher _sendCipher;""")
c = replace_once(c, "        _cipher = cipher ?? NullCipher.Instance;", """        _receiveCipher = cipher ?? NullCipher.Instance;
        _sendCipher = _receiveCipher;""")
c = replace_once(c, """    /// <summary>
    /// Read a single packet from the stream (blocking).""", """    // Explicit direction-specific transforms for protocols with asymmetric framing.
    public FiestaConnection(Stream stream, IFiestaStreamCipher receiveCipher, IFiestaStreamCipher sendCipher)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
        _receiveCipher = receiveCipher ?? throw new ArgumentNullException(nameof(receiveCipher));
        _sendCipher = sendCipher ?? throw new ArgumentNullException(nameof(sendCipher));
    }

    /// <summary>
    /// Read a single packet from the stream (blocking).""")
old_transform = "        _cipher.Transform(frameData);"
if c.count(old_transform) != 3:
    raise RuntimeError("Unexpected cipher call sites")
c = c.replace(old_transform, "        _receiveCipher.Transform(frameData);", 2)
c = replace_once(c, old_transform, "        _sendCipher.Transform(frameData);")

# All source and context checks complete before any write.
packet.write_text(p, encoding="utf-8", newline="\n")
connection.write_text(c, encoding="utf-8", newline="\n")
subprocess.run(["git", "-C", str(root), "diff", "--check"], check=True)
subprocess.run(["git", "-C", str(root), "diff", "--stat"], check=True)
print("Applied M009 framing fix to pinned source")
