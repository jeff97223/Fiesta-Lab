using FiestaLab.Core;
using Fiesta.Emu.Zone.Combat;
using Fiesta.Emu.Zone.Parameter;

namespace FiestaLab.EmuZone;

// Original Fiesta Lab adapter to IkaronClaude's Apache-2.0 port.
// This narrow first slice resolves an already-landed physical hit, not a full swing.
public readonly record struct PhysicalAttackProfile(int Level, int Strength, int Minimum, int Maximum)
{
    public int Dexterity { get; init; }
    public int Aim { get; init; }
    public int FreeDamage { get; init; }
    public int FreeMagicDamage { get; init; }
    public int FreeAim { get; init; }
    public CombatWeaponMastery Mastery { get; init; }
    public int AimRateDelta { get; init; }
    public CombatAbnormalLayers Abnormal { get; init; }
}
public readonly record struct PhysicalDefenseProfile(int Level, int Constitution, int Armour)
{
    public int Dexterity { get; init; }
    public int Evasion { get; init; }
    public int PassiveEvasion { get; init; }
    public int FreeArmour { get; init; }
    public int FreeEvasion { get; init; }
    public int EvasionRateDelta { get; init; }
    public int AbnormalTbDelta { get; init; }
    public CombatAbnormalLayers Abnormal { get; init; }
    public double ShieldBlockPermille { get; init; }
}

public readonly record struct MagicalAttackProfile(int Level,int Intelligence,int Minimum,int Maximum)
{
    public int Dexterity { get; init; }
    public int Aim { get; init; }
    public int FreeDamage { get; init; }
    public int FreeAim { get; init; }
    public CombatWeaponMastery Mastery { get; init; }
    public int AimRateDelta { get; init; }
    public CombatAbnormalLayers Abnormal { get; init; }
}
public readonly record struct MagicalDefenseProfile(int Level,int MentalPower,int Resistance)
{
    public int Dexterity { get; init; }
    public int Evasion { get; init; }
    public int PassiveEvasion { get; init; }
    public int FreeArmour { get; init; }
    public int FreeEvasion { get; init; }
    public int EvasionRateDelta { get; init; }
    public int AbnormalTbDelta { get; init; }
    public CombatAbnormalLayers Abnormal { get; init; }
    public double ShieldBlockPermille { get; init; }
}

public sealed class EmuZoneDamage : IAttackDamage
{
    private readonly Func<int, PhysicalAttackProfile> attacks;
    private readonly Func<int, PhysicalDefenseProfile> defences;
    private readonly int rollPermille;
    public EmuZoneDamage(Func<int, PhysicalAttackProfile> attacks, Func<int, PhysicalDefenseProfile> defences, int rollPermille)
    {
        this.attacks = attacks ?? throw new ArgumentNullException(nameof(attacks));
        this.defences = defences ?? throw new ArgumentNullException(nameof(defences));
        if (rollPermille is < 0 or > 1000) throw new ArgumentOutOfRangeException(nameof(rollPermille));
        this.rollPermille = rollPermille;
    }
    public int Calculate(int attackerId, PlayerState attacker, int defenderId, MobState defender)
    {
        return ResolvePhysical(attacks(attackerId), defences(defenderId), rollPermille);
    }

    // Native NormalPY::roe_ShieldBlock: (Item.Plus.ShieldAC +
    // Upgrade.Plus.ShieldAC) * AbnormalState.Rate.ShieldAC / 1000,
    // with the free CON bonus only if that product is positive.
    // The current plain slice has neutral upgrade/abnormal block layers.
    public static double PlainShieldBlockPermille(int shieldAc,int freeConBlock)
    {
        if(shieldAc<0||freeConBlock<0)throw new ArgumentOutOfRangeException(nameof(shieldAc));
        return shieldAc>0?(double)shieldAc+freeConBlock:0;
    }
    public static bool RollShieldBlock(double rate,Func<int> roll)
    {
        if(!double.IsFinite(rate)||rate<0)throw new ArgumentOutOfRangeException(nameof(rate));
        if(rate==0)return false; // no change to legacy RNG sequence
        int value=roll();
        if(value is <0 or >999)throw new ArgumentOutOfRangeException(nameof(roll));
        return value<rate;
    }

