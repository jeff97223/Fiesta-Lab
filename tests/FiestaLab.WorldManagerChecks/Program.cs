using System.Buffers.Binary;
using FiestaLibReloaded.Networking;
using FiestaLab.Core;
using FiestaLab.Login;
using FiestaLab.WorldManager;
using FiestaLab.EmuZone;
using FiestaLab.Content;
using Fiesta.Collab.Core.Models;
using Fiesta.Collab.Shn;
using Fiesta.Collab.Shn.Crypto;
using Microsoft.Extensions.Logging.Abstractions;

int count = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception("FAIL: " + name);
    Console.WriteLine("PASS: " + name); count++;
}
Check(WorldCharacterOptions.IsImprovedWrite(new(0x7037,new byte[]{1,2,3,0,4,0,0,0}))&&
    WorldCharacterOptions.IsImprovedWrite(new(0x7037,new byte[]{0}))&&
    !WorldCharacterOptions.IsImprovedWrite(new(0x7037,new byte[]{1,2}))&&
    !WorldCharacterOptions.IsImprovedWrite(new(0x7037,new byte[]{0,0})),
    "improved shortcut accepts the native count and seven-byte rows only");
Check(WorldCharacterOptions.IsImprovedWrite(new(0x7037,new byte[]{1,2,3,0,4,0,0,0,0,0,0}))&&
    WorldCharacterOptions.IsImprovedWrite(new(0x7037,new byte[]{0,0,0,0}))&&
    !WorldCharacterOptions.IsImprovedWrite(new(0x7037,new byte[11]))&&
    !WorldCharacterOptions.IsImprovedWrite(new(0x7037,new byte[]{1,2,3,0,4,0,0,0,0,0}))&&
    !WorldCharacterOptions.IsImprovedWrite(new(0x7037,new byte[]{1,2,3,0,4,0,0,0,0,0,0,0})),
    "shortcut accepts the NA2016 trailer only at the exact count-derived length");
var keyBoundary=new byte[2+95*4];
keyBoundary[0]=95;
var badKeyBoundary=new byte[2+96*4];
badKeyBoundary[0]=96;
Check(WorldCharacterOptions.IsImprovedWrite(new(0x7039,keyBoundary))&&
    !WorldCharacterOptions.IsImprovedWrite(new(0x7039,badKeyBoundary))&&
    WorldCharacterOptions.IsImprovedWrite(new(0x703B,new byte[]{1,0,2,0,1}))&&
    !WorldCharacterOptions.IsImprovedWrite(new(0x703B,new byte[]{1,0,2,0}))&&
    !WorldCharacterOptions.IsImprovedWrite(new(0x7038,new byte[2])),
    "improved UI validates keymap native limit and game option rows, not server acknowledgments");
Check(WorldCharacterOptions.IsDeferredRead(new(0x107C,new byte[]{0xA5}))&&
    WorldCharacterOptions.IsDeferredRead(new(0x3854,new byte[]{0,0,20}))&&
    !WorldCharacterOptions.IsDeferredRead(new(0x3854,new byte[]{0,0,0}))&&
    !WorldCharacterOptions.IsDeferredRead(new(0x3854,new byte[2]))&&
    !WorldCharacterOptions.IsDeferredRead(new(0x3855,new byte[]{0,0,20})),
    "only reviewed optional World reads with native bodies are nonfatal");
var worldUi=new WorldCharacterOptions.SessionPreferences();
var shortcut1=new byte[]{1,4,2,0,9,0,0,0};
var shortcut2=new byte[]{1,7,3,0,5,0,0,0,0xF1,0xAB,0xCD};
var shortcutUpdate=new byte[]{1,4,2,0,10,0,0,0};
Check(worldUi.TryStore(10,new(0x7037,shortcut1))&&worldUi.TryStore(10,new(0x7037,shortcut2))&&
    worldUi.TryStore(10,new(0x7037,shortcutUpdate))&&!worldUi.TryStore(10,new(0x7037,new byte[]{1,7}))&&
    worldUi.Initial(10,0x7032).Payload.Span.SequenceEqual(new byte[]{2,0,4,2,0,10,0,0,0,7,3,0,5,0,0,0})&&
    worldUi.Initial(11,0x7032).Payload.Span.SequenceEqual(new byte[2])&&
    new WorldCharacterOptions.SessionPreferences().Initial(10,0x7032).Payload.Span.SequenceEqual(new byte[2]),
    "improved shortcut reselect output merges by native slot and stays isolated by character and World session");
ColumnDefinition Text() => new() { Name = "InxName", Type = ColumnType.String, Length = 32, SourceTypeCode = 9 };
ColumnDefinition Num(string n) => new() { Name = n, Type = ColumnType.UInt32, Length = 4, SourceTypeCode = 3 };
TableEntry Make(string name, string[] fields, params Dictionary<string, object?>[] rows) => new()
{
    Schema = new TableSchema { TableName = name, SourceFormat = "shn",
        Columns = [Text(), .. fields.Select(Num)],
        Metadata = new() { ["cryptHeader"] = Convert.ToBase64String(new byte[32]), ["header"] = 1818316900u } },
    Rows = rows
};
Dictionary<string, object?> Info(uint id, string name, uint hp, uint npc = 0, uint type = 3) =>
    new() { ["InxName"] = name, ["ID"] = id, ["Level"] = 60u, ["MaxHP"] = hp, ["IsNPC"] = npc, ["Type"] = type };
Dictionary<string, object?> Server(uint id, string name, uint con, uint ac, uint xp = 17, uint detect = 0) =>
    new() { ["InxName"] = name, ["ID"] = id, ["Con"] = con, ["AC"] = ac, ["MonEXP"] = xp, ["EnemyDetectType"] = detect, ["DetectCha"] = 100u, ["CutInterval"] = 500u, ["CutNonAT"] = 20000u, ["FollowCha"] = 1500u, ["WalkChase"] = 80u, ["ResetInterval"] = 0u, ["Return2Regen"] = 1u };
ColumnDefinition Col(string name, int type, int length) => new()
{
    Name = name, SourceTypeCode = type, Length = length,
    Type = type == 9 ? ColumnType.String : length == 2 ? ColumnType.UInt16 : ColumnType.UInt32
};
TableEntry Table(string name, IReadOnlyList<ColumnDefinition> cols, params Dictionary<string, object?>[] rows) => new()
{
    Schema = new TableSchema { TableName = name, SourceFormat = "shn", Columns = cols,
        Metadata = new() { ["cryptHeader"] = Convert.ToBase64String(new byte[32]), ["header"] = 1818316900u } },
    Rows = rows
};
ColumnDefinition[] cols = [
    Col("ID", 3, 4), Col("InxName", 9, 33), Col("Skill", 9, 32), Col("AtkSpd", 2, 2),
    Col("BlastRate", 2, 2), Col("AtkDly", 2, 2), Col("SwingTime", 2, 2), Col("HitTime", 2, 2),
    Col("AtkType", 11, 4), Col("MinWC", 3, 4), Col("MaxWC", 3, 4), Col("TH", 2, 2),
    Col("MinMA", 3, 4), Col("MaxMA", 3, 4), Col("MH", 2, 2), Col("Range", 2, 2),
    Col("MopAttackTarget", 11, 4), Col("HitType", 11, 4), Col("StaName", 9, 33),
    Col("StaStrength", 2, 2), Col("StaRate", 2, 2), Col("AggroInitialize", 2, 2)
];
Dictionary<string, object?> Attack(uint id, string name, string skill = "-", uint hit = 0)
{
    var r = cols.ToDictionary(c => c.Name, c => c.Type == ColumnType.String ? (object?)"" :
        c.Type == ColumnType.UInt16 ? (object)(ushort)0 : 0u);
    r["ID"] = id; r["InxName"] = name; r["Skill"] = skill; r["HitType"] = hit;
    r["MinWC"] = 10u; r["MaxWC"] = 20u; r["MinMA"] = 30u; r["MaxMA"] = 40u;
    r["SwingTime"] = (ushort)1000; r["HitTime"] = (ushort)500; r["Range"] = (ushort)35;
    return r;
}

var info = Info(0, "RespawnFixture", 200);
var server = Server(0, "RespawnFixture", 150, 120, 17);
var weapon = Attack(0, "RespawnFixture");
weapon["MinWC"] = 400u; weapon["MaxWC"] = 400u; weapon["Range"] = (ushort)10;
string[] ic = ["ID", "Level", "MaxHP", "IsNPC", "Type"], sc = ["ID", "Con", "AC", "MonEXP", "EnemyDetectType", "DetectCha", "CutInterval", "CutNonAT", "FollowCha", "WalkChase", "ResetInterval", "Return2Regen"];
var mobs = MobCatalog.FromTables(Make("MobInfo", ic, info), Make("MobInfoServer", sc, server));
var weapons = MobWeaponCatalog.FromTable(Table("MobWeapon", cols, weapon), mobs);
string[] resistanceFields = ["ResDot","ResStun","ResMoveSpeed","ResFear","ResBinding","ResReverse",
    "ResMesmerize","ResSeverBone","ResKnockBack","ResTBMinus"];
var resistanceRow=resistanceFields.Select((key,i)=>(key,value:(object?)(ushort)(i+1)))
    .ToDictionary(x=>x.key,x=>x.value);
resistanceRow["InxName"]="FixtureResistance";
var resistanceTable=Table("MobResist",[Text(),..resistanceFields.Select(k=>Col(k,2,2))],resistanceRow);
var resistanceProfiles=MobResistanceCatalog.FromTable(resistanceTable);
var resistanceServer=Server(0,"RespawnFixture",150,120,17);
resistanceServer["ResIndex"]="FixtureResistance";
var resistanceServerTable=Table("MobInfoServer",[Text(),..sc.Select(Num),Col("ResIndex",9,32)],resistanceServer);
var resistanceMob=MobCatalog.FromTables(Make("MobInfo",ic,info),resistanceServerTable,resistanceProfiles).Get("RespawnFixture");
Check(resistanceMob.ResistanceIndex=="FixtureResistance"&&resistanceMob.Resistance is {} profile&&
    Enumerable.Range(0,14).Select(profile.ForSubDispelIndex).SequenceEqual(new[]{0,2,3,4,1,0,0,6,5,7,8,9,10,0}),
    "mob resistance joins by exact ResIndex and maps every native subtype");
Check(MobCatalog.FromTables(Make("MobInfo",ic,info),resistanceServerTable).Get("RespawnFixture").Resistance is null&&
    mobs.Get("RespawnFixture").Resistance is null,"legacy mob data does not silently imply zero resistance");
resistanceServer["ResIndex"]="-";
Check(MobCatalog.FromTables(Make("MobInfo",ic,info),resistanceServerTable,resistanceProfiles)
    .Get("RespawnFixture").Resistance==default(MobResistanceProfile),"native hyphen explicitly means no resistance profile");
resistanceServer["ResIndex"]="fixtureresistance";
bool unknownResistanceRejected=false;
try { _=MobCatalog.FromTables(Make("MobInfo",ic,info),resistanceServerTable,resistanceProfiles); }
catch(InvalidDataException) { unknownResistanceRejected=true; }
Check(unknownResistanceRejected,"unknown or case-mismatched native mob resistance reference is rejected");
var nav = new ToggleNavigation();
int created = 0;
CatalogCombatMap Map(int id)
{
    created++;
    var map = new CatalogCombatMap(id,64,mobs,weapons,nav,(_,_,_) => true,
        _ => new PlayerAttackRules(50,5,1000), _ => new(60,300,400,400),
        _ => new(60,150,120), (_,w) => new(300,w.Range,new(3,10,5),new(2,5),1,true,10),500,
        playerStepBudget: _ => 12);
    map.Spawn(1,"RespawnFixture",new(0,0));
    return map;
}
CatalogCombatWorld World()
{
    var w=new CatalogCombatWorld(Map);
    w.Register(1); w.Register(2);
    return w;
}
var root=Path.Combine(Path.GetTempPath(),"fiesta-world-session-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    // Exercise the runtime ID allocator separately from all wire fixtures.
    var allocationRoot=Path.Combine(root,"allocation");
    var allocationWorld=World();
    var allocationStore=new JsonCombatCharacterStore(allocationRoot);
    var allocationRoster=new AccountCharacterRoster(allocationRoot,allocationWorld,allocationStore);
    Check(allocationRoster.AllocateCharacterId()==1 && allocationRoster.AllocateCharacterId()==2,
          "character allocation reserves distinct process-local IDs");
    Check(allocationRoster.Create(101,1,0,2,"Allocated",1,new(10,0),1000)==Outcome.Ok &&
          new CombatCharacterSessions(allocationWorld,allocationStore).Create(3,1,new(10,0),1000)==Outcome.Ok,
          "allocated character and unowned snapshot persisted separately");
    var reloadedAllocation=new AccountCharacterRoster(allocationRoot,World(),new JsonCombatCharacterStore(allocationRoot));
    Check(reloadedAllocation.AllocateCharacterId()==4 && reloadedAllocation.AllocateCharacterId()==5 &&
          reloadedAllocation.List(101,1).Single().CharacterId==2,
          "allocator survives restart without reusing persisted or orphaned IDs");

    var world=World();
    var roster=new AccountCharacterRoster(root,world,new JsonCombatCharacterStore(root));
    Check(roster.Create(101,1,0,10,"First",1,new(10,0),1000)==Outcome.Ok &&
          roster.Create(202,1,1,11,"Second",1,new(10,0),1000)==Outcome.Ok,"fixture characters");
    var transfers=new WorldTransferStore();
    var manager=new WorldSessions(transfers,roster,1);
    var ticket=transfers.Issue(new WorldTransferIdentity(101,"first",1));
    Check(manager.Open(ticket,"second")==null,"wrong account name refused");
    Check(new WorldSessions(transfers,roster,2).Open(ticket,"first")==null,"wrong world refused");
    var session=manager.Open(ticket,"first") ?? throw new Exception("Missing session");
    Check(session.AccountId==101 && session.WorldNumber==1 && session.Handle!=0 &&
          manager.Open(ticket,"first")==null,"valid ticket redeemed exactly once");
    Check(session.ListCharacters().Single().CharacterId==10,"ticket identity determines roster");
    var presentation=new AvatarPresentation
    {
        Level=7, LoginMap="Rou", Gender=1, Class=3, Race=2,
        Hair=4, HairColor=5, Face=6,
        Equipment=Enumerable.Repeat(ushort.MaxValue,20).ToArray(),
        LeftUpgrade=1, RightUpgrade=2, BodyUpgrade=3, LegUpgrade=4, ShoesUpgrade=5,
        TutorialState=2, TutorialStep=7
    };
    var packet=session.BuildCharacterList(_=>presentation);
    var body=packet.Payload.ToArray();
    Check(packet.Opcode==0x0C14 && body.Length==133 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(body)==session.Handle && body[2]==1,
          "character list header and exact 130-byte entry");
    var decoded=packet.ReadBody<FiestaLibReloaded.Networking.Structs.PROTO_NC_USER_LOGINWORLD_ACK>();
    Check(decoded.numofavatar==1 && decoded.avatar[0].chrregnum==10 &&
          decoded.avatar[0].level==7 && decoded.avatar[0].shape.chrclass==3 &&
          decoded.avatar[0].shape.gender==1 && decoded.avatar[0].shape.race==2 &&
          decoded.avatar[0].name.n5_name.Take(5).SequenceEqual(System.Text.Encoding.ASCII.GetBytes("First")),
          "FiestaLib decodes owned character and appearance");
    Check(body[3+88]==0x21 && body[3+89]==0x43 && body[3+90]==0xF5 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(3+125,4))==2 &&
          body[3+129]==7, "upgrade and tutorial bytes explicitly preserved");
    var empty=CharacterListCodec.Encode(1,Array.Empty<OwnedCharacter>(),_=>null);
    Check(empty.Payload.Span.SequenceEqual(new byte[]{1,0,0}),"empty roster encodes header only");
    bool refused=false;
    try { session.BuildCharacterList(_=>null); }
    catch(InvalidDataException) { refused=true; }
    Check(refused,"missing presentation refused instead of inventing character data");

    Check(manager.Open(transfers.Issue(new WorldTransferIdentity(101,"first",1)),"first")==null,"duplicate active account refused");
    Check(session.Select(1,out _)==Outcome.Missing && world.PlayerCount==0,"other account slot inaccessible");
    Check(session.Select(0,out var route)==Outcome.Ok && route.HasValue &&
          route.Value.CharacterId==10 && world.PlayerCount==1,"owned character enters existing engine");
    Check(session.Select(0,out _)==Outcome.Invalid && world.PlayerCount==1,"repeat selection refused");
    Check(session.Close()==Outcome.Ok && world.PlayerCount==0,"save and close");
    Check(session.ListCharacters().Count==0 && session.Select(0,out _)==Outcome.Invalid &&
          session.Close()==Outcome.Missing,"closed session cannot be reused");
    // World wire admission using existing trusted tickets and a synthetic TCP peer.
    const ushort worldFixtureSeed=17;
    byte[] worldFixtureTable=Enumerable.Range(0,FiestaRollingCipher.TableSize).Select(i=>(byte)(i%251)).ToArray();
    FiestaLibReloaded.Networking.FiestaPacket WorldRequest(string name, byte[] key)
    {
        var data=new byte[320];
        System.Text.Encoding.ASCII.GetBytes(name).CopyTo(data,0);
        key.CopyTo(data,256);
        return new FiestaLibReloaded.Networking.FiestaPacket(0x0C0F,data);
    }
    async Task<(bool Accepted, FiestaLibReloaded.Networking.FiestaPacket? Reply)> ExerciseWorldEntry(
        FiestaLibReloaded.Networking.FiestaPacket request, bool expectReply,
        Action<string>? diagnostic=null)
    {
        using var entryTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var entryToken=entryTimeout.Token;
        var acceptor=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
        acceptor.Start(1);
        try
        {
            using var remote=new System.Net.Sockets.TcpClient(System.Net.Sockets.AddressFamily.InterNetwork);
            await remote.ConnectAsync(System.Net.IPAddress.Loopback,((System.Net.IPEndPoint)acceptor.LocalEndpoint).Port,entryToken);
            using var local=await acceptor.AcceptTcpClientAsync(entryToken);
            using var server=new FiestaLibReloaded.Networking.FiestaConnection(local.GetStream(),
                new FiestaRollingCipher(worldFixtureTable,worldFixtureSeed),FiestaLibReloaded.Networking.NullCipher.Instance);
            using var peer=new FiestaLibReloaded.Networking.FiestaConnection(remote.GetStream(),
                FiestaLibReloaded.Networking.NullCipher.Instance,new FiestaRollingCipher(worldFixtureTable,worldFixtureSeed));
            var admission=WorldEntryTransport.AcceptAsync(server,manager,_=>presentation,worldFixtureSeed,entryToken,diagnostic).AsTask();
            var seedPacket=await peer.ReadPacketAsync(entryToken);
            if(seedPacket.Opcode!=0x0807 || seedPacket.Payload.Length!=2 ||
                System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(seedPacket.Payload.Span)!=worldFixtureSeed)
                throw new Exception("Invalid World transport seed");
            await peer.WritePacketAsync(request,entryToken);
            var reply=expectReply?await peer.ReadPacketAsync(entryToken):null;
            var admitted=await admission;
            if(admitted is not null)
            {
                if(admitted.AccountId!=101 || admitted.Close()!=Outcome.Ok)
                    throw new Exception("Unexpected World admission identity");
                return (true,reply);
            }
            if(await remote.GetStream().ReadAsync(new byte[1].AsMemory(),entryToken)!=0)
                throw new Exception("Refused World connection remained open");
            return (false,reply);
        }
        finally { acceptor.Stop(); }
    }
    var worldEntryDiagnostics=new List<string>();
    var wireTicket=transfers.Issue(new WorldTransferIdentity(101,"first",1));
    var rejectedWorld=await ExerciseWorldEntry(WorldRequest("second",wireTicket),true,worldEntryDiagnostics.Add);
    Check(!rejectedWorld.Accepted && rejectedWorld.Reply?.Opcode==0x0C15 &&
          rejectedWorld.Reply.Payload.Span.SequenceEqual(new byte[]{0x44,0}),
          "World wire rejects wrong account with authentication failure");
    Check(worldEntryDiagnostics.SequenceEqual(new[]{
        "WorldEntry: phase=SeedWrite; event=SeedSent",
        "WorldEntry: phase=InitialRead; event=Waiting",
        "WorldEntry: phase=InitialRead; event=PacketReceived; opcode=0x0C0F; length=320",
        "WorldEntry: phase=Admission; end=Rejected"}),"World entry refusal logs only structural metadata");
    worldEntryDiagnostics.Clear();
    var malformedWorld=await ExerciseWorldEntry(new FiestaLibReloaded.Networking.FiestaPacket(0x0C1F,Array.Empty<byte>()),false,worldEntryDiagnostics.Add);
    Check(!malformedWorld.Accepted && malformedWorld.Reply is null,
          "World wire closes on invalid first opcode without consuming reservation");
    Check(worldEntryDiagnostics.SequenceEqual(new[]{
        "WorldEntry: phase=SeedWrite; event=SeedSent",
        "WorldEntry: phase=InitialRead; event=Waiting",
        "WorldEntry: phase=InitialRead; event=PacketReceived; opcode=0x0C1F; length=0",
        "WorldEntry: phase=InitialRead; end=UnexpectedPacket"}),"invalid first frame reports only opcode and length");
    worldEntryDiagnostics.Clear();
    var admittedWorld=await ExerciseWorldEntry(WorldRequest("first",wireTicket),true,worldEntryDiagnostics.Add);
    Check(admittedWorld.Accepted && admittedWorld.Reply?.Opcode==0x0C14 &&
          admittedWorld.Reply.Payload.Length==133 &&
          admittedWorld.Reply.ReadBody<FiestaLibReloaded.Networking.Structs.PROTO_NC_USER_LOGINWORLD_ACK>().avatar.Single().chrregnum==10 &&
          world.PlayerCount==0,"World wire sends only authenticated account character list");
    Check(worldEntryDiagnostics.SequenceEqual(new[]{
        "WorldEntry: phase=SeedWrite; event=SeedSent",
        "WorldEntry: phase=InitialRead; event=Waiting",
        "WorldEntry: phase=InitialRead; event=PacketReceived; opcode=0x0C0F; length=320",
        "WorldEntry: phase=Admission; event=Accepted",
        "WorldEntry: phase=CharacterListWrite; end=CharacterListSent"}),"successful World entry emits no ticket, name or character contents");
    var replayedWorld=await ExerciseWorldEntry(WorldRequest("first",wireTicket),true,
        _=>throw new InvalidOperationException("synthetic diagnostic failure"));
    Check(!replayedWorld.Accepted && replayedWorld.Reply?.Opcode==0x0C15,
          "World wire rejects replayed ticket");
    var prematureTime=await ExerciseWorldEntry(new FiestaLibReloaded.Networking.FiestaPacket(0x080D,Array.Empty<byte>()),false);
    Check(!prematureTime.Accepted && prematureTime.Reply is null,
          "game time request cannot replace World entry admission");
    var unissuedWorld=await ExerciseWorldEntry(WorldRequest("first",new byte[WorldTransferStore.TicketSize]),true);
    Check(!unissuedWorld.Accepted && unissuedWorld.Reply?.Opcode==0x0C15,
          "World seed is not admission; unissued ticket remains rejected");
    // A real idle loopback connection exercises the existing 15-second entry deadline.
    // The test's outer deadline is deliberately longer than the production deadline.
    async Task<bool> ExerciseIdleEntry(bool cancelParent)
    {
        using var outer=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var parent=CancellationTokenSource.CreateLinkedTokenSource(outer.Token);
        var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
        listener.Start(1);
        try
        {
            using var remote=new System.Net.Sockets.TcpClient(System.Net.Sockets.AddressFamily.InterNetwork);
            await remote.ConnectAsync(System.Net.IPAddress.Loopback,((System.Net.IPEndPoint)listener.LocalEndpoint).Port,outer.Token);
            using var local=await listener.AcceptTcpClientAsync(outer.Token);
            using var connection=new FiestaLibReloaded.Networking.FiestaConnection(local.GetStream());
            var messages=new List<string>();
            using var peer=new FiestaLibReloaded.Networking.FiestaConnection(remote.GetStream());
            var pending=WorldEntryTransport.AcceptAsync(connection,manager,_=>presentation,worldFixtureSeed,parent.Token,messages.Add).AsTask();
            var seedPacket=await peer.ReadPacketAsync(outer.Token);
            if(seedPacket.Opcode!=0x0807 || seedPacket.Payload.Length!=2 ||
                System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(seedPacket.Payload.Span)!=worldFixtureSeed)
                return false;
            if(cancelParent) parent.Cancel();
            try { _=await pending; return false; }
            catch(OperationCanceledException) when(!outer.IsCancellationRequested)
            {
                string end=cancelParent?"ParentCancelled":"DeadlineExpired";
                return messages.SequenceEqual(new[]{
                    "WorldEntry: phase=SeedWrite; event=SeedSent",
        "WorldEntry: phase=InitialRead; event=Waiting",
                    $"WorldEntry: phase=InitialRead; end={end}"}) &&
                    await remote.GetStream().ReadAsync(new byte[1].AsMemory(),outer.Token)==0;
            }
        }
        finally { listener.Stop(); }
    }
    Check(await ExerciseIdleEntry(true),"World entry distinguishes parent cancellation");
    Check(await ExerciseIdleEntry(false),"World entry distinguishes its 15-second deadline");
    var reopened=manager.Open(transfers.Issue(new WorldTransferIdentity(101,"first",1)),"first") ??
        throw new Exception("Missing reopened session");
    Check(reopened.Select(0,out var resumed)==Outcome.Ok && resumed.HasValue && resumed.Value.CharacterId==10 &&
          reopened.Close()==Outcome.Ok,"new authenticated handoff restores character");
    var creation=manager.Open(transfers.Issue(new WorldTransferIdentity(303,"third",1)),"third") ??
        throw new Exception("Missing creation session");
    var appearance=new CharacterAppearance(0,5,1,7,8,9);
    Check(creation.CreateCharacter(0,12,"Third",1,new(10,0),1000,appearance with {Class=0})==Outcome.Invalid &&
          creation.ListCharacters().Count==0,"invalid appearance refused before creation");
    Check(creation.CreateCharacter(0,12,"Third",1,new(10,0),1000,appearance)==Outcome.Ok &&
          creation.ListCharacters().Single().Appearance==appearance,"creation persists approved appearance under session account");
    var createdPacket=creation.BuildCharacterList(_=>presentation);
    var createdAvatar=createdPacket.ReadBody<FiestaLibReloaded.Networking.Structs.PROTO_NC_USER_LOGINWORLD_ACK>().avatar.Single();
    Check(createdAvatar.chrregnum==12 && createdAvatar.shape.chrclass==5 &&
          createdAvatar.shape.gender==0 && createdAvatar.shape.race==1 &&
          createdAvatar.shape.hairtype==7 && createdAvatar.shape.haircolor==8 &&
          createdAvatar.shape.faceshape==9,"avatar list uses saved appearance rather than external defaults");
    Check(creation.Close()==Outcome.Ok &&
          creation.CreateCharacter(1,13,"Fourth",1,new(10,0),1000,appearance)==Outcome.Invalid,
          "closed session cannot create character");

    if (args.Length != 2) throw new Exception("Expected reviewed NA2016 DefaultCharacterData.txt and ItemInfo.shn paths");
    var defaults = CharacterCreationCatalog.Parse(File.ReadAllText(args[0]));
    Check(defaults.Starts.Count==6 && defaults.Items.Count==22 && defaults.Skills.Count==476 &&
          defaults.Shapes.Count==6 && defaults.Shortcuts.Count==25,"parse all reviewed NA2016 creation rows");
    var fighter=defaults.Find(1);
    Check(fighter is { Map:"RouN", X:6888, Y:7045, Hp:52, Sp:10, Level:1, Experience:0 } &&
          defaults.Items.Any(i=>i.Class==1 && i.ItemId==250 && i.Lot==1) &&
          defaults.Skills.Any(s=>s.Class==16 && s.SkillId==6000),"actual class defaults and initial item/skill references");
    var starterCatalog=await CharacterStarterCatalog.LoadAsync(defaults,args[1]);
    var itemCatalog=await InventoryItemCatalog.LoadAsync(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
    Check(itemCatalog.Find(250) is { ItemClass: 5, AttackSpeed: > 0 } cadenceWeapon &&
        itemCatalog.NormalAttackIntervalMs(new CharacterInventory([])) == 1000 &&
        itemCatalog.NormalAttackIntervalMs(new CharacterInventory([new(8, 10, 250, 1)])) == cadenceWeapon.AttackSpeed &&
        itemCatalog.NormalAttackIntervalMs(new CharacterInventory([new(8, 10, 250, 1),new(8, 12, 46003, 1)])) == 1000 &&
        itemCatalog.NormalAttackIntervalMs(new CharacterInventory([new(8, 12, 250, 1)])) == cadenceWeapon.AttackSpeed,
        "native unarmed cadence and occupied right-hand selection");
    var resetCatalog=await InventoryItemCatalog.LoadAsync(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
    var empowerResetCatalog=await InventoryItemCatalog.LoadAsync(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
    string resetTable=Path.GetTempFileName();
    void BindReset(InventoryItemCatalog catalog,string nativeFunction)
    {
        File.WriteAllText(resetTable,
            "#Table\tItemUseFunction\n#ColumnName\tItemIndex\tBroadCast\tUseFunction\n"+
            $"#Record\tBestLowHpPotion\t0\t{nativeFunction}\n#End\n");
        catalog.LoadResetFunctions(resetTable);
    }
    try
    {
        BindReset(resetCatalog,"StatClearStat");
        BindReset(empowerResetCatalog,"StatClearEmpow");
    }
    finally {File.Delete(resetTable);}
    if(resetCatalog.ResetFunction(3500)!=NativeItemReset.FreeStats||
        empowerResetCatalog.ResetFunction(3500)!=NativeItemReset.Empowerment||
        resetCatalog.ResetFunction(46003).HasValue)
        throw new InvalidDataException("Native item reset function did not follow table aliases");

    Check(EmuZoneDamage.PlainShieldBlockPermille(0,100)==0&&
        EmuZoneDamage.PlainShieldBlockPermille(150,25)==175&&
        EmuZoneDamage.RollShieldBlock(175,()=>174)&&!EmuZoneDamage.RollShieldBlock(175,()=>175)&&
        !EmuZoneDamage.RollShieldBlock(0,()=>throw new Exception("No block draw without rate")),
        "native plain block threshold and free CON gate preserve nonshield RNG");
    int shieldDraws=0;
    int ShieldDraw(){shieldDraws++;return 0;}
    var shieldVictim=new TargetIdentity(8000,1);
    var shieldPhysical=new EmuZonePhysicalStrike(new PhysicalAttackProfile(1,5,10,15),
        _=>new PhysicalDefenseProfile(1,5,0){ShieldBlockPermille=100},500,ShieldDraw);
    var shieldMagical=new EmuZoneMagicalStrike(new MagicalAttackProfile(1,5,10,15),
        _=>new MagicalDefenseProfile(1,5,0){ShieldBlockPermille=100},500,ShieldDraw);
    Check(shieldPhysical.Resolve(shieldVictim)==new MobStrikeResolution(0,true)&&
        shieldMagical.Resolve(shieldVictim)==new MobStrikeResolution(0,true)&&shieldDraws==2,
        "both ordinary attack schools block before accuracy and damage rolls");
    var blockWire=ZoneMobMotionCodec.Impact(1,8000,0,42,1,1,true);
    Check(blockWire.Payload.Span[4]==8&&BinaryPrimitives.ReadUInt16LittleEndian(blockWire.Payload.Span[6..])==0&&
        BinaryPrimitives.ReadUInt32LittleEndian(blockWire.Payload.Span[8..])==42,
        "shield block uses independent native bit with unchanged authoritative HP");
    var nativeEquip=itemCatalog.EquipmentRules??throw new Exception("Missing native equipment matrix");
    Check(nativeEquip.ProfileCount==34&&nativeEquip.Flag(18,15)==1&&nativeEquip.Flag(18,16)==1&&
        nativeEquip.Flag(19,10)==1&&nativeEquip.Flag(21,12)==1&&nativeEquip.Flag(22,12)==1&&
        nativeEquip.Flag(22,10)==2&&nativeEquip.Flag(23,10)==1&&nativeEquip.Flag(23,12)==2,
        "original equipment matrix preserves ring, shield and bilateral hand rules");
    Check(nativeEquip.Profile(250)==21&&nativeEquip.SelectSlot(250,new CharacterInventory(Array.Empty<CharacterItemCell>()))==12,
        "original short sword joins server definition by ID and index and selects right hand");
    var leftWeapon=Enumerable.Range(0,ushort.MaxValue).Select(i=>itemCatalog.Find((ushort)i))
        .FirstOrDefault(d=>d is {ItemClass:5,EquipCode:10}&&PlainEquipmentLayout.CanWear(d)&&
            nativeEquip.Profile(d.Id)==23&&Enumerable.Range(1,32).Any(c=>itemCatalog.CanEquip(d.Id,c,Math.Max(1,d.RequiredLevel))))
        ??throw new InvalidDataException("Missing original left-hand weapon fixture");
    int leftClass=Enumerable.Range(1,32).First(c=>itemCatalog.CanEquip(leftWeapon.Id,c,Math.Max(1,leftWeapon.RequiredLevel)));
    var hands=new CharacterInventory(new[]{new CharacterItemCell(8,12,250,1),new CharacterItemCell(9,0,leftWeapon.Id,1)});
    var handPlan=hands.PlanEquip(0,itemCatalog,leftClass,Math.Max(1,leftWeapon.RequiredLevel),2,out var handSlot,out var handConflicts);
    Check(handPlan is not null&&handSlot==10&&handConflicts.Count==1&&handConflicts[0].Worn.ItemId==250&&
        handConflicts[0].Bag.Slot==1&&handPlan.Cells.Any(c=>c.Box==8&&c.Slot==10&&c.ItemId==leftWeapon.Id)&&
        handPlan.Cells.Any(c=>c.Box==9&&c.Slot==1&&c.ItemId==250)&&hands.Cells[0].Box==8,
        "native left-hand weapon automatically displaces incompatible right-hand weapon into first free bag cell");
    Check(hands.PlanEquip(0,itemCatalog,leftClass,Math.Max(1,leftWeapon.RequiredLevel),1,out _,out _)==null&&
        hands.Cells[0].Box==8&&hands.Cells[1].Box==9,
        "no bag space rejects native conflict displacement without mutation");
    var reverseHands=new CharacterInventory(new[]{new CharacterItemCell(8,10,leftWeapon.Id,1),new CharacterItemCell(9,0,250,1)});
    var reversePlan=reverseHands.PlanEquip(0,itemCatalog,1,1,2,out var reverseSlot,out var reverseConflicts);
    Check(reversePlan is not null&&reverseSlot==12&&reverseConflicts.Count==1&&reverseConflicts[0].Worn.ItemId==leftWeapon.Id&&
        reversePlan.Cells.Any(c=>c.Box==9&&c.Slot==1&&c.ItemId==leftWeapon.Id),
        "existing left-hand item's exclusion also displaces it when new right-hand profile has no explicit exclusion");
    var nativeShield=Enumerable.Range(0,ushort.MaxValue).Select(i=>itemCatalog.Find((ushort)i))
        .Where(d=>d is {ItemClass:7,EquipCode:10,ShieldAc:>0}&&PlainEquipmentLayout.CanWear(d)&&
            nativeEquip.Profile(d.Id)==19&&itemCatalog.CanEquip(d.Id,1,Math.Max(1,d.RequiredLevel)))
        .OrderBy(d=>d!.RequiredLevel).ThenBy(d=>d!.Id).FirstOrDefault()
        ??throw new InvalidDataException("Missing original fighter shield");
    int shieldFixtureLevel=Math.Max(1,nativeShield.RequiredLevel);
    var swordShield=new CharacterInventory(new[]{new CharacterItemCell(8,12,250,1),
        new CharacterItemCell(9,0,nativeShield.Id,1)});
    var shieldPlan=swordShield.PlanEquip(0,itemCatalog,1,shieldFixtureLevel,1,out var shieldSlot,out var shieldConflicts);
    Check(shieldPlan is not null&&shieldSlot==10&&shieldConflicts.Count==0&&
        shieldPlan.Cells.Count(c=>PlainEquipmentLayout.IsWeapon(c,itemCatalog))==1&&
        shieldPlan.Cells.Count(c=>PlainEquipmentLayout.IsShield(c,itemCatalog))==1&&
        CharacterEquipmentParameters.FromInventory(shieldPlan,itemCatalog).ShieldAc==
            (nativeShield.ShieldAc??0)+(itemCatalog.Find(250)?.ShieldAc??0),
        "native shield occupies left hand alongside sword and contributes original ShieldAC");
    var shieldAttr=Na2016PlainStarterAttributes.Resolve(itemCatalog,new InitialItemCell(8,10,nativeShield.Id,1));
    var shieldCell=ZoneInventoryCodec.Cell(new(9,0),new(8,10),new CharacterItemCell(8,10,nativeShield.Id,1),
        c=>Na2016PlainStarterAttributes.Resolve(itemCatalog,c));
    var shieldAppearance=ZoneMapLoadCodec.EncodeWornAppearance(8000,new(8,10,nativeShield.Id,1),itemCatalog);
    Check(shieldAttr is {Length:13}&&shieldAttr[12]==1&&shieldCell is {Opcode:0x3002}&&
        shieldCell.Payload.Length==18&&shieldAppearance.Opcode==0x1C03&&
        shieldAppearance.Payload.Length==6&&shieldAppearance.Payload.Span[5]==10,
        "original plain shield has armour-length cell and armour brief rather than weapon title fields");
    var twoHandWeapon=Enumerable.Range(0,ushort.MaxValue).Select(i=>itemCatalog.Find((ushort)i))
        .FirstOrDefault(d=>d is {ItemClass:5,EquipCode:12}&&PlainEquipmentLayout.CanWear(d)&&
            nativeEquip.Profile(d.Id) is 22 or 28&&Enumerable.Range(1,31)
                .Any(c=>itemCatalog.CanEquip(d.Id,c,Math.Max(1,d.RequiredLevel))))
        ??throw new InvalidDataException("Missing original two-hand weapon");
    int twoHandClass=Enumerable.Range(1,31).First(c=>itemCatalog.CanEquip(twoHandWeapon.Id,c,Math.Max(1,twoHandWeapon.RequiredLevel)));
    var swapShield=new CharacterInventory(shieldPlan!.Cells.Append(new CharacterItemCell(9,0,twoHandWeapon.Id,1)).ToArray());
    var twoHandPlan=swapShield.PlanEquip(0,itemCatalog,twoHandClass,Math.Max(1,twoHandWeapon.RequiredLevel),2,
        out var twoHandSlot,out var twoHandConflicts);
    Check(twoHandPlan is not null&&twoHandSlot==12&&twoHandConflicts.Count==1&&
        twoHandConflicts[0].Worn.ItemId==nativeShield.Id&&twoHandConflicts[0].Bag.Slot==1&&
        twoHandPlan.Cells.Any(c=>c.Box==9&&c.ItemId==250)&&
        swapShield.PlanEquip(0,itemCatalog,twoHandClass,Math.Max(1,twoHandWeapon.RequiredLevel),1,out _,out _)==null,
        "native two-hand weapon replaces sword and moves shield only when bag has space");
    var nativeRing=Enumerable.Range(0,ushort.MaxValue).Select(i=>itemCatalog.Find((ushort)i))
        .FirstOrDefault(d=>d is {ItemClass:4}&&PlainEquipmentLayout.IsRingSlot(d.EquipCode)&&
            PlainEquipmentLayout.CanWear(d)&&nativeEquip.Profile(d.Id)==18&&
            Enumerable.Range(1,31).Any(c=>itemCatalog.CanEquip(d.Id,c,Math.Max(1,d.RequiredLevel))))
        ??throw new InvalidDataException("Missing original ring");
    int ringLevel=Math.Max(1,nativeRing.RequiredLevel);
    int ringClass=Enumerable.Range(1,31).First(c=>itemCatalog.CanEquip(nativeRing.Id,c,ringLevel));
    var ringBag=new CharacterInventory(new[]{new CharacterItemCell(9,0,nativeRing.Id,1),new CharacterItemCell(9,1,nativeRing.Id,1),
        new CharacterItemCell(9,2,nativeRing.Id,1)});
    var firstRing=ringBag.PlanEquip(0,itemCatalog,ringClass,ringLevel,3,out var firstRingSlot,out _);
    var secondRing=firstRing?.PlanEquip(1,itemCatalog,ringClass,ringLevel,3,out _,out _);
    Check(firstRing is not null&&firstRingSlot==15&&secondRing is not null&&
        secondRing.Cells.Count(c=>c.Box==8&&PlainEquipmentLayout.IsRingSlot(c.Slot))==2&&
        secondRing.Cells.Any(c=>c.Box==8&&c.Slot==16),
        "native ring auto equip uses separate positions 15 then 16");
    var targetedRing=ringBag.PlanEquip(0,itemCatalog,ringClass,ringLevel,3,out var targetedRingSlot,out _,16);
    var ringSwap=secondRing?.PlanEquip(2,itemCatalog,ringClass,ringLevel,3,out _,out _,16);
    Check(targetedRing is not null&&targetedRingSlot==16&&ringSwap is not null&&
        ringSwap.Cells.Count(c=>c.Box==8&&PlainEquipmentLayout.IsRingSlot(c.Slot))==2&&
        ringSwap.Cells.Any(c=>c.Box==9&&c.Slot==2)&&
        ringBag.PlanEquip(0,itemCatalog,ringClass,ringLevel,3,out _,out _,12)==null,
        "explicit ring slot supports right ring swap and rejects non-ring positions");
    var rightRingAttr=Na2016PlainStarterAttributes.Resolve(itemCatalog,new InitialItemCell(8,16,nativeRing.Id,1));
    var leftRingAttr=Na2016PlainStarterAttributes.Resolve(itemCatalog,new InitialItemCell(8,15,nativeRing.Id,1));
    var ringDelta=ZoneInventoryCodec.Cell(new(9,0),new(8,16),new CharacterItemCell(8,16,nativeRing.Id,1),
        c=>Na2016PlainStarterAttributes.Resolve(itemCatalog,c));
    Check(rightRingAttr is {Length:38}&&leftRingAttr is {Length:38}&&rightRingAttr.SequenceEqual(leftRingAttr)&&
        rightRingAttr[12]==1&&rightRingAttr[37]==1&&rightRingAttr.Sum(b=>(int)b)==2&&
        ringDelta is {Opcode:0x3002}&&ringDelta.Payload.Length==43&&
        PlainEquipmentLayout.AvatarIndex(15)==-1&&PlainEquipmentLayout.AvatarIndex(16)==-1,
        "plain amulet attributes have native 38-byte layout in either ring slot and no public avatar field");
    var ringGear=CharacterEquipmentParameters.FromInventory(secondRing!,itemCatalog);
    Check(ringGear.Ac==2*Math.Max(0,nativeRing.PhysicalArmour??0)&&ringGear.Mr==2*Math.Max(0,nativeRing.MagicArmour??0)&&
        ringGear.Aim==2*Math.Max(0,nativeRing.Aim??0)&&ringGear.Evasion==2*Math.Max(0,nativeRing.Evasion??0),
        "both equipped rings contribute their original flat parameters independently");
    var braceletCatalog=itemCatalog.BraceletUpgrades??throw new InvalidDataException("Missing BRAccUpgradeInfo");
    Check(braceletCatalog.Count==6&&Enumerable.Range(0,3).All(i=>braceletCatalog.AtZero(i)==new NativeBraceletBonus(888,0,888,0,0))&&
        Enumerable.Range(3,3).All(i=>braceletCatalog.AtZero(i)==new NativeBraceletBonus(0,273,0,273,0)),
        "all six original bracelet level-zero profiles preserve native WC/MA or AC/MR");
    var originalBracelet=Enumerable.Range(0,ushort.MaxValue).Select(i=>itemCatalog.Find((ushort)i))
        .FirstOrDefault(d=>d is {ItemClass:38,EquipCode:14}&&PlainEquipmentLayout.CanWear(d)&&
            nativeEquip.Profile(d.Id)==33&&itemCatalog.BraceletBase(d.Id) is not null&&
            Enumerable.Range(1,31).Any(c=>itemCatalog.CanEquip(d.Id,c,Math.Max(1,d.RequiredLevel))))
        ??throw new InvalidDataException("Missing original ordinary bracelet");
    int braceletLevel=Math.Max(1,originalBracelet.RequiredLevel);
    int braceletClass=Enumerable.Range(1,31).First(c=>itemCatalog.CanEquip(originalBracelet.Id,c,braceletLevel));
    var braceletBag=new CharacterInventory(new[]{new CharacterItemCell(9,0,originalBracelet.Id,1)});
    var braceletPlan=braceletBag.PlanEquip(0,itemCatalog,braceletClass,braceletLevel,1,out var braceletSlot,out var braceletConflicts);
    var braceletAttr=Na2016PlainStarterAttributes.Resolve(itemCatalog,new InitialItemCell(8,14,originalBracelet.Id,1));
    var braceletCell=ZoneInventoryCodec.Cell(new(9,0),new(8,14),new CharacterItemCell(8,14,originalBracelet.Id,1),
        c=>Na2016PlainStarterAttributes.Resolve(itemCatalog,c));
    Check(braceletPlan is not null&&braceletSlot==14&&braceletConflicts.Count==0&&
        braceletAttr is {Length:13}&&braceletAttr[12]==1&&braceletAttr.Sum(b=>(int)b)==1&&
        braceletCell is {Opcode:0x3002}&&braceletCell.Payload.Length==18&&PlainEquipmentLayout.AvatarIndex(14)==-1,
        "original bracelet uses dedicated slot and 13-byte cell with no avatar field");
    var braceletGear=CharacterEquipmentParameters.FromInventory(braceletPlan!,itemCatalog);
    var braceletGrade=itemCatalog.GradeBonus(originalBracelet.Id);
    var braceletBonus=itemCatalog.BraceletBase(originalBracelet.Id)!.Value;
    Check(braceletGear.WcMin==Math.Max(0,originalBracelet.MinPhysical??0)+braceletBonus.Wc+braceletGrade.Wc&&
        braceletGear.WcMax==Math.Max(Math.Max(0,originalBracelet.MinPhysical??0),originalBracelet.MaxPhysical??0)+braceletBonus.Wc+braceletGrade.Wc&&
        braceletGear.MaMin==Math.Max(0,originalBracelet.MinMagic??0)+braceletBonus.Ma+braceletGrade.Ma&&
        braceletGear.Ac==Math.Max(0,originalBracelet.PhysicalArmour??0)+braceletBonus.Ac&&
        braceletGear.Mr==Math.Max(0,originalBracelet.MagicArmour??0)+braceletBonus.Mr&&
        braceletGear.ShieldAc==Math.Max(0,originalBracelet.ShieldAc??0)+braceletBonus.ShieldAc,
        "bracelet level-zero upgrade adds exactly once to original flat stats");
    var grades=itemCatalog.GradeOptions??throw new InvalidDataException("Missing native GradeItemOption");
    Check(grades.Count==3857&&grades.Find("StrBronzeRing").Str==1&&grades.Find("ConBronzeRing").Con==1&&
        grades.Find("DexBronzeRing").Dex==1&&grades.Find("IntBronzeRing").Int==1&&grades.Find("not_a_native_item")==default,
        "native fixed grade table includes original bronze ring primary options and neutral unknown entry");
    var gradeRing=itemCatalog.FindByIndex("ConBronzeRing")??throw new InvalidDataException("Missing native constitution ring");
    var gradeRingPair=new CharacterInventory(new[]{new CharacterItemCell(8,15,gradeRing.Id,1),new CharacterItemCell(8,16,gradeRing.Id,1)});
    var gradeGear=CharacterEquipmentParameters.FromInventory(gradeRingPair,itemCatalog);
    var gradeNatural=new CharacterClassStats(1,5,5,5,5,0,5,100,60,0);
    Check(gradeGear.Grade.Con==2&&gradeGear.GradeHp==10&&gradeGear.EffectiveClass(gradeNatural).Constitution==7&&
        gradeGear.EffectiveClass(gradeNatural).Strength==5&&gradeGear.GradeSp==0,
        "two native constitution rings add primary points and five HP per point independently");
    var mixedGrade=new NativeGradeBonus(1,2,3,4,5,7,8,9,10,50,25,11,12,13,14);
    var mixedGear=new CharacterEquipmentParameters(13,13,0,100,80,14,14,0,0,0){Grade=mixedGrade.Add(mixedGrade)};
    Check(mixedGear.GradeHp==42&&mixedGear.GradeSp==74&&mixedGear.TotalAim==110&&
        mixedGear.Grade.Curse==18&&mixedGear.Grade.BlockRateDelta==50&&
        mixedGear.EffectiveClass(gradeNatural).Intelligence==13,
        "grade aggregation adds fixed primaries, direct maxima, resistance and rate deltas without multiplying item count");
    Check(NativeAbnormalResistance.FixedGradePermille(mixedGrade,4,0)==7&&
        NativeAbnormalResistance.FixedGradePermille(mixedGrade,3,0)==8&&
        NativeAbnormalResistance.FixedGradePermille(mixedGrade,5,0)==9&&
        NativeAbnormalResistance.FixedGradePermille(mixedGrade,5,2)==10&&
        NativeAbnormalResistance.FixedGradePermille(mixedGrade,5,13)==0&&
        NativeAbnormalResistance.FixedGradePermille(mixedGrade,0,0)==0,
        "native dispel selectors use poison disease curse and override with slow or GTI");
    Check(Enumerable.Range(0,1000).Count(i=>NativeAbnormalResistance.Resists(730,i))==730&&
        !NativeAbnormalResistance.Resists(0,0)&&NativeAbnormalResistance.Resists(1000,999)&&
        NativeAbnormalResistance.Resists(1460,999)&&!NativeAbnormalResistance.Resists(730,730),
        "native resistance compares an independent permille draw strictly without rescaling stacked values");
    var gradeState=new CombatCharacterState(new CombatRoute(1,1,new TargetIdentity(8000,1)),new PursuitPoint(1,1),
        new MapPlayerState(80,100,new MapPlayerProgress(0,0),true,0)){ClassStats=gradeNatural,Spirit=new CharacterSpirit(40,60)};
    var gradeDelta=ZoneMapLoadCodec.EncodeEquipmentParameterChange(default,gradeGear,gradeState)
        ??throw new InvalidDataException("Missing grade delta");
    bool HasGradeValue(FiestaLibReloaded.Networking.FiestaPacket packet,byte flag,int value)
    {
        for(int i=0;i<packet.Payload.Span[0];i++)
            if(packet.Payload.Span[1+5*i]==flag&&BinaryPrimitives.ReadInt32LittleEndian(packet.Payload.Span[(2+5*i)..])==value)return true;
        return false;
    }
    Check(HasGradeValue(gradeDelta,1,7)&&HasGradeValue(gradeDelta,0x10,110),
        "native parameter delta publishes primary total and new maximum HP together");
    var rateAtk=new PhysicalAttackProfile(1,5,10,10){Dexterity=10,Aim=100};
    var rateDef=new PhysicalDefenseProfile(1,5,0){Dexterity=10,Evasion=100};
    var neutralAccuracy=EmuZoneDamage.NormalAccuracyPermille(rateAtk,rateDef);
    Check(EmuZoneDamage.NormalAccuracyPermille(rateAtk with {AimRateDelta=100},rateDef)>neutralAccuracy&&
        EmuZoneDamage.NormalAccuracyPermille(rateAtk,rateDef with {EvasionRateDelta=100})<neutralAccuracy&&
        EmuZoneDamage.EffectiveEvasion(1,10,100,0,0,1100)>EmuZoneDamage.EffectiveEvasion(1,10,100,0,0),
        "grade accuracy and evasion rates feed native engagement accessors");
    var effects=itemCatalog.UseEffects ?? throw new Exception("Missing original ItemUseEffect table");
    Check(effects.Count==240 && effects.DirectRecoveryCount==51 &&
        effects.Find("BestLowHpPotion")?.DirectRecovery==new ItemDirectRecovery(250,0) &&
        effects.Find("BestLowSpPotion")?.DirectRecovery==new ItemDirectRecovery(0,230) &&
        effects.Find("BlackPotion")?.DirectRecovery==new ItemDirectRecovery(473,477),
        "native item effect catalogue decodes all slots and direct HP/SP values");
    Check(effects.Find("BestLowConHPPotion") is {A.Type:NativeItemUseEffect.Abstate,DirectRecovery:null} &&
        effects.Find("KQ_Ice01") is {DirectRecovery:null} && effects.Find("not_an_original_item")==null,
        "duration, mixed unsupported effects and missing entries do not become immediate recovery");
    var hpPotion=itemCatalog.FindByIndex("BestLowHpPotion");
    var spPotion=itemCatalog.FindByIndex("BestLowSpPotion");
    Check(hpPotion is {ItemUseSkill: {Length:>0}} && spPotion is {ItemUseSkill:{Length:>0}},
        "original item definitions retain their native ItemUseSkill names");
    Console.WriteLine($"Native potion timing names: HP={hpPotion?.ItemUseSkill}; SP={spPotion?.ItemUseSkill}");
    var merchantRoot=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1]))!,"NPCItemList");
    // Real merchant names, roles and coordinates from World/NPC.txt (pinned NA2016).
    var merchants=NpcMerchantCatalog.Load(merchantRoot,new[]{
        new NpcPlacement(1,"RouSkillRubi","RouN",new(6307,7147),-74,1,"Merchant","Skill"),
        new NpcPlacement(2,"RouT_Skill","RouT",new(6311,7149),-59,1,"Merchant","Skill"),
        new NpcPlacement(3,"MissingMerchant","RouN",new(1,1),0,1,"Merchant","Skill"),
        new NpcPlacement(4,"RouSmithJames","RouN",new(5645,8824),-62,1,"Merchant","Weapon"),
        new NpcPlacement(5,"RouItemMctPey","RouN",new(6992,6571),-120,1,"Merchant","Item"),
        new NpcPlacement(6,"RouWeaponTitleMctZach","RouN",new(5709,8541),215,1,"Merchant","WeaponTitle"),
        new NpcPlacement(7,"RouFurnitureForestTom","RouN",new(6031,8477),127,1,"Merchant","Item"),
        new NpcPlacement(8,"RouSoulMctJulia","RouN",new(7305,8999),60,1,"Merchant","SoulStone")
    },itemCatalog);
    var rubi=merchants.Find("RouSkillRubi") ?? throw new Exception("Missing original Rubi shop");
    var tutorialShop=merchants.Find("RouT_Skill") ?? throw new Exception("Missing tutorial skill shop");
    Check(rubi.Any(o=>o is {Tab:4,Position:0,IndexName:"AimingShot01",ItemId:6200}) &&
        rubi.Any(o=>o is {Tab:4,Position:1,IndexName:"AimingShot02",ItemId:6201}) &&
        rubi.Any(o=>o is {Tab:4,Position:6,IndexName:"PowerShot01",ItemId:6220}) &&
        rubi.Any(o=>o is {Tab:4,Position:12,IndexName:"PuryImpact01",ItemId:6260}),
        "original Rubi skill table retains native six-column grid and item IDs");
    Check(tutorialShop.Any(o=>o is {Tab:4,Position:0,ItemId:6200}) &&
        !merchants.Offers("RouT_Skill",6220) && merchants.Offers("RouSkillRubi",6220) &&
        !merchants.Offers("MissingMerchant",6200) && !merchants.Offers("RouSkillRubi",ushort.MaxValue),
        "offers are merchant-specific, not a global item shop");
    var smithOffers=merchants.Find("RouSmithJames") ?? throw new Exception("Missing original smith");
    var itemOffers=merchants.Find("RouItemMctPey") ?? throw new Exception("Missing original item shop");
    var titleOffers=merchants.Find("RouWeaponTitleMctZach") ?? throw new Exception("Missing original title shop");
    Check(smithOffers.Any(o=>o is {Tab:0,Position:0,ItemId:250,IndexName:"ShortSword"}) &&
        smithOffers.Any(o=>o is {Tab:0,Position:12,ItemId:1250,IndexName:"ShortBow"}) &&
        smithOffers.Any(o=>o is {Tab:1,Position:3,ItemId:3,IndexName:"LeatherShirt"}),
        "original smith table keeps weapon and armour tab coordinates");
    Check(itemOffers.Any(o=>o is {Tab:0,Position:0,IndexName:"Grade6",ItemId:not null}) &&
        titleOffers.Any(o=>o is {Tab:0,Position:0,IndexName:"WTL_Ratman",ItemId:not null}) &&
        merchants.Find("RouFurnitureForestTom") is not null && merchants.Find("RouSoulMctJulia") is null,
        "ordinary item/title/furniture lists are loaded without routing soulstones as ordinary items");
    var smithMenu=ZoneMerchantCodec.TableShop(0x3C09,17085,smithOffers);
    var itemMenu=ZoneMerchantCodec.TableShop(0x3C0B,17086,itemOffers);
    Check(smithMenu.Opcode==0x3C09 && itemMenu.Opcode==0x3C0B &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(smithMenu.Payload.Span[2..])==17085 &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(itemMenu.Payload.Span[2..])==17086 &&
        smithMenu.Payload.Length==4+3*smithOffers.Count(o=>o.ItemId.HasValue) &&
        itemMenu.Payload.Length==4+3*itemOffers.Count(o=>o.ItemId.HasValue),
        "native weapon and item table commands use their own opcodes with the shared three-byte grid");
    var shopPacket=ZoneMerchantCodec.SkillShop(17084,rubi);
    var shopBody=shopPacket.Payload.ToArray();
    var knownOffers=rubi.Where(o=>o.ItemId.HasValue).ToArray();
    Check(shopPacket.Opcode==0x3C0A && shopBody.Length==4+knownOffers.Length*3 &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(shopBody)==knownOffers.Length &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(shopBody.AsSpan(2))==17084 &&
        knownOffers.Select((o,i)=>shopBody[4+3*i]==o.Position &&
            System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(shopBody.AsSpan(5+3*i))==o.ItemId).All(x=>x),
        "native skill-shop list has count, NPC handle and three-byte item entries");
    Check(ZoneMerchantCodec.TryReadPurchase(new FiestaLibReloaded.Networking.FiestaPacket(0x3003,new byte[]{0x38,0x18,1,0,0,0}),out var buyId,out var buyLot) &&
        buyId==6200 && buyLot==1 &&
        !ZoneMerchantCodec.TryReadPurchase(new FiestaLibReloaded.Networking.FiestaPacket(0x3003,new byte[]{0x38,0x18,1}),out _,out _),
        "native buy request carries ushort ID and uint lot, no client price");
    var balancePacket=ZoneMerchantCodec.Balance(59);
    Check(balancePacket.Opcode==0x1033 && balancePacket.Payload.Span.SequenceEqual(new byte[]{59,0,0,0,0,0,0,0}),
        "native money update carries absolute 64-bit balance");
    var editedTable=new Fiesta.Emu.Zone.Data.ShineTable {Name="Tab00",
        Columns=new[]{"Rec","Column00","Column01","Column02","Column03","Column04","Column05"},
        Rows=new IReadOnlyList<string>[] {new[]{"0","-","PowerShot01","-","-","-","-"}}};
    var editedOffers=NpcMerchantCatalog.Parse(new[]{editedTable},itemCatalog);
    Check(editedOffers.Single() is {Tab:0,Position:1,ItemId:6220},
        "edited shop rows change the offered item and slot without recompiling");
    Fiesta.Emu.Zone.Data.ShineTable MerchantTab(string name,params string[][] rows) =>
        new() {Name=name,Columns=editedTable.Columns,Rows=rows};
    string[] MerchantRow(string rec,string index) => new[]{rec,index,"-","-","-","-","-"};
    bool MerchantRejected(string expected,params Fiesta.Emu.Zone.Data.ShineTable[] tables)
    {
        try { _=NpcMerchantCatalog.Parse(tables,itemCatalog); return false; }
        catch(InvalidDataException ex) { return ex.Message.Contains(expected,StringComparison.Ordinal); }
    }
    var highTabs=NpcMerchantCatalog.Parse(new[]{
        MerchantTab("Tab12",MerchantRow("0","PowerShot01")),
        MerchantTab("Tab08",MerchantRow("2","PowerShot01"),MerchantRow("0","AimingShot01")),
        MerchantTab("Tab255",MerchantRow("42","AimingShot02"))},itemCatalog);
    Check(highTabs.Select(o=>(o.Tab,o.Position,o.ItemId)).SequenceEqual(new (byte,byte,ushort?)[]{
        (8,0,6200),(8,12,6220),(12,0,6220),(255,252,6201)}),
        "numeric high and sparse tabs plus reordered Rec keys keep exact positions");
    Check(ZoneMerchantCodec.SkillShop(17084,highTabs).Payload.Span[4+3]==12,
        "high merchant tab retains its position in native shop packet");
    Check(MerchantRejected("Duplicate merchant Rec",MerchantTab("Tab08",MerchantRow("0","PowerShot01"),MerchantRow("0","AimingShot01"))),
        "duplicate numeric merchant rows rejected");
    var shadowed=NpcMerchantCatalog.Parse(new[]{
        MerchantTab("Tab08",MerchantRow("0","PowerShot01")),
        MerchantTab("Tab09",MerchantRow("0","AimingShot02")),
        MerchantTab("Tab08",MerchantRow("0","AimingShot01"))},itemCatalog);
    Check(shadowed.Select(o=>(o.Tab,o.Position,o.ItemId)).SequenceEqual(new (byte,byte,ushort?)[]{
        (8,0,6220),(9,0,6201)}),
        "native named lookup selects first physical tab; later declaration is shadowed");
    string merchantColumns="#ColumnName\tRec\tColumn00\tColumn01\tColumn02\tColumn03\tColumn04\tColumn05\n";
    string merchantText="#Table\tTab08\n"+merchantColumns+"#Record\t0\tPowerShot01\t-\t-\t-\t-\t-\n"+
        "#Table\tTab09\n"+merchantColumns+"#Record\t0\tAimingShot02\t-\t-\t-\t-\t-\n"+
        "#Table\tTab08\n"+merchantColumns+"#Record\t0\tAimingShot01\t-\t-\t-\t-\t-\n"+
        "#RecordIn\tTab08\t2\tAimingShot02\t-\t-\t-\t-\t-\n#End\n";
    using var merchantReader=new StringReader(merchantText);
    var physicalOffers=NpcMerchantCatalog.Parse(merchantReader,itemCatalog);
    Check(physicalOffers.Select(o=>(o.Tab,o.Position,o.ItemId)).SequenceEqual(new (byte,byte,ushort?)[]{
        (8,0,6220),(8,12,6201),(9,0,6201)}),
        "raw merchant reader preserves repeated blocks and targets first block for RecordIn");
    using var emptyFirstReader=new StringReader("#Table\tTab08\n"+merchantColumns+
        "#Table\tTab08\n"+merchantColumns+"#Record\t0\tPowerShot01\t-\t-\t-\t-\t-\n#End\n");
    Check(NpcMerchantCatalog.Parse(emptyFirstReader,itemCatalog).Count==0,
        "an empty first tab still shadows later declarations");
    Check(MerchantRejected("expected 7 fields, got 2",MerchantTab("Tab08",new[]{"0","PowerShot01"})),
        "truncated merchant row refused with actionable field count");
    Check(MerchantRejected("Invalid merchant Rec",MerchantTab("Tab08",MerchantRow("-1","PowerShot01"))),
        "negative merchant record key rejected");
    Check(MerchantRejected("exceeds native packet representation",MerchantTab("Tab08",MerchantRow("43","PowerShot01"))),
        "merchant item outside byte-sized position rejected");
    Check(MerchantRejected("Invalid merchant tab name",MerchantTab("Tab256")),
        "out-of-range numeric tab rejected without wrapping");
    var fighterKit=starterCatalog.Find(1);
    Check(fighterKit is { WeaponId:250, Sp:10, HpStones:15, SpStones:7, Money:0 } &&
          fighterKit.Items.Count==2 && fighterKit.SkillIds.Count==25 &&
          fighterKit.InitialEquipment().Count(id=>id==250)==1,
          "resolve real ItemInfo starter weapon and creation resources");
    Check(new byte[]{1,6,11,16,21}.All(id=>starterCatalog.Find(id) is not null) &&
          starterCatalog.Find(26) is null && starterCatalog.Find(16)!.SkillIds.Contains((ushort)6000),
          "ordinary class kits and initial mage skill resolved");
    var plainSword=Na2016PlainStarterAttributes.Resolve(starterCatalog,new InitialItemCell(8,12,250,1));
    Check(plainSword is {Length:65} && plainSword.SequenceEqual(
          Na2016CapturedStarterAttributes.Resolve(new InitialItemCell(8,12,250,1))!) &&
          Na2016PlainStarterAttributes.Resolve(starterCatalog,new InitialItemCell(9,0,46003,1))
              ?.SequenceEqual(Na2016CapturedStarterAttributes.Resolve(new InitialItemCell(9,0,46003,1))!)==true &&
          Na2016PlainStarterAttributes.Resolve(starterCatalog,new InitialItemCell(9,0,46003,2)) is null,
          "structured plain weapon attributes match all observed sword bytes");
    Check(new byte[]{1,6,11,16,21}.All(id=>{
        var kit=starterCatalog.Find(id)!;
        return starterCatalog.FindItemDefinition(kit.WeaponId) is {Class:5} &&
            ZoneStarterInventoryCodec.Cells(kit).All(cell=>Na2016PlainStarterAttributes.Resolve(starterCatalog,cell) is not null);
    }),"all five ordinary original starter kits have candidate attributes without per-weapon IDs");
    Check(Na2016PlainStarterAttributes.Resolve(starterCatalog,new InitialItemCell(9,4,1750,1)) is {Length:65} &&
          Na2016PlainStarterAttributes.Resolve(starterCatalog,new InitialItemCell(8,12,1750,2)) is null &&
          Na2016PlainStarterAttributes.Resolve(starterCatalog,new InitialItemCell(9,0,ushort.MaxValue,1)) is null &&
          Na2016PlainStarterAttributes.Resolve(starterCatalog,new InitialItemCell(8,11,250,1)) is null,
          "plain weapon bag relocation works but invalid quantity, ID or worn slot cannot encode");
    var freshSword=Na2016PlainStarterAttributes.Resolve(starterCatalog,new InitialItemCell(8,12,250,1))!;
    freshSword[0]=12;
    Check(Na2016PlainStarterAttributes.Resolve(starterCatalog,new InitialItemCell(8,12,250,1))![0]==0,
          "attribute results do not share mutable buffers across characters");
    var starter=manager.Open(transfers.Issue(new WorldTransferIdentity(404,"starter",1)),"starter") ??
        throw new Exception("Missing starter session");
    var basicAppearance=new CharacterAppearance(0,1,1,7,8,9);
    Check(starter.CreateBasicCharacter(0,14,"Starter",basicAppearance,starterCatalog,_=>null)==Outcome.Invalid &&
          starter.CreateBasicCharacter(0,14,"Starter",basicAppearance with {Class=26},starterCatalog,_=>1)==Outcome.Invalid,
          "unmapped starting map and advanced starting level refused");
    Check(starter.CreateBasicCharacter(0,14,"Starter",basicAppearance,starterCatalog,
          map=>map=="RouN"?1:null)==Outcome.Ok,"basic creation uses trusted map resolution");
    var started=new JsonCombatCharacterStore(root).Load(14);
    Check(started is { X:6888,Y:7045,Hp:52,MaxHp:52,Experience:0 } &&
          starter.ListCharacters().Single().Appearance==basicAppearance && starter.Close()==Outcome.Ok,
          "original starting position and HP persisted");

    var clock=new ManualZoneClock();
    var zoneManager=new WorldSessions(transfers,roster,1,clock);
    var zoneSession=zoneManager.Open(transfers.Issue(new WorldTransferIdentity(101,"first",1)),"first") ??
        throw new Exception("Missing zone session");
    Check(zoneSession.PrepareZoneEntry(1) is null && world.PlayerCount==0,
          "zone reservation cannot select another account's slot");
    async Task<(ZoneReservation? Reservation, IReadOnlyList<FiestaLibReloaded.Networking.FiestaPacket> Replies)> SelectWire(
        byte requestedSlot, Func<OwnedCharacter,AvatarPresentation?> profile, Func<int,ushort?> port)
    {
        using var wire=new MemoryStream();
        using var connection=new FiestaLibReloaded.Networking.FiestaConnection(wire);
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var pendingSelection=await WorldSelectionTransport.HandleAsync(connection,zoneSession,
            new FiestaLibReloaded.Networking.FiestaPacket(0x1001,new byte[]{requestedSlot}),profile,port,limit.Token);
        wire.Position=0;
        var replies=new List<FiestaLibReloaded.Networking.FiestaPacket>();
        while(wire.Position<wire.Length) replies.Add(await connection.ReadPacketAsync(limit.Token));
        return (pendingSelection,replies);
    }
    var invalidWireSlot=await SelectWire(6,_=>presentation,_=>9011);
    var emptyWireSlot=await SelectWire(1,_=>presentation,_=>9011);
    Check(invalidWireSlot.Reservation is null && invalidWireSlot.Replies.Single().Opcode==0x1002 &&
          invalidWireSlot.Replies.Single().Payload.Span.SequenceEqual(new byte[]{0x43,1}) &&
          emptyWireSlot.Reservation is null && emptyWireSlot.Replies.Single().Payload.Span.SequenceEqual(new byte[]{0xEB,0x31}),
          "World selection refuses invalid and unowned slots");
    var unfinishedTutorial=await SelectWire(0,_=>presentation with {TutorialState=0},_=>9011);
    Check(unfinishedTutorial.Reservation is null && unfinishedTutorial.Replies.Single().Opcode==0x1002 &&
          unfinishedTutorial.Replies.Single().Payload.Span.SequenceEqual(new byte[]{0x45,1}),
          "P1 wire selection requires completed tutorial profile");
    var noZonePort=await SelectWire(0,_=>presentation,_=>null);
    Check(noZonePort.Reservation is null && noZonePort.Replies.Single().Payload.Span.SequenceEqual(new byte[]{0x45,1}) &&
          world.PlayerCount==0,"missing Zone route refuses selection");
    var wireSelection=await SelectWire(0,_=>presentation,map=>map==1?(ushort)9011:null);
    Check(wireSelection.Reservation is not null &&
          wireSelection.Replies.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x1003,0x7005,0x700D,0x700F,0x7032,0x7033,0x7034}) &&
          wireSelection.Replies[0].Payload.Span.SequenceEqual(ZoneEntryCodec.SelectionAck(System.Net.IPAddress.Loopback,9011).Payload.Span) &&
          wireSelection.Replies[1].Payload.Span.SequenceEqual(new byte[25] {1,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0}) &&
          wireSelection.Replies[2].Payload.Length==393 && wireSelection.Replies[2].Payload.Span[0]==1 &&
          wireSelection.Replies[2].Payload.Span[1..].SequenceEqual(new byte[392]) &&
          wireSelection.Replies[3].Payload.Span.SequenceEqual(new byte[309]) &&
          wireSelection.Replies.Skip(4).All(p=>p.Payload.Span.SequenceEqual(new byte[2])) &&
          world.PlayerCount==0,"World selection sends endpoint and six default UI options without entering map");
    var reservation=wireSelection.Reservation ?? throw new Exception("Missing zone reservation");
    Check(reservation.CharacterId==10 && reservation.MapId==1 && reservation.WorldHandle==zoneSession.Handle &&
          world.PlayerCount==0,"selection reserves saved map without entering it");
    Check(zoneSession.RedeemZoneEntry(reservation with {},1,out _)==Outcome.Invalid &&
          zoneSession.RedeemZoneEntry(reservation,2,out _)==Outcome.Invalid &&
          zoneSession.Select(0,out _)==Outcome.Invalid && world.PlayerCount==0,
          "forged reservation, wrong map and parallel selection refused");
    clock.Advance(TimeSpan.FromSeconds(31));
    Check(zoneSession.RedeemZoneEntry(reservation,1,out _)==Outcome.Invalid &&
          world.PlayerCount==0,"expired zone reservation refused");
    reservation=zoneSession.PrepareZoneEntry(0) ?? throw new Exception("Missing renewed reservation");
    Check(zoneSession.RedeemZoneEntry(reservation,1,out var entered)==Outcome.Ok &&
          entered.HasValue && entered.Value.CharacterId==10 && world.PlayerCount==1 &&
          zoneSession.RedeemZoneEntry(reservation,1,out _)==Outcome.Invalid,"zone entry restores character once");
    Check(zoneSession.TransferZone(99,new(10,0),out _)==Outcome.Invalid &&
          world.RouteOf(10)==entered,"invalid transfer keeps current route");
    Check(zoneSession.TransferZone(2,new(10,0),out var moved)==Outcome.Ok && moved.HasValue &&
          moved.Value.MapId==2 && moved.Value.Identity.Handle==zoneSession.Handle &&
          moved.Value!=entered!.Value && world.PlayerCount==1,"trusted zone transfer updates route without duplicate player");
    Check(zoneSession.Close()==Outcome.Ok && world.PlayerCount==0 &&
          new JsonCombatCharacterStore(root).Load(10) is {MapId:2,X:10,Y:0},"disconnect saves destination map");
    var returnSession=zoneManager.Open(transfers.Issue(new WorldTransferIdentity(101,"first",1)),"first") ??
        throw new Exception("Missing returning zone session");
    var returning=returnSession.PrepareZoneEntry(0) ?? throw new Exception("Missing saved destination reservation");
    Check(returning.MapId==2 && returnSession.Close()==Outcome.Ok &&
          returnSession.RedeemZoneEntry(returning,2,out _)==Outcome.Invalid && world.PlayerCount==0,
          "reconnection targets saved map and closed reservation is invalid");

    // Synthetic protocol tests on trusted original data; no real client or socket.
    Check(ZoneEntryCodec.TryReadSelection(new FiestaLibReloaded.Networking.FiestaPacket(0x1001,new byte[]{5}),out byte slot) &&
          slot==5 && !ZoneEntryCodec.TryReadSelection(new FiestaLibReloaded.Networking.FiestaPacket(0x1001,new byte[]{6}),out _) &&
          !ZoneEntryCodec.TryReadSelection(new FiestaLibReloaded.Networking.FiestaPacket(0x1001,new byte[]{0,0}),out _),
          "strict character selection request");
    var zoneAck=ZoneEntryCodec.SelectionAck(System.Net.IPAddress.Loopback,9011);
    Check(zoneAck.Opcode==0x1003 && zoneAck.Payload.Length==18 &&
          System.Text.Encoding.ASCII.GetString(zoneAck.Payload.Span[..9])=="127.0.0.1" &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(zoneAck.Payload.Span[16..])==9011,
          "Zone selection endpoint encoding");
    string fixtureDirectory=Path.GetDirectoryName(Path.GetFullPath(args[1]))!;
    var xpBands=CharacterExperienceCatalog.Load(Path.Combine(fixtureDirectory,"World","ChrCommon.txt"));
    Check(xpBands.Count==150 && xpBands.ConfiguredLevelLimit==125,
          "original experience table retains 150 levels and configured cap separately");
    Check(xpBands.At(1)==new CharacterExperienceBand(1,0,10) &&
          xpBands.At(2)==new CharacterExperienceBand(2,10,40),"original cumulative XP bounds");
    Check(xpBands.Resolve(9,125).Level==1 && xpBands.Resolve(10,125).Level==2 &&
          xpBands.Resolve(40,125).Level==3,"XP threshold boundaries resolve exactly");
    Check(xpBands.At(100).NextExperience==4701456361L &&
          xpBands.Resolve(128814473151L,125).Level==125 &&
          xpBands.Resolve(141803001369L,150).Level==126,"64-bit XP and caller-selected level ceiling");
    bool malformedXp=false;
    try { CharacterExperienceCatalog.Parse("#table Common\n#record LevelLimit 2\n#table StatTable\n#columnname level NextExp\n#record 1 10\n#record 2 9"); }
    catch(InvalidDataException) { malformedXp=true; }
    Check(malformedXp,"nonmonotonic experience table rejected");
    // Isolated evolved-character save and actual entry projection.
    var progressedRoot=Path.Combine(root,"progressed");
    var progressedStore=new JsonCombatCharacterStore(progressedRoot);
    var progressedRoster=new AccountCharacterRoster(progressedRoot,World(),progressedStore,xpBands);
    Check(progressedRoster.Create(909,1,0,90,"Progressed",1,new(10,0),52,basicAppearance,fighterKit)==Outcome.Ok,
          "progression fixture created with original starter kit");
    progressedStore.Save(progressedStore.Load(90)! with {Experience=17,Spirit=new CharacterSpirit(3,10),Level=null});
    Check(progressedRoster.Connect(909,1,0,90,out var progressedRoute)==Outcome.Ok,
          "progression fixture reconnects");
    var evolved=progressedRoster.List(909,1).Single();
    var evolvedState=progressedRoster.CaptureOwned(909,1,progressedRoute!.Value)!.Value;
    var evolvedBase=ZoneCharacterCodec.EncodeInitial(evolved,evolvedState,"RouN")[0].Payload.ToArray();
    Check(evolvedBase[25]==2 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(evolvedBase.AsSpan(26))==17 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(evolvedBase.AsSpan(46))==3,
          "reconnection base sends saved XP derived level and current SP");
    var evolvedMap=ZoneMapLoadCodec.EncodeAck(evolved,evolvedState).Payload.ToArray();
    var evolvedRefresh=ZoneMapLoadCodec.EncodeInitialRefresh(evolved,evolvedState);
    Check(System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(evolvedMap.AsSpan(2))==10 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(evolvedMap.AsSpan(10))==40 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(evolvedMap.AsSpan(150))==10 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(evolvedRefresh.Single(p=>p.Opcode==0x240F).Payload.Span)==3,
          "map bounds and maximum/current SP are distinct");
    var plainSightInventory=new CharacterInventory(new[]{new CharacterItemCell(8,12,250,1),
        new CharacterItemCell(8,7,251,1)});
    var sightRecord=ZonePlayerSightCodec.EncodeRecord(evolved,evolvedState,plainSightInventory,1,17);
    var sightArrival=ZonePlayerSightCodec.EncodeArrival(sightRecord);
    Check(sightArrival.Opcode==0x1C06 && sightArrival.Payload.Length==235 &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(sightRecord)==evolvedState.Route.Identity.Handle &&
        sightRecord.AsSpan(2,10).SequenceEqual("Progressed"u8) &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(sightRecord.AsSpan(22))==10 &&
        sightRecord[30]==17 && sightRecord[31]==1 && sightRecord[32]==evolved.Appearance!.Class &&
        sightRecord[33]==(byte)((evolved.Appearance.Gender<<7)|(evolved.Appearance.Class<<2)|evolved.Appearance.Race) &&
        sightRecord[194]==2 && sightRecord[197]==2,
        "native character brief packs handle name coordinate shape and level in 235 bytes");
    Check(System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(sightRecord.AsSpan(37))==ushort.MaxValue &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(sightRecord.AsSpan(41))==250 &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(sightRecord.AsSpan(43))==251 &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(sightRecord.AsSpan(82))==ushort.MaxValue &&
        sightRecord[84]==255 && sightRecord.AsSpan(91,99).ToArray().All(b=>b==0),
        "native plain equipment sentinel and neutral abnormal-state bitfield");
    var cursedSightState=evolvedState with {TbCurse=new ActiveTbCurse(3507,125,1,-33,0,3010,1),TbCurseRemainingTicks=3010};
    var cursedSight=ZonePlayerSightCodec.EncodeRecord(evolved,cursedSightState,plainSightInventory,1,17);
    Check(cursedSight[106]==32 && cursedSight.AsSpan(91,99).ToArray().Sum(b=>(int)b)==32 &&
        sightRecord.Where((v,i)=>v!=cursedSight[i]).Count()==1,
        "state index 125 maps to native byte 15 bit 5, not public state ID");
    var sightRecords=Enumerable.Range(1,29).Select(i=>{
        var copy=sightRecord.ToArray();
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(copy,(ushort)i);
        return copy;
    }).ToArray();
    var sightBatches=ZonePlayerSightCodec.EncodeBatch(sightRecords);
    Check(sightBatches.Count==2 && sightBatches.All(p=>p.Opcode==0x1C07) &&
        sightBatches[0].Payload.Length==1+28*235 && sightBatches[0].Payload.Span[0]==28 &&
        sightBatches[1].Payload.Length==236 && sightBatches[1].Payload.Span[0]==1 &&
        sightBatches[1].Payload.Span[1..].SequenceEqual(sightRecords[28]),
        "native 28-record player sight batch without truncating the tail");
    using(var batchWire=new MemoryStream())
    using(var batchConnection=new FiestaLibReloaded.Networking.FiestaConnection(batchWire))
    {
        using var batchLimit=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await batchConnection.WritePacketAsync(sightBatches[0],batchLimit.Token);
        batchWire.Position=0;
        var decodedBatch=await batchConnection.ReadPacketAsync(batchLimit.Token);
        Check(decodedBatch.Opcode==0x1C07 && decodedBatch.Payload.Span.SequenceEqual(sightBatches[0].Payload.Span),
            "native 6581-byte player appearance payload survives actual transport framing");
    }
    bool duplicateSightRejected=false;
    try{_ = ZonePlayerSightCodec.EncodeBatch(new[]{sightRecord,sightRecord});}
    catch(InvalidDataException){duplicateSightRejected=true;}
    Check(duplicateSightRejected && ZonePlayerSightCodec.EncodeBatch(Array.Empty<byte[]>()).Count==0,
        "player sight rejects duplicate handles and emits no empty batch");
    var playerView=new ZonePlayerSightProjection();
    var sightPeer=evolvedState.Route;
    var sightViewer=new CombatRoute(1001,sightPeer.MapId,new TargetIdentity(8001,900));
    var sightCandidate=new PlayerSightCandidate(sightPeer,sightRecord,null,0);
    var cursedCandidate=new PlayerSightCandidate(sightPeer,cursedSight,cursedSightState.TbCurse,3010);
    Check(playerView.Sync(sightViewer,new[]{sightCandidate}).Single().Opcode==0x1C07 &&
        playerView.Sync(sightViewer,new[]{sightCandidate}).Count==0,
        "visible peer is advertised once, with no duplicate unchanged sight");
    var movedRecord=sightRecord.ToArray();
    var oldX=System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(movedRecord.AsSpan(22));
    System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(movedRecord.AsSpan(22),oldX+3);
    var movedCandidate=sightCandidate with {Record=movedRecord};
    Check(playerView.Sync(sightViewer,new[]{movedCandidate}).Single().Opcode==0x2018&&
        playerView.Sync(sightViewer,new[]{movedCandidate}).Single().Opcode==0x2013&&
        playerView.Sync(sightViewer,new[]{movedCandidate}).Count==0&&
        playerView.Sync(sightViewer,new[]{sightCandidate}).Single().Opcode==0x2018&&
        playerView.Sync(sightViewer,new[]{sightCandidate}).Single().Opcode==0x2013,
        "existing visible peer emits native movement and stop without reappearance");
    Check(playerView.Sync(sightViewer,new[]{cursedCandidate}).Select(p=>p.Opcode).SequenceEqual(new ushort[]{0x2427,0x1C18}) &&
        playerView.Sync(sightViewer,new[]{cursedCandidate with {RemainingTicks=3009}}).Count==0 &&
        playerView.Sync(sightViewer,new[]{sightCandidate}).Single().Opcode==0x2428,
        "visible peer curse set and reset use native observer notifications without per-tick spam");
    // Native peer trajectory uses actual destination/speed, not a series of
    // inferred walk/run increments. Late observers get the active path.
    var trajectoryView=new ZonePlayerSightProjection();
    var startPoint=new PursuitPoint((int)oldX,(int)BinaryPrimitives.ReadUInt32LittleEndian(sightRecord.AsSpan(26)));
    var goalPoint=new PursuitPoint(startPoint.X+127,startPoint.Y);
    var pathIntent=new PeerMovementIntent(goalPoint,true,127);
    var pathCandidate=sightCandidate with {Motion=pathIntent};
    var pathPackets=trajectoryView.Sync(sightViewer,new[]{pathCandidate});
    Check(pathPackets.Select(p=>p.Opcode).SequenceEqual(new ushort[]{0x1C07,0x201A})&&
        BinaryPrimitives.ReadUInt32LittleEndian(pathPackets[1].Payload.Span[10..])==(uint)goalPoint.X&&
        BinaryPrimitives.ReadUInt16LittleEndian(pathPackets[1].Payload.Span[18..])==127,
        "newly visible player receives native active destination and actual speed");
    Check(trajectoryView.Sync(sightViewer,new[]{movedCandidate with {Motion=pathIntent}}).Count==0,
        "unchanged active trajectory is not retransmitted on every position increment");
    var slowIntent=pathIntent with {Speed=88};
    var slowMotionPacket=trajectoryView.Sync(sightViewer,new[]{movedCandidate with {Motion=slowIntent}}).Single();
    Check(slowMotionPacket.Opcode==0x201A&&BinaryPrimitives.ReadUInt16LittleEndian(slowMotionPacket.Payload.Span[18..])==88,
        "effective speed change updates existing peer path");
    var stopMotionPacket=trajectoryView.Sync(sightViewer,new[]{movedCandidate}).Single();
    Check(stopMotionPacket.Opcode==0x2013&&BinaryPrimitives.ReadUInt32LittleEndian(stopMotionPacket.Payload.Span[2..])==oldX+3&&
        trajectoryView.Sync(sightViewer,new[]{movedCandidate}).Count==0,
        "peer stop uses authoritative position and is emitted once");
    byte[] tcpInfoFixture=new byte[128];
    BinaryPrimitives.WriteUInt32LittleEndian(tcpInfoFixture.AsSpan(20),140_000);
    BinaryPrimitives.WriteUInt32LittleEndian(tcpInfoFixture.AsSpan(24),100_000);
    Check(ZoneTcpLatency.DecodeWindowsV0(tcpInfoFixture)==new MovementLatency(140_000,100_000)&&
        ZoneTcpLatency.DecodeWindowsV0(tcpInfoFixture.AsSpan(0,24))==null&&
        ZoneTcpLatency.DecodeWindowsV0(new byte[128])==null,
        "Windows TCP_INFO_v0 RTT decoder and unsupported sample fallback");
    // Public equipment updates for an already advertised generation.
    var changedGearRecord=sightRecord.ToArray();
    BinaryPrimitives.WriteUInt16LittleEndian(changedGearRecord.AsSpan(43),ushort.MaxValue);
    var removedGearCandidate=sightCandidate with {Record=changedGearRecord};
    var removedGear=playerView.Sync(sightViewer,new[]{removedGearCandidate}).Single();
    Check(removedGear.Opcode==0x1C04&&removedGear.Payload.Length==3&&
        BinaryPrimitives.ReadUInt16LittleEndian(removedGear.Payload.Span)==sightPeer.Identity.Handle&&
        removedGear.Payload.Span[2]==7&&playerView.Sync(sightViewer,new[]{removedGearCandidate}).Count==0,
        "visible peer armour removal uses one public 1C04 without per-tick spam");
    var restoredGear=playerView.Sync(sightViewer,new[]{sightCandidate}).Single();
    Check(restoredGear.Opcode==0x1C03&&restoredGear.Payload.Length==6&&
        BinaryPrimitives.ReadUInt16LittleEndian(restoredGear.Payload.Span)==sightPeer.Identity.Handle&&
        BinaryPrimitives.ReadUInt16LittleEndian(restoredGear.Payload.Span[2..])==251&&restoredGear.Payload.Span[5]==7,
        "visible peer re-equips armour with native item and slot, no inventory data");
    var swappedWeaponRecord=sightRecord.ToArray();
    BinaryPrimitives.WriteUInt16LittleEndian(swappedWeaponRecord.AsSpan(41),252);
    var swappedWeapon=playerView.Sync(sightViewer,new[]{sightCandidate with {Record=swappedWeaponRecord}}).Single();
    var restoredWeapon=playerView.Sync(sightViewer,new[]{sightCandidate}).Single();
    Check(swappedWeapon.Opcode==0x1C05&&swappedWeapon.Payload.Length==9&&
        BinaryPrimitives.ReadUInt16LittleEndian(swappedWeapon.Payload.Span[2..])==252&&swappedWeapon.Payload.Span[5]==12&&
        BinaryPrimitives.ReadUInt16LittleEndian(swappedWeapon.Payload.Span[6..])==ushort.MaxValue&&
        restoredWeapon.Opcode==0x1C05&&BinaryPrimitives.ReadUInt16LittleEndian(restoredWeapon.Payload.Span[2..])==250&&
        playerView.Sync(sightViewer,new[]{sightCandidate}).Count==0,
        "visible peer weapon replacement and restoration emit exact plain weapon updates once");
    var sightDelete=playerView.Sync(sightViewer,Array.Empty<PlayerSightCandidate>()).Single();
    Check(sightDelete.Opcode==0x1C0E && sightDelete.Payload.Length==2 &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(sightDelete.Payload.Span)==sightPeer.Identity.Handle &&
        playerView.Sync(sightViewer,Array.Empty<PlayerSightCandidate>()).Count==0,
        "leaving sight uses native brief deletion exactly once");
    Check(playerView.Sync(sightViewer,new[]{cursedCandidate}).Select(p=>p.Opcode).SequenceEqual(new ushort[]{0x1C07,0x1C18}),
        "re-entry with active curse announces player before remaining duration");
    var reincarnated=cursedCandidate with {Route=sightPeer with {Identity=sightPeer.Identity with {Session=sightPeer.Identity.Session+1}}};
    Check(playerView.Sync(sightViewer,new[]{reincarnated}).Select(p=>p.Opcode).SequenceEqual(new ushort[]{0x1C0E,0x1C07,0x1C18}),
        "handle reuse deletes the stale generation before announcing a fresh incarnation");
    var otherViewer=sightViewer with {MapId=sightViewer.MapId+1};
    Check(playerView.Sync(otherViewer,Array.Empty<PlayerSightCandidate>()).Count==0,
        "new viewer map resets old scene without sending stale deletes");
    bool wrongMapSightRejected=false;
    try{_ = playerView.Sync(otherViewer,new[]{sightCandidate});}
    catch(InvalidDataException){wrongMapSightRejected=true;}
    Check(wrongMapSightRejected,"player sight refuses a cross-map candidate");
    Check(progressedRoster.Disconnect(909,1,progressedRoute!.Value)==Outcome.Ok,
          "progressed projection fixture saves without modifying XP");

    var classCatalog=await CharacterClassCatalog.LoadAsync(fixtureDirectory);
    Check(classCatalog.Find(1,1) is {MaxHp:52,MaxSp:10} &&
          classCatalog.Find(1,2) is {MaxHp:74,MaxSp:20}, "class ID mapped to original editable parameter rows");
    var fighterStoneRow=classCatalog.Find(1,1) ?? throw new Exception("Missing original fighter row");
    Check(fighterStoneRow.HpStone==new SoulStoneDefinition(36,15,3) &&
        fighterStoneRow.SpStone==new SoulStoneDefinition(8,7,1) &&
        classCatalog.Find(1,2)?.HpStone==new SoulStoneDefinition(51,15,4),
        "original editable class table supplies recovery, capacity and unit price per level");
    var nativeStoneMenu=ZoneSoulStoneCodec.Menu(fighterStoneRow.HpStone!,fighterStoneRow.SpStone!);
    Check(nativeStoneMenu.Opcode==0x3C05 && nativeStoneMenu.Payload.Length==24 &&
        Enumerable.Range(0,6).Select(i=>System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(nativeStoneMenu.Payload.Span[(i*4)..]))
            .SequenceEqual(new uint[]{36,15,3,8,7,1}),
        "original soulstone menu contains six native u32 values rather than NPCItemList entries");
    Check(ZoneSoulStoneCodec.TryReadPurchase(new FiestaLibReloaded.Networking.FiestaPacket(0x5001,new byte[]{3,0}),out var hpStoneBuy,out var stoneBuyCount) &&
        hpStoneBuy && stoneBuyCount==3 &&
        ZoneSoulStoneCodec.TryReadPurchase(new FiestaLibReloaded.Networking.FiestaPacket(0x5002,new byte[]{0,0}),out var spStoneBuy,out _) && !spStoneBuy &&
        !ZoneSoulStoneCodec.TryReadPurchase(new FiestaLibReloaded.Networking.FiestaPacket(0x5001,new byte[]{1}),out _,out _) &&
        ZoneSoulStoneCodec.TryReadUse(new FiestaLibReloaded.Networking.FiestaPacket(0x5009,Array.Empty<byte>()),out var spStoneUse) && !spStoneUse &&
        !ZoneSoulStoneCodec.TryReadUse(new FiestaLibReloaded.Networking.FiestaPacket(0x5007,new byte[]{1}),out _),
        "stone buy and use request codecs match exact native payload sizes");
    string changedParam=Path.Combine(root,"changed-ParamFighterServer.txt");
    var originalParam=File.ReadAllText(Path.Combine(fixtureDirectory,"World","ParamFighterServer.txt"));
    var changedLines=originalParam.Split('\n');
    int paramHeader=Array.FindIndex(changedLines,l=>l.StartsWith("#columnname"));
    int hpColumn=Array.IndexOf(changedLines[paramHeader].Split('\t'),"MaxHP");
    int rowTwo=Array.FindIndex(changedLines,l=>l.StartsWith("#record\t2 "));
    var changedRow=changedLines[rowTwo].Split('\t');
    changedRow[hpColumn]="999";
    changedLines[rowTwo]=string.Join("\t",changedRow);
    File.WriteAllText(changedParam,string.Join("\n",changedLines));
    Check(CharacterClassCatalog.LoadTable(changedParam)[2].MaxHp==999 &&
          classCatalog.Find(1,2)!.MaxHp==74, "edited TXT changes loaded max HP without recompilation");
    var advancementRoot=Path.Combine(root,"advancement");
    var advancementStore=new JsonCombatCharacterStore(advancementRoot);
    var advancementRoster=new AccountCharacterRoster(advancementRoot,World(),advancementStore,xpBands,classStats:classCatalog);
    var advancementCreated=advancementRoster.Create(910,1,0,91,"Advance",1,new(10,0),52,basicAppearance,fighterKit);
    var stoneStarter=fighterKit ?? throw new Exception("Missing original fighter starter kit");
    var stoneInitial=advancementStore.Load(91)!;
    Check(stoneInitial.SoulStones==new CharacterSoulStones(stoneStarter.HpStones,stoneStarter.SpStones),
        "character creation persists original HP/SP stone grants");
    // Save an explicit depleted/partially used state; it must never be refilled
    // by historical creation defaults on login or level advancement.
    advancementStore.Save(stoneInitial with {SoulStones=new CharacterSoulStones(0,2)});
    var advancementConnected=advancementRoster.Connect(910,1,0,91,out var advancementEntry);
    Check(advancementCreated==Outcome.Ok && advancementConnected==Outcome.Ok, "advancement character joins");
    var advancementRoute=advancementEntry!.Value;
    advancementRoster.AttackOwned(910,1,advancementRoute,1,0);
    var advancementKill=advancementRoster.AttackOwned(910,1,advancementRoute,1,5);
    var advanced=advancementRoster.CaptureOwned(910,1,advancementRoute)!.Value;
    Check(advancementKill.Hit is {Killed:true,ExperienceAwarded:17} &&
          advanced is {Level:2,Spirit:{Current:10,Maximum:20},ClassStats:{Strength:10}} &&
          advanced.State.MaxHp==74 && advanced.State.Hp==52, "actual reward advances level and original maxima without invented refill");
    var advancedCharacter=advancementRoster.List(910,1).Single();
    var stoneBase=ZoneCharacterCodec.EncodeInitial(advancedCharacter,advanced,"RouN")[0];
    Check(advanced.SoulStones==new CharacterSoulStones(0,2) &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(stoneBase.Payload.Span[38..])==0 &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(stoneBase.Payload.Span[40..])==2,
        "depleted HP stone and partial SP stock survive restore and level up in 1038");
    var stoneLegacyRoot=Path.Combine(root,"legacy-soulstone");
    var stoneLegacyWorld=World();
    var stoneLegacyStore=new JsonCombatCharacterStore(stoneLegacyRoot);
    var stoneLegacySessions=new CombatCharacterSessions(stoneLegacyWorld,stoneLegacyStore);
    if(stoneLegacySessions.Create(951,1,new(10,0),52,fighterKit,1)!=Outcome.Ok)
        throw new Exception("Missing stone migration fixture");
    stoneLegacyStore.Save(stoneLegacyStore.Load(951)! with {SoulStones=null});
    if(stoneLegacySessions.Connect(951,125,fighterKit)!=Outcome.Ok || stoneLegacyWorld.RouteOf(951) is not { } stoneLegacyRoute)
        throw new Exception("Missing migrated stone route");
    Check(stoneLegacyWorld.Capture(stoneLegacyRoute).SoulStones==new CharacterSoulStones(stoneStarter.HpStones,stoneStarter.SpStones) &&
        stoneLegacySessions.Disconnect(stoneLegacyRoute)==Outcome.Ok &&
        stoneLegacyStore.Load(951)!.SoulStones==new CharacterSoulStones(stoneStarter.HpStones,stoneStarter.SpStones),
        "legacy save migrates historical starter stones once and persists them on disconnect");
    var prisoner=advancedCharacter with { Prison=new CharacterPrisonStatus(17,"Test reason","Test remark") };
    var prisonPacket=WorldCharacterOptions.EncodePrisonInfo(prisoner);
    var prisonBase=ZoneCharacterCodec.EncodeInitial(prisoner,advanced,"RouN")[0];
    Check(WorldCharacterOptions.EncodePrisonInfo(advancedCharacter).Payload.Span.SequenceEqual(new byte[]{0xB1,0x0D,0,0}) &&
          prisonPacket.Opcode==0x7C07 && prisonPacket.Payload.Length==84 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(prisonPacket.Payload.Span)==0xDB0 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(prisonPacket.Payload.Span[2..])==17 &&
          prisonPacket.Payload.Span.Slice(4,11).SequenceEqual("Test reason"u8) &&
          prisonPacket.Payload.Span.Slice(20,11).SequenceEqual("Test remark"u8) &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(prisonBase.Payload.Span[98..])==17,
          "local prison info and BASE_CMD project the same authoritative sentence");
    var levelPacket=ZoneMapLoadCodec.EncodeLevelUp(advancedCharacter,advanced,1);
    Check(levelPacket.Opcode==0x240C && levelPacket.Payload.Length==235 && levelPacket.Payload.Span[0]==2 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(levelPacket.Payload.Span[19..])==10 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(levelPacket.Payload.Span[147..])==74,
          "level-up notification carries original parameter block");
    // A nontrivial wounded/partially spent snapshot verifies all fields
    // including distinct equipment totals and current/max resources.
    var parameterFixture = advanced with
    {
        EquipmentParameters = new CharacterEquipmentParameters(11,19,23,29,31,37,41,43,47,53),
        Spirit = new CharacterSpirit(3,20)
    };
    var levelWithGear=ZoneMapLoadCodec.EncodeLevelUp(advancedCharacter,parameterFixture,1);
    var fullRefresh=ZoneMapLoadCodec.EncodeInitialRefresh(advancedCharacter,parameterFixture);
    var deltaBody=fullRefresh[0].Payload.ToArray();
    var delta=Enumerable.Range(0,deltaBody[0]).ToDictionary(i=>deltaBody[1+5*i],
        i=>System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(deltaBody.AsSpan(2+5*i)));
    // 1802/240C carry the Total cluster. NotifyParameterChange computes
    // ROE display values for 1035, then restores the cluster (Zone.c 210572).
    var displayClass=parameterFixture.ClassStats!;
    var displayFree=parameterFixture.FreeEffects;
    int[] rawGearTotals=[11,19,23,29,Math.Max(1,displayClass.Dexterity+31)+displayFree.Evasion,37,41,43,47,53];
    int[] expectedDisplay=[Math.Max(1,displayClass.Strength)+11+displayFree.Wc,
        Math.Max(1,displayClass.Strength)+19+displayFree.Wc,
        Math.Max(1,displayClass.Constitution)+23+displayFree.Ac,
        Math.Max(1,displayClass.Dexterity)+29+displayFree.Aim,
        Math.Max(1,displayClass.Dexterity+31)+displayFree.Evasion,
        Math.Max(1,displayClass.Intelligence)+37+displayFree.Ma,
        Math.Max(1,displayClass.Intelligence)+41+displayFree.Ma,
        Math.Max(1,displayClass.MentalPower)+43+displayFree.Mr,47,53];
    Check(delta.Count==28 && !delta.ContainsKey(4) &&
        new byte[]{0,1,2,3,5}.All(flag=>
            delta[flag]==System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(levelWithGear.Payload.Span.Slice(23+8*flag,4))) &&
        Enumerable.Range(6,10).All(flag=>
            BinaryPrimitives.ReadUInt32LittleEndian(levelWithGear.Payload.Span.Slice(23+8*flag,4))==(uint)rawGearTotals[flag-6]&&
            delta[(byte)flag]==(uint)expectedDisplay[flag-6]) &&
        delta[0x10]==74 && delta[0x11]==20 &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(fullRefresh[1].Payload.Span)==52 &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(fullRefresh[2].Payload.Span)==3,
        "parameter refresh uses native engagement accessors while level-up retains cluster totals and separate current/max resources");
    // Gameplay projection regression: the class data is authoritative and editable.
    // These checks exercise an offline earned-level fixture, not Zone admission.
    var expectedLevelStats=classCatalog.Find(1,2)!;
    int[] expectedLevelBases=[expectedLevelStats.Strength, expectedLevelStats.Constitution,
        expectedLevelStats.Dexterity, expectedLevelStats.Intelligence, 0,
        expectedLevelStats.MentalPower];
    Check(Enumerable.Range(0,expectedLevelBases.Length).All(i=>
        System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(levelPacket.Payload.Span.Slice(19+8*i,4))
            ==(uint)expectedLevelBases[i]),
        "level-up projects five native class base statistics and reserved WIS slot");
    Check(System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(levelPacket.Payload.Span.Slice(3,8))==10 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(levelPacket.Payload.Span.Slice(11,8))==40 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(levelPacket.Payload.Span.Slice(147,4))
            ==(uint)expectedLevelStats.MaxHp &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(levelPacket.Payload.Span.Slice(151,4))
            ==(uint)expectedLevelStats.MaxSp,
          "level-up projects original XP bounds and distinct maximum HP/SP");
    Check(advancementRoster.Disconnect(910,1,advancementRoute)==Outcome.Ok &&
          advancementStore.Load(91) is {Level:2,Experience:17,MaxHp:74}, "actual earned level persisted");
    var freeCatalog=CharacterFreeStatCatalog.Load(Path.Combine(fixtureDirectory,"World","ChrCommon.txt"))
        ?? throw new Exception("Missing original free stat tables");
    Check(freeCatalog.Budget(1,1)==1 && freeCatalog.Budget(1,2)==2 &&
        freeCatalog.Effects(new CharacterFreeStats(1,1,1,1,1))==new FreeStatEffects(1,1,1,1,3,2,2,1,5,5),
        "native class-specific free stat budget and five editable effect tables");
    var freeRoster=new AccountCharacterRoster(advancementRoot,World(),advancementStore,xpBands,
        classStats:classCatalog,freeStatCatalog:freeCatalog);
    Check(freeRoster.Connect(910,1,0,93,out var freeRoute)==Outcome.Ok &&
        freeRoster.ChangeOwnedFreeStat(910,1,freeRoute!.Value,1,false)==0 &&
        freeRoster.ChangeOwnedFreeStat(910,1,freeRoute.Value,4,false)==0 &&
        freeRoster.ChangeOwnedFreeStat(910,1,freeRoute.Value,0,false)==0xAC2 &&
        freeRoster.ChangeOwnedFreeStat(910,1,freeRoute.Value,5,false)==0xAC3 &&
        freeRoster.ChangeOwnedFreeStat(910,1,freeRoute.Value,1,true)==0xAC6 &&
        advancementStore.Load(91) is {FreeStats:{Constitution:1,MentalPower:1},MaxHp:79,Spirit:{Maximum:25}},
        "free stat allocation enforces budget and reset item, persists maxima before reply");
    Check(freeRoster.Disconnect(910,1,freeRoute!.Value)==Outcome.Ok &&
        freeRoster.Connect(910,1,0,94,out var restoredFreeRoute)==Outcome.Ok &&
        freeRoster.CaptureOwnedParameters(910,1,restoredFreeRoute!.Value) is {FreeRemaining:0,FreeStats:{Constitution:1,MentalPower:1},FreeEffects:{Hp:5,Sp:5}} &&
        freeRoster.Disconnect(910,1,restoredFreeRoute.Value)==Outcome.Ok,
        "free stat distribution and effects survive disconnect and reconnect");
    if(freeRoster.Connect(910,1,0,95,out var nativeResetRoute)!=Outcome.Ok||
        freeRoster.GrantLaboratoryItem(910,1,nativeResetRoute!.Value,3500,1,resetCatalog,96)!=Outcome.Ok)
        throw new InvalidDataException("Unable to stage full stat reset fixture");
    var nativeStatCell=freeRoster.CaptureOwnedInventory(910,1,nativeResetRoute.Value)!.Cells
        .Single(c=>c.Box==9&&c.ItemId==3500);
    if(freeRoster.ResetOwnedParameters(910,1,nativeResetRoute.Value,nativeStatCell.Slot,3500,resetCatalog,out var restoredPointBudget)!=0x700||
        restoredPointBudget!=2||advancementStore.Load(91) is not {FreeStats.Spent:0,MaxHp:74}||
        freeRoster.CaptureOwnedInventory(910,1,nativeResetRoute.Value)!.Cells.Any(c=>c.ItemId==3500)||
        freeRoster.Disconnect(910,1,nativeResetRoute.Value)!=Outcome.Ok)
        throw new InvalidDataException("Full stat reset did not consume the configured item and persist base maxima");
    var editedXp=CharacterExperienceCatalog.Parse("#table Common\n#record LevelLimit 3\n#table StatTable\n#columnname level NextExp\n#record 1 100\n#record 2 400\n#record 3 1000");
    var editedRoster=new AccountCharacterRoster(advancementRoot,World(),advancementStore,editedXp,classStats:classCatalog);
    Check(editedRoster.Connect(910,1,0,92,out var editedRoute)==Outcome.Ok &&
          editedRoster.CaptureOwned(910,1,editedRoute!.Value) is {ExperienceBand:{Level:2,PreviousExperience:100}},
          "curve edit does not retroactively downgrade an earned level");
    Check(editedRoster.Disconnect(910,1,editedRoute!.Value)==Outcome.Ok,"edited-curve session saves normally");

    // Real NA2016 starter skill and equipped staff, exercised on a small owned fixture map.
    var iceStates=await AbnormalStateCatalog.LoadAsync(fixtureDirectory);
    var combatSkillCatalog=await CombatSkillCatalog.LoadAsync(fixtureDirectory,defaults,iceStates);
    Console.WriteLine($"ActiveSkill coverage: {combatSkillCatalog.Count}/{combatSkillCatalog.SourceCount}");
    foreach(var (reason,rejectedCount) in combatSkillCatalog.Rejections.OrderBy(pair=>pair.Key))
        Console.WriteLine($"ActiveSkill rejected: {reason}={rejectedCount}");
    Check(combatSkillCatalog.Rejections.All(pair=>pair.Value>0)&&
        combatSkillCatalog.Count+combatSkillCatalog.Rejections.Values.Sum()==combatSkillCatalog.SourceCount,
        "ActiveSkill original rows are fully accounted for by admission or a first rejection reason");
    Check(combatSkillCatalog.SourceCount==2791&&combatSkillCatalog.Count>0&&
        combatSkillCatalog.Find(20)?.Effects.Single().Argument(21)==300&&
        combatSkillCatalog.Find(21)?.Effects.Single().Argument(21)==350&&
        combatSkillCatalog.Find(6043) is not null,
        "data-driven catalogue opens SeverBone and advanced FireBolt from native rows");
    if(combatSkillCatalog.Find(1660)?.StateRemoval is not {CategoryMask:0x18,MaximumGrade:1,All:false} cure||
        combatSkillCatalog.Find(6420)?.StateRemoval is not {CategoryMask:0x24,All:true} dispel||
        combatSkillCatalog.Find(6160)?.StateRemoval is not {CategoryMask:0x24,All:false}||
        combatSkillCatalog.FindByIndex("BombDispel01") is not null)
        throw new InvalidDataException("Native Cure and Dispel catalogue profiles");
    var removalProfile=combatSkillCatalog.Find(6020)!.Effects.Single();
    var removalEngine=new AbnormalStateEngine();
    AbnormalEffectProfile AsRemovalTarget(int index,int category,int grade)=>removalProfile with {
        Definition=removalProfile.Definition with {StateIndex=index,DispelIndex=category,Grade=grade},
        SubState=removalProfile.SubState with {Type=38}};
    if(!removalEngine.TryApply(AsRemovalTarget(10,4,2),default,0)||
        !removalEngine.TryApply(AsRemovalTarget(11,3,1),default,1)||
        !removalEngine.TryApply(AsRemovalTarget(12,4,1),default,2)||
        !removalEngine.TryApply(AsRemovalTarget(13,2,1),default,2)||
        !removalEngine.TryApply(AsRemovalTarget(14,5,1),default,2)||
        removalEngine.RemoveBySkill(cure,3)!=1||
        !removalEngine.At(3).Select(e=>e.StateIndex).SequenceEqual(new[]{10,12,13,14})||
        removalEngine.RemoveBySkill(dispel,3)!=2||
        !removalEngine.At(3).Select(e=>e.StateIndex).SequenceEqual(new[]{10,12}))
        throw new InvalidDataException("Cure grade/first match and Dispel categories/all");
    Check(combatSkillCatalog.Definitions.Any(s=>s.StateRemoval is {MaximumGrade:not null})&&
        combatSkillCatalog.Definitions.Any(s=>s.StateRemoval is {MaximumGrade:null,All:true})&&
        combatSkillCatalog.Definitions.Any(s=>s.StateRemoval is {MaximumGrade:null,All:false}),
        "original Cure grade cap and original Dispel categories support first/all removal");
    Console.WriteLine("ActiveSkill eligible state removal profiles: "+
        combatSkillCatalog.Definitions.Count(s=>s.StateRemoval is not null));
    var missile=combatSkillCatalog.Find(6000);
    Check(missile is {IndexName:"MagicMissile01",CastTimeMs:0,Sp:3,Range:400,CooldownMs:1800,GroupCooldownMs:1800,
          Minimum:5,Maximum:7,HitRate:1000,AggroRate:375,SwingTimeMs:833,HitTimeMs:333} &&
          combatSkillCatalog.CanUse(missile,16,1) && !combatSkillCatalog.CanUse(missile,1,1) &&
          combatSkillCatalog.Weapon(1750)==new MagicWeaponPower(1,2), "original starter skill and weapon data joined");
    var empowerBase=combatSkillCatalog.Find(6000)!;
    var empowered=empowerBase.Empowerment.Apply(empowerBase,SkillEmpowerment.From(5,1,0,5));
    Check(empowered.Minimum==8&&empowered.Maximum==10&&empowered.Sp==2&&empowered.CooldownMs==1260&&
        empowered.GroupCooldownMs==1260&&empowered.Range==empowerBase.Range&&
        combatSkillCatalog.Find(6020)!.Empowerment.Apply(combatSkillCatalog.Find(6020)!,SkillEmpowerment.From(0,0,5,0)).EmpoweredKeepTimeMs==3000,
        "native empowerment columns use their positional arrays and preserve range");
    Check(combatSkillCatalog.RankRoot(6040)==combatSkillCatalog.RankRoot(6043)&&
        combatSkillCatalog.TotalEmpowerment(6040,new Dictionary<ushort,ushort>{{6040,1},{6041,2}})==SkillEmpowerment.From(3,0,0,0),
        "native rank chain aggregates allocations across learned ranks");
    var bothFlags=ZoneMagicSkillCodec.EncodeDamageNa2016(1,new(6000,2),3,4,
        new PlayerHitResult(1,new MapMobHealth(9,10),false){SkillStatus=SkillStatusOutcome.Applied|SkillStatusOutcome.Resisted});
    Check(bothFlags.Payload.Span[7]==0x61,"native damage packet retains simultaneous enchant and resistance bits");
    var directHealWire=ZoneMagicSkillCodec.EncodeDamageNa2016(1,new ZoneObjectSkillRequest(1,2),3,4,
        new PlayerHitResult(0,new MapMobHealth(100,100),false){SupportTarget=new TargetIdentity(2,1),IsHealing=true,RecoveredHp=17,SkillStatus=SkillStatusOutcome.Applied});
    Check(directHealWire.Payload.Length==19&&directHealWire.Payload.Span[7]==0x30&&
        BinaryPrimitives.ReadUInt32LittleEndian(directHealWire.Payload.Span[9..])==17&&
        BinaryPrimitives.ReadUInt32LittleEndian(directHealWire.Payload.Span[13..])==100&&
        BinaryPrimitives.ReadUInt16LittleEndian(directHealWire.Payload.Span[17..])==4,
        "native direct heal 2452 carries actual restored HP, heal/enchant bits and recipient order");
    var clericKit=starterCatalog.Find(6)??throw new InvalidDataException("Missing original cleric kit");
    var supportSkills=combatSkillCatalog.Definitions.Where(s=>s.IsSupport&&combatSkillCatalog.CanUse(s,6,s.DemandLevel)&&
        s.DemandLevel<=125&&combatSkillCatalog.CanUseWeapon(s,clericKit.WeaponId)).ToArray();
    var directHeal=supportSkills.FirstOrDefault(s=>s.HealAmount>0&&s.AllowsSupportTarget(false)&&s.Effects.Count==0)
        ??throw new InvalidDataException("Missing original simple friendly healing skill");
    Check(directHeal.UsesPassiveHealRate&&!directHeal.UsesPassiveBuffTimeRate&&
        combatSkillCatalog.Find(6000) is {UsesPassiveHealRate:false,UsesPassiveBuffTimeRate:false},
        "native skill groups distinguish healing and buff-duration modifiers from other skills");
    var supportMap=new CatalogCombatWorld(id=>new CatalogCombatMap(id,64,mobs,weapons,new ToggleNavigation(),(_,_,_)=>true,
        _=>new PlayerAttackRules(50,5,1000),_=>new PhysicalAttackProfile(1,1,1,2),_=>new PhysicalDefenseProfile(1,2,2),
        (_,attack)=>new MobRuntimeRules(1,attack.Range,new(3,10,5),new(2,5),1),0,mobSkillStatusRoll:()=>0,allowFriendlyPeers:true));
    supportMap.Register(1);
    supportMap.ConfigureTbCurses(iceStates,await AbnormalStateSavePolicies.LoadAsync(fixtureDirectory));
    var supportRoot=Path.Combine(root,"direct-heal-owned");
    var supportStore=new JsonCombatCharacterStore(supportRoot);
    var supportRoster=new AccountCharacterRoster(supportRoot,supportMap,supportStore,xpBands,classStats:classCatalog,
        combatSkills:combatSkillCatalog,parameterItems:itemCatalog);
    var supportStats=classCatalog.Find(6,checked((byte)directHeal.DemandLevel))??throw new InvalidDataException("Missing original cleric level");
    var supportTargetStats=classCatalog.Find(1,1)!;
    if(supportRoster.Create(9031,1,0,9031,"HealCleric",1,new(10,0),supportStats.MaxHp,basicAppearance with {Class=6},clericKit)!=Outcome.Ok||
        supportRoster.Create(9032,1,0,9032,"HealTarget",1,new(10,0),supportTargetStats.MaxHp,basicAppearance,fighterKit)!=Outcome.Ok)
        throw new InvalidDataException("Missing support fixture characters");
    var savedCleric=supportStore.Load(9031)!;
    // Explicit test-only learned skill and wounded recipient; acquisition is
    // already covered by the original scroll/ownership checks.
    supportStore.Save(savedCleric with {Level=(byte)directHeal.DemandLevel,Experience=xpBands.At(directHeal.DemandLevel).PreviousExperience,
        LearnedSkills=new[]{directHeal.Id},Spirit=new CharacterSpirit(Math.Max(directHeal.Sp,1),Math.Max(directHeal.Sp,1))});
    var savedRecipient=supportStore.Load(9032)!;supportStore.Save(savedRecipient with {Hp=1});
    if(supportRoster.Connect(9031,1,0,9031,out var supportCasterRoute)!=Outcome.Ok||
        supportRoster.Connect(9032,1,0,9032,out var supportPeerRoute)!=Outcome.Ok)
        throw new InvalidDataException("Missing support routes");
    var casterRoute=supportCasterRoute!.Value;var targetRoute=supportPeerRoute!.Value;
    int spBeforeSupport=supportMap.Capture(casterRoute).Spirit!.Value.Current;
    Check(supportRoster.CastOwnedSkill(9032,1,targetRoute,directHeal.Id,0,0,supportTarget:casterRoute,sightRadius:1000).Outcome==Outcome.Invalid&&
        supportRoster.CastOwnedSkill(9031,1,casterRoute,directHeal.Id,0,0).Outcome==Outcome.Invalid,
        "support cannot bypass learned ownership or reinterpret a mob handle");
    var supportResult=supportRoster.CastOwnedSkill(9031,1,casterRoute,directHeal.Id,0,0,supportTarget:targetRoute,sightRadius:1000);
    for(int tick=1;tick<=600&&supportResult.Outcome==Outcome.Ok&&supportResult.Hit is null;tick++)
        if(supportRoster.CompleteOwnedSkill(9031,1,casterRoute,tick) is {} nextSupport)supportResult=nextSupport;
    int recoveredSupport=Math.Min(directHeal.HealAmount,savedRecipient.MaxHp-1);
    Check(supportResult is {Outcome:Outcome.Ok,Hit:{IsHealing:true}}&&
        supportResult.Hit.Value.SupportTarget==targetRoute.Identity&&supportResult.Hit.Value.RecoveredHp==recoveredSupport&&
        supportMap.Capture(targetRoute).State.Hp==1+recoveredSupport&&supportMap.Capture(casterRoute).Spirit!.Value.Current==spBeforeSupport-directHeal.Sp&&
        supportRoster.Disconnect(9031,1,casterRoute)==Outcome.Ok&&supportRoster.Disconnect(9032,1,targetRoute)==Outcome.Ok&&
        supportStore.Load(9032)!.Hp==1+recoveredSupport,
        "original friendly heal consumes SP once, caps recipient HP, and persists both distinct actors");
    var rankedSupport=await StarterSkillCatalog.LoadAsync(Path.Combine(fixtureDirectory,"ActiveSkill.shn"),
        Path.Combine(fixtureDirectory,"PassiveSkill.shn"));
    var buffPassive=rankedSupport.PassiveScroll("BiffTimeIncrease01")!;
    var buffSkill=combatSkillCatalog.Definitions.First(s=>s.IsSupport&&s.UsesPassiveBuffTimeRate&&
        s.DemandLevel<=buffPassive.DemandLevel&&combatSkillCatalog.CanUse(s,9,buffPassive.DemandLevel)&&
        s.Effects.Count==1&&s.Effects[0].IsBeneficial&&s.Effects[0].KeepTimeMs is >100 and <=3_500_000&&
        combatSkillCatalog.CanUseWeapon(s,clericKit.WeaponId));
    var fixtureBuffKit=clericKit with {Class=9,Items=clericKit.Items.Select(item=>item with {Class=9}).ToArray()};
    byte buffLevel=checked((byte)buffPassive.DemandLevel);
    var buffStats=classCatalog.Find(9,buffLevel)!;
    var buffRoot=Path.Combine(root,"native-duration-owned");
    var buffMap=new CatalogCombatWorld(id=>new CatalogCombatMap(id,64,mobs,weapons,new ToggleNavigation(),(_,_,_)=>true,
        _=>new PlayerAttackRules(50,5,1000),_=>new PhysicalAttackProfile(1,1,1,2),_=>new PhysicalDefenseProfile(1,2,2),
        (_,attack)=>new MobRuntimeRules(1,attack.Range,new(3,10,5),new(2,5),1),0,mobSkillStatusRoll:()=>0,allowFriendlyPeers:true));
    buffMap.Register(1);
    buffMap.ConfigureTbCurses(iceStates,await AbnormalStateSavePolicies.LoadAsync(fixtureDirectory));
    var buffStore=new JsonCombatCharacterStore(buffRoot);
    var buffRoster=new AccountCharacterRoster(buffRoot,buffMap,buffStore,xpBands,classStats:classCatalog,
        combatSkills:combatSkillCatalog,parameterItems:itemCatalog,passiveSkills:rankedSupport);
    Check(buffRoster.Create(9034,1,0,9034,"BuffKnight",1,new(10,0),buffStats.MaxHp,basicAppearance with {Class=9},fixtureBuffKit)==Outcome.Ok,
        "provision actual Holy Knight class for native buff-duration passive");
    buffStore.Save(buffStore.Load(9034)! with {Level=buffLevel,Experience=xpBands.At(buffLevel).PreviousExperience,
        LearnedSkills=new[]{buffSkill.Id},LearnedPassiveSkills=new[]{buffPassive.Id},
        Spirit=new(buffStats.MaxSp,buffStats.MaxSp)});
    Check(buffRoster.Connect(9034,1,0,9034,out var buffRoute)==Outcome.Ok&&buffRoute.HasValue,
        "admitted Holy Knight owns native skill and buff-duration passive");
    var ownedBuff=buffRoute!.Value;
    var buffCast=buffRoster.CastOwnedSkill(9034,1,ownedBuff,buffSkill.Id,0,0,supportTarget:ownedBuff,sightRadius:1000);
    for(int tick=1;tick<=600&&buffCast.Outcome==Outcome.Ok&&buffCast.Hit is null;tick++)
        if(buffRoster.CompleteOwnedSkill(9034,1,ownedBuff,tick) is {} nextBuff)buffCast=nextBuff;
    int baseBuff=(int)buffSkill.Effects[0].KeepTimeMs;
    int additionalBuff=baseBuff*100/1000;
    var activeBuff=buffMap.Capture(ownedBuff).AbnormalStates!.SingleOrDefault();
    Check(buffCast.Hit is {SkillStatus:SkillStatusOutcome.Applied}&&activeBuff.Profile is not null&&
        activeBuff.ExpiresAt-activeBuff.StartedAt==AbnormalEffectProfile.Duration((uint)(baseBuff+additionalBuff))&&
        buffMap.Capture(ownedBuff).Spirit!.Value.Current==buffStats.MaxSp-buffSkill.Sp,
        $"native group-99 {buffSkill.IndexName} lasts 10 percent longer and pays standard SP");
    var mageKit=starterCatalog.Find(16) ?? throw new Exception("Missing original mage kit");
    var spellInfo=Info(0,"SpellFixture",200);spellInfo["Level"]=1u;
    var spellServer=Server(0,"SpellFixture",2,2,17);spellServer["Men"]=2u;spellServer["MR"]=2u;
    var spellMobs=MobCatalog.FromTables(Make("MobInfo",ic,spellInfo),
        Make("MobInfoServer",[..sc,"Men","MR"],spellServer));
    var spellWeapons=MobWeaponCatalog.FromTable(Table("MobWeapon",cols,Attack(0,"SpellFixture")),spellMobs);
    CatalogCombatWorld SpellWorld(int? targetHp = null, MapItemReward? itemDrop = null, bool movementEnabled=false, uint? absoluteSize=null, IMobNavigation? fieldNavigation=null,bool nativeMobMovement=false)
    {
        var localMobs=spellMobs;
        if(targetHp is int hp)
        {
            var weakInfo=Info(0,"SpellFixture",(uint)hp);weakInfo["Level"]=1u;
            if(absoluteSize is uint size)weakInfo["AbsoluteSize"]=size;
            if(fieldNavigation is null)
                localMobs=MobCatalog.FromTables(Make("MobInfo",absoluteSize.HasValue?[..ic,"AbsoluteSize"]:ic,weakInfo),
                    Make("MobInfoServer",[..sc,"Men","MR"],spellServer));
            else
            {
                weakInfo["IsPlayerSide"]=0u;
                var fieldServer=new Dictionary<string,object?>(spellServer){["MobKillInx"]=0};
                var killRows=Make("MobKillAble",["MobKillInx","Cheat","Mob","User"],
                    new Dictionary<string,object?>{["InxName"]="fixture",["MobKillInx"]=0,["Cheat"]=0,["Mob"]=0,["User"]=1});
                localMobs=MobCatalog.FromTables(Make("MobInfo",[..ic,"IsPlayerSide"],weakInfo),
                    Make("MobInfoServer",[..sc,"Men","MR","MobKillInx"],fieldServer),
                    killPermissions:MobKillPermissionCatalog.FromTable(killRows));
            }
        }
        var w=new CatalogCombatWorld(id=>{
            var map=new CatalogCombatMap(id,64,localMobs,spellWeapons,fieldNavigation??nav,(_,_,_)=>true,
                _=>new PlayerAttackRules(50,5,1000),_=>new(1,1,1,2),_=>new(1,2,2),
                (_,attack)=>new MobRuntimeRules(1,attack.Range,nativeMobMovement?MobStepBudget.NativeSpeeds(33,127):new(3,10,5),new(2,5),1,RespawnDelayTenths:10) { ItemDrop=itemDrop },500,
                playerStepBudget:movementEnabled ? _=>12 : null);
            if(fieldNavigation is null)map.Spawn(1,"SpellFixture",new(0,0));
            else
            {
                map.Spawn(1,"SpellFixture",new(60,60));
                map.Spawn(2,"SpellFixture",new(65,60));
                map.Spawn(3,"SpellFixture",new(140,60));
            }
            return map;
        });
        w.Register(1);w.Register(2);return w;
    }
    // Original ordinary Mage Fire Bolt scroll progression (not starter grants).
    var fire1=combatSkillCatalog.Find(6040);
    var fire2=combatSkillCatalog.Find(6041);
    var fire3=combatSkillCatalog.Find(6042);
    Check(fire1 is {IndexName:"FireBolt01",DemandLevel:5,Sp:7,Range:400,CooldownMs:5000,
        Minimum:26,Maximum:33,HitTimeMs:133,IsPhysical:false,Effects:{Count:0}}&&
        fire2 is {IndexName:"FireBolt02",DemandLevel:11,Sp:8,CooldownMs:15000,
            Minimum:78,Maximum:99,PrerequisiteName:"FireBolt01"}&&
        fire3 is {IndexName:"FireBolt03",DemandLevel:17,Sp:12,Minimum:128,Maximum:160,
            PrerequisiteName:"FireBolt02"}&&
        !mageKit.SkillIds.Contains((ushort)6040)&&
        !combatSkillCatalog.CanUse(fire1,16,4)&&combatSkillCatalog.CanUse(fire1,16,5)&&
        !combatSkillCatalog.CanUse(fire1,1,11),
        "three original ordinary FireBolt ranks retain class, level, damage and cooldown");
    var fireRoot=Path.Combine(root,"firebolt-owned");
    var fireStore=new JsonCombatCharacterStore(fireRoot);
    Check(NativeObjectSkillRange.Resolve(0,1000)==125&&
        NativeObjectSkillRange.Resolve(0,2000)==187&&NativeObjectSkillRange.Resolve(0,0)==62,
        "native zero SHN range includes minimum margin and scaled target body with integer rounding");
    Check(NativeObjectSkillRange.Resolve(400,1000)==560&&
        NativeObjectSkillRange.Resolve(1000,1000)==1210&&NativeObjectSkillRange.Resolve(100,1000)==250,
        "native object cast distance adds ten percent or minimum fifty then caps tolerance at sixty");
    Check(NativeObjectSkillRange.Resolve(0,null) is null&&NativeObjectSkillRange.Resolve(400,null)==400&&
        NativeObjectSkillRange.Resolve(-1,1000) is null&&NativeObjectSkillRange.Resolve(400,-1) is null&&
        NativeObjectSkillRange.Resolve(1_000_000,int.MaxValue) is null,
        "missing body size cannot enable zero range; legacy positive fixtures and safe bounds preserved");
    var fireWorld=SpellWorld(targetHp:100000,movementEnabled:true,absoluteSize:1000);
    var fireRoster=new AccountCharacterRoster(fireRoot,fireWorld,fireStore,xpBands,
        classStats:classCatalog,combatSkills:combatSkillCatalog);
    var fireStats=classCatalog.Find(16,11)??throw new InvalidDataException("Missing level 11 mage");
    if(fireRoster.Create(986,1,0,306,"FireMage",1,new(561,0),fireStats.MaxHp,basicAppearance with {Class=16},mageKit)!=Outcome.Ok)
        throw new InvalidDataException("Missing FireBolt character");
    var fireSaved=fireStore.Load(306)!;
    var fireScroll1=itemCatalog.FindByIndex("FireBolt01")??throw new InvalidDataException("Missing FireBolt01 scroll");
    var fireScroll2=itemCatalog.FindByIndex("FireBolt02")??throw new InvalidDataException("Missing FireBolt02 scroll");
    fireStore.Save(fireSaved with {Level=11,Experience=xpBands.At(11).PreviousExperience,
        Hp=fireStats.MaxHp,MaxHp=fireStats.MaxHp,Spirit=new CharacterSpirit(fireStats.MaxSp,fireStats.MaxSp),
        Inventory=new CharacterInventory(fireSaved.Inventory!.Cells.Concat(new[]{
            new CharacterItemCell(9,20,fireScroll1.Id,1),new CharacterItemCell(9,21,fireScroll2.Id,1)}).ToArray())});
    if(fireRoster.Connect(986,1,0,306,out var fireEntry)!=Outcome.Ok||fireEntry is null)
        throw new InvalidDataException("Missing FireBolt route");
    var fireRoute=fireEntry.Value;
    int fireSp=fireRoster.CaptureOwned(986,1,fireRoute)!.Value.Spirit!.Value.Current;
    Check(fireRoster.CastOwnedSkill(986,1,fireRoute,6040,1,0).Outcome==Outcome.Invalid&&
        fireRoster.CheckOwnedSkillScroll(986,1,fireRoute,21,itemCatalog,out _,out _)==0x70C&&
        fireRoster.CaptureOwned(986,1,fireRoute)!.Value.Spirit!.Value.Current==fireSp,
        "FireBolt possession alone does not grant use and rank two requires rank one");
    Check(fireRoster.LearnOwnedSkillScroll(986,1,fireRoute,20,itemCatalog,out var firstFireId)==Outcome.Ok&&firstFireId==6040&&
        fireRoster.LearnOwnedSkillScroll(986,1,fireRoute,21,itemCatalog,out var secondFireId)==Outcome.Ok&&secondFireId==6041&&
        fireStore.Load(306)!.LearnedSkills!.Contains((ushort)6040)&&
        fireStore.Load(306)!.LearnedSkills!.Contains((ushort)6041)&&
        !fireStore.Load(306)!.Inventory!.Cells.Any(c=>c.Box==9&&c.Slot is 20 or 21),
        "original FireBolt scroll learning commits both rank ids and consumed cells");
    if(fireRoster.Disconnect(986,1,fireRoute)!=Outcome.Ok||
        fireRoster.Connect(986,1,0,306,out var fireRestored)!=Outcome.Ok||fireRestored is null)
        throw new InvalidDataException("Missing reconnected FireBolt mage");
    fireRoute=fireRestored.Value;
    Check(fireRoster.CastOwnedSkill(986,1,fireRoute,6040,1,0).Outcome==Outcome.OutOfRange&&
        fireRoster.CaptureOwned(986,1,fireRoute)!.Value.Spirit!.Value.Current==fireSp,
        "native FireBolt boundary plus one rejects before spending SP");
    fireWorld.Tick(0);
    Check(fireRoster.MoveOwned(986,1,fireRoute,new(560,0))==Outcome.Ok,
        "fixture moves one unit to exact native body-adjusted skill boundary");
    var fireResult=fireRoster.CastOwnedSkill(986,1,fireRoute,6040,1,0);
    int fireTick=0;
    for(int tick=1;tick<=10&&fireResult.Outcome==Outcome.Ok&&fireResult.Hit is null;tick++)
    {
        if(fireRoster.CompleteOwnedSkill(986,1,fireRoute,tick) is {} completion)fireResult=completion;
        fireTick=tick;
    }
    Check(fireResult is {Outcome:Outcome.Ok,Hit:{AppliedDamage:>0,SkillStatus:SkillStatusOutcome.None}}&&
        fireWorld.Health(1,1).Hp==100000-fireResult.Hit!.Value.AppliedDamage&&
        fireRoster.CaptureOwned(986,1,fireRoute)!.Value.Spirit!.Value.Current==fireSp-7,
        "learned FireBolt after reconnect resolves one magical impact and one SP payment");
    Check(fireRoster.CastOwnedSkill(986,1,fireRoute,6040,1,fireTick).Outcome==Outcome.Cooldown&&
        fireRoster.CaptureOwned(986,1,fireRoute)!.Value.Spirit!.Value.Current==fireSp-7,
        "FireBolt native cooldown refuses duplicate cast without another SP payment");
    ushort allocation=fireRoster.AllocateOwnedEmpowerment(986,1,fireRoute,6040,SkillEmpowerment.From(1,0,0,0),default,itemCatalog,out _);
    Check(allocation==0x881&&fireStore.Load(306)!.Empowerments![6040]==1&&
        fireRoster.CaptureOwned(986,1,fireRoute)!.Value.Empowerments![6040]==1,
        "empowerment allocation commits the learned rank and its durable snapshot");

    if(fireRoster.GrantLaboratoryItem(986,1,fireRoute,3500,1,itemCatalog,96)!=Outcome.Ok)
        throw new InvalidDataException("Unable to stage full empowerment reset fixture");
    var nativeEmpowerCell=fireRoster.CaptureOwnedInventory(986,1,fireRoute)!.Cells
        .First(c=>c.Box==9&&c.ItemId==3500);
    if(fireRoster.ResetOwnedParameters(986,1,fireRoute,nativeEmpowerCell.Slot,3500,empowerResetCatalog,out _)!=0x700||
        fireStore.Load(306)!.Empowerments is not null||
        fireRoster.CaptureOwned(986,1,fireRoute)!.Value.Empowerments is not null)
        throw new InvalidDataException("Full empowerment reset did not persist cleared allocations");

    // Real IceBolt data and an isolated owned mage, with two distinct
    // deterministic status draws at each valid authoritative impact.
    var iceSkill=combatSkillCatalog.Find(6020);
    Check(iceSkill is {IndexName:"IceBolt01",DemandLevel:3,Sp:7,Range:450,CooldownMs:15000,
        Effects:[{StateId:300,StateIndex:78,SubDispelIndex:2,Strength:1,TriggerPermille:1000,
            KeepTimeMs:10000,DurationTenths:100}]} &&
        iceSkill.Effects[0].Argument(88)==150&&
        combatSkillCatalog.Find(6027)?.Effects.Single().Argument(88)==360&&
        !combatSkillCatalog.CanUse(iceSkill,16,2),
        "original IceBolt ranks retain exact slow and class/level gates without enabling IceBlast");
    var iceInfo=Info(0,"SpellFixture",1000);iceInfo["Level"]=1u;
    var iceServer=Server(0,"SpellFixture",2,2,17);iceServer["Men"]=2u;iceServer["MR"]=2u;
    iceServer["ResIndex"]="FixtureResistance";
    var iceMobs=MobCatalog.FromTables(Make("MobInfo",ic,iceInfo),
        Table("MobInfoServer",[Text(),..sc.Select(Num),Num("Men"),Num("MR"),Col("ResIndex",9,32)],iceServer),resistanceProfiles);
    var iceWeapons=MobWeaponCatalog.FromTable(Table("MobWeapon",cols,Attack(0,"SpellFixture")),iceMobs);
    var iceDraws=new Queue<int>(new[]{0,3,0,2});
    var iceWorld=new CatalogCombatWorld(id=>{
        var m=new CatalogCombatMap(id,64,iceMobs,iceWeapons,new ToggleNavigation(),(_,_,_)=>true,
            _=>new PlayerAttackRules(50,5,1000),_=>new(1,1,1,2),_=>new(1,2,2),
            (_,attack)=>new MobRuntimeRules(1,attack.Range,new(3,10,5),new(2,5),1),500,
            mobSkillStatusRoll:()=>iceDraws.Dequeue());
        m.Spawn(1,"SpellFixture",new(0,0));return m;
    });
    iceWorld.Register(1);
    var iceRoot=Path.Combine(root,"icebolt-owned");
    var iceStore=new JsonCombatCharacterStore(iceRoot);
    var iceRoster=new AccountCharacterRoster(iceRoot,iceWorld,iceStore,xpBands,
        classStats:classCatalog,combatSkills:combatSkillCatalog);
    var iceStats=classCatalog.Find(16,3)??throw new InvalidDataException("Missing level-three mage");
    if(iceRoster.Create(977,1,0,297,"IceMage",1,new(200,0),iceStats.MaxHp,basicAppearance with {Class=16},mageKit)!=Outcome.Ok)
        throw new InvalidDataException("Missing IceBolt test character");
    var iceSaved=iceStore.Load(297)!;
    iceStore.Save(iceSaved with {Level=3,Experience=xpBands.At(3).PreviousExperience,
        Hp=iceStats.MaxHp,MaxHp=iceStats.MaxHp,Spirit=new CharacterSpirit(iceStats.MaxSp,iceStats.MaxSp),
        LearnedSkills=mageKit.SkillIds.Append((ushort)6020).Distinct().Order().ToArray()});
    if(iceRoster.Connect(977,1,0,297,out var iceEntry)!=Outcome.Ok||iceEntry is null)
        throw new InvalidDataException("Missing IceBolt route");
    var iceRoute=iceEntry.Value;
    // Two loaded sessions use the same authoritative map, but independent
    // advertised-object caches. Neither observer is in the passive mob's
    // detection/attack radius; the original caster remains its hate target.
    var iceObserverTransfers=new WorldTransferStore();
    var iceObserverManager=new WorldSessions(iceObserverTransfers,iceRoster,1);
    var iceObserverSkills=await StarterSkillCatalog.LoadAsync(Path.Combine(fixtureDirectory,"ActiveSkill.shn"),
        Path.Combine(fixtureDirectory,"PassiveSkill.shn"));
    var iceObserverStats=classCatalog.Find(16,1)??throw new InvalidDataException("Missing observer stats");
    WorldSessions.Session OpenIceObserver(long account,int character,string name)
    {
        if(iceRoster.Create(account,1,0,character,name,1,new(700,0),iceObserverStats.MaxHp,
            basicAppearance with {Class=16},mageKit)!=Outcome.Ok)
            throw new InvalidDataException("Missing IceBolt observer character");
        var viewer=iceObserverManager.Open(iceObserverTransfers.Issue(new WorldTransferIdentity(account,name,1)),name)
            ??throw new InvalidDataException("Missing observer session");
        var reservation=viewer.PrepareZoneEntry(0)??throw new InvalidDataException("Missing observer reservation");
        if(viewer.RedeemZoneEntry(reservation,1,out var observerRoute)!=Outcome.Ok||observerRoute is null)
            throw new InvalidDataException("Missing observer route");
        _=viewer.PrepareInitialZoneBurst(_=>"RouN",iceObserverSkills,
            cell=>Na2016PlainStarterAttributes.Resolve(starterCatalog,cell));
        if(!viewer.MarkZoneLoadSent(observerRoute.Value)||
            !viewer.CompleteZoneLoad(new FiestaLibReloaded.Networking.FiestaPacket(0x1803,Array.Empty<byte>())))
            throw new InvalidDataException("Missing loaded observer");
        return viewer;
    }
    var iceEarlyObserver=OpenIceObserver(978,298,"IceViewOne");
    var iceEarlySight=iceEarlyObserver.SyncMobSight(1000);
    Check(iceEarlySight.Count==1&&iceEarlySight[0].Opcode==0x1C09&&iceEarlySight[0].Payload.Span[0]==1,
        "IceBolt early observer advertises a living mob without a status");
    ushort icePublicHandle=BinaryPrimitives.ReadUInt16LittleEndian(iceEarlySight[0].Payload.Span[1..]);
    int iceSp=iceRoster.CaptureOwned(977,1,iceRoute)!.Value.Spirit!.Value.Current;
    Check(iceRoster.CastOwnedSkill(977,1,iceRoute,6020,1,0) is {Outcome:Outcome.Ok,Hit:null}&&
        iceRoster.CompleteOwnedSkill(977,1,iceRoute,2)==null&&iceDraws.Count==4,
        "IceBolt uses the original preparation delay, without early status RNG");
    var iceImpact=iceRoster.CompleteOwnedSkill(977,1,iceRoute,3);
    var iceVisible=iceRoster.CaptureOwnedVisibleMobs(977,1,iceRoute,1000)!.Single();
    Check(iceImpact is {Outcome:Outcome.Ok,SkillLaunched:true,Hit:{AppliedDamage:>0,SkillStatus:SkillStatusOutcome.Applied}}&&
        iceVisible.State(78) is {StartedAt:3,ExpiresAt:103} iceActive&&iceActive.Argument(88)==150&&
        iceDraws.Count==2&&iceRoster.CaptureOwned(977,1,iceRoute)!.Value.Spirit!.Value.Current==iceSp-7,
        "IceBolt applies original slow and consumes SP once after separate proc/resist draws");
    var icePackets=ZoneSightCodec.EncodeMobs(new[]{iceVisible},iceRoute.Identity.Handle,_=>(ushort)801);
    var iceDamage=ZoneMagicSkillCodec.EncodeDamageNa2016(iceRoute.Identity.Handle,new(6020,801),1,1,iceImpact!.Value.Hit!.Value);
    Check(icePackets.Select(p=>p.Opcode).SequenceEqual(new ushort[]{0x1C09,0x2427,0x1C18})&&
        icePackets[2].Payload.Span[2]==78&&iceDamage.Payload.Span[7]==0x21,
        "newly visible slowed mob gets native state packets and skill enchant flag");
    var iceEarlyEffect=iceEarlyObserver.SyncMobSight(1000);
    Check(iceEarlyEffect.Select(p=>p.Opcode).SequenceEqual(new ushort[]{0x2427,0x1C18})&&
        iceEarlyEffect.All(p=>BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span)==icePublicHandle&&
            BinaryPrimitives.ReadInt32LittleEndian(p.Payload.Span[2..])==78)&&
        BinaryPrimitives.ReadUInt32LittleEndian(iceEarlyEffect[1].Payload.Span[6..])==10000&&
        BinaryPrimitives.ReadUInt32LittleEndian(iceEarlyEffect[1].Payload.Span[10..])==1&&
        iceEarlyObserver.SyncMobSight(1000).Count==0,
        "already visible mob receives one differential IceBolt state update per viewer");
    var iceLateObserver=OpenIceObserver(979,299,"IceViewTwo");
    var iceLateSight=iceLateObserver.SyncMobSight(1000);
    Check(iceLateSight.Select(p=>p.Opcode).SequenceEqual(new ushort[]{0x1C09,0x2427,0x1C18})&&
        BinaryPrimitives.ReadUInt16LittleEndian(iceLateSight[0].Payload.Span[1..])==icePublicHandle&&
        iceLateSight[1].Payload.Span.SequenceEqual(iceEarlyEffect[0].Payload.Span)&&
        iceLateSight[2].Payload.Span.SequenceEqual(iceEarlyEffect[1].Payload.Span)&&
        iceLateObserver.SyncMobSight(1000).Count==0,
        "new observer sees the same active mob state without reapplying it or duplicating packets");
    iceWorld.Tick(4);iceWorld.Tick(5);
    Check(iceRoster.CaptureOwnedVisibleMobs(977,1,iceRoute,1000)!.Single().Position.X==17,
        "15 percent slow scales run steps with fractional carry, not integer permanent rounding");
    iceWorld.Tick(102);
    var beforeIceExpiry=iceRoster.CaptureOwnedVisibleMobs(977,1,iceRoute,1000)!.Single();
    iceWorld.Tick(103);
    var afterIceExpiry=iceRoster.CaptureOwnedVisibleMobs(977,1,iceRoute,1000)!.Single();
    Check(beforeIceExpiry.State(78)?.ExpiresAt-beforeIceExpiry.StateClock==1&&afterIceExpiry.State(78) is null&&
        afterIceExpiry.Position.X-beforeIceExpiry.Position.X==10,"IceBolt expiry restores full movement rate");
    var iceEarlyReset=iceEarlyObserver.SyncMobSight(1000).Where(p=>p.Opcode==0x2428).ToArray();
    var iceLateReset=iceLateObserver.SyncMobSight(1000).Where(p=>p.Opcode==0x2428).ToArray();
    Check(iceEarlyReset.Length==1&&iceLateReset.Length==1&&
        BinaryPrimitives.ReadUInt16LittleEndian(iceEarlyReset[0].Payload.Span)==icePublicHandle&&
        BinaryPrimitives.ReadInt32LittleEndian(iceEarlyReset[0].Payload.Span[2..])==78&&
        iceEarlyReset[0].Payload.Span.SequenceEqual(iceLateReset[0].Payload.Span)&&
        !iceEarlyObserver.SyncMobSight(1000).Any(p=>p.Opcode is 0x2427 or 0x2428 or 0x1C18)&&
        !iceLateObserver.SyncMobSight(1000).Any(p=>p.Opcode is 0x2427 or 0x2428 or 0x1C18),
        "both loaded observers receive exactly one authoritative IceBolt expiration reset");
    var iceAgain=iceRoster.CastOwnedSkill(977,1,iceRoute,6020,1,153);
    var iceResisted=iceRoster.CompleteOwnedSkill(977,1,iceRoute,156);
    Check(iceAgain.Outcome==Outcome.Ok&&iceResisted is {Outcome:Outcome.Ok,Hit:{AppliedDamage:>0,SkillStatus:SkillStatusOutcome.Resisted}}&&
        iceDraws.Count==0&&iceRoster.CaptureOwnedVisibleMobs(977,1,iceRoute,1000)!.Single().State(78) is null&&
        ZoneMagicSkillCodec.EncodeDamageNa2016(iceRoute.Identity.Handle,new(6020,801),2,2,iceResisted!.Value.Hit!.Value).Payload.Span[7]==0x41,
        "resistance cancels only the slow, retains damage and emits native resist bit");
    // P1-15a: original Mage equipment, distinct from the existing bare starter
    // scenario. A real catalogue armoured character must still cast the skill.
    var mageArmour=Enumerable.Range(0,ushort.MaxValue).Select(i=>itemCatalog.Find((ushort)i))
        .Where(d=>d is {ItemClass:6 or 8}&&PlainEquipmentLayout.CanWear(d)&&
            itemCatalog.CanEquip(d.Id,16,Math.Max(1,d.RequiredLevel))&&
            d.RequiredLevel<=10&&classCatalog.Find(16,(byte)Math.Max(1,d.RequiredLevel)) is not null)
        .OrderBy(d=>d!.RequiredLevel).ThenBy(d=>d!.Id).FirstOrDefault()
        ??throw new InvalidDataException("Missing original Mage armour fixture");
    byte gearMageLevel=(byte)Math.Max(1,mageArmour.RequiredLevel);
    var gearMageStats=classCatalog.Find(16,gearMageLevel)!;
    var gearMageRoot=Path.Combine(root,"mage-worn-armour");
    var gearMageStore=new JsonCombatCharacterStore(gearMageRoot);
    var gearMageWorld=SpellWorld(targetHp:500);
    var gearMageRoster=new AccountCharacterRoster(gearMageRoot,gearMageWorld,gearMageStore,xpBands,
        classStats:classCatalog,combatSkills:combatSkillCatalog,parameterItems:itemCatalog);
    if(gearMageRoster.Create(971,1,0,197,"GearMage",1,new(10,0),gearMageStats.MaxHp,
        basicAppearance with {Class=16},mageKit)!=Outcome.Ok)throw new InvalidDataException("Missing gear mage");
    var gearMageSaved=gearMageStore.Load(197)!;
    gearMageStore.Save(gearMageSaved with {Level=gearMageLevel,Experience=xpBands.At(gearMageLevel).PreviousExperience,
        Hp=gearMageStats.MaxHp,MaxHp=gearMageStats.MaxHp,
        Spirit=new CharacterSpirit(gearMageStats.MaxSp,gearMageStats.MaxSp),
        Inventory=new CharacterInventory(gearMageSaved.Inventory!.Cells.Append(
            new CharacterItemCell(8,(ushort)mageArmour.EquipCode,mageArmour.Id,1)).ToArray())});
    if(gearMageRoster.Connect(971,1,0,197,out var gearMageEntry)!=Outcome.Ok||gearMageEntry is null)
        throw new InvalidDataException("Gear mage could not connect");
    var gearMageRoute=gearMageEntry.Value;
    var gearMageInventory=gearMageRoster.CaptureOwnedInventory(971,1,gearMageRoute)!;
    var gearMageProjection=CharacterEquipmentParameters.FromInventory(gearMageInventory,itemCatalog);
    var wornDefs=gearMageInventory.Cells.Where(c=>c.Box==8).Select(c=>itemCatalog.Find(c.ItemId)!).ToArray();
    Check(wornDefs.Length==2&&gearMageProjection.WcMin==wornDefs.Sum(d=>Math.Max(0,d.MinPhysical??0))&&
        gearMageProjection.MaMin==wornDefs.Sum(d=>Math.Max(0,d.MinMagic??0))&&
        gearMageProjection.Ac==wornDefs.Sum(d=>Math.Max(0,d.PhysicalArmour??0)),
        "original staff and armour project flat equipment stats together");
    int gearMageSp=gearMageRoster.CaptureOwned(971,1,gearMageRoute)!.Value.Spirit!.Value.Current;
    Check(gearMageRoster.CastOwnedSkill(971,1,gearMageRoute,6000,1,0) is {Outcome:Outcome.Ok,Hit:null}&&
        gearMageRoster.CompleteOwnedSkill(971,1,gearMageRoute,3) is {Outcome:Outcome.Ok,SkillLaunched:true}&&
        gearMageRoster.CompleteOwnedSkill(971,1,gearMageRoute,4) is {Outcome:Outcome.Ok,Hit:{AppliedDamage:>0}}&&
        gearMageRoster.CaptureOwned(971,1,gearMageRoute)!.Value.Spirit!.Value.Current==gearMageSp-combatSkillCatalog.Find(6000)!.Sp,
        "dressed Mage casts original Magic Missile and spends SP once with staff plus armour");
    var spellRoot=Path.Combine(root,"spell");
    var spellStore=new JsonCombatCharacterStore(spellRoot);
    var spellWorld=SpellWorld();
    var spellRoster=new AccountCharacterRoster(spellRoot,spellWorld,spellStore,xpBands,
        classStats:classCatalog,combatSkills:combatSkillCatalog);
    var mageAppearance=basicAppearance with {Class=16};
    Check(spellRoster.Create(920,1,0,92,"MageSkill",1,new(10,0),42,mageAppearance,mageKit)==Outcome.Ok,
        "mage starter character created");
    spellStore.Save(spellStore.Load(92)! with {Spirit=new CharacterSpirit(6,46)});
    Check(spellRoster.Connect(920,1,0,93,out var spellEntry)==Outcome.Ok,"mage joins with saved SP");
    var spellRoute=spellEntry!.Value;
    Check(spellRoster.CastOwnedSkill(921,1,spellRoute,6000,1,0).Outcome==Outcome.Missing &&
          spellRoster.CastOwnedSkill(920,1,spellRoute,120,1,0).Outcome==Outcome.Invalid &&
          spellRoster.CaptureOwned(920,1,spellRoute)!.Value.Spirit!.Value.Current==6,
          "unowned and unlearned skill requests do not spend SP");
    var firstStart=spellRoster.CastOwnedSkill(920,1,spellRoute,6000,1,0);
    var firstLaunch=spellRoster.CompleteOwnedSkill(920,1,spellRoute,3);
    var firstSpell=spellRoster.CompleteOwnedSkill(920,1,spellRoute,4)!.Value;
    Check(firstStart is {Outcome:Outcome.Ok,Hit:null,SkillLaunched:false} && firstLaunch is {SkillLaunched:true,Hit:null} &&
          firstSpell is {Outcome:Outcome.Ok,Hit:{AppliedDamage:>0,Missed:false}} &&
          spellRoster.CaptureOwned(920,1,spellRoute)!.Value.Spirit!.Value.Current==3 &&
          spellWorld.Health(1,1).Hp==200-firstSpell.Hit!.Value.AppliedDamage,
          "learned magic strike uses real damage and spends actual SP");
    // H/C candidate packet layout, not a live client compatibility claim.
    var skillWireRequest = new FiestaLibReloaded.Networking.FiestaPacket(0x2440,new byte[]{0x70,0x17,0x01,0x00});
    Check(ZoneMagicSkillCodec.TryReadRequest(skillWireRequest,out var skillWire) &&
          skillWire==new ZoneObjectSkillRequest(6000,1), "object skill request follows the four-byte schema");
    Check(!ZoneMagicSkillCodec.TryReadRequest(new FiestaLibReloaded.Networking.FiestaPacket(0x2440,new byte[3]),out _) &&
          !ZoneMagicSkillCodec.TryReadRequest(new FiestaLibReloaded.Networking.FiestaPacket(0x2441,new byte[4]),out _),
          "skill request rejects wrong length or opcode");
    var skillStart=ZoneMagicSkillCodec.EncodeStart(skillWire,7);
    Check(skillStart.Opcode==0x244E && skillStart.Payload.Span.SequenceEqual(new byte[]{0x70,0x17,1,0,7,0}),
          "skill start binds skill, target and server sequence");
    var spiritWire=ZoneMagicSkillCodec.EncodeSpirit((uint)spellRoster.CaptureOwned(920,1,spellRoute)!.Value.Spirit!.Value.Current);
    Check(spiritWire.Opcode==0x240F && spiritWire.Payload.Span.SequenceEqual(new byte[]{3,0,0,0}),
          "SP projection uses the actual post-cast state");
    var resolvedSpell=firstSpell.Hit!.Value;
    var skillDamage=ZoneMagicSkillCodec.EncodeDamage(8000,skillWire,7,1,resolvedSpell);
    var skillBytes=skillDamage.Payload.ToArray();
    Check(skillDamage.Opcode==0x2452 && skillBytes.Length==23 &&
          skillBytes.AsSpan(0,13).SequenceEqual(new byte[]{7,0,0x40,0x1F,1,0x70,0x17,1,0,1,0,1,0}) &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(skillBytes.AsSpan(13))==(uint)resolvedSpell.AppliedDamage &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(skillBytes.AsSpan(17))==(uint)resolvedSpell.Health.Hp &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(skillBytes.AsSpan(21))==1,
          "nine-byte header and fourteen-byte target project resolved damage");
    var missWire=ZoneMagicSkillCodec.EncodeDamage(8000,skillWire,8,2,new PlayerHitResult(0,new MapMobHealth(200,200),false){Missed=true});
    var killWire=ZoneMagicSkillCodec.EncodeDamage(8000,skillWire,9,3,new PlayerHitResult(20,new MapMobHealth(0,200),true));
    var blastWire=ZoneMagicSkillCodec.EncodeBlast(8000,6000,9);
    Check(missWire.Payload.Span[11]==4 && missWire.Payload.Span[12]==0 &&
          killWire.Payload.Span[11]==1 && killWire.Payload.Span[12]==1 &&
          blastWire.Opcode==0x2457 && blastWire.Payload.Span.SequenceEqual(new byte[]{9,0,0x40,0x1F,0x70,0x17}),
          "miss, lethal flag and blast use separate wire fields");
    var skillDamage2016=ZoneMagicSkillCodec.EncodeDamageNa2016(8000,skillWire,7,1,resolvedSpell);
    var bytes2016=skillDamage2016.Payload.Span;
    Check(skillDamage2016.Opcode==0x2452 && bytes2016.Length==19 &&
          bytes2016[..5].SequenceEqual(skillBytes.AsSpan(0,5)) &&
          bytes2016[5..].SequenceEqual(skillBytes.AsSpan(9)),
          "NA2016 uses five-byte header and the same fourteen-byte target");
    var skillMiss2016=ZoneMagicSkillCodec.EncodeDamageNa2016(8000,skillWire,8,2,new PlayerHitResult(0,new MapMobHealth(200,200),false){Missed=true});
    var skillKill2016=ZoneMagicSkillCodec.EncodeDamageNa2016(8000,skillWire,9,3,new PlayerHitResult(20,new MapMobHealth(0,200),true));
    Check(skillMiss2016.Payload.Span[7]==4 && skillMiss2016.Payload.Span[8]==0 &&
          skillKill2016.Payload.Span[7]==1 && skillKill2016.Payload.Span[8]==1,
          "NA2016 miss and death flags retain their target-relative offsets");
    var multiDamage=ZoneMagicSkillCodec.EncodeDamageNa2016(8000,7,new ZoneSkillDamageTarget[]{
        new(skillWire.TargetHandle,1,resolvedSpell),
        new(900,3,new PlayerHitResult(20,new MapMobHealth(0,200),true))});
    Check(multiDamage.Opcode==0x2452&&multiDamage.Payload.Length==33&&multiDamage.Payload.Span[4]==2&&
        multiDamage.Payload.Span.Slice(5,14).SequenceEqual(skillDamage2016.Payload.Span[5..])&&
        BinaryPrimitives.ReadUInt16LittleEndian(multiDamage.Payload.Span[19..])==900&&
        multiDamage.Payload.Span[22]==1&&BinaryPrimitives.ReadUInt16LittleEndian(multiDamage.Payload.Span[31..])==3,
        "native multi-target 2452 shares header and preserves per-target flags and HP order");
    bool duplicateTargetsRejected=false;
    try{_ = ZoneMagicSkillCodec.EncodeDamageNa2016(8000,7,new ZoneSkillDamageTarget[]{
        new(900,1,resolvedSpell),new(900,2,resolvedSpell)});}
    catch(InvalidDataException){duplicateTargetsRejected=true;}
    Check(duplicateTargetsRejected&&ZoneMagicSkillCodec.TryReadFieldRequest(new FiestaPacket(0x2441,
        new byte[]{0x70,0x17,0x34,0x12,0,0,0x78,0x56,0,0}),out var fieldRequest)&&
        fieldRequest==new ZoneFieldSkillRequest(6000,0x1234,0x5678)&&
        !ZoneMagicSkillCodec.TryReadFieldRequest(new FiestaPacket(0x2441,new byte[9]),out _),
        "native field cast decoder reads exact XY and rejects truncated requests; duplicate damage targets rejected");
    var fieldWire=new ZoneFieldSkillRequest(0x1770,0x12345678,0x89abcdef);
    var fieldOwnerStart=ZoneMagicSkillCodec.EncodeFieldStart(fieldWire,0xbeef);
    var fieldPeerStart=ZoneMagicSkillCodec.EncodePeerFieldStart(0x1f40,fieldWire,0xbeef);
    Check(fieldOwnerStart.Opcode==0x2450&&fieldOwnerStart.Payload.Span.SequenceEqual(
        new byte[]{0x70,0x17,0x78,0x56,0x34,0x12,0xef,0xcd,0xab,0x89,0xef,0xbe})&&
        fieldPeerStart.Opcode==0x2451&&fieldPeerStart.Payload.Span.SequenceEqual(
        new byte[]{0x40,0x1f,0x70,0x17,0x78,0x56,0x34,0x12,0xef,0xcd,0xab,0x89,0xef,0xbe}),
        "field starts preserve full unsigned XY and the same sequence for owner and peer");
    var emptyField=ZoneMagicSkillCodec.EncodeEmptyFieldDamageNa2016(8000,0xbeef);
    bool emptyObjectRejected=false;
    try{_ = ZoneMagicSkillCodec.EncodeDamageNa2016(8000,0xbeef,Array.Empty<ZoneSkillDamageTarget>());}
    catch(InvalidDataException){emptyObjectRejected=true;}
    Check(emptyField.Opcode==0x2452&&emptyField.Payload.Span.SequenceEqual(new byte[]{0xef,0xbe,0x40,0x1f,0})&&
        emptyObjectRejected,"native empty field result has a zero count without relaxing existing nonempty batch guard");
    Check(NativeFieldSkillRange.Resolve(0,0)==62&&NativeFieldSkillRange.Resolve(100,20)==212&&
        NativeFieldSkillRange.Resolve(500,25)==635&&NativeFieldSkillRange.Resolve(100,null)==null&&
        NativeFieldSkillRange.Resolve(100,-1)==null&&NativeFieldSkillRange.Resolve(1_000_000,0)==null,
        "field reach uses caster body, minimum margin, capped tolerance and rejects unknown or invalid inputs");
    // Synthetic single-step field fixture based on real class/weapon coefficients.
    // No production catalogue admission or client transport is enabled.
    var fieldRoot=Path.Combine(root,"field-lifecycle");
    Directory.CreateDirectory(fieldRoot);
    byte[] fieldBitmap=new byte[8+16*64];
    BinaryPrimitives.WriteInt32LittleEndian(fieldBitmap,16);
    BinaryPrimitives.WriteInt32LittleEndian(fieldBitmap.AsSpan(4),64);
    string fieldMove=Path.Combine(fieldRoot,"F.shbd"),fieldAttack=Path.Combine(fieldRoot,"F.shab");
    File.WriteAllBytes(fieldMove,fieldBitmap);File.WriteAllBytes(fieldAttack,fieldBitmap);
    var fieldNav=EmuZoneBlockNavigation.Load(1,fieldMove,fieldAttack);
    var fieldWorld=SpellWorld(targetHp:500,fieldNavigation:fieldNav);
    var fieldStore=new JsonCombatCharacterStore(fieldRoot);
    var fieldRoster=new AccountCharacterRoster(fieldRoot,fieldWorld,fieldStore,xpBands,
        classStats:classCatalog,combatSkills:combatSkillCatalog);
    var fieldStats=classCatalog.Find(16,1)!;
    if(fieldRoster.Create(993,1,0,993,"FieldMage",1,new(10,10),fieldStats.MaxHp,mageAppearance,mageKit)!=Outcome.Ok)
        throw new InvalidDataException("Field fixture creation");
    fieldStore.Save(fieldStore.Load(993)! with {Spirit=new CharacterSpirit(46,46)});
    if(fieldRoster.Connect(993,1,0,993,out var fieldRouteValue)!=Outcome.Ok||fieldRouteValue is null)
        throw new InvalidDataException("Field fixture connection");
    var fieldRoute=fieldRouteValue.Value;
    var fieldSkill=combatSkillCatalog.Find(6000)! with {FirstTarget=SkillTargetKind.Spot,
        LastTarget=SkillTargetKind.Enemy,Area=80,TargetNumber=2,CastTimeMs=200,
        HitTimeMs=500,SwingTimeMs=300,CooldownMs=1000,GroupCooldownMs=1000,IsMovingSkill=false};
    int fieldSp=fieldWorld.Capture(fieldRoute).Spirit!.Value.Current;
    var fieldPower=new MagicWeaponPower(20,20);
    var fieldCenter=new PursuitPoint(60,60);
    PlayerAttackAttempt FieldCast(int now,PursuitPoint center,int? body=50,bool moving=false)=>
        fieldWorld.CastMagic(fieldRoute,0,now,fieldSkill,fieldStats,fieldPower,moving,
            fieldCenter:center,casterBodySize:body);
    Check(FieldCast(0,fieldCenter,null).Outcome==Outcome.Invalid&&
        FieldCast(0,fieldCenter,moving:true).Outcome==Outcome.Cooldown&&
        fieldWorld.CastMagic(fieldRoute,1,0,fieldSkill,fieldStats,fieldPower).Outcome==Outcome.Invalid&&
        fieldWorld.Capture(fieldRoute).Spirit!.Value.Current==fieldSp,
        "field admission needs known caster size and correct intent; moving cast rejected");
    Check(FieldCast(0,fieldCenter) is {Outcome:Outcome.Ok,SkillLaunched:false,FieldHits:null}&&
        fieldWorld.CancelMagic(fieldRoute)&&fieldWorld.Capture(fieldRoute).Spirit!.Value.Current==fieldSp&&
        FieldCast(0,fieldCenter).Outcome==Outcome.Ok,
        "cancel before field launch spends neither SP nor cooldown");
    Check(fieldWorld.CompleteMagic(fieldRoute,4)==null&&
        fieldWorld.CompleteMagic(fieldRoute,5) is {Outcome:Outcome.Ok,SkillLaunched:true,FieldHits:null}&&
        !fieldWorld.CancelMagic(fieldRoute)&&fieldWorld.Capture(fieldRoute).Spirit!.Value.Current==fieldSp&&
        fieldWorld.Health(1,1).Hp==500,
        "field cast time plus shift reserves swing and cooldown but not HP or SP");
    var fieldImpact=fieldWorld.CompleteMagic(fieldRoute,8);
    Check(fieldImpact is {Outcome:Outcome.Ok,Hit:null,FieldHits:{Count:2}}&&
        fieldImpact.Value.FieldHits!.Select(h=>h.MobId).SequenceEqual(new[]{1,2})&&
        fieldImpact.Value.FieldHits!.All(h=>h.Hit.AppliedDamage>0&&h.Hit.HpOrder==1)&&
        fieldWorld.Health(1,3).Hp==500&&fieldWorld.Capture(fieldRoute).Spirit!.Value.Current==fieldSp-fieldSkill.Sp,
        "one field impact hits two distinct targets, pays SP once, leaves outside mob unchanged");
    Check(fieldImpact is {Observation:{} observation}&&observation.SpCost==fieldSkill.Sp&&
        observation.Selected==2&&observation.InRadius==2&&observation.Eligible==2,
        "field observation uses committed SP debit and the original selection counts");
    Check(FieldCast(9,fieldCenter).Outcome==Outcome.Cooldown&&
        fieldWorld.CompleteMagic(fieldRoute,9) is {Outcome:Outcome.Missing}&&
        fieldWorld.Capture(fieldRoute).Spirit!.Value.Current==fieldSp-fieldSkill.Sp,
        "field cooldown and completion replay cannot spend twice");
    Check(FieldCast(15,new(220,100)).Outcome==Outcome.Ok&&
        fieldWorld.CompleteMagic(fieldRoute,20) is {Outcome:Outcome.Ok,SkillLaunched:true}&&
        fieldWorld.CompleteMagic(fieldRoute,23) is {Outcome:Outcome.Ok,Hit:null,FieldHits:{Count:0}}&&
        fieldWorld.Capture(fieldRoute).Spirit!.Value.Current==fieldSp-2*fieldSkill.Sp,
        "empty field is a successful impact and pays SP exactly once");
    // Multitarget peer results must not assume the first target is visible,
    // or that every target is a player. Preserve raw HP order, including wrap.
    var fieldBatch=ZoneMagicSkillCodec.EncodeDamageNa2016(8000,0xbeef,new[]{
        new ZoneSkillDamageTarget(11,7,new PlayerHitResult(3,new MapMobHealth(97,100),false)),
        new ZoneSkillDamageTarget(12,0,new PlayerHitResult(4,new MapMobHealth(96,100),false)),
        new ZoneSkillDamageTarget(13,9,new PlayerHitResult(5,new MapMobHealth(95,100),false))});
    var peerFieldBatch=ZoneMagicSkillCodec.ProjectPeerDamageNa2016(fieldBatch,8000,h=>h!=11);
    Check(peerFieldBatch is {} peerField&&peerField.Payload.Length==33&&peerField.Payload.Span[4]==2&&
        peerField.Payload.Span[5..].SequenceEqual(fieldBatch.Payload.Span[19..]),
        "observer retains later known monster records and original HP order when first is unknown");
    Check(ZoneMagicSkillCodec.ProjectPeerDamageNa2016(fieldBatch,8000,_=>false) is null&&
        ZoneMagicSkillCodec.ProjectPeerDamageNa2016(emptyField,8000,_=>false) is {} peerEmpty&&
        peerEmpty.Payload.Span.SequenceEqual(emptyField.Payload.Span),
        "only a genuine native empty result is forwarded without known targets");
    var malformedField=fieldBatch.Payload.ToArray();malformedField[4]=2;
    var duplicateField=fieldBatch.Payload.ToArray();
    BinaryPrimitives.WriteUInt16LittleEndian(duplicateField.AsSpan(19),11);
    Check(ZoneMagicSkillCodec.ProjectPeerDamageNa2016(new FiestaPacket(0x2452,malformedField),8000,_=>true) is null&&
        ZoneMagicSkillCodec.ProjectPeerDamageNa2016(new FiestaPacket(0x2452,duplicateField),8000,_=>true) is null&&
        ZoneMagicSkillCodec.ProjectPeerDamageNa2016(fieldBatch,8001,_=>true) is null,
        "observer rejects inconsistent count, duplicate handle and wrong source");
    Check(ZoneMagicSkillCodec.ProjectPeerDamageNa2016(fieldBatch,8000,_=>true) is {} unfilteredField&&
        unfilteredField.Payload.Span.SequenceEqual(fieldBatch.Payload.Span),
        "fully visible multicible result stays byte identical");
    var skillAck=ZoneMagicSkillCodec.EncodeCastSuccess();
    var skillFailure=ZoneMagicSkillCodec.EncodeCastFailure(0xFC6);
    Check(skillAck.Opcode==0x2435 && skillAck.Payload.IsEmpty &&
          skillFailure.Opcode==0x2434 && skillFailure.Payload.Span.SequenceEqual(new byte[]{0xC6,0x0F}),
          "cast success is empty and cast failure carries the reference ushort error");
    Check(spellRoster.CastOwnedSkill(920,1,spellRoute,6000,1,9).Outcome==Outcome.Cooldown &&
          spellRoster.CaptureOwned(920,1,spellRoute)!.Value.Spirit!.Value.Current==3,
          "own cooldown exceeds animation and blocks duplicate cast");
    Check(spellRoster.Transfer(920,1,spellRoute,2,new(10,0),out var spellNext)==Outcome.Ok &&
          spellRoster.CastOwnedSkill(920,1,spellNext!.Value,6000,1,9).Outcome==Outcome.Cooldown &&
          spellRoster.Disconnect(920,1,spellNext!.Value)==Outcome.Ok &&
          spellStore.Load(92)!.SkillCooldowns is {Count:2}, "map transfer preserves and saves skill/group cooldowns");
    var spellRestartWorld=SpellWorld();
    var spellRestart=new AccountCharacterRoster(spellRoot,spellRestartWorld,spellStore,xpBands,
        classStats:classCatalog,combatSkills:combatSkillCatalog);
    Check(spellRestart.Connect(920,1,0,94,out var spellReload)==Outcome.Ok &&
          spellRestart.CastOwnedSkill(920,1,spellReload!.Value,6000,1,0).Outcome==Outcome.Cooldown,
          "reconnection cannot reset cooldown");
    var secondStart=spellRestart.CastOwnedSkill(920,1,spellReload!.Value,6000,1,18);
    var secondLaunch=spellRestart.CompleteOwnedSkill(920,1,spellReload!.Value,21);
    var secondSpell=spellRestart.CompleteOwnedSkill(920,1,spellReload!.Value,22)!.Value;
    Check(secondStart.Outcome==Outcome.Ok && secondLaunch is {SkillLaunched:true} && secondSpell.Outcome==Outcome.Ok &&
          spellRestart.CaptureOwned(920,1,spellReload!.Value)!.Value.Spirit!.Value.Current==0 &&
          spellRestart.CastOwnedSkill(920,1,spellReload!.Value,6000,1,36).Outcome==Outcome.Invalid &&
          spellRestart.Disconnect(920,1,spellReload!.Value)==Outcome.Ok &&
          spellStore.Load(92)!.Spirit is {Current:0}, "second cast uses remaining SP; insufficient SP is not refilled");

    // Editable copy of the original table: give only this fixture a 1000ms cast.
    // The production NA2016 files and previously validated instantaneous spell stay unchanged.
    var castParser=new ShnDataProvider(new ShnCrypto(),NullLogger<ShnDataProvider>.Instance);
    async Task<TableEntry> CastTable(string name) =>
        (await castParser.ReadAsync(Path.Combine(fixtureDirectory,name+".shn"))).Single();
    // The pinned SHN uses advanced classes. Verify the real matrix separately,
    // then change only UseClass in memory for the available base cleric fixture.
    var partyRanks=combatSkillCatalog.Definitions.Where(s=>s.IsPartyArea).ToArray();
    var partyHeal=partyRanks.OrderBy(s=>s.DemandLevel).First(s=>s.HealAmount>0&&s.Effects.Count==0);
    Check(partyRanks.Any(s=>s.FirstTarget==SkillTargetKind.Me)&&partyRanks.Any(s=>s.FirstTarget==SkillTargetKind.Party)&&
        partyRanks.All(s=>s.AreaRadius==350&&s.TargetNumber==5&&s.AllowsSupportTarget(true)&&!s.AllowsSupportTarget(false))&&
        !combatSkillCatalog.CanUse(partyHeal,6,partyHeal.DemandLevel)&&combatSkillCatalog.CanUse(partyHeal,8,partyHeal.DemandLevel),
        "original party areas preserve both centers, native radius, target cap and class matrix");
    var partyActive=await CastTable("ActiveSkill");
    partyActive.Rows.Single(row=>Convert.ToInt32(row["ID"])==partyHeal.Id)["UseClass"]=directHeal.UseClass;
    var partyCatalog=CombatSkillCatalog.FromTables(defaults,partyActive,await CastTable("ActiveSkillInfoServer"),
        await CastTable("View/ActiveSkillView"),await CastTable("UseClassTypeInfo"),await CastTable("ItemInfo"),iceStates);
    var areaWorld=new CatalogCombatWorld(id=>new CatalogCombatMap(id,64,mobs,weapons,new ToggleNavigation(),(_,_,_)=>true,
        _=>new PlayerAttackRules(50,5,1000),_=>new PhysicalAttackProfile(1,1,1,2),_=>new PhysicalDefenseProfile(1,2,2),
        (_,attack)=>new MobRuntimeRules(1,attack.Range,new(3,10,5),new(2,5),1),0,mobSkillStatusRoll:()=>0,allowFriendlyPeers:true));
    areaWorld.Register(1);
    areaWorld.ConfigureTbCurses(iceStates,await AbnormalStateSavePolicies.LoadAsync(fixtureDirectory));
    var partyRoot=Path.Combine(root,"party-area");
    var partyStore=new JsonCombatCharacterStore(partyRoot);
    var partyRoster=new AccountCharacterRoster(partyRoot,areaWorld,partyStore,xpBands,classStats:classCatalog,
        combatSkills:partyCatalog,parameterItems:itemCatalog);
    if(partyRoster.Create(9033,1,0,9033,"AreaCleric",1,new(10,0),supportStats.MaxHp,basicAppearance with {Class=6},clericKit)!=Outcome.Ok||
        partyRoster.Create(9034,1,0,9034,"AreaPeer",1,new(10,0),supportTargetStats.MaxHp,basicAppearance,fighterKit)!=Outcome.Ok)
        throw new InvalidDataException("Party area fixture setup failed");
    byte areaLevel=checked((byte)partyHeal.DemandLevel);
    var areaStats=classCatalog.Find(6,areaLevel)!;
    partyStore.Save(partyStore.Load(9033)! with {Level=areaLevel,Experience=xpBands.At(areaLevel).PreviousExperience,
        LearnedSkills=new[]{partyHeal.Id},Hp=1,MaxHp=areaStats.MaxHp,Spirit=new CharacterSpirit(areaStats.MaxSp,areaStats.MaxSp)});
    partyStore.Save(partyStore.Load(9034)! with {Hp=1});
    if(partyRoster.Connect(9033,1,0,9033,out var areaEntry)!=Outcome.Ok||
        partyRoster.Connect(9034,1,0,9034,out var areaOther)!=Outcome.Ok)throw new InvalidDataException("Party area routes");
    var areaCaster=areaEntry!.Value;var areaPeer=areaOther!.Value;
    int areaSp=areaWorld.Capture(areaCaster).Spirit!.Value.Current;
    Check(partyRoster.CastOwnedSkill(9033,1,areaCaster,partyHeal.Id,0,1000,supportTarget:areaPeer,sightRadius:1000).Outcome==Outcome.Invalid&&
        areaWorld.Capture(areaCaster).Spirit!.Value.Current==areaSp,"ungrouped party cast rejects unrelated peer before charging SP");
    var areaCast=partyRoster.CastOwnedSkill(9033,1,areaCaster,partyHeal.Id,0,1000,supportTarget:areaCaster,sightRadius:1000);
    for(int tick=1001;tick<=1600&&areaCast.Outcome==Outcome.Ok&&areaCast.Hit is null;tick++)
        if(partyRoster.CompleteOwnedSkill(9033,1,areaCaster,tick) is {} nextArea)areaCast=nextArea;
    Check(areaCast.Hit is {IsHealing:true} areaHit&&areaHit.SupportTarget==areaCaster.Identity&&areaHit.RecoveredHp>0&&
        areaWorld.Capture(areaCaster).State.Hp==1+areaHit.RecoveredHp&&areaWorld.Capture(areaPeer).State.Hp==1&&
        areaWorld.Capture(areaCaster).Spirit!.Value.Current==areaSp-partyHeal.Sp&&
        partyRoster.Disconnect(9033,1,areaCaster)==Outcome.Ok&&partyRoster.Disconnect(9034,1,areaPeer)==Outcome.Ok,
        "ungrouped party area heals only the caster and pays once despite a wounded overlapping peer");

    var timedActive=await CastTable("ActiveSkill");
    timedActive.Rows.Single(row=>Convert.ToInt32(row["ID"])==6000)["CastTime"]=1000u;
    var timedRow=timedActive.Rows.Single(row=>Convert.ToInt32(row["ID"])==6000);
    timedRow["SPRate"]=125;
    timedRow["HPRate"]=100;
    timedRow["HP"]=2;
    var timedCatalog=CombatSkillCatalog.FromTables(defaults,timedActive,await CastTable("ActiveSkillInfoServer"),
        await CastTable("View/ActiveSkillView"),await CastTable("UseClassTypeInfo"),await CastTable("ItemInfo"));
    var timedWorld=SpellWorld(movementEnabled:true);
    var timedRoot=Path.Combine(root,"timed-cast");
    var timedStore=new JsonCombatCharacterStore(timedRoot);
    var timedRoster=new AccountCharacterRoster(timedRoot,timedWorld,timedStore,xpBands,
        classStats:classCatalog,combatSkills:timedCatalog);
    Check(timedCatalog.Find(6000)?.CastTimeMs==1000 &&
        timedRoster.Create(931,1,0,95,"TimedMage",1,new(10,0),42,mageAppearance,mageKit)==Outcome.Ok &&
        timedRoster.Connect(931,1,0,95,out var timedEntry)==Outcome.Ok,
        "edited source cast time is loaded without recompiling the gameplay rule");
    var timedRoute=timedWorld.RouteOf(95)!.Value;
    var timedInitial=timedRoster.CaptureOwned(931,1,timedRoute)!.Value;
    int timedSp=timedInitial.Spirit!.Value.Current;
    int timedHp=timedInitial.State.Hp;
    Check(timedRoster.CastOwnedSkill(931,1,timedRoute,6000,1,0,moving:true).Outcome==Outcome.Cooldown &&
        timedRoster.CastOwnedSkill(931,1,timedRoute,6000,1,0) is {Outcome:Outcome.Ok,Hit:null} &&
        timedWorld.Health(1,1).Hp==200 && timedRoster.CompleteOwnedSkill(931,1,timedRoute,9)==null,
        "nonzero cast cannot start while moving and does not hit before its deadline");
    Check(timedRoster.CancelOwnedSkill(931,1,timedRoute) &&
        timedRoster.CompleteOwnedSkill(931,1,timedRoute,10)?.Outcome==Outcome.Missing &&
        timedWorld.Health(1,1).Hp==200 &&
        timedRoster.CaptureOwned(931,1,timedRoute)!.Value.Spirit!.Value.Current==timedSp,
        "aborted incantation does not apply damage or consume SP");
    Check(timedRoster.CastOwnedSkill(931,1,timedRoute,6000,1,10) is {Outcome:Outcome.Ok,Hit:null},
        "cast can restart after cancellation without a new cooldown");
    timedWorld.Tick(11);
    Check(timedRoster.MoveOwned(931,1,timedRoute,new(11,0))==Outcome.Ok &&
        timedRoster.CompleteOwnedSkill(931,1,timedRoute,11)?.Outcome==Outcome.Missing &&
        timedWorld.Health(1,1).Hp==200 &&
        timedRoster.CaptureOwned(931,1,timedRoute)!.Value.Spirit!.Value.Current==timedSp,
        "an accepted movement step cancels the cast without damage or SP cost");
    Check(timedRoster.CastOwnedSkill(931,1,timedRoute,6000,1,11) is {Outcome:Outcome.Ok,Hit:null} &&
        timedRoster.CompleteOwnedSkill(931,1,timedRoute,20)==null &&
        timedRoster.CompleteOwnedSkill(931,1,timedRoute,21)==null &&
        timedRoster.CompleteOwnedSkill(931,1,timedRoute,24) is {SkillLaunched:true,Hit:null} &&
        timedRoster.CaptureOwned(931,1,timedRoute)!.Value.Spirit!.Value.Current==timedSp &&
        timedRoster.CompleteOwnedSkill(931,1,timedRoute,25) is {Outcome:Outcome.Ok,Hit:{AppliedDamage:>0}} &&
        timedRoster.CaptureOwned(931,1,timedRoute)!.Value.Spirit!.Value.Current==timedSp-3-timedInitial.Spirit.Value.Maximum*125/1000 &&
        timedWorld.Capture(timedRoute).State.Hp==timedHp-2-timedInitial.State.MaxHp*100/1000 &&
        timedRoster.CompleteOwnedSkill(931,1,timedRoute,25)?.Outcome==Outcome.Missing &&
        timedRoster.CastOwnedSkill(931,1,timedRoute,6000,1,26).Outcome==Outcome.Cooldown,
        "cast, shift, launch cooldown and impact SP are distinct and resolve once");
    // Unmodified NA2016 Magic Missile: even a zero CastTime skill can have
    // an interruptible three-tick preparation. Verify both sides of launch.
    var shiftWorld=SpellWorld(movementEnabled:true);
    var shiftRoot=Path.Combine(root,"native-shift");
    var shiftRoster=new AccountCharacterRoster(shiftRoot,shiftWorld,new JsonCombatCharacterStore(shiftRoot),xpBands,
        classStats:classCatalog,combatSkills:combatSkillCatalog);
    Check(combatSkillCatalog.Find(6000) is {CastTimeMs:0,IsMovingSkill:false,HitTimeMs:333} &&
        shiftRoster.Create(934,1,0,98,"ShiftMage",1,new(10,0),42,mageAppearance,mageKit)==Outcome.Ok &&
        shiftRoster.Connect(934,1,0,98,out _)==Outcome.Ok,"unmodified NA2016 zero-cast nonmoving skill fixture");
    var shiftRoute=shiftWorld.RouteOf(98)!.Value;
    int shiftSp=shiftRoster.CaptureOwned(934,1,shiftRoute)!.Value.Spirit!.Value.Current;
    Check(shiftRoster.CastOwnedSkill(934,1,shiftRoute,6000,1,0) is {Outcome:Outcome.Ok,SkillLaunched:false,Hit:null} &&
        shiftRoster.CompleteOwnedSkill(934,1,shiftRoute,1)==null,
        "zero-cast Magic Missile has an interruptible preparation before launch");
    shiftWorld.Tick(2);
    Check(shiftRoster.MoveOwned(934,1,shiftRoute,new(11,0))==Outcome.Ok &&
        shiftRoster.CompleteOwnedSkill(934,1,shiftRoute,3)?.Outcome==Outcome.Missing &&
        shiftWorld.Health(1,1).Hp==200 &&
        shiftRoster.CaptureOwned(934,1,shiftRoute)!.Value.Spirit!.Value.Current==shiftSp,
        "movement before native zero-cast launch cancels shift, damage and SP");
    Check(shiftRoster.CastOwnedSkill(934,1,shiftRoute,6000,1,3) is {Outcome:Outcome.Ok,Hit:null} &&
        shiftRoster.CompleteOwnedSkill(934,1,shiftRoute,5)==null &&
        shiftRoster.CompleteOwnedSkill(934,1,shiftRoute,6) is {SkillLaunched:true,Hit:null} &&
        shiftWorld.Health(1,1).Hp==200 && !shiftRoster.CancelOwnedSkill(934,1,shiftRoute),
        "native shift launches only at deadline and cannot be recalled after launch");
    shiftWorld.Tick(7);
    Check(shiftRoster.MoveOwned(934,1,shiftRoute,new(12,0))==Outcome.Ok &&
        shiftRoster.CompleteOwnedSkill(934,1,shiftRoute,7) is {Outcome:Outcome.Ok,Hit:{AppliedDamage:>0}} &&
        shiftRoster.CaptureOwned(934,1,shiftRoute)!.Value.Spirit!.Value.Current==shiftSp-3 &&
        shiftRoster.CompleteOwnedSkill(934,1,shiftRoute,7)?.Outcome==Outcome.Missing &&
        shiftRoster.CastOwnedSkill(934,1,shiftRoute,6000,1,8).Outcome==Outcome.Cooldown,
        "movement after original Magic Missile launch preserves impact, SP and cooldown");
    // The original moving flag removes the three-tick shift, not a positive cast time.
    var movingActive=await CastTable("ActiveSkill");
    movingActive.Rows.Single(row=>Convert.ToInt32(row["ID"])==6000)["IsMovingSkill"]=1u;
    var movingCatalog=CombatSkillCatalog.FromTables(defaults,movingActive,await CastTable("ActiveSkillInfoServer"),
        await CastTable("View/ActiveSkillView"),await CastTable("UseClassTypeInfo"),await CastTable("ItemInfo"));
    var movingWorld=SpellWorld(movementEnabled:true);
    var movingRoot=Path.Combine(root,"moving-skill");
    var movingRoster=new AccountCharacterRoster(movingRoot,movingWorld,new JsonCombatCharacterStore(movingRoot),xpBands,
        classStats:classCatalog,combatSkills:movingCatalog);
    Check(movingCatalog.Find(6000) is {CastTimeMs:0,IsMovingSkill:true} &&
        movingRoster.Create(933,1,0,97,"MovingMage",1,new(10,0),42,mageAppearance,mageKit)==Outcome.Ok &&
        movingRoster.Connect(933,1,0,97,out _)==Outcome.Ok,"moving flag read from editable skill data");
    var movingRoute=movingWorld.RouteOf(97)!.Value;
    int movingSp=movingRoster.CaptureOwned(933,1,movingRoute)!.Value.Spirit!.Value.Current;
    Check(movingRoster.CastOwnedSkill(933,1,movingRoute,6000,1,0,moving:true) is {Outcome:Outcome.Ok,SkillLaunched:true,Hit:null} &&
        movingWorld.Health(1,1).Hp==200 && movingRoster.CompleteOwnedSkill(933,1,movingRoute,0)==null &&
        !movingRoster.CancelOwnedSkill(933,1,movingRoute),"moving instant skill launches without shift and cannot be recalled");
    movingWorld.Tick(1);
    Check(movingRoster.MoveOwned(933,1,movingRoute,new(11,0))==Outcome.Ok &&
        movingRoster.CompleteOwnedSkill(933,1,movingRoute,1) is {Outcome:Outcome.Ok,Hit:{AppliedDamage:>0}} &&
        movingRoster.CaptureOwned(933,1,movingRoute)!.Value.Spirit!.Value.Current==movingSp-3 &&
        movingRoster.CompleteOwnedSkill(933,1,movingRoute,1)?.Outcome==Outcome.Missing,
        "real movement after launch preserves the committed impact and spends SP once");
    var aiming=combatSkillCatalog.Find(4000);
    var powerShot=combatSkillCatalog.Find(4020);
    var archerKit=starterCatalog.Find(11) ?? throw new Exception("Missing original Archer kit");
    Check(aiming is {IndexName:"AimingShot01",IsPhysical:true,DemandLevel:3,CastTimeMs:100,IsMovingSkill:false,
        Sp:5,Range:450,CooldownMs:7000,Minimum:126,Maximum:144,HitRate:905,SwingTimeMs:533,HitTimeMs:233} &&
        powerShot is {IndexName:"PowerShot01",IsPhysical:true,DemandLevel:5,CastTimeMs:100,Minimum:207,Maximum:237} &&
        combatSkillCatalog.Find(4060)?.Effects.Single().DamagePerTick>0 && combatSkillCatalog.Find(4120)?.Effects.Single().DamagePerTick>0,
        "original archer direct-strike rows retained; stateful shots are not converted to plain damage");
    Check(archerKit.WeaponId==1250 && !archerKit.SkillIds.Contains((ushort)4000) &&
        combatSkillCatalog.CanUse(aiming!,11,3) && !combatSkillCatalog.CanUse(aiming!,11,2) &&
        !combatSkillCatalog.CanUse(aiming!,16,3) && combatSkillCatalog.PhysicalWeapon(1250) is {Maximum:>0},
        "real archer bow and class/level gates; new characters are not granted learned skills");
    var bone=combatSkillCatalog.Find(4120);
    var topBleed=AbnormalEffectProfile.Resolve(iceStates,"StaBoneArrow",17,1000);
    Check(bone is {IndexName:"BoneArrow01",DemandLevel:15,IsPhysical:true,IsMovingSkill:true,Sp:24,
        Range:450,CooldownMs:15000,Effects:[{StateId:205,StateIndex:55,SubDispelIndex:4,DamagePerTick:11,
        IntervalTenths:10,DurationTenths:250,TriggerPermille:1000}]}&&
        topBleed is {DamagePerTick:802,DurationTenths:300}&&combatSkillCatalog.Find(4121) is not null&&
        !combatSkillCatalog.CanUse(bone,11,14)&&combatSkillCatalog.CanUse(bone,11,15)&&
        !archerKit.SkillIds.Contains((ushort)4120),
        "original BoneArrow base class rank and later state data, with level/ownership gates preserved");
    var pury=combatSkillCatalog.Find(4060);
    Check(pury is {IndexName:"PuryImpact01",DemandLevel:11,IsPhysical:true,IsMovingSkill:true,Sp:17,
        Range:450,CooldownMs:15000,Effects:[{StateId:201,StateIndex:51,SubDispelIndex:4,DamagePerTick:8,
        IntervalTenths:10,DurationTenths:200,TriggerPermille:1000}]}&&
        combatSkillCatalog.CanUse(pury,11,11)&&!combatSkillCatalog.CanUse(pury,11,10)&&
        !archerKit.SkillIds.Contains((ushort)4060)&&
        AbnormalEffectProfile.Resolve(iceStates,"StaPoisonShot",1,1000) is {Definition.KeepTimePower:1}&&
        AbnormalEffectProfile.Resolve(iceStates,"StaPuryImpactStun",17,1000) is {DamagePerTick:685,DurationTenths:300},
        "native base archer poison is PuryImpact, not the advanced PoisonShot internal family");
    var red1=combatSkillCatalog.Find(40);
    var red2=combatSkillCatalog.Find(41);
    Check(red1 is {IndexName:"RedSlash01",IsPhysical:true,DemandLevel:7,Range:0,Sp:11,
        Minimum:29,Maximum:35,CooldownMs:15000,Effects:[{StateId:1,StateIndex:1,
        SubDispelIndex:4,Strength:1,DurationTenths:200}]}&&red1.Effects[0].Argument(73)==8&&
        red2 is {IndexName:"RedSlash02",DemandLevel:17,PrerequisiteName:"RedSlash01",Effects:[{Strength:2}]}&&
        red2.Effects[0].Argument(73)==17&&
        combatSkillCatalog.Find(42) is not null&&!combatSkillCatalog.CanUse(red1,1,6)&&
        combatSkillCatalog.CanUse(red1,1,7)&&!combatSkillCatalog.CanUse(red1,16,7)&&
        combatSkillCatalog.CanUseWeapon(red1,250),
        "native ordinary Fatal Slash ranks preserve zero range, state, weapon and class gates");
    var genericArmour=new AbnormalStateEngine();
    var effect1=red1!.Effects.Single();var effect2=red2!.Effects.Single();
    var armourCaster=new TargetIdentity(771,1);
    Check(genericArmour.TryApply(effect1,armourCaster,10)&&genericArmour.Sum(73,10)==8&&
        genericArmour.TryApply(effect2,armourCaster,20)&&genericArmour.Sum(73,20)==17&&
        !genericArmour.TryApply(effect1,armourCaster,21)&&genericArmour.TryApply(effect2,armourCaster,22)&&
        genericArmour.At(22).Single().ExpiresAt==222&&genericArmour.Sum(73,222)==0,
        "generic AC break rejects weaker refresh and expires exactly");
    Check(AbnormalEffectProfile.NativeDefaultDuration(59000)==599&&
        AbnormalEffectProfile.NativeDefaultDuration(59002)==600&&
        AbnormalEffectProfile.NativeDefaultDuration(301000)==3010&&
        AbnormalEffectProfile.Duration(59000)==590,
        "native default duration rounds before the 60-second threshold; explicit duration stays distinct");
    // Synthetic duplicate flag and short rank-one duration; promotion resolves
    // the real rank-two row through the original SHN catalogue.
    var duplicateFixture=effect1 with {Definition=effect1.Definition with {Duplicate=2},
        SubState=effect1.SubState with {KeepTimeMs=1000}};
    var duplicateEngine=new AbnormalStateEngine();
    Check(duplicateEngine.TryApply(duplicateFixture,armourCaster,10,nativeDefaultDuration:true)&&
        duplicateEngine.At(10).Single().ExpiresAt==29&&
        duplicateEngine.TryApply(duplicateFixture,armourCaster,11,nativeDefaultDuration:true)&&
        duplicateEngine.At(11).Single().Strength==2&&
        duplicateEngine.At(11).Single().ExpiresAt==220&&duplicateEngine.At(219).Count==1&&
        duplicateEngine.At(220).Count==0,
        "native default duration is calculated after duplicate promotion, not from the incoming row");
    var armourInfo=Info(0,"ArmourFixture",100000);armourInfo["Level"]=7u;armourInfo["AbsoluteSize"]=1000u;
    var armourServer=Server(0,"ArmourFixture",5,120,0);armourServer["ResIndex"]="FixtureResistance";
    var armourMobs=MobCatalog.FromTables(Make("MobInfo",[..ic,"AbsoluteSize"],armourInfo),
        Table("MobInfoServer",[Text(),..sc.Select(Num),Col("ResIndex",9,32)],armourServer),resistanceProfiles);
    var armourWeapons=MobWeaponCatalog.FromTable(Table("MobWeapon",cols,Attack(0,"ArmourFixture")),armourMobs);
    var armourDraws=new Queue<int>(new[]{0,999});
    CatalogCombatMap? armourMap=null;
    var armourWorld=new CatalogCombatWorld(id=>{
        var m=new CatalogCombatMap(id,64,armourMobs,armourWeapons,new ToggleNavigation(),(_,_,_)=>true,
            _=>new PlayerAttackRules(50,5,1000),_=>new(7,100,300,300),_=>new(7,5,120),
            (_,attack)=>new MobRuntimeRules(1,attack.Range,new(3,10,5),new(2,5),1),500,
            physicalRoll:()=>0,mobSkillStatusRoll:()=>armourDraws.Dequeue());
        m.Spawn(1,"ArmourFixture",new(0,0));armourMap=m;return m;
    });
    armourWorld.Register(1);
    var armourRoot=Path.Combine(root,"fatal-slash");
    var armourStore=new JsonCombatCharacterStore(armourRoot);
    var armourRoster=new AccountCharacterRoster(armourRoot,armourWorld,armourStore,xpBands,
        classStats:classCatalog,combatSkills:combatSkillCatalog);
    var armourStats=classCatalog.Find(1,7)??throw new InvalidDataException("Missing level 7 fighter");
    var armourKit=fighterKit??throw new InvalidDataException("Missing fighter kit");
    if(armourRoster.Create(987,1,0,307,"SlashFighter",1,new(80,0),armourStats.MaxHp,basicAppearance,armourKit)!=Outcome.Ok||
        armourRoster.Create(988,1,0,308,"SlashObserver",1,new(10,0),armourStats.MaxHp,basicAppearance,armourKit)!=Outcome.Ok)
        throw new InvalidDataException("Missing Fatal Slash characters");
    var armourScroll=itemCatalog.FindByIndex("RedSlash01")??throw new InvalidDataException("Missing Fatal Slash scroll");
    var armourSaved=armourStore.Load(307)!;
    armourStore.Save(armourSaved with {Level=7,Experience=xpBands.At(7).PreviousExperience,
        Hp=armourStats.MaxHp,MaxHp=armourStats.MaxHp,Spirit=new CharacterSpirit(armourStats.MaxSp,armourStats.MaxSp),
        Inventory=new CharacterInventory(armourSaved.Inventory!.Cells.Append(new CharacterItemCell(9,20,armourScroll.Id,1)).ToArray())});
    if(armourRoster.Connect(987,1,0,307,out var armourEntry)!=Outcome.Ok||armourEntry is null||
        armourRoster.Connect(988,1,0,308,out var armourObserverEntry)!=Outcome.Ok||armourObserverEntry is null)
        throw new InvalidDataException("Missing Fatal Slash routes");
    var armourRoute=armourEntry.Value;
    var armourObserverRoute=armourObserverEntry.Value;
    int armourSp=armourRoster.CaptureOwned(987,1,armourRoute)!.Value.Spirit!.Value.Current;
    var plainHit=armourRoster.AttackOwned(988,1,armourObserverRoute,1,0);
    Check(plainHit.Hit is {AppliedDamage:>0}&&
        armourRoster.CastOwnedSkill(987,1,armourRoute,40,1,0).Outcome==Outcome.Invalid&&
        armourRoster.LearnOwnedSkillScroll(987,1,armourRoute,20,itemCatalog,out var learnedSlash)==Outcome.Ok&&learnedSlash==40,
        "actual Fatal Slash scroll unlocks the ordinary fighter melee skill");
    var slashResult=armourRoster.CastOwnedSkill(987,1,armourRoute,40,1,1);
    int slashTick=1;
    for(int tick=2;tick<=15&&slashResult.Outcome==Outcome.Ok&&slashResult.Hit is null;tick++)
    {
        if(armourRoster.CompleteOwnedSkill(987,1,armourRoute,tick) is {} completion)slashResult=completion;
        slashTick=tick;
    }
    var slashVisible=armourRoster.CaptureOwnedVisibleMobs(988,1,armourObserverRoute,1000)!.Single();
    Check(slashResult is {Outcome:Outcome.Ok,Hit:{AppliedDamage:>0,SkillStatus:SkillStatusOutcome.Applied}}&&
        armourDraws.Count==0&&slashVisible.State(1) is {} slashState&&slashState.Argument(73)==8&&
        armourRoster.CaptureOwned(987,1,armourRoute)!.Value.Spirit!.Value.Current==armourSp-11,
        "native melee range and resistance-gated AC debuff resolve on the shared mob");
    int duringTick=Math.Max(slashTick+1,5);
    var boostedHit=armourRoster.AttackOwned(988,1,armourObserverRoute,1,duringTick);
    var restoredHit=armourRoster.AttackOwned(988,1,armourObserverRoute,1,(int)slashVisible.State(1)!.Value.ExpiresAt);
    Check(boostedHit.Hit is {} boosted&&plainHit.Hit is {} baseline&&boosted.AppliedDamage>baseline.AppliedDamage&&
        restoredHit.Hit?.AppliedDamage==baseline.AppliedDamage&&
        armourMap!.Definition(1).Armour==120&&
        armourRoster.CaptureOwnedVisibleMobs(988,1,armourObserverRoute,1000)!.Single().State(1) is null,
        "another player benefits from shared AC reduction until the exact deadline, not after");
    var slashWire=ZoneSightCodec.EncodeMobs(new[]{slashVisible},armourObserverRoute.Identity.Handle,_=>(ushort)99);
    Check(slashWire.Any(p=>p.Opcode==0x2427&&BinaryPrimitives.ReadInt32LittleEndian(p.Payload.Span[2..])==1)&&
        slashWire.Any(p=>p.Opcode==0x1C18&&BinaryPrimitives.ReadInt32LittleEndian(p.Payload.Span[2..])==1),
        "late sight projects the native RedSlash bit and brief state");
    // Exercise a different native action through the same skill and status path.
    var severSkill=combatSkillCatalog.FindByIndex("SeverBone01")??throw new InvalidDataException("Missing native Bone Slicer");
    var severWeapon=Attack(0,"ArmourFixture");
    severWeapon["AtkSpd"]=(ushort)1000;severWeapon["AtkDly"]=(ushort)800;
    severWeapon["HitTime"]=(ushort)300;severWeapon["MinWC"]=1u;severWeapon["MaxWC"]=2u;
    var severWeapons=MobWeaponCatalog.FromTable(Table("MobWeapon",cols,severWeapon),armourMobs);
    var severWorld=new CatalogCombatWorld(id=>{
        var m=new CatalogCombatMap(id,64,armourMobs,severWeapons,new ToggleNavigation(),(_,_,_)=>true,
            _=>new PlayerAttackRules(50,5,1000),_=>new(7,100,300,300),_=>new(7,5,120),
            (_,attack)=>new MobRuntimeRules(1,attack.Range,new(3,10,5),new(2,5),1),500,
            physicalRoll:()=>0,mobSkillStatusRoll:()=>999,useDataAttackTiming:true);
        m.Spawn(1,"ArmourFixture",new(0,0));return m;
    });
    severWorld.Register(1);
    var severRoot=Path.Combine(root,"sever-bone");
    var severStore=new JsonCombatCharacterStore(severRoot);
    var severRoster=new AccountCharacterRoster(severRoot,severWorld,severStore,xpBands,
        classStats:classCatalog,combatSkills:combatSkillCatalog);
    var severStats=classCatalog.Find(1,checked((byte)severSkill.DemandLevel))??throw new InvalidDataException("Missing Bone Slicer level");
    if(severRoster.Create(989,1,0,309,"SeverFighter",1,new(10,0),severStats.MaxHp,basicAppearance,armourKit)!=Outcome.Ok)
        throw new InvalidDataException("Missing Bone Slicer character");
    var severScroll=itemCatalog.FindByIndex(severSkill.IndexName)??throw new InvalidDataException("Missing Bone Slicer scroll");
    var severSaved=severStore.Load(309)!;
    severStore.Save(severSaved with {Level=(byte)severSkill.DemandLevel,Experience=xpBands.At(severSkill.DemandLevel).PreviousExperience,
        Hp=severStats.MaxHp,MaxHp=severStats.MaxHp,Spirit=new CharacterSpirit(severStats.MaxSp,severStats.MaxSp),
        Inventory=new CharacterInventory(severSaved.Inventory!.Cells.Append(new CharacterItemCell(9,20,severScroll.Id,1)).ToArray())});
    if(severRoster.Connect(989,1,0,309,out var severEntry)!=Outcome.Ok||severEntry is null)
        throw new InvalidDataException("Missing Bone Slicer route");
    var severRoute=severEntry.Value;
    Check(severRoster.LearnOwnedSkillScroll(989,1,severRoute,20,itemCatalog,out var learnedSever)==Outcome.Ok&&
        learnedSever==severSkill.Id&&severRoster.AttackOwned(989,1,severRoute,1,0).Outcome==Outcome.Ok,
        "native Bone Slicer scroll and aggro use the ordinary gameplay path");
    MobStrikeEvent SeverTick(int now)=>severWorld.Tick(now).Single().Mobs.Single().Result.Event;
    var originalStart=SeverTick(0);var originalImpact=SeverTick(3);
    int severSp=severRoster.CaptureOwned(989,1,severRoute)!.Value.Spirit!.Value.Current;
    var severResult=severRoster.CastOwnedSkill(989,1,severRoute,severSkill.Id,1,5);
    for(int tick=6;tick<=15&&severResult.Outcome==Outcome.Ok&&severResult.Hit is null;tick++)
        if(severRoster.CompleteOwnedSkill(989,1,severRoute,tick) is {} completion)severResult=completion;
    var severVisible=severRoster.CaptureOwnedVisibleMobs(989,1,severRoute,1000)!.Single();
    Check(severResult is {Outcome:Outcome.Ok,Hit:{SkillStatus:SkillStatusOutcome.Applied}}&&
        severVisible.State(0) is {} severEffect&&severEffect.Argument(21)==300&&
        severRoster.CaptureOwned(989,1,severRoute)!.Value.Spirit!.Value.Current==severSp-severSkill.Sp,
        "Bone Slicer action 21 applies through generic impact and pays native SP once");
    Check(originalStart==MobStrikeEvent.Started&&originalImpact==MobStrikeEvent.Impact&&
        SeverTick(17)==MobStrikeEvent.None&&SeverTick(18)==MobStrikeEvent.Started&&
        SeverTick(21)==MobStrikeEvent.Impact&&SeverTick(40)==MobStrikeEvent.None&&SeverTick(41)==MobStrikeEvent.Started,
        "Bone Slicer preserves existing deadline and changes subsequent native attack period from 18 to 23 ticks");
    var bleedProfile=bone!.Effects.Single();
    var dotState=new AbnormalStateEngine();
    var dotCaster=new TargetIdentity(771,1);
    var dotTicks=new List<int>();
    dotState.TryApply(bleedProfile,dotCaster,0);
    for(int tick=0;tick<=250;tick++)if(dotState.Advance(tick).Count>0)dotTicks.Add(tick);
    Check(dotTicks.SequenceEqual(Enumerable.Range(0,25).Select(n=>1+n*10))&&dotState.At(250).Count==0,
        "native strict periodic deadline produces 25 pulses and expires before another");
    dotState.TryApply(topBleed!,dotCaster,250);
    Check(dotState.Advance(300).Single().Damage==802&&dotState.Advance(300).Count==0&&
        !dotState.TryApply(bleedProfile,dotCaster,300)&&dotState.Advance(301).Single().Damage==802&&
        dotState.Advance(550).Count==0&&dotState.At(550).Count==0,
        "clock gap executes at most one pulse per frame, weaker refresh rejected and expiry wins");
    var refreshedDot=new AbnormalStateEngine();
    var replacementCaster=new TargetIdentity(772,1);
    Check(refreshedDot.TryApply(bleedProfile,dotCaster,100)&&refreshedDot.Advance(101).Single().Damage==11&&
        refreshedDot.TryApply(bleedProfile,replacementCaster,105)&&refreshedDot.At(105).Single().Caster==replacementCaster&&
        refreshedDot.At(105).Single() is {StartedAt:105,ExpiresAt:355}&&
        refreshedDot.Advance(105).Count==0&&refreshedDot.Advance(106).Single().Damage==11,
        "equal-strength native DOT refresh replaces caster and resets pulse deadline");
    Check(refreshedDot.TryApply(pury!.Effects.Single(),dotCaster,107)&&
        refreshedDot.At(107).Count==2&&refreshedDot.At(107).Single(x=>x.StateIndex==55).Caster==replacementCaster,
        "generic registry permits different native Type/SubType families to coexist");
    // This scenario now includes four direct strikes. Keep its target alive
    // for the coexistence assertions, independently of the IceBolt fixture.
    var bleedInfo=Info(0,"SpellFixture",100000);bleedInfo["Level"]=1u;
    var bleedMobs=MobCatalog.FromTables(Make("MobInfo",ic,bleedInfo),
        Table("MobInfoServer",[Text(),..sc.Select(Num),Num("Men"),Num("MR"),Col("ResIndex",9,32)],iceServer),resistanceProfiles);
    var bleedWeapons=MobWeaponCatalog.FromTable(Table("MobWeapon",cols,Attack(0,"SpellFixture")),bleedMobs);
    var bleedDraws=new Queue<int>(new[]{0,1,0,0});
    CatalogCombatMap? bleedMap=null;
    var bleedWorld=new CatalogCombatWorld(id=>{
        var map=new CatalogCombatMap(id,64,bleedMobs,bleedWeapons,new ToggleNavigation(),(_,_,_)=>true,
            _=>new PlayerAttackRules(50,5,1000),_=>new(1,1,1,2),_=>new(1,2,2),
            (_,attack)=>new MobRuntimeRules(1,attack.Range,new(3,10,5),new(2,5),1),500,
            physicalRoll:()=>0,mobSkillStatusRoll:()=>bleedDraws.Dequeue());
        map.Spawn(1,"SpellFixture",new(0,0));bleedMap=map;return map;
    });
    bleedWorld.Register(1);
    var bleedRoot=Path.Combine(root,"bone-arrow");
    var bleedStore=new JsonCombatCharacterStore(bleedRoot);
    var bleedRoster=new AccountCharacterRoster(bleedRoot,bleedWorld,bleedStore,xpBands,
        classStats:classCatalog,combatSkills:combatSkillCatalog);
    var bleedStats=classCatalog.Find(11,15)??throw new InvalidDataException("Missing level 15 archer");
    if(bleedRoster.Create(981,1,0,301,"BoneArcher",1,new(400,0),bleedStats.MaxHp,basicAppearance with {Class=11},archerKit)!=Outcome.Ok)
        throw new InvalidDataException("Missing BoneArrow character");
    var bleedSaved=bleedStore.Load(301)!;
    var poisonScroll=itemCatalog.FindByIndex("PuryImpact01")??throw new InvalidDataException("Missing original poison scroll");
    var boneScroll=itemCatalog.FindByIndex("BoneArrow01")??throw new InvalidDataException("Missing original BoneArrow scroll");
    Check(poisonScroll is {ItemClass:11,ItemType:1,RequiredLevel:11,MaxLot:1}&&
        boneScroll is {ItemClass:11,ItemType:1,RequiredLevel:15,MaxLot:1},
        "original poison and BoneArrow item scrolls retain independent level requirements");
    bleedStore.Save(bleedSaved with {Level=15,Experience=xpBands.At(15).PreviousExperience,
        Hp=bleedStats.MaxHp,MaxHp=bleedStats.MaxHp,Spirit=new CharacterSpirit(bleedStats.MaxSp,bleedStats.MaxSp),
        Inventory=new CharacterInventory(bleedSaved.Inventory!.Cells.Concat(new[]{
            new CharacterItemCell(9,20,poisonScroll.Id,1),new CharacterItemCell(9,21,boneScroll.Id,1)}).ToArray())});
    if(bleedRoster.Connect(981,1,0,301,out var bleedEntry)!=Outcome.Ok||bleedEntry is null)
        throw new InvalidDataException("Missing BoneArrow route");
    var bleedRoute=bleedEntry.Value;
    Check(bleedRoster.CastOwnedSkill(981,1,bleedRoute,4060,1,0).Outcome==Outcome.Invalid&&
        bleedRoster.CastOwnedSkill(981,1,bleedRoute,4120,1,0).Outcome==Outcome.Invalid&&bleedDraws.Count==4,
        "owning the actual DOT scrolls does not grant their skills before learning");
    Check(bleedRoster.LearnOwnedSkillScroll(981,1,bleedRoute,20,itemCatalog,out var learnedPoison)==Outcome.Ok&&learnedPoison==4060&&
        bleedRoster.LearnOwnedSkillScroll(981,1,bleedRoute,21,itemCatalog,out var learnedBone)==Outcome.Ok&&learnedBone==4120&&
        bleedStore.Load(301)!.LearnedSkills!.Contains((ushort)4060)&&bleedStore.Load(301)!.LearnedSkills!.Contains((ushort)4120)&&
        !bleedStore.Load(301)!.Inventory!.Cells.Any(c=>c.Box==9&&c.Slot is 20 or 21),
        "learning both native DOT scrolls commits the skills and consumed cells together");
    if(bleedRoster.Disconnect(981,1,bleedRoute)!=Outcome.Ok||
        bleedRoster.Connect(981,1,0,301,out var restoredBleedRoute)!=Outcome.Ok||restoredBleedRoute is null)
        throw new InvalidDataException("Missing reconnected DOT archer");
    bleedRoute=restoredBleedRoute.Value;
    Check(bleedRoster.CaptureOwned(981,1,bleedRoute)!.Value.LearnedSkills!.Count(id=>id==4060)==1&&
        bleedRoster.CaptureOwned(981,1,bleedRoute)!.Value.LearnedSkills!.Count(id=>id==4120)==1&&
        !bleedRoster.CaptureOwnedInventory(981,1,bleedRoute)!.Cells.Any(c=>c.Box==9&&c.Slot is 20 or 21),
        "both learned DOT skills survive reconnect without restoring consumed scrolls");
    var bleedObserverTransfers=new WorldTransferStore();
    var bleedObserverManager=new WorldSessions(bleedObserverTransfers,bleedRoster,1);
    WorldSessions.Session OpenBleedObserver(long account,int character,string name)
    {
        if(bleedRoster.Create(account,1,0,character,name,1,new(700,0),iceObserverStats.MaxHp,
            basicAppearance with {Class=16},mageKit)!=Outcome.Ok)
            throw new InvalidDataException("Missing bleed observer");
        var viewer=bleedObserverManager.Open(bleedObserverTransfers.Issue(new WorldTransferIdentity(account,name,1)),name)
            ??throw new InvalidDataException("Missing bleed observer session");
        var reservation=viewer.PrepareZoneEntry(0)??throw new InvalidDataException("Missing bleed observer reservation");
        if(viewer.RedeemZoneEntry(reservation,1,out var observerRoute)!=Outcome.Ok||observerRoute is null)
            throw new InvalidDataException("Missing bleed observer route");
        _=viewer.PrepareInitialZoneBurst(_=>"RouN",iceObserverSkills,
            cell=>Na2016PlainStarterAttributes.Resolve(starterCatalog,cell));
        if(!viewer.MarkZoneLoadSent(observerRoute.Value)||
            !viewer.CompleteZoneLoad(new FiestaLibReloaded.Networking.FiestaPacket(0x1803,Array.Empty<byte>())))
            throw new InvalidDataException("Missing loaded bleed observer");
        return viewer;
    }
    var bleedObserverA=OpenBleedObserver(982,302,"BleedViewA");
    var bleedObserverB=OpenBleedObserver(983,303,"BleedViewB");
    ushort bleedHandleA=BinaryPrimitives.ReadUInt16LittleEndian(bleedObserverA.SyncMobSight(1000).Single().Payload.Span[1..]);
    ushort bleedHandleB=BinaryPrimitives.ReadUInt16LittleEndian(bleedObserverB.SyncMobSight(1000).Single().Payload.Span[1..]);
    byte[] bleedTargetBytes=new byte[2];BinaryPrimitives.WriteUInt16LittleEndian(bleedTargetBytes,bleedHandleA);
    var bleedTarget=new FiestaLibReloaded.Networking.FiestaPacket(0x2401,bleedTargetBytes);
    Check(bleedHandleA==bleedHandleB&&
        bleedObserverA.TryHandleTargetRequest(bleedTarget,1000,out var bleedTargetA)&&
        bleedObserverB.TryHandleTargetRequest(bleedTarget,1000,out var bleedTargetB)&&
        BinaryPrimitives.ReadUInt16LittleEndian(bleedTargetA.Single().Payload.Span[28..])==1&&
        BinaryPrimitives.ReadUInt16LittleEndian(bleedTargetB.Single().Payload.Span[28..])==2,
        "two loaded viewers reserve the same monster's authoritative target order");
    int bleedSp=bleedRoster.CaptureOwned(981,1,bleedRoute)!.Value.Spirit!.Value.Current;
    var boneHit=bleedRoster.CastOwnedSkill(981,1,bleedRoute,4120,1,0);
    var boneVisible=bleedRoster.CaptureOwnedVisibleMobs(981,1,bleedRoute,1000)!.Single();
    Check(boneHit is {Outcome:Outcome.Ok,SkillLaunched:true,Hit:{AppliedDamage:>0,SkillStatus:SkillStatusOutcome.Applied}}&&
        boneVisible.State(55) is {StateIndex:55,StartedAt:0,ExpiresAt:250}&&bleedDraws.Count==2&&
        bleedRoster.CaptureOwned(981,1,bleedRoute)!.Value.Spirit!.Value.Current==bleedSp-24,
        "BoneArrow authoritative direct impact applies state after distinct proc/resistance draws and one SP payment");
    var boneFrame=bleedWorld.Tick(1).Single();
    var bonePulse=boneFrame.PeriodicHits.Single();
    var bleedPacketsA=bleedObserverA.SyncMobSight(1000,boneFrame);
    var bleedPacketsB=bleedObserverB.SyncMobSight(1000,boneFrame);
    var bleedWireA=bleedPacketsA.Single(p=>p.Opcode==0x243C);
    var bleedWireB=bleedPacketsB.Single(p=>p.Opcode==0x243C);
    Check(boneHit.Hit is {HpOrder:3}&&bonePulse.HpOrder==4&&
        BinaryPrimitives.ReadUInt16LittleEndian(bleedWireA.Payload.Span[10..])==4&&
        bleedWireA.Payload.Span.SequenceEqual(bleedWireB.Payload.Span)&&
        bleedObserverA.SyncMobSight(1000,boneFrame).Count==0&&bleedObserverB.SyncMobSight(1000,boneFrame).Count==0,
        "one native DOT packet and order are identical for both viewers, independent of their target histories");
    Check(bonePulse is {StateIndex:55,AppliedDamage:11}&&bonePulse.Health.Hp==boneVisible.Health.Hp-11&&
        bleedWorld.Tick(2).Single().PeriodicHits.Count==0&&bleedDraws.Count==2&&
        bleedRoster.CaptureOwned(981,1,bleedRoute)!.Value.Spirit!.Value.Current==bleedSp-24,
        "periodic damage changes authoritative HP once without another SP or resistance draw");
    var dotPacket=ZoneAbnormalStateCodec.PeriodicDamage(812,55,bonePulse.AppliedDamage,bonePulse.Health.Hp,9);
    var dotSight=ZoneSightCodec.EncodeMobs(new[]{boneVisible},bleedRoute.Identity.Handle,_=>(ushort)812);
    Check(dotPacket.Opcode==0x243C&&dotPacket.Payload.Length==13&&
        BinaryPrimitives.ReadUInt16LittleEndian(dotPacket.Payload.Span)==812&&
        BinaryPrimitives.ReadUInt32LittleEndian(dotPacket.Payload.Span[2..])==(uint)bonePulse.Health.Hp&&
        BinaryPrimitives.ReadUInt16LittleEndian(dotPacket.Payload.Span[6..])==11&&
        BinaryPrimitives.ReadUInt16LittleEndian(dotPacket.Payload.Span[8..])==55&&
        BinaryPrimitives.ReadUInt16LittleEndian(dotPacket.Payload.Span[10..])==9&&dotPacket.Payload.Span[12]==0&&
        dotSight.Select(p=>p.Opcode).SequenceEqual(new ushort[]{0x1C09,0x2427,0x1C18}),
        "original DOT damage packet and state sight encode native field widths");
    Check(bleedObserverB.TryHandleTargetRequest(bleedTarget,1000,out var bleedRetarget)&&
        BinaryPrimitives.ReadUInt16LittleEndian(bleedRetarget.Single().Payload.Span[28..])==5,
        "retarget after DOT consumes the next shared monster order");
    var secondBone=bleedRoster.CastOwnedSkill(981,1,bleedRoute,4120,1,150);
    Check(secondBone is {Outcome:Outcome.Ok,Hit:{AppliedDamage:>0,HpOrder:6,SkillStatus:SkillStatusOutcome.Resisted}}&&
        bleedDraws.Count==0&&bleedRoster.CaptureOwnedVisibleMobs(981,1,bleedRoute,1000)!.Single().State(55) is {ExpiresAt:250},
        "resisted repeat deals direct damage without refreshing the active bleed");
    // Expiration before any overdue pulse; the independent Core fixture
    // covers the actual nonlethal HP floor. The production skill remains rank one.
    Check(bleedWorld.Tick(250).Single().PeriodicHits.Count==0&&
        bleedRoster.CaptureOwnedVisibleMobs(981,1,bleedRoute,1000)!.Single().State(55) is null&&
        bleedMap!.Health(1).Alive,"expiry suppresses overdue pulses even after a clock gap");
    // Native Type33 poison and Type22 bleeding use different state indexes
    // and may coexist. Both effects use the same target HP order.
    foreach(int draw in new[]{0,1,0,1})bleedDraws.Enqueue(draw);
    var renewedBone=bleedRoster.CastOwnedSkill(981,1,bleedRoute,4120,1,300);
    var puryHit=bleedRoster.CastOwnedSkill(981,1,bleedRoute,4060,1,309);
    var bothDots=bleedRoster.CaptureOwnedVisibleMobs(981,1,bleedRoute,1000)!.SingleOrDefault();
    if(bothDots.RuntimeId==0)throw new InvalidDataException($"DOT fixture target missing: bone={renewedBone.Outcome}/{renewedBone.Hit}, poison={puryHit.Outcome}/{puryHit.Hit}, hp={bleedMap!.Health(1).Hp}");
    Check(renewedBone is {Outcome:Outcome.Ok,Hit:{SkillStatus:SkillStatusOutcome.Applied}}&&
        puryHit is {Outcome:Outcome.Ok,Hit:{SkillStatus:SkillStatusOutcome.Applied}}&&
        bothDots.State(55) is {StateIndex:55,ExpiresAt:550}&&bothDots.State(51) is {StateIndex:51,ExpiresAt:509}&&
        bleedDraws.Count==0&&bleedRoster.CaptureOwned(981,1,bleedRoute)!.Value.Spirit!.Value.Current==bleedSp-24*3-17,
        "distinct native periodic states coexist and spend SP only on direct casts");
    var bothSight=ZoneSightCodec.EncodeMobs(new[]{bothDots},bleedRoute.Identity.Handle,_=>(ushort)812);
    Check(bothSight.Select(p=>p.Opcode).SequenceEqual(new ushort[]{0x1C09,0x2427,0x1C18,0x2427,0x1C18})&&
        BinaryPrimitives.ReadInt32LittleEndian(bothSight[1].Payload.Span[2..])==51&&
        BinaryPrimitives.ReadInt32LittleEndian(bothSight[2].Payload.Span[2..])==51&&
        BinaryPrimitives.ReadInt32LittleEndian(bothSight[3].Payload.Span[2..])==55&&
        BinaryPrimitives.ReadInt32LittleEndian(bothSight[4].Payload.Span[2..])==55,
        "new viewer receives both independent status indexes");
    var bothFrame=bleedWorld.Tick(310).Single();
    Check(bothFrame.PeriodicHits.Select(p=>p.StateIndex).SequenceEqual(new[]{51,55})&&
        bothFrame.PeriodicHits.Select(p=>p.AppliedDamage).SequenceEqual(new[]{8,11})&&
        bothFrame.PeriodicHits[1].Health.Hp==bothDots.Health.Hp-19&&
        bothFrame.PeriodicHits[1].HpOrder==unchecked((ushort)(bothFrame.PeriodicHits[0].HpOrder+1)),
        "two effects pulse once in deterministic order with sequential target HP order");
    var bothViewA=bleedObserverA.SyncMobSight(1000,bothFrame);
    var bothViewB=bleedObserverB.SyncMobSight(1000,bothFrame);
    Check(bothViewA.Where(p=>p.Opcode==0x243C).Select(p=>Convert.ToHexString(p.Payload.Span))
        .SequenceEqual(bothViewB.Where(p=>p.Opcode==0x243C).Select(p=>Convert.ToHexString(p.Payload.Span)))&&
        bothViewA.Count(p=>p.Opcode==0x243C)==2&&bothViewB.Count(p=>p.Opcode==0x243C)==2,
        "both loaded viewers observe identical poison and bleeding damage");
    var poisonEnd=bleedWorld.Tick(509).Single();
    var poisonEndView=bleedObserverA.SyncMobSight(1000,poisonEnd);
    Check(bleedRoster.CaptureOwnedVisibleMobs(981,1,bleedRoute,1000)!.Single().States is [{StateIndex:55}]&&
        poisonEndView.Count(p=>p.Opcode==0x2428)==1&&
        BinaryPrimitives.ReadInt32LittleEndian(poisonEndView.Single(p=>p.Opcode==0x2428).Payload.Span[2..])==51&&
        poisonEnd.PeriodicHits.All(p=>p.StateIndex==55),
        "poison expiry removes only its own state and never emits an expired pulse");
    Check(bleedWorld.Tick(550).Single().PeriodicHits.Count==0&&
        bleedRoster.CaptureOwnedVisibleMobs(981,1,bleedRoute,1000)!.Single().States.Count==0,
        "both independent effects expire without late damage");
    var archerRoot=Path.Combine(root,"archer-aiming");
    var archerWorld=SpellWorld(targetHp:500,movementEnabled:true);
    var archerStore=new JsonCombatCharacterStore(archerRoot);
    var archerRoster=new AccountCharacterRoster(archerRoot,archerWorld,archerStore,xpBands,
        classStats:classCatalog,combatSkills:combatSkillCatalog);
    var archerStats=classCatalog.Find(11,3) ?? throw new Exception("Missing original Archer level 3");
    // Trusted fixture only supplies the original scroll items and level.
    // Skill acquisition itself must run through the production learning transaction.
    Check(archerRoster.Create(935,1,0,99,"AimArcher",1,new(10,0),archerStats.MaxHp,basicAppearance with {Class=11},archerKit)==Outcome.Ok,
        "original unlearned archer created without modifying starter kit");
    var archerSaved=archerStore.Load(99)!;
    var archerArmour=Enumerable.Range(0,ushort.MaxValue).Select(i=>itemCatalog.Find((ushort)i))
        .Where(d=>d is {ItemClass:6 or 8}&&PlainEquipmentLayout.CanWear(d)&&itemCatalog.CanEquip(d.Id,11,3))
        .OrderBy(d=>d!.RequiredLevel).ThenBy(d=>d!.Id).FirstOrDefault()
        ??throw new InvalidDataException("Missing original level-three Archer armour");
    archerStore.Save(archerSaved with {Level=3,Experience=xpBands.At(3).PreviousExperience,
        Spirit=new CharacterSpirit(archerStats.MaxSp,archerStats.MaxSp),
        Inventory=new CharacterInventory(archerSaved.Inventory!.Cells.Concat(new[]{
            new CharacterItemCell(9,10,6200,1),new CharacterItemCell(9,11,6200,1),
            new CharacterItemCell(9,12,6220,1),new CharacterItemCell(9,13,6201,1),
            new CharacterItemCell(8,(ushort)archerArmour.EquipCode,archerArmour.Id,1)}).ToArray())});
    if(archerRoster.Connect(935,1,0,99,out var archerEntry)!=Outcome.Ok || archerEntry is null)
        throw new Exception("Missing archer route");
    var archerRoute=archerEntry.Value;
    Check(itemCatalog.Find(6200) is {IndexName:"AimingShot01",ItemClass:11,ItemType:1,RequiredLevel:3,MaxLot:1} &&
        archerRoster.CastOwnedSkill(935,1,archerRoute,4000,1,0).Outcome==Outcome.Invalid,
        "original scroll is distinct from skill ID; possession alone does not grant casting");
    Check(archerRoster.LearnOwnedSkillScroll(936,1,archerRoute,10,itemCatalog,out _)==Outcome.Missing &&
        archerRoster.LearnOwnedSkillScroll(935,1,archerRoute,0,itemCatalog,out _)==Outcome.Invalid &&
        archerRoster.LearnOwnedSkillScroll(935,1,archerRoute,12,itemCatalog,out _)==Outcome.Invalid &&
        archerRoster.LearnOwnedSkillScroll(935,1,archerRoute,13,itemCatalog,out _)==Outcome.Invalid &&
        archerRoster.CaptureOwnedInventory(935,1,archerRoute)!.Cells.Count(c=>c.Slot>=10 && c.Box==9)==4,
        "wrong owner, non-scroll and higher-level scrolls do not change inventory");
    Check(archerRoster.LearnOwnedSkillScroll(935,1,archerRoute,10,itemCatalog,out var learnedId)==Outcome.Ok &&
        learnedId==4000 && archerRoster.CaptureOwned(935,1,archerRoute)!.Value.LearnedSkills!.Contains((ushort)4000) &&
        !archerRoster.CaptureOwnedInventory(935,1,archerRoute)!.Cells.Any(c=>c.Box==9 && c.Slot==10) &&
        archerStore.Load(99)!.LearnedSkills!.Contains((ushort)4000) &&
        !archerStore.Load(99)!.Inventory!.Cells.Any(c=>c.Box==9 && c.Slot==10),
        "learning consumes one real scroll and durably commits both changes together");
    Check(archerRoster.LearnOwnedSkillScroll(935,1,archerRoute,10,itemCatalog,out _)==Outcome.Invalid &&
        archerRoster.LearnOwnedSkillScroll(935,1,archerRoute,11,itemCatalog,out _)==Outcome.Invalid &&
        archerRoster.CaptureOwnedInventory(935,1,archerRoute)!.Cells.Any(c=>c.Box==9 && c.Slot==11 && c.ItemId==6200),
        "repeated learning does not consume second copy or duplicate skill");
    if(archerRoster.Disconnect(935,1,archerRoute)!=Outcome.Ok ||
        archerRoster.Connect(935,1,0,100,out var learnedRoute)!=Outcome.Ok || learnedRoute is null)
        throw new Exception("Missing learned archer route after reconnect");
    Check(archerRoster.CaptureOwned(935,1,learnedRoute.Value)!.Value.LearnedSkills!.Count(id=>id==4000)==1 &&
        !archerRoster.CaptureOwnedInventory(935,1,learnedRoute.Value)!.Cells.Any(c=>c.Box==9 && c.Slot==10) &&
        !archerRoster.List(935,1).Single().StarterKit!.SkillIds.Contains((ushort)4000),
        "reconnection restores learned skill and consumed scroll without changing creation defaults");
    archerRoute=learnedRoute!.Value;
    int archerSp=archerRoster.CaptureOwned(935,1,archerRoute)!.Value.Spirit!.Value.Current;
    Check(archerRoster.CastOwnedSkill(935,1,archerRoute,4020,1,0).Outcome==Outcome.Invalid &&
        archerRoster.CastOwnedSkill(935,1,archerRoute,4000,1,0,moving:true).Outcome==Outcome.Cooldown &&
        archerRoster.CastOwnedSkill(935,1,archerRoute,4000,1,0) is {Outcome:Outcome.Ok,Hit:null},
        "actual Aiming Shot requires stationary cast and does not grant Power Shot");
    Check(archerRoster.CaptureOwnedInventory(935,1,archerRoute)!.Cells.Count(c=>c.Box==8)==2,
        "learned physical skill starts while original bow and armour are both worn");
    archerWorld.Tick(1);
    Check(archerRoster.MoveOwned(935,1,archerRoute,new(11,0))==Outcome.Ok &&
        archerRoster.CompleteOwnedSkill(935,1,archerRoute,1)?.Outcome==Outcome.Missing &&
        archerWorld.Health(1,1).Hp==500 &&
        archerRoster.CaptureOwned(935,1,archerRoute)!.Value.Spirit!.Value.Current==archerSp,
        "actual archer incantation interrupted by movement without damage or SP");
    var bowPower=combatSkillCatalog.PhysicalWeapon(1250)!.Value;
    int expectedAim=EmuZoneDamage.ResolvePhysicalSkill(new PhysicalAttackProfile(3,archerStats.Strength,bowPower.Minimum,bowPower.Maximum)
        {Dexterity=archerStats.Dexterity},spellMobs.Get("SpellFixture").Defense,126,144,0,0,905,500,500);
    Check(expectedAim>0 && archerRoster.CastOwnedSkill(935,1,archerRoute,4000,1,1) is {Outcome:Outcome.Ok,Hit:null} &&
        archerRoster.CompleteOwnedSkill(935,1,archerRoute,4)==null &&
        archerRoster.CompleteOwnedSkill(935,1,archerRoute,5) is {Outcome:Outcome.Ok,SkillLaunched:true,Hit:{AppliedDamage:>0}} &&
        archerWorld.Health(1,1).Hp==500-expectedAim &&
        archerRoster.CaptureOwned(935,1,archerRoute)!.Value.Spirit!.Value.Current==archerSp-5 &&
        archerRoster.CastOwnedSkill(935,1,archerRoute,4000,1,6).Outcome==Outcome.Cooldown,
        "Aiming Shot uses real physical coefficients and timed launch, spends SP once and starts cooldown");
    var abortPacket=ZoneMagicSkillCodec.EncodeAbort(0x1234);
    Check(abortPacket.Opcode==0x2438 && abortPacket.Payload.Span.SequenceEqual(new byte[]{0x34,0x12}),
        "original abort broadcast carries the caster handle");

    var integrity=ZoneDataIntegrity.Load(fixtureDirectory);
    var admittedSession=zoneManager.Open(transfers.Issue(new WorldTransferIdentity(101,"first",1)),"first") ??
        throw new Exception("Missing Zone admission session");
    var admittedReservation=admittedSession.PrepareZoneEntry(0) ?? throw new Exception("Missing reservation");
    var loginBytes=new byte[22+ZoneEntryCodec.ChecksumBytes];
    System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(loginBytes,admittedSession.Handle);
    System.Text.Encoding.ASCII.GetBytes(admittedReservation.CharacterName.AsSpan(),loginBytes.AsSpan(2,20));
    int offset=22;
    foreach(string file in ZoneDataIntegrity.RequiredFiles)
    {
        byte[] raw=File.ReadAllBytes(Path.Combine(fixtureDirectory,file));
        byte[] decodedBody=raw[36..];
        new Fiesta.Collab.Shn.Crypto.ShnCrypto().Crypt(decodedBody,0,decodedBody.Length);
        decodedBody.CopyTo(raw,36);
        string digest=Convert.ToHexString(System.Security.Cryptography.MD5.HashData(raw)).ToLowerInvariant();
        System.Text.Encoding.ASCII.GetBytes(digest.AsSpan(),loginBytes.AsSpan(offset,32));
        offset+=32;
    }
    var mapLogin=new FiestaLibReloaded.Networking.FiestaPacket(0x1801,loginBytes);
    Check(ZoneDataIntegrity.RequiredFiles.Count==49 &&
          ZoneEntryCodec.TryReadMapLogin(mapLogin,out var parsed) && parsed is not null &&
          parsed.WorldHandle==admittedSession.Handle && integrity.Matches(parsed),
          "49 real reference tables pass internal data comparison");
    var malformed=(byte[])loginBytes.Clone();
    malformed[22]=(byte)'G';
    Check(!ZoneEntryCodec.TryReadMapLogin(new FiestaLibReloaded.Networking.FiestaPacket(0x1801,malformed),out _) &&
          !ZoneEntryCodec.TryReadMapLogin(new FiestaLibReloaded.Networking.FiestaPacket(0x1801,loginBytes[..^1]),out _),
          "malformed checksum and truncated Zone login rejected");
    var changed=(byte[])loginBytes.Clone();
    changed[22]=changed[22]==(byte)'0'?(byte)'1':(byte)'0';
    var wrongName=(byte[])loginBytes.Clone();
    wrongName[2]=(byte)'X';
    Check(admittedSession.AdmitZoneEntry(admittedReservation,new FiestaLibReloaded.Networking.FiestaPacket(0x1801,changed),integrity,2,out _)==Outcome.Invalid &&
          admittedSession.AdmitZoneEntry(admittedReservation,new FiestaLibReloaded.Networking.FiestaPacket(0x1801,wrongName),integrity,2,out _)==Outcome.Invalid &&
          admittedSession.AdmitZoneEntry(admittedReservation with {},mapLogin,integrity,2,out _)==Outcome.Invalid &&
          world.PlayerCount==0,"mismatched data, name and forged reservation never admit");
    Check(admittedSession.AdmitZoneEntry(admittedReservation,mapLogin,integrity,2,out var admittedRoute)==Outcome.Ok &&
          admittedRoute.HasValue && admittedRoute.Value.CharacterId==10 && world.PlayerCount==1 &&
          admittedSession.AdmitZoneEntry(admittedReservation,mapLogin,integrity,2,out _)==Outcome.Invalid,
          "matching internal reservation and data admit exactly once");
    Check(admittedSession.Close()==Outcome.Ok && world.PlayerCount==0,"Zone admission closes through existing persistence");
    bool missingData=false;
    try { ZoneDataIntegrity.Load(root); }
    catch(FileNotFoundException) { missingData=true; }
    Check(missingData,"missing reference data fails closed");

    var initialSession=manager.Open(transfers.Issue(new WorldTransferIdentity(404,"starter",1)),"starter") ??
        throw new Exception("Missing starter projection session");
    bool earlyRejected=false;
    try { initialSession.BuildInitialZonePackets(_=>"RouN"); }
    catch(InvalidOperationException) { earlyRejected=true; }
    Check(earlyRejected,"Zone projection requires selected character");
    var initialReservation=initialSession.PrepareZoneEntry(0) ?? throw new Exception("Missing initial reservation");
    Check(initialSession.RedeemZoneEntry(initialReservation,1,out var initialRoute)==Outcome.Ok &&
          initialRoute.HasValue && world.PlayerCount==1,"restore starter character for Zone projection");
    var initialPackets=initialSession.BuildInitialZonePackets(id=>id==1?"RouN":null);
    var initialBody=initialPackets[0].Payload.ToArray();
    Check(initialPackets.Count==2 && initialPackets[0].Opcode==0x1038 &&
          initialPackets[1].Opcode==0x1039 && initialBody.Length==105 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(initialBody)==14 &&
          System.Text.Encoding.ASCII.GetString(initialBody,4,7)=="Starter" && initialBody[25]==1,
          "initial Zone base packet identity and exact size");
    Check(System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(initialBody.AsSpan(38))==15 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(initialBody.AsSpan(40))==7 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(initialBody.AsSpan(42))==52 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(initialBody.AsSpan(46))==10 &&
          System.Text.Encoding.ASCII.GetString(initialBody,66,4)=="RouN" &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(initialBody.AsSpan(78))==6888 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(initialBody.AsSpan(82))==7045,
          "Zone base uses original resources and current engine coordinates");
    Check(initialPackets[1].Payload.Span.SequenceEqual(new byte[]{5,7,8,9}),
          "Zone shape uses persisted appearance");


    var starterSkills=await StarterSkillCatalog.LoadAsync(Path.Combine(fixtureDirectory,"ActiveSkill.shn"),
        Path.Combine(fixtureDirectory,"PassiveSkill.shn"));
    var passiveTable=await CastTable("PassiveSkill");
    int PN(Dictionary<string,object?> row,string column)=>Convert.ToInt32(row[column],System.Globalization.CultureInfo.InvariantCulture);
    var nativeSpRows=passiveTable.Rows.Where(r=>PN(r,"ID") is >=0 and <1000&&PN(r,"MaxSP")>0)
        .Select(r=>(Id:(ushort)PN(r,"ID"),Sp:PN(r,"MaxSP"))).OrderBy(r=>r.Id).ToArray();
    var passiveTriggers=await CastTable("PSkillSetAbstate");
    var passiveByName=passiveTable.Rows.ToDictionary(r=>(string)r["InxName"]!,StringComparer.OrdinalIgnoreCase);
    Check(passiveTable.Rows.Count==503 && nativeSpRows.Length==56 && passiveTriggers.Rows.Count==16 &&
        passiveTriggers.Rows.All(r=>passiveByName.TryGetValue((string)r["PS_InxName"]!,out var linked) &&
            PN(r,"PS_Condition") is >=1 and <=3 && PN(linked,"MaxSP")==0 &&
            starterSkills.PassiveMaxSp(new[]{(ushort)PN(linked,"ID")})==0 &&
            starterSkills.PassiveParameters(new[]{(ushort)PN(linked,"ID")})==default),
        "original conditional passive links grant no permanent modifiers");
    var activeIds=(await CastTable("ActiveSkill")).Rows.Select(r=>PN(r,"ID")).ToHashSet();
    var passiveStates=await AbnormalStateCatalog.LoadAsync(fixtureDirectory);
    Check(starterSkills.PassiveViews.Count==503 && starterSkills.PassiveStateLinks.Count==16 &&
        starterSkills.PassiveViews.Values.Count(v=>activeIds.Contains(v.Id))>=21 &&
        starterSkills.PassiveViews.Values.All(v=>starterSkills.IsUnambiguousPassive(v.Id)==!activeIds.Contains(v.Id)) &&
        starterSkills.PassiveStateLinks.All(l=>starterSkills.IsUnambiguousPassive(l.PassiveId) &&
            starterSkills.PassiveViews.ContainsKey(l.PassiveId) && l.ChancePermille==1000 &&
            passiveStates.Resolve(l.StateName,l.Strength) is {} profile &&
            profile.SubState.Type==(l.Condition switch { 1=>100, 2=>101, 3=>103, _=>-1 })),
        "native passive view and all sixteen conditional links resolve without treating active ID collisions as learned passives");
    var swordMasteries=new[]{starterSkills.PassiveScroll("OHSwdMastery02")!.Id,starterSkills.PassiveScroll("OHSwdMastery01")!.Id};
    var masterSword=itemCatalog.Find(250)!;
    var masterStaff=itemCatalog.Find(1750)!;
    var staffMasteries=new[]{starterSkills.PassiveScroll("StaffMastery01")!.Id};
    var masteredSword=starterSkills.WeaponMastery(swordMasteries,masterSword);
    var masteredStaff=starterSkills.WeaponMastery(staffMasteries,masterStaff);
    Check(masteredSword is {PhysicalFlat:7,MagicalFlat:0}&&masteredStaff is {PhysicalFlat:0,MagicalFlat:4}&&
        starterSkills.WeaponMastery(swordMasteries,masterStaff)==default&&
        starterSkills.WeaponMastery(staffMasteries,masterStaff with {TwoHand=0})==default,
        "native mastery selects the latest nonzero rank, school, weapon type and hand flag");
    var masteryAttack=new PhysicalAttackProfile(20,40,4,7);
    var masteryDefense=new PhysicalDefenseProfile(20,1,1);
    int unmastered=EmuZoneDamage.ResolvePhysical(masteryAttack,masteryDefense,500);
    Check(EmuZoneDamage.ResolvePhysical(masteryAttack with {Mastery=masteredSword},masteryDefense,500)>unmastered&&
        EmuZoneDamage.ResolvePhysicalSkill(masteryAttack with {Mastery=masteredSword},masteryDefense,0,0,0,0,1000,0,500)>
        EmuZoneDamage.ResolvePhysicalSkill(masteryAttack,masteryDefense,0,0,0,0,1000,0,500),
        "native flat weapon mastery reaches both actual normal and physical skill damage");
    int ResolveStaffDamage(CombatWeaponMastery mastery)=>EmuZoneDamage.ResolveMagicSkill(20,50,18,25,20,1,1,
        0,0,0,0,1000,0,500,attackerDexterity:10,targetEvasion:1,mastery:mastery);
    Check(ResolveStaffDamage(masteredStaff)>ResolveStaffDamage(default),
        "native staff mastery reaches actual magical skill damage without inflating raw item MA");
    var generalRates=new CombatWeaponMastery {PhysicalRateDelta=200,MagicalRateDelta=200};
    Check(EmuZoneDamage.ResolvePhysical(masteryAttack with {Mastery=generalRates},masteryDefense,500)>unmastered&&
        ResolveStaffDamage(generalRates)>ResolveStaffDamage(default),
        "general WC and MA passive rates enter the damage calculator's matching bound layer");
    Check(nativeSpRows.Length==56 && nativeSpRows.All(r=>starterSkills.TypedPassiveMaxSp(new[]{r.Id})==r.Sp),
        "all 56 original MaxSP rows resolve when explicitly owned as passives");
    var nativePassiveRows=passiveTable.Rows.OrderBy(r=>PN(r,"ID")).ToArray();
    var nativePassiveSet=nativePassiveRows.Select(r=>(ushort)PN(r,"ID")).Reverse().ToArray();
    var nativePassiveParameters=starterSkills.PassiveParameters(nativePassiveSet);
    Check(nativePassiveParameters.Intelligence==nativePassiveRows.Select(r=>PN(r,"Intel")).LastOrDefault(v=>v!=0) &&
          nativePassiveParameters.Evasion==PN(nativePassiveRows.Last(r=>PN(r,"TB")!=0),"TB"),
          "native passive Intel and TB resolve independently in ascending possession order");
    Check(nativePassiveRows.All(r=>starterSkills.PassiveScroll((string)r["InxName"]!)?.Id==PN(r,"ID")),
          "original passive scroll names join to all typed definitions");
    var identifiableSpRows=nativeSpRows.Where(r=>!activeIds.Contains(r.Id)).ToArray();
    Console.WriteLine($"PassiveSkill: {passiveTable.Rows.Count} rows, {nativeSpRows.Length} positive MaxSP, {identifiableSpRows.Length} unambiguous in the current save format.");
    Check(identifiableSpRows.Length==35 &&
        nativeSpRows.All(r=>starterSkills.PassiveMaxSp(new[]{r.Id})==(activeIds.Contains(r.Id)?0:r.Sp)) &&
        starterSkills.PassiveMaxSp(identifiableSpRows.Select(r=>r.Id).Reverse().ToArray())==identifiableSpRows[^1].Sp &&
        starterSkills.PassiveMaxSp(Array.Empty<ushort>())==0,
        "native learned passive MaxSP rows use the last nonzero assignment in bitset order");
    var passiveWorld=World();
    var passiveRoot=Path.Combine(root,"native-passive-reconnect");
    var passiveStore=new JsonCombatCharacterStore(passiveRoot);
    var passiveRoster=new AccountCharacterRoster(passiveRoot,passiveWorld,passiveStore,
        xpBands,classStats:classCatalog,passiveSkills:starterSkills);
    if(passiveRoster.Create(9777,1,0,9777,"PassiveProof",1,new(10,0),100,basicAppearance,fighterKit)!=Outcome.Ok)
        throw new InvalidDataException("Missing passive fixture");
    var passiveSave=passiveStore.Load(9777) ?? throw new InvalidDataException("Missing passive fixture save");
    var nativePassiveIds=identifiableSpRows.Take(2).Select(v=>v.Id).Reverse().ToArray();
    passiveStore.Save(passiveSave with {LearnedSkills=nativePassiveIds,Spirit=new CharacterSpirit(2,30)});
    if(passiveRoster.Connect(9777,1,0,9777,out var passiveRoute)!=Outcome.Ok||passiveRoute is null)
        throw new InvalidDataException("Missing native passive fixture route");
    var passiveState=passiveWorld.Capture(passiveRoute.Value);
    var passivePacket=ZoneStarterSkillsCodec.Encode(passiveRoster.List(9777,1).Single(),passiveState,starterSkills)[1];
    var expectedPassive=new byte[6];
    System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(expectedPassive,2);
    for(int i=0;i<2;++i)System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(expectedPassive.AsSpan(2+i*2),nativePassiveIds[i]);
    Check(passivePacket.Opcode==0x103E && passivePacket.Payload.Span.SequenceEqual(expectedPassive),
        "native nonempty 103E has a WORD count and ordered WORD identifiers only");
    int passiveMaximum=30+identifiableSpRows[1].Sp;
    Check(passiveState.Spirit==new CharacterSpirit(2,passiveMaximum)&&
          passiveRoster.Disconnect(9777,1,passiveRoute.Value)==Outcome.Ok&&
          passiveRoster.Connect(9777,1,0,9778,out var passiveRejoin)==Outcome.Ok&&passiveRejoin is {} connected&&
          passiveWorld.Capture(connected).Spirit==new CharacterSpirit(2,passiveMaximum),
        "learned MaxSP affects the runtime maximum, persists and does not refill or double-apply");
    var sharedId=nativeSpRows.First(r=>activeIds.Contains(r.Id));
    Check(passiveStore.Load(9777) is { } migrated && migrated.LearnedSkills!.Count==0 &&
          migrated.LearnedPassiveSkills!.SequenceEqual(nativePassiveIds), "legacy save separates passive IDs on checkpoint");
    var stablePassiveRoute=passiveWorld.RouteOf(9777)??throw new InvalidDataException("Missing restored passive route");
    var beforeIdle=passiveWorld.Capture(stablePassiveRoute);
    int idlePulses=0;
    for(int tick=1;tick<=300;tick++)
        idlePulses+=passiveWorld.Tick(tick).Sum(frame=>frame.PeriodicHits.Count);
    var afterIdle=passiveWorld.Capture(stablePassiveRoute);
    Check(idlePulses==0&&beforeIdle.Spirit==afterIdle.Spirit&&beforeIdle.State.Hp==afterIdle.State.Hp,
        "ordinary map clock does not synthesize passive resource regeneration");
    Check(passiveRoster.Disconnect(9777,1,stablePassiveRoute)==Outcome.Ok,"checkpoint typed save");
    var typedSave=passiveStore.Load(9777)!;
    passiveStore.Save(typedSave with {LearnedSkills=new[]{sharedId.Id},LearnedPassiveSkills=new[]{sharedId.Id}});
    Check(passiveRoster.Connect(9777,1,0,9779,out var bothRoute)==Outcome.Ok && bothRoute.HasValue,"shared ID typed save reconnect");
    var bothState=passiveWorld.Capture(bothRoute.GetValueOrDefault());
    var bothPackets=ZoneStarterSkillsCodec.Encode(passiveRoster.List(9777,1).Single(),bothState,starterSkills);
    Check(bothState.LearnedSkills!.SequenceEqual(new[]{sharedId.Id}) &&
          bothState.LearnedPassiveSkills!.SequenceEqual(new[]{sharedId.Id}) &&
          bothState.Spirit==new CharacterSpirit(2,30+sharedId.Sp) &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(bothPackets[0].Payload.Span[10..])==sharedId.Id &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(bothPackets[1].Payload.Span[2..])==sharedId.Id,
          "same original ID is legal in both saved namespaces and projects distinctly to client");
    var wisdomScroll=itemCatalog.FindByIndex("WisdomMastery01")??throw new InvalidDataException("Missing native WisdomMastery scroll");
    var wisdomRank=starterSkills.PassiveScroll(wisdomScroll.IndexName)??throw new InvalidDataException("Missing native WisdomMastery");
    var wisdomWorld=World();
    var wisdomRoot=Path.Combine(root,"native-passive-scroll");
    var wisdomStore=new JsonCombatCharacterStore(wisdomRoot);
    var wisdomRoster=new AccountCharacterRoster(wisdomRoot,wisdomWorld,wisdomStore,xpBands,
        classStats:classCatalog,combatSkills:combatSkillCatalog,parameterItems:itemCatalog,passiveSkills:starterSkills);
    Check(wisdomRoster.Create(9776,1,0,9776,"WisdomProof",1,new(10,0),100,mageAppearance,mageKit)==Outcome.Ok,
        "native WisdomMastery test character");
    var wisdomSave=wisdomStore.Load(9776)!;
    var wisdomStats=classCatalog.Find(16,13)??throw new InvalidDataException("Missing native Mage level");
    wisdomStore.Save(wisdomSave with {Level=13,Experience=xpBands.At(13).PreviousExperience,
        Hp=wisdomStats.MaxHp,MaxHp=wisdomStats.MaxHp,Spirit=new CharacterSpirit(2,wisdomStats.MaxSp),
        Inventory=new CharacterInventory(wisdomSave.Inventory!.Cells.Concat(new[]{new CharacterItemCell(9,20,wisdomScroll.Id,1),new CharacterItemCell(9,21,wisdomScroll.Id,1)}).ToArray())});
    Check(wisdomRoster.Connect(9776,1,0,9776,out var wisdomRouteMaybe)==Outcome.Ok && wisdomRouteMaybe.HasValue,
        "native passive learning fixture reaches zone");
    var wisdomRoute=wisdomRouteMaybe.GetValueOrDefault();
    var wisdomBefore=wisdomWorld.Capture(wisdomRoute);
    Check(wisdomRoster.LearnOwnedSkillScroll(9776,1,wisdomRoute,20,itemCatalog,out var learnedWisdom,out var wasPassive)==Outcome.Ok &&
          wasPassive&&learnedWisdom==wisdomRank.Id &&
          wisdomWorld.Capture(wisdomRoute).Spirit==new CharacterSpirit(2,wisdomBefore.Spirit!.Value.Maximum+55) &&
          wisdomStore.Load(9776) is {} wisdomPersisted && wisdomPersisted.LearnedPassiveSkills!.Contains(wisdomRank.Id) &&
          wisdomPersisted.Inventory!.Cells.Where(c=>c.Box==9&&c.ItemId==wisdomScroll.Id).Single().Slot==21 &&
          wisdomRoster.CheckOwnedSkillScroll(9776,1,wisdomRoute,21,itemCatalog,out _,out _)==0x70B,
          "native WisdomMastery scroll consumes once, grants typed possession and MaxSP atomically");
    Check(starterSkills.AmbiguousIds.SequenceEqual(new ushort[]{9034}),
          "original duplicate active skill identified without discarding unrelated definitions");
    bool ambiguousSkill=false;
    try { starterSkills.Classify(fighterKit! with { SkillIds=new ushort[]{9034} }); }
    catch(InvalidDataException) { ambiguousSkill=true; }
    Check(ambiguousSkill,"ambiguous skill refused when requested by starter kit");
    var learnedProjection=ZoneStarterSkillsCodec.Encode(archerRoster.List(935,1).Single(),
        archerRoster.CaptureOwned(935,1,archerRoute)!.Value,starterSkills);
    var learnedActive=learnedProjection[0].ReadBody<FiestaLibReloaded.Networking.Structs.PROTO_NC_CHAR_CLIENT_SKILL_CMD>();
    Check(learnedActive.skill.chrregnum==99 && learnedActive.skill.skill.Count(s=>s.skillid==4000)==1 &&
        learnedActive.skill.skill.All(s=>s.skillid!=4020),
        "reconnected learned skill is advertised once in original active skill packet");
    var classified=starterSkills.Classify(fighterKit!);
    Check(classified.Active.Concat(classified.Passive).Order().SequenceEqual(fighterKit!.SkillIds.Order()) &&
          classified.Active.Count+classified.Passive.Count==25,"starter skills classified against original tables");
    var skillPackets=initialSession.BuildInitialSkillPackets(starterSkills);
    var activeSkills=skillPackets[0].ReadBody<FiestaLibReloaded.Networking.Structs.PROTO_NC_CHAR_CLIENT_SKILL_CMD>();
    Check(skillPackets.Count==2 && skillPackets[0].Opcode==0x103D &&
          skillPackets[0].Payload.Length==10+12*classified.Active.Count &&
          activeSkills.skill.chrregnum==14 && activeSkills.skill.number==classified.Active.Count &&
          activeSkills.skill.skill.Select(s=>s.skillid).SequenceEqual(classified.Active),
          "active starter skills decoded by FiestaLib");
    Check(skillPackets[1].Opcode==0x103E && skillPackets[1].Payload.Length==2+2*classified.Passive.Count &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(skillPackets[1].Payload.Span)==classified.Passive.Count,
          "native passive packet has matching list count");
    bool unknownSkill=false;
    try { starterSkills.Classify(fighterKit! with { SkillIds=new ushort[]{ushort.MaxValue} }); }
    catch(InvalidDataException) { unknownSkill=true; }
    Check(unknownSkill,"unknown starter skill refused");

    var starterCells=ZoneStarterInventoryCodec.Cells(fighterKit!);
    Check(starterCells.Count==2 && starterCells.Single(c=>c.Box==8).ItemId==250 &&
          starterCells.Single(c=>c.Box==8).Slot==fighterKit!.WeaponSlot &&
          starterCells.Single(c=>c.Box==9).Slot==0,"starter weapon equipped once and other item assigned to bag");
    // Move the real owned bag cell before projection, then restore the starting fixture.
    Check(roster.MoveOwnedBagStack(404,1,initialRoute!.Value,0,7)==Outcome.Ok,
          "owned persistent bag cell moved before transport projection");
    var movedPackets=initialSession.BuildInitialInventoryPackets(Na2016CapturedStarterAttributes.Resolve);
    Check(movedPackets[0].Payload.Span[0]==1 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(movedPackets[0].Payload.Span[4..])==(9<<10|7),
          "inventory transport reflects current bag slot, not the starter slot");
    Check(roster.MoveOwnedBagStack(404,1,initialRoute.Value,7,0)==Outcome.Ok,
          "owned bag cell restored for existing entry fixture");
    var owned=initialSession.ListCharacters().Single(c=>c.CharacterId==14);
    var currentState=roster.CaptureOwned(404,1,initialRoute.Value)!.Value;
    var emptyWorn=new CharacterInventory(new CharacterItemCell[]{new(9,0,46003,1),new(9,1,250,1)});
    var emptyAppearance=ZoneMapLoadCodec.EncodeInitialEquipment(owned,currentState,emptyWorn);
    Check(emptyAppearance.Count==29 && emptyAppearance.All(p=>p.Opcode==0x1C04),
          "unequipped weapon is not recreated in appearance");
    var oldGear=new CharacterEquipmentParameters(11,19,23,29,31,37,41,43,47,53);
    var newGear=oldGear with {WcMin=0,Ac=32,MagicEvasion=0};
    var changedGear=ZoneMapLoadCodec.EncodeEquipmentParameterChange(oldGear,newGear);
    Check(changedGear is not null && changedGear.Opcode==0x1035 &&
        changedGear.Payload.Span.SequenceEqual(Convert.FromHexString("03060000000008200000000F00000000")) &&
        ZoneMapLoadCodec.EncodeEquipmentParameterChange(oldGear,oldGear) is null,
        "native gear delta contains changed absolute totals including zero, no primary or free stats");
    var alternateWorn=new CharacterInventory(new CharacterItemCell[]{new(8,12,251,1)});
    var alternateAppearance=ZoneMapLoadCodec.EncodeInitialEquipment(owned,currentState,alternateWorn);
    Check(alternateAppearance.Count==30 && alternateAppearance[^1].Opcode==0x1C05 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(alternateAppearance[^1].Payload.Span[2..])==251,
          "appearance uses the current plain weapon identifier (synthetic cell)");
    bool missingAttributes=false;
    try { initialSession.BuildInitialInventoryPackets(_=>null); }
    catch(InvalidDataException) { missingAttributes=true; }
    Check(missingAttributes,"missing item attributes refused instead of clearing inventory");
    bool badWeaponLength=false;
    try { initialSession.BuildInitialInventoryPackets(c=>c.Box==8?new byte[64]:new byte[]{(byte)c.Lot}); }
    catch(InvalidDataException) { badWeaponLength=true; }
    Check(badWeaponLength,"equipped starter weapon rejects incorrect NA2016 attribute length");
    // Synthetic attribute data only: this tests the variable-length envelope, not the item-specific format.
    var itemPackets=initialSession.BuildInitialInventoryPackets(c=>c.Box==8?new byte[65]:new byte[]{(byte)c.Lot});
    Check(itemPackets.Count==4 && itemPackets.All(p=>p.Opcode==0x1047) &&
          itemPackets.Select(p=>p.Payload.Span[1]).SequenceEqual(new byte[]{9,8,12,15}) &&
          itemPackets.All(p=>p.Payload.Span[2]==1),"inventory box order and clear flag");
    var weaponBody=itemPackets[1].Payload.ToArray();
    Check(weaponBody.Length==73 && weaponBody[0]==1 && weaponBody[3]==69 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(weaponBody.AsSpan(4))==(8<<10|fighterKit!.WeaponSlot) &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(weaponBody.AsSpan(6))==250,
          "variable-length inventory envelope and equipped location");
    Check(itemPackets[2].Payload.Span.SequenceEqual(new byte[]{0,12,1}) &&
          itemPackets[3].Payload.Span.SequenceEqual(new byte[]{0,15,1}),"inactive inventory boxes empty");
    var mapComplete=new FiestaLibReloaded.Networking.FiestaPacket(0x1803,Array.Empty<byte>());
    var scrollTiming=combatSkillCatalog.ScrollUseTiming ?? throw new Exception("Missing original UseSkill row");
    Console.WriteLine($"UseSkill {scrollTiming.Id}: cast={scrollTiming.CastTimeMs}ms cooldown={scrollTiming.CooldownMs}ms moving={scrollTiming.IsMovingSkill}");
    Check(Na2016PlainStarterAttributes.Resolve(itemCatalog,new InitialItemCell(9,10,6200,1))
        is {Length:1} scrollAttr && scrollAttr[0]==0,
        "native skill-scroll has one padding byte, not a weapon or quantity layout");
    var potionTiming=combatSkillCatalog.PotionUseTiming ?? throw new Exception("Missing original UsePotion row");
    Console.WriteLine($"UsePotion {potionTiming.Id}: cast={potionTiming.CastTimeMs}ms cooldown={potionTiming.CooldownMs}ms moving={potionTiming.IsMovingSkill}");
    Check(potionTiming.Id!=scrollTiming.Id && potionTiming.CastTimeMs>=0 && potionTiming.CooldownMs>=0,
        "native potion timing is resolved independently from UseSkill");
    var hpDef=itemCatalog.FindByIndex("BestLowHpPotion") ?? throw new Exception("Missing HP potion");
    var spDef=itemCatalog.FindByIndex("BestLowSpPotion") ?? throw new Exception("Missing SP potion");
    byte potionLevel=Enumerable.Range(1,120).Select(n=>(byte)n).First(n=>
        itemCatalog.CanUse(hpDef.Id,1,n) && itemCatalog.CanUse(spDef.Id,1,n) &&
        classCatalog.Find(1,n) is {MaxHp:>1,MaxSp:>0});
    var potionStats=classCatalog.Find(1,potionLevel)!;
    var potionRoot=Path.Combine(root,"direct-potion");
    var potionStore=new JsonCombatCharacterStore(potionRoot);
    var potionRoster=new AccountCharacterRoster(potionRoot,SpellWorld(),potionStore,xpBands,
        classStats:classCatalog,combatSkills:combatSkillCatalog);
    if(potionRoster.Create(941,1,0,110,"PotionFighter",1,new(10,0),potionStats.MaxHp,basicAppearance,fighterKit)!=Outcome.Ok)
        throw new Exception("Missing potion character");
    var potionSaved=potionStore.Load(110)!;
    potionStore.Save(potionSaved with {Level=potionLevel,Experience=xpBands.At(potionLevel).PreviousExperience,
        Hp=potionStats.MaxHp-1,MaxHp=potionStats.MaxHp,Spirit=new CharacterSpirit(potionStats.MaxSp-1,potionStats.MaxSp),
        Inventory=new CharacterInventory(potionSaved.Inventory!.Cells.Concat(new[]{
            new CharacterItemCell(9,20,hpDef.Id,2),new CharacterItemCell(9,21,spDef.Id,1)}).ToArray())});
    if(potionRoster.Connect(941,1,0,121,out var potionRouteValue)!=Outcome.Ok || potionRouteValue is null)
        throw new Exception("Missing potion route");
    var potionRoute=potionRouteValue.Value;
    Check(potionRoster.CheckOwnedPotion(941,1,potionRoute,20,itemCatalog,0,out var checkedHp)==0x700 &&
        checkedHp==hpDef.Id &&
        potionRoster.ConsumeOwnedPotion(942,1,potionRoute,20,hpDef.Id,itemCatalog,0)==Outcome.Missing &&
        potionRoster.ConsumeOwnedPotion(941,1,potionRoute,20,spDef.Id,itemCatalog,0)==Outcome.Invalid &&
        potionStore.Load(110)!.Inventory!.Cells.Any(c=>c.Slot==20 && c.Box==9 && c.Lot==2),
        "potion precheck rejects wrong ownership and item identity without consumption");
    Check(potionRoster.ConsumeOwnedPotion(941,1,potionRoute,20,hpDef.Id,itemCatalog,0)==Outcome.Ok &&
        potionRoster.CaptureOwned(941,1,potionRoute)!.Value.State.Hp==potionStats.MaxHp &&
        potionStore.Load(110) is { } healed && healed.Hp==potionStats.MaxHp &&
        healed.Inventory!.Cells.Any(c=>c.Box==9 && c.Slot==20 && c.Lot==1),
        "HP recovery caps at max and persists the new lot atomically");
    Check(potionRoster.CheckOwnedPotion(941,1,potionRoute,20,itemCatalog,0,out _)==0x713 &&
        potionRoster.ConsumeOwnedPotion(941,1,potionRoute,20,hpDef.Id,itemCatalog,0)==Outcome.Invalid &&
        potionStore.Load(110)!.Inventory!.Cells.Any(c=>c.Box==9 && c.Slot==20 && c.Lot==1),
        "full HP refuses item use with native result and preserves the remaining potion");
    Check(potionRoster.ConsumeOwnedPotion(941,1,potionRoute,21,spDef.Id,itemCatalog,(potionTiming.CooldownMs+99)/100)==Outcome.Ok &&
        potionRoster.CaptureOwned(941,1,potionRoute)!.Value.Spirit?.Current==potionStats.MaxSp &&
        potionStore.Load(110) is { } restored && restored.Spirit?.Current==potionStats.MaxSp &&
        !restored.Inventory!.Cells.Any(c=>c.Box==9 && c.Slot==21),
        "SP recovery and final cell removal persist together");
    Check(potionRoster.Disconnect(941,1,potionRoute)==Outcome.Ok &&
        potionRoster.Connect(941,1,0,122,out var potionAgain)==Outcome.Ok && potionAgain is { } again &&
        potionRoster.CaptureOwned(941,1,again) is { } recovered &&
        recovered.State.Hp==potionStats.MaxHp && recovered.Spirit?.Current==potionStats.MaxSp &&
        potionRoster.ConsumeOwnedPotion(941,1,potionRoute,20,hpDef.Id,itemCatalog,0)==Outcome.Missing &&
        potionRoster.Disconnect(941,1,again)==Outcome.Ok,
        "reconnect retains recovery and stale identity cannot consume");
    // The same domain is now used by the existing 3015/3019 dispatcher.
    int potionDelay=(potionTiming.CooldownMs+99)/100;
    Check(potionTiming is {Id:29203,CastTimeMs:0,CooldownMs:3000},
        "original UsePotion timing is exactly zero cast and thirty simulation ticks");
    var potionFixture=potionStore.Load(110)!;
    potionStore.Save(potionFixture with {Hp=potionStats.MaxHp-1,
        Spirit=new CharacterSpirit(potionStats.MaxSp-1,potionStats.MaxSp),SkillCooldowns=null,
        Inventory=new CharacterInventory(potionFixture.Inventory!.Cells.Where(c=>c.Box!=9||c.Slot!=20)
            .Concat(new[]{new CharacterItemCell(9,20,hpDef.Id,2),new CharacterItemCell(9,21,spDef.Id,1)}).ToArray())});
    var potionManager=new WorldSessions(transfers,potionRoster,1);
    var potionSession=potionManager.Open(transfers.Issue(new WorldTransferIdentity(941,"potionfighter",1)),"potionfighter")
        ?? throw new Exception("Missing potion session");
    var potionReservation=potionSession.PrepareZoneEntry(0) ?? throw new Exception("Missing potion reservation");
    if(potionSession.RedeemZoneEntry(potionReservation,1,out var wirePotionRoute)!=Outcome.Ok || wirePotionRoute is null)
        throw new Exception("Missing loaded potion route");
    var potionSettings=new ZoneInventorySettings(cell=>Na2016PlainStarterAttributes.Resolve(itemCatalog,cell),itemCatalog);
    _=potionSession.PrepareInitialZoneBurst(_=>"RouN",starterSkills,potionSettings.Attributes);
    if(!potionSession.MarkZoneLoadSent(wirePotionRoute.Value) || !potionSession.CompleteZoneLoad(mapComplete))
        throw new Exception("Missing potion zone load");
    var hpRequest=new FiestaLibReloaded.Networking.FiestaPacket(0x3015,new byte[]{20,9});
    var spRequest=new FiestaLibReloaded.Networking.FiestaPacket(0x3015,new byte[]{21,9});
    int potionNow=2*potionDelay;
    Check(potionSession.TryHandleSkillScrollUse(hpRequest,potionSettings,potionNow,out var potionStart) &&
        potionStart.Count==0 &&
        potionSession.TryHandleSkillScrollUse(spRequest,potionSettings,potionNow,out var potionBusy) &&
        potionBusy.Single().Payload.Span[0]==0x0E &&
        potionSession.TryHandleItemUseAbort(new FiestaLibReloaded.Networking.FiestaPacket(0x3019,Array.Empty<byte>()),out _) &&
        potionSession.TickSkillScroll(potionSettings,potionNow).Count==0 &&
        potionStore.Load(110)!.Hp==potionStats.MaxHp-1,
        "shared native item reservation and abort leave both potions unconsumed");
    Check(potionSession.TryHandleSkillScrollUse(hpRequest,potionSettings,potionNow,out var potionAccept) &&
        potionAccept.Count==0,"native HP potion request reaches item-use reservation");
    var hpReplies=potionSession.TickSkillScroll(potionSettings,potionNow);
    Check(hpReplies.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x301A,0x3001,0x3016,0x240E}) &&
        hpReplies[0].Payload.IsEmpty && hpReplies[1].Payload.Span[^1]==1 &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(hpReplies[2].Payload.Span)==0x700 &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(hpReplies[3].Payload.Span)==(uint)potionStats.MaxHp &&
        potionStore.Load(110)!.SkillCooldowns?.GetValueOrDefault(potionTiming.Id)==potionDelay,
        "HP item completion updates lot, native acknowledgement, ordered HP and persistent cooldown");
    Check(potionSession.TryHandleSkillScrollUse(spRequest,potionSettings,potionNow+potionDelay-1,out var potionCooling) &&
        potionCooling.Single().Payload.Span[0]==0x0D &&
        potionStore.Load(110)!.Inventory!.Cells.Any(c=>c.Box==9 && c.Slot==21),
        "HP and SP potions share the native cooldown before its exact boundary");
    Check(potionSession.TryHandleSkillScrollUse(spRequest,potionSettings,potionNow+potionDelay,out var potionSpStart) &&
        potionSpStart.Count==0,"SP potion becomes usable at the cooldown boundary");
    var spReplies=potionSession.TickSkillScroll(potionSettings,potionNow+potionDelay);
    Check(spReplies.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x301A,0x3001,0x3016,0x240F}) &&
        spReplies[1].Payload.Span[^2..].SequenceEqual(new byte[]{255,255}) &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(spReplies[3].Payload.Span)==(uint)potionStats.MaxSp &&
        potionStore.Load(110)!.Spirit?.Current==potionStats.MaxSp,
        "SP item completion clears last cell and emits authoritative SP update");
    Check(potionSession.Close()==Outcome.Ok &&
        potionRoster.Connect(941,1,0,123,out var resumedPotionRoute)==Outcome.Ok && resumedPotionRoute is { } resumedPotion &&
        potionRoster.CaptureOwned(941,1,resumedPotion)!.Value.State.Hp==potionStats.MaxHp &&
        potionStore.Load(110)!.SkillCooldowns?.GetValueOrDefault(potionTiming.Id)==potionDelay &&
        potionRoster.Disconnect(941,1,resumedPotion)==Outcome.Ok,
        "wire recovery and cooldown survive session close and reconnect");
    var scrollRoot=Path.Combine(root,"archer-wire-scroll");
    var scrollWorld=SpellWorld(targetHp:500,movementEnabled:true);
    var scrollStore=new JsonCombatCharacterStore(scrollRoot);
    var scrollRoster=new AccountCharacterRoster(scrollRoot,scrollWorld,scrollStore,xpBands,
        classStats:classCatalog,combatSkills:combatSkillCatalog);
    if(scrollRoster.Create(937,1,0,101,"ScrollArcher",1,new(10,0),archerStats.MaxHp,basicAppearance with {Class=11},archerKit)!=Outcome.Ok)
        throw new Exception("Missing wire scroll archer");
    var scrollSaved=scrollStore.Load(101)!;
    Check(scrollSaved.Money==archerKit.Money,"new wallet uses the original creation grant");
    scrollStore.Save(scrollSaved with {Money=100,Level=3,Experience=xpBands.At(3).PreviousExperience,
        Spirit=new CharacterSpirit(archerStats.MaxSp,archerStats.MaxSp),
        Inventory=new CharacterInventory(scrollSaved.Inventory!.Cells.Concat(new[]{
            new CharacterItemCell(9,10,6200,1),new CharacterItemCell(9,11,6200,1),
            new CharacterItemCell(9,12,6220,1)}).ToArray())});
    var scrollManager=new WorldSessions(transfers,scrollRoster,1);
    var scrollSession=scrollManager.Open(transfers.Issue(new WorldTransferIdentity(937,"scrollarcher",1)),"scrollarcher")
        ?? throw new Exception("Missing scroll session");
    var scrollReservation=scrollSession.PrepareZoneEntry(0) ?? throw new Exception("Missing scroll reservation");
    if(scrollSession.RedeemZoneEntry(scrollReservation,1,out var scrollRoute)!=Outcome.Ok || scrollRoute is null)
        throw new Exception("Missing scroll route");
    var scrollSettings=new ZoneInventorySettings(cell=>Na2016PlainStarterAttributes.Resolve(itemCatalog,cell),itemCatalog);
    var scrollInitial=scrollSession.PrepareInitialZoneBurst(_=>"RouN",starterSkills,scrollSettings.Attributes);
    Check(System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(scrollInitial[0].Payload.Span[58..])==100 &&
        scrollRoster.CaptureOwned(937,1,scrollRoute.Value)!.Value.Money==100,
        "initial wire balance comes from the current saved wallet, not creation defaults");
    Check(itemCatalog.Find(6200) is {BuyPrice:41,BuyDemandLevel:0} or {BuyPrice:41,BuyDemandLevel:<=3},
        "original Aimed Shot buy price and purchase-level field are loaded");
    Check(scrollRoster.PurchaseOwnedMerchantScroll(938,1,scrollRoute.Value,6200,itemCatalog,48,out _)==Outcome.Missing &&
        scrollRoster.PurchaseOwnedMerchantScroll(937,1,scrollRoute.Value,6320,itemCatalog,48,out _)==Outcome.Invalid &&
        scrollStore.Load(101)!.Money==100,"wrong owner and insufficient funds cannot debit the wallet");
    Check(scrollRoster.PurchaseOwnedMerchantScroll(937,1,scrollRoute.Value,6200,itemCatalog,48,out var purchased)==Outcome.Ok &&
        purchased is {ItemId:6200,Lot:1,Box:9} && scrollStore.Load(101)!.Money==59 &&
        scrollStore.Load(101)!.Inventory!.Cells.Contains(purchased) &&
        scrollRoster.CaptureOwned(937,1,scrollRoute.Value)!.Value.Money==59,
        "trusted merchant debit and original scroll persist in one snapshot");
    Check(scrollRoster.PurchaseOwnedMerchantScroll(937,1,scrollRoute.Value,6200,itemCatalog,1,out _)==Outcome.Full &&
        scrollRoster.PurchaseOwnedMerchantScroll(937,1,scrollRoute.Value,6220,itemCatalog,48,out _)==Outcome.Invalid &&
        scrollStore.Load(101)!.Money==59,"full bag or insufficient funds leaves balance unchanged");
    if(!scrollSession.MarkZoneLoadSent(scrollRoute.Value) || !scrollSession.CompleteZoneLoad(mapComplete))
        throw new Exception("Missing loaded scroll session");
    var scrollReq=new FiestaLibReloaded.Networking.FiestaPacket(0x3015,new byte[]{10,9});
    int scrollDue=scrollTiming.CastTimeMs/100;
    Check(!scrollSession.TryHandleSkillScrollUse(new FiestaLibReloaded.Networking.FiestaPacket(0x3015,new byte[]{10}),scrollSettings,0,out _) &&
        scrollSession.TryHandleSkillScrollUse(new FiestaLibReloaded.Networking.FiestaPacket(0x3015,new byte[]{10,8}),scrollSettings,0,out var wrongBox) &&
        wrongBox.Single().Payload.Span.SequenceEqual(new byte[]{2,7,255,255,8}),
        "item use has exact two-byte request and semantic invalid-box response");
    Check(scrollSession.TryHandleSkillScrollUse(new FiestaLibReloaded.Networking.FiestaPacket(0x3015,new byte[]{12,9}),scrollSettings,0,out var wrongLevel) &&
        wrongLevel.Single().Opcode==0x3016 && wrongLevel.Single().Payload.Span.SequenceEqual(new byte[]{8,7,0x4C,0x18,9}),
        "original item level refusal preserves the item and native five-byte ack");
    Check(scrollSession.TryHandleSkillScrollUse(scrollReq,scrollSettings,0,out var scrollStart) && scrollStart.Count==0 &&
        (scrollDue==0 || scrollSession.TickSkillScroll(scrollSettings,scrollDue-1).Count==0) &&
        scrollStore.Load(101)!.Inventory!.Cells.Any(c=>c.Box==9 && c.Slot==10),
        "UseSkill data controls delay; no learning or consumption at request");
    Check(scrollSession.TryHandleItemUseAbort(new FiestaLibReloaded.Networking.FiestaPacket(0x3019,Array.Empty<byte>()),out var scrollAbort) &&
        scrollAbort.Count==0 && scrollSession.TickSkillScroll(scrollSettings,scrollDue).Count==0 &&
        scrollStore.Load(101)!.Inventory!.Cells.Any(c=>c.Box==9 && c.Slot==10),
        "native item-use abort cancels the pending scroll without consuming it");
    Check(scrollSession.TryHandleSkillScrollUse(scrollReq,scrollSettings,0,out _) &&
        scrollSession.TryHandleSkillScrollUse(scrollReq,scrollSettings,0,out var scrollBusy) &&
        scrollBusy.Single().Payload.Span.SequenceEqual(new byte[]{14,7,0x38,0x18,9}),
        "repeated in-flight item use is refused without replacing the reservation");
    var scrollReplies=scrollSession.TickSkillScroll(scrollSettings,scrollDue);
    Check(scrollReplies.Select(x=>(int)x.Opcode).SequenceEqual(new[]{0x301A,0x3001,0x3016,0x4804}) &&
        scrollReplies[0].Payload.IsEmpty &&
        scrollReplies[1].Payload.Span.SequenceEqual(new byte[]{10,36,10,36,255,255}) &&
        scrollReplies[2].Payload.Span.SequenceEqual(new byte[]{0,7,0x38,0x18,9}) &&
        scrollReplies[3].Payload.Span.SequenceEqual(new byte[]{0xA0,0x0F,0}),
        "scroll completion emits exact native completion, cell clear, item ack and active skill learned");
    Check(scrollStore.Load(101)!.LearnedSkills!.Count(id=>id==4000)==1 &&
        !scrollStore.Load(101)!.Inventory!.Cells.Any(c=>c.Box==9 && c.Slot==10) &&
        scrollSession.TickSkillScroll(scrollSettings,scrollDue).Count==0 &&
        scrollSession.TryHandleSkillScrollUse(new FiestaLibReloaded.Networking.FiestaPacket(0x3015,new byte[]{11,9}),scrollSettings,scrollDue,out var duplicateScroll) &&
        duplicateScroll.Single().Payload.Span.SequenceEqual(new byte[]{11,7,0x38,0x18,9}) &&
        scrollStore.Load(101)!.Inventory!.Cells.Any(c=>c.Box==9 && c.Slot==11),
        "wire learning persists both changes exactly once and duplicate refusal preserves second scroll");
    Check(scrollSession.Close()==Outcome.Ok && scrollStore.Load(101)!.Money==59,
        "wire scroll session closes durably with purchased balance");
    if(scrollRoster.Connect(937,1,0,111,out var walletRoute)!=Outcome.Ok || walletRoute is null)
        throw new Exception("Missing wallet reconnect");
    Check(scrollRoster.CaptureOwned(937,1,walletRoute.Value)!.Value.Money==59 &&
        scrollRoster.Disconnect(937,1,walletRoute.Value)==Outcome.Ok,
        "reconnect retains spent balance without restoring creation grant");
    scrollStore.Save(scrollStore.Load(101)! with {Money=0});
    if(scrollRoster.Connect(937,1,0,112,out var emptyWallet)!=Outcome.Ok || emptyWallet is null)
        throw new Exception("Missing empty wallet reconnect");
    Check(scrollRoster.CaptureOwned(937,1,emptyWallet.Value)!.Value.Money==0 &&
        scrollRoster.Disconnect(937,1,emptyWallet.Value)==Outcome.Ok && scrollStore.Load(101)!.Money==0,
        "zero money survives reconnect rather than migrating to starter funds");
    scrollStore.Save(scrollStore.Load(101)! with {Money=null});
    if(scrollRoster.Connect(937,1,0,113,out var legacyWallet)!=Outcome.Ok || legacyWallet is null)
        throw new Exception("Missing legacy wallet reconnect");
    Check(scrollRoster.CaptureOwned(937,1,legacyWallet.Value)!.Value.Money==archerKit.Money &&
        scrollRoster.Disconnect(937,1,legacyWallet.Value)==Outcome.Ok &&
        scrollStore.Load(101)!.Money==archerKit.Money,
        "legacy absent wallet migrates from historical kit only");
    Check(!initialSession.IsZoneLoaded && !initialSession.CompleteZoneLoad(mapComplete),
          "early map completion rejected");
    bool incompleteBurst=false;
    try { initialSession.PrepareInitialZoneBurst(_=>"RouN",starterSkills,_=>null); }
    catch(InvalidDataException) { incompleteBurst=true; }
    Check(incompleteBurst && !initialSession.MarkZoneLoadSent(initialRoute!.Value),
          "missing attributes cannot prepare or authorize the burst");
    // Synthetic attribute data for integration only, not a production provider.
    var burst=initialSession.PrepareInitialZoneBurst(_=>"RouN",starterSkills,
        c=>c.Box==8?new byte[65]:new byte[]{(byte)c.Lot});
    Check(burst.Select(p=>(int)p.Opcode).SequenceEqual(new int[]{0x1038,0x1039,0x103A,0x103B,0x10CE,0x10D7,
          0x103D,0x103E,0x1047,0x1047,0x1047,0x1047,0x1049,0x104A,0x1048,0x10DE,0x441E,0x1802}),
          "initial burst order matches documented NA2016 sequence");
    Check(burst[2].Payload.Span.SequenceEqual(new byte[]{14,0,0,0,1,0}) &&
          burst[3].Payload.Span.SequenceEqual(new byte[]{14,0,0,0,0,0,12,0,0,0,0,0}) &&
          burst[14].Payload.Span.SequenceEqual(new byte[]{255,255,255,255}) &&
          burst[15].Payload.Span.SequenceEqual(new byte[16]),
          "initial absent quest, group and disabled coin state encoded explicitly");
    bool repeatedBurst=false;
    try { initialSession.PrepareInitialZoneBurst(_=>"RouN",starterSkills,_=>null); }
    catch(InvalidOperationException) { repeatedBurst=true; }
    Check(repeatedBurst,"prepared burst cannot be replaced");
    bool earlySight=false;
    try { initialSession.BuildInitialMobSight(10000,_=>300); }
    catch(InvalidOperationException) { earlySight=true; }
    Check(earlySight,"mob sight refused before completed map load");
    var loadAck=burst[^1];
    var loadBody=loadAck.Payload.ToArray();
    Check(loadAck.Opcode==0x1802 && loadBody.Length==242 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(loadBody)==initialRoute!.Value.Identity.Handle &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(loadBody.AsSpan(146))==52 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(loadBody.AsSpan(150))==10 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(loadBody.AsSpan(234))==6888 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(loadBody.AsSpan(238))==7045,
          "map load acknowledgement exact layout and initial parameters");
    Check(!initialSession.CompleteZoneLoad(mapComplete) &&
          !initialSession.MarkZoneLoadSent(initialRoute!.Value with {MapId=2}),
          "prepared acknowledgement does not authorize completion or another route");
    Check(initialSession.MarkZoneLoadSent(initialRoute!.Value) &&
          !initialSession.MarkZoneLoadSent(initialRoute!.Value) &&
          !initialSession.CompleteZoneLoad(new FiestaLibReloaded.Networking.FiestaPacket(0x1803,new byte[]{0})) &&
          !initialSession.CompleteZoneLoad(new FiestaLibReloaded.Networking.FiestaPacket(0x1802,Array.Empty<byte>())),
          "only exact completion after trusted send notification accepted");
    Check(initialSession.CompleteZoneLoad(mapComplete,out var equipment,out var movement,out var refresh) && initialSession.IsZoneLoaded &&
          !initialSession.CompleteZoneLoad(mapComplete,out var duplicateEquipment,out var duplicateMovement,out var duplicateRefresh) &&
          duplicateEquipment.Count==0 && duplicateMovement.Count==0 && duplicateRefresh.Count==0,
          "map completion accepted exactly once");
    Check(movement.Count==1 && movement[0].Opcode==0x203E &&
          movement[0].Payload.Span.SequenceEqual(new byte[]{33,0,127,0}),
          "post-load NA2016 walk and run speed payload");
    Check(equipment.Count==30 && equipment.Take(29).All(p=>p.Opcode==0x1C04 && p.Payload.Length==3) &&
          equipment.Take(29).Select(p=>(int)p.Payload.Span[2]).SequenceEqual(Enumerable.Range(1,29)) &&
          equipment.Take(29).All(p=>System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(p.Payload.Span)==initialRoute!.Value.Identity.Handle),
          "post-load equipment clears all 29 slots for the owned handle");
    var worn=equipment[29].Payload.ToArray();
    Check(equipment[29].Opcode==0x1C05 && worn.Length==9 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(worn)==initialRoute!.Value.Identity.Handle &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(worn.AsSpan(2))==250 &&
          worn[4]==0 && worn[5]==fighterKit!.WeaponSlot && worn[6]==255 && worn[7]==255 && worn[8]==0,
          "post-load equipped starter weapon appearance");

    Check(refresh.Select(p=>(int)p.Opcode).SequenceEqual(new int[]{0x1035,0x240E,0x240F,0x245F}),
          "post-load parameter refresh packet order");
    var paramBody=refresh[0].Payload.ToArray();
    Check(paramBody.Length==141 && paramBody[0]==28 && paramBody[1]==0x10 && paramBody[6]==0x11 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(paramBody.AsSpan(2))==52 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(paramBody.AsSpan(7))==10 &&
          Enumerable.Range(2,26).All(i=>
          {
              byte flag=paramBody[1+5*i];
              uint expected=flag<=0x0F
                  ? System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(loadBody.AsSpan(22+8*flag)) : 0u;
              return System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(paramBody.AsSpan(2+5*i))==expected;
          }),
          "post-load refresh uses initial HP/SP with provisional remaining parameters");
    Check(refresh[1].Payload.Span.SequenceEqual(new byte[]{52,0,0,0,1,0}) &&
          refresh[2].Payload.Span.SequenceEqual(new byte[]{10,0,0,0}) &&
          refresh[3].Payload.Span.SequenceEqual(new byte[4]),
          "post-load HP SP LP exact payload sizes and values");
    Check(initialSession.BuildInitialMobSight(1,_=>300).Count==0,
          "initial mob sight excludes out-of-range mobs");
    var sight=initialSession.BuildInitialMobSight(10000,_=>300);
    Check(sight.Count==1 && sight[0].Opcode==0x1C09 && sight[0].Payload.Length==150 &&
          sight[0].Payload.Span[0]==1 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(sight[0].Payload.Span[1..])==300 &&
          sight[0].Payload.Span[3]==2 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(sight[0].Payload.Span[4..])==0 &&
          sight[0].Payload.Span[148]==2,
          "visible live mob uses mapped handle and valid zero definition ID");
    var many=Enumerable.Range(1,29).Select(i=>new VisibleMob(i,0,new(10,20))).ToArray();
    var batches=ZoneSightCodec.EncodeMobs(many,100,i=>(ushort)(200+i));
    Check(batches.Count==2 && batches[0].Payload.Length==1+28*149 &&
          batches[1].Payload.Length==150 && batches[0].Payload.Span[0]==28 &&
          batches[1].Payload.Span[0]==1,"mob sight batches at most 28");
    bool collision=false;
    try { ZoneSightCodec.EncodeMobs(many,100,_=>300); }
    catch(InvalidDataException) { collision=true; }
    Check(collision && roster.CaptureOwnedVisibleMobs(999,1,initialRoute!.Value,10000) is null,
          "duplicate mapped mob handles and unowned routes refused");
    var npcMapTable=Table("MapInfo",[Col("ID",2,2),Col("MapName",9,12),Col("Name",9,32),Col("MapFolderName",9,12)],
        new Dictionary<string,object?>{["ID"]=(ushort)0,["MapName"]="RouN",["Name"]="RouN",["MapFolderName"]="RouN"},
        new Dictionary<string,object?>{["ID"]=(ushort)1,["MapName"]="Rou",["Name"]="Rou",["MapFolderName"]="Rou"});
    string npcFixture=Path.Combine(root,"sight-npc.txt");
    File.WriteAllText(npcFixture,string.Join("\n",new[]{
        "#exchange\t#\t\\x20","#delimiter\t\\x20",
        "#Table ShineNPC","#ColumnName MobName Map Coord-X Coord-Y Direct NPCMenu Role RoleArg0",
        "#Table LinkTable","#ColumnName argument MapServer MapClient Coord-X Coord-Y Direct Party",
        "#recordin ShineNPC RespawnFixture RouN 10 20 -62 0 Gate GoRou",
        "#recordin ShineNPC RespawnFixture RouN 30 40 90 1 Merchant Shop",
        "#recordin ShineNPC RespawnFixture RouN 50 60 0 0 IDGate GoRou",
        "#recordin ShineNPC RespawnFixture Rou 70 80 0 1 Merchant Shop",
        "#recordin LinkTable GoRou Rou Rou 5 6 0 1","#End"}));
    var npcCatalog=NpcPortalCatalog.FromTables(npcMapTable,Fiesta.Emu.Zone.Data.ShineTable.ParseFile(npcFixture));
    var combined=initialSession.BuildInitialSight(10000,_=>"RouN",npcCatalog,mobs,_=>300,i=>(ushort)(400+i));
    Check(combined.Count==1 && combined[0].Opcode==0x1C09 && combined[0].Payload.Length==1+3*149 &&
          combined[0].Payload.Span[0]==3,"initial sight combines one monster and two same-map NPCs, excludes special gate");
    var gateBrief=combined[0].Payload.Span.Slice(150,149).ToArray();
    Check(System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(gateBrief)==401 &&
          gateBrief[13]==149 && gateBrief[14]==1 &&
          System.Text.Encoding.ASCII.GetString(gateBrief,15,3)=="Rou" && gateBrief[51]==8,
          "ordinary portal direction and destination flag");
    var merchantBrief=combined[0].Payload.Span.Slice(299,149).ToArray();
    Check(System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(merchantBrief)==402 &&
          merchantBrief[13]==45 && merchantBrief[14]==0 &&
          merchantBrief.Skip(15).Take(99).All(v=>v==0),"ordinary NPC does not receive gate flags");
    string unsignedNpcFixture=Path.Combine(root,"sight-npc-unsigned.txt");
    File.WriteAllText(unsignedNpcFixture,File.ReadAllText(npcFixture)
        .Replace("RouN 30 40 90 1 Merchant","RouN 30 40 215 1 Merchant"));
    var unsignedNpcCatalog=NpcPortalCatalog.FromTables(npcMapTable,Fiesta.Emu.Zone.Data.ShineTable.ParseFile(unsignedNpcFixture));
    var unsignedSight=initialSession.BuildInitialSight(10000,_=>"RouN",unsignedNpcCatalog,mobs,_=>300,i=>(ushort)(400+i));
    Check(unsignedSight.Count==1 && unsignedSight[0].Payload.Span[299+13]==107 &&
          unsignedSight[0].Payload.Span[150+13]==149,"original 215-degree orientation encoded without changing negative direction");
    bool crossCollision=false;
    try { initialSession.BuildInitialSight(10000,_=>"RouN",npcCatalog,mobs,_=>300,_=>300); }
    catch(InvalidDataException) { crossCollision=true; }
    Check(crossCollision,"combined sight refuses cross-category handle collisions");
    bool badMap=false;
    try { initialSession.BuildInitialSight(10000,_=>"Unknown",npcCatalog,mobs,_=>300,i=>(ushort)(400+i)); }
    catch(InvalidDataException) { badMap=true; }
    Check(badMap,"combined sight refuses unbound catalogue map");
    var typed=initialSession.BuildInitialSight(10000,_=>"RouN",npcCatalog,mobs);
    ushort mappedMob=System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(typed[0].Payload.Span[1..]);
    ushort mappedNpc=System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(typed[0].Payload.Span[150..]);
    Check(initialSession.Handle is >=8000 and <=9499 && mappedMob is >=1 and <=7999 &&
          mappedNpc is >=17084 and <=17339,"NA2016 typed handle ranges do not overlap");
    // Real merchant table and price; synthetic NPC placement/definition for isolated wire tests.
    var shopFixture=Path.Combine(root,"wire-merchant-npc.txt");
    File.WriteAllText(shopFixture,string.Join("\n",new[]{
        "#delimiter\\t\\x20".Replace("\\t","\t"),
        "#Table ShineNPC","#ColumnName MobName Map Coord-X Coord-Y Direct NPCMenu Role RoleArg0",
        "#Table LinkTable","#ColumnName argument MapServer MapClient Coord-X Coord-Y Direct Party",
        "#recordin ShineNPC RouSkillRubi RouN 10 0 0 1 Merchant Skill",
        "#recordin ShineNPC RouSmithJames RouN 20 0 0 1 Merchant Weapon",
        "#recordin ShineNPC RouItemMctPey RouN 30 0 0 1 Merchant Item",
        "#recordin ShineNPC RouSoulMctJulia RouN 40 0 0 1 Merchant SoulStone","#End"}));
    var shopNpcs=NpcPortalCatalog.FromTables(npcMapTable,Fiesta.Emu.Zone.Data.ShineTable.ParseFile(shopFixture));
    var shopMobs=MobCatalog.FromTables(
        Make("MobInfo",ic,Info(100,"RouSkillRubi",100,1),Info(101,"RouSmithJames",100,1),Info(102,"RouItemMctPey",100,1),Info(103,"RouSoulMctJulia",100,1)),
        Make("MobInfoServer",sc,Server(100,"RouSkillRubi",0,0),Server(101,"RouSmithJames",0,0),Server(102,"RouItemMctPey",0,0),Server(103,"RouSoulMctJulia",0,0)));
    var shopWorld=SpellWorld();
    var shopRoot=Path.Combine(root,"wire-merchant");
    var shopStore=new JsonCombatCharacterStore(shopRoot);
    var shopRoster=new AccountCharacterRoster(shopRoot,shopWorld,shopStore,xpBands,classStats:classCatalog,combatSkills:combatSkillCatalog);
    if(shopRoster.Create(939,1,0,102,"ShopArcher",1,new(10,0),archerStats.MaxHp,basicAppearance with {Class=11},archerKit)!=Outcome.Ok)
        throw new Exception("Missing merchant character");
    // Test fixture supplies a previously looted stack, not money or a skill grant.
    var shopBefore=shopStore.Load(102)!;
    shopStore.Save(shopBefore with {Money=0,Level=3,Experience=xpBands.At(3).PreviousExperience,
        Spirit=new CharacterSpirit(archerStats.MaxSp,archerStats.MaxSp),
        Inventory=new CharacterInventory(shopBefore.Inventory!.Cells.Append(new CharacterItemCell(9,10,3500,8)).ToArray())});
    var shopManager=new WorldSessions(transfers,shopRoster,1);
    var shopSession=shopManager.Open(transfers.Issue(new WorldTransferIdentity(939,"shoparcher",1)),"shoparcher")
        ?? throw new Exception("Missing shop session");
    var shopReservation=shopSession.PrepareZoneEntry(0) ?? throw new Exception("Missing shop reservation");
    if(shopSession.RedeemZoneEntry(shopReservation,1,out var shopRoute)!=Outcome.Ok || shopRoute is null)
        throw new Exception("Missing shop route");
    _=shopSession.PrepareInitialZoneBurst(_=>"RouN",starterSkills,scrollSettings.Attributes);
    if(!shopSession.MarkZoneLoadSent(shopRoute.Value) || !shopSession.CompleteZoneLoad(mapComplete))
        throw new Exception("Missing shop load");
    _=shopSession.BuildInitialSight(10000,_=>"RouN",shopNpcs,shopMobs);
    var merchantSettings=new ZonePortalSettings(shopNpcs,shopMobs,_=>"RouN",_=>1,(_,_)=>false,_=>null,Merchants:merchants);
    var clickShop=new FiestaLibReloaded.Networking.FiestaPacket(0x200A,new byte[]{0xBC,0x42});
    var buyAim=new FiestaLibReloaded.Networking.FiestaPacket(0x3003,new byte[]{0x38,0x18,1,0,0,0});
    Check(shopSession.TryHandleMerchantPurchase(buyAim,merchantSettings,scrollSettings,out var noShop) &&
        noShop.Single().Payload.Span.SequenceEqual(new byte[]{4,2}) && shopStore.Load(102)!.Money==0,
        "purchase without an open merchant is refused");
    Check(shopSession.TryOpenMerchant(clickShop,merchantSettings,out var shopOpen) &&
        shopOpen.Single().Opcode==0x3C0A && shopOpen.Single().Payload.Span.SequenceEqual(ZoneMerchantCodec.SkillShop(17084,rubi).Payload.Span),
        "NPC click opens its original skill-shop list");
    Check(shopSession.TryHandleMerchantPurchase(new FiestaLibReloaded.Networking.FiestaPacket(0x3003,new byte[]{0x38,0x18,2,0,0,0}),
        merchantSettings,scrollSettings,out var badLot) && badLot.Single().Payload.Span.SequenceEqual(new byte[]{3,2}) &&
        shopStore.Load(102)!.Money==0,"unsupported multi-scroll request cannot debit funds");
    Check(itemCatalog.Find(3500) is {SellPrice:6,BelongType:0,MaxLot:50} &&
        itemCatalog.CanNpcSell(3500) && !itemCatalog.CanNpcSell(46003),
        "native sell price and BelongTypeInfo permissions are loaded");
    var sellSeven=new FiestaLibReloaded.Networking.FiestaPacket(0x3006,new byte[]{10,7,0,0,0});
    Check(ZoneMerchantCodec.TryReadSale(sellSeven,out var saleSlot,out var saleLot) &&
        saleSlot==10 && saleLot==7 &&
        !ZoneMerchantCodec.TryReadSale(new FiestaLibReloaded.Networking.FiestaPacket(0x3006,new byte[]{10}),out _,out _),
        "sale request carries native slot and lot, not a supplied price");
    Check(shopSession.TryHandleMerchantSale(new FiestaLibReloaded.Networking.FiestaPacket(0x3006,new byte[]{10,0,0,0,0}),
        merchantSettings,scrollSettings,out var zeroSale) &&
        zeroSale.Single().Opcode==0x3005 && shopStore.Load(102)!.Money==0,
        "zero quantity sale does not credit the wallet");
    Check(shopSession.TryHandleMerchantSale(sellSeven,merchantSettings,scrollSettings,out var sold) &&
        sold.Select(x=>(int)x.Opcode).SequenceEqual(new[]{0x3001,0x1033,0x3005}) &&
        sold[0].Payload.Span.SequenceEqual(new byte[]{10,36,10,36,0xAC,0x0D,1}) &&
        sold[1].Payload.Span.SequenceEqual(new byte[]{42,0,0,0,0,0,0,0}) &&
        sold[2].Payload.Span.SequenceEqual(new byte[]{0x81,3}) &&
        shopStore.Load(102)!.Money==42 &&
        shopStore.Load(102)!.Inventory!.Cells.Single(c=>c.Box==9 && c.Slot==10).Lot==1,
        "partial sale funds original scroll purchase atomically at six copper each");
    Check(shopSession.TryHandleMerchantPurchase(buyAim,merchantSettings,scrollSettings,out var bought) &&
        bought.Select(x=>(int)x.Opcode).SequenceEqual(new[]{0x3001,0x1033,0x3004}) &&
        bought[1].Payload.Span.SequenceEqual(new byte[]{1,0,0,0,0,0,0,0}) &&
        bought[2].Payload.Span.SequenceEqual(new byte[]{1,2}) &&
        shopStore.Load(102)!.Money==1 && shopStore.Load(102)!.Inventory!.Cells.Any(c=>c.ItemId==6200),
        "wire purchase commits original price, item, balance and success ack");
    Check(shopSession.TryHandleMerchantPurchase(new FiestaLibReloaded.Networking.FiestaPacket(0x3003,new byte[]{0x4C,0x18,1,0,0,0}),
        merchantSettings,scrollSettings,out var tooDear) && tooDear.Single().Payload.Span.SequenceEqual(new byte[]{11,2}) &&
        shopStore.Load(102)!.Money==1,"merchant keeps funds on insufficient balance");
    shopSession.CloseMerchant();
    Check(shopSession.TryHandleMerchantPurchase(buyAim,merchantSettings,scrollSettings,out var closedShop) &&
        closedShop.Single().Payload.Span.SequenceEqual(new byte[]{4,2}) && shopStore.Load(102)!.Money==1,
        "closing shop invalidates later purchase requests");
    ushort boughtSlot=shopStore.Load(102)!.Inventory!.Cells.Single(c=>c.ItemId==6200).Slot;
    Check(shopSession.TryHandleSkillScrollUse(new FiestaLibReloaded.Networking.FiestaPacket(0x3015,new byte[]{(byte)boughtSlot,9}),scrollSettings,0,out _) &&
        shopSession.TickSkillScroll(scrollSettings,scrollDue).Any(x=>x.Opcode==0x4804) &&
        shopStore.Load(102)!.LearnedSkills!.Contains((ushort)4000) &&
        !shopStore.Load(102)!.Inventory!.Cells.Any(c=>c.ItemId==6200) && shopStore.Load(102)!.Money==1,
        "naturally purchased scroll is learned and consumed without fixture injection");
    Check(shopSession.TryOpenMerchant(clickShop,merchantSettings,out _) &&
        shopSession.TryHandleMerchantSale(new FiestaLibReloaded.Networking.FiestaPacket(0x3006,new byte[]{10,50,0,0,0}),
        merchantSettings,scrollSettings,out var lastSale) &&
        lastSale[0].Payload.Span.SequenceEqual(new byte[]{10,36,10,36,255,255}) &&
        shopStore.Load(102)!.Money==7 &&
        !shopStore.Load(102)!.Inventory!.Cells.Any(c=>c.Box==9 && c.Slot==10),
        "oversized sale consumes only the remaining available lot");
    Check(shopSession.TryHandleMerchantSale(sellSeven,merchantSettings,scrollSettings,out var replaySale) &&
        replaySale.Single().Opcode==0x3005 && shopStore.Load(102)!.Money==7,
        "repeated sale of empty cell cannot duplicate money");
    Check(shopSession.Close()==Outcome.Ok && shopStore.Load(102)!.Money==7,"merchant scenario saves on disconnect");
    // Separate purchase fixture: explicit starting funds, real item/price/lot
    // definitions, and the same ordinary merchant session/packet path.
    var stackDef=itemOffers.Where(o=>o.ItemId.HasValue)
        .Select(o=>itemCatalog.Find(o.ItemId!.Value)).OfType<InventoryItemDefinition>()
        .First(i=>PlainMerchantItem.IsStack(i) && i.MaxLot>=3 && i.BuyPrice is >0 &&
            i.BuyDemandLevel is >=0 and <=3);
    var swordDef=itemCatalog.Find(250) ?? throw new Exception("Missing original ShortSword");
    long fixtureMoney=checked(swordDef.BuyPrice!.Value*2+stackDef.BuyPrice!.Value*(stackDef.MaxLot!.Value+10L)+100);
    var ordinarySaved=shopStore.Load(102)!;
    shopStore.Save(ordinarySaved with {Money=fixtureMoney,
        Inventory=new CharacterInventory(ordinarySaved.Inventory!.Cells.Append(new CharacterItemCell(9,20,stackDef.Id,1)).ToArray())});
    var ordinarySession=shopManager.Open(transfers.Issue(new WorldTransferIdentity(939,"shoparcher",1)),"shoparcher")
        ?? throw new Exception("Missing ordinary shop session");
    var ordinaryReservation=ordinarySession.PrepareZoneEntry(0) ?? throw new Exception("Missing ordinary shop reservation");
    if(ordinarySession.RedeemZoneEntry(ordinaryReservation,1,out var ordinaryRoute)!=Outcome.Ok || ordinaryRoute is null)
        throw new Exception("Missing ordinary shop route");
    _=ordinarySession.PrepareInitialZoneBurst(_=>"RouN",starterSkills,scrollSettings.Attributes);
    if(!ordinarySession.MarkZoneLoadSent(ordinaryRoute.Value) || !ordinarySession.CompleteZoneLoad(mapComplete))
        throw new Exception("Missing ordinary shop load");
    _=ordinarySession.BuildInitialSight(10000,_=>"RouN",shopNpcs,shopMobs);
    var clickSmith=new FiestaLibReloaded.Networking.FiestaPacket(0x200A,new byte[]{0xBD,0x42});
    var clickItems=new FiestaLibReloaded.Networking.FiestaPacket(0x200A,new byte[]{0xBE,0x42});
    FiestaLibReloaded.Networking.FiestaPacket BuyOrdinary(ushort id,uint lot)
    {
        var b=new byte[6];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(b,id);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(2),lot);
        return new(0x3003,b);
    }
    Check(ordinarySession.TryOpenMerchant(clickSmith,merchantSettings,out var smithOpen) &&
        smithOpen.Single().Opcode==0x3C09 &&
        ordinarySession.TryHandleMerchantPurchase(BuyOrdinary(6200,1),merchantSettings,scrollSettings,out var notOffered) &&
        notOffered.Single().Payload.Span.SequenceEqual(new byte[]{3,2}) && shopStore.Load(102)!.Money==fixtureMoney,
        "ordinary smith opens native menu and rejects an item not in its own list");
    Check(ordinarySession.TryHandleMerchantPurchase(BuyOrdinary(250,1),merchantSettings,scrollSettings,out var purchasedSword) &&
        purchasedSword.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x3001,0x1033,0x3004}) &&
        shopStore.Load(102)!.Money==fixtureMoney-swordDef.BuyPrice.Value &&
        shopStore.Load(102)!.Inventory!.Cells.Any(c=>c.Box==9&&c.ItemId==250&&c.Lot==1),
        "smith sells original plain weapon at BuyPrice without requiring its equip class");
    var boughtSwordCell=shopStore.Load(102)!.Inventory!.Cells.Single(c=>c.Box==9&&c.ItemId==250);
    var sellSword=new FiestaLibReloaded.Networking.FiestaPacket(0x3006,new byte[]{(byte)boughtSwordCell.Slot,1,0,0,0});
    long afterSwordSale=fixtureMoney-swordDef.BuyPrice.Value+swordDef.SellPrice!.Value;
    Check(ordinarySession.TryHandleMerchantSale(sellSword,merchantSettings,scrollSettings,out var soldSword) &&
        soldSword.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x3001,0x1033,0x3005}) &&
        shopStore.Load(102)!.Money==afterSwordSale &&
        !shopStore.Load(102)!.Inventory!.Cells.Any(c=>c.Box==9&&c.ItemId==250),
        "plain purchased weapon is sellable at native price under original NoSell authority");
    Check(ordinarySession.TryOpenMerchant(clickItems,merchantSettings,out var itemsOpen) &&
        itemsOpen.Single().Opcode==0x3C0B &&
        ordinarySession.TryHandleMerchantPurchase(BuyOrdinary(stackDef.Id,2),merchantSettings,scrollSettings,out var mergedPurchase) &&
        mergedPurchase.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x3001,0x1033,0x3004}) &&
        mergedPurchase[0].Payload.Span[^1]==3 &&
        shopStore.Load(102)!.Inventory!.Cells.Single(c=>c.Box==9&&c.Slot==20).Lot==3 &&
        shopStore.Load(102)!.Money==afterSwordSale-2*stackDef.BuyPrice.Value,
        "ordinary stack purchase merges the full amount into an existing fitting lot");
    uint requested=(uint)stackDef.MaxLot.Value+1;
    long afterStackBuy=afterSwordSale-(2L+stackDef.MaxLot.Value)*stackDef.BuyPrice.Value;
    Check(ordinarySession.TryHandleMerchantPurchase(BuyOrdinary(stackDef.Id,requested),merchantSettings,scrollSettings,out var cappedPurchase) &&
        cappedPurchase.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x3001,0x1033,0x3004}) &&
        shopStore.Load(102)!.Inventory!.Cells.Any(c=>c.Box==9&&c.Slot!=20&&c.ItemId==stackDef.Id&&c.Lot==stackDef.MaxLot.Value) &&
        shopStore.Load(102)!.Inventory!.Cells.Single(c=>c.Box==9&&c.Slot==20).Lot==3 &&
        shopStore.Load(102)!.Money==afterStackBuy,
        "oversized affordable stack purchase caps at MaxLot and creates new cell without splitting");
    var fullInventory=new CharacterInventory(new[]{new CharacterItemCell(9,0,stackDef.Id,1)});
    Check(fullInventory.PlanMerchantPurchase(stackDef,2,1,out _,out var fitted,out _)==Outcome.Ok && fitted is {Slot:0,Lot:3} &&
        fullInventory.PlanMerchantPurchase(stackDef,(uint)stackDef.MaxLot.Value,1,out _,out _,out _)==Outcome.Full &&
        ordinarySession.TryHandleMerchantPurchase(BuyOrdinary(stackDef.Id,uint.MaxValue),merchantSettings,scrollSettings,out var tooMany) &&
        tooMany.Single().Payload.Span.SequenceEqual(new byte[]{11,2}) && shopStore.Load(102)!.Money==afterStackBuy,
        "full inventory permits fitting merge only; unaffordable oversized request has no mutation");
    // P1-16: original HP potion stack (MaxLot 50). The first fitting
    // stack wins even in a full bag, never a partial pickup.
    var pickupStackDef=itemCatalog.Find(3500)!;
    var pickupPlanBag=new CharacterInventory(new[]{new CharacterItemCell(9,0,3500,49),
        new CharacterItemCell(9,1,3500,47),new CharacterItemCell(9,2,3500,1)});
    var pickupLot=new MapItemReward(3500,2);
    Check(pickupPlanBag.PlanLootPickup(pickupLot,pickupStackDef,3,out var pickupMerged,out var pickupCell)==Outcome.Ok &&
        pickupCell is {Slot:1,Lot:49} && pickupMerged!.Cells.Count==3 &&
        pickupMerged.Cells.Single(c=>c.Slot==0).Lot==49 && pickupMerged.Cells.Single(c=>c.Slot==2).Lot==1 &&
        pickupPlanBag.Cells.Single(c=>c.Slot==1).Lot==47,
        "pickup selects first fitting stack in full bag without altering input or later stacks");
    var pickupNoFit=new CharacterInventory(new[]{new CharacterItemCell(9,0,3500,49)});
    Check(pickupNoFit.PlanLootPickup(pickupLot,pickupStackDef,1,out var pickupRejected,out _)==Outcome.Full &&
        pickupRejected is null && pickupNoFit.Cells.Single().Lot==49 &&
        pickupNoFit.PlanLootPickup(pickupLot,pickupStackDef,2,out var pickupNew,out var pickupNewCell)==Outcome.Ok &&
        pickupNewCell is {Slot:1,Lot:2} && pickupNew!.Cells.Single(c=>c.Slot==0).Lot==49 &&
        pickupNoFit.PlanLootPickup(new MapItemReward(3500,51),pickupStackDef,2,out _,out _)==Outcome.Invalid &&
        pickupNoFit.PlanLootPickup(new MapItemReward(3501,2),pickupStackDef,2,out _,out _)==Outcome.Invalid,
        "pickup never partially merges or exceeds original MaxLot; fallback creates one cell");
    // P1-14: use the real catalogue MaxLot and plain item layout, independent
    // of the shop transaction. Never manufacture a new total quantity.
    int nativeMax=stackDef.MaxLot!.Value;
    var nativeSplit=new FiestaLibReloaded.Networking.FiestaPacket(0x300D,
        Convert.FromHexString("1424162401000000"));
    Check(ZoneInventoryCodec.TryReadSplit(nativeSplit,out var splitFrom,out var splitTo,out uint splitCount)&&
        splitFrom==new ZoneItemAddress(9,20)&&splitTo==new ZoneItemAddress(9,22)&&splitCount==1&&
        !ZoneInventoryCodec.TryReadSplit(new FiestaLibReloaded.Networking.FiestaPacket(0x300D,new byte[7]),
            out _,out _,out _),
        "native split request uses two packed ITEM_INVEN addresses and a u32 lot");
    var lots=new CharacterInventory(new[]{new CharacterItemCell(9,0,stackDef.Id,3),
        new CharacterItemCell(9,1,stackDef.Id,nativeMax-1)});
    int AtLot(CharacterInventory? bag,ushort slot)=>bag?.Cells.SingleOrDefault(c=>c.Box==9&&c.Slot==slot)?.Lot??0;
    int SumLot(CharacterInventory? bag)=>bag?.Cells.Where(c=>c.ItemId==stackDef.Id).Sum(c=>c.Lot)??0;
    Check(lots.PlanBagRelocation(0,2,itemCatalog,3,1,out var divided,out bool divideExchange)==Outcome.Ok&&
        !divideExchange&&AtLot(divided,0)==2&&AtLot(divided,2)==1&&SumLot(divided)==SumLot(lots),
        "plain split into empty bag slot preserves total and leaves source in place");
    Check(lots.PlanBagRelocation(0,2,itemCatalog,3,0,out _,out _)==Outcome.Invalid&&
        lots.PlanBagRelocation(0,2,itemCatalog,3,3,out _,out _)==Outcome.Invalid&&
        lots.PlanBagRelocation(0,2,itemCatalog,3,uint.MaxValue,out _,out _)==Outcome.Invalid&&
        lots.PlanBagRelocation(0,1,itemCatalog,3,1,out _,out _)==Outcome.Invalid&&
        lots.PlanBagRelocation(0,3,itemCatalog,3,1,out _,out _)==Outcome.Invalid&&
        lots.PlanBagRelocation(0,0,itemCatalog,3,1,out _,out _)==Outcome.Invalid&&
        lots.PlanBagRelocation(0,2,null,3,1,out _,out _)==Outcome.Invalid&&
        AtLot(lots,0)==3&&AtLot(lots,1)==nativeMax-1,
        "zero, whole, oversized, occupied, outside bag, same-cell and unknown-catalog splits refuse without mutation");
    Check(divided!.PlanBagRelocation(2,0,itemCatalog,3,null,out var reunited,out bool mergeExchange)==Outcome.Ok&&
        !mergeExchange&&AtLot(reunited,0)==3&&AtLot(reunited,2)==0&&SumLot(reunited)==SumLot(lots),
        "full merge consumes exactly the source cell");
    Check(lots.PlanBagRelocation(0,1,itemCatalog,3,null,out var overflow,out bool overflowExchange)==Outcome.Ok&&
        !overflowExchange&&AtLot(overflow,0)==2&&AtLot(overflow,1)==nativeMax&&SumLot(overflow)==SumLot(lots),
        "overflow merge fills destination to native MaxLot and keeps remainder");
    Check(overflow!.PlanBagRelocation(0,1,itemCatalog,3,null,out var swapped,out bool fullExchange)==Outcome.Ok&&
        fullExchange&&AtLot(swapped,0)==nativeMax&&AtLot(swapped,1)==2&&SumLot(swapped)==SumLot(lots),
        "native same-bag relocation exchanges two stacks when destination is full");
    // Original SHN rows outside the historical 0/14 stack whitelist.
    var nativeStackRows=Enumerable.Range(0,ushort.MaxValue).Select(i=>itemCatalog.Find((ushort)i))
        .OfType<InventoryItemDefinition>().Where(d=>PlainMerchantItem.IsStack(d)&&d.ItemClass is not (0 or 14)&&d.MaxLot>=3)
        .GroupBy(d=>d.ItemClass).Select(g=>g.First()).ToArray();
    Check(nativeStackRows.Length>0&&nativeStackRows.All(d=>{
        var bag=new CharacterInventory(new[]{new CharacterItemCell(9,0,d.Id,3)});
        if(bag.PlanBagRelocation(0,1,itemCatalog,2,1,out var splitBag,out bool ex)!=Outcome.Ok||ex||splitBag is null||
            splitBag.Cells.Sum(c=>c.Lot)!=3)return false;
        if(splitBag.PlanBagRelocation(1,0,itemCatalog,2,null,out var merged,out ex)!=Outcome.Ok||ex||
            merged?.Cells.Single().Lot!=3)return false;
        var attr=Na2016PlainStarterAttributes.Resolve(itemCatalog,new InitialItemCell(9,0,d.Id,3));
        return attr is not null&&attr.Length==PlainMerchantItem.QuantityWidth(d.ItemClass)&&attr[0]==3&&attr.Skip(1).All(b=>b==0);
    }),"native non-0/14 stack classes split, merge and encode their original lot width");
    Console.WriteLine("Native additional stack classes: "+string.Join(",",nativeStackRows.Select(d=>d.ItemClass)));
    var single=new CharacterInventory(new[]{new CharacterItemCell(9,0,swordDef.Id,1)});
    Check(single.PlanBagRelocation(0,1,itemCatalog,2,1,out _,out _)==Outcome.Invalid&&
        single.PlanBagRelocation(0,1,itemCatalog,2,null,out var movedSingle,out bool moveExchange)==Outcome.Ok&&
        moveExchange&&movedSingle!.Cells.Single().Slot==1&&movedSingle.Cells.Single().ItemId==swordDef.Id,
        "plain single equipment cannot split and its ordinary bag movement is preserved");
    Check(ordinarySession.Close()==Outcome.Ok && shopRoster.Connect(939,1,0,124,out var ordinaryAgain)==Outcome.Ok &&
        ordinaryAgain is { } ordinaryCurrent && shopRoster.CaptureOwned(939,1,ordinaryCurrent)!.Value.Money==afterStackBuy &&
        shopRoster.CaptureOwnedInventory(939,1,ordinaryCurrent)!.Cells.Any(c=>c.Box==9&&c.ItemId==stackDef.Id&&c.Lot==stackDef.MaxLot.Value) &&
        shopRoster.Disconnect(939,1,ordinaryCurrent)==Outcome.Ok,
        "ordinary merchant purchases and sales survive reconnect");
    Console.WriteLine($"Original item vendor stack {stackDef.IndexName}: id={stackDef.Id}, price={stackDef.BuyPrice}, maxlot={stackDef.MaxLot}");
    // Isolated fighter with explicit fixture funds and depleted stone counters.
    if(shopRoster.Create(942,1,0,114,"StoneFighter",1,new(10,0),52,basicAppearance,stoneStarter)!=Outcome.Ok)
        throw new Exception("Missing stone fighter");
    var stonePurchaseBefore=shopStore.Load(114)!;
    shopStore.Save(stonePurchaseBefore with {Money=12,SoulStones=new CharacterSoulStones(0,0)});
    var stoneBuyer=shopManager.Open(transfers.Issue(new WorldTransferIdentity(942,"stonefighter",1)),"stonefighter")
        ?? throw new Exception("Missing stone buyer");
    var stoneBuyReservation=stoneBuyer.PrepareZoneEntry(0) ?? throw new Exception("Missing stone reservation");
    if(stoneBuyer.RedeemZoneEntry(stoneBuyReservation,1,out var stoneBuyRoute)!=Outcome.Ok || stoneBuyRoute is null)
        throw new Exception("Missing stone buyer route");
    _=stoneBuyer.PrepareInitialZoneBurst(_=>"RouN",starterSkills,scrollSettings.Attributes);
    if(!stoneBuyer.MarkZoneLoadSent(stoneBuyRoute.Value) || !stoneBuyer.CompleteZoneLoad(mapComplete))
        throw new Exception("Missing stone buyer load");
    _=stoneBuyer.BuildInitialSight(10000,_=>"RouN",shopNpcs,shopMobs);
    var clickJulia=new FiestaLibReloaded.Networking.FiestaPacket(0x200A,new byte[]{0xBF,0x42});
    var buyHpThree=new FiestaLibReloaded.Networking.FiestaPacket(0x5001,new byte[]{3,0});
    var buySpTwo=new FiestaLibReloaded.Networking.FiestaPacket(0x5002,new byte[]{2,0});
    Check(stoneBuyer.TryOpenMerchant(clickSmith,merchantSettings,out _) &&
        stoneBuyer.TryHandleSoulStonePurchase(buyHpThree,out var wrongStoneShop) &&
        wrongStoneShop.Single().Opcode==0x5005 && wrongStoneShop.Single().Payload.Span.SequenceEqual(new byte[]{0x41,7}) &&
        shopStore.Load(114)!.Money==12,
        "stone purchase at a non-stone merchant is rejected");
    Check(stoneBuyer.TryOpenMerchant(clickJulia,merchantSettings,out var stoneShopMenu) &&
        stoneShopMenu.Single().Opcode==0x3C05 &&
        stoneShopMenu.Single().Payload.Span.SequenceEqual(nativeStoneMenu.Payload.Span),
        "NPC click opens original class-specific soulstone menu");
    Check(stoneBuyer.TryHandleSoulStonePurchase(buyHpThree,out var hpStoneReply) &&
        hpStoneReply.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x1033,0x5003,0x3004}) &&
        hpStoneReply[1].Payload.Span.SequenceEqual(new byte[]{3,0}) &&
        shopStore.Load(114) is {Money:3,SoulStones:{Hp:3,Sp:0}},
        "buy three HP stones at native price, absolute count and durable wallet");
    Check(stoneBuyer.TryHandleSoulStonePurchase(buySpTwo,out var spStoneReply) &&
        spStoneReply.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x1033,0x5004,0x3004}) &&
        spStoneReply[1].Payload.Span.SequenceEqual(new byte[]{2,0}) &&
        shopStore.Load(114) is {Money:1,SoulStones:{Hp:3,Sp:2}} &&
        shopStore.Load(114)!.Inventory!.Cells.SequenceEqual(stonePurchaseBefore.Inventory!.Cells),
        "buy SP stones independently without adding bag cells");
    Check(stoneBuyer.TryHandleSoulStonePurchase(new FiestaLibReloaded.Networking.FiestaPacket(0x5001,new byte[]{13,0}),out var overStoneCap) &&
        overStoneCap.Single().Payload.Span.SequenceEqual(new byte[]{0x42,7}) &&
        stoneBuyer.TryHandleSoulStonePurchase(buyHpThree,out var insufficientStoneFunds) &&
        insufficientStoneFunds.Single().Payload.Span.SequenceEqual(new byte[]{0x43,7}) &&
        shopStore.Load(114) is {Money:1,SoulStones:{Hp:3,Sp:2}},
        "capacity and insufficient funds use distinct native refusals without mutation");
    stoneBuyer.CloseMerchant();
    Check(stoneBuyer.TryHandleSoulStonePurchase(buySpTwo,out var closedStoneShop) &&
        closedStoneShop.Single().Payload.Span.SequenceEqual(new byte[]{0x41,7}) &&
        stoneBuyer.Close()==Outcome.Ok &&
        shopRoster.Connect(942,1,0,126,out var resumedStoneBuyer)==Outcome.Ok && resumedStoneBuyer is { } resumedStoneRoute &&
        shopRoster.CaptureOwned(942,1,resumedStoneRoute) is {Money:1,SoulStones:{Hp:3,Sp:2}} &&
        shopRoster.Disconnect(942,1,resumedStoneRoute)==Outcome.Ok,
        "closed soulstone shop cannot buy; stock and wallet survive reconnect");
    // Continue the bought-stone fixture with explicit injured HP/SP.
    var beforeStoneUse=shopStore.Load(114)!;
    shopStore.Save(beforeStoneUse with {Hp=1,Spirit=new CharacterSpirit(1,10)});
    var stoneUser=shopManager.Open(transfers.Issue(new WorldTransferIdentity(942,"stonefighter",1)),"stonefighter")
        ?? throw new Exception("Missing stone user");
    var stoneUseReservation=stoneUser.PrepareZoneEntry(0) ?? throw new Exception("Missing stone use reservation");
    if(stoneUser.RedeemZoneEntry(stoneUseReservation,1,out var stoneUseRoute)!=Outcome.Ok || stoneUseRoute is null)
        throw new Exception("Missing stone use route");
    _=stoneUser.PrepareInitialZoneBurst(_=>"RouN",starterSkills,scrollSettings.Attributes);
    if(!stoneUser.MarkZoneLoadSent(stoneUseRoute.Value) || !stoneUser.CompleteZoneLoad(mapComplete))
        throw new Exception("Missing stone use load");
    var stoneUseSettings=merchantSettings with {CanUseSoulStones=_=>true};
    var useHpStone=new FiestaLibReloaded.Networking.FiestaPacket(0x5007,Array.Empty<byte>());
    var useSpStone=new FiestaLibReloaded.Networking.FiestaPacket(0x5009,Array.Empty<byte>());
    Check(stoneUser.TryHandleSoulStoneUse(useHpStone,merchantSettings,100,out var forbiddenStone) &&
        forbiddenStone.Single().Opcode==0x5006 && shopStore.Load(114)!.Hp==1 &&
        shopRoster.UseOwnedSoulStone(999,1,stoneUseRoute.Value,true,100)!=Outcome.Ok,
        "missing field permission and foreign ownership refuse stone use");
    Check(stoneUser.TryHandleSoulStoneUse(useHpStone,stoneUseSettings,100,out var usedHpStone) &&
        usedHpStone.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x500B,0x5008,0x240E}) &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(usedHpStone[2].Payload.Span)==37 &&
        shopStore.Load(114) is {Hp:37,SoulStones:{Hp:2,Sp:2},StoneCooldowns:{Hp:70,Sp:0}},
        "HP stone restores actual original 36 HP and persists stock plus independent cooldown");
    Check(stoneUser.TryHandleSoulStoneUse(useSpStone,stoneUseSettings,100,out var usedSpStone) &&
        usedSpStone.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x500C,0x500A,0x240F}) &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(usedSpStone[2].Payload.Span)==9 &&
        shopStore.Load(114) is {Spirit:{Current:9},SoulStones:{Hp:2,Sp:1},StoneCooldowns:{Hp:70,Sp:70}},
        "SP stone restores original 8 SP despite active HP cooldown");
    Check(stoneUser.TryHandleSoulStoneUse(useHpStone,stoneUseSettings,149,out var earlyStone) &&
        earlyStone.Count==0 && stoneUser.TickSoulStoneUse(stoneUseSettings,149).Count==0 &&
        shopStore.Load(114)!.Hp==37,
        "retry before native reservation window does not consume stock");
    Check(stoneUser.TryHandleSoulStoneUse(useHpStone,stoneUseSettings,150,out var reservedStone) &&
        reservedStone.Count==0 &&
        stoneUser.TryHandleSoulStoneUse(useHpStone,stoneUseSettings,160,out var repeatedReservation) &&
        repeatedReservation.Count==0 && stoneUser.TickSoulStoneUse(stoneUseSettings,169).Count==0,
        "reservation is idempotent inside the native last 20 ticks");
    var dueStone=stoneUser.TickSoulStoneUse(stoneUseSettings,170);
    Check(dueStone.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x500B,0x5008,0x240E}) &&
        stoneUser.TickSoulStoneUse(stoneUseSettings,170).Count==0 &&
        shopStore.Load(114) is {Hp:52,SoulStones:{Hp:1,Sp:1},StoneCooldowns:{Hp:70,Sp:0}},
        "reserved HP stone executes once at 70 ticks and caps HP at maximum");
    Check(stoneUser.TryHandleSoulStoneUse(useHpStone,stoneUseSettings,170,out var fullStoneHp) &&
        fullStoneHp.Single().Opcode==0x5006 &&
        stoneUser.TryHandleSoulStoneUse(useSpStone,stoneUseSettings,170,out var lastSpStone) &&
        lastSpStone.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x500C,0x500A,0x240F}) &&
        shopStore.Load(114) is {Spirit:{Current:10},SoulStones:{Hp:1,Sp:0}} &&
        stoneUser.Close()==Outcome.Ok &&
        shopRoster.Connect(942,1,0,127,out var stoneUseAgain)==Outcome.Ok && stoneUseAgain is { } stoneUseCurrent &&
        shopRoster.CaptureOwned(942,1,stoneUseCurrent) is {SoulStones:{Hp:1,Sp:0}} &&
        shopRoster.CheckOwnedSoulStoneUse(942,1,stoneUseCurrent,false,170,out _)!=Outcome.Ok &&
        shopRoster.Disconnect(942,1,stoneUseCurrent)==Outcome.Ok,
        "full resource refusal and last stone consumption survive reconnect without refill");
    // One connected session earns its scroll funding through combat and actual ground pickup.
    // The monster HP, eight-potion reward and nearby NPC placement are controlled fixtures;
    // item IDs, sale/buy prices, class stats and skill data remain original NA2016.
    var earnedRoot=Path.Combine(root,"earned-scroll");
    var earnedWorld=SpellWorld(1,new MapItemReward(3500,8));
    var earnedStore=new JsonCombatCharacterStore(earnedRoot);
    var earnedRoster=new AccountCharacterRoster(earnedRoot,earnedWorld,earnedStore,xpBands,
        classStats:classCatalog,combatSkills:combatSkillCatalog);
    if(earnedRoster.Create(940,1,0,103,"EarnedArcher",1,new(10,0),archerStats.MaxHp,basicAppearance with {Class=11},archerKit)!=Outcome.Ok)
        throw new Exception("Missing earned-scroll character");
    var earnedBefore=earnedStore.Load(103)!;
    earnedStore.Save(earnedBefore with {Money=0,Level=3,Experience=xpBands.At(3).PreviousExperience,
        Spirit=new CharacterSpirit(archerStats.MaxSp,archerStats.MaxSp)});
    var earnedManager=new WorldSessions(transfers,earnedRoster,1);
    var earnedSession=earnedManager.Open(transfers.Issue(new WorldTransferIdentity(940,"earnedarcher",1)),"earnedarcher")!;
    if(earnedSession.Select(0,out var earnedRoute)!=Outcome.Ok || earnedRoute is null)
        throw new Exception("Missing earned-scroll route");
    _=earnedSession.PrepareInitialZoneBurst(_=>"RouN",starterSkills,scrollSettings.Attributes);
    if(!earnedSession.MarkZoneLoadSent(earnedRoute.Value) || !earnedSession.CompleteZoneLoad(mapComplete))
        throw new Exception("Missing earned-scroll load");
    _=earnedSession.BuildInitialSight(1000,_=>"RouN",shopNpcs,shopMobs);
    Check(earnedStore.Load(103)!.Money==0 &&
        !earnedRoster.CaptureOwned(940,1,earnedRoute.Value)!.Value.LearnedSkills!.Contains((ushort)4000) &&
        earnedRoster.CaptureOwnedInventory(940,1,earnedRoute.Value)!.Cells.SequenceEqual(earnedBefore.Inventory!.Cells),
        "earned-scroll scenario starts with no injected money, loot or learned Aiming Shot");
    Check(earnedSession.TryHandleTargetRequest(TargetRequest(1),1000,out _) &&
        earnedSession.TryHandleNormalAttackCommand(new FiestaLibReloaded.Networking.FiestaPacket(0x242B,Array.Empty<byte>()),1000) &&
        earnedSession.TickNormalAttack(1000,0) is {Outcome:Outcome.Ok,Hit:{Killed:true}} &&
        earnedWorld.Health(1,1).Hp==0,"normal attack actually kills the funding monster");
    var earnedDrop=earnedSession.SyncItemSight(1000).Single(p=>p.Opcode==0x1C0B);
    var earnedPickup=new FiestaLibReloaded.Networking.FiestaPacket(0x3009,earnedDrop.Payload.Span.Slice(1,2).ToArray());
    Check(earnedSession.TryHandlePickupCommand(earnedPickup,scrollSettings,1000,out var earnedPicked) &&
        earnedPicked.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x3001,0x1805,0x300A}) &&
        earnedSession.TryHandlePickupCommand(earnedPickup,scrollSettings,1000,out var earnedReplay) &&
        earnedReplay.Count==1 && earnedReplay[0].Opcode==0x300A &&
        earnedSession.SyncItemSight(1000).Count==0,"actual combat drop enters inventory exactly once");
    var earnedLot=earnedRoster.CaptureOwnedInventory(940,1,earnedRoute.Value)!.Cells.Single(c=>
        c.Box==9 && c.ItemId==3500 && c.Lot==8 && !earnedBefore.Inventory!.Cells.Any(b=>b.Box==c.Box && b.Slot==c.Slot));
    Check(earnedSession.TryOpenMerchant(clickShop,merchantSettings,out _) &&
        earnedSession.TryHandleMerchantSale(new FiestaLibReloaded.Networking.FiestaPacket(0x3006,new byte[]{(byte)earnedLot.Slot,7,0,0,0}),
            merchantSettings,scrollSettings,out var earnedSale) &&
        earnedSale.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x3001,0x1033,0x3005}) &&
        earnedStore.Load(103)!.Money==42 &&
        earnedSession.TryHandleMerchantPurchase(buyAim,merchantSettings,scrollSettings,out var earnedPurchase) &&
        earnedPurchase.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x3001,0x1033,0x3004}) &&
        earnedStore.Load(103)!.Money==1,"earned loot pays original merchant price without credit or grant");
    earnedSession.CloseMerchant();
    var earnedScroll=earnedStore.Load(103)!.Inventory!.Cells.Single(c=>c.ItemId==6200);
    Check(earnedSession.TryHandleSkillScrollUse(new FiestaLibReloaded.Networking.FiestaPacket(0x3015,new byte[]{(byte)earnedScroll.Slot,9}),
        scrollSettings,1,out _) &&
        earnedSession.TickSkillScroll(scrollSettings,1+scrollDue).Any(p=>p.Opcode==0x4804) &&
        earnedStore.Load(103)!.LearnedSkills!.Count(id=>id==4000)==1 &&
        !earnedStore.Load(103)!.Inventory!.Cells.Any(c=>c.ItemId==6200),"earned scroll becomes a usable learned skill");
    _=earnedSession.SyncMobSight(1000);
    _=earnedSession.SyncMobSight(1000,earnedWorld.Tick(10).Single(f=>f.MapId==1));
    var earnedAim=new FiestaLibReloaded.Networking.FiestaPacket(0x2440,new byte[]{0xA0,0x0F,1,0});
    int earnedSp=earnedRoster.CaptureOwned(940,1,earnedRoute.Value)!.Value.Spirit!.Value.Current;
    Check(earnedWorld.Health(1,1).Hp==1 &&
        earnedSession.TryHandleObjectSkillCommand(earnedAim,1000,30,out var earnedCast) &&
        earnedCast.Single().Opcode==0x244E &&
        earnedSession.TickObjectSkill(34).Any(p=>p.Opcode==0x2452) &&
        earnedWorld.Health(1,1).Hp==0 &&
        earnedRoster.CaptureOwned(940,1,earnedRoute.Value)!.Value.Spirit!.Value.Current==earnedSp-5,
        "learned Aiming Shot kills respawned target and spends original SP");
    Check(earnedSession.Close()==Outcome.Ok && earnedStore.Load(103) is {Money:1} earnedSaved &&
        earnedSaved.Experience>xpBands.At(3).PreviousExperience &&
        earnedSaved.LearnedSkills!.Count(id=>id==4000)==1 &&
        earnedSaved.Inventory!.Cells.Any(c=>c.Box==9 && c.Slot==earnedLot.Slot && c.ItemId==3500 && c.Lot==1),
        "earned XP, remaining loot, balance and learned skill survive disconnect");
    var earnedReloadWorld=SpellWorld();
    var earnedReloadRoster=new AccountCharacterRoster(earnedRoot,earnedReloadWorld,earnedStore,xpBands,
        classStats:classCatalog,combatSkills:combatSkillCatalog);
    if(earnedReloadRoster.Connect(940,1,0,104,out var earnedReloadRoute)!=Outcome.Ok || earnedReloadRoute is null)
        throw new Exception("Missing earned-scroll reconnect");
    Check(earnedReloadRoster.CaptureOwned(940,1,earnedReloadRoute.Value)!.Value.LearnedSkills!.Count(id=>id==4000)==1 &&
        earnedReloadRoster.CaptureOwnedInventory(940,1,earnedReloadRoute.Value)!.Cells.SequenceEqual(earnedStore.Load(103)!.Inventory!.Cells) &&
        earnedReloadRoster.Disconnect(940,1,earnedReloadRoute.Value)==Outcome.Ok &&
        earnedStore.Load(103)!.Money==1,"reconnection restores earned progression without duplicating money or items");
    // Exercise the real session-owned skill dispatcher, not a second damage implementation.
    var wireMageRoot=Path.Combine(root,"wire-mage");
    var wireMageWorld=SpellWorld();
    var wireMageStore=new JsonCombatCharacterStore(wireMageRoot);
    var wireMageRoster=new AccountCharacterRoster(wireMageRoot,wireMageWorld,wireMageStore,xpBands,
        classStats:classCatalog,combatSkills:combatSkillCatalog);
    var wireMageManager=new WorldSessions(transfers,wireMageRoster,1);
    Check(wireMageRoster.Create(930,1,0,93,"WireMage",1,new(10,0),42,mageAppearance,mageKit)==Outcome.Ok,
        "wire skill fixture creates original mage starter");
    wireMageStore.Save(wireMageStore.Load(93)! with {Spirit=new CharacterSpirit(6,46)});
    var wireMageSession=wireMageManager.Open(transfers.Issue(new WorldTransferIdentity(930,"wiremage",1)),"wiremage")!;
    var wireMageRequest=new FiestaLibReloaded.Networking.FiestaPacket(0x2440,new byte[]{0x70,0x17,1,0});
    Check(wireMageSession.Select(0,out var wireMageRoute)==Outcome.Ok &&
          !wireMageSession.TryHandleObjectSkillCommand(wireMageRequest,1000,0,out var earlySkill) && earlySkill.Count==0,
          "wire skill cannot execute before Zone load");
    var combatStance=new FiestaLibReloaded.Networking.FiestaPacket(0x2008,new byte[]{2});
    var normalStance=new FiestaLibReloaded.Networking.FiestaPacket(0x2008,new byte[]{1});
    Check(!wireMageSession.TryHandleStanceCommand(combatStance,out var earlyStance) && earlyStance.Count==0,
          "stance is unavailable before owned Zone load");
    var mageBurst=wireMageSession.PrepareInitialZoneBurst(_=>"RouN",starterSkills,
        cell=>Na2016PlainStarterAttributes.Resolve(starterCatalog,cell));
    var mageWeaponPacket=mageBurst.Single(p=>p.Opcode==0x1047 && p.Payload.Span[1]==8);
    Check(mageBurst.Count==18 && mageWeaponPacket.Payload.Length==73 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(mageWeaponPacket.Payload.Span[6..])==1750 &&
          mageWeaponPacket.Payload.Span[8..].SequenceEqual(plainSword!),
          "mage complete initial burst uses original staff ID and structured plain attributes");

    Check(wireMageSession.MarkZoneLoadSent(wireMageRoute!.Value) && wireMageSession.CompleteZoneLoad(mapComplete) &&
          wireMageSession.BuildInitialSight(1000,_=>"RouN",npcCatalog,mobs).Count==1 &&
          wireMageSession.ResolveVisibleMob(1,1000)==1,"wire skill uses owned loaded map handle");
    Check(wireMageSession.TryHandleStanceCommand(combatStance,out var enteredStance) &&
          enteredStance.Count==1 && enteredStance[0].Opcode==0x2009 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(enteredStance[0].Payload.Span)==wireMageSession.Handle &&
          enteredStance[0].Payload.Span[2]==2,
          "normal to combat stance uses authoritative handle");
    Check(wireMageSession.TryHandleJumpCommand(new FiestaLibReloaded.Networking.FiestaPacket(0x2024,Array.Empty<byte>()),out var jumpReply)&&
          jumpReply.Count==1&&jumpReply[0].Opcode==0x2025&&jumpReply[0].Payload.Length==2&&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(jumpReply[0].Payload.Span)==wireMageSession.Handle,
          "native empty jump broadcasts authoritative handle");
    Check(!wireMageSession.TryHandleJumpCommand(new FiestaLibReloaded.Networking.FiestaPacket(0x2024,new byte[1]),out var malformedJump)&&
          malformedJump.Count==0,"malformed jump body is rejected");
    Check(wireMageSession.TryHandleStanceCommand(new FiestaLibReloaded.Networking.FiestaPacket(0x2008,new byte[]{3}),out var invalidStance) &&
          invalidStance.Count==0 &&
          !wireMageSession.TryHandleStanceCommand(new FiestaLibReloaded.Networking.FiestaPacket(0x2008,new byte[2]),out var malformedStance) &&
          malformedStance.Count==0,"unsupported stance is ignored and malformed payload is rejected");
    Check(!wireMageSession.TryHandleObjectSkillCommand(new FiestaLibReloaded.Networking.FiestaPacket(0x2440,new byte[3]),1000,0,out var malformedSkill) &&
          malformedSkill.Count==0 &&
          wireMageSession.TryHandleObjectSkillCommand(new FiestaLibReloaded.Networking.FiestaPacket(0x2440,new byte[]{0x70,0x17,0xFF,0xFF}),1000,0,out var absentSkill) &&
          absentSkill.Count==1 && absentSkill[0].Opcode==0x2434 && absentSkill[0].Payload.Span.SequenceEqual(new byte[]{0xCB,0x0F}) &&
          wireMageRoster.CaptureOwned(930,1,wireMageRoute.Value)!.Value.Spirit!.Value.Current==6,
          "malformed and missing-target skill cannot spend SP");
    Check(wireMageSession.TryHandleObjectSkillCommand(wireMageRequest,1000,0,out var castPackets,moving:true) &&
          castPackets.Single().Opcode==0x244E && wireMageSession.TickObjectSkill(2).Count==0 &&
          wireMageSession.TickObjectSkill(3).Single().Opcode==0x2457 &&
          wireMageWorld.Health(1,1).Hp==200 &&
          wireMageSession.TickObjectSkill(4) is var impactPackets &&
          impactPackets.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x2435,0x240F,0x2452}) &&
          impactPackets[1].Payload.Span.SequenceEqual(new byte[]{3,0,0,0}) && impactPackets[2].Payload.Length==19 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(impactPackets[2].Payload.Span[13..])==wireMageWorld.Health(1,1).Hp &&
          wireMageWorld.Health(1,1).Hp<200,"wire skill projects real damage and SP in 2016 format");
    Check(wireMageSession.TryHandleObjectSkillCommand(wireMageRequest,1000,9,out var cooldownSkill) &&
          cooldownSkill.Count==1 && cooldownSkill[0].Payload.Span.SequenceEqual(new byte[]{0xC8,0x0F}) &&
          wireMageRoster.CaptureOwned(930,1,wireMageRoute.Value)!.Value.Spirit!.Value.Current==3,
          "cooldown refusal does not disconnect or spend SP");
    Check(wireMageSession.TryHandleObjectSkillCommand(wireMageRequest,1000,21,out var secondCastPackets) &&
          secondCastPackets.Single().Payload.Span[4]==2 && wireMageSession.TickObjectSkill(24).Single().Opcode==0x2457 &&
          wireMageSession.TickObjectSkill(25)[1].Payload.Span.SequenceEqual(new byte[4]),
          "next legitimate cast uses new sequence and remaining SP");
    Check(wireMageSession.TryHandleObjectSkillCommand(wireMageRequest,1000,42,out var emptySpiritSkill) &&
          emptySpiritSkill.Count==1 && emptySpiritSkill[0].Opcode==0x2434 &&
          wireMageSession.Close()==Outcome.Ok && wireMageStore.Load(93)!.Spirit is {Current:0},
          "failed third cast leaves exhausted SP persisted on close");
    Check(!wireMageSession.TryHandleStanceCommand(normalStance,out var closedStance) && closedStance.Count==0,
          "closed session cannot change stance");
    // Timed cast protocol on a loaded owned session, using the edited in-memory SHN row.
    var wireTimedRoot=Path.Combine(root,"wire-timed");
    var wireTimedWorld=SpellWorld(movementEnabled:true);
    var wireTimedStore=new JsonCombatCharacterStore(wireTimedRoot);
    var wireTimedRoster=new AccountCharacterRoster(wireTimedRoot,wireTimedWorld,wireTimedStore,xpBands,
        classStats:classCatalog,combatSkills:timedCatalog);
    var wireTimedManager=new WorldSessions(transfers,wireTimedRoster,1);
    Check(wireTimedRoster.Create(932,1,0,96,"WireTimed",1,new(10,0),42,mageAppearance,mageKit)==Outcome.Ok,
        "timed wire fixture creates owned mage");
    var wireTimed=wireTimedManager.Open(transfers.Issue(new WorldTransferIdentity(932,"wiretimed",1)),"wiretimed")!;
    if(wireTimed.Select(0,out var wireTimedRoute)!=Outcome.Ok || wireTimedRoute is null)
        throw new Exception("Missing timed route");
    _=wireTimed.PrepareInitialZoneBurst(_=>"RouN",starterSkills,
        cell=>Na2016PlainStarterAttributes.Resolve(starterCatalog,cell));
    Check(wireTimed.MarkZoneLoadSent(wireTimedRoute.Value) && wireTimed.CompleteZoneLoad(mapComplete) &&
        wireTimed.BuildInitialSight(1000,_=>"RouN",npcCatalog,mobs).Count==1 &&
        wireTimed.ResolveVisibleMob(1,1000)==1,"timed wire fixture reaches loaded Zone");
    var wireTimedInitial=wireTimedRoster.CaptureOwned(932,1,wireTimedRoute.Value)!.Value;
    int wireTimedSp=wireTimedInitial.Spirit!.Value.Current;
    Check(wireTimed.TryHandleObjectSkillCommand(wireMageRequest,1000,0,out var timedMoving,moving:true) &&
        timedMoving.Count==1 && timedMoving[0].Opcode==0x2434 &&
        wireTimed.TryHandleObjectSkillCommand(wireMageRequest,1000,0,out var timedStart) &&
        timedStart.Count==1 && timedStart[0].Opcode==0x244E && wireTimed.TickObjectSkill(9).Count==0,
        "timed wire sends start only and refuses an incantation while already moving");
    var nativeAbort=new FiestaPacket(0x2444,Array.Empty<byte>());
    Check(!wireTimed.TryHandleSkillAbort(new FiestaPacket(0x2444,new byte[1]),out _) &&
        wireTimed.TryHandleSkillAbort(nativeAbort,out var timedAbort) &&
        timedAbort.Select(p=>p.Opcode).SequenceEqual(new ushort[]{0x2438,0x2445}) &&
        timedAbort[1].Payload.Span.SequenceEqual(new byte[]{0xE8,0x20}) &&
        wireTimed.TickObjectSkill(10).Count==0 && wireTimedWorld.Health(1,1).Hp==200 &&
        wireTimedRoster.CaptureOwned(932,1,wireTimedRoute.Value)!.Value.Spirit!.Value.Current==wireTimedSp,
        "native empty 2444 cancels preparation before impact, acknowledges only owner and consumes no SP");
    Check(wireTimed.TryHandleObjectSkillCommand(wireMageRequest,1000,10,out var timedSecond) &&
        timedSecond.Count==1 && timedSecond[0].Opcode==0x244E,"wire incantation can restart after abort");
    var wireTimedMotion=new ZoneMovementTransport(wireTimed);
    byte[] timedMoveBody=new byte[16];
    BinaryPrimitives.WriteUInt32LittleEndian(timedMoveBody,10);
    BinaryPrimitives.WriteUInt32LittleEndian(timedMoveBody.AsSpan(8),11);
    Check(wireTimedMotion.TryHandle(new FiestaPacket(0x2019,timedMoveBody),out var immediateCastCut)&&
        immediateCastCut.Single().Opcode==0x2438&&wireTimedMotion.IsMoving&&
        wireTimed.ZonePosition()==new PursuitPoint(10,0)&&
        wireTimedRoster.CaptureOwned(932,1,wireTimedRoute.Value)!.Value.Spirit!.Value.Current==wireTimedSp&&
        wireTimed.TickObjectSkill(10).Count==0,
        "accepted trajectory cuts unlaunched incantation before the first integer movement step");
    Check(wireTimedMotion.TryHandle(new FiestaPacket(0x2012,timedMoveBody[..8]),out var timedStop)&&timedStop.Count==0&&
        !wireTimedMotion.IsMoving&&wireTimed.TryHandleObjectSkillCommand(wireMageRequest,1000,10,out var afterImmediateCut)&&
        afterImmediateCut.Single().Opcode==0x244E,
        "stationary stop permits a fresh incantation without extra movement or SP");
    wireTimedWorld.Tick(11);
    Check(wireTimed.MoveZoneStep(new(11,0))==Outcome.Ok &&
        wireTimed.TickObjectSkill(11).Single().Opcode==0x2438 &&
        wireTimedRoster.CaptureOwned(932,1,wireTimedRoute.Value)!.Value.Spirit!.Value.Current==wireTimedSp,
        "owned movement produces a cast-cut packet with unchanged SP");
    Check(wireTimed.TryHandleObjectSkillCommand(wireMageRequest,1000,11,out var timedThird) &&
        timedThird.Count==1 && wireTimed.TickObjectSkill(20).Count==0 &&
        wireTimed.TickObjectSkill(21).Count==0 && wireTimed.TickObjectSkill(24).Single().Opcode==0x2457 &&
        wireTimedWorld.Health(1,1).Hp==200 &&
        wireTimed.TryHandleSkillAbort(nativeAbort,out var lateAbort) && lateAbort.Single().Opcode==0x2445 &&
        wireTimed.TickObjectSkill(25).Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x2435,0x240F,0x240E,0x2452}) &&
        wireTimedWorld.Health(1,1).Hp<200 && wireTimed.TickObjectSkill(25).Count==0 &&
        wireTimedRoster.CaptureOwned(932,1,wireTimedRoute.Value)!.Value.Spirit!.Value.Current==wireTimedSp-3-wireTimedInitial.Spirit.Value.Maximum*125/1000 &&
        wireTimed.Close()==Outcome.Ok,"completed wire incantation resolves exactly once at deadline");
    var north=combatSkillCatalog.FindByIndex("NorthBreeze01")??throw new InvalidDataException("Missing native North Breeze");
    var chaser=classCatalog.Find(22,20)??throw new InvalidDataException("Missing native Chaser level 20");
    var jokerKit=starterCatalog.Find(21)??throw new InvalidDataException("Missing base Trickster kit");
    var clawId=Enumerable.Range(1,ushort.MaxValue-1).Select(x=>(ushort)x)
        .First(id=>combatSkillCatalog.CanUseWeapon(north,id)&&itemCatalog.CanEquip(id,22,20)&&
            combatSkillCatalog.PhysicalWeapon(id) is not null);
    var northRoot=Path.Combine(root,"native-north-breeze-wire");
    var northWorld=SpellWorld(targetHp:100000,absoluteSize:1000);
    var northStore=new JsonCombatCharacterStore(northRoot);
    var northRoster=new AccountCharacterRoster(northRoot,northWorld,northStore,xpBands,classStats:classCatalog,
        combatSkills:combatSkillCatalog,parameterItems:itemCatalog);
    var chaserKit=jokerKit with {Class=22,Items=jokerKit.Items.Select(x=>x with {Class=22}).ToArray()};
    Check(north.ImpactStages.SequenceEqual(new[]{new SkillImpactStage(0,400),new SkillImpactStage(2,600)})&&
        combatSkillCatalog.CanUse(north,22,20)&&
        northRoster.Create(939,1,0,139,"NorthBreeze",1,new(10,0),chaser.MaxHp,basicAppearance with {Class=22},chaserKit)==Outcome.Ok,
        "original North Breeze stage rows join to the real level-20 Chaser matrix");
    northStore.Save(northStore.Load(139)! with {Level=20,Experience=xpBands.At(20).PreviousExperience,
        LearnedSkills=new[]{north.Id},Hp=chaser.MaxHp,MaxHp=chaser.MaxHp,Spirit=new(chaser.MaxSp,chaser.MaxSp),
        Inventory=new CharacterInventory(new[]{new CharacterItemCell(8,checked((byte)itemCatalog.Find(clawId)!.EquipCode),clawId,1)})});
    var northManager=new WorldSessions(transfers,northRoster,1);
    var northSession=northManager.Open(transfers.Issue(new WorldTransferIdentity(939,"northbreeze",1)),"northbreeze")!;
    if(northSession.Select(0,out var northRoute)!=Outcome.Ok||northRoute is null)
        throw new InvalidDataException("Missing owned Chaser route");
    _=northSession.PrepareInitialZoneBurst(_=>"RouN",starterSkills,cell=>Na2016PlainStarterAttributes.Resolve(itemCatalog,cell));
    if(!northSession.MarkZoneLoadSent(northRoute.Value)||!northSession.CompleteZoneLoad(mapComplete))
        throw new InvalidDataException("Missing loaded Chaser Zone");
    _=northSession.BuildInitialSight(1000,_=>"RouN",npcCatalog,mobs);
    byte[] northRequest=new byte[4];
    BinaryPrimitives.WriteUInt16LittleEndian(northRequest,north.Id);
    BinaryPrimitives.WriteUInt16LittleEndian(northRequest.AsSpan(2),1);
    int northSp=northWorld.Capture(northRoute.Value).Spirit!.Value.Current;
    bool acceptedNorth=northSession.TryHandleObjectSkillCommand(new FiestaPacket(0x2440,northRequest),1000,0,out var firstNorth);
    int northHpAfterFirst=northWorld.Health(1,1).Hp;
    int spNorthAfterFirst=northWorld.Capture(northRoute.Value).Spirit!.Value.Current;
    var earlyNorth=northSession.TickObjectSkill(1);
    var secondNorth=northSession.TickObjectSkill(2);
    Check(acceptedNorth&&firstNorth.Select(p=>p.Opcode).SequenceEqual(new ushort[]{0x244E,0x2457,0x2435,0x240F,0x2452})&&
        earlyNorth.Count==0&&secondNorth.Single().Opcode==0x2452&&
        secondNorth[0].Payload.Span[..2].SequenceEqual(firstNorth[^1].Payload.Span[..2])&&
        northHpAfterFirst<100000&&northWorld.Health(1,1).Hp<northHpAfterFirst&&
        spNorthAfterFirst==northSp-north.Sp&&northWorld.Capture(northRoute.Value).Spirit!.Value.Current==spNorthAfterFirst&&
        northSession.TickObjectSkill(3).Count==0&&northSession.Close()==Outcome.Ok,
        "unchanged North Breeze executes two native damage packets with one sequence and SP debit");
    // Two actual admitted session objects, same serial manager and world.
    // This does not start simultaneous TCP listeners.
    var playerSightRoot=Path.Combine(root,"player-sight");
    var playerSightWorld=SpellWorld(movementEnabled:true);
    var playerSightRoster=new AccountCharacterRoster(playerSightRoot,playerSightWorld,
        new JsonCombatCharacterStore(playerSightRoot),xpBands,classStats:classCatalog,combatSkills:combatSkillCatalog);
    // Exercise a self-centered friendly state area through the session dispatcher.
    // Only the class and weapon requirements are adapted for the starter test kit.
    var circleSkill=combatSkillCatalog.Definitions.First(s=>s.IsFriendlyArea&&
        s.Effects.Any(e=>e.SubState.Type==29&&e.Argument(30)>0));
    var circleActive=await CastTable("ActiveSkill");
    var circleRow=circleActive.Rows.Single(row=>Convert.ToInt32(row["ID"])==circleSkill.Id);
    circleRow["UseClass"]=directHeal.UseClass;
    circleRow["DemandType"]=6;
    var circleCatalog=CombatSkillCatalog.FromTables(defaults,circleActive,await CastTable("ActiveSkillInfoServer"),
        await CastTable("View/ActiveSkillView"),await CastTable("UseClassTypeInfo"),await CastTable("ItemInfo"),iceStates);
    var circleWorld=new CatalogCombatWorld(id=>new CatalogCombatMap(id,64,mobs,weapons,new ToggleNavigation(),(_,_,_)=>true,
        _=>new PlayerAttackRules(50,5,1000),_=>new PhysicalAttackProfile(1,1,1,2),_=>new PhysicalDefenseProfile(1,2,2),
        (_,attack)=>new MobRuntimeRules(1,attack.Range,new(3,10,5),new(2,5),1),0,mobSkillStatusRoll:()=>0,allowFriendlyPeers:true));
    circleWorld.Register(1);
    circleWorld.ConfigureTbCurses(iceStates,await AbnormalStateSavePolicies.LoadAsync(fixtureDirectory));
    var circleRoot=Path.Combine(root,"friendly-circle");
    var circleStore=new JsonCombatCharacterStore(circleRoot);
    var circleRoster=new AccountCharacterRoster(circleRoot,circleWorld,circleStore,xpBands,classStats:classCatalog,
        combatSkills:circleCatalog,parameterItems:itemCatalog);
    var circleSessions=new WorldSessions(transfers,circleRoster,1);
    var circlePlayers=new List<(WorldSessions.Session Session,CombatRoute Route)>();
    int[] offsets={0,76,75,1,2,3};
    byte circleLevel=checked((byte)circleSkill.DemandLevel);
    var circleStats=classCatalog.Find(6,circleLevel)!;
    for(int i=0;i<offsets.Length;i++)
    {
        int id=9100+i;
        string name="Circle"+(char)('A'+i);
        if(circleRoster.Create(id,1,0,id,name,1,new(10+offsets[i],0),supportStats.MaxHp,basicAppearance with {Class=6},clericKit)!=Outcome.Ok)
            throw new InvalidDataException("Friendly area character");
        circleStore.Save(circleStore.Load(id)! with {Level=circleLevel,Experience=xpBands.At(circleLevel).PreviousExperience,
            Hp=1,MaxHp=circleStats.MaxHp,Spirit=new CharacterSpirit(circleStats.MaxSp,circleStats.MaxSp),LearnedSkills=new[]{circleSkill.Id}});
        var sessionCircle=circleSessions.Open(transfers.Issue(new WorldTransferIdentity(id,name,1)),name)!;
        if(sessionCircle.Select(0,out var circleEntry)!=Outcome.Ok||circleEntry is null)throw new InvalidDataException("Friendly area route");
        _=sessionCircle.PrepareZoneLoadAck();
        if(!sessionCircle.MarkZoneLoadSent(circleEntry.Value)||!sessionCircle.CompleteZoneLoad(mapComplete))
            throw new InvalidDataException("Friendly area map");
        circlePlayers.Add((sessionCircle,circleEntry.Value));
    }
    foreach(var p in circlePlayers)_=p.Session.SyncPlayerSight(1000);
    var centerPlayer=circlePlayers[0];
    byte[] circleBody=new byte[4];
    BinaryPrimitives.WriteUInt16LittleEndian(circleBody,circleSkill.Id);
    BinaryPrimitives.WriteUInt16LittleEndian(circleBody.AsSpan(2),centerPlayer.Route.Identity.Handle);
    int circleSp=circleWorld.Capture(centerPlayer.Route).Spirit!.Value.Current;
    if(!centerPlayer.Session.TryHandleObjectSkillCommand(new FiestaPacket(0x2440,circleBody),1000,0,out var circlePackets))
        throw new InvalidDataException("Friendly area command");
    int circleTick=0;
    while(circleTick<100&&!circlePackets.Any(p=>p.Opcode==0x2452))
    {
        circleWorld.Tick(++circleTick);
        circlePackets=centerPlayer.Session.TickObjectSkill(circleTick);
    }
    var circleWire=circlePackets.Single(p=>p.Opcode==0x2452).Payload.ToArray();
    Check(circleWire.Length==75&&circleWire[4]==5&&new[]{0,3,4,5,2}.Select(i=>circlePlayers[i].Route.Identity.Handle)
        .SequenceEqual(Enumerable.Range(0,5).Select(i=>BinaryPrimitives.ReadUInt16LittleEndian(circleWire.AsSpan(5+14*i))))&&
        circleWorld.Capture(centerPlayer.Route).Spirit!.Value.Current==circleSp-circleSkill.Sp,
        "friendly circle resolves at impact, includes radius 75, excludes 76, pays once and emits ordered 2452");
    for(int i=1;i<=10;i++)circleWorld.Tick(circleTick+i);
    Check(circlePlayers.Select(p=>circleWorld.Capture(p.Route).State.Hp).Select(hp=>hp>1)
        .SequenceEqual(new[]{true,false,true,true,true,true}),
        "original periodic friendly state heals only the five recipients on the next pulse");

    var playerSightManager=new WorldSessions(transfers,playerSightRoster,1);
    WorldSessions.Session SightPeer(long account,int id,string name,int map,PursuitPoint pos,out CombatRoute route)
    {
        if(playerSightRoster.Create(account,1,0,id,name,map,pos,42,mageAppearance,mageKit)!=Outcome.Ok)
            throw new Exception("Missing player sight fixture");
        var peer=playerSightManager.Open(transfers.Issue(new WorldTransferIdentity(account,name,1)),name)
            ?? throw new Exception("Missing player sight session");
        if(peer.Select(0,out var selectedPeer)!=Outcome.Ok || selectedPeer is null)
            throw new Exception("Missing player sight route");
        route=selectedPeer.Value;
        _=peer.PrepareZoneLoadAck();
        if(!peer.MarkZoneLoadSent(route))throw new Exception("Missing player sight ack");
        return peer;
    }
    var sightA=SightPeer(981,181,"SightAlpha",1,new(100,100),out var routeA);
    var sightB=SightPeer(982,182,"SightBeta",1,new(110,100),out var routeB);
    var sightC=SightPeer(983,183,"SightGamma",2,new(100,100),out var routeC);
    Check(sightA.CompleteZoneLoad(mapComplete) && sightA.SyncPlayerSight(10).Count==0,
        "pending peer never appears before its own map completion");
    Check(sightB.CompleteZoneLoad(mapComplete) && sightC.CompleteZoneLoad(mapComplete) &&
        sightA.SyncPlayerSight(10).Single().Opcode==0x1C07 &&
        sightB.SyncPlayerSight(10).Single().Opcode==0x1C07 &&
        sightC.SyncPlayerSight(10).Count==0 &&
        sightA.SyncPlayerSight(10).Count==0,
        "two loaded sessions see each other once at inclusive radius, not another map");
    playerSightWorld.Tick(0);
    Check(sightB.MoveZoneStep(new(111,100))==Outcome.Ok &&
        sightA.SyncPlayerSight(10).Single().Opcode==0x1C0E &&
        sightB.SyncPlayerSight(10).Single().Opcode==0x1C0E,
        "authoritative movement outside radius removes both player views");
    playerSightWorld.Tick(1);
    Check(sightB.MoveZoneStep(new(110,100))==Outcome.Ok &&
        sightA.SyncPlayerSight(10).Single().Opcode==0x1C07 &&
        sightB.SyncPlayerSight(10).Single().Opcode==0x1C07,
        "authoritative movement back inside radius reannounces both views");
    Check(sightB.Close()==Outcome.Ok && sightA.SyncPlayerSight(10).Single().Opcode==0x1C0E &&
        sightA.SyncPlayerSight(10).Count==0 && sightA.Close()==Outcome.Ok &&
        sightC.Close()==Outcome.Ok && playerSightWorld.PlayerCount==0,
        "disconnect removes visible peer and all sessions save cleanly");
    // Real simulation tick, not synthetic damage packets. A passive mob is provoked
    // by the owned player's physical attack from outside its own weapon reach.
    var mobSyncRoot=Path.Combine(root,"mob-sync");
    var mobSyncWorld=SpellWorld();
    var mobSyncRoster=new AccountCharacterRoster(mobSyncRoot,mobSyncWorld,new JsonCombatCharacterStore(mobSyncRoot),
        xpBands,classStats:classCatalog,combatSkills:combatSkillCatalog);
    var mobSyncManager=new WorldSessions(transfers,mobSyncRoster,1);
    if(mobSyncRoster.Create(932,1,0,95,"MobSync",1,new(40,0),42,mageAppearance,mageKit)!=Outcome.Ok)
        throw new Exception("Missing mob sync fixture");
    var mobSyncSession=mobSyncManager.Open(transfers.Issue(new WorldTransferIdentity(932,"mobsync",1)),"mobsync")!;
    if(mobSyncSession.Select(0,out var mobSyncRoute)!=Outcome.Ok) throw new Exception("Missing mob sync route");
    _=mobSyncSession.PrepareZoneLoadAck();
    if(!mobSyncSession.MarkZoneLoadSent(mobSyncRoute!.Value) || !mobSyncSession.CompleteZoneLoad(mapComplete))
        throw new Exception("Missing mob sync load");
    _=mobSyncSession.BuildInitialSight(1000,_=>"RouN",npcCatalog,mobs);
    Check(mobSyncSession.SyncMobSight(1000).Count==0,"initial living mob is not advertised twice");
    Check(mobSyncRoster.AttackOwned(932,1,mobSyncRoute.Value,1,0).Outcome==Outcome.Ok,
        "real owned physical attack provokes passive mob outside its weapon reach");
    var observed=new List<FiestaLibReloaded.Networking.FiestaPacket>();
    bool noDuplicate=true;
    for(int tick=0;tick<20;tick++)
    {
        var frame=mobSyncWorld.Tick(tick).Single(f=>f.MapId==1);
        observed.AddRange(mobSyncSession.SyncMobSight(1000,frame));
        noDuplicate &= mobSyncSession.SyncMobSight(1000,frame).Count==0;
    }
    Check(observed.Any(p=>p.Opcode is 0x2018 or 0x201A) && observed.Any(p=>p.Opcode==0x2013),
        "actual pursuit step and stop become movement packets");
    Check(observed.Any(p=>p.Opcode==0x2447) && observed.Any(p=>p.Opcode==0x2448) &&
          observed.Any(p=>p.Opcode==0x240E),
        "actual mob swing and impact reach owned player's transport");
    Check(noDuplicate && observed.Last(p=>p.Opcode==0x240E).Payload.Length==6 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(observed.Last(p=>p.Opcode==0x240E).Payload.Span)==
            mobSyncWorld.Capture(mobSyncRoute.Value).State.Hp &&
          mobSyncSession.Close()==Outcome.Ok,"frame replay does not repeat damage and reported HP equals authoritative HP");
    // Same native trajectory seen by two independent loaded sessions.
    var travelRoot=Path.Combine(root,"native-mob-travel");
    var travelWorld=SpellWorld(nativeMobMovement:true);
    var travelRoster=new AccountCharacterRoster(travelRoot,travelWorld,new JsonCombatCharacterStore(travelRoot),
        xpBands,classStats:classCatalog,combatSkills:combatSkillCatalog);
    var travelManager=new WorldSessions(transfers,travelRoster,1);
    WorldSessions.Session TravelPeer(long account,int id,string name,PursuitPoint pos,out CombatRoute route)
    {
        if(travelRoster.Create(account,1,0,id,name,1,pos,42,mageAppearance,mageKit)!=Outcome.Ok)
            throw new Exception("Missing travel fixture");
        var peer=travelManager.Open(transfers.Issue(new WorldTransferIdentity(account,name,1)),name)!;
        if(peer.Select(0,out var selected)!=Outcome.Ok||selected is null)throw new Exception("Missing travel route");
        route=selected.Value;
        _=peer.PrepareZoneLoadAck();
        if(!peer.MarkZoneLoadSent(route)||!peer.CompleteZoneLoad(mapComplete))throw new Exception("Missing travel load");
        return peer;
    }
    var travelA=TravelPeer(9931,193,"TravelAlpha",new(40,0),out var travelRoute);
    var travelB=TravelPeer(9932,194,"TravelBeta",new(100,0),out _);
    _=travelA.BuildInitialSight(1000,_=>"RouN",npcCatalog,mobs);
    if(travelRoster.AttackOwned(9931,1,travelRoute,1,0).Outcome!=Outcome.Ok)throw new Exception("Missing travel aggro");
    var travelFrame=travelWorld.Tick(0).Single(f=>f.MapId==1);
    var travelPacketA=travelA.SyncMobSight(1000,travelFrame).Single(p=>p.Opcode is 0x2018 or 0x201A);
    var travelPacketB=travelB.BuildInitialSight(1000,_=>"RouN",npcCatalog,mobs).Single(p=>p.Opcode is 0x2018 or 0x201A);
    Check(travelPacketA.Opcode==travelPacketB.Opcode&&travelPacketA.Payload.Span.SequenceEqual(travelPacketB.Payload.Span)&&
        BinaryPrimitives.ReadUInt16LittleEndian(travelPacketA.Payload.Span[18..]) is 33 or 127&&
        BinaryPrimitives.ReadUInt32LittleEndian(travelPacketA.Payload.Span[10..])>
            BinaryPrimitives.ReadUInt32LittleEndian(travelPacketA.Payload.Span[2..]),
        "native mob trajectory and exact speed match for early and late observers");
    var travelStopsA=new List<FiestaPacket>();var travelStopsB=new List<FiestaPacket>();
    for(int tick=1;tick<=20;tick++)
    {
        var frame=travelWorld.Tick(tick).Single(f=>f.MapId==1);
        travelStopsA.AddRange(travelA.SyncMobSight(1000,frame).Where(p=>p.Opcode==0x2013));
        travelStopsB.AddRange(travelB.SyncMobSight(1000,frame).Where(p=>p.Opcode==0x2013));
    }
    Check(travelStopsA.Count>0&&travelStopsA.Count==travelStopsB.Count&&
        travelStopsA.Zip(travelStopsB).All(pair=>pair.First.Payload.Span.SequenceEqual(pair.Second.Payload.Span))&&
        travelA.Close()==Outcome.Ok&&travelB.Close()==Outcome.Ok,"native mob stops match across independent observers");
    // Real combat death followed by the ordinary empty revive request.
    var reviveRoot=Path.Combine(root,"revive-player");
    var reviveWorld=SpellWorld();
    var reviveStore=new JsonCombatCharacterStore(reviveRoot);
    var reviveRoster=new AccountCharacterRoster(reviveRoot,reviveWorld,reviveStore,xpBands,
        classStats:classCatalog,combatSkills:combatSkillCatalog);
    var reviveManager=new WorldSessions(transfers,reviveRoster,1);
    if(reviveRoster.Create(933,1,0,96,"ReviveMage",1,new(10,0),42,mageAppearance,mageKit)!=Outcome.Ok)
        throw new Exception("Missing revive fixture");
    reviveStore.Save(reviveStore.Load(96)! with {Hp=1});
    var reviveSession=reviveManager.Open(transfers.Issue(new WorldTransferIdentity(933,"revivemage",1)),"revivemage")!;
    if(reviveSession.Select(0,out var deadRoute)!=Outcome.Ok) throw new Exception("Missing revive route");
    _=reviveSession.PrepareZoneLoadAck();
    if(!reviveSession.MarkZoneLoadSent(deadRoute!.Value) || !reviveSession.CompleteZoneLoad(mapComplete))
        throw new Exception("Missing revive load");
    _=reviveSession.BuildInitialSight(1000,_=>"RouN",npcCatalog,mobs);
    var reviveSettings=new ZonePortalSettings(npcCatalog,mobs,_=>"RouN",_=>1,(a,b)=>a==b,
        _=>new PortalAccessProfile(1,false),RevivePoint:_=>(1,new PursuitPoint(50,50)));
    var reviveRequest=new FiestaLibReloaded.Networking.FiestaPacket(0x104E,Array.Empty<byte>());
    Check(reviveSession.TryHandleRevive(reviveRequest,reviveSettings,out var prematureRevive) &&
          prematureRevive is null && reviveSession.SyncDeathMenu().Count==0,
          "living character cannot use ordinary resurrection");
    var beforeDeath=reviveRoster.CaptureOwnedInventory(933,1,deadRoute.Value)!;
    if(reviveRoster.AttackOwned(933,1,deadRoute.Value,1,0).Outcome!=Outcome.Ok)
        throw new Exception("Failed to provoke revive fixture");
    for(int reviveTick=0;reviveTick<60 && reviveWorld.Capture(deadRoute.Value).State.Hp>0;reviveTick++)
        _=reviveSession.SyncMobSight(1000,reviveWorld.Tick(reviveTick).Single());
    Check(reviveWorld.Capture(deadRoute.Value).State.Hp==0,"actual incoming mob damage can kill character");
    var deathMenu=reviveSession.SyncDeathMenu();
    Check(deathMenu.Count==1 && deathMenu[0].Opcode==0x104D &&
          deathMenu[0].Payload.Span.SequenceEqual(Convert.FromHexString("B40000003200000000")) &&
          reviveSession.SyncDeathMenu().Count==0,"dead menu appears once per life");
    Check(!reviveSession.TryHandleRevive(new FiestaLibReloaded.Networking.FiestaPacket(0x104E,new byte[]{1}),
          reviveSettings,out _) &&
          reviveSession.TryHandleRevive(reviveRequest,reviveSettings with {RevivePoint=_=>null},out var unavailable) &&
          unavailable is null && reviveWorld.Capture(deadRoute.Value).State.Hp==0,
          "malformed request or unavailable configured point cannot revive");
    Check(reviveSession.TryHandleRevive(reviveRequest,reviveSettings,out var revived) &&
          revived is {Reconnect:false} && revived.Command.Opcode==0x104F && revived.Command.Payload.Length==10 &&
          revived.Route.Identity.Session>deadRoute.Value.Identity.Session && !reviveSession.IsZoneLoaded &&
          reviveWorld.Capture(revived.Route).Position==new PursuitPoint(50,50) &&
          reviveWorld.Capture(revived.Route).State.Hp==12 &&
          reviveRoster.CaptureOwnedInventory(933,1,revived.Route)!.Cells.SequenceEqual(beforeDeath.Cells) &&
          reviveRoster.CaptureOwned(933,1,deadRoute.Value) is null,
          "revive reload uses actual configured destination, restored HP, inventory and fresh life identity");
    var currentLife=reviveWorld.RouteOf(96)!.Value;
    _=reviveSession.PrepareZoneLoadAck();
    Check(reviveSession.MarkZoneLoadSent(currentLife) && reviveSession.CompleteZoneLoad(mapComplete) &&
          reviveSession.SyncDeathMenu().Count==0 &&
          reviveSession.TryHandleRevive(reviveRequest,reviveSettings,out var duplicateRevive) && duplicateRevive is null &&
          reviveSession.Close()==Outcome.Ok && reviveStore.Load(96) is {Hp:12,X:50,Y:50,Level:1},
          "revived character reloads, rejects duplicate revive and saves restored life");
    var lethalMageRoot=Path.Combine(root,"lethal-mage");
    var lethalMageWorld=SpellWorld(1,new MapItemReward(3500,2));
    var lethalMageStore=new JsonCombatCharacterStore(lethalMageRoot);
    var lethalMageRoster=new AccountCharacterRoster(lethalMageRoot,lethalMageWorld,lethalMageStore,xpBands,
        classStats:classCatalog,combatSkills:combatSkillCatalog);
    if(lethalMageRoster.Create(931,1,0,94,"LethalMage",1,new(10,0),42,mageAppearance,mageKit)!=Outcome.Ok)
        throw new Exception("Missing lethal mage fixture");
    var lethalMageManager=new WorldSessions(transfers,lethalMageRoster,1);
    var lethalMageSession=lethalMageManager.Open(transfers.Issue(new WorldTransferIdentity(931,"lethalmage",1)),"lethalmage")!;
    if(lethalMageSession.Select(0,out var lethalMageRoute)!=Outcome.Ok) throw new Exception("Missing lethal mage route");
    _=lethalMageSession.PrepareZoneLoadAck();
    if(!lethalMageSession.MarkZoneLoadSent(lethalMageRoute!.Value) || !lethalMageSession.CompleteZoneLoad(mapComplete))
        throw new Exception("Missing lethal mage load");
    _=lethalMageSession.BuildInitialSight(1000,_=>"RouN",npcCatalog,mobs);
    Check(lethalMageSession.TryHandleObjectSkillCommand(wireMageRequest,1000,0,out var lethalStart) &&
          lethalStart.Single().Opcode==0x244E && lethalMageSession.TickObjectSkill(3).Single().Opcode==0x2457 &&
          lethalMageSession.TickObjectSkill(4) is var lethalPackets &&
          lethalPackets.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x2435,0x240F,0x240B,0x240C,0x2452,0x244A}) &&
          lethalPackets[^2].Payload.Span[8]==1 && lethalPackets[^1].Payload.Span.SequenceEqual(new byte[]{1,0,64,31}) && lethalMageWorld.Health(1,1).Hp==0 &&
          lethalMageRoster.CaptureOwned(931,1,lethalMageRoute.Value) is {ExperienceBand:{Level:2}},
          "lethal skill uses actual XP, level and death flag without duplicating reward");
    var deadSight=lethalMageSession.SyncMobSight(1000);
    Check(deadSight.Count==1 && deadSight[0].Opcode==0x1805 &&
          deadSight[0].Payload.Span.SequenceEqual(new byte[]{1,0}) &&
          lethalMageSession.SyncMobSight(1000).Count==0,
          "dead monster is removed once after its actual killing blow");
    var lootSettings=new ZoneInventorySettings(cell=>Na2016PlainStarterAttributes.Resolve(itemCatalog,cell),itemCatalog);
    Check(lootSettings.Attributes(new InitialItemCell(9,1,3500,2)) is byte[] lotBytes &&
          lotBytes.SequenceEqual(new byte[]{2}),"original plain stack item has the real one-byte lot attribute");
    var dropSight=lethalMageSession.SyncItemSight(1000);
    Check(dropSight.Count==1 && dropSight[0].Opcode==0x1C0B &&
          dropSight[0].Payload.Span.SequenceEqual(Convert.FromHexString("010429AC0D0000000000000000010008")),
          "kill projects physical ground item with distinct handle, actual item ID, position, source and owner bit");
    Check(lethalMageSession.SyncItemSight(1000).Count==0,
          "unchanged drop sight never duplicates the appearance packet");
    var nativeDropBody=Convert.FromHexString("05240200000078563412EFCDAB90");
    Check(ZoneLootCodec.TryReadDrop(new FiestaLibReloaded.Networking.FiestaPacket(0x3007,nativeDropBody),
          out var dropAddress,out uint dropLot,out uint dropX,out uint dropY)&&
          dropAddress==new ZoneItemAddress(9,5)&&dropLot==2&&dropX==0x12345678&&dropY==0x90ABCDEF&&
          !ZoneLootCodec.TryReadDrop(new FiestaLibReloaded.Networking.FiestaPacket(0x3007,nativeDropBody[..13]),
              out _,out _,out _,out _),
          "native 3007 is packed slot u16, lot u32, X/Y u32 and rejects truncated requests");
    var nativeDropAck=ZoneLootCodec.DropAck(0x301);
    var nativeDropMenu=ZoneLootCodec.DropMenu(new PursuitPoint(123,456));
    Check(nativeDropAck.Opcode==0x3008&&nativeDropAck.Payload.Span.SequenceEqual(new byte[]{1,3})&&
          nativeDropMenu.Opcode==0x3C01&&nativeDropMenu.Payload.Length==208&&
          nativeDropMenu.Payload.Span.Slice(128,3).SequenceEqual(new byte[]{0,255,255})&&
          BinaryPrimitives.ReadUInt32LittleEndian(nativeDropMenu.Payload.Span[131..])==123&&
          BinaryPrimitives.ReadUInt32LittleEndian(nativeDropMenu.Payload.Span[135..])==456&&
          nativeDropMenu.Payload.Span[141]==2&&nativeDropMenu.Payload.Span[142]==0&&nativeDropMenu.Payload.Span[175]==1,
          "native two-byte drop ACK and two-choice server menu have exact wire layout");
    var pickRequest=new FiestaLibReloaded.Networking.FiestaPacket(0x3009,new byte[]{4,0x29});
    Check(lethalMageSession.TryHandlePickupCommand(pickRequest,lootSettings with {PickupRange=1},1000,out var farPick) &&
          farPick.Count==1 && farPick[0].Payload.Span.SequenceEqual(Convert.FromHexString("FFFF000000004403FFFF")) &&
          lethalMageSession.SyncItemSight(1000).Count==0,
          "out of range pickup refuses and keeps the actual ground item");
    Check(lethalMageSession.TryHandlePickupCommand(pickRequest,lootSettings with {BagCapacity=1},1000,out var fullPick) &&
          fullPick.Count==1 && fullPick[0].Payload.Span.SequenceEqual(Convert.FromHexString("FFFF000000004603FFFF")),
          "full inventory cannot consume a ground item");
    Check(lethalMageSession.TryHandlePickupCommand(pickRequest,lootSettings with {Attributes=_=>null},1000,out var unknownPick) &&
          unknownPick.Count==1 && unknownPick[0].Payload.Span.SequenceEqual(Convert.FromHexString("FFFF000000004303FFFF")),
          "unencodable item cannot be silently consumed");
    Check(lethalMageSession.TryHandlePickupCommand(pickRequest,lootSettings,1000,out var pickedPackets) &&
          pickedPackets.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x3001,0x1805,0x300A}) &&
          pickedPackets[0].Payload.Span.SequenceEqual(Convert.FromHexString("01240124AC0D02")) &&
          pickedPackets[1].Payload.Span.SequenceEqual(new byte[]{4,0x29}) &&
          pickedPackets[2].Payload.Span.SequenceEqual(Convert.FromHexString("AC0D020000004103FFFF")) &&
          lethalMageSession.SyncItemSight(1000).Count==0,
          "pickup transfers the actual lot into a free cell and removes the drop once");
    Check(lethalMageSession.TryHandlePickupCommand(pickRequest,lootSettings,1000,out var repeatedPick) &&
          repeatedPick.Count==1 && repeatedPick[0].Payload.Span.SequenceEqual(Convert.FromHexString("FFFF000000004B030429")),
          "stale pickup handle cannot grant a duplicate");
    // Impact and death occur at tick 4; the fixture's ten-tick respawn delay
    // starts from the actual killing blow, not the original cast request.
    var beforeRespawn=lethalMageWorld.Tick(13).Single(f=>f.MapId==1);
    Check(beforeRespawn.RespawnedMobIds.Count==0 && lethalMageWorld.Health(1,1).Hp==0 &&
          lethalMageSession.SyncMobSight(1000,beforeRespawn).Count==0,
          "mob stays dead until its full respawn delay after actual impact");
    var respawnFrame=lethalMageWorld.Tick(14).Single(f=>f.MapId==1);
    var respawnSight=lethalMageSession.SyncMobSight(1000,respawnFrame);
    Check(respawnFrame.RespawnedMobIds.SequenceEqual(new[]{1}) &&
          respawnSight.Count==1 && respawnSight[0].Opcode==0x1C09 &&
          respawnSight[0].Payload.Span[0]==1 &&
          lethalMageWorld.Health(1,1).Hp==1 &&
          lethalMageSession.SyncMobSight(1000,respawnFrame).Count==0,
          "actual scheduled respawn advertises same stable handle with full health once");
    Check(lethalMageSession.Close()==Outcome.Ok && lethalMageStore.Load(94) is {Level:2,Experience:17} savedLoot &&
          savedLoot.Inventory!.Cells.Count(c=>c.ItemId==3500 && c.Box==9 && c.Slot==1 && c.Lot==2)==1,
          "real item lot and earned level persist after session close");
    // Independent controlled combat/drop scenario: bag is full, an actual
    // matching potion drop fits, and the persisted delta carries the new total.
    var pickupMergeRoot=Path.Combine(root,"pickup-merge");
    var pickupMergeWorld=SpellWorld(1,new MapItemReward(3500,2));
    var pickupMergeStore=new JsonCombatCharacterStore(pickupMergeRoot);
    var pickupMergeRoster=new AccountCharacterRoster(pickupMergeRoot,pickupMergeWorld,pickupMergeStore,xpBands,
        classStats:classCatalog,combatSkills:combatSkillCatalog);
    if(pickupMergeRoster.Create(960,1,0,160,"MergeMage",1,new(10,0),42,mageAppearance,mageKit)!=Outcome.Ok)
        throw new Exception("Missing pickup merge fixture");
    var pickupMergeBefore=pickupMergeStore.Load(160)!;
    pickupMergeStore.Save(pickupMergeBefore with {Inventory=new CharacterInventory(
        pickupMergeBefore.Inventory!.Cells.Append(new CharacterItemCell(9,1,3500,47)).ToArray())});
    var pickupMergeManager=new WorldSessions(transfers,pickupMergeRoster,1);
    var pickupMergeSession=pickupMergeManager.Open(transfers.Issue(new WorldTransferIdentity(960,"mergemage",1)),"mergemage")!;
    if(pickupMergeSession.Select(0,out var pickupMergeRoute)!=Outcome.Ok)
        throw new Exception("Missing pickup merge route");
    _=pickupMergeSession.PrepareZoneLoadAck();
    if(!pickupMergeSession.MarkZoneLoadSent(pickupMergeRoute!.Value)||!pickupMergeSession.CompleteZoneLoad(mapComplete))
        throw new Exception("Missing pickup merge load");
    _=pickupMergeSession.BuildInitialSight(1000,_=>"RouN",npcCatalog,mobs);
    Check(pickupMergeSession.TryHandleObjectSkillCommand(wireMageRequest,1000,0,out _) &&
        pickupMergeSession.TickObjectSkill(3).Single().Opcode==0x2457 &&
        pickupMergeSession.TickObjectSkill(4).Any(p=>p.Opcode==0x2452) &&
        pickupMergeWorld.Health(1,1).Hp==0,"pickup merge fixture kills actual monster");
    var pickupMergeDrop=pickupMergeSession.SyncItemSight(1000).Single(p=>p.Opcode==0x1C0B);
    var pickupMergeReq=new FiestaLibReloaded.Networking.FiestaPacket(0x3009,pickupMergeDrop.Payload.Span.Slice(1,2).ToArray());
    var pickupFullSettings=lootSettings with {BagCapacity=2};
    Check(pickupMergeSession.TryHandlePickupCommand(pickupMergeReq,pickupFullSettings with {Attributes=_=>null},1000,out var pickupUnencodable) &&
        pickupUnencodable.Single().Payload.Span.SequenceEqual(Convert.FromHexString("FFFF000000004303FFFF")) &&
        pickupMergeStore.Load(160)!.Inventory!.Cells.Single(c=>c.Box==9&&c.Slot==1).Lot==47 &&
        pickupMergeSession.SyncItemSight(1000).Count==0,
        "unencodable merged delta refuses without persisting or consuming ground drop");
    Check(pickupMergeSession.TryHandlePickupCommand(pickupMergeReq,pickupFullSettings,1000,out var pickupMergePackets) &&
        pickupMergePackets.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x3001,0x1805,0x300A}) &&
        pickupMergePackets[0].Payload.Span.SequenceEqual(Convert.FromHexString("01240124AC0D31")) &&
        pickupMergePackets[2].Payload.Span.SequenceEqual(Convert.FromHexString("AC0D020000004103FFFF")) &&
        pickupMergeStore.Load(160)!.Inventory!.Cells.Count(c=>c.Box==9)==2 &&
        pickupMergeStore.Load(160)!.Inventory!.Cells.Single(c=>c.Box==9&&c.Slot==1).Lot==49,
        "full bag pickup sends merged total but acknowledges actual ground lot and saves before reply");
    Check(pickupMergeSession.TryHandlePickupCommand(pickupMergeReq,pickupFullSettings,1000,out var pickupMergeReplay) &&
        pickupMergeReplay.Single().Payload.Span[6]==0x4B &&
        pickupMergeSession.Close()==Outcome.Ok &&
        pickupMergeStore.Load(160)!.Inventory!.Cells.Single(c=>c.Box==9&&c.Slot==1).Lot==49,
        "merged pickup cannot be duplicated by replay and survives close");
    var repeatedSight=initialSession.BuildInitialSight(10000,_=>"RouN",npcCatalog,mobs);
    Check(typed[0].Payload.Span.SequenceEqual(repeatedSight[0].Payload.Span),
          "same map entity IDs retain their handles");
    Check(initialSession.ResolveVisibleMob(mappedMob,10000)==1 &&
          initialSession.ResolveVisibleMob(mappedMob,1) is null &&
          initialSession.ResolveVisibleMob(mappedNpc,10000) is null &&
          initialSession.ResolveVisibleMob(ushort.MaxValue,10000) is null,
          "reverse lookup checks entity type and current sight radius");
    FiestaLibReloaded.Networking.FiestaPacket TargetRequest(ushort handle)
    {
        var bytes=new byte[2];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bytes,handle);
        return new FiestaLibReloaded.Networking.FiestaPacket(0x2401,bytes);
    }
    Check(initialSession.TryHandleTargetRequest(TargetRequest(mappedMob),10000,out var targetReply) &&
          targetReply.Count==1 && initialSession.ResolveSelectedMob(10000)==1,
          "target request resolves the selected living monster");
    var targetBody=targetReply[0].Payload.ToArray();
    var liveHealth=world.Health(initialRoute!.Value.MapId,1);
    Check(targetReply[0].Opcode==0x2402 && targetBody.Length==30 && targetBody[0]==0 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(targetBody.AsSpan(1))==mappedMob &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(targetBody.AsSpan(3))==liveHealth.Hp &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(targetBody.AsSpan(7))==liveHealth.MaxHp &&
          targetBody[27]==60,
          "target reply projects authoritative HP and level in exact layout");
    Check(initialSession.TryHandleTargetRequest(TargetRequest(mappedNpc),10000,out var npcTarget) &&
          npcTarget.Count==0 && initialSession.TryHandleTargetRequest(TargetRequest(mappedMob),1,out var farTarget) &&
          farTarget.Count==0 && initialSession.ResolveSelectedMob(1) is null,
          "unresolved target requests ignored without disconnect");
    Check(!initialSession.TryHandleTargetRequest(new FiestaLibReloaded.Networking.FiestaPacket(0x2401,new byte[]{1}),10000,out var invalidTarget) &&
          invalidTarget.Count==0 && initialSession.ResolveSelectedMob(10000)==1,
          "malformed target request does not replace valid selection");
    Check(initialSession.TryHandleTargetRequest(TargetRequest(ushort.MaxValue),10000,out var clearedTarget) &&
          clearedTarget.Count==1 && clearedTarget[0].Payload.Span[1]==255 && clearedTarget[0].Payload.Span[2]==255 &&
          initialSession.ResolveSelectedMob(10000) is null,"explicit deselection");
    Check(initialSession.TryHandleTargetRequest(TargetRequest(mappedMob),10000,out var retargeted) &&
          BinaryPrimitives.ReadUInt16LittleEndian(retargeted[0].Payload.Span[28..])==
              unchecked((ushort)(BinaryPrimitives.ReadUInt16LittleEndian(targetBody.AsSpan(28))+1)) && initialSession.ResolveSelectedMob(10000)==1,
          "retarget emits next authoritative monster HP order");
    var startAttack=new FiestaLibReloaded.Networking.FiestaPacket(0x242B,Array.Empty<byte>());
    var stopAttack=new FiestaLibReloaded.Networking.FiestaPacket(0x2432,Array.Empty<byte>());
    Check(!initialSession.TryHandleNormalAttackCommand(new FiestaLibReloaded.Networking.FiestaPacket(0x242B,new byte[]{1}),10000) &&
          initialSession.TickNormalAttack(10000,0).Outcome==Outcome.Missing,
          "attack command requires empty payload and explicit start");
    Check(initialSession.TryHandleNormalAttackCommand(startAttack,10000) &&
          initialSession.TickNormalAttack(10000,0).Outcome==Outcome.OutOfRange &&
          world.Health(1,1)==liveHealth,"existing engine refuses distant attack without HP change");
    Check(initialSession.TryHandleNormalAttackCommand(stopAttack,10000) &&
          initialSession.TickNormalAttack(10000,0).Outcome==Outcome.Missing,
          "stop cancels normal attack");
    var meleeMotion=new ZoneMovementTransport(initialSession);
    var meleeOrigin=initialSession.ZonePosition()!.Value;
    byte[] meleePath=new byte[16];
    BinaryPrimitives.WriteUInt32LittleEndian(meleePath,(uint)meleeOrigin.X);
    BinaryPrimitives.WriteUInt32LittleEndian(meleePath.AsSpan(4),(uint)meleeOrigin.Y);
    BinaryPrimitives.WriteUInt32LittleEndian(meleePath.AsSpan(8),(uint)(meleeOrigin.X+1));
    BinaryPrimitives.WriteUInt32LittleEndian(meleePath.AsSpan(12),(uint)meleeOrigin.Y);
    Check(initialSession.TryHandleNormalAttackCommand(startAttack,10000)&&
        meleeMotion.TryHandle(new FiestaPacket(0x2019,meleePath),out var movementCease)&&
        movementCease.Single().Opcode==0x243D&&meleeMotion.IsMoving&&
        initialSession.ZonePosition()==meleeOrigin&&initialSession.TickNormalAttack(10000,0).Outcome==Outcome.Missing,
        "moving without native MovingShot cuts normal attack before movement step");
    Check(initialSession.TryHandleNormalAttackCommand(startAttack,10000,out var movingAttack,moving:meleeMotion.IsMoving)&&
        movingAttack.Single().Opcode==0x243D&&initialSession.TickNormalAttack(10000,0).Outcome==Outcome.Missing&&
        meleeMotion.TryHandle(new FiestaPacket(0x2012,meleePath[..8]),out _)&&!meleeMotion.IsMoving,
        "moving start cannot rearm unsupported normal attack; stop permits fresh start");
    Check(initialSession.TryHandleNormalAttackCommand(startAttack,10000) &&
          initialSession.TryHandleTargetRequest(new FiestaLibReloaded.Networking.FiestaPacket(0x2408,Array.Empty<byte>()),10000,out var untarget) &&
          untarget.Count==1 && untarget[0].Opcode==0x243D &&
          initialSession.ResolveSelectedMob(10000) is null &&
          initialSession.TickNormalAttack(10000,0).Outcome==Outcome.Missing,
          "native untarget cancels selection and active attack");
    Check(initialSession.TryHandleTargetRequest(TargetRequest(mappedMob),10000,out _) &&
          initialSession.TryHandleNormalAttackCommand(startAttack,10000),"normal attack active before transfer");
    var handleFixture=new ZoneEntityHandles();
    Check(handleFixture.Mob(500)==1 && handleFixture.Mob(500)==1 &&
          handleFixture.Mob(501)==2 && handleFixture.Npc(500)==17084 &&
          handleFixture.ResolveMob(1)==500 && handleFixture.ResolveNpc(17084)==500 &&
          handleFixture.ResolveNpc(1) is null && handleFixture.Mob(0) is null &&
          new ZoneEntityHandles().ResolveMob(1) is null,
          "stable typed and map-local allocation");
    var lootHandles=new ZoneEntityHandles();
    for(int i=1;i<=3000;i++) _=lootHandles.Drop(i);
    Check(lootHandles.Drop(3001) is null,"ground item handle pool respects live objects");
    lootHandles.RetireMissingDrops(id=>id!=1);
    Check(lootHandles.Drop(3001)==10500 && lootHandles.Drop(2)==10501,
        "expired out-of-sight item frees its handle without recycling a live object");
    for(int i=501;i<756;i++) _=handleFixture.Npc(i);
    Check(handleFixture.Npc(755)==17339 && handleFixture.Npc(756) is null &&
          handleFixture.Npc(500)==17084,"NPC pool exhaustion fails without reusing live handles");
    Check(initialSession.TransferZone(2,new(10,0),out var nextLoadRoute)==Outcome.Ok &&
          nextLoadRoute.HasValue && !initialSession.IsZoneLoaded &&
          !initialSession.CompleteZoneLoad(mapComplete) && !initialSession.MarkZoneLoadSent(initialRoute!.Value) &&
          initialSession.ResolveVisibleMob(mappedMob,10000) is null && initialSession.ResolveSelectedMob(10000) is null &&
          !initialSession.TryHandleTargetRequest(TargetRequest(mappedMob),10000,out var staleTarget) && staleTarget.Count==0,
          "map transfer invalidates previous load state");
    bool unmapped=false;
    try { initialSession.BuildInitialZonePackets(_=>null); }
    catch(InvalidDataException) { unmapped=true; }
    Check(unmapped && initialSession.TickNormalAttack(10000,0).Outcome==Outcome.Missing &&
          !initialSession.TryHandleNormalAttackCommand(startAttack,10000),
          "transfer clears attack state before next load");
    // Synthetic loopback transport: admitted session and fixture attributes, never a retail client.
    using var entryDeadline=new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var ct=entryDeadline.Token;
    using(var refusedWire=new MemoryStream())
    using(var refusedConnection=new FiestaLibReloaded.Networking.FiestaConnection(refusedWire))
    {
        Check(!await ZoneInitialTransport.ExchangeAsync(refusedConnection,initialSession,initialRoute!.Value,
            _=>"Rou",starterSkills,_=>null,npcCatalog,mobs,10000,ct) && refusedWire.ToArray().Length==0,
            "stale route cannot write any Zone entry data");
    }
    using(var missingWire=new MemoryStream())
    using(var missingConnection=new FiestaLibReloaded.Networking.FiestaConnection(missingWire))
    {
        bool missingTransportAttributes=false;
        try { _=await ZoneInitialTransport.ExchangeAsync(missingConnection,initialSession,nextLoadRoute!.Value,
            _=>"Rou",starterSkills,_=>null,npcCatalog,mobs,10000,ct); }
        catch(InvalidDataException) { missingTransportAttributes=true; }
        Check(missingTransportAttributes && missingWire.ToArray().Length==0 && !initialSession.IsZoneLoaded,
            "missing item attributes fail before first network write");
    }
    ushort nearMob;
    var entryListener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
    entryListener.Start(1);
    try
    {
        using var remote=new System.Net.Sockets.TcpClient(System.Net.Sockets.AddressFamily.InterNetwork);
        await remote.ConnectAsync(System.Net.IPAddress.Loopback,((System.Net.IPEndPoint)entryListener.LocalEndpoint).Port,ct);
        using var local=await entryListener.AcceptTcpClientAsync(ct);
        using var serverConnection=new FiestaLibReloaded.Networking.FiestaConnection(local.GetStream());
        using var peerConnection=new FiestaLibReloaded.Networking.FiestaConnection(remote.GetStream());
        var exchange=ZoneInitialTransport.ExchangeAsync(serverConnection,initialSession,nextLoadRoute!.Value,
            _=>"Rou",starterSkills,c=>c.Box==8?new byte[65]:new byte[]{(byte)c.Lot},npcCatalog,mobs,10000,ct).AsTask();
        var firstBurst=new List<FiestaLibReloaded.Networking.FiestaPacket>();
        for(int i=0;i<18;i++)firstBurst.Add(await peerConnection.ReadPacketAsync(ct));
        Check(firstBurst[0].Opcode==0x1038 && firstBurst[^1].Opcode==0x1802 &&
            firstBurst.Count(p=>p.Opcode==0x1047)==4 && !initialSession.IsZoneLoaded,
            "initial burst reaches TCP peer before map completion");
        await peerConnection.WritePacketAsync(mapComplete,ct);
        var secondBurst=new List<FiestaLibReloaded.Networking.FiestaPacket>();
        for(int i=0;i<36;i++)secondBurst.Add(await peerConnection.ReadPacketAsync(ct));
        Check(await exchange && initialSession.IsZoneLoaded &&
            secondBurst.Take(29).All(p=>p.Opcode==0x1C04) &&
            secondBurst[29].Opcode==0x1C05 && secondBurst[30].Opcode==0x1C09 &&
            secondBurst[31].Opcode==0x203E && secondBurst[32].Opcode==0x1035 &&
            secondBurst[^1].Opcode==0x245F,"post-load burst order on actual loopback TCP");
        nearMob=System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(secondBurst[30].Payload.Span[1..]);
    }
    finally { entryListener.Stop(); }
    Check(initialSession.TryHandleNormalAttackCommand(startAttack,10000) &&
          initialSession.TickNormalAttack(10000,0).Outcome==Outcome.Missing &&
          initialSession.TryHandleTargetRequest(TargetRequest(nearMob),10000,out _) &&
          initialSession.TryHandleNormalAttackCommand(startAttack,10000),
          "new map requires fresh target selection");
    var beforeHit=world.Health(2,1);
    var actualHit=initialSession.TickNormalAttack(10000,0,500,out var attackReply);
    Check(actualHit.Outcome==Outcome.Ok && actualHit.Hit is { } hit &&
          hit.AppliedDamage>0 && hit.Health.Hp==beforeHit.Hp-hit.AppliedDamage &&
          world.Health(2,1)==hit.Health,"attack reaches existing combat resolver and changes authoritative HP");
    var swing=attackReply.First().Payload.ToArray();
    var impact=attackReply.Single(p=>p.Opcode==0x2448).Payload.ToArray();
    Check(attackReply[0].Opcode==0x2447 && swing.Length==9 && impact.Length==16 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(swing)==initialSession.Handle &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(swing.AsSpan(2))==nearMob &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(swing.AsSpan(5))==500 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(impact.AsSpan(6))==actualHit.Hit!.Value.AppliedDamage &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(impact.AsSpan(8))==actualHit.Hit!.Value.Health.Hp &&
          swing[7]==impact[14] && swing[8]==impact[15],
          "wire swing and damage reflect one committed engine hit");
    var missedSwing=ZoneNormalAttackCodec.EncodeHit(8000,1,new PlayerHitResult(0,new(200,200),false){Missed=true},500,3,1,1);
    Check(missedSwing.Count==2 && missedSwing[1].Payload.Span[4]==4 &&
          ZoneMobMotionCodec.Impact(1,8000,0,42,1,1).Payload.Span[4]==4,
          "Zone.h miss bit is projected for both normal attack directions");
    var killPackets=ZoneNormalAttackCodec.EncodeHit(8000,1,new PlayerHitResult(20,new(0,200),true){ExperienceAwarded=17},500,3,1,1);
    Check(killPackets.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x2447,0x240B,0x2448,0x244A,0x243D}) &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(killPackets[1].Payload.Span)==17 &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(killPackets[2].Payload.Span[8..])==0 &&
          killPackets[3].Payload.Span.SequenceEqual(new byte[]{1,0,64,31}),
          "synthetic killing blow projects XP zero HP death and stop in order");
    var afterHit=world.Health(2,1);
    var repeatHit=initialSession.TickNormalAttack(10000,0,500,out var repeatReply);
    Check(repeatReply.Count==0,"failed or cooldown tick emits no damage packets");
    Check(repeatHit.Outcome==(afterHit.Alive?Outcome.Cooldown:Outcome.Missing) &&
          world.Health(2,1)==afterHit,"repeat cannot bypass cooldown or death");
    Check(initialSession.TryHandleNormalAttackCommand(stopAttack,10000,out var stopReply) &&
          stopReply.Count==1 && stopReply[0].Opcode==0x243D &&
          System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(stopReply[0].Payload.Span)==initialSession.Handle,
          "stop request returns own cease-fire packet");
    Check(initialSession.TickNormalAttack(10000,100).Outcome==Outcome.Missing &&
          initialSession.Close()==Outcome.Ok && world.PlayerCount==0,
          "stop and disconnect preserve authoritative state");
    // Failure after the client completion, before post-load packets reach the peer.
    var failingSession=manager.Open(transfers.Issue(new WorldTransferIdentity(505,"transportfail",1)),"transportfail")
        ?? throw new Exception("Missing failure fixture session");
    if(failingSession.CreateBasicCharacter(0,15,"FailureFixture",basicAppearance,starterCatalog,_=>1)!=Outcome.Ok)
        throw new Exception("Failure fixture creation failed");
    var failingReservation=failingSession.PrepareZoneEntry(0) ?? throw new Exception("Missing failure reservation");
    if(failingSession.RedeemZoneEntry(failingReservation,1,out var failingRoute)!=Outcome.Ok || failingRoute is null)
        throw new Exception("Failure fixture admission failed");
    using var failureDeadline=new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var failureListener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
    failureListener.Start(1);
    try
    {
        using var remoteFailure=new System.Net.Sockets.TcpClient(System.Net.Sockets.AddressFamily.InterNetwork);
        await remoteFailure.ConnectAsync(System.Net.IPAddress.Loopback,((System.Net.IPEndPoint)failureListener.LocalEndpoint).Port,failureDeadline.Token);
        using var localFailure=await failureListener.AcceptTcpClientAsync(failureDeadline.Token);
        using var failureServer=new FiestaLibReloaded.Networking.FiestaConnection(localFailure.GetStream());
        using var failurePeer=new FiestaLibReloaded.Networking.FiestaConnection(remoteFailure.GetStream());
        int mapLookups=0;
        var failedExchange=ZoneInitialTransport.ExchangeAsync(failureServer,failingSession,failingRoute.Value,
            _=>++mapLookups==1?"RouN":"Unknown",starterSkills,c=>c.Box==8?new byte[65]:new byte[]{(byte)c.Lot},
            npcCatalog,mobs,10000,failureDeadline.Token).AsTask();
        for(int i=0;i<18;i++) _=await failurePeer.ReadPacketAsync(failureDeadline.Token);
        await failurePeer.WritePacketAsync(mapComplete,failureDeadline.Token);
        bool failedAfterCompletion=false;
        try { _=await failedExchange; }
        catch(InvalidDataException) { failedAfterCompletion=true; }
        Check(failedAfterCompletion && mapLookups==2 && !failingSession.IsZoneLoaded &&
            !failingSession.TryHandleNormalAttackCommand(startAttack,10000),
            "failed post-load projection revokes gameplay state");
        using var retryWire=new MemoryStream();
        using var retryConnection=new FiestaLibReloaded.Networking.FiestaConnection(retryWire);
        Check(!await ZoneInitialTransport.ExchangeAsync(retryConnection,failingSession,failingRoute.Value,
            _=>"RouN",starterSkills,c=>c.Box==8?new byte[65]:new byte[]{(byte)c.Lot},
            npcCatalog,mobs,10000,failureDeadline.Token) && retryWire.ToArray().Length==0,
            "partially sent admission cannot be retried");
    }
    finally { failureListener.Stop(); }
    Check(failingSession.Close()==Outcome.Ok && world.PlayerCount==0,
        "failed Zone session remains closable and saves through existing engine");
    var creationPolicy=await CharacterCreationPolicy.LoadAsync(fixtureDirectory);
    // Owned loopback lobby: fixed local wall-clock time, two requests, then malformed input.
    // The test uses an independent roster identity and the existing admission path.
    using (var timeLimit=new CancellationTokenSource(TimeSpan.FromSeconds(15)))
    {
        var timeToken=timeLimit.Token;
        var timeListener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
        timeListener.Start(1);
        try
        {
            using var remote=new System.Net.Sockets.TcpClient(System.Net.Sockets.AddressFamily.InterNetwork);
            await remote.ConnectAsync(System.Net.IPAddress.Loopback,
                ((System.Net.IPEndPoint)timeListener.LocalEndpoint).Port,timeToken);
            using var local=await timeListener.AcceptTcpClientAsync(timeToken);
            using var timeServer=new FiestaLibReloaded.Networking.FiestaConnection(local.GetStream());
            using var peer=new FiestaLibReloaded.Networking.FiestaConnection(remote.GetStream());
            var messages=new List<string>();
            var timeClock=new FixedWorldTime();
            var timeLobby=WorldLobbyTransport.RunAsync(timeServer,manager,_=>presentation,
                starterCatalog,creationPolicy,()=>throw new InvalidOperationException("Unexpected allocation"),
                _=>null,_=>null,1,timeToken,messages.Add,timeClock).AsTask();
            var timeSeed=await peer.ReadPacketAsync(timeToken);
            if(timeSeed.Opcode!=0x0807)throw new Exception("Missing fixture World seed");
            await peer.WritePacketAsync(WorldRequest("timefixture",
                transfers.Issue(new WorldTransferIdentity(909090,"timefixture",1))),timeToken);
            var timeList=await peer.ReadPacketAsync(timeToken);
            if(timeList.Opcode!=0x0C14)throw new Exception("Missing admitted fixture roster");
            await peer.WritePacketAsync(new FiestaLibReloaded.Networking.FiestaPacket(0x080D,Array.Empty<byte>()),timeToken);
            var firstTime=await peer.ReadPacketAsync(timeToken);
            timeClock.Advance(TimeSpan.FromSeconds(1));
            await peer.WritePacketAsync(new FiestaLibReloaded.Networking.FiestaPacket(0x080D,Array.Empty<byte>()),timeToken);
            var nextTime=await peer.ReadPacketAsync(timeToken);
            Check(firstTime.Opcode==0x080E && firstTime.Payload.Span.SequenceEqual(new byte[]{13,14,59}) &&
                  nextTime.Opcode==0x080E && nextTime.Payload.Span.SequenceEqual(new byte[]{13,15,0}),
                  "World lobby returns exact local hours minutes seconds and handles repeated requests");
            await peer.WritePacketAsync(new FiestaLibReloaded.Networking.FiestaPacket(0x080D,new byte[]{1}),timeToken);
            Check(await timeLobby is null &&
                  messages.Count(m=>m=="WorldLobby: phase=GameTimeWrite; event=GameTimeSent")==2 &&
                  messages.Last()=="WorldLobby: phase=LobbyRead; end=UnexpectedPacket" &&
                  await remote.GetStream().ReadAsync(new byte[1].AsMemory(),timeToken)==0,
                  "nonempty game time request remains rejected without a response");
        }
        finally { timeListener.Stop(); }
    }
    string wireName=Enumerable.Range(1,100).Select(i=>"LabHero"+i).First(creationPolicy.AllowsName);
    var approvedLook=new CharacterAppearance(0,1,1,creationPolicy.FreeHair[0],
        creationPolicy.FreeColors[0],creationPolicy.FreeFaces[0]);
    Check(creationPolicy.AllowsAppearance(approvedLook) && !creationPolicy.AllowsName("Bad Name"),
        "reviewed name and grade-zero appearance tables loaded");
    var wireCreator=manager.Open(transfers.Issue(new WorldTransferIdentity(606,"wirecreator",1)),"wirecreator")
        ?? throw new Exception("Missing wire creator");
    int allocated=0;
    async Task<(bool Created, FiestaLibReloaded.Networking.FiestaPacket Reply)> CreateWire(
        byte requestedSlot,string requestedName,byte requestedClass)
    {
        byte[] data=new byte[25];
        data[0]=requestedSlot;
        System.Text.Encoding.ASCII.GetBytes(requestedName).CopyTo(data,1);
        data[21]=(byte)((requestedClass<<2)|3); // untrusted race bits deliberately wrong
        data[22]=approvedLook.Hair;data[23]=approvedLook.HairColor;data[24]=approvedLook.Face;
        using var wire=new MemoryStream();
        using var connection=new FiestaLibReloaded.Networking.FiestaConnection(wire);
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        bool created=await WorldCreationTransport.HandleAsync(connection,wireCreator,
            new FiestaLibReloaded.Networking.FiestaPacket(0x1401,data),starterCatalog,creationPolicy,
            ()=>16+allocated++,_=>1,limit.Token);
        wire.Position=0;
        return (created,await connection.ReadPacketAsync(limit.Token));
    }
    var badCreate=await CreateWire(0,"Bad Name",1);
    var badClassCreate=await CreateWire(0,wireName,26);
    Check(!badCreate.Created && badCreate.Reply.Opcode==0x1404 &&
        badCreate.Reply.Payload.Span.SequenceEqual(new byte[]{0x82,0}) &&
        !badClassCreate.Created && badClassCreate.Reply.Payload.Span.SequenceEqual(new byte[]{0x83,0}) &&
        allocated==0 && wireCreator.ListCharacters().Count==0,
        "invalid name and advanced class refused before character allocation");
    var goodCreate=await CreateWire(0,wireName,1);
    var createdOwned=wireCreator.ListCharacters().Single();
    Check(goodCreate.Created && goodCreate.Reply.Opcode==0x1406 &&
        goodCreate.Reply.Payload.Length==131 && goodCreate.Reply.Payload.Span[0]==1 &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(goodCreate.Reply.Payload.Span[1..])==16 &&
        System.Text.Encoding.ASCII.GetString(goodCreate.Reply.Payload.Span.Slice(28,4))=="RouN" &&
        goodCreate.Reply.Payload.Span[45]==5 && goodCreate.Reply.Payload.Span[121]==0 &&
        createdOwned.Appearance==approvedLook && createdOwned.TutorialState==0 &&
        createdOwned.StarterKit?.WeaponId==250 && world.PlayerCount==0,
        "wire creation returns new avatar and stores approved race, kit and tutorial state");
    var duplicateCreate=await CreateWire(0,wireName,1);
    Check(!duplicateCreate.Created && duplicateCreate.Reply.Payload.Span.SequenceEqual(new byte[]{0x85,0}) &&
        allocated==1 && wireCreator.Close()==Outcome.Ok,"occupied slot refused without duplicate creation");
    var restartedRoster=new AccountCharacterRoster(root,World(),new JsonCombatCharacterStore(root));
    var savedKit=restartedRoster.List(404,1).Single().StarterKit;
    Check(savedKit is { WeaponId:250, Sp:10, HpStones:15, SpStones:7 } &&
          savedKit.Items.Count==2 && savedKit.SkillIds.SequenceEqual(fighterKit!.SkillIds) &&
          savedKit.InitialEquipment().SequenceEqual(fighterKit.InitialEquipment()),
          "initial grant persisted once and restored with ownership");

    Check(restartedRoster.List(606,1).Single() is {CharacterId:16,TutorialState:0} restoredCreated &&
        restoredCreated.Appearance==approvedLook && restoredCreated.StarterKit?.WeaponId==250,
        "wire-created character survives restart with tutorial state and starter kit");
    var tutorialSession=manager.Open(transfers.Issue(new WorldTransferIdentity(606,"wirecreator",1)),"wirecreator")
        ?? throw new Exception("Missing tutorial session");
    async Task<(ZoneReservation? Reservation, IReadOnlyList<FiestaLibReloaded.Networking.FiestaPacket> Replies)> TutorialWire(
        ushort opcode,byte value)
    {
        using var wire=new MemoryStream();
        using var connection=new FiestaLibReloaded.Networking.FiestaConnection(wire);
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var reservation=await WorldSelectionTransport.HandleAsync(connection,tutorialSession,
            new FiestaLibReloaded.Networking.FiestaPacket(opcode,new byte[]{value}),
            _=>presentation with {LoginMap="RouN",TutorialState=2},_=>9011,limit.Token);
        wire.Position=0;
        var replies=new List<FiestaLibReloaded.Networking.FiestaPacket>();
        while(wire.Position<wire.Length) replies.Add(await connection.ReadPacketAsync(limit.Token));
        return (reservation,replies);
    }
    var unsolicited=await TutorialWire(0x1111,1);
    Check(unsolicited.Reservation is null && unsolicited.Replies.Count==0 &&
        tutorialSession.ListCharacters().Single().TutorialState==0,"unsolicited skip cannot change tutorial");
    var question=await TutorialWire(0x1001,0);
    Check(question.Reservation is null && question.Replies.Single().Opcode==0x1110 &&
        question.Replies.Single().Payload.Span.SequenceEqual(new byte[1]) && world.PlayerCount==0,
        "new avatar receives tutorial question rather than Zone address");
    var playTutorial=await TutorialWire(0x1111,0);
    Check(playTutorial.Reservation is null && playTutorial.Replies.Single().Opcode==0x1002 &&
        tutorialSession.ListCharacters().Single().TutorialState==0,
        "unsupported tutorial play request does not mark tutorial skipped");
    _=await TutorialWire(0x1001,0);
    _=await TutorialWire(0x1001,1);
    var staleTutorial=await TutorialWire(0x1111,1);
    Check(staleTutorial.Reservation is null && staleTutorial.Replies.Count==0 &&
        tutorialSession.ListCharacters().Single().TutorialState==0,
        "new selection cancels previous tutorial question");
    _=await TutorialWire(0x1001,0);
    var invalidAnswer=await TutorialWire(0x1111,2);
    Check(invalidAnswer.Reservation is null && invalidAnswer.Replies.Single().Opcode==0x1002 &&
        tutorialSession.ListCharacters().Single().TutorialState==0,
        "only explicit skip value one is accepted");
    _=await TutorialWire(0x1001,0);
    var skipped=await TutorialWire(0x1111,1);
    Check(skipped.Reservation is {CharacterId:16,MapId:1} &&
        skipped.Replies.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x1003,0x7005,0x700D,0x700F,0x7032,0x7033,0x7034}) &&
        tutorialSession.ListCharacters().Single().TutorialState==2 && world.PlayerCount==0,
        "explicit skip persists and reserves original starting map");
    var replayedSkip=await TutorialWire(0x1111,1);
    var tutorialList=tutorialSession.BuildCharacterList(_=>presentation with {LoginMap="RouN",TutorialState=0});
    Check(replayedSkip.Reservation is null && replayedSkip.Replies.Count==0 &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(tutorialList.Payload.Span.Slice(128,4))==2 &&
        tutorialSession.Close()==Outcome.Ok &&
        new AccountCharacterRoster(root,World(),new JsonCombatCharacterStore(root)).List(606,1).Single().TutorialState==2,
        "skip cannot replay and state survives restart");
    // End-to-end synthetic client: all three TCP transports share one account,
    // the real reservation store and persistent roster. Security fixture is test-only;
    // inventory uses a narrowly scoped observed warrior starter profile.
    using (var pipelineLimit=new CancellationTokenSource(TimeSpan.FromSeconds(30)))
    {
        var pipelineToken=pipelineLimit.Token;
        async Task<(FiestaLibReloaded.Networking.FiestaConnection Server,
            FiestaLibReloaded.Networking.FiestaConnection Peer,ushort Port)> PipelinePair()
        {
            var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
            listener.Start(1);
            try
            {
                ushort port=(ushort)((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
                var client=new System.Net.Sockets.TcpClient(System.Net.Sockets.AddressFamily.InterNetwork);
                await client.ConnectAsync(System.Net.IPAddress.Loopback,port,pipelineToken);
                var accepted=await listener.AcceptTcpClientAsync(pipelineToken);
                return (new(accepted.GetStream()),new(client.GetStream()),port);
            }
            finally { listener.Stop(); }
        }
        using var pipelineListeners=new LocalGameListeners(0,0,0);
        async Task<FiestaLibReloaded.Networking.FiestaConnection> ConnectPipelinePeer(ushort port)
        {
            var client=new System.Net.Sockets.TcpClient(System.Net.Sockets.AddressFamily.InterNetwork);
            try
            {
                await client.ConnectAsync(System.Net.IPAddress.Loopback,port,pipelineToken);
                return new(client.GetStream());
            }
            catch { client.Dispose(); throw; }
        }
        Check(new[]{pipelineListeners.LoginPort,pipelineListeners.WorldPort,pipelineListeners.ZonePort}
            .Distinct().Count()==3,"local game listeners bind three separate TCP endpoints");
        var returnZonePair=await PipelinePair();
        using var returnZoneServer=returnZonePair.Server;
        using var returnZonePeer=returnZonePair.Peer;
        var pipelineLogin=new LoginSession(new LoginVersionGate("fixture-version"),
            new LoginAccountGate(new LocalTestAccount("pipeline","test-only-password"u8)));
        var lobbySource=new TaskCompletionSource<WorldLobbyEntry>(TaskCreationOptions.RunContinuationsAsynchronously);
        var loadedSource=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gameplayResult=new TaskCompletionSource<GameplayTransportResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var movementStart=new TaskCompletionSource<PursuitPoint>(TaskCreationOptions.RunContinuationsAsynchronously);
        var movementReached=new TaskCompletionSource<PursuitPoint>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var gameplayStop=CancellationTokenSource.CreateLinkedTokenSource(pipelineToken);
        // Synthetic gate near the starter, using the existing catalogue parser and portal engine.
        string pipelineGatePath=Path.Combine(root,"pipeline-gate.txt");
        File.WriteAllText(pipelineGatePath,File.ReadAllText(npcFixture)
            .Replace("RouN 10 20 -62","RouN 6888 7045 -62")
            .Replace("#End","#recordin ShineNPC RespawnFixture Rou 5 6 0 0 Gate BackRouN\n#recordin LinkTable BackRouN RouN RouN 6888 7045 0 1\n#End"));
        var pipelineNpcs=NpcPortalCatalog.FromTables(npcMapTable,Fiesta.Emu.Zone.Data.ShineTable.ParseFile(pipelineGatePath));
        int? PipelineMap(string name)=>name=="RouN"?1:name=="Rou"?2:null;
        string? PipelineName(int map)=>map==1?"RouN":map==2?"Rou":null;
        foreach(var fixtureGate in pipelineNpcs.Gates)
            world.RegisterPortal(pipelineNpcs.Bind(fixtureGate,PipelineMap,1000,150));
        var returnEndpoint=new System.Net.IPEndPoint(System.Net.IPAddress.Loopback,returnZonePair.Port);
        var pipelinePortals=new ZonePortalSettings(pipelineNpcs,mobs,PipelineName,PipelineMap,
            (source,dest)=>source==1 && dest==2,_=>new PortalAccessProfile(1,false),
            new CrossZoneSettings(map=>map==1?returnEndpoint:null,
                (active,route,_)=>ValueTask.FromResult<FiestaLibReloaded.Networking.FiestaConnection?>(
                    // Synthetic test owns both ends of this exact replacement connection.
                    active.AccountId==707 && route.CharacterId==17 && route.MapId==1?returnZoneServer:null),
                integrity,starterSkills,Na2016CapturedStarterAttributes.Resolve));
        var host=new GameSessionHost(roster,new GameSessionSettings(
            new LoginWorld(1,"Lab",6),pipelineListeners.WorldPort,
            _=>presentation with {LoginMap="RouN",TutorialState=0},starterCatalog,creationPolicy,
            ()=>17,map=>map=="RouN"?1:null,map=>map==1?pipelineListeners.ZonePort:null,
            integrity,PipelineName,starterSkills,Na2016CapturedStarterAttributes.Resolve,pipelineNpcs,mobs,10000));
        var hostTask=host.RunLocalAsync(pipelineListeners,pipelineLogin,1,new PipelineFixtureSecurity(),707,
            socket=>new FiestaLibReloaded.Networking.FiestaConnection(socket.GetStream()),
            socket=>new FiestaLibReloaded.Networking.FiestaConnection(socket.GetStream()),
            (socket,entry,_)=>{
                // Only the isolated synthetic test supplies this test admission.
                lobbySource.TrySetResult(entry);
                return ValueTask.FromResult<FiestaLibReloaded.Networking.FiestaConnection?>(
                    new FiestaLibReloaded.Networking.FiestaConnection(socket.GetStream()));
            },
            async (worldConnection,zoneConnection,activeSession,route,token)=>{
                loadedSource.TrySetResult(activeSession.IsZoneLoaded && route.MapId==1);
                var start=activeSession.ZonePosition() ?? throw new Exception("Missing loaded position");
                movementStart.TrySetResult(start);
                int clock=1000;
                var result=await ZoneGameplayTransport.RunAsync(worldConnection,zoneConnection,activeSession,
                    10000,500,()=>clock++,now=>{
                        _=world.Tick(now);
                        if(activeSession.ZonePosition() is PursuitPoint p && p==new PursuitPoint(start.X+3,start.Y))
                            movementReached.TrySetResult(p);
                    },gameplayStop.Token,pipelinePortals,
                    new ZoneInventorySettings(cell=>Na2016PlainStarterAttributes.Resolve(starterCatalog,cell),itemCatalog));
                gameplayResult.TrySetResult(result);
            },pipelineToken);
        async Task Send(FiestaLibReloaded.Networking.FiestaConnection peer,ushort opcode,byte[] body)
            => await peer.WritePacketAsync(new FiestaLibReloaded.Networking.FiestaPacket(opcode,body),pipelineToken);
        using var pipelineLoginPeer=await ConnectPipelinePeer(pipelineListeners.LoginPort);
        var seedFrame=await pipelineLoginPeer.ReadPacketAsync(pipelineToken);
        byte[] pipelineVersion=new byte[64];
        System.Text.Encoding.ASCII.GetBytes("fixture-version").CopyTo(pipelineVersion,0);
        await Send(pipelineLoginPeer,0x0C65,pipelineVersion);
        var challengeFrame=await pipelineLoginPeer.ReadPacketAsync(pipelineToken);
        byte[] accountFrame=new byte[316];
        System.Text.Encoding.ASCII.GetBytes("pipeline").CopyTo(accountFrame,0);
        System.Text.Encoding.ASCII.GetBytes("test-only-password").CopyTo(accountFrame,260);
        await Send(pipelineLoginPeer,0x0C5A,accountFrame);
        await Send(pipelineLoginPeer,0x0C04,new byte[]{2,0xA1,0xB2});
        var securityFrame=await pipelineLoginPeer.ReadPacketAsync(pipelineToken);
        var listFrame=await pipelineLoginPeer.ReadPacketAsync(pipelineToken);
        await Send(pipelineLoginPeer,0x0C0B,new byte[]{1});
        var selectedWorld=await pipelineLoginPeer.ReadPacketAsync(pipelineToken);
        Check(seedFrame.Opcode==0x0807 && challengeFrame.Opcode==0x0C67 &&
            securityFrame.Opcode==0x0C05 && listFrame.Opcode==0x0C0A && selectedWorld.Opcode==0x0C0C &&
            selectedWorld.Payload.Length==83 &&
            System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(selectedWorld.Payload.Span[17..])==pipelineListeners.WorldPort,
            "pipeline Login issues actual reservation through TCP after fixture authentication");
        using var pipelineWorldPeer=await ConnectPipelinePeer(pipelineListeners.WorldPort);
        var worldSeedFrame=await pipelineWorldPeer.ReadPacketAsync(pipelineToken);
        Check(worldSeedFrame.Opcode==0x0807 && worldSeedFrame.Payload.Span.SequenceEqual(new byte[]{1,0}),
            "pipeline World sends the configured transport seed before the client request");
        byte[] worldRequest=new byte[320];
        System.Text.Encoding.ASCII.GetBytes("pipeline").CopyTo(worldRequest,0);
        selectedWorld.Payload.Span[19..].CopyTo(worldRequest.AsSpan(256));
        await Send(pipelineWorldPeer,0x0C0F,worldRequest);
        var pipelineList=await pipelineWorldPeer.ReadPacketAsync(pipelineToken);
        Check(pipelineList.Opcode==0x0C14 && pipelineList.Payload.Length==3 && pipelineList.Payload.Span[2]==0,
            "pipeline World consumes Login ticket and exposes empty owned roster");
        await Send(pipelineWorldPeer,0x080D,Array.Empty<byte>());
        var pipelineTime=await pipelineWorldPeer.ReadPacketAsync(pipelineToken);
        Check(pipelineTime.Opcode==0x080E && pipelineTime.Payload.Length==3 &&
              pipelineTime.Payload.Span[0]<24 && pipelineTime.Payload.Span[1]<60 && pipelineTime.Payload.Span[2]<60,
              "pipeline World answers game time before character creation");
        await Send(pipelineWorldPeer,0x7C06,Array.Empty<byte>());
        var lobbyPrisonInfo=await pipelineWorldPeer.ReadPacketAsync(pipelineToken);
        Check(lobbyPrisonInfo.Opcode==0x7C07 &&
              lobbyPrisonInfo.Payload.Span.SequenceEqual(new byte[]{0xB1,0x0D,0,0}) &&
              world.PlayerCount==0,
              "authenticated lobby answers prison query with no active character before selection");
        string pipelineName=Enumerable.Range(1,100).Select(i=>"LabHero"+i).First(n=>n!=wireName && creationPolicy.AllowsName(n));
        byte[] avatarFrame=new byte[25];
        System.Text.Encoding.ASCII.GetBytes(pipelineName).CopyTo(avatarFrame,1);
        avatarFrame[21]=5;avatarFrame[22]=approvedLook.Hair;avatarFrame[23]=approvedLook.HairColor;avatarFrame[24]=approvedLook.Face;
        await Send(pipelineWorldPeer,0x1401,avatarFrame);
        var newAvatar=await pipelineWorldPeer.ReadPacketAsync(pipelineToken);
        await Send(pipelineWorldPeer,0x1001,new byte[]{0});
        var tutorialPrompt=await pipelineWorldPeer.ReadPacketAsync(pipelineToken);
        await Send(pipelineWorldPeer,0x1111,new byte[]{1});
        var worldReplies=new List<FiestaLibReloaded.Networking.FiestaPacket>();
        for(int i=0;i<7;i++)worldReplies.Add(await pipelineWorldPeer.ReadPacketAsync(pipelineToken));
        using var pipelineZonePeer=await ConnectPipelinePeer(pipelineListeners.ZonePort);
        var lobby=await lobbySource.Task.WaitAsync(pipelineToken);
        try
        {
            Check(newAvatar.Opcode==0x1406 && tutorialPrompt.Opcode==0x1110 &&
                worldReplies.Select(p=>(int)p.Opcode).SequenceEqual(new[]{0x1003,0x7005,0x700D,0x700F,0x7032,0x7033,0x7034}) &&
                System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(worldReplies[0].Payload.Span[16..])==pipelineListeners.ZonePort &&
                lobby.Session.AccountId==707 && lobby.Reservation.CharacterId==17 && world.PlayerCount==0,
                "pipeline World creates avatar, persists tutorial choice and reserves Zone");
            byte[] zoneRequest=(byte[])loginBytes.Clone();
            Array.Clear(zoneRequest,0,22);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(zoneRequest,lobby.Reservation.WorldHandle);
            System.Text.Encoding.ASCII.GetBytes(pipelineName).CopyTo(zoneRequest,2);
            await Send(pipelineZonePeer,0x1801,zoneRequest);

            var pipelineKit=lobby.Session.ListCharacters().Single().StarterKit!;
            Check(Na2016CapturedStarterAttributes.Supports(pipelineKit) &&
                !Na2016CapturedStarterAttributes.Supports(starterCatalog.Find(6)!) &&
                Na2016CapturedStarterAttributes.Resolve(new InitialItemCell(8,12,750,1)) is null &&
                Na2016CapturedStarterAttributes.Resolve(new InitialItemCell(9,0,46003,2)) is null,
                "observed starter attributes limited to exact supported warrior kit");
            var initialBurst=new List<FiestaLibReloaded.Networking.FiestaPacket>();
            for(int i=0;i<18;i++)initialBurst.Add(await pipelineZonePeer.ReadPacketAsync(pipelineToken));
            Check(world.PlayerCount==1,"host admits exact reserved test peer and validates all 49 reference checksums");
            var capturedBoxes=initialBurst.Where(p=>p.Opcode==0x1047).ToArray();
            Check(capturedBoxes.Length==4 &&
                capturedBoxes[0].Payload.Span.SequenceEqual(Convert.FromHexString("0109010c0024b3b30000000000000000")) &&
                capturedBoxes[1].Payload.Span.SequenceEqual(Convert.FromHexString("010801450c20fa0000000000000000ffff00000000ffff00000000ffff00000000ffff000000000000000000000000000000000000000000ffffffffffffffffff0000000000000000")),
                "pipeline inventory carries observed starter item attributes exactly");
            await pipelineZonePeer.WritePacketAsync(mapComplete,pipelineToken);
            var finalBurst=new List<FiestaLibReloaded.Networking.FiestaPacket>();
            for(int i=0;i<36;i++)finalBurst.Add(await pipelineZonePeer.ReadPacketAsync(pipelineToken));
            Check(await loadedSource.Task.WaitAsync(pipelineToken) && lobby.Session.IsZoneLoaded && initialBurst[0].Opcode==0x1038 &&
                System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(initialBurst[0].Payload.Span)==17 &&
                initialBurst[^1].Opcode==0x1802 && finalBurst.Any(p=>p.Opcode==0x1C09) &&
                finalBurst[^1].Opcode==0x245F,"pipeline reaches Zone loaded with starter and visibility packets");
            var moveFrom=await movementStart.Task.WaitAsync(pipelineToken);
            byte[] walkBody=new byte[16];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(walkBody,(uint)moveFrom.X);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(walkBody.AsSpan(4),(uint)moveFrom.Y);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(walkBody.AsSpan(8),(uint)(moveFrom.X+3));
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(walkBody.AsSpan(12),(uint)moveFrom.Y);
            await Send(pipelineZonePeer,0x2017,walkBody);
            var pipelineMoved=await movementReached.Task.WaitAsync(pipelineToken);
            Check(pipelineMoved==new PursuitPoint(moveFrom.X+3,moveFrom.Y),"loaded gameplay movement advances actual server position");
            byte[] badStop=new byte[8];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(badStop,uint.MaxValue);
            await Send(pipelineZonePeer,0x2012,badStop);
            var correction=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            Check(correction.Opcode==0x201B && correction.Payload.Length==8 &&
                System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(correction.Payload.Span)==(uint)pipelineMoved.X &&
                System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(correction.Payload.Span[4..])==(uint)pipelineMoved.Y,
                "invalid client stop returns authoritative position without teleporting");
            await pipelineZonePeer.WritePacketAsync(TargetRequest(ushort.MaxValue),pipelineToken);
            var clear=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            Check(clear.Opcode==0x2402 && clear.Payload.Length==30 &&
                System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(clear.Payload.Span[1..])==ushort.MaxValue,
                "live transport dispatches target clear through loaded session");
            await pipelineZonePeer.WritePacketAsync(stopAttack,pipelineToken);
            var stopped=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            Check(stopped.Opcode==0x243D && stopped.Payload.Length==2 &&
                System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(stopped.Payload.Span)==lobby.Session.Handle,
                "live transport dispatches attack stop through loaded session");
            await Send(pipelineZonePeer,0x2008,new byte[]{2});
            var combatModeWire=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            await Send(pipelineZonePeer,0x2008,new byte[]{3});
            await Send(pipelineZonePeer,0x2008,new byte[]{1});
            var normalModeWire=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            Check(combatModeWire.Opcode==0x2009 && normalModeWire.Opcode==0x2009 &&
                combatModeWire.Payload.Length==3 && normalModeWire.Payload.Length==3 &&
                System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(combatModeWire.Payload.Span)==lobby.Session.Handle &&
                combatModeWire.Payload.Span[2]==2 && normalModeWire.Payload.Span[2]==1,
                "TCP dispatcher accepts both stances and ignores unsupported modes without disconnecting");
            await Send(pipelineZonePeer,0x2440,new byte[]{0x70,0x17,0xFF,0xFF});
            var refusedCast=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            Check(refusedCast.Opcode==0x2434 && refusedCast.Payload.Span.SequenceEqual(new byte[]{0xCB,0x0F}),
                "TCP dispatcher returns a normal skill refusal without closing the loaded session");
            async Task MoveBag(ushort source,ushort dest)
            {
                var addresses=new byte[4];
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(addresses,(ushort)(0x2400|source));
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(addresses.AsSpan(2),(ushort)(0x2400|dest));
                await Send(pipelineZonePeer,0x300B,addresses);
            }
            await Send(pipelineZonePeer,0x3009,new byte[]{4,0x29});
            var missingPick=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            Check(missingPick.Opcode==0x300A && missingPick.Payload.Span.SequenceEqual(Convert.FromHexString("FFFF000000004B030429")),
                "TCP pickup of nonexistent advertised item refuses without closing");
            await MoveBag(0,2);
            var clearedBag=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            var movedBag=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            var moveAck=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            Check(clearedBag.Opcode==0x3001 && clearedBag.Payload.Span.SequenceEqual(new byte[]{2,0x24,0,0x24,255,255}) &&
                movedBag.Opcode==0x3001 && movedBag.Payload.Span.SequenceEqual(Convert.FromHexString("00240224b3b30000000000000000")) &&
                moveAck.Opcode==0x300C && moveAck.Payload.Span.SequenceEqual(new byte[]{0x41,2}),
                "TCP bag move updates both authoritative cells and acknowledges success");
            await Send(pipelineZonePeer,0x3012,new byte[]{12,3});
            var unequipClear=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            var unequipBag=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            var unequipAppearance=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            var unequipStats=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            var unequipAck=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            Check(unequipClear.Opcode==0x3002 && unequipClear.Payload.Span.SequenceEqual(new byte[]{3,0x24,12,255,255}) &&
                unequipBag.Opcode==0x3001 && unequipBag.Payload.Length==71 &&
                unequipAppearance.Opcode==0x1C04 && unequipAppearance.Payload.Span[2]==12 &&
                unequipAck.Opcode==0x3013 && unequipAck.Payload.Span.SequenceEqual(new byte[]{0xC1,2}),
                "TCP unequip transfers original sword into bag and clears appearance");
            await MoveBag(2,3);
            var swappedFirst=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            var swappedSecond=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            var occupiedAck=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            Check(swappedFirst.Opcode==0x3001 && swappedSecond.Opcode==0x3001 &&
                System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(swappedFirst.Payload.Span[4..])==250 &&
                System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(swappedSecond.Payload.Span[4..])==46003 &&
                occupiedAck.Opcode==0x300C && occupiedAck.Payload.Span.SequenceEqual(new byte[]{0x41,2}),
                "native occupied bag exchange swaps both distinct items");
            await MoveBag(2,3);
            _=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            _=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            var restoreSwap=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            Check(restoreSwap.Opcode==0x300C && restoreSwap.Payload.Span.SequenceEqual(new byte[]{0x41,2}),
                "reverse exchange restores bag without duplication");
            await MoveBag(2,48);
            var outOfBagAck=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            Check(outOfBagAck.Opcode==0x300C && outOfBagAck.Payload.Span.SequenceEqual(new byte[]{0x42,2}),
                "base bag capacity checked before mutation");
            await Send(pipelineZonePeer,0x300F,new byte[]{3});
            var equipBag=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            var equipCell=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            var equipAppearance=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            var equipStats=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            var equipAck=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            Check(equipBag.Opcode==0x3001 && equipBag.Payload.Span.SequenceEqual(new byte[]{12,0x20,3,0x24,255,255}) &&
                equipCell.Opcode==0x3002 && equipCell.Payload.Length==70 &&
                System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(equipCell.Payload.Span[3..])==250 &&
                equipAppearance.Opcode==0x1C05 && equipAppearance.Payload.Span[5]==12 &&
                equipAck.Opcode==0x3011 && equipAck.Payload.Span.SequenceEqual(new byte[]{0x81,2}),
                "TCP equip restores original sword and uses the loaded class and level rules");
            var swordGear=CharacterEquipmentParameters.FromInventory(
                new CharacterInventory(new[]{new CharacterItemCell(8,12,250,1)}),itemCatalog);
            var expectedClear=ZoneMapLoadCodec.EncodeEquipmentParameterChange(swordGear,default);
            var expectedEquip=ZoneMapLoadCodec.EncodeEquipmentParameterChange(default,swordGear);
            Check(expectedClear is not null && expectedEquip is not null &&
                unequipStats.Opcode==0x1035 && equipStats.Opcode==0x1035 &&
                unequipStats.Payload.Span.SequenceEqual(expectedClear.Payload.Span) &&
                equipStats.Payload.Span.SequenceEqual(expectedEquip.Payload.Span),
                "TCP original sword equipment changes immediately replace derived stats in both directions");
            await MoveBag(2,0);
            _=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            _=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            var restoreBagAck=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            Check(restoreBagAck.Opcode==0x300C && restoreBagAck.Payload.Span.SequenceEqual(new byte[]{0x41,2}),
                "TCP inventory remains usable after refused commands and restores initial cell");
            var gateSight=finalBurst.Single(p=>p.Opcode==0x1C09);
            byte[] gateClick=new byte[2];
            gateSight.Payload.Span.Slice(150,2).CopyTo(gateClick);
            await Send(pipelineZonePeer,0x200A,gateClick);
            var menu=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            Check(menu.Opcode==0x3C01 && menu.Payload.Length==208 && menu.Payload.Span[141]==2 &&
                menu.Payload.Span[142]==0 && menu.Payload.Span[175]==1,
                "ordinary nearby gate opens a two-choice confirmation");
            await Send(pipelineZonePeer,0x3C02,new byte[]{1});
            await Send(pipelineZonePeer,0x3C02,new byte[]{0});
            await Send(pipelineZonePeer,0x200A,gateClick);
            var reopenedGateMenu=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            Check(reopenedGateMenu.Opcode==0x3C01,"cancelled gate cannot be replayed and reopens normally");
            await Send(pipelineZonePeer,0x3C02,new byte[]{0});
            var link=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            Check(link.Opcode==0x1809 && link.Payload.Length==10 &&
                System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(link.Payload.Span)==1 &&
                System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(link.Payload.Span[2..])==5 &&
                System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(link.Payload.Span[6..])==6 &&
                !lobby.Session.IsZoneLoaded,"confirmed gate transfers to destination and requires reload");
            await pipelineZonePeer.WritePacketAsync(mapComplete,pipelineToken);
            var reloaded=new List<FiestaLibReloaded.Networking.FiestaPacket>();
            for(int i=0;i<36;i++)reloaded.Add(await pipelineZonePeer.ReadPacketAsync(pipelineToken));
            Check(reloaded.Any(p=>p.Opcode==0x1C09) && reloaded[^1].Opcode==0x245F &&
                lobby.Session.IsZoneLoaded && lobby.Session.ZonePosition()==new PursuitPoint(5,6) && world.PlayerCount==1,
                "same Zone socket completes destination load without duplicate player");
            var returnSight=reloaded.Single(p=>p.Opcode==0x1C09).Payload.ToArray();
            int returnGateOffset=Enumerable.Range(0,returnSight[0])
                .Select(i=>1+i*149).Single(i=>returnSight[i+14]==1);
            await Send(pipelineZonePeer,0x200A,returnSight.AsSpan(returnGateOffset,2).ToArray());
            var returnMenu=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            Check(returnMenu.Opcode==0x3C01,"cross Zone gate opens the existing confirmation");
            await Send(pipelineZonePeer,0x3C02,new byte[]{0});
            var crossLink=await pipelineZonePeer.ReadPacketAsync(pipelineToken);
            Check(crossLink.Opcode==0x180A && crossLink.Payload.Length==30 &&
                System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(crossLink.Payload.Span)==0 &&
                System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(crossLink.Payload.Span[26..])==returnZonePair.Port &&
                System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(crossLink.Payload.Span[28..])==lobby.Session.Handle &&
                !lobby.Session.IsZoneLoaded && new JsonCombatCharacterStore(root).Load(17) is {MapId:2,X:5,Y:6},
                "cross Zone link advertises configured destination and checkpoints source before reload");
            await Send(returnZonePeer,0x1801,zoneRequest);
            var returnEntry=new List<FiestaLibReloaded.Networking.FiestaPacket>();
            for(int i=0;i<18;i++)returnEntry.Add(await returnZonePeer.ReadPacketAsync(pipelineToken));
            Check(returnEntry[0].Opcode==0x1038 &&
                System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(returnEntry[0].Payload.Span)==17 &&
                returnEntry[^1].Opcode==0x1802 && world.PlayerCount==1,
                "replacement authorized Zone peer receives entry for the same character");
            await returnZonePeer.WritePacketAsync(mapComplete,pipelineToken);
            var returnBurst=new List<FiestaLibReloaded.Networking.FiestaPacket>();
            for(int i=0;i<36;i++)returnBurst.Add(await returnZonePeer.ReadPacketAsync(pipelineToken));
            await returnZonePeer.WritePacketAsync(TargetRequest(ushort.MaxValue),pipelineToken);
            var returnTarget=await returnZonePeer.ReadPacketAsync(pipelineToken);
            Check(returnBurst[^1].Opcode==0x245F && returnTarget.Opcode==0x2402 &&
                lobby.Session.IsZoneLoaded && lobby.Session.ZonePosition()==new PursuitPoint(6888,7045) &&
                world.PlayerCount==1,"gameplay resumes on replacement Zone without duplicate character");
            await Send(pipelineWorldPeer,0xFFFF,Array.Empty<byte>());
            Check(await gameplayResult.Task.WaitAsync(pipelineToken)==new GameplayTransportResult(
                GameplayTransportEnd.UnsupportedWorldPacket,0xFFFF),"gameplay reports unsupported World packet instead of fabricating reply");
        }
        finally
        {
            gameplayStop.Cancel();
            if(await hostTask!=GameSessionResult.Completed)throw new Exception("Host did not complete and save the pipeline");
        }
        Check(world.PlayerCount==0 &&
            new AccountCharacterRoster(root,World(),new JsonCombatCharacterStore(root)).List(707,1).Single()
                is {CharacterId:17,TutorialState:2,StarterKit.WeaponId:250} &&
            new JsonCombatCharacterStore(root).Load(17) is {MapId:1,X:6888,Y:7045},
            "pipeline closes and preserves created character and destination without duplication");
    }
    Check(restartedRoster.List(303,1).Single().Appearance==appearance &&
          restartedRoster.List(101,1).Single().Appearance is null,
          "appearance survives restart and legacy entries remain unmodified");

}
finally { Directory.Delete(root,true); }
Console.WriteLine($"{count} world-session integration checks passed");
if (count != 622) throw new Exception("Unexpected check count");

sealed class ToggleNavigation : IMobNavigation
{
    public bool CanTraverse(int mapId,PursuitPoint from,PursuitPoint to)=>true;
}

sealed class FixedWorldTime : TimeProvider
{
    private DateTimeOffset utc=new(2026,12,12,9,14,59,TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow()=>utc;
    public override TimeZoneInfo LocalTimeZone=>TimeZoneInfo.CreateCustomTimeZone("Fixture+4",
        TimeSpan.FromHours(4),"Fixture+4","Fixture+4");
    public void Advance(TimeSpan elapsed)=>utc+=elapsed;
}

sealed class ManualZoneClock : TimeProvider
{
    private long timestamp;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => timestamp;
    public void Advance(TimeSpan elapsed) => timestamp += elapsed.Ticks;
}

sealed class PipelineFixtureSecurity : ILoginSecuritySession
{
    public ValueTask<ReadOnlyMemory<byte>?> CreateChallengeAsync(CancellationToken ct) =>
        ValueTask.FromResult<ReadOnlyMemory<byte>?>(new byte[]{0xA1,0xB2});
    public ValueTask<bool> ValidateSessionAsync(ReadOnlyMemory<byte> payload, CancellationToken ct = default) =>
        ValueTask.FromResult(payload.Span.SequenceEqual(new byte[]{0xA1,0xB2}));
}
