using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace ArcadeAmerica.Platform;

/// <summary>Texts of the engine's own menu: drawn by Windows with soft edges, with a font that every Windows has.</summary>
[SupportedOSPlatform("windows")]
public sealed class SmoothText : IDisposable
{
    const int DefaultCharset = 1, Smoothed = 4, TransparentBack = 1, White = 0xFFFFFF, Bold = 700;
    readonly nint _dc = CreateCompatibleDC(0);
    readonly Dictionary<(int, bool), nint> _fonts = [];

    public SmoothText()
    {
        if (_dc == 0) throw new Win32Exception();
        SetBkMode(_dc, TransparentBack);
        SetTextColor(_dc, White);
    }

    /// <summary>How much of each pixel the letters cover, 0 to 255, for one line of the given height in pixels.</summary>
    public (int Width, int Height, byte[] Cover) Draw(string text, int size, bool bold)
    {
        if (!_fonts.TryGetValue((size, bold), out nint font))
            font = _fonts[(size, bold)] = CreateFontW(size, 0, 0, 0, bold ? Bold : 0, 0, 0, 0, DefaultCharset, 0, 0, Smoothed, 0, "Segoe UI");
        nint oldFont = SelectObject(_dc, font);
        GetTextExtentPoint32W(_dc, text, text.Length, out var extent);
        int width = Math.Max(1, extent.Width + 2), height = Math.Max(1, extent.Height);
        var info = new BitmapInfo { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
        nint bitmap = CreateDIBSection(_dc, ref info, 0, out nint bits, 0, 0);
        if (bitmap == 0) throw new Win32Exception();
        nint oldBitmap = SelectObject(_dc, bitmap);
        TextOutW(_dc, 1, 0, text, text.Length);
        GdiFlush();
        var pixels = new int[width * height];
        Marshal.Copy(bits, pixels, 0, pixels.Length);
        SelectObject(_dc, oldBitmap);
        SelectObject(_dc, oldFont);
        DeleteObject(bitmap);
        return (width, height, [.. pixels.Select(p => (byte)(p >> 8))]);
    }

    public void Dispose()
    {
        foreach (nint f in _fonts.Values) DeleteObject(f);
        DeleteDC(_dc);
    }

    struct Extent { public int Width, Height; }
    struct BitmapInfo { public int Size, Width, Height; public short Planes, BitCount; public int Compression, ImageSize, X, Y, Used, Important, Colour; }

    [DllImport("gdi32", CharSet = CharSet.Unicode)] static extern nint CreateFontW(int height, int width, int escapement, int orientation, int weight, int italic, int underline, int strikeOut, int charset, int outPrecision, int clipPrecision, int quality, int pitch, string name);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] static extern bool GetTextExtentPoint32W(nint dc, string text, int length, out Extent size);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] static extern bool TextOutW(nint dc, int x, int y, string text, int length);
    [DllImport("gdi32", SetLastError = true)] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32", SetLastError = true)] static extern nint CreateDIBSection(nint dc, ref BitmapInfo info, int usage, out nint bits, nint section, int offset);
    [DllImport("gdi32")] static extern nint SelectObject(nint dc, nint o);
    [DllImport("gdi32")] static extern bool DeleteObject(nint o);
    [DllImport("gdi32")] static extern int SetTextColor(nint dc, int colour);
    [DllImport("gdi32")] static extern int SetBkMode(nint dc, int mode);
    [DllImport("gdi32")] static extern bool GdiFlush();
}
