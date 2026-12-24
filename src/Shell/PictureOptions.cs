using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Shell;

/// <summary>
/// The options for readable text and for the colour under the mouse. They change only the picture that is about to be shown: the game
/// goes on with its own texts and their own places, so nothing here can change how it plays.
/// <para>A text grows only as far as there is room: inside the screen, inside the window of the game it stands in, and without touching
/// another text. Texts of one font and size grow alike, so that a menu stays even.</para>
/// </summary>
public sealed class PictureOptions(EngineOptions options, ITextRenderer renderer)
{
    const string PlainFont = "Tahoma";
    /// <summary>Its letters are smaller than the game's at the same size.</summary>
    const int PlainPercent = 115;
    const int FlagCentre = 1, FlagRight = 2, FlagMiddle = 4, FlagBottom = 8, Step = 5, LeastPlain = 60, MostKept = 600;

    sealed record Drawn(Bitmap8 Picture, Box Ink);
    /// <summary>Texts on one line close to each other, like the parts of the clock, which keep their distances in proportion.</summary>
    sealed record Line(List<int> Members);

    readonly Dictionary<TextLook, Drawn> _drawn = [];

    public FrameView Apply(Moment moment)
    {
        var view = moment.View;
        if (!options.ChangesPictures) return view;
        var items = view.Items.ToArray();
        if (options.TextSize != 100 || options.TextFont != TextFont.Original) Enlarge(view, items, moment.IsPlaying);
        if (options.HoverColour && !moment.IsPlaying && moment.PointedAt is { } target) LightUp(items, target, view.Palette);
        if (options.TextOutline) Outline(view, items);
        return view with { Items = items };
    }

    // ---- What a text stands on ----

    /// <summary>The colour at a place without the texts.</summary>
    static byte Under(FrameView view, int x, int y)
    {
        for (int i = view.Items.Count - 1; i >= 0; i--)
        {
            var d = view.Items[i];
            int px = x - d.Left, py = y - d.Top;
            if (d.Text == null && px >= 0 && py >= 0 && px < d.Picture.Width && py < d.Picture.Height && d.ColourAt(px, py) is not 0 and var c) return c;
        }
        if (view.Background is not { } b) return view.Colour;
        int bx = x + ReferenceComposer.OriginX - (ReferenceComposer.Width - b.Width) / 2, by = y + ReferenceComposer.OriginY - (ReferenceComposer.Height - b.Height) / 2;
        return bx >= 0 && by >= 0 && bx < b.Width && by < b.Height ? b.Pixels[by * b.Width + bx] : view.Colour;
    }

    /// <summary>The colour that fills nearly all of a rectangle, or null.</summary>
    static byte? Plain(FrameView view, Box box)
    {
        const double NearlyAll = 0.9;
        var count = new int[256];
        int all = 0;
        for (int y = box.Top; y < box.Bottom; y += 2) for (int x = box.Left; x < box.Right; x += 2) { count[Under(view, x, y)]++; all++; }
        int most = Array.IndexOf(count, count.Max());
        return count[most] >= NearlyAll * all ? (byte)most : null;
    }

    /// <summary>A light surface of one colour, like a painted sign: a text on it has to stay on it.</summary>
    byte? SignUnder(FrameView view, TextLook text, Box box)
    {
        const int Light = 150;
        if (!ReferenceEquals(_signsOf, view.Background)) { _signs.Clear(); _signsOf = view.Background; }
        if (_signs.TryGetValue((text.Text, box), out var known)) return known;
        return _signs[(text.Text, box)] = Plain(view, box) is { } c && Brightness(view.Palette, c) >= Light ? c : null;
    }
    readonly Dictionary<(string, Box), byte?> _signs = [];
    Bitmap8? _signsOf;

    // ---- Size and font ----

