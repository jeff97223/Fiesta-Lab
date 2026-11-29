namespace FiestaLab.Core;

// Coordinates and range are raw world units, NOT the current 32x32 Cell grid.
// Session is a positive generation token supplied by the future world/session owner.
// Handles are local to a map, not persistent character identifiers.
public readonly record struct MobTargetingProfile(int DetectCode, int DetectRange, int CutDistance, int CutTimeoutMs);
public readonly record struct TargetIdentity(ushort Handle, long Session);
public readonly record struct TargetCandidate(TargetIdentity Id, int MapId, int X, int Y, bool Alive, bool Eligible);
public readonly record struct AggroEntry(TargetIdentity Id, int Points, int LastHitTenths);
public sealed record TargetingFrame(int MapId, int X, int Y, int Facing, bool Alive,
    MobTargetingProfile Profile, int NowTenths, IReadOnlyList<TargetCandidate> Candidates,
    IReadOnlyList<AggroEntry> Hate);
public sealed record TargetingDecision(bool Supported, TargetIdentity? Target, IReadOnlyList<AggroEntry> RetainedHate);

public interface IMobTargeting
{
    TargetingDecision Select(TargetingFrame frame);
}
