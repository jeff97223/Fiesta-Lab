using Fiesta.Collab.Core.Models;

namespace FiestaLab.Content;

// The native fixed item grade options are independent of random attributes.
// Rates are additive deltas from 1000, so default is a neutral aggregate.
public readonly record struct NativeGradeBonus(int Str,int Con,int Dex,int Int,int Men,
    int Poison,int Disease,int Curse,int Slow,int HitRateDelta,int BlockRateDelta,
    int Hp,int Sp,int Wc,int Ma)
{
    public NativeGradeBonus Add(NativeGradeBonus b)=>new(
        checked(Str+b.Str),checked(Con+b.Con),checked(Dex+b.Dex),checked(Int+b.Int),checked(Men+b.Men),
        checked(Poison+b.Poison),checked(Disease+b.Disease),checked(Curse+b.Curse),checked(Slow+b.Slow),
        checked(HitRateDelta+b.HitRateDelta),checked(BlockRateDelta+b.BlockRateDelta),
        checked(Hp+b.Hp),checked(Sp+b.Sp),checked(Wc+b.Wc),checked(Ma+b.Ma));
}
public sealed class NativeGradeOptionCatalog
{
    private readonly Dictionary<string,NativeGradeBonus> rows;
    private NativeGradeOptionCatalog(Dictionary<string,NativeGradeBonus> rows)=>this.rows=rows;
    public int Count=>rows.Count;
    public NativeGradeBonus Find(string index)=>rows.GetValueOrDefault(index);
    public static NativeGradeOptionCatalog FromTable(TableEntry table)
    {
        if(table.Schema.TableName!="GradeItemOption"||table.Schema.SourceFormat!="shn")
            throw new InvalidDataException("Unexpected fixed grade option table");
        var rows=new Dictionary<string,NativeGradeBonus>(StringComparer.OrdinalIgnoreCase);
        foreach(var row in table.Rows)
        {
            int N(string key)
            {
                int value=MobCatalog.Number(row,key);
                if(value is <0 or >ushort.MaxValue)throw new InvalidDataException("Invalid grade option "+key);
                return value;
            }
            if(!row.TryGetValue("ItemIndex",out var value)||value is not string index||string.IsNullOrWhiteSpace(index))
                throw new InvalidDataException("Missing grade item index");
            var bonus=new NativeGradeBonus(N("STR"),N("CON"),N("DEX"),N("INT"),N("MEN"),
                N("ResistPoison"),N("ResistDeaseas"),N("ResistCurse"),N("ResistMoveSpdDown"),
                N("ToHitRate")-1000,N("ToBlockRate")-1000,N("MaxHP"),N("MaxSP"),N("WCPlus"),N("MAPlus"));
            if(!rows.TryAdd(index,bonus))throw new InvalidDataException("Duplicate grade item index "+index);
        }
        if(rows.Count==0)throw new InvalidDataException("Empty grade options");
        return new(rows);
    }
}
