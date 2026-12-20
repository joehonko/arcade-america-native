using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Engine;

/// <summary>A picture a sprite can show, decoded when it is first needed. Texts are pictures too, and change when their text does.</summary>
public sealed class SpritePicture(int id, Func<(Bitmap8 Bitmap, int HotspotX, int HotspotY)> load)
{
    /// <summary>The number of the bitmap in the game file, which is written in the bitmap itself. A text has none.</summary>
    public int Id => id;
    /// <summary>The resource the sprite names: a bitmap, a placed bitmap or a text.</summary>
    public int Part { get; init; }
    /// <summary>For a text: what it says and how it looks. The way it is shown may be changed for readers; the game goes by the bitmap.</summary>
    internal ITextPicture? Text { get; init; }
    (Bitmap8 Bitmap, int HotspotX, int HotspotY)? _loaded;
    (Bitmap8 Bitmap, int HotspotX, int HotspotY) Loaded => _loaded ??= load();

    public Bitmap8 Bitmap => Loaded.Bitmap;
    public int HotspotX => Loaded.HotspotX;
    public int HotspotY => Loaded.HotspotY;
    /// <summary>Makes the picture be loaded, or drawn, again.</summary>
    public void Renew() => _loaded = null;
}

/// <summary>A text as the scripts ask for it, see <see cref="ITextRenderer"/>.</summary>
public sealed record TextLook(string Font, int Size, string Text, byte Colour, int MaxWidth, int MaxHeight, int Flags);

interface ITextPicture { TextLook Look { get; } }

/// <summary>A rectangle in script coordinates. Right and bottom are one past the last pixel.</summary>
public readonly record struct Box(int Left, int Top, int Right, int Bottom)
{
    public Box Intersect(Box o) => new(Math.Max(Left, o.Left), Math.Max(Top, o.Top), Math.Min(Right, o.Right), Math.Min(Bottom, o.Bottom));
    public bool IsEmpty => Left >= Right || Top >= Bottom;
    public bool Contains(int x, int y) => Left <= x && x < Right && Top <= y && y < Bottom;
    public Box Union(Box o) => new(Math.Min(Left, o.Left), Math.Min(Top, o.Top), Math.Max(Right, o.Right), Math.Max(Bottom, o.Bottom));
    internal Box Sync(Vm.StateArchive a) => new(a.Sync(Left), a.Sync(Top), a.Sync(Right), a.Sync(Bottom));
    public Box Moved(int dx, int dy) => new(Left + dx, Top + dy, Right + dx, Bottom + dy);
}

/// <summary>One sprite with the state the original's sprite library keeps for it (offsets: the record in ARCSPR02.DLL).</summary>
public sealed class Sprite(int id, int depth, IReadOnlyList<SpritePicture> frames)
{
    public int Id { get; } = id;                        // +42
    public int Depth { get; set; } = depth;             // +3C
    public IReadOnlyList<SpritePicture> Frames { get; } = frames; // +34, +46

    public int X { get; set; }                          // +0
    public int Y { get; set; }                          // +2
    public bool MirrorX { get; set; }                   // +3E
    public bool MirrorY { get; set; }                   // +3F
    /// <summary>Position and mirroring that wait until <see cref="Drawn"/> is switched on again.</summary>
    internal (int X, int Y, bool MirrorX, bool MirrorY) Waiting; // +4, +6, +40
    public Box Box { get; internal set; }               // +8

    /// <summary>The single picture, and the pictures shown together, which win when there are any.</summary>
    public SpritePicture? Picture { get; internal set; } = frames.Count > 0 ? frames[0] : null; // +2C
    internal List<(SpritePicture Picture, Box Box)> Together { get; } = []; // +32, +52

    public bool Shown { get; internal set; }            // +54
    /// <summary>Path step 0xE switches this off: the sprite then keeps its state but is not drawn or moved.</summary>
    public bool Drawn { get; internal set; } = true;    // +5C
    internal bool Active { get; set; }                  // +62
    internal bool Paused { get; set; }                  // +63
    internal uint PausedAt;                             // +28

    // Frames: first, last, the next one to show, the one shown now
    internal int First, Last, NextFrame, ShownFrame;    // +4E, +50, +4C, +4A
    internal bool Forward = true;                       // +59
    internal bool Animates;                             // +5B
    internal bool FrameDue;                             // +57
    internal bool Moved;                                // +55

    internal uint NextMoveTime, NextFrameTime, MoveInterval, FrameInterval; // +18, +1C, +20, +24
    /// <summary>Count from the time a step was due instead of the time it ran.</summary>
    internal bool KeepsTime;                            // +5F
    /// <summary>Path loops end at their next turn.</summary>
    public bool EndLoops { get; set; }                  // +61

    internal byte[] Path = [];                          // +36, +3A: a copy, since steps count inside themselves
    internal int Step = -1;                             // +38; -1 = no step
    /// <summary>Set while the sprite's own path runs a script. A script that starts another path clears it.</summary>
    internal bool InPathScript, ResumesAfterScript;     // +60, +5A
    public bool HasPath => Path.Length > 0;

    // From the resource
    public ushort ClickScript { get; set; }
    public bool ClickDisabled { get; set; }
    public bool HitsWholeBox { get; init; }             // +65
    public bool HitsWhenHidden { get; init; }           // +64

