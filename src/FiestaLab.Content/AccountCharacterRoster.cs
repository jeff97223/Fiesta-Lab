using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using FiestaLab.Core;

namespace FiestaLab.Content;

// Immutable, server-approved appearance. Bit-width checks are not game-data eligibility checks.
public sealed record CharacterAppearance(byte Gender, byte Class, byte Race, byte Hair, byte HairColor, byte Face)
{
    public bool IsValid() => Gender <= 1 && Class is >= 1 and <= 31 && Race <= 3;
}

// Local persisted prison information. This record exposes status, not a sentencing or release mechanism.
public sealed record CharacterPrisonStatus(ushort Minutes, string Reason, string Remark)
{
    public bool IsValid() => Minutes > 0 &&
        Reason is { Length: <= 15 } && Remark is { Length: <= 63 } &&
        Reason.All(c => c >= ' ' && c <= '~') && Remark.All(c => c >= ' ' && c <= '~');
}

public sealed record OwnedCharacter(long AccountId, byte WorldNumber, byte Slot, int CharacterId, string Name)
{
    // Legacy roster entries deliberately retain null instead of fabricated appearance.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CharacterAppearance? Appearance { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CharacterStarterKit? StarterKit { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public uint? TutorialState { get; init; }
    // Existing local P1 characters have no prison sentence.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CharacterPrisonStatus? Prison { get; init; }
}

