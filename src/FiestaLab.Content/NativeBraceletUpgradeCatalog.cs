using Fiesta.Collab.Core.Models;

namespace FiestaLab.Content;

// BRAccUpgradeInfo.ID -> ItemInfo.BasicUpInx. Native Zone.c
// so_RecalcEquipParam applies BRAccUpdata[upgrade] even at upgrade zero.
public readonly record struct NativeBraceletBonus(int Wc,int Ac,int Ma,int Mr,int ShieldAc);
public sealed class NativeBraceletUpgradeCatalog
{
    private readonly Dictionary<int,NativeBraceletBonus> zero;
    private NativeBraceletUpgradeCatalog(Dictionary<int,NativeBraceletBonus> zero)=>this.zero=zero;
    public int Count=>zero.Count;
    public NativeBraceletBonus? AtZero(int id)=>zero.TryGetValue(id,out var b)?b:null;
    public static NativeBraceletUpgradeCatalog FromTable(TableEntry table)
    {
        if(table.Schema.TableName!="BRAccUpgradeInfo"||table.Schema.SourceFormat!="shn")
            throw new InvalidDataException("Unexpected bracelet upgrade table");
        var rows=new Dictionary<int,NativeBraceletBonus>();
        foreach(var row in table.Rows)
        {
            int id=MobCatalog.Number(row,"ID"),factor=MobCatalog.Number(row,"UpFactor"),
                value=MobCatalog.Number(row,"BRAccUpdata");
            if(id<0||value is <0 or >ushort.MaxValue)throw new InvalidDataException("Invalid bracelet zero profile");
            NativeBraceletBonus bonus=factor switch
            {
                0=>new(0,value,0,0,0),
                1=>new(value,0,0,0,0),
                2=>new(0,0,0,0,value),
                3=>new(0,0,value,0,0),
                4=>new(0,0,0,value,0),
                6=>new(value,0,value,0,0),
                7=>new(0,value,0,value,0),
                _=>throw new InvalidDataException("Unsupported native bracelet upgrade factor")
            };
            if(!rows.TryAdd(id,bonus))throw new InvalidDataException("Duplicate bracelet upgrade profile");
        }
        if(rows.Count==0)throw new InvalidDataException("Empty bracelet upgrade profiles");
        return new(rows);
    }
}
