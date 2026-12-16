using System.Globalization;
using System.Text;
using FiestaLab.Core;
using FiestaLibReloaded.Networking;

namespace FiestaLab.WorldManager;

// Explicit trusted-host opt-in for one already authenticated laboratory account.
// No general GM mode, command execution, client-selected permissions or item links.
internal static class ZoneLaboratoryCommands
{
    internal static int? TransferDestination(FiestaPacket packet,WorldSessions.Session session,long? authorized,ZonePortalSettings? portals)
    {
        if(portals is null||authorized!=session.AccountId||packet.Opcode!=0x2001)return null;
        var body=packet.Payload.Span;
        if(body.Length<3||body[0]!=0||body[1]!=body.Length-2||body[2]!=(byte)'&')return null;
        string[] words=Encoding.ASCII.GetString(body[2..]).Split(' ',StringSplitOptions.RemoveEmptyEntries);
        return words.Length==4&&words[0].Equals("&linkto",StringComparison.OrdinalIgnoreCase)?portals.ResolveMapId(words[1]):null;
    }

    internal static string? TryHandle(FiestaPacket packet, WorldSessions.Session session,
        long? authorizedAccountId, ZoneInventorySettings? inventory, ZonePortalSettings? portals,
        out IReadOnlyList<FiestaPacket> reply, out ZonePortalTransition? transition,Action<string>? mark=null)
    {
        reply = Array.Empty<FiestaPacket>();
        transition = null;
        var body = packet.Payload.Span;
        if (packet.Opcode != 0x2001 || body.Length < 3 || body[2] != (byte)'&') return null;
        if (body[0] != 0 || body[1] != body.Length - 2)
            return "DroppedCommand; reason=InvalidSyntax";
        foreach (byte value in body[2..])
            if (value is < 0x20 or > 0x7e) return "DroppedCommand; reason=InvalidSyntax";
        string[] words = Encoding.ASCII.GetString(body[2..]).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return null;
        bool make = words[0].Equals("&makeitem", StringComparison.OrdinalIgnoreCase);
        bool link = words[0].Equals("&linkto", StringComparison.OrdinalIgnoreCase);
        bool marker=words[0].Equals("&mark",StringComparison.OrdinalIgnoreCase);
        if (!make && !link && !marker) return "DroppedCommand; reason=UnknownCommand";
        if (!session.IsZoneLoaded || authorizedAccountId != session.AccountId)
            return "LaboratoryCommandDenied; reason=NotAuthorized";

        if(marker)
        {
            if(mark is null)return "LaboratoryCommandRejected; reason=Unavailable";
            mark(string.Join(" ",words.Skip(1)));
            return "IncidentMarked";
        }
        if (make)
        {
            int count = 1;
            if (words.Length is < 2 or > 3 ||
                (words.Length == 3 && !int.TryParse(words[2], NumberStyles.None, CultureInfo.InvariantCulture, out count)))
                return "LaboratoryCommandRejected; reason=InvalidSyntax";
            if (inventory is null) return "LaboratoryCommandRejected; reason=InventoryUnavailable";
            if(!ushort.TryParse(words[1],NumberStyles.None,CultureInfo.InvariantCulture,out ushort itemId))
            {
                // InxName is the native ItemInfo key; the catalogue already
                // resolves case-insensitively and rejects ambiguous names.
                if(inventory.Catalog is not {} catalog)return "LaboratoryCommandRejected; reason=ItemCatalogUnavailable";
                if(catalog.FindByIndex(words[1]) is not {} item)return "LaboratoryCommandRejected; reason=ItemNotFound";
                itemId=item.Id;
            }
            string? rejection = session.LaboratoryItemRejection(itemId, count, inventory, out reply);
            return rejection is null ? "LaboratoryItemGranted" : "LaboratoryCommandRejected; reason=" + rejection;
        }
        if (words.Length != 4 ||
            !int.TryParse(words[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) ||
            !int.TryParse(words[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y))
            return "LaboratoryCommandRejected; reason=InvalidSyntax";
        if (portals is null) return "LaboratoryCommandRejected; reason=PortalSettingsUnavailable";
        string? linkRejection = session.LaboratoryLinkRejection(words[1], new PursuitPoint(x, y), portals, out transition);
        return linkRejection is null ? "LaboratoryLinkStarted" : "LaboratoryCommandRejected; reason=" + linkRejection;
    }
}
