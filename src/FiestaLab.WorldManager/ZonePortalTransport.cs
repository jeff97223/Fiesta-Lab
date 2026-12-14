using System.Buffers.Binary;
using System.Text;
using System.Net;
using System.Net.Sockets;
using FiestaLab.Content;
using FiestaLab.Core;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

public sealed record ZonePortalSettings(
    NpcPortalCatalog Catalog, MobCatalog Mobs,
    Func<int, string?> ResolveMapName, Func<string, int?> ResolveMapId,
    Func<int, int, bool> CanReloadOnCurrentZone,
    Func<int, PortalAccessProfile?> Access,
    CrossZoneSettings? CrossZone = null,
    Func<int,(int MapId,PursuitPoint Position)?>? RevivePoint = null,
    NpcMerchantCatalog? Merchants = null,
    Func<int,bool>? CanUseSoulStones = null,
    Func<int,bool>? CanDropItems = null);

// The provider must independently authenticate and authorize the replacement peer for
// the exact account/session and destination route. No address-only or checksum-only fallback.
public sealed record CrossZoneSettings(
    Func<int, IPEndPoint?> ResolveEndpoint,
    Func<WorldSessions.Session, CombatRoute, CancellationToken, ValueTask<FiestaConnection?>> AcceptAuthorizedPeer,
    ZoneDataIntegrity Integrity, StarterSkillCatalog Skills,
    Func<InitialItemCell, byte[]?> Attributes);

public sealed record ZonePortalTransition(CombatRoute Route, FiestaPacket Command, bool Reconnect);

/// <summary>Ordinary registered Gate NPCs only. This initial adapter supports the
/// reference same-Zone reload on an already authenticated connection.
/// Cross-Zone reconnection is available only through the separately configured trusted provider.</summary>
internal sealed class ZonePortalTransport(WorldSessions.Session session, ZonePortalSettings settings)
{
    private sealed record Pending(PortalPrompt Prompt, int Destination, ushort MapIndex, PursuitPoint Origin);
    private Pending? pending;
    internal int? PendingDestination=>pending?.Destination;

    internal bool TryHandle(FiestaPacket packet, out IReadOnlyList<FiestaPacket> reply,
        out ZonePortalTransition? transition)
    {
        reply = Array.Empty<FiestaPacket>();
        transition = null;
        if (session.LoadedMapId is not int source || session.ZonePosition() is not PursuitPoint pos)
            return false;
        if (packet.Opcode == 0x200A)
        {
            if (packet.Payload.Length != 2) return false;
            Cancel();
            if(session.TryOpenMerchant(packet,settings,out reply)) return true;
            ushort handle = BinaryPrimitives.ReadUInt16LittleEndian(packet.Payload.Span);
            int? row = session.ResolveZoneNpc(handle);
            string? sourceName = settings.ResolveMapName(source);
            var gate = settings.Catalog.Gates.SingleOrDefault(g => g.Npc.RowId == row &&
                string.Equals(g.Npc.Map, sourceName, StringComparison.OrdinalIgnoreCase));
            if (gate is null || settings.ResolveMapId(gate.Link.ServerMap) is not int dest ||
                !CanRoute(source, dest)) return true;
            var map = settings.Catalog.Maps.SingleOrDefault(m =>
                string.Equals(m.MapName, gate.Link.ClientMap, StringComparison.OrdinalIgnoreCase));
            if (map is null || map.Id is < 0 or > ushort.MaxValue) return true;
            string title = "Do you want to move to " + map.Name + " field?";
            if (title.Length > 127 || title.Any(c => c > 127) || pos.X < 0 || pos.Y < 0) return true;
            var request = session.BeginZonePortal(gate.Npc.RowId, settings.Access);
            if (request.Outcome != Outcome.Ok || request.Prompt is not PortalPrompt prompt) return true;
            pending = new(prompt, dest, (ushort)map.Id, pos);
            var body = new byte[142 + 66];
            Encoding.ASCII.GetBytes(title).CopyTo(body, 0);
            BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(129), handle);
            BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(131), (uint)pos.X);
            BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(135), (uint)pos.Y);
            BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(139), 1000);
            body[141] = 2;
            Encoding.ASCII.GetBytes("Yes").CopyTo(body, 143);
            body[175] = 1;
            Encoding.ASCII.GetBytes("No").CopyTo(body, 176);
            reply = new[] { new FiestaPacket(0x3C01, body) };
            return true;
        }

        if (packet.Opcode != 0x3C02 || packet.Payload.Length != 1) return false;
        var open = pending;
        pending = null;
        if (open is null) return true;
        long dx = (long)pos.X - open.Origin.X, dy = (long)pos.Y - open.Origin.Y;
        bool local = settings.CanReloadOnCurrentZone(source, open.Destination);
        var endpoint = local ? null : ResolveEndpoint(open.Destination);
        bool accept = packet.Payload.Span[0] == 0 && dx * dx + dy * dy <= 1_000_000 &&
            (local || endpoint is not null);
        var result = session.ConfirmZonePortal(open.Prompt, accept, settings.Access, out var next);
        if (!accept || result != Outcome.Ok || next is not CombatRoute route) return true;
        if (route.MapId != open.Destination || session.ArrivalPosition(route) is not PursuitPoint arrival ||
            arrival.X < 0 || arrival.Y < 0)
            throw new InvalidDataException("Inconsistent registered gate destination.");
        var link = new byte[local ? 10 : 30];
        BinaryPrimitives.WriteUInt16LittleEndian(link, open.MapIndex);
        BinaryPrimitives.WriteUInt32LittleEndian(link.AsSpan(2), (uint)arrival.X);
        BinaryPrimitives.WriteUInt32LittleEndian(link.AsSpan(6), (uint)arrival.Y);
        if (!local)
        {
            var address = ZoneEntryCodec.SelectionAck(endpoint!.Address, (ushort)endpoint.Port);
            address.Payload.Span.CopyTo(link.AsSpan(10,18));
            BinaryPrimitives.WriteUInt16LittleEndian(link.AsSpan(28), session.Handle);
        }
        transition = new(route, new FiestaPacket(local ? (ushort)0x1809 : (ushort)0x180A, link), !local);
        return true;
    }

    private bool CanRoute(int source, int destination) =>
        settings.CanReloadOnCurrentZone(source, destination) || ResolveEndpoint(destination) is not null;

    private IPEndPoint? ResolveEndpoint(int destination)
    {
        var endpoint = settings.CrossZone?.ResolveEndpoint(destination);
        return endpoint is not null && endpoint.AddressFamily == AddressFamily.InterNetwork &&
            endpoint.Port is > 0 and <= ushort.MaxValue &&
            !endpoint.Address.Equals(IPAddress.Any) && !endpoint.Address.Equals(IPAddress.Broadcast)
            ? endpoint : null;
    }

    internal void Cancel()
    {
        if (pending is not Pending open) return;
        pending = null;
        _ = session.ConfirmZonePortal(open.Prompt, false, settings.Access, out _);
    }
}
