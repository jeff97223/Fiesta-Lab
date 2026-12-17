using System.Globalization;

namespace FiestaLab.Diagnostics;

// This is an allowlist grammar, not a best-effort password regexp. Never
// retain the original input, even on malformed/unknown messages. In particular
// LocalTestAccount.DescribePasswordField is intentionally not recognized.
internal sealed record LegacyDiagnostic(DiagnosticComponent Component,DiagnosticCategory Category,
    DiagnosticLevel Level,string Phase,string Message,ushort? Opcode=null,int? Length=null,
    string? Outcome=null,string? Reason=null,IReadOnlyDictionary<string,object?>? Data=null,int? MapId=null)
{
    private static readonly HashSet<string> Phases=new(StringComparer.Ordinal)
    {
        "Authentication","WorldSelection","TransferWrite","SeedWrite","InitialRead","Admission",
        "CharacterListBuild","CharacterListWrite","Entry","LobbyRead","GameTimeWrite","PrisonInfoWrite",
        "CharacterCreation","CharacterSelection","Login","WorldAccept","WorldLobby","Provider",
        "MapLoginRead","MapLoginValidation","InitialLoad","Gameplay","Preparation","InitialWrite",
        "Read","Finalization","FinalWrite","Accept","Session"
    };
    private static readonly HashSet<string> Events=new(StringComparer.Ordinal)
    {
        "SeedSent","Waiting","PacketReceived","Accepted","Completed","OptionWriteConsumed",
        "GameTimeSent","NoActiveCharacter","Connected","TransportReturned","DeadlineConfigured","Returned",
        "Started","UnsupportedWorldPacketIgnored","FriendPointAck","HeartbeatAck","HeartbeatConsumed",
        "LogoutReady","LogoutCancelled","Chat","RewardInventoryPageSent","UnsupportedPacketIgnored",
        "PeerAccepted","PeerFinished","ProviderUnavailable","PeerRejected","KnownGameplayRequestDeferred"
    };
    private static readonly HashSet<string> Outcomes=new(StringComparer.Ordinal)
    {
        "VersionRejected","SecurityUnavailable","AccountRejected","SecurityRejected","AccountVerified",
        "InvalidRequest","AccountBlocked","AccountNotLoginable","UnexpectedPacket","TransferSent","RequestLimit",
        "Cancelled","DeadlineExpired","OperationCancelled","PeerClosed","TransportError","UnexpectedError",
        "CleanupError","Rejected","CharacterListSent","ParentCancelled","Error","EntryRejected","Logout",
        "LoginRejected","WorldUnavailable","LocalCancellation","WorldRejected","Unavailable","LoadFailed",
        "Completed","ConnectionClosed","UnsupportedWorldPacket","UnsupportedZonePacket","InvalidZoneCommand",
        "ZoneNotLoaded","CrossZoneUnavailable","CrossZoneRejected","ReturnedToLobby"
    };
    private static readonly HashSet<string> Reasons=new(StringComparer.Ordinal)
    {"LegacyPreferenceNotPersisted","InvalidSyntax","UnknownCommand","NotAuthorized","InventoryUnavailable",
        "ItemCatalogUnavailable","ItemNotFound","PortalSettingsUnavailable","Missing","Invalid","Full","Blocked",
        "NotLoaded","Denied","Unsupported","OutOfRange","Cooldown","Ok","Unavailable"};
    private static readonly HashSet<string> ChatDispositions=new(StringComparer.Ordinal)
    {"DroppedMalformed","DroppedEmpty","DroppedCommand","DroppedItemLinks","LocalChatSent",
        "LaboratoryCommandDenied","LaboratoryCommandRejected","LaboratoryItemGranted","LaboratoryLinkStarted","IncidentMarked"};
    internal static string? SafeOutcome(string? value)=>value is not null&&Outcomes.Contains(value)?value:null;
    internal static LegacyDiagnostic Redacted(DiagnosticComponent component)=>new(component,
        DiagnosticCategory.Diagnostics,DiagnosticLevel.Diagnostic,"Unspecified","legacy.redacted");
    internal static LegacyDiagnostic Parse(string? input,DiagnosticComponent fallback)
    {
        var redacted=Redacted(fallback);
        if(string.IsNullOrEmpty(input)||input.Length>512||input.Any(char.IsControl))return redacted;
        // Successful internal operations have fixed names. No GM command,
        // arguments or associated raw chat can cross this bridge.
        if(input=="ZoneGameplay: event=Chat; disposition=LaboratoryItemGranted")
            return new(DiagnosticComponent.Zone,DiagnosticCategory.Gameplay,DiagnosticLevel.Info,"Gameplay","laboratory.item_granted",Outcome:"LaboratoryItemGranted");
        if(input=="ZoneGameplay: event=Chat; disposition=LaboratoryLinkStarted")
            return new(DiagnosticComponent.Zone,DiagnosticCategory.Gameplay,DiagnosticLevel.Info,"Gameplay","laboratory.link_started",Outcome:"LaboratoryLinkStarted");
        const string changed="ZoneInitialLoad: event=MapChanged; map_id=";
        if(input.StartsWith(changed,StringComparison.Ordinal)&&
            int.TryParse(input.AsSpan(changed.Length),NumberStyles.None,CultureInfo.InvariantCulture,out int mapId)&&mapId>0)
            return new(DiagnosticComponent.Zone,DiagnosticCategory.Gameplay,DiagnosticLevel.Info,"InitialLoad","zone.map_changed",MapId:mapId);
        if(input=="ZoneInitialLoad: phase=FinalWrite; end=Completed")
            return new(DiagnosticComponent.Zone,DiagnosticCategory.Gameplay,DiagnosticLevel.Info,"InitialLoad","zone.initial_load_completed",Outcome:"Completed");
        if(input.StartsWith("ZoneSight: event=Initial; ",StringComparison.Ordinal))
            return ParseInitialSight(input,redacted);
        // Errors from actor callbacks: never store the exception name supplied by an extension.
        if(input.StartsWith("MapGameplay: tick failure=",StringComparison.Ordinal))
            return new(DiagnosticComponent.Zone,DiagnosticCategory.Gameplay,DiagnosticLevel.Error,"Gameplay","actor.tick_failed");
        if(input.StartsWith("MapGameplay: peer projection failure=",StringComparison.Ordinal))
            return new(DiagnosticComponent.Zone,DiagnosticCategory.Gameplay,DiagnosticLevel.Error,"Gameplay","actor.peer_projection_failed");
        int colon=input.IndexOf(": ",StringComparison.Ordinal);
        if(colon<0)return redacted;
        string prefix=input[..colon];
        var component=prefix switch
        {
            "LoginSelection" or "LoginHost" or "LoginPeer"=>DiagnosticComponent.Login,
            "WorldEntry" or "WorldLobby" or "WorldGameplay" or "WorldPeer" or "GameSession" or "WorldLoading"=>DiagnosticComponent.WorldManager,
            "ZoneEntry" or "ZoneInitialLoad" or "ZoneGameplay" or "ZonePeer"=>DiagnosticComponent.Zone,
            _=>fallback
        };
        if(prefix is not ("LoginSelection" or "LoginHost" or "LoginPeer" or "WorldEntry" or "WorldLobby" or
            "WorldGameplay" or "WorldPeer" or "GameSession" or "WorldLoading" or "ZoneEntry" or "ZoneInitialLoad" or "ZoneGameplay" or "ZonePeer"))
            return redacted;
        if(prefix=="ZoneInitialLoad"&&!IsNativeInitialLoad(input[(colon+2)..]))return redacted;
        var category=prefix is "LoginSelection" or "LoginHost" or "LoginPeer" or "ZoneEntry" or "ZonePeer"
            ?DiagnosticCategory.Admission:prefix is "WorldGameplay" or "ZoneGameplay"?DiagnosticCategory.Gameplay:DiagnosticCategory.Transport;
        string phase="Unspecified",message="legacy.event";
        string? outcome=null,reason=null;
        ushort? opcode=null;int? length=null;
        var data=new Dictionary<string,object?>(StringComparer.Ordinal);
        var seen=new HashSet<string>(StringComparer.Ordinal);
        // Special historic form contains the opcode/length in the end value.
        string rest=input[(colon+2)..].Replace("; end=UnexpectedPacket opcode=",
            "; end=UnexpectedPacket; opcode=",StringComparison.Ordinal);
        if(rest.Contains("; end=UnexpectedPacket; opcode=",StringComparison.Ordinal))
            rest=rest.Replace(" length=","; length=",StringComparison.Ordinal);
        foreach(var item in rest.Split("; ",StringSplitOptions.None))
        {
            int eq=item.IndexOf('=');
            if(eq<1)return redacted;
            string key=item[..eq],value=item[(eq+1)..];
            if(!seen.Add(key))return redacted;
            switch(key)
            {
                case "phase" when Phases.Contains(value):phase=value;break;
                case "event" when Events.Contains(value):message=prefix+"."+value;break;
                case "end" when Outcomes.Contains(value):outcome=value;message=prefix+".ended";break;
                case "reason" when Reasons.Contains(value):reason=value;break;
                case "disposition" when ChatDispositions.Contains(value):outcome=value;break;
                case "opcode" when value.Length==6&&value.StartsWith("0x",StringComparison.Ordinal)&&
                    ushort.TryParse(value.AsSpan(2),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out ushort op):
                    opcode=op;break;
                case "length" when int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int len)&&len<=65535:
                    length=len;break;
                case "count" when int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int n)&&n<=1_000_000:
                    data.Add("count",n);break;
                case "timeoutSeconds" when int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int timeout)&&timeout<=86400:
                    data.Add("timeout_seconds",timeout);break;
                case "persisted" when value is "true" or "false":data.Add("persisted",value=="true");break;
                default:return redacted;
            }
        }
        if(!seen.Contains("event")&&!seen.Contains("end"))return redacted;
        var level=outcome is "Error" or "UnexpectedError" or "TransportError" or "CleanupError"?DiagnosticLevel.Error:
            outcome is not null&&outcome is not ("Completed" or "TransferSent" or "CharacterListSent" or "Logout" or
                "Cancelled" or "AccountVerified" or "PeerClosed" or "ConnectionClosed" or "ReturnedToLobby")?
                DiagnosticLevel.Warning:message.EndsWith("Ignored",StringComparison.Ordinal)||
                message.EndsWith("Unavailable",StringComparison.Ordinal)||message.EndsWith("Rejected",StringComparison.Ordinal)?
                DiagnosticLevel.Warning:DiagnosticLevel.Diagnostic;
        return new(component,category,level,phase,message,opcode,length,outcome,reason,DiagnosticPrivacy.Filter(data));
    }

    private static bool IsNativeInitialLoad(string fields)
    {
        string[] segments=fields.Split("; ",StringSplitOptions.None);
        if(segments.Length<2||segments[0] is not ("phase=Preparation" or "phase=InitialWrite" or
            "phase=Read" or "phase=Finalization" or "phase=FinalWrite"))return false;
        return segments[1] switch
        {
            "event=Started"=>segments.Length==2&&segments[0]!="phase=Read",
            "event=Waiting"=>segments.Length==2&&segments[0]=="phase=Read",
            "event=PacketReceived"=>segments.Length==4&&segments[0]=="phase=Read"&&
                segments[2].StartsWith("opcode=",StringComparison.Ordinal)&&segments[3].StartsWith("length=",StringComparison.Ordinal),
            "end=LoadFailed" or "end=Cancelled" or "end=DeadlineExpired" or "end=OperationCancelled" or
            "end=PeerClosed" or "end=TransportError" or "end=Error" or "end=CleanupError"=>segments.Length==2,
            _=>false
        };
    }

    private static LegacyDiagnostic ParseInitialSight(string input,LegacyDiagnostic redacted)
    {
        var fields=input.Split("; ",StringSplitOptions.None);
        string[] names={"map","x","y","radius","mobsProjected","npcsProjected","npcsWithinRadius","npcsCatalog"};
        if(fields.Length!=names.Length+1)return redacted;
        var numbers=new int[7];
        for(int i=0;i<names.Length;i++)
        {
            var field=fields[i+1];
            if(!field.StartsWith(names[i]+"=",StringComparison.Ordinal))return redacted;
            var value=field.AsSpan(names[i].Length+1);
            if(i==0)
            {
                if(value.Length is <1 or >64 || !value.ToArray().All(c=>char.IsAsciiLetterOrDigit(c)||c is '_' or '-'))return redacted;
            }
            else if(!int.TryParse(value, i is 1 or 2?NumberStyles.AllowLeadingSign:NumberStyles.None,
                CultureInfo.InvariantCulture,out numbers[i-1])||numbers[i-1] is < -1_000_000 or >1_000_000)
                return redacted;
        }
        // Never copy the map string or character position from the old API.
        // Per-NPC/gate detail contains arbitrary data fields and stays redacted.
        var counts=new Dictionary<string,object?>
        {
            ["mobs_projected"]=numbers[3],["npcs_projected"]=numbers[4],
            ["npcs_within_radius"]=numbers[5],["npcs_catalog"]=numbers[6]
        };
        return new(DiagnosticComponent.Zone,DiagnosticCategory.Gameplay,DiagnosticLevel.Info,
            "InitialLoad","zone.initial_sight",Data:DiagnosticPrivacy.Filter(counts));
    }
}
