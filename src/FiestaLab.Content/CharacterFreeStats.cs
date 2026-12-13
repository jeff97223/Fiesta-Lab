using System.Globalization;
using System.Text.Json.Serialization;

namespace FiestaLab.Content;

// The five native CHARSTATDISTSTR bytes are independent of natural class stats.
public readonly record struct CharacterFreeStats(byte Strength, byte Constitution, byte Dexterity, byte Intelligence, byte MentalPower)
{
    [JsonIgnore] public int Spent => Strength+Constitution+Dexterity+Intelligence+MentalPower;
    public byte At(int index)=>index switch {0=>Strength,1=>Constitution,2=>Dexterity,3=>Intelligence,4=>MentalPower,_=>throw new ArgumentOutOfRangeException(nameof(index))};
    public CharacterFreeStats Change(int index,int delta)
    {
        byte value=checked((byte)(At(index)+delta));
        return index switch {0=>this with {Strength=value},1=>this with {Constitution=value},
            2=>this with {Dexterity=value},3=>this with {Intelligence=value},4=>this with {MentalPower=value},_=>throw new ArgumentOutOfRangeException(nameof(index))};
    }
}
public readonly record struct FreeStatEffects(int Wc,int Ac,int Ma,int Mr,int Aim,int Evasion,int Critical,int Block,int Hp,int Sp)
{
    public int AtFlag(byte flag)=>flag switch {0x12=>Wc,0x13=>Ac,0x14=>Ma,0x15=>Mr,0x16=>Aim,0x17=>Evasion,
        0x18=>Critical,0x19=>Block,0x1A=>Hp,0x1B=>Sp,_=>0};
}

// Native CommonParameter.stat[ClassID] and five FreeStat* tables. No inferred curves.
public sealed class CharacterFreeStatCatalog
{
    private readonly Dictionary<int,int[]> budgets;
    private readonly Dictionary<string,Dictionary<int,int[]>> tables;
    public int MaxAllocation {get;}
    private CharacterFreeStatCatalog(int max,Dictionary<int,int[]> budgets,Dictionary<string,Dictionary<int,int[]>> tables)
    { MaxAllocation=max;this.budgets=budgets;this.tables=tables; }
    public int? Budget(int classId,int level)=>budgets.TryGetValue(level,out var row)&&classId>=0&&classId<row.Length?row[classId]:null;
    public FreeStatEffects Effects(CharacterFreeStats s)
    {
        int[] Row(string name,int n)=>tables[name][n];
        var str=Row("FreeStatStrTable",s.Strength);var con=Row("FreeStatConTable",s.Constitution);
        var dex=Row("FreeStatDexTable",s.Dexterity);var intel=Row("FreeStatIntTable",s.Intelligence);
        var men=Row("FreeStatMenTable",s.MentalPower);
        return new(str[0],con[0],intel[0],men[0],dex[0],dex[1],men[1],con[1],con[2],men[2]);
    }
    public static CharacterFreeStatCatalog? Load(string path)=>Parse(File.ReadAllText(path));
    public static CharacterFreeStatCatalog? Parse(string text)
    {
        if(text.Length>1024*1024)throw new InvalidDataException("Free stat table too large");
        var fields=new Dictionary<string,string[]> {
            ["FreeStatStrTable"]=["Stat","WCAbsolute","CheckSum"],
            ["FreeStatIntTable"]=["Stat","MAAbsolute","CheckSum"],
            ["FreeStatDexTable"]=["Stat","THRate","TBRate","CheckSum"],
            ["FreeStatConTable"]=["Stat","ACAbsoulte","BlockRate","MaxHP","CheckSum"],
            ["FreeStatMenTable"]=["Stat","MRAbsolute","CriRate","MaxSP","CheckSum"]};
        var tables=fields.Keys.ToDictionary(k=>k,k=>new Dictionary<int,int[]>(),StringComparer.OrdinalIgnoreCase);
        var budgets=new Dictionary<int,int[]>();
        int max=-1,columns=0;
        string table="";
        int N(string value)=>int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int n)&&n>=0&&n<=ushort.MaxValue?n:throw new InvalidDataException("Invalid free stat number");
        using var reader=new StringReader(text);
        while(reader.ReadLine() is string line)
        {
            var a=line.Split(';',2)[0].Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            if(a.Length==0)continue;
            if(a[0]=="#table"&&a.Length==2){table=a[1];continue;}
            if(table=="Common"&&a[0]=="#record"&&a.Length==3&&a[1]=="MaxFreeStat"){max=N(a[2]);continue;}
            if(table=="StatTable"&&a[0]=="#columnname")
            {
                if(a.Length>5&&a[1]=="level"&&a[2]=="NextExp"&&a[3].Equals("dummy",StringComparison.OrdinalIgnoreCase)&&
                   a[^2]=="ExpLostAtPvP"&&a[^1].Equals("CheckSum",StringComparison.OrdinalIgnoreCase))columns=a.Length-5;
                continue;
            }
            if(table=="StatTable"&&a[0]=="#record"&&columns>0)
            {
                if(a.Length!=columns+5||N(a[1])!=N(a[^1]))throw new InvalidDataException("Invalid free stat budget row");
                var values=a.Skip(3).Take(columns).Select(N).ToArray();
                if(!budgets.TryAdd(N(a[1]),values))throw new InvalidDataException("Duplicate free stat budget");
                continue;
            }
            if(!tables.TryGetValue(table,out var rows))continue;
            if(a[0]=="#columnname"&&!a.Skip(1).SequenceEqual(fields[table],StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException("Invalid free stat schema: "+table);
            if(a[0]!="#record")continue;
            if(a.Length!=fields[table].Length+1||N(a[1])!=N(a[^1])||
                !rows.TryAdd(N(a[1]),a.Skip(2).Take(a.Length-3).Select(N).ToArray()))
                throw new InvalidDataException("Invalid free stat effect row: "+table);
        }
        // Older isolated fixtures can have only the XP columns. Do not invent budgets.
        if(max<0&&tables.Values.All(t=>t.Count==0))return null;
        if(max is <1 or >255||budgets.Count==0||tables.Values.Any(t=>Enumerable.Range(0,max+1).Any(i=>!t.ContainsKey(i))))
            throw new InvalidDataException("Incomplete native free stat tables");
        return new(max,budgets,tables);
    }
}
