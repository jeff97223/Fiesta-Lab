namespace FiestaLab.Content;

// A deliberately narrow interpreter for ordinary weapon-triggered CURSETB.
// This is a data-derived effect profile, not an active character state or
// permission to spawn an otherwise unsupported mob.
public sealed class FlatTbCurseProfile
{
    public int StateId { get; }
    public int StateIndex { get; }
    public int SaveType { get; }
    public int DispelIndex { get; }
    public int SubDispelIndex { get; }
    public uint Strength { get; }
    public int TriggerPermille { get; }
    public uint KeepTimeMs { get; }
    public long NeutralDurationTicks { get; }
    public int TbDelta { get; }

    internal AbnormalEffectProfile Effect {get;}

    private FlatTbCurseProfile(AbnormalStateCatalog catalog,AbnormalStateProfile profile,int rate,uint reduction)
    {
        Effect=new(profile.State,profile.SubState,rate,catalog);
        StateId=profile.State.Id;
        StateIndex=profile.State.StateIndex;
        SaveType=profile.State.SaveType;
        DispelIndex=profile.State.DispelIndex;
        SubDispelIndex=profile.State.SubDispelIndex;
        Strength=profile.SubState.Strength;
        TriggerPermille=rate;
        KeepTimeMs=profile.SubState.KeepTimeMs;
        // Zone.c 10408–10416: default duration adds 999 ms before conversion;
        // long intervals convert whole seconds first. Neutral set effect = 1000.
        long rounded=(long)KeepTimeMs+999;
        NeutralDurationTicks=rounded<60001 ? rounded*10/1000 : rounded/1000*10;
        // Zone.c 8616–8619: action 90 changes the flat TB accumulator.
        TbDelta=-(int)reduction;
    }

    public static FlatTbCurseProfile? Resolve(AbnormalStateCatalog catalog,MobAttackDefinition weapon)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(weapon);
        if(weapon.Index!=0 || weapon.Skill!="-" || weapon.HitType!=1 ||
            weapon.Issues!=WeaponIssue.None || weapon.StatusStrength is <1 or >39 ||
            weapon.StatusRate is <1 or >1000 || string.IsNullOrWhiteSpace(weapon.StatusName) ||
            weapon.StatusName=="-") return null;
        return Interpret(catalog,catalog.Resolve(weapon.StatusName,(uint)weapon.StatusStrength),weapon.StatusRate);
    }

    // For trusted effect producers that explicitly follow a native resistance
    // gate (e.g. skill enchant). No network request or skill authorization here.
    public static FlatTbCurseProfile? ResolveResistibleEffect(AbnormalStateCatalog catalog,
        string stateName,uint strength,int triggerPermille)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if(strength is <1 or >39||triggerPermille is <1 or >1000)return null;
        return Interpret(catalog,catalog.Resolve(stateName,strength),triggerPermille);
    }

    // Restored state uses the original public ID/strength, not an attacker
    // or a new random roll. A restored profile cannot trigger a new attack.
    internal static FlatTbCurseProfile? ResolveSaved(AbnormalStateCatalog catalog,int id,uint strength)
    {
        if(strength is <1 or >39 || catalog.FindById(id) is not {} state) return null;
        return Interpret(catalog,catalog.Resolve(state.Name,strength),0);
    }

    private static FlatTbCurseProfile? Interpret(AbnormalStateCatalog catalog,AbnormalStateProfile? profile,int rate)
    {
        if(profile is null || profile.State.StateIndex is <0 or >=0x318 ||
            profile.State.Duplicate!=0 || profile.State.KeepTimeRatio!=0 ||
            profile.State.KeepTimePower!=0 || profile.SubState.Type!=53 ||
            profile.SubState.SubType!=1 || profile.SubState.KeepTimeMs==0 ||
            profile.SubState.Actions.Count!=4) return null;
        // Do not silently drop a second action or treat a rate as a flat delta.
        var actions=profile.SubState.Actions.Where(a=>a!=default).ToArray();
        if(actions.Length!=1 || actions[0].Index!=90 ||
            actions[0].Argument is 0 or >int.MaxValue) return null;
        return new(catalog,profile,rate,actions[0].Argument);
    }

    // Zone.c 40109–40111: the supplied draw is in [0,1000).
    // No RNG ownership or damage/hit policy is assumed by this interpreter.
    public bool ShouldProc(int roll)
    {
        if(roll is <0 or >=1000) throw new ArgumentOutOfRangeException(nameof(roll));
        return roll<TriggerPermille;
    }
}
