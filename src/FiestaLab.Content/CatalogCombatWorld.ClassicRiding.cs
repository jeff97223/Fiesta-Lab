using FiestaLab.Core;
namespace FiestaLab.Content;

public enum ClassicRideChangeKind { None,Error,Casting,Cancelled,Mounted,Dismounted,Hunger,Fed,Expired,Recovery }
public readonly record struct ClassicRideCellDelta(ushort Slot,CharacterItemCell? Cell);
public readonly record struct ClassicRideChange(ClassicRideChangeKind Kind,ushort Code=0,ushort Handle=ushort.MaxValue,
    ushort Hunger=0,IReadOnlyList<ClassicRideCellDelta>? Deltas=null)
{
    public static ClassicRideChange Error(ushort code)=>new(ClassicRideChangeKind.Error,code);
}
public sealed record ClassicRideView(ushort Handle,RidingMovementDefinition Definition,RidingItemAttributes Attributes);

// One map owner serializes all transitions; all durable changes save the
// complete inventory snapshot before replacing its live value.
public sealed partial class CatalogCombatWorld
{
    private sealed record ClassicRideActivity(CharacterItemCell Cell,RidingMovementDefinition Definition,bool Mounted,long Due,long RecoveryDue=long.MaxValue);
    private readonly ConcurrentIndex<int,ClassicRideActivity> classicRides=new();
    private MountMovementCatalog? classicMounts;
    private InventoryItemCatalog? classicItems;
    private SkillScrollUseTiming? classicUse;
    private Func<int,bool>? classicField;
    private Func<DateTimeOffset> classicUtc=()=>DateTimeOffset.UtcNow;

    public void ConfigureClassicRiding(MountMovementCatalog? mounts,InventoryItemCatalog? items,SkillScrollUseTiming? use,
        Func<int,bool> allowsRide,Func<DateTimeOffset>? utc=null)
    {
        OutsideTick();
        if(routes.Count!=0)throw new InvalidOperationException("Configure riding before admission");
        classicMounts=mounts;classicItems=items;classicUse=use;classicField=allowsRide;
        if(utc is not null)classicUtc=utc;
    }
    internal bool RideSlotLocked(CombatRoute route,ushort slot)=>
        classicRides.TryGetValue(route.CharacterId,out var ride)&&ride.Cell.Slot==slot;
    internal bool RideCasting(CombatRoute route)=>Current(route)&&classicRides.TryGetValue(route.CharacterId,out var ride)&&!ride.Mounted;
    internal ClassicRideView? MountedRide(CombatRoute route)=>Current(route)&&classicRides.TryGetValue(route.CharacterId,out var ride)&&
        ride.Mounted&&ride.Cell.Riding is {} attr?new(checked((ushort)ride.Definition.Handle),ride.Definition,attr):null;
    private static long HungerDue(ClassicRidingRules rules,int now)=>rules.HungerCost==0?long.MaxValue:now+Math.Max(1,rules.HungerTickMs/100);
    private CharacterInventory ReplaceRideCell(CharacterInventory inventory,CharacterItemCell old,CharacterItemCell? next)=>
        new CharacterInventory(inventory.Cells.Where(c=>c!=old||next is not null).Select(c=>c==old?next!:c).ToArray()).Copy();
    internal bool CancelClassicRideCast(CombatRoute route)=>RideCasting(route)&&classicRides.Remove(route.CharacterId);

