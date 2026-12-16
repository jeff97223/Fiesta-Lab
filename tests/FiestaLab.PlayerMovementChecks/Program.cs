using FiestaLab.Core;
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
bool Reject<T>(Action action) where T : Exception
{
    try { action(); return false; }
    catch (Exception e) when (e is T) { return true; }
}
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
var nav=new ToggleNavigation();
int? step=5;
CatalogCombatMap Map(int id)
{
    var m=new CatalogCombatMap(id,64,mobs,weapons,nav,(_,_,_)=>true,
        _=>new PlayerAttackRules(50,5,1000),_=>new(60,300,400,400),
        _=>new(60,150,120),(_,w)=>new(300,w.Range,new(3,10,5),new(2,5),1,true,10),500,
        playerStepBudget:_=>step);
    m.Spawn(1,"RespawnFixture",new(0,0));
    return m;
}
var world=new CatalogCombatWorld(Map);world.Register(1);world.Register(2);
world.Join(1,1,1,new(10,0),1000);world.Join(2,1,2,new(100,0),1000);
var r=world.RouteOf(1)!.Value;var q=world.RouteOf(2)!.Value;
Check(world.Move(r,new(13,4))==Outcome.Invalid, "no move before first world tick");
world.Tick(0);
Check(world.Move(new(99,1,new(99,1)),new(0,0))==Outcome.Missing, "unknown route rejected");
Check(world.Move(r,new(1000001,0))==Outcome.Blocked, "coordinate bounds");
Check(world.Move(r,new(10,0))==Outcome.Invalid, "zero step rejected");
Check(world.Move(r,new(14,4))==Outcome.OutOfRange && world.Capture(r).Position==new PursuitPoint(10,0), "diagonal distance Euclidean");
step=null;
Check(world.Move(r,new(13,4))==Outcome.Invalid, "missing server speed profile");
step=-1;
Check(Reject<InvalidOperationException>(()=>world.Move(r,new(13,4))), "bad host movement policy rejected");
step=5;
Check(world.Move(r,new(13,4))==Outcome.Ok && world.Capture(r).Position==new PursuitPoint(13,4), "exact 3-4-5 distance accepted");
Check(world.Move(r,new(14,4))==Outcome.Cooldown, "one accepted step per tick");
Check(world.Move(q,new(105,0))==Outcome.Ok, "independent character budgets");
world.Tick(1);nav.Wall=true;
Check(world.Move(r,new(16,4))==Outcome.Blocked && world.Capture(r).Position==new PursuitPoint(13,4), "whole segment crossing wall rejected");
Check(world.Move(r,new(14,4))==Outcome.Ok, "failed move does not consume allowance");
Check(world.Transfer(r,2,1,new(10,0))==Outcome.Ok, "trusted transfer");
var r2=world.RouteOf(1)!.Value;
Check(world.Move(r,new(10,0))==Outcome.Missing && world.Move(r2,new(11,0))==Outcome.Cooldown, "transfer cannot grant extra step");
world.Tick(2);nav.Wall=false;
Check(world.Move(r2,new(15,0))==Outcome.Ok, "new tick permits move on new map");
world.Tick(100);
Check(world.Move(r2,new(25,0))==Outcome.OutOfRange && world.Move(r2,new(20,0))==Outcome.Ok, "missed ticks do not bank movement");
Check(world.Attack(r2,1,101).Hit?.AppliedDamage==158, "attack uses current position");
Check(world.Move(r2,new(21,0))==Outcome.Invalid, "no movement behind future accepted event");
world.Tick(101);
Check(world.Move(r2,new(21,0))==Outcome.Ok, "world catches up to event");
var snapshot=world.Capture(r2);
Check(snapshot.Position==new PursuitPoint(21,0) && snapshot.State.NextAttack==106, "movement preserves combat deadline");
world.Leave(r2);
Check(world.Move(r2,new(22,0))==Outcome.Missing, "disconnected route rejected");
var dead=new CatalogCombatWorld(Map);dead.Register(1);dead.Join(3,1,3,new(10,0),10);
var dr=dead.RouteOf(3)!.Value;
dead.Attack(dr,1,0);dead.Tick(0);dead.Tick(2);
Check(dead.Capture(dr).State.Hp==0 && dead.Move(dr,new(11,0))==Outcome.Missing, "dead character cannot move");
var combat=new CatalogCombatWorld(Map);combat.Register(1);combat.Join(4,1,4,new(10,0),1000);
var cr=combat.RouteOf(4)!.Value;
combat.Attack(cr,1,0);combat.Tick(0);
Check(combat.Move(cr,new(15,0))==Outcome.Ok, "move after monster windup");
Check(combat.Tick(2).Single().Mobs.Single().Result.Event==MobStrikeEvent.Cancelled &&
    combat.Capture(cr).State.Hp==1000, "next combat tick sees moved position");
