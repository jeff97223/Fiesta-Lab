using FiestaLab.Content;
using FiestaLab.Core;
using FiestaLab.EmuZone;
using FiestaLab.Diagnostics;
using FiestaLab.Login;
using FiestaLab.WorldManager;

namespace FiestaLab.ServerHost;

/// <summary>Original starter data and optional adjacent populated fields.
/// The scenario uses the existing lazy map/portal assembly. No admission changes.</summary>
public sealed record RouNPreparation(ServerRuntime Runtime, int MapId,
    EmuZoneBlockNavigation Navigation, MobRegenPlan Population)
{
    public int? ForestMapId { get; init; }
    public IReadOnlyList<string> PreparedMaps { get; init; } = Array.Empty<string>();
    public ZonePortalSettings? Portals { get; init; }
    public IReadOnlyDictionary<int, NavigablePopulationResult> PlacementReports { get; init; }
        = new Dictionary<int, NavigablePopulationResult>();

    public RouNPreparation WarmupForPlay(bool strict,Action<int,Exception> skipUnavailable, Action<CombatPortal>? skipPortal=null)
    {
        Runtime.World.PrepareRegisteredMaps(MapId,skipUnavailable,skipPortal,strict);
        var ready = PreparedMaps.Where(name=>Runtime.Settings.ResolveMapId(name).HasValue).ToArray();
        return this with
        {
            PreparedMaps=Array.AsReadOnly(ready),
            ForestMapId=ForestMapId is int id && Runtime.World.IsRegistered(id) ? id : null
        };
    }

    public static async Task<RouNPreparation> LoadAsync(string directory,
        string persistenceDirectory, ushort worldPort, ushort zonePort, bool includeForest = false, int? combatSeed = null, int? dropSeed = null,
        int autosaveIntervalTenths = 300, bool includeAdjacent = false, string? mapSelection = null, DiagnosticCollector? diagnostics=null)
    {
        if (worldPort == 0 || zonePort == 0 || worldPort == zonePort)
            throw new ArgumentException("Distinct nonzero service ports required");
        string root = Path.GetFullPath(directory);
        var data = await GameDataCatalog.LoadAsync(root);
        var movementSpeed=data.MovementSpeed??(includeForest?
            throw new InvalidDataException("Missing original ChrCommon movement speeds"):CharacterMovementSpeed.Normal);
        var integrity = ZoneDataIntegrity.Load(root);
        var startMap = data.Characters.Defaults.Starts.OrderBy(s=>s.Class)
            .Select(s=>s.Map).FirstOrDefault(name=>data.Fields.ResolveOrdinary(name).HasValue)
            ?? throw new InvalidDataException("No ordinary character start field");
        if(!startMap.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_'))
            throw new InvalidDataException("Invalid ordinary starter field name");
        int town = data.Fields.ResolveOrdinary(startMap)!.Value;
        // Owner decision 2026-12-14: use the same normal-magic support on every prepared field.
        // Profile validation still distinguishes unsupported effects from ordinary magic.
        bool EnableNormalMagic(FieldDefinition _) => true;
        var source = new FieldPopulationSource(Path.Combine(root, "MobRegen"),
            data.Fields, data.Mobs, data.Weapons,EnableNormalMagic,
            data.AbnormalStates,data.AbnormalStatePolicies);
        MobRegenPlan population;
        try { population=source.LoadPlan(town); }
        catch(Exception e) when(MapPreparationException.IsDataFailure(e))
        {throw new MapPreparationException(town,startMap,e);}
        // Original Windows data is case insensitive (e.g. Linkfield01 and
        // linkfield01.shbd). Only actual directory entries can be selected.
        var blockFiles=Directory.EnumerateFiles(Path.Combine(root,"BlockInfo"))
            .GroupBy(path=>Path.GetFileName(path),StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g=>g.Key,g=>g.ToArray(),StringComparer.OrdinalIgnoreCase);
        string? FindBlockFile(string name)
        {
            if(!blockFiles.TryGetValue(name,out var paths))return null;
            if(paths.Length!=1)throw new InvalidDataException("Ambiguous native collision filename");
            return paths[0];
        }
        EmuZoneBlockNavigation LoadGrid(int id,string name)
        {
            string movement=FindBlockFile(name+".shbd") ??
                throw new InvalidDataException("Missing native movement bitmap");
            return EmuZoneBlockNavigation.Load(id,movement,FindBlockFile(name+".shab"),FindBlockFile(name+".sbi"));
        }
        EmuZoneBlockNavigation nav;
        try { nav=LoadGrid(town,startMap); }
        catch(Exception e) when(MapPreparationException.IsDataFailure(e))
        {throw new MapPreparationException(town,startMap,e);}
        byte[]? Attributes(InitialItemCell cell) => data.InventoryItems is { } items
            ? Na2016PlainStarterAttributes.Resolve(items, cell)
            : Na2016PlainStarterAttributes.Resolve(data.Characters, cell);

        if (!includeForest)
        {
            // Preserve the established one-map diagnostic.
            if (population.DeclaredPopulation != 0 || population.Exclusions.Count != 0)
                throw new InvalidDataException("Starter field population needs an explicit combat configuration");
            var single = new CatalogCombatWorld(id =>
            {
                if (id != town) throw new InvalidOperationException("Unregistered starter field");
                var instance = new CatalogCombatMap(id, 64, data.Mobs, data.Weapons, nav,
                    nav.CanTraverse, _ => null,
                    _ => throw new InvalidOperationException("No combat in empty-map diagnostic"),
                    _ => throw new InvalidOperationException("No combat in empty-map diagnostic"),
                    (_, _) => throw new InvalidOperationException("No combat in empty-map diagnostic"),
                    500, playerMovementSpeed: movementSpeed);
                instance.Populate(population);
                return instance;
            });
            single.Register(town);
            return new(ServerRuntime.Compose(data, integrity, single, persistenceDirectory,
                new LoginWorld(1, "FiestaLab", 6), worldPort,
                id => id == town ? zonePort : null, Attributes, 10000, autosaveIntervalTenths), town, nav, population) { PreparedMaps=new[]{startMap} };
        }

        var itemsCatalog = data.InventoryItems ?? throw new InvalidDataException("Missing original item/class tables");
        var classCatalog = data.ClassStats ?? throw new InvalidDataException("Missing original class parameter tables");
        if (data.Experience is null || data.CombatSkills is null ||
            data.Characters.Defaults.Starts.Where(s=>s.Level==1).Any(s=>classCatalog.Find(s.Class,1) is null))
            throw new InvalidDataException("Missing starter combat/class data");
        var drops = await MonsterDropCatalog.LoadAsync(root, itemsCatalog);
        var grids = new Dictionary<int, EmuZoneBlockNavigation> { [town] = nav };
        var portalPlan = data.Fields.PlanPortals(data.Npcs, 100, 30);
        var available=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        var ordinaryIds=data.Fields.Ordinary.Select(f=>f.RuntimeId).ToHashSet();
        foreach(var f in data.Fields.Fields.Where(f=>!ordinaryIds.Contains(f.RuntimeId)))
            Console.WriteLine($"{f.ClientMap}: skipped (non-ordinary field or missing unique MapInfo binding)");
        foreach(var table in data.Fields.Tables.Where(t=>!t.Name.Equals("FieldList",StringComparison.OrdinalIgnoreCase)))
            if(table.Rows.Count>0)
                Console.WriteLine($"{table.Name}: skipped {table.Rows.Count} non-ordinary entries");
        foreach(var b in source.Bindings)
        {
            string name=b.Field.ClientMap;
            // Do not turn the field name into an unbounded or relative path.
            if(!name.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_') ||
                b.Filename is null||!blockFiles.ContainsKey(name+".shbd"))
            {
                if(mapSelection is null)
                    diagnostics?.RecordPreparationIssue(PreparationStage.MapDiscovery,new InvalidDataException(
                        b.Filename is null ? "Missing native map regeneration file" :
                        !blockFiles.ContainsKey(name+".shbd") ? "Missing native movement bitmap" : "Invalid native map name"),
                        fatal:false,mapId:b.Field.RuntimeId,mapName:name);
                Console.WriteLine($"{name}: skipped (invalid name or missing native regeneration/collision data)");
                continue;
            }
            available.Add(name,b.Field.RuntimeId);
        }

        HashSet<int> selected;
        int? DirectNeighbour(HashSet<int> ids) => portalPlan.Portals
            .Where(p=>p.SourceMapId==town&&ids.Contains(p.DestinationMapId))
            .OrderByDescending(p=>portalPlan.Portals.Any(back=>back.SourceMapId==p.DestinationMapId&&back.DestinationMapId==town))
            .ThenBy(p=>p.DestinationMapId).ThenBy(p=>p.Id).Select(p=>(int?)p.DestinationMapId).FirstOrDefault();
        if(mapSelection is not null)
        {
            selected=new HashSet<int>();
            foreach(string name in mapSelection.Split(',',StringSplitOptions.TrimEntries))
                if(!available.TryGetValue(name,out int id)||!selected.Add(id))
                    throw new ArgumentException("Configured map selection contains an unknown, unavailable or duplicate name.");
            if(!selected.Contains(town))
                throw new ArgumentException("Configured map selection must include the character start field.");
        }
        else if(includeAdjacent)
            selected=available.Values.ToHashSet();
        else
        {
            selected=new HashSet<int>{town};
            if(DirectNeighbour(available.Values.ToHashSet()) is int adjacent)
                selected.Add(adjacent);
        }
        if(!selected.Contains(town)) throw new InvalidDataException("Starter field lacks required map data.");
        foreach(var exclusion in data.Npcs.Exclusions)
        {
            if(exclusion.Reason=="Special gate role" ||
                data.Fields.ResolveOrdinary(exclusion.Npc.Map) is not int from || !selected.Contains(from))
                continue;
            diagnostics?.RecordPreparationIssue(PreparationStage.PortalData,
                new InvalidDataException(exclusion.Reason),fatal:false,mapId:from,linkId:exclusion.Npc.RowId,mapName:exclusion.Npc.Map);
        }
        // Intentional selection is not a data defect, nor is a non-ordinary gate.
        if(mapSelection is null)
            foreach(var portal in portalPlan.Portals.Where(p=>selected.Contains(p.SourceMapId)&&!available.Values.Contains(p.DestinationMapId)))
                diagnostics?.RecordPreparationIssue(PreparationStage.PortalData,
                    new InvalidDataException("Portal destination has no complete map data"),
                    fatal:false,mapId:portal.SourceMapId,targetMapId:portal.DestinationMapId,linkId:portal.Id,
                    mapName:data.Fields.Ordinary.Single(f=>f.RuntimeId==portal.SourceMapId).ClientMap);
        int? forest=DirectNeighbour(selected);
        var preparedNames=Array.AsReadOnly(data.Fields.Ordinary.Where(f=>selected.Contains(f.RuntimeId))
            .OrderBy(f=>f.RuntimeId).Select(f=>f.ClientMap).ToArray());
        var reports = new Dictionary<int, NavigablePopulationResult>();
        var reportedDropLimitations = new System.Collections.Concurrent.ConcurrentDictionary<string,byte>(StringComparer.OrdinalIgnoreCase);
        var lootRandom=dropSeed is int lootSeed ? new Random(lootSeed) : Random.Shared;
        // Independent random draws for magic hit and damage. Explicit seed only
        // for reproducible integration tests; the normal runtime uses fresh draws.
        var magicRandom = combatSeed is int seed ? new Random(seed) : Random.Shared;
        // Independent status draws preserve existing hit/damage and loot sequences.
        var curseRandom=combatSeed is int curseSeed ? new Random(unchecked(curseSeed^0x5a17c9e3)) : Random.Shared;
        var skillStatusRandom=combatSeed is int statusSeed ? new Random(unchecked(statusSeed^0x31a62c7d)) : Random.Shared;
        var tacticRandom=combatSeed is int tacticSeed?new Random(unchecked(tacticSeed^0x214cb853)):Random.Shared;
        var wanderRandom=combatSeed is int wanderSeed?new Random(unchecked(wanderSeed^0x43f17a29)):new Random();
        int Draw(Random rng,int limit){if(ReferenceEquals(rng,Random.Shared))return rng.Next(limit);lock(rng)return rng.Next(limit);}
        CatalogCombatWorld? combatWorld=null;
        AccountCharacterRoster? roster = null;
        (CharacterClassStats Stats, CharacterInventory Inventory, byte Class, FreeStatEffects FreeEffects) Loadout(TargetIdentity id) =>
            roster?.CombatLoadout(id) ?? throw new InvalidDataException("Missing authoritative combat loadout");
        // Original base class stats and equipped ItemInfo WC/AC, with provisional
        // P1 normal-attack cadence/range fallback; no hardcoded weapon ID or damage.
        PlayerAttackRules? Rules(TargetIdentity id)
        {
            if (roster?.CombatLoadout(id) is not { } loadout) return null;
            // Zone.c so_AttackRange: Archer base class 11 -> 450; others -> 100.
            // P1 owns only the five ordinary starting classes, not job changes.
            int range=loadout.Class==11 ? 450 : 100;
            return new PlayerAttackRules(range,Math.Max(1,(int)(((long)itemsCatalog.NormalAttackIntervalMs(loadout.Inventory)*(1000+(combatWorld?.PlayerStateArgument(id,21)??0))+99999)/100000)),1000);
        }
        PhysicalAttackProfile Attack(TargetIdentity id)
        {
            var loadout = Loadout(id);
            var gear=roster?.CombatEquipmentParameters(id,loadout.Inventory,itemsCatalog)
                ??CharacterEquipmentParameters.FromInventory(loadout.Inventory,itemsCatalog);
            return new(loadout.Stats.Level,loadout.Stats.Strength,gear.WcMin,gear.WcMax)
                { Dexterity=loadout.Stats.Dexterity, Aim=gear.Aim,
                    Mastery=gear.WeaponMastery,
                    FreeDamage=loadout.FreeEffects.Wc, FreeMagicDamage=loadout.FreeEffects.Ma, FreeAim=loadout.FreeEffects.Aim,
                    AimRateDelta=gear.Grade.HitRateDelta,
                    Abnormal=combatWorld?.PlayerParameterLayers(id).ToCombatLayers()??default };
        }
        PhysicalDefenseProfile Defense(TargetIdentity id)
        {
            var loadout = Loadout(id);
            var gear=CharacterEquipmentParameters.FromInventory(loadout.Inventory,itemsCatalog)
                .WithPassive(roster?.PassiveParameters(id)??default);
            return new(loadout.Stats.Level,loadout.Stats.Constitution,gear.Ac)
                { Dexterity=loadout.Stats.Dexterity,Evasion=gear.Evasion,PassiveEvasion=gear.PassiveEvasion,
                    FreeArmour=loadout.FreeEffects.Ac,FreeEvasion=loadout.FreeEffects.Evasion,
                    ShieldBlockPermille=EmuZoneDamage.PlainShieldBlockPermille(gear.ShieldAc,loadout.FreeEffects.Block),
                    EvasionRateDelta=gear.Grade.BlockRateDelta,
                    Abnormal=combatWorld?.PlayerParameterLayers(id).ToCombatLayers()??default };
        }
        MagicalDefenseProfile MagicDefense(TargetIdentity id)
        {
            var loadout=Loadout(id);
            var gear=CharacterEquipmentParameters.FromInventory(loadout.Inventory,itemsCatalog)
                .WithPassive(roster?.PassiveParameters(id)??default);
            return new(loadout.Stats.Level,loadout.Stats.MentalPower,gear.Mr)
            {
                Dexterity=loadout.Stats.Dexterity,Evasion=gear.Evasion,PassiveEvasion=gear.PassiveEvasion,
                FreeArmour=loadout.FreeEffects.Mr,FreeEvasion=loadout.FreeEffects.Evasion,
                ShieldBlockPermille=EmuZoneDamage.PlainShieldBlockPermille(gear.ShieldAc,loadout.FreeEffects.Block),
                    EvasionRateDelta=gear.Grade.BlockRateDelta,
                Abnormal=combatWorld?.PlayerParameterLayers(id).ToCombatLayers()??default
            };
        }
        IReadOnlyList<MapItemReward> RollRewards(MobDefinition mob,string? breederGroup,TargetIdentity attacker)
        {
            var result=drops.RollPlain(mob.Name,breederGroup,Loadout(attacker).Stats.Level,mob.Level,
                limit=>Draw(lootRandom,limit),
                item=>Attributes(new InitialItemCell(9,0,item.ItemId,item.Lot)) is not null);
            if(result.UnsupportedSelections>0 && reportedDropLimitations.TryAdd(mob.Name,0))
                Console.WriteLine($"Drop attribute coverage incomplete for {mob.Name}; selected items requiring unsupported attributes are not substituted.");
            return result.Rewards;
        }
        var assembly = source.CreateNavigableWorld(field =>
        {
            if(!grids.TryGetValue(field.RuntimeId,out var grid))
            {
                // Additional grids and their population are allocated only on first map entry.
                grid=LoadGrid(field.RuntimeId,field.ClientMap);
                grids.Add(field.RuntimeId,grid);
            }
            // Reuse the existing bounded A* and fair per-map scheduler (M019-M021).
            // Each map owns its planner; preserve the original collision/visibility delegate.
            var navigation = new EmuZonePathNavigation(grid);
            bool enableCurse=EnableNormalMagic(field) && data.AbnormalStates is not null && data.AbnormalStatePolicies is not null;
            return new CatalogCombatMap(field.RuntimeId,64,data.Mobs,data.Weapons,navigation,grid.CanTraverse,
                Rules,Attack,Defense,(mob,weapon)=>new MobRuntimeRules(mob.Strength ?? 0,checked(weapon.Range+NativeFieldSkillRange.PlayerBodySize),
                    MobStepBudget.NativeSpeeds(
                        mob.WalkSpeed ?? throw new InvalidDataException("Missing native WalkSpeed: "+mob.Name),
                        mob.RunSpeed ?? throw new InvalidDataException("Missing native RunSpeed: "+mob.Name)),
                    new(2,5),1),
                500,playerMovementSpeed:movementSpeed,useDataAttackTiming:true,
                magicRoll:()=>Draw(magicRandom,1000),physicalRoll:()=>Draw(magicRandom,1000),
                rollDrops:RollRewards, itemLifetime: id => drops.LifetimeFor(id) ??
                    throw new InvalidDataException("Missing ItemInfoServer ground item duration: " + id),
                playerMagicDefense:EnableNormalMagic(field)?MagicDefense:null,
                curseCatalog:enableCurse?data.AbnormalStates:null,
                curseImpact:enableCurse?(victim,profile,roll,now)=>
                    (combatWorld ?? throw new InvalidOperationException("Missing authoritative combat world"))
                        .ApplyMobTbCurse(victim,profile,roll,now):null,
                playerStateImpact:enableCurse?(victim,effect,roll,now)=>combatWorld!.ApplyMobState(victim,effect,roll,now):null,
                playerForcedStateImpact:enableCurse?(victim,effect,roll,now,origin)=>combatWorld!.ApplyMobState(victim,effect,roll,now,origin):null,
                curseRoll:enableCurse?()=>Draw(curseRandom,1000):null,
                mobSkillStatusRoll:data.Mobs.ResistanceProfiles is not null && data.AbnormalStates is not null
                    ?()=>Draw(skillStatusRandom,1000):null,
                mobTacticDraw:limit=>Draw(tacticRandom,limit),
                mobWanderDraw:limit=>Draw(wanderRandom,limit),
                allowSupportSkills:field.CanSkill!=0,allowFriendlyPeers:field.AllowsFriendlySkills,
                allowFieldSkills:field.CanSkill!=0,fieldAttackLine:(from,to)=>grid.NativeAttackLine(field.RuntimeId,from,to));
        },portalPlan,selected,(field,plan,result)=>
        {
            if (result.Spawned + result.Failures.Count + plan.Exclusions.Sum(e=>e.Count) != plan.DeclaredPopulation)
                throw new InvalidDataException("Incomplete population accounting");
            reports[field.RuntimeId]=result;
            Console.WriteLine($"{field.ClientMap}: monsters {result.Spawned}/{plan.DeclaredPopulation} placed; " +
                $"{plan.Exclusions.Sum(e=>e.Count)} excluded; {result.Failures.Count} unplaced");
            foreach(var exclusion in plan.Exclusions.GroupBy(e=>(e.MobName,e.Reason))
                .OrderBy(g=>g.Key.MobName,StringComparer.OrdinalIgnoreCase).ThenBy(g=>g.Key.Reason,StringComparer.Ordinal))
                Console.WriteLine($"{field.ClientMap}: population excluded {exclusion.Key.MobName} x{exclusion.Sum(e=>e.Count)} ({exclusion.Key.Reason})");
            var npcs = data.Npcs.Npcs.Where(n => string.Equals(n.Map, field.ClientMap,
                StringComparison.OrdinalIgnoreCase)).ToArray();
            int gateCount = data.Npcs.Gates.Count(g => npcs.Any(n => n.RowId == g.Npc.RowId));
            int projected = npcs.Count(n => !n.Role.EndsWith("Gate", StringComparison.OrdinalIgnoreCase)) + gateCount;
            Console.WriteLine($"{field.ClientMap}: NPC projection {projected}/{npcs.Length}; " +
                $"ordinary gate definitions {gateCount}");
        });
        var world = assembly.World;
        combatWorld=world;
        var runtime = ServerRuntime.Compose(data,integrity,world,persistenceDirectory,
            new LoginWorld(1,"FiestaLab",6),worldPort,
            id=>world.IsRegistered(id) ? zonePort : null,Attributes,10000,autosaveIntervalTenths);
        roster = runtime.Roster;
        PortalAccessProfile? Access(int id) =>
            world.RouteOf(id) is { } route && roster.CombatLoadout(route.Identity) is { } loadout
                ? new PortalAccessProfile(loadout.Stats.Level,false) : null;
        var portals = new ZonePortalSettings(data.Npcs,data.Mobs,runtime.Settings.ResolveMapName,
            runtime.Settings.ResolveMapId,(a,b)=>a!=b && world.IsRegistered(a) && world.IsRegistered(b),Access,
            RevivePoint: id=>data.Fields.OrdinaryRevivePoint(id) is { } p && world.IsRegistered(p.MapId) ? p : null,
            Merchants: NpcMerchantCatalog.Load(Path.Combine(root,"NPCItemList"),data.Npcs.Npcs,itemsCatalog),
            CanUseSoulStones:id=>data.Fields.Ordinary.Any(f=>f.RuntimeId==id && f.AllowsSoulStone),
            CanDropItems:id=>data.Fields.Ordinary.Any(f=>f.RuntimeId==id && f.CanItem!=0));
        return new(runtime,town,nav,population) { ForestMapId=forest,PreparedMaps=preparedNames,Portals=portals,PlacementReports=reports };
    }
}
