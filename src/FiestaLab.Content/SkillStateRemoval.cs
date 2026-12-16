namespace FiestaLab.Content;

// Zone.c:306332–306365 builds the category mask; 34872–34903
// marks all/first matching states; 35038–35073 applies Cure's grade cap.
public readonly record struct SkillStateRemoval(int CategoryMask, int? MaximumGrade, bool All)
{
    internal static SkillStateRemoval? FromNative(int effectType,IEnumerable<(int Index,int Value)> slots)
    {
        var entries=slots.Where(s=>s.Index!=0).ToArray();
        if(entries.Select(s=>s.Index).Distinct().Count()!=entries.Length)return null;
        if(effectType==8)
            return entries is [{Index:2,Value:>=0}]?new(0x18,entries[0].Value,false):null;
        if(effectType!=9||entries.Count(s=>s.Index is 8 or 9)!=1)return null;
        int mask=0;
        foreach(var entry in entries)
        {
            switch(entry.Index)
            {
                case 8:case 9:break;
                case 20:mask|=4;break;
                case 21:mask|=32;break;
                case 22:mask|=16;break;
                case 23:mask|=8;break;
                default:return null;
            }
        }
        // Zero-mask enemy dispel and the alternate target branch are not this profile.
        return mask==0?null:new(mask,null,entries.Any(s=>s.Index==8));
    }

    internal bool Matches(AbnormalStateDefinition state)=>state.DispelIndex is >=0 and <32&&
        (CategoryMask&(1<<state.DispelIndex))!=0&&
        (MaximumGrade is null||state.Grade<=MaximumGrade.Value);
}