    internal ClassicRideChange StartClassicRide(CombatRoute route,ushort slot,int characterClass,int level,int now,
        Action<CombatCharacterSnapshot> save,byte mode=1)
    {
        OutsideTick();
        if(!Current(route)||!inventories.TryGetValue(route.CharacterId,out var inv))return ClassicRideChange.Error(0x10c3);
        if(classicRides.TryGetValue(route.CharacterId,out var existing))
            return existing.Mounted?EndClassicRide(route,existing,inv,save,false):ClassicRideChange.Error(0x10c4);
        var state=Capture(route).State;
        if(!state.Eligible||state.Hp<=0||MovementRestricted(route)||AttackRestricted(route)||pendingMagic.ContainsKey(route.CharacterId)||
            !ClassicRideCastGate.Allows(mode,now,skillSwingDeadlines.GetValueOrDefault(route.CharacterId)))
            return ClassicRideChange.Error(0x10c3);
        if(classicField?.Invoke(route.MapId)!=true)return ClassicRideChange.Error(0x10c8);
        if(classicUse is not {} use||learnedSkills.GetValueOrDefault(route.CharacterId)?.Contains(use.Id)!=true)
            return ClassicRideChange.Error(0x10ca);
        if(!PotionCooldownAvailable(route,use.Id,now))return ClassicRideChange.Error(0x10c2);
        var cell=inv.Cells.SingleOrDefault(c=>c.Box==9&&c.Slot==slot);
        if(cell is null||cell.Riding is not {} attr||attr.IsExpired(classicUtc())||classicItems?.Find(cell.ItemId) is not {} item||
            item.ClassicRide is not {} definition||definition.Classic is not {} rules||
            !classicItems.CanUse(item.Id,characterClass,level))return ClassicRideChange.Error(0x10c3);
        int ms=classicMounts?.Timing(attr.Grade).Cast(rules.CastMs)??rules.CastMs;
        classicRides.Add(route.CharacterId,new(cell,definition,false,now+ms/100));
        return new(ClassicRideChangeKind.Casting,checked((ushort)ms));
    }

    internal ClassicRideChange TickClassicRide(CombatRoute route,int now,Action<CombatCharacterSnapshot> save)
    {
        OutsideTick();
        if(!Current(route)||!inventories.TryGetValue(route.CharacterId,out var inv))return default;
        if(!classicRides.TryGetValue(route.CharacterId,out var ride))
        {
            // Expiration is wall-clock based even while the horse is not in use.
            if(now%10!=0)return default;
            var expired=inv.Cells.Where(c=>c.Riding?.IsExpired(classicUtc())==true).ToArray();
            if(expired.Length==0)return default;
            var next=new CharacterInventory(inv.Cells.Except(expired).ToArray()).Copy();
            save(CaptureSnapshot(route) with {Inventory=next});
            inventories[route.CharacterId]=next;
            return new(ClassicRideChangeKind.Expired,Deltas:expired.Select(c=>new ClassicRideCellDelta(c.Slot,null)).ToArray());
        }
        if(!inv.Cells.Contains(ride.Cell)||ride.Cell.Riding is not {} attr||ride.Definition.Classic is not {} rules)
        {classicRides.Remove(route.CharacterId);return new(ClassicRideChangeKind.Cancelled);}
        var state=Capture(route).State;
        if(attr.IsExpired(classicUtc()))return EndClassicRide(route,ride,inv,save,true);
        if(!state.Eligible||state.Hp<=0||classicField?.Invoke(route.MapId)!=true)
            return EndClassicRide(route,ride,inv,save,false);
        if(!ride.Mounted)
        {
            if(now<ride.Due)return default;
            if(MovementRestricted(route)||playerStates.TryGetValue(route.CharacterId,out var engine)&&engine.AttackRestrictedAt(NowTenths)||
                classicUse is not {} use||!PotionCooldownAvailable(route,use.Id,now))
            {classicRides.Remove(route.CharacterId);return new(ClassicRideChangeKind.Cancelled);}
            var item=classicItems!.Find(ride.Cell.ItemId)!;
            var mounted=attr.StartLifetime(rules.UseHours,classicUtc()) with {DuringRide=true,Bound=attr.Bound||item.BindOnRide};
            var cell=ride.Cell with {Riding=mounted};
            var next=ReplaceRideCell(inv,ride.Cell,cell);
            int delay=(classicMounts?.Timing(attr.Grade).Cooldown(rules.CooldownMs)??rules.CooldownMs)/100;
            var remaining=CaptureSkillCooldowns(route.CharacterId,now)??new Dictionary<int,long>();
            if(delay>0)remaining[use.Id]=delay;
            save(CaptureSnapshot(route) with {Inventory=next,SkillCooldowns=remaining});
            inventories[route.CharacterId]=next;
            skillCooldowns[route.CharacterId]=remaining.ToDictionary(k=>k.Key,k=>k.Value+now);
            // HorseOn initializes recovery only in the initial lifetime branch.
            long recoveryDue=attr.DeleteTime==0?classicMounts?.GradeEffect(attr.Grade).RecoveryDue(now)??long.MaxValue:long.MaxValue;
            classicRides[route.CharacterId]=ride with {Cell=cell,Mounted=true,Due=HungerDue(rules,now),RecoveryDue=recoveryDue};
            return new(ClassicRideChangeKind.Mounted,Handle:checked((ushort)ride.Definition.Handle),Hunger:mounted.Hunger,
                Deltas:new[]{new ClassicRideCellDelta(cell.Slot,cell)});
        }
        bool hungerDue=now>=ride.Due,recoveryDueNow=now>=ride.RecoveryDue;
        if(!hungerDue&&!recoveryDueNow)return default;
        var hungry=hungerDue?attr.ChangeHunger(-rules.HungerCost,rules.MaxHunger):attr;
        var changed=ride.Cell with {Riding=hungry};
        var grade=classicMounts?.GradeEffect(attr.Grade)??default;
        var hp=state.Hp;
        CharacterSpirit? spirit=spirits.TryGetValue(route.CharacterId,out var currentSp)?currentSp:null;
        var nextSp=spirit;
        if(recoveryDueNow)
        {
            hp=grade.Recover(state.Hp,state.MaxHp);
            if(spirit is {} sp)nextSp=sp with {Current=grade.Recover(sp.Current,sp.Maximum)};
        }
        bool recovered=hp!=state.Hp||nextSp!=spirit;
        if(changed!=ride.Cell||recovered)
        {
            var next=changed!=ride.Cell?ReplaceRideCell(inv,ride.Cell,changed):inv;
            save(CaptureSnapshot(route) with {Inventory=next,Hp=hp,Spirit=nextSp});
            inventories[route.CharacterId]=next;
            if(recovered)
            {
                loaded[route.MapId].Roster.RestoreLivingHealth(route.Identity,hp);
                if(nextSp is {} recoveredSp)spirits[route.CharacterId]=recoveredSp;
            }
        }
        classicRides[route.CharacterId]=ride with {Cell=changed,
            Due=hungerDue?HungerDue(rules,now):ride.Due,
            RecoveryDue=recoveryDueNow?grade.RecoveryDue(now):ride.RecoveryDue};
        return new(hungerDue?ClassicRideChangeKind.Hunger:recovered?ClassicRideChangeKind.Recovery:ClassicRideChangeKind.None,
            Hunger:hungry.Hunger,Deltas:changed!=ride.Cell?new[]{new ClassicRideCellDelta(changed.Slot,changed)}:null);
    }