    /// <summary>The pictures to draw, in place.</summary>
    public IEnumerable<DrawItem> Items()
    {
        if (!Shown || !Drawn) yield break;
        if (Together.Count > 0) foreach (var (picture, box) in Together) yield return new DrawItem(picture.Bitmap, box.Left, box.Top, MirrorX, MirrorY) { Sprite = Id, Text = picture.Text?.Look };
        else if (Picture != null) yield return new DrawItem(Picture.Bitmap, Box.Left, Box.Top, MirrorX, MirrorY) { Sprite = Id, Text = Picture.Text?.Look };
    }

    internal Box Place(SpritePicture p)
    {
        var d = DrawItem.Place(p.Bitmap, p.HotspotX, p.HotspotY, X, Y, MirrorX, MirrorY);
        return new Box(d.Left, d.Top, d.Left + p.Bitmap.Width, d.Top + p.Bitmap.Height);
    }

    /// <summary>Works out where the pictures are after something about them changed (spr 64EE, B28).</summary>
    internal void Sync(Vm.StateArchive a, Func<SpritePicture?, SpritePicture?> picture)
    {
        Depth = a.Sync(Depth);
        (X, Y, MirrorX, MirrorY) = (a.Sync(X), a.Sync(Y), a.Sync(MirrorX), a.Sync(MirrorY));
        Waiting = (a.Sync(Waiting.X), a.Sync(Waiting.Y), a.Sync(Waiting.MirrorX), a.Sync(Waiting.MirrorY));
        Box = Box.Sync(a);
        Picture = picture(Picture);
        a.SyncList(Together, t => (picture(t.Picture)!, t.Box.Sync(a)), () => default);
        (Shown, Drawn, Active, Paused) = (a.Sync(Shown), a.Sync(Drawn), a.Sync(Active), a.Sync(Paused));
        a.Sync(ref PausedAt);
        a.Sync(ref First); a.Sync(ref Last); a.Sync(ref NextFrame); a.Sync(ref ShownFrame);
        a.Sync(ref Forward); a.Sync(ref Animates); a.Sync(ref FrameDue); a.Sync(ref Moved);
        a.Sync(ref NextMoveTime); a.Sync(ref NextFrameTime); a.Sync(ref MoveInterval); a.Sync(ref FrameInterval);
        a.Sync(ref KeepsTime);
        EndLoops = a.Sync(EndLoops);
        a.Sync(ref Path); a.Sync(ref Step);
        a.Sync(ref InPathScript); a.Sync(ref ResumesAfterScript);
        (ClickScript, ClickDisabled) = (a.Sync(ClickScript), a.Sync(ClickDisabled));
    }

    internal void UpdateBox()
    {
        if (!Drawn) return;
        if (Together.Count > 0)
        {
            for (int i = 0; i < Together.Count; i++) Together[i] = (Together[i].Picture, Place(Together[i].Picture));
            Box = Together.Select(t => t.Box).Aggregate((a, b) => a.Union(b));
        }
        else if (Picture != null) Box = Place(Picture);
    }

    /// <summary>True when the point is on the sprite: on a pixel that is not transparent, or anywhere in its box if it is set so.</summary>
    public bool IsHit(int x, int y)
    {
        if (!Shown && !HitsWhenHidden || !Box.Contains(x, y)) return false;
        if (HitsWholeBox) return true;
        if (Together.Count > 0) return Together.Any(t => t.Box.Contains(x, y) && HasPixel(t.Picture.Bitmap, x - t.Box.Left, y - t.Box.Top));
        return Picture != null && HasPixel(Picture.Bitmap, x - Box.Left, y - Box.Top);
    }

    /// <summary>The pictures shown now, with their places.</summary>
    IEnumerable<(SpritePicture Picture, Box Box)> Parts() => Together.Count > 0 ? Together : Picture != null ? [(Picture, Box)] : [];

    /// <summary>What the sprite shows now: several pictures at once, a single one, or nothing (spr 695A). A placed bitmap goes by its own number, not by that of the bitmap (exe 5DDC writes it into its copy of the head). The scripts count on that.</summary>
    public IEnumerable<int> PictureIds() => Parts().Select(p => p.Picture.Text == null ? p.Picture.Part : 0);

    /// <summary>True when a visible pixel of one sprite lies on a visible pixel of the other (spr 9B6, 84C, 918, 234B).</summary>
    public static bool Touch(Sprite a, Sprite b, bool aEvenHidden, bool bEvenHidden, bool sameDepthOnly)
    {
        if (sameDepthOnly && a.Depth != b.Depth || !a.Shown && !aEvenHidden || !b.Shown && !bEvenHidden || a.Box.Intersect(b.Box).IsEmpty) return false;
        foreach (var p in a.Parts())
            foreach (var q in b.Parts())
                if (PixelsMeet(a, p, b, q)) return true;
        return false;
    }

    static bool PixelsMeet(Sprite a, (SpritePicture Picture, Box Box) p, Sprite b, (SpritePicture Picture, Box Box) q)
    {
        var both = p.Box.Intersect(q.Box);
        if (both.IsEmpty) return false;
        (Bitmap8 pb, Bitmap8 qb) = (p.Picture.Bitmap, q.Picture.Bitmap);
        for (int y = both.Top; y < both.Bottom; y++)
            for (int x = both.Left; x < both.Right; x++)
                if (a.HasPixel(pb, x - p.Box.Left, y - p.Box.Top) && b.HasPixel(qb, x - q.Box.Left, y - q.Box.Top)) return true;
        return false;
    }

    bool HasPixel(Bitmap8 b, int x, int y) => b.Pixels[(MirrorY ? b.Height - 1 - y : y) * b.Width + (MirrorX ? b.Width - 1 - x : x)] != 0;
}
