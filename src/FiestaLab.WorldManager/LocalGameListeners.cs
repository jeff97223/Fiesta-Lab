using System.Net;
using System.Net.Sockets;

namespace FiestaLab.WorldManager;

/// <summary>Three local TCP endpoints matching the current laboratory wire routing.
/// Owns listeners only; the session host owns accepted sockets and authentication.
/// Port zero is supported for isolated integration tests.</summary>
public sealed class LocalGameListeners : IDisposable
{
    private readonly TcpListener login;
    private readonly TcpListener world;
    private readonly TcpListener zone;

    public LocalGameListeners(ushort loginPort, ushort worldPort, ushort zonePort)
    {
        login = new TcpListener(IPAddress.Loopback, loginPort);
        world = new TcpListener(IPAddress.Loopback, worldPort);
        zone = new TcpListener(IPAddress.Loopback, zonePort);
        try
        {
            login.Start(1);
            world.Start(1);
            zone.Start(1);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static ushort Port(TcpListener listener) =>
        checked((ushort)((IPEndPoint)listener.LocalEndpoint).Port);

    public ushort LoginPort => Port(login);
    public ushort WorldPort => Port(world);
    public ushort ZonePort => Port(zone);

    internal ValueTask<TcpClient> AcceptLoginAsync(CancellationToken ct) => login.AcceptTcpClientAsync(ct);
    internal ValueTask<TcpClient> AcceptWorldAsync(CancellationToken ct) => world.AcceptTcpClientAsync(ct);
    internal ValueTask<TcpClient> AcceptZoneAsync(CancellationToken ct) => zone.AcceptTcpClientAsync(ct);

    public void Dispose()
    {
        login.Stop();
        world.Stop();
        zone.Stop();
    }
}