    private ClassicRideChange EndClassicRide(CombatRoute route,ClassicRideActivity ride,CharacterInventory inv,
        Action<CombatCharacterSnapshot> save,bool expired)
    {
        if(!ride.Mounted&&!expired){classicRides.Remove(route.CharacterId);return new(ClassicRideChangeKind.Cancelled);}
        CharacterItemCell? cell=expired?null:ride.Cell with {Riding=ride.Cell.Riding! with {DuringRide=false}};
        var next=ReplaceRideCell(inv,ride.Cell,cell);
        SaveClassicDismount(route,ride,next,save);
        classicRides.Remove(route.CharacterId);
        return new(expired?ClassicRideChangeKind.Expired:ClassicRideChangeKind.Dismounted,
            Code:expired&&!ride.Mounted?(ushort)1:(ushort)0,Handle:ride.Mounted?checked((ushort)ride.Definition.Handle):ushort.MaxValue,
            Deltas:new[]{new ClassicRideCellDelta(ride.Cell.Slot,cell)});
    }

    // The grade's abnormal state is applied on dismount, not while riding.
    // Preflight and persist the state/inventory as a single transaction.
    private void SaveClassicDismount(CombatRoute route,ClassicRideActivity ride,CharacterInventory next,
        Action<CombatCharacterSnapshot> save)
    {
        int id=route.CharacterId,now=NowTenths;
        var snapshot=CaptureSnapshot(route) with {Inventory=next};
        var effect=classicMounts?.GradeEffect(ride.Cell.Riding!.Grade)??default;
        AbnormalStateEngine? planned=null;
        if(ride.Mounted&&snapshot.Hp>0&&effect.DismountState is {} name&&curseCatalog is not null&&cursePolicies is not null)
        {
            var profile=AbnormalEffectProfile.Resolve(curseCatalog,name,effect.DismountStrength,1000,true)
                ??FlatTbCurseProfile.ResolveResistibleEffect(curseCatalog,name,effect.DismountStrength,1000)?.Effect;
            if(profile is not null&&cursePolicies.Find(profile.Definition.SaveType) is not null&&
                (!AbnormalParameterLayers.FromActions(profile.SubState.Actions).ChangesResourceMaximums||
                    resourceClassStats?.Invoke(id,levels.GetValueOrDefault(id,(byte)1)) is not null))
            {
                var copy=playerStates.GetValueOrDefault(id)?.Copy()??new AbnormalStateEngine();
                if(copy.TryApply(profile,route.Identity,now,nativeDefaultDuration:true))
                {
                    var bonus=CalculateResourceBonus(id,levels.GetValueOrDefault(id,(byte)1),next,
                        snapshot.FreeStats,copy.ParameterLayersAt(now),snapshot.Spirit.HasValue);
                    int maxHp=Math.Max(1,checked(snapshot.MaxHp-snapshot.ResourceBonus.Hp+bonus.Hp));
                    var sp=snapshot.Spirit;
                    if(sp is {} current)
                    {
                        int maxSp=Math.Max(1,checked(current.Maximum-snapshot.ResourceBonus.Sp+bonus.Sp));
                        sp=new CharacterSpirit(Math.Min(current.Current,maxSp),maxSp);
                    }
                    var saved=copy.Capture(now,RequireCursePolicies(),AbnormalStateSaveReason.Logoff,true);
                    var tb=ProjectTb(copy.At(now).FirstOrDefault(s=>s.Argument(90)>0));
                    SavedTbCurse? savedTb=tb is {} curse&&RequireCursePolicies().Find(curse.SaveType)?.Logoff==true
                        ?new SavedTbCurse(curse.StateId,curse.Strength,now-curse.StartedAt,curse.ExpiresAt-now):null;
                    snapshot=snapshot with {Hp=Math.Min(snapshot.Hp,maxHp),MaxHp=maxHp,Spirit=sp,
                        ResourceBonus=bonus,AbnormalStates=saved,TbCurse=savedTb};
                    planned=copy;
                }
            }
        }
        save(snapshot);
        inventories[id]=next;
        if(planned is not null)
        {
            playerStates[id]=planned;
            PublishResourceBonus(id,snapshot.ResourceBonus);
            loaded[route.MapId].Roster.SetLivingHealthAndMaximum(route.Identity,snapshot.Hp,snapshot.MaxHp);
            if(snapshot.Spirit is {} sp)spirits[id]=sp;
        }
    }