    // First magic skill slice: use upstream magical rules and actual base/equipped stats.
    // Legacy deterministic callers use one roll; the populated host supplies independent
    // accuracy and damage rolls without changing the source skill/class parameters.
    public static int ResolveMagicSkill(int level,int intelligence,int minWeapon,int maxWeapon,
        int targetLevel,int mentalPower,int resistance,int minFlat,int maxFlat,int minRate,int maxRate,
        int hitRate,int rollPermille,int? damageRollPermille=null,
        int attackerDexterity=0,int attackerAim=0,int targetDexterity=0,int targetEvasion=0,
        int freeMagicDamage=0,int freeMagicArmour=0,int freeAim=0,int freeEvasion=0,int aimRateDelta=0,
        CombatAbnormalLayers attackerAbnormal=default,CombatAbnormalLayers defenderAbnormal=default,CombatWeaponMastery mastery=default)
    {
        if (rollPermille is < 0 or > 1000 || damageRollPermille is < 0 or > 1000)
            throw new ArgumentOutOfRangeException(nameof(rollPermille));
        var source = Combatant.FromBaseStats(level,
            [new(Stat.Int,intelligence),new(Stat.Dex,attackerDexterity)]);
        // Zone.c roe_MinMA/roe_MaxMA read the weapon's Item.Plus layer,
        // including its separate scaled contribution. It is not pure class MA.
        var item = source.Parameters.Plus(StatModifier.Item);
        item[Stat.MAmin]=minWeapon;
        item[Stat.MAmax]=maxWeapon;
        item[Stat.TH]=attackerAim;
        source.Parameters.Rate(StatModifier.ItemPowerRate)[Stat.TH]=checked(1000+aimRateDelta);
        var target = Combatant.FromBaseStats(targetLevel,[new(Stat.Men,mentalPower),new(Stat.MR,resistance),
            new(Stat.Dex,targetDexterity),new(Stat.TB,targetEvasion)]);
        mastery.Apply(source.Parameters);
        attackerAbnormal.Apply(source.Parameters);
        defenderAbnormal.Apply(target.Parameters);
        // NA2016 Zone.h SHT_FROM_MA_NORMAL_HITRATE = 1; Zone.c magical
        // roe_HitRate explicitly uses TH/TB for this branch. The third-party
        // enum's AsNormal value is a formula selector, NOT our SHN type value.
        var accuracy = new Fiesta.Emu.Zone.Skill.ActiveSkillInfoServer((uint)hitRate,
            Fiesta.Emu.Zone.Skill.SkillHitType.AsNormal);
        if (freeMagicDamage<0 || freeMagicArmour<0 || freeAim<0 || freeEvasion<0)
            throw new ArgumentOutOfRangeException(nameof(freeMagicDamage));
        if (rollPermille >= DamageCalculator.SkillHitRate(new FreeAccuracyCombatant(source,freeAim,0),
            new FreeAccuracyCombatant(target,0,freeEvasion),accuracy)) return 0;
        var skill = new Fiesta.Emu.Zone.Skill.ActiveSkillInfo((uint)minFlat,(uint)minRate,(uint)maxFlat,(uint)maxRate);
        return DamageCalculator.ResolveDamage(source,target,
            new AttackModifiers {RollPermille=damageRollPermille ?? rollPermille,ForceCritical=false,Skill=skill,
                AttackerFreeStat=freeMagicDamage,DefenderFreeStat=freeMagicArmour},
            rule: EngagementRule.MagicalSkill);
    }

