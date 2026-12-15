using Fiesta.Emu.Zone.Parameter;

namespace FiestaLab.EmuZone;

// Preserve native AbnormalState.Plus/Rate until the damage accessor reads
// them. Flattening into equipment would lose AC's additional rate step,
// weapon-only skill scaling and the accuracy floor.
public readonly record struct CombatAbnormalModifier(int Flat,int RateDelta);
public readonly record struct CombatAbnormalLayers(
    CombatAbnormalModifier Strength,CombatAbnormalModifier Constitution,
    CombatAbnormalModifier Dexterity,CombatAbnormalModifier Intelligence,
    CombatAbnormalModifier MentalPower,CombatAbnormalModifier Wc,
    CombatAbnormalModifier Ac,CombatAbnormalModifier Ma,
    CombatAbnormalModifier Mr,CombatAbnormalModifier Th,CombatAbnormalModifier Tb)
{
    internal void Apply(ParameterContainer p,int legacyTb=0)
    {
        if(this==default&&legacyTb==0)return;
        var plus=p.Plus(StatModifier.AbnormalState);
        var rate=p.Rate(StatModifier.AbnormalState);
        void Set(Stat stat,CombatAbnormalModifier value)
        {
            plus[stat]=value.Flat;
            rate[stat]=checked(1000+value.RateDelta);
        }
        Set(Stat.Str,Strength);Set(Stat.Con,Constitution);Set(Stat.Dex,Dexterity);
        Set(Stat.Int,Intelligence);Set(Stat.Men,MentalPower);
        Set(Stat.WCmin,Wc);Set(Stat.WCmax,Wc);Set(Stat.AC,Ac);
        Set(Stat.MAmin,Ma);Set(Stat.MAmax,Ma);Set(Stat.MR,Mr);Set(Stat.TH,Th);
        Set(Stat.TB,Tb with {Flat=checked(Tb.Flat+legacyTb)});
    }
}
