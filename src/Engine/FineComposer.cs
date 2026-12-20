using System.Runtime.CompilerServices;
using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Engine;

/// <summary>
/// The fine picture: composes a frame in true colours with twice the original's width and height, for HD art and smooth movement. Where
/// there is no HD picture each of the game's pixels becomes four. Without any HD picture and without movement the result is exactly the
/// reference picture, enlarged. Like the reference it is made without the graphics card, so that tests see what the player sees; the
/// graphics card then holds one picture, however many there are.
/// </summary>
public sealed class FineComposer
{
    public const int Scale = 2, Width = ReferenceComposer.Width * Scale, Height = ReferenceComposer.Height * Scale;
    const uint Opaque = 0xFF000000;
    const int Bands = 24;

    readonly uint[] _ground = new uint[Width * Height];
    readonly uint[] _colours = new uint[256];
    // What is in _ground
    Ground? _groundOf;
    GamePalette? _groundPalette;
    IFinePictures? _groundPictures;
    int _groundVersion = -1;
    byte _groundColour;
    bool _hasGround;

    /// <summary>Set it to another number when the source of the pictures has new ones.</summary>
    public int Version { get; set; }

    /// <summary>One sprite's picture in place. Left and top are pixels of the fine picture.</summary>
    readonly record struct Piece(DrawItem Item, FinePicture? Fine, int Left, int Top)
    {
        public int Right => Left + Item.Picture.Width * Scale;
        public int Bottom => Top + Item.Picture.Height * Scale;
        public bool IsNear(in Piece o) => Left - Scale < o.Right && o.Left - Scale < Right && Top - Scale < o.Bottom && o.Top - Scale < Bottom;
    }

    /// <param name="pictures">Null: only the game's own pictures.</param>
    /// <param name="screen">Width x Height pixels: red in the lowest byte, then green and blue; the highest is 255.</param>
    public void Compose(FrameView frame, IFinePictures? pictures, uint[] screen)
    {
        var palette = frame.FullPalette;
        for (int c = 0; c < 256; c++) _colours[c] = Opaque | (uint)palette.Rgb[3 * c + 2] << 16 | (uint)palette.Rgb[3 * c + 1] << 8 | palette.Rgb[3 * c];
        pictures?.Prepare(frame);
        DrawGround(frame, pictures);
        InBands(band => Array.Copy(_ground, band.Top * Width, screen, band.Top * Width, (band.Bottom - band.Top) * Width));
        var visible = new Box(0, 0, Width, Height);
        if (frame.Clip is { } c0) visible = visible.Intersect(OnScreen(c0));
        DrawSprites(screen, frame.Items, pictures, palette, visible);
        if (frame.Brightness.Part != frame.Brightness.Whole) Dim(screen, frame.Brightness.Part, frame.Brightness.Whole);
    }

    static Box OnScreen(Box b) => new((b.Left + ReferenceComposer.OriginX) * Scale, (b.Top + ReferenceComposer.OriginY) * Scale, (b.Right + ReferenceComposer.OriginX) * Scale, (b.Bottom + ReferenceComposer.OriginY) * Scale);

    // ---- The background with everything that was stamped into it ----

