using System.Collections.Concurrent;
using FiestaLab.Core;
namespace FiestaLab.Content;

public readonly record struct CombatRoute(int CharacterId, int MapId, TargetIdentity Identity);
public readonly record struct CharacterSpirit(int Current, int Maximum)
{
    public bool IsValid => Current >= 0 && Maximum >= Current;
}

public readonly record struct CharacterSoulStones(int Hp,int Sp)
{
    public bool IsValid => Hp is >=0 and <=ushort.MaxValue && Sp is >=0 and <=ushort.MaxValue;
}

// Absolute deadlines in memory, remaining ticks in persisted snapshots.
public readonly record struct SoulStoneCooldowns(long Hp,long Sp)
{
    public const int Duration=70;
    public const int ReservationWindow=20;
    public bool IsValidRemaining => Hp is >=0 and <=Duration && Sp is >=0 and <=Duration;
    public long At(bool hp)=>hp?Hp:Sp;
    public SoulStoneCooldowns RelativeTo(int now)=>new(Math.Max(0,Hp-now),Math.Max(0,Sp-now));
}

public readonly record struct CombatCharacterState(CombatRoute Route, PursuitPoint Position, MapPlayerState State)
{
    public CharacterSpirit? Spirit { get; init; }
    public CharacterSoulStones? SoulStones { get; init; }
    public byte? Level { get; init; }
    public CharacterClassStats? ClassStats { get; init; }
    // Transient wire projection only: rebuilt from the current authoritative inventory.
    public CharacterEquipmentParameters? EquipmentParameters { get; init; }
    public CharacterFreeStats FreeStats { get; init; }
    public FreeStatEffects FreeEffects { get; init; }
    public IReadOnlyList<ActiveAbnormalState>? AbnormalStates {get;init;}
    public long StateClock {get;init;}
    public AbnormalResourceBonus ResourceBonus {get;init;}
    public AbnormalParameterLayers ParameterLayers=>AbnormalParameterLayers.FromStates(AbnormalStates);
    public ActiveTbCurse? TbCurse { get; init; }
    public long TbCurseRemainingTicks { get; init; }
    public byte? FreeRemaining { get; init; }
    public CharacterExperienceBand? ExperienceBand { get; init; }
    public IReadOnlyList<ushort>? LearnedSkills { get; init; }
    public IReadOnlyList<ushort>? LearnedPassiveSkills { get; init; }
    public IReadOnlyDictionary<ushort,ushort>? Empowerments {get;init;}
    public long? Money { get; init; }
    public ushort? RideHandle {get;init;}
    public PlayerReinforcedMotion? ForcedMotion {get;init;}
    public long ForcedRevision {get;init;}
}

