using FiestaLab.Core;
namespace FiestaLab.Content;

// Resolved host data. Ordinary cross-map NPC gates only.
// Radius, confirmation lifetime and interpretation of Party are provisional policies.
public sealed record CombatPortal(int Id,int SourceMapId,PursuitPoint Source,
    int DestinationMapId,PursuitPoint Arrival,int Radius,int ConfirmWindowTenths,
    int FromLevel=0,bool PartyRequired=false)
{
    internal void Validate()
    {
        static bool Valid(PursuitPoint p) => p.X is >= -1_000_000 and <= 1_000_000 &&
            p.Y is >= -1_000_000 and <= 1_000_000;
        if (Id<=0 || SourceMapId<=0 || DestinationMapId<=0 || SourceMapId==DestinationMapId ||
            !Valid(Source) || !Valid(Arrival) || Radius is <=0 or >1_000_000 ||
            ConfirmWindowTenths<=0 || FromLevel<0)
            throw new ArgumentException("Invalid portal definition");
    }
}
public readonly record struct PortalAccessProfile(int Level,bool InParty);
public readonly record struct PortalPrompt(long Id,CombatRoute Route,int PortalId,long ExpiresAt);
public readonly record struct PortalRequest(Outcome Outcome,PortalPrompt? Prompt);