    // Native UseItemHorseFood uses the ordinary UseSkill item pipeline.
    // Its full-gauge refusal is distinct from the explicit ACT feed request.
    internal ushort CheckClassicRideFood(CombatRoute route,ushort slot,ushort expectedItemId,
        SkillScrollUseTiming timing,int now)
    {
        if(!Current(route)||!inventories.TryGetValue(route.CharacterId,out var inv)||
            !classicRides.TryGetValue(route.CharacterId,out var ride)||!ride.Mounted||
            ride.Cell.Riding is not {} attr||ride.Definition.Classic is not {} rules||
            Capture(route).State is not {Eligible:true,Hp:>0}||attr.IsExpired(classicUtc()))return 0x701;
        var food=inv.Cells.SingleOrDefault(c=>c.Box==9&&c.Slot==slot);
        if(food is null||food.ItemId!=expectedItemId||food.Lot<1)return 0x702;
        if(classicItems?.FindByIndex(rules.FeedIndex)?.Id!=food.ItemId)return 0x10c7;
        if(attr.Hunger>=rules.MaxHunger)return 0x10c9;
        if(AttackRestrictedByState(route)||!PotionCooldownAvailable(route,timing.Id,now))return 0x70D;
        return 0x700;
    }
    private bool AttackRestrictedByState(CombatRoute route)=>
        playerStates.TryGetValue(route.CharacterId,out var engine)&&engine.AttackRestrictedAt(NowTenths);

