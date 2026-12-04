using System.Net;
using System.Net.Sockets;
using FiestaLibReloaded.Networking;

// Actual TCP sockets on loopback; synthetic payloads only. Not a Fiesta login server.
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
var ct = timeout.Token;
var listener = new TcpListener(IPAddress.Loopback, 0);
listener.Start(1);
int count = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException("FAIL: " + name);
    Console.WriteLine("PASS: " + name);
    count++;
}
bool Equal(FiestaPacket a, FiestaPacket b) =>
    a.Opcode == b.Opcode && a.Payload.Span.SequenceEqual(b.Payload.Span);
try
{
    var port = ((IPEndPoint)listener.LocalEndpoint).Port;
    using var client = new TcpClient(AddressFamily.InterNetwork);
    await client.ConnectAsync(IPAddress.Loopback, port, ct);
    using var accepted = await listener.AcceptTcpClientAsync(ct);
    using var serverStream = accepted.GetStream();
    using var clientStream = client.GetStream();
    using var server = new FiestaConnection(serverStream, NullCipher.Instance);
    using var peer = new FiestaConnection(clientStream, NullCipher.Instance);
    Check(accepted.Connected && client.Connected, "real local TCP connection");
    var shortPacket = new FiestaPacket(0x12AB, new byte[] {1,2,3});
    await peer.WritePacketAsync(shortPacket, ct);
    var received = await server.ReadPacketAsync(ct);
    Check(Equal(shortPacket, received), "short client to server frame");
    await server.WritePacketAsync(received, ct);
    Check(Equal(received, await peer.ReadPacketAsync(ct)), "server to client round trip");
    var extended = new FiestaPacket(0x1234, Enumerable.Range(0,510).Select(i => (byte)(i%251)).ToArray());
    byte[] wire = extended.ToBytes();
    var pending = server.ReadPacketAsync(ct).AsTask();
    await clientStream.WriteAsync(wire.AsMemory(0,1),ct);
    await clientStream.WriteAsync(wire.AsMemory(1,2),ct);
    await clientStream.WriteAsync(wire.AsMemory(3,19),ct);
    await clientStream.WriteAsync(wire.AsMemory(22),ct);
    Check(Equal(extended, await pending), "extended length frame split across writes");
    var both = shortPacket.ToBytes().Concat(extended.ToBytes()).ToArray();
    await clientStream.WriteAsync(both,ct);
    var first = await server.ReadPacketAsync(ct);
    var second = await server.ReadPacketAsync(ct);
    Check(Equal(first,shortPacket) && Equal(second,extended), "two consecutive frames in one write");
    await clientStream.WriteAsync(new byte[]{4,0xAB,0x12,0x42},ct);
    client.Client.Shutdown(SocketShutdown.Send);
    bool rejected = false;
    try { _ = await server.ReadPacketAsync(ct); }
    catch (EndOfStreamException) { rejected = true; }
    Check(rejected, "truncated TCP frame fails closed");
}
finally { listener.Stop(); }
// M026: synthetic directional transform, independent of any game cipher.
using (var wire = new MemoryStream(new byte[] {3,0xAB ^ 0x55,0x12 ^ 0x55,0x42 ^ 0x55}, writable: false))
using (var connection = new FiestaConnection(wire, new DiagnosticCipher(), NullCipher.Instance))
{
    var packet = await connection.ReadPacketAsync(ct);
    Check(packet.Opcode == 0x12AB && packet.Payload.Span.SequenceEqual(new byte[] {0x42}), "inbound transform");
}
using (var wire = new MemoryStream())
using (var connection = new FiestaConnection(wire, new DiagnosticCipher(), NullCipher.Instance))
{
    await connection.WritePacketAsync(new FiestaPacket(0x12AB, new byte[] {0x42}), ct);
    Check(wire.ToArray().SequenceEqual(new byte[] {3,0xAB,0x12,0x42}), "outbound remains independent");
}
Console.WriteLine($"{count} transport checks passed");
if (count != 8) throw new InvalidOperationException("Unexpected check count");

sealed class DiagnosticCipher : IFiestaStreamCipher
{
    public void Transform(Span<byte> data)
    {
        for (int i = 0; i < data.Length; i++) data[i] ^= 0x55;
    }
}
