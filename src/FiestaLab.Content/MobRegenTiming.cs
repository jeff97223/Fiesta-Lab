namespace FiestaLab.Content;

// The nine signed words in MobBreedSecond.timedist are the original
// RegDelta0, RegSec0, RegDelta1, RegSec1, RegDelta2, RegSec2,
// RegDelta3, RegSec3, RegDelta4 columns. The middle delta supplies
// the initial deadline in mb_Set, not the next-life adjustment.
// Keep the row values immutable and separate from each breeder's clock.
public readonly record struct MobRegenTiming(int Standard,int Minimum,int Maximum,
    int Delta0,int Sec0,int Delta1,int Sec1,int InitialDelay,int Sec2,int Delta3,int Sec3,int Delta4)
{
    public static MobRegenTiming? FromSchedule(int standard,int minimum,int maximum,
        IReadOnlyList<(int Delta,int Sec)> schedule)
    {
        if(schedule.Count!=5)return null; // Partial laboratory input: legacy fixed delay.
        if(standard<0||minimum<0||maximum<minimum)
            throw new InvalidDataException("Invalid regeneration timing");
        return new(standard,minimum,maximum,schedule[0].Delta,schedule[0].Sec,
            schedule[1].Delta,schedule[1].Sec,schedule[2].Delta,schedule[2].Sec,
            schedule[3].Delta,schedule[3].Sec,schedule[4].Delta);
    }

    // Zone.c 148372-148397: comparisons are strict; adjustment accumulates
    // across incarnations. Native currentregensec and bounds are ULONG.
    public int NextSeconds(int current,long lifetimeTenths)
    {
        if(current<0||lifetimeTenths<0)throw new ArgumentOutOfRangeException();
        long seconds=lifetimeTenths/10;
        int delta=seconds<Sec0?Delta0:seconds<Sec1?Delta1:
            seconds>Sec3?Delta4:seconds>Sec2?Delta3:0;
        uint next=unchecked((uint)current+(uint)delta);
        return (int)Math.Clamp(next,(uint)Minimum,(uint)Maximum);
    }
}