    void Enlarge(FrameView view, DrawItem[] items, bool playing)
    {
        var texts = Enumerable.Range(0, items.Length).Where(i => items[i].Text is { } t && !string.IsNullOrWhiteSpace(t.Text) && !IsCovered(items, i)).ToList();
        if (texts.Count == 0) return;
        var before = texts.ToDictionary(i => i, i => Resized(items[i], 100, items[i].Text!.Font).Ink);
        var room = texts.ToDictionary(i => i, i => RoomOf(items, i, before[i], playing));
        var now = texts.ToDictionary(i => i, i => items[i]);
        var signs = playing ? [] : texts.ToDictionary(i => i, i => SignUnder(view, items[i].Text!, before[i]));
        // In play the panel's pictures stand still at the top of the screen. Everything below may move and must not push texts about
        const int PanelBottom = -235;
        var icons = !playing ? [] : items.Where(d => d.Text == null && d.Top + d.Picture.Height <= PanelBottom).Select(d => new Box(d.Left, d.Top, d.Left + d.Picture.Width, d.Top + d.Picture.Height)).ToList();
        bool OffIcons(int i, Box ink) => !icons.Any(p => Touch(p, ink) && !Touch(p, before[i]));
        bool OnSign(int i, Box ink) => !signs.TryGetValue(i, out var sign) || sign == null || Plain(view, ink) == sign;
        foreach (var kind in texts.GroupBy(i => (items[i].Text!.Font, items[i].Text!.Size)).OrderByDescending(g => Math.Abs(g.Key.Size)))
        {
            var lines = playing ? Lines(items, before, [.. kind]) : [.. kind.Select(i => new Line([i]))];
            string font = options.TextFont == TextFont.Plain ? PlainFont : kind.Key.Font;
            int least = options.TextFont == TextFont.Plain ? LeastPlain : 100;
            for (int percent = options.TextFont == TextFont.Plain ? options.TextSize * PlainPercent / 100 : options.TextSize; ; percent -= Step)
            {
                var tried = new Dictionary<int, (DrawItem Item, Box Ink)>();
                foreach (var line in lines)
                {
                    foreach (int i in line.Members) tried[i] = Resized(items[i], percent, font);
                    if (line.Members.Count > 1) SetLine(line, tried, before, percent);
                }
                if (percent <= least || Fits(tried, now, before, room, lines) && tried.All(t => OnSign(t.Key, t.Value.Ink) && OffIcons(t.Key, t.Value.Ink)))
                {
                    foreach (var (i, t) in tried) now[i] = t.Item;
                    break;
                }
            }
        }
        foreach (int i in texts) items[i] = now[i];
    }

    /// <summary>Something drawn later hides the text, as a window of the game hides the menu behind it.</summary>
    static bool IsCovered(DrawItem[] items, int text)
    {
        var ink = Ink(items[text]);
        (int X, int Y)[] places = [(ink.Left, ink.Top), (ink.Right - 1, ink.Top), (ink.Left, ink.Bottom - 1), (ink.Right - 1, ink.Bottom - 1), ((ink.Left + ink.Right) / 2, (ink.Top + ink.Bottom) / 2)];
        return places.All(p => Enumerable.Range(text + 1, items.Length - text - 1).Any(i =>
        {
            var d = items[i];
            return d.Text == null && p.X >= d.Left && p.Y >= d.Top && p.X < d.Left + d.Picture.Width && p.Y < d.Top + d.Picture.Height && d.ColourAt(p.X - d.Left, p.Y - d.Top) != 0;
        }));
    }

    static List<Line> Lines(DrawItem[] items, Dictionary<int, Box> ink, List<int> texts)
    {
        var lines = new List<Line>();
        foreach (int i in texts.OrderBy(i => ink[i].Left))
        {
            var d = items[i];
            int near = Math.Abs(d.Text!.Size) / 2;
            int at = lines.FindIndex(l => Math.Abs(items[l.Members[^1]].Top - d.Top) <= 2 && ink[i].Left - ink[l.Members[^1]].Right < near);
            if (at < 0) lines.Add(new Line([i])); else lines[at].Members.Add(i);
        }
        return lines;
    }

    /// <summary>Puts the parts of a line next to each other again, with their gaps in proportion and the middle of the line where it was.</summary>
    static void SetLine(Line line, Dictionary<int, (DrawItem Item, Box Ink)> tried, Dictionary<int, Box> before, int percent)
    {
        var m = line.Members;
        double Gap(int k) => k == 0 ? 0 : (before[m[k]].Left - before[m[k - 1]].Right) * percent / 100.0;
        double width = Enumerable.Range(0, m.Count).Sum(k => Gap(k) + tried[m[k]].Ink.Right - tried[m[k]].Ink.Left);
        double at = (before[m[0]].Left + before[m[^1]].Right - width) / 2;
        for (int k = 0; k < m.Count; k++)
        {
            var (item, ink) = tried[m[k]];
            at += Gap(k);
            int by = (int)Math.Round(at) - ink.Left;
            tried[m[k]] = (item with { Left = item.Left + by }, ink with { Left = ink.Left + by, Right = ink.Right + by });
            at += ink.Right - ink.Left;
        }
    }

    /// <summary>The point of a text that stays where it is: at its left, right or middle, as the scripts have aligned it.</summary>
    static (double X, double Y) Anchor(DrawItem d)
    {
        int flags = d.Text!.Flags;
        return (d.Left + ((flags & FlagRight) != 0 ? d.Picture.Width : (flags & FlagCentre) != 0 ? d.Picture.Width / 2.0 : 0),
                d.Top + ((flags & FlagBottom) != 0 ? d.Picture.Height : (flags & FlagMiddle) != 0 ? d.Picture.Height / 2.0 : 0));
    }