// Original ChrCommon parsing and fractional projection, independent of packet count.
var original=CharacterMovementSpeed.Parse("#table Common\n#record RunSpeed 127\n#record WalkSpeed 33\n");
Check(original==CharacterMovementSpeed.Normal&&original.Value.QuantizedStepBound==15,
    "native movement speeds and bounded integer projection envelope");
Check(Reject<InvalidDataException>(()=>CharacterMovementSpeed.Parse("#table Common\n#record RunSpeed 127\n")),
    "partial native movement speed table rejected");
var speed=original!.Value;
var straight=PlayerMovementTrajectory.At(new(10000,10000)).Begin(new(10000,10000),new(20000,10000),true);
bool bounded=true;
for(int i=0;i<300;i++)
{
    var next=straight.Advance(speed,100);
    long dx=next.Position.X-straight.Position.X,dy=next.Position.Y-straight.Position.Y;
    bounded&=dx*dx+dy*dy<=speed.QuantizedStepBound*speed.QuantizedStepBound;
    straight=next;
    // Simulate frequent client destination refreshes.
    straight=straight.Begin(straight.Position,new(20000,10000),true);
}
Check(straight.Position==new PursuitPoint(13810,10000)&&bounded,"30 seconds of running has no cumulative truncation or packet-rate acceleration");
var diagonal=PlayerMovementTrajectory.At(new(10000,10000)).Begin(new(10000,10000),new(20000,20000),true);
for(int i=0;i<300;i++)diagonal=diagonal.Advance(speed,100);
Check(diagonal.Position==new PursuitPoint(12694,12694),"diagonal trajectory preserves distance across 300 ticks");
var walk=PlayerMovementTrajectory.At(new(10000,10000)).Begin(new(10000,10000),new(20000,10000),false);
for(int i=0;i<300;i++)walk=walk.Advance(speed,100);
Check(walk.Position==new PursuitPoint(10990,10000),"walking uses exact 33 units per second");
var slowed=CharacterMovementSpeed.Normal.WithSlow(300);
Check(slowed==new CharacterMovementSpeed(23,88)&&speed.WithSlow(1000)==new CharacterMovementSpeed(0,0),
    "movement modifiers change the same walk and run profile");
var turn=straight.Begin(straight.Position,new(13810,20000),true);
for(int i=0;i<10;i++)turn=turn.Advance(speed,100);
Check(turn.Position==new PursuitPoint(13810,10127)&&turn.Stop().Advance(speed,1000).Position==turn.Position,
    "direction change and stop preserve authoritative position");
Check(turn.Begin(new(500,500),new(500,510),true).Advance(speed,100).Position==new PursuitPoint(500,510),
    "external position change resets old trajectory and clamps arrival");
var clock=new PlayerMovementClock();
Check(clock.Consume(1000)==0&&clock.Consume(1025)==25&&clock.Consume(1025)==0&&clock.Consume(1042)==17,
    "monotonic sub-tick clock consumes each interval exactly once");
