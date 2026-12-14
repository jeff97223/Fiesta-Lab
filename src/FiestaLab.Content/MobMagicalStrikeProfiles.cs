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
