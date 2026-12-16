namespace FiestaLab.Diagnostics;

public enum DiagnosticGap { UNKNOWN_OPCODE, KNOWN_UNIMPLEMENTED, PARTIAL_SUPPORT, INTENTIONAL_IGNORE, RULE_REJECTED, MISSING_DATA, IMPLEMENTATION_ERROR }
public enum DiagnosticDecision { SkillAccepted, SkillRejected, SkillLaunched, SkillImpact, SkillCancelled, SkillProjection, ProtocolGap, MovementCorrection, MovementResynchronized, MovementLatency }
public enum DiagnosticReason { NoHandler, InvalidShape, CastRefused, UnsupportedSkill, InvalidTarget, Cooldown, OutOfRange, NotAuthorized, Cancelled, Unavailable, InternalError, NotVisible, InvalidCoordinate, PositionMismatch, StationaryMoveRequest, MovementDisabled, MovementBlocked, MovementStepRejected }

public sealed record DiagnosticContext(Guid? ConnectionId=null,Guid? SessionId=null,int? LocalPort=null,
    Guid? TraceId=null,Guid? ParentEventId=null,int? MapId=null,long? MapEpoch=null,int? MapTick=null);

internal static class IncidentNote
{
    // Arbitrary operator prose can contain credentials. Retain only a small
    // incident vocabulary; all other tokens become [redacted]. No raw chat.
    private static readonly HashSet<string> Words=new(StringComparer.OrdinalIgnoreCase)
    {
        "lag","combat","sort","aoe","buff","soin","attaque","mage","archer","guerrier","clerc",
        "mob","monstre","roumen","roun","roucos01","roucos02","echocave","carte","zone","login","world",
        "inventaire","objet","butin","xp","niveau","portail","deplacement","déplacement","connexion",
        "deconnexion","déconnexion","crash","freeze","bloque","bloqué","bug","test","incident",
        "visibilite","visibilité","partielle","cible","mort","respawn","animation","stats","sp","hp",
        "lent","retard","echec","échec","erreur","absent","invisible","impossible","apres","après",
        "avant","sur","dans","le","la","les","un","une","du","de","des","et","au","aux","pas"
    };
    internal static string Sanitize(string? note)
    {
        if(string.IsNullOrWhiteSpace(note))return "[sans note]";
        string bounded=note[..Math.Min(note.Length,256)];
        var words=bounded.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Take(20);
        return string.Join(" ",words.Select(w=>Words.Contains(w)?w.ToLowerInvariant():"[redacted]"));
    }
}
