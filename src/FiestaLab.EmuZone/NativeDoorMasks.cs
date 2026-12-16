using System.Buffers.Binary;
using System.Text;
namespace FiestaLab.EmuZone;

// Zone.c mdbe_Load / mda_Load / mdbe_DoorAction. The two masks are
// immutable; only the owning map's movement bitmap is modified.
internal sealed class NativeDoorMasks
{
    private const int HeaderSize=56,MaxDoors=31,MaxMaskBytes=128*1024*1024;
    private sealed record Door(string Name,int XByte,int Y,int WidthBytes,int Rows,int Size,int Offset)
    {
        public bool Open {get;set;}
    }
    private readonly Door[] entries;
    private readonly Dictionary<string,Door> byName;
    private readonly byte[] data;
    private readonly int stride;
    internal IReadOnlyList<string> Names {get;}
    private NativeDoorMasks(Door[] entries,byte[] data,int stride)
    {
        this.entries=entries;this.data=data;this.stride=stride;
        byName=entries.ToDictionary(d=>d.Name,StringComparer.Ordinal);
        Names=Array.AsReadOnly(entries.Select(d=>d.Name).ToArray());
    }
    internal static NativeDoorMasks Load(string path,int stride,int rows)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length<4||stream.Length>4L+MaxDoors*HeaderSize+MaxMaskBytes)
            throw new InvalidDataException("Invalid SBI envelope");
        Span<byte> countBytes=stackalloc byte[4];stream.ReadExactly(countBytes);
        uint count=BinaryPrimitives.ReadUInt32LittleEndian(countBytes);
        if(count>MaxDoors||stream.Length<4L+count*HeaderSize)throw new InvalidDataException("Invalid SBI door count");
        var entries=new Door[(int)count];
        var seen=new HashSet<string>(StringComparer.Ordinal);
        long total=0;
        Span<byte> header=stackalloc byte[HeaderSize];
        for(int i=0;i<entries.Length;i++)
        {
            stream.ReadExactly(header);
            string name=Encoding.Latin1.GetString(header[..32]).TrimEnd('\0');
            if(name.Length==0||name.Contains('\0')||!seen.Add(name))throw new InvalidDataException("Invalid or duplicate SBI door name");
            uint sx=BinaryPrimitives.ReadUInt32LittleEndian(header[32..]),
                sy=BinaryPrimitives.ReadUInt32LittleEndian(header[36..]),
                ex=BinaryPrimitives.ReadUInt32LittleEndian(header[40..]),
                ey=BinaryPrimitives.ReadUInt32LittleEndian(header[44..]),
                size=BinaryPrimitives.ReadUInt32LittleEndian(header[48..]),
                offset=BinaryPrimitives.ReadUInt32LittleEndian(header[52..]);
            if(ex<sx||ey<sy||ex>=(long)stride*8||ey>=rows||sx%8!=0||(ex+1)%8!=0)
                throw new InvalidDataException("Invalid SBI door rectangle");
            long width=((long)ex-sx+1)/8,height=(long)ey-sy+1;
            if(width*height!=size||size==0||size>MaxMaskBytes/2||offset>MaxMaskBytes)
                throw new InvalidDataException("Invalid SBI mask size/address");
            total+=2L*size;
            if(total>MaxMaskBytes)throw new InvalidDataException("SBI masks exceed limit");
            entries[i]=new(name,(int)(sx/8),(int)sy,(int)width,(int)height,(int)size,(int)offset);
        }
        if(stream.Length-stream.Position!=total||entries.Any(d=>(long)d.Offset+2L*d.Size>total))
            throw new InvalidDataException("Invalid SBI mask envelope/address");
        var data=new byte[(int)total];stream.ReadExactly(data);
        return new(entries,data,stride);
    }
    internal bool? IsOpen(string name)=>byName.TryGetValue(name,out var door)?door.Open:null;
    internal bool Apply(string name,bool open,byte[] bitmap)
    {
        if(!byName.TryGetValue(name,out var door))return false;
        Apply(door,open,bitmap);return true;
    }
    internal void CloseAll(byte[] bitmap)
    {
        // Preserve the original order; native closes by OR even when two
        // rectangles overlap. Repeated actions are intentionally reapplied.
        foreach(var door in entries)Apply(door,false,bitmap);
    }
    private void Apply(Door door,bool open,byte[] bitmap)
    {
        int source=door.Offset+(open?door.Size:0);
        for(int row=0;row<door.Rows;row++)
        {
            int dest=(door.Y+row)*stride+door.XByte;
            var mask=data.AsSpan(source+row*door.WidthBytes,door.WidthBytes);
            var target=bitmap.AsSpan(dest,door.WidthBytes);
            if(open)mask.CopyTo(target);
            else for(int i=0;i<target.Length;i++)target[i]|=mask[i];
        }
        door.Open=open;
    }
}
