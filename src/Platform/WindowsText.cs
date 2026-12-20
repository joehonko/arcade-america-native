using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Platform;

/// <summary>
/// Draws texts with Windows' own text functions, as the original does (exe DB46), without smoothing because the original draws in
/// palette colours. The game's fonts are loaded for this program only: nothing is installed.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsText : ITextRenderer, IDisposable
{
    const int PrivateFont = 0x10, DefaultCharset = 1, NotSmoothed = 3, TransparentBack = 1;
    const int CalculateOnly = 0x400, NoClip = 0x100, WordBreak = 0x10, White = 0xFFFFFF;

    readonly string[] _fonts;
    readonly Dictionary<(string, int), nint> _created = [];
    readonly object _lock = new();
    readonly nint _dc;

    public WindowsText(IEnumerable<string> fontFiles)
    {
        _fonts = [.. fontFiles.Where(f => AddFontResourceExW(f, PrivateFont, 0) > 0)];
        _dc = CreateCompatibleDC(0);
        if (_dc == 0) throw new Win32Exception();
        SetBkMode(_dc, TransparentBack);
        SetTextColor(_dc, White);
    }

    /// <summary>True when Windows has a font of exactly this name. Otherwise it takes another one, and texts look wrong.</summary>
    public bool Has(string font)
    {
        lock (_lock)
        {
            nint before = SelectObject(_dc, Font(font, 18));
            var name = new char[64];
            int length = GetTextFaceW(_dc, name.Length, name);
            SelectObject(_dc, before);
            return font.Equals(new string(name, 0, Math.Max(0, length)).TrimEnd('\0'), StringComparison.OrdinalIgnoreCase);
        }
    }

    nint Font(string name, int size) => _created.TryGetValue((name, size), out nint f) ? f
        : _created[(name, size)] = CreateFontW(size, 0, 0, 0, 0, 0, 0, 0, DefaultCharset, 0, 0, NotSmoothed, 0, name);

    public Bitmap8 Draw(string font, int size, string text, byte colour, int maxWidth, int maxHeight, int flags)
    {
        lock (_lock)
        {
            nint oldFont = SelectObject(_dc, Font(font, size));
            bool limited = maxWidth != 0 && maxHeight != 0;
            if (limited) flags |= WordBreak;
            var r = new Rect { Right = maxWidth, Bottom = maxHeight };
            DrawTextW(_dc, text, text.Length, ref r, flags | CalculateOnly);
            // The measured rectangle moves to the left for centred texts; the picture starts where the rectangle starts
            int width = r.Right - r.Left, height = r.Bottom - r.Top;
            if (limited) (width, height) = (Math.Min(width, maxWidth), Math.Min(height, maxHeight));
            (width, height) = (Math.Max(1, width + 1), Math.Max(1, height + 1));

            var info = new BitmapInfo { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
            nint bitmap = CreateDIBSection(_dc, ref info, 0, out nint bits, 0, 0), oldBitmap = SelectObject(_dc, bitmap);
            if (bitmap == 0) throw new Win32Exception();
            var place = new Rect { Right = width, Bottom = height };
            DrawTextW(_dc, text, text.Length, ref place, flags | NoClip);
            GdiFlush();
            var colours = new int[width * height];
            Marshal.Copy(bits, colours, 0, colours.Length);
            SelectObject(_dc, oldBitmap);
            SelectObject(_dc, oldFont);
            DeleteObject(bitmap);
            return new Bitmap8(width, height, 0, 0, [.. colours.Select(c => (c & White) != 0 ? colour : (byte)0)]);
        }
    }

    public void Dispose()
    {
        foreach (nint f in _created.Values) DeleteObject(f);
        DeleteDC(_dc);
        foreach (string f in _fonts) RemoveFontResourceExW(f, PrivateFont, 0);
    }

    struct Rect { public int Left, Top, Right, Bottom; }
    struct BitmapInfo { public int Size, Width, Height; public short Planes, BitCount; public int Compression, ImageSize, X, Y, Used, Important, Colour; }

    [DllImport("gdi32", CharSet = CharSet.Unicode)] static extern int AddFontResourceExW(string file, int flags, nint reserved);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] static extern bool RemoveFontResourceExW(string file, int flags, nint reserved);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] static extern nint CreateFontW(int height, int width, int escapement, int orientation, int weight, int italic, int underline, int strikeOut, int charset, int outPrecision, int clipPrecision, int quality, int pitch, string name);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] static extern int GetTextFaceW(nint dc, int count, [Out] char[] name);
    [DllImport("gdi32", SetLastError = true)] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32", SetLastError = true)] static extern nint CreateDIBSection(nint dc, ref BitmapInfo info, int usage, out nint bits, nint section, int offset);
    [DllImport("gdi32")] static extern nint SelectObject(nint dc, nint o);
    [DllImport("gdi32")] static extern bool DeleteObject(nint o);
    [DllImport("gdi32")] static extern int SetTextColor(nint dc, int colour);
    [DllImport("gdi32")] static extern int SetBkMode(nint dc, int mode);
    [DllImport("gdi32")] static extern bool GdiFlush();
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int DrawTextW(nint dc, string text, int length, ref Rect r, int flags);
}
