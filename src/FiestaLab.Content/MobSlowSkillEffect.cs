namespace FiestaLab.Content;

// The first reviewed player-to-mob effect is the ordinary IceBolt state.
// Preserve the native public ID and state index; no other move/stun effect
// (including IceBlast) is interpreted as this one.
public sealed class MobSlowSkillEffect
{
    public int StateId {get;}
    public int StateIndex {get;}
    public int SubDispelIndex {get;}
    public uint Strength {get;}
    public int TriggerPermille {get;}
    public uint KeepTimeMs {get;}
    public int DurationTenths {get;}
    public int ReductionPermille {get;}
    private MobSlowSkillEffect(AbnormalStateProfile profile,int proc)
    {
        StateId=profile.State.Id;StateIndex=profile.State.StateIndex;
        SubDispelIndex=profile.State.SubDispelIndex;Strength=profile.SubState.Strength;
        TriggerPermille=proc;KeepTimeMs=profile.SubState.KeepTimeMs;
        // smo_SkillBlast supplies the explicit duration to aeo_Set:
        // unlike its zero-duration fallback this path does not add 999 ms.
        DurationTenths=(int)(KeepTimeMs<60001 ? (long)KeepTimeMs*10/1000 : KeepTimeMs/1000*10);
        ReductionPermille=(int)profile.SubState.Actions.Single(a=>a!=default).Argument;
    }

    public static MobSlowSkillEffect? Resolve(AbnormalStateCatalog catalog,string name,uint strength,int proc)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if(name!="StaIceBolt"||strength is <1 or >39||proc is <1 or >1000)return null;
        var profile=catalog.Resolve(name,strength);
        if(profile is null||profile.State.StateIndex is <0 or >=0x318||
            profile.State.Duplicate!=0||profile.State.KeepTimeRatio!=0||profile.State.KeepTimePower!=0||
            profile.State.DispelIndex!=2||profile.State.SubDispelIndex!=2||
            profile.State.PartyRange!=0||profile.State.PartyEnchantNumber!=0||
            profile.State.MainState!="-"||profile.SubState.Type!=19||profile.SubState.SubType!=1||
            profile.SubState.KeepTimeMs<100||profile.SubState.Actions.Count!=4)return null;
        var actions=profile.SubState.Actions.Where(a=>a!=default).ToArray();
        if(actions.Length!=1||actions[0].Index!=88||actions[0].Argument is <1 or >1000)return null;
        return new(profile,proc);
    }

    public bool ShouldProc(int roll)
    {
        if(roll is <0 or >=1000)throw new ArgumentOutOfRangeException(nameof(roll));
        return roll<TriggerPermille;
    }
}