// Carries trusted catalogue identity without adding paths to the message.
public sealed class MapPreparationException(int mapId,string? mapName,Exception cause)
    : IOException("Native map preparation failed.",cause)
{
    public int MapId {get;}=mapId;
    public string? MapName {get;}=mapName;

    public static bool IsDataFailure(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or FormatException or OverflowException;
}

// Single trusted owner. Factory constructs fresh, optionally populated maps on demand.
public sealed partial class CatalogCombatWorld
{
    private readonly Func<int, CatalogCombatMap> factory;
    private readonly HashSet<int> registered = new();
    private readonly ConcurrentIndex<int, CatalogCombatMap> loaded = new();
    private readonly ConcurrentIndex<int, CombatRoute> routes = new();
    private readonly ConcurrentIndex<int, CharacterInventory> inventories = new();
    private readonly ConcurrentIndex<int,IReadOnlyList<ushort>> learnedSkills = new();
    private readonly ConcurrentIndex<int,IReadOnlyList<ushort>> learnedPassiveSkills = new();
    private readonly ConcurrentIndex<int,Dictionary<ushort,ushort>> empowerments=new();
    private readonly ConcurrentIndex<int,long> money = new();
    private readonly ConcurrentIndex<int, CharacterSpirit> spirits = new();
    private readonly ConcurrentIndex<int, CharacterSoulStones> soulStones = new();
    private readonly ConcurrentIndex<int,SoulStoneCooldowns> stoneDeadlines = new();
    private readonly ConcurrentIndex<int, byte> levels = new();
    private readonly ConcurrentIndex<int,CharacterFreeStats> freeStats = new();
    private readonly ConcurrentIndex<int,AbnormalStateEngine> playerStates = new();
    private readonly ConcurrentIndex<int,AbnormalResourceBonus> resourceBonuses=new();
    private Func<int,byte,CharacterClassStats?>? resourceClassStats;
    private InventoryItemCatalog? resourceItems;
    private CharacterFreeStatCatalog? resourceFreeStats;
    private AbnormalStateCatalog? curseCatalog;
    private AbnormalStateSavePolicies? cursePolicies;
    private readonly ConcurrentIndex<int, Dictionary<int,long>> skillCooldowns = new();
    private readonly ConcurrentIndex<int, int> lastMove = new();
    private readonly ConcurrentIndex<int,long> skillSwingDeadlines=new();
    private sealed record PendingMagic(CombatRoute Route,int MobId,object Target,InstantMagicSkill Skill,
        CharacterClassStats Stats,MagicWeaponPower Weapon,long Due,bool Launched=false,CombatRoute? SupportTarget=null,int SightRadius=0,Func<IEnumerable<CombatRoute>>? AreaPeers=null,PursuitPoint? FieldCenter=null,int? CasterBodySize=null,Func<int,bool>? FieldTargets=null,int Stage=0,long LaunchTick=0);
    private readonly ConcurrentIndex<int,PendingMagic> pendingMagic = new();
    private readonly Dictionary<(int MapId, int Id), CombatPortal> portals = new();
    private readonly ConcurrentIndex<int, PortalPrompt> prompts = new();
    private long promptSequence;
    private long generation;
    private sealed class ConcurrentIndex<TKey,TValue> : ConcurrentDictionary<TKey,TValue> where TKey:notnull
    {
        public void Add(TKey key,TValue value)
        {
            if(!TryAdd(key,value)) throw new InvalidOperationException("Duplicate authoritative index");
        }
        public bool Remove(TKey key)=>TryRemove(key,out _);
    }
    private sealed class MapClock
    {
        public int Tick=-1, Event=-1;
        public long MobMovementMilliseconds=-1;
        public bool Ticking;
    }
    private readonly MapClock legacyClock=new();
    private readonly Dictionary<int,MapClock> mapClocks=new();
    [ThreadStatic] private static CatalogCombatWorld? scopedWorld;
    [ThreadStatic] private static int scopedMap;
    private int? ScopeMap=>ReferenceEquals(scopedWorld,this)?scopedMap:null;
    private MapClock Clock=>ScopeMap is int map?mapClocks[map]:legacyClock;
    private int lastTick {get=>Clock.Tick;set=>Clock.Tick=value;}
    private int lastEvent {get=>Clock.Event;set=>Clock.Event=value;}
    private bool ticking {get=>Clock.Ticking;set=>Clock.Ticking=value;}
    public IReadOnlyList<int> RegisteredMaps=>registered.Order().ToArray();
    internal bool OwnsCurrentScope(CombatRoute route)=>ScopeMap is null||route.MapId==ScopeMap;
    // Call once before starting map actors: factory/catalogue composition is still serial.
    public void PrepareRegisteredMaps()
    {
        foreach(int id in RegisteredMaps)
        {
            var map=Prepare(id,out bool exists);
            if(!exists)loaded.Add(id,map);
        }
    }
    // Serial startup only. No listener or actor may have started, so a failed
    // optional map can be removed atomically with every portal touching it.
    public void PrepareRegisteredMaps(int starterId, Action<int,Exception> skipUnavailable, Action<CombatPortal>? skipPortal=null,bool strict=false)
    {
        OutsideTick();
        ArgumentNullException.ThrowIfNull(skipUnavailable);
        if(!registered.Contains(starterId) || routes.Count != 0)
            throw new InvalidOperationException("Map preparation requires a registered starter and no active routes");
        foreach(int id in RegisteredMaps.OrderBy(id=>id!=starterId))
        {
            try
            {
                var map=Prepare(id,out bool exists);
                if(!exists)loaded.Add(id,map);
            }
            catch(Exception e) when(MapPreparationException.IsDataFailure(e))
            {
                if(id==starterId||strict)throw new MapPreparationException(id,null,e);
                registered.Remove(id);
                mapClocks.Remove(id);
                foreach(var entry in portals.Where(kv=>kv.Value.SourceMapId==id||kv.Value.DestinationMapId==id).ToArray())
                {
                    portals.Remove(entry.Key);
                    skipPortal?.Invoke(entry.Value);
                }
                skipUnavailable(id,e);
            }
        }
    }
    // A synchronous actor operation owns the map for the entire call. No awaits
    // are permitted inside the scope. Cross-map commits own both map gates.
    public T InMap<T>(int mapId,Func<T> operation)
    {
        if(!registered.Contains(mapId))throw new ArgumentException("Unregistered map",nameof(mapId));
        var previousWorld=scopedWorld;int previousMap=scopedMap;
        scopedWorld=this;scopedMap=mapId;
        try{return operation();}
        finally{scopedWorld=previousWorld;scopedMap=previousMap;}
    }
    private Func<CombatRoute,bool>? periodicRewardProgression;
    internal void ConfigurePeriodicRewardProgression(Func<CombatRoute,bool> advance)
    {
        OutsideTick();
        periodicRewardProgression=advance;
    }
    private MapCombatTick CompletePeriodicRewards(MapCombatTick frame)
    {
        if(periodicRewardProgression is null||!frame.PeriodicHits.Any(h=>h.ExperienceAwarded>0))return frame;
        var hits=frame.PeriodicHits.ToArray();
        foreach(var group in hits.Select((hit,index)=>(hit,index)).Where(x=>x.hit.ExperienceAwarded>0).GroupBy(x=>x.hit.Caster))
        {
            foreach(var route in routes.Values.Where(r=>r.MapId==frame.MapId&&r.Identity==group.Key))
                if(periodicRewardProgression(route))
                {
                    int index=group.Last().index;
                    hits[index]=hits[index] with {LevelUp=true};
                }
        }
        return frame with {PeriodicHits=Array.AsReadOnly(hits)};
    }
    // Same actor scope as combat; monotonic elapsed time, bounded catch-up.
    // No advancement on a duplicate or out-of-order clock reading.
    public bool AdvanceMobMovement(int mapId,long nowMilliseconds)
    {
        if(ScopeMap!=mapId||nowMilliseconds<0)throw new ArgumentException("Invalid mob movement clock/scope");
        OutsideTick();
        long previous=Clock.MobMovementMilliseconds;
        if(nowMilliseconds<=previous)return false;
        Clock.MobMovementMilliseconds=nowMilliseconds;
        return loaded[mapId].AdvanceMobMovement(previous<0?0:(int)Math.Min(250,nowMilliseconds-previous),nowMilliseconds);
    }
    public MapCombatTick TickMap(int mapId,int nowTenths,bool fineMobMovement=false)
    {
        if(ScopeMap!=mapId)throw new InvalidOperationException("Map tick requires its actor scope");
        OutsideTick();
        if(nowTenths<0 || nowTenths<=lastTick || nowTenths<lastEvent)
            throw new ArgumentException("Invalid map clock");
        lastTick=nowTenths;ticking=true;
        MapCombatTick result;
        try
        {
            var pulses=AdvancePlayerStates(mapId,nowTenths);
            var map=loaded[mapId];
            result=map.Tick(nowTenths,fineMobMovement) with {PlayerPeriodicHits=pulses};
            foreach(var route in routes.Values.Where(r=>r.MapId==mapId))
                if(playerStates.ContainsKey(route.CharacterId)&&map.Roster.Hp(route.Identity)==0)
                    RetainTbCurse(route.CharacterId,AbnormalStateSaveReason.Death);
        }
        finally{ticking=false;}
        return CompletePeriodicRewards(result);
    }
    public CatalogCombatWorld(Func<int, CatalogCombatMap> factory) =>
        this.factory = factory ?? throw new ArgumentNullException(nameof(factory));

    // Composition-only; old isolated worlds can still operate without these tables.
    public void ConfigureTbCurses(AbnormalStateCatalog catalog,AbnormalStateSavePolicies policies)
    {
        OutsideTick();
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(policies);
        if(curseCatalog is not null || routes.Count!=0 || loaded.Count!=0)
            throw new InvalidOperationException("Curse rules must be configured before world use");
        curseCatalog=catalog;
        cursePolicies=policies;
    }

    // Composition-only trusted catalogue callback. No client-supplied values.
    public void ConfigureResourceParameters(Func<int,byte,CharacterClassStats?> natural,
        InventoryItemCatalog? items=null,CharacterFreeStatCatalog? free=null, StarterSkillCatalog? passiveSkills=null)
    {
        OutsideTick();
        ArgumentNullException.ThrowIfNull(natural);
        if(resourceClassStats is not null||routes.Count!=0)
            throw new InvalidOperationException("Resource parameters must be configured before admission");
        resourceClassStats=natural;resourceItems=items;resourceFreeStats=free;resourcePassiveSkills=passiveSkills;
    }

    private StarterSkillCatalog? resourcePassiveSkills;

    private AbnormalParameterLayers ResourceLayers(int id)
        =>playerStates.TryGetValue(id,out var engine)?engine.ParameterLayersAt(NowTenths):default;

    private AbnormalResourceBonus CalculateResourceBonus(CharacterClassStats natural,
        CharacterEquipmentParameters gear,FreeStatEffects free,AbnormalParameterLayers layers,bool hasSpirit, IReadOnlyList<ushort>? known)
    {
        int passive=hasSpirit?resourcePassiveSkills?.TypedPassiveMaxSp(known)??0:0;
        if(!layers.ChangesResourceMaximums)return new(0,passive);
        var normal=gear.ResourceMaximums(natural,free);
        var effective=gear.ResourceMaximums(natural,free,layers);
        return new(checked(effective.Hp-normal.Hp),hasSpirit?checked(effective.Sp-normal.Sp+passive):0);
    }

    private AbnormalResourceBonus CalculateResourceBonus(int id,byte level,CharacterInventory? inventory,
        CharacterFreeStats free,AbnormalParameterLayers layers,bool hasSpirit, IReadOnlyList<ushort>? restoredSkills=null)
    {
        var known=restoredSkills??learnedPassiveSkills.GetValueOrDefault(id);
        if(!layers.ChangesResourceMaximums)
            return new(0,hasSpirit?resourcePassiveSkills?.TypedPassiveMaxSp(known)??0:0);
        var natural=resourceClassStats?.Invoke(id,level)
            ??throw new InvalidDataException("Missing natural parameters for resource-changing state");
        var gear=inventory is not null&&resourceItems is not null
            ?CharacterEquipmentParameters.FromInventory(inventory,resourceItems):default;
        return CalculateResourceBonus(natural,gear,resourceFreeStats?.Effects(free)??default,layers,hasSpirit,known);
    }

    private void PublishResourceBonus(int id,AbnormalResourceBonus bonus)
    {
        if(bonus==default)resourceBonuses.Remove(id);else resourceBonuses[id]=bonus;
    }

    private void RefreshResourceBonus(CombatRoute route)
    {
        int id=route.CharacterId;
        var old=resourceBonuses.GetValueOrDefault(id);
        var layers=ResourceLayers(id);
        if(old==default&&!layers.ChangesResourceMaximums)return;
        var next=CalculateResourceBonus(id,levels.GetValueOrDefault(id,(byte)1),
            inventories.GetValueOrDefault(id),freeStats.GetValueOrDefault(id),layers,spirits.ContainsKey(id));
        if(next==old)return;
        var roster=loaded[route.MapId].Roster;
        var state=roster.Capture(route.Identity);
        roster.SetMaximumHealth(route.Identity,Math.Max(1,checked(state.MaxHp-old.Hp+next.Hp)));
        if(spirits.TryGetValue(id,out var spirit))
        {
            int maximum=Math.Max(1,checked(spirit.Maximum-old.Sp+next.Sp));
            spirits[id]=new(Math.Min(spirit.Current,maximum),maximum);
        }
        PublishResourceBonus(id,next);
    }

    private AbnormalStateSavePolicies RequireCursePolicies()=>cursePolicies ??
        throw new InvalidDataException("Missing original abnormal state save policies");

    private ActiveTbCurse? CurrentTbCurse(int id)
        =>playerStates.TryGetValue(id,out var slot)?ProjectTb(slot.At(NowTenths).FirstOrDefault(s=>s.Argument(90)>0)):null;
    private static ActiveTbCurse? ProjectTb(ActiveAbnormalState state)=>state.Profile is null?null:
        new(state.Profile.StateId,state.StateIndex,state.Strength,-state.Argument(90),state.StartedAt,state.ExpiresAt,state.Profile.Definition.SaveType);
    public int PlayerStateArgument(TargetIdentity identity,int action)
    {
        foreach(var route in routes.Values)
            if(route.Identity==identity&&playerStates.TryGetValue(route.CharacterId,out var engine))return engine.Sum(action,NowTenths);
        return 0;
    }
    public AbnormalParameterLayers PlayerParameterLayers(TargetIdentity identity)
    {
        foreach(var route in routes.Values)
            if(route.Identity==identity&&playerStates.TryGetValue(route.CharacterId,out var engine))
                return engine.ParameterLayersAt(NowTenths);
        return default;
    }
    private IReadOnlyList<PlayerPeriodicHit> AdvancePlayerStates(int mapId,int now)
    {
        var hits=new List<PlayerPeriodicHit>();
        foreach(var route in routes.Values.Where(r=>r.MapId==mapId).OrderBy(r=>r.CharacterId))
        {
            if(!playerStates.TryGetValue(route.CharacterId,out var engine))continue;
            // Expiration is authoritative before a pulse can use the maxima.
            RefreshResourceBonus(route);
            var roster=loaded[mapId].Roster;
            foreach(var pulse in engine.Advance(now))
            {
                var state=roster.Capture(route.Identity);
                if(state.Hp==0||!state.Eligible)continue;
                int applied=roster.ApplyNonlethalPeriodicDamage(route.Identity,pulse.Damage);
                if(applied>0)hits.Add(new(route.Identity,pulse.StateIndex,applied,roster.Hp(route.Identity)));
                int currentHp=roster.Hp(route.Identity);
                int healed=Math.Min(state.MaxHp-currentHp,pulse.ResolveHpRecovery(state.MaxHp));
                if(healed>0)roster.RestoreLivingHealth(route.Identity,currentHp+healed);
                int restoredSp=0,currentSp=0;
                if(pulse.HealSp>0&&spirits.TryGetValue(route.CharacterId,out var spirit))
                {
                    restoredSp=Math.Min(spirit.Maximum-spirit.Current,pulse.HealSp);
                    currentSp=spirit.Current+restoredSp;
                    if(restoredSp>0)spirits[route.CharacterId]=spirit with {Current=currentSp};
                }
                if(healed>0||restoredSp>0)hits.Add(new(route.Identity,pulse.StateIndex,0,currentHp+healed)
                    {RecoveredHp=healed,RecoveredSp=restoredSp,Sp=currentSp});
            }
            if(engine.At(now).Count==0)playerStates.Remove(route.CharacterId);
        }
        return hits.AsReadOnly();
    }
    // Trusted producer, never an arbitrary client state request.
    public bool TryApplyPlayerState(CombatRoute route,AbnormalEffectProfile profile,TargetIdentity caster,int roll,uint extraKeepTimeMs=0,long? durationOverrideTenths=null,bool nativeDefaultDuration=false,PursuitPoint? fieldCenter=null,int passiveBuffRate=0)
        =>ApplyPlayerStateCore(route,profile,caster,roll,extraKeepTimeMs,durationOverrideTenths,nativeDefaultDuration,fieldCenter,null,passiveBuffRate);

    private bool ApplyPlayerStateCore(CombatRoute route,AbnormalEffectProfile profile,TargetIdentity caster,int roll,
        uint extraKeepTimeMs,long? durationOverrideTenths,bool nativeDefaultDuration,PursuitPoint? fieldCenter,PursuitPoint? mobSource,int passiveBuffRate=0)
    {
        if(!Current(route)||!OwnsCurrentScope(route)||loaded[route.MapId].Roster.Hp(route.Identity)<=0||curseCatalog is null)return false;
        var expected=AbnormalEffectProfile.Resolve(curseCatalog,profile.Definition.Name,profile.Strength,profile.TriggerPermille,true)??FlatTbCurseProfile.ResolveResistibleEffect(curseCatalog,profile.Definition.Name,profile.Strength,profile.TriggerPermille)?.Effect;
        if(expected is null||expected.StateId!=profile.StateId||RequireCursePolicies().Find(expected.Definition.SaveType) is null||!expected.ShouldProc(roll))return false;
        if(AbnormalParameterLayers.FromActions(expected.SubState.Actions).ChangesResourceMaximums&&
            resourceClassStats?.Invoke(route.CharacterId,levels.GetValueOrDefault(route.CharacterId,(byte)1)) is null)return false;
        var map=loaded[route.MapId];
        PursuitPoint? source=null;
        if(expected.ForcedAction is {} action)
        {
            // 109 requires a validated field center and a real caster.
            // Ordinary monster swings supply their own authoritative origin.
            if(mobSource is {} origin)source=origin;
            else if(map.Roster.Find(caster) is {Alive:true,Eligible:true} actor)
                source=new PursuitPoint(actor.X,actor.Y);
            else return false;
            if(action.Index==109)
            {
                if(mobSource.HasValue||fieldCenter is not {} spot)return false;
                source=spot;
            }
            if(source is not {X:>=0 and <=1_000_000,Y:>=0 and <=1_000_000})return false;
        }
        var engine=playerStates.GetValueOrDefault(route.CharacterId)??new AbnormalStateEngine();
        if(!engine.TryApply(expected,caster,NowTenths,extraKeepTimeMs,durationOverrideTenths,nativeDefaultDuration,passiveBuffRate))return false;
        playerStates[route.CharacterId]=engine;
        // Native reinforced pre-attach cuts preparation, even Type 68.
        // Do not cancel a committed projectile.
        if(expected.ForcedAction.HasValue||engine.AttackRestrictedAt(NowTenths))CancelMagic(route);
        if(expected.ForcedAction.HasValue&&source is {} center)
        {
            map.MarkPlayerForcedImpact(route.Identity);
            prompts.Remove(route.CharacterId);
            var active=engine.At(NowTenths).Single(s=>s.StateIndex==expected.StateIndex);
            if(!engine.EntangleRestrictedAt(NowTenths)&&active.Profile.ForcedAction is {} actual)
                map.BeginPlayerForcedMotion(route.Identity,center,(int)actual.Argument,active.Profile.KeepTimeMs,
                    actual.Index is 79 or 109,NowTenths);
        }
        else if(engine.EntangleRestrictedAt(NowTenths))map.CancelPlayerForcedMotion(route.Identity);
        RefreshResourceBonus(route);
        return true;
    }
    public void ApplyMobState(TargetIdentity identity,AbnormalEffectProfile profile,int roll,int nowTenths,PursuitPoint? origin=null)
    {
        if(!ticking||nowTenths!=NowTenths)throw new InvalidOperationException("State impact must belong to current world tick");
        foreach(var route in routes.Values)if(route.Identity==identity&&OwnsCurrentScope(route))
        {
            _=ApplyPlayerStateCore(route,profile,default,roll,0,null,true,null,origin);return;
        }
    }

    // Read-only during serial simulation, generation-qualified like CombatInputs.
    internal IReadOnlyList<ushort>? LearnedPassives(TargetIdentity identity)
        => CombatInputs(identity) is {} inputs ? learnedPassiveSkills.GetValueOrDefault(inputs.CharacterId) : null;

    public PermanentPassive PassiveParameters(TargetIdentity identity)
        => CombatInputs(identity) is {} inputs
            ? resourcePassiveSkills?.PassiveParameters(learnedPassiveSkills.GetValueOrDefault(inputs.CharacterId))??default
            : default;

    public int CombatTbDelta(TargetIdentity identity)
    {
        if(playerStates.Count==0) return 0;
        foreach(var route in routes.Values)
            if(route.Identity==identity)
                return loaded[route.MapId].Roster.Hp(identity)>0
                    ? (int)Math.Clamp(PlayerParameterLayers(identity).Tb.Flat,int.MinValue,int.MaxValue) : 0;
        return 0;
    }

    // Trusted domain entry point only; not a network request. The impact
    // scheduler will own the call and its roll in a separate integration.
    public TbCurseTransition? TryApplyTbCurse(CombatRoute route,FlatTbCurseProfile profile,int roll)
    {
        OutsideTick();
        return ApplyTbCurse(route,profile,roll);
    }

    // Trusted entry point for effects whose original call site checks
    // resistance (skill enchant / battle routine). Ordinary mob swings
    // use ApplyMobTbCurse instead: their native routine omits this gate.
    public TbCurseTransition? TryApplyResistibleTbCurse(CombatRoute route,FlatTbCurseProfile profile,
        int procRoll,Func<int> resistanceRoll,InventoryItemCatalog catalog)
    {
        OutsideTick();
        ArgumentNullException.ThrowIfNull(resistanceRoll);
        ArgumentNullException.ThrowIfNull(catalog);
        if(catalog.GradeOptions is null)throw new InvalidDataException("Missing fixed grade resistance table");
        return ApplyTbCurse(route,profile,procRoll,()=>
        {
            if(!inventories.TryGetValue(route.CharacterId,out var inventory))
                throw new InvalidDataException("Missing authoritative resistance inventory");
            var grade=CharacterEquipmentParameters.FromInventory(inventory,catalog).Grade;
            int rate=NativeAbnormalResistance.FixedGradePermille(grade,profile.DispelIndex,profile.SubDispelIndex);
            return NativeAbnormalResistance.Resists(rate,resistanceRoll());
        });
    }

    // Trusted synchronous impact sink. Never run from an incoming packet.
    public void ApplyMobTbCurse(TargetIdentity identity,FlatTbCurseProfile profile,int roll,int nowTenths)
    {
        if(!ticking || nowTenths!=NowTenths)
            throw new InvalidOperationException("Curse impact must belong to current world tick");
        foreach(var route in routes.Values)
            if(route.Identity==identity)
            {
                _=ApplyTbCurse(route,profile,roll);
                return;
            }
    }

    private TbCurseTransition? ApplyTbCurse(CombatRoute route,FlatTbCurseProfile profile,int roll,Func<bool>? resist=null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if(!Current(route) || loaded[route.MapId].Roster.Hp(route.Identity)<=0) return null;
        if(curseCatalog is null || RequireCursePolicies().Find(profile.SaveType) is null)
            throw new InvalidDataException("Missing original curse rules");
        var expected=FlatTbCurseProfile.ResolveSaved(curseCatalog,profile.StateId,profile.Strength);
        if(expected is null || expected.StateIndex!=profile.StateIndex ||
            expected.SaveType!=profile.SaveType || expected.TbDelta!=profile.TbDelta ||
            expected.DispelIndex!=profile.DispelIndex||expected.SubDispelIndex!=profile.SubDispelIndex||
            expected.NeutralDurationTicks!=profile.NeutralDurationTicks)
            throw new InvalidDataException("Curse profile does not match world catalogue");
        var old=CurrentTbCurse(route.CharacterId);
        bool proc=profile.ShouldProc(roll);
        if(!proc)return new(TbCurseApplyKind.NoProc,null,old);
        if(resist?.Invoke()==true)return new(TbCurseApplyKind.Resisted,null,old);
        var slot=playerStates.GetValueOrDefault(route.CharacterId)??new AbnormalStateEngine();
        if(!slot.TryApply(profile.Effect,default,NowTenths,durationOverrideTenths:profile.NeutralDurationTicks))return new(TbCurseApplyKind.WeakerIgnored,null,old);
        playerStates[route.CharacterId]=slot;
        RefreshResourceBonus(route);
        return new(old is null?TbCurseApplyKind.Applied:TbCurseApplyKind.Renewed,null,CurrentTbCurse(route.CharacterId));
    }

    private SavedTbCurse? CaptureTbCurse(int id,bool alive)
    {
        if(CurrentTbCurse(id) is not {} state)return null;
        var policy=RequireCursePolicies().Find(state.SaveType)??throw new InvalidDataException("Unknown abnormal save policy");
        return policy.Logoff&&(alive||policy.Death)?new SavedTbCurse(state.StateId,state.Strength,NowTenths-state.StartedAt,state.ExpiresAt-NowTenths):null;
    }

    private void RetainTbCurse(int id,AbnormalStateSaveReason reason)
    {
        if(playerStates.TryGetValue(id,out var slot))
        {
            slot.Retain(NowTenths,RequireCursePolicies(),reason);
            if(slot.At(NowTenths).Count==0)playerStates.Remove(id);
            if(routes.TryGetValue(id,out var route))RefreshResourceBonus(route);
        }
    }

    public int RegisteredCount => registered.Count;
    public int LoadedCount => loaded.Count;
    public int PlayerCount => routes.Count;
    public int ActiveMapCount => loaded.Values.Count(m => m.Roster.Count != 0);
    public bool IsLoaded(int id) => loaded.ContainsKey(id);
    // Native door changes are server/script actions serialized by the map owner.
    // No arbitrary client opcode or portal action can toggle these masks.
    public bool SetMapDoor(int mapId,string name,bool open)
    {
        OutsideTick();
        if(ScopeMap!=mapId)throw new InvalidOperationException("Door mutation requires owning map scope");
        return loaded.TryGetValue(mapId,out var map)&&map.SetDoor(name,open);
    }
    public bool? MapDoorOpen(int mapId,string name)
    {
        if(ScopeMap!=mapId)throw new InvalidOperationException("Door query requires owning map scope");
        return loaded.TryGetValue(mapId,out var map)?map.DoorOpen(name):null;
    }
    public IReadOnlyList<string> MapDoorNames(int mapId)
    {
        if(ScopeMap!=mapId)throw new InvalidOperationException("Door query requires owning map scope");
        return loaded.TryGetValue(mapId,out var map)?map.DoorNames:Array.Empty<string>();
    }
    public bool ResetMapDoors(int mapId)
    {
        OutsideTick();
        if(ScopeMap!=mapId)throw new InvalidOperationException("Door reset requires owning map scope");
        if(!loaded.TryGetValue(mapId,out var map))return false;
        map.CloseAllDoors();return true;
    }
    public bool IsRegistered(int id) => registered.Contains(id);
    public int LastTickTenths => lastTick;
    internal int NowTenths => Math.Max(0, Math.Max(lastTick, lastEvent));
    internal int[] ConnectedCharacterIds()
    {
        OutsideTick();
        return routes.Values.Where(r=>ScopeMap is null || r.MapId==ScopeMap).Select(r=>r.CharacterId).Order().ToArray();
    }
    public CombatRoute? RouteOf(int characterId) => routes.TryGetValue(characterId, out var route) ? route : null;
    private void OutsideTick()
    {
        if (ticking) throw new InvalidOperationException("Reentrant world operation");
    }
    private bool Current(CombatRoute route) =>
        routes.TryGetValue(route.CharacterId, out var current) && current == route;
    private CatalogCombatMap Prepare(int mapId, out bool alreadyLoaded)
    {
        alreadyLoaded = loaded.TryGetValue(mapId, out var existing);
        if (existing is not null) return existing;
        var fresh = factory(mapId) ?? throw new InvalidOperationException("Null map factory result");
        if (fresh.MapId != mapId || fresh.Roster.Count != 0)
            throw new InvalidOperationException("Factory must supply a fresh requested map");
        fresh.InitializePopulationClock(NowTenths);
        return fresh;
    }
    public void Register(int mapId)
    {
        OutsideTick();
        if (mapId <= 0 || !registered.Add(mapId)) throw new ArgumentException("Invalid or duplicate map");
        mapClocks.Add(mapId,new());
    }
    public Outcome Join(int characterId, int mapId, ushort handle, PursuitPoint arrival,
        int maxHp, long initialExperience = 0, int initialItems = 0)
    {
        OutsideTick();
        if (characterId <= 0 || !registered.Contains(mapId) || routes.ContainsKey(characterId) ||
            handle == 0 || maxHp <= 0 || initialExperience < 0 || initialItems is < 0 or > 10)
            return Outcome.Invalid;
        var identity = new TargetIdentity(handle, Interlocked.Increment(ref generation));
        var map = Prepare(mapId, out bool exists);
        var result = map.AcceptPlayer(identity, arrival,
            new(maxHp, maxHp, new(initialExperience, initialItems), true, 0));
        if (result != Outcome.Ok) return result;
        if (!exists) loaded.Add(mapId, map);
        routes.Add(characterId, new(characterId, mapId, identity));
        return Outcome.Ok;
    }
    public CombatCharacterState Capture(CombatRoute route)
    {
        if (!Current(route)) throw new KeyNotFoundException("Stale or absent character route");
        var roster = loaded[route.MapId].Roster;
        var p = roster.Find(route.Identity) ?? throw new InvalidOperationException("Route invariant broken");
        return new CombatCharacterState(route, new(p.X,p.Y), roster.Capture(route.Identity))
        {
            Spirit = spirits.TryGetValue(route.CharacterId, out var spirit) ? spirit : null,
            SoulStones = soulStones.TryGetValue(route.CharacterId,out var stones)?stones:null,
            Level = levels.TryGetValue(route.CharacterId, out byte level) ? level : null,
            FreeStats = freeStats.GetValueOrDefault(route.CharacterId),
            AbnormalStates=playerStates.TryGetValue(route.CharacterId,out var engine)?engine.At(NowTenths):Array.Empty<ActiveAbnormalState>(),
            StateClock=NowTenths,
            ResourceBonus=resourceBonuses.GetValueOrDefault(route.CharacterId),
            TbCurse = CurrentTbCurse(route.CharacterId),
            TbCurseRemainingTicks = CurrentTbCurse(route.CharacterId) is {} curse ? curse.ExpiresAt-NowTenths : 0,
            LearnedSkills=learnedSkills.GetValueOrDefault(route.CharacterId),
            LearnedPassiveSkills=learnedPassiveSkills.GetValueOrDefault(route.CharacterId),
            Empowerments=empowerments.TryGetValue(route.CharacterId,out var emp)?new Dictionary<ushort,ushort>(emp):null,
            RideHandle=MountedRide(route)?.Handle,
            ForcedMotion=loaded[route.MapId].PlayerForcedMotion(route.Identity),
            ForcedRevision=loaded[route.MapId].PlayerForceRevision(route.Identity),
            Money=money.TryGetValue(route.CharacterId,out long balance)?balance:null
        };
    }
    internal IReadOnlyList<VisibleMob> CaptureVisibleMobs(CombatRoute route, int radius)
    {
        OutsideTick();
        if (!Current(route)) throw new KeyNotFoundException("Stale or absent character route");
        return loaded[route.MapId].CaptureVisibleMobs(route.Identity, radius,NowTenths);
    }

    internal ushort? ReserveTargetHpOrder(CombatRoute route,int mobId)
    {
        OutsideTick();
        return Current(route)?loaded[route.MapId].ReserveTargetHpOrder(mobId):null;
    }

    internal IReadOnlyList<MapLootDrop> CaptureVisibleItemDrops(CombatRoute route, int radius)
    {
        OutsideTick();
        if (!Current(route)) throw new KeyNotFoundException("Stale or absent character route");
        var drops=loaded[route.MapId].CaptureVisibleItemDrops(route.Identity, radius);
        // A timed item can expire while on the ground. It must not be
        // offered as collectible or have its lifetime restarted.
        var utc=classicUtc();
        return drops.Where(d=>d.Item?.Attributes is not RidingItemAttributes ride||!ride.IsExpired(utc)).ToArray();
    }

    // Trusted projection lookup: distinguish absence from merely out of sight.
    internal bool GroundDropExists(int mapId, long dropId) =>
        loaded.TryGetValue(mapId, out var map) && map.FindDrop(dropId).HasValue;

    // Read-only inputs for damage callbacks, also during the serial simulation tick.
    // No map/roster mutation or client-supplied identity is involved.
    internal (int CharacterId, byte Level, CharacterInventory? Inventory, CharacterFreeStats FreeStats)? CombatInputs(TargetIdentity identity)
    {
        foreach (var route in routes.Values)
            if (route.Identity == identity)
                return (route.CharacterId, levels.GetValueOrDefault(route.CharacterId,(byte)1),
                    inventories.TryGetValue(route.CharacterId,out var inventory) ? inventory.Copy() : null,
                    freeStats.GetValueOrDefault(route.CharacterId));
        return null;
    }

    internal CharacterInventory? CaptureInventory(CombatRoute route)
    {
        OutsideTick();
        return Current(route) && inventories.TryGetValue(route.CharacterId, out var inventory)
            ? inventory.Copy() : null;
    }

    internal Outcome MoveBagStack(CombatRoute route, ushort source, ushort destination)
    {
        OutsideTick();
        if (!Current(route) || !inventories.TryGetValue(route.CharacterId, out var inventory))
            return Outcome.Missing;
        if(RideSlotLocked(route,source)||RideSlotLocked(route,destination))return Outcome.Blocked;
        var next = inventory.MoveBagStack(source, destination);
        if (next is null) return Outcome.Invalid;
        inventories[route.CharacterId] = next;
        return Outcome.Ok;
    }

    internal Outcome RelocateBagStack(CombatRoute route,ushort source,ushort destination,
        InventoryItemCatalog? catalog,int capacity,uint? splitLot,Action<CombatCharacterSnapshot> save)
    {
        OutsideTick();
        if(!Current(route)||!inventories.TryGetValue(route.CharacterId,out var inventory))return Outcome.Missing;
        var state=Capture(route).State;
        if(!state.Eligible||state.Hp<=0)return Outcome.Invalid;
        if(RideSlotLocked(route,source)||RideSlotLocked(route,destination))return Outcome.Blocked;
        var result=inventory.PlanBagRelocation(source,destination,catalog,capacity,splitLot,out var next,out _);
        if(result!=Outcome.Ok||next is null)return result==Outcome.Ok?Outcome.Invalid:result;
        save(CaptureSnapshot(route) with {Inventory=next});
        inventories[route.CharacterId]=next;
        return Outcome.Ok;
    }

    internal Outcome ChangeEquipment(CombatRoute route, Func<CharacterInventory, CharacterInventory?> change,
        Action<CombatCharacterSnapshot> save,InventoryItemCatalog? catalog=null)
    {
        OutsideTick();
        if (!Current(route) || !inventories.TryGetValue(route.CharacterId, out var inventory))
            return Outcome.Missing;
        var state = Capture(route).State;
        if (state.Hp == 0 || !state.Eligible) return Outcome.Invalid;
        var next = change(inventory);
        if (next is null) return Outcome.Invalid;
        if(classicRides.TryGetValue(route.CharacterId,out var ride)&&
            !next.Cells.Contains(ride.Cell))return Outcome.Blocked;
        PersistEquipmentChange(route,inventory,next,catalog,save);
        return Outcome.Ok;
    }

    // Save inventory and resource maxima atomically before publishing.
    // Preserve current HP/SP, clamp only on a reduction; never refill.
    private void PersistEquipmentChange(CombatRoute route,CharacterInventory before,CharacterInventory after,
        InventoryItemCatalog? catalog,Action<CombatCharacterSnapshot> save)
    {
        var snapshot=CaptureSnapshot(route);
        if(catalog?.GradeOptions is not null)
        {
            var old=CharacterEquipmentParameters.FromInventory(before,catalog);
            var next=CharacterEquipmentParameters.FromInventory(after,catalog);
            var bonus=CalculateResourceBonus(route.CharacterId,levels.GetValueOrDefault(route.CharacterId,(byte)1),
                after,snapshot.FreeStats,ResourceLayers(route.CharacterId),snapshot.Spirit.HasValue);
            int hpMax=checked(snapshot.MaxHp+next.GradeHp-old.GradeHp+bonus.Hp-snapshot.ResourceBonus.Hp);
            if(hpMax<=0)throw new InvalidDataException("Invalid equipment maximum HP");
            var spirit=snapshot.Spirit;
            if(spirit is {} sp)
            {
                int spMax=Math.Max(1,checked(sp.Maximum+next.GradeSp-old.GradeSp+bonus.Sp-snapshot.ResourceBonus.Sp));
                spirit=new CharacterSpirit(Math.Min(sp.Current,spMax),spMax);
            }
            snapshot=snapshot with {MaxHp=hpMax,Hp=Math.Min(snapshot.Hp,hpMax),Spirit=spirit,ResourceBonus=bonus};
        }
        save(snapshot with {Inventory=after});
        inventories[route.CharacterId]=after;
        PublishResourceBonus(route.CharacterId,snapshot.ResourceBonus);
        loaded[route.MapId].Roster.SetMaximumHealth(route.Identity,snapshot.MaxHp);
        if(snapshot.Spirit is {} currentSp)spirits[route.CharacterId]=currentSp;
    }

    // Single-owner local transaction: persist both inventory and skill list in
    // the same atomic snapshot BEFORE publishing the new in-memory state.
    // The roster has validated the original item and skill definitions.
    internal Outcome LearnFromScroll(CombatRoute route,ushort slot,ushort itemId,ushort skillId,
        Action<CombatCharacterSnapshot> save,SkillScrollUseTiming? useTiming=null,int now=0,bool passive=false)
    {
        OutsideTick();
        var registry=passive?learnedPassiveSkills:learnedSkills;
        if(!Current(route) || !inventories.TryGetValue(route.CharacterId,out var inventory) ||
            !registry.TryGetValue(route.CharacterId,out var known)) return Outcome.Missing;
        var state=Capture(route).State;
        if(!state.Eligible || state.Hp==0 || known.Contains(skillId)) return Outcome.Invalid;
        var next=inventory.ConsumeBagItem(slot,itemId);
        if(next is null) return Outcome.Invalid;
        var nextSkills=Array.AsReadOnly(known.Append(skillId).Order().ToArray());
        var snapshot=CaptureSnapshot(route) with {Inventory=next};
        if(passive)
        {
            var bonus=CalculateResourceBonus(route.CharacterId,snapshot.Level??1,next,snapshot.FreeStats,
                ResourceLayers(route.CharacterId),snapshot.Spirit.HasValue,nextSkills);
            if(snapshot.Spirit is {} sp)
            {
                int maximum=Math.Max(1,checked(sp.Maximum-snapshot.ResourceBonus.Sp+bonus.Sp));
                snapshot=snapshot with {Spirit=new CharacterSpirit(Math.Min(sp.Current,maximum),maximum)};
            }
            snapshot=snapshot with {LearnedPassiveSkills=nextSkills,ResourceBonus=bonus};
        }
        else snapshot=snapshot with {LearnedSkills=nextSkills};
        Dictionary<int,long>? useRemaining=null;
        if(useTiming is {} timing)
        {
            if(!PotionCooldownAvailable(route,timing.Id,now))return Outcome.Cooldown;
            useRemaining=CaptureSkillCooldowns(route.CharacterId,now)??new();
            if(timing.CooldownMs/100>0)useRemaining[timing.Id]=timing.CooldownMs/100;
            snapshot=snapshot with {SkillCooldowns=useRemaining.Count==0?null:useRemaining};
        }
        save(snapshot);
        inventories[route.CharacterId]=next;
        registry[route.CharacterId]=nextSkills;
        if(passive)
        {
            PublishResourceBonus(route.CharacterId,snapshot.ResourceBonus);
            if(snapshot.Spirit is {} sp)spirits[route.CharacterId]=sp;
        }
        if(useRemaining is not null)
        {
            skillCooldowns[route.CharacterId]=useRemaining.ToDictionary(k=>k.Key,k=>k.Value+now);
            lastEvent=now;
        }
        return Outcome.Ok;
    }

    // The trusted merchant layer must establish the NPC, current menu and offer first.
    // Debit and new item are committed together; no arbitrary grant or client price.
    internal Outcome PurchaseMerchantItem(CombatRoute route,InventoryItemDefinition item,uint lot,int capacity,
        Action<CombatCharacterSnapshot> save,out CharacterItemCell? acquired)
    {
        OutsideTick();
        acquired=null;
        if(!Current(route) || !inventories.TryGetValue(route.CharacterId,out var inventory) ||
            !money.TryGetValue(route.CharacterId,out long balance)) return Outcome.Missing;
        var state=Capture(route).State;
        if(!state.Eligible || state.Hp==0 || !PlainMerchantItem.CanBuy(item,lot) ||
            lot>(ulong)(balance/item.BuyPrice.GetValueOrDefault())) return Outcome.Invalid;
        var result=inventory.PlanMerchantPurchase(item,lot,capacity,out var next,out var added,out long cost);
        if(result!=Outcome.Ok) return result;
        if(next is null || added is null || cost>balance) return Outcome.Invalid;
        long remaining=balance-cost;
        save(CaptureSnapshot(route) with {Inventory=next,Money=remaining});
        money[route.CharacterId]=remaining;
        inventories[route.CharacterId]=next;
        acquired=added;
        return Outcome.Ok;
    }

    // Native 5005 refusal codes; the trusted session verifies the current NPC.
    internal ushort PurchaseSoulStones(CombatRoute route,bool hp,ushort count,
        SoulStoneDefinition definition,Action<CombatCharacterSnapshot> save)
    {
        OutsideTick();
        if(!Current(route) || !soulStones.TryGetValue(route.CharacterId,out var stock) ||
            !money.TryGetValue(route.CharacterId,out long balance) ||
            !definition.IsValid || !Capture(route).State.Eligible || Capture(route).State.Hp==0)
            return 0x741;
        int current=hp?stock.Hp:stock.Sp;
        if(count==0 || current+count>definition.Capacity) return 0x742;
        long cost=(long)definition.UnitPrice*count;
        if(cost>balance) return 0x743;
        var next=hp?stock with {Hp=current+count}:stock with {Sp=current+count};
        save(CaptureSnapshot(route) with {SoulStones=next,Money=balance-cost});
        soulStones[route.CharacterId]=next;
        money[route.CharacterId]=balance-cost;
        return 0;
    }

    internal Outcome CheckSoulStoneUse(CombatRoute route,bool hp,SoulStoneDefinition definition,int now,out long due)
    {
        due=0;
        if(!Current(route)) return Outcome.Missing;
        if(now<NowTenths || !definition.IsValid || definition.Recovery<=0 ||
            !soulStones.TryGetValue(route.CharacterId,out var stock) ||
            !spirits.TryGetValue(route.CharacterId,out var spirit)) return Outcome.Invalid;
        var state=Capture(route).State;
        if(!state.Eligible || state.Hp<=0 ||
            (hp ? stock.Hp<=0 || state.Hp>=state.MaxHp : stock.Sp<=0 || spirit.Current>=spirit.Maximum))
            return Outcome.Invalid;
        due=stoneDeadlines.GetValueOrDefault(route.CharacterId).At(hp);
        return now<due?Outcome.Cooldown:Outcome.Ok;
    }

    internal Outcome UseSoulStone(CombatRoute route,bool hp,SoulStoneDefinition definition,int now,
        Action<CombatCharacterSnapshot> save)
    {
        OutsideTick();
        var result=CheckSoulStoneUse(route,hp,definition,now,out _);
        if(result!=Outcome.Ok) return result;
        var state=Capture(route).State;
        var stock=soulStones[route.CharacterId];
        var spirit=spirits[route.CharacterId];
        int newHp=hp?(int)Math.Min(state.MaxHp,(long)state.Hp+definition.Recovery):state.Hp;
        var newSpirit=hp?spirit:spirit with {Current=(int)Math.Min(spirit.Maximum,(long)spirit.Current+definition.Recovery)};
        var next=hp?stock with {Hp=stock.Hp-1}:stock with {Sp=stock.Sp-1};
        var delays=stoneDeadlines.GetValueOrDefault(route.CharacterId);
        long deadline=(long)now+SoulStoneCooldowns.Duration;
        delays=hp?delays with {Hp=deadline}:delays with {Sp=deadline};
        save(CaptureSnapshot(route) with {Hp=newHp,Spirit=newSpirit,SoulStones=next,
            StoneCooldowns=delays.RelativeTo(now),SkillCooldowns=CaptureSkillCooldowns(route.CharacterId,now),
            RemainingCooldown=Math.Max(0,state.NextAttack-now)});
        loaded[route.MapId].Roster.RestoreLivingHealth(route.Identity,newHp);
        spirits[route.CharacterId]=newSpirit;
        soulStones[route.CharacterId]=next;
        stoneDeadlines[route.CharacterId]=delays;
        lastEvent=now;
        return Outcome.Ok;
    }

    // Native confirmed drop, using only the currently owned cell and quantity.
    internal Outcome DropOwnedCell(CombatRoute route,CharacterItemCell expected,int quantity,
        InventoryItemCatalog catalog,Action<CombatCharacterSnapshot> save)
    {
        OutsideTick();
        if(!Current(route)||!inventories.TryGetValue(route.CharacterId,out var inventory))return Outcome.Missing;
        var cell=inventory.Cells.SingleOrDefault(c=>c.Box==expected.Box&&c.Slot==expected.Slot);
        if(cell!=expected||quantity<=0||quantity>expected.Lot||!catalog.CanDrop(expected.ItemId,expected.Riding?.Bound))
            return Outcome.Invalid;
        if(expected.Box==9&&RideSlotLocked(route,expected.Slot))return Outcome.Blocked;
        if(expected.Riding is {} ride&&(!ride.CanBeGroundItem||ride.IsExpired(classicUtc())||quantity!=1||
            expected.Box!=9||catalog.Find(expected.ItemId)?.ClassicRide?.Classic is null))return Outcome.Invalid;
        if(expected.Box==8&&(!PlainEquipmentLayout.IsSlot(expected.Slot)||quantity!=1))return Outcome.Invalid;
        var next=new CharacterInventory(quantity==expected.Lot?inventory.Cells.Where(c=>c!=expected).ToArray():
            inventory.Cells.Select(c=>c==expected?c with {Lot=c.Lot-quantity}:c).ToArray()).Copy();
        return loaded[route.MapId].TryDropPlayerItem(route.Identity,new MapItemReward(expected.ItemId,quantity){Attributes=expected.Riding},NowTenths,()=>
        {
            PersistEquipmentChange(route,inventory,next,catalog,save);
            return Outcome.Ok;
        });
    }

    // Trusted laboratory grant: durable inventory snapshot before publish.
    internal Outcome GrantLaboratoryItem(CombatRoute route, ushort itemId, int count, int capacity,
        Action<CombatCharacterSnapshot> save,RidingItemAttributes? riding=null)
    {
        OutsideTick();
        if (!Current(route) || !inventories.TryGetValue(route.CharacterId, out var inventory))
            return Outcome.Missing;
        var state = Capture(route).State;
        if (!state.Eligible || state.Hp == 0) return Outcome.Invalid;
        var next = inventory.AddDrop(new MapItemReward(itemId, count), capacity,riding);
        if (next is null) return Outcome.Full;
        save(CaptureSnapshot(route) with { Inventory = next });
        inventories[route.CharacterId] = next;
        return Outcome.Ok;
    }

    // Same-field laboratory teleport; normal movement retains its step budget.
    internal Outcome RelocateLaboratory(CombatRoute route, PursuitPoint arrival)
    {
        OutsideTick();
        if (!Current(route)) return Outcome.Missing;
        var result = loaded[route.MapId].RelocateLaboratory(route.Identity, arrival);
        if (result == Outcome.Ok)
        {
            loaded[route.MapId].CancelPlayerForcedMotion(route.Identity);
            pendingMagic.Remove(route.CharacterId);
            prompts.Remove(route.CharacterId);
        }
        return result;
    }

    // Atomic local sale of a plain stack; the merchant facade resolves the
    // original unit price, permission and effective quantity before calling.
    internal Outcome SellMerchantLot(CombatRoute route,ushort slot,ushort itemId,int quantity,long proceeds,
        Action<CombatCharacterSnapshot> save)
    {
        OutsideTick();
        if(!Current(route) || !inventories.TryGetValue(route.CharacterId,out var inventory) ||
            !money.TryGetValue(route.CharacterId,out long balance)) return Outcome.Missing;
        var state=Capture(route).State;
        if(!state.Eligible || state.Hp==0 || proceeds<=0 || proceeds>long.MaxValue-balance)
            return Outcome.Invalid;
        if(RideSlotLocked(route,slot))return Outcome.Blocked;
        var next=inventory.ConsumeBagLot(slot,itemId,quantity);
        if(next is null) return Outcome.Invalid;
        long remaining=balance+proceeds;
        save(CaptureSnapshot(route) with {Inventory=next,Money=remaining});
        money[route.CharacterId]=remaining;
        inventories[route.CharacterId]=next;
        return Outcome.Ok;
    }

    // Persist the consumed lot and resulting resources in one snapshot before
    // publishing to the serial map. Never revive or exceed authoritative maxima.
    internal bool PotionCooldownAvailable(CombatRoute route,ushort skillId,int nowTenths) =>
        Current(route) && nowTenths>=NowTenths &&
        (!skillCooldowns.TryGetValue(route.CharacterId,out var delays) ||
            delays.GetValueOrDefault(skillId)<=nowTenths);

    internal Outcome ConsumeDirectRecovery(CombatRoute route,ushort slot,ushort itemId,
        ItemDirectRecovery recovery,SkillScrollUseTiming timing,int nowTenths,Action<CombatCharacterSnapshot> save)
    {
        OutsideTick();
        if(!Current(route) || !inventories.TryGetValue(route.CharacterId,out var inventory) ||
            !spirits.TryGetValue(route.CharacterId,out var spirit)) return Outcome.Missing;
        if(!PotionCooldownAvailable(route,timing.Id,nowTenths)) return Outcome.Cooldown;
        var state=Capture(route).State;
        if(!state.Eligible || state.Hp<=0 || recovery.Hp<0 || recovery.Sp<0) return Outcome.Invalid;
        int hp=(int)Math.Min(state.MaxHp,(long)state.Hp+recovery.Hp);
        int sp=(int)Math.Min(spirit.Maximum,(long)spirit.Current+recovery.Sp);
        if(hp==state.Hp && sp==spirit.Current) return Outcome.Invalid;
        var next=inventory.ConsumeBagItem(slot,itemId);
        if(next is null) return Outcome.Invalid;
        var nextSpirit=spirit with {Current=sp};
        // Use the existing persisted skill deadline namespace. Build the next
        // deadlines without mutating the live map until the snapshot succeeds.
        var nextDelays=skillCooldowns.TryGetValue(route.CharacterId,out var oldDelays)
            ? oldDelays.Where(k=>k.Value>nowTenths).ToDictionary(k=>k.Key,k=>k.Value)
            : new Dictionary<int,long>();
        if(timing.CooldownMs>0) nextDelays[timing.Id]=(long)nowTenths+(timing.CooldownMs+99L)/100;
        var remaining=nextDelays.ToDictionary(k=>k.Key,k=>k.Value-nowTenths);
        save(CaptureSnapshot(route) with {Inventory=next,Hp=hp,Spirit=nextSpirit,
            SkillCooldowns=remaining.Count==0?null:remaining});
        loaded[route.MapId].Roster.RestoreLivingHealth(route.Identity,hp);
        spirits[route.CharacterId]=nextSpirit;
        inventories[route.CharacterId]=next;
        skillCooldowns[route.CharacterId]=nextDelays;
        lastEvent=nowTenths;
        return Outcome.Ok;
    }

    // Zone.c 294700–294795, 325867–325930, 327173–327207 and
    // 329045–329150: process the three source slots in their native order.
    // The local transaction supports direct recovery and executable positive
    // abnormal states. Unknown actors/removals are not partially consumed.
    private sealed record TableConsumablePlan(AbnormalStateEngine States,int Hp,int MaxHp,
        CharacterSpirit Spirit,AbnormalResourceBonus Bonus,bool StateChanged);

    internal ushort CheckTableConsumable(CombatRoute route,ItemUseEffectDefinition effects)
        =>PlanTableConsumable(route,effects,out _);

    private ushort PlanTableConsumable(CombatRoute route,ItemUseEffectDefinition effects,out TableConsumablePlan? plan)
    {
        plan=null;
        if(!Current(route)||!spirits.TryGetValue(route.CharacterId,out var spirit))return 0x701;
        var state=Capture(route).State;
        if(!state.Eligible||state.Hp<=0)return 0x701;
        int id=route.CharacterId,now=NowTenths;
        var states=playerStates.GetValueOrDefault(id)?.Copy()??new AbnormalStateEngine();
        var originalBonus=resourceBonuses.GetValueOrDefault(id);
        var bonus=originalBonus;
        int hp=state.Hp,maxHp=state.MaxHp;
        bool useful=false,stateChanged=false;
        foreach(var effect in new[]{effects.A,effects.B,effects.C})
        {
            switch(effect.Type)
            {
                case NativeItemUseEffect.None:
                    break;
                case NativeItemUseEffect.HpUp:
                {
                    int next=(int)Math.Min(maxHp,(long)hp+effect.Value);
                    useful|=next!=hp;hp=next;break;
                }
                case NativeItemUseEffect.SpUp:
                {
                    int next=(int)Math.Min(spirit.Maximum,(long)spirit.Current+effect.Value);
                    useful|=next!=spirit.Current;spirit=spirit with {Current=next};break;
                }
                case NativeItemUseEffect.HpSpAllUp:
                {
                    int nextHp=(int)Math.Min(maxHp,(long)hp+99999);
                    int nextSp=(int)Math.Min(spirit.Maximum,(long)spirit.Current+99999);
                    useful|=nextHp!=hp||nextSp!=spirit.Current;
                    hp=nextHp;spirit=spirit with {Current=nextSp};break;
                }
                case NativeItemUseEffect.Abstate:
                {
                    // UseAbstateIndex in the original file is a loader-filled
                    // field; resolve the original name and UseValue (strength).
                    if(curseCatalog is null||cursePolicies is null||
                        AbnormalEffectProfile.Resolve(curseCatalog,effects.AbstateName,effect.Value,1000,true) is not {} profile||
                        !profile.IsBeneficial||cursePolicies.Find(profile.Definition.SaveType) is null)return 0x70D;
                    if(!states.TryApply(profile,route.Identity,now,nativeDefaultDuration:true))break;
                    var layers=states.ParameterLayersAt(now);
                    if(layers.ChangesResourceMaximums&&
                        resourceClassStats?.Invoke(id,levels.GetValueOrDefault(id,(byte)1)) is null)return 0x70D;
                    var nextBonus=CalculateResourceBonus(id,levels.GetValueOrDefault(id,(byte)1),
                        inventories.GetValueOrDefault(id),freeStats.GetValueOrDefault(id),layers,true);
                    int newMaxHp=Math.Max(1,checked(maxHp-bonus.Hp+nextBonus.Hp));
                    int newMaxSp=Math.Max(1,checked(spirit.Maximum-bonus.Sp+nextBonus.Sp));
                    maxHp=newMaxHp;hp=Math.Min(hp,maxHp);
                    spirit=new CharacterSpirit(Math.Min(spirit.Current,newMaxSp),newMaxSp);
                    bonus=nextBonus;useful=true;stateChanged=true;
                    break;
                }
                default:return 0x70D;
            }
        }
        if(!useful)return 0x713;
        plan=new(states,hp,maxHp,spirit,bonus,stateChanged);
        return 0x700;
    }

    internal Outcome ConsumeTableConsumable(CombatRoute route,ushort slot,ushort itemId,
        ItemUseEffectDefinition effects,SkillScrollUseTiming timing,int nowTenths,Action<CombatCharacterSnapshot> save)
    {
        OutsideTick();
        if(!Current(route)||!inventories.TryGetValue(route.CharacterId,out var inventory))return Outcome.Missing;
        if(!PotionCooldownAvailable(route,timing.Id,nowTenths))return Outcome.Cooldown;
        if(PlanTableConsumable(route,effects,out var plan)!=0x700||plan is null)return Outcome.Invalid;
        var next=inventory.ConsumeBagItem(slot,itemId);
        if(next is null)return Outcome.Invalid;
        int id=route.CharacterId;
        var nextDelays=skillCooldowns.TryGetValue(id,out var oldDelays)
            ?oldDelays.Where(k=>k.Value>nowTenths).ToDictionary(k=>k.Key,k=>k.Value)
            :new Dictionary<int,long>();
        if(timing.CooldownMs>0)nextDelays[timing.Id]=(long)nowTenths+(timing.CooldownMs+99L)/100;
        var remaining=nextDelays.ToDictionary(k=>k.Key,k=>k.Value-nowTenths);
        var snapshot=CaptureSnapshot(route) with {Inventory=next,Hp=plan.Hp,MaxHp=plan.MaxHp,
            Spirit=plan.Spirit,ResourceBonus=plan.Bonus,SkillCooldowns=remaining.Count==0?null:remaining};
        if(plan.StateChanged)
        {
            var saved=plan.States.Capture(NowTenths,RequireCursePolicies(),AbnormalStateSaveReason.Logoff,true);
            var tb=ProjectTb(plan.States.At(NowTenths).FirstOrDefault(s=>s.Argument(90)>0));
            SavedTbCurse? savedTb=tb is {} curse&&RequireCursePolicies().Find(curse.SaveType)?.Logoff==true
                ?new SavedTbCurse(curse.StateId,curse.Strength,NowTenths-curse.StartedAt,curse.ExpiresAt-NowTenths):null;
            snapshot=snapshot with {AbnormalStates=saved,TbCurse=savedTb};
        }
        // Durable mutation first: no live effect, resource, lot or cooldown
        // changes if the store rejects the snapshot.
        save(snapshot);
        var roster=loaded[route.MapId].Roster;
        roster.SetLivingHealthAndMaximum(route.Identity,plan.Hp,plan.MaxHp);
        spirits[id]=plan.Spirit;
        inventories[id]=next;
        skillCooldowns[id]=nextDelays;
        if(plan.StateChanged)playerStates[id]=plan.States;
        PublishResourceBonus(id,plan.Bonus);
        lastEvent=nowTenths;
        return Outcome.Ok;
    }

    // Trusted gameplay owner only; skill validation must precede committing a cost.
    internal Outcome SpendSpirit(CombatRoute route, int cost)
    {
        OutsideTick();
        if (!Current(route) || !spirits.TryGetValue(route.CharacterId, out var spirit))
            return Outcome.Missing;
        var state = Capture(route).State;
        if (cost < 0 || cost > spirit.Current || state.Hp == 0 || !state.Eligible)
            return Outcome.Invalid;
        spirits[route.CharacterId] = spirit with { Current = spirit.Current - cost };
        return Outcome.Ok;
    }

    internal Outcome ResetEmpowerments(CombatRoute route, ushort slot, ushort itemId,
        Action<CombatCharacterSnapshot> save)
    {
        OutsideTick();
        if(!Current(route))return Outcome.Missing;
        var state=Capture(route);
        if(!state.State.Eligible||state.State.Hp<=0)return Outcome.Invalid;
        var inventory=CaptureInventory(route)?.ConsumeBagItem(slot,itemId);
        if(inventory is null)return Outcome.Invalid;
        save(CaptureSnapshot(route) with {Empowerments=null,Inventory=inventory});
        empowerments.Remove(route.CharacterId);
        inventories[route.CharacterId]=inventory;
        return Outcome.Ok;
    }

    // Advancement is explicit and monotonic; editing the XP table alone never changes a saved level.
    internal Outcome CommitFreeStats(CombatRoute route, CharacterFreeStats next, FreeStatEffects effects,
        CharacterClassStats natural, ushort? consumeSlot, ushort itemId, Action<CombatCharacterSnapshot> save,
        CharacterEquipmentParameters gear=default)
    {
        OutsideTick();
        if(!Current(route))return Outcome.Missing;
        var state=Capture(route);
        if(!state.State.Eligible||state.State.Hp==0||state.Spirit is not CharacterSpirit sp)return Outcome.Invalid;
        var inventory=CaptureInventory(route);
        if(consumeSlot is ushort slot)
        {
            inventory=inventory?.ConsumeBagItem(slot,itemId);
            if(inventory is null)return Outcome.Invalid;
        }
        var bonus=CalculateResourceBonus(natural,gear,effects,state.ParameterLayers,true,learnedPassiveSkills.GetValueOrDefault(route.CharacterId));
        int hpMax=checked(natural.MaxHp+effects.Hp+gear.GradeHp+bonus.Hp),
            spMax=Math.Max(1,checked(natural.MaxSp+effects.Sp+gear.GradeSp+bonus.Sp));
        var nextSp=new CharacterSpirit(Math.Min(sp.Current,spMax),spMax);
        save(CaptureSnapshot(route) with {FreeStats=next,Inventory=inventory,MaxHp=hpMax,
            Hp=Math.Min(state.State.Hp,hpMax),Spirit=nextSp,ResourceBonus=bonus});
        PublishResourceBonus(route.CharacterId,bonus);
        freeStats[route.CharacterId]=next;
        if(inventory is not null)inventories[route.CharacterId]=inventory;
        loaded[route.MapId].Roster.SetMaximumHealth(route.Identity,hpMax);
        spirits[route.CharacterId]=nextSp;
        return Outcome.Ok;
    }

    internal void AdvanceLevel(CombatRoute route, byte level, CharacterClassStats? stats, FreeStatEffects effects=default,
        CharacterEquipmentParameters gear=default)
    {
        OutsideTick();
        if (!Current(route) || level == 0 ||
            (levels.TryGetValue(route.CharacterId, out byte old) && level <= old))
            throw new InvalidOperationException("Invalid advancement");
        if (stats is not null)
        {
            if (stats.Level != level) throw new InvalidDataException("Class parameter level mismatch");
            var bonus=CalculateResourceBonus(stats,gear,effects,ResourceLayers(route.CharacterId),spirits.ContainsKey(route.CharacterId),learnedPassiveSkills.GetValueOrDefault(route.CharacterId));
            loaded[route.MapId].Roster.SetMaximumHealth(route.Identity, checked(stats.MaxHp+effects.Hp+gear.GradeHp+bonus.Hp));
            PublishResourceBonus(route.CharacterId,bonus);
            if (spirits.TryGetValue(route.CharacterId, out var spirit))
            {
                int maximum=Math.Max(1,checked(stats.MaxSp+effects.Sp+gear.GradeSp+bonus.Sp));
                spirits[route.CharacterId] = new(Math.Min(spirit.Current, maximum), maximum);
            }
        }
        levels[route.CharacterId] = level;
    }

    internal CombatCharacterSnapshot CaptureSnapshot(CombatRoute route)
    {
        var p = Capture(route);
        return new CombatCharacterSnapshot
        {
            Version = 2, CharacterId = route.CharacterId, MapId = route.MapId,
            X = p.Position.X, Y = p.Position.Y, Hp = p.State.Hp, MaxHp = p.State.MaxHp,
            Experience = p.State.Progress.Experience, Items = p.State.Progress.Items,
            Inventory = CaptureInventory(route),
            LearnedSkills=p.LearnedSkills,
            LearnedPassiveSkills=p.LearnedPassiveSkills,
            Empowerments=p.Empowerments?.ToDictionary(k=>k.Key,k=>k.Value),
            Money=p.Money,
            Spirit = p.Spirit,
            SoulStones = p.SoulStones,
            StoneCooldowns=stoneDeadlines.GetValueOrDefault(route.CharacterId).RelativeTo(NowTenths),
            Level = p.Level,
            FreeStats = p.FreeStats,
            ResourceBonus=p.ResourceBonus,
            TbCurse=CaptureTbCurse(route.CharacterId,p.State.Hp>0),
            AbnormalStates=playerStates.TryGetValue(route.CharacterId,out var engine)?engine.Capture(NowTenths,RequireCursePolicies(),AbnormalStateSaveReason.Logoff,p.State.Hp>0):null,
            SkillCooldowns = CaptureSkillCooldowns(route.CharacterId),
            Eligible = p.State.Eligible,
            RemainingCooldown = Math.Max(0, p.State.NextAttack - NowTenths)
        };
    }

    internal Outcome RestoreSnapshot(CombatCharacterSnapshot snapshot, ushort handle)
    {
        OutsideTick();
        snapshot.Validate();
        if (handle == 0 || !registered.Contains(snapshot.MapId) ||
            routes.ContainsKey(snapshot.CharacterId)) return Outcome.Invalid;
        AbnormalStateEngine? restoredStates=null;
        var savedStates=snapshot.AbnormalStates??(snapshot.TbCurse is {} saved?new[]{new SavedAbnormalState(saved.StateId,saved.Strength,saved.ElapsedTicks,saved.RemainingTicks,0)}:Array.Empty<SavedAbnormalState>());
        if(savedStates.Count>0)restoredStates=AbnormalStateEngine.Restore(savedStates,NowTenths,curseCatalog??throw new InvalidDataException("Missing abnormal catalogue"),RequireCursePolicies(),snapshot.Hp>0);
        // The save records live maxima plus their temporary contribution.
        // On restore remove that contribution, then apply only the states
        // actually retained by the native Logoff/Death policies.
        var restoredBonus=CalculateResourceBonus(snapshot.CharacterId,snapshot.Level??1,
            snapshot.Inventory,snapshot.FreeStats,restoredStates?.ParameterLayersAt(NowTenths)??default,snapshot.Spirit.HasValue,snapshot.LearnedPassiveSkills);
        if(snapshot.ResourceBonus!=restoredBonus)
        {
            int maximum=Math.Max(1,checked(snapshot.MaxHp-snapshot.ResourceBonus.Hp+restoredBonus.Hp));
            var reconciledSpirit=snapshot.Spirit;
            if(reconciledSpirit is {} sp)
            {
                int spMax=Math.Max(1,checked(sp.Maximum-snapshot.ResourceBonus.Sp+restoredBonus.Sp));
                reconciledSpirit=new CharacterSpirit(Math.Min(sp.Current,spMax),spMax);
            }
            snapshot=snapshot with {Hp=Math.Min(snapshot.Hp,maximum),MaxHp=maximum,Spirit=reconciledSpirit,ResourceBonus=restoredBonus};
        }
        var identity = new TargetIdentity(handle, Interlocked.Increment(ref generation));
        var map = Prepare(snapshot.MapId, out bool exists);
        var state = new MapPlayerState(snapshot.Hp, snapshot.MaxHp,
            new(snapshot.Experience, snapshot.Items), snapshot.Eligible,
            checked(NowTenths + snapshot.RemainingCooldown));
        var result = map.AcceptPlayer(identity, new(snapshot.X, snapshot.Y), state);
        if (result != Outcome.Ok) return result;
        if (!exists) loaded.Add(snapshot.MapId, map);
        routes.Add(snapshot.CharacterId, new(snapshot.CharacterId, snapshot.MapId, identity));
        if (snapshot.Inventory is not null) inventories.Add(snapshot.CharacterId, snapshot.Inventory.Copy());
        RestoreClassicRide(snapshot.CharacterId,snapshot.MapId,snapshot.Hp>0);
        if(snapshot.LearnedPassiveSkills is { } passives) learnedPassiveSkills.Add(snapshot.CharacterId,Array.AsReadOnly(passives.ToArray()));
        if(snapshot.LearnedSkills is { } known) learnedSkills.Add(snapshot.CharacterId,Array.AsReadOnly(known.ToArray()));
        if(snapshot.Empowerments is {Count:>0} allocations)empowerments.Add(snapshot.CharacterId,new(allocations));
        if(snapshot.Money is long balance) money.Add(snapshot.CharacterId,balance);
        if (snapshot.Spirit is CharacterSpirit spirit) spirits.Add(snapshot.CharacterId, spirit);
        if(snapshot.SoulStones is { } stones) soulStones.Add(snapshot.CharacterId,stones);
        if(snapshot.StoneCooldowns!=default)
            stoneDeadlines.Add(snapshot.CharacterId,new(snapshot.StoneCooldowns.Hp+NowTenths,snapshot.StoneCooldowns.Sp+NowTenths));
        if (snapshot.Level is byte level) levels.Add(snapshot.CharacterId, level);
        freeStats.Add(snapshot.CharacterId,snapshot.FreeStats);
        PublishResourceBonus(snapshot.CharacterId,restoredBonus);
        if(restoredStates is not null&&restoredStates.At(NowTenths).Count>0)playerStates.Add(snapshot.CharacterId,restoredStates);
        if (snapshot.SkillCooldowns is { Count: > 0 } delays)
            skillCooldowns.Add(snapshot.CharacterId,delays.ToDictionary(k=>k.Key,k=>checked(k.Value+NowTenths)));
        return Outcome.Ok;
    }

    public Outcome Transfer(CombatRoute route, int destinationId, ushort handle, PursuitPoint arrival)
    {
        OutsideTick();
        if (!Current(route)) return Outcome.Missing;
        if (!registered.Contains(destinationId) || destinationId == route.MapId || handle == 0)
            return Outcome.Invalid;
        var source = loaded[route.MapId];
        var state = source.Roster.Capture(route.Identity);
        var identity = new TargetIdentity(handle, Interlocked.Increment(ref generation));
        var destination = Prepare(destinationId, out bool exists);
        var result = destination.AcceptPlayer(identity, arrival, state);
        if (result != Outcome.Ok) return result;
        if (!source.Roster.Remove(route.Identity))
        {
            destination.Roster.Remove(identity);
            throw new InvalidOperationException("Source route invariant broken");
        }
        if (!exists) loaded.Add(destinationId, destination);
        pendingMagic.Remove(route.CharacterId);
        source.ForgetPlayerForcedMotion(route.Identity);
        routes[route.CharacterId] = new(route.CharacterId, destinationId, identity);
        LinkClassicRide(route.CharacterId,destinationId);
        RetainTbCurse(route.CharacterId,AbnormalStateSaveReason.Link);
        prompts.Remove(route.CharacterId);
        return Outcome.Ok;
    }
    // Ordinary death-menu resurrection, not an arbitrary player teleport.
    internal Outcome Revive(CombatRoute route,int destinationId,PursuitPoint arrival)
    {
        OutsideTick();
        if(!Current(route)) return Outcome.Missing;
        if(!registered.Contains(destinationId)) return Outcome.Invalid;
        var source=loaded[route.MapId];
        var state=source.Roster.Capture(route.Identity);
        if(state.Hp!=0) return Outcome.Invalid;
        var next=new TargetIdentity(route.Identity.Handle,Interlocked.Increment(ref generation));
        int hp=(int)Math.Max(1L,(long)state.MaxHp*307/1024);
        Outcome result;
        if(destinationId==route.MapId)
            result=source.RevivePlayer(route.Identity,next,arrival,hp);
        else
        {
            var destination=Prepare(destinationId,out bool exists);
            result=destination.AcceptPlayer(next,arrival,state with {Hp=hp});
            if(result!=Outcome.Ok) return result;
            if(!source.Roster.Remove(route.Identity))
            {
                destination.Roster.Remove(next);
                throw new InvalidOperationException("Source revive invariant broken");
            }
            if(!exists) loaded.Add(destinationId,destination);
        }
        if(result!=Outcome.Ok) return result;
        pendingMagic.Remove(route.CharacterId);
        source.ForgetPlayerForcedMotion(route.Identity);
        routes[route.CharacterId]=new(route.CharacterId,destinationId,next);
        ClearClassicRide(route.CharacterId);
        RetainTbCurse(route.CharacterId,AbnormalStateSaveReason.Death);
        if(destinationId!=route.MapId) RetainTbCurse(route.CharacterId,AbnormalStateSaveReason.Link);
        prompts.Remove(route.CharacterId);
        return Outcome.Ok;
    }

    public bool Leave(CombatRoute route)
    {
        OutsideTick();
        if (!Current(route)) return false;
        if (!loaded[route.MapId].Roster.Remove(route.Identity))
            throw new InvalidOperationException("Route invariant broken");
        loaded[route.MapId].ForgetPlayerForcedMotion(route.Identity);
        routes.Remove(route.CharacterId);
        classicRides.Remove(route.CharacterId);
        skillSwingDeadlines.Remove(route.CharacterId);
        inventories.Remove(route.CharacterId);
        learnedSkills.Remove(route.CharacterId);
        learnedPassiveSkills.Remove(route.CharacterId);
        empowerments.Remove(route.CharacterId);
        money.Remove(route.CharacterId);
        soulStones.Remove(route.CharacterId);
        stoneDeadlines.Remove(route.CharacterId);
        spirits.Remove(route.CharacterId);
        levels.Remove(route.CharacterId);
        freeStats.Remove(route.CharacterId);
        playerStates.Remove(route.CharacterId);
        resourceBonuses.Remove(route.CharacterId);
        skillCooldowns.Remove(route.CharacterId);
        pendingMagic.Remove(route.CharacterId);
        lastMove.Remove(route.CharacterId);
        prompts.Remove(route.CharacterId);
        return true;
    }
    public bool CanStopPlayerAt(CombatRoute route,PursuitPoint reported)=>Current(route)&&OwnsCurrentScope(route)&&
        loaded[route.MapId].CanStopPlayerAt(route.Identity,reported);

    public bool CanBeginPlayerPath(CombatRoute route,PursuitPoint goal)=>Current(route)&&OwnsCurrentScope(route)&&
        !MovementRestricted(route)&&loaded[route.MapId].CanBeginPlayerPath(route.Identity,goal);

    public bool SupportsTimedMovement(CombatRoute route)=>Current(route)&&loaded[route.MapId].BaseMovementSpeed.HasValue;

    public (long Revision,PlayerReinforcedMotion? Motion) PlayerForcedTravel(CombatRoute route)=>
        Current(route)?(loaded[route.MapId].PlayerForceRevision(route.Identity),loaded[route.MapId].PlayerForcedMotion(route.Identity)):default;

    public bool MovementRestricted(CombatRoute route)=>Current(route)&&
        (loaded[route.MapId].PlayerForcedMotion(route.Identity).HasValue||
         playerStates.TryGetValue(route.CharacterId,out var states)&&states.MovementRestrictedAt(NowTenths));

    public bool AttackRestricted(CombatRoute route)=>Current(route)&&
        (classicRides.ContainsKey(route.CharacterId)||playerStates.TryGetValue(route.CharacterId,out var states)&&states.AttackRestrictedAt(NowTenths));

    // Native sp_NC_ACT_MOVERUN_CMD refuses hungry riders independently
    // of so_RunSpeed. The advertised nominal speed is not zeroed.
    public bool RunRestricted(CombatRoute route)=>MountedRide(route)?.Attributes.Hunger==0;

    public CharacterMovementSpeed? MovementSpeed(CombatRoute route)
    {
        if(!Current(route))return null;
        var speed=loaded[route.MapId].BaseMovementSpeed??CharacterMovementSpeed.Normal;
        if(MountedRide(route) is {} ride&&classicMounts?.RidingSpeed(ride.Definition.ItemIndex,ride.Attributes.Grade,speed) is {} mounted)
            return mounted;
        return speed.WithRate(playerStates.TryGetValue(route.CharacterId,out var engine)?engine.MovementRateAt(NowTenths):1000);
    }

    // Host invokes on the current simulation cycle. No accumulation of unused steps.
    // One successful step per character per tick, including after a map transfer.
    public Outcome Move(CombatRoute route, PursuitPoint target)
    {
        OutsideTick();
        if (!Current(route)) return Outcome.Missing;
        if (lastTick < 0 || lastEvent > lastTick) return Outcome.Invalid;
        if (lastMove.TryGetValue(route.CharacterId, out int previous) && previous == lastTick)
            return Outcome.Cooldown;
        if(MovementRestricted(route))return Outcome.Blocked;
        var map=loaded[route.MapId];
        var result = map.TryMove(route.Identity,target,map.BaseMovementSpeed.HasValue?MovementSpeed(route):null);
        if (result == Outcome.Ok)
        {
            CancelMagic(route);
            lastMove[route.CharacterId] = lastTick;
            lastEvent = lastTick;
        }
        return result;
    }

    // Only the owning map actor may advance the actual server trajectory.
    // The transport supplies elapsed monotonic time, never an interval from a packet.
    // Keep the historical one-step-per-tick API for isolated legacy simulations.
    public Outcome MoveElapsed(CombatRoute route,PursuitPoint target,int elapsedMilliseconds,bool running)
    {
        OutsideTick();
        if(!Current(route))return Outcome.Missing;
        if(ScopeMap!=route.MapId||lastTick<0||lastEvent>lastTick||
            elapsedMilliseconds is <1 or >100||!SupportsTimedMovement(route))return Outcome.Invalid;
        if(MovementRestricted(route)||running&&RunRestricted(route))return Outcome.Blocked;
        var result=loaded[route.MapId].TryMove(route.Identity,target,MovementSpeed(route),elapsedMilliseconds,running);
        if(result==Outcome.Ok)
        {
            CancelMagic(route);
            lastMove[route.CharacterId]=lastTick;
            lastEvent=lastTick;
        }
        return result;
    }

    // Trusted catalogue registration. Map IDs are resolved by the host, not the client.
    public void RegisterPortal(CombatPortal portal)
    {
        OutsideTick();
        ArgumentNullException.ThrowIfNull(portal);
        portal.Validate();
        if (!registered.Contains(portal.SourceMapId) || !registered.Contains(portal.DestinationMapId) ||
            !portals.TryAdd((portal.SourceMapId,portal.Id),portal))
            throw new ArgumentException("Unknown map or duplicate portal");
    }
    private Outcome CheckPortal(CombatRoute route, CombatPortal portal,
        Func<int, PortalAccessProfile?> access)
    {
        var character = Capture(route);
        if (character.State.Hp == 0 || !character.State.Eligible) return Outcome.Missing;
        if(character.ForcedMotion.HasValue)return Outcome.Blocked;
        long dx = (long)character.Position.X - portal.Source.X;
        long dy = (long)character.Position.Y - portal.Source.Y;
        if (dx * dx + dy * dy > (long)portal.Radius * portal.Radius) return Outcome.OutOfRange;
        if (!loaded[route.MapId].PortalVisible(character.Position, portal.Source)) return Outcome.Blocked;
        if (portal.FromLevel > 0 || portal.PartyRequired)
        {
            var profile = access(route.CharacterId);
            if (profile is null || profile.Value.Level < portal.FromLevel ||
                (portal.PartyRequired && !profile.Value.InParty)) return Outcome.Invalid;
        }
        return Outcome.Ok;
    }
    public PortalRequest BeginPortal(CombatRoute route, int portalId,
        Func<int, PortalAccessProfile?> access)
    {
        OutsideTick();
        ArgumentNullException.ThrowIfNull(access);
        if (!Current(route)) return new(Outcome.Missing,null);
        if (lastTick < 0 || lastEvent > lastTick) return new(Outcome.Invalid,null);
        if (!portals.TryGetValue((route.MapId,portalId),out var portal))
            return new(Outcome.Missing,null);
        var result = CheckPortal(route,portal,access);
        if (result != Outcome.Ok) return new(result,null);
        var prompt = new PortalPrompt(Interlocked.Increment(ref promptSequence),route,portal.Id,(long)NowTenths+portal.ConfirmWindowTenths);
        prompts[route.CharacterId] = prompt;
        return new(Outcome.Ok,prompt);
    }
    public Outcome ConfirmPortal(CombatRoute route, long promptId, bool accept,
        Func<int, PortalAccessProfile?> access)
    {
        OutsideTick();
        ArgumentNullException.ThrowIfNull(access);
        if (!Current(route) || !prompts.TryGetValue(route.CharacterId,out var prompt) ||
            prompt.Route != route || prompt.Id != promptId) return Outcome.Missing;
        // Consume a matching reply before any further validation, even on refusal.
        prompts.Remove(route.CharacterId);
        if (!accept) return Outcome.Ok;
        if (lastTick < 0 || lastEvent > lastTick || NowTenths >= prompt.ExpiresAt) return Outcome.Invalid;
        var portal = portals[(route.MapId,prompt.PortalId)];
        var result = CheckPortal(route,portal,access);
        return result == Outcome.Ok
            ? Transfer(route,portal.DestinationMapId,route.Identity.Handle,portal.Arrival)
            : result;
    }

    public PlayerAttackAttempt Attack(CombatRoute route, int mobId, int nowTenths)
    {
        OutsideTick();
        if (!Current(route)) return new(Outcome.Missing, null);
        if (nowTenths < 0 || nowTenths < lastTick || nowTenths < lastEvent)
            return new(Outcome.Invalid, null);
        if(AttackRestricted(route))return new(Outcome.Blocked,null);
        if(pendingMagic.TryGetValue(route.CharacterId,out var cast) && !cast.Launched) return new(Outcome.Cooldown,null);
        var result = loaded[route.MapId].Attack(route.Identity, mobId, nowTenths);
        if (result.Outcome == Outcome.Ok) lastEvent = nowTenths;
        return result;
    }
    private Dictionary<int,long>? CaptureSkillCooldowns(int id,int? at=null)
    {
        if (!skillCooldowns.TryGetValue(id,out var delays)) return null;
        int now=at??NowTenths;
        var remaining = delays.Where(k=>k.Value>now).ToDictionary(k=>k.Key,k=>k.Value-now);
        return remaining.Count == 0 ? null : remaining;
    }

    // Single-owner transaction. All four nibbles, total budget, rank-chain
    // caps and reset item consumption are preflighted before durable mutation.
    internal ushort AllocateEmpowerment(CombatRoute route,InstantMagicSkill skill,SkillEmpowerment plus,
        SkillEmpowerment minus,int budget,CombatSkillCatalog catalog,ushort? resetItem,
        Action<CombatCharacterSnapshot> save,out byte remaining)
    {
        OutsideTick();remaining=0;
        if(!Current(route)||Capture(route).State.Hp<=0||!learnedSkills.TryGetValue(route.CharacterId,out var known)||
            !known.Contains(skill.Id))return 0x884;
        if(!plus.IsValid||!minus.IsValid)return 0x884;
        if(Enumerable.Range(0,4).Any(i=>plus.At(i)>0&&minus.At(i)>0))return 0x889;
        var current=empowerments.GetValueOrDefault(route.CharacterId)??new();
        var own=new SkillEmpowerment(current.GetValueOrDefault(skill.Id));
        var aggregate=catalog.TotalEmpowerment(skill.Id,current);
        int[] next=new int[4];
        for(int i=0;i<4;i++)
        {
            if(minus.At(i)>own.At(i)||aggregate.At(i)+plus.At(i)>5)return 0x884;
            next[i]=own.At(i)+plus.At(i)-minus.At(i);
            if(next[i]>5)return 0x884;
        }
        int spent=current.Values.Sum(v=>new SkillEmpowerment(v).Total)+plus.Total-minus.Total;
        if(spent>budget||spent<0)return 0x883;
        var inventory=CaptureInventory(route);
        if(minus.Total>0)
        {
            if(resetItem is not ushort item||inventory is null)return 0x886;
            int left=minus.Total;
            foreach(var cell in inventory.Cells.Where(c=>c.Box==9&&c.ItemId==item).OrderBy(c=>c.Slot).ToArray())
            {
                int count=Math.Min(left,cell.Lot);
                if(count>0)inventory=inventory!.ConsumeBagLot(cell.Slot,item,count);
                left-=count;if(left==0)break;
            }
            if(left!=0||inventory is null)return 0x886;
        }
        var changed=new Dictionary<ushort,ushort>(current);
        ushort value=SkillEmpowerment.From(next[0],next[1],next[2],next[3]).Packed;
        if(value==0)changed.Remove(skill.Id);else changed[skill.Id]=value;
        save(CaptureSnapshot(route) with {Empowerments=changed.Count==0?null:changed,Inventory=inventory});
        if(changed.Count==0)empowerments.Remove(route.CharacterId);else empowerments[route.CharacterId]=changed;
        if(inventory is not null)inventories[route.CharacterId]=inventory;
        remaining=(byte)Math.Clamp(budget-spent,0,255);
        return 0x881;
    }

    internal bool CancelMagic(CombatRoute route) => Current(route) &&
        pendingMagic.TryGetValue(route.CharacterId,out var cast) && !cast.Launched && pendingMagic.Remove(route.CharacterId);

    internal PlayerAttackAttempt? CompleteMagic(CombatRoute route,int nowTenths)
    {
        OutsideTick();
        if(!Current(route) || !pendingMagic.TryGetValue(route.CharacterId,out var cast) || cast.Route!=route)
            return new PlayerAttackAttempt(Outcome.Missing,null);
        if(nowTenths<lastTick || nowTenths<lastEvent) return new PlayerAttackAttempt(Outcome.Invalid,null);
        var map=loaded[route.MapId];
        bool targetValid=cast.FieldCenter.HasValue || (cast.SupportTarget is {} target
            ?Current(target)&&target.MapId==route.MapId&&map.CheckSupport(route.Identity,target.Identity,nowTenths,cast.Skill,cast.SightRadius,false)==Outcome.Ok
            :ReferenceEquals(map.SkillTargetToken(cast.MobId),cast.Target)&&map.Health(cast.MobId).Alive);
        if(Capture(route).State.Hp==0 || !targetValid || !cast.Launched&&AttackRestricted(route))
        {
            pendingMagic.Remove(route.CharacterId);
            return new PlayerAttackAttempt(Outcome.Missing,null){FollowupSkillImpact=cast.Stage>0};
        }
        if(nowTenths<cast.Due) return null;
        pendingMagic.Remove(route.CharacterId);
        return cast.Launched ? ImpactMagic(cast,nowTenths) : LaunchMagic(cast,nowTenths);
    }

    // NA2016 csl_SPCheck: fixed cost plus trunc(maximum * permille / 1000).
    // Current HP must be strictly greater than cost; current SP may equal cost.
    private bool CanPaySkill(CombatRoute route,CharacterSpirit spirit,InstantMagicSkill skill,out int hp,out int sp)
    {
        var life=loaded[route.MapId].Roster.Capture(route.Identity);
        long hpCost=skill.FlatHp+(long)life.MaxHp*skill.HpRatePermille/1000;
        long spCost=Math.Max(0,skill.Sp+(long)spirit.Maximum*skill.SpRatePermille/1000-skill.SpRateEmpowermentOffset);
        hp=sp=0;
        if(!life.Eligible||hpCost<0||hpCost>=life.Hp||spCost>spirit.Current)return false;
        hp=(int)hpCost;
        sp=(int)spCost;
        return true;
    }

    internal PlayerAttackAttempt CastMagic(CombatRoute route,int mobId,int nowTenths,InstantMagicSkill skill,
        CharacterClassStats stats,MagicWeaponPower weapon,bool moving=false,CombatRoute? supportTarget=null,int sightRadius=0,Func<IEnumerable<CombatRoute>>? areaPeers=null,
        PursuitPoint? fieldCenter=null,int? casterBodySize=null,Func<int,bool>? fieldTargets=null)
    {
        OutsideTick();
        if (!Current(route) || !spirits.TryGetValue(route.CharacterId,out var spirit)) return new(Outcome.Missing,null);
        if (nowTenths < 0 || nowTenths < lastTick || nowTenths < lastEvent || !CanPaySkill(route,spirit,skill,out _,out _))
            return new(Outcome.Invalid,null);
        int groupKey = 65536 + skill.CooldownGroup;
        if (skillCooldowns.TryGetValue(route.CharacterId,out var delays) &&
            (delays.GetValueOrDefault(skill.Id)>nowTenths ||
             (skill.CooldownGroup != 0 && delays.GetValueOrDefault(groupKey)>nowTenths)))
            return new(Outcome.Cooldown,null);
        if(AttackRestricted(route))return new(Outcome.Blocked,null);
        if(pendingMagic.ContainsKey(route.CharacterId)) return new(Outcome.Cooldown,null);
        if(skill.CastTimeMs>0 && moving) return new(Outcome.Cooldown,null);
        if(skill.IsSupport!=supportTarget.HasValue||
            (skill.FirstTarget==SkillTargetKind.Spot)!=fieldCenter.HasValue||
            fieldCenter.HasValue&&supportTarget.HasValue)return new(Outcome.Invalid,null);
        var map=loaded[route.MapId];
        Outcome validation;object? target;
        if(fieldCenter is {} center)
        {
            validation=map.CheckFieldMagic(route.Identity,center,nowTenths,skill,casterBodySize);
            target=center;
        }
        else if(supportTarget is {} peer)
        {
            if(!Current(peer)||peer.MapId!=route.MapId)return new(Outcome.Missing,null);
            validation=map.CheckSupport(route.Identity,peer.Identity,nowTenths,skill,sightRadius,true);
            target=peer.Identity;
        }
        else
        {
            validation=map.CheckMagic(route.Identity,mobId,nowTenths,skill);
            target=map.SkillTargetToken(mobId);
        }
        if(validation!=Outcome.Ok)return new(validation,null);
        if(target is null)return new(Outcome.Missing,null);
        // Zone.c 305850: three-tick shift for ordinary non-moving object skill.
        long delay=(skill.CastTimeMs>0 ? Math.Max(1,skill.CastTimeMs/100) : 0)+(skill.IsMovingSkill?0:3);
        var cast=new PendingMagic(route,mobId,target,skill,stats,weapon,(long)nowTenths+delay,SupportTarget:supportTarget,SightRadius:sightRadius,AreaPeers:skill.IsFriendlyArea?areaPeers:null,FieldCenter:fieldCenter,CasterBodySize:casterBodySize,FieldTargets:fieldTargets);
        if(delay==0) return LaunchMagic(cast,nowTenths);
        pendingMagic.Add(route.CharacterId,cast);
        lastEvent=nowTenths;
        return new(Outcome.Ok,null);
    }

    private PlayerAttackAttempt LaunchMagic(PendingMagic cast,int nowTenths)
    {
        var route=cast.Route;
        var skill=cast.Skill;
        if(AttackRestricted(route))return new(Outcome.Blocked,null);
        if(!spirits.TryGetValue(route.CharacterId,out var spirit) || !CanPaySkill(route,spirit,skill,out _,out _))
            return new(Outcome.Invalid,null);
        var map=loaded[route.MapId];
        var accepted=cast.FieldCenter is {} center
            ?map.ReserveFieldMagic(route.Identity,center,nowTenths,skill,cast.CasterBodySize)
            :cast.SupportTarget is {} peer
            ?Current(peer)&&peer.MapId==route.MapId?map.ReserveSupport(route.Identity,peer.Identity,nowTenths,skill,cast.SightRadius):Outcome.Missing
            :map.ReserveMagic(route.Identity,cast.MobId,nowTenths,skill);
        if(accepted!=Outcome.Ok) return new(accepted,null);
        if(!skillCooldowns.TryGetValue(route.CharacterId,out var delays))
            skillCooldowns.Add(route.CharacterId,delays=new());
        foreach(int key in delays.Where(k=>k.Value<=nowTenths).Select(k=>k.Key).ToArray()) delays.Remove(key);
        if(skill.CooldownMs>0) delays[skill.Id]=(long)nowTenths+(skill.CooldownMs+99L)/100;
        if(skill.CooldownGroup!=0 && skill.GroupCooldownMs>0)
            delays[65536+skill.CooldownGroup]=(long)nowTenths+(skill.GroupCooldownMs+99L)/100;
        lastEvent=nowTenths;
        // Zone.c 44101 stores the native skill swing deadline.
        skillSwingDeadlines[route.CharacterId]=(long)nowTenths+skill.SwingTimeMs/100;
        // Zone.c 41926 + 44151: floor(HitTime/100) minus two ticks, ordinary
        // single target without RandomTargetNumber. Clamp past-due to current tick.
        long hitDelay=skill.ImpactStages.Count>0?skill.ImpactStages[0].DelayTenths:Math.Max(0,skill.HitTimeMs/100-2);
        cast=cast with {Launched=true,LaunchTick=nowTenths,Due=(long)nowTenths+hitDelay};
        if(hitDelay==0) return ImpactMagic(cast,nowTenths) with {SkillLaunched=true};
        pendingMagic.Add(route.CharacterId,cast);
        return new PlayerAttackAttempt(Outcome.Ok,null){SkillLaunched=true};
    }

    private PlayerAttackAttempt ImpactMagic(PendingMagic cast,int nowTenths)
    {
        var route=cast.Route;
        int hpCost=0,spCost=0;
        if(!spirits.TryGetValue(route.CharacterId,out var spirit) ||
            cast.Stage==0&&!CanPaySkill(route,spirit,cast.Skill,out hpCost,out spCost))
            return new(Outcome.Invalid,null);
        void Pay()
        {
            spirits[route.CharacterId]=spirit with {Current=spirit.Current-spCost};
            if(hpCost!=0)
            {
                var roster=loaded[route.MapId].Roster;
                roster.ApplyNonlethalPeriodicDamage(route.Identity,hpCost);
            }
        }
        if(cast.FieldCenter is {} fieldCenter)
        {
            var map=loaded[route.MapId];
            // sbe_BlastLocate 310957–310967: pay once on first impact even
            // when the live scanner returns zero eligible targets.
            int inRadius=0,eligible=0;
            var targets=map.SelectFieldMagicTargets(route.Identity,fieldCenter,nowTenths,cast.Skill,cast.FieldTargets,
                (inside,allowed)=>{inRadius=inside;eligible=allowed;});
            if(targets is null)return new(Outcome.Missing,null);
            Pay();
            lastEvent=nowTenths;
            var hits=new List<FieldSkillHit>(targets.Count);
            foreach(int id in targets)
            {
                var fieldResult=map.CastMagic(route.Identity,id,nowTenths,cast.Skill,cast.Stats,cast.Weapon,fieldCenter);
                if(fieldResult.Outcome!=Outcome.Ok||fieldResult.Hit is not {} hit)
                    throw new InvalidOperationException("Validated field target failed impact");
                hits.Add(new(id,hit));
            }
            return new PlayerAttackAttempt(Outcome.Ok,null){FieldHits=hits.AsReadOnly(),
                Observation=new(spCost,hits.Count,inRadius,eligible)};
        }
        if(cast.SupportTarget is {} target)
        {
            var map=loaded[route.MapId];
            if(!Current(target)||target.MapId!=route.MapId)return new(Outcome.Missing,null);
            var valid=map.CheckSupport(route.Identity,target.Identity,nowTenths,cast.Skill,cast.SightRadius,false);
            if(valid!=Outcome.Ok)return new(valid,null);
            // Resolve live candidates on the actor at impact, never retain a snapshot
            // of session handles across a delayed cast. The caster occupies one slot.
            var recipients=new List<CombatRoute>{target};
            if(cast.Skill.IsFriendlyArea&&cast.AreaPeers is {} peers)
            {
                var center=Capture(route).Position;
                long DistanceSquared(CombatRoute peer)
                {
                    var p=Capture(peer).Position;
                    long dx=(long)p.X-center.X,dy=(long)p.Y-center.Y;
                    return dx*dx+dy*dy;
                }
                int radius=Math.Min(cast.Skill.AreaRadius,cast.SightRadius);
                recipients.AddRange(peers().Distinct().Where(p=>p!=route&&p.MapId==route.MapId&&Current(p)&&
                    map.InFriendlyCircle(route.Identity,p.Identity,nowTenths,radius))
                    .OrderBy(DistanceSquared).ThenBy(p=>p.Identity.Handle).Take(cast.Skill.TargetNumber-1));
            }
            // Validate state source availability before mutating HP or SP.
            if(cast.Skill.Effects.Count>0&&(curseCatalog is null||cursePolicies is null||
                cast.Skill.Effects.Any(e=>!e.IsBeneficial||cursePolicies.Find(e.Definition.SaveType) is null||
                    AbnormalParameterLayers.FromActions(e.SubState.Actions).ChangesResourceMaximums&&
                    recipients.Any(p=>resourceClassStats?.Invoke(p.CharacterId,levels.GetValueOrDefault(p.CharacterId,(byte)1)) is null))))
                return new(Outcome.Invalid,null);
            // Native impact pays SP before state application; a self buff may clamp SP.
            Pay();
            lastEvent=nowTenths;
            var passive=PassiveParameters(route.Identity);
            int buffRate=cast.Skill.UsesPassiveBuffTimeRate?passive.BuffTimeRateDelta:0;
            int heal=cast.Skill.HealAmount;
            if(heal>0&&cast.Skill.UsesPassiveHealRate)
                heal=checked(heal+(int)((long)heal*passive.HealRateDelta/1000));
            var primary=ApplySupport(target);
            return new(Outcome.Ok,recipients.Count==1?primary:primary with
                {AdditionalSupportHits=recipients.Skip(1).Select(ApplySupport).ToArray()})
                {Observation=new(spCost,recipients.Count)};

            PlayerHitResult ApplySupport(CombatRoute recipient)
            {
                SkillStatusOutcome status=SkillStatusOutcome.None;
                if(cast.Skill.StateRemoval is {} removal)
                {
                    if(playerStates.TryGetValue(recipient.CharacterId,out var engine)&&
                        engine.RemoveBySkill(removal,nowTenths)>0)
                    {
                        if(engine.At(nowTenths).Count==0)playerStates.Remove(recipient.CharacterId);
                        RefreshResourceBonus(recipient);
                    }
                    // Native smo_Dispel marks enchant result even when no state matches.
                    status|=SkillStatusOutcome.Applied;
                }
                var grade=resourceItems is not null&&inventories.TryGetValue(recipient.CharacterId,out var inv)
                    ?CharacterEquipmentParameters.FromInventory(inv,resourceItems).Grade:default;
                foreach(var effect in cast.Skill.Effects)
                {
                    int draw=map.RollSupportState();
                    if(!effect.ShouldProc(draw))continue;
                    int resistance=NativeAbnormalResistance.FixedGradePermille(grade,effect.Definition.DispelIndex,effect.SubDispelIndex);
                    if(NativeAbnormalResistance.Resists(resistance,map.RollSupportState()))
                    {status|=SkillStatusOutcome.Resisted;continue;}
                    if(TryApplyPlayerState(recipient,effect,route.Identity,draw,cast.Skill.EmpoweredKeepTimeMs,passiveBuffRate:buffRate))
                        status|=SkillStatusOutcome.Applied;
                }
                // TemplateStore resolves actual recovery after enchant application.
                int recovered=map.HealLivingPlayer(recipient.Identity,heal);
                var hp=map.Roster.Capture(recipient.Identity);
                return new PlayerHitResult(0,new MapMobHealth(hp.Hp,hp.MaxHp),false)
                    {SupportTarget=recipient.Identity,IsHealing=cast.Skill.HealAmount>0,RecoveredHp=recovered,SkillStatus=status};
            }
        }
        int multiplier=cast.Skill.ImpactStages.Count==0?1000:cast.Skill.ImpactStages[cast.Stage].DamagePermille;
        var result=loaded[route.MapId].CastMagic(route.Identity,cast.MobId,nowTenths,cast.Skill,cast.Stats,cast.Weapon,damagePermille:multiplier);
        if(result.Outcome!=Outcome.Ok)return result with {FollowupSkillImpact=cast.Stage>0};
        // Zone.c sbe_BlastObject consumes only at hit step zero (or ordinary -1).
        if(cast.Stage==0)Pay();
        lastEvent=nowTenths;
        int nextStage=cast.Stage+1;
        bool more=nextStage<cast.Skill.ImpactStages.Count&&result.Hit is {Killed:false};
        if(more)pendingMagic.Add(route.CharacterId,cast with {Stage=nextStage,Due=cast.LaunchTick+cast.Skill.ImpactStages[nextStage].DelayTenths});
        return result with {Observation=new(spCost,1),MoreSkillImpacts=more,FollowupSkillImpact=cast.Stage>0};
    }

    public Outcome Loot(CombatRoute route, long dropId, int range)
    {
        OutsideTick();
        return Current(route) ? loaded[route.MapId].TryLoot(dropId, route.Identity, range) : Outcome.Missing;
    }
    // The host supplies the catalogue, pickup range and currently available bag capacity.
    // No item identifier or lot is accepted from a pickup command.
    internal Outcome LootItem(CombatRoute route, long dropId, int range, InventoryItemCatalog catalog, int bagCapacity,
        Action<CombatCharacterSnapshot>? save=null)
    {
        OutsideTick();
        if (!Current(route) || !inventories.TryGetValue(route.CharacterId, out var inventory))
            return Outcome.Missing;
        if (bagCapacity is < 1 or > 1024) return Outcome.Invalid;
        return loaded[route.MapId].TryLootItem(dropId, route.Identity, range, item =>
        {
            if (catalog.Find(item.ItemId) is not { } definition||
                item.Attributes is RidingItemAttributes ride&&ride.IsExpired(classicUtc())) return Outcome.Invalid;
            var plan=inventory.PlanLootPickup(item,definition,bagCapacity,out var next,out _);
            if(plan!=Outcome.Ok)return plan;
            if(next is null)return Outcome.Invalid;
            save?.Invoke(CaptureSnapshot(route) with {Inventory=next});
            inventories[route.CharacterId] = next;
            return Outcome.Ok;
        });
    }

    public MapMobHealth Health(int mapId, int mobId) => loaded[mapId].Health(mobId);
    public IReadOnlyList<MapCombatTick> Tick(int nowTenths)
    {
        OutsideTick();
        if (nowTenths < 0 || nowTenths <= lastTick || nowTenths < lastEvent)
            throw new ArgumentException("Invalid world clock");
        lastTick = nowTenths;
        ticking = true;
        var results = new List<MapCombatTick>(loaded.Count);
        try
        {
            foreach (var map in loaded.OrderBy(p=>p.Key).Select(p=>p.Value))
            {
                var pulses=AdvancePlayerStates(map.MapId,nowTenths);
                results.Add(map.Tick(nowTenths) with {PlayerPeriodicHits=pulses});
            }
            foreach(int id in playerStates.Keys.ToArray())
            {
                var route=routes[id];
                if(loaded[route.MapId].Roster.Hp(route.Identity)==0)
                    RetainTbCurse(id,AbnormalStateSaveReason.Death);
            }
        }
        finally { ticking = false; }
        return Array.AsReadOnly(results.Select(CompletePeriodicRewards).ToArray());
    }
}
