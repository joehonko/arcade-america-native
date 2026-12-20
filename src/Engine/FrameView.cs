using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Engine;

/// <summary>A picture in place: its top left corner relative to the screen's centre.</summary>
public readonly record struct DrawItem(Bitmap8 Picture, int Left, int Top, bool MirrorX, bool MirrorY)
{
    /// <summary>The sprite it belongs to, and for a text how the scripts ask for it: for options of the display only.</summary>
    public int Sprite { get; init; }
    public TextLook? Text { get; init; }
    /// <summary>For smooth movement: how far from its place the picture is shown at this moment. Only the fine picture goes by it.</summary>
    public double ShiftX { get; init; }
    public double ShiftY { get; init; }
    /// <summary>For the options that change a picture: the one it was made from, shown lighter, or the colour of the line around a text.</summary>
    public Bitmap8? LighterThan { get; init; }
    public byte? Outline { get; init; }

    /// <summary>
    /// Places a picture by its hotspot, as the sprite library does: the division rounds toward zero, as in the original.
    /// </summary>
    public static DrawItem Place(Bitmap8 picture, int hotspotX, int hotspotY, int x, int y, bool mirrorX = false, bool mirrorY = false) =>
        new(picture, x + (mirrorX ? -hotspotX : hotspotX) + (1 - picture.Width) / 2, y + (mirrorY ? -hotspotY : hotspotY) - (picture.Height - 1) / 2, mirrorX, mirrorY);

    /// <summary>The colour at a place in the picture as it is shown.</summary>
    public byte ColourAt(int x, int y) => Picture.Pixels[(MirrorY ? Picture.Height - 1 - y : y) * Picture.Width + (MirrorX ? Picture.Width - 1 - x : x)];
}

/// <summary>What the player sees at one moment, independent of how it is put on the screen. Items are in drawing order.</summary>
public sealed record FrameView(GamePalette Palette, Bitmap8? Background, IReadOnlyList<DrawItem> Items)
{
    /// <summary>Sprites show only inside this rectangle. Nothing limits them when it is null.</summary>
    public Box? Clip { get; init; }
    /// <summary>The colour behind everything, as a palette entry.</summary>
    public byte Colour { get; init; }
    /// <summary>The palette before the fade, and how much of it shows. <see cref="Palette"/> is both together.</summary>
    public GamePalette FullPalette { get; init; } = Palette;
    public (int Part, int Whole) Brightness { get; init; } = (1, 1);
    /// <summary>What the background was made from.</summary>
    public Ground? Ground { get; init; }
}

/// <summary>
/// A background as the picture it began as and the pictures stamped into it since, the last one first. The game itself only has the
/// result; this is for drawing it again in finer detail. Nothing in it ever changes, so that another thread can read it.
/// </summary>
public sealed record Ground(Bitmap8 Picture, Stamped? Last = null)
{
    public Ground With(DrawItem item) => this with { Last = new Stamped(Last, item) };

    /// <summary>The stamped pictures, first to last, without those that were there before.</summary>
    public List<DrawItem> StampsAfter(Stamped? before)
    {
        var list = new List<DrawItem>();
        for (var s = Last; s != null && !ReferenceEquals(s, before); s = s.Before) list.Add(s.Item);
        list.Reverse();
        return list;
    }

    /// <summary>
    /// Finds out what a background of a saved game was made from: the most similar of the file's pictures, and a stamp with everything
    /// that is different. When none is similar, the background counts as a picture of its own.
    /// </summary>
    public static Ground Recognise(Bitmap8 background, IEnumerable<Bitmap8> pictures, GamePalette palette)
    {
        var same = pictures.Where(p => p.Width == background.Width && p.Height == background.Height).Select(p => (Picture: p, Equal: Equal(p))).ToList();
        if (same.Count == 0 || same.MaxBy(s => s.Equal) is var best && best.Equal < background.Pixels.Length / 4) return new Ground(background);
        if (best.Equal == background.Pixels.Length) return new Ground(best.Picture);
        byte black = Enumerable.Range(1, 255).Where(c => palette.Rgb[3 * c] + palette.Rgb[3 * c + 1] + palette.Rgb[3 * c + 2] == 0).Select(c => (byte)c).FirstOrDefault();
        var rest = new byte[background.Pixels.Length];
        for (int i = 0; i < rest.Length; i++)
            if (background.Pixels[i] != best.Picture.Pixels[i]) rest[i] = background.Pixels[i] != 0 ? background.Pixels[i] : black; // 0 would be a hole in a stamp
        return new Ground(best.Picture).With(new DrawItem(background with { Pixels = rest }, (ReferenceComposer.Width - background.Width) / 2 - ReferenceComposer.OriginX,
            (ReferenceComposer.Height - background.Height) / 2 - ReferenceComposer.OriginY, false, false));

        int Equal(Bitmap8 p) { int n = 0; for (int i = 0; i < p.Pixels.Length; i++) if (p.Pixels[i] == background.Pixels[i]) n++; return n; }
    }
}

public sealed record Stamped(Stamped? Before, DrawItem Item);

/// <summary>
/// The reference picture: composes a frame in palette colours at the original's size, for comparison with screenshots.
/// </summary>
public static class ReferenceComposer
{
    public const int Width = 800, Height = 600;
    /// <summary>The pixel that scripts call (0, 0): just left of and above the exact middle.</summary>
    public const int OriginX = (Width - 1) / 2, OriginY = (Height - 1) / 2;

    public static byte[] Compose(FrameView frame)
    {
        var screen = new byte[Width * Height];
        Array.Fill(screen, frame.Colour);
        if (frame.Background is { } b) Draw(screen, new DrawItem(b, (Width - b.Width) / 2 - OriginX, (Height - b.Height) / 2 - OriginY, false, false), opaque: true, null);
        foreach (var item in frame.Items) Draw(screen, item, opaque: false, frame.Clip);
        return screen;
    }

    static void Draw(byte[] screen, DrawItem d, bool opaque, Box? clip)
    {
        var visible = new Box(0, 0, Width, Height);
        if (clip is { } c0) visible = new Box(Math.Max(0, c0.Left + OriginX), Math.Max(0, c0.Top + OriginY), Math.Min(Width, c0.Right + OriginX), Math.Min(Height, c0.Bottom + OriginY));
        var p = d.Picture;
        for (int y = 0; y < p.Height; y++)
        {
            int sy = d.Top + OriginY + y;
            if (sy < visible.Top || sy >= visible.Bottom) continue;
            int row = (d.MirrorY ? p.Height - 1 - y : y) * p.Width;
            for (int x = 0; x < p.Width; x++)
            {
                int sx = d.Left + OriginX + x;
                byte c = p.Pixels[row + (d.MirrorX ? p.Width - 1 - x : x)];
                if (sx >= visible.Left && sx < visible.Right && (opaque || c != 0)) screen[sy * Width + sx] = c;
            }
        }
    }

    public static byte[] ToRgb(byte[] screen, GamePalette palette)
    {
        var rgb = new byte[screen.Length * 3];
        for (int i = 0; i < screen.Length; i++) palette.Rgb.AsSpan(screen[i] * 3, 3).CopyTo(rgb.AsSpan(i * 3));
        return rgb;
    }
}
