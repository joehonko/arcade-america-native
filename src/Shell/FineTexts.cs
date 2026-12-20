using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Shell;

/// <summary>
/// Texts for the fine picture: the same letters drawn at four times the size and averaged down to twice, so that their edges are smooth.
/// Each lies exactly over the game's own text. When Windows arranges the large letters in another way, for instance with other line
/// breaks, the answer is null and the game's own text is drawn.
/// </summary>
public sealed class FineTexts(ITextRenderer renderer)
{
    const int Large = 4, Scale = FineComposer.Scale, MostKept = 400;
    const int FlagCentre = 1, FlagRight = 2, FlagMiddle = 4, FlagBottom = 8;
    /// <summary>The widths of letters are rounded at each size, so a line can come out a little longer or shorter.</summary>
    const double MostDifferent = 0.08;
    /// <summary>The line around a text is one pixel of the game wide.</summary>
    const double LineWidth = 2.2;

    sealed record Cover(int Width, int Height, byte[] Values);

    readonly Dictionary<(TextLook, int, int, byte?, uint, uint), FinePicture?> _made = [];

    public FinePicture? Draw(DrawItem item, GamePalette palette)
    {
        if (item.Text is not { } look) return null;
        uint Colour(byte c) => (uint)palette.Rgb[3 * c + 2] << 16 | (uint)palette.Rgb[3 * c + 1] << 8 | palette.Rgb[3 * c];
        int border = item.Outline == null ? 0 : 1;
        uint inside = Colour(look.Colour), outside = item.Outline is { } o ? Colour(o) : 0;
        var key = (look, item.Picture.Width, item.Picture.Height, item.Outline, inside, outside);
        if (_made.TryGetValue(key, out var made)) return made;
        if (_made.Count >= MostKept) _made.Clear();
        var cover = CoverOf(look, item.Picture.Width - 2 * border, item.Picture.Height - 2 * border);
        return _made[key] = cover == null ? null : border == 0 ? Filled(cover, inside) : Outlined(cover, inside, outside);
    }

    /// <param name="width">Size of the game's own text.</param>
    Cover? CoverOf(TextLook look, int width, int height)
    {
        if (look.Text.Length == 0 || width <= 0 || height <= 0) return null;
        var p = renderer.Draw(look.Font, look.Size * Large, look.Text, 1, look.MaxWidth * Large, look.MaxHeight * Large, look.Flags);
        int wide = p.Width - width * Large, high = p.Height - height * Large;
        if (Math.Abs(wide) > Large + MostDifferent * width * Large || Math.Abs(high) > 2 * Large + MostDifferent * height * Large) return null;
        // The difference is left where the text has room to grow: at its right, its left, or both
        int left = (look.Flags & FlagRight) != 0 ? -wide : (look.Flags & FlagCentre) != 0 ? -wide / 2 : 0;
        int top = (look.Flags & FlagBottom) != 0 ? -high : (look.Flags & FlagMiddle) != 0 ? -high / 2 : 0;
        const int Part = Large / Scale;
        var sum = new byte[width * Scale * height * Scale];
        for (int y = 0; y < p.Height; y++)
            for (int x = 0; x < p.Width; x++)
            {
                if (p.Pixels[y * p.Width + x] == 0) continue;
                int tx = (x + left + Large * Part) / Part - Large, ty = (y + top + Large * Part) / Part - Large; // not negative while it is divided
                if (tx < 0 || ty < 0 || tx >= width * Scale || ty >= height * Scale) { if (tx < -1 || tx > width * Scale + 1) return null; continue; }
                sum[ty * width * Scale + tx]++;
            }
        for (int i = 0; i < sum.Length; i++) sum[i] = (byte)(sum[i] * 255 / (Part * Part));
        return new Cover(width * Scale, height * Scale, sum);
    }

    static FinePicture Filled(Cover c, uint colour) => new(c.Width, c.Height, [.. c.Values.Select(v => colour | (uint)v << 24)]);

    static FinePicture Outlined(Cover c, uint inside, uint outside)
    {
        const int Border = Scale, Reach = 3;
        int width = c.Width + 2 * Border, height = c.Height + 2 * Border;
        var line = new double[width * height];
        var near = new List<(int X, int Y, double Part)>();
        for (int v = -Reach; v <= Reach; v++)
            for (int u = -Reach; u <= Reach; u++)
                if (Math.Clamp(LineWidth + 0.5 - Math.Sqrt(u * u + v * v), 0, 1) is > 0 and var part) near.Add((u, v, part));
        for (int y = 0; y < c.Height; y++)
            for (int x = 0; x < c.Width; x++)
                if (c.Values[y * c.Width + x] is > 0 and var v)
                    foreach (var (u, w, part) in near)
                        if (x + u + Border is var tx && y + w + Border is var ty && tx >= 0 && ty >= 0 && tx < width && ty < height) line[ty * width + tx] = Math.Max(line[ty * width + tx], v * part);
        var pixels = new uint[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int cx = x - Border, cy = y - Border;
                double text = cx >= 0 && cy >= 0 && cx < c.Width && cy < c.Height ? c.Values[cy * c.Width + cx] / 255.0 : 0, all = Math.Max(text, line[y * width + x] / 255);
                if (all == 0) continue;
                uint One(int shift) => (uint)Math.Round(((inside >> shift & 255) * text + (outside >> shift & 255) * (all - text)) / all) << shift;
                pixels[y * width + x] = (uint)Math.Round(all * 255) << 24 | One(0) | One(8) | One(16);
            }
        return new FinePicture(width, height, pixels);
    }
}
