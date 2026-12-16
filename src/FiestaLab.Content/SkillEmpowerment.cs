namespace FiestaLab.Content;

// SKILL_EMPOWER: four independent four-bit counters (Zone.h 759399).
// Stored per learned rank; execution aggregates the whole native rank chain.
public readonly record struct SkillEmpowerment(ushort Packed)
{
    public int At(int axis)=>(Packed>>(axis*4))&15;
    public int Total=>At(0)+At(1)+At(2)+At(3);
    public bool IsValid=>At(0)<=5&&At(1)<=5&&At(2)<=5&&At(3)<=5;
    public static SkillEmpowerment From(int damage,int sp,int keep,int cool)
    {
        if(new[]{damage,sp,keep,cool}.Any(v=>v is <0 or >5))
            throw new ArgumentOutOfRangeException(nameof(damage));
        return new((ushort)(damage|(sp<<4)|(keep<<8)|(cool<<12)));
    }
}

public sealed record SkillEmpowermentProfile(IReadOnlyList<int> Limits,
    IReadOnlyList<int> Damage,IReadOnlyList<int> Spirit,IReadOnlyList<int> KeepTime,IReadOnlyList<int> Cooldown)
{
    public static SkillEmpowermentProfile Neutral {get;}=new(new int[4],new int[5],new int[5],new int[5],new int[5]);
    public InstantMagicSkill Apply(InstantMagicSkill basis,SkillEmpowerment total)
    {
        if(!total.IsValid)throw new InvalidDataException("Invalid aggregate skill empowerment");
        int Value(IReadOnlyList<int> values,int axis)=>total.At(axis)==0?0:values[total.At(axis)-1];
        int damage=Value(Damage,0),sp=Value(Spirit,1),keep=Value(KeepTime,2),cool=Value(Cooldown,3);
        // Native nT0 damage is a flat addition to both damage endpoints.
        // nT1 is subtracted from SP; nT2 adds milliseconds to state duration;
        // nT3 reduces both individual and group cooldowns.
        return basis with {Minimum=basis.IsSupport?0:checked(basis.Minimum+damage),Maximum=basis.IsSupport?0:checked(basis.Maximum+damage),
            HealAmount=basis.HealAmount>0?Math.Max(1,checked(basis.HealAmount+damage)):0,
            Sp=Math.Max(0,basis.Sp-sp),SpRateEmpowermentOffset=Math.Max(0,sp-basis.Sp),CooldownMs=Math.Max(0,basis.CooldownMs-cool),
            GroupCooldownMs=Math.Max(0,basis.GroupCooldownMs-cool),EmpoweredKeepTimeMs=(uint)keep};
    }
}