    /// <summary>It is kept from one frame to the next. New stamps are added to it, as the game does.</summary>
    void DrawGround(FrameView frame, IFinePictures? pictures)
    {
        // A frame that was put together by hand has a background only
        var ground = frame.Ground ?? (frame.Background is { } b ? new Ground(b) : null);
        bool same = _hasGround && ReferenceEquals(frame.FullPalette, _groundPalette) && ReferenceEquals(pictures, _groundPictures) && Version == _groundVersion && frame.Colour == _groundColour;
        Stamped? before = null;
        if (same && ReferenceEquals(ground?.Picture, _groundOf?.Picture))
        {
            if (ground == null || ReferenceEquals(ground.Last, _groundOf!.Last)) return;
            for (var s = ground.Last; s != null && before == null; s = s.Before) if (ReferenceEquals(s, _groundOf.Last)) before = s;
        }
        var screen = new Box(0, 0, Width, Height);
        if (ground == null) Array.Fill(_ground, _colours[frame.Colour]);
        else
        {
            var p = ground.Picture;
            int left = (ReferenceComposer.Width - p.Width) / 2, top = (ReferenceComposer.Height - p.Height) / 2;
            var area = screen.Intersect(new Box(left * Scale, top * Scale, (left + p.Width) * Scale, (top + p.Height) * Scale));
            if (before == null)
            {
                Array.Fill(_ground, _colours[frame.Colour]);
                if (pictures?.Background(p, frame.FullPalette) is { } fine)
                    for (int y = area.Top; y < area.Bottom; y++) Array.Copy(fine.Pixels, (y - top * Scale) * fine.Width + area.Left - left * Scale, _ground, y * Width + area.Left, area.Right - area.Left);
                else
                    for (int y = area.Top; y < area.Bottom; y++)
                        for (int x = area.Left; x < area.Right; x++) _ground[y * Width + x] = _colours[p.Pixels[(y / Scale - top) * p.Width + x / Scale - left]];
            }
            DrawSprites(_ground, ground.StampsAfter(before), pictures, frame.FullPalette, area);
        }
        (_groundOf, _groundPalette, _groundPictures, _groundVersion, _groundColour, _hasGround) = (ground, frame.FullPalette, pictures, Version, frame.Colour, true);
    }

    // ---- Sprites ----

    void DrawSprites(uint[] screen, IReadOnlyList<DrawItem> items, IFinePictures? pictures, GamePalette palette, Box visible)
    {
        if (visible.IsEmpty) return;
        var pieces = new Piece[items.Count];
        for (int i = 0; i < pieces.Length; i++)
        {
            var d = items[i];
            var fine = d.Text != null ? pictures?.Text(d, palette) : pictures?.Sprite(d.LighterThan ?? d.Picture, palette);
            pieces[i] = new Piece(d, fine, (d.Left + ReferenceComposer.OriginX) * Scale + Whole(d.ShiftX), (d.Top + ReferenceComposer.OriginY) * Scale + Whole(d.ShiftY));
        }
        // Where an edge of one picture lies on that of another, as between a body and its mouth, see Closed
        var near = new List<int>?[pieces.Length];
        for (int i = 0; i < pieces.Length; i++)
            for (int j = i + 1; j < pieces.Length; j++)
                if ((pieces[i].Fine != null || pieces[j].Fine != null) && pieces[i].IsNear(pieces[j])) { (near[i] ??= []).Add(j); (near[j] ??= []).Add(i); }
        // The picture is made in bands, which do not depend on each other
        InBands(band =>
        {
            var part = visible.Intersect(band);
            for (int i = 0; i < pieces.Length; i++)
                if (pieces[i].Fine is { } fine) DrawFine(screen, pieces, i, fine, part, near[i]); else DrawDoubled(screen, pieces[i], part);
        });
    }

    static void InBands(Action<Box> draw) => Parallel.For(0, Bands, b => draw(new Box(0, b * Height / Bands, Width, (b + 1) * Height / Bands)));

    /// <summary>The nearest pixel of the fine picture, which is half a pixel of the game.</summary>
    static int Whole(double shift) => (int)Math.Round(shift * Scale, MidpointRounding.AwayFromZero);

    static Box Inside(in Piece p, Box visible) => visible.Intersect(new Box(p.Left, p.Top, p.Right, p.Bottom));

