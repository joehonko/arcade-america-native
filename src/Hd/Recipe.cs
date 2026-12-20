using System.Security.Cryptography;
using System.Text;
using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Hd;

/// <summary>A background covers everything; in a sprite colour 0 is see-through. The same picture can be used as both.</summary>
public enum HdKind : byte { Background, Sprite }

/// <summary>
/// How the HD pictures are made: what goes into waifu2x and what is made of its answer. It is also part of every picture's key, so after
/// a change here old pictures are not found any more.
/// </summary>
public static class Recipe
{
    /// <summary>Goes up with every change that makes other pictures.</summary>
    public const string Name = "r1 clean 5x5 42 26; waifu2x cunet noise 0 scale 2; cover by waifu2x";
    public const int Scale = 2;
    /// <summary>What waifu2x is started with, besides the folders.</summary>
    public static readonly string[] Arguments = ["-n", "0", "-s", "2", "-m", "models-cunet", "-f", "png"];
    /// <summary>Room around a sprite, so that its edge is not the edge of the image.</summary>
    const int Margin = 8;

    /// <summary>
    /// The name of an HD picture: a checksum of everything it depends on, which are the pixels, the colours they have in the palette, the
    /// way it is used, and this recipe. A picture of other game files or of another palette has another key, so a wrong one is never found.
    /// </summary>
    public static string KeyOf(HdKind kind, Bitmap8 picture, GamePalette palette)
    {
        var used = new bool[256];
        foreach (byte c in picture.Pixels) used[c] = true;
        if (kind == HdKind.Sprite) used[0] = false;
        var colours = new byte[256 * 4];
        for (int c = 0; c < 256; c++) if (used[c]) { palette.Rgb.AsSpan(3 * c, 3).CopyTo(colours.AsSpan(4 * c)); colours[4 * c + 3] = 1; }
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.ASCII.GetBytes($"{Name}|{kind}|{picture.Width}x{picture.Height}|"));
        hash.AppendData(colours);
        hash.AppendData(picture.Pixels);
        return Convert.ToHexString(hash.GetHashAndReset().AsSpan(0, 16));
    }

    /// <summary>The images that waifu2x has to enlarge for a picture: one for a background, two for a sprite (its colours and its shape).</summary>
    public static IReadOnlyList<RawImage> Prepare(HdKind kind, Bitmap8 picture, GamePalette palette)
    {
        if (kind == HdKind.Background) return [Dither.Clean(InColours(picture, palette))];
        return [FilledOut(picture, palette), Shape(picture)];
    }

    static RawImage InColours(Bitmap8 p, GamePalette palette)
    {
        var rgb = new byte[p.Pixels.Length * 3];
        for (int i = 0; i < p.Pixels.Length; i++) palette.Rgb.AsSpan(3 * p.Pixels[i], 3).CopyTo(rgb.AsSpan(3 * i));
        return new RawImage(p.Width, p.Height, 3, rgb);
    }

    /// <summary>
    /// The sprite's colours continued over its edge, each see-through pixel like the nearest visible one. So no other colour gets mixed into
    /// the outline, whatever is behind the figure later.
    /// </summary>
    static RawImage FilledOut(Bitmap8 p, GamePalette palette)
    {
        int width = p.Width + 2 * Margin, height = p.Height + 2 * Margin;
        var colour = new byte[width * height];
        var known = new bool[width * height];
        var edge = new Queue<int>();
        for (int y = 0; y < p.Height; y++)
            for (int x = 0; x < p.Width; x++)
                if (p.Pixels[y * p.Width + x] is not 0 and var c) { int at = (y + Margin) * width + x + Margin; (colour[at], known[at]) = (c, true); edge.Enqueue(at); }
        while (edge.TryDequeue(out int at)) // in rings from all visible pixels at once
        {
            int x = at % width, y = at / width;
            foreach (var (nx, ny) in new[] { (x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1) })
                if (nx >= 0 && ny >= 0 && nx < width && ny < height && ny * width + nx is var next && !known[next]) { (colour[next], known[next]) = (colour[at], true); edge.Enqueue(next); }
        }
        return InColours(new Bitmap8(width, height, 0, 0, colour), palette);
    }

    static RawImage Shape(Bitmap8 p)
    {
        int width = p.Width + 2 * Margin, height = p.Height + 2 * Margin;
        var rgb = new byte[width * height * 3];
        for (int y = 0; y < p.Height; y++)
            for (int x = 0; x < p.Width; x++)
                if (p.Pixels[y * p.Width + x] != 0) rgb.AsSpan(3 * ((y + Margin) * width + x + Margin), 3).Fill(255);
        return new RawImage(width, height, 3, rgb);
    }

    /// <summary>Puts waifu2x's answers together to the finished picture.</summary>
    public static RawImage Finish(HdKind kind, Bitmap8 picture, IReadOnlyList<RawImage> enlarged)
    {
        int width = picture.Width * Scale, height = picture.Height * Scale, margin = kind == HdKind.Background ? 0 : Margin * Scale;
        foreach (var e in enlarged)
            if (e.Width != width + 2 * margin || e.Height != height + 2 * margin || e.Channels < 3) throw new InvalidDataException($"waifu2x made {e.Width} x {e.Height} pixels instead of {width + 2 * margin} x {height + 2 * margin}");
        int channels = kind == HdKind.Background ? 3 : 4;
        var data = new byte[width * height * channels];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int from = (y + margin) * enlarged[0].Width + x + margin, to = (y * width + x) * channels;
                enlarged[0].Data.AsSpan(from * enlarged[0].Channels, 3).CopyTo(data.AsSpan(to));
                if (channels == 4) data[to + 3] = Cover(enlarged[1].Data[from * enlarged[1].Channels + 1]);
            }
        return new RawImage(width, height, channels, data);
    }

    /// <summary>The network's answer is never quite black or white. Without this every sprite would have a faint veil around it and shine through.</summary>
    static byte Cover(byte shape)
    {
        const int None = 24, All = 231;
        return (byte)Math.Clamp((shape - None) * 255 / (All - None), 0, 255);
    }
}