    (DrawItem Item, Box Ink) Resized(DrawItem d, int percent, string font)
    {
        double by = percent / 100.0;
        var look = d.Text!;
        var changed = look with
        {
            Font = font, Size = (int)Math.Round(look.Size * by),
            MaxWidth = (int)Math.Ceiling(look.MaxWidth * by), MaxHeight = (int)Math.Ceiling(look.MaxHeight * by),
        };
        var drawn = Draw(changed);
        var (x, y) = Anchor(d);

        DrawItem Place(Bitmap8 p) => d with
        {
            Picture = p, Text = changed,
            Left = (int)Math.Round(x - ((look.Flags & FlagRight) != 0 ? p.Width : (look.Flags & FlagCentre) != 0 ? p.Width / 2.0 : 0)),
            Top = (int)Math.Round(y - ((look.Flags & FlagBottom) != 0 ? p.Height : (look.Flags & FlagMiddle) != 0 ? p.Height / 2.0 : 0)),
        };
        // Measured with the widest figures, so that a running clock does not change its size all the time
        string wide = new([.. look.Text.Select(c => char.IsAsciiDigit(c) ? '0' : c)]);
        var measured = wide == look.Text ? drawn : Draw(changed with { Text = wide });
        return (Place(drawn.Picture), At(Place(measured.Picture), measured.Ink));
    }

    Drawn Draw(TextLook look)
    {
        if (_drawn.TryGetValue(look, out var d)) return d;
        if (_drawn.Count > MostKept) _drawn.Clear();
        var p = renderer.Draw(look.Font, look.Size, look.Text, look.Colour, look.MaxWidth, look.MaxHeight, look.Flags);
        return _drawn[look] = new Drawn(p, InkOf(p));
    }