    [MethodImpl(MethodImplOptions.AggressiveInlining)] static int RowOf(DrawItem d, int y) => (d.MirrorY ? d.Picture.Height - 1 - y : y) * d.Picture.Width;
    [MethodImpl(MethodImplOptions.AggressiveInlining)] static int ColumnOf(DrawItem d, int x) => d.MirrorX ? d.Picture.Width - 1 - x : x;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    void DrawDoubled(uint[] screen, in Piece piece, Box visible)
    {
        var d = piece.Item;
        var box = Inside(piece, visible);
        for (int y = box.Top; y < box.Bottom; y++)
        {
            int row = RowOf(d, (y - piece.Top) / Scale), at = y * Width + box.Left;
            for (int x = box.Left; x < box.Right; x++, at++)
                if (d.Picture.Pixels[row + ColumnOf(d, (x - piece.Left) / Scale)] is not 0 and var c) screen[at] = _colours[c];
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static void DrawFine(uint[] screen, Piece[] pieces, int index, FinePicture fine, Box visible, List<int>? near)
    {
        ref readonly var piece = ref pieces[index];
        var d = piece.Item;
        var box = Inside(piece, visible);
        bool lighter = d.LighterThan != null;
        int step = d.MirrorX ? -1 : 1, first = d.MirrorX ? fine.Width - 1 - (box.Left - piece.Left) : box.Left - piece.Left;
        for (int y = box.Top; y < box.Bottom; y++)
        {
            int fy = y - piece.Top, from = (d.MirrorY ? fine.Height - 1 - fy : fy) * fine.Width + first, at = y * Width + box.Left;
            int row = RowOf(d, fy / Scale);
            for (int x = box.Left; x < box.Right; x++, at++, from += step)
            {
                uint c = fine.Pixels[from], a = c >> 24;
                if (a < 255 && near != null && d.Picture.Pixels[row + ColumnOf(d, (x - piece.Left) / Scale)] != 0 && Closed(pieces, index, near, x, y)) a = 255;
                if (a == 0) continue;
                if (lighter) c = Lighter(c);
                screen[at] = a == 255 ? c | Opaque : Mix(screen[at], c, a);
            }
        }
    }

    /// <summary>
    /// An HD picture has soft edges. Where two pieces of a figure meet without lying on each other, both would be half see-through there and
    /// the background would show as a fine line. So an edge is closed where the game's own picture has a visible pixel of this piece, no
    /// other piece lies behind or in front of it, and the next pixel outside belongs to another piece. Edges against the background stay soft.
    /// </summary>
    static bool Closed(Piece[] pieces, int index, List<int> near, int x, int y)
    {
        foreach (int o in near) if (Has(pieces[o], x, y)) return false;
        foreach (int o in near)
        {
            ref readonly var other = ref pieces[o];
            if (x < other.Left - Scale || y < other.Top - Scale || x >= other.Right + Scale || y >= other.Bottom + Scale) continue;
            for (int v = -Scale; v <= Scale; v += Scale)
                for (int u = -Scale; u <= Scale; u += Scale)
                    if (Has(other, x + u, y + v) && !Has(pieces[index], x + u, y + v)) return true;
        }
        return false;
    }

    /// <summary>True when the game's own picture is visible at a place of the fine one.</summary>
    static bool Has(in Piece piece, int x, int y)
    {
        var d = piece.Item;
        return x >= piece.Left && y >= piece.Top && x < piece.Right && y < piece.Bottom && d.Picture.Pixels[RowOf(d, (y - piece.Top) / Scale) + ColumnOf(d, (x - piece.Left) / Scale)] != 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static uint Mix(uint under, uint over, uint cover)
    {
        // Two channels at once; 256 steps instead of 255, so that full cover is the colour itself
        uint a = cover + (cover >> 7), rest = 256 - a;
        uint rb = ((under & 0xFF00FF) * rest + (over & 0xFF00FF) * a + 0x800080 >> 8) & 0xFF00FF;
        uint g = ((under & 0x00FF00) * rest + (over & 0x00FF00) * a + 0x008000 >> 8) & 0x00FF00;
        return Opaque | rb | g;
    }

    static uint Lighter(uint c)
    {
        static uint One(uint v) => (uint)PictureColour.Lighter((int)v);
        return c & Opaque | One(c >> 16 & 255) << 16 | One(c >> 8 & 255) << 8 | One(c & 255);
    }

    /// <summary>The game fades by its palette; here every colour gets the same part of its brightness, rounded the same way.</summary>
    static void Dim(uint[] screen, int part, int whole)
    {
        var to = new uint[256];
        for (int v = 0; v < to.Length; v++) to[v] = (byte)((v * part + whole / 2) / whole);
        InBands(band => { for (int i = band.Top * Width; i < band.Bottom * Width; i++) { uint c = screen[i]; screen[i] = Opaque | to[c >> 16 & 255] << 16 | to[c >> 8 & 255] << 8 | to[c & 255]; } });
    }
}

public static class PictureColour
{
    /// <summary>One channel of a colour that is shown lighter, as under the mouse.</summary>
    public static int Lighter(int v) => v + (255 - v) * 2 / 5;
}