/// <summary>
/// Removes the dither of the backgrounds, the patterns of dots that stand for a colour the palette does not have. Enlarged as they are
/// they would turn into a woven texture. Each pixel becomes the average of its neighbours of similar colour, twice, so that edges stay.
/// </summary>
public static class Dither
{
    const int Reach = 2;
    static readonly double[] Similar = [42, 26];

    public static RawImage Clean(RawImage image)
    {
        foreach (double similar in Similar) image = Pass(image, similar);
        return image;
    }

    static RawImage Pass(RawImage image, double similar)
    {
        var (width, height, channels, from) = image;
        var to = new byte[from.Length];
        double narrow = 2 * (similar / 2) * (similar / 2);
        var near = new double[(2 * Reach + 1) * (2 * Reach + 1)];
        for (int v = -Reach; v <= Reach; v++) for (int u = -Reach; u <= Reach; u++) near[(v + Reach) * (2 * Reach + 1) + u + Reach] = Math.Exp(-(u * u + v * v) / 4.0);
        var alike = new double[3 * 255 * 255 + 1]; // by the square of the distance between two colours
        for (int i = 0; i < alike.Length; i++) alike[i] = Math.Exp(-i / narrow);
        Parallel.For(0, height, y =>
        {
            for (int x = 0; x < width; x++)
            {
                int at = (y * width + x) * channels;
                double r = 0, g = 0, b = 0, all = 0;
                for (int v = Math.Max(0, y - Reach); v <= Math.Min(height - 1, y + Reach); v++)
                    for (int u = Math.Max(0, x - Reach); u <= Math.Min(width - 1, x + Reach); u++)
                    {
                        int n = (v * width + u) * channels, dr = from[at] - from[n], dg = from[at + 1] - from[n + 1], db = from[at + 2] - from[n + 2];
                        double w = alike[dr * dr + dg * dg + db * db] * near[(v - y + Reach) * (2 * Reach + 1) + u - x + Reach];
                        r += from[n] * w; g += from[n + 1] * w; b += from[n + 2] * w; all += w;
                    }
                to[at] = (byte)(r / all + 0.5); to[at + 1] = (byte)(g / all + 0.5); to[at + 2] = (byte)(b / all + 0.5);
            }
        });
        return image with { Data = to };
    }
}
