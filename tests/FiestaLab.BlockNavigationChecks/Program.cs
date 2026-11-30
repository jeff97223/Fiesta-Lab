using System.Buffers.Binary;
using FiestaLab.Core;
using FiestaLab.EmuZone;
using Fiesta.Emu.Zone.Mob;
int count=0;
void Check(bool ok,string name)
{
    if(!ok)throw new Exception("FAIL: "+name);
    Console.WriteLine("PASS: "+name);count++;
}
bool Reject<T>(Action a) where T:Exception
{try{a();return false;}catch(T){return true;}}
string root=Path.Combine(Path.GetTempPath(),"blocks-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    string move=Path.Combine(root,"A.shbd"),attack=Path.Combine(root,"A.shab");
    void Write(string path,int stride,int rows,params (int X,int Y)[] walls)
    {
        byte[] b=new byte[8+stride*rows];
        BinaryPrimitives.WriteInt32LittleEndian(b,stride);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4),rows);
        foreach(var (x,y) in walls)b[8+y*stride+x/8]|=(byte)(1<<(x%8));
        File.WriteAllBytes(path,b);
    }
    Write(move,2,8,(2,1),(7,0),(8,0),(1,2));
    Write(attack,2,8,(3,3));
    var nav=EmuZoneBlockNavigation.Load(1,move,attack);
    Check(nav.WidthTiles==16 && nav.HeightTiles==8 && nav.BitmapBytes==32,"strict header and packed memory");
    Check(nav.HasAttackBitmap,"separate attack bitmap");
    Check(nav.CanTraverse(1,new(0,0),new(0,0)),"zero tile walkable");
    Check(nav.CanTraverse(1,new(12,7),new(12,7)) && !nav.CanTraverse(1,new(13,7),new(13,7)),"no tile offset at boundary");
    Check(!nav.CanTraverse(1,new(44,0),new(44,0)) && !nav.CanTraverse(1,new(50,0),new(50,0)),"LSB order across byte boundary");
    Check(!nav.CanTraverse(1,new(-1,0),new(0,0)) && !nav.CanTraverse(1,new(100,0),new(100,0)),"negative and outside blocked");
    Check(!nav.CanTraverse(1,new(0,50),new(0,50)) && !nav.CanTraverse(2,new(0,0),new(0,0)),"height and map identity checked");
    Check(nav.CanTraverse(1,new(1,1),new(30,1)),"clear horizontal segment");
    Check(!nav.CanTraverse(1,new(1,7),new(30,7)) && !nav.CanTraverse(1,new(30,7),new(1,7)),"intermediate wall both directions");
    Check(!nav.CanTraverse(1,new(7,1),new(7,30)) && !nav.CanTraverse(1,new(7,30),new(7,1)),"vertical wall both directions");
    Check(!nav.CanTraverse(1,new(7,7),new(20,20)),"corner crossing checks blocked side");
    Check(nav.CanTraverse(1,new(25,25),new(40,40)),"clear diagonal");
    Check(nav.CanTraverse(1,new(50,25),new(50,40)) && nav.CanTraverse(1,new(50,40),new(50,25)),"axis-aligned boundary");
    Check(nav.AttackLine(1,new(13,7),new(13,7))==true,"movement wall not inferred as attack wall");
    Check(nav.CanTraverse(1,new(20,20),new(20,20)) && nav.AttackLine(1,new(20,20),new(20,20))==false,"attack wall independent");
    Check(nav.AttackLine(1,new(1,20),new(40,20))==false,"intermediate attack wall");
    var noAttack=EmuZoneBlockNavigation.Load(1,move);
    Check(!noAttack.HasAttackBitmap && noAttack.AttackLine(1,new(1,1),new(7,7)) is null,"missing attack remains unknown");
    Check(noAttack.AttackLine(2,new(1,1),new(1,1))==false && noAttack.AttackLine(1,new(100,0),new(0,0))==false,"invalid attack even without bitmap");
    var upstream=MapBlockInformation.Load(root,"A") ?? throw new Exception("upstream fixture");
    bool equal=true;
    for(int y=-1;y<=51;y++)for(int x=-1;x<=101;x++)
        equal &= nav.CanTraverse(1,new(x,y),new(x,y))==!upstream.mbi_IsMoveBlock(x,y);
    Check(equal,"point parity against pinned upstream over all fixture coordinates");
    var motion=new MobMotion(new(10,30,10));
    var stepped=motion.Step(1,new(1,7),new PursuitDecision(PursuitAction.RunToward,new PursuitPoint(30,7),null),0,nav);
    Check(stepped.Blocked && stepped.Position==new PursuitPoint(1,7),"mob step cannot cross wall");
    Write(attack,1,8);
    Check(Reject<InvalidDataException>(()=>EmuZoneBlockNavigation.Load(1,move,attack)),"mismatched attack dimensions");
    File.WriteAllBytes(attack,new byte[7]);
    Check(Reject<InvalidDataException>(()=>EmuZoneBlockNavigation.Load(1,move,attack)),"short header");
    Write(move,2,8);File.WriteAllBytes(move,File.ReadAllBytes(move)[..^1]);
    Check(Reject<InvalidDataException>(()=>EmuZoneBlockNavigation.Load(1,move)),"truncated bitmap");
    Write(move,2,8);File.WriteAllBytes(move,[..File.ReadAllBytes(move),0]);
    Check(Reject<InvalidDataException>(()=>EmuZoneBlockNavigation.Load(1,move)),"trailing data");
    File.WriteAllBytes(move,new byte[8]);
    Check(Reject<InvalidDataException>(()=>EmuZoneBlockNavigation.Load(1,move)),"zero dimensions");
    Check(Reject<FileNotFoundException>(()=>EmuZoneBlockNavigation.Load(1,Path.Combine(root,"missing.shbd"))),"missing movement bitmap");
    Check(Reject<ArgumentOutOfRangeException>(()=>EmuZoneBlockNavigation.Load(0,move)),"invalid runtime map ID");
}
finally{Directory.Delete(root,true);}
Console.WriteLine($"{count} block navigation checks passed");
if(count!=27)throw new Exception("Unexpected count");
if(args.Length is 1 or 2)
{
    var real=EmuZoneBlockNavigation.Load(1,args[0],args.Length==2?args[1]:null);
    Console.WriteLine($"REAL {real.WidthTiles}x{real.HeightTiles}, bitmap bytes={real.BitmapBytes}, attack={real.HasAttackBitmap}");
}
else if(args.Length!=0)throw new ArgumentException("Supply movement bitmap and optional attack bitmap");
