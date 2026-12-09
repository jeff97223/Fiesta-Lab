using System.Globalization;
using Fiesta.Emu.Zone.Data;

namespace FiestaLab.Content;

// The original NPCItemList/<MobName>.txt declares a grid of six columns per tab.
// Preserve unresolved entries for diagnostics, but never offer an unknown item ID.
public sealed record NpcMerchantOffer(byte Tab,byte Position,string IndexName,ushort? ItemId);

public sealed class NpcMerchantCatalog
{
    private readonly Dictionary<string,IReadOnlyList<NpcMerchantOffer>> lists;
    private NpcMerchantCatalog(Dictionary<string,IReadOnlyList<NpcMerchantOffer>> lists) => this.lists=lists;

    public IReadOnlyList<NpcMerchantOffer>? Find(string mobName) => lists.GetValueOrDefault(mobName);

    public static bool IsSkillMerchant(NpcPlacement npc) =>
        npc.Role.Equals("Merchant",StringComparison.OrdinalIgnoreCase) &&
        npc.Argument.Equals("Skill",StringComparison.OrdinalIgnoreCase);

    // All filenames come from trusted installed NPC placements, never a packet.
    public static NpcMerchantCatalog Load(string directory,IEnumerable<NpcPlacement> placements,
        InventoryItemCatalog items)
    {
        var lists=new Dictionary<string,IReadOnlyList<NpcMerchantOffer>>(StringComparer.OrdinalIgnoreCase);
        foreach(var npc in placements.Where(IsSkillMerchant))
        {
            string name=npc.MobName;
            if(lists.ContainsKey(name)) continue;
            if(string.IsNullOrWhiteSpace(name) || name.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_'))
                throw new InvalidDataException("Invalid merchant list name: "+name);
            string path=Path.Combine(directory,name+".txt");
            if(!File.Exists(path)) continue; // absent table: unsupported dynamic merchant fallback
            if(new FileInfo(path).Length>16*1024*1024) throw new InvalidDataException("Merchant list too large");
            lists.Add(name,Parse(ShineTable.ParseFile(path),items));
        }
        return new(lists);
    }

    public static IReadOnlyList<NpcMerchantOffer> Parse(IReadOnlyList<ShineTable> tables,InventoryItemCatalog items)
    {
        var offers=new List<NpcMerchantOffer>();
        string[] columns=["Rec","Column00","Column01","Column02","Column03","Column04","Column05"];
        if(tables.Count==0 || tables.Count>256) throw new InvalidDataException("Invalid merchant table count");
        for(int tab=0;tab<tables.Count;tab++)
        {
            string name="Tab"+tab.ToString("D2",CultureInfo.InvariantCulture);
            var table=tables.SingleOrDefault(t=>t.Name.Equals(name,StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidDataException("Missing merchant tab "+name);
            if(!table.Columns.SequenceEqual(columns,StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException("Invalid merchant schema "+name);
            for(int row=0;row<table.Rows.Count;row++)
            {
                var values=table.Rows[row];
                if(values.Count!=7 || !int.TryParse(values[0],NumberStyles.None,CultureInfo.InvariantCulture,out int rec) || rec!=row)
                    throw new InvalidDataException("Invalid merchant row "+name);
                for(int col=0;col<6;col++)
                {
                    string index=values[col+1];
                    if(index=="-") continue;
                    if(string.IsNullOrWhiteSpace(index)) throw new InvalidDataException("Missing merchant item index");
                    // Native ilo_PacketMake resets the slot index per tab, not per row.
                    int position=checked(row*6+col);
                    if(position>byte.MaxValue || offers.Count>=1000)
                        throw new InvalidDataException("Merchant table exceeds native packet representation");
                    offers.Add(new((byte)tab,(byte)position,index,items.FindByIndex(index)?.Id));
                }
            }
        }
        return offers.AsReadOnly();
    }

    public bool Offers(string mobName,ushort itemId) =>
        Find(mobName)?.Any(o=>o.ItemId==itemId)==true;
}
