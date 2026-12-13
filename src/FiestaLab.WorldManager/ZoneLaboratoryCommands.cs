using System.Globalization;
using System.Text;
using FiestaLab.Core;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// Explicit trusted-host opt-in for one already authenticated laboratory account.
// No general GM mode, command execution, client-selected permissions or item links.
internal static class ZoneLaboratoryCommands
{
    internal static string? TryHandle(FiestaPacket packet, WorldSessions.Session session,
        long? authorizedAccountId, ZoneInventorySettings? inventory, ZonePortalSettings? portals,
        out IReadOnlyList<FiestaPacket> reply, out ZonePortalTransition? transition)
    {
        reply = Array.Empty<FiestaPacket>();
        transition = null;
        var body = packet.Payload.Span;
        if (packet.Opcode != 0x2001 || body.Length < 3 || body[0] != 0 ||
            body[1] != body.Length - 2 || body[2] != (byte)'&') return null;
        foreach (byte value in body[2..])
            if (value is < 0x20 or > 0x7e) return null;
        string[] words = Encoding.ASCII.GetString(body[2..]).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return null;
        bool make = words[0].Equals("&makeitem", StringComparison.OrdinalIgnoreCase);
        bool link = words[0].Equals("&linkto", StringComparison.OrdinalIgnoreCase);
        if (!make && !link) return null;
        if (!session.IsZoneLoaded || authorizedAccountId != session.AccountId)
            return "LaboratoryCommandDenied";

        if (make)
        {
            int count = 1;
            if (inventory is null || words.Length is < 2 or > 3 ||
                !ushort.TryParse(words[1], NumberStyles.None, CultureInfo.InvariantCulture, out ushort itemId) ||
                (words.Length == 3 && !int.TryParse(words[2], NumberStyles.None, CultureInfo.InvariantCulture, out count)))
                return "LaboratoryCommandRejected";
            return session.TryLaboratoryItem(itemId, count, inventory, out reply)
                ? "LaboratoryItemGranted" : "LaboratoryCommandRejected";
        }
        if (portals is null || words.Length != 4 ||
            !int.TryParse(words[2], NumberStyles.None, CultureInfo.InvariantCulture, out int x) ||
            !int.TryParse(words[3], NumberStyles.None, CultureInfo.InvariantCulture, out int y))
            return "LaboratoryCommandRejected";
        return session.TryLaboratoryLink(words[1], new PursuitPoint(x, y), portals, out transition)
            ? "LaboratoryLinkStarted" : "LaboratoryCommandRejected";
    }
}