    // NA2016 physical-skill rule (SkillHitType=0): the skill row's flat/rate
    // weapon bonuses and its own SkilPyHitRate, not the normal-swing 850.
    public static int ResolvePhysicalSkill(PhysicalAttackProfile a,PhysicalDefenseProfile d,
        int minFlat,int maxFlat,int minRate,int maxRate,int hitRate,int accuracyRoll,int damageRoll)
    {
        if(accuracyRoll is <0 or >1000 || damageRoll is <0 or >1000 ||
            minFlat<0 || maxFlat<minFlat || minRate<0 || maxRate<0 || hitRate<0)
            throw new ArgumentOutOfRangeException(nameof(accuracyRoll));
        var source=Combatant.FromBaseStats(a.Level,[new(Stat.Str,a.Strength),new(Stat.Dex,a.Dexterity)]);
        var item=source.Parameters.Plus(StatModifier.Item);
        item[Stat.WCmin]=a.Minimum; item[Stat.WCmax]=a.Maximum; item[Stat.TH]=a.Aim;
        var target=Combatant.FromBaseStats(d.Level,[new(Stat.Con,d.Constitution),new(Stat.AC,d.Armour),
            new(Stat.Dex,d.Dexterity),new(Stat.TB,d.Evasion)]);
        target.Parameters.Plus(StatModifier.PassiveSkill)[Stat.TB]=d.PassiveEvasion;
        a.Mastery.Apply(source.Parameters);
        a.Abnormal.Apply(source.Parameters);
        d.Abnormal.Apply(target.Parameters,d.AbnormalTbDelta);
        target.Parameters.Rate(StatModifier.ItemPowerRate)[Stat.TB]=checked(1000+d.EvasionRateDelta);
        source.Parameters.Rate(StatModifier.ItemPowerRate)[Stat.TH]=checked(1000+a.AimRateDelta);
        var accuracy=new Fiesta.Emu.Zone.Skill.ActiveSkillInfoServer((uint)hitRate,Fiesta.Emu.Zone.Skill.SkillHitType.AsNormal);
        if(a.FreeDamage<0 || d.FreeArmour<0 || a.FreeAim<0 || d.FreeEvasion<0)
            throw new ArgumentOutOfRangeException(nameof(a));
        if(accuracyRoll>=DamageCalculator.SkillHitRate(new FreeAccuracyCombatant(source,a.FreeAim,0),
            new FreeAccuracyCombatant(target,0,d.FreeEvasion),accuracy)) return 0;
        var skill=new Fiesta.Emu.Zone.Skill.ActiveSkillInfo((uint)minFlat,(uint)minRate,(uint)maxFlat,(uint)maxRate);
        return DamageCalculator.ResolveDamage(source,target,
            new AttackModifiers {RollPermille=damageRoll,ForceCritical=false,Skill=skill,
                AttackerFreeStat=a.FreeDamage,DefenderFreeStat=d.FreeArmour},rule:EngagementRule.PhysicalSkill);
    }

    // Ordinary magic uses the separate native NormalMA rule, not a skill
    // with an invented coefficient. Neutral equipment/status subset only:
    // shield rolls, moving-condition modifiers and criticals remain outside.
    public static int ResolveNormalMagic(MagicalAttackProfile a,MagicalDefenseProfile d,int accuracyRoll,int damageRoll)
    {
        if(accuracyRoll is <0 or >999 || damageRoll is <0 or >1000 ||
            a.Level<=0 || d.Level<=0 || a.Intelligence<0 || a.Minimum<0 || a.Maximum<a.Minimum ||
            d.MentalPower<0 || d.Resistance<0 || a.Dexterity<0 || d.Dexterity<0 ||
            a.Aim<0 || d.Evasion<0 || a.FreeDamage<0 || d.FreeArmour<0 || a.FreeAim<0 || d.FreeEvasion<0)
            throw new ArgumentException("Invalid normal magic profile or roll");
        var source=Combatant.FromBaseStats(a.Level,[new(Stat.Int,a.Intelligence),new(Stat.Dex,a.Dexterity),new(Stat.TH,a.Aim)]);
        var item=source.Parameters.Plus(StatModifier.Item);
        item[Stat.MAmin]=a.Minimum;
        item[Stat.MAmax]=a.Maximum;
        var target=Combatant.FromBaseStats(d.Level,[new(Stat.Men,d.MentalPower),new(Stat.MR,d.Resistance),
            new(Stat.Dex,d.Dexterity),new(Stat.TB,d.Evasion)]);
        target.Parameters.Plus(StatModifier.PassiveSkill)[Stat.TB]=d.PassiveEvasion;
        a.Mastery.Apply(source.Parameters);
        a.Abnormal.Apply(source.Parameters);
        d.Abnormal.Apply(target.Parameters,d.AbnormalTbDelta);
        target.Parameters.Rate(StatModifier.ItemPowerRate)[Stat.TB]=checked(1000+d.EvasionRateDelta);
        source.Parameters.Rate(StatModifier.ItemPowerRate)[Stat.TH]=checked(1000+a.AimRateDelta);
        // Native NormalMA::roe_HitRate reads TH/TB with the ordinary 850 factor.
        if(accuracyRoll>=DamageCalculator.HitRate(new FreeAccuracyCombatant(source,a.FreeAim,0),
            new FreeAccuracyCombatant(target,0,d.FreeEvasion))) return 0;
        return DamageCalculator.ResolveDamage(source,target,
            new AttackModifiers {RollPermille=damageRoll,ForceCritical=false,
                AttackerFreeStat=a.FreeDamage,DefenderFreeStat=d.FreeArmour},
            rule:EngagementRule.NormalMagic);
    }