Check(clock.Consume(2000)==250&&clock.Consume(2001)==1,
    "stalled actor catch-up is bounded and unused time cannot be banked");
Check(Reject<ArgumentOutOfRangeException>(()=>clock.Consume(2000)),"backward server timestamp refused");
var smooth=PlayerMovementTrajectory.At(new(10000,10000)).Begin(new(10000,10000),new(20000,10000),true);
var jitterClock=new PlayerMovementClock();_=jitterClock.Consume(0);
long elapsed=0;
for(int i=0;elapsed<30000;i++)
{
    elapsed=Math.Min(30000,elapsed+(i%3==0?17:i%3==1?29:41));
    int delta=jitterClock.Consume(elapsed);
    smooth=smooth.Advance(speed,delta);
}
Check(smooth.Position==new PursuitPoint(13810,10000),"irregular 17/29/41 ms pulses retain exact total travel");
var history=new PlayerMovementHistory();
history.Record(1000,new(1000,1000));history.Record(1100,new(1050,1000));history.Record(1200,new(1100,1000));
Check(!PlayerMovementHistory.WithinNativeTolerance(new(895,1000),new(1100,1000))&&
    history.MatchRecent(new(895,1000),1200)==100,"delayed origin matches actual recent server path, not a speculative position");
Check(history.MatchRecent(new(895,1000),1400)==null&&history.MatchRecent(new(400,1000),1200)==null,
    "old or implausible origins remain rejected");
history.Reset();
Check(history.MatchRecent(new(1000,1000),1200)==null,"map handoff or correction clears stale trajectory history");
Check(speed.QuantizedStepBoundFor(false,25)==3&&speed.QuantizedStepBoundFor(true,25)==5,
    "walk and run have distinct elapsed segment collision envelopes");

var timed=new CatalogCombatWorld(id=>new CatalogCombatMap(id,64,mobs,weapons,nav,(_,_,_)=>true,
    _=>new PlayerAttackRules(50,5,1000),_=>new(60,300,400,400),_=>new(60,150,120),
    (_,w)=>new(300,w.Range,new(3,10,5),new(2,5),1),500,playerMovementSpeed:speed));
timed.Register(1);timed.PrepareRegisteredMaps();timed.Join(5,1,5,new(100,100),1000);
var tr=timed.RouteOf(5)!.Value;
Check(timed.MoveElapsed(tr,new(103,100),25,true)==Outcome.Invalid,"timed movement outside its owning actor is refused");
timed.InMap(1,()=>
{
    timed.TickMap(1,0);
    Check(timed.MoveElapsed(tr,new(103,100),25,true)==Outcome.Ok&&
        timed.MoveElapsed(tr,new(106,100),25,true)==Outcome.Ok,
        "owning actor accepts successive timed segments within one combat tick");
    Check(timed.MoveElapsed(tr,new(111,100),25,false)==Outcome.OutOfRange&&
        timed.MoveElapsed(tr,new(150,100),25,true)==Outcome.OutOfRange,
        "walking and running elapsed envelopes reject excessive displacement");
    Check(timed.MoveElapsed(tr,new(107,100),0,true)==Outcome.Invalid&&
        timed.MoveElapsed(tr,new(107,100),101,true)==Outcome.Invalid&&
        timed.Capture(tr).Position==new PursuitPoint(106,100),
        "invalid timed intervals leave position unchanged");
    return true;
});
var latencyHistory=new PlayerMovementHistory();
latencyHistory.Record(1000,new(1000,1000));latencyHistory.Record(1300,new(1200,1000));
Check(new MovementLatency(10_000,8_000).HistoryWindowMilliseconds==50&&
    new MovementLatency(800_000,600_000).HistoryWindowMilliseconds==500,
    "TCP RTT and measured spread select a bounded reconciliation window");
Check(latencyHistory.MatchRecent(new(900,1000),1350)==null&&
    latencyHistory.MatchRecent(new(900,1000),1350,500)==350&&
    latencyHistory.MatchRecent(new(900,1000),1501,500)==null,
    "only recent actual history is matched inside the measured latency window");
