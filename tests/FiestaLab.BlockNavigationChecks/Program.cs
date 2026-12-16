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
    // Native SBI: DWORD count, 56-byte headers, then close/open mask
    // pairs. A door covers complete bytes of the movement bitmap.
    string doorMove=Path.Combine(root,"doors.shbd"),doorAttack=Path.Combine(root,"doors.shab"),sbi=Path.Combine(root,"doors.sbi");
    Write(doorMove,2,8,(15,0),(15,1),(15,2),(15,3),(15,4),(15,5),(15,6),(15,7));
    Write(doorAttack,2,8,(8,3));
    byte[] MakeDoorFile()
    {
        byte[] bytes=new byte[4+2*56+18];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes,2);
        void Header(int i,string name,uint x,uint y,uint endX,uint endY,uint size,uint address)
        {
            int offset=4+i*56;
            System.Text.Encoding.ASCII.GetBytes(name).CopyTo(bytes,offset);
            uint[] values=[x,y,endX,endY,size,address];
            for(int j=0;j<values.Length;j++)BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset+32+j*4),values[j]);
        }
        Header(0,"Gate",8,0,15,7,8,0);
        Header(1,"Latch",0,6,7,6,1,16);
        // Gate closes column 8, opens it while preserving static column 15.
        for(int i=0;i<8;i++){bytes[116+i]=1;bytes[124+i]=128;}
        bytes[132]=2;bytes[133]=0;
        return bytes;
    }
    var doorBytes=MakeDoorFile();File.WriteAllBytes(sbi,doorBytes);
    var doorGrid=EmuZoneBlockNavigation.Load(9,doorMove,doorAttack,sbi);
    var otherGrid=EmuZoneBlockNavigation.Load(10,doorMove,doorAttack,sbi);
    var doorPlanner=new EmuZonePathNavigation(doorGrid);
    var left=new PursuitPoint(44,20);var right=new PursuitPoint(60,20);
    Check(doorPlanner.DoorNames.SequenceEqual(new[]{"Gate","Latch"})&&doorPlanner.DoorOpen(9,"Gate")==false&&
        doorPlanner.DoorOpen(9,"Latch")==false&&!doorGrid.CanTraverse(9,left,right),
        "native SBI load closes every door before navigation");
    Check(!doorPlanner.SetDoor(10,"Gate",true)&&!doorPlanner.SetDoor(9,"gate",true)&&
        !doorPlanner.SetDoor(9,"Absent",true)&&doorPlanner.DoorOpen(9,"Absent") is null&&
        doorPlanner.DoorOpen(9,"Gate")==false,"door names and owning map are exact");
    Check(doorPlanner.Search(9,left,right).Status!=MobPathStatus.Found&&doorPlanner.SetDoor(9,"Gate",true)&&
        doorPlanner.CanTraverse(9,left,right)&&doorPlanner.Search(9,left,right).Status==MobPathStatus.Found,
        "opening replaces movement bytes and changes the shared pathfinder");
    Check(doorGrid.DoorOpen(9,"Gate")==true&&doorGrid.DoorOpen(9,"Latch")==false&&
        !doorGrid.CanTraverse(9,new(94,20),new(94,20))&&!doorGrid.CanTraverse(9,new(7,38),new(7,38))&&
        !otherGrid.CanTraverse(10,left,right),"open mask preserves static bits, other door and other map");
    Check(doorGrid.AttackLine(9,left,right)==false&&doorGrid.SetDoor(9,"Gate",false)&&
        !doorGrid.CanTraverse(9,left,right)&&doorGrid.AttackLine(9,left,right)==false,
        "close ORs movement bits without touching independent attack bitmap");
    Check(doorGrid.SetDoor(9,"Gate",true)&&doorGrid.SetDoor(9,"Latch",true)&&doorGrid.CanTraverse(9,new(7,38),new(7,38)),
        "different named door opens its own byte rectangle");
    doorPlanner.CloseAllDoors(9);
    Check(!doorGrid.CanTraverse(9,left,right)&&!doorGrid.CanTraverse(9,new(7,38),new(7,38))&&
        doorPlanner.DoorNames.All(name=>doorPlanner.DoorOpen(9,name)==false),"reset closes all native masks again");
    Check(doorPlanner.SetDoor(9,"Gate",true),"reopen before a live movement leg");
    var doorMotion=new MobMotion(MobStepBudget.NativeSpeeds(40,100));
    var doorLeg=new PursuitDecision(PursuitAction.RunToward,right,null);
    Check(!doorMotion.Step(9,left,doorLeg,0,doorPlanner,elapsedMilliseconds:0).Blocked&&doorMotion.Travel.HasValue&&
        doorMotion.AdvanceTravel(9,left,doorPlanner,25).Position==new PursuitPoint(46,20),
        "open gate allows validated native travel");
    doorPlanner.SetDoor(9,"Gate",false);
    Check(doorMotion.AdvanceTravel(9,new(46,20),doorPlanner,100) is {Blocked:true,Position.X:46}&&doorMotion.Travel is null,
        "closing gate during live travel stops before blocked segment");
    Check(ReinforcedMovement.Plan(9,new(38,20),new(20,20),40,400,false,0,doorGrid,0) is {} clipped&&clipped.Destination.X<50,
        "closed native gate clips reinforced movement before its blocked tile");
    var malformed=(byte[])doorBytes.Clone();
    BinaryPrimitives.WriteUInt32LittleEndian(malformed,32);
    File.WriteAllBytes(sbi,malformed);
    Check(Reject<InvalidDataException>(()=>EmuZoneBlockNavigation.Load(9,doorMove,doorAttack,sbi)),"SBI rejects native count overflow");
    malformed=(byte[])doorBytes.Clone();BinaryPrimitives.WriteUInt32LittleEndian(malformed.AsSpan(36),7);
    File.WriteAllBytes(sbi,malformed);
    Check(Reject<InvalidDataException>(()=>EmuZoneBlockNavigation.Load(9,doorMove,doorAttack,sbi)),"SBI rejects unaligned rectangle");
    malformed=(byte[])doorBytes.Clone();BinaryPrimitives.WriteUInt32LittleEndian(malformed.AsSpan(48),99);
    File.WriteAllBytes(sbi,malformed);
    Check(Reject<InvalidDataException>(()=>EmuZoneBlockNavigation.Load(9,doorMove,doorAttack,sbi)),"SBI rejects out-of-map rectangle");
    malformed=(byte[])doorBytes.Clone();BinaryPrimitives.WriteUInt32LittleEndian(malformed.AsSpan(52),9);
    File.WriteAllBytes(sbi,malformed);
    Check(Reject<InvalidDataException>(()=>EmuZoneBlockNavigation.Load(9,doorMove,doorAttack,sbi)),"SBI rejects inconsistent mask size");
    malformed=(byte[])doorBytes.Clone();BinaryPrimitives.WriteUInt32LittleEndian(malformed.AsSpan(56),65535);
    File.WriteAllBytes(sbi,malformed);
    Check(Reject<InvalidDataException>(()=>EmuZoneBlockNavigation.Load(9,doorMove,doorAttack,sbi)),"SBI rejects invalid data address");
    File.WriteAllBytes(sbi,doorBytes[..^1]);
    Check(Reject<InvalidDataException>(()=>EmuZoneBlockNavigation.Load(9,doorMove,doorAttack,sbi)),"SBI rejects truncated masks");
    File.WriteAllBytes(sbi,[..doorBytes,0]);
    Check(Reject<InvalidDataException>(()=>EmuZoneBlockNavigation.Load(9,doorMove,doorAttack,sbi)),"SBI rejects trailing data");
    Check(EmuZoneBlockNavigation.Load(9,doorMove).DoorNames.Count==0,"optional missing SBI preserves static-only map");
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
if(count!=46)throw new Exception("Unexpected count");
if(args.Length==3&&args[0]=="--doors")
{
    // The pinned original Eld.sbi is checked separately from synthetic fixtures.
    // Read header and every actual bit, without assuming door names or sizes.
    var original=EmuZoneBlockNavigation.Load(1,args[1],doorPath:args[2]);
    var raw=File.ReadAllBytes(args[2]);
    int headers=checked((int)BinaryPrimitives.ReadUInt32LittleEndian(raw));
    if(headers<=0||headers!=original.DoorNames.Count)throw new InvalidDataException("Missing original door definitions");
    int sampled=0,changed=0;
    for(int i=0;i<headers;i++)
    {
        int h=4+i*56;
        string name=System.Text.Encoding.Latin1.GetString(raw.AsSpan(h,32)).TrimEnd('\0');
        int I(int field)=>checked((int)BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(h+32+field*4)));
        int x=I(0),y=I(1),endX=I(2),endY=I(3),size=I(4),address=4+headers*56+I(5),stride=(endX-x+1)/8;
        if(!original.SetDoor(1,name,true))throw new InvalidDataException("Original door not addressable");
        for(int ty=y;ty<=endY;ty++)for(int tx=x;tx<=endX;tx++)
        {
            int index=(ty-y)*stride+(tx-x)/8,mask=1<<((tx-x)%8);
            bool openBlocked=(raw[address+size+index]&mask)!=0;
            var point=new PursuitPoint((tx*25+3)/4,(ty*25+3)/4);
            if(original.CanTraverse(1,point,point)==openBlocked)throw new InvalidDataException("Original open-mask bit mismatch");
            sampled++;
        }
        if(!original.SetDoor(1,name,false))throw new InvalidDataException("Original close failed");
        for(int ty=y;ty<=endY;ty++)for(int tx=x;tx<=endX;tx++)
        {
            int index=(ty-y)*stride+(tx-x)/8,mask=1<<((tx-x)%8);
            bool openBlocked=(raw[address+size+index]&mask)!=0;
            bool closeBlocked=(raw[address+index]&mask)!=0;
            var point=new PursuitPoint((tx*25+3)/4,(ty*25+3)/4);
            if(original.CanTraverse(1,point,point)==(openBlocked||closeBlocked))throw new InvalidDataException("Original close-mask bit mismatch");
            if(!openBlocked&&closeBlocked)changed++;
        }
        Console.WriteLine($"REAL door {name}: {endX-x+1}x{endY-y+1} tiles");
    }
    if(sampled<=0||changed<=0)throw new InvalidDataException("No original mutable door cells");
    Console.WriteLine($"REAL SBI {headers} doors; {sampled} cells checked open and closed; {changed} cells newly blocked");
}
else if(args.Length is 1 or 2)
{
    var real=EmuZoneBlockNavigation.Load(1,args[0],args.Length==2?args[1]:null);
    Console.WriteLine($"REAL {real.WidthTiles}x{real.HeightTiles}, bitmap bytes={real.BitmapBytes}, attack={real.HasAttackBitmap}");
}
else if(args.Length!=0)throw new ArgumentException("Supply movement bitmap and optional attack bitmap, or --doors movement sbi");