    // NA2016 normal physical branch: 850 * TH/TB before special modifiers.
    // Reuse the reviewed calculator for the same neutral-stat result.
    public static double NormalAccuracyPermille(PhysicalAttackProfile a,PhysicalDefenseProfile d)
    {
        var source=Combatant.FromBaseStats(a.Level,[new(Stat.Dex,a.Dexterity),new(Stat.TH,a.Aim)]);
        var target=Combatant.FromBaseStats(d.Level,[new(Stat.Dex,d.Dexterity),new(Stat.TB,d.Evasion)]);
        target.Parameters.Plus(StatModifier.PassiveSkill)[Stat.TB]=d.PassiveEvasion;
        a.Mastery.Apply(source.Parameters);
        a.Abnormal.Apply(source.Parameters);
        d.Abnormal.Apply(target.Parameters,d.AbnormalTbDelta);
        target.Parameters.Rate(StatModifier.ItemPowerRate)[Stat.TB]=checked(1000+d.EvasionRateDelta);
        source.Parameters.Rate(StatModifier.ItemPowerRate)[Stat.TH]=checked(1000+a.AimRateDelta);
        // The native free DEX contributions are applied AFTER the accessor floor;
        // folding them into gear or natural DEX would change low-stat results.
        return DamageCalculator.HitRate(new FreeAccuracyCombatant(source,a.FreeAim,0),
            new FreeAccuracyCombatant(target,0,d.FreeEvasion));
    }
    // Exposes the same accessor used by both normal attack schools.
    // The free DEX contribution is deliberately added after roe_TB's floor.
    // Zone.c 210355–210402: display the same engagement accessors as combat,
    // with the native free-stat additions. MA subtracts the Item.Plus bound
    // because roe_Min/MaxMA includes the item twice.
    public static int[] ProjectDisplayedParameters(int level,int strength,int constitution,int dexterity,
        int intelligence,int mentalPower,int wcMin,int wcMax,int ac,int aim,int evasion,
        int maMin,int maMax,int mr,int freeWc,int freeAc,int freeAim,int freeEvasion,int freeMa,int freeMr,
        int aimRateDelta,int evasionRateDelta,CombatAbnormalLayers abnormal=default,int legacyTb=0,int passiveEvasion=0,CombatWeaponMastery mastery=default)
    {
        var c=Combatant.FromBaseStats(level,[new(Stat.Str,strength),new(Stat.Con,constitution),
            new(Stat.Dex,dexterity),new(Stat.Int,intelligence),new(Stat.Men,mentalPower)]);
        var item=c.Parameters.Plus(StatModifier.Item);
        item[Stat.WCmin]=wcMin;item[Stat.WCmax]=wcMax;item[Stat.AC]=ac;
        item[Stat.TH]=aim;item[Stat.TB]=evasion;item[Stat.MAmin]=maMin;item[Stat.MAmax]=maMax;item[Stat.MR]=mr;
        var rate=c.Parameters.Rate(StatModifier.ItemPowerRate);
        rate[Stat.TH]=checked(1000+aimRateDelta);rate[Stat.TB]=checked(1000+evasionRateDelta);
        mastery.Apply(c.Parameters);
        c.Parameters.Plus(StatModifier.PassiveSkill)[Stat.TB]=passiveEvasion;
        abnormal.Apply(c.Parameters,legacyTb);
        int Display(double value,int adjustment=0)=>checked((int)Math.Max(0,Math.Truncate(value)+adjustment));
        return [Display(DamageCalculator.MinWeaponDamage(c),freeWc),
            Display(DamageCalculator.MaxWeaponDamage(c),freeWc),
            Display(DamageCalculator.ArmourClass(c),freeAc),Display(DamageCalculator.ToHitRating(c),freeAim),
            Display(DamageCalculator.ToBlockRating(c),freeEvasion),
            Display(DamageCalculator.MinMagicAttack(c),freeMa-maMin),
            Display(DamageCalculator.MaxMagicAttack(c),freeMa-maMax),
            Display(DamageCalculator.MagicResistance(c),freeMr)];
    }

