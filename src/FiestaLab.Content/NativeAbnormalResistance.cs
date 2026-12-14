namespace FiestaLab.Content;

// The original AbState dictionary selects a Cluster member by dispel
// category, then overrides it for the two special SubDispelIndex values.
// This slice contains only fixed GradeItemOption contributions. Other
// layers and the separate mob resistance table are not inferred.
public static class NativeAbnormalResistance
{
    public static int FixedGradePermille(NativeGradeBonus grade,int dispelIndex,int subDispelIndex)
        =>subDispelIndex switch
        {
            2=>grade.Slow,
            13=>0, // GTI has no corresponding fixed grade column
            _=>dispelIndex switch
            {
                3=>grade.Disease,
                4=>grade.Poison,
                5=>grade.Curse,
                _=>0
            }
        };

    // Zone.c 17523: native compares the draw to the additive resistance,
    // with no further normalization. 1000 or more resists every draw.
    public static bool Resists(int resistancePermille,int roll)
    {
        if(roll is <0 or >=1000)throw new ArgumentOutOfRangeException(nameof(roll));
        if(resistancePermille<0)throw new ArgumentOutOfRangeException(nameof(resistancePermille));
        return roll<resistancePermille;
    }
}