/// <summary>Single-owner, local P1 character roster. Account and world are supplied by trusted
/// authenticated server code, never by an untrusted character-selection packet.</summary>
public sealed class AccountCharacterRoster
{
    private readonly CatalogCombatWorld world;
    private readonly CombatCharacterSessions sessions;
    private readonly ICombatCharacterStore store;
    private readonly CharacterExperienceCatalog? experience;
    private readonly CharacterClassCatalog? classStats;
    private readonly CombatSkillCatalog? combatSkills;
    private readonly StarterSkillCatalog? passiveSkills;
    private readonly InventoryItemCatalog? parameterItems;
    public InventoryItemCatalog? EquipmentCatalog=>parameterItems;
    private readonly CharacterFreeStatCatalog? freeStatCatalog;
    private readonly int experienceCeiling;
    private readonly string filename;
    private volatile ImmutableList<OwnedCharacter> entries;
    private readonly object catalogueGate=new();
    private long nextCharacterId = 1;
    private const int MaxBytes = 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        MaxDepth = 8
    };

    public AccountCharacterRoster(string directory, CatalogCombatWorld world, ICombatCharacterStore store,
        CharacterExperienceCatalog? experience = null, int? experienceCeiling = null,
        CharacterClassCatalog? classStats = null, CombatSkillCatalog? combatSkills = null,
        InventoryItemCatalog? parameterItems = null, CharacterFreeStatCatalog? freeStatCatalog = null, StarterSkillCatalog? passiveSkills = null)
    {
        this.world = world;
        this.store = store;
        this.experience = experience;
        this.classStats = classStats;
        this.combatSkills = combatSkills;
        this.passiveSkills = passiveSkills;
        this.parameterItems = parameterItems;
        this.freeStatCatalog=freeStatCatalog;
        this.experienceCeiling = experienceCeiling ?? (int?)experience?.ConfiguredLevelLimit ?? 0;
        if (experience is not null) _ = experience.At(this.experienceCeiling);
        sessions = new CombatCharacterSessions(world, store);
        string root = Path.GetFullPath(directory);
        Directory.CreateDirectory(root);
        filename = Path.Combine(root, "character-roster-v1.json");
        entries = Read().ToImmutableList();
        if(experience is not null)world.ConfigurePeriodicRewardProgression(AdvancePeriodicReward);
        if(classStats is not null)world.ConfigureResourceParameters((id,level)=>
            entries.SingleOrDefault(c=>c.CharacterId==id)?.Appearance is {} appearance
                ?classStats.Find(appearance.Class,level):null,parameterItems,freeStatCatalog,passiveSkills);
    }

    private static bool Valid(OwnedCharacter? entry) =>
        entry is not null && entry.AccountId > 0 && entry.CharacterId > 0 &&
        entry.Slot <= 5 && entry.Name is { Length: >= 1 and <= 16 } &&
        entry.Name.All(c => char.IsAsciiLetterOrDigit(c)) &&
        (entry.Appearance is null || entry.Appearance.IsValid()) &&
        (entry.TutorialState is null or 0 or 2) &&
        (entry.Prison is null || entry.Prison.IsValid()) &&
        (entry.StarterKit is null || (entry.Appearance is not null &&
            entry.StarterKit.Class == entry.Appearance.Class && entry.StarterKit.IsValid()));

    private static bool Conflicts(OwnedCharacter a, OwnedCharacter b) =>
        a.CharacterId == b.CharacterId ||
        (a.WorldNumber == b.WorldNumber &&
         ((a.AccountId == b.AccountId && a.Slot == b.Slot) ||
          string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase)));

    public IReadOnlyList<OwnedCharacter> List(long accountId, byte worldNumber) =>
        entries.Where(c => c.AccountId == accountId && c.WorldNumber == worldNumber)
               .OrderBy(c => c.Slot).ToArray();

    /// <summary>Allocate a process-local character ID for the serial server owner.
    /// Existing roster entries and orphaned snapshots are never reused.
    /// The ID is not a persisted character until Create succeeds.</summary>
    public int AllocateCharacterId()
    {
        lock(catalogueGate)
        {
        if (entries.Count != 0)
            nextCharacterId = Math.Max(nextCharacterId, (long)entries.Max(c => c.CharacterId) + 1);
        while (nextCharacterId <= int.MaxValue)
        {
            int id = (int)nextCharacterId;
            bool available = store.Load(id) is null;
            nextCharacterId++;
            if (available) return id;
        }
        throw new InvalidOperationException("Character ID space exhausted");
        }
    }

    // Character ID, initial map, position and HP are chosen by trusted server code.
    public Outcome Create(long accountId, byte worldNumber, byte slot, int characterId,
        string name, int mapId, PursuitPoint position, int maxHp, CharacterAppearance? appearance = null,
        CharacterStarterKit? starterKit = null, uint? tutorialState = null,
        CharacterPrisonStatus? prison = null)
    {
        lock(catalogueGate)
        {
        var entry = new OwnedCharacter(accountId, worldNumber, slot, characterId, name) { Appearance = appearance, StarterKit = starterKit, TutorialState = tutorialState, Prison = prison };
        if (!Valid(entry) || entries.Any(c => Conflicts(c, entry))) return Outcome.Invalid;
        var next = entries.Append(entry).ToList();
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(next, Options);
        if (bytes.Length > MaxBytes) return Outcome.Invalid;
        var result = sessions.Create(characterId, mapId, position, maxHp, starterKit,
            experience is null ? null : (byte)1);
        if (result != Outcome.Ok) return result;
        // A failed roster write leaves an unowned snapshot, not an accessible character.
        // Never reassign an existing snapshot; recovery of orphans is a trusted maintenance task.
        Write(bytes);
        entries=entries.Add(entry);
        return Outcome.Ok;
        }
    }

    // Persist only an explicit 0 -> 2 transition for the exact owned character.
    public Outcome SkipTutorial(long accountId, byte worldNumber, byte slot, int characterId)
    {
        lock(catalogueGate)
        {
        int index = entries.FindIndex(c => c.AccountId == accountId && c.WorldNumber == worldNumber &&
            c.Slot == slot && c.CharacterId == characterId && c.TutorialState == 0);
        if (index < 0 || world.RouteOf(characterId) is not null) return Outcome.Invalid;
        var updated = entries[index] with { TutorialState = 2 };
        var next = entries.ToList();
        next[index] = updated;
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(next, Options);
        if (bytes.Length > MaxBytes) return Outcome.Invalid;
        Write(bytes);
        entries=entries.SetItem(index,updated);
        return Outcome.Ok;
        }
    }

    // Trusted WorldManager may inspect only a snapshot belonging to its account/world.
    public CombatCharacterSnapshot? SavedCharacter(long accountId, byte worldNumber, byte slot)
    {
        var entry = entries.SingleOrDefault(c => c.AccountId == accountId &&
            c.WorldNumber == worldNumber && c.Slot == slot);
        if (entry is null || world.RouteOf(entry.CharacterId) is not null) return null;
        return store.Load(entry.CharacterId);
    }

    public CombatCharacterState? CaptureOwned(long accountId, byte worldNumber, CombatRoute route)
    {
        if (!entries.Any(c => c.AccountId == accountId && c.WorldNumber == worldNumber &&
            c.CharacterId == route.CharacterId) || world.RouteOf(route.CharacterId) != route)
            return null;
        var state = world.Capture(route);
        var band = ResolveExperience(state.State.Progress.Experience, state.Level);
        var entry = entries.Single(c => c.CharacterId == route.CharacterId);
        return state with { ExperienceBand = band, ClassStats = band is { } b && entry.Appearance is { } a
            ? classStats?.Find(a.Class, b.Level) : null };
    }

    // Resolve the equipment layer only for outbound parameter snapshots, not
    // every ownership/targeting check in the simulation's hot path.
    public CombatCharacterState? CaptureOwnedParameters(long accountId, byte worldNumber, CombatRoute route)
    {
        var state = CaptureOwned(accountId, worldNumber, route);
        if (state is not { } current) return state;
        var entry=entries.Single(c=>c.CharacterId==route.CharacterId);
        if(freeStatCatalog is not null && entry.Appearance is { } appearance && current.ExperienceBand is { } band &&
            freeStatCatalog.Budget(appearance.Class,band.Level) is int budget)
        {
            current=current with {FreeEffects=freeStatCatalog.Effects(current.FreeStats),
                FreeRemaining=(byte)Math.Clamp(budget-current.FreeStats.Spent,0,255)};
        }
        var inventory = world.CaptureInventory(route);
        return inventory is null || parameterItems is null ? current : current with
        {
            EquipmentParameters = ProjectEquipmentParameters(inventory,parameterItems,current.LearnedPassiveSkills)
        };
    }

    public CharacterEquipmentParameters ProjectEquipmentParameters(CharacterInventory inventory,InventoryItemCatalog catalog,
        IReadOnlyList<ushort>? learnedPassives)
    {
        // Original right hand wins even if its item has no compatible bonus.
        var hand=inventory.Cells.SingleOrDefault(c=>c.Box==8&&c.Slot==12)
            ??inventory.Cells.SingleOrDefault(c=>c.Box==8&&c.Slot==10);
        var mastery=passiveSkills?.WeaponMastery(learnedPassives,hand is {} cell?catalog.Find(cell.ItemId):null)??default;
        return (CharacterEquipmentParameters.FromInventory(inventory,catalog) with {WeaponMastery=mastery})
            .WithPassive(passiveSkills?.PassiveParameters(learnedPassives)??default);
    }

    public CharacterEquipmentParameters CombatEquipmentParameters(TargetIdentity identity,CharacterInventory inventory,
        InventoryItemCatalog catalog)
        => ProjectEquipmentParameters(inventory,catalog,world.LearnedPassives(identity));

    // Returns a native failure reason; no points or reset items are accepted from the client.
    public ushort ChangeOwnedFreeStat(long accountId, byte worldNumber, CombatRoute route,byte index,bool decrease,
        ushort? resetSlot=null)
    {
        if(index>4)return 0xAC3;
        var state=CaptureOwnedParameters(accountId,worldNumber,route);
        if(state is not { } current||current.FreeRemaining is not byte remain||freeStatCatalog is null||
            current.ClassStats is not { } natural||!current.State.Eligible||current.State.Hp==0)return 0xAC7;
        ushort itemId=0;
        if(decrease)
        {
            if(parameterItems?.FindByIndex("FreeStatusReloadOne") is not { } def||
                resetSlot is not ushort slot||world.CaptureInventory(route)?.Cells.Any(c=>c.Box==9&&c.Slot==slot&&c.ItemId==def.Id)!=true)
                return 0xAC6;
            if(current.FreeStats.At(index)==0)return 0xAC5;
            itemId=def.Id;
        }
        else if(remain==0||current.FreeStats.At(index)>=freeStatCatalog.MaxAllocation)return 0xAC2;
        var next=current.FreeStats.Change(index,decrease?-1:1);
        return world.CommitFreeStats(route,next,freeStatCatalog.Effects(next),natural,resetSlot,itemId,store.Save,
            current.EquipmentParameters??default)==Outcome.Ok
            ? (ushort)0 : (ushort)0xAC7;
    }

    public PermanentPassive PassiveParameters(TargetIdentity identity)=>world.PassiveParameters(identity);

    public int CombatTbDelta(TargetIdentity identity)=>world.CombatTbDelta(identity);

    // Trusted combat callback: exact generation-qualified identity, immutable snapshot.
    public (CharacterClassStats Stats, CharacterInventory Inventory, byte Class, FreeStatEffects FreeEffects)? CombatLoadout(TargetIdentity identity)
    {
        if (world.CombatInputs(identity) is not { } inputs || inputs.Inventory is null)
            return null;
        var character = entries.SingleOrDefault(c => c.CharacterId == inputs.CharacterId);
        if (character?.Appearance is not { } appearance ||
            classStats?.Find(appearance.Class, inputs.Level) is not { } stats) return null;
        if(parameterItems?.GradeOptions is not null)
            stats=CharacterEquipmentParameters.FromInventory(inputs.Inventory,parameterItems)
                .WithPassive(world.PassiveParameters(identity)).EffectiveClass(stats);
        return (stats, inputs.Inventory, appearance.Class, freeStatCatalog?.Effects(inputs.FreeStats) ?? default);
    }

    public CharacterExperienceBand? ResolveExperience(long totalExperience, byte? savedLevel = null) =>
        savedLevel is byte level ? experience?.At(level) : experience?.Resolve(totalExperience, experienceCeiling);

    public Outcome SpendOwnedSpirit(long accountId, byte worldNumber, CombatRoute route, int cost)
    {
        if (CaptureOwned(accountId, worldNumber, route) is null) return Outcome.Missing;
        return world.SpendSpirit(route, cost);
    }

    public CharacterInventory? CaptureOwnedInventory(long accountId, byte worldNumber, CombatRoute route)
    {
        if (CaptureOwned(accountId, worldNumber, route) is null) return null;
        return world.CaptureInventory(route);
    }

    // Only the trusted host laboratory dispatcher calls these operations.
    public Outcome GrantLaboratoryItem(long accountId, byte worldNumber, CombatRoute route,
        ushort itemId, int count, InventoryItemCatalog catalog, int capacity)
    {
        if (CaptureOwned(accountId, worldNumber, route) is null) return Outcome.Missing;
        if (catalog.Find(itemId) is not { MaxLot: > 0 } def ||
            count <= 0 || count > def.MaxLot.Value || capacity is < 1 or > 1024) return Outcome.Invalid;
        if(def.ItemClass==23&&(def.NewRidingAttributes is null||count!=1))return Outcome.Invalid;
        return world.GrantLaboratoryItem(route, itemId, count, capacity, store.Save,def.NewRidingAttributes);
    }

    public Outcome TeleportLaboratory(long accountId, byte worldNumber, CombatRoute route,
        int destinationId, PursuitPoint arrival, out CombatRoute? next)
    {
        next = null;
        var state = CaptureOwned(accountId, worldNumber, route);
        if (state is null || !state.Value.State.Eligible || state.Value.State.Hp == 0)
            return Outcome.Invalid;
        if (destinationId != route.MapId)
            return Transfer(accountId, worldNumber, route, destinationId, arrival, out next);
        var result = world.RelocateLaboratory(route, arrival);
        if (result == Outcome.Ok) next = route;
        return result;
    }

    // Called by trusted gameplay code only; no new wire command is introduced here.
    public Outcome MoveOwnedBagStack(long accountId, byte worldNumber, CombatRoute route,
        ushort source, ushort destination)
    {
        if (CaptureOwned(accountId, worldNumber, route) is null) return Outcome.Missing;
        return world.MoveBagStack(route, source, destination);
    }

    // Commit a server-recomputed bag plan in one durable snapshot. Wire
    // quantities are never a grant and no caller supplies a replacement inventory.
    public Outcome RelocateOwnedBagStack(long accountId,byte worldNumber,CombatRoute route,
        ushort source,ushort destination,InventoryItemCatalog? catalog,int capacity,uint? splitLot)
    {
        if(CaptureOwned(accountId,worldNumber,route) is not {} state||!state.State.Eligible||state.State.Hp<=0)
            return Outcome.Invalid;
        return world.RelocateBagStack(route,source,destination,catalog,capacity,splitLot,store.Save);
    }

    // The level is resolved by trusted server gameplay code, not an incoming packet.
    // Current class comes from the owned roster; class evolution is not implemented yet.
    public Outcome EquipOwnedWeapon(long accountId, byte worldNumber, CombatRoute route,
        ushort source, InventoryItemCatalog catalog, int level,int capacity=48,ushort? requestedRing=null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (CaptureOwned(accountId, worldNumber, route) is null) return Outcome.Missing;
        var entry = entries.Single(c => c.CharacterId == route.CharacterId);
        if (entry.Appearance is not { } appearance) return Outcome.Invalid;
        return world.ChangeEquipment(route, inventory => inventory.EquipWeapon(source,catalog,appearance.Class,level,capacity,requestedRing),store.Save,catalog);
    }

    public Outcome UnequipOwnedWeapon(long accountId, byte worldNumber, CombatRoute route,
        ushort source, ushort destination)
    {
        if (CaptureOwned(accountId, worldNumber, route) is null) return Outcome.Missing;
        return world.ChangeEquipment(route, inventory => inventory.UnequipWeapon(source, destination),store.Save,parameterItems);
    }

    public Outcome LootOwnedItem(long accountId, byte worldNumber, CombatRoute route, long dropId,
        int range, InventoryItemCatalog catalog, int bagCapacity)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (CaptureOwned(accountId, worldNumber, route) is null) return Outcome.Missing;
        return world.LootItem(route, dropId, range, catalog, bagCapacity,store.Save);
    }

    public Outcome DropOwnedItem(long accountId,byte worldNumber,CombatRoute route,CharacterItemCell expected,
        int quantity,InventoryItemCatalog catalog)
    {
        if(CaptureOwned(accountId,worldNumber,route) is not {} state||!state.State.Eligible||state.State.Hp<=0)
            return Outcome.Invalid;
        return world.DropOwnedCell(route,expected,quantity,catalog,store.Save);
    }

    public IReadOnlyList<MapLootDrop>? CaptureOwnedVisibleItemDrops(long accountId, byte worldNumber,
        CombatRoute route, int radius)
    {
        if (CaptureOwned(accountId, worldNumber, route) is null) return null;
        return world.CaptureVisibleItemDrops(route, radius);
    }

    // Called only by the trusted map-handle owner, not a client request.
    public bool GroundDropExists(int mapId, long dropId) => world.GroundDropExists(mapId, dropId);

    public IReadOnlyList<VisibleMob>? CaptureOwnedVisibleMobs(long accountId, byte worldNumber,
        CombatRoute route, int radius)
    {
        if (CaptureOwned(accountId, worldNumber, route) is null) return null;
        return world.CaptureVisibleMobs(route, radius);
    }

    // Trusted host: call only after resolving a currently visible monster.
    // A target-info request is an ordered observation, not an HP mutation.
    public ushort? ReserveOwnedTargetHpOrder(long accountId,byte worldNumber,CombatRoute route,int mobId)
        =>CaptureOwned(accountId,worldNumber,route) is {State:{Hp:>0,Eligible:true}}
            ?world.ReserveTargetHpOrder(route,mobId):null;

    // Trusted host supplies the simulation clock and a resolved runtime monster ID.
    public PlayerAttackAttempt AttackOwned(long accountId, byte worldNumber, CombatRoute route,
        int mobId, int nowTenths)
    {
        var before = CaptureOwned(accountId, worldNumber, route);
        if (before is null) return new(Outcome.Missing, null);
        var result = world.Attack(route, mobId, nowTenths);
        AdvanceAfterReward(route,before.Value,result);
        return result;
    }

    // Server-only transaction entry. The calling merchant layer must first resolve
    // an actual offered item from the current NPC/menu, not pass a client item directly.
    // Native merchant checks BuyDemandLv (not DemandLv, which is an item-use gate).
    public Outcome PurchaseOwnedMerchantScroll(long accountId,byte worldNumber,CombatRoute route,
        ushort offeredItemId,InventoryItemCatalog catalog,int capacity,out CharacterItemCell? acquired)
    {
        acquired=null;
        if(CaptureOwned(accountId,worldNumber,route) is null) return Outcome.Missing;
        if(catalog.Find(offeredItemId) is not {ItemClass:11,ItemType:1,MaxLot:1}) return Outcome.Invalid;
        return PurchaseOwnedMerchantItem(accountId,worldNumber,route,offeredItemId,1,catalog,capacity,out acquired);
    }

    public Outcome PurchaseOwnedMerchantItem(long accountId,byte worldNumber,CombatRoute route,
        ushort offeredItemId,uint lot,InventoryItemCatalog catalog,int capacity,out CharacterItemCell? acquired)
    {
        acquired=null;
        var state=CaptureOwned(accountId,worldNumber,route);
        if(state is null) return Outcome.Missing;
        if(catalog.Find(offeredItemId) is not { } item || !PlainMerchantItem.CanBuy(item,lot) ||
            state.Value.ClassStats is not { } stats || stats.Level<item.BuyDemandLevel.GetValueOrDefault())
            return Outcome.Invalid;
        return world.PurchaseMerchantItem(route,item,lot,capacity,store.Save,out acquired);
    }

    // Caller establishes the SoulStone merchant; the definition is resolved
    // from the owned character's actual current class and level.
    public ushort PurchaseOwnedSoulStones(long accountId,byte worldNumber,CombatRoute route,bool hp,ushort count)
    {
        var state=CaptureOwned(accountId,worldNumber,route);
        var definition=hp?state?.ClassStats?.HpStone:state?.ClassStats?.SpStone;
        return definition is null? (ushort)0x741 :
            world.PurchaseSoulStones(route,hp,count,definition,store.Save);
    }

    public Outcome CheckOwnedSoulStoneUse(long accountId,byte worldNumber,CombatRoute route,bool hp,int now,out long due)
    {
        due=0;
        var state=CaptureOwned(accountId,worldNumber,route);
        var definition=hp?state?.ClassStats?.HpStone:state?.ClassStats?.SpStone;
        return definition is null?Outcome.Invalid:world.CheckSoulStoneUse(route,hp,definition,now,out due);
    }

    public Outcome UseOwnedSoulStone(long accountId,byte worldNumber,CombatRoute route,bool hp,int now)
    {
        var state=CaptureOwned(accountId,worldNumber,route);
        var definition=hp?state?.ClassStats?.HpStone:state?.ClassStats?.SpStone;
        return definition is null?Outcome.Invalid:world.UseSoulStone(route,hp,definition,now,store.Save);
    }

    // Initial sale path for the plain stack families already projected by P1.
    // The calling merchant layer has validated the current NPC/menu.
    public Outcome SellOwnedMerchantLot(long accountId,byte worldNumber,CombatRoute route,
        ushort slot,uint requestedLot,InventoryItemCatalog catalog)
    {
        if(CaptureOwned(accountId,worldNumber,route) is null) return Outcome.Missing;
        var cell=world.CaptureInventory(route)?.Cells.SingleOrDefault(c=>c.Box==9 && c.Slot==slot);
        if(cell is null || cell.Riding?.DuringRide==true||requestedLot==0 ||
            catalog.Find(cell.ItemId) is not {SellPrice:>0} item ||
            !catalog.CanNpcSell(cell.ItemId) || !PlainMerchantItem.CanSell(item,cell.Lot))
            return Outcome.Invalid;
        // Native stack sale caps an oversized request at the available lot.
        int quantity=(int)Math.Min((uint)cell.Lot,requestedLot);
        long proceeds=checked(quantity*item.SellPrice.Value);
        if(proceeds>uint.MaxValue) return Outcome.Invalid;
        return world.SellMerchantLot(route,slot,item.Id,quantity,proceeds,store.Save);
    }

    // Original Zone skill-scroll path: class 11, type EXH, exact InxName
    // mapping, class/level and previous skill checks. This initial executable
    // slice covers only supported active combat skills, not passive/recipes.
    public SkillScrollUseTiming? ScrollUseTiming => combatSkills?.ScrollUseTiming;
    public SkillScrollUseTiming? PotionUseTiming => combatSkills?.PotionUseTiming;
    public SkillScrollUseTiming? BuffScrollUseTiming => combatSkills?.BuffScrollUseTiming;
    public SkillScrollUseTiming? TableConsumableTiming(InventoryItemDefinition? item)
        =>item is {ItemClass:0,ItemType:1}?item.ItemUseSkill switch
        {
            "UsePotion"=>PotionUseTiming,
            "UseScroll"=>BuffScrollUseTiming,
            _=>null
        }:null;

    // First executable recovery family: native byte-lot UsePotion items with
    // pure HP/SP table effects. No partial execution of mixed status effects.
    public ushort CheckOwnedPotion(long accountId,byte worldNumber,CombatRoute route,
        ushort slot,InventoryItemCatalog catalog,int nowTenths,out ushort itemId)
    {
        itemId=ushort.MaxValue;
        var state=CaptureOwned(accountId,worldNumber,route);
        if(state is not { } current || !current.State.Eligible || current.State.Hp<=0) return 0x701;
        var cell=world.CaptureInventory(route)?.Cells.SingleOrDefault(c=>c.Box==9 && c.Slot==slot);
        if(cell is null) return 0x703;
        itemId=cell.ItemId;
        if(catalog.Find(itemId) is not { } item) return 0x703;
        if(item.ItemType!=1) return 0x704;
        if(item.ItemClass!=0 || item.ItemUseSkill!="UsePotion" || PotionUseTiming is not { } timing ||
            catalog.UseEffects?.Find(item.IndexName)?.DirectRecovery is not { } recovery) return 0x70D;
        if(item.MaxLot is not >0 || cell.Lot<=0 || cell.Lot>item.MaxLot.Value || cell.Lot>byte.MaxValue)
            return 0x702;
        var character=entries.Single(c=>c.CharacterId==route.CharacterId);
        if(current.ClassStats is not { } stats || character.Appearance is not { } appearance ||
            current.Spirit is not { } spirit) return 0x702;
        if(stats.Level<item.RequiredLevel) return 0x708;
        if(!catalog.CanUse(item.Id,appearance.Class,stats.Level)) return 0x709;
        if((recovery.Hp==0 || current.State.Hp>=current.State.MaxHp) &&
            (recovery.Sp==0 || spirit.Current>=spirit.Maximum)) return 0x713;
        if(!world.PotionCooldownAvailable(route,timing.Id,nowTenths)) return 0x70D;
        return 0x700;
    }

    public Outcome ConsumeOwnedPotion(long accountId,byte worldNumber,CombatRoute route,
        ushort slot,ushort expectedItemId,InventoryItemCatalog catalog,int nowTenths)
    {
        if(CaptureOwned(accountId,worldNumber,route) is null) return Outcome.Missing;
        if(CheckOwnedPotion(accountId,worldNumber,route,slot,catalog,nowTenths,out var itemId)!=0x700 ||
            itemId!=expectedItemId || catalog.Find(itemId) is not { } item ||
            PotionUseTiming is not { } timing ||
            catalog.UseEffects?.Find(item.IndexName)?.DirectRecovery is not { } recovery)
            return Outcome.Invalid;
        return world.ConsumeDirectRecovery(route,slot,itemId,recovery,timing,nowTenths,store.Save);
    }

    // Native UseItemByTable: ordinary consumables resolve the actual owned
    // item and the ActiveSkill row named by ItemUseSkill. All effects are
    // preflighted; an unsupported mixed row is never partially consumed.
    public ushort CheckOwnedTableConsumable(long accountId,byte worldNumber,CombatRoute route,
        ushort slot,InventoryItemCatalog catalog,int nowTenths,out ushort itemId)
    {
        itemId=ushort.MaxValue;
        var state=CaptureOwned(accountId,worldNumber,route);
        if(state is not {} current||!current.State.Eligible||current.State.Hp<=0)return 0x701;
        var cell=world.CaptureInventory(route)?.Cells.SingleOrDefault(c=>c.Box==9&&c.Slot==slot);
        if(cell is null)return 0x703;
        itemId=cell.ItemId;
        if(catalog.Find(itemId) is not {} item)return 0x703;
        if(item.ItemType!=1)return 0x704;
        if(TableConsumableTiming(item) is not {} timing||catalog.UseEffects?.Find(item.IndexName) is not {} effects)
            return 0x70D;
        if(item.MaxLot is not >0||cell.Lot<=0||cell.Lot>item.MaxLot.Value||cell.Lot>byte.MaxValue)return 0x702;
        var character=entries.Single(c=>c.CharacterId==route.CharacterId);
        if(current.ClassStats is not {} stats||character.Appearance is not {} appearance||current.Spirit is null)return 0x702;
        if(stats.Level<item.RequiredLevel)return 0x708;
        if(!catalog.CanUse(item.Id,appearance.Class,stats.Level))return 0x709;
        if(!world.PotionCooldownAvailable(route,timing.Id,nowTenths))return 0x70D;
        return world.CheckTableConsumable(route,effects);
    }

    public Outcome ConsumeOwnedTableConsumable(long accountId,byte worldNumber,CombatRoute route,
        ushort slot,ushort expectedItemId,InventoryItemCatalog catalog,int nowTenths)
    {
        if(CaptureOwned(accountId,worldNumber,route) is null)return Outcome.Missing;
        if(CheckOwnedTableConsumable(accountId,worldNumber,route,slot,catalog,nowTenths,out var itemId)!=0x700||
            itemId!=expectedItemId||catalog.Find(itemId) is not {} item||
            TableConsumableTiming(item) is not {} timing||catalog.UseEffects?.Find(item.IndexName) is not {} effects)
            return Outcome.Invalid;
        return world.ConsumeTableConsumable(route,slot,itemId,effects,timing,nowTenths,store.Save);
    }

    // Original NC_ITEM_USE_ACK codes, with a generic unsupported-data refusal
    // for the active/passive/effect families not yet modelled in P1.
    public ushort CheckOwnedSkillScroll(long accountId,byte worldNumber,CombatRoute route,
        ushort slot,InventoryItemCatalog catalog,out ushort itemId,out ushort skillId)
        =>CheckOwnedSkillScroll(accountId,worldNumber,route,slot,catalog,out itemId,out skillId,out _);

    public ushort CheckOwnedSkillScroll(long accountId,byte worldNumber,CombatRoute route,
        ushort slot,InventoryItemCatalog catalog,out ushort itemId,out ushort skillId,out bool passive)
    {
        passive=false;
        itemId=skillId=ushort.MaxValue;
        var state=CaptureOwned(accountId,worldNumber,route);
        if(state is null || state.Value.State.Hp<=0) return 0x701;
        var character=entries.Single(c=>c.CharacterId==route.CharacterId);
        var cell=world.CaptureInventory(route)?.Cells.SingleOrDefault(c=>c.Box==9 && c.Slot==slot);
        if(cell is null) return 0x703;
        itemId=cell.ItemId;
        if(catalog.Find(itemId) is not { } item) return 0x703;
        if(item.ItemType!=1) return 0x704;
        if(item.ItemClass!=11) return 0x70D;
        if(item.MaxLot is not >0 || cell.Lot<=0 || cell.Lot>item.MaxLot.Value) return 0x702;
        if(state.Value.LearnedSkills is not { } known || state.Value.ClassStats is not { } stats ||
            character.Appearance is not { } appearance) return 0x702;
        if(stats.Level<item.RequiredLevel) return 0x708;
        if(!catalog.CanUse(item.Id,appearance.Class,stats.Level)) return 0x709;
        var active= combatSkills?.FindByIndex(item.IndexName);
        if(passiveSkills?.PassiveScroll(item.IndexName) is {} passiveSkill)
        {
            if(item.ItemUseSkill!="UseSkill" || active is not null || state.Value.LearnedPassiveSkills is not {} knownPassive)return 0x702;
            if(knownPassive.Contains(passiveSkill.Id))return 0x70B;
            if(!passiveSkills.CanLearnPassive(passiveSkill.Id,knownPassive))return 0x70C;
            if(stats.Level<passiveSkill.DemandLevel)return 0x708;
            passive=true;
            skillId=passiveSkill.Id;
            return 0x700;
        }
        if(active is not { } skill || combatSkills is null) return 0x702;
        if(known.Contains(skill.Id)) return 0x70B;
        if(skill.PrerequisiteName is not ("" or "-") &&
            (combatSkills.FindByIndex(skill.PrerequisiteName) is not { } previous || !known.Contains(previous.Id)))
            return 0x70C;
        if(stats.Level<skill.DemandLevel) return 0x708;
        if(!combatSkills.CanUse(skill,appearance.Class,stats.Level)) return 0x709;
        skillId=skill.Id;
        return 0x700;
    }

    public Outcome LearnOwnedSkillScroll(long accountId,byte worldNumber,CombatRoute route,
        ushort slot,InventoryItemCatalog catalog,out ushort skillId,int? nowTenths=null)
        =>LearnOwnedSkillScroll(accountId,worldNumber,route,slot,catalog,out skillId,out _,nowTenths);

    public Outcome LearnOwnedSkillScroll(long accountId,byte worldNumber,CombatRoute route,
        ushort slot,InventoryItemCatalog catalog,out ushort skillId,out bool passive,int? nowTenths=null)
    {
        passive=false;
        skillId=ushort.MaxValue;
        if(CaptureOwned(accountId,worldNumber,route) is null) return Outcome.Missing;
        if(CheckOwnedSkillScroll(accountId,worldNumber,route,slot,catalog,out var itemId,out var candidate,out passive)!=0x700)
            return Outcome.Invalid;
        var timing=nowTenths.HasValue?ScrollUseTiming:null;
        if(nowTenths.HasValue&&timing is null)return Outcome.Invalid;
        var result=world.LearnFromScroll(route,slot,itemId,candidate,store.Save,timing,nowTenths.GetValueOrDefault(),passive);
        if(result==Outcome.Ok) skillId=candidate;
        return result;
    }

    public ushort AllocateOwnedEmpowerment(long accountId,byte worldNumber,CombatRoute route,
        ushort id,SkillEmpowerment plus,SkillEmpowerment minus,InventoryItemCatalog? items,out byte remaining)
    {
        remaining=0;
        if(CaptureOwned(accountId,worldNumber,route) is not {} state||state.ClassStats is not {} stats||
            combatSkills?.Find(id) is not {} skill)return 0x884;
        return world.AllocateEmpowerment(route,skill,plus,minus,stats.SkillPowerPoints,combatSkills,
            items?.FindByIndex("SkillReloadbundleOne")?.Id,store.Save,out remaining);
    }

    public ushort ResetOwnedParameters(long accountId, byte worldNumber, CombatRoute route,
        ushort slot, ushort itemId, InventoryItemCatalog catalog, out byte remaining)
    {
        remaining=0;
        var state=CaptureOwnedParameters(accountId,worldNumber,route);
        if(state is not {} current||current.ClassStats is not {} stats||
            !current.State.Eligible||current.State.Hp<=0||
            CaptureOwnedInventory(accountId,worldNumber,route)?.Cells.Any(c=>c.Box==9&&c.Slot==slot&&c.ItemId==itemId)!=true)
            return 0x702;
        var entry=entries.Single(c=>c.CharacterId==route.CharacterId);
        if(entry.Appearance is not {} appearance||!catalog.CanUse(itemId,appearance.Class,stats.Level))return 0x709;
        var function=catalog.ResetFunction(itemId);
        if(function==NativeItemReset.FreeStats&&freeStatCatalog is not null&&
            freeStatCatalog.Budget(appearance.Class,stats.Level) is int budget)
        {
            if(world.CommitFreeStats(route,default,freeStatCatalog.Effects(default),stats,slot,itemId,store.Save,
                current.EquipmentParameters??default)!=Outcome.Ok)return 0x702;
            remaining=(byte)Math.Clamp(budget,0,255);return 0x700;
        }
        if(function==NativeItemReset.Empowerment)
        {
            if(world.ResetEmpowerments(route,slot,itemId,store.Save)!=Outcome.Ok)return 0x702;
            remaining=(byte)Math.Clamp(stats.SkillPowerPoints,0,255);return 0x700;
        }
        return 0x70D;
    }

    // Distinguish an unsupported source row from a legitimate invalid request.
    public int SkillAvailability(ushort skillId)=>combatSkills is null?-1:
        combatSkills.Find(skillId) is not null?2:combatSkills.HasSourceSkill(skillId)?1:0;
    public bool IsFieldSkill(ushort skillId)=>combatSkills?.Find(skillId)?.IsFieldArea==true;
    public bool IsSupportSkill(ushort skillId)=>combatSkills?.Find(skillId)?.IsSupport==true;

    public PlayerAttackAttempt CastOwnedSkill(long accountId,byte worldNumber,CombatRoute route,
        ushort skillId,int mobId,int nowTenths,bool moving=false,CombatRoute? supportTarget=null,int sightRadius=0,Func<IEnumerable<CombatRoute>>? areaPeers=null,
        PursuitPoint? fieldCenter=null,Func<int,bool>? fieldTargets=null)
    {
        var before = CaptureOwned(accountId,worldNumber,route);
        if (before is null) return new(Outcome.Missing,null);
        var character = entries.Single(c=>c.CharacterId==route.CharacterId);
        if (combatSkills?.Find(skillId) is not InstantMagicSkill skill ||
            character.Appearance is not { } appearance || character.StarterKit is not { } kit ||
            !(before.Value.LearnedSkills ?? kit.SkillIds).Contains(skillId) || before.Value.ClassStats is not { } stats ||
            !combatSkills.CanUse(skill,appearance.Class,stats.Level))
            return new(Outcome.Invalid,null);
        var inventory = world.CaptureInventory(route);
        if (inventory is null) return new(Outcome.Invalid,null);
        // Count actual weapon positions, not all worn armour cells. The old
        // worn.Length>1 rejected any dressed character's skill request.
        var weapons=inventory.Cells.Where(c=>PlainEquipmentLayout.IsWeapon(c,parameterItems)).ToArray();
        if(weapons.Length>1)return new(Outcome.Invalid,null); // existing single-weapon layout invariant
        var shield=inventory.Cells.FirstOrDefault(c=>c.Box==8&&c.Slot==10&&c!=weapons.FirstOrDefault());
        if(!combatSkills.CanUseWeapon(skill,weapons.Length==0?null:weapons[0].ItemId,shield?.ItemId))
            return new(Outcome.Invalid,null);
        MagicWeaponPower? weapon=weapons.Length==0?new MagicWeaponPower(0,0):
            skill.IsPhysical?combatSkills.PhysicalWeapon(weapons[0].ItemId):combatSkills.Weapon(weapons[0].ItemId);
        if(weapon is not MagicWeaponPower power)return new(Outcome.Invalid,null);
        // Flat damage from all currently represented worn equipment belongs
        // to the same authoritative projection as the initial/delta stats.
        // Old isolated fixtures without ItemInfo retain their weapon-only source.
        if(parameterItems is not null)
        {
            var gear=ProjectEquipmentParameters(inventory,parameterItems,before.Value.LearnedPassiveSkills);
            if(parameterItems.GradeOptions is not null)stats=gear.EffectiveClass(stats);
            power=skill.IsPhysical?new MagicWeaponPower(gear.WcMin,gear.WcMax):
                new MagicWeaponPower(gear.MaMin,gear.MaMax);
            power=power with {Mastery=gear.WeaponMastery};
        }
        skill=skill.Empowerment.Apply(skill,combatSkills.TotalEmpowerment(skill.Id,before.Value.Empowerments));
        if(skill.IsFieldArea!=fieldCenter.HasValue||fieldCenter.HasValue&&(mobId!=0||supportTarget.HasValue)||
            skill.IsSupport!=supportTarget.HasValue||supportTarget is {} target&&
            !entries.Any(c=>c.CharacterId==target.CharacterId&&c.WorldNumber==worldNumber))return new(Outcome.Invalid,null);
        var result = world.CastMagic(route,mobId,nowTenths,skill,stats,power,moving,supportTarget,sightRadius,areaPeers,
            fieldCenter,fieldCenter.HasValue?NativeFieldSkillRange.PlayerBodySize:null,fieldTargets);
        AdvanceAfterReward(route,before.Value,result);
        return result;
    }

    public bool CancelOwnedSkill(long accountId,byte worldNumber,CombatRoute route) =>
        CaptureOwned(accountId,worldNumber,route) is not null && world.CancelMagic(route);

    public PlayerAttackAttempt? CompleteOwnedSkill(long accountId,byte worldNumber,CombatRoute route,int nowTenths)
    {
        var before=CaptureOwned(accountId,worldNumber,route);
        if(before is null) return new PlayerAttackAttempt(Outcome.Missing,null);
        var result=world.CompleteMagic(route,nowTenths);
        if(result is PlayerAttackAttempt resolved) AdvanceAfterReward(route,before.Value,resolved);
        return result;
    }

    private void AdvanceAfterReward(CombatRoute route,CombatCharacterState before,PlayerAttackAttempt result)
    {
        if(result.Hit is {ExperienceAwarded:>0}||result.FieldHits?.Any(h=>h.Hit.ExperienceAwarded>0)==true)
            AdvanceRewardLevel(route,before.ExperienceBand?.Level??(byte)1);
    }
    private bool AdvancePeriodicReward(CombatRoute route)
        =>AdvanceRewardLevel(route,world.Capture(route).Level??(byte)1);

    private bool AdvanceRewardLevel(CombatRoute route,byte old)
    {
        if(experience is null)return false;
        var after=world.Capture(route);
        byte next=experience.Resolve(after.State.Progress.Experience,experienceCeiling).Level;
        if(next<=old)return false;
        var entry=entries.Single(c=>c.CharacterId==route.CharacterId);
        var stats=entry.Appearance is {} appearance?classStats?.Find(appearance.Class,next):null;
        var gear=parameterItems is not null&&world.CaptureInventory(route) is {} inventory
            ?CharacterEquipmentParameters.FromInventory(inventory,parameterItems):default;
        world.AdvanceLevel(route,next,stats,freeStatCatalog?.Effects(after.FreeStats)??default,gear);
        return true;
    }

    public ClassicRideView? OwnedRide(long accountId,byte worldNumber,CombatRoute route)=>
        CaptureOwned(accountId,worldNumber,route) is null?null:world.MountedRide(route);
    public bool OwnedRideSlotLocked(long accountId,byte worldNumber,CombatRoute route,ushort slot)=>
        CaptureOwned(accountId,worldNumber,route) is not null&&world.RideSlotLocked(route,slot);
    public bool OwnedRideCasting(long accountId,byte worldNumber,CombatRoute route)=>
        CaptureOwned(accountId,worldNumber,route) is not null&&world.RideCasting(route);
    public ClassicRideChange StartOwnedRide(long accountId,byte worldNumber,CombatRoute route,ushort slot,int now,byte mode=1)
    {
        if(CaptureOwned(accountId,worldNumber,route) is not {} state)return ClassicRideChange.Error(0x10c3);
        var entry=entries.Single(c=>c.CharacterId==route.CharacterId);
        if(entry.Appearance is not {} appearance)return ClassicRideChange.Error(0x10c3);
        return world.StartClassicRide(route,slot,appearance.Class,state.ExperienceBand?.Level??state.Level??1,now,store.Save,mode);
    }
    public ClassicRideChange TickOwnedRide(long accountId,byte worldNumber,CombatRoute route,int now)=>
        CaptureOwned(accountId,worldNumber,route) is null?default:world.TickClassicRide(route,now,store.Save);
    public ClassicRideChange FeedOwnedRide(long accountId,byte worldNumber,CombatRoute route,ushort slot)=>
        CaptureOwned(accountId,worldNumber,route) is null?ClassicRideChange.Error(0x10c5):world.FeedClassicRide(route,slot,store.Save);
    public bool OwnedUseSkillAvailable(long accountId,byte worldNumber,CombatRoute route,int now)=>
        CaptureOwned(accountId,worldNumber,route) is not null&&ScrollUseTiming is {} timing&&
        world.PotionCooldownAvailable(route,timing.Id,now);

    public ushort CheckOwnedRideFood(long accountId,byte worldNumber,CombatRoute route,ushort slot,
        InventoryItemCatalog catalog,int now,out ushort itemId)
    {
        itemId=ushort.MaxValue;
        if(CaptureOwned(accountId,worldNumber,route) is not {} state||!state.State.Eligible||state.State.Hp<=0)return 0x701;
        var cell=world.CaptureInventory(route)?.Cells.SingleOrDefault(c=>c.Box==9&&c.Slot==slot);
        if(cell is null)return 0x703;
        itemId=cell.ItemId;
        if(catalog.Find(itemId) is not {} item)return 0x703;
        if(item.ItemType!=1)return 0x704;
        if(item.ItemClass!=22||ScrollUseTiming is not {} timing)return 0x70D;
        if(item.MaxLot is not >0||cell.Lot<=0||cell.Lot>item.MaxLot.Value||!PlainMerchantItem.IsQuantity(item))return 0x702;
        var character=entries.Single(c=>c.CharacterId==route.CharacterId);
        int level=state.ExperienceBand?.Level??state.Level??1;
        if(level<item.RequiredLevel)return 0x708;
        if(character.Appearance is not {} appearance||!catalog.CanUse(item.Id,appearance.Class,level))return 0x709;
        return world.CheckClassicRideFood(route,slot,itemId,timing,now);
    }
    public ClassicRideChange FeedOwnedRideFood(long accountId,byte worldNumber,CombatRoute route,ushort slot,
        ushort expectedItemId,InventoryItemCatalog catalog,int now)
    {
        ushort code=CheckOwnedRideFood(accountId,worldNumber,route,slot,catalog,now,out var id);
        if(code!=0x700)return ClassicRideChange.Error(code);
        if(id!=expectedItemId||ScrollUseTiming is not {} timing)return ClassicRideChange.Error(0x702);
        return world.FeedClassicRide(route,slot,store.Save,timing,now,id);
    }
    public bool CancelOwnedRideCast(long accountId,byte worldNumber,CombatRoute route)=>
        CaptureOwned(accountId,worldNumber,route) is not null&&world.CancelClassicRideCast(route);

    public CharacterMovementSpeed? OwnedMovementSpeed(long accountId,byte worldNumber,CombatRoute route)
        =>CaptureOwned(accountId,worldNumber,route) is null?null:world.MovementSpeed(route);

    public bool OwnedAttackRestricted(long accountId,byte worldNumber,CombatRoute route)=>
        CaptureOwned(accountId,worldNumber,route) is not null&&world.AttackRestricted(route);

    public bool OwnedRunRestricted(long accountId,byte worldNumber,CombatRoute route)=>
        CaptureOwned(accountId,worldNumber,route) is not null&&world.RunRestricted(route);

    public (long Revision,PlayerReinforcedMotion? Motion) OwnedForcedTravel(long accountId,byte worldNumber,CombatRoute route)=>
        entries.Any(c=>c.AccountId==accountId&&c.WorldNumber==worldNumber&&c.CharacterId==route.CharacterId)
            ?world.PlayerForcedTravel(route):default;

    public bool OwnedMovementRestricted(long accountId,byte worldNumber,CombatRoute route)=>
        CaptureOwned(accountId,worldNumber,route) is not null&&world.MovementRestricted(route);

    public bool CanStopOwnedAt(long accountId,byte worldNumber,CombatRoute route,PursuitPoint reported)=>
        CaptureOwned(accountId,worldNumber,route) is not null&&world.CanStopPlayerAt(route,reported);

    public bool CanBeginOwnedPath(long accountId,byte worldNumber,CombatRoute route,PursuitPoint goal)=>
        CaptureOwned(accountId,worldNumber,route) is not null&&world.CanBeginPlayerPath(route,goal);

    public bool SupportsOwnedTimedMovement(long accountId,byte worldNumber,CombatRoute route)
        =>CaptureOwned(accountId,worldNumber,route) is not null&&world.SupportsTimedMovement(route);

    public Outcome MoveOwnedElapsed(long accountId,byte worldNumber,CombatRoute route,PursuitPoint target,int elapsedMilliseconds,bool running)
        =>CaptureOwned(accountId,worldNumber,route) is null?Outcome.Missing:world.MoveElapsed(route,target,elapsedMilliseconds,running);

    // The existing world owns the movement budget, clock and navigation checks.
    public Outcome MoveOwned(long accountId, byte worldNumber, CombatRoute route, PursuitPoint target)
    {
        if (CaptureOwned(accountId, worldNumber, route) is null) return Outcome.Missing;
        return world.Move(route, target);
    }

    public PortalRequest BeginOwnedPortal(long accountId, byte worldNumber, CombatRoute route,
        int portalId, Func<int, PortalAccessProfile?> access)
    {
        if (CaptureOwned(accountId, worldNumber, route) is null)
            return new(Outcome.Missing, null);
        return world.BeginPortal(route, portalId, access);
    }

    public Outcome ConfirmOwnedPortal(long accountId, byte worldNumber, CombatRoute route,
        long promptId, bool accept, Func<int, PortalAccessProfile?> access, out CombatRoute? next)
    {
        next = null;
        if (CaptureOwned(accountId, worldNumber, route) is null) return Outcome.Missing;
        // Preserve the source snapshot before any accepted transfer.
        if (accept)
        {
            var saved = sessions.Checkpoint(route);
            if (saved != Outcome.Ok) return saved;
        }
        var result = world.ConfirmPortal(route, promptId, accept, access);
        if (result == Outcome.Ok && accept)
            next = world.RouteOf(route.CharacterId) ?? throw new InvalidOperationException("Missing portal route");
        return result;
    }

    public Outcome ReviveOwned(long accountId,byte worldNumber,CombatRoute route,
        int destinationId,PursuitPoint arrival,out CombatRoute? next)
    {
        next=null;
        if(CaptureOwned(accountId,worldNumber,route) is not { } state) return Outcome.Missing;
        if(state.State.Hp!=0) return Outcome.Invalid;
        var saved=sessions.Checkpoint(route);
        if(saved!=Outcome.Ok) return saved;
        var result=world.Revive(route,destinationId,arrival);
        if(result==Outcome.Ok)
            next=world.RouteOf(route.CharacterId) ?? throw new InvalidOperationException("Missing revived route");
        return result;
    }

    // Server-owned route operations; never expose arbitrary route selection to a client.
    public Outcome Transfer(long accountId, byte worldNumber, CombatRoute route, int destinationId,
        PursuitPoint arrival, out CombatRoute? next)
    {
        next = null;
        if (!entries.Any(c => c.AccountId == accountId && c.WorldNumber == worldNumber &&
            c.CharacterId == route.CharacterId)) return Outcome.Missing;
        var result = world.Transfer(route, destinationId, route.Identity.Handle, arrival);
        if (result == Outcome.Ok)
            next = world.RouteOf(route.CharacterId) ?? throw new InvalidOperationException("Missing transferred route");
        return result;
    }

    public Outcome Connect(long accountId, byte worldNumber, byte slot, ushort handle, out CombatRoute? route)
    {
        route = null;
        if (accountId <= 0 || slot > 5 || handle == 0) return Outcome.Invalid;
        var entry = entries.SingleOrDefault(c => c.AccountId == accountId &&
            c.WorldNumber == worldNumber && c.Slot == slot);
        if (entry is null) return Outcome.Missing;
        if (entries.Any(c => c.AccountId == accountId && world.RouteOf(c.CharacterId) is not null))
            return Outcome.Invalid;
        // Older saves predate fixed item grade bonuses. Normalize at admission
        // using the same class/free-stat/grade layers; no refill on migration.
        CombatCharacterSnapshot Normalize(CombatCharacterSnapshot snapshot)
        {
            if(passiveSkills is not null && snapshot.LearnedPassiveSkills is null && snapshot.LearnedSkills is {} legacy)
            {
                var typed=passiveSkills.MigrateLegacy(legacy);
                snapshot=snapshot with {LearnedSkills=typed.Active,LearnedPassiveSkills=typed.Passive};
            }
            if(snapshot.ResourceBonus!=default||parameterItems?.GradeOptions is null||snapshot.Inventory is null||
                snapshot.Spirit is not {} spirit||entry.Appearance is not {} appearance||
                snapshot.Level is not byte level||classStats?.Find(appearance.Class,level) is not {} natural)
                return snapshot;
            var gear=CharacterEquipmentParameters.FromInventory(snapshot.Inventory,parameterItems);
            if(gear.GradeHp==0&&gear.GradeSp==0)return snapshot;
            var free=freeStatCatalog?.Effects(snapshot.FreeStats)??default;
            int hpMax=checked(natural.MaxHp+free.Hp+gear.GradeHp),
                spMax=Math.Max(1,checked(natural.MaxSp+free.Sp+gear.GradeSp));
            return snapshot with {MaxHp=hpMax,Hp=Math.Min(snapshot.Hp,hpMax),
                Spirit=new CharacterSpirit(Math.Min(spirit.Current,spMax),spMax)};
        }
        var result=sessions.Connect(entry.CharacterId,handle,entry.StarterKit,
            xp=>ResolveExperience(xp)?.Level,Normalize);
        if (result == Outcome.Ok)
            route = world.RouteOf(entry.CharacterId) ?? throw new InvalidOperationException("Missing route after connect");
        return result;
    }

    public Outcome Disconnect(long accountId, byte worldNumber, CombatRoute route)
    {
        if (!entries.Any(c => c.AccountId == accountId && c.WorldNumber == worldNumber &&
            c.CharacterId == route.CharacterId))
            return Outcome.Missing;
        return sessions.Disconnect(route);
    }

    private List<OwnedCharacter> Read()
    {
        try
        {
            using var stream = new FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > MaxBytes) throw new InvalidDataException("Character roster too large");
            var list = JsonSerializer.Deserialize<List<OwnedCharacter>>(stream, Options)
                ?? throw new InvalidDataException("Empty character roster");
            var ids = new HashSet<int>();
            var slots = new HashSet<(long, byte, byte)>();
            var names = new HashSet<(byte, string)>();
            foreach (var c in list)
            {
                if (!Valid(c) || !ids.Add(c.CharacterId) ||
                    !slots.Add((c.AccountId, c.WorldNumber, c.Slot)) ||
                    !names.Add((c.WorldNumber, c.Name.ToUpperInvariant())))
                    throw new InvalidDataException("Invalid or duplicate character ownership");
            }
            return list;
        }
        catch (FileNotFoundException) { return new(); }
        catch (JsonException e) { throw new InvalidDataException("Invalid character roster JSON", e); }
    }

    private void Write(byte[] bytes)
    {
        string tmp = filename + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(tmp, filename, overwrite: true);
        }
        finally { File.Delete(tmp); }
    }
}
