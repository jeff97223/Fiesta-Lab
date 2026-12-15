namespace FiestaLab.Content;

// NA2016: Zone.c sdb_Load (312688–312699), ShineMob::so_BodySize
// (273901–273905) and player object cast validation (308273–308283).
// Keep the raw SHN range for damage classification and skill descriptions.
public static class NativeObjectSkillRange
{
    public static int? Resolve(int rawRange,int? absoluteSize)
    {
        if(rawRange is <0 or >1_000_000||absoluteSize is <0)return null;
        // Older isolated fixture tables lack AbsoluteSize. Preserve their
        // explicit positive range, but never invent a zero-range target size.
        if(absoluteSize is null)return rawRange>0?rawRange:null;
        long body=(long)absoluteSize.Value*50/1000;
        long attackDistance=(long)rawRange+Math.Max(50,rawRange/10);
        long distance=attackDistance+body;
        long accepted=distance+Math.Min(60,distance/4);
        return accepted<=1_000_000?(int)accepted:null;
    }
}

// Field cast uses the caster's native body size, not a target mob's AbsoluteSize.
// Zone.c 307929–307941 and sdb_Load 312688–312699.
// Caller must supply a known body size already in world units; no guessed fallback.
public static class NativeFieldSkillRange
{
    // NA2016 Zone.exe 0x559910: mov eax,50; ret (matching PDB ShinePlayer).
    public const int PlayerBodySize=50;
    public static int? Resolve(int rawRange,int? casterBodySize)
    {
        if(rawRange is <0 or >1_000_000||casterBodySize is null or <0)return null;
        long attackDistance=(long)rawRange+Math.Max(50,rawRange/10);
        long distance=attackDistance+casterBodySize.Value;
        long accepted=distance+Math.Min(60,distance/4);
        return accepted<=1_000_000?(int)accepted:null;
    }
}
