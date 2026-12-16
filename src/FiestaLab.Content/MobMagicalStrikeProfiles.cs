using FiestaLab.EmuZone;

namespace FiestaLab.Content;

// The normal attack row remains the first row; no fallback to skill attacks.
// Active abnormal-state effects are not substituted by a pure damage profile.
public static class MobMagicalStrikeProfiles
{
    public static bool Supports(MobDefinition mob,MobAttackDefinition? weapon)
    {
        if(weapon is null) return false;
        try
        {
            _=Create(mob,weapon);
            _=MobTimingProfiles.CreateMagical(weapon);
            return true;
        }
        catch(ArgumentException){return false;}
    }

    // Population admission must use the same validated profile as the map.
    public static bool SupportsCurse(MobDefinition mob,MobAttackDefinition? weapon,
        AbnormalStateCatalog? catalog,AbnormalStateSavePolicies? policies)
    {
        if(weapon is null || catalog is null || policies is null) return false;
        try
        {
            var effect=ResolvePlayerEffect(catalog,weapon);
            if(effect is null)return false;
            _=Create(mob,weapon with {StatusRate=0});
            _=MobTimingProfiles.CreateMagical(weapon);
            return policies.Find(effect.Definition.SaveType) is not null;
        }
        catch(ArgumentException){return false;}
    }

    internal static AbnormalEffectProfile? ResolvePlayerEffect(AbnormalStateCatalog catalog,MobAttackDefinition weapon)
    {
        if(weapon.Index!=0||weapon.HitType!=1||weapon.Skill!="-"||weapon.StatusRate is <1 or >1000||weapon.StatusStrength is <1 or >39)return null;
        var effect=AbnormalEffectProfile.Resolve(catalog,weapon.StatusName,(uint)weapon.StatusStrength,weapon.StatusRate,true)??FlatTbCurseProfile.Resolve(catalog,weapon)?.Effect;
        // Normal swings have a caster origin but no validated field center.
        return effect?.ForcedAction?.Index==109?null:effect;
    }

    // Only the map's explicit curse-aware path may consume a nonzero status row.
    internal static MagicalAttackProfile CreateWithCurse(MobDefinition mob,MobAttackDefinition weapon,
        AbnormalStateCatalog catalog,out FlatTbCurseProfile curse)
    {
        curse=FlatTbCurseProfile.Resolve(catalog,weapon) ??
            throw new ArgumentException("Unsupported magical weapon state");
        return Create(mob,weapon with {StatusRate=0});
    }

    public static MagicalAttackProfile Create(MobDefinition mob,MobAttackDefinition weapon)
    {
        ArgumentNullException.ThrowIfNull(mob);
        ArgumentNullException.ThrowIfNull(weapon);
        if(!mob.Fightable || mob.Level<=0 || mob.Intelligence is not int intelligence ||
            mob.Dexterity is not int dexterity || intelligence<0 || dexterity<0 ||
            weapon.MobId!=mob.Id || !string.Equals(mob.Name,weapon.MobName,StringComparison.OrdinalIgnoreCase) ||
            weapon.Index!=0 || weapon.Skill!="-" || weapon.HitType!=1 ||
            weapon.Issues!=WeaponIssue.None || weapon.StatusRate!=0)
            throw new ArgumentException("Unsupported normal magical strike");
        // Zone.c NormalMA hit rate uses TH, not the otherwise preserved MH column.
        return new(mob.Level,intelligence,weapon.MinMagical,weapon.MaxMagical)
            {Dexterity=dexterity,Aim=weapon.PhysicalHit};
    }
}
