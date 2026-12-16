using System.Buffers.Binary;
using Fiesta.Emu.Zone.Mob;
using FiestaLab.Core;

namespace FiestaLab.EmuZone;

// Pinned upstream server point-test, strict bitmap envelope, conservative segment traversal.
public sealed class EmuZoneBlockNavigation : IMapDoorNavigation
{
    private const int CoordinateLimit=1_000_000, TileLimit=160_000, MaxBitmapBytes=64*1024*1024;
    private readonly MapBlockInformation blocks;
    private readonly NativeDoorMasks? doors;
    public IReadOnlyList<string> DoorNames=>doors?.Names??Array.Empty<string>();
    public bool? DoorOpen(int mapId,string name)=>mapId==MapId?doors?.IsOpen(name):null;
    public bool SetDoor(int mapId,string name,bool open)=>mapId==MapId&&doors?.Apply(name,open,blocks.MoveBlockBuffer)==true;
    public void CloseAllDoors(int mapId)
    {
        if(mapId!=MapId)throw new ArgumentException("Wrong door map",nameof(mapId));
        doors?.CloseAll(blocks.MoveBlockBuffer);
    }
    public int MapId {get;}
    public int WidthTiles => blocks.BlockXSize;
    public int HeightTiles => blocks.BlockYSize;
    public bool HasAttackBitmap => blocks.AttackBlockBuffer is not null;
    public long BitmapBytes => blocks.MoveBlockBuffer.LongLength+(blocks.AttackBlockBuffer?.LongLength??0);
    private EmuZoneBlockNavigation(int mapId,MapBlockInformation blocks,NativeDoorMasks? doors)
    { MapId=mapId;this.blocks=blocks;this.doors=doors;CloseAllDoors(mapId); }

    public static EmuZoneBlockNavigation Load(int mapId,string movePath,string? attackPath=null,string? doorPath=null)
    {
        if(mapId<=0)throw new ArgumentOutOfRangeException(nameof(mapId));
        var move=Read(movePath);
        byte[]? attack=null;
        if(attackPath is not null)
        {
            var a=Read(attackPath);
            if(a.Stride!=move.Stride || a.Rows!=move.Rows)
                throw new InvalidDataException("Attack/move dimensions differ");
            attack=a.Bits;
        }
        return new(mapId,new MapBlockInformation
        {
            XByte=move.Stride,BlockYSize=move.Rows,MoveBlockBuffer=move.Bits,AttackBlockBuffer=attack
        },doorPath is null?null:NativeDoorMasks.Load(doorPath,move.Stride,move.Rows));
    }
    private static (int Stride,int Rows,byte[] Bits) Read(string path)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        Span<byte> header=stackalloc byte[8];
        if(stream.Length<8 || stream.Length>8L+MaxBitmapBytes)
            throw new InvalidDataException("Invalid bitmap envelope");
        stream.ReadExactly(header);
        int stride=BinaryPrimitives.ReadInt32LittleEndian(header);
        int rows=BinaryPrimitives.ReadInt32LittleEndian(header[4..]);
        long length=(long)stride*rows;
        if(stride<=0 || stride>TileLimit/8 || rows<=0 || rows>TileLimit ||
            length>MaxBitmapBytes || stream.Length!=8+length)
            throw new InvalidDataException("Invalid bitmap dimensions or length");
        byte[] bits=new byte[(int)length];stream.ReadExactly(bits);
        return (stride,rows,bits);
    }
    private bool InBounds(PursuitPoint p) =>
        p.X is >=0 and <=CoordinateLimit && p.Y is >=0 and <=CoordinateLimit &&
        MapBlockInformation.ToTile(p.X)<WidthTiles && MapBlockInformation.ToTile(p.Y)<HeightTiles;
    public bool CanTraverse(int mapId,PursuitPoint from,PursuitPoint to) =>
        mapId==MapId && Segment(from,to,false);

    // Missing attack bitmap is unknown, not equivalent to movement or open ground.
    public bool? AttackLine(int mapId,PursuitPoint from,PursuitPoint to)
    {
        if(mapId!=MapId || !InBounds(from) || !InBounds(to))return false;
        return HasAttackBitmap ? Segment(from,to,true) : null;
    }
    // Zone.c 129263: absent optional .shab means no attack block on a loaded map.
    public bool NativeAttackLine(int mapId,PursuitPoint from,PursuitPoint to)=>
        mapId==MapId&&InBounds(from)&&InBounds(to)&&(!HasAttackBitmap||Segment(from,to,true));

    private bool Blocked(int x,int y,bool attack)
    {
        if((uint)x>=(uint)WidthTiles || (uint)y>=(uint)HeightTiles)return true;
        int wx=(x*25+3)/4, wy=(y*25+3)/4;
        return attack ? blocks.mbi_IsAttackBlock(wx,wy) : blocks.mbi_IsMoveBlock(wx,wy);
    }
    private bool Segment(PursuitPoint from,PursuitPoint to,bool attack)
    {
        if(!InBounds(from) || !InBounds(to))return false;
        int x=MapBlockInformation.ToTile(from.X),y=MapBlockInformation.ToTile(from.Y);
        int endX=MapBlockInformation.ToTile(to.X),endY=MapBlockInformation.ToTile(to.Y);
        if(Blocked(x,y,attack)||Blocked(endX,endY,attack))return false;
        // Exact integer DDA: scale coordinates by four, tile size then 25.
        // Corner crossings check both side cells; this is our conservative policy.
        long ax=4L*from.X,ay=4L*from.Y;
        long dx=4L*(to.X-from.X),dy=4L*(to.Y-from.Y);
        int sx=Math.Sign(dx),sy=Math.Sign(dy);
        long absX=Math.Abs(dx),absY=Math.Abs(dy);
        long nextX=sx>0?(x+1)*25L-ax:ax-x*25L;
        long nextY=sy>0?(y+1)*25L-ay:ay-y*25L;
        while(x!=endX || y!=endY)
        {
            int order=x==endX?1:y==endY?-1:(nextX*absY).CompareTo(nextY*absX);
            if(order==0)
            {
                if(Blocked(x+sx,y,attack)||Blocked(x,y+sy,attack))return false;
                x+=sx;y+=sy;nextX+=25;nextY+=25;
            }
            else if(order<0){x+=sx;nextX+=25;}
            else {y+=sy;nextY+=25;}
            if(Blocked(x,y,attack))return false;
        }
        return true;
    }
}
