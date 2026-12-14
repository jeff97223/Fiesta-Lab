using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using FiestaLab.GmStudio.Data;

namespace FiestaLab.GmStudio.Windows;

internal static class IconAtlas
{
    public static Bitmap Load(string folder, string file, int tile)
    {
        if (file.Length == 0 || file.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_' && c != '-'))
            throw new InvalidDataException("Nom d'atlas invalide");
        string path = Path.Combine(folder, file + ".dds");
        using var stream = File.OpenRead(path);
        if (stream.Length > 64 * 1024 * 1024 || stream.Length < 128) throw new InvalidDataException("Taille DDS non prise en charge");
        byte[] bytes = new byte[(int)stream.Length]; stream.ReadExactly(bytes);
        var pixels = DdsAtlas.DecodeTile(bytes, tile);
        var bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, 32, 32), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try { for (int y = 0; y < 32; y++) Marshal.Copy(pixels, y * 32, data.Scan0 + y * data.Stride, 32); }
        finally { bmp.UnlockBits(data); }
        return bmp;
    }
}
