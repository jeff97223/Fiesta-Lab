using Fiesta.Emu.Zone.Data;
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FiestaLab.Diagnostics;
using Fiesta.Collab.Shn.Crypto;
using Fiesta.Collab.Shn;
using Microsoft.Extensions.Logging.Abstractions;
using FiestaLab.Core;
using FiestaLab.Content;
using FiestaLab.EmuZone;
using FiestaLab.Login;
using FiestaLab.ServerHost;
using FiestaLab.WorldManager;
using FiestaLibReloaded.Networking;

// All clients and ephemeral loopback listeners are owned by this test.
// Endpoint comparison identifies test-owned peers only; it is not production authentication.
// No test admission implementation is distributed.
if (args.Length != 1) throw new ArgumentException("Expected reviewed Shine fixture directory");
string dataDirectory = Path.GetFullPath(args[0]);
var temporary = Directory.CreateTempSubdirectory("fiestalab-server-flow-");
int count = 0;
void Check(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException("FAIL: " + description);
    count++;
    Console.WriteLine("PASS: " + description);
}

try
{
    using (var shutdown = new CancellationTokenSource())
    {
        int attempts = 0, binds = 0;
        var failures = new List<Exception>();
        await SerialHostLoop.RunAsync(
            () => { binds++; return new LocalGameListeners(0, 0, 0); },
            (_, token) =>
            {
                attempts++;
                if (attempts == 1) throw new OperationCanceledException("synthetic session deadline");
                if (attempts == 2) return Task.CompletedTask;
                shutdown.Cancel();
                token.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            }, failures.Add, shutdown.Token);
        Check(attempts == 3 && failures.Count == 1 && failures[0] is OperationCanceledException,
            "a local timeout does not stop the serial host; explicit shutdown does");
        await SerialHostLoop.RunAsync(
            () => { binds++; return new LocalGameListeners(0, 0, 0); },
            (_, _) => throw new InvalidOperationException("unexpected session"),
            failures.Add, shutdown.Token);
        Check(binds == 1 && failures.Count == 1, "permanent listeners survive sessions; stopped host does not bind again");
    }
    int failedBinds = 0;
    bool bindRefused = false;
    try
    {
        await SerialHostLoop.RunAsync(
            () => { failedBinds++; throw new SocketException((int)SocketError.AddressAlreadyInUse); },
            (_, _) => Task.CompletedTask, _ => { }, CancellationToken.None);
    }
    catch (SocketException) { bindRefused = true; }
    Check(bindRefused && failedBinds == 1, "listener binding failure propagates without spinning");

    var resetFunctions = ShineTable.ParseFile(Path.Combine(dataDirectory,"World","ItemUseFunction.txt"))
        .Single(t=>t.Name=="ItemUseFunction");
    Check(resetFunctions.Rows.Any(r=>resetFunctions.Get(r,"ItemIndex")=="FreeStatusReloadAll" &&
            resetFunctions.Get(r,"UseFunction")=="StatClearStat") &&
        resetFunctions.Rows.Any(r=>resetFunctions.Get(r,"ItemIndex")=="SkillReloadbundleAll" &&
            resetFunctions.Get(r,"UseFunction")=="StatClearEmpow") &&
        !resetFunctions.Rows.Any(r=>resetFunctions.Get(r,"ItemIndex") is "FreeStatusReloadOne" or "SkillReloadbundleOne"),
        "original use functions distinguish whole resets from native point-decrement tokens");
    Check(ServerRuntime.ReadAutosaveIntervalTenths(null)==300, "default autosave interval is 30 seconds");
    Check(ServerRuntime.ReadAutosaveIntervalTenths("7")==70, "autosave interval configurable without rebuilding");
    bool badInterval = false;
    try { _ = ServerRuntime.ReadAutosaveIntervalTenths("0"); }
    catch (ArgumentException) { badInterval = true; }
    Check(badInterval, "invalid autosave configuration is reported");

    var missingZoneLoader = new ExternalZoneAdmissionLoader(null);
    Check(!missingZoneLoader.IsConfigured && missingZoneLoader.CreateProvider() is null &&
        !new ExternalZoneAdmissionLoader(" ").IsConfigured, "absent Zone plugin denies by default");
    var invalidZonePath = Path.Combine(temporary.FullName, "invalid-zone.dll");
    File.WriteAllText(invalidZonePath, "not an assembly");
    Check(!new ExternalZoneAdmissionLoader(invalidZonePath).IsConfigured &&
        !new ExternalZoneAdmissionLoader(Path.Combine(temporary.FullName,"missing-zone.dll")).IsConfigured,
        "malformed and missing Zone plugin files refused");
    Check(!new ExternalZoneAdmissionLoader(typeof(ISecurityAdmissionProvider).Assembly.Location).IsConfigured,
        "Login contract assembly cannot serve as a Zone admission provider");
    string fixtureZonePath = typeof(FiestaLab.ZoneAdmissionPluginFixture.RejectingZoneAdmissionFixture).Assembly.Location;
    string? previousZonePath = Environment.GetEnvironmentVariable(ExternalZoneAdmissionLoader.EnvironmentVariable);
    ExternalZoneAdmissionLoader configuredZoneLoader;
    try
    {
        Environment.SetEnvironmentVariable(ExternalZoneAdmissionLoader.EnvironmentVariable, fixtureZonePath);
        configuredZoneLoader = new ExternalZoneAdmissionLoader();
    }
    finally { Environment.SetEnvironmentVariable(ExternalZoneAdmissionLoader.EnvironmentVariable, previousZonePath); }
    Check(configuredZoneLoader.IsConfigured, "Zone provider discovered through independent environment setting");
    var fixtureZoneOne = configuredZoneLoader.CreateProvider();
    var fixtureZoneTwo = configuredZoneLoader.CreateProvider();
    Check(fixtureZoneOne is not null && fixtureZoneTwo is not null &&
        !ReferenceEquals(fixtureZoneOne,fixtureZoneTwo) &&
        fixtureZoneOne.GetType().FullName==typeof(FiestaLab.ZoneAdmissionPluginFixture.RejectingZoneAdmissionFixture).FullName,
        "external Zone contract resolves across load context and creates fresh instances");
    AppContext.SetSwitch("FiestaLab.Tests.ZoneAdmission.ConstructorFailure", true);
    try
    {
        Check(configuredZoneLoader.CreateProvider() is null, "Zone plugin constructor failure denies");
    }
    finally { AppContext.SetSwitch("FiestaLab.Tests.ZoneAdmission.ConstructorFailure", false); }

    int firstId;
    using (var listeners = new LocalGameListeners(0, 0, 0))
    {
        Check(new[]{listeners.LoginPort, listeners.WorldPort, listeners.ZonePort}.Distinct().Count()==3,
            "three distinct TCP service endpoints are bound");
        var preparation = await RouNPreparation.LoadAsync(dataDirectory, temporary.FullName,
            listeners.WorldPort, listeners.ZonePort, autosaveIntervalTenths: 1);
        firstId = await Scenario(preparation, listeners, true, AdmissionCase.Authorized);
    }
    using (var listeners = new LocalGameListeners(0, 0, 0))
    {
        var preparation = await RouNPreparation.LoadAsync(dataDirectory, temporary.FullName,
            listeners.WorldPort, listeners.ZonePort);
        int deniedId = await Scenario(preparation, listeners, false, AdmissionCase.UnownedPeer);
        int invalidDataId = await Scenario(preparation, listeners, false, AdmissionCase.InvalidData);
        int missingPluginId = await Scenario(preparation, listeners, false, AdmissionCase.ExternalDenied, missingZoneLoader);
        AppContext.SetData("FiestaLab.Tests.ZoneAdmission.Invoked", false);
        int rejectedPluginId = await Scenario(preparation, listeners, false, AdmissionCase.ExternalDenied, configuredZoneLoader);
        Check(AppContext.GetData("FiestaLab.Tests.ZoneAdmission.Invoked") is true,
            "external rejecting provider invoked with actual expected World identity");
        AppContext.SetData("FiestaLab.Tests.ZoneAdmission.Invoked", false);
        int failedPluginId;
        AppContext.SetSwitch("FiestaLab.Tests.ZoneAdmission.ProviderFailure", true);
        try
        {
            failedPluginId = await Scenario(preparation, listeners, false, AdmissionCase.ExternalDenied, configuredZoneLoader);
            Check(AppContext.GetData("FiestaLab.Tests.ZoneAdmission.Invoked") is true,
                "exception from external Zone provider still denies without entering map");
        }
        finally { AppContext.SetSwitch("FiestaLab.Tests.ZoneAdmission.ProviderFailure", false); }
        AppContext.SetData("FiestaLab.Tests.ZoneAdmission.Invoked", null);
        int timedOutId = await Scenario(preparation, listeners, false, AdmissionCase.InitialLoadTimeout);
        int secondId = await Scenario(preparation, listeners, false, AdmissionCase.Authorized);
        Check(firstId == deniedId && firstId == invalidDataId && firstId == missingPluginId &&
            firstId == rejectedPluginId && firstId == failedPluginId && firstId == timedOutId &&
            firstId == secondId,
            "restart and refused admissions retain identity; subsequent valid connection succeeds on same host");
    }
    // Same preparation method as the executable's two-map scenario, no network
    // admission or artificial combat statistics. Start at the original gate
    // to isolate portal/population composition from walking across RouN.
    var two = await RouNPreparation.LoadAsync(dataDirectory, Path.Combine(temporary.FullName,"two-map"),
        9110,9011,includeForest:true,combatSeed:1,dropSeed:62,includeAdjacent:true);
    var rt = two.Runtime;
    var nativeWeaponItems=rt.Data.InventoryItems??throw new InvalidDataException("Missing original items");
    Check(nativeWeaponItems.WeaponAttributeCount==14&&nativeWeaponItems.MovingShotTypeCount==0,
        "all fourteen original WeaponAttrib profiles prohibit normal attacks in motion");
    var movingParser=new ShnDataProvider(new ShnCrypto(),NullLogger<ShnDataProvider>.Instance);
    async Task<Fiesta.Collab.Core.Models.TableEntry> MovingTable(string name)=>
        (await movingParser.ReadAsync(Path.Combine(dataDirectory,name+".shn"))).Single();
    var passiveTable=await MovingTable("PassiveSkill");
    var originalMaxSpRows=passiveTable.Rows.Where(r=>Convert.ToInt32(r["MaxSP"])>0).ToArray();
    Check(originalMaxSpRows.Length==56 &&
        originalMaxSpRows.Count(r=>!rt.Data.Skills.IsUnambiguousPassive(Convert.ToUInt16(r["ID"])))==21 &&
        originalMaxSpRows.All(r=>rt.Data.Skills.TypedPassiveMaxSp(new[]{Convert.ToUInt16(r["ID"])})==
            Convert.ToInt32(r["MaxSP"])),
        "assembled host applies all 56 original MaxSP grants for typed possession, including 21 overlapping IDs");
    var movingItemsTable=await MovingTable("ItemInfo");
    var movingMatrix=await MovingTable("UseClassTypeInfo");
    var movingClass=await MovingTable("ClassName");
    var movingAttrib=await MovingTable("WeaponAttrib");
    var movingWeapon=Enumerable.Range(0,ushort.MaxValue).Select(i=>nativeWeaponItems.Find((ushort)i))
        .First(i=>i is {ItemClass:5,EquipCode:12,WeaponType:>0}&&
            movingAttrib.Rows.Any(r=>Convert.ToInt32(r["WeaponType"])==i.WeaponType))!;
    var movingBag=new CharacterInventory(new[]{new CharacterItemCell(8,12,movingWeapon.Id,1)});
    var unwornMovingBag=new CharacterInventory(new[]{new CharacterItemCell(9,0,movingWeapon.Id,1)});
    movingAttrib.Rows.Single(r=>Convert.ToInt32(r["WeaponType"])==movingWeapon.WeaponType)["IsUsableInMoving"]=(byte)1;
    var alteredMovingCatalog=InventoryItemCatalog.FromTables(movingItemsTable,movingMatrix,movingClass,movingAttrib);
    Check(!nativeWeaponItems.CanAttackWhileMoving(movingBag)&&alteredMovingCatalog.CanAttackWhileMoving(movingBag)&&
        !alteredMovingCatalog.CanAttackWhileMoving(unwornMovingBag),
        "only worn equipment with enabled native WeaponAttrib profile grants MovingShot");
    var mountMovement=rt.Data.MountMovement??throw new InvalidDataException("Missing native mount movement catalog");
    Check(mountMovement.RidingCount==2&&mountMovement.MoverCount==461&&mountMovement.GradeCount==6,
        "all original riding, mover and upgrade speed records loaded");
    Check(mountMovement.RidingSpeed("Coll",0,CharacterMovementSpeed.Normal)==new CharacterMovementSpeed(36,165)&&
        mountMovement.RidingSpeed("Claude",0,CharacterMovementSpeed.Normal)==new CharacterMovementSpeed(36,419),
        "original legacy mounted walk/run speed formulas");
    var classicColl=mountMovement.Riding("Coll")?.Classic??throw new InvalidDataException("Missing native legacy lifecycle");
    var classicClaude=mountMovement.Riding("Claude")?.Classic??throw new InvalidDataException("Missing native legacy lifecycle");
    var classicItem=rt.Data.InventoryItems!.FindByIndex("Coll")??throw new InvalidDataException("Missing native Coll item");
    Check(classicColl.IsValid&&classicClaude.IsValid&&classicItem.ClassicRide?.Classic==classicColl&&
        classicItem.NewRidingAttributes?.Hunger==classicColl.InitialHunger&&
        rt.Data.InventoryItems.FindByIndex(classicColl.FeedIndex) is not null,
        "original legacy mount lifecycle, initialization and feed joined from native data");
    var rideTime=new DateTimeOffset(2026,12,15,12,30,0,TimeSpan.Zero);
    var ridingAttr=new RidingItemAttributes(123,Bound:true,Hp:123456,RareFailCount:5,Grade:2,RideNumber:7,DuringRide:true)
        .StartLifetime(4,rideTime);
    var rideBytes=ridingAttr.Encode();
    Check(rideBytes.Length==19&&BinaryPrimitives.ReadUInt16LittleEndian(rideBytes)==123&&
        BinaryPrimitives.ReadUInt32LittleEndian(rideBytes.AsSpan(2))==RidingItemAttributes.EncodeTime(rideTime.AddHours(4))&&
        BinaryPrimitives.ReadUInt16LittleEndian(rideBytes.AsSpan(6))==0x8007&&
        BinaryPrimitives.ReadUInt32LittleEndian(rideBytes.AsSpan(8))==1&&
        BinaryPrimitives.ReadUInt32LittleEndian(rideBytes.AsSpan(12))==123456&&
        BinaryPrimitives.ReadUInt16LittleEndian(rideBytes.AsSpan(16))==5&&rideBytes[18]==2,
        "native packed riding item attribute encodes all 19 bytes");
    Check(!ridingAttr.IsExpired(rideTime)&&ridingAttr.IsExpired(rideTime.AddHours(4))&&
        ridingAttr.StartLifetime(99,rideTime)==ridingAttr&&new RidingItemAttributes(0).StartLifetime(0,rideTime).DeleteTime==RidingItemAttributes.PermanentTime&&
        ridingAttr.ChangeHunger(-200,200).Hunger==0&&ridingAttr.ChangeHunger(200,200).Hunger==200,
        "legacy lifetime starts once, expires at original hour and hunger is clamped");
    var mountCell=new InitialItemCell(9,3,classicItem.Id,1){Riding=ridingAttr};
    Check(Na2016PlainStarterAttributes.Resolve(rt.Data.InventoryItems,mountCell)!.SequenceEqual(rideBytes)&&
        Na2016PlainStarterAttributes.Resolve(rt.Data.InventoryItems,mountCell with {Lot=2}) is null,
        "legacy mount attribute projection uses the actual instance instead of a lot or fresh default");
    var riderInventory=new CharacterInventory(new[]{new CharacterItemCell(9,3,classicItem.Id,1){Riding=ridingAttr with {DuringRide=false}}});
    Check(riderInventory.PlanBagRelocation(3,4,rt.Data.InventoryItems,48,null,out var movedRide,out _)==Outcome.Ok&&
        movedRide!.Cells.Single().Riding==riderInventory.Cells.Single().Riding&&
        new CharacterInventory(new[]{riderInventory.Cells.Single() with {Riding=ridingAttr}}).PlanBagRelocation(3,4,rt.Data.InventoryItems,48,null,out _,out _)==Outcome.Invalid,
        "legacy mount relocation preserves instance attributes and rejects moving a mounted cell");
    Check(mountMovement.MoverSpeed("M_Sidecar01",0,CharacterMovementSpeed.Normal)==new CharacterMovementSpeed(36,304)&&
        mountMovement.MoverSpeed("M_Sidecar01",1,CharacterMovementSpeed.Normal)==new CharacterMovementSpeed(42,330)&&
        mountMovement.MoverSpeed("M_Sidecar01",1,CharacterMovementSpeed.Normal,800,500)==new CharacterMovementSpeed(18,152)&&
        mountMovement.MoverSpeed("missing",0,CharacterMovementSpeed.Normal)==null,
        "native mover grade, master and independent speed factors");
    Check(rt.Data.Mobs.ResistanceProfiles?.Count==37&&rt.Data.Mobs.Count==2878,
        "original MobResist and MobInfoServer load with all 37 profiles and 2878 definitions");
    Check(rt.Data.Mobs.Get("Slime").ResistanceIndex=="NormalElemental"&&
        rt.Data.Mobs.Get("Slime").Resistance?.ForSubDispelIndex(2)==200&&
        rt.Data.Mobs.Get("Slime").Resistance?.ForSubDispelIndex(1)==0&&
        rt.Data.Mobs.Get("Mara").Resistance?.ForSubDispelIndex(7)==500,
        "original Slime and Mara resistance categories are joined by name");
    Check(rt.Data.Mobs.Get("Helga").Resistance?.ForSubDispelIndex(4)==900&&
        rt.Data.Mobs.Get("Helga").Resistance?.ForSubDispelIndex(12)==1000&&
        rt.Data.Mobs.Get("EldItemMctNina").Resistance==default(MobResistanceProfile)&&
        rt.Data.Mobs.Get("DT_EntranceGate").Resistance==default(MobResistanceProfile),
        "boss resistances and the two native zero profile forms are preserved");
    Check(rt.Data.CombatSkills?.Find(6020)?.Effects.Single() is {StateIndex:78,DurationTenths:100} slow&&slow.Argument(88)==150&&
        rt.Data.CombatSkills.Find(6027)?.Effects.Single().Argument(88)==360,
        "assembled host loads original IceBolt effect ranks alongside mob resistance catalogue");
    Check(rt.Data.CombatSkills?.Find(4120)?.Effects.Single() is {StateIndex:55,DamagePerTick:11,IntervalTenths:10,DurationTenths:250}&&
        rt.Data.CombatSkills.Find(4121) is not null,
        "assembled host loads original base archer BoneArrow nonlethal periodic effect");
    var genericSkills=rt.Data.CombatSkills??throw new InvalidDataException("Missing combat catalog");
    Console.WriteLine($"ActiveSkill coverage: {genericSkills.Count}/{genericSkills.SourceCount}");
    foreach(var (reason,rejectedCount) in genericSkills.Rejections.OrderBy(pair=>pair.Key))
        Console.WriteLine($"ActiveSkill rejected: {reason}={rejectedCount}");
    Check(genericSkills.Rejections.All(pair=>pair.Value>0)&&
        genericSkills.Count+genericSkills.Rejections.Values.Sum()==genericSkills.SourceCount,
        "ActiveSkill original rows are fully accounted for by admission or a first rejection reason");
    var forcedCatalog=rt.Data.AbnormalStates!;
    var nativePush=AbnormalEffectProfile.Resolve(forcedCatalog,"StaKnockBack",1,1000)!;
    var nativePull=AbnormalEffectProfile.Resolve(forcedCatalog,"StaFatalKnockBack",1,1000)!;
    var nativeSpotPull=AbnormalEffectProfile.Resolve(forcedCatalog,"StaAwayBackSpot",1,1000)!;
    Check(nativePush.ForcedAction==new AbnormalStateAction(49,100)&&
        nativePull.ForcedAction==new AbnormalStateAction(79,500)&&
        nativeSpotPull.ForcedAction==new AbnormalStateAction(109,70)&&
        genericSkills.Definitions.Any(s=>s.Effects.Any(e=>e.ForcedAction.HasValue)),
        "original reinforced actor actions open matching executable skill profiles");
    var forcedStates=new AbnormalStateEngine();
    Check(forcedStates.TryApply(nativePush,default,0)&&forcedStates.MovementRestrictedAt(0)&&
        forcedStates.AttackRestrictedAt(0)&&!forcedStates.EntangleRestrictedAt(0)&&
        !forcedStates.MovementRestrictedAt(10)&&!forcedStates.AttackRestrictedAt(10),
        "knockback state lifetime controls ordinary motion separately from actual reinforced travel");
    var forcePacket=ZoneMobMotionCodec.Reinforced(77,new(100,100),new ReinforcedMovement(new(100,100),new(200,100),100,true,0,1000));
    Check(forcePacket.Opcode==0x2069&&forcePacket.Payload.Length==22&&
        BinaryPrimitives.ReadUInt16LittleEndian(forcePacket.Payload.Span)==77&&
        BinaryPrimitives.ReadUInt32LittleEndian(forcePacket.Payload.Span[2..])==100&&
        BinaryPrimitives.ReadUInt32LittleEndian(forcePacket.Payload.Span[10..])==200&&
        BinaryPrimitives.ReadUInt16LittleEndian(forcePacket.Payload.Span[18..])==100&&
        BinaryPrimitives.ReadUInt16LittleEndian(forcePacket.Payload.Span[20..])==1&&
        ZoneMobMotionCodec.CancelSkill(77).Opcode==0x2456,
        "reinforced native wire layout carries speed and backward attribute, not duration");
    Check(genericSkills.Definitions.Any(s=>s.IsSupport&&s.HealAmount>0)&&
        genericSkills.Definitions.Where(s=>s.IsSupport).All(s=>s.HealAmount>0||s.Effects.Count>0||s.StateRemoval is not null)&&
        genericSkills.Definitions.Where(s=>s.IsSupport).SelectMany(s=>s.Effects).All(e=>e.IsBeneficial),
        "native support catalogue opens only executable positive healing and state capabilities");
    // Native SHN array positions (including unnamed continuation columns).
    Check(genericSkills.Find(20)?.Empowerment.KeepTime.SequenceEqual(new[]{5000,6000,7000,8000,10000})==true&&
        genericSkills.Find(40)?.Empowerment.Damage.SequenceEqual(new[]{3,4,5,6,8})==true&&
        genericSkills.Find(6020)?.Empowerment.Cooldown.SequenceEqual(new[]{750,1500,2250,3000,4500})==true,
        "host loads positional native empowerment arrays for multiple classes");
    // Regress the native lot layouts as well as the shared player-state clock.
    var hostLotCatalog=rt.Data.InventoryItems??throw new InvalidDataException("Missing native item catalogue");
    var hostLotRows=Enumerable.Range(0,ushort.MaxValue).Select(i=>hostLotCatalog.Find((ushort)i))
        .OfType<InventoryItemDefinition>().Where(d=>PlainMerchantItem.IsStack(d)&&d.ItemClass is not (0 or 14)&&d.MaxLot>=3)
        .GroupBy(d=>d.ItemClass).Select(g=>g.First()).ToArray();
    Check(hostLotRows.Length>0&&hostLotRows.All(d=>{
        var attributes=rt.Settings.Attributes(new InitialItemCell(9,0,d.Id,3));
        return attributes is not null&&attributes.Length==PlainMerchantItem.QuantityWidth(d.ItemClass)&&attributes[0]==3&&attributes.Skip(1).All(b=>b==0);
    }),"host original additional lot classes use native quantity encoders");
    Console.WriteLine("Host additional stack classes: "+string.Join(",",hostLotRows.Select(d=>d.ItemClass)));

    Check(genericSkills.SourceCount==2791&&genericSkills.Find(20)?.Effects.Single().Argument(21)==300&&
        genericSkills.Find(21)?.Effects.Single().Argument(21)==350&&genericSkills.Find(40)?.Effects.Single().Argument(73)==8&&
        genericSkills.Find(42) is not null&&genericSkills.Find(6043) is not null&&genericSkills.Find(4060) is not null,
        "assembled host uses generic action registry for fighter, mage and archer ranks");
    var nativeFly=rt.Data.Mobs.Get("Ec_PhinoFlie");
    var nativeBigFly=rt.Data.Mobs.Get("BigPhinoFlie");
    var nativeBook=rt.Data.Mobs.Get("Ec_ArchMageBook");
    var flyWeapon=rt.Data.Weapons.NormalAgainstPlayer(nativeFly.Name) ?? throw new Exception("Missing original fly attack");
    var bigFlyWeapon=rt.Data.Weapons.NormalAgainstPlayer(nativeBigFly.Name) ?? throw new Exception("Missing original big fly attack");
    var bookWeapon=rt.Data.Weapons.NormalAgainstPlayer(nativeBook.Name) ?? throw new Exception("Missing original book attack");
    Check(nativeFly.Intelligence==60 && nativeFly.Dexterity==24 &&
        flyWeapon is {HitType:1,MinMagical:45,MaxMagical:69,PhysicalHit:48,MagicalHit:0,Range:300,StatusRate:0} &&
        MobMagicalStrikeProfiles.Create(nativeFly,flyWeapon)==new MagicalAttackProfile(nativeFly.Level,60,45,69){Dexterity=24,Aim=48} &&
        MobTimingProfiles.CreateMagical(flyWeapon)==new MobStrikeTiming(6,26),
        "native Ec_PhinoFlie magic attributes and ordinary timing");
    Check(nativeBigFly.Intelligence==17 &&
        bigFlyWeapon is {HitType:1,MinMagical:93,MaxMagical:143,PhysicalHit:81,Range:10,StatusRate:0} &&
        MobTimingProfiles.CreateMagical(bigFlyWeapon)==new MobStrikeTiming(6,25),
        "native BigPhinoFlie magical melee range and timing");
    bool curseRejected=false;
    try{_ = MobMagicalStrikeProfiles.Create(nativeBook,bookWeapon);}
    catch(ArgumentException){curseRejected=true;}
    Check(nativeBook.Intelligence==228 && bookWeapon is {HitType:1,StatusName:"StaArchMageBookCurse",StatusStrength:1,StatusRate:10} &&
        curseRejected && MobTimingProfiles.CreateMagical(bookWeapon)==new MobStrikeTiming(7,25),
        "native book curse retained, not silently reduced to pure magic");
    var normalMagic=MobMagicalStrikeProfiles.Create(nativeFly,flyWeapon);
    var neutralMagicDefense=new MagicalDefenseProfile(nativeFly.Level,1,0){Dexterity=0,Evasion=0};
    int magicHit=EmuZoneDamage.ResolveNormalMagic(normalMagic,neutralMagicDefense,0,500);
    Check(magicHit>0 &&
        EmuZoneDamage.ResolveNormalMagic(normalMagic,neutralMagicDefense with {Resistance=1000},0,500)<magicHit &&
        EmuZoneDamage.ResolveNormalMagic(normalMagic,neutralMagicDefense with {Evasion=10000},999,500)==0,
        "normal magic resolver consumes resistance and TH/TB rather than physical armour");
    // Isolated combat uses an original mob definition with explicit test-owned
    // player stats, open navigation, and deterministic independent rolls.
    int magicDefenceReads=0;
    var magicMap=new CatalogCombatMap(900,64,rt.Data.Mobs,rt.Data.Weapons,
        new MagicCheckNavigation(),(_,_,_)=>true,
        _=>new PlayerAttackRules(50,5,1000),_=>new PhysicalAttackProfile(60,3000,4000,4000),
        _=>throw new Exception("Magical attack must not use physical defence"),
        (mob,weapon)=>new MobRuntimeRules(mob.Strength??0,weapon.Range,new(3,10,5),new(2,5),1,
            RespawnDelayTenths:10),0,useDataAttackTiming:true,magicRoll:()=>0,
        playerMagicDefense:_=>{magicDefenceReads++;return new MagicalDefenseProfile(nativeBigFly.Level,1,0);});
    TargetIdentity magicVictim=new(1,1);
    magicMap.Roster.Add(magicVictim,5,0,10000);
    magicMap.Spawn(1,nativeBigFly.Name,new(0,0));
    Check(magicMap.Tick(0).Mobs.Single().Result.Event==MobStrikeEvent.Started &&
        magicMap.Tick(5).Mobs.Single().Result.Event==MobStrikeEvent.None && magicDefenceReads==0,
        "normal magic starts and waits for original impact time");
    var magicImpact=magicMap.Tick(6).Mobs.Single().Result;
    Check(magicImpact.Event==MobStrikeEvent.Impact && magicImpact.AppliedDamage>0 &&
        magicMap.Roster.Hp(magicVictim)==10000-magicImpact.AppliedDamage && magicDefenceReads==1,
        "normal magic reaches authoritative player HP via magical defence callback");
    var magicKill=magicMap.Attack(magicVictim,1,7).Hit;
    Check(magicKill?.Killed==true && magicMap.PendingRespawns==1 &&
        magicMap.Tick(17).RespawnedMobIds.SequenceEqual(new[]{1}) &&
        magicMap.Health(1).Alive && magicMap.Weapon(1).HitType==1,
        "magical mob death uses existing respawn policy and preserves weapon school");
    Check(magicMap.Tick(18).Mobs.Single().Result.Event==MobStrikeEvent.Started &&
        magicMap.Tick(24).Mobs.Single().Result.AppliedDamage>0 && magicDefenceReads==2,
        "respawned magical mob still uses magical impact resolution");
    var states=rt.Data.AbnormalStates ?? throw new Exception("Missing original abnormal state tables");
    Check(states.StateCount==777 && states.SubStateCount==2041 && states.AmbiguousSubStateCount==1,
        "original abnormal state table rows and ambiguity preserved");
    var curse=states.Resolve(bookWeapon.StatusName,(uint)bookWeapon.StatusStrength) ??
        throw new Exception("Missing original book curse");
    Check(curse.State is {Id:3507,StateIndex:125,Grade:2,KeepTimeRatio:0,KeepTimePower:0,
            DispelIndex:5,SubDispelIndex:0,SaveType:1,Duplicate:0} &&
        curse.SubState is {Id:3507,Strength:1,Type:53,SubType:1,KeepTimeMs:301000} &&
        curse.SubState.Actions.SequenceEqual(new[]{new AbnormalStateAction(90,33),default,default,default}),
        "original book curse uses state index 125 and flat TB-minus action 90");
    Check(states.Resolve("staarchmagebookcurse",1)==curse &&
        states.Resolve("StaArchMageBookCurse",2) is null && states.Resolve("UnknownState",1) is null &&
        states.FindSubStates("SubStaWindCharge4",1).Count==2,
        "state lookup resolves exact strength without inventing unknown or ambiguous rows");
    var tbCurse=FlatTbCurseProfile.Resolve(states,bookWeapon) ??
        throw new Exception("Missing supported flat-TB curse profile");
    Check(tbCurse.StateId==3507 && tbCurse.StateIndex==125 && tbCurse.Strength==1 &&
        tbCurse.TbDelta==-33 && tbCurse.KeepTimeMs==301000 &&
        tbCurse.NeutralDurationTicks==3010,
        "book curse projects a signed flat TB delta and original neutral duration");
    Check(tbCurse.TriggerPermille==10 && Enumerable.Range(0,1000).Count(tbCurse.ShouldProc)==10 &&
        tbCurse.ShouldProc(9) && !tbCurse.ShouldProc(10),
        "native curse roll has exactly ten accepted draws per thousand");
    Check(FlatTbCurseProfile.Resolve(states,flyWeapon) is null &&
        FlatTbCurseProfile.Resolve(states,bookWeapon with {StatusStrength=2}) is null &&
        FlatTbCurseProfile.Resolve(states,bookWeapon with {StatusName="UnknownState"}) is null &&
        FlatTbCurseProfile.Resolve(states,bookWeapon with {StatusRate=1001}) is null,
        "flat TB interpreter refuses missing or unsupported weapon state profiles");
    bool invalidCurseRoll=false;
    try{_ = tbCurse.ShouldProc(1000);}
    catch(ArgumentOutOfRangeException){invalidCurseRoll=true;}
    Check(invalidCurseRoll,"curse roll rejects out-of-domain RNG input");
    var resistibleCurse=FlatTbCurseProfile.ResolveResistibleEffect(states,curse.State.Name,1,10)
        ??throw new InvalidDataException("Missing native resistible curse profile");
    Check(resistibleCurse.DispelIndex==5&&resistibleCurse.SubDispelIndex==0&&
        FlatTbCurseProfile.ResolveResistibleEffect(states,curse.State.Name,1,1001)==null,
        "resistible effect profile retains actual native dispel selectors");
    int resistCalls=0;
    var resistanceState=new FlatTbCurseState();
    bool ResistEffect(){resistCalls++;return true;}
    Check(resistanceState.TryApply(resistibleCurse,10,0,ResistEffect).Kind==TbCurseApplyKind.NoProc&&
        resistCalls==0&&resistanceState.TryApply(resistibleCurse,9,1,ResistEffect).Kind==TbCurseApplyKind.Resisted&&
        resistCalls==1&&resistanceState.Active is null,
        "independent resistance draw happens only after successful proc");
    var normalUnresisted=resistanceState.TryApply(tbCurse,0,2);
    Check(normalUnresisted.Kind==TbCurseApplyKind.Applied&&
        resistanceState.TryApply(resistibleCurse,0,3,ResistEffect).Kind==TbCurseApplyKind.Resisted&&
        resistanceState.Active==normalUnresisted.Active&&
        resistanceState.TryApply(resistibleCurse,0,3012,ResistEffect) is
            {Kind:TbCurseApplyKind.Resisted,Expired:not null,Active:null},
        "resisted reapplication never extends an existing ordinary curse and reports expiry");
    var curseState=new FlatTbCurseState();
    var otherCurseState=new FlatTbCurseState();
    Check(curseState.TryApply(tbCurse,10,0).Kind==TbCurseApplyKind.NoProc &&
        curseState.Active is null && curseState.TbDelta==0,
        "failed curse roll leaves a clean character state");
    var firstCurse=curseState.TryApply(tbCurse,9,10);
    Check(firstCurse.Kind==TbCurseApplyKind.Applied && firstCurse.Expired is null &&
        firstCurse.Active is {StartedAt:10,ExpiresAt:3020,TbDelta:-33,StateIndex:125} &&
        curseState.TbDelta==-33 && otherCurseState.TbDelta==0,
        "successful curse attaches one timed flat delta to its own character");
    var renewal=curseState.TryApply(tbCurse,0,100);
    Check(renewal.Kind==TbCurseApplyKind.Renewed && renewal.Expired is null &&
        renewal.Active is {StartedAt:100,ExpiresAt:3110,TbDelta:-33} &&
        curseState.TbDelta==-33,
        "equal strength refreshes the deadline without stacking the delta");
    Check(curseState.TryApply(tbCurse,999,200).Kind==TbCurseApplyKind.NoProc &&
        curseState.Active==renewal.Active && curseState.Advance(3109) is null && curseState.TbDelta==-33,
        "failed reapplication does not refresh and curse remains before deadline");
    Check(curseState.Advance(3110)==renewal.Active && curseState.Active is null &&
        curseState.TbDelta==0 && curseState.Advance(3110) is null,
        "exact expiry restores the neutral delta once");
    _=curseState.TryApply(tbCurse,0,3110);
    var atBoundary=curseState.TryApply(tbCurse,0,6120);
    Check(atBoundary.Kind==TbCurseApplyKind.Applied &&
        atBoundary.Expired is {ExpiresAt:6120} &&
        atBoundary.Active is {StartedAt:6120,ExpiresAt:9130,TbDelta:-33},
        "impact on the expiry tick reports removal and fresh application");
    bool reversedCurseTick=false;
    try{_ = curseState.Advance(6119);}
    catch(ArgumentOutOfRangeException){reversedCurseTick=true;}
    Check(reversedCurseTick && curseState.Active==atBoundary.Active,
        "curse state rejects reversed clock without altering the active effect");
    bool curseOverflow=false;
    try{_ = curseState.TryApply(tbCurse,0,long.MaxValue);}
    catch(OverflowException){curseOverflow=true;}
    Check(curseOverflow && curseState.Active==atBoundary.Active &&
        curseState.Advance(6121) is null,
        "curse deadline overflow leaves state and clock unchanged");
    var savePolicies=rt.Data.AbnormalStatePolicies ?? throw new Exception("Missing original state save policies");
    Check(savePolicies.Count==4 &&
        savePolicies.Find(0)==new AbnormalStateSavePolicy(false,false,false) &&
        savePolicies.Find(1)==new AbnormalStateSavePolicy(true,false,true) &&
        savePolicies.Find(2)==new AbnormalStateSavePolicy(true,true,true) &&
        savePolicies.Find(3)==new AbnormalStateSavePolicy(true,true,false) && savePolicies.Find(4) is null,
        "original state save policy table preserves the four distinct link death logoff rules");
    var savedState=new FlatTbCurseState();
    _=savedState.TryApply(tbCurse,0,100);
    var savedCurse=savedState.Capture(200,savePolicies,AbnormalStateSaveReason.Logoff);
    Check(savedCurse==new SavedTbCurse(3507,1,100,2910) &&
        savedState.Capture(200,savePolicies,AbnormalStateSaveReason.Link)==savedCurse &&
        savedState.Capture(200,savePolicies,AbnormalStateSaveReason.Death) is null,
        "book curse is retained on link and logoff but not death");
    Check(savedState.Capture(3110,savePolicies,AbnormalStateSaveReason.Logoff) is null &&
        savedState.Active is {StartedAt:100,ExpiresAt:3110},
        "expired curse is omitted from side-effect-free save");
    var json=System.Text.Json.JsonSerializer.Serialize(savedCurse);
    var loadedCurse=System.Text.Json.JsonSerializer.Deserialize<SavedTbCurse?>(json);
    var restoredCurse=FlatTbCurseState.Restore(loadedCurse,0,states,savePolicies,AbnormalStateSaveReason.Logoff);
    Check(restoredCurse.Active is {StartedAt:-100,ExpiresAt:2910,TbDelta:-33,StateIndex:125} &&
        restoredCurse.Capture(0,savePolicies,AbnormalStateSaveReason.Logoff)==savedCurse,
        "isolated JSON roundtrip reconstructs deadline and catalogue delta after clock restart");
    Check(restoredCurse.Advance(2909) is null && restoredCurse.Advance(2910) is not null &&
        restoredCurse.TbDelta==0 &&
        FlatTbCurseState.Restore(savedCurse,0,states,savePolicies,AbnormalStateSaveReason.Death).Active is null &&
        FlatTbCurseState.Restore(null,0,states,savePolicies,AbnormalStateSaveReason.Logoff).Active is null,
        "restored curse expires at remaining duration and absent or death states are clean");
    bool invalidSavedCurse=false;
    try{_ = FlatTbCurseState.Restore(new SavedTbCurse(3507,1,0,0),0,states,savePolicies,AbnormalStateSaveReason.Logoff);}
    catch(InvalidDataException){invalidSavedCurse=true;}
    bool unknownSavedCurse=false;
    try{_ = FlatTbCurseState.Restore(new SavedTbCurse(int.MaxValue,1,0,10),0,states,savePolicies,AbnormalStateSaveReason.Logoff);}
    catch(InvalidDataException){unknownSavedCurse=true;}
    Check(invalidSavedCurse && unknownSavedCurse,"invalid and unknown persisted curse records are rejected");
    CatalogCombatMap CurseTestMap(int mapId)
    {
        var map=new CatalogCombatMap(mapId,64,rt.Data.Mobs,rt.Data.Weapons,
            new MagicCheckNavigation(),(_,_,_)=>true,
            _=>new PlayerAttackRules(50,5,1000),_=>new PhysicalAttackProfile(60,3000,4000,4000),
            _=>throw new Exception("Unexpected physical impact"),
            (mob,weapon)=>new MobRuntimeRules(mob.Strength??0,weapon.Range,new(3,10,5),new(2,5),1),
            0,useDataAttackTiming:true,magicRoll:()=>0,
            playerMagicDefense:_=>new MagicalDefenseProfile(nativeBigFly.Level,1,0));
        if(mapId==903) map.Spawn(1,nativeBigFly.Name,new(0,0));
        return map;
    }
    CatalogCombatWorld CurseTestWorld()
    {
        var world=new CatalogCombatWorld(CurseTestMap);
        world.ConfigureTbCurses(states,savePolicies);
        world.Register(901);world.Register(902);world.Register(903);
        return world;
    }
    var curseWorld=CurseTestWorld();
    var curseStore=new JsonCombatCharacterStore(Path.Combine(temporary.FullName,"curse-save"));
    var curseSessions=new CombatCharacterSessions(curseWorld,curseStore);
    Check(curseSessions.Create(1,901,new(5,0),10000)==Outcome.Ok &&
        curseStore.Load(1)?.TbCurse is null && curseSessions.Connect(1,1)==Outcome.Ok &&
        curseWorld.Capture(curseWorld.RouteOf(1)!.Value).TbCurse is null,
        "legacy combat-v2 save without curse still connects");
    var resistanceItems=rt.Data.InventoryItems??throw new InvalidDataException("Missing original resistance items");
    var resistItem=Enumerable.Range(0,ushort.MaxValue).Select(i=>resistanceItems.Find((ushort)i))
        .FirstOrDefault(d=>d is not null&&PlainEquipmentLayout.CanWear(d)&&
            resistanceItems.GradeBonus(d.Id).Curse is >0 and <1000&&d.ItemClass!=38)
        ??throw new InvalidDataException("Missing native wearable curse resistance item");
    if(curseSessions.Create(3,901,new(5,0),10000)!=Outcome.Ok)
        throw new InvalidDataException("Missing resistance fixture");
    var resistSave=curseStore.Load(3)!;
    curseStore.Save(resistSave with {Inventory=new CharacterInventory(new[]{new CharacterItemCell(8,(ushort)resistItem.EquipCode,resistItem.Id,1)})});
    if(curseSessions.Connect(3,3)!=Outcome.Ok)throw new InvalidDataException("Resistance fixture admission failed");
    var resistanceRoute=curseWorld.RouteOf(3)!.Value;
    int nativeResistRate=resistanceItems.GradeBonus(resistItem.Id).Curse;
    Check(curseWorld.TryApplyResistibleTbCurse(resistanceRoute,resistibleCurse,0,()=>nativeResistRate-1,resistanceItems)?.Kind==TbCurseApplyKind.Resisted&&
        curseWorld.Capture(resistanceRoute).TbCurse is null&&
        curseWorld.TryApplyResistibleTbCurse(resistanceRoute,resistibleCurse,0,()=>nativeResistRate,resistanceItems)?.Kind==TbCurseApplyKind.Applied&&
        curseWorld.Capture(resistanceRoute).TbCurse is {TbDelta:-33},
        "trusted resistible application uses current worn original grade and strict native boundary");
    Check(curseSessions.Disconnect(resistanceRoute)==Outcome.Ok&&
        curseWorld.TryApplyResistibleTbCurse(resistanceRoute,resistibleCurse,0,()=>throw new Exception("Stale draw"),resistanceItems) is null,
        "stale resistance route cannot mutate or draw after disconnect");
    var curseRoute=curseWorld.RouteOf(1)!.Value;
    curseWorld.Tick(0);
    Check(curseWorld.TryApplyTbCurse(curseRoute,tbCurse,0)?.Kind==TbCurseApplyKind.Applied &&
        curseWorld.Capture(curseRoute).TbCurse is {TbDelta:-33,ExpiresAt:3010},
        "world owns authoritative timed curse by current character route");
    // Native slow must coexist with legacy curse in one registry.
    var playerSlow=genericSkills.Find(6020)!.Effects.Single();
    Check(curseWorld.TryApplyPlayerState(curseRoute,playerSlow,default,0,nativeDefaultDuration:true)&&
        curseWorld.Capture(curseRoute).AbnormalStates!.Count==2&&
        curseWorld.PlayerStateArgument(curseRoute.Identity,88)==playerSlow.Argument(88),
        "player curse and native slow coexist in the same generic registry");
    var slowSnapshot=curseWorld.Capture(curseRoute);
    Check(slowSnapshot.AbnormalStates!.Single(s=>s.Profile.StateId==playerSlow.StateId).ExpiresAt-slowSnapshot.StateClock==109,
        "native default duration reaches authoritative player state snapshot");

    // Real native haste and entangle rows, not skill-name-specific code.
    var nativeHaste=AbnormalEffectProfile.Resolve(states,"StaNorMSScroll",3,1000,true)
        ??throw new InvalidDataException("Missing native speed scroll profile");
    var nativeRoot=AbnormalEffectProfile.Resolve(states,"StaMarloneEntangle",1,1000,true)
        ??throw new InvalidDataException("Missing native entangle profile");
    Check(nativeHaste.IsBeneficial&&nativeHaste.Argument(20)==150&&!nativeRoot.IsBeneficial&&
        nativeRoot.SubState.Actions.Any(a=>a.Index==19&&a.Argument==0),
        "native haste and zero-argument entangle have distinct executable action semantics");
    var motionEffectWorld=CurseTestWorld();
    var motionEffectStore=new JsonCombatCharacterStore(Path.Combine(temporary.FullName,"movement-effects"));
    var motionEffectSessions=new CombatCharacterSessions(motionEffectWorld,motionEffectStore);
    if(motionEffectSessions.Create(1,901,new(5,0),100)!=Outcome.Ok||motionEffectSessions.Connect(1,1)!=Outcome.Ok)
        throw new InvalidDataException("Movement effect fixture admission failed");
    var motionEffectRoute=motionEffectWorld.RouteOf(1)!.Value;
    motionEffectWorld.Tick(0);
    Check(motionEffectWorld.TryApplyPlayerState(motionEffectRoute,nativeHaste,default,0,durationOverrideTenths:10)&&
        motionEffectWorld.MovementSpeed(motionEffectRoute)==new CharacterMovementSpeed(37,146)&&
        motionEffectWorld.TryApplyPlayerState(motionEffectRoute,playerSlow,default,0,durationOverrideTenths:20)&&
        motionEffectWorld.MovementSpeed(motionEffectRoute)==CharacterMovementSpeed.Normal,
        "native haste and slow add and subtract from the same authoritative movement rate");
    Check(motionEffectWorld.TryApplyPlayerState(motionEffectRoute,nativeRoot,default,0,durationOverrideTenths:5)&&
        motionEffectWorld.MovementRestricted(motionEffectRoute)&&
        !motionEffectWorld.CanBeginPlayerPath(motionEffectRoute,new(8,0))&&
        motionEffectWorld.MovementSpeed(motionEffectRoute)==CharacterMovementSpeed.Normal&&
        motionEffectWorld.Capture(motionEffectRoute).Position==new PursuitPoint(5,0),
        "entangle blocks movement without replacing speed fields or relocating player");
    motionEffectWorld.Tick(5);
    Check(!motionEffectWorld.MovementRestricted(motionEffectRoute)&&
        motionEffectWorld.CanBeginPlayerPath(motionEffectRoute,new(8,0))&&
        motionEffectWorld.MovementSpeed(motionEffectRoute)==CharacterMovementSpeed.Normal,
        "entangle expiry releases movement without clearing other active modifiers");
    motionEffectWorld.Tick(10);
    Check(motionEffectWorld.MovementSpeed(motionEffectRoute)==new CharacterMovementSpeed(28,107),
        "haste expiration leaves native slow active");
    motionEffectWorld.Tick(20);
    Check(motionEffectWorld.MovementSpeed(motionEffectRoute)==CharacterMovementSpeed.Normal&&
        !motionEffectWorld.AttackRestricted(motionEffectRoute),
        "slow expiration restores original movement without attack restriction");
    var nativeStun=AbnormalEffectProfile.Resolve(states,"StaBattleBlowStun",1,1000,true)
        ??throw new InvalidDataException("Missing native Battle Blow stun");
    Check(nativeStun.SubState.Type==21&&!nativeStun.IsBeneficial&&
        nativeStun.SubState.Actions.Any(a=>a.Index==25&&a.Argument==0)&&
        AbnormalEffectProfile.Resolve(states,"StaMesmerize",1,1000,true) is null,
        "ordinary stun is a flag pair; separate mesmerize lifecycle is not inferred");
    Check(motionEffectWorld.TryApplyPlayerState(motionEffectRoute,nativeStun,default,0,durationOverrideTenths:5)&&
        motionEffectWorld.MovementRestricted(motionEffectRoute)&&motionEffectWorld.AttackRestricted(motionEffectRoute)&&
        motionEffectWorld.Attack(motionEffectRoute,1,20).Outcome==Outcome.Blocked&&
        !motionEffectWorld.CanBeginPlayerPath(motionEffectRoute,new(8,0)),
        "original stun blocks attack and movement in the world before target resolution");
    motionEffectWorld.Tick(25);
    Check(!motionEffectWorld.AttackRestricted(motionEffectRoute)&&!motionEffectWorld.MovementRestricted(motionEffectRoute)&&
        motionEffectWorld.CanBeginPlayerPath(motionEffectRoute,new(8,0))&&
        motionEffectSessions.Disconnect(motionEffectRoute)==Outcome.Ok,
        "stun expiration releases both restrictions and preserves normal session lifecycle");
    // Editable in-memory copies of the original SHN rows. Exercise each native
    // actor independently of the particular skill or state name.
    var healParser=new ShnDataProvider(new ShnCrypto(),NullLogger<ShnDataProvider>.Instance);
    var healMain=(await healParser.ReadAsync(Path.Combine(dataDirectory,"AbState.shn"))).Single();
    foreach(var kind in new[]{29,41,66})
    {
        var healSub=(await healParser.ReadAsync(Path.Combine(dataDirectory,"SubAbState.shn"))).Single();
        var row=healSub.Rows.Single(r=>Equals(r["InxName"],playerSlow.SubState.Name)&&
            Convert.ToUInt32(r["Strength"])==playerSlow.Strength);
        row["Type"]=kind;row["KeepTime"]=2500u;
        foreach(string slot in new[]{"A","B","C","D"}){row["ActionIndex"+slot]=0;row["ActionArg"+slot]=0u;}
        row["ActionIndexA"]=26;row["ActionArgA"]=1000u;
        row["ActionIndexB"]=30;row["ActionArgB"]=30u;
        if(kind==29){row["ActionIndexC"]=82;row["ActionArgC"]=30u;row["ActionIndexD"]=47;row["ActionArgD"]=250u;}
        if(kind==66){row["ActionIndexC"]=82;row["ActionArgC"]=10u;}
        var healCatalog=AbnormalStateCatalog.FromTables(healMain,healSub);
        var heal=AbnormalEffectProfile.Resolve(healCatalog,playerSlow.Definition.Name,playerSlow.Strength,1000,true)
            ??throw new InvalidDataException("Missing supported recovery actor "+kind);
        var healWorld=new CatalogCombatWorld(CurseTestMap);
        healWorld.ConfigureTbCurses(healCatalog,savePolicies);healWorld.Register(901);
        var healStore=new JsonCombatCharacterStore(Path.Combine(temporary.FullName,"periodic-heal-"+kind));
        var healSessions=new CombatCharacterSessions(healWorld,healStore);
        if(healSessions.Create(1,901,new(5,0),100)!=Outcome.Ok)throw new InvalidDataException("Recovery fixture create");
        healStore.Save(healStore.Load(1)! with {Hp=80,Spirit=new CharacterSpirit(80,100)});
        if(healSessions.Connect(1,1)!=Outcome.Ok)throw new InvalidDataException("Recovery fixture connect");
        var healRoute=healWorld.RouteOf(1)!.Value;
        healWorld.Tick(0);
        if(!healWorld.TryApplyPlayerState(healRoute,heal,healRoute.Identity,0))
            throw new InvalidDataException("Recovery fixture state refused");
        var pulse=healWorld.Tick(1).Single().PlayerPeriodicHits.Single();
        var healed=healWorld.Capture(healRoute);
        var secondPulse=healWorld.Tick(11).Single().PlayerPeriodicHits;
        var expired=healWorld.Tick(25).Single().PlayerPeriodicHits;
        Check(AbnormalEffectProfile.Resolve(healCatalog,playerSlow.Definition.Name,playerSlow.Strength,1000) is null&&
            pulse.AppliedDamage==0&&pulse.RecoveredHp==(kind==41?0:20)&&pulse.RecoveredSp==(kind==29?0:20)&&
            healed.State.Hp==(kind==41?80:100)&&healed.Spirit?.Current==(kind==29?80:100)&&
            secondPulse.Count==0&&expired.Count==0&&healWorld.Capture(healRoute).AbnormalStates!.Count==0&&
            healSessions.Disconnect(healRoute)==Outcome.Ok&&healStore.Load(1)?.Hp==healed.State.Hp&&
            healStore.Load(1)?.Spirit==healed.Spirit,
            "native periodic recovery actor "+kind+" caps HP/SP, expires, persists and refuses mob-target interpretation");
    }
    // Action indices, not names/ranks: separate additive rate and flat layers.
    var layerActions=new AbnormalStateAction[]{new(39,200),new(39,100),new(119,7),
        new(3,10),new(4,150),new(5,11),new(6,160),new(13,12),new(46,170),
        new(15,13),new(16,180),new(10,14),new(11,190),new(8,15),new(9,200),
        new(73,4),new(86,5),new(90,6)};
    var statLayers=AbnormalParameterLayers.FromActions(layerActions);
    var primaryLayers=new[]{statLayers.Strength,statLayers.Constitution,statLayers.Dexterity,
        statLayers.Intelligence,statLayers.MentalPower};
    Check(primaryLayers.All(m=>m.Flat==7&&m.Rate==1300&&m.ApplyCluster(100,3,1)==140)&&
        statLayers.Wc==new AbnormalParameterModifier(10,150)&&
        statLayers.Ac==new AbnormalParameterModifier(7,160)&&
        statLayers.Ma==new AbnormalParameterModifier(12,170)&&
        statLayers.Mr==new AbnormalParameterModifier(8,180)&&
        statLayers.Th==new AbnormalParameterModifier(14,190)&&
        statLayers.Tb==new AbnormalParameterModifier(9,200),
        "native abnormal parameter layers add rates from 1000 and flats after rates for all eleven fields");
    var neutralAttack=new PhysicalAttackProfile(20,30,100,100){Dexterity=30,Aim=100};
    var neutralDefense=new PhysicalDefenseProfile(20,30,50){Dexterity=30,Evasion=100};
    var combatLayers=statLayers.ToCombatLayers();
    var buffAttack=neutralAttack with {Abnormal=combatLayers};
    var buffDefense=neutralDefense with {Abnormal=combatLayers};
    var neutralMagicAttack=new MagicalAttackProfile(20,30,100,100){Dexterity=30,Aim=100};
    var layerMagicDefense=new MagicalDefenseProfile(20,30,50){Dexterity=30,Evasion=100};
    Check(EmuZoneDamage.ResolvePhysical(buffAttack,neutralDefense,500)>
            EmuZoneDamage.ResolvePhysical(neutralAttack,neutralDefense,500)&&
        EmuZoneDamage.ResolvePhysical(neutralAttack,buffDefense,500)<
            EmuZoneDamage.ResolvePhysical(neutralAttack,neutralDefense,500)&&
        EmuZoneDamage.NormalAccuracyPermille(buffAttack,neutralDefense)>
            EmuZoneDamage.NormalAccuracyPermille(neutralAttack,neutralDefense)&&
        EmuZoneDamage.NormalAccuracyPermille(neutralAttack,buffDefense)<
            EmuZoneDamage.NormalAccuracyPermille(neutralAttack,neutralDefense),
        "native abnormal layers change physical damage, defence and accuracy in engagement accessors");
    Check(EmuZoneDamage.ResolveNormalMagic(neutralMagicAttack with {Abnormal=combatLayers},layerMagicDefense,0,500)>
        EmuZoneDamage.ResolveNormalMagic(neutralMagicAttack,layerMagicDefense,0,500)&&
        EmuZoneDamage.ResolveNormalMagic(neutralMagicAttack,layerMagicDefense with {Abnormal=combatLayers},0,500)<
        EmuZoneDamage.ResolveNormalMagic(neutralMagicAttack,layerMagicDefense,0,500)&&
        EmuZoneDamage.ResolvePhysicalSkill(buffAttack,neutralDefense,10,10,1000,1000,1000,0,500)>
        EmuZoneDamage.ResolvePhysicalSkill(neutralAttack,neutralDefense,10,10,1000,1000,1000,0,500)&&
        EmuZoneDamage.ResolveMagicSkill(20,30,100,100,20,30,50,10,10,1000,1000,1000,0,500,
            30,100,30,100,attackerAbnormal:combatLayers)>
        EmuZoneDamage.ResolveMagicSkill(20,30,100,100,20,30,50,10,10,1000,1000,1000,0,500,30,100,30,100),
        "native abnormal layers reach magical attack and defence and both skill accessors");
    var displayNatural=new CharacterClassStats(20,30,30,30,30,0,30,500,300,0);
    var displayGear=new CharacterEquipmentParameters(100,120,50,100,100,80,90,40,0,0);
    var displayNeutral=new CombatCharacterState(new CombatRoute(9,901,new TargetIdentity(9,1)),new PursuitPoint(0,0),default)
        {ClassStats=displayNatural,EquipmentParameters=displayGear};
    Check(ZoneMapLoadCodec.ProjectDisplayed(displayNeutral,displayGear).SequenceEqual(new[]{130,150,80,130,130,110,120,70})&&
        displayGear.ResourceMaximums(displayNatural,default)==(500,300)&&
        displayGear.ResourceMaximums(displayNatural,default,statLayers)==(580,380)&&
        displayGear.EffectiveClass(displayNatural,statLayers).Constitution==46&&
        default(CharacterEquipmentParameters).ResourceMaximums(displayNatural with {MaxHp=0,MaxSp=0},default)==(1,1),
        "native display uses engagement values and ordinary resource maxima count abnormal CON MEN only once");
    // Edit copies of original state tables, never the source data. The
    // native default actor applies 39/119 via ParameterEnchant, not a
    // skill-ID/name whitelist. Exercise both Logoff policy outcomes.
    var resourcePolicyTable=(await healParser.ReadAsync(Path.Combine(dataDirectory,"AbStateSaveTypeInfo.shn"))).Single();
    foreach(bool retainResourceState in new[]{true,false})
    {
        var resourceMain=(await healParser.ReadAsync(Path.Combine(dataDirectory,"AbState.shn"))).Single();
        var resourceSub=(await healParser.ReadAsync(Path.Combine(dataDirectory,"SubAbState.shn"))).Single();
        var resourceMainRow=resourceMain.Rows.Single(row=>Equals(row["InxName"],playerSlow.Definition.Name));
        var resourceSaveType=resourcePolicyTable.Rows.Select(row=>Convert.ToInt32(row["AbStateSaveType"]))
            .First(id=>savePolicies.Find(id) is {} policy&&policy.Logoff==retainResourceState);
        resourceMainRow["AbStateSaveType"]=resourceSaveType;
        resourceMainRow["Duplicate"]=0;
        var resourceRow=resourceSub.Rows.Single(row=>Equals(row["InxName"],playerSlow.SubState.Name)&&
            Convert.ToUInt32(row["Strength"])==playerSlow.Strength);
        resourceRow["Type"]=38;resourceRow["KeepTime"]=1000u;
        foreach(string slot in new[]{"A","B","C","D"}){resourceRow["ActionIndex"+slot]=0;resourceRow["ActionArg"+slot]=0u;}
        resourceRow["ActionIndexA"]=39;resourceRow["ActionArgA"]=300u;
        resourceRow["ActionIndexB"]=119;resourceRow["ActionArgB"]=7u;
        var resourceCatalog=AbnormalStateCatalog.FromTables(resourceMain,resourceSub);
        var resourceEffect=AbnormalEffectProfile.Resolve(resourceCatalog,playerSlow.Definition.Name,playerSlow.Strength,1000,true)
            ??throw new InvalidDataException("Missing native primary stat actor");
        CatalogCombatWorld MakeResourceWorld()
        {
            var owner=new CatalogCombatWorld(CurseTestMap);
            owner.ConfigureTbCurses(resourceCatalog,savePolicies);
            owner.ConfigureResourceParameters((_,_)=>displayNatural);
            owner.Register(901);return owner;
        }
        var resourceWorld=MakeResourceWorld();
        var resourceStore=new JsonCombatCharacterStore(Path.Combine(temporary.FullName,"resource-state-"+retainResourceState));
        var resourceSessions=new CombatCharacterSessions(resourceWorld,resourceStore);
        if(resourceSessions.Create(1,901,new(5,0),500,level:20)!=Outcome.Ok)
            throw new InvalidDataException("Resource fixture create");
        resourceStore.Save(resourceStore.Load(1)! with {Hp=400,Spirit=new CharacterSpirit(200,300)});
        if(resourceSessions.Connect(1,1)!=Outcome.Ok)throw new InvalidDataException("Resource fixture connect");
        var resourceRoute=resourceWorld.RouteOf(1)!.Value;resourceWorld.Tick(0);
        if(!resourceWorld.TryApplyPlayerState(resourceRoute,resourceEffect,resourceRoute.Identity,0))
            throw new InvalidDataException("Resource fixture application");
        var applied=resourceWorld.Capture(resourceRoute);
        if(!resourceWorld.TryApplyPlayerState(resourceRoute,resourceEffect,resourceRoute.Identity,0))
            throw new InvalidDataException("Resource fixture renewal");
        var renewed=resourceWorld.Capture(resourceRoute);
        if(resourceSessions.Disconnect(resourceRoute)!=Outcome.Ok)throw new InvalidDataException("Resource fixture disconnect");
        var persisted=resourceStore.Load(1)!;
        Check(applied.State.Hp==400&&applied.State.MaxHp==580&&applied.Spirit==new CharacterSpirit(200,380)&&
            applied.ResourceBonus==new AbnormalResourceBonus(80,80)&&renewed.State==applied.State&&
            renewed.Spirit==applied.Spirit&&persisted.ResourceBonus==applied.ResourceBonus&&
            persisted.AbnormalStates?.Count==(retainResourceState?1:0),
            "native primary buffs preserve current resources, renew without stacking and save temporary contribution "+retainResourceState);
        // Model a checkpoint taken after recovery to the effective maxima.
        resourceStore.Save(persisted with {Hp=580,Spirit=new CharacterSpirit(380,380)});
        var restarted=MakeResourceWorld();
        var restartedSessions=new CombatCharacterSessions(restarted,resourceStore);
        if(restartedSessions.Connect(1,2)!=Outcome.Ok)throw new InvalidDataException("Resource fixture restore");
        var restoredRoute=restarted.RouteOf(1)!.Value;
        var restored=restarted.Capture(restoredRoute);
        restarted.Tick(10);
        var expired=restarted.Capture(restoredRoute);
        Check(restored.State.MaxHp==(retainResourceState?580:500)&&restored.State.Hp==restored.State.MaxHp&&
            restored.Spirit==new CharacterSpirit(retainResourceState?380:300,retainResourceState?380:300)&&
            expired.State.MaxHp==500&&expired.State.Hp==500&&expired.Spirit==new CharacterSpirit(300,300)&&
            expired.ResourceBonus==default&&expired.AbnormalStates!.Count==0&&
            restartedSessions.Disconnect(restoredRoute)==Outcome.Ok&&resourceStore.Load(1)!.ResourceBonus==default,
            "native primary buff restore obeys Logoff, expiry clamps resources and clears temporary contribution "+retainResourceState);
    }
    var layerEngine=new AbnormalStateEngine();
    var layerFixture=playerSlow with {Definition=playerSlow.Definition with {Duplicate=0},
        SubState=playerSlow.SubState with {Actions=new AbnormalStateAction[]{new(39,200),new(119,7),default,default}}};
    Check(layerEngine.TryApply(layerFixture,default,0,durationOverrideTenths:10)&&
        layerEngine.ParameterLayersAt(0).Strength.ApplyCluster(100)==127&&
        layerEngine.TryApply(layerFixture,default,1,durationOverrideTenths:10)&&
        layerEngine.ParameterLayersAt(1).Strength.ApplyCluster(100)==127&&
        layerEngine.ParameterLayersAt(11)==default&&layerEngine.Advance(11).Count==0,
        "native parameter aggregate derives from active registry and removes expired or replaced contributions");
    var healPacket=ZoneAbnormalStateCodec.PeriodicHeal(1,55,100,2);
    Check(healPacket.Opcode==0x243C&&healPacket.Payload.Length==13&&
        BinaryPrimitives.ReadUInt32LittleEndian(healPacket.Payload.Span[2..])==100&&
        BinaryPrimitives.ReadUInt16LittleEndian(healPacket.Payload.Span[6..])==0,
        "native periodic HP recovery uses 243C with zero damage");

    curseWorld.Tick(10);
    Check(curseWorld.Transfer(curseRoute,902,1,new(5,0))==Outcome.Ok &&
        curseWorld.TryApplyTbCurse(curseRoute,tbCurse,0) is null &&
        curseWorld.Capture(curseWorld.RouteOf(1)!.Value).TbCurse is {TbDelta:-33,ExpiresAt:3010},
        "native link policy retains curse without accepting stale generation");
    var linkedCurseRoute=curseWorld.RouteOf(1)!.Value;
    Check(curseSessions.Disconnect(linkedCurseRoute)==Outcome.Ok &&
        curseStore.Load(1)?.TbCurse==new SavedTbCurse(3507,1,10,3000) && curseWorld.PlayerCount==0,
        "actual combat-v2 filesystem checkpoint preserves relative curse time");
    var restartedCurseWorld=CurseTestWorld();
    var restartedCurseSessions=new CombatCharacterSessions(restartedCurseWorld,curseStore);
    Check(restartedCurseSessions.Connect(1,2)==Outcome.Ok &&
        restartedCurseWorld.Capture(restartedCurseWorld.RouteOf(1)!.Value).TbCurse is
            {StartedAt:-10,ExpiresAt:3000,TbDelta:-33},
        "new world and session restore saved curse from original tables");
    restartedCurseWorld.Tick(3000);
    Check(restartedCurseWorld.Capture(restartedCurseWorld.RouteOf(1)!.Value).TbCurse is null &&
        restartedCurseSessions.Disconnect(restartedCurseWorld.RouteOf(1)!.Value)==Outcome.Ok &&
        curseStore.Load(1)?.TbCurse is null,
        "world expiry removes curse and next filesystem checkpoint is clean");
    var curseDeathWorld=CurseTestWorld();
    Check(curseDeathWorld.Join(2,903,3,new(5,0),1)==Outcome.Ok,
        "isolated death fixture joins original magical mob map");
    var curseDeathRoute=curseDeathWorld.RouteOf(2)!.Value;
    _=curseDeathWorld.TryApplyTbCurse(curseDeathRoute,tbCurse,0);
    curseDeathWorld.Tick(0);
    curseDeathWorld.Tick(6);
    Check(curseDeathWorld.Capture(curseDeathRoute).State.Hp==0 &&
        curseDeathWorld.Capture(curseDeathRoute).TbCurse is null,
        "death during authoritative mob impact clears type-one curse");
    var tbPhysicalAttack=new PhysicalAttackProfile(20,50,100,100){Aim=50};
    var tbPhysicalDefence=new PhysicalDefenseProfile(20,1,0){Evasion=100,FreeEvasion=7};
    var tbMagicalAttack=new MagicalAttackProfile(20,50,100,100){Aim=50};
    var tbMagicalDefence=new MagicalDefenseProfile(20,1,0){Evasion=100,FreeEvasion=7};
    var tbPhysicalCursed=tbPhysicalDefence with {AbnormalTbDelta=tbCurse.TbDelta};
    var tbMagicalCursed=tbMagicalDefence with {AbnormalTbDelta=tbCurse.TbDelta};
    double tbBefore=EmuZoneDamage.NormalAccuracyPermille(tbPhysicalAttack,tbPhysicalDefence);
    double tbAfter=EmuZoneDamage.NormalAccuracyPermille(tbPhysicalAttack,tbPhysicalCursed);
    int tbRoll=(int)Math.Ceiling(tbBefore);
    Check(tbBefore>=0 && tbRoll<999 && tbRoll<tbAfter &&
        EmuZoneDamage.ResolvePhysicalWithAccuracy(tbPhysicalAttack,tbPhysicalDefence,tbRoll,500)==0 &&
        EmuZoneDamage.ResolvePhysicalWithAccuracy(tbPhysicalAttack,tbPhysicalCursed,tbRoll,500)>0,
        "flat abnormal TB increases ordinary physical accuracy using the native modifier layer");
    Check(EmuZoneDamage.ResolveNormalMagic(tbMagicalAttack,tbMagicalDefence,tbRoll,500)==0 &&
        EmuZoneDamage.ResolveNormalMagic(tbMagicalAttack,tbMagicalCursed,tbRoll,500)>0,
        "ordinary magical hit uses the same cursed TB and unchanged free DEX");
    Check(EmuZoneDamage.ResolvePhysicalWithAccuracy(tbPhysicalAttack,tbPhysicalDefence,0,500)==
        EmuZoneDamage.ResolvePhysicalWithAccuracy(tbPhysicalAttack,tbPhysicalCursed,0,500) &&
        EmuZoneDamage.ResolveNormalMagic(tbMagicalAttack,tbMagicalDefence,0,500)==
        EmuZoneDamage.ResolveNormalMagic(tbMagicalAttack,tbMagicalCursed,0,500),
        "flat TB affects accuracy only, never landed physical or magical damage");
    Check(EmuZoneDamage.EffectiveEvasion(20,0,0,7,tbCurse.TbDelta)==8 &&
        EmuZoneDamage.EffectiveEvasion(20,0,100,7,0)-
        EmuZoneDamage.EffectiveEvasion(20,0,100,7,tbCurse.TbDelta)==33,
        "native accessor floors before free DEX and consumes a signed flat delta");
    var tbProjectionWorld=CurseTestWorld();
    Check(tbProjectionWorld.Join(7,901,7,new(5,0),10000)==Outcome.Ok &&
        tbProjectionWorld.CombatTbDelta(tbProjectionWorld.RouteOf(7)!.Value.Identity)==0,
        "uncursed character contributes a neutral abnormal TB layer");
    var tbProjectionRoute=tbProjectionWorld.RouteOf(7)!.Value;
    _=tbProjectionWorld.TryApplyTbCurse(tbProjectionRoute,tbCurse,0);
    Check(tbProjectionWorld.CombatTbDelta(tbProjectionRoute.Identity)==-33 &&
        tbProjectionWorld.Transfer(tbProjectionRoute,902,8,new(5,0))==Outcome.Ok &&
        tbProjectionWorld.CombatTbDelta(tbProjectionRoute.Identity)==0 &&
        tbProjectionWorld.CombatTbDelta(tbProjectionWorld.RouteOf(7)!.Value.Identity)==-33,
        "combat lookup follows the current generation across transfer");
    tbProjectionWorld.Tick(3010);
    Check(tbProjectionWorld.CombatTbDelta(tbProjectionWorld.RouteOf(7)!.Value.Identity)==0,
        "expired curse contributes zero at the next resolution");
    var nativeCurseSet=ZoneAbnormalStateCodec.Set(8000,125);
    var nativeCurseReset=ZoneAbnormalStateCodec.Reset(8000,125);
    Check(nativeCurseSet.Opcode==0x2427 && nativeCurseReset.Opcode==0x2428 &&
        nativeCurseSet.Payload.Span.SequenceEqual(new byte[]{0x40,0x1f,125,0,0,0}) &&
        nativeCurseReset.Payload.Span.SequenceEqual(nativeCurseSet.Payload.Span),
        "native abnormal state set/reset use packed handle and four-byte index");
    var nativeCurseInform=ZoneAbnormalStateCodec.Inform(125,301000,true);
    var nativeCurseLogin=ZoneAbnormalStateCodec.Inform(125,301000,false);
    Check(nativeCurseInform.Opcode==0x2429 && nativeCurseLogin.Opcode==0x242A &&
        nativeCurseInform.Payload.Span.SequenceEqual(new byte[]{125,0,0,0,0xc8,0x97,4,0}) &&
        nativeCurseLogin.Payload.Span.SequenceEqual(nativeCurseInform.Payload.Span),
        "native owner inform distinguishes fresh effect and restored state");
    var nativeCurseBrief=ZoneAbnormalStateCodec.Brief(8000,125,301000,1);
    Check(nativeCurseBrief.Opcode==0x1c18 && nativeCurseBrief.Payload.Span.SequenceEqual(
        new byte[]{0x40,0x1f,125,0,0,0,0xc8,0x97,4,0,1,0,0,0}),
        "native brief state packet carries handle index time and strength");
    Check(ZoneAbnormalStateCodec.RemainingMilliseconds(3010)==301000 &&
        ZoneAbnormalStateCodec.RemainingMilliseconds(1)==1000 &&
        ZoneAbnormalStateCodec.RemainingMilliseconds(11)==2000,
        "login remaining time follows native rounded-up seconds");
    var curseWire=new ZoneOwnedCurseProjection();
    var curseWireRoute=new CombatRoute(7,901,new TargetIdentity(8000,1));
    var curseWireState=new ActiveTbCurse(3507,125,1,-33,0,3010,1);
    Check(curseWire.Sync(curseWireRoute,null,0,true).Count==0 &&
        curseWire.Sync(curseWireRoute,curseWireState,3010).Select(p=>p.Opcode).SequenceEqual(new ushort[]{0x2429,0x1c18}) &&
        curseWire.Sync(curseWireRoute,curseWireState,3009).Count==0,
        "owner differential sends fresh curse once without per-tick spam");
    var curseWireRenewed=curseWireState with {StartedAt=10,ExpiresAt=3020};
    Check(curseWire.Sync(curseWireRoute,curseWireRenewed,3010).Select(p=>p.Opcode).SequenceEqual(new ushort[]{0x2429,0x1c18}) &&
        curseWire.Sync(curseWireRoute,null,0).Single().Opcode==0x2428 &&
        curseWire.Sync(curseWireRoute,null,0).Count==0,
        "owner renewal and expiration send exactly one update/reset");
    var curseWireNext=curseWireRoute with {MapId=902,Identity=new TargetIdentity(8000,2)};
    Check(curseWire.Sync(curseWireNext,curseWireState,2999,true).Select(p=>p.Opcode).SequenceEqual(new ushort[]{0x242A,0x1c18}) &&
        curseWire.Sync(curseWireNext,curseWireState,2998).Count==0,
        "owner reload restores remaining state without fresh effect animation");
    var tbNativeStats=rt.Data.ClassStats?.Find(1,1) ?? throw new Exception("Missing original class stats");
    var tbGear=new CharacterEquipmentParameters(0,0,0,0,100,0,0,0,0,0);
    var tbParamState=new CombatCharacterState(curseWireRoute,new PursuitPoint(5,0),default)
        {ClassStats=tbNativeStats,EquipmentParameters=tbGear,FreeEffects=new FreeStatEffects(0,0,0,0,0,7,0,0,0,0)};
    int uncursedWireTb=ZoneMapLoadCodec.ProjectEvasion(tbParamState,tbGear);
    var cursedParamState=tbParamState with {TbCurse=curseWireState};
    int cursedWireTb=ZoneMapLoadCodec.ProjectEvasion(cursedParamState,tbGear);
    Check(uncursedWireTb==tbNativeStats.Dexterity+100+7 && cursedWireTb==uncursedWireTb-33 &&
        ZoneMapLoadCodec.ProjectEvasion(cursedParamState,tbGear with {Evasion=0})==
        Math.Max(1,tbNativeStats.Dexterity-33)+7,
        "displayed TB follows native accessor and free DEX instead of gear alone");
    var tbWireRefresh=ZoneMapLoadCodec.EncodeEvasionRefresh(cursedWireTb);
    Check(tbWireRefresh.Opcode==0x1035 && tbWireRefresh.Payload.Length==6 &&
        tbWireRefresh.Payload.Span[0]==1 && tbWireRefresh.Payload.Span[1]==0x0a &&
        BinaryPrimitives.ReadInt32LittleEndian(tbWireRefresh.Payload.Span[2..])==cursedWireTb,
        "curse parameter update replaces only native TB flag with effective rating");
    var tbNewGear=tbGear with {Evasion=110};
    var tbGearRefresh=ZoneMapLoadCodec.EncodeEquipmentParameterChange(tbGear,tbNewGear,cursedParamState);
    Check(tbGearRefresh is not null && tbGearRefresh.Payload.Span[0]==1 &&
        tbGearRefresh.Payload.Span[1]==0x0a &&
        BinaryPrimitives.ReadInt32LittleEndian(tbGearRefresh.Payload.Span[2..])==cursedWireTb+10 &&
        ZoneMapLoadCodec.EncodeEquipmentParameterChange(tbGear,tbGear,cursedParamState) is null,
        "equipment changes cannot overwrite cursed TB with a plain item value");
    CatalogCombatWorld? bookImpactWorld=null;
    int bookProcDraws=0,bookProcRoll=9;
    var bookImpactTestWorld=new CatalogCombatWorld(mapId=> {
        var map=new CatalogCombatMap(mapId,64,rt.Data.Mobs,rt.Data.Weapons,
            new MagicCheckNavigation(),(_,_,_)=>true,
            _=>new PlayerAttackRules(50,5,1000),_=>new PhysicalAttackProfile(nativeBook.Level,1,1,1),
            _=>throw new Exception("Unexpected physical attack"),
            (mob,weapon)=>new MobRuntimeRules(mob.Strength??0,weapon.Range,new(3,10,5),new(2,5),1),
            0,useDataAttackTiming:true,magicRoll:()=>999,
            playerMagicDefense:_=>new MagicalDefenseProfile(nativeBook.Level,1,0){Evasion=100000},
            curseCatalog:states,curseImpact:(victim,profile,roll,now)=>
                bookImpactWorld!.ApplyMobTbCurse(victim,profile,roll,now),
            curseRoll:()=>{bookProcDraws++;return bookProcRoll;});
        map.Spawn(1,nativeBook.Name,new(0,0));
        return map;
    });
    bookImpactWorld=bookImpactTestWorld;
    bookImpactTestWorld.ConfigureTbCurses(states,savePolicies);
    bookImpactTestWorld.Register(904);
    Check(bookImpactTestWorld.Join(9,904,9,new(5,0),10000)==Outcome.Ok,
        "explicit curse-aware isolated map admits original book without stripping status");
    var bookImpactRoute=bookImpactTestWorld.RouteOf(9)!.Value;
    // Enter genuine retaliation rather than assuming this original mob auto-acquires.
    var provoke=bookImpactTestWorld.Attack(bookImpactRoute,1,0);
    if(provoke.Hit is not {AppliedDamage:>0,Killed:false})
        throw new InvalidOperationException($"Book fixture requires nonlethal initial hit: {provoke}");
    var bookLaunch=bookImpactTestWorld.Tick(0).Single().Mobs.Single().Result;
    var bookWaiting=bookImpactTestWorld.Tick(6).Single().Mobs.Single().Result;
    Check(bookLaunch.Event==MobStrikeEvent.Started && bookWaiting.Event==MobStrikeEvent.None && bookProcDraws==0 && bookImpactTestWorld.Capture(bookImpactRoute).TbCurse is null,
         $"no status RNG at launch or before authoritative impact (detect={nativeBook.Targeting.DetectCode}, launch={bookLaunch.Event}, wait={bookWaiting.Event}, draws={bookProcDraws})");
    var bookMiss=bookImpactTestWorld.Tick(7).Single().Mobs.Single().Result;
    Check(bookMiss.Event==MobStrikeEvent.Impact && bookMiss.AppliedDamage==0 &&
        bookProcDraws==1 && bookImpactTestWorld.Capture(bookImpactRoute).TbCurse is
            {StateIndex:125,StartedAt:7,ExpiresAt:3017,TbDelta:-33},
         $"native post-swing roll also triggers on a resolved miss (event={bookMiss.Event}, damage={bookMiss.AppliedDamage}, draws={bookProcDraws}, state={bookImpactTestWorld.Capture(bookImpactRoute).TbCurse})");
    bookProcRoll=10;
    bookImpactTestWorld.Tick(25);
    bookImpactTestWorld.Tick(32);
    Check(bookProcDraws==2 && bookImpactTestWorld.Capture(bookImpactRoute).TbCurse is {ExpiresAt:3017},
        "failed post-impact roll does not extend curse");
    bookProcRoll=0;
    bookImpactTestWorld.Tick(50);
    bookImpactTestWorld.Tick(57);
    Check(bookProcDraws==3 && bookImpactTestWorld.Capture(bookImpactRoute).TbCurse is
        {StartedAt:57,ExpiresAt:3067,TbDelta:-33},
        "successful later impact renews the same nonstacking state");
    Check(rt.Data.InventoryItems?.EquipmentRules is {ProfileCount:34} equipRules&&
        equipRules.Profile(250)==21&&equipRules.Flag(22,10)==2&&equipRules.Flag(19,10)==1,
        "assembled host loads original server equipment matrix and item join");
    var nativeEffects=rt.Data.InventoryItems?.UseEffects ??
        throw new InvalidOperationException("Missing native item use effects in assembled host");
    Check(nativeEffects.Count==240 && nativeEffects.DirectRecoveryCount==51 &&
        nativeEffects.Find("BestLowHpPotion")?.DirectRecovery==new ItemDirectRecovery(250,0) &&
        nativeEffects.Find("BestLowSpPotion")?.DirectRecovery==new ItemDirectRecovery(0,230) &&
        rt.Data.InventoryItems?.FindByIndex("BestLowHpPotion")?.ItemUseSkill=="UsePotion" &&
        rt.Data.InventoryItems?.FindByIndex("BestLowSpPotion")?.ItemUseSkill=="UsePotion",
        "assembled host loads original consumable effects and potion timing references");
    var realStoneRow=rt.Data.ClassStats?.Find(1,1) ?? throw new InvalidOperationException("Missing native fighter row");
    Check(realStoneRow.HpStone==new SoulStoneDefinition(36,15,3) &&
        realStoneRow.SpStone==new SoulStoneDefinition(8,7,1) &&
        ZoneSoulStoneCodec.Menu(realStoneRow.HpStone!,realStoneRow.SpStone!).Payload.Length==24,
        "assembled host resolves original stone recovery, limits and prices independently from item inventory");
    var nativeJulia=rt.Data.Npcs.Npcs.Single(n=>n.Map=="RouN"&&n.MobName=="RouSoulMctJulia");
    Check(NpcMerchantCatalog.IsSoulStoneMerchant(nativeJulia) &&
        !NpcMerchantCatalog.IsOrdinaryTradeMerchant(nativeJulia) &&
        ZoneSoulStoneCodec.PurchaseSuccess(true,15).Opcode==0x5003 &&
        ZoneSoulStoneCodec.PurchaseSuccess(false,7).Payload.Span.SequenceEqual(new byte[]{7,0}),
        "assembled host distinguishes soulstone merchant and native total-count acknowledgements");
    Check(two.Portals?.CanUseSoulStones?.Invoke(two.MapId)==true &&
        two.Portals.CanUseSoulStones?.Invoke(int.MaxValue)==false &&
        ZoneSoulStoneCodec.UseSuccess(true).Opcode==0x5008 &&
        ZoneSoulStoneCodec.SomeoneUse(false,8000).Payload.Span.SequenceEqual(new byte[]{0x40,0x1F}),
        "assembled host uses original field stone permission and native use commands");
    var nativePotionTiming=rt.Roster.PotionUseTiming;
    Check(nativePotionTiming is not null && rt.Roster.ScrollUseTiming is { } nativeScrollTiming &&
        nativePotionTiming.Id!=nativeScrollTiming.Id && nativePotionTiming.CastTimeMs>=0 &&
        nativePotionTiming.CooldownMs>=0,"assembled host resolves original potion timing independently");
    var skillMerchants = rt.Data.Npcs.Npcs.Where(NpcMerchantCatalog.IsSkillMerchant)
        .Select(n => n.MobName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    Check(skillMerchants.Length==14 && two.Portals?.Merchants is { } allMerchants &&
        skillMerchants.All(name=>allMerchants.Find(name) is not null),
        "assembled two-map host loads all 14 original skill merchant lists including high tabs");
    var tableMerchants=rt.Data.Npcs.Npcs.Where(n=>NpcMerchantCatalog.TableMenuOpcode(n).HasValue)
        .Select(n=>n.MobName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    Check(tableMerchants.Length==54 && two.Portals?.Merchants is { } ordinaryMerchants &&
        tableMerchants.All(name=>ordinaryMerchants.Find(name) is not null),
        "assembled host loads all 54 original ordinary table merchants");
    var originalSmith=rt.Data.Npcs.Npcs.Single(n=>n.Map=="RouN"&&n.MobName=="RouSmithJames");
    var originalItemVendor=rt.Data.Npcs.Npcs.Single(n=>n.Map=="RouN"&&n.MobName=="RouItemMctPey");
    Check(NpcMerchantCatalog.IsOrdinaryTradeMerchant(originalSmith) && NpcMerchantCatalog.IsOrdinaryTradeMerchant(originalItemVendor) &&
        rt.Data.InventoryItems?.Find(250) is { } originalSword && PlainMerchantItem.CanBuy(originalSword,1) &&
        rt.Data.InventoryItems.CanNpcSell(originalSword.Id) && two.Portals?.Merchants?.Offers(originalSmith.MobName,originalSword.Id)==true,
        "assembled ordinary trade authority uses original smith offer, plain attributes and prices");
    var hednisTab=two.Portals?.Merchants?.Find("HednisSkillGrunt")?.Where(o=>o.Tab==8).ToArray();
    Check(hednisTab is {Length:34} &&
        hednisTab[0] is {Position:0,IndexName:"BenTear03"} &&
        hednisTab[^1] is {Position:66,IndexName:"ResistPoison01"} &&
        hednisTab.All(o=>o.IndexName!="Mining"),
        "original HednisSkillGrunt Tab08 selects Joker skills, not shadowed alchemy block");
    int forest = two.ForestMapId ?? throw new Exception("Missing forest");
    var adjacentNames=new[]{"RouCos02","EchoCave"};
    Check(rt.World.LoadedCount==0 && two.Portals is not null &&
          rt.Settings.ResolveMapId("RouCos01")==forest && rt.Settings.ResolveZonePort(forest)==9011,
          "executable preparation registers real forest lazily on the same Zone");
    var dataMaps=rt.Data.Fields.Ordinary.Where(f=>
        File.Exists(Path.Combine(dataDirectory,"BlockInfo",f.ClientMap+".shbd"))&&
        File.Exists(Path.Combine(dataDirectory,"MobRegen",f.ClientMap+".txt")))
        .Select(f=>f.ClientMap).ToHashSet(StringComparer.OrdinalIgnoreCase);
    Check(two.PreparedMaps.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(dataMaps) &&
        rt.World.RegisteredCount==dataMaps.Count &&
        adjacentNames.All(n=>rt.Settings.ResolveMapId(n) is int mid &&
            rt.Settings.ResolveZonePort(mid)==9011 && !rt.World.IsLoaded(mid)),
        "original additional fields are registered by data dependency, not eagerly loaded");
    var restricted=await RouNPreparation.LoadAsync(dataDirectory,Path.Combine(temporary.FullName,"restricted-maps"),
        9110,9011,includeForest:true,includeAdjacent:true,mapSelection:"RouN,EchoCave");
    Check(restricted.PreparedMaps.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(new[]{"RouN","EchoCave"}) &&
        restricted.Runtime.World.RegisteredCount==2 && restricted.Runtime.World.LoadedCount==0,
        "explicit map subset respects operator choices without loading population");
    // Overlay one untouched original map on a private copy; keep the existing
    // four-map topology fixture intact for its independently pinned assertions.
    var extendedData=Path.Combine(temporary.FullName,"fifth-map-data");
    foreach(var filename in Directory.EnumerateFiles(dataDirectory,"*",SearchOption.AllDirectories))
    {
        var copy=Path.Combine(extendedData,Path.GetRelativePath(dataDirectory,filename));
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        File.Copy(filename,copy);
    }
    var extraRoot=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dataDirectory))!,"na2016-extra-map");
    foreach(string file in new[]{"MobRegen/RouCos03.txt","BlockInfo/RouCos03.shbd"})
        File.Copy(Path.Combine(extraRoot,file),Path.Combine(extendedData,file),overwrite:true);
    var extended=await RouNPreparation.LoadAsync(extendedData,Path.Combine(temporary.FullName,"fifth-map-save"),
        9110,9011,includeForest:true,includeAdjacent:true);
    int fifth=extended.Runtime.Settings.ResolveMapId("RouCos03") ??
        throw new InvalidOperationException("The fifth native field was not registered");
    bool lazyBeforeWarmup=!extended.Runtime.World.IsLoaded(fifth);
    extended.Runtime.World.PrepareRegisteredMaps();
    Check(extended.Runtime.Settings.ResolveZonePort(fifth)==9011 &&
        extended.Runtime.World.RegisteredCount==rt.World.RegisteredCount+1 &&
        lazyBeforeWarmup && extended.Runtime.World.IsLoaded(fifth) &&
        extended.PlacementReports.ContainsKey(fifth),
        "a fifth original map outside the historical profile registers and warms from data alone");
    Check(two.Portals?.RevivePoint?.Invoke(two.MapId)==(two.MapId,new PursuitPoint(4700,5748)) &&
          two.Portals?.RevivePoint?.Invoke(forest)==(forest,new PursuitPoint(8839,13139)),
          "original FieldList regeneration points are used by both registered maps");
    var gate = rt.Data.Npcs.Gates.Single(g=>g.Npc.Map=="RouN" && g.Npc.Argument=="GateRou2");
    var backGate = rt.Data.Npcs.Gates.Single(g=>g.Npc.Map=="RouCos01" && g.Npc.Argument=="GateRouCos011");
    var kit = rt.Data.Characters.Find(1)!;
    var start = rt.Data.Characters.Defaults.Find(1)!;
    var policy = rt.Data.CreationPolicy;
    var look = new CharacterAppearance(0,1,1,policy.FreeHair[0],policy.FreeColors[0],policy.FreeFaces[0]);
    string name = Enumerable.Range(1,100).Select(i=>"LabHero"+i).First(policy.AllowsName);
    int id = rt.Roster.AllocateCharacterId();
    Check(rt.Roster.Create(800,1,0,id,name,two.MapId,gate.Npc.Position,start.Hp,look,kit,0)==Outcome.Ok &&
          rt.Roster.Connect(800,1,0,1,out _)==Outcome.Ok && two.PlacementReports[two.MapId].Spawned==0,
          "assembled town accepts actual starting stats and kit at original gate");
    var townRoute = rt.World.RouteOf(id)!.Value;
    rt.World.Tick(0);
    // Actual NA2016 UseScroll data, same session/codec as an admitted
    // player. An isolated account keeps the portal/loot fixtures unchanged.
    const long buffAccount=9821;
    int buffId=rt.Roster.AllocateCharacterId();
    var buffCatalog=rt.Data.InventoryItems!;
    var lowSpeedScroll=buffCatalog.FindByIndex("BestLowMSScroll")!;
    var highSpeedScroll=buffCatalog.FindByIndex("NorMSScroll")!;
    Check(lowSpeedScroll.Id==3754&&highSpeedScroll.Id==3750&&
        lowSpeedScroll.ItemUseSkill=="UseScroll"&&rt.Roster.BuffScrollUseTiming is {Id:29205,CastTimeMs:0,CooldownMs:3000}&&
        buffCatalog.UseEffects?.Find(lowSpeedScroll.IndexName)?.A==new ItemUseEffectSlot(NativeItemUseEffect.Abstate,1),
        "native speed scroll effect strength and distinct UseScroll timing");
    if(rt.Roster.Create(buffAccount,1,0,buffId,"BuffRunner",two.MapId,gate.Npc.Position,start.Hp,look,kit,0)!=Outcome.Ok)
        throw new InvalidDataException("Buff fixture create failed");
    var buffTickets=new WorldTransferStore();
    var buffManager=new WorldSessions(buffTickets,rt.Roster,1);
    var buffSession=buffManager.Open(buffTickets.Issue(new WorldTransferIdentity(buffAccount,"bufffixture",1)),"bufffixture")!;
    if(buffSession.Select(0,out var buffRouteValue)!=Outcome.Ok||buffRouteValue is null)
        throw new InvalidDataException("Buff fixture admission failed");
    var buffRoute=buffRouteValue.Value;
    _=buffSession.PrepareZoneLoadAck();
    if(!buffSession.MarkZoneLoadSent(buffRoute)||!buffSession.CompleteZoneLoad(new FiestaPacket(0x1803,Array.Empty<byte>())))
        throw new InvalidDataException("Buff fixture map load failed");
    if(rt.Roster.GrantLaboratoryItem(buffAccount,1,buffRoute,lowSpeedScroll.Id,2,buffCatalog,48)!=Outcome.Ok||
        rt.Roster.GrantLaboratoryItem(buffAccount,1,buffRoute,highSpeedScroll.Id,1,buffCatalog,48)!=Outcome.Ok)
        throw new InvalidDataException("Buff fixture inventory failed");
    var lowCell=rt.Roster.CaptureOwnedInventory(buffAccount,1,buffRoute)!.Cells.Single(c=>c.Box==9&&c.ItemId==lowSpeedScroll.Id);
    var highCell=rt.Roster.CaptureOwnedInventory(buffAccount,1,buffRoute)!.Cells.Single(c=>c.Box==9&&c.ItemId==highSpeedScroll.Id);
    var buffSettings=new ZoneInventorySettings(rt.Settings.Attributes,buffCatalog);
    FiestaPacket UseBuff(ushort slot)=>new(0x3015,new[]{checked((byte)slot),(byte)9});
    Check(buffSession.TryHandleSkillScrollUse(UseBuff(highCell.Slot),buffSettings,0,out var deniedBuff)&&
        deniedBuff.Count==1&&BinaryPrimitives.ReadUInt16LittleEndian(deniedBuff[0].Payload.Span)==0x708,
        "higher native scroll level is enforced before consuming");
    Check(buffSession.TryHandleSkillScrollUse(UseBuff(lowCell.Slot),buffSettings,0,out var reservedBuff)&&reservedBuff.Count==0&&
        rt.World.MovementSpeed(buffRoute)==CharacterMovementSpeed.Normal&&
        rt.Roster.CaptureOwnedInventory(buffAccount,1,buffRoute)!.Cells.Single(c=>c.Box==9&&c.Slot==lowCell.Slot).Lot==2,
        "item request reserves use without granting buff or consuming a lot");
    var buffResult=buffSession.TickSkillScroll(buffSettings,0);
    Check(buffResult.Any(p=>p.Opcode==0x301A)&&buffResult.Any(p=>p.Opcode==0x3016&&
        BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span)==0x700)&&
        rt.World.MovementSpeed(buffRoute)==CharacterMovementSpeed.Normal.WithRate(1050)&&
        rt.Roster.CaptureOwnedInventory(buffAccount,1,buffRoute)!.Cells.Single(c=>c.Box==9&&c.Slot==lowCell.Slot).Lot==1,
        "real item-use packet commits one native scroll lot and the actual movement rate");
    var buffSave=new JsonCombatCharacterStore(Path.Combine(temporary.FullName,"two-map")).Load(buffId)
        ??throw new InvalidDataException("Missing committed buff snapshot");
    Check(buffSave.Inventory!.Cells.Single(c=>c.Box==9&&c.Slot==lowCell.Slot).Lot==1&&
        buffSave.AbnormalStates?.Any(s=>s.StateId==states.Find("StaBestLowMSScroll")!.Id)==true&&
        buffSave.SkillCooldowns?.GetValueOrDefault(29205)==30,
        "inventory, abnormal state and native cooldown are saved in one transaction");
    Check(buffSession.TryHandleSkillScrollUse(UseBuff(lowCell.Slot),buffSettings,0,out var repeatBuff)&&
        repeatBuff.Count==1&&BinaryPrimitives.ReadUInt16LittleEndian(repeatBuff[0].Payload.Span)==0x70D&&
        buffSession.TickSkillScroll(buffSettings,0).Count==0&&buffSession.Close()==Outcome.Ok,
        "repeat during native cooldown consumes no further lot");
    Check(rt.Roster.Connect(buffAccount,1,0,85,out var restoredBuff)==Outcome.Ok&&restoredBuff is {} restoredBuffRoute&&
        rt.World.MovementSpeed(restoredBuffRoute)==CharacterMovementSpeed.Normal.WithRate(1050)&&
        rt.Roster.CheckOwnedTableConsumable(buffAccount,1,restoredBuffRoute,lowCell.Slot,buffCatalog,0,out _)==0x70D&&
        rt.Roster.Disconnect(buffAccount,1,restoredBuffRoute)==Outcome.Ok,
        "scroll movement rate and cooldown survive reconnect with consumed lot preserved");
    // Native HolySpirit03 shares its numeric ID with an active skill. Exercise the
    // normal use-item pipeline and its persisted entitlements, not a test-only grant.
    const long passiveOwner=9831;
    var holy=rt.Data.Skills.PassiveScroll("HolySpirit03")??throw new InvalidDataException("Missing original passive");
    var holyItem=buffCatalog.FindByIndex(holy.IndexName)??throw new InvalidDataException("Missing original passive scroll");
    var holyFirst=rt.Data.Skills.PassiveScroll("HolySpirit01")!.Id;
    var holySecond=rt.Data.Skills.PassiveScroll("HolySpirit02")!.Id;
    var clericKit=rt.Data.Characters.Find(6)!;
    byte holyClass=7, holyLevel=checked((byte)holy.DemandLevel);
    var holyKit=clericKit with {Class=holyClass,Items=clericKit.Items.Select(i=>i with {Class=holyClass}).ToArray()};
    var holyStats=rt.Data.ClassStats!.Find(holyClass,holyLevel)!;
    var holyStore=new JsonCombatCharacterStore(Path.Combine(temporary.FullName,"two-map"));
    var holyCharacter=rt.Roster.AllocateCharacterId();
    if(rt.Roster.Create(passiveOwner,1,0,holyCharacter,"HolyLearner",two.MapId,gate.Npc.Position,holyStats.MaxHp,
        look with {Class=holyClass},holyKit,2)!=Outcome.Ok)
        throw new InvalidDataException("Native passive scroll fixture creation failed");
    var holySave=holyStore.Load(holyCharacter)!;
    holyStore.Save(holySave with {Level=holyLevel,Experience=rt.Data.Experience!.At(holyLevel).PreviousExperience,
        LearnedSkills=new[]{holy.Id},LearnedPassiveSkills=new[]{holyFirst,holySecond},
        Hp=holyStats.MaxHp,MaxHp=holyStats.MaxHp,Spirit=new CharacterSpirit(2,holyStats.MaxSp)});
    var holyTickets=new WorldTransferStore();
    var holyManager=new WorldSessions(holyTickets,rt.Roster,1);
    var holySession=holyManager.Open(holyTickets.Issue(new WorldTransferIdentity(passiveOwner,"holyfixture",1)),"holyfixture")!;
    if(holySession.Select(0,out var holyRouteValue)!=Outcome.Ok||holyRouteValue is not {} holyRoute)
        throw new InvalidDataException("Native passive scroll fixture admission failed");
    _=holySession.PrepareZoneLoadAck();
    if(!holySession.MarkZoneLoadSent(holyRoute)||!holySession.CompleteZoneLoad(new FiestaPacket(0x1803,Array.Empty<byte>())))
        throw new InvalidDataException("Native passive scroll fixture map load failed");
    if(rt.Roster.GrantLaboratoryItem(passiveOwner,1,holyRoute,holyItem.Id,1,buffCatalog,48)!=Outcome.Ok)
        throw new InvalidDataException("Native passive scroll fixture inventory failed");
    var holyCell=rt.Roster.CaptureOwnedInventory(passiveOwner,1,holyRoute)!.Cells.Single(c=>c.ItemId==holyItem.Id);
    var priorHoly=rt.Roster.CaptureOwned(passiveOwner,1,holyRoute)!.Value.Spirit!.Value;
    if(!holySession.TryHandleSkillScrollUse(new FiestaPacket(0x3015,new[]{checked((byte)holyCell.Slot),(byte)9}),
        buffSettings,0,out var reservedHoly)||reservedHoly.Count!=0)
        throw new InvalidDataException("Native passive scroll use request refused " +
            string.Join(",",reservedHoly.Select(p=>Convert.ToHexString(p.Payload.Span))));
    var holyPackets=holySession.TickSkillScroll(buffSettings,rt.Roster.ScrollUseTiming!.CastTimeMs/100);
    var committedHoly=holyStore.Load(holyCharacter)!;
    Check(holyPackets.Any(p=>p.Opcode==0x4804&&p.Payload.Length==3&&p.Payload.Span[2]==1&&
            BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span)==holy.Id)&&
        holyPackets.Any(p=>p.Opcode==0x1035)&&committedHoly.LearnedSkills!.SequenceEqual(new[]{holy.Id})&&
        committedHoly.LearnedPassiveSkills!.SequenceEqual(new[]{holyFirst,holySecond,holy.Id})&&
        committedHoly.Spirit is {} liveHoly&&liveHoly.Maximum==priorHoly.Maximum+45&&liveHoly.Current==priorHoly.Current&&
        committedHoly.Inventory!.Cells.All(c=>c.ItemId!=holyItem.Id)&&holySession.Close()==Outcome.Ok,
        "original passive scroll saves both entitlements of a colliding ID, consumes one lot and refreshes stats without refill");
    const long masteryOwner=9832;
    var masteryRank=rt.Data.Skills.PassiveScroll("OHSwdMastery01")!.Id;
    var masteryKit=rt.Data.Characters.Find(1)!;
    var masteryId=rt.Roster.AllocateCharacterId();
    var masteryStats=rt.Data.ClassStats!.Find(1,20)!;
    if(rt.Roster.Create(masteryOwner,1,0,masteryId,"ArmedMastery",two.MapId,gate.Npc.Position,masteryStats.MaxHp,
        look with {Class=1},masteryKit,2)!=Outcome.Ok)
        throw new InvalidDataException("Mastery fixture creation failed");
    var masterySave=holyStore.Load(masteryId)!;
    holyStore.Save(masterySave with {Level=20,Experience=rt.Data.Experience!.At(20).PreviousExperience,
        LearnedPassiveSkills=new[]{masteryRank}});
    var masteryTickets=new WorldTransferStore();
    var masteryManager=new WorldSessions(masteryTickets,rt.Roster,1);
    var masterySession=masteryManager.Open(masteryTickets.Issue(new WorldTransferIdentity(masteryOwner,"masteryfixture",1)),"masteryfixture")!;
    if(masterySession.Select(0,out var masteryRouteMaybe)!=Outcome.Ok||masteryRouteMaybe is not {} masteryRoute)
        throw new InvalidDataException("Mastery fixture admission failed");
    _=masterySession.PrepareZoneLoadAck();
    if(!masterySession.MarkZoneLoadSent(masteryRoute)||!masterySession.CompleteZoneLoad(new FiestaPacket(0x1803,Array.Empty<byte>())))
        throw new InvalidDataException("Mastery fixture map load failed");
    var masteryState=rt.Roster.CaptureOwnedParameters(masteryOwner,1,masteryRoute)!.Value;
    var masteryGear=masteryState.EquipmentParameters!.Value;
    int masteredWc=ZoneMapLoadCodec.ProjectDisplayed(masteryState,masteryGear)[0];
    int rawWc=ZoneMapLoadCodec.ProjectDisplayed(masteryState,masteryGear with {WeaponMastery=default})[0];
    int ReadWc(IReadOnlyList<FiestaPacket> packets)
    {
        var b=packets.Single(p=>p.Opcode==0x1035).Payload.Span;
        for(int i=1;i<b.Length;i+=5)
            if(b[i]==6)return BinaryPrimitives.ReadInt32LittleEndian(b[(i+1)..]);
        throw new InvalidDataException("Mastery update did not include WC");
    }
    Check(masteryGear.WeaponMastery.PhysicalFlat==3&&masteredWc==rawWc+3&&
        masterySession.TryHandleInventoryCommand(new FiestaPacket(0x3012,new byte[]{12,20}),buffSettings,out var unarm)&&
        rt.Roster.CaptureOwnedParameters(masteryOwner,1,masteryRoute) is {} unarmed&&unarmed.EquipmentParameters is {} unarmedGear&&
        unarmedGear.WeaponMastery==default&&ReadWc(unarm)==ZoneMapLoadCodec.ProjectDisplayed(unarmed,unarmedGear)[0]&&
        masterySession.TryHandleInventoryCommand(new FiestaPacket(0x300F,new byte[]{20}),buffSettings,out var rearm)&&
        ReadWc(rearm)==masteredWc&&masterySession.Close()==Outcome.Ok,
        "actual equip and unequip handlers remove and restore native mastery in WC parameter update");
    var prompt = rt.Roster.BeginOwnedPortal(800,1,townRoute,gate.Npc.RowId,two.Portals!.Access);
    Check(prompt.Outcome==Outcome.Ok && rt.Roster.ConfirmOwnedPortal(800,1,townRoute,
          prompt.Prompt!.Value.Id,true,two.Portals.Access,out _)==Outcome.Ok,
          "assembled gate uses original portal and authoritative access");
    var forestRoute = rt.World.RouteOf(id)!.Value;
    Check(forestRoute.MapId==forest && rt.World.Capture(forestRoute).Position==gate.Link.Arrival &&
          two.PlacementReports[forest].Spawned>=660 && two.PlacementReports[forest].Failures.Count==0,
          "actual forest retains at least the 660 supported original monsters");
    var mobs = rt.Roster.CaptureOwnedVisibleMobs(800,1,forestRoute,10000)!;
    Check(mobs.Count>0 && rt.Roster.CombatLoadout(forestRoute.Identity) is { } loadout &&
          loadout.Stats.Level==1 && loadout.Inventory.Cells.Any(c=>c.ItemId==kit.WeaponId && c.Box==8) &&
          rt.Data.InventoryItems!.Find(kit.WeaponId) is {MinPhysical:>=0,MaxPhysical:>=0},
          "visible monsters and current original class/weapon profile are available");
    Check(rt.Roster.ChangeOwnedFreeStat(800,1,forestRoute,0,false)==0 &&
          rt.Roster.CombatLoadout(forestRoute.Identity) is {FreeEffects:{Wc:1}} &&
          rt.Roster.CaptureOwned(800,1,forestRoute) is {FreeStats:{Strength:1}},
          "production combat callback receives persisted free STR effect from original table");
    Check(rt.Roster.Disconnect(800,1,forestRoute)==Outcome.Ok && rt.World.PlayerCount==0 &&
          rt.Roster.SavedCharacter(800,1,0) is {FreeStats:{Strength:1}} forestSave && forestSave.MapId==forest,
          "actual destination and original inventory persist");
    Check(rt.Roster.Connect(800,1,0,2,out var reentered)==Outcome.Ok &&
          reentered!.Value.MapId==forest && rt.Roster.CombatLoadout(reentered.Value.Identity) is {FreeEffects:{Wc:1}} &&
          rt.Roster.Disconnect(800,1,reentered.Value)==Outcome.Ok,
          "reconnection can restore a character in the populated map");
    var adjacentSource=new FieldPopulationSource(Path.Combine(dataDirectory,"MobRegen"),
        rt.Data.Fields,rt.Data.Mobs,rt.Data.Weapons);
    var flowerPlan=adjacentSource.LoadPlan(rt.Settings.ResolveMapId("RouCos02")!.Value);
    var flowerRows=flowerPlan.Entries.Where(e=>e.MobIndex=="FLOWER1" &&
        (e.RegenIndex=="Waypoint01"||e.RegenIndex=="Waypoint02")).ToArray();
    Check(flowerRows.Length==2 && flowerRows.All(e=>e.MobNum==3 && e.RegStandard==180 && e.RegMin==10 && e.RegMax==80) &&
        flowerPlan.Exclusions.Where(e=>e.MobName=="FLOWER1" &&
            (e.Group=="Waypoint01"||e.Group=="Waypoint02") &&
            e.Reason.Contains("standard outside declared min/max")).Sum(e=>e.Count)==6 &&
        flowerPlan.Slots.Count+flowerPlan.Exclusions.Sum(e=>e.Count)==flowerPlan.DeclaredPopulation,
        "original non-combat flower rows retain native timing and six explicitly excluded resource slots");
    // Each extra field uses the real directed link and exact server arrival.
    // Test-owned starting positions at original gates isolate loading from walking.
    foreach(var adjacentName in adjacentNames)
    {
        int adjacentId=rt.Settings.ResolveMapId(adjacentName) ?? throw new Exception("Missing adjacent map");
        var outbound=rt.Data.Npcs.Gates.Single(g=>g.Npc.Map=="RouCos01"&&g.Link.ServerMap==adjacentName);
        long ownerId=adjacentName=="RouCos02"?880:881;
        int adjacentCharacter=rt.Roster.AllocateCharacterId();
        if(rt.Roster.Create(ownerId,1,0,adjacentCharacter,"GateHero"+ownerId,forest,outbound.Npc.Position,start.Hp,look,kit,0)!=Outcome.Ok ||
            rt.Roster.Connect(ownerId,1,0,83,out var departure)!=Outcome.Ok || departure is null)
            throw new InvalidOperationException("Could not enter original departure gate: "+adjacentName);
        var adjacentPrompt=rt.Roster.BeginOwnedPortal(ownerId,1,departure.Value,outbound.Npc.RowId,two.Portals!.Access);
        Check(adjacentPrompt.Outcome==Outcome.Ok && adjacentPrompt.Prompt is { } ticket &&
            rt.Roster.ConfirmOwnedPortal(ownerId,1,departure.Value,ticket.Id,true,two.Portals.Access,out _)==Outcome.Ok &&
            rt.World.RouteOf(adjacentCharacter) is { } dest && dest.MapId==adjacentId &&
            rt.World.Capture(dest).Position==outbound.Link.Arrival &&
            two.PlacementReports.TryGetValue(adjacentId,out var placements) && placements.Spawned>0,
            "original gate loads and populates "+adjacentName+" at exact arrival");
        var entered=rt.World.RouteOf(adjacentCharacter)!.Value;
        Check(rt.Roster.Disconnect(ownerId,1,entered)==Outcome.Ok &&
            rt.Roster.SavedCharacter(ownerId,1,0)?.MapId==adjacentId &&
            rt.Roster.Connect(ownerId,1,0,84,out var restored)==Outcome.Ok &&
            restored is { } loadedAdjacent && loadedAdjacent.MapId==adjacentId &&
            rt.World.Capture(loadedAdjacent).Position==outbound.Link.Arrival &&
            rt.Roster.Disconnect(ownerId,1,loadedAdjacent)==Outcome.Ok,
            "adjacent field arrival persists and restores: "+adjacentName);
    }
    var echoSource=new FieldPopulationSource(Path.Combine(dataDirectory,"MobRegen"),
        rt.Data.Fields,rt.Data.Mobs,rt.Data.Weapons,f=>f.ClientMap=="EchoCave");
    int echoId=rt.Settings.ResolveMapId("EchoCave")!.Value;
    var echoPlan=echoSource.LoadPlan(echoId);
    Check(echoPlan.Slots.Count==70 &&
        echoPlan.Slots.Count(e=>e.MobName=="Ec_PhinoFlie")==61 &&
        echoPlan.Slots.Count(e=>e.MobName=="BigPhinoFlie")==1 &&
        echoPlan.Exclusions.Where(e=>e.MobName=="Ec_ArchMageBook").Sum(e=>e.Count)==35,
        "Echo Cave without curse tables preserves the 35 cursed exclusions");
    var echoCurseSource=new FieldPopulationSource(Path.Combine(dataDirectory,"MobRegen"),
        rt.Data.Fields,rt.Data.Mobs,rt.Data.Weapons,f=>f.ClientMap=="EchoCave",states,savePolicies);
    var echoCursePlan=echoCurseSource.LoadPlan(echoId);
    Check(echoCursePlan.DeclaredPopulation==469 && echoCursePlan.Slots.Count==105 &&
        echoCursePlan.Slots.Count(s=>s.MobName=="Ec_ArchMageBook")==35 &&
        echoCursePlan.Exclusions.Sum(e=>e.Count)==364 &&
        two.PlacementReports[echoId].Spawned+two.PlacementReports[echoId].Failures.Count==105,
        "curse-aware host admits all 35 original book slots while accounting for mineral exclusions and placement");
    var allMagicSource=new FieldPopulationSource(Path.Combine(dataDirectory,"MobRegen"),
        rt.Data.Fields,rt.Data.Mobs,rt.Data.Weapons,_=>true,states,savePolicies);
    foreach(var preparedName in two.PreparedMaps)
    {
        int preparedId=rt.Settings.ResolveMapId(preparedName) ?? throw new InvalidOperationException("Missing prepared map");
        var expectedPlan=allMagicSource.LoadPlan(preparedId);
        var placement=two.PlacementReports[preparedId];
        Check(placement.Spawned+placement.Failures.Count==expectedPlan.Slots.Count &&
            placement.Spawned+placement.Failures.Count+expectedPlan.Exclusions.Sum(e=>e.Count)==expectedPlan.DeclaredPopulation,
            "all-map normal-magic population coverage: "+preparedName);
    }
    Check(MobMagicalStrikeProfiles.SupportsCurse(nativeBook,bookWeapon,states,savePolicies) &&
        !MobMagicalStrikeProfiles.SupportsCurse(nativeBook,bookWeapon,states,null) &&
        !MobMagicalStrikeProfiles.SupportsCurse(nativeBook,bookWeapon with {StatusName="UnknownState"},states,savePolicies),
        "population admission requires valid native state and save policy tables");
    // All directed links in the four-map profile are bound, including the
    // returns. Use independent characters at actual gate coordinates to avoid
    // inventing a walk or changing saved character state by teleportation.
    var preparedMapNames=two.PreparedMaps.ToHashSet(StringComparer.OrdinalIgnoreCase);
    var returnGates=rt.Data.Npcs.Gates.Where(g=>adjacentNames.Contains(g.Npc.Map) &&
        preparedMapNames.Contains(g.Link.ServerMap)).ToArray();
    Check(returnGates.Length==5 &&
        returnGates.Any(g=>g.Npc.Argument=="GateRouCos024") &&
        returnGates.Any(g=>g.Npc.Argument=="EchoCave1"),
        "original adjacent maps have five directed links to prepared fields");
    int gateCheckOrdinal=0;
    foreach(var returnGate in returnGates)
    {
        int sourceId=rt.Settings.ResolveMapId(returnGate.Npc.Map) ?? throw new Exception("Missing source");
        int destinationId=rt.Settings.ResolveMapId(returnGate.Link.ServerMap) ?? throw new Exception("Missing destination");
        long gateAccount=890+gateCheckOrdinal++;
        int gateCharacter=rt.Roster.AllocateCharacterId();
        if(rt.Roster.Create(gateAccount,1,0,gateCharacter,"ReturnHero"+gateAccount,sourceId,
            returnGate.Npc.Position,start.Hp,look,kit,0)!=Outcome.Ok ||
            rt.Roster.Connect(gateAccount,1,0,85,out var gateRoute)!=Outcome.Ok || gateRoute is null)
            throw new InvalidOperationException("Missing original departure: "+returnGate.Npc.Argument);
        var gateRequest=rt.Roster.BeginOwnedPortal(gateAccount,1,gateRoute.Value,returnGate.Npc.RowId,two.Portals!.Access);
        Check(gateRequest.Outcome==Outcome.Ok && gateRequest.Prompt is { } gateTicket &&
            rt.Roster.ConfirmOwnedPortal(gateAccount,1,gateRoute.Value,gateTicket.Id,true,two.Portals.Access,out _)==Outcome.Ok &&
            rt.World.RouteOf(gateCharacter) is { } gateDestination &&
            gateDestination.MapId==destinationId && rt.World.Capture(gateDestination).Position==returnGate.Link.Arrival &&
            rt.Roster.Disconnect(gateAccount,1,gateDestination)==Outcome.Ok &&
            rt.Roster.SavedCharacter(gateAccount,1,0)?.MapId==destinationId,
            "original return or connecting gate: "+returnGate.Npc.Argument);
    }
    // A gate with an original link outside the prepared scenario must not
    // move the character or silently substitute another destination.
    var unavailableGate=rt.Data.Npcs.Gates.Single(g=>g.Npc.Map=="EchoCave"&&g.Npc.Argument=="EchoCave3");
    int unavailableSource=rt.Settings.ResolveMapId("EchoCave")!.Value;
    int unavailableCharacter=rt.Roster.AllocateCharacterId();
    if(rt.Roster.Create(899,1,0,unavailableCharacter,"ClosedGateHero",unavailableSource,
        unavailableGate.Npc.Position,start.Hp,look,kit,0)!=Outcome.Ok ||
        rt.Roster.Connect(899,1,0,86,out var unavailableRoute)!=Outcome.Ok || unavailableRoute is null)
        throw new InvalidOperationException("Missing unavailable gate fixture");
    Check(rt.Settings.ResolveMapId(unavailableGate.Link.ServerMap) is null &&
        rt.Roster.BeginOwnedPortal(899,1,unavailableRoute.Value,unavailableGate.Npc.RowId,two.Portals!.Access).Outcome==Outcome.Missing &&
        rt.World.RouteOf(unavailableCharacter)==unavailableRoute &&
        rt.Roster.Disconnect(899,1,unavailableRoute.Value)==Outcome.Ok,
        "unprepared original destination is refused without changing route");
    // Same production composition, real spawn/catalogue data and ordinary starter
    // stats. A test-owned session starts at a navigable spell-range position
    // near an existing low-level mob, isolating combat from the town journey.
    var originalDrops = await MonsterDropCatalog.LoadAsync(dataDirectory,rt.Data.InventoryItems!);
    var originalPopulation=new FieldPopulationSource(Path.Combine(dataDirectory,"MobRegen"),
        rt.Data.Fields,rt.Data.Mobs,rt.Data.Weapons).LoadPlan(forest);
    var definitions=originalPopulation.Slots.Select(s=>s.MobName)
        .Distinct(StringComparer.OrdinalIgnoreCase).Select(rt.Data.Mobs.Get).ToDictionary(m=>m.Id);
    var rewardCandidates = definitions.Values.ToDictionary(m=>m.Id,m=>originalDrops.Candidates(m.Name,"RouCos01")
        .Select(c=>MonsterDropCatalog.PlainReward(c,c.Group.MinLot))
        .Where(r=>r is MapItemReward item && rt.Settings.Attributes(new InitialItemCell(9,0,item.ItemId,item.Lot)) is not null)
        .Select(r=>r!.Value).Distinct().ToArray());
    long Distance(PursuitPoint a,PursuitPoint b)
    {
        long dx=(long)a.X-b.X,dy=(long)a.Y-b.Y;
        return dx*dx+dy*dy;
    }
    // Query the live population, not coordinates or IDs fabricated for a fixture.
    if(rt.Roster.Connect(800,1,0,2,out var scouting)!=Outcome.Ok || scouting is null)
        throw new InvalidOperationException("Missing population observation route");
    var population=rt.Roster.CaptureOwnedVisibleMobs(800,1,scouting.Value,1_000_000)!;
    var candidate=population.Where(m=>definitions.ContainsKey(m.DefinitionId) &&
        rewardCandidates[m.DefinitionId].Length>0 && definitions[m.DefinitionId].DetectCode==0)
        .OrderBy(m=>m.Level).ThenBy(m=>m.Health.Hp)
        .ThenByDescending(m=>population.Where(n=>n.Level>m.Level || n.RuntimeId!=m.RuntimeId &&
             definitions.TryGetValue(n.DefinitionId,out var other) && other.DetectCode==1)
            .Select(n=>Distance(n.Position,m.Position)).DefaultIfEmpty(long.MaxValue).Min())
        .ThenBy(m=>m.RuntimeId).First();
    if(rt.Roster.Disconnect(800,1,scouting.Value)!=Outcome.Ok)
        throw new InvalidOperationException("Failed to close observation route");
    var mageKit=rt.Data.Characters.Find(16) ?? throw new InvalidDataException("Missing Mage starter");
    var mageStart=rt.Data.Characters.Defaults.Find(16) ?? throw new InvalidDataException("Missing Mage default");
    var mageLook=look with {Class=16};
    var skill=rt.Data.CombatSkills!.Find(6000) ?? throw new InvalidDataException("Missing original Magic Missile");
    var forestGrid=FiestaLab.EmuZone.EmuZoneBlockNavigation.Load(forest,
        Path.Combine(dataDirectory,"BlockInfo","RouCos01.shbd"));
    var originalWeapon=rt.Data.Weapons.NormalAgainstPlayer(definitions[candidate.DefinitionId].Name)
        ?? throw new InvalidDataException("Missing original mob weapon");
    // Select a reachable point within the actual spell range, not a boosted
    // character or a modified monster. Prefer maximum distance from this mob.
    var startPoint=(from radius in new[]{skill.Range,skill.Range*3/4,skill.Range/2}
        from direction in new[]{(1,0),(-1,0),(0,1),(0,-1)}
        let p=new PursuitPoint(candidate.Position.X+radius*direction.Item1,
            candidate.Position.Y+radius*direction.Item2)
        where Distance(p,candidate.Position)>(long)originalWeapon.Range*originalWeapon.Range &&
            forestGrid.CanTraverse(forest,p,candidate.Position)
        orderby Distance(p,candidate.Position) descending
        select p).First();
    const long combatAccount=801;
    int combatId=rt.Roster.AllocateCharacterId();
    string combatName=Enumerable.Range(1,100).Select(i=>"LabMage"+i).First(policy.AllowsName);
    Check(rt.Roster.Create(combatAccount,1,0,combatId,combatName,forest,startPoint,mageStart.Hp,mageLook,mageKit,2)==Outcome.Ok,
        "real low-level mob and original mage kit selected at traversable spell range without boosted stats");
    var tickets=new WorldTransferStore();
    var manager=new WorldSessions(tickets,rt.Roster,1);
    var combat=manager.Open(tickets.Issue(new WorldTransferIdentity(combatAccount,"combatfixture",1)),"combatfixture")!;
    if(combat.Select(0,out var combatRoute)!=Outcome.Ok || combatRoute is null)
        throw new InvalidOperationException("Missing combat route");
    _=combat.PrepareZoneLoadAck();
    if(!combat.MarkZoneLoadSent(combatRoute.Value) ||
        !combat.CompleteZoneLoad(new FiestaPacket(0x1803,Array.Empty<byte>())))
        throw new InvalidOperationException("Missing combat zone load");
    var forestSightLog = new List<string>();
    var sight=combat.BuildInitialSight(10000,rt.Settings.ResolveMapName,rt.Data.Npcs,rt.Data.Mobs,forestSightLog.Add);
    Check(forestSightLog.Any(s=>s.StartsWith($"ZoneSight: event=Initial; map=RouCos01; x={startPoint.X}; y={startPoint.Y}; radius=10000;",StringComparison.Ordinal)) &&
        forestSightLog.Any(s=>s.StartsWith("ZoneSight: event=Gate; map=RouCos01;",StringComparison.Ordinal) &&
            s.Contains("argument=GateRouCos011;",StringComparison.Ordinal) && s.Contains("projected=true;",StringComparison.Ordinal)),
        "forest sight diagnostic reports authoritative origin and original return gate");
    ushort target=0;
    foreach(var packet in sight.Where(p=>p.Opcode==0x1C09))
        for(int i=0;i<packet.Payload.Span[0];i++)
        {
            ushort handle=BinaryPrimitives.ReadUInt16LittleEndian(packet.Payload.Span[(1+i*ZoneSightCodec.ElementSize)..]);
            if(combat.ResolveVisibleMob(handle,10000)==candidate.RuntimeId) target=handle;
        }
    byte[] targetBody=new byte[2];
    BinaryPrimitives.WriteUInt16LittleEndian(targetBody,target);
    Check(target!=0 && combat.TryHandleTargetRequest(new FiestaPacket(0x2401,targetBody),10000,out _),
        "actual spawned original monster is advertised and targetable");
    var before=rt.Roster.CaptureOwned(combatAccount,1,combatRoute.Value)!.Value;
    var inventoryBefore=rt.Roster.CaptureOwnedInventory(combatAccount,1,combatRoute.Value)!;
    byte[] requestBody=new byte[4];
    BinaryPrimitives.WriteUInt16LittleEndian(requestBody,skill.Id);
    BinaryPrimitives.WriteUInt16LittleEndian(requestBody.AsSpan(2),target);
    var definition=definitions[candidate.DefinitionId];
    var stats=before.ClassStats ?? throw new InvalidDataException("Missing original Mage stats");
    var power=rt.Data.CombatSkills.Weapon(mageKit.WeaponId) ?? throw new InvalidDataException("Missing original staff power");
    Console.WriteLine($"Original target {definition.Name}: Lv={definition.Level}, HP={definition.MaxHp}, " +
        $"Men={definition.MentalPower}, MR={definition.MagicResistance}, mage SP={before.Spirit!.Value.Current}");
    var staff=rt.Data.InventoryItems!.Find(mageKit.WeaponId)!;
    int SpellAt(int attackerLevel,int targetLevel,int dex,int aim,int evasion,int roll) =>
        FiestaLab.EmuZone.EmuZoneDamage.ResolveMagicSkill(attackerLevel,stats.Intelligence,
        power.Minimum,power.Maximum,targetLevel,definition.MentalPower!.Value,definition.MagicResistance!.Value,
        skill.Minimum,skill.Maximum,skill.MinimumRate,skill.MaximumRate,skill.HitRate,roll,500,
        dex,aim,definition.Dexterity!.Value,evasion);
    Check(definition.Dexterity is >0 && definition.Evasion is >=0 && staff.Aim is >0 && staff.AttackSpeed is >0 &&
        SpellAt(1,definition.Level,stats.Dexterity,staff.Aim.Value,definition.Evasion.Value,500)>0 &&
        SpellAt(1,definition.Level,stats.Dexterity,staff.Aim.Value,10000,500)==0,
        "NA2016 magical normal hit type responds to actual DEX/TH/TB, not only relative level");
    var mobWeapon=rt.Data.Weapons.NormalAgainstPlayer(definition.Name) ?? throw new InvalidDataException("Missing original mob weapon");
    var mobTiming=MobTimingProfiles.Create(mobWeapon);
    Console.WriteLine($"Original profiles: mage HP={before.State.Hp}, Dex={stats.Dexterity}, Con={stats.Constitution}, staff={staff.Id}, " +
        $"staff interval={combat.NormalAttackSpeed(rt.Data.InventoryItems)}, magic range={skill.Range}, cast={skill.CastTimeMs}, movingSkill={skill.IsMovingSkill}, hit={skill.HitTimeMs}, swing={skill.SwingTimeMs}, cooldown={skill.CooldownMs}/{skill.GroupCooldownMs}; " +
        $"mob WC={mobWeapon.MinPhysical}/{mobWeapon.MaxPhysical}, TH={mobWeapon.PhysicalHit}, range={mobWeapon.Range}, " +
        $"windup={mobTiming.WindupTenths}, period={mobTiming.PeriodTenths}, starting distance squared={Distance(before.Position,candidate.Position)}");
    int now=1, nextMagic=1;
    var killPackets=new List<FiestaPacket>();
    bool killed=false, castHit=false, spentSpirit=false;
    int boundedFrames=0, pathRequests=0, pathSearches=0, pathDeferred=0, peakExpansions=0;
    bool validPathBudgets=true;
    void ObserveNavigation(MapCombatTick frame)
    {
        if (frame.PathFrame is not { } path)
        {
            validPathBudgets=false;
            return;
        }
        boundedFrames++;
        pathRequests+=path.Requests;
        pathSearches+=path.Searches;
        pathDeferred+=path.Deferred;
        peakExpansions=Math.Max(peakExpansions,path.Expanded);
        validPathBudgets &= path.Searches<=8 && path.Expanded<=2048 &&
            path.Requests==path.Searches+path.Deferred;
    }
    for(;now<=150 && !killed;now++)
    {
        if(now>1)
        {
            var frame=rt.World.Tick(now).Single(t=>t.MapId==forest);
            ObserveNavigation(frame);
            _=combat.SyncMobSight(10000,frame);
            var live=rt.World.Capture(combatRoute.Value);
            foreach(var entry in frame.Mobs)
            {
                var strike=entry.Result;
                if(strike.Victim==combatRoute.Value.Identity && (strike.Event is MobStrikeEvent.Started or MobStrikeEvent.Impact or MobStrikeEvent.Cancelled))
                    Console.WriteLine($"Original incoming tick={now}: mob={entry.MobId}, selected={entry.MobId==candidate.RuntimeId}, event={strike.Event}, damage={strike.AppliedDamage}, distance squared={Distance(live.Position,strike.Motion.Position)}, player HP after frame={live.State.Hp}");
            }
            if(live.State.Hp==0) break;
        }
        var previous=rt.World.Health(forest,candidate.RuntimeId);
        int spBefore=rt.World.Capture(combatRoute.Value).Spirit!.Value.Current;
        var packets=combat.TickObjectSkill(now).ToList();
        if(now>=nextMagic && packets.Count==0)
        {
            if(!combat.TryHandleObjectSkillCommand(new FiestaPacket(0x2440,requestBody),10000,now,out var requested))
                throw new InvalidOperationException("Malformed original spell request");
            packets.AddRange(requested);
            if(requested.Any(p=>p.Opcode==0x244E)) nextMagic=now+Math.Max(1,skill.CastTimeMs/100+(skill.IsMovingSkill?0:3));
        }
        if(packets.Any(p=>p.Opcode==0x2457))
            nextMagic=now+Math.Max(1,(Math.Max(skill.CooldownMs,skill.GroupCooldownMs)+99)/100);
        killPackets.AddRange(packets);
        if(packets.Any(p=>p.Opcode==0x2452))
        {
            var hpAfter=rt.World.Health(forest,candidate.RuntimeId);
            int spAfter=rt.World.Capture(combatRoute.Value).Spirit!.Value.Current;
            Console.WriteLine($"Original impact tick={now}: mobHP={previous.Hp}->{hpAfter.Hp}; SP={spBefore}->{spAfter}");
            spentSpirit |= spBefore-spAfter==skill.Sp;
            castHit |= hpAfter.Hp<previous.Hp;
            killed=!hpAfter.Alive;
        }
        // Use the ordinary ranged spell on its real cooldown. Repeated staff
        // melee attacks would require entering range and can delay the next cast.
    }
    Check(skill.CastTimeMs==0 && castHit && spentSpirit,"original instant Magic Missile damages real spawned mob and consumes real SP");
    var afterKill=rt.Roster.CaptureOwned(combatAccount,1,combatRoute.Value)!.Value;
    Console.WriteLine($"Original combat: {definitions[candidate.DefinitionId].Name} initialHP={candidate.Health.Hp}; remainingHP={rt.World.Health(forest,candidate.RuntimeId).Hp}; " +
        $"player HP={afterKill.State.Hp}; XP={afterKill.State.Progress.Experience}; killed={killed}");
    Check(killed && killPackets.Any(p=>p.Opcode==0x240B) &&
        afterKill.State.Progress.Experience>before.State.Progress.Experience,
        "actual original mob dies and grants original XP");
    int killingTick=now-1;
    var regenSlot=originalPopulation.Slots.Single(s=>s.Id==candidate.RuntimeId);
    // The initial forest population was prepared at tick zero. Compute the
    // first actual deadline from the imported native schedule, not a hardcoded
    // number of seconds or the old fixed-delay contract.
    int respawnDue=checked(killingTick+(regenSlot.Timing is {} timing
        ?timing.NextSeconds(timing.Standard,killingTick)*10+1:regenSlot.DelayTenths));
    var xpPackets=killPackets.Where(p=>p.Opcode==0x240B).ToArray();
    Check(xpPackets.Length==1 && xpPackets[0].Payload.Length==6 &&
        BinaryPrimitives.ReadUInt32LittleEndian(xpPackets[0].Payload.Span)==(uint)definition.Experience &&
        afterKill.State.Progress.Experience-before.State.Progress.Experience==definition.Experience &&
        killPackets.Count(p=>p.Opcode==0x244A)==1 &&
        combat.ResolveVisibleMob(target,10000) is null && regenSlot.DelayTenths>0,
        "real forest death grants exactly the original XP once, emits death once and invalidates dead target");
    var expectedBand=rt.Data.Experience!.Resolve(afterKill.State.Progress.Experience,rt.Data.Experience.ConfiguredLevelLimit);
    var levelPackets=killPackets.Where(p=>p.Opcode==0x240C).ToArray();
    Check(afterKill.Level==expectedBand.Level &&
        (expectedBand.Level>before.Level
            ? levelPackets.Length==1 && levelPackets[0].Payload.Span[0]==expectedBand.Level &&
                killPackets.Any(p=>p.Opcode==0x105B && p.Payload.Length==1 &&
                    p.Payload.Span[0]==rt.Data.FreeStats!.Budget(16,expectedBand.Level)-afterKill.FreeStats.Spent)
            : levelPackets.Length==0),
        "real forest XP advances only at the original threshold and refreshes free budget");
    var ground=rt.Roster.CaptureOwnedVisibleItemDrops(combatAccount,1,combatRoute.Value,10000)!
        .Single(d=>d.MobId==candidate.RuntimeId && d.Owner==combatRoute.Value.Identity);
    // The pinned fixture's seeded random stream selects its first Potion01
    // rule (raw rate 49500); the seed is test-only, not a change to the rates.
    // Re-evaluate the independent catalogue with the identical seeded stream.
    var expectedDropRandom=new Random(62);
    string breederGroup=originalPopulation.Slots.Single(s=>s.Id==candidate.RuntimeId).Group.GroupIndex;
    var expected=originalDrops.RollPlain(definition.Name,breederGroup,stats.Level,definition.Level,
        expectedDropRandom.Next,
        item=>rt.Settings.Attributes(new InitialItemCell(9,0,item.ItemId,item.Lot)) is not null);
    Check(ground.Item is MapItemReward reward && expected.Rewards.SequenceEqual(new[]{reward}),
        "actual loot matches the seeded original rule and quantity, not a guaranteed reward");
    var groundReward=ground.Item!.Value;
    var duration=originalDrops.LifetimeFor(groundReward.ItemId);
    Check(duration is { } native && ground.ReleaseAt is long release && ground.EraseAfter is long erase &&
        release-native.ReleaseTenths==erase-native.VanishTenths &&
        erase-native.VanishTenths==now-1,
        "actual original item uses its own ItemInfoServer release and vanish delays");
    Console.WriteLine($"Original drop lifetime: item={groundReward.ItemId}, looting_ms={duration?.LootingMs}, vanish_ms={duration?.VanishMs}");
    // A ranged kill need not occur within pickup range. Walk to the drop using
    // the same owned movement step/budget instead of teleporting the character.
    for(int step=0;step<80 && Distance(rt.World.Capture(combatRoute.Value).Position,ground.Position)>100L*100;step++,now++)
    {
        var frame=rt.World.Tick(now).Single(t=>t.MapId==forest);
        ObserveNavigation(frame);
        _=combat.SyncMobSight(10000,frame);
        var position=rt.World.Capture(combatRoute.Value).Position;
        var next=new PursuitPoint(position.X+Math.Clamp(ground.Position.X-position.X,-8,8),
            position.Y+Math.Clamp(ground.Position.Y-position.Y,-8,8));
        if(combat.MoveZoneStep(next)!=Outcome.Ok)
            throw new InvalidOperationException("Original loot approach failed");
    }
    Check(boundedFrames>0,"assembled original forest executes bounded mob navigation frames");
    Check(validPathBudgets,"assembled forest preserves per-frame path search and expansion budgets");
    Console.WriteLine($"Original navigation: frames={boundedFrames}, requests={pathRequests}, searches={pathSearches}, deferred={pathDeferred}, peak_expanded={peakExpansions}");
    var dropsOnWire=combat.SyncItemSight(10000);
    var dropPacket=dropsOnWire.Single(p=>p.Opcode==0x1C0B);
    byte[] dropHandle=dropPacket.Payload.Slice(1,2).ToArray();
    var inventorySettings=new ZoneInventorySettings(rt.Settings.Attributes,rt.Data.InventoryItems);
    Check(combat.TryHandlePickupCommand(new FiestaPacket(0x3009,dropHandle),inventorySettings,10000,out var pickup) &&
        pickup.Any(p=>p.Opcode==0x300A && BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span[6..])==0x341),
        "actual original loot is picked up through inventory network command");
    var inventoryAfter=rt.Roster.CaptureOwnedInventory(combatAccount,1,combatRoute.Value)!;
    Check(inventoryAfter.Cells.Where(c=>c.ItemId==groundReward.ItemId).Sum(c=>c.Lot)==
        inventoryBefore.Cells.Where(c=>c.ItemId==groundReward.ItemId).Sum(c=>c.Lot)+groundReward.Lot &&
        combat.TryHandlePickupCommand(new FiestaPacket(0x3009,dropHandle),inventorySettings,10000,out var repeatPickup) &&
        repeatPickup.Count==1 && BinaryPrimitives.ReadUInt16LittleEndian(repeatPickup[0].Payload.Span[6..])==0x34B,
        "real loot changes inventory once and duplicate pickup is rejected");
    // Preserve the original combat/reconnect assertion before exercising the shop.
    Check(combat.Close()==Outcome.Ok &&
        rt.Roster.Connect(combatAccount,1,0,3,out var restoredCombat)==Outcome.Ok && restoredCombat is not null &&
        rt.Roster.CaptureOwnedInventory(combatAccount,1,restoredCombat.Value)!.Cells.SequenceEqual(inventoryAfter.Cells) &&
        rt.World.Capture(restoredCombat.Value).State.Progress.Experience==afterKill.State.Progress.Experience &&
        rt.Roster.Disconnect(combatAccount,1,restoredCombat.Value)==Outcome.Ok,
        "original combat XP and loot persist after reconnection");
    // Test-only trusted transfer isolates the real town merchant from the return
    // journey. No change to public movement, NPC coordinates, prices or drops.
    var shopSettings=two.Portals ?? throw new InvalidDataException("Missing real portal/merchant settings");
    var rubi=rt.Data.Npcs.Npcs.Single(n=>n.Map=="RouN" && n.MobName=="RouSkillRubi");
    Check(shopSettings.Merchants?.Offers(rubi.MobName,6200)==true &&
        rt.Data.InventoryItems.Find(6200) is {BuyPrice:41},
        "host loads actual Roumen skill vendor and original scroll price");
    var shopPoint=(from dx in new[]{0,32,-32,64,-64,128,-128}
        from dy in new[]{0,32,-32,64,-64,128,-128}
        let p=new PursuitPoint(rubi.Position.X+dx,rubi.Position.Y+dy)
        where two.Navigation.CanTraverse(two.MapId,p,p)
        orderby Distance(p,rubi.Position)
        select p).First();
    var seller=manager.Open(tickets.Issue(new WorldTransferIdentity(combatAccount,"combatfixture",1)),"combatfixture")!;
    if(seller.Select(0,out var sellerFrom)!=Outcome.Ok || sellerFrom is null ||
        seller.TransferZone(two.MapId,shopPoint,out var sellerRoute)!=Outcome.Ok || sellerRoute is null)
        throw new InvalidOperationException("Missing real merchant test route");
    _=seller.PrepareZoneLoadAck();
    if(!seller.MarkZoneLoadSent(sellerRoute.Value) ||
        !seller.CompleteZoneLoad(new FiestaPacket(0x1803,Array.Empty<byte>())))
        throw new InvalidOperationException("Missing town load after trusted transfer");
    var townSight=seller.BuildInitialSight(10000,rt.Settings.ResolveMapName,rt.Data.Npcs,rt.Data.Mobs);
    int rubiDefinition=rt.Data.Mobs.Get(rubi.MobName).Id;
    ushort rubiHandle=0;
    foreach(var packet in townSight.Where(p=>p.Opcode==0x1C09))
        for(int i=0;i<packet.Payload.Span[0];i++)
        {
            var record=packet.Payload.Span.Slice(1+i*ZoneSightCodec.ElementSize,ZoneSightCodec.ElementSize);
            if(BinaryPrimitives.ReadUInt16LittleEndian(record[3..])==rubiDefinition &&
                BinaryPrimitives.ReadUInt32LittleEndian(record[5..])==(uint)rubi.Position.X &&
                BinaryPrimitives.ReadUInt32LittleEndian(record[9..])==(uint)rubi.Position.Y)
                rubiHandle=BinaryPrimitives.ReadUInt16LittleEndian(record);
        }
    byte[] rubiClick=new byte[2];
    BinaryPrimitives.WriteUInt16LittleEndian(rubiClick,rubiHandle);
    Check(rubiHandle!=0 && seller.TryOpenMerchant(new FiestaPacket(0x200A,rubiClick),shopSettings,out var openedShop) &&
        openedShop.Single().Opcode==0x3C0A,
        "original merchant is advertised at its real position and opens actual skill shop");
    var lootCell=inventoryAfter.Cells.Single(c=>c.Box==9 && c.ItemId==groundReward.ItemId &&
        c.Lot==groundReward.Lot && !inventoryBefore.Cells.Any(b=>b.Box==c.Box && b.Slot==c.Slot));
    long balanceBefore=rt.Roster.CaptureOwned(combatAccount,1,sellerRoute.Value)!.Value.Money
        ?? throw new InvalidDataException("Missing original wallet");
    long price=rt.Data.InventoryItems.Find(lootCell.ItemId)!.SellPrice
        ?? throw new InvalidDataException("Missing original loot sale price");
    byte[] sellBody=new byte[5];sellBody[0]=checked((byte)lootCell.Slot);
    BinaryPrimitives.WriteUInt32LittleEndian(sellBody.AsSpan(1),checked((uint)lootCell.Lot));
    long expectedBalance=checked(balanceBefore+price*lootCell.Lot);
    Check(price>0 && seller.TryHandleMerchantSale(new FiestaPacket(0x3006,sellBody),shopSettings,inventorySettings,out var sale) &&
        sale.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x3001,0x1033,0x3005}) &&
        BinaryPrimitives.ReadUInt64LittleEndian(sale[1].Payload.Span)==(ulong)expectedBalance &&
        rt.Roster.CaptureOwned(combatAccount,1,sellerRoute.Value)!.Value.Money==expectedBalance &&
        !rt.Roster.CaptureOwnedInventory(combatAccount,1,sellerRoute.Value)!.Cells.Any(c=>c.Box==9 && c.Slot==lootCell.Slot),
        "actual original combat loot sold once at native price through merchant session");
    Check(seller.TryHandleMerchantSale(new FiestaPacket(0x3006,sellBody),shopSettings,inventorySettings,out var replay) &&
        replay.Count==1 && replay[0].Opcode==0x3005 &&
        rt.Roster.CaptureOwned(combatAccount,1,sellerRoute.Value)!.Value.Money==expectedBalance,
        "repeat sale does not credit the original wallet twice");
    Check(seller.Close()==Outcome.Ok &&
        rt.Roster.Connect(combatAccount,1,0,4,out var restoredSale)==Outcome.Ok && restoredSale is not null &&
        rt.Roster.CaptureOwned(combatAccount,1,restoredSale.Value)!.Value.Money==expectedBalance &&
        !rt.Roster.CaptureOwnedInventory(combatAccount,1,restoredSale.Value)!.Cells.Any(c=>c.Box==9 && c.Slot==lootCell.Slot) &&
        rt.Roster.Disconnect(combatAccount,1,restoredSale.Value)==Outcome.Ok,
        "actual merchant proceeds and consumed loot persist after reconnect");
    // No character is exposed to combat while the clock advances to the
    // real MobRegen deadline. Preserve all prior loot and merchant checks.
    if(rt.World.LastTickTenths<respawnDue-1)
        _=rt.World.Tick(respawnDue-1);
    if(rt.World.LastTickTenths<respawnDue)
    {
        if(rt.World.Health(forest,candidate.RuntimeId).Alive)
            throw new InvalidOperationException("Original mob respawned before its configured delay");
        _=rt.World.Tick(respawnDue);
    }
    // A blocked randomized spawn is retried once per tick by the existing engine.
    for(int retry=0;retry<32&&!rt.World.Health(forest,candidate.RuntimeId).Alive;retry++)
        _=rt.World.Tick(rt.World.LastTickTenths+1);
    var respawnHealth=rt.World.Health(forest,candidate.RuntimeId);
    Check(respawnHealth.Alive && respawnHealth.Hp==definition.MaxHp &&
        rt.Roster.SavedCharacter(combatAccount,1,0)!.Experience==afterKill.State.Progress.Experience,
        "real MobRegen slot respawns at full original HP without granting another reward");
    Console.WriteLine($"Original merchant sale: item={lootCell.ItemId}, lot={lootCell.Lot}, unitPrice={price}, wallet={balanceBefore}->{expectedBalance}");
    Console.WriteLine($"Original combat loot: item={groundReward.ItemId}, lot={groundReward.Lot}");
    // Independent real-item exercise, preserving the original combat RNG,
    // inventory reward scenario and existing weapon packet assertions above.
    var armourCatalog=rt.Data.InventoryItems!;
    // RouSmithJames.txt Tab01 lists the original fighter's Leather/Chain
    // pieces. Prefer these, then other supported fighter armour in ItemInfo.
    // The test must not assume a body piece is wearable at level one or
    // that a non-stackable equipment record advertises a positive MaxLot.
    var originalVendorArmour=new[]{"LeatherShirt","LeatherPants","LeatherHelmet","LeatherBoots",
        "ChainPants","ChainHelmet","ChainBoots"};
    var xpTable=rt.Data.Experience ?? throw new InvalidDataException("Missing original XP");
    bool UsableArmour(InventoryItemDefinition? item)
    {
        if(item is not {ItemClass:6 or 8,PhysicalArmour:>0} ||
            !PlainEquipmentLayout.CanWear(item))return false;
        int required=Math.Max(1,item.RequiredLevel);
        return required<=xpTable.ConfiguredLevelLimit &&
            rt.Data.ClassStats?.Find(1,(byte)required) is not null &&
            armourCatalog.CanEquip(item.Id,1,required) &&
            rt.Settings.Attributes(new InitialItemCell(9,0,item.Id,1)) is {Length:13};
    }
    var armour=originalVendorArmour.Select(armourCatalog.FindByIndex)
        .Concat(Enumerable.Range(0,ushort.MaxValue).Select(i=>armourCatalog.Find((ushort)i)))
        .FirstOrDefault(UsableArmour)
        ?? throw new InvalidDataException("No supported original fighter armour with positive AC and a valid class/level");
    int armourAc=armour.PhysicalArmour is int positiveAc && positiveAc>0
        ? positiveAc : throw new InvalidDataException("Expected positive original armour AC");
    byte armourSlot=checked((byte)armour.EquipCode);
    byte armourLevel=checked((byte)Math.Max(1,armour.RequiredLevel));
    var armourStats=rt.Data.ClassStats!.Find(1,armourLevel)
        ?? throw new InvalidDataException("Missing armour fixture class stats");
    // Isolated offline fixture, not a gameplay grant or level-up. Preserve
    // original requirements, stats, XP curve, item ID and inventory semantics.
    var armourSave=rt.Roster.SavedCharacter(800,1,0)
        ?? throw new InvalidDataException("Missing offline fighter snapshot");
    var originalInventory=armourSave.Inventory
        ?? throw new InvalidDataException("Missing original inventory");
    ushort armourBag=(ushort)Enumerable.Range(0,48).First(i=>
        !originalInventory.Cells.Any(c=>c.Box==9&&c.Slot==i));
    var fixtureFree=rt.Data.FreeStats!.Effects(armourSave.FreeStats);
    var armourStore=new JsonCombatCharacterStore(Path.Combine(temporary.FullName,"two-map"));
    armourStore.Save(armourSave with {
        Level=armourLevel,Experience=xpTable.At(armourLevel).PreviousExperience,
        Hp=armourStats.MaxHp+fixtureFree.Hp,MaxHp=armourStats.MaxHp+fixtureFree.Hp,
        Spirit=new CharacterSpirit(armourStats.MaxSp+fixtureFree.Sp,armourStats.MaxSp+fixtureFree.Sp),
        Inventory=new CharacterInventory(originalInventory.Cells.Append(
            new CharacterItemCell(9,armourBag,armour.Id,1)).ToArray())
    });
    Console.WriteLine($"Original armour fixture: {armour.IndexName}, ID={armour.Id}, class={armour.ItemClass}, slot={armourSlot}, level={armourLevel}, MaxLot={armour.MaxLot}, AC={armourAc}");
    var armourSession=manager.Open(tickets.Issue(new WorldTransferIdentity(800,"armourfixture",1)),"armourfixture")!;
    if(armourSession.Select(0,out var armourRoute)!=Outcome.Ok||armourRoute is null)
        throw new InvalidOperationException("Missing original armour test route");
    var ar=armourRoute.Value;
    _=armourSession.PrepareZoneLoadAck();
    if(!armourSession.MarkZoneLoadSent(ar)||!armourSession.CompleteZoneLoad(new FiestaPacket(0x1803,Array.Empty<byte>())))
        throw new InvalidOperationException("Armour scenario map load failed");
    Check(rt.Roster.CaptureOwned(800,1,ar) is { } armourState &&
        armourState.Level==armourLevel &&
        armourCatalog.CanEquip(armour.Id,1,armourLevel) &&
        rt.Roster.CaptureOwnedInventory(800,1,ar)!.Cells.Any(c=>c.Box==9&&c.Slot==armourBag&&c.ItemId==armour.Id&&c.Lot==1),
        "offline fixture loads original ordinary armour at its actual required level");
    var bag=rt.Roster.CaptureOwnedInventory(800,1,ar)!.Cells.Single(c=>c.Box==9&&c.ItemId==armour.Id);
    var armourSettings=new ZoneInventorySettings(rt.Settings.Attributes,armourCatalog);
    var gearBefore=rt.Roster.CaptureOwnedParameters(800,1,ar)!.Value.EquipmentParameters!.Value;
    int acBefore=gearBefore.Ac;
    int displayedAcBefore=ZoneMapLoadCodec.ProjectDisplayed(rt.Roster.CaptureOwnedParameters(800,1,ar)!.Value,gearBefore)[2];
    int Param(FiestaPacket packet,byte flag)
    {
        if(packet.Opcode!=0x1035||packet.Payload.Length!=1+5*packet.Payload.Span[0])
            throw new InvalidDataException("Invalid equipment stat delta");
        for(int i=0;i<packet.Payload.Span[0];i++)
            if(packet.Payload.Span[1+5*i]==flag)
                return BinaryPrimitives.ReadInt32LittleEndian(packet.Payload.Span.Slice(2+5*i,4));
        throw new InvalidDataException("Missing changed equipment stat");
    }
    Check(armourSession.TryHandleInventoryCommand(new FiestaPacket(0x300F,new[]{(byte)bag.Slot}),armourSettings,out var equipArmour)&&
        equipArmour.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x3001,0x3002,0x1C03,0x1035,0x3011})&&
        Param(equipArmour[3],8)==displayedAcBefore+armourAc&&
        equipArmour[1].Payload.Length==18&&equipArmour[1].Payload.Span[^1]==1&&
        equipArmour[2].Payload.Length==6&&equipArmour[2].Payload.Span[5]==armourSlot&&
        rt.Roster.CaptureOwnedParameters(800,1,ar)!.Value.EquipmentParameters!.Value.Ac==acBefore+armourAc,
        "original armour equips with native cell/brief format and contributes catalogue AC");
    Check(armourSession.Close()==Outcome.Ok &&
        rt.Roster.SavedCharacter(800,1,0)!.Inventory!.Cells.Any(c=>c.Box==8&&c.Slot==armourSlot&&c.ItemId==armour.Id),
        "worn armour persists on disconnect");
    var armourReload=manager.Open(tickets.Issue(new WorldTransferIdentity(800,"armourfixture",1)),"armourfixture")!;
    if(armourReload.Select(0,out var reloadRoute)!=Outcome.Ok||reloadRoute is null)
        throw new InvalidOperationException("Armour reconnect failed");
    var reload=reloadRoute.Value;
    var reloadAck=armourReload.PrepareZoneLoadAck();
    if(!armourReload.MarkZoneLoadSent(reload)||!armourReload.CompleteZoneLoad(new FiestaPacket(0x1803,Array.Empty<byte>())))
        throw new InvalidOperationException("Worn armour blocked reconnect");
    Check(BinaryPrimitives.ReadInt32LittleEndian(reloadAck.Payload.Span.Slice(86,4))==acBefore+armourAc&&
        armourReload.TryHandleInventoryCommand(new FiestaPacket(0x3012,new byte[]{armourSlot,(byte)bag.Slot}),armourSettings,out var removeArmour)&&
        removeArmour.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x3002,0x3001,0x1C04,0x1035,0x3013})&&
        Param(removeArmour[3],8)==displayedAcBefore&&
        removeArmour[1].Payload.Length==19&&
        rt.Roster.CaptureOwnedParameters(800,1,reload)!.Value.EquipmentParameters!.Value.Ac==acBefore&&
        armourReload.Close()==Outcome.Ok&&
        rt.Roster.SavedCharacter(800,1,0)!.Inventory!.Cells.Any(c=>c.Box==9&&c.ItemId==armour.Id),
        "worn armour survives reconnect, unequip restores bag and original AC");
    // Separate persisted shield fixture, preserving the already-tested armour
    // scenario and the real original item's class/level and native equip rules.
    var originalShield=Enumerable.Range(0,ushort.MaxValue).Select(i=>armourCatalog.Find((ushort)i))
        .Where(d=>d is {ItemClass:7,EquipCode:10,ShieldAc:>0}&&PlainEquipmentLayout.CanWear(d)&&
            armourCatalog.EquipmentRules?.Profile(d.Id)==19&&
            d.RequiredLevel<=xpTable.ConfiguredLevelLimit&&armourCatalog.CanEquip(d.Id,1,Math.Max(1,d.RequiredLevel)))
        .OrderBy(d=>d!.RequiredLevel).ThenBy(d=>d!.Id).FirstOrDefault()
        ??throw new InvalidDataException("Missing original shield");
    var shieldSaved=rt.Roster.SavedCharacter(800,1,0)!;
    byte shieldFixtureLevel=(byte)Math.Max(1,originalShield.RequiredLevel);
    var shieldStats=rt.Data.ClassStats!.Find(1,shieldFixtureLevel)!;
    var shieldInventory=shieldSaved.Inventory!;
    // This offline fixture explicitly sets the reviewed one-handed starter sword.
    var shieldCells=shieldInventory.Cells.Where(c=>c.Box!=8||c.Slot is not (10 or 12)).ToList();
    shieldCells.Add(new CharacterItemCell(8,12,250,1));
    byte shieldBag=(byte)Enumerable.Range(0,48).First(i=>!shieldCells.Any(c=>c.Box==9&&c.Slot==i));
    shieldCells.Add(new CharacterItemCell(9,shieldBag,originalShield.Id,1));
    armourStore.Save(shieldSaved with {Level=shieldFixtureLevel,Experience=xpTable.At(shieldFixtureLevel).PreviousExperience,
        Hp=shieldStats.MaxHp+fixtureFree.Hp,MaxHp=shieldStats.MaxHp+fixtureFree.Hp,
        Spirit=new CharacterSpirit(shieldStats.MaxSp+fixtureFree.Sp,shieldStats.MaxSp+fixtureFree.Sp),
        Inventory=new CharacterInventory(shieldCells.ToArray())});
    var shieldSession=manager.Open(tickets.Issue(new WorldTransferIdentity(800,"shieldfixture",1)),"shieldfixture")!;
    if(shieldSession.Select(0,out var shieldRoute)!=Outcome.Ok||shieldRoute is null)
        throw new InvalidDataException("Missing shield route");
    var shieldActiveRoute=shieldRoute.Value;
    _=shieldSession.PrepareZoneLoadAck();
    if(!shieldSession.MarkZoneLoadSent(shieldActiveRoute)||!shieldSession.CompleteZoneLoad(new FiestaPacket(0x1803,Array.Empty<byte>())))
        throw new InvalidDataException("Shield fixture map load failed");
    int shieldBefore=rt.Roster.CaptureOwnedParameters(800,1,shieldActiveRoute)!.Value.EquipmentParameters!.Value.ShieldAc;
    Check(shieldSession.TryHandleInventoryCommand(new FiestaPacket(0x300F,new[]{shieldBag}),armourSettings,out var equipShield)&&
        equipShield.Last().Opcode==0x3011&&BinaryPrimitives.ReadUInt16LittleEndian(equipShield.Last().Payload.Span)==0x281&&
        equipShield.Any(p=>p.Opcode==0x3002&&p.Payload.Length==18&&p.Payload.Span[^1]==1)&&
        equipShield.Any(p=>p.Opcode==0x1C03&&p.Payload.Length==6&&p.Payload.Span[5]==10)&&
        rt.Roster.CaptureOwnedInventory(800,1,shieldActiveRoute)!.Cells.Count(c=>c.Box==8&&c.Slot is 10 or 12)==2&&
        rt.Roster.CaptureOwnedParameters(800,1,shieldActiveRoute)!.Value.EquipmentParameters!.Value.ShieldAc==shieldBefore+originalShield.ShieldAc.GetValueOrDefault(),
        "original shield equips alongside one-handed sword with original AC and block contribution");
    Check(shieldSession.Close()==Outcome.Ok&&rt.Roster.SavedCharacter(800,1,0)!.Inventory!.Cells.Any(c=>c.Box==8&&c.Slot==10&&c.ItemId==originalShield.Id),
        "shield equipment is durably saved");
    var shieldReload=manager.Open(tickets.Issue(new WorldTransferIdentity(800,"shieldfixture",1)),"shieldfixture")!;
    if(shieldReload.Select(0,out var shieldReloadRoute)!=Outcome.Ok||shieldReloadRoute is null)
        throw new InvalidDataException("Shield reconnect failed");
    var shieldReconnected=shieldReloadRoute.Value;
    _=shieldReload.PrepareZoneLoadAck();
    Check(shieldReload.MarkZoneLoadSent(shieldReconnected)&&
        shieldReload.CompleteZoneLoad(new FiestaPacket(0x1803,Array.Empty<byte>()),out var shieldEquipment,out _)&&
        shieldEquipment.Any(p=>p.Opcode==0x1C03&&p.Payload.Span[5]==10)&&
        shieldEquipment.Any(p=>p.Opcode==0x1C05&&p.Payload.Span[5]==12)&&
        shieldReload.TryHandleInventoryCommand(new FiestaPacket(0x3012,new byte[]{10,shieldBag}),armourSettings,out var unequipShield)&&
        unequipShield.Last().Opcode==0x3013&&BinaryPrimitives.ReadUInt16LittleEndian(unequipShield.Last().Payload.Span)==0x2C1&&
        rt.Roster.CaptureOwnedParameters(800,1,shieldReconnected)!.Value.EquipmentParameters!.Value.ShieldAc==shieldBefore&&shieldReload.Close()==Outcome.Ok,
        "worn sword and shield reconnect with different native briefs; unequip removes block contribution");
    // Original ordinary ring, at its actual class/level. Separate persisted
    // fixture after the shield scenario. 3010 selects the requested position.
    var originalRing=armourCatalog.FindByIndex("ConBronzeRing")
        ??throw new InvalidDataException("Missing original constitution ring");
    if(!PlainEquipmentLayout.CanWear(originalRing)||armourCatalog.EquipmentRules?.Profile(originalRing.Id)!=18||
        !armourCatalog.CanEquip(originalRing.Id,1,Math.Max(1,originalRing.RequiredLevel)))
        throw new InvalidDataException("Original constitution ring is not eligible for fixture class");
    var ringSaved=rt.Roster.SavedCharacter(800,1,0)!;
    byte ringFixtureLevel=(byte)Math.Max(1,originalRing.RequiredLevel);
    var ringStats=rt.Data.ClassStats!.Find(1,ringFixtureLevel)!;
    var ringCells=ringSaved.Inventory!.Cells.ToList();
    byte ringSourceA=(byte)Enumerable.Range(0,48).First(i=>!ringCells.Any(c=>c.Box==9&&c.Slot==i));
    ringCells.Add(new CharacterItemCell(9,ringSourceA,originalRing.Id,1));
    byte ringSourceB=(byte)Enumerable.Range(0,48).First(i=>!ringCells.Any(c=>c.Box==9&&c.Slot==i));
    ringCells.Add(new CharacterItemCell(9,ringSourceB,originalRing.Id,1));
    armourStore.Save(ringSaved with {Level=ringFixtureLevel,Experience=xpTable.At(ringFixtureLevel).PreviousExperience,
        Hp=ringStats.MaxHp+fixtureFree.Hp,MaxHp=ringStats.MaxHp+fixtureFree.Hp,
        Spirit=new CharacterSpirit(ringStats.MaxSp+fixtureFree.Sp,ringStats.MaxSp+fixtureFree.Sp),
        Inventory=new CharacterInventory(ringCells.ToArray())});
    int ringBaseHp=0,ringCurrentHp=0;
    var ringSession=manager.Open(tickets.Issue(new WorldTransferIdentity(800,"ringfixture",1)),"ringfixture")!;
    if(ringSession.Select(0,out var ringRoute)==Outcome.Ok&&ringRoute is {} ringActive)
    {
        _=ringSession.PrepareZoneLoadAck();
        if(!ringSession.MarkZoneLoadSent(ringActive)||!ringSession.CompleteZoneLoad(new FiestaPacket(0x1803,Array.Empty<byte>())))
            throw new InvalidDataException("Ring fixture map load failed");
        var ringBefore=rt.Roster.CaptureOwnedParameters(800,1,ringActive)!.Value;
        ringBaseHp=ringBefore.State.MaxHp;ringCurrentHp=ringBefore.State.Hp;
        bool rightAccepted=ringSession.TryHandleInventoryCommand(new FiestaPacket(0x3010,new byte[]{ringSourceA,16}),armourSettings,out var ringRight);
        bool leftAccepted=ringSession.TryHandleInventoryCommand(new FiestaPacket(0x300F,new[]{ringSourceB}),armourSettings,out var ringLeft);
        Check(rightAccepted&&leftAccepted&&
            ringRight.Last().Opcode==0x3011&&BinaryPrimitives.ReadUInt16LittleEndian(ringRight.Last().Payload.Span)==0x281&&
            ringRight.Any(p=>p.Opcode==0x3002&&p.Payload.Length==43&&p.Payload.Span[2]==16)&&
            !ringRight.Any(p=>p.Opcode is 0x1C03 or 0x1C05)&&
            ringLeft.Last().Opcode==0x3011&&BinaryPrimitives.ReadUInt16LittleEndian(ringLeft.Last().Payload.Span)==0x281&&
            rt.Roster.CaptureOwnedInventory(800,1,ringActive)!.Cells.Count(c=>c.Box==8&&PlainEquipmentLayout.IsRingSlot(c.Slot))==2,
            "explicit right ring and automatic left ring produce private inventory cells");
        var ringAfter=rt.Roster.CaptureOwnedParameters(800,1,ringActive)!.Value;
        Check(ringAfter.State.MaxHp==ringBaseHp+10&&ringAfter.State.Hp==ringCurrentHp&&
            ringAfter.EquipmentParameters!.Value.Grade.Con==ringBefore.EquipmentParameters!.Value.Grade.Con+2&&
            ringRight.Any(p=>p.Opcode==0x1035&&Param(p,0x10)==ringBaseHp+5)&&
            ringLeft.Any(p=>p.Opcode==0x1035&&Param(p,0x10)==ringBaseHp+10),
            "two native constitution rings add ten maximum HP without restoring current HP");
        Check(ringSession.Close()==Outcome.Ok&&rt.Roster.SavedCharacter(800,1,0)!.Inventory!.Cells.Count(c=>c.Box==8&&PlainEquipmentLayout.IsRingSlot(c.Slot))==2,
            "two independently worn rings persist");
    }
    else throw new InvalidDataException("Missing ring route");
    var ringReload=manager.Open(tickets.Issue(new WorldTransferIdentity(800,"ringfixture",1)),"ringfixture")!;
    if(ringReload.Select(0,out var ringReloadRoute)!=Outcome.Ok||ringReloadRoute is null)
        throw new InvalidDataException("Ring reconnect failed");
    var rr=ringReloadRoute.Value;
    var ringReloadAck=ringReload.PrepareZoneLoadAck();
    Check(BinaryPrimitives.ReadUInt32LittleEndian(ringReloadAck.Payload.Span[146..])==ringBaseHp+10&&
        rt.Roster.CaptureOwned(800,1,rr)!.Value.State.Hp==ringCurrentHp,
        "grade maximum HP survives reconnect without double application or refill");
    Check(ringReload.MarkZoneLoadSent(rr)&&ringReload.CompleteZoneLoad(new FiestaPacket(0x1803,Array.Empty<byte>()),out var ringAppearance,out _)&&
        !ringAppearance.Any(p=>p.Opcode is 0x1C03 or 0x1C05&&p.Payload.Span[5] is 15 or 16)&&
        ringReload.TryHandleInventoryCommand(new FiestaPacket(0x3012,new byte[]{16,ringSourceA}),armourSettings,out var removeRing)&&
        BinaryPrimitives.ReadUInt16LittleEndian(removeRing.Last().Payload.Span)==0x2C1&&
        rt.Roster.CaptureOwnedInventory(800,1,rr)!.Cells.Count(c=>c.Box==8&&PlainEquipmentLayout.IsRingSlot(c.Slot))==1&&
        rt.Roster.CaptureOwned(800,1,rr)!.Value.State.MaxHp==ringBaseHp+5&&ringReload.Close()==Outcome.Ok,
        "ring reconnect and targeted unequip preserve other ring without public appearance");
    // Real bracelet fixture. The original level-zero upgrade is already
    // non-neutral; it must affect the same stats used by the combat host.
    var originalBracelet=Enumerable.Range(0,ushort.MaxValue).Select(i=>armourCatalog.Find((ushort)i))
        .Where(d=>d is {ItemClass:38,EquipCode:14}&&PlainEquipmentLayout.CanWear(d)&&
            armourCatalog.EquipmentRules?.Profile(d.Id)==33&&armourCatalog.BraceletBase(d.Id) is not null&&
            d.RequiredLevel<=xpTable.ConfiguredLevelLimit&&armourCatalog.CanEquip(d.Id,1,Math.Max(1,d.RequiredLevel))&&
            rt.Data.ClassStats?.Find(1,(byte)Math.Max(1,d.RequiredLevel)) is not null)
        .OrderBy(d=>d!.RequiredLevel).ThenBy(d=>d!.Id).FirstOrDefault()
        ??throw new InvalidDataException("Missing original fighter bracelet");
    var braceletSaved=rt.Roster.SavedCharacter(800,1,0)!;
    byte braceletFixtureLevel=(byte)Math.Max(1,originalBracelet.RequiredLevel);
    var braceletStats=rt.Data.ClassStats!.Find(1,braceletFixtureLevel)!;
    var braceletCells=braceletSaved.Inventory!.Cells.ToList();
    byte braceletBag=(byte)Enumerable.Range(0,48).First(i=>!braceletCells.Any(c=>c.Box==9&&c.Slot==i));
    braceletCells.Add(new CharacterItemCell(9,braceletBag,originalBracelet.Id,1));
    armourStore.Save(braceletSaved with {Level=braceletFixtureLevel,Experience=xpTable.At(braceletFixtureLevel).PreviousExperience,
        Hp=braceletStats.MaxHp+fixtureFree.Hp,MaxHp=braceletStats.MaxHp+fixtureFree.Hp,
        Spirit=new CharacterSpirit(braceletStats.MaxSp+fixtureFree.Sp,braceletStats.MaxSp+fixtureFree.Sp),
        Inventory=new CharacterInventory(braceletCells.ToArray())});
    var braceletSession=manager.Open(tickets.Issue(new WorldTransferIdentity(800,"braceletfixture",1)),"braceletfixture")!;
    if(braceletSession.Select(0,out var braceletRoute)!=Outcome.Ok||braceletRoute is null)
        throw new InvalidDataException("Missing bracelet route");
    var braceletActive=braceletRoute.Value;
    _=braceletSession.PrepareZoneLoadAck();
    if(!braceletSession.MarkZoneLoadSent(braceletActive)||!braceletSession.CompleteZoneLoad(new FiestaPacket(0x1803,Array.Empty<byte>())))
        throw new InvalidDataException("Bracelet fixture map load failed");
    var braceletBefore=rt.Roster.CaptureOwnedParameters(800,1,braceletActive)!.Value.EquipmentParameters!.Value;
    var expectedBraceletBonus=armourCatalog.BraceletBase(originalBracelet.Id)!.Value;
    var expectedBraceletGrade=armourCatalog.GradeBonus(originalBracelet.Id);
    Check(braceletSession.TryHandleInventoryCommand(new FiestaPacket(0x300F,new[]{braceletBag}),armourSettings,out var braceletEquip)&&
        braceletEquip.Last().Opcode==0x3011&&BinaryPrimitives.ReadUInt16LittleEndian(braceletEquip.Last().Payload.Span)==0x281&&
        braceletEquip.Any(p=>p.Opcode==0x3002&&p.Payload.Length==18&&p.Payload.Span[2]==14)&&
        braceletEquip.Any(p=>p.Opcode==0x1035)&&!braceletEquip.Any(p=>p.Opcode is 0x1C03 or 0x1C05)&&
        rt.Roster.CaptureOwnedParameters(800,1,braceletActive)!.Value.EquipmentParameters is {} braceletAfter&&
        braceletAfter.WcMin==braceletBefore.WcMin+Math.Max(0,originalBracelet.MinPhysical??0)+expectedBraceletBonus.Wc+expectedBraceletGrade.Wc&&
        braceletAfter.MaMin==braceletBefore.MaMin+Math.Max(0,originalBracelet.MinMagic??0)+expectedBraceletBonus.Ma+expectedBraceletGrade.Ma&&
        braceletAfter.Ac==braceletBefore.Ac+Math.Max(0,originalBracelet.PhysicalArmour??0)+expectedBraceletBonus.Ac&&
        braceletAfter.Mr==braceletBefore.Mr+Math.Max(0,originalBracelet.MagicArmour??0)+expectedBraceletBonus.Mr,
        "original bracelet applies level-zero upgrade bonus to authoritative equipment parameters");
    if(braceletSession.Close()!=Outcome.Ok)throw new InvalidDataException("Bracelet fixture close failed");
    var braceletReload=manager.Open(tickets.Issue(new WorldTransferIdentity(800,"braceletfixture",1)),"braceletfixture")!;
    if(braceletReload.Select(0,out var braceletReloadRoute)!=Outcome.Ok||braceletReloadRoute is null)
        throw new InvalidDataException("Bracelet reconnect failed");
    var braceletReconnected=braceletReloadRoute.Value;
    _=braceletReload.PrepareZoneLoadAck();
    Check(braceletReload.MarkZoneLoadSent(braceletReconnected)&&
        braceletReload.CompleteZoneLoad(new FiestaPacket(0x1803,Array.Empty<byte>()))&&
        rt.Roster.CaptureOwnedInventory(800,1,braceletReconnected)!.Cells.Any(c=>c.Box==8&&c.Slot==14&&c.ItemId==originalBracelet.Id)&&
        braceletReload.TryHandleInventoryCommand(new FiestaPacket(0x3012,new byte[]{14,braceletBag}),armourSettings,out var braceletRemove)&&
        BinaryPrimitives.ReadUInt16LittleEndian(braceletRemove.Last().Payload.Span)==0x2C1&&
        rt.Roster.CaptureOwnedParameters(800,1,braceletReconnected)!.Value.EquipmentParameters==braceletBefore&&
        braceletReload.Close()==Outcome.Ok,
        "bracelet reconnects and removal restores the exact former gear profile");
    var optionLengths = new (ushort Opcode,int Length)[] {(0x7010,1024),(0x7011,24),(0x7012,60),
        (0x7013,1),(0x7014,64),(0x7015,392),(0x7016,308)};
    Check(optionLengths.All(p=>WorldCharacterOptions.IsLegacyWrite(new FiestaPacket(p.Opcode,new byte[p.Length])) &&
        !WorldCharacterOptions.IsLegacyWrite(new FiestaPacket(p.Opcode,new byte[p.Length-1])) &&
        !WorldCharacterOptions.IsLegacyWrite(new FiestaPacket(p.Opcode,new byte[p.Length+1]))) &&
        !WorldCharacterOptions.IsLegacyWrite(new FiestaPacket(0x7017,new byte[24])) &&
        !WorldCharacterOptions.IsLegacyWrite(new FiestaPacket(0x7037,new byte[1])),
        "legacy options validate exact body lengths and do not accept DB or improved requests as legacy writes");
    await MultiPlayerScenario(candidate,startPoint);
    await MultiPlayerScenario(candidate,startPoint,healing:true);
    await MultiPlayerScenario(candidate,startPoint,healing:true,reinforcedHealing:true);
    await MultiPlayerScenario(candidate,startPoint,curing:true);
    await MultiPlayerScenario(candidate,startPoint,dispelling:true);
    await MultiPlayerScenario(candidate,startPoint,fieldFixture:(definitions[candidate.DefinitionId].Name,rewardCandidates[candidate.DefinitionId][0]));
    await MultiPlayerScenario(candidate,startPoint,(definitions[candidate.DefinitionId].Name,
        rewardCandidates[candidate.DefinitionId][0],genericSkills.Find(4120)!.Effects.Single()));
    Check(ZoneAbnormalStateCodec.PeriodicDamage(1,55,1,0,1).Payload.Length==13,
        "native periodic damage packet can represent a lethal zero HP pulse");
    // Owned, isolated server/session integration with original mount data,
    // a deterministic calendar, and real persistent inventory. No native client.
    var rideUse=rt.Data.CombatSkills?.RideUseTiming??throw new InvalidDataException("Missing native UseRide timing");
    var rideCalendar=new DateTimeOffset(2026,12,15,12,0,0,TimeSpan.Zero);
    var rideWorld=new CatalogCombatWorld(CurseTestMap);
    rideWorld.ConfigureClassicRiding(mountMovement,rt.Data.InventoryItems,rideUse,m=>m==901,()=>rideCalendar);
    rideWorld.Register(901);rideWorld.Register(902);
    var rideFolder=Path.Combine(temporary.FullName,"classic-ride");
    var rideStore=new JsonCombatCharacterStore(rideFolder);
    var rideRoster=new AccountCharacterRoster(rideFolder,rideWorld,rideStore,rt.Data.Experience,
        classStats:rt.Data.ClassStats,combatSkills:rt.Data.CombatSkills,parameterItems:rt.Data.InventoryItems,
        freeStatCatalog:rt.Data.FreeStats);
    const long rideAccount=9841;
    const int rideCharacter=1;
    var rideItemCatalog=rt.Data.InventoryItems!;
    byte rideLevel=checked((byte)Math.Max(1,classicItem.RequiredLevel));
    var rideStats=rt.Data.ClassStats!.Find(1,rideLevel)??throw new InvalidDataException("No original fighter mount level");
    if(rideRoster.Create(rideAccount,1,0,rideCharacter,"RideTester",901,new(20,20),start.Hp,look,kit,0)!=Outcome.Ok)
        throw new InvalidDataException("Riding fixture creation failed");
    var rideSave=rideStore.Load(rideCharacter)!;
    rideStore.Save(rideSave with {Level=rideLevel,Experience=rt.Data.Experience!.At(rideLevel).PreviousExperience,
        Hp=rideStats.MaxHp,MaxHp=rideStats.MaxHp,Spirit=new CharacterSpirit(rideStats.MaxSp,rideStats.MaxSp),
        LearnedSkills=(rideSave.LearnedSkills??kit.SkillIds).Append(rideUse.Id).Distinct().ToArray()});
    var rideTickets=new WorldTransferStore();
    var rideManager=new WorldSessions(rideTickets,rideRoster,1);
    var rideSession=rideManager.Open(rideTickets.Issue(new WorldTransferIdentity(rideAccount,"ridefixture",1)),"ridefixture")!;
    if(rideSession.Select(0,out var initialRideRoute)!=Outcome.Ok||initialRideRoute is null)throw new InvalidDataException("Riding admission failed");
    var rideRoute=initialRideRoute.Value;
    _=rideSession.PrepareZoneLoadAck();
    if(!rideSession.MarkZoneLoadSent(rideRoute)||!rideSession.CompleteZoneLoad(new FiestaPacket(0x1803,Array.Empty<byte>())))
        throw new InvalidDataException("Riding map load failed");
    var rideFood=rideItemCatalog.FindByIndex(classicColl.FeedIndex)!;
    if(rideRoster.GrantLaboratoryItem(rideAccount,1,rideRoute,classicItem.Id,1,rideItemCatalog,48)!=Outcome.Ok||
        rideRoster.GrantLaboratoryItem(rideAccount,1,rideRoute,rideFood.Id,1,rideItemCatalog,48)!=Outcome.Ok)
        throw new InvalidDataException("Riding owned inventory grant failed");
    var rideCell=rideRoster.CaptureOwnedInventory(rideAccount,1,rideRoute)!.Cells.Single(c=>c.ItemId==classicItem.Id);
    var foodCell=rideRoster.CaptureOwnedInventory(rideAccount,1,rideRoute)!.Cells.Single(c=>c.ItemId==rideFood.Id);
    var rideSettings=new ZoneInventorySettings(rt.Settings.Attributes,rideItemCatalog);
    var rideRequest=new FiestaPacket(0x3015,new[]{checked((byte)rideCell.Slot),(byte)9});
    rideWorld.Tick(0);
    Check(rideSession.TryHandleSkillScrollUse(rideRequest,rideSettings,0,out var castRide)&&
        castRide.Any(p=>p.Opcode==0x2047&&BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span)==mountMovement.Timing(0).Cast(classicColl.CastMs))&&
        rideWorld.MovementSpeed(rideRoute)==CharacterMovementSpeed.Normal&&
        rideRoster.MoveOwnedBagStack(rideAccount,1,rideRoute,rideCell.Slot,47)==Outcome.Blocked,
        "owned classic ride reserves native cast, locks bag and grants no premature speed");
    Check(rideSession.TryHandleItemUseAbort(new FiestaPacket(0x3019,Array.Empty<byte>()),out var abortRide)&&
        abortRide.Any(p=>p.Opcode==0x2048)&&!rideRoster.OwnedRideCasting(rideAccount,1,rideRoute)&&
        rideRoster.OwnedRide(rideAccount,1,rideRoute) is null,
        "classic cast cancellation releases reservation without mounting");
    if(!rideSession.TryHandleSkillScrollUse(rideRequest,rideSettings,0,out var recastRide)||!recastRide.Any(p=>p.Opcode==0x2047))
        throw new InvalidDataException("Riding recast failed");
    int rideNow=mountMovement.Timing(0).Cast(classicColl.CastMs)/100;
    if(rideNow>0)rideWorld.Tick(rideNow);
    var mountedRidePackets=rideSession.TickSkillScroll(rideSettings,rideNow);
    var activeRide=rideRoster.OwnedRide(rideAccount,1,rideRoute)??throw new InvalidDataException("Native ride did not mount");
    var rideExpectedSpeed=mountMovement.RidingSpeed(classicItem.IndexName,0,CharacterMovementSpeed.Normal)!.Value;
    Check(mountedRidePackets.Any(p=>p.Opcode==0x203F)&&mountedRidePackets.Any(p=>p.Opcode==0x2048)&&
        mountedRidePackets.Any(p=>p.Opcode==0x2046)&&rideWorld.MovementSpeed(rideRoute)==rideExpectedSpeed&&
        rideWorld.AttackRestricted(rideRoute)&&activeRide.Attributes.DuringRide&&activeRide.Attributes.DeleteTime!=0,
        "completed native mount changes authoritative movement, combat and owner packets");
    Check(rideStore.Load(rideCharacter)!.Inventory!.Cells.Single(c=>c.ItemId==classicItem.Id).Riding==activeRide.Attributes,
        "mounted item and original lifetime committed durably");
    var rideBrief=ZonePlayerSightCodec.EncodeRecord(rideRoster.List(rideAccount,1).Single(),rideWorld.Capture(rideRoute),
        rideRoster.CaptureOwnedInventory(rideAccount,1,rideRoute)!,1,0,rideItemCatalog);
    Check(rideBrief[31]==6&&BinaryPrimitives.ReadUInt16LittleEndian(rideBrief.AsSpan(80))==activeRide.Handle&&
        ZoneClassicRideCodec.PeerOn(rideRoute.Identity.Handle,activeRide.Handle).Payload.Length==4,
        "original mode-six player brief carries the riding definition handle");
    int hungerBefore=activeRide.Attributes.Hunger;
    if(classicColl.HungerCost>0)
    {
        rideNow+=Math.Max(1,classicColl.HungerTickMs/100);rideWorld.Tick(rideNow);
        _=rideSession.TickSkillScroll(rideSettings,rideNow);
    }
    ushort expectedHunger=(ushort)Math.Max(0,hungerBefore-classicColl.HungerCost);
    Check(rideRoster.OwnedRide(rideAccount,1,rideRoute)!.Attributes.Hunger==expectedHunger,
        "native hunger deadline reduces and clamps the actual mounted item");
    Check(rideSession.TryHandleRideFeed(new FiestaPacket(0x2044,new[]{checked((byte)rideCell.Slot)}),rideSettings,out var badFeed)&&
        badFeed.Any(p=>p.Opcode==0x2045)&&
        rideSession.TryHandleRideFeed(new FiestaPacket(0x2044,new[]{checked((byte)foodCell.Slot)}),rideSettings,out var feedRide)&&
        feedRide.Any(p=>p.Opcode==0x2046)&&
        !rideRoster.CaptureOwnedInventory(rideAccount,1,rideRoute)!.Cells.Any(c=>c.ItemId==rideFood.Id)&&
        rideRoster.OwnedRide(rideAccount,1,rideRoute)!.Attributes.Hunger==Math.Min(classicColl.MaxHunger,expectedHunger+classicColl.FeedGauge),
        "only original feed consumes one owned food and raises the durable gauge");
    var beforeLogout=rideRoster.OwnedRide(rideAccount,1,rideRoute)!.Attributes;
    if(rideSession.Close()!=Outcome.Ok)throw new InvalidDataException("Riding close failed");
    var rideReload=rideManager.Open(rideTickets.Issue(new WorldTransferIdentity(rideAccount,"ridefixture",1)),"ridefixture")!;
    if(rideReload.Select(0,out var rideReloadRoute)!=Outcome.Ok||rideReloadRoute is null)
        throw new InvalidDataException("Riding reload failed");
    rideRoute=rideReloadRoute.Value;
    _=rideReload.PrepareZoneLoadAck();
    Check(rideReload.MarkZoneLoadSent(rideRoute)&&rideReload.CompleteZoneLoad(new FiestaPacket(0x1803,Array.Empty<byte>()))&&
        rideRoster.OwnedRide(rideAccount,1,rideRoute)?.Attributes==beforeLogout&&
        rideReload.SyncClassicRide().Any(p=>p.Opcode==0x203F),
        "mounted state, hunger and lifetime survive reconnect and initial projection");
    Check(rideReload.TryHandleSkillScrollUse(rideRequest,rideSettings,rideNow,out var rideOff)&&
        rideOff.Any(p=>p.Opcode==0x2042)&&rideRoster.OwnedRide(rideAccount,1,rideRoute) is null&&
        rideWorld.MovementSpeed(rideRoute)==CharacterMovementSpeed.Normal&&
        !rideWorld.AttackRestricted(rideRoute)&&
        rideRoster.CaptureOwnedInventory(rideAccount,1,rideRoute)!.Cells.Single(c=>c.ItemId==classicItem.Id).Riding?.DuringRide==false,
        "classic dismount restores ordinary mode, speed, combat and inventory access");
    Check(rideRoster.MoveOwnedBagStack(rideAccount,1,rideRoute,rideCell.Slot,47)==Outcome.Ok&&rideReload.Close()==Outcome.Ok,
        "dismounted classic ride can be relocated without losing persistent attributes");
    // Offline hunger fixture changes only the native instance fields.
    var hungryRideSave=rideStore.Load(rideCharacter)!;
    rideStore.Save(hungryRideSave with {Inventory=new CharacterInventory(hungryRideSave.Inventory!.Cells.Select(c=>
        c.ItemId==classicItem.Id?c with {Riding=c.Riding! with {DuringRide=true,Hunger=0}}:c).ToArray())});
    var hungryRideSession=rideManager.Open(rideTickets.Issue(new WorldTransferIdentity(rideAccount,"ridefixture",1)),"ridefixture")!;
    if(hungryRideSession.Select(0,out var hungryRideRouteValue)!=Outcome.Ok||hungryRideRouteValue is null)
        throw new InvalidDataException("Hungry ride admission failed");
    var hungryRideRoute=hungryRideRouteValue.Value;
    _=hungryRideSession.PrepareZoneLoadAck();
    if(!hungryRideSession.MarkZoneLoadSent(hungryRideRoute)||!hungryRideSession.CompleteZoneLoad(new FiestaPacket(0x1803,Array.Empty<byte>())))
        throw new InvalidDataException("Hungry ride map load failed");
    Check(rideWorld.RunRestricted(hungryRideRoute)&&!rideWorld.MovementRestricted(hungryRideRoute)&&
        rideWorld.MovementSpeed(hungryRideRoute)==rideExpectedSpeed,
        "empty mount hunger forbids running but preserves the advertised native walk and run speeds");
    var hungryRideMovement=new ZoneMovementTransport(hungryRideSession);
    var hungryRidePosition=rideWorld.Capture(hungryRideRoute).Position;
    var hungryRidePath=new byte[16];
    BinaryPrimitives.WriteUInt32LittleEndian(hungryRidePath,(uint)hungryRidePosition.X);
    BinaryPrimitives.WriteUInt32LittleEndian(hungryRidePath.AsSpan(4),(uint)hungryRidePosition.Y);
    BinaryPrimitives.WriteUInt32LittleEndian(hungryRidePath.AsSpan(8),(uint)hungryRidePosition.X+3);
    BinaryPrimitives.WriteUInt32LittleEndian(hungryRidePath.AsSpan(12),(uint)hungryRidePosition.Y);
    Check(hungryRideMovement.TryHandle(new FiestaPacket(0x2019,hungryRidePath),out var hungryRun)&&
        hungryRun.Any(p=>p.Opcode==0x201B)&&!hungryRideMovement.IsMoving&&
        hungryRideMovement.TryHandle(new FiestaPacket(0x2017,hungryRidePath),out var hungryWalk)&&
        !hungryWalk.Any(p=>p.Opcode==0x201B)&&hungryRideMovement.IsMoving,
        "hungry classic ride refuses a run command but accepts a walk on the same path");
    var foodUseTiming=rideRoster.ScrollUseTiming??throw new InvalidDataException("Missing native UseSkill feed timing");
    if(rideRoster.GrantLaboratoryItem(rideAccount,1,hungryRideRoute,rideFood.Id,1,rideItemCatalog,48)!=Outcome.Ok||
        rideRoster.GrantLaboratoryItem(rideAccount,1,hungryRideRoute,rideFood.Id,1,rideItemCatalog,48)!=Outcome.Ok)
        throw new InvalidDataException("Native item use food fixture grant failed");
    var ordinaryFeedCell=rideRoster.CaptureOwnedInventory(rideAccount,1,hungryRideRoute)!.Cells.First(c=>c.ItemId==rideFood.Id);
    var ordinaryFeedReq=new FiestaPacket(0x3015,new[]{checked((byte)ordinaryFeedCell.Slot),(byte)9});
    int foodUseNow=rideNow+1;
    rideWorld.Tick(foodUseNow);
    Check(hungryRideSession.TryHandleSkillScrollUse(ordinaryFeedReq,rideSettings,foodUseNow,out var ordinaryFeedReserved)&&
        ordinaryFeedReserved.Count==0&&rideRoster.OwnedRide(rideAccount,1,hungryRideRoute)!.Attributes.Hunger==0&&
        rideRoster.CaptureOwnedInventory(rideAccount,1,hungryRideRoute)!.Cells.Count(c=>c.ItemId==rideFood.Id)==2,
        "native 3015 feed reserves UseSkill without early consumption");
    Check(hungryRideSession.TryHandleItemUseAbort(new FiestaPacket(0x3019,Array.Empty<byte>()),out _)&&
        rideRoster.CaptureOwnedInventory(rideAccount,1,hungryRideRoute)!.Cells.Count(c=>c.ItemId==rideFood.Id)==2,
        "aborted ordinary feed leaves the two food cells untouched");
    if(!hungryRideSession.TryHandleSkillScrollUse(ordinaryFeedReq,rideSettings,foodUseNow,out var ordinaryFeedAgain)||ordinaryFeedAgain.Count!=0)
        throw new InvalidDataException("Ordinary feed reservation failed");
    int ordinaryFeedDue=foodUseNow+foodUseTiming.CastTimeMs/100;
    if(ordinaryFeedDue>foodUseNow)rideWorld.Tick(ordinaryFeedDue);
    var ordinaryFeedPackets=hungryRideSession.TickSkillScroll(rideSettings,ordinaryFeedDue);
    var ordinaryFeedSaved=rideStore.Load(rideCharacter)!;
    Check(ordinaryFeedPackets.Any(p=>p.Opcode==0x301A)&&ordinaryFeedPackets.Any(p=>p.Opcode==0x2046)&&
        ordinaryFeedPackets.Any(p=>p.Opcode==0x3016&&BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span)==0x700)&&
        ordinaryFeedSaved.Inventory!.Cells.Count(c=>c.ItemId==rideFood.Id)==1&&
        ordinaryFeedSaved.Inventory!.Cells.Single(c=>c.ItemId==classicItem.Id).Riding?.Hunger==Math.Min(classicColl.MaxHunger,classicColl.FeedGauge),
        "native 3015 feed completes, consumes one lot, projects hunger and saves atomically");
    Check((foodUseTiming.CooldownMs/100==0||
        ordinaryFeedSaved.SkillCooldowns?.GetValueOrDefault(foodUseTiming.Id)==foodUseTiming.CooldownMs/100&&
        !rideRoster.OwnedUseSkillAvailable(rideAccount,1,hungryRideRoute,ordinaryFeedDue))&&
        hungryRideSession.Close()==Outcome.Ok,
        "feed shares the persisted UseSkill cooldown with skill scrolls");
    var fullFeedSave=rideStore.Load(rideCharacter)!;
    rideStore.Save(fullFeedSave with {Inventory=new CharacterInventory(fullFeedSave.Inventory!.Cells.Select(c=>
        c.ItemId==classicItem.Id?c with {Riding=c.Riding! with {Hunger=classicColl.MaxHunger}}:c).ToArray())});
    var fullFeedSession=rideManager.Open(rideTickets.Issue(new WorldTransferIdentity(rideAccount,"ridefixture",1)),"ridefixture")!;
    if(fullFeedSession.Select(0,out var fullFeedRouteValue)!=Outcome.Ok||fullFeedRouteValue is null)
        throw new InvalidDataException("Full feed admission failed");
    var fullFeedRoute=fullFeedRouteValue.Value;
    _=fullFeedSession.PrepareZoneLoadAck();
    if(!fullFeedSession.MarkZoneLoadSent(fullFeedRoute)||!fullFeedSession.CompleteZoneLoad(new FiestaPacket(0x1803,Array.Empty<byte>())))
        throw new InvalidDataException("Full feed load failed");
    var fullFeedCell=rideRoster.CaptureOwnedInventory(rideAccount,1,fullFeedRoute)!.Cells.Single(c=>c.ItemId==rideFood.Id);
    var fullFeedReq=new FiestaPacket(0x3015,new[]{checked((byte)fullFeedCell.Slot),(byte)9});
    Check(fullFeedSession.TryHandleSkillScrollUse(fullFeedReq,rideSettings,ordinaryFeedDue,out var fullFeedDenied)&&
        fullFeedDenied.Any(p=>p.Opcode==0x3016&&BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span)==0x10c9)&&
        rideRoster.CaptureOwnedInventory(rideAccount,1,fullFeedRoute)!.Cells.Count(c=>c.ItemId==rideFood.Id)==1&&
        (foodUseTiming.CooldownMs/100==0||!rideRoster.OwnedUseSkillAvailable(rideAccount,1,fullFeedRoute,ordinaryFeedDue))&&
        fullFeedSession.Close()==Outcome.Ok,
        "full-gauge native item-use denial preserves food and persisted cooldown after reconnect");
    var originalRideGradeTable=await MovingTable("MoverUpgradeEffect");
    Check(Enumerable.Range(0,mountMovement.GradeCount).All(grade=>
    {
        var row=originalRideGradeTable.Rows[grade];
        var effect=mountMovement.GradeEffect((byte)grade);
        string name=Convert.ToString(row["AbStateIDX"])!;
        return effect.RecoveryTickMs==Convert.ToInt32(row["HPSPRecoveryTick"])&&
            effect.RecoveryPermille==Convert.ToInt32(row["HPSPRecovery"])&&
            effect.DismountState==(name=="-"?null:name)&&effect.DismountStrength==Convert.ToInt32(row["Strength"]);
    }),"all native upgrade grade recovery and dismount state records joined");
    var recoveryFormula=new RidingGradeEffect(1000,100,null,0);
    Check(recoveryFormula.RecoveryDue(50)==61&&recoveryFormula.Recover(10,100)==20&&
        recoveryFormula.Recover(99,100)==100&&recoveryFormula.Recover(100,100)==100&&
        default(RidingGradeEffect).RecoveryDue(0)==long.MaxValue,
        "native recovery uses strict tick deadline, maximum-based permille and capped resources");
    Check(ClassicRideCastGate.Allows(1,99,100)&&!ClassicRideCastGate.Allows(2,99,100)&&
        ClassicRideCastGate.Allows(2,100,100)&&!ClassicRideCastGate.Allows(3,100,100),
        "native ride mode gate honors exact skill swing deadline only in combat mode");
    // Isolated fixture alters one grade to exercise a positive recovery and
    // executable dismount state. The original catalogue remains unchanged.
    var effectRideTable=await MovingTable("Riding");
    var effectRideGrades=await MovingTable("RareMoverSubRate");
    var effectRideRow=originalRideGradeTable.Rows[0];
    effectRideRow["HPSPRecoveryTick"]=(ushort)1000;
    effectRideRow["HPSPRecovery"]=(ushort)100;
    effectRideRow["AbStateIDX"]="StaBestLowMSScroll";
    effectRideRow["Strength"]=(byte)1;
    var effectMounts=MountMovementCatalog.FromTables(effectRideTable,null,originalRideGradeTable,effectRideGrades);
    var effectRideWorld=new CatalogCombatWorld(CurseTestMap);
    effectRideWorld.ConfigureTbCurses(states,savePolicies);
    effectRideWorld.ConfigureClassicRiding(effectMounts,rideItemCatalog,rideUse,m=>m==901,()=>rideCalendar);
    effectRideWorld.Register(901);
    var effectRideFolder=Path.Combine(temporary.FullName,"classic-ride-effects");
    var effectRideStore=new JsonCombatCharacterStore(effectRideFolder);
    var effectRideRoster=new AccountCharacterRoster(effectRideFolder,effectRideWorld,effectRideStore,rt.Data.Experience,
        classStats:rt.Data.ClassStats,combatSkills:rt.Data.CombatSkills,parameterItems:rideItemCatalog,freeStatCatalog:rt.Data.FreeStats);
    if(effectRideRoster.Create(rideAccount,1,0,rideCharacter,"RideEffects",901,new(20,20),start.Hp,look,kit,0)!=Outcome.Ok)
        throw new InvalidDataException("Ride effect fixture create failed");
    var effectRideSaved=effectRideStore.Load(rideCharacter)!;
    effectRideStore.Save(effectRideSaved with {Level=rideLevel,Experience=rt.Data.Experience!.At(rideLevel).PreviousExperience,
        Hp=1,MaxHp=rideStats.MaxHp,Spirit=new CharacterSpirit(0,rideStats.MaxSp),
        LearnedSkills=(effectRideSaved.LearnedSkills??kit.SkillIds).Append(rideUse.Id).Distinct().ToArray()});
    var effectRideTickets=new WorldTransferStore();
    var effectRideManager=new WorldSessions(effectRideTickets,effectRideRoster,1);
    var effectRideSession=effectRideManager.Open(effectRideTickets.Issue(new WorldTransferIdentity(rideAccount,"rideeffects",1)),"rideeffects")!;
    if(effectRideSession.Select(0,out var effectRideRouteValue)!=Outcome.Ok||effectRideRouteValue is null)
        throw new InvalidDataException("Ride effect fixture admission failed");
    var effectRideRoute=effectRideRouteValue.Value;
    _=effectRideSession.PrepareZoneLoadAck();
    if(!effectRideSession.MarkZoneLoadSent(effectRideRoute)||!effectRideSession.CompleteZoneLoad(new FiestaPacket(0x1803,Array.Empty<byte>())))
        throw new InvalidDataException("Ride effect fixture load failed");
    if(effectRideRoster.GrantLaboratoryItem(rideAccount,1,effectRideRoute,classicItem.Id,1,rideItemCatalog,48)!=Outcome.Ok)
        throw new InvalidDataException("Ride effect fixture grant failed");
    var effectRideSlot=effectRideRoster.CaptureOwnedInventory(rideAccount,1,effectRideRoute)!.Cells.Single(c=>c.ItemId==classicItem.Id).Slot;
    var effectRideUse=new FiestaPacket(0x3015,new[]{checked((byte)effectRideSlot),(byte)9});
    effectRideWorld.Tick(0);
    if(!effectRideSession.TryHandleSkillScrollUse(effectRideUse,rideSettings,0,out var effectRideCast)||!effectRideCast.Any(p=>p.Opcode==0x2047))
        throw new InvalidDataException("Ride effect fixture cast failed");
    int effectRideNow=effectMounts.Timing(0).Cast(classicColl.CastMs)/100;
    if(effectRideNow>0)effectRideWorld.Tick(effectRideNow);
    _=effectRideSession.TickSkillScroll(rideSettings,effectRideNow);
    if(effectRideRoster.OwnedRide(rideAccount,1,effectRideRoute) is null)
        throw new InvalidDataException("Ride effect fixture failed to mount");
    var initialRideResources=effectRideWorld.Capture(effectRideRoute);
    effectRideWorld.Tick(effectRideNow+10);
    _=effectRideSession.TickSkillScroll(rideSettings,effectRideNow+10);
    Check(effectRideWorld.Capture(effectRideRoute).State.Hp==initialRideResources.State.Hp&&
        effectRideWorld.Capture(effectRideRoute).Spirit==initialRideResources.Spirit,
        "grade recovery does not fire at exact native interval boundary");
    effectRideWorld.Tick(effectRideNow+11);
    var gradeRecoveryPackets=effectRideSession.TickSkillScroll(rideSettings,effectRideNow+11);
    var recoveredRideResources=effectRideWorld.Capture(effectRideRoute);
    int expectedRideHp=recoveryFormula.Recover(initialRideResources.State.Hp,initialRideResources.State.MaxHp);
    var initialRideSp=initialRideResources.Spirit!.Value;
    int expectedRideSp=recoveryFormula.Recover(initialRideSp.Current,initialRideSp.Maximum);
    var durableRideResources=effectRideStore.Load(rideCharacter)!;
    Check(recoveredRideResources.State.Hp==expectedRideHp&&recoveredRideResources.Spirit?.Current==expectedRideSp&&
        durableRideResources.Hp==expectedRideHp&&durableRideResources.Spirit?.Current==expectedRideSp&&
        gradeRecoveryPackets.Any(p=>p.Opcode==0x240E)&&gradeRecoveryPackets.Any(p=>p.Opcode==0x240F),
        "grade recovery commits HP and SP together and emits resource projection");
    Check(effectRideSession.TryHandleSkillScrollUse(effectRideUse,rideSettings,effectRideNow+11,out var gradeRideOff)&&
        gradeRideOff.Any(p=>p.Opcode==0x2042)&&
        effectRideWorld.Capture(effectRideRoute).AbnormalStates?.Any(s=>s.Profile.Definition.Name=="StaBestLowMSScroll")==true&&
        effectRideStore.Load(rideCharacter)!.Inventory!.Cells.Single(c=>c.ItemId==classicItem.Id).Riding?.DuringRide==false,
        "dismount applies grade's abnormal state through the existing executable registry");
    Check(effectRideSession.Close()==Outcome.Ok,"grade effect fixture checkpoints and closes");
    // Verify native binding authority row selection for every represented
    // classic mount. Use the actual original permission table as oracle.
    var rideAuthority=await MovingTable("BelongTypeInfo");
    var rideAuthorityRows=rideAuthority.Rows.ToDictionary(row=>Convert.ToInt32(row["BT_Inx"]));
    var allClassicItems=mountMovement.ClassicRides.Select(d=>rideItemCatalog.FindByIndex(d.ItemIndex))
        .OfType<InventoryItemDefinition>().Where(d=>d.ClassicRide is not null&&d.BelongType.HasValue).ToArray();
    Check(allClassicItems.Length>0&&allClassicItems.All(d=>
    {
        var row=rideAuthorityRows[d.BelongType!.Value];
        bool bind=Convert.ToInt32(row["PutOnBelonged"])!=0;
        bool boundAllowed=Convert.ToInt32(row["NoDrop"])==0;
        bool unboundAllowed=Convert.ToInt32(rideAuthorityRows[bind?0:d.BelongType.Value]["NoDrop"])==0;
        return rideItemCatalog.CanDrop(d.Id,true)==boundAllowed&&rideItemCatalog.CanDrop(d.Id,false)==unboundAllowed;
    }),"native put-on binding selects row zero only while unbound");
    var groundRideDefinition=allClassicItems.FirstOrDefault(d=>rideItemCatalog.CanDrop(d.Id,false));
    var groundRideAttr=new RidingItemAttributes(12,Hp:123456,RareFailCount:5,Grade:2,RideNumber:7)
        .StartLifetime(4,rideCalendar);
    var groundRideReward=new MapItemReward(classicItem.Id,1){Attributes=groundRideAttr};
    var emptyRideBag=new CharacterInventory(Array.Empty<CharacterItemCell>());
    Check(emptyRideBag.PlanLootPickup(groundRideReward,classicItem,48,out var pickedRideBag,out var pickedRideCell)==Outcome.Ok&&
        pickedRideCell?.Riding==groundRideAttr&&pickedRideBag!.Cells.Single().Riding!.Encode().SequenceEqual(groundRideAttr.Encode()),
        "typed ground reward preserves every riding instance attribute");
    Check(emptyRideBag.PlanLootPickup(groundRideReward with {Lot=2},classicItem,48,out _,out _)==Outcome.Invalid&&
        emptyRideBag.PlanLootPickup(groundRideReward with {Attributes=groundRideAttr with {DuringRide=true}},classicItem,48,out _,out _)==Outcome.Invalid&&
        emptyRideBag.PlanLootPickup(groundRideReward with {ItemId=rideFood.Id},rideFood,48,out _,out _)==Outcome.Invalid,
        "typed mount attributes reject stacks, active mounts and unrelated item classes");
    Check(emptyRideBag.PlanLootPickup(new MapItemReward(classicItem.Id,1),classicItem,48,out _,out var freshRideCell)==Outcome.Ok&&
        freshRideCell is not null&&freshRideCell.Riding==classicItem.NewRidingAttributes&&freshRideCell.Riding!=groundRideAttr,
        "new monster drop initializes attributes only when no existing instance is attached");
    // On real data, exercise the entire owned 3007/3C02/3009 roundtrip
    // using an original mount allowed by IA_CanDrop. If none are tradable,
    // verify the refusal path instead of manufacturing a permissive rule.
    var groundRideItem=groundRideDefinition??classicItem;
    var groundRideSaved=rideStore.Load(rideCharacter)!;
    rideStore.Save(groundRideSaved with {Inventory=new CharacterInventory(groundRideSaved.Inventory!.Cells
        .Where(c=>c.Riding is null&&!(c.Box==9&&c.Slot==47)).Append(
            new CharacterItemCell(9,47,groundRideItem.Id,1){Riding=groundRideAttr}).ToArray())});
    var groundRideSession=rideManager.Open(rideTickets.Issue(new WorldTransferIdentity(rideAccount,"ridefixture",1)),"ridefixture")!;
    if(groundRideSession.Select(0,out var groundRideRouteValue)!=Outcome.Ok||groundRideRouteValue is null)
        throw new InvalidDataException("Ground ride admission failed");
    var groundRideRoute=groundRideRouteValue.Value;
    _=groundRideSession.PrepareZoneLoadAck();
    if(!groundRideSession.MarkZoneLoadSent(groundRideRoute)||!groundRideSession.CompleteZoneLoad(new FiestaPacket(0x1803,Array.Empty<byte>())))
        throw new InvalidDataException("Ground ride load failed");
    var groundRideBody=new byte[14];
    BinaryPrimitives.WriteUInt16LittleEndian(groundRideBody,new ZoneItemAddress(9,47).Packed);
    BinaryPrimitives.WriteUInt32LittleEndian(groundRideBody.AsSpan(2),1);
    var groundRideRequest=new FiestaPacket(0x3007,groundRideBody);
    bool beganGroundRide=groundRideSession.TryBeginItemDrop(groundRideRequest,rideSettings,null,out var groundRideMenu);
    Check(beganGroundRide&&groundRideMenu.Any(p=>p.Opcode==0x3008&&
        BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span)==(groundRideDefinition is null?0x30D:0x301))&&
        rideRoster.CaptureOwnedInventory(rideAccount,1,groundRideRoute)!.Cells.Any(c=>c.Slot==47&&c.Riding==groundRideAttr),
        "native drop authority and confirmation leave owned instance untouched until acceptance");
    if(groundRideDefinition is not null)
    {
        Check(groundRideSession.TryConfirmItemDrop(new FiestaPacket(0x3C02,new byte[]{0}),rideSettings,null,out var groundRideRemove)&&
            groundRideRemove.Any(p=>p.Opcode==0x3001)&&
            !rideStore.Load(rideCharacter)!.Inventory!.Cells.Any(c=>c.Box==9&&c.Slot==47)&&
            rideRoster.CaptureOwnedVisibleItemDrops(rideAccount,1,groundRideRoute,1000)!.Single().Item?.Attributes==groundRideAttr,
            "confirmed drop saves removal and ground ownership of the exact instance");
        var groundRideSight=groundRideSession.SyncItemSight(1000);
        var groundRideAdd=groundRideSight.Single(p=>p.Opcode==0x1C0B);
        var groundRidePickup=new byte[2];groundRideAdd.Payload.Span.Slice(1,2).CopyTo(groundRidePickup);
        Check(groundRideSession.TryHandlePickupCommand(new FiestaPacket(0x3009,groundRidePickup),rideSettings,1000,out var groundRideReturn)&&
            groundRideReturn.Any(p=>p.Opcode==0x3001&&p.Payload.Length==25&&p.Payload.Span[6..].SequenceEqual(groundRideAttr.Encode()))&&
            rideStore.Load(rideCharacter)!.Inventory!.Cells.Single(c=>c.ItemId==groundRideItem.Id).Riding==groundRideAttr&&
            rideRoster.CaptureOwnedVisibleItemDrops(rideAccount,1,groundRideRoute,1000)!.Count==0,
            "ground pickup restores all 19 bytes and durable original expiration exactly once");
        Check(groundRideSession.TryHandlePickupCommand(new FiestaPacket(0x3009,groundRidePickup),rideSettings,1000,out var duplicateGroundRide)&&
            duplicateGroundRide.All(p=>p.Opcode!=0x3001)&&
            rideStore.Load(rideCharacter)!.Inventory!.Cells.Count(c=>c.ItemId==groundRideItem.Id)==1,
            "old ground handle cannot duplicate the restored mount");
    }
    else
    {
        Check(!groundRideMenu.Any(p=>p.Opcode==0x3C01),"no original tradable mount: confirmation withheld");
        Check(rideRoster.CaptureOwnedVisibleItemDrops(rideAccount,1,groundRideRoute,1000)!.Count==0,"no ground object on refusal");
        Check(rideStore.Load(rideCharacter)!.Inventory!.Cells.Single(c=>c.ItemId==groundRideItem.Id).Riding==groundRideAttr,
            "refused drop preserves the exact durable attributes");
    }
    // Original data may disallow every classic mount. Independently
    // exercise the permitted path with one isolated authority table row.
    // The production catalogue, world data and original permission remain untouched.
    var allowedRideAuthority=await MovingTable("BelongTypeInfo");
    int allowedRideBt=groundRideItem.BelongType!.Value;
    if(Convert.ToInt32(rideAuthorityRows[allowedRideBt]["PutOnBelonged"])!=0)allowedRideBt=0;
    allowedRideAuthority.Rows.Single(row=>Convert.ToInt32(row["BT_Inx"])==allowedRideBt)["NoDrop"]=(byte)0;
    var allowedRideItems=InventoryItemCatalog.FromTables(movingItemsTable,movingMatrix,movingClass,await MovingTable("WeaponAttrib"),allowedRideAuthority);
    allowedRideItems.ConfigureClassicRiding(mountMovement);
    var allowedRideSettings=new ZoneInventorySettings(cell=>Na2016PlainStarterAttributes.Resolve(allowedRideItems,cell),allowedRideItems);
    Check(allowedRideItems.CanDrop(groundRideItem.Id,false)&&
        rideItemCatalog.CanDrop(groundRideItem.Id,false)==(groundRideDefinition is not null),
        "isolated allowed fixture leaves original production authority unchanged");
    var allowedRideCell=rideRoster.CaptureOwnedInventory(rideAccount,1,groundRideRoute)!.Cells.Single(c=>c.ItemId==groundRideItem.Id);
    byte[] AllowedRideDropBody(ushort slot)
    {
        var body=new byte[14];
        BinaryPrimitives.WriteUInt16LittleEndian(body,new ZoneItemAddress(9,slot).Packed);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(2),1);
        return body;
    }
    var allowedRideRequest=new FiestaPacket(0x3007,AllowedRideDropBody(allowedRideCell.Slot));
    Check(groundRideSession.TryBeginItemDrop(allowedRideRequest,allowedRideSettings,null,out var allowedRideMenu)&&
        allowedRideMenu.Any(p=>p.Opcode==0x3C01)&&
        groundRideSession.TryConfirmItemDrop(new FiestaPacket(0x3C02,new byte[]{1}),allowedRideSettings,null,out var allowedRideCancel)&&
        allowedRideCancel.All(p=>p.Opcode!=0x3001)&&
        rideStore.Load(rideCharacter)!.Inventory!.Cells.Single(c=>c.ItemId==groundRideItem.Id).Riding==groundRideAttr,
        "controlled allowed mount cancellation preserves its durable inventory instance");
    Check(groundRideSession.TryBeginItemDrop(allowedRideRequest,allowedRideSettings,null,out _)&&
        groundRideSession.TryConfirmItemDrop(new FiestaPacket(0x3C02,new byte[]{0}),allowedRideSettings,null,out var allowedRideRemove)&&
        allowedRideRemove.Any(p=>p.Opcode==0x3001)&&
        !rideStore.Load(rideCharacter)!.Inventory!.Cells.Any(c=>c.ItemId==groundRideItem.Id)&&
        rideRoster.CaptureOwnedVisibleItemDrops(rideAccount,1,groundRideRoute,1000)!.Single().Item?.Attributes==groundRideAttr,
        "controlled allowed mount commits exact instance onto ground");
    var allowedRideAdd=groundRideSession.SyncItemSight(1000).Single(p=>p.Opcode==0x1C0B);
    var allowedRidePickup=new byte[2];allowedRideAdd.Payload.Span.Slice(1,2).CopyTo(allowedRidePickup);
    Check(groundRideSession.TryHandlePickupCommand(new FiestaPacket(0x3009,allowedRidePickup),allowedRideSettings,1000,out var allowedRideReturn)&&
        allowedRideReturn.Any(p=>p.Opcode==0x3001&&p.Payload.Length==25&&p.Payload.Span[6..].SequenceEqual(groundRideAttr.Encode()))&&
        rideStore.Load(rideCharacter)!.Inventory!.Cells.Single(c=>c.ItemId==groundRideItem.Id).Riding==groundRideAttr&&
        rideRoster.CaptureOwnedVisibleItemDrops(rideAccount,1,groundRideRoute,1000)!.Count==0,
        "controlled allowed mount pickup restores all 19 bytes and original lifetime");
    Check(groundRideSession.TryHandlePickupCommand(new FiestaPacket(0x3009,allowedRidePickup),allowedRideSettings,1000,out var allowedRideDuplicate)&&
        allowedRideDuplicate.All(p=>p.Opcode!=0x3001)&&
        rideStore.Load(rideCharacter)!.Inventory!.Cells.Count(c=>c.ItemId==groundRideItem.Id)==1,
        "controlled allowed mount pickup rejects duplicate ground handle");
    var expiryRideCell=rideRoster.CaptureOwnedInventory(rideAccount,1,groundRideRoute)!.Cells.Single(c=>c.ItemId==groundRideItem.Id);
    if(!groundRideSession.TryBeginItemDrop(new FiestaPacket(0x3007,AllowedRideDropBody(expiryRideCell.Slot)),allowedRideSettings,null,out _)||
        !groundRideSession.TryConfirmItemDrop(new FiestaPacket(0x3C02,new byte[]{0}),allowedRideSettings,null,out _))
        throw new InvalidDataException("Expiry ground mount fixture failed");
    var expiryRideDrop=rideRoster.CaptureOwnedVisibleItemDrops(rideAccount,1,groundRideRoute,1000)!.Single();
    _=groundRideSession.SyncItemSight(1000);
    rideCalendar=rideCalendar.AddHours(4);
    Check(rideRoster.CaptureOwnedVisibleItemDrops(rideAccount,1,groundRideRoute,1000)!.Count==0&&
        groundRideSession.SyncItemSight(1000).Any(p=>p.Opcode==0x1805)&&
        rideRoster.LootOwnedItem(rideAccount,1,groundRideRoute,expiryRideDrop.Id,125,allowedRideItems,48)==Outcome.Invalid&&
        !rideStore.Load(rideCharacter)!.Inventory!.Cells.Any(c=>c.ItemId==groundRideItem.Id),
        "mount expiring on ground disappears from sight and cannot be revived by pickup");
    Check(groundRideSession.Close()==Outcome.Ok,"ground riding scenario closes cleanly");
    // Original ActionIndex 49/79/109 applied through the trusted world
    // producer. Real owned sessions exercise self and observer projections.
    var playerPush=AbnormalEffectProfile.Resolve(states,"StaKnockBack",1,1000,true)!;
    var playerPull=AbnormalEffectProfile.Resolve(states,"StaFatalKnockBack",1,1000,true)!;
    var playerFieldPull=AbnormalEffectProfile.Resolve(states,"StaAwayBackSpot",1,1000,true)!;
    var playerForceNav=new SwitchableForcedNavigation();
    var playerForceWorld=new CatalogCombatWorld(mapId=>new CatalogCombatMap(mapId,64,rt.Data.Mobs,rt.Data.Weapons,
        playerForceNav,(_,_,_)=>true,_=>new PlayerAttackRules(50,5,1000),
        _=>new PhysicalAttackProfile(60,3000,4000,4000),_=>throw new Exception("Unexpected forced fixture damage"),
        (mob,weapon)=>new MobRuntimeRules(mob.Strength??0,weapon.Range,new(3,10,5),new(2,5),1),
        0,playerMovementSpeed:CharacterMovementSpeed.Normal));
    playerForceWorld.ConfigureTbCurses(states,savePolicies);playerForceWorld.Register(901);playerForceWorld.Register(902);
    var playerForceFolder=Path.Combine(temporary.FullName,"player-force");
    var playerForceStore=new JsonCombatCharacterStore(playerForceFolder);
    var playerForceRoster=new AccountCharacterRoster(playerForceFolder,playerForceWorld,playerForceStore,rt.Data.Experience,
        classStats:rt.Data.ClassStats,combatSkills:rt.Data.CombatSkills,parameterItems:rideItemCatalog,freeStatCatalog:rt.Data.FreeStats);
    const long forceVictimAccount=9851,forceCasterAccount=9852;
    if(playerForceRoster.Create(forceVictimAccount,1,0,1,"ForceVictim",901,new(100,100),start.Hp,look,kit,0)!=Outcome.Ok||
        playerForceRoster.Create(forceCasterAccount,1,0,2,"ForceCaster",901,new(20,100),start.Hp,look,kit,0)!=Outcome.Ok)
        throw new InvalidDataException("Forced movement fixture creation failed");
    var forceTickets=new WorldTransferStore();
    var forceManager=new WorldSessions(forceTickets,playerForceRoster,1);
    var forceVictim=forceManager.Open(forceTickets.Issue(new WorldTransferIdentity(forceVictimAccount,"forcevictim",1)),"forcevictim")!;
    var forceCaster=forceManager.Open(forceTickets.Issue(new WorldTransferIdentity(forceCasterAccount,"forcecaster",1)),"forcecaster")!;
    if(forceVictim.Select(0,out var forcedVictimRouteValue)!=Outcome.Ok||forcedVictimRouteValue is null||
        forceCaster.Select(0,out var forcedCasterRouteValue)!=Outcome.Ok||forcedCasterRouteValue is null)
        throw new InvalidDataException("Forced movement admission failed");
    var forcedVictimRoute=forcedVictimRouteValue.Value;var forcedCasterRoute=forcedCasterRouteValue.Value;
    _=forceVictim.PrepareZoneLoadAck();_=forceCaster.PrepareZoneLoadAck();
    if(!forceVictim.MarkZoneLoadSent(forcedVictimRoute)||!forceVictim.CompleteZoneLoad(new FiestaPacket(0x1803,Array.Empty<byte>()))||
        !forceCaster.MarkZoneLoadSent(forcedCasterRoute)||!forceCaster.CompleteZoneLoad(new FiestaPacket(0x1803,Array.Empty<byte>())))
        throw new InvalidDataException("Forced movement fixture map load failed");
    var playerForceTransport=new ZoneMovementTransport(forceVictim);
    bool offScopeDoorRejected=false;
    try{playerForceWorld.SetMapDoor(901,"TestGate",false);}catch(InvalidOperationException){offScopeDoorRejected=true;}
    Check(offScopeDoorRejected,"dynamic door cannot mutate outside owning map actor");
    playerForceWorld.InMap(901,()=>
    {
        playerForceWorld.AdvanceMobMovement(901,0);playerForceWorld.TickMap(901,0,true);
        _=forceCaster.SyncPlayerSight(1000);
        Check(!playerForceWorld.TryApplyPlayerState(forcedVictimRoute,playerPush,default,0)&&
            !playerForceWorld.TryApplyPlayerState(forcedVictimRoute,playerFieldPull,forcedCasterRoute.Identity,0)&&
            playerForceWorld.Capture(forcedVictimRoute).ForcedRevision==0,
            "forced player states require real caster or validated field center");
        Check(playerForceWorld.TryApplyPlayerState(forcedVictimRoute,playerPush,forcedCasterRoute.Identity,0)&&
            playerForceWorld.Capture(forcedVictimRoute).ForcedMotion is {Plan.Backward:true}&&
            playerForceWorld.Capture(forcedVictimRoute).Position==new PursuitPoint(100,100)&&
            playerForceWorld.MovementRestricted(forcedVictimRoute)&&playerForceWorld.AttackRestricted(forcedVictimRoute),
            "native player knockback reserves movement and cancels ordinary motion before first pulse");
        var firstForce=playerForceWorld.Capture(forcedVictimRoute).ForcedMotion!.Value;
        var ownerForcePackets=playerForceTransport.AdvanceTo(0);
        var peerForcePackets=forceCaster.SyncPlayerSight(1000);
        Check(ownerForcePackets.Count(p=>p.Opcode==0x2069)==1&&ownerForcePackets.Any(p=>p.Opcode==0x2456)&&
            peerForcePackets.Count(p=>p.Opcode==0x2069)==1&&peerForcePackets.Any(p=>p.Opcode==0x2456)&&
            !peerForcePackets.Any(p=>p.Opcode is 0x2018 or 0x201A),
            "owner and visible peer receive native reinforced motion and cancellation exactly once");
        playerForceWorld.AdvanceMobMovement(901,25);
        var forcedAt25=playerForceWorld.Capture(forcedVictimRoute).Position;
        Check(forcedAt25==firstForce.Plan.PositionAt(firstForce.Plan.StartedAtMilliseconds+25)&&
            !playerForceTransport.AdvanceTo(25).Any(p=>p.Opcode==0x2069)&&
            !forceCaster.SyncPlayerSight(1000).Any(p=>p.Opcode is 0x2069 or 0x2018 or 0x201A)&&
            !playerForceWorld.AdvanceMobMovement(901,25)&&playerForceWorld.Capture(forcedVictimRoute).Position==forcedAt25,
            "25 ms forced motion is cumulative, duplicate clock and ordinary packet projection do not double advance");
        var forcedStopBody=new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(forcedStopBody,(uint)forcedAt25.X);
        BinaryPrimitives.WriteUInt32LittleEndian(forcedStopBody.AsSpan(4),(uint)forcedAt25.Y);
        Check(playerForceTransport.TryHandle(new FiestaPacket(0x2012,forcedStopBody),out var ignoredForcedStop)&&ignoredForcedStop.Count==0&&
            playerForceWorld.Capture(forcedVictimRoute).ForcedMotion==firstForce&&
            playerForceWorld.MoveElapsed(forcedVictimRoute,new(1,1),25,true)==Outcome.Blocked,
            "client stop and normal movement cannot cancel server-owned displacement");
        Check(playerForceWorld.TryApplyPlayerState(forcedVictimRoute,playerPush,forcedCasterRoute.Identity,0)&&
            playerForceWorld.Capture(forcedVictimRoute).ForcedMotion is {} secondForce&&secondForce.Revision!=firstForce.Revision&&
            secondForce.Plan.Origin==forcedAt25&&playerForceTransport.AdvanceTo(25).Any(p=>p.Opcode==0x2069)&&
            forceCaster.SyncPlayerSight(1000).Any(p=>p.Opcode==0x2069),
            "replacement force begins at current authoritative point and announces a distinct revision");
        Check(playerForceWorld.MapDoorNames(901).SequenceEqual(new[]{"TestGate"})&&
            !playerForceWorld.SetMapDoor(901,"Unknown",false)&&playerForceWorld.SetMapDoor(901,"TestGate",false)&&
            playerForceWorld.MapDoorOpen(901,"TestGate")==false,"owning map changes dynamic obstacle through trusted navigation capability");
        playerForceWorld.AdvanceMobMovement(901,50);
        Check(playerForceWorld.Capture(forcedVictimRoute).ForcedMotion is null&&
            playerForceWorld.Capture(forcedVictimRoute).Position==forcedAt25&&
            playerForceTransport.AdvanceTo(50).Any(p=>p.Opcode==0x2013)&&forceCaster.SyncPlayerSight(1000).Any(p=>p.Opcode==0x2013),
            "dynamic obstruction aborts force without penetrating obstacle and stops both projections");
        Check(playerForceWorld.SetMapDoor(901,"TestGate",true)&&playerForceWorld.MapDoorOpen(901,"TestGate")==true,
            "trusted reopening releases dynamic obstacle");
        playerForceWorld.AdvanceMobMovement(901,2000);playerForceWorld.TickMap(901,20,true);
        Check(playerForceWorld.TryApplyPlayerState(forcedVictimRoute,playerPull,forcedCasterRoute.Identity,0)&&
            playerForceWorld.Capture(forcedVictimRoute).ForcedMotion is {} pullPlan&&!pullPlan.Plan.Backward&&
            pullPlan.Plan.Destination.X<forcedAt25.X&&pullPlan.Plan.Destination.X>=20,
            "native attraction moves toward caster and keeps target body clearance");
        var pull=playerForceWorld.Capture(forcedVictimRoute).ForcedMotion!.Value;
        playerForceTransport.AdvanceTo(2000);_=forceCaster.SyncPlayerSight(1000);
        long pullClock=2000;
        while(pullClock<pull.Plan.EndMilliseconds)
        {
            pullClock=Math.Min(pullClock+25,pull.Plan.EndMilliseconds);
            playerForceWorld.AdvanceMobMovement(901,pullClock);
        }
        Check(playerForceWorld.Capture(forcedVictimRoute).Position==pull.Plan.Destination&&
            playerForceWorld.Capture(forcedVictimRoute).ForcedMotion is null,
            "native attraction reaches exact endpoint and does not continue past it");
        long nextForceTick=Math.Max(200,(pullClock+2000)/100);
        playerForceWorld.AdvanceMobMovement(901,nextForceTick*100);playerForceWorld.TickMap(901,(int)nextForceTick,true);
        Check(playerForceWorld.TryApplyPlayerState(forcedVictimRoute,playerFieldPull,forcedCasterRoute.Identity,0,fieldCenter:new(300,100))&&
            playerForceWorld.Capture(forcedVictimRoute).ForcedMotion is {} fieldForce&&fieldForce.Plan.Destination.X>pull.Plan.Destination.X,
            "action 109 uses explicit validated field center instead of caster coordinates");
        Check(playerForceWorld.TryApplyPlayerState(forcedVictimRoute,nativeRoot,default,0,durationOverrideTenths:5)&&
            playerForceWorld.Capture(forcedVictimRoute).ForcedMotion is null&&playerForceWorld.MovementRestricted(forcedVictimRoute),
            "native entangle interrupts forced trajectory independently of nominal speed");
        playerForceWorld.AdvanceMobMovement(901,(nextForceTick+20)*100);playerForceWorld.TickMap(901,(int)nextForceTick+20,true);
        if(!playerForceWorld.TryApplyPlayerState(forcedVictimRoute,playerPush,forcedCasterRoute.Identity,0))
            throw new InvalidDataException("Forced logout fixture application failed");
        Check(forceVictim.Close()==Outcome.Ok&&
            playerForceStore.Load(1)!.AbnormalStates?.All(s=>s.StateId!=playerPush.StateId&&s.StateId!=playerPull.StateId&&s.StateId!=playerFieldPull.StateId)!=false&&
            playerForceWorld.RouteOf(1) is null&&forceCaster.Close()==Outcome.Ok,
            "logout removes incarnation-owned travel and never persists a source-less reinforced state");
        return true;
    });
    Console.WriteLine($"{count} unified host checks passed");
    if (count != 466) throw new InvalidOperationException("Unexpected check count");
}
finally { temporary.Delete(recursive: true); }

async Task MultiPlayerScenario(VisibleMob originalTarget,PursuitPoint startPoint,
    (string MobName,MapItemReward Reward,AbnormalEffectProfile State)? lethalFixture=null,bool healing=false,bool curing=false,bool dispelling=false,bool reinforcedHealing=false,
    (string MobName,MapItemReward Reward)? fieldFixture=null)
{
    using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(60));
    var ct=deadline.Token;
    using var listeners=new LocalGameListeners(0,0,0);
    using var loginA=BoundPeer();using var loginB=BoundPeer();
    using var worldA=BoundPeer();using var worldB=BoundPeer();
    using var zoneA=BoundPeer();using var zoneB=BoundPeer();
    using var loginC=BoundPeer();using var worldC=BoundPeer();using var zoneC=BoundPeer();
    string persistence=Path.Combine(temporary.FullName,fieldFixture.HasValue?"multi-field":reinforcedHealing?"multi-heal-passive":healing?"multi-heal":curing?"multi-cure":dispelling?"multi-dispel":lethalFixture.HasValue?"multi-dot":"multi-map");
    var preparation=await RouNPreparation.LoadAsync(dataDirectory,persistence,
        listeners.WorldPort,listeners.ZonePort,includeForest:true,combatSeed:1,dropSeed:62,includeAdjacent:true);
    var runtime=preparation.Runtime;
    int map=preparation.ForestMapId??throw new InvalidDataException("Missing forest");
    string sourceDirectory=dataDirectory;
    if(lethalFixture is {} fixture)
    {
        // Private test copy: the actual reader loads the changed SHN rows.
        // No production skill ID/rank filters or guaranteed drop tables.
        sourceDirectory=Path.Combine(temporary.FullName,"lethal-dot-shn");
        Directory.CreateDirectory(sourceDirectory);
        foreach(string source in Directory.EnumerateFiles(dataDirectory,"*",SearchOption.AllDirectories))
        {
            string dest=Path.Combine(sourceDirectory,Path.GetRelativePath(dataDirectory,source));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(source,dest);
        }
        var parser=new ShnDataProvider(new ShnCrypto(),NullLogger<ShnDataProvider>.Instance);
        string subPath=Path.Combine(sourceDirectory,"SubAbState.shn");
        var subs=await parser.ReadAsync(subPath);
        var sub=subs.Single().Rows.Single(row=>Equals(row["InxName"],fixture.State.SubState.Name)&&
            Convert.ToUInt32(row["Strength"])==fixture.State.Strength);
        sub["KeepTime"]=10000u;
        foreach(string slot in new[]{"A","B","C","D"}){sub["ActionIndex"+slot]=0;sub["ActionArg"+slot]=0u;}
        sub["ActionIndexA"]=26;sub["ActionArgA"]=1000u;
        sub["ActionIndexB"]=67;sub["ActionArgB"]=400u;
        await parser.WriteAsync(subPath,subs);
        string skillPath=Path.Combine(sourceDirectory,"ActiveSkill.shn");
        var skills=await parser.ReadAsync(skillPath);
        var missile=skills.Single().Rows.Single(row=>Convert.ToInt32(row["ID"])==6000);
        missile["StaNameA"]=fixture.State.Definition.Name;
        missile["StaStrengthA"]=fixture.State.Strength;missile["StaSucRateA"]=1000;
        missile["MinMA"]=1;missile["MaxMA"]=1;missile["MinMARate"]=0;missile["MaxMARate"]=0;
        await parser.WriteAsync(skillPath,skills);
        string mobPath=Path.Combine(sourceDirectory,"MobInfo.shn");
        var mobs=await parser.ReadAsync(mobPath);
        mobs.Single().Rows.Single(row=>Convert.ToInt32(row["ID"])==originalTarget.DefinitionId)["MaxHP"]=1000;
        await parser.WriteAsync(mobPath,mobs);
        var data=await GameDataCatalog.LoadAsync(sourceDirectory);
        var definition=data.Mobs.Get(fixture.MobName);
        var loadedSkill=data.CombatSkills!.Find(6000);
        Check(loadedSkill?.Effects.Single().LethalDamagePerTick==400&&definition.MaxHp==1000,
            "TCP fixture reloads edited original SHN through production catalogues");
        var world=new CatalogCombatWorld(id=>
        {
            var combatMap=new CatalogCombatMap(id,64,data.Mobs,data.Weapons,new MagicCheckNavigation(),(_,_,_)=>true,
                _=>new PlayerAttackRules(1000,5,1000),_=>new PhysicalAttackProfile(1,10,1,1){Aim=1000},
                _=>new PhysicalDefenseProfile(1,100,100),
                (mob,weapon)=>new MobRuntimeRules(mob.Strength??0,weapon.Range,new(3,10,5),new(2,5),1,
                    RespawnDelayTenths:30){ItemDrop=fixture.Reward},0,magicRoll:()=>0,mobSkillStatusRoll:()=>999,
                playerMagicDefense:_=>new MagicalDefenseProfile(1,100,100));
            if(id==map)combatMap.Spawn(originalTarget.RuntimeId,fixture.MobName,originalTarget.Position);
            return combatMap;
        });
        world.Register(preparation.MapId);world.Register(map);
        runtime=ServerRuntime.Compose(data,ZoneDataIntegrity.Load(sourceDirectory),world,persistence,
            new LoginWorld(1,"FiestaLab",6),listeners.WorldPort,_=>listeners.ZonePort,
            preparation.Runtime.Settings.Attributes,10000);
    }
    if(fieldFixture is {} field)
    {
        // Private copy of real SHN tables, deterministic damage/geometry for a
        // three-client transport test, not a production skill definition.
        sourceDirectory=Path.Combine(temporary.FullName,"field-shn");
        Directory.CreateDirectory(sourceDirectory);
        foreach(string source in Directory.EnumerateFiles(dataDirectory,"*",SearchOption.AllDirectories))
        {
            string dest=Path.Combine(sourceDirectory,Path.GetRelativePath(dataDirectory,source));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);File.Copy(source,dest);
        }
        var parser=new ShnDataProvider(new ShnCrypto(),NullLogger<ShnDataProvider>.Instance);
        string skillPath=Path.Combine(sourceDirectory,"ActiveSkill.shn");
        var skills=await parser.ReadAsync(skillPath);
        var missile=skills.Single().Rows.Single(row=>Convert.ToInt32(row["ID"])==6000);
        missile["First"]=4;missile["Last"]=0;missile["Area"]=400;missile["TargetNumber"]=2;
        missile["SkillDegree"]=360;missile["CannotInside"]=0;missile["MinMA"]=10000;missile["MaxMA"]=10000;
        missile["MinMARate"]=0;missile["MaxMARate"]=0;
        await parser.WriteAsync(skillPath,skills);
        string mobPath=Path.Combine(sourceDirectory,"MobInfo.shn");
        var mobs=await parser.ReadAsync(mobPath);
        var mobRow=mobs.Single().Rows.Single(row=>Convert.ToInt32(row["ID"])==originalTarget.DefinitionId);
        mobRow["MaxHP"]=1;mobRow["IsPlayerSide"]=0;
        await parser.WriteAsync(mobPath,mobs);
        var data=await GameDataCatalog.LoadAsync(sourceDirectory);
        Check(data.CombatSkills!.Find(6000) is {IsFieldArea:true,AreaRadius:200,TargetNumber:2}&&
            data.Mobs.Get(field.MobName).KillPermission is {User:true},"field fixture passes production SHN gates");
        startPoint=new(1000,1000);
        var world=new CatalogCombatWorld(id=>
        {
            var combatMap=new CatalogCombatMap(id,64,data.Mobs,data.Weapons,new MagicCheckNavigation(),(_,_,_)=>true,
                _=>new PlayerAttackRules(1000,5,1000),_=>new PhysicalAttackProfile(1,10,1,1){Aim=1000},
                _=>new PhysicalDefenseProfile(1,100,100),
                (mob,weapon)=>new MobRuntimeRules(mob.Strength??0,weapon.Range,new(3,10,5),new(2,5),1,
                    RespawnDelayTenths:300){ItemDrop=field.Reward},0,magicRoll:()=>0,mobSkillStatusRoll:()=>999,
                playerMagicDefense:_=>new MagicalDefenseProfile(1,100,100),fieldAttackLine:(_,_)=>true);
            if(id==map)
            {
                combatMap.Spawn(1,field.MobName,new(850,1000));
                combatMap.Spawn(2,field.MobName,new(1150,1000));
                combatMap.Spawn(3,field.MobName,new(1500,1000));
            }
            return combatMap;
        });
        world.Register(preparation.MapId);world.Register(map);
        runtime=ServerRuntime.Compose(data,ZoneDataIntegrity.Load(sourceDirectory),world,persistence,
            new LoginWorld(1,"FiestaLab",6),listeners.WorldPort,_=>listeners.ZonePort,
            preparation.Runtime.Settings.Attributes,10000);
    }
    var policy=runtime.Data.CreationPolicy;
    var kit=runtime.Data.Characters.Find(16)??throw new InvalidDataException("Missing Mage kit");
    var start=runtime.Data.Characters.Defaults.Find(16)??throw new InvalidDataException("Missing Mage start");
    var appearance=new CharacterAppearance(0,16,1,policy.FreeHair[0],policy.FreeColors[0],policy.FreeFaces[0]);
    const long ownerA=1101,ownerB=1102,ownerC=1103;
    const string accountA="peerone",accountB="peertwo",nameA="MultiAlpha",nameB="MultiBeta";
    const string passwordA="fixture-one",passwordB="fixture-two",version="fixture-version";
    const string accountC="peerthree",nameC="MultiGamma",passwordC="fixture-three";
    int idA=runtime.Roster.AllocateCharacterId(),idB=runtime.Roster.AllocateCharacterId(),idC=runtime.Roster.AllocateCharacterId();
    byte basicClassB=healing||curing?(byte)6:(byte)16;
    byte classB=reinforcedHealing?(byte)10:curing?(byte)7:dispelling?(byte)17:basicClassB;
    var ordinaryKitB=runtime.Data.Characters.Find(basicClassB)??throw new InvalidDataException("Missing peer kit");
    // Pure test provisioning of the native advanced class using its inherited
    // basic inventory. This does not expose a production class-change request.
    var kitB=ordinaryKitB with {Class=classB,Items=ordinaryKitB.Items.Select(i=>i with {Class=classB}).ToArray()};
    var startB=runtime.Data.Characters.Defaults.Find(basicClassB)??throw new InvalidDataException("Missing peer defaults");
    if(runtime.Roster.Create(ownerA,1,0,idA,nameA,map,startPoint,start.Hp,appearance,kit,2)!=Outcome.Ok||
        runtime.Roster.Create(ownerB,1,0,idB,nameB,map,startPoint,startB.Hp,appearance with {Class=classB},kitB,2)!=Outcome.Ok)
        throw new InvalidDataException("Could not provision two legitimate fixture accounts");
    if(fieldFixture.HasValue&&runtime.Roster.Create(ownerC,1,0,idC,nameC,map,new(1150,1000),start.Hp,appearance,kit,2)!=Outcome.Ok)
        throw new InvalidDataException("Third field observer provisioning failed");
    // Use real class-compatible armour and the required original level. This
    // reproduces the dressed character on the production actor TCP path.
    var gearCatalog=runtime.Data.InventoryItems??throw new InvalidDataException("Missing item catalogue");
    var mageArmour=Enumerable.Range(0,ushort.MaxValue).Select(i=>gearCatalog.Find((ushort)i))
        .Where(d=>d is {ItemClass:6 or 8}&&PlainEquipmentLayout.CanWear(d)&&d.RequiredLevel<=3&&
            gearCatalog.CanEquip(d.Id,16,Math.Max(1,d.RequiredLevel)))
        .OrderBy(d=>d!.RequiredLevel).ThenBy(d=>d!.Id).FirstOrDefault()
        ??throw new InvalidDataException("Missing original low-level Mage armour");
    byte gearLevel=(byte)(reinforcedHealing?20:Math.Max(1,mageArmour.RequiredLevel));
    var gearStats=runtime.Data.ClassStats!.Find(16,gearLevel)
        ??throw new InvalidDataException("Missing original class stats");
    var gearStore=new JsonCombatCharacterStore(persistence);
    var gearSaved=gearStore.Load(idA)!;
    gearStore.Save(gearSaved with {Level=gearLevel,Experience=runtime.Data.Experience!.At(gearLevel).PreviousExperience,
        Hp=healing?1:gearStats.MaxHp,MaxHp=gearStats.MaxHp,Spirit=new CharacterSpirit(gearStats.MaxSp,gearStats.MaxSp),
        Inventory=new CharacterInventory(gearSaved.Inventory!.Cells.Append(
            new CharacterItemCell(8,(ushort)mageArmour.EquipCode,mageArmour.Id,1)).ToArray())});
    var skillsB=runtime.Data.CombatSkills!;
    var heal=healing?skillsB.Definitions.First(s=>s.IsSupport&&s.HealAmount>0&&s.Effects.Count==0&&
        s.AllowsSupportTarget(false)&&s.DemandLevel<=125&&skillsB.CanUse(s,6,s.DemandLevel)&&
        skillsB.CanUseWeapon(s,kitB.WeaponId)):null;
    var cure=curing||dispelling?skillsB.Find(curing?(ushort)1660:(ushort)6160)??throw new InvalidDataException("Missing native removal profile"):null;
    var healPassive=reinforcedHealing?runtime.Data.Skills.PassiveScroll("HealReinforce01")
        ??throw new InvalidDataException("Missing native Guardian passive"):null;
    if((heal??cure) is {} support)
    {
        // Test-only acquisition. Use the actual rank, cost, class and equipment.
        byte levelB=checked((byte)Math.Max(support.DemandLevel,healPassive?.DemandLevel??0));
        var statsB=runtime.Data.ClassStats!.Find(classB,levelB)??throw new InvalidDataException("Missing original class stats for support fixture");
        if(!skillsB.CanUse(support,classB,levelB)||!skillsB.CanUseWeapon(support,kitB.WeaponId))
            throw new InvalidDataException("Native class/weapon requirements absent from support fixture");
        gearStore.Save(gearStore.Load(idB)! with {Level=levelB,Experience=runtime.Data.Experience!.At(levelB).PreviousExperience,
            LearnedSkills=new[]{support.Id},LearnedPassiveSkills=healPassive is {} learnedHeal?new[]{learnedHeal.Id}:null,
            Hp=statsB.MaxHp,MaxHp=statsB.MaxHp,Spirit=new CharacterSpirit(statsB.MaxSp,statsB.MaxSp)});
    }
    var accounts=new LoginAccountGate(new[]{
        new RegisteredTestAccount(ownerA,new LocalTestAccount(accountA,Encoding.ASCII.GetBytes(passwordA))),
        new RegisteredTestAccount(ownerB,new LocalTestAccount(accountB,Encoding.ASCII.GetBytes(passwordB))),
        new RegisteredTestAccount(ownerC,new LocalTestAccount(accountC,Encoding.ASCII.GetBytes(passwordC)))});
    var login=new LoginSession(new LoginVersionGate(version),accounts);
    var identities=new Dictionary<IPEndPoint,ZoneAdmissionContext>{
        [(IPEndPoint)zoneA.Client.LocalEndPoint!]=new(ownerA,1,idA,map),
        [(IPEndPoint)zoneB.Client.LocalEndPoint!]=new(ownerB,1,idB,map)};
    if(fieldFixture.HasValue)identities.Add((IPEndPoint)zoneC.Client.LocalEndPoint!,new(ownerC,1,idC,map));
    var failures=new System.Collections.Concurrent.ConcurrentQueue<Exception>();
    var actorDiagnostics=new System.Collections.Concurrent.ConcurrentQueue<string>();
    await using var telemetry=fieldFixture.HasValue?DiagnosticCollector.Start(DiagnosticComponent.ServerHost,
        new DiagnosticOptions(Path.Combine(temporary.FullName,"obs2-field"),StopTimeout:TimeSpan.FromSeconds(15))):null;
    bool telemetryReady=false;
    int expectedSkillSp=0;
    var forbidden=new List<string>();
    var observedClientPackets=new System.Collections.Concurrent.ConcurrentQueue<(bool Received,ushort Opcode,int Length)>();
    void Track(FiestaConnection wire)
    {
        if(telemetry is not null)wire.PacketObserved=(rx,p)=>observedClientPackets.Enqueue((rx,p.Opcode,p.Payload.Length));
    }
    await using var actors=new MapActorRuntime(runtime.World);
    int idleMap=preparation.MapId;
    var occupied=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    using(var release=new ManualResetEventSlim())
    {
        var held=actors.InvokeAsync(idleMap,()=>
        {
            occupied.TrySetResult();return release.Wait(TimeSpan.FromSeconds(5));
        },ct).AsTask();
        try
        {
            await occupied.Task.WaitAsync(ct);
            int before=actors.NowTenths(map);
            using var independenceDeadline=new CancellationTokenSource(TimeSpan.FromSeconds(3));
            while(actors.NowTenths(map)<=before)await Task.Delay(20,independenceDeadline.Token);
            Check(actors.NowTenths(map)>before&&!held.IsCompleted,
                "independent forest metronome advances while another map command is held");
        }
        finally{release.Set();await held;}
    }
    var host=MultiSessionTcpHost.RunAsync(listeners,runtime.Sessions,login,1,
        ()=>new OwnedFixtureSecurity(),()=>new RoutedFixtureZone(identities),
        socket=>new FiestaConnection(socket.GetStream()),socket=>new FiestaConnection(socket.GetStream()),
        async(w,z,session,route,token)=>
        {
            _=await ZoneGameplayTransport.RunActorAsync(w,z,session,actors,fieldFixture.HasValue&&session.AccountId==ownerC?200:10000,500,token,
                preparation.Portals,new ZoneInventorySettings(runtime.Settings.Attributes,runtime.Data.InventoryItems),
                laboratoryAccountId:ownerA,packetDiagnostic:actorDiagnostics.Enqueue);
        },actors,ct,failure:failures.Enqueue,collector:telemetry);
    async Task Send(FiestaConnection peer,ushort opcode,byte[] body)=>
        await peer.WritePacketAsync(new FiestaPacket(opcode,body),ct);
    async Task<FiestaPacket> Expect(FiestaConnection peer,ushort opcode)
    {
        var packet=await peer.ReadPacketAsync(ct);
        if(packet.Opcode!=opcode)throw new InvalidDataException($"multi expected {opcode:X4}, received {packet.Opcode:X4}");
        return packet;
    }
    async Task<FiestaPacket> Until(FiestaConnection peer,Func<FiestaPacket,bool> predicate)
    {
        while(true)
        {
            var packet=await peer.ReadPacketAsync(ct);
            if(predicate(packet))return packet;
        }
    }
    async Task<byte[]> Login(TcpClient peer,string account,string password)
    {
        await peer.ConnectAsync(IPAddress.Loopback,listeners.LoginPort,ct);
        using var wire=new FiestaConnection(peer.GetStream());
        Track(wire);
        await Expect(wire,0x0807);
        byte[] versionBytes=new byte[64];Encoding.ASCII.GetBytes(version).CopyTo(versionBytes,0);
        await Send(wire,0x0C65,versionBytes);
        var challenge=await Expect(wire,0x0C67);
        byte[] credentials=new byte[316];Encoding.ASCII.GetBytes(account).CopyTo(credentials,0);
        Encoding.ASCII.GetBytes(password).CopyTo(credentials,260);
        await Send(wire,0x0C5A,credentials);
        await Send(wire,0x0C04,challenge.Payload.ToArray());
        await Expect(wire,0x0C05);await Expect(wire,0x0C0A);
        await Send(wire,0x0C0B,new byte[]{1});
        var transfer=await Expect(wire,0x0C0C);
        return transfer.Payload.Span[19..].ToArray();
    }
    async Task<(FiestaConnection Wire,ushort Handle)> EnterWorld(TcpClient peer,string account,int id,byte[] ticket)
    {
        await peer.ConnectAsync(IPAddress.Loopback,listeners.WorldPort,ct);
        var wire=new FiestaConnection(peer.GetStream());
        Track(wire);
        try
        {
            await Expect(wire,0x0807);
            byte[] request=new byte[320];Encoding.ASCII.GetBytes(account).CopyTo(request,0);ticket.CopyTo(request,256);
            await Send(wire,0x0C0F,request);
            var list=await Expect(wire,0x0C14);
            if(list.Payload.Span[2]!=1||BinaryPrimitives.ReadUInt32LittleEndian(list.Payload.Span[3..])!=(uint)id)
                throw new InvalidDataException("Ticket routed to wrong account");
            ushort handle=BinaryPrimitives.ReadUInt16LittleEndian(list.Payload.Span);
            await Send(wire,0x1001,new byte[]{0});
            await Expect(wire,0x1003);
            foreach(ushort opcode in new ushort[]{0x7005,0x700D,0x700F,0x7032,0x7033,0x7034})
                await Expect(wire,opcode);
            return (wire,handle);
        }
        catch{wire.Dispose();throw;}
    }
    byte[] checksums=new byte[ZoneEntryCodec.ChecksumBytes];
    int checksumOffset=0;
    foreach(string file in ZoneDataIntegrity.RequiredFiles)
    {
        byte[] raw=File.ReadAllBytes(Path.Combine(sourceDirectory,file));
        byte[] body=raw[36..];new ShnCrypto().Crypt(body,0,body.Length);body.CopyTo(raw,36);
        Encoding.ASCII.GetBytes(Convert.ToHexString(MD5.HashData(raw)).ToLowerInvariant()).CopyTo(checksums,checksumOffset);
        checksumOffset+=32;
    }
    async Task<FiestaConnection> EnterZone(TcpClient peer,ushort handle,string name)
    {
        await peer.ConnectAsync(IPAddress.Loopback,listeners.ZonePort,ct);
        var wire=new FiestaConnection(peer.GetStream());
        Track(wire);
        try
        {
            byte[] body=new byte[22+checksums.Length];BinaryPrimitives.WriteUInt16LittleEndian(body,handle);
            Encoding.ASCII.GetBytes(name).CopyTo(body,2);checksums.CopyTo(body,22);
            await Send(wire,0x1801,body);await Until(wire,p=>p.Opcode==0x1802);
            await Send(wire,0x1803,Array.Empty<byte>());
            return wire;
        }
        catch{wire.Dispose();throw;}
    }
    static bool HasPeer(FiestaPacket packet,ushort handle)
    {
        if(packet.Opcode!=0x1C07||packet.Payload.IsEmpty)return false;
        for(int i=0;i<packet.Payload.Span[0];i++)
            if(BinaryPrimitives.ReadUInt16LittleEndian(packet.Payload.Span[(1+i*ZonePlayerSightCodec.ElementSize)..])==handle)
                return true;
        return false;
    }
    ushort target=0;
    void InspectMobs(FiestaPacket packet)
    {
        if(packet.Opcode!=0x1C09||packet.Payload.IsEmpty)return;
        for(int i=0;i<packet.Payload.Span[0];i++)
        {
            var record=packet.Payload.Span.Slice(1+i*ZoneSightCodec.ElementSize,ZoneSightCodec.ElementSize);
            if(BinaryPrimitives.ReadUInt16LittleEndian(record[3..])==originalTarget.DefinitionId&&
                BinaryPrimitives.ReadUInt32LittleEndian(record[5..])==(uint)originalTarget.Position.X&&
                BinaryPrimitives.ReadUInt32LittleEndian(record[9..])==(uint)originalTarget.Position.Y)
                target=BinaryPrimitives.ReadUInt16LittleEndian(record);
        }
    }
    try
    {
        var tickets=await Task.WhenAll(Login(loginA,accountA,passwordA),Login(loginB,accountB,passwordB));
        var worlds=await Task.WhenAll(EnterWorld(worldB,accountB,idB,tickets[1]),
            EnterWorld(worldA,accountA,idA,tickets[0]));
        using var wb=worlds[0].Wire;using var wa=worlds[1].Wire;
        ushort handleA=worlds[1].Handle,handleB=worlds[0].Handle;
        Check(handleA!=handleB,"parallel Login and reversed World accepts route two independently authenticated tickets");
        var zones=await Task.WhenAll(EnterZone(zoneB,handleB,nameB),EnterZone(zoneA,handleA,nameA));
        using var zb=zones[0];using var za=zones[1];
        await Task.WhenAll(Until(za,p=>{InspectMobs(p);return HasPeer(p,handleB);}),
            Until(zb,p=>HasPeer(p,handleA)));
        Check(runtime.World.PlayerCount==2&&(fieldFixture.HasValue||target!=0),
            "two simultaneous TCP clients on forest see each other through native 1C07");
        if(fieldFixture.HasValue)
        {
            var ticketC=await Login(loginC,accountC,passwordC);
            var third=await EnterWorld(worldC,accountC,idC,ticketC);
            using var wc=third.Wire;using var zc=await EnterZone(zoneC,third.Handle,nameC);
            await Until(zc,p=>HasPeer(p,handleA));
            await Until(za,p=>HasPeer(p,third.Handle));
            Check(runtime.World.PlayerCount==3,"field test has caster and two independently admitted TCP observers");
            var fieldSkill=runtime.Data.CombatSkills!.Find(6000)!;
            expectedSkillSp=fieldSkill.Sp;
            forbidden.AddRange(new[]{passwordA,passwordB,passwordC,accountA,accountB,accountC,
                Convert.ToHexString(tickets[0]),Convert.ToHexString(tickets[1]),Convert.ToHexString(ticketC),
                Convert.ToBase64String(tickets[0]),Convert.ToBase64String(tickets[1]),Convert.ToBase64String(ticketC)});
            var before=await actors.InvokeAsync(map,()=>runtime.World.Capture(runtime.World.RouteOf(idA)!.Value),ct);
            byte[] requestField=new byte[10];
            BinaryPrimitives.WriteUInt16LittleEndian(requestField,fieldSkill.Id);
            BinaryPrimitives.WriteUInt32LittleEndian(requestField.AsSpan(2),1000);
            BinaryPrimitives.WriteUInt32LittleEndian(requestField.AsSpan(6),1000);
            await Send(za,0x2441,requestField);
            var starts=await Task.WhenAll(Until(za,p=>p.Opcode==0x2450||p.Opcode==0x2434),
                Until(zb,p=>p.Opcode==0x2451),Until(zc,p=>p.Opcode==0x2451));
            Check(starts[0].Opcode==0x2450&&starts[1].Payload.Span[2..].SequenceEqual(starts[0].Payload.Span)&&
                starts[2].Payload.Span.SequenceEqual(starts[1].Payload.Span),"field start broadcasts common XY and sequence");
            ushort fieldSequence=BinaryPrimitives.ReadUInt16LittleEndian(starts[0].Payload.Span[10..]);
            bool FieldBlast(FiestaPacket packet)=>packet.Opcode==0x2457&&packet.Payload.Length==6&&
                BinaryPrimitives.ReadUInt16LittleEndian(packet.Payload.Span[2..])==handleA;
            var fieldBlasts=await Task.WhenAll(Until(za,FieldBlast),Until(zb,FieldBlast),Until(zc,FieldBlast));
            Check(fieldBlasts.All(p=>BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span)==fieldSequence&&
                BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span[4..])==fieldSkill.Id)&&
                fieldBlasts[1].Payload.Span.SequenceEqual(fieldBlasts[0].Payload.Span)&&
                fieldBlasts[2].Payload.Span.SequenceEqual(fieldBlasts[0].Payload.Span),
                "field blast preserves the start sequence and skill ID on all three TCP connections");
            bool FieldImpact(FiestaPacket packet)=>packet.Opcode==0x2452&&packet.Payload.Length>=5&&
                BinaryPrimitives.ReadUInt16LittleEndian(packet.Payload.Span[2..])==handleA;
            var fieldXp=new List<(ushort Handle,uint Amount)>();
            var fieldSpUpdates=new List<uint>();
            var fieldImpacts=await Task.WhenAll(Until(za,p=>
            {
                if(p.Opcode==0x240B&&p.Payload.Length==6)
                    fieldXp.Add((BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span[4..]),
                        BinaryPrimitives.ReadUInt32LittleEndian(p.Payload.Span)));
                if(p.Opcode==0x240F&&p.Payload.Length==4)
                    fieldSpUpdates.Add(BinaryPrimitives.ReadUInt32LittleEndian(p.Payload.Span));
                return FieldImpact(p);
            }),Until(zb,FieldImpact),Until(zc,FieldImpact));
            var body=fieldImpacts[0].Payload.ToArray();
            Check(body[4]==2&&fieldImpacts[1].Payload.Span.SequenceEqual(body),"two field mobs hit and full observer receives same results");
            Check(fieldImpacts[2].Payload.Span[4]==1&&fieldImpacts[2].Payload.Span[5..].SequenceEqual(body.AsSpan(19,14)),
                "partial observer receives only the second announced mob, preserving HP order");
            var deadA=await Until(za,p=>p.Opcode==0x244A);
            var deadB=await Until(za,p=>p.Opcode==0x244A);
            ushort[] killedHandles={BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(5)),
                BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(19))};
            Check(BinaryPrimitives.ReadUInt16LittleEndian(body)==fieldSequence&&
                killedHandles.Distinct().Count()==2&&
                new[]{deadA,deadB}.All(p=>p.Payload.Length==4&&
                    BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span[2..])==handleA)&&
                new[]{deadA,deadB}.Select(p=>BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span))
                    .Order().SequenceEqual(killedHandles.Order()),
                "field result and both native deaths identify the two distinct killed targets");
            int expectedFieldXp=runtime.Data.Mobs.Get(fieldFixture.Value.MobName).Experience;
            Check(fieldXp.Count==2&&fieldXp.All(x=>x.Amount==(uint)expectedFieldXp)&&
                fieldXp.Select(x=>x.Handle).Order().SequenceEqual(killedHandles.Order())&&
                fieldSpUpdates.SequenceEqual(new[]{(uint)(before.Spirit!.Value.Current-fieldSkill.Sp)})&&
                await actors.InvokeAsync(map,()=>
                {
                    var routeA=runtime.World.RouteOf(idA)!.Value;
                    var after=runtime.World.Capture(routeA);
                    var fieldDrops=runtime.Roster.CaptureOwnedVisibleItemDrops(ownerA,1,routeA,10000)!;
                    return runtime.World.Health(map,1).Hp==0&&runtime.World.Health(map,2).Hp==0&&runtime.World.Health(map,3).Hp==1&&
                        after.Spirit!.Value.Current==before.Spirit!.Value.Current-fieldSkill.Sp&&
                        after.State.Progress.Experience==before.State.Progress.Experience+2L*expectedFieldXp&&
                        fieldDrops.Count==2&&fieldDrops.Select(d=>d.MobId).Order().SequenceEqual(new[]{1,2})&&
                        fieldDrops.All(d=>d.Owner==routeA.Identity&&d.Item==fieldFixture.Value.Reward);
                },ct)&&failures.IsEmpty,
                "field impact sends one SP update, two exact XP rewards and two owned drops; outside target unchanged");
            // Refuse a valid-shape request without changing the existing cooldown.
            BinaryPrimitives.WriteUInt32LittleEndian(requestField.AsSpan(2),1_000_001);
            await Send(za,0x2441,requestField);
            await Until(za,p=>p.Opcode==0x2434);
            byte[] Chat(string text)
            {
                var bytes=Encoding.ASCII.GetBytes(text);
                return new byte[]{0,(byte)bytes.Length}.Concat(bytes).ToArray();
            }
            await Send(za,0x2001,Chat("&mark lag combat "+passwordA));
            await Send(zb,0x2001,Chat("&mark bug "+passwordB));
            await Send(za,0x304A,Array.Empty<byte>());
            await Send(za,0x2027,Array.Empty<byte>());
            await Send(za,0x0804,Array.Empty<byte>());
            await Send(zb,0x0804,Array.Empty<byte>());
            await Task.WhenAll(Until(za,p=>p.Opcode==0x0805),Until(zb,p=>p.Opcode==0x0805));
            await Send(zb,0xFFFF,Array.Empty<byte>());
            try{while(true)_=await zb.ReadPacketAsync(ct);}
            catch(IOException){}
            // The same reviewed opcode with the wrong body stays fatal.
            await Send(za,0x2027,new byte[]{0});
            try{while(true)_=await za.ReadPacketAsync(ct);}
            catch(IOException){}
            telemetryReady=true;
            return;
        }
        if(cure?.StateRemoval is {} removal)
        {
            var poison=skillsB.Definitions.SelectMany(s=>s.Effects).First(e=>
                e.Definition.DispelIndex is >=0 and <32&&
                (removal.CategoryMask&(1<<e.Definition.DispelIndex))!=0&&
                (removal.MaximumGrade is null||e.Definition.Grade<=removal.MaximumGrade)&&e.ForcedAction is null);
            int cureCasterSp=await actors.InvokeAsync(map,()=>
            {
                var a=runtime.World.RouteOf(idA)!.Value;
                var b=runtime.World.RouteOf(idB)!.Value;
                if(!runtime.World.TryApplyPlayerState(a,poison,b.Identity,0,durationOverrideTenths:300))
                    throw new InvalidDataException("Cure fixture could not apply the original abnormal state");
                return runtime.World.Capture(b).Spirit!.Value.Current;
            },ct);
            bool ForState(FiestaPacket packet,ushort opcode)=>packet.Opcode==opcode&&packet.Payload.Length>=6&&
                BinaryPrimitives.ReadUInt16LittleEndian(packet.Payload.Span)==handleA&&
                BinaryPrimitives.ReadInt32LittleEndian(packet.Payload.Span[2..])==poison.StateIndex;
            Console.WriteLine($"Removal fixture: cast={cure.Id} state={poison.StateIndex} owner={handleA} abilityLevel={cure.DemandLevel}");
            await Task.WhenAll(Until(za,p=>ForState(p,0x1C18)),Until(zb,p=>ForState(p,0x1C18)))
                .WaitAsync(TimeSpan.FromSeconds(6),ct);
            Console.WriteLine("Removal fixture: both peers observed the active state");
            byte[] requestCure=new byte[4];
            BinaryPrimitives.WriteUInt16LittleEndian(requestCure,cure.Id);
            BinaryPrimitives.WriteUInt16LittleEndian(requestCure.AsSpan(2),handleA);
            await Send(zb,0x2440,requestCure);
            bool Reset(FiestaPacket packet)
            {
                if(packet.Opcode==0x2434)throw new InvalidDataException("Peer Cure refused "+Convert.ToHexString(packet.Payload.Span));
                return ForState(packet,0x2428);
            }
            var frames=await Task.WhenAll(Until(za,Reset),Until(zb,Reset)).WaitAsync(TimeSpan.FromSeconds(8),ct);
            Check(frames[0].Payload.Span.SequenceEqual(frames[1].Payload.Span)&&
                await actors.InvokeAsync(map,()=>runtime.World.Capture(runtime.World.RouteOf(idB)!.Value)
                    .Spirit!.Value.Current==cureCasterSp-cure.Sp,ct)&&failures.IsEmpty,
                $"TCP original {(curing?"Cure":"Dispel")} clears a native adverse state for owner and viewer and spends SP once");
            return;
        }
        if(heal is not null)
        {
            var initialHeal=await actors.InvokeAsync(map,()=>(A:runtime.World.Capture(runtime.World.RouteOf(idA)!.Value),
                B:runtime.World.Capture(runtime.World.RouteOf(idB)!.Value)),ct);
            int hpA=initialHeal.A.State.Hp,spB=initialHeal.B.Spirit!.Value.Current;
            byte[] requestHeal=new byte[4];
            BinaryPrimitives.WriteUInt16LittleEndian(requestHeal,heal.Id);
            BinaryPrimitives.WriteUInt16LittleEndian(requestHeal.AsSpan(2),handleA);
            await Send(zb,0x2440,requestHeal);
            bool HealImpact(FiestaPacket packet)
            {
                if(packet.Opcode==0x2434)throw new InvalidDataException("Peer heal refused "+Convert.ToHexString(packet.Payload.Span));
                return packet.Opcode==0x2452&&packet.Payload.Length==19&&
                    BinaryPrimitives.ReadUInt16LittleEndian(packet.Payload.Span[2..])==handleB&&
                    BinaryPrimitives.ReadUInt16LittleEndian(packet.Payload.Span[5..])==handleA;
            }
            var frames=await Task.WhenAll(Until(za,HealImpact),Until(zb,HealImpact));
            var bodyHeal=frames[0].Payload.ToArray();
            int amount=checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bodyHeal.AsSpan(9)));
            int finalHp=checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bodyHeal.AsSpan(13)));
            int expected=Math.Min(initialHeal.A.State.MaxHp-hpA,heal.HealAmount+
                (reinforcedHealing?heal.HealAmount*50/1000:0));
            Check(frames[1].Payload.Span.SequenceEqual(bodyHeal)&&(bodyHeal[7]&0x10)!=0&&
                amount==expected&&finalHp==hpA+amount&&(!reinforcedHealing||heal.UsesPassiveHealRate&&amount>heal.HealAmount),
                reinforcedHealing?"TCP native Guardian passive raises group-98 healing by 5 percent in both clients' result":
                    "TCP peer heal broadcasts identical actual recovery and resulting HP to both players");
            var privateHp=await Expect(za,0x240E);
            Check(privateHp.Payload.Length==6&&privateHp.Payload.Span[..4].SequenceEqual(bodyHeal.AsSpan(13,4))&&
                privateHp.Payload.Span[4..].SequenceEqual(bodyHeal.AsSpan(17,2))&&
                await actors.InvokeAsync(map,()=>runtime.World.Capture(runtime.World.RouteOf(idA)!.Value).State.Hp==finalHp&&
                    runtime.World.Capture(runtime.World.RouteOf(idB)!.Value).Spirit!.Value.Current==spB-heal.Sp,ct)&&failures.IsEmpty,
                "TCP recipient gets matching private HP and order, caster pays SP once");
            return;
        }
        if(lethalFixture is {} lethal)
        {
            var dotSkill=runtime.Data.CombatSkills!.Find(6000)!;
            var before=await actors.InvokeAsync(map,()=>(A:runtime.World.Capture(runtime.World.RouteOf(idA)!.Value),
                B:runtime.World.Capture(runtime.World.RouteOf(idB)!.Value)),ct);
            byte[] dotCast=new byte[4];BinaryPrimitives.WriteUInt16LittleEndian(dotCast,dotSkill.Id);
            BinaryPrimitives.WriteUInt16LittleEndian(dotCast.AsSpan(2),target);
            await Send(za,0x2440,dotCast);
            bool Impact(FiestaPacket packet)=>packet.Opcode==0x2452&&packet.Payload.Length==19&&
                BinaryPrimitives.ReadUInt16LittleEndian(packet.Payload.Span[2..])==handleA&&
                BinaryPrimitives.ReadUInt16LittleEndian(packet.Payload.Span[5..])==target;
            var impact=await Task.WhenAll(Until(za,Impact),Until(zb,Impact));
            Check(impact[0].Payload.Span.SequenceEqual(impact[1].Payload.Span),
                "lethal DOT dotSkill impact reaches both TCP viewers");
            // ITEMONFIELD (1C0B) carries the SOURCE MOB handle at +12,
            // not the loot owner's player handle. Ownership is the +14 flag.
            // Retain every matching record from the death frame regardless of
            // transport ordering; do not discard a drop while awaiting 244A.
            async Task<(FiestaPacket Death,List<byte[]> Pulses,List<uint> Experience,
                List<byte[]> Drops,bool Respawn)> ObserveLifecycle(FiestaConnection peer)
            {
                List<byte[]> pulses=new();List<uint> xp=new();List<byte[]> drops=new();
                List<FiestaPacket> death=new();bool respawn=false;
                while(death.Count==0||drops.Count==0||!respawn)
                {
                    var p=await peer.ReadPacketAsync(ct);
                    if(p.Opcode==0x243C&&p.Payload.Length==13&&BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span)==target)
                        pulses.Add(p.Payload.ToArray());
                    if(p.Opcode==0x240B&&p.Payload.Length==6&&BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span[4..])==target)
                        xp.Add(BinaryPrimitives.ReadUInt32LittleEndian(p.Payload.Span));
                    if(p.Opcode==0x244A&&p.Payload.Length==4&&BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span)==target)
                    {
                        if(death.Count!=0)throw new InvalidDataException("Duplicate DOT death packet");
                        death.Add(p);
                    }
                    if(p.Opcode==0x1C0B&&p.Payload.Length>=1)
                        for(int i=0;i<p.Payload.Span[0];i++)
                        {
                            var item=p.Payload.Slice(1+i*ZoneLootCodec.ElementSize,ZoneLootCodec.ElementSize);
                            if(BinaryPrimitives.ReadUInt16LittleEndian(item.Span[2..])==lethal.Reward.ItemId&&
                                BinaryPrimitives.ReadUInt16LittleEndian(item.Span[12..])==target)
                                drops.Add(item.ToArray());
                        }
                    if(death.Count!=0&&p.Opcode==0x1C09&&p.Payload.Length>=1)
                        for(int i=0;i<p.Payload.Span[0];i++)
                        {
                            var record=p.Payload.Slice(1+i*ZoneSightCodec.ElementSize,ZoneSightCodec.ElementSize);
                            if(BinaryPrimitives.ReadUInt16LittleEndian(record.Span)==target&&
                                BinaryPrimitives.ReadUInt16LittleEndian(record.Span[3..])==originalTarget.DefinitionId)
                                respawn=true;
                        }
                }
                return (death.Single(),pulses,xp,drops,respawn);
            }
            var deaths=await Task.WhenAll(ObserveLifecycle(za),ObserveLifecycle(zb));
            uint expectedXp=(uint)runtime.Data.Mobs.Get(lethal.MobName).Experience;
            Check(deaths[0].Pulses.Count>=2&&deaths[0].Pulses.Count==deaths[1].Pulses.Count&&
                deaths[0].Pulses.Zip(deaths[1].Pulses).All(p=>p.First.SequenceEqual(p.Second))&&
                deaths[0].Pulses.All(p=>BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(8))==lethal.State.StateIndex)&&
                BinaryPrimitives.ReadUInt32LittleEndian(deaths[0].Pulses[^1].AsSpan(2))==0&&
                deaths[0].Death.Payload.Span.SequenceEqual(deaths[1].Death.Payload.Span)&&
                BinaryPrimitives.ReadUInt16LittleEndian(deaths[0].Death.Payload.Span[2..])==handleA&&
                deaths[0].Experience.SequenceEqual(new[]{expectedXp})&&deaths[1].Experience.Count==0,
                "same lethal pulses and native death for both peers; XP emitted only to caster");
            Check(deaths[0].Drops.Count==1&&deaths[1].Drops.Count==1&&
                deaths[0].Drops[0].AsSpan(0,14).SequenceEqual(deaths[1].Drops[0].AsSpan(0,14))&&
                deaths[0].Drops[0][14]==8&&deaths[1].Drops[0][14]==0&&
                await actors.InvokeAsync(map,()=>runtime.Roster.CaptureOwnedVisibleItemDrops(ownerA,1,
                    runtime.World.RouteOf(idA)!.Value,10000)!.Count(d=>d.MobId==originalTarget.RuntimeId&&
                        d.Owner==runtime.World.RouteOf(idA)!.Value.Identity&&d.Item==lethal.Reward)==1,ct),
                "one deterministic fixture reward from DOT death is projected to both TCP peers");
            Check(await actors.InvokeAsync(map,()=>
            {
                var a=runtime.World.Capture(runtime.World.RouteOf(idA)!.Value);
                var b=runtime.World.Capture(runtime.World.RouteOf(idB)!.Value);
                return runtime.World.Health(map,originalTarget.RuntimeId).Hp==1000&&
                    a.State.Progress.Experience==before.A.State.Progress.Experience+expectedXp&&
                    b.State.Progress.Experience==before.B.State.Progress.Experience&&
                    a.Spirit!.Value.Current==before.A.Spirit!.Value.Current-dotSkill.Sp;
            },ct)&&failures.IsEmpty,
                "respawn reaches both peers; caster XP/SP committed once and observer unchanged");
            return;
        }
        // Send verified UI traffic on the live World socket, then demand
        // real output on World and on both Zone sockets (jump below).
        await Send(wa,0x7037,new byte[]{1,2,3,0,4,0,0,0});
        await Send(wa,0x7039,new byte[]{1,0,2,0,0,65});
        await Send(wa,0x703B,new byte[]{1,0,2,0,1});
        await Send(wa,0x7006,Array.Empty<byte>());
        var video=await Expect(wa,0x7007);
        await Send(wa,0x700E,Array.Empty<byte>());
        var keymap=await Expect(wa,0x700F);
        await Send(wa,0x3854,new byte[]{0,0,20});
        await Send(wa,0x107C,new byte[]{0});
        await Send(wa,0x080D,Array.Empty<byte>());
        var activeTime=await Expect(wa,0x080E);
        Check(video.Payload.Length==61&&keymap.Payload.Length==309&&activeTime.Payload is {Length:3}&&
            activeTime.Payload.Span[0]<24&&activeTime.Payload.Span[1]<60&&activeTime.Payload.Span[2]<60&&
            runtime.World.PlayerCount==2&&failures.IsEmpty&&
            new[]{0x3854,0x107C}.All(op=>actorDiagnostics.Any(d=>d.Contains($"KnownGameplayRequestDeferred; opcode=0x{op:X4};",StringComparison.Ordinal))),
            "active World accepts improved options and defers two exact optional reads without closing either session");
        await Send(wa,0x541D,Array.Empty<byte>());
        var friendPoints=await Expect(wa,0x541E);
        Check(friendPoints.Payload.Span.SequenceEqual(new byte[2]),"native World friend point query returns zero local balance without disconnect");
        await Send(za,0x2024,Array.Empty<byte>());
        var ownJump=await Until(za,p=>p.Opcode==0x2025);
        var peerJump=await Until(zb,p=>p.Opcode==0x2025);
        Check(ownJump.Payload.Length==2&&peerJump.Payload.Span.SequenceEqual(ownJump.Payload.Span)&&
            BinaryPrimitives.ReadUInt16LittleEndian(peerJump.Payload.Span)==handleA&&runtime.World.PlayerCount==2,
            "native jump reaches current owner and visible TCP peer without ending gameplay");
        byte emotion=runtime.Data.ActionViews!.EmoteIds.First();
        await Send(za,0x2020,new[]{emotion});
        var emote=await Task.WhenAll(Until(za,p=>p.Opcode==0x2021),Until(zb,p=>p.Opcode==0x2021));
        await Send(za,0x2022,new byte[]{emotion,7,0});
        var emoteStop=await Task.WhenAll(Until(za,p=>p.Opcode==0x2023),Until(zb,p=>p.Opcode==0x2023));
        Check(emote.All(v=>v.Payload.Length==3&&
                BinaryPrimitives.ReadUInt16LittleEndian(v.Payload.Span)==handleA&&v.Payload.Span[2]==emotion)&&
            emoteStop.All(v=>v.Payload.Length==5&&
                BinaryPrimitives.ReadUInt16LittleEndian(v.Payload.Span)==handleA&&
                v.Payload.Span[2..].SequenceEqual(new byte[]{emotion,7,0})),
            "native emote and stop project source handle and action frame to both visible TCP peers");
        Check(await actors.InvokeAsync(map,()=>runtime.Roster.CaptureOwnedInventory(ownerA,1,
            runtime.World.RouteOf(idA)!.Value)!.Cells.Count(c=>c.Box==8)==2,ct),
            "actor TCP Mage enters forest wearing original staff and class-eligible armour");
        // A sees and changes its own armour; B is already in sight and
        // must receive only the public appearance updates via its actor tick.
        var peerGearBag=await actors.InvokeAsync(map,()=>runtime.Roster.CaptureOwnedInventory(ownerA,1,
            runtime.World.RouteOf(idA)!.Value)!,ct);
        byte freeGearSlot=(byte)Enumerable.Range(0,48).First(i=>!peerGearBag.Cells.Any(c=>c.Box==9&&c.Slot==i));
        byte peerArmourSlot=(byte)mageArmour.EquipCode;
        await Send(za,0x3012,new[]{peerArmourSlot,freeGearSlot});
        var peerUnequipAck=await Until(za,p=>p.Opcode==0x3013);
        var peerRemovedGear=await Until(zb,p=>p.Opcode==0x1C04&&p.Payload.Length==3&&
            BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span)==handleA&&p.Payload.Span[2]==peerArmourSlot);
        await Send(za,0x300F,new[]{freeGearSlot});
        var peerEquipAck=await Until(za,p=>p.Opcode==0x3011);
        var peerRestoredGear=await Until(zb,p=>p.Opcode==0x1C03&&p.Payload.Length==6&&
            BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span)==handleA&&p.Payload.Span[5]==peerArmourSlot);
        Check(BinaryPrimitives.ReadUInt16LittleEndian(peerUnequipAck.Payload.Span)==0x2C1&&
            peerRemovedGear.Payload.Span[2]==peerArmourSlot&&
            BinaryPrimitives.ReadUInt16LittleEndian(peerEquipAck.Payload.Span)==0x281&&
            BinaryPrimitives.ReadUInt16LittleEndian(peerRestoredGear.Payload.Span[2..])==mageArmour.Id&&
            await actors.InvokeAsync(map,()=>runtime.Roster.CaptureOwnedInventory(ownerA,1,
                runtime.World.RouteOf(idA)!.Value)!.Cells.Any(c=>c.Box==8&&c.Slot==peerArmourSlot&&c.ItemId==mageArmour.Id),ct),
            "already visible TCP peer observes authoritative unequip and equip without new appearance record");
        var grid=EmuZoneBlockNavigation.Load(map,Path.Combine(dataDirectory,"BlockInfo","RouCos01.shbd"));
        var skill=runtime.Data.CombatSkills!.Find(6000)??throw new InvalidDataException("Missing original Magic Missile");
        long Distance(PursuitPoint p,PursuitPoint q){long dx=(long)p.X-q.X,dy=(long)p.Y-q.Y;return dx*dx+dy*dy;}
        var goal=new[]{new PursuitPoint(startPoint.X+3,startPoint.Y),new PursuitPoint(startPoint.X-3,startPoint.Y),
            new PursuitPoint(startPoint.X,startPoint.Y+3),new PursuitPoint(startPoint.X,startPoint.Y-3)}
            .Where(p=>grid.CanTraverse(map,startPoint,p)&&Distance(p,originalTarget.Position)<=(long)skill.Range*skill.Range)
            .OrderBy(p=>Distance(p,originalTarget.Position)).First();
        byte[] move=new byte[16];BinaryPrimitives.WriteUInt32LittleEndian(move,(uint)startPoint.X);
        BinaryPrimitives.WriteUInt32LittleEndian(move.AsSpan(4),(uint)startPoint.Y);
        BinaryPrimitives.WriteUInt32LittleEndian(move.AsSpan(8),(uint)goal.X);
        BinaryPrimitives.WriteUInt32LittleEndian(move.AsSpan(12),(uint)goal.Y);
        var expectedRunSpeed=await actors.InvokeAsync(map,()=>runtime.World.MovementSpeed(runtime.World.RouteOf(idA)!.Value)?.Run,ct);
        await Send(za,0x2019,move);
        // 201A announces the authoritative path, not a completed position.
        // Consume the next movement of A, then validate the exact wire fields.
        var trajectoryAnnouncement=await Until(zb,p=>p.Opcode is 0x2018 or 0x201A&&p.Payload.Length>=2&&
            BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span)==handleA);
        Check(trajectoryAnnouncement.Opcode==0x201A&&trajectoryAnnouncement.Payload.Length==22&&
            BinaryPrimitives.ReadUInt32LittleEndian(trajectoryAnnouncement.Payload.Span[2..])==(uint)startPoint.X&&
            BinaryPrimitives.ReadUInt32LittleEndian(trajectoryAnnouncement.Payload.Span[6..])==(uint)startPoint.Y&&
            BinaryPrimitives.ReadUInt32LittleEndian(trajectoryAnnouncement.Payload.Span[10..])==(uint)goal.X&&
            BinaryPrimitives.ReadUInt32LittleEndian(trajectoryAnnouncement.Payload.Span[14..])==(uint)goal.Y&&
            expectedRunSpeed is >0&&BinaryPrimitives.ReadUInt16LittleEndian(trajectoryAnnouncement.Payload.Span[18..])==expectedRunSpeed,
            "peer receives native authoritative trajectory and effective speed of the other TCP client");
        // Natural arrival must emit 2013 before the client requests an explicit
        // stop. Observe that event rather than sleeping or racing a 25 ms pulse.
        var trajectoryArrival=await Until(zb,p=>p.Opcode==0x2013&&p.Payload.Length>=2&&
            BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span)==handleA);
        Check(trajectoryArrival.Payload.Length==10&&
            BinaryPrimitives.ReadUInt32LittleEndian(trajectoryArrival.Payload.Span[2..])==(uint)goal.X&&
            BinaryPrimitives.ReadUInt32LittleEndian(trajectoryArrival.Payload.Span[6..])==(uint)goal.Y&&
            await actors.InvokeAsync(map,()=>runtime.World.Capture(runtime.World.RouteOf(idA)!.Value).Position==goal,ct),
            "peer receives natural authoritative arrival and server position reaches the announced destination");
        await Send(za,0x2012,move[8..]);
        // Repeated same-position movement after arrival is a harmless no-op.
        byte[] duplicateMove=new byte[16];
        move.AsSpan(8,8).CopyTo(duplicateMove);
        move.AsSpan(8,8).CopyTo(duplicateMove.AsSpan(8));
        await Send(za,0x2019,duplicateMove);
        await Send(za,0x0804,Array.Empty<byte>());
        bool duplicateCorrected=false;
        while(true)
        {
            var afterStop=await za.ReadPacketAsync(ct);
            if(afterStop.Opcode==0x201B)duplicateCorrected=true;
            if(afterStop.Opcode==0x0805)break;
        }
        Check(!duplicateCorrected&&await actors.InvokeAsync(map,()=>runtime.World.Capture(runtime.World.RouteOf(idA)!.Value).Position==goal,ct),
            "duplicate arrival stop and stationary move do not cause rollback or extra displacement");
        byte[] cast=new byte[4];BinaryPrimitives.WriteUInt16LittleEndian(cast,skill.Id);
        BinaryPrimitives.WriteUInt16LittleEndian(cast.AsSpan(2),target);
        int beforeSp=await actors.InvokeAsync(map,()=>runtime.World.Capture(runtime.World.RouteOf(idA)!.Value).Spirit!.Value.Current,ct);
        // Original client sends the count and packed row plus 3 trailing bytes.
        // Confirm the live World socket processes it before trying the bound spell.
        byte[] hotbar=new byte[11] {1,2,3,0,0,0,0,0,0,0,0};
        BinaryPrimitives.WriteUInt32LittleEndian(hotbar.AsSpan(4,4),skill.Id);
        try
        {
            await Send(wa,0x7037,hotbar);
            await Send(wa,0x0804,Array.Empty<byte>());
            var worldStillOpen=await Expect(wa,0x0805);
            Check(worldStillOpen.Payload.IsEmpty&&runtime.World.PlayerCount==2,
                "original 11-byte 0x7037 after Zone load leaves both World and Zone open without an invented ACK");
        }
        catch(EndOfStreamException e)
        {
            throw new InvalidDataException("World socket closed after original 11-byte 0x7037",e);
        }
        await Send(za,0x2440,cast);
        bool IsImpact(FiestaPacket p)=>p.Opcode==0x2452&&p.Payload.Length==19&&
            BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span[2..])==handleA&&
            BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span[5..])==target;
        var impacts=await Task.WhenAll(Until(za,IsImpact),Until(zb,IsImpact));
        Check(impacts[0].Payload.Span.SequenceEqual(impacts[1].Payload.Span)&&
            await actors.InvokeAsync(map,()=>runtime.World.Capture(runtime.World.RouteOf(idA)!.Value).Spirit!.Value.Current==beforeSp-skill.Sp,ct),
            "dressed Mage's real skill impact and SP mutation occur once; the other TCP client observes the same public combat packet");
        await Send(za,0x2444,Array.Empty<byte>());
        var lateCastAbort=await Until(za,p=>p.Opcode==0x2445);
        await Send(za,0x0804,Array.Empty<byte>());
        var lateBarrier=await Until(za,p=>p.Opcode is 0x2438 or 0x0805);
        Check(lateCastAbort.Payload.Span.SequenceEqual(new byte[]{0xE8,0x20})&&lateBarrier.Opcode==0x0805&&
            runtime.World.PlayerCount==2,
            "native post-impact 2444 acknowledges without a cut or socket closure");
        // Real actor TCP regression: grant by native InxName, drop a partial
        // lot, merge the pickup into a fitting stack, then drop again and
        // independently exercise a whole-cell drop before bag relocation.
        var catalog=runtime.Data.InventoryItems??throw new InvalidDataException("Missing original item catalog");
        var potion=new[]{catalog.FindByIndex("BestLowSpPotion"),catalog.FindByIndex("BestLowHpPotion"),catalog.Find(3500)}
            .FirstOrDefault(d=>d is {MaxLot:>=2}&&PlainMerchantItem.IsStack(d)&&catalog.CanDrop(d.Id)&&
                runtime.Settings.Attributes(new InitialItemCell(9,0,d.Id,2)) is not null)
            ??throw new InvalidDataException("No droppable native potion fixture");
        byte[] CommandBody(string command)
        {
            byte[] content=Encoding.ASCII.GetBytes(command);
            var body=new byte[content.Length+2];body[1]=(byte)content.Length;content.CopyTo(body,2);return body;
        }
        bool IsItemCell(FiestaPacket p)=>p.Opcode==0x3001&&p.Payload.Length>=6&&
            BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span[4..])==potion.Id;
        async Task<CharacterInventory> Bag(long account,int id)=>await actors.InvokeAsync(map,
            ()=>runtime.Roster.CaptureOwnedInventory(account,1,runtime.World.RouteOf(id)!.Value)!,ct);
        int PotionLot(CharacterInventory bag)=>bag.Cells.Where(c=>c.ItemId==potion.Id).Sum(c=>c.Lot);
        int initialLot=PotionLot(await Bag(ownerA,idA)),otherInitial=PotionLot(await Bag(ownerB,idB));
        await Send(zb,0x2001,CommandBody("&makeitem "+potion.IndexName+" 2"));
        await Send(zb,0x0804,Array.Empty<byte>());await Until(zb,p=>p.Opcode==0x0805);
        Check(PotionLot(await Bag(ownerB,idB))==otherInitial&&actorDiagnostics.Any(d=>d.Contains("LaboratoryCommandDenied; reason=NotAuthorized")),
            "native InxName grant retains laboratory account authorization");
        await Send(za,0x2001,CommandBody("&makeitem "+potion.IndexName.ToUpperInvariant()+" 2"));
        var grant=await Until(za,IsItemCell);
        ushort originalAddress=BinaryPrimitives.ReadUInt16LittleEndian(grant.Payload.Span[2..]);
        Check(ZoneItemAddress.Decode(originalAddress).Box==9&&PotionLot(await Bag(ownerA,idA))==initialLot+2,
            "actor TCP makeitem resolves a real case-insensitive ItemInfo InxName and count");
        await Send(za,0x2001,CommandBody("&makeitem "+potion.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var numericGrant=await Until(za,IsItemCell);
        ushort numericAddress=BinaryPrimitives.ReadUInt16LittleEndian(numericGrant.Payload.Span[2..]);
        Check(PotionLot(await Bag(ownerA,idA))==initialLot+3,
            "actor TCP makeitem retains numeric ID and default count");
        await Send(za,0x2001,CommandBody("&makeitem InvalidFixtureNameThatDoesNotExist 2"));
        await Send(za,0x0804,Array.Empty<byte>());await Until(za,p=>p.Opcode==0x0805);
        Check(PotionLot(await Bag(ownerA,idA))==initialLot+3&&actorDiagnostics.Any(d=>d.Contains("LaboratoryCommandRejected; reason=ItemNotFound")),
            "unknown InxName refuses without granting or disconnecting");
        byte[] DropBody(ushort address,uint lot)
        {
            var body=new byte[14];BinaryPrimitives.WriteUInt16LittleEndian(body,address);
            BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(2),lot);
            // Deliberately bogus client XY; native placement is the dropper's position.
            BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(6),uint.MaxValue);
            BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(10),uint.MaxValue);
            return body;
        }
        async Task<ushort> DropAck()
        {
            var ack=await Until(za,p=>p.Opcode==0x3008);
            if(ack.Payload.Length!=2)throw new InvalidDataException("Invalid 3008 length");
            return BinaryPrimitives.ReadUInt16LittleEndian(ack.Payload.Span);
        }
        await Send(za,0x3007,DropBody(originalAddress,3));
        Check(await DropAck()==0x303&&PotionLot(await Bag(ownerA,idA))==initialLot+3,
            "excessive drop lot returns native refusal and keeps inventory/session intact");
        await Send(za,0x3007,DropBody(originalAddress,1));
        var dropMenu=await Until(za,p=>p.Opcode==0x3C01);
        Check(dropMenu.Payload.Length==208&&await DropAck()==0x301&&
            PotionLot(await Bag(ownerA,idA))==initialLot+3,
            "3007 opens native confirmation and does not mutate before answer");
        await Send(za,0x3C02,new byte[]{0});
        var partial=await Until(za,p=>IsItemCell(p)&&BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span[2..])==originalAddress);
        ushort GroundHandle(FiestaPacket packet)
        {
            if(packet.Opcode!=0x1C0B||packet.Payload.IsEmpty)return 0;
            for(int i=0;i<packet.Payload.Span[0];i++)
            {
                var record=packet.Payload.Span.Slice(1+i*ZoneLootCodec.ElementSize,ZoneLootCodec.ElementSize);
                if(BinaryPrimitives.ReadUInt16LittleEndian(record[2..])==potion.Id&&
                   BinaryPrimitives.ReadUInt16LittleEndian(record[12..])==handleA&&
                   BinaryPrimitives.ReadUInt32LittleEndian(record[4..])==(uint)goal.X&&
                   BinaryPrimitives.ReadUInt32LittleEndian(record[8..])==(uint)goal.Y)
                    return BinaryPrimitives.ReadUInt16LittleEndian(record);
            }
            return 0;
        }
        var groundPackets=await Task.WhenAll(Until(za,p=>GroundHandle(p)!=0),Until(zb,p=>GroundHandle(p)!=0));
        ushort droppedHandle=GroundHandle(groundPackets[0]);
        var durableStore=new JsonCombatCharacterStore(Path.Combine(temporary.FullName,"multi-map"));
        Check(partial.Payload.Length>6&&droppedHandle==GroundHandle(groundPackets[1])&&
            PotionLot(await Bag(ownerA,idA))==initialLot+2&&
            durableStore.Load(idA)?.Inventory is {} durableAfterDrop&&PotionLot(durableAfterDrop)==initialLot+2,
            "partial lot is saved once and both TCP peers see the player-origin drop at authoritative XY");
        byte[] handleBytes=new byte[2];BinaryPrimitives.WriteUInt16LittleEndian(handleBytes,droppedHandle);
        var pickupTarget=(await Bag(ownerA,idA)).Cells.Where(c=>c.Box==9&&c.ItemId==potion.Id&&
            c.Lot<potion.MaxLot!.Value).OrderBy(c=>c.Slot).First();
        ushort expectedMergeAddress=new ZoneItemAddress(9,pickupTarget.Slot).Packed;
        await Send(za,0x3009,handleBytes);
        var pickedDelta=await Until(za,IsItemCell);
        ushort mergedAddress=BinaryPrimitives.ReadUInt16LittleEndian(pickedDelta.Payload.Span[2..]);
        var picked=await Until(za,p=>p.Opcode==0x300A);
        Check(BinaryPrimitives.ReadUInt16LittleEndian(picked.Payload.Span[6..])==0x341&&
            BinaryPrimitives.ReadUInt32LittleEndian(picked.Payload.Span[2..])==1&&
            mergedAddress==expectedMergeAddress&&pickedDelta.Payload.Span[^1]==pickupTarget.Lot+1&&
            PotionLot(await Bag(ownerA,idA))==initialLot+3&&
            durableStore.Load(idA)?.Inventory is {} mergedPickupSaved&&
            mergedPickupSaved.Cells.Single(c=>c.Box==9&&c.Slot==pickupTarget.Slot).Lot==pickupTarget.Lot+1&&
            PotionLot(await Bag(ownerB,idB))==otherInitial,
            "actor TCP pickup merges the first fitting stack, acknowledges actual lot, persists and preserves other bag");
        await Send(za,0x3009,handleBytes);
        var duplicate=await Until(za,p=>p.Opcode==0x300A);
        Check(BinaryPrimitives.ReadUInt16LittleEndian(duplicate.Payload.Span[6..])==0x34B&&
            PotionLot(await Bag(ownerA,idA))==initialLot+3,
            "stale player-drop handle cannot duplicate the item");
        // Exact reported sequence: 3009 then 3007 on the updated slot.
        await Send(za,0x3007,DropBody(mergedAddress,1));
        await Until(za,p=>p.Opcode==0x3C01);
        if(await DropAck()!=0x301)throw new InvalidDataException("Merged drop request refused");
        await Send(za,0x3C02,new byte[]{1});
        var cancelledDrop=await Until(za,p=>p.Opcode==0x3025);
        Check(cancelledDrop.Payload.Span.SequenceEqual(new byte[]{0x29,0x18})&&
            PotionLot(await Bag(ownerA,idA))==initialLot+3,
            "3007 after merged pickup is handled and native cancellation keeps the cell");
        await Send(za,0x3007,DropBody(mergedAddress,1));
        await Until(za,p=>p.Opcode==0x3C01);
        if(await DropAck()!=0x301)throw new InvalidDataException("Repeated merged drop request refused");
        await Send(za,0x3C02,new byte[]{0});
        var reducedPickup=await Until(za,p=>IsItemCell(p)&&
            BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span[2..])==mergedAddress);
        Check(reducedPickup.Payload.Span[^1]==pickupTarget.Lot&&
            PotionLot(await Bag(ownerA,idA))==initialLot+2,
            "confirmed drop restores the pre-pickup stack without clearing it");
        // Preserve the prior whole-cell drop check and a separate empty
        // address for the split tests; GM grants still allocate a new cell.
        await Send(za,0x2001,CommandBody("&makeitem "+potion.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var separateGrant=await Until(za,IsItemCell);
        ushort pickedAddress=BinaryPrimitives.ReadUInt16LittleEndian(separateGrant.Payload.Span[2..]);
        if(pickedAddress==originalAddress||pickedAddress==numericAddress||pickedAddress==mergedAddress)
            throw new InvalidDataException("Separate whole-cell drop fixture did not allocate a new cell");
        await Send(za,0x3007,DropBody(pickedAddress,1));
        await Until(za,p=>p.Opcode==0x3C01);
        if(await DropAck()!=0x301)throw new InvalidDataException("Whole-cell drop request refused");
        await Send(za,0x3C02,new byte[]{0});
        var cleared=await Until(za,p=>p.Opcode==0x3001&&p.Payload.Length==6&&
            BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span[2..])==pickedAddress&&
            BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span[4..])==ushort.MaxValue);
        Check(cleared.Payload.Length==6&&PotionLot(await Bag(ownerA,idA))==initialLot+2,
            "confirmed whole-cell drop clears the exact separate inventory slot");
        // P1-14: actor-owned bag operations, with exact wire deltas and
        // immediate durable snapshot. Both clients remain connected.
        int SlotLot(CharacterInventory bag,ushort address)=>bag.Cells.SingleOrDefault(c=>
            c.Box==9&&c.Slot==ZoneItemAddress.Decode(address).Slot)?.Lot??0;
        async Task<(ushort Code,List<FiestaPacket> Deltas)> BagOp(ushort from,ushort to,uint? quantity)
        {
            var body=new byte[quantity.HasValue?8:4];
            BinaryPrimitives.WriteUInt16LittleEndian(body,from);
            BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2),to);
            if(quantity is uint count)BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(4),count);
            await Send(za,quantity.HasValue?(ushort)0x300D:(ushort)0x300B,body);
            var deltas=new List<FiestaPacket>();
            ushort ack=quantity.HasValue?(ushort)0x300E:(ushort)0x300C;
            while(true)
            {
                var response=await za.ReadPacketAsync(ct);
                if(response.Opcode==0x3001)deltas.Add(response);
                if(response.Opcode==ack)
                {
                    if(response.Payload.Length!=2)throw new InvalidDataException("Invalid bag ACK size");
                    return (BinaryPrimitives.ReadUInt16LittleEndian(response.Payload.Span),deltas);
                }
            }
        }
        var joined=await BagOp(numericAddress,originalAddress,null);
        var joinedBag=await Bag(ownerA,idA);
        Check(joined.Code==0x241&&joined.Deltas.Count==2&&
            SlotLot(joinedBag,originalAddress)==2&&SlotLot(joinedBag,numericAddress)==0&&
            PotionLot(joinedBag)==initialLot+2&&
            durableStore.Load(idA)?.Inventory is {} joinedSaved&&SlotLot(joinedSaved,originalAddress)==2,
            "actor TCP relocation merges complete lot and saves before ACK");
        var divided=await BagOp(originalAddress,pickedAddress,1);
        var dividedBag=await Bag(ownerA,idA);
        Check(divided.Code==0x441&&divided.Deltas.Count==2&&
            divided.Deltas.All(p=>BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span)==
                BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span[2..]))&&
            SlotLot(dividedBag,originalAddress)==1&&SlotLot(dividedBag,pickedAddress)==1&&
            PotionLot(dividedBag)==initialLot+2&&
            durableStore.Load(idA)?.Inventory is {} dividedSaved&&SlotLot(dividedSaved,pickedAddress)==1,
            "actor TCP split sends native 300E success and two independent cell deltas after save");
        var invalidSplit=await BagOp(originalAddress,pickedAddress,1);
        var excessiveSplit=await BagOp(originalAddress,numericAddress,uint.MaxValue);
        Check(invalidSplit.Code==0x447&&excessiveSplit.Code==0x447&&
            invalidSplit.Deltas.Count==0&&excessiveSplit.Deltas.Count==0&&
            (await Bag(ownerA,idA)).Cells.SequenceEqual(dividedBag.Cells),
            "actor TCP invalid or excessive split refuses without inventory mutation");
        var rejoin=await BagOp(pickedAddress,originalAddress,null);
        Check(rejoin.Code==0x241&&rejoin.Deltas.Count==2&&
            SlotLot(await Bag(ownerA,idA),originalAddress)==2,
            "actor TCP can merge the separated lot again");
        int maxLot=potion.MaxLot!.Value;
        await Send(za,0x2001,CommandBody("&makeitem "+potion.IndexName+" "+maxLot.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var fullGrant=await Until(za,IsItemCell);
        ushort fullAddress=BinaryPrimitives.ReadUInt16LittleEndian(fullGrant.Payload.Span[2..]);
        // Split a single unit from the full destination, then merge the
        // two-unit source into the one-unit space; the excess must stay.
        var makeSpace=await BagOp(fullAddress,pickedAddress,1);
        if(makeSpace.Code!=0x441)throw new InvalidDataException("Could not split native max stack");
        var capped=await BagOp(originalAddress,fullAddress,null);
        var cappedBag=await Bag(ownerA,idA);
        Check(capped.Code==0x241&&capped.Deltas.Count==2&&
            SlotLot(cappedBag,fullAddress)==maxLot&&SlotLot(cappedBag,originalAddress)==1&&
            SlotLot(cappedBag,pickedAddress)==1&&PotionLot(cappedBag)==initialLot+2+maxLot,
            "actor TCP overflow merge respects original MaxLot and preserves excess");
        var fullSwap=await BagOp(originalAddress,fullAddress,null);
        var swappedBag=await Bag(ownerA,idA);
        Check(fullSwap.Code==0x241&&fullSwap.Deltas.Count==2&&
            SlotLot(swappedBag,originalAddress)==maxLot&&SlotLot(swappedBag,fullAddress)==1&&
            PotionLot(swappedBag)==initialLot+2+maxLot&&
            durableStore.Load(idA)?.Inventory is {} swappedSaved&&swappedSaved.Cells.SequenceEqual(swappedBag.Cells)&&
            PotionLot(await Bag(ownerB,idB))==otherInitial,
            "actor TCP full destination exchange is durable and never changes other player's bag");
        await Send(za,0x3010,new byte[2]);
        var invalidRing=await Until(za,p=>p.Opcode==0x3011);
        await Send(za,0x3020,new byte[2]);
        await Send(za,0x304A,Array.Empty<byte>());
        var sortUnavailable=await Until(za,p=>p.Opcode==0x304B);
        await Send(za,0x2027,Array.Empty<byte>());
        var tentUnavailable=await Until(za,p=>p.Opcode==0x2028);
        await Send(za,0x202A,Array.Empty<byte>());
        var foldUnavailable=await Until(za,p=>p.Opcode==0x202B);
        await Send(za,0x0804,Array.Empty<byte>());await Until(za,p=>p.Opcode==0x0805);
        Check(BinaryPrimitives.ReadUInt16LittleEndian(invalidRing.Payload.Span)==0x285&&
            !actorDiagnostics.Any(d=>d=="ZoneGameplay: event=UnsupportedPacketIgnored; opcode=0x3010; length=2")&&
            actorDiagnostics.Any(d=>d=="ZoneGameplay: event=UnsupportedPacketIgnored; opcode=0x3020; length=2")&&
            !actorDiagnostics.Any(d=>d=="ZoneGameplay: event=UnsupportedPacketIgnored; opcode=0x300D; length=8")&&
            (await Bag(ownerA,idA)).Cells.SequenceEqual(swappedBag.Cells)&&failures.IsEmpty,
            "invalid ring request receives refusal; split and ring handling preserve actor gameplay and heartbeat");
        Check(sortUnavailable.Payload.Span.SequenceEqual(new byte[]{0xAA,0x30})&&
            tentUnavailable.Payload.Span.SequenceEqual(new byte[]{0x82,0x0A})&&
            foldUnavailable.Payload.Span.SequenceEqual(new byte[]{0x82,0x0A})&&
            new[]{0x304A,0x2027,0x202A}.All(op=>actorDiagnostics.Any(d=>
            d==$"ZoneGameplay: event=KnownGameplayRequestDeferred; opcode=0x{op:X4}; length=0"))&&
            failures.IsEmpty&&(await Bag(ownerA,idA)).Cells.SequenceEqual(swappedBag.Cells),
            "native sort and pitch-tent gaps are nonfatal on the authenticated actor socket and do not mutate inventory");
        await Send(wa,0x0C18,new byte[]{1});await Send(wa,0x0C1F,new byte[]{0});
        await Expect(wa,0x0C14);await Send(wa,0x0C18,new byte[]{0});
        await Until(zb,p=>p.Opcode==0x1C0E&&BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span)==handleA);
        await Send(wb,0x0C18,new byte[]{1});await Send(wb,0x0C1F,new byte[]{0});
        await Expect(wb,0x0C14);await Send(wb,0x0C18,new byte[]{0});
        while(runtime.World.PlayerCount!=0)await Task.Delay(20,ct);
        int finalTick=actors.NowTenths(map);
        while(actors.NowTenths(map)<=finalTick)await Task.Delay(20,ct);
        Check(runtime.Roster.SavedCharacter(ownerA,1,0) is {} savedA&&savedA.CharacterId==idA&&
            savedA.X==goal.X&&savedA.Y==goal.Y&&savedA.Spirit?.Current==beforeSp-skill.Sp&&
            durableStore.Load(idA)?.Inventory is {} finalBag&&finalBag.Cells.SequenceEqual(swappedBag.Cells)&&
            runtime.Roster.SavedCharacter(ownerB,1,0)?.CharacterId==idB&&failures.IsEmpty,
            "both TCP clients disconnect and persist separately; empty map metronome keeps advancing");
    }
    finally
    {
        deadline.Cancel();await host;
        if(telemetry is not null)
        {
            await telemetry.DisposeAsync();
            if(telemetryReady)
            {
                var events=Directory.GetFiles(telemetry.RunDirectory,"events_*.jsonl").Order(StringComparer.Ordinal)
                    .SelectMany(File.ReadLines).Select(line=>{using var doc=JsonDocument.Parse(line);return doc.RootElement.Clone();}).ToArray();
                string? S(JsonElement e,string key)=>e.GetProperty(key).GetString();
                int N(JsonElement e,string key)=>e.GetProperty(key).GetInt32();
                int D(JsonElement e,string key)=>e.GetProperty("data").GetProperty(key).GetInt32();
                var bindings=events.Where(e=>S(e,"message")=="connection.session_bound").ToArray();
                var wire=events.Where(e=>S(e,"message") is "packet.received" or "packet.write_completed").ToArray();
                Check(bindings.Length==9&&bindings.Select(e=>S(e,"connection_id")).Distinct().Count()==9&&
                    bindings.GroupBy(e=>S(e,"session_id")).Count()==3&&bindings.GroupBy(e=>S(e,"session_id")).All(g=>
                        g.Select(e=>S(e,"component")).Order(StringComparer.Ordinal).SequenceEqual(new[]{"Login","WorldManager","Zone"})),
                    "OBS stable session IDs follow three independent Login/World/Zone paths");
                Check(telemetry.DroppedEventsCount==0&&wire.GroupBy(e=>S(e,"connection_id")).Count()==9&&
                    wire.GroupBy(e=>S(e,"connection_id")).All(g=>g.Select(e=>e.GetProperty("packet_index").GetInt64())
                        .SequenceEqual(Enumerable.Range(1,g.Count()).Select(i=>(long)i)))&&
                    new ushort[]{0x2441,0x2450,0x2451,0x2457,0x2452}.All(op=>
                        wire.Count(e=>N(e,"opcode")==op&&S(e,"message")=="packet.received")==observedClientPackets.Count(p=>!p.Received&&p.Opcode==op)&&
                        wire.Count(e=>N(e,"opcode")==op&&S(e,"message")=="packet.write_completed")==observedClientPackets.Count(p=>p.Received&&p.Opcode==op)),
                    "OBS canonical packet indexes and AoE wire counts match actual TCP peer observations without double counting");
                var accepted=events.Single(e=>S(e,"message")=="skill.accepted");
                string? trace=S(accepted,"trace_id");
                var request=wire.Single(e=>S(e,"message")=="packet.received"&&S(e,"trace_id")==trace);
                var launch=events.Single(e=>S(e,"message")=="skill.launched"&&S(e,"trace_id")==trace);
                var impact=events.Single(e=>S(e,"message")=="skill.impact"&&S(e,"trace_id")==trace);
                Check(trace is not null&&S(accepted,"parent_event_id")==S(request,"event_id")&&
                    S(launch,"parent_event_id")==S(accepted,"event_id")&&S(impact,"parent_event_id")==S(launch,"event_id")&&
                    D(impact,"sp_cost")==expectedSkillSp&&D(impact,"targets_selected")==2&&D(impact,"targets_in_radius")==2&&
                    D(impact,"targets_excluded")==0&&N(impact,"map_id")==map&&impact.GetProperty("map_epoch").GetInt64()>0&&
                    D(impact,"map_tick")>=D(launch,"map_tick")&&D(launch,"map_tick")>=D(accepted,"map_tick")&&
                    wire.Count(e=>S(e,"trace_id")==trace&&S(e,"message")=="packet.write_completed"&&N(e,"opcode")==0x2452)==3,
                    "OBS AoE receipt, decision, delayed launch, impact and all TCP writes share the trace and real SP cost");
                var projections=events.Where(e=>S(e,"message")=="skill.projection"&&S(e,"trace_id")==trace&&N(e,"opcode")==0x2452).ToArray();
                Check(projections.Length==2&&projections.Select(e=>D(e,"targets_selected")).Order().SequenceEqual(new[]{1,2})&&
                    projections.Select(e=>D(e,"targets_excluded")).Order().SequenceEqual(new[]{0,1})&&
                    projections.All(e=>S(e,"parent_event_id")==S(impact,"event_id"))&&
                    projections.All(e=>wire.Any(w=>S(w,"parent_event_id")==S(e,"event_id")&&S(w,"trace_id")==trace&&N(w,"opcode")==0x2452)),
                    "OBS full and partial observer projections retain independent parent links and counts");
                Check(events.Any(e=>S(e,"message")=="skill.rejected"&&S(e,"gap_kind")=="RULE_REJECTED")&&
                    events.Any(e=>S(e,"gap_kind")=="UNKNOWN_OPCODE"&&N(e,"opcode")==0xFFFF)&&
                    File.ReadAllText(Path.Combine(telemetry.RunDirectory,"unsupported.csv")).Contains("UNKNOWN_OPCODE",StringComparison.Ordinal)&&
                    !File.ReadAllText(Path.Combine(telemetry.RunDirectory,"unsupported.csv")).Contains("RULE_REJECTED",StringComparison.Ordinal),
                    "OBS rule rejection distinct from unknown opcode and only true gaps exported");
                var deferred=events.Where(e=>S(e,"message")=="protocol.gap"&&
                    S(e,"gap_kind")=="KNOWN_UNIMPLEMENTED"&&e.GetProperty("opcode").ValueKind==JsonValueKind.Number&&
                    N(e,"opcode") is 0x304A or 0x2027).ToArray();
                Check(deferred.Select(e=>N(e,"opcode")).Order().SequenceEqual(new[]{0x2027,0x304A})&&
                    deferred.All(e=>S(e,"session_id")==S(accepted,"session_id"))&&
                    events.Any(e=>S(e,"gap_kind")=="RULE_REJECTED"&&
                        e.GetProperty("opcode").ValueKind==JsonValueKind.Number&&N(e,"opcode")==0x2027)&&
                    !events.Any(e=>S(e,"gap_kind")=="INTENTIONAL_IGNORE"&&
                        e.GetProperty("opcode").ValueKind==JsonValueKind.Number&&N(e,"opcode")==0x0804),
                    "known empty gameplay requests preserve session with correlated gaps; invalid shape still closes and heartbeat request is not an ignore");
                var marker=events.Single(e=>S(e,"message")=="incident.marker");
                var text=string.Join("\n",Directory.GetFiles(telemetry.RunDirectory).Select(File.ReadAllText));
                Check(S(marker,"session_id")==S(accepted,"session_id")&&N(marker,"map_id")==map&&D(marker,"map_tick")>=D(impact,"map_tick")&&
                    S(marker,"note")=="lag combat [redacted]"&&forbidden.All(value=>!text.Contains(value,StringComparison.OrdinalIgnoreCase))&&
                    !text.Contains("payload_hex",StringComparison.Ordinal)&&!text.Contains("payload_base64",StringComparison.Ordinal)&&
                    File.ReadAllText(Path.Combine(telemetry.RunDirectory,"run-summary.md")).Contains("lag combat [redacted]",StringComparison.Ordinal),
                    "OBS authorized GM marker correlated; unauthorized chat and credentials/tickets never persisted");
            }
        }
    }
}

async Task<int> Scenario(RouNPreparation preparation, LocalGameListeners listeners, bool create,
    AdmissionCase admission, ExternalZoneAdmissionLoader? zoneLoader = null)
{
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
    var ct = deadline.Token;
    using var loginPeer = BoundPeer();
    using var worldPeer = BoundPeer();
    using var zonePeer = BoundPeer();
    using var unownedPeer = BoundPeer();
    var runtime = preparation.Runtime;
    const long accountId = 707;
    const string accountName = "runtimefixture";
    const string version = "fixture-version";
    const string password = "test-only-password";
    var transitionDiagnostics = new List<string>();
    var gameplayDiagnostics = new List<string>();
    var login = new LoginSession(new LoginVersionGate(version),
        new LoginAccountGate(new LocalTestAccount(accountName, Encoding.ASCII.GetBytes(password))));
    var fixture = new OwnedFixtureSecurity();
    var lobby = new TaskCompletionSource<WorldLobbyEntry>(TaskCreationOptions.RunContinuationsAsynchronously);
    var entered = new TaskCompletionSource<CombatRouteAndPosition>(TaskCreationOptions.RunContinuationsAsynchronously);
    var gameplay = new TaskCompletionSource<GameplayTransportResult>(TaskCreationOptions.RunContinuationsAsynchronously);
    var autosaveProof = new TaskCompletionSource<CombatCharacterSnapshot?>(TaskCreationOptions.RunContinuationsAsynchronously);
    FiestaConnection Transport(TcpClient accepted, TcpClient expected)
    {
        if (!Equals(accepted.Client.RemoteEndPoint, expected.Client.LocalEndPoint))
            throw new InvalidOperationException("Unexpected test-owned transport");
        return new FiestaConnection(accepted.GetStream());
    }
    var host = runtime.Sessions.RunLocalAsync(listeners, login, 1, fixture, accountId,
        socket => Transport(socket, loginPeer),
        socket => Transport(socket, worldPeer),
        (socket, entry, token) =>
        {
            lobby.TrySetResult(entry);
            if (admission == AdmissionCase.ExternalDenied)
                return (zoneLoader ?? throw new InvalidOperationException("Missing test loader"))
                    .AdmitAsync(socket, entry, token);
            // Only admit the exact peer owned by this test. No general network admission.
            return ValueTask.FromResult<FiestaConnection?>(
                Equals(socket.Client.RemoteEndPoint, zonePeer.Client.LocalEndPoint)
                    ? new FiestaConnection(socket.GetStream()) : null);
        },
        async (w, z, session, route, token) =>
        {
            entered.TrySetResult(new(route.CharacterId, route.MapId, session.ZonePosition(), session.IsZoneLoaded));
            // Change SP only in the first test-owned session; verify disk before
            // closing, so the existing disconnect save cannot satisfy the check.
            if (create && runtime.Roster.SpendOwnedSpirit(accountId,1,route,1)!=Outcome.Ok)
                throw new InvalidOperationException("Fixture SP change failed");
            int tick = 0;
            var result = await ZoneGameplayTransport.RunAsync(w, z, session, 10000, 500,
                () => tick++, now => { _ = runtime.World.Tick(now); }, token,
                previousWorldTick: runtime.World.LastTickTenths, afterWorldTick: () =>
                {
                    var saved = runtime.Autosave.Advance();
                    if (create && saved.Saved > 0 && !autosaveProof.Task.IsCompleted)
                        autosaveProof.TrySetResult(new JsonCombatCharacterStore(temporary.FullName).Load(route.CharacterId));
                }, packetDiagnostic: gameplayDiagnostics.Add,
                inventorySettings: new ZoneInventorySettings(runtime.Settings.Attributes, runtime.Data.InventoryItems),
                laboratoryAccountId: create ? accountId : null);
            gameplay.TrySetResult(result);
        }, ct, transitionDiagnostics.Add);

    async Task Send(FiestaConnection peer, ushort opcode, byte[] payload) =>
        await peer.WritePacketAsync(new FiestaPacket(opcode, payload), ct);
    async Task<FiestaPacket> Expect(FiestaConnection peer, ushort opcode)
    {
        var p = await peer.ReadPacketAsync(ct);
        if (p.Opcode != opcode) throw new InvalidDataException($"Expected {opcode:X4}, received {p.Opcode:X4}");
        return p;
    }
    bool ValidKqTime(FiestaPacket packet)
    {
        if (packet.Opcode != 0x581C || packet.Payload.Length != 40) return false;
        var body = packet.Payload.Span;
        long epoch = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - epoch) > 10) return false;
        var instant = DateTimeOffset.FromUnixTimeSeconds(epoch);
        var local = instant.LocalDateTime;
        int[] expected = { local.Second, local.Minute, local.Hour, local.Day,
            local.Month - 1, local.Year - 1900, (int)local.DayOfWeek,
            local.DayOfYear - 1, TimeZoneInfo.Local.IsDaylightSavingTime(instant) ? 1 : 0 };
        for (int i = 0; i < expected.Length; i++)
            if (BinaryPrimitives.ReadInt32LittleEndian(body[(4 + i * 4)..]) != expected[i]) return false;
        return true;
    }
    async Task<List<FiestaPacket>> Until(FiestaConnection peer, ushort final)
    {
        var list = new List<FiestaPacket>();
        for (int i = 0; i < 128; i++)
        {
            var p = await peer.ReadPacketAsync(ct);
            list.Add(p);
            if (p.Opcode == final) return list;
        }
        throw new InvalidDataException("Expected terminal packet absent");
    }

    try
    {
        await loginPeer.ConnectAsync(IPAddress.Loopback, listeners.LoginPort, ct);
        using var lp = new FiestaConnection(loginPeer.GetStream());
        await Expect(lp, 0x0807);
        byte[] versionBytes = new byte[64];
        Encoding.ASCII.GetBytes(version).CopyTo(versionBytes, 0);
        await Send(lp, 0x0C65, versionBytes);
        await Expect(lp, 0x0C67);
        byte[] account = new byte[316];
        Encoding.ASCII.GetBytes(accountName).CopyTo(account, 0);
        Encoding.ASCII.GetBytes(password).CopyTo(account, 260);
        await Send(lp, 0x0C5A, account);
        await Send(lp, 0x0C04, fixture.TestReply());
        await Expect(lp, 0x0C05);
        await Expect(lp, 0x0C0A);
        await Send(lp, 0x0C0B, new byte[] {1});
        var selected = await Expect(lp, 0x0C0C);
        Check(selected.Payload.Length == 83 && selected.Payload.Span[0] == 6 &&
            BinaryPrimitives.ReadUInt16LittleEndian(selected.Payload.Span[17..]) == listeners.WorldPort,
            "owned synthetic Login selects world and returns a reservation");

        await worldPeer.ConnectAsync(IPAddress.Loopback, listeners.WorldPort, ct);
        using var wp = new FiestaConnection(worldPeer.GetStream());
        var worldSeed = await Expect(wp, 0x0807);
        Check(worldSeed.Payload.Span.SequenceEqual(new byte[]{1,0}),
            "owned synthetic World peer receives configured seed before its entry request");
        byte[] worldRequest = new byte[320];
        Encoding.ASCII.GetBytes(accountName).CopyTo(worldRequest, 0);
        selected.Payload.Span[19..].CopyTo(worldRequest.AsSpan(256));
        await Send(wp, 0x0C0F, worldRequest);
        var list = await Expect(wp, 0x0C14);
        Check(list.Payload.Span[2] == (create ? 0 : 1), "shared store opens the expected persisted roster");
        await Send(wp, 0x080D, Array.Empty<byte>());
        var gameTime = await Expect(wp, 0x080E);
        Check(gameTime.Payload.Length == 3 && gameTime.Payload.Span[0] < 24 &&
            gameTime.Payload.Span[1] < 60 && gameTime.Payload.Span[2] < 60,
            "owned synthetic World peer receives game time and continues in lobby");
        var policy = runtime.Data.CreationPolicy;
        string name = Enumerable.Range(1, 100).Select(i => "LabHero" + i).First(policy.AllowsName);
        if (create)
        {
            byte[] avatar = new byte[25];
            Encoding.ASCII.GetBytes(name).CopyTo(avatar, 1);
            avatar[21] = 5; avatar[22] = policy.FreeHair[0];
            avatar[23] = policy.FreeColors[0]; avatar[24] = policy.FreeFaces[0];
            await Send(wp, 0x1401, avatar);
            await Expect(wp, 0x1406);
        }
        else
        {
            Check(BinaryPrimitives.ReadUInt32LittleEndian(list.Payload.Span[3..]) ==
                runtime.Roster.List(accountId, 1).Single().CharacterId, "reloaded avatar list matches the saved identity");
        }
        await Send(wp, 0x1001, new byte[] {0});
        if (create)
        {
            await Expect(wp, 0x1110);
            await Send(wp, 0x1111, new byte[] {1});
        }
        var link = await Expect(wp, 0x1003);
        var shortcutSize = await Expect(wp, 0x7005);
        var windowPosition = await Expect(wp, 0x700D);
        var shortcuts = await Expect(wp, 0x700F);
        var keyMap = await Expect(wp, 0x7032);
        var gameOptions = await Expect(wp, 0x7033);
        var coinInfo = await Expect(wp, 0x7034);
        Check(shortcutSize.Payload.Length == 25 && shortcutSize.Payload.Span[0] == 1 &&
            shortcutSize.Payload.Span[1..].SequenceEqual(new byte[24]) &&
            windowPosition.Payload.Length == 393 && windowPosition.Payload.Span[0] == 1 &&
            windowPosition.Payload.Span[1..].SequenceEqual(new byte[392]) &&
            shortcuts.Payload.Span.SequenceEqual(new byte[309]) &&
            keyMap.Payload.Span.SequenceEqual(new byte[2]) &&
            gameOptions.Payload.Span.SequenceEqual(new byte[2]) &&
            coinInfo.Payload.Span.SequenceEqual(new byte[2]),
            "authenticated World receives exact local default UI profile");
        var selectedPeer = admission == AdmissionCase.UnownedPeer ? unownedPeer : zonePeer;
        await selectedPeer.ConnectAsync(IPAddress.Loopback, listeners.ZonePort, ct);
        var entry = await lobby.Task.WaitAsync(ct);
        var expectedDiagnostics = new List<string>{
            "GameSession: phase=WorldAccept; event=Waiting",
            "GameSession: phase=WorldAccept; event=Connected",
            "WorldEntry: phase=SeedWrite; event=SeedSent",
            "WorldEntry: phase=InitialRead; event=Waiting",
            "WorldEntry: phase=InitialRead; event=PacketReceived; opcode=0x0C0F; length=320",
            "WorldEntry: phase=Admission; event=Accepted",
            "WorldEntry: phase=CharacterListWrite; end=CharacterListSent",
            "WorldLobby: phase=Entry; event=Completed",
            "WorldLobby: phase=LobbyRead; event=Waiting",
            "WorldLobby: phase=LobbyRead; event=PacketReceived; opcode=0x080D; length=0",
            "WorldLobby: phase=GameTimeWrite; event=GameTimeSent"};
        if (create)
        {
            expectedDiagnostics.Add("WorldLobby: phase=LobbyRead; event=Waiting");
            expectedDiagnostics.Add("WorldLobby: phase=LobbyRead; event=PacketReceived; opcode=0x1401; length=25");
        }
        expectedDiagnostics.Add("WorldLobby: phase=LobbyRead; event=Waiting");
        expectedDiagnostics.Add("WorldLobby: phase=LobbyRead; event=PacketReceived; opcode=0x1001; length=1");
        if (create)
        {
            expectedDiagnostics.Add("WorldLobby: phase=LobbyRead; event=Waiting");
            expectedDiagnostics.Add("WorldLobby: phase=LobbyRead; event=PacketReceived; opcode=0x1111; length=1");
        }
        expectedDiagnostics.Add("WorldLobby: phase=CharacterSelection; end=TransferSent");
        expectedDiagnostics.Add("GameSession: phase=WorldLobby; event=Completed");
        // Parallel socket diagnostics are ordered per reader, not globally.
        var expectedWorldLoading = new List<string>();
        void CheckTransitions(params string[] zoneEvents)
        {
            expectedDiagnostics.AddRange(zoneEvents);
            Check(transitionDiagnostics.Where(e=>!e.StartsWith("WorldLoading:",StringComparison.Ordinal) &&
                    !e.StartsWith("ZoneSight:",StringComparison.Ordinal)).SequenceEqual(expectedDiagnostics) &&
                transitionDiagnostics.Where(e=>e.StartsWith("WorldLoading:",StringComparison.Ordinal)).SequenceEqual(expectedWorldLoading),
                "host reports ordered structural metadata on each socket");
        }
        Check(entry.Reservation.MapId == preparation.MapId &&
            BinaryPrimitives.ReadUInt16LittleEndian(link.Payload.Span[16..]) == listeners.ZonePort,
            "character selection routes to the actual RouN field");

        if (admission is AdmissionCase.UnownedPeer or AdmissionCase.ExternalDenied)
        {
            Check(await host == GameSessionResult.ZoneUnavailable && !entered.Task.IsCompleted &&
                runtime.World.PlayerCount == 0 && !entry.Session.IsZoneLoaded &&
                entry.Session.ListCharacters().Count == 0,
                admission == AdmissionCase.ExternalDenied
                    ? "external Zone loader denies before map entry; lobby session closed"
                    : "unexpected Zone peer denied before map entry; lobby session closed");
            CheckTransitions(
                "ZoneEntry: phase=Provider; event=Waiting",
                "ZoneEntry: phase=Provider; end=Unavailable");
            return entry.Reservation.CharacterId;
        }
        using var zp = new FiestaConnection(zonePeer.GetStream());
        // Test-side data comparison, independently reproduced from reviewed files.
        byte[] request = new byte[22 + ZoneEntryCodec.ChecksumBytes];
        BinaryPrimitives.WriteUInt16LittleEndian(request, entry.Reservation.WorldHandle);
        Encoding.ASCII.GetBytes(name).CopyTo(request, 2);
        int offset = 22;
        foreach (string file in ZoneDataIntegrity.RequiredFiles)
        {
            byte[] raw = File.ReadAllBytes(Path.Combine(dataDirectory, file));
            byte[] body = raw[36..];
            new ShnCrypto().Crypt(body, 0, body.Length);
            body.CopyTo(raw, 36);
            Encoding.ASCII.GetBytes(Convert.ToHexString(MD5.HashData(raw)).ToLowerInvariant()).CopyTo(request, offset);
            offset += 32;
        }
        if (admission == AdmissionCase.InvalidData)
            request[22] = request[22] == (byte)'0' ? (byte)'1' : (byte)'0';
        await Send(zp, 0x1801, request);
        if (admission == AdmissionCase.InvalidData)
        {
            Check(await host == GameSessionResult.ZoneRejected && !entered.Task.IsCompleted &&
                runtime.World.PlayerCount == 0 && !entry.Session.IsZoneLoaded &&
                entry.Session.ListCharacters().Count == 0,
                "owned Zone peer with mismatched data denied; lobby session closed");
            CheckTransitions(
                "ZoneEntry: phase=Provider; event=Waiting",
                "ZoneEntry: phase=Provider; event=TransportReturned",
                "ZoneEntry: phase=MapLoginRead; event=Waiting",
                $"ZoneEntry: phase=MapLoginRead; event=PacketReceived; opcode=0x1801; length={request.Length}",
                "ZoneEntry: phase=MapLoginValidation; end=Rejected");
            return entry.Reservation.CharacterId;
        }
        var initial = await Until(zp, 0x1802);
        if (admission == AdmissionCase.InitialLoadTimeout)
        {
            // Existing owned synthetic peer deliberately sends no completion.
            // Observe the actual production deadline, not a shortened test timer.
            bool expired = false;
            try { _ = await host.WaitAsync(ct); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { expired = true; }
            Check(expired && !entered.Task.IsCompleted && runtime.World.PlayerCount == 0 &&
                !entry.Session.IsZoneLoaded && entry.Session.ListCharacters().Count == 0 &&
                runtime.Roster.SavedCharacter(accountId, 1, 0) is { } savedAfterTimeout &&
                savedAfterTimeout.CharacterId == entry.Reservation.CharacterId,
                "silent owned synthetic peer expires at initial-load deadline and session closes with saved identity");
            CheckTransitions(
                "ZoneEntry: phase=Provider; event=Waiting",
                "ZoneEntry: phase=Provider; event=TransportReturned",
                "ZoneEntry: phase=MapLoginRead; event=Waiting",
                $"ZoneEntry: phase=MapLoginRead; event=PacketReceived; opcode=0x1801; length={request.Length}",
                "ZoneEntry: phase=MapLoginValidation; event=Completed",
                "ZoneEntry: phase=InitialLoad; event=Waiting",
                "ZoneEntry: phase=InitialLoad; event=DeadlineConfigured; timeoutSeconds=15",
                "ZoneInitialLoad: phase=Preparation; event=Started",
                "ZoneInitialLoad: phase=InitialWrite; event=Started",
                "ZoneInitialLoad: phase=Read; event=Waiting",
                "ZoneInitialLoad: phase=Read; end=DeadlineExpired",
                "ZoneEntry: phase=InitialLoad; end=DeadlineExpired");
            return entry.Reservation.CharacterId;
        }
        // The owned peer waits for World replies while Zone remains loading.
        foreach (var query in new (ushort Request, ushort Reply, int Length)[]
            { (0x7001,0x700F,309), (0x7004,0x7005,25), (0x700C,0x700D,393), (0x7C06,0x7C07,4) })
        {
            await Send(wp, query.Request, Array.Empty<byte>());
            var reply = await Expect(wp, query.Reply);
            byte[] expected = query.Request switch {
                0x7C06 => new byte[]{0xB1,0x0D,0,0},
                _ => new byte[query.Length]
            };
            if (query.Request is 0x7004 or 0x700C) expected[0]=1;
            if (!reply.Payload.Span.SequenceEqual(expected))
                throw new InvalidDataException("Unexpected loading query reply");
            expectedWorldLoading.Add($"WorldLoading: event=PacketReceived; opcode=0x{query.Request:X4}; length=0");
        }
        // Reproduce the observed heartbeat ACK followed by KQ refresh.
        // On reconnect, defer the first refresh to gameplay to exercise both paths.
        await Send(wp, 0x0805, Array.Empty<byte>());
        expectedWorldLoading.Add("WorldLoading: event=PacketReceived; opcode=0x0805; length=0");
        if (create)
        {
            await Send(wp, 0x581B, Array.Empty<byte>());
            var kqTime = await Expect(wp, 0x581C);
            Check(ValidKqTime(kqTime) && !entered.Task.IsCompleted && !host.IsCompleted,
                "WorldLoading answers first KQ refresh with native time32 and tm before 0x1803");
            expectedWorldLoading.Add("WorldLoading: event=PacketReceived; opcode=0x581B; length=0");
        }
        // Every legacy write during loading is consumed, with no wire reply.
        var legacyWrites = new (ushort Opcode,int Length)[] {(0x7010,1024),(0x7011,24),(0x7012,60),
            (0x7013,1),(0x7014,64),(0x7015,392),(0x7016,308)};
        foreach (var write in legacyWrites)
        {
            await Send(wp, write.Opcode, new byte[write.Length]);
            expectedWorldLoading.Add($"WorldLoading: event=PacketReceived; opcode=0x{write.Opcode:X4}; length={write.Length}");
            expectedWorldLoading.Add($"WorldLoading: event=OptionWriteConsumed; opcode=0x{write.Opcode:X4}; length={write.Length}; persisted=false");
        }
        var loadingShortcut=new byte[]{1,3,2,0,4,0,0,0,0,0,0};
        await Send(wp,0x7037,loadingShortcut);
        expectedWorldLoading.Add("WorldLoading: event=PacketReceived; opcode=0x7037; length=11");
        expectedWorldLoading.Add("WorldLoading: event=OptionWriteConsumed; opcode=0x7037; length=11; persisted=false");
        await Send(wp, 0x7004, Array.Empty<byte>());
        var writeBarrier = await Expect(wp, 0x7005);
        expectedWorldLoading.Add("WorldLoading: event=PacketReceived; opcode=0x7004; length=0");
        Check(writeBarrier.Payload.Length == 25 && !entered.Task.IsCompleted && !host.IsCompleted,
            "all seven legacy writes survive WorldLoading without an invented ACK");
        // The next option reply is a barrier: no extra heartbeat or empty KQ delta.
        await Send(wp, 0x0804, Array.Empty<byte>());
        await Send(wp, 0x7004, Array.Empty<byte>());
        var loadingHeartbeat = await Expect(wp, 0x0805);
        var loadingOption = await Expect(wp, 0x7005);
        Check(loadingHeartbeat.Payload.IsEmpty && loadingOption.Payload.Length == 25 &&
            loadingOption.Payload.Span[0] == 1 && !entered.Task.IsCompleted && !host.IsCompleted,
            "WorldLoading consumes heartbeat ACK and answers REQ without ending initial load");
        expectedWorldLoading.Add("WorldLoading: event=PacketReceived; opcode=0x0804; length=0");
        expectedWorldLoading.Add("WorldLoading: event=PacketReceived; opcode=0x7004; length=0");
        await Send(zp, 0x7C06, Array.Empty<byte>());
        var zonePrison = await Expect(zp, 0x7C07);
        Check(zonePrison.Payload.Span.SequenceEqual(new byte[]{0xB1,0x0D,0,0}) &&
            !entered.Task.IsCompleted, "World options and both prison queries complete before Zone confirmation");
        await Send(zp, 0x1803, Array.Empty<byte>());
        var postLoad = await Until(zp, 0x245F);
        var loaded = await entered.Task.WaitAsync(ct);
        var start = runtime.Data.Characters.Defaults.Find(1)!;
        Check(initial[0].Opcode == 0x1038 &&
            BinaryPrimitives.ReadUInt32LittleEndian(initial[0].Payload.Span) == loaded.Id &&
            loaded.Map == preparation.MapId && loaded.Loaded &&
            loaded.Position == new PursuitPoint(start.X, start.Y) &&
            postLoad.Any(p => p.Opcode == 0x1C09) && runtime.World.PlayerCount == 1,
            "owned synthetic peer reaches actual RouN with original position and NPC projection");
        // Owner reports this burst is automatic, not a manual chat action.
        // Synthetic ampersand text has the same 13-byte body length; its
        // real content is unknown and must not be executed or guessed.
        byte[] startupChat = new byte[13];
        startupChat[1] = 11;
        Encoding.ASCII.GetBytes("&test-probe").CopyTo(startupChat, 2);
        await Send(zp, 0x2001, startupChat);
        for (int i = 0; i < 3; i++)
            await Send(zp, 0x200B, Array.Empty<byte>());
        await Send(zp, 0x302C, new byte[] {0, 0});
        var firstRewardPage = await Expect(zp, 0x302D);
        await Send(zp, 0x302C, new byte[] {1, 0});
        var secondRewardPage = await Expect(zp, 0x302D);
        Check(firstRewardPage.Payload.Span.SequenceEqual(new byte[] {0, 0}) &&
            secondRewardPage.Payload.Span.SequenceEqual(new byte[] {0, 0}) &&
            entry.Session.IsZoneLoaded && !host.IsCompleted,
            "automatic Zone startup burst and repeated reward page requests return empty native-shaped pages");

        // Unimplemented, native-shaped UI requests are inert and do not close
        // the connection or generate fictitious responses; heartbeat is a barrier.
        foreach (var query in new (ushort Opcode, byte[] Body)[]
        {
            (0x201C, new byte[] {1,0}), (0x3020, new byte[] {0,0}),
            (0x3028, new byte[] {0}), (0x4416, new byte[] {1,0})
        })
            await Send(zp, query.Opcode, query.Body);
        await Send(zp, 0x0804, Array.Empty<byte>());
        var startupBarrier = await Expect(zp, 0x0805);
        Check(startupBarrier.Payload.IsEmpty && entry.Session.IsZoneLoaded &&
            runtime.World.PlayerCount == 1 && !host.IsCompleted,
            "unimplemented secondary UI requests are dropped without replies or gameplay interruption");
        // Verify a real mapped command after the burst, not merely an open socket.
        byte[] chatText = Encoding.ASCII.GetBytes("hello RouN");
        var chatRequest = new byte[2 + chatText.Length];
        chatRequest[1] = (byte)chatText.Length;
        chatText.CopyTo(chatRequest, 2);
        await Send(zp, 0x2001, chatRequest);
        var chatReply = await Expect(zp, 0x2002);
        var expectedChat = new byte[7 + chatText.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(expectedChat.AsSpan(1), entry.Session.Handle);
        expectedChat[3] = (byte)chatText.Length;
        expectedChat[4] = 2;
        chatText.CopyTo(expectedChat, 7);
        Check(chatReply.Payload.Span.SequenceEqual(expectedChat) && entry.Session.IsZoneLoaded && !host.IsCompleted,
            "first Zone gameplay chat returns exact native local SOMEONECHAT body");

        // Invalid/empty chat, ampersand commands and unsupported item links are
        // non-mutating drops, never echoed or interpreted. Heartbeat is a barrier.
        await Send(zp, 0x2001, Array.Empty<byte>());
        await Send(zp, 0x2001, new byte[] {0, 0});
        await Send(zp, 0x2001, new byte[] {0, 2, (byte)'&', (byte)'x'});
        var linkedChat = new byte[106];
        linkedChat[0] = 1; linkedChat[1] = 1; linkedChat[2] = (byte)'x';
        await Send(zp, 0x2001, linkedChat);
        await Send(zp, 0x0805, Array.Empty<byte>());
        await Send(zp, 0x0804, Array.Empty<byte>());
        var zoneHeartbeat = await Expect(zp, 0x0805);
        // No second ACK or chat response may precede this ordinary query.
        await Send(zp, 0x7C06, Array.Empty<byte>());
        var gameplayPrison = await Expect(zp, 0x7C07);
        Check(zoneHeartbeat.Payload.IsEmpty &&
            gameplayPrison.Payload.Span.SequenceEqual(new byte[] {0xB1,0x0D,0,0}) &&
            entry.Session.IsZoneLoaded && runtime.World.PlayerCount == 1 && !host.IsCompleted,
            "Zone drops non-mutating chat variants and consumes/answers heartbeat without ending gameplay");

        // Legacy walk/run and existing move variants must all reach the
        // authoritative position guard; forged origin never changes position.
        var invalidMove = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(invalidMove, uint.MaxValue);
        var expectedPosition = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(expectedPosition, (uint)start.X);
        BinaryPrimitives.WriteUInt32LittleEndian(expectedPosition.AsSpan(4), (uint)start.Y);
        bool movementGuards = true;
        foreach (ushort moveOpcode in new ushort[] {0x2003,0x2005,0x2017,0x2019})
        {
            await Send(zp, moveOpcode, invalidMove);
            var correction = await Expect(zp, 0x201B);
            movementGuards &= correction.Payload.Span.SequenceEqual(expectedPosition);
        }
        await Send(zp, 0x2012, expectedPosition);
        await Send(zp, 0x0804, Array.Empty<byte>());
        var stopBarrier = await Expect(zp, 0x0805);
        Check(movementGuards && stopBarrier.Payload.IsEmpty && entry.Session.IsZoneLoaded &&
            entry.Session.ZonePosition() == loaded.Position && !host.IsCompleted,
            "legacy and current Zone movement routes retain authoritative correction and stop");

        if (create)
        {
            var snapshot = await autosaveProof.Task.WaitAsync(ct);
            Check(snapshot is { } stored && stored.CharacterId==loaded.Id &&
                stored.Spirit?.Current==runtime.Data.Characters.Find(1)!.Sp-1 &&
                stored.MapId==loaded.Map && runtime.World.PlayerCount==1 && !host.IsCompleted,
                "gameplay tick autosaves changed SP to the real JSON store before disconnect");
        }
        // On a fresh reconnect the first KQ refresh can arrive after the handoff.
        // On the creation path, the clock was already sent by WorldLoading.
        if (!create)
        {
            await Send(wp, 0x581B, Array.Empty<byte>());
            var kqTime = await Expect(wp, 0x581C);
            Check(ValidKqTime(kqTime) && entry.Session.IsZoneLoaded && !host.IsCompleted,
                "World gameplay answers first KQ refresh on a new session");
        }
        await Send(wp, 0x581B, Array.Empty<byte>());
        await Send(wp, 0x700C, Array.Empty<byte>());
        var kqBarrier = await Expect(wp, 0x700D);
        Check(kqBarrier.Payload.Length == 393 && kqBarrier.Payload.Span[0] == 1 &&
            entry.Session.IsZoneLoaded && runtime.World.PlayerCount == 1 && !host.IsCompleted,
            "Repeated KQ refresh emits no duplicate clock or empty deltas across handoff and gameplay");

        // Once the loading reader has relinquished World, its gameplay
        // successor must also accept the same keepalive traffic.
        await Send(wp, 0x0805, Array.Empty<byte>());
        await Send(wp, 0x0804, Array.Empty<byte>());
        await Send(wp, 0x7004, Array.Empty<byte>());
        var gameplayHeartbeat = await Expect(wp, 0x0805);
        var gameplayOption = await Expect(wp, 0x7005);
        Check(gameplayHeartbeat.Payload.IsEmpty && gameplayOption.Payload.Length == 25 &&
            gameplayOption.Payload.Span[0] == 1 && entry.Session.IsZoneLoaded &&
            runtime.World.PlayerCount == 1 && !host.IsCompleted,
            "World gameplay consumes heartbeat ACK and answers REQ after 0x1803");
        foreach (var write in legacyWrites)
            await Send(wp, write.Opcode, new byte[write.Length]);
        await Send(wp, 0x0804, Array.Empty<byte>());
        var gameplayWriteBarrier = await Expect(wp, 0x0805);
        Check(gameplayWriteBarrier.Payload.IsEmpty && entry.Session.IsZoneLoaded && !host.IsCompleted,
            "all seven legacy writes survive World gameplay without an invented ACK");
        // Compare the actual TCP 1802 packet against the original class row
        // and currently worn ItemInfo values (not starter grant assumptions).
        var parameterRoute = runtime.World.RouteOf(loaded.Id)!.Value;
        var parameterState = runtime.Roster.CaptureOwnedParameters(accountId, 1, parameterRoute)!.Value;
        var classRow = parameterState.ClassStats ?? throw new InvalidDataException("Missing original class row");
        var wornItems = runtime.Roster.CaptureOwnedInventory(accountId, 1, parameterRoute)!.Cells
            .Where(c=>c.Box==8).Select(c=>runtime.Data.InventoryItems!.Find(c.ItemId)!).ToArray();
        var equippedWeapon = wornItems.FirstOrDefault(i=>i.ItemClass==5);
        int[] primary = [classRow.Strength,classRow.Constitution,classRow.Dexterity,classRow.Intelligence,0,classRow.MentalPower];
        int[] itemTotals = [Math.Max(0,equippedWeapon?.MinPhysical ?? 0),Math.Max(0,equippedWeapon?.MaxPhysical ?? 0),
            wornItems.Sum(i=>Math.Max(0,i.PhysicalArmour ?? 0)),wornItems.Sum(i=>Math.Max(0,i.Aim ?? 0)),
            checked((int)EmuZoneDamage.EffectiveEvasion(classRow.Level,classRow.Dexterity,
                wornItems.Sum(i=>Math.Max(0,i.Evasion ?? 0)),parameterState.FreeEffects.Evasion,0)),Math.Max(0,equippedWeapon?.MinMagic ?? 0),
            Math.Max(0,equippedWeapon?.MaxMagic ?? 0),wornItems.Sum(i=>Math.Max(0,i.MagicArmour ?? 0)),
            wornItems.Sum(i=>Math.Max(0,i.MagicAim ?? 0)),wornItems.Sum(i=>Math.Max(0,i.MagicEvasion ?? 0))];
        var parameterBody = initial.Single(p=>p.Opcode==0x1802).Payload.ToArray();
        int WireInt(int offset)=>BinaryPrimitives.ReadInt32LittleEndian(parameterBody.AsSpan(offset));
        Check(parameterBody.Length==242 &&
            primary.Select((v,i)=>WireInt(18+i*8)==v && WireInt(22+i*8)==(i==4?0:Math.Max(1,v))).All(v=>v) &&
            itemTotals.Select((v,i)=>WireInt(66+i*8)==0 && WireInt(70+i*8)==v).All(v=>v) &&
            itemTotals[1]>0 &&
            WireInt(146)==parameterState.State.MaxHp && WireInt(150)==parameterState.Spirit!.Value.Maximum,
            "TCP map ACK projects native base/total pairs from real class and current worn item rows");
        var refreshBody=postLoad.Single(p=>p.Opcode==0x1035).Payload.ToArray();
        var refreshValues=Enumerable.Range(0,refreshBody[0]).ToDictionary(i=>refreshBody[1+5*i],
            i=>BinaryPrimitives.ReadUInt32LittleEndian(refreshBody.AsSpan(2+5*i)));
        Check(refreshBody.Length==141 && refreshValues.Count==28 && !refreshValues.ContainsKey(4) &&
            new byte[]{0,1,2,3,5,14,15}.All(flag=>
                refreshValues[flag]==(uint)WireInt(22+8*flag)) &&
            Enumerable.Range(6,8).All(flag=>refreshValues[(byte)flag]==(uint)ZoneMapLoadCodec.ProjectDisplayed(
                parameterState,parameterState.EquipmentParameters!.Value)[flag-6]) &&
            refreshValues[0x10]==(uint)parameterState.State.MaxHp &&
            refreshValues[0x11]==(uint)parameterState.Spirit!.Value.Maximum &&
            BinaryPrimitives.ReadUInt32LittleEndian(postLoad.Single(p=>p.Opcode==0x240F).Payload.Span)==
                BinaryPrimitives.ReadUInt32LittleEndian(initial[0].Payload.Span.Slice(46,4)),
            "TCP final refresh preserves original primary totals and projects engagement accessors separately from current SP");
        // Verify the exact original NPC catalogue projection (monsters are separate).
        var expectedNpcs = runtime.Data.Npcs.Npcs.Count(n => n.Map.Equals("RouN", StringComparison.OrdinalIgnoreCase) &&
            (!n.Role.EndsWith("Gate", StringComparison.OrdinalIgnoreCase) ||
                runtime.Data.Npcs.Gates.Any(g => g.Npc.RowId == n.RowId)));
        Check(expectedNpcs > 0 && postLoad.Where(p => p.Opcode == 0x1C09).Sum(p => (int)p.Payload.Span[0]) == expectedNpcs,
            "RouN has zero regen monsters but its original NPC and ordinary gate records are projected");

        var gateLog = transitionDiagnostics.SingleOrDefault(s=>s.StartsWith("ZoneSight: event=Gate; map=RouN;",StringComparison.Ordinal) &&
            s.Contains("argument=GateRou2;",StringComparison.Ordinal));
        var realGate = runtime.Data.Npcs.Gates.Single(g=>g.Npc.Map=="RouN" && g.Npc.Argument=="GateRou2");
        Check(transitionDiagnostics.Any(s=>s.StartsWith($"ZoneSight: event=Initial; map=RouN; x={start.X}; y={start.Y}; radius=10000;",StringComparison.Ordinal)) &&
            gateLog is not null && gateLog.Contains($"x={realGate.Npc.Position.X}; y={realGate.Npc.Position.Y};",StringComparison.Ordinal) &&
            gateLog.Contains("projected=true;",StringComparison.Ordinal) &&
            transitionDiagnostics.Any(s=>s.StartsWith("ZoneSight: event=Npc; map=RouN;",StringComparison.Ordinal) &&
                s.Contains("withinRadius=",StringComparison.Ordinal)),
            "town sight diagnostic identifies actual origin, original gate and nearby projected NPCs");
        // Test an actual laboratory grant with an original supported starter item.
        ushort grantId = runtime.Data.Characters.Find(1)!.WeaponId;
        byte[] commandText = Encoding.ASCII.GetBytes("&makeitem " + grantId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var commandBody = new byte[2 + commandText.Length];
        commandBody[1] = (byte)commandText.Length;
        commandText.CopyTo(commandBody, 2);
        await Send(zp, 0x2001, commandBody);
        if (create)
        {
            var delta = await Expect(zp, 0x3001);
            Check(BinaryPrimitives.ReadUInt16LittleEndian(delta.Payload.Span[4..]) == grantId &&
                new JsonCombatCharacterStore(temporary.FullName).Load(loaded.Id)?.Inventory?.Cells.Any(c => c.Box == 9 && c.ItemId == grantId && c.Lot == 1) == true,
                "authorized laboratory item grant sends cell delta and persists before reply");
        }
        else
        {
            await Send(zp, 0x0804, Array.Empty<byte>());
            var deniedBarrier = await Expect(zp, 0x0805);
            Check(deniedBarrier.Payload.IsEmpty && !host.IsCompleted,
                "unconfigured laboratory command is denied without closing the game");
        }

        async Task Command(string command)
        {
            byte[] content = Encoding.ASCII.GetBytes(command);
            var body = new byte[content.Length + 2];
            body[1] = (byte)content.Length;
            content.CopyTo(body, 2);
            await Send(zp, 0x2001, body);
        }
        await Command("&makeitem");
        await Command("&makeitem 65535");
        await Command("&makeitem " + grantId.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 0");
        await Command("&linkto invalid-map -1 0");
        await Command("&not-a-real-command");
        await Send(zp, 0x0804, Array.Empty<byte>());
        _ = await Expect(zp, 0x0805);

        if(create)
        {
            // Actual owned TCP peer; original level-one SP potion, not a synthetic
            // packet injection into the server session. Existing autosave proof ran earlier.
            var potion=runtime.Data.InventoryItems?.FindByIndex("BestLowSpPotion")
                ?? throw new InvalidOperationException("Missing original SP potion");
            await Command("&makeitem "+potion.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var potionDelta=await Expect(zp,0x3001);
            byte slot=(byte)(BinaryPrimitives.ReadUInt16LittleEndian(potionDelta.Payload.Span)&1023);
            await Send(zp,0x3015,new[]{slot,(byte)9});
            var completedPotion=await Expect(zp,0x301A);
            var consumedPotion=await Expect(zp,0x3001);
            var ackPotion=await Expect(zp,0x3016);
            var updatedSp=await Expect(zp,0x240F);
            var persistedPotion=new JsonCombatCharacterStore(temporary.FullName).Load(loaded.Id);
            Check(completedPotion.Payload.IsEmpty &&
                consumedPotion.Payload.Span[^2..].SequenceEqual(new byte[]{255,255}) &&
                BinaryPrimitives.ReadUInt16LittleEndian(ackPotion.Payload.Span)==0x700 &&
                BinaryPrimitives.ReadUInt16LittleEndian(ackPotion.Payload.Span[2..])==potion.Id &&
                BinaryPrimitives.ReadUInt32LittleEndian(updatedSp.Payload.Span)==(uint)parameterState.Spirit!.Value.Maximum &&
                persistedPotion?.Spirit?.Current==parameterState.Spirit.Value.Maximum &&
                persistedPotion.Inventory?.Cells.Any(c=>c.Box==9 && c.Slot==slot)==false &&
                !host.IsCompleted,
                "TCP original SP potion restores SP, clears its lot and saves before reply");
        }

        GameplayTransportResult ended;
        if (create)
        {
            // The original client first prepares, can cancel, then confirms
            // character selection on World and requests the list on that socket.
            await Send(zp, 0x1071, Array.Empty<byte>());
            await Send(zp, 0x1072, Array.Empty<byte>());
            await Send(zp, 0x1071, Array.Empty<byte>());
            await Send(zp, 0x0804, Array.Empty<byte>());
            _ = await Expect(zp, 0x0805);
            await Send(zp, 0x0C18, new byte[] {1});
            await Send(wp, 0x0C18, new byte[] {1});
            await Send(wp, 0x0C1F, new byte[] {0});
            var returned = await Expect(wp, 0x0C14);
            ended = await gameplay.Task.WaitAsync(ct);
            if (ended.End != GameplayTransportEnd.ReturnedToLobby || returned.Payload.Span[2] != 1 ||
                runtime.World.PlayerCount != 0 || host.IsCompleted)
                throw new InvalidDataException("Lobby return lost the authenticated World or roster");
            // Exact client-reported order: list, game time, legacy writes.
            await Send(wp, 0x080D, Array.Empty<byte>());
            _ = await Expect(wp, 0x080E);
            await Send(wp, 0x7011, new byte[24]);
            foreach (var write in legacyWrites.Where(w=>w.Opcode!=0x7011))
                await Send(wp, write.Opcode, new byte[write.Length]);
            await Send(wp,0x7037,new byte[]{1,3,2,0,40,0,0,0,0,0,0});
            await Send(wp, 0x0C1F, new byte[] {0});
            var afterWrites = await Expect(wp, 0x0C14);
            Check(afterWrites.Payload.Span.SequenceEqual(returned.Payload.Span) && !host.IsCompleted,
                "resumed lobby retains the real character list after all seven late legacy writes");
            await Send(wp, 0x0C18, new byte[] {0});
        }
        else
        {
            await Send(wp, 0x581B, new byte[] {1});
            ended = await gameplay.Task.WaitAsync(ct);
            if (ended.End != GameplayTransportEnd.UnsupportedWorldPacket || ended.Opcode != 0x581B)
                throw new InvalidDataException("Malformed KQ refresh was not rejected");
        }
        Check(await host == GameSessionResult.Completed && runtime.World.PlayerCount == 0 &&
            runtime.Roster.SavedCharacter(accountId, 1, 0) is { } saved &&
            saved.CharacterId == loaded.Id && saved.MapId == preparation.MapId,
            "session closes and saves the real field binding");
        Check(gameplayDiagnostics.Count(s => s.StartsWith("ZoneGameplay: event=UnsupportedPacketIgnored;", StringComparison.Ordinal)) == 4 &&
            gameplayDiagnostics.Count(s => s == "ZoneGameplay: event=RewardInventoryPageSent; count=0") == 2,
            "secondary UI and reward projection diagnostics are complete and distinct");
        // Prefix is the unchanged original gameplay diagnostic contract.
        Check(gameplayDiagnostics.Where(s=>s.StartsWith("ZoneGameplay:",StringComparison.Ordinal)).Take(41).SequenceEqual(new[]
        {
            "ZoneGameplay: event=PacketReceived; opcode=0x2001; length=13",
            "ZoneGameplay: event=Chat; disposition=DroppedCommand; reason=UnknownCommand",
            "ZoneGameplay: event=PacketReceived; opcode=0x200B; length=0",
            "ZoneGameplay: event=PacketReceived; opcode=0x200B; length=0",
            "ZoneGameplay: event=PacketReceived; opcode=0x200B; length=0",
            "ZoneGameplay: event=PacketReceived; opcode=0x302C; length=2",
            "ZoneGameplay: event=RewardInventoryPageSent; count=0",
            "ZoneGameplay: event=PacketReceived; opcode=0x302C; length=2",
            "ZoneGameplay: event=RewardInventoryPageSent; count=0",
            "ZoneGameplay: event=PacketReceived; opcode=0x201C; length=2",
            "ZoneGameplay: event=UnsupportedPacketIgnored; opcode=0x201C; length=2",
            "ZoneGameplay: event=PacketReceived; opcode=0x3020; length=2",
            "ZoneGameplay: event=UnsupportedPacketIgnored; opcode=0x3020; length=2",
            "ZoneGameplay: event=PacketReceived; opcode=0x3028; length=1",
            "ZoneGameplay: event=UnsupportedPacketIgnored; opcode=0x3028; length=1",
            "ZoneGameplay: event=PacketReceived; opcode=0x4416; length=2",
            "ZoneGameplay: event=UnsupportedPacketIgnored; opcode=0x4416; length=2",
            "ZoneGameplay: event=PacketReceived; opcode=0x0804; length=0",
            "ZoneGameplay: event=HeartbeatAck",
            $"ZoneGameplay: event=PacketReceived; opcode=0x2001; length={chatRequest.Length}",
            "ZoneGameplay: event=Chat; disposition=LocalChatSent",
            "ZoneGameplay: event=PacketReceived; opcode=0x2001; length=0",
            "ZoneGameplay: event=Chat; disposition=DroppedMalformed",
            "ZoneGameplay: event=PacketReceived; opcode=0x2001; length=2",
            "ZoneGameplay: event=Chat; disposition=DroppedEmpty",
            "ZoneGameplay: event=PacketReceived; opcode=0x2001; length=4",
            "ZoneGameplay: event=Chat; disposition=DroppedCommand; reason=UnknownCommand",
            "ZoneGameplay: event=PacketReceived; opcode=0x2001; length=106",
            "ZoneGameplay: event=Chat; disposition=DroppedItemLinks",
            "ZoneGameplay: event=PacketReceived; opcode=0x0805; length=0",
            "ZoneGameplay: event=HeartbeatConsumed",
            "ZoneGameplay: event=PacketReceived; opcode=0x0804; length=0",
            "ZoneGameplay: event=HeartbeatAck",
            "ZoneGameplay: event=PacketReceived; opcode=0x7C06; length=0",
            "ZoneGameplay: event=PacketReceived; opcode=0x2003; length=16",
            "ZoneGameplay: event=PacketReceived; opcode=0x2005; length=16",
            "ZoneGameplay: event=PacketReceived; opcode=0x2017; length=16",
            "ZoneGameplay: event=PacketReceived; opcode=0x2019; length=16",
            "ZoneGameplay: event=PacketReceived; opcode=0x2012; length=8",
            "ZoneGameplay: event=PacketReceived; opcode=0x0804; length=0",
            "ZoneGameplay: event=HeartbeatAck"
        }), "Zone gameplay diagnostics record only ordered structural metadata and dispositions");
        Check(gameplayDiagnostics.Contains("ZoneGameplay: event=Chat; disposition=DroppedCommand; reason=UnknownCommand") &&
            (create
                ? gameplayDiagnostics.Contains("ZoneGameplay: event=Chat; disposition=LaboratoryCommandRejected; reason=InvalidSyntax") &&
                  gameplayDiagnostics.Contains("ZoneGameplay: event=Chat; disposition=LaboratoryCommandRejected; reason=ItemNotFound") &&
                  gameplayDiagnostics.Contains("ZoneGameplay: event=Chat; disposition=LaboratoryCommandRejected; reason=InvalidCount") &&
                  gameplayDiagnostics.Contains("ZoneGameplay: event=Chat; disposition=LaboratoryCommandRejected; reason=PortalSettingsUnavailable")
                : gameplayDiagnostics.Contains("ZoneGameplay: event=Chat; disposition=LaboratoryCommandDenied; reason=NotAuthorized")) &&
            !gameplayDiagnostics.Any(s=>s.Contains("&makeitem",StringComparison.Ordinal) || s.Contains("invalid-map",StringComparison.Ordinal)),
            "laboratory refusal logs contain fixed reason labels without command arguments");
        // The return-lobby diagnostics are a new suffix after initial load.
        if (create)
        {
            int returnedIndex = transitionDiagnostics.IndexOf("GameSession: phase=WorldLobby; event=Returned");
            if (returnedIndex < 0 || !transitionDiagnostics.Skip(returnedIndex).Contains(
                    "WorldLobby: phase=CharacterListWrite; end=Logout") &&
                !transitionDiagnostics.Skip(returnedIndex).Contains("WorldLobby: phase=LobbyRead; end=Logout"))
                throw new InvalidDataException("Missing resumed lobby logout diagnostics");
            transitionDiagnostics.RemoveRange(returnedIndex, transitionDiagnostics.Count - returnedIndex);
        }
        CheckTransitions(
            "ZoneEntry: phase=Provider; event=Waiting",
            "ZoneEntry: phase=Provider; event=TransportReturned",
            "ZoneEntry: phase=MapLoginRead; event=Waiting",
            $"ZoneEntry: phase=MapLoginRead; event=PacketReceived; opcode=0x1801; length={request.Length}",
            "ZoneEntry: phase=MapLoginValidation; event=Completed",
            "ZoneEntry: phase=InitialLoad; event=Waiting",
            "ZoneEntry: phase=InitialLoad; event=DeadlineConfigured; timeoutSeconds=15",
            "ZoneInitialLoad: phase=Preparation; event=Started",
            "ZoneInitialLoad: phase=InitialWrite; event=Started",
            "ZoneInitialLoad: phase=Read; event=Waiting",
            "ZoneInitialLoad: phase=Read; event=PacketReceived; opcode=0x7C06; length=0",
            "ZoneInitialLoad: phase=Read; event=Waiting",
            "ZoneInitialLoad: phase=Read; event=PacketReceived; opcode=0x1803; length=0",
            "ZoneInitialLoad: phase=Finalization; event=Started",
            "ZoneInitialLoad: phase=FinalWrite; event=Started",
            "ZoneInitialLoad: phase=FinalWrite; end=Completed",
            "ZoneEntry: phase=InitialLoad; event=Completed");
        return loaded.Id;
    }
    finally
    {
        deadline.Cancel();
        if (!host.IsCompleted)
        {
            try { await host; } catch (OperationCanceledException) { }
        }
    }
}

static TcpClient BoundPeer()
{
    var peer = new TcpClient(AddressFamily.InterNetwork);
    try
    {
        peer.Client.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return peer;
    }
    catch { peer.Dispose(); throw; }
}

enum AdmissionCase { Authorized, UnownedPeer, InvalidData, ExternalDenied, InitialLoadTimeout }

sealed record CombatRouteAndPosition(int Id, int Map, PursuitPoint? Position, bool Loaded);

sealed class OwnedFixtureSecurity : ILoginSecuritySession
{
    private readonly byte[] fixture = RandomNumberGenerator.GetBytes(16);
    public ValueTask<ReadOnlyMemory<byte>?> CreateChallengeAsync(CancellationToken ct) =>
        ValueTask.FromResult<ReadOnlyMemory<byte>?>(fixture.ToArray());
    public ValueTask<bool> ValidateSessionAsync(ReadOnlyMemory<byte> payload, CancellationToken ct = default) =>
        ValueTask.FromResult(CryptographicOperations.FixedTimeEquals(payload.Span, fixture));
    public byte[] TestReply() => new[] { (byte)fixture.Length }.Concat(fixture).ToArray();
}

// Test-owned endpoint identity only. Not a real authentication provider;
// this fixture is compiled into checks, never distributed in the host.
sealed class RoutedFixtureZone(IReadOnlyDictionary<IPEndPoint,ZoneAdmissionContext> identities):IRoutedZoneAdmissionProvider
{
    public ValueTask<RoutedZoneAdmission?> AuthenticateRoutedAsync(TcpClient peer,CancellationToken ct)
        =>ValueTask.FromResult<RoutedZoneAdmission?>(peer.Client.RemoteEndPoint is IPEndPoint ep&&identities.TryGetValue(ep,out var identity)
            ?new(identity,new FiestaConnection(peer.GetStream())):null);
    public async ValueTask<FiestaConnection?> AuthenticateAsync(TcpClient peer,ZoneAdmissionContext expected,CancellationToken ct)
    {
        var admitted=await AuthenticateRoutedAsync(peer,ct);
        if(admitted?.Identity==expected)return admitted.Transport;
        admitted?.Transport.Dispose();return null;
    }
}

sealed class MagicCheckNavigation:IMobNavigation
{
    public bool CanTraverse(int mapId,PursuitPoint from,PursuitPoint to)=>true;
}

sealed class SwitchableForcedNavigation:IMapDoorNavigation
{
    public bool Block {get;set;}
    public IReadOnlyList<string> DoorNames=>new[]{"TestGate"};
    public bool? DoorOpen(int mapId,string name)=>mapId==901&&name=="TestGate"?!Block:null;
    public bool SetDoor(int mapId,string name,bool open)
    {if(mapId!=901||name!="TestGate")return false;Block=!open;return true;}
    public void CloseAllDoors(int mapId){if(mapId==901)Block=true;}
    public bool CanTraverse(int mapId,PursuitPoint from,PursuitPoint to)=>!Block||from==to;
}
