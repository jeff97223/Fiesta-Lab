using FiestaLab.Core;
namespace FiestaLab.EmuZone;

// Same authoritative impact scheduler as the physical strike. Defence is
// resolved from the current victim at the selected policy's resolution point.
public sealed class EmuZoneMagicalStrike(MagicalAttackProfile attack,
    Func<TargetIdentity,MagicalDefenseProfile> defence,int rollPermille,Func<int>? random=null) : IMobStrikeDamage
{
    public int Calculate(TargetIdentity victim) =>
        EmuZoneDamage.ResolveNormalMagic(attack,defence(victim),
            random?.Invoke() ?? Math.Min(999,rollPermille),random?.Invoke() ?? rollPermille);
}