nav.Wall=true;
Check(!timed.CanBeginPlayerPath(tr,new(2000000,100))&&
    timed.CanBeginPlayerPath(tr,new(110,100)),"path preflight preserves coordinate bounds and valid destinations");
nav.Wall=false;
var denseHistory=new PlayerMovementHistory();
for(int i=0;i<=500;i++)
    denseHistory.Record(i,new(1000+i,1000));
Check(denseHistory.MatchRecent(new(803,1000),500,500)==497,
    "dense ingress retains the full recent time window instead of evicting it by packet count");
// Use a point matching only the first 4-ms bucket, which stores its last
// actual position. A repeated timestamp must not consume history capacity.
denseHistory.Reset();
for(int i=0;i<=500;i++)
{
    int x=i<4?1000:1400;
    for(int repeat=0;repeat<3;repeat++)denseHistory.Record(i,new(x,1000));
}
Check(denseHistory.MatchRecent(new(800,1000),500,500)==497&&
    denseHistory.MatchRecent(new(800,1000),504,500)==null,
    "duplicate samples preserve older valid history and expire by time");
Check(Reject<ArgumentOutOfRangeException>(()=>denseHistory.Record(499,new(1000,1000))),
    "history refuses nonmonotonic authoritative timestamps");
var latencyEstimate=new MovementLatencyEstimate();
Check(latencyEstimate.HistoryWindowMilliseconds(1000)==250,"missing latency sample uses bounded fallback");
latencyEstimate.Observe(new MovementLatency(10_000,8_000),1000);
Check(latencyEstimate.HistoryWindowMilliseconds(6000)==50&&latencyEstimate.HistoryWindowMilliseconds(6001)==250&&
    latencyEstimate.HistoryWindowMilliseconds(999)==250,
    "kernel RTT sample expires and future samples cannot be used");
latencyEstimate.Observe(new MovementLatency(800_000,600_000),900);
Check(latencyEstimate.HistoryWindowMilliseconds(1100)==50,"out-of-order sample cannot replace fresher telemetry");
nav.BlockedCell=new PursuitPoint(110,100);
Check(!timed.CanStopPlayerAt(tr,new(110,100))&&timed.CanStopPlayerAt(tr,new(107,100))&&
    !timed.CanStopPlayerAt(tr,new(2000000,100))&&timed.Capture(tr).Position==new PursuitPoint(106,100),
    "stop endpoint validation checks the cell without relocating the server character");
nav.BlockedCell=null;
Check(speed.WithRate(1150)==new CharacterMovementSpeed(37,146)&&speed.WithRate(0)==new CharacterMovementSpeed(0,0)&&
    speed.WithRate(int.MaxValue)==new CharacterMovementSpeed(byte.MaxValue,(ushort)short.MaxValue),
    "movement acceleration, zero rate and native representation saturation");
var fastMobMotion=new MobMotion(new MobStepBudget(3,10,5));
var fastMobDecision=new PursuitDecision(PursuitAction.RunToward,new PursuitPoint(100,0),null);
Check(fastMobMotion.Step(1,new(0,0),fastMobDecision,0,nav,1500).Position==new PursuitPoint(15,0)&&
    fastMobMotion.Step(1,new(15,0),fastMobDecision,0,nav,0).Position==new PursuitPoint(15,0),
    "same movement rate mechanics allow monster haste and immobilization");
Console.WriteLine($"{count} player movement checks passed");
if(count!=56)throw new Exception("Unexpected check count");

sealed class ToggleNavigation : IMobNavigation
{
    public bool Wall {get;set;}
    public PursuitPoint? BlockedCell {get;set;}
    public bool CanTraverse(int mapId,PursuitPoint from,PursuitPoint to) =>
        from!=BlockedCell&&to!=BlockedCell&&(!Wall || !((from.X<15 && to.X>=15)||(from.X>=15 && to.X<15)));
}