    internal ClassicRideChange FeedClassicRide(CombatRoute route,ushort slot,Action<CombatCharacterSnapshot> save,
        SkillScrollUseTiming? useTiming=null,int now=0,ushort? expectedFoodId=null)
    {
        OutsideTick();
        if(useTiming is {} timing)
        {
            if(expectedFoodId is not ushort expected)return ClassicRideChange.Error(0x702);
            ushort code=CheckClassicRideFood(route,slot,expected,timing,now);
            if(code!=0x700)return ClassicRideChange.Error(code);
        }
        if(!Current(route)||!inventories.TryGetValue(route.CharacterId,out var inv)||
            !classicRides.TryGetValue(route.CharacterId,out var ride)||!ride.Mounted||ride.Cell.Riding is not {} attr||
            ride.Definition.Classic is not {} rules||Capture(route).State.Hp<=0||attr.IsExpired(classicUtc()))
            return ClassicRideChange.Error(0x10c5);
        var food=inv.Cells.SingleOrDefault(c=>c.Box==9&&c.Slot==slot);
        if(food is null||food.Lot<1||slot==ride.Cell.Slot||
            classicItems?.FindByIndex(rules.FeedIndex)?.Id!=food.ItemId)return ClassicRideChange.Error(0x10c7);
        var consumed=inv.ConsumeBagLot(slot,food.ItemId,1);
        if(consumed is null)return ClassicRideChange.Error(0x10c7);
        var fed=attr.ChangeHunger(rules.FeedGauge,rules.MaxHunger);
        var cell=ride.Cell with {Riding=fed};
        var next=ReplaceRideCell(consumed,ride.Cell,cell);
        var snapshot=CaptureSnapshot(route) with {Inventory=next};
        Dictionary<int,long>? useRemaining=null;
        if(useTiming is {} native)
        {
            useRemaining=CaptureSkillCooldowns(route.CharacterId,now)??new();
            if(native.CooldownMs/100>0)useRemaining[native.Id]=native.CooldownMs/100;
            snapshot=snapshot with {SkillCooldowns=useRemaining.Count==0?null:useRemaining};
        }
        save(snapshot);
        inventories[route.CharacterId]=next;
        if(useRemaining is not null)
        {
            skillCooldowns[route.CharacterId]=useRemaining.ToDictionary(k=>k.Key,k=>k.Value+now);
            lastEvent=now;
        }
        classicRides[route.CharacterId]=ride with {Cell=cell};
        return new(ClassicRideChangeKind.Fed,Hunger:fed.Hunger,Deltas:new[]{
            new ClassicRideCellDelta(slot,next.Cells.SingleOrDefault(c=>c.Box==9&&c.Slot==slot)),
            new ClassicRideCellDelta(cell.Slot,cell)});
    }

    private void ClearClassicRide(int id)
    {
        if(classicRides.Remove(id)&&inventories.TryGetValue(id,out var inv))
            inventories[id]=new CharacterInventory(inv.Cells.Select(c=>c.Riding?.DuringRide==true?
                c with {Riding=c.Riding with {DuringRide=false}}:c).ToArray()).Copy();
    }
    private void LinkClassicRide(int id,int destination)
    {
        if(!classicRides.TryGetValue(id,out var ride))return;
        if(!ride.Mounted||classicField?.Invoke(destination)!=true)ClearClassicRide(id);
        else classicRides[id]=ride with {Due=HungerDue(ride.Definition.Classic!,NowTenths)};
    }
    private void RestoreClassicRide(int id,int map,bool alive)
    {
        if(!inventories.TryGetValue(id,out var inv))return;
        var now=classicUtc();
        var cells=inv.Cells.Where(c=>c.Riding?.IsExpired(now)!=true).ToArray();
        var cell=cells.SingleOrDefault(c=>c.Riding?.DuringRide==true);
        if(cell is not null)
        {
            if(alive&&classicField?.Invoke(map)==true&&classicItems?.Find(cell.ItemId)?.ClassicRide is {} def&&def.Classic is {} rules)
                classicRides.Add(id,new(cell,def,true,HungerDue(rules,NowTenths)));
            else cells=cells.Select(c=>c==cell?c with {Riding=c.Riding! with {DuringRide=false}}:c).ToArray();
        }
        inventories[id]=new CharacterInventory(cells).Copy();
    }
}
