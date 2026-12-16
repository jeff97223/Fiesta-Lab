using System.Collections.Frozen;
using System.Globalization;

namespace FiestaLab.Diagnostics;

// Source: exact native client command enums and department table.
// Aliases remain explicit; choose the native client-facing death name for 244A.
public static class NativeOpcodeNames
{
    private static readonly FrozenDictionary<ushort,string> Names=Build();
    public static int Count=>Names.Count;
    public static string? Find(ushort opcode)=>Names.GetValueOrDefault(opcode);
    public static void Initialize()=>_ = Names.Count;
    private static FrozenDictionary<ushort,string> Build()
    {
        var map=new Dictionary<ushort,string>();
        foreach(string part in new[]{"a","b"})
        {
            using var stream=typeof(NativeOpcodeNames).Assembly.GetManifestResourceStream(
                "FiestaLab.Diagnostics.na2016-opcodes-"+part+".tsv")
                ??throw new InvalidDataException("Missing native opcode index");
            using var reader=new StreamReader(stream);
            while(reader.ReadLine() is {} line)
            {
                if(line.StartsWith('#')||line.Length==0)continue;
                int tab=line.IndexOf('\t');
                if(tab!=4||!ushort.TryParse(line.AsSpan(0,tab),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out ushort opcode))
                    throw new InvalidDataException("Malformed native opcode index");
                string names=line[(tab+1)..];
                if(map.TryGetValue(opcode,out var previous))
                    names=string.Join(";",previous.Split(';').Concat(names.Split(';')).Distinct(StringComparer.Ordinal));
                map[opcode]=names;
            }
        }
        if(map.Count!=2814)throw new InvalidDataException("Native opcode index count mismatch");
        if(map.TryGetValue(0x244A,out var death)&&death.Split(';').Contains("NC_BAT_REALLYKILL_CMD",StringComparer.Ordinal))
            map[0x244A]="NC_BAT_REALLYKILL_CMD";
        return map.ToFrozenDictionary();
    }
}
