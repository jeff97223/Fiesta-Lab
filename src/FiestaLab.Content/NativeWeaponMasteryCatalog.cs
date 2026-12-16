using FiestaLab.EmuZone;

namespace FiestaLab.Content;

// Zone.c pmv constructor 54435–54524 and cpl_RecalcParam 55047–55102.
// Packed PassiveSkill row: ID, InxName, Name, WeaponMastery, DemandSk,
// then twelve rate columns at 0x66 and twelve flat columns at 0x96.
internal sealed class NativeWeaponMasteryCatalog
{
    private static readonly string[] Suffixes =
        ["Tmp","Sword1","Hammer1","Sword2","Axe2","Mace1","Bow2","CrossBow2","Wand2","Staff2","Claw","DSword"];
    private readonly Dictionary<ushort,int[]> modifiers=new();

    internal void Add(ushort id,Dictionary<string,object?> row)
    {
        if(!row.ContainsKey("WeaponMastery")||MobCatalog.Number(row,"WeaponMastery")==0)return;
        var values=Suffixes.Select(s=>MobCatalog.Number(row,"MstRt"+s))
            .Concat(Suffixes.Select(s=>MobCatalog.Number(row,"MstPl"+s))).ToArray();
        modifiers.Add(id,values);
    }

    internal CombatWeaponMastery Resolve(IReadOnlyList<ushort>? learned,InventoryItemDefinition? definition)
    {
        if(learned is null||definition?.WeaponType is not int type||definition.TwoHand is not int twoHand)
            return default;
        bool two=(twoHand&1)!=0;
        // Exact offset selections by indexed WeaponTypeEnum, including the
        // native two-hand sword fallback reading the temporary flat as rate.
        int index=(two,type) switch
        {
            (false,1)=>1,(false,13)=>2,(false,5)=>5,
            (true,2)=>6,(true,3)=>9,(true,4)=>4,(true,10)=>7,(true,11)=>8,
            (true,21)=>3,(_,17)=>11,(_,18)=>10,_=>0
        };
        int flat=0,rate=0;
        foreach(var id in learned.Order())
        {
            if(!modifiers.TryGetValue(id,out var values))continue;
            int candidateFlat=values[12+index],candidateRate=values[two&&type==1?12:index];
            if(candidateFlat!=0)flat=candidateFlat;
            if(candidateRate!=0)rate=candidateRate;
        }
        // WorldManager.h:43614–43637: WT_STAFF = 3, WT_WAND = 11.
        return type is 3 or 11 ? new(0,0,flat,rate) : new(flat,rate,0,0);
    }
}
