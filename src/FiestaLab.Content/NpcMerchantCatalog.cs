using System.Globalization;
using System.Text;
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

    // Native nrb_Role chooses a distinct table-menu opcode for each ordinary
    // merchant family. SoulStone and Guild use separate handlers/currencies.
    public static ushort? TableMenuOpcode(NpcPlacement npc)
    {
        if(!npc.Role.Equals("Merchant",StringComparison.OrdinalIgnoreCase)) return null;
        return npc.Argument.ToUpperInvariant() switch
        {
            "WEAPON"=>0x3C09,
            "SKILL"=>0x3C0A,
            "ITEM" or "WEAPONTITLE"=>0x3C0B,
            _=>null
        };
    }

    public static bool IsSoulStoneMerchant(NpcPlacement npc) =>
        npc.Role.Equals("Merchant",StringComparison.OrdinalIgnoreCase) &&
        npc.Argument.Equals("SoulStone",StringComparison.OrdinalIgnoreCase);

    public static bool IsOrdinaryTradeMerchant(NpcPlacement npc) =>
        TableMenuOpcode(npc) is 0x3C09 or 0x3C0A ||
        npc.Role.Equals("Merchant",StringComparison.OrdinalIgnoreCase) &&
        npc.Argument.Equals("Item",StringComparison.OrdinalIgnoreCase);

    // All filenames come from trusted installed NPC placements, never a packet.
    public static NpcMerchantCatalog Load(string directory,IEnumerable<NpcPlacement> placements,
        InventoryItemCatalog items)
    {
        var lists=new Dictionary<string,IReadOnlyList<NpcMerchantOffer>>(StringComparer.OrdinalIgnoreCase);
        foreach(var npc in placements.Where(n=>TableMenuOpcode(n).HasValue))
        {
            string name=npc.MobName;
            if(lists.ContainsKey(name)) continue;
            if(string.IsNullOrWhiteSpace(name) || name.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_'))
                throw new InvalidDataException("Invalid merchant list name: "+name);
            string path=Path.Combine(directory,name+".txt");
            if(!File.Exists(path)) continue; // absent table: unsupported dynamic merchant fallback
            if(new FileInfo(path).Length>16*1024*1024) throw new InvalidDataException("Merchant list too large");
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                using var reader=new StreamReader(path,Encoding.GetEncoding(949));
                lists.Add(name,Parse(reader,items));
            }
            catch(InvalidDataException ex)
            {
                throw new InvalidDataException($"Invalid merchant list {name}.txt: {ex.Message}",ex);
            }
        }
        return new(lists);
    }

    // The shared ShineTable reader merges identically named declarations. Native
    // OptionReader creates a new physical table for each #Table, and named lookup
    // selects the first matching block. Keep those boundaries for NPC shops only.
    private sealed record MerchantTableBlock(string Name,List<string> Columns,List<IReadOnlyList<string>> Rows);

    public static IReadOnlyList<NpcMerchantOffer> Parse(TextReader reader,InventoryItemCatalog items)
    {
        var blocks=new List<MerchantTableBlock>();
        var firstByName=new Dictionary<string,MerchantTableBlock>(StringComparer.OrdinalIgnoreCase);
        MerchantTableBlock? current=null;
        bool spaceDelimits=false,hashIsSpace=false;
        while(reader.ReadLine() is { } raw)
        {
            string line=raw.Trim();
            if(line.Length==0 || line.StartsWith(';')) continue;
            var fields=line.Split(spaceDelimits ? new[]{'\t',' '} : new[]{'\t'},
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if(fields.Length==0) continue;
            if(hashIsSpace)
                for(int i=1;i<fields.Length;i++) fields[i]=fields[i].Replace('#',' ').Trim();
            switch(fields[0].ToLowerInvariant())
            {
                case "#delimiter":
                    if(fields.Length>1 && fields[1].Equals("\\x20",StringComparison.OrdinalIgnoreCase)) spaceDelimits=true;
                    break;
                case "#exchange":
                    if(fields.Length>2 && fields[1]=="#" && fields[2].Equals("\\x20",StringComparison.OrdinalIgnoreCase)) hashIsSpace=true;
                    break;
                case "#table":
                    if(fields.Length<2 || blocks.Count>=256) throw new InvalidDataException("Invalid merchant table declaration");
                    current=new(fields[1],[],[]);
                    blocks.Add(current);
                    firstByName.TryAdd(current.Name,current);
                    break;
                case "#columnname":
                    if(current is null) throw new InvalidDataException("Merchant columns without table");
                    current.Columns.Clear();
                    current.Columns.AddRange(fields.Skip(1));
                    break;
                case "#record":
                    if(current is null) throw new InvalidDataException("Merchant record without table");
                    current.Rows.Add(fields.Skip(1).ToArray());
                    break;
                case "#recordin":
                    if(fields.Length<2 || !firstByName.TryGetValue(fields[1],out var target))
                        throw new InvalidDataException("Unknown merchant #recordin table");
                    target.Rows.Add(fields.Skip(2).ToArray());
                    break;
                case "#end":
                    return Project();
            }
        }
        return Project();

        IReadOnlyList<NpcMerchantOffer> Project() =>
            Parse(blocks.Select(b=>new ShineTable {Name=b.Name,Columns=b.Columns,Rows=b.Rows}).ToArray(),items);
    }

    public static IReadOnlyList<NpcMerchantOffer> Parse(IReadOnlyList<ShineTable> tables,InventoryItemCatalog items)
    {
        var offers=new List<NpcMerchantOffer>();
        string[] columns=["Rec","Column00","Column01","Column02","Column03","Column04","Column05"];
        if(tables.Count==0 || tables.Count>256) throw new InvalidDataException("Invalid merchant table count");
        // The numeric tab identifier, not the table's position in the file, identifies
        // the grid. Accept omitted/empty tabs and sort explicitly; do not renumber.
        var tabs=new SortedDictionary<byte,SortedDictionary<byte,IReadOnlyList<string>>>();
        foreach(var table in tables)
        {
            string name=table.Name;
            if(!name.StartsWith("Tab",StringComparison.OrdinalIgnoreCase) ||
                !byte.TryParse(name.AsSpan(3),NumberStyles.None,CultureInfo.InvariantCulture,out byte tab) ||
                !name.Equals("Tab"+tab.ToString("D2",CultureInfo.InvariantCulture),StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Invalid merchant tab name "+name+" (expected Tab00 through Tab255)");
            if(!table.Columns.SequenceEqual(columns,StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException("Invalid merchant schema "+name);
            // Zone's ilo_PacketMake selects by the numeric Rec key. Physical file
            // order is not the key; keep gaps as empty positions in edited data.
            var rows=new SortedDictionary<byte,IReadOnlyList<string>>();
            for(int row=0;row<table.Rows.Count;row++)
            {
                var values=table.Rows[row];
                if(values.Count!=7)
                    throw new InvalidDataException($"Invalid merchant row {name}, row {row+1}: expected 7 fields, got {values.Count}");
                if(!byte.TryParse(values[0],NumberStyles.None,CultureInfo.InvariantCulture,out byte rec))
                    throw new InvalidDataException($"Invalid merchant Rec {name}, row {row+1}: '{values[0]}' (expected 0..255)");
                if(!rows.TryAdd(rec,values))
                    throw new InvalidDataException($"Duplicate merchant Rec {name}: {rec}");
            }
            // A later physical declaration of the same tab is shadowed, not merged
            // or renumbered. Validate each block independently before selecting it.
            tabs.TryAdd(tab,rows);
        }
        foreach(var (tab,rows) in tabs)
        {
            string name="Tab"+tab.ToString("D2",CultureInfo.InvariantCulture);
            foreach(var (rec,values) in rows)
            {
                for(int col=0;col<6;col++)
                {
                    string index=values[col+1];
                    if(index=="-") continue;
                    if(string.IsNullOrWhiteSpace(index)) throw new InvalidDataException("Missing merchant item index");
                    // Native ilo_PacketMake resets the slot index per tab, not per row.
                    int position=rec*6+col;
                    if(position>byte.MaxValue || offers.Count>=1000)
                        throw new InvalidDataException($"Merchant table exceeds native packet representation: {name}, Rec {rec}, Column{col:D2}");
                    offers.Add(new(tab,(byte)position,index,items.FindByIndex(index)?.Id));
                }
            }
        }
        return offers.AsReadOnly();
    }

    public bool Offers(string mobName,ushort itemId) =>
        Find(mobName)?.Any(o=>o.ItemId==itemId)==true;
}
