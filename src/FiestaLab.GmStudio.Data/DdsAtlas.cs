using System.Buffers.Binary;
namespace FiestaLab.GmStudio.Data;

// Decode only the top mip level of conventional DDS BC1/2/3 (DXT1/3/5).
// Original texture is never changed. Tile order follows IconWin::ResetUVs.
public static class DdsAtlas
{
    public static int[] DecodeTile(ReadOnlySpan<byte> dds, int tile)
    {
        if (dds.Length < 128 || U32(dds,0) != 0x20534444 || U32(dds,4) != 124 || U32(dds,76) != 32)
            throw new InvalidDataException("En-tête DDS invalide");
        uint h = U32(dds,12), w = U32(dds,16);
        if (h < 32 || w < 32 || h > 8192 || w > 8192 || h % 32 != 0 || w % 32 != 0 || tile < 0 || (long)tile >= (long)(w/32)*(h/32))
            throw new InvalidDataException("Atlas ou index hors limites");
        uint four = U32(dds,84);
        int mode = four switch { 0x31545844 => 1, 0x33545844 => 3, 0x35545844 => 5, _ => 0 };
        if (mode == 0 || (U32(dds,80) & 4) == 0) throw new InvalidDataException("Format DDS non pris en charge (DXT1/3/5 uniquement)");
        int size = mode == 1 ? 8 : 16, blocks = (int)w / 4;
        if ((long)blocks * (h/4) * size + 128 > dds.Length) throw new InvalidDataException("Atlas DDS tronqué");
        int x0 = tile % ((int)w/32) * 8, y0 = tile / ((int)w/32) * 8;
        var result = new int[1024];
        Span<int> color = stackalloc int[4];
        Span<int> alpha = stackalloc int[8];
        for (int by = 0; by < 8; by++)
        for (int bx = 0; bx < 8; bx++)
        {
            var block = dds.Slice(128 + ((y0 + by)*blocks + x0 + bx)*size, size);
            var c = block[(mode == 1 ? 0 : 8)..];
            ushort a = BinaryPrimitives.ReadUInt16LittleEndian(c), b = BinaryPrimitives.ReadUInt16LittleEndian(c[2..]);
            color[0] = Rgb565(a); color[1] = Rgb565(b);
            bool transparent = mode == 1 && a <= b;
            color[2] = transparent ? Blend(color[0],color[1],1,1,2) : Blend(color[0],color[1],2,1,3);
            color[3] = transparent ? 0 : Blend(color[0],color[1],1,2,3);
            uint indices = U32(c,4);
            ulong alphaBits = 0;
            if (mode == 3) alphaBits = BinaryPrimitives.ReadUInt64LittleEndian(block);
            if (mode == 5)
            {
                alpha[0] = block[0]; alpha[1] = block[1];
                if (alpha[0] > alpha[1]) for(int i=1;i<=6;i++) alpha[i+1]=((7-i)*alpha[0]+i*alpha[1])/7;
                else { for(int i=1;i<=4;i++) alpha[i+1]=((5-i)*alpha[0]+i*alpha[1])/5; alpha[6]=0; alpha[7]=255; }
                for(int i=0;i<6;i++) alphaBits |= (ulong)block[i+2] << (8*i);
            }
            for (int i=0;i<16;i++)
            {
                int ci = (int)((indices >> (2*i)) & 3);
                int opacity = mode == 3 ? (int)((alphaBits>>(4*i))&15)*17 :
                    mode == 5 ? alpha[(int)((alphaBits>>(3*i))&7)] : transparent && ci == 3 ? 0 : 255;
                result[(by*4+i/4)*32+bx*4+i%4] = unchecked((int)((uint)opacity<<24)) | color[ci];
            }
        }
        return result;
    }
    private static uint U32(ReadOnlySpan<byte> b,int p)=>BinaryPrimitives.ReadUInt32LittleEndian(b[p..]);
    private static int Rgb565(ushort x)
    {
        int r=(x>>11)&31,g=(x>>5)&63,b=x&31;
        return ((r<<3|r>>2)<<16)|((g<<2|g>>4)<<8)|(b<<3|b>>2);
    }
    private static int Blend(int a,int b,int x,int y,int d)
    {
        int Mix(int shift)=>(((a>>shift)&255)*x+((b>>shift)&255)*y)/d;
        return Mix(16)<<16|Mix(8)<<8|Mix(0);
    }
}