    public static double EffectiveEvasion(int level,int dexterity,int evasion,int freeEvasion,int abnormalTbDelta,int rate=1000,
        CombatAbnormalLayers abnormal=default,int passiveEvasion=0)
    {
        if(level<=0 || dexterity<0 || evasion<0 || freeEvasion<0)
            throw new ArgumentOutOfRangeException(nameof(evasion));
        var target=Combatant.FromBaseStats(level,[new(Stat.Dex,dexterity),new(Stat.TB,evasion)]);
        target.Parameters.Plus(StatModifier.PassiveSkill)[Stat.TB]=passiveEvasion;
        abnormal.Apply(target.Parameters,abnormalTbDelta);
        target.Parameters.Rate(StatModifier.ItemPowerRate)[Stat.TB]=rate;
        return DamageCalculator.ToBlockRating(target)+freeEvasion;
    }

    public static int ResolvePhysicalWithAccuracy(PhysicalAttackProfile a,PhysicalDefenseProfile d,
        int accuracyRoll,int damageRoll)
    {
        if(accuracyRoll is <0 or >999 || damageRoll is <0 or >1000)
            throw new ArgumentOutOfRangeException(nameof(accuracyRoll));
        return accuracyRoll>=NormalAccuracyPermille(a,d) ? 0 : ResolvePhysical(a,d,damageRoll);
    }

    private sealed class FreeAccuracyCombatant(Combatant source,int aim,int evasion) : ICombatant
    {
        public int Level=>source.Level;
        public ParameterContainer Parameters=>source.Parameters;
        public int FreeStatDexTHRate=>aim;
        public int FreeStatDexTBRate=>evasion;
    }

    public static int ResolvePhysical(PhysicalAttackProfile a, PhysicalDefenseProfile d, int rollPermille)
    {
        if (rollPermille is < 0 or > 1000) throw new ArgumentOutOfRangeException(nameof(rollPermille));
        if (a.Level <= 0 || d.Level <= 0 || a.Strength < 0 || a.Minimum < 0 ||
            a.Maximum < a.Minimum || d.Constitution < 0 || d.Armour < 0 ||
            a.FreeDamage<0 || d.FreeArmour<0 || a.FreeAim<0 || d.FreeEvasion<0)
            throw new InvalidDataException("Invalid physical profile");
        var source = Combatant.FromBaseStats(a.Level, [new(Stat.Str, a.Strength)]);
        var item=source.Parameters.Plus(StatModifier.Item);
        item[Stat.WCmin]=a.Minimum;
        item[Stat.WCmax]=a.Maximum;
        var target = Combatant.FromBaseStats(d.Level, [new(Stat.Con, d.Constitution), new(Stat.AC, d.Armour)]);
        target.Parameters.Plus(StatModifier.PassiveSkill)[Stat.TB]=d.PassiveEvasion;
        a.Mastery.Apply(source.Parameters);
        a.Abnormal.Apply(source.Parameters);
        d.Abnormal.Apply(target.Parameters,d.AbnormalTbDelta);
        return DamageCalculator.ResolveDamage(source, target, new AttackModifiers
        {
            RollPermille = rollPermille, ForceCritical = false,
            // These are the table's WCAbsolute/ACAbsoulte, not allocated point counts.
            // Apply once through the native per-rule post-core adjustment.
            AttackerFreeStat=a.FreeDamage, DefenderFreeStat=d.FreeArmour
        });
    }
}
