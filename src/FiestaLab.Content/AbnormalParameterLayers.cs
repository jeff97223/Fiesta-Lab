using FiestaLab.EmuZone;

namespace FiestaLab.Content;

// NA2016 Parameter::Container::c_MakeTotal (Zone.c 164743) keeps
// AbnormalState.Rate and AbnormalState.Plus separate. Rate starts at 1000;
// contributions from concurrent states are additive, not compounded.
// The caller supplies the value AFTER preceding layers and any subsequent
// flat layers explicitly; do not fold these into the underlying item data.
public readonly record struct AbnormalParameterModifier(long Flat,long RateDelta)
{
    public long Rate=>1000+RateDelta;
    public int ApplyCluster(int beforeRate,int laterFlat=0,int minimum=0)
    {
        decimal value=decimal.Truncate((decimal)beforeRate*Rate/1000)+Flat+laterFlat;
        return checked((int)Math.Max(minimum,value));
    }
}

// One immutable aggregate of the active native ActionIndex values.
// WC/MA each apply to BOTH min and max. 39/119 apply to the five
// primary attributes, not directly to WC/AC/MA/MR/TH/TB.
public readonly record struct AbnormalParameterLayers(
    AbnormalParameterModifier Strength,AbnormalParameterModifier Constitution,
    AbnormalParameterModifier Dexterity,AbnormalParameterModifier Intelligence,
    AbnormalParameterModifier MentalPower,AbnormalParameterModifier Wc,
    AbnormalParameterModifier Ac,AbnormalParameterModifier Ma,
    AbnormalParameterModifier Mr,AbnormalParameterModifier Th,
    AbnormalParameterModifier Tb)
{
    public bool ChangesResourceMaximums=>Constitution!=default||MentalPower!=default;

    public CombatAbnormalLayers ToCombatLayers()
    {
        static CombatAbnormalModifier M(AbnormalParameterModifier m)=>new(checked((int)m.Flat),checked((int)m.RateDelta));
        return new(M(Strength),M(Constitution),M(Dexterity),M(Intelligence),M(MentalPower),
            M(Wc),M(Ac),M(Ma),M(Mr),M(Th),M(Tb));
    }

    public static AbnormalParameterLayers FromStates(IEnumerable<ActiveAbnormalState>? states)
        =>states is null?default:FromActions(states.SelectMany(s=>s.Profile.SubState.Actions));

    public static AbnormalParameterLayers FromActions(IEnumerable<AbnormalStateAction> actions)
    {
        // Indices follow the constructor order above. Each native action
        // changes precisely the layer(s) touched by aeo_ParameterEnchant.
        var flat=new long[11];var rate=new long[11];
        foreach(var action in actions)
        {
            long n=action.Argument;
            switch(action.Index)
            {
                case 1:rate[0]+=n;break;
                case 2:flat[0]+=n;break;
                case 3:flat[5]+=n;break;
                case 4:rate[5]+=n;break;
                case 5:flat[6]+=n;break;
                case 6:rate[6]+=n;break;
                case 7:flat[2]+=n;break;
                case 8:flat[10]+=n;break;
                case 9:rate[10]+=n;break;
                case 10:flat[9]+=n;break;
                case 11:rate[9]+=n;break;
                case 12:flat[3]+=n;break;
                case 13:flat[7]+=n;break;
                case 14:flat[4]+=n;break;
                case 15:flat[8]+=n;break;
                case 16:rate[8]+=n;break;
                case 37:rate[3]+=n;break;
                case 39:for(int i=0;i<5;i++)rate[i]+=n;break;
                case 46:rate[7]+=n;break;
                case 73:flat[6]-=n;break;
                case 74:rate[6]-=n;break;
                case 81:flat[2]-=n;break;
                case 83:flat[7]-=n;break;
                case 84:rate[7]-=n;break;
                case 86:flat[8]-=n;break;
                case 87:rate[8]-=n;break;
                case 89:flat[0]-=n;break;
                case 90:flat[10]-=n;break;
                case 91:rate[10]-=n;break;
                case 92:flat[9]-=n;break;
                case 93:rate[9]-=n;break;
                case 94:flat[5]-=n;break;
                case 95:rate[5]-=n;break;
                case 99:rate[4]-=n;break;
                case 119:for(int i=0;i<5;i++)flat[i]+=n;break;
            }
        }
        AbnormalParameterModifier M(int i)=>new(flat[i],rate[i]);
        return new(M(0),M(1),M(2),M(3),M(4),M(5),M(6),M(7),M(8),M(9),M(10));
    }
}
