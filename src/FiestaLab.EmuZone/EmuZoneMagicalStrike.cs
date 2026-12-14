using FiestaLab.Core;
namespace FiestaLab.EmuZone;

// Same authoritative impact scheduler as the physical strike. Defence is
// resolved from the current victim at the selected policy's resolution point.
public sealed class EmuZoneMagicalStrike(MagicalAttackProfile attack,
    Func<TargetIdentity,MagicalDefenseProfile> defence,int rollPermille,Func<int>? random=null,
    Action<TargetIdentity,int>? afterSurvivingImpact=null) : IMobStrikeDamage
{
    public void AfterImpact(TargetIdentity victim,int nowTenths,int appliedDamage,bool survived)
    {
        if(survived) afterSurvivingImpact?.Invoke(victim,nowTenths);
    }

    public int Calculate(TargetIdentity victim)=>Resolve(victim).Damage;
    public MobStrikeResolution Resolve(TargetIdentity victim)
    {
        var target=defence(victim);
        if(EmuZoneDamage.RollShieldBlock(target.ShieldBlockPermille,
            ()=>random?.Invoke()??Math.Min(999,rollPermille)))return new(0,true);
        return new(EmuZoneDamage.ResolveNormalMagic(attack,target,
            random?.Invoke()??Math.Min(999,rollPermille),random?.Invoke()??rollPermille));
    }
}
