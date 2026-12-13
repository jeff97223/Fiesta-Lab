using System.Buffers.Binary;
using System.Globalization;
using FiestaLab.Content;
using FiestaLab.Core;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// Inspect the actual 1C09 projection, not merely the catalogue. NPCs in P1
// are projected map-wide; distance is geometric, not a claim of line of sight,
// successful client rendering, portal access or successful NPC interaction.
internal static class ZoneSightDiagnostics
{
    internal static void Report(string mapName, PursuitPoint origin, int radius,
        NpcPortalCatalog catalog, IReadOnlyList<FiestaPacket> packets,
        Func<ushort, int?> resolveNpc, Action<string> diagnostic)
    {
        var projected = new Dictionary<int, ushort>();
        int mobs = 0;
        foreach (var packet in packets.Where(p => p.Opcode == 0x1C09))
        {
            var body = packet.Payload.Span;
            for (int i = 0; i < body[0]; i++)
            {
                ushort handle = BinaryPrimitives.ReadUInt16LittleEndian(body[(1 + i * ZoneSightCodec.ElementSize)..]);
                if (resolveNpc(handle) is int row) projected[row] = handle;
                else mobs++;
            }
        }
        var npcs = catalog.Npcs.Where(n => string.Equals(n.Map, mapName, StringComparison.OrdinalIgnoreCase)).ToArray();
        long DistanceSquared(NpcPlacement npc)
        {
            long dx = (long)npc.Position.X - origin.X, dy = (long)npc.Position.Y - origin.Y;
            return dx * dx + dy * dy;
        }
        bool Within(NpcPlacement npc) => DistanceSquared(npc) <= (long)radius * radius;
        WorldLobbyDiagnostic.Report(diagnostic, FormattableString.Invariant(
            $"ZoneSight: event=Initial; map={mapName}; x={origin.X}; y={origin.Y}; radius={radius}; mobsProjected={mobs}; npcsProjected={projected.Count}; npcsWithinRadius={npcs.Count(n => projected.ContainsKey(n.RowId) && Within(n))}; npcsCatalog={npcs.Length}"));
        // Include all resolved ordinary gates (even distant ones), plus the
        // five nearest non-gate NPCs. Do not allocate handles just for a log.
        var gates = catalog.Gates.Where(g => string.Equals(g.Npc.Map, mapName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(g => g.Npc.RowId).ToArray();
        foreach (var gate in gates)
            Entity(gate.Npc, "Gate", gate.Link.ClientMap);
        foreach (var npc in npcs.Where(n => !n.Role.EndsWith("Gate", StringComparison.OrdinalIgnoreCase))
            .OrderBy(DistanceSquared).ThenBy(n => n.RowId).Take(5))
            Entity(npc, "Npc", "-");

        void Entity(NpcPlacement npc, string kind, string destination)
        {
            bool sent = projected.TryGetValue(npc.RowId, out ushort handle);
            string wireHandle = sent ? handle.ToString(CultureInfo.InvariantCulture) : "-";
            WorldLobbyDiagnostic.Report(diagnostic, FormattableString.Invariant(
                $"ZoneSight: event={kind}; map={mapName}; npc={npc.MobName}; argument={npc.Argument}; destination={destination}; x={npc.Position.X}; y={npc.Position.Y}; distance={Math.Sqrt(DistanceSquared(npc)):F1}; withinRadius={(Within(npc) ? "true" : "false")}; projected={(sent ? "true" : "false")}; handle={wireHandle}"));
        }
    }
}
