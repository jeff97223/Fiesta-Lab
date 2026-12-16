using FiestaLab.Core;
namespace FiestaLab.Content;

// Revision distinguishes even repeated identical trajectories.
public readonly record struct PlayerReinforcedMotion(ReinforcedMovement Plan,long Revision);
