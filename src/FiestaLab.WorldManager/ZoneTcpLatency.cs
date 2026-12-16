using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using FiestaLab.Content;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// Windows TCP_INFO_v0, SIO_TCP_INFO (_WSAIORW(IOC_VENDOR,39)).
// https://learn.microsoft.com/windows/win32/api/mstcpip/ns-mstcpip-tcp_info_v0
// No probe packets, no reliance on a heartbeat ACK's ambiguous correlation,
// no access to the provider's handshake. The admitted socket is sampled only.
public static class ZoneTcpLatency
{
    private const int TcpInfo=unchecked((int)0xD8000027);
    private sealed class Source(Socket socket)
    {
        public readonly Socket Socket=socket;
        public long? LastQuery;
    }
    private static readonly ConditionalWeakTable<FiestaConnection,Source> Sources=new();
    internal static void Attach(FiestaConnection connection,Socket socket)
    {
        if(OperatingSystem.IsWindows())Sources.GetValue(connection,_=>new(socket));
    }

    public static MovementLatency? DecodeWindowsV0(ReadOnlySpan<byte> info)
    {
        // TCPSTATE, MSS, 64-bit lifetime, BOOLEAN timestamps + alignment,
        // then the two ULONG RTT fields at offsets 20 and 24.
        if(info.Length<28)return null;
        uint rtt=BinaryPrimitives.ReadUInt32LittleEndian(info[20..]);
        uint min=BinaryPrimitives.ReadUInt32LittleEndian(info[24..]);
        if(rtt==0||rtt>60_000_000||min>60_000_000)return null;
        return new((int)rtt,(int)Math.Min(min==0?rtt:min,rtt));
    }

    internal static MovementLatency? Sample(FiestaConnection connection)
    {
        if(!OperatingSystem.IsWindows()||!Sources.TryGetValue(connection,out var source))return null;
        long now=Stopwatch.GetTimestamp();
        if(source.LastQuery is long last&&Stopwatch.GetElapsedTime(last,now)<TimeSpan.FromSeconds(1))return null;
        source.LastQuery=now;
        try
        {
            byte[] output=new byte[128];
            int length=source.Socket.IOControl(TcpInfo,new byte[4],output);
            return length is >=28 and <=128?DecodeWindowsV0(output.AsSpan(0,length)):null;
        }
        catch(SocketException){return null;}
        catch(ObjectDisposedException){return null;}
        catch(NotSupportedException){return null;}
    }
}
