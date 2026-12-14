using Fiesta.Collab.Core.Models;

namespace FiestaLab.Content;

// Zone.h UseEffectType and ItemUseEffect; Zone.c uie_Load / uib_Effect.
// Keep all three source slots. Unsupported mixed effects must not be partially applied.
public enum NativeItemUseEffect
{
    HpUp=0, SpUp=1, PoisonRemove=2, DiseaseRemove=3, Abstate=4,
    CurseRemove=5, None=6, HpSpAllUp=7, DebuffAllRemove=8, ActionItem=9
}

public readonly record struct ItemUseEffectSlot(NativeItemUseEffect Type, ushort Value);
public readonly record struct ItemDirectRecovery(int Hp,int Sp);
public sealed record ItemUseEffectDefinition(string IndexName, ItemUseEffectSlot A,
    ItemUseEffectSlot B, ItemUseEffectSlot C, string AbstateName, uint AbstateIndex)
{
    public ItemDirectRecovery? DirectRecovery
    {
        get
        {
            int hp=0,sp=0;
            foreach(var effect in new[]{A,B,C})
            {
                switch(effect.Type)
                {
                    case NativeItemUseEffect.HpUp: hp+=effect.Value; break;
                    case NativeItemUseEffect.SpUp: sp+=effect.Value; break;
                    case NativeItemUseEffect.None: break;
                    default: return null;
                }
            }
            return hp>0 || sp>0 ? new ItemDirectRecovery(hp,sp) : null;
        }
    }
}

public sealed class ItemUseEffectCatalog
{
    private readonly Dictionary<string,ItemUseEffectDefinition> definitions;
    private ItemUseEffectCatalog(Dictionary<string,ItemUseEffectDefinition> definitions)
        => this.definitions=definitions;
    public int Count => definitions.Count;
    public int DirectRecoveryCount => definitions.Values.Count(d=>d.DirectRecovery.HasValue);
    public ItemUseEffectDefinition? Find(string indexName) => definitions.GetValueOrDefault(indexName);

    public static ItemUseEffectCatalog FromTable(TableEntry table)
    {
        if(table.Schema.TableName!="ItemUseEffect" || table.Schema.SourceFormat!="shn")
            throw new InvalidDataException("Unexpected item use effect table");
        var definitions=new Dictionary<string,ItemUseEffectDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach(var row in table.Rows)
        {
            string ReadText(string key) => row.TryGetValue(key,out var value) && value is string s
                ? s : throw new InvalidDataException("Missing item use effect "+key);
            ItemUseEffectSlot ReadSlot(string suffix)
            {
                int type=MobCatalog.Number(row,"UseEffect"+suffix);
                int value=MobCatalog.Number(row,"UseValue"+suffix);
                if(type<0 || type>9 || value<0 || value>ushort.MaxValue)
                    throw new InvalidDataException("Invalid item use effect slot "+suffix);
                return new((NativeItemUseEffect)type,(ushort)value);
            }
            string name=ReadText("ItemIndex");
            var abstate=row.TryGetValue("UseAbstateIndex",out var raw) ? raw : null;
            uint index=abstate switch
            {
                uint n=>n, int n when n>=0=>(uint)n, ushort n=>n, byte n=>n,
                long n when n>=0 && n<=uint.MaxValue=>(uint)n,
                ulong n when n<=uint.MaxValue=>(uint)n,
                _=>throw new InvalidDataException("Invalid item use effect state index")
            };
            if(string.IsNullOrWhiteSpace(name) || !definitions.TryAdd(name,
                new(name,ReadSlot("A"),ReadSlot("B"),ReadSlot("C"),ReadText("UseAbstateName"),index)))
                throw new InvalidDataException("Invalid or duplicate item use effect index: "+name);
        }
        if(definitions.Count==0) throw new InvalidDataException("Empty item use effect table");
        return new(definitions);
    }
}
