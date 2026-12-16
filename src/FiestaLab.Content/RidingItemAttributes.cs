using System.Buffers.Binary;
using FiestaLab.Core;

namespace FiestaLab.Content;

// The 19-byte ITEMCLASS_RIDING attribute, not a byte-lot or a modern
// Mover entity. Native Zone.c iac_fill2buffer/Fiesta2.bin.c SetStructAttr.
public sealed record RidingItemAttributes(ushort Hunger,uint DeleteTime=0,bool Bound=false,
    uint Hp=0,ushort RareFailCount=0,byte Grade=0,ushort RideNumber=0,bool DuringRide=false):MapItemAttributes
{
    public const uint PermanentTime=0x76bbecff;
    public const int WireSize=19;
    [System.Text.Json.Serialization.JsonIgnore]
    public override bool CanBeGroundItem=>IsValid&&!DuringRide;
    public bool IsValid=>RideNumber<=0x7fff&&(DeleteTime==0||DeleteTime==PermanentTime||DecodeTime(DeleteTime).HasValue);
    public bool IsExpired(DateTimeOffset utcNow)=>DeleteTime!=0&&DeleteTime!=PermanentTime&&
        DecodeTime(DeleteTime) is {} deadline&&utcNow>=deadline;
    public RidingItemAttributes StartLifetime(ushort hours,DateTimeOffset utcNow)
        =>DeleteTime!=0?this:this with {DeleteTime=hours==0?PermanentTime:EncodeTime(utcNow.AddHours(hours))};
    public RidingItemAttributes ChangeHunger(int amount,ushort max)
        =>this with {Hunger=(ushort)Math.Clamp((long)Hunger+amount,0,max)};
    public byte[] Encode()
    {
        if(!IsValid)throw new InvalidDataException("Invalid riding attributes");
        var b=new byte[WireSize];
        BinaryPrimitives.WriteUInt16LittleEndian(b,Hunger);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(2),DeleteTime);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(6),(ushort)(RideNumber|(DuringRide?0x8000:0)));
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8),Bound?1u:0u);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(12),Hp);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(16),RareFailCount);
        b[18]=Grade;
        return b;
    }
    // Native ShineDateTime: year since 2000, month, day, hour, minute.
    // Use UTC for server persistence, explicitly independent of client time.
    public static uint EncodeTime(DateTimeOffset date)
    {
        date=date.ToUniversalTime();
        if(date.Year is <2000 or >2255)throw new ArgumentOutOfRangeException(nameof(date));
        return (uint)(date.Year-2000)|((uint)date.Month<<8)|((uint)date.Day<<13)|
            ((uint)date.Hour<<19)|((uint)date.Minute<<25);
    }
    public static DateTimeOffset? DecodeTime(uint packed)
    {
        try{return new DateTimeOffset(2000+(int)(packed&255),(int)((packed>>8)&31),
            (int)((packed>>13)&63),(int)((packed>>19)&63),(int)(packed>>25),0,TimeSpan.Zero);}
        catch(ArgumentOutOfRangeException){return null;}
    }
}

public sealed record ClassicRidingRules(ushort UseHours,string FeedIndex,ushort FeedGauge,
    ushort MaxHunger,ushort InitialHunger,ushort HungerTickMs,ushort HungerCost,
    ushort CastMs,int CooldownMs)
{
    public bool IsValid=>!string.IsNullOrWhiteSpace(FeedIndex)&&InitialHunger<=MaxHunger&&
        (HungerCost==0||HungerTickMs>0)&&CooldownMs>=0;
}
public readonly record struct RidingGradeTiming(ushort CastReduction,ushort CooldownReduction)
{
    public int Cast(int milliseconds)=>Math.Max(0,milliseconds-(int)((long)milliseconds*CastReduction/1000));
    public int Cooldown(int milliseconds)=>Math.Max(0,milliseconds-(int)((long)milliseconds*CooldownReduction/1000));
}

// Native sp_MoverUpgradeEffect_ON: strict deadline, percentage of each
// maximum, not the current resource or a flat number of HP/SP.
public readonly record struct RidingGradeEffect(ushort RecoveryTickMs,ushort RecoveryPermille,
    string? DismountState,uint DismountStrength)
{
    public long RecoveryDue(int now)=>RecoveryPermille==0?long.MaxValue:(long)now+RecoveryTickMs/100+1;
    public int Recover(int current,int maximum)=>
        (int)Math.Min(maximum,(long)current+(long)maximum*RecoveryPermille/1000);
}
public static class ClassicRideCastGate
{
    // UseItemRide::uib_CanUseItem: ordinary mode 1, or combat mode 2
    // once the skill swing deadline has elapsed.
    public static bool Allows(byte mode,int now,long swingDeadline)=>
        mode==1||mode==2&&now>=swingDeadline;
}