    static Box InkOf(Bitmap8 p)
    {
        int left = p.Width, top = p.Height, right = 0, bottom = 0;
        for (int i = 0; i < p.Pixels.Length; i++)
            if (p.Pixels[i] != 0) { int x = i % p.Width, y = i / p.Width; (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x + 1), Math.Max(bottom, y + 1)); }
        return right == 0 ? new Box(0, 0, 0, 0) : new Box(left, top, right, bottom);
    }

    static Box At(DrawItem d, Box ink) => new(d.Left + ink.Left, d.Top + ink.Top, d.Left + ink.Right, d.Top + ink.Bottom);
    static Box Ink(DrawItem d) => At(d, InkOf(d.Picture));

    /// <summary>
    /// What a text must not leave: the screen, and outside of play the smallest picture it stands on. In play figures pass behind the
    /// panel's texts; they are no frame, but the windows of the game that open over a location are (M8).
    /// </summary>
    static Box RoomOf(DrawItem[] items, int text, Box ink, bool playing)
    {
        const int Edge = 2, Side = 6;
        var screen = new Box(-ReferenceComposer.OriginX + Edge, -ReferenceComposer.OriginY + Edge, ReferenceComposer.Width - ReferenceComposer.OriginX - Edge, ReferenceComposer.Height - ReferenceComposer.OriginY - Edge);
        Box? best = null;
        for (int i = 0; i < text; i++)
        {
            if (items[i].Text != null) continue;
            var d = items[i];
            if (playing && !IsWindow(d.Picture)) continue;
            var box = new Box(d.Left, d.Top, d.Left + d.Picture.Width, d.Top + d.Picture.Height);
            if (Inside(ink, box) && (best is not { } b || Area(box) < Area(b))) best = box;
        }
        if (best is not { } found || !Inside(found, screen)) return screen;
        // A little away from the border, except where the text is nearer to it already
        return new Box(Math.Min(ink.Left, found.Left + Side), Math.Min(ink.Top, found.Top + Edge), Math.Max(ink.Right, found.Right - Side), Math.Max(ink.Bottom, found.Bottom - Edge));
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Bitmap8, object> s_windows = [];
    /// <summary>Large and without holes. Figures are neither.</summary>
    static bool IsWindow(Bitmap8 p) => p.Width > 200 && p.Height > 200 && (bool)s_windows.GetValue(p, p => (object)(p.Pixels.Count(c => c == 0) < p.Pixels.Length / 20));

    static int Area(Box b) => (b.Right - b.Left) * (b.Bottom - b.Top);
    static bool Inside(Box a, Box b) => a.Left >= b.Left && a.Top >= b.Top && a.Right <= b.Right && a.Bottom <= b.Bottom;
    static bool Touch(Box a, Box b) => a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

    static bool Fits(Dictionary<int, (DrawItem Item, Box Ink)> tried, Dictionary<int, DrawItem> now, Dictionary<int, Box> before, Dictionary<int, Box> room, List<Line> lines)
    {
        foreach (var (i, t) in tried)
        {
            // A text that already stands over the edge, as a score at the side of the screen, goes no further
            var (r, b) = (room[i], before[i]);
            if (!Inside(t.Ink, new Box(Math.Min(r.Left, b.Left), Math.Min(r.Top, b.Top), Math.Max(r.Right, b.Right), Math.Max(r.Bottom, b.Bottom)))) return false;
            var wide = new Box(t.Ink.Left - 6, t.Ink.Top - 1, t.Ink.Right + 6, t.Ink.Bottom + 1); // a little air between texts
            foreach (var (j, other) in now)
            {
                if (j == i || Touch(before[i], before[j]) || lines.Any(l => l.Members.Contains(i) && l.Members.Contains(j))) continue;
                if (Touch(wide, tried.TryGetValue(j, out var o) ? o.Ink : Ink(other))) return false;
            }
        }
        return true;
    }

    // ---- Colours ----

    static int Brightness(GamePalette p, int c) => (p.Rgb[3 * c] * 3 + p.Rgb[3 * c + 1] * 6 + p.Rgb[3 * c + 2]) / 10;

    /// <summary>The palette's nearest colour. Entry 0 is see-through in pictures and never an answer.</summary>
    static byte Nearest(GamePalette p, int r, int g, int b, int not = 0)
    {
        int best = 1, least = int.MaxValue;
        for (int i = 1; i < 256; i++)
        {
            int dr = p.Rgb[3 * i] - r, dg = p.Rgb[3 * i + 1] - g, db = p.Rgb[3 * i + 2] - b, far = dr * dr + dg * dg + db * db;
            if (far < least && i != not) (best, least) = (i, far);
        }
        return (byte)best;
    }

    static Bitmap8 Recoloured(Bitmap8 p, Func<byte, byte> colour)
    {
        var map = new byte[256];
        for (int i = 1; i < 256; i++) map[i] = colour((byte)i);
        return new Bitmap8(p.Width, p.Height, p.HotspotX, p.HotspotY, [.. p.Pixels.Select(c => map[c])]);
    }

    /// <summary>Texts get another colour, pictures become lighter. What the mouse points at can be a sprite or a part of the screen with texts in it.</summary>
    static void LightUp(DrawItem[] items, ClickTarget target, GamePalette palette)
    {
        const int Bright = 128, White = 235;
        for (int i = 0; i < items.Length; i++)
        {
            var d = items[i];
            int x = d.Left + d.Picture.Width / 2, y = d.Top + d.Picture.Height / 2;
            bool inside = x >= target.Box.Left && x < target.Box.Right && y >= target.Box.Top && y < target.Box.Bottom;
            if (target.Sprite != 0 ? d.Sprite != target.Sprite : d.Text == null || !inside) continue;
            if (d.Text is { } text)
            {
                int bright = Brightness(palette, text.Colour);
                byte colour = bright >= White ? Nearest(palette, 255, 170, 40) : bright >= Bright ? Nearest(palette, 255, 255, 255, text.Colour) : Nearest(palette, 0, 90, 220, text.Colour);
                items[i] = d with { Picture = Recoloured(d.Picture, _ => colour), Text = text with { Colour = colour } };
            }
            else items[i] = d with { Picture = Recoloured(d.Picture, c => Nearest(palette, PictureColour.Lighter(palette.Rgb[3 * c]), PictureColour.Lighter(palette.Rgb[3 * c + 1]), PictureColour.Lighter(palette.Rgb[3 * c + 2]))), LighterThan = d.Picture };
        }
    }

    void Outline(FrameView view, DrawItem[] items)
    {
        const int Dark = 70;
        var palette = view.Palette;
        byte line = Nearest(palette, 0, 0, 0);
        for (int i = 0; i < items.Length; i++)
        {
            if (items[i].Text is not { } text || Brightness(palette, text.Colour) < Dark || string.IsNullOrWhiteSpace(text.Text)) continue;
            if (SignUnder(view, text, Ink(items[i])) != null) continue; // easy to read as it is, and a black line would only make it heavy
            var p = items[i].Picture;
            int width = p.Width + 2, height = p.Height + 2;
            var pixels = new byte[width * height];
            for (int y = 0; y < p.Height; y++)
                for (int x = 0; x < p.Width; x++)
                    if (p.Pixels[y * p.Width + x] != 0)
                        for (int dy = 0; dy <= 2; dy++) for (int dx = 0; dx <= 2; dx++) pixels[(y + dy) * width + x + dx] = line;
            for (int y = 0; y < p.Height; y++)
                for (int x = 0; x < p.Width; x++)
                    if (p.Pixels[y * p.Width + x] is not 0 and var c) pixels[(y + 1) * width + x + 1] = c;
            items[i] = items[i] with { Picture = new Bitmap8(width, height, 0, 0, pixels), Left = items[i].Left - 1, Top = items[i].Top - 1, Outline = line };
        }
    }
}
