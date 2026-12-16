using Fiesta.Emu.Zone.Parameter;

namespace FiestaLab.EmuZone;

public readonly record struct CombatWeaponMastery(int PhysicalFlat,int PhysicalMasteryRateDelta,int MagicalFlat,int MagicalMasteryRateDelta)
{
    public int PhysicalRateDelta { get; init; }
    public int MagicalRateDelta { get; init; }

    internal void Apply(ParameterContainer parameters)
    {
        var plus=parameters.Plus(StatModifier.PassiveSkill);
        var rate=parameters.Rate(StatModifier.PassiveSkill);
        plus[Stat.PhisycalWeaponMastery]=PhysicalFlat;
        plus[Stat.MagicalWeaponMastery]=MagicalFlat;
        rate[Stat.PhisycalWeaponMastery]=checked(1000+PhysicalMasteryRateDelta);
        rate[Stat.MagicalWeaponMastery]=checked(1000+MagicalMasteryRateDelta);
        rate[Stat.WCmin]=rate[Stat.WCmax]=checked(1000+PhysicalRateDelta);
        rate[Stat.MAmin]=rate[Stat.MAmax]=checked(1000+MagicalRateDelta);
    }
}
