using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using ArcadeAmerica.Engine;

namespace ArcadeAmerica.Probe;

/// <summary>
/// What the original's window shows at this moment, as the engine's picture is laid out (M8): three bytes per pixel, the game's middle in the
/// middle. The original has no whole picture in memory: it puts the changed places together one by one and draws them into the window.
/// </summary>
sealed class OriginalWindow(Func<nint> window)
{
    const int Width = ReferenceComposer.Width, Height = ReferenceComposer.Height;

    public byte[]? Read()
    {
        nint w = window();
        if (w == 0 || !Native.GetWindowRect(w, out var r)) return null;
        int wide = r.r - r.l, high = r.b - r.t, left = 1 + (wide - 1) / 2 - Width / 2, top = 1 + (high - 1) / 2 - Height / 2; // as PictureCompare.Load
        using var bmp = new Bitmap(Width, Height, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            nint d = g.GetHdc(), s = Native.GetDC(w);
            bool good = Native.BitBlt(d, 0, 0, Width, Height, s, left, top, 0x00CC0020);
            Native.ReleaseDC(w, s); g.ReleaseHdc(d);
            if (!good) return null;
        }
        var bits = bmp.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        var rgb = new byte[3 * Width * Height];
        for (int y = 0; y < Height; y++) Marshal.Copy(bits.Scan0 + y * bits.Stride, rgb, 3 * y * Width, 3 * Width);
        bmp.UnlockBits(bits);
        for (int i = 0; i < rgb.Length; i += 3) (rgb[i], rgb[i + 2]) = (rgb[i + 2], rgb[i]);
        return rgb;
    }
}
