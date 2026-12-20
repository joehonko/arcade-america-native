using System.Runtime.CompilerServices;
using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Engine;

/// <summary>
/// Lets sprites glide from one place to the next instead of jumping. The scripts move the figures in steps: the player 15 pixels every
/// 70 ms, the ghosts 33 every 125 ms. Here each step is spread over the time until the next one, which the sprite itself knows.
/// <para>It only watches the sprites and says how far from their place to draw them. A glide begins in the moment of the step, so nothing
/// begins later than before; the figure reaches its new place when the next step is due instead of at once.</para>
/// </summary>
public sealed class SmoothMovement
{
    /// <summary>A longer step is a change of place and not a movement; the longest real ones in Alcatraz are 70 pixels.</summary>
    public const int LongestStep = 100;
    /// <summary>A step that comes later than this after the one before begins a new movement. No glide takes longer.</summary>
    public const int LongestInterval = 250;
    /// <summary>
    /// Sometimes a script changes the place and the drawing together so that the figure stays where it is: its anchor moves, not the
    /// figure. What can be seen then follows less than this part of the step.
    /// </summary>
    const double LeastFollowed = 0.25;

    readonly record struct Glide(double X, double Y, uint Began, uint Takes)
    {
        public (double X, double Y) At(uint now)
        {
            if (now >= Began + Takes) return default;
            double left = 1 - (now - Began) / (double)Takes;
            return (X * left, Y * left);
        }
    }

    sealed class Track
    {
        public int X, Y;
        public bool Shown;
        public SpritePicture? Picture;
        public int Pictures;
        public Box Box;
        public (double X, double Y) Middle;
        public uint Interval, LastMove, LastTakes;
        public Glide Glide;
    }

    sealed record Centre(double X, double Y, int Pixels);

    readonly Dictionary<Sprite, Track> _tracks = [];
    readonly ConditionalWeakTable<Bitmap8, Centre> _centres = [];
    readonly List<(Track Track, int Dx, int Dy, uint Takes)> _steps = [];
    readonly List<Track> _new = [], _left = [];
    Bitmap8? _room;

    /// <summary>How far from its place a sprite is drawn now.</summary>
    public (double X, double Y) ShiftOf(Sprite s, uint now) => _tracks.TryGetValue(s, out var t) ? t.Glide.At(now) : default;

    /// <summary>Called after each millisecond of the machine's clock.</summary>
    /// <param name="room">The picture behind everything; another one means another room, where nothing glides in from the old one.</param>
    public void Watch(IReadOnlyList<Sprite> sprites, Bitmap8? room, uint now)
    {
        if (!ReferenceEquals(room, _room)) { _room = room; _tracks.Clear(); }
        _steps.Clear(); _new.Clear(); _left.Clear();
        foreach (var s in sprites)
        {
            bool shown = s.Shown && s.Drawn;
            if (!_tracks.TryGetValue(s, out var t)) _tracks[s] = t = new Track();
            if (shown && !t.Shown) { (t.Glide, t.LastMove) = (default, 0); _new.Add(t); Look(t, s); }
            else if (shown && (s.X != t.X || s.Y != t.Y)) Step(t, s, now);
            else if (shown && Changed(t, s)) Look(t, s);
            else if (!shown && t.Shown) _left.Add(t);
            (t.X, t.Y, t.Shown, t.Interval) = (s.X, s.Y, shown, s.MoveInterval);
        }
        // Pieces of one figure make the same step in the same moment. They take the same time, whatever each of them knows about it
        foreach (var (t, dx, dy, takes) in _steps)
        {
            uint together = takes;
            foreach (var other in _steps) if (other.Dx == dx && other.Dy == dy) together = Math.Max(together, other.Takes);
            var (x, y) = t.Glide.At(now);
            (x, y) = (x - dx, y - dy); // from where it is seen now
            t.Glide = Math.Max(Math.Abs(x), Math.Abs(y)) > LongestStep ? default : new Glide(x, y, now, together);
            (t.LastMove, t.LastTakes) = (now, together);
        }
        foreach (var t in _new) Join(t, now);
        foreach (var t in _left) t.Glide = default;
        if (_tracks.Count > sprites.Count)
        {
            var here = sprites.ToHashSet();
            foreach (var s in _tracks.Keys.Where(s => !here.Contains(s)).ToList()) _tracks.Remove(s);
        }
    }

    void Step(Track t, Sprite s, uint now)
    {
        var before = t.Middle;
        Look(t, s);
        int dx = s.X - t.X, dy = s.Y - t.Y;
        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) > LongestStep) { (t.Glide, t.LastMove) = (default, 0); return; }
        double followed = ((t.Middle.X - before.X) * dx + (t.Middle.Y - before.Y) * dy) / (dx * dx + dy * dy);
        if (followed < LeastFollowed) return;
        uint takes = Math.Max(s.MoveInterval, t.Interval);
        if (takes == 0) // a script moved it, or its path has just ended: like the step before, if there was one
        {
            if (t.LastMove == 0 || now - t.LastMove > LongestInterval) { (t.Glide, t.LastMove) = (default, 0); return; }
            takes = t.LastTakes;
        }
        _steps.Add((t, dx, dy, Math.Min(takes, LongestInterval)));
    }

    /// <summary>
    /// Something that appears on a gliding figure, like a hand or the fire of a gun, is drawn as far from its place as the figure is. The
    /// same when one sprite takes over from another.
    /// </summary>
    void Join(Track t, uint now)
    {
        int most = 0;
        foreach (var other in _tracks.Values.Where(o => o != t && (o.Shown || _left.Contains(o)) && !_new.Contains(o) && o.Glide.At(now) != default))
        {
            var both = t.Box.Intersect(other.Box);
            if (both.IsEmpty || (both.Right - both.Left) * (both.Bottom - both.Top) is var size && size <= most) continue;
            (most, t.Glide) = (size, other.Glide);
        }
    }

    static bool Changed(Track t, Sprite s) => !ReferenceEquals(t.Picture, s.Picture) || t.Box != s.Box || t.Pictures != s.Together.Count;

    /// <summary>Notes what can be seen of a sprite: its pictures' box, and the middle of their visible pixels.</summary>
    void Look(Track t, Sprite s)
    {
        (t.Picture, t.Box, t.Pictures) = (s.Picture, s.Box, s.Together.Count);
        double x = 0, y = 0;
        long pixels = 0;
        foreach (var d in s.Items())
        {
            var c = _centres.GetValue(d.Picture, CentreOf);
            x += c.Pixels * (d.Left + (d.MirrorX ? d.Picture.Width - 1 - c.X : c.X));
            y += c.Pixels * (d.Top + (d.MirrorY ? d.Picture.Height - 1 - c.Y : c.Y));
            pixels += c.Pixels;
        }
        t.Middle = pixels == 0 ? (s.X, s.Y) : (x / pixels, y / pixels);
    }

    static Centre CentreOf(Bitmap8 p)
    {
        long x = 0, y = 0;
        int n = 0;
        for (int i = 0; i < p.Pixels.Length; i++) if (p.Pixels[i] != 0) { x += i % p.Width; y += i / p.Width; n++; }
        return new Centre(n == 0 ? 0 : (double)x / n, n == 0 ? 0 : (double)y / n, n);
    }
}
