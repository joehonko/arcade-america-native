using System.Buffers.Binary;
using ArcadeAmerica.Formats;
using ArcadeAmerica.Vm;

namespace ArcadeAmerica.Engine;

/// <summary>What sprite paths need from the machine around them.</summary>
public interface ISpriteHost
{
    uint Now { get; }
    short Value(ushort operand);
    /// <summary>Runs a path step that carries an operation or a script call, on behalf of a sprite.</summary>
    void RunPathScript(Sprite sprite, byte[] step);
    /// <summary>Draws a shown sprite into the background, hides it and ends its path.</summary>
    void Stamp(Sprite sprite);
    /// <summary>A sprite that loads late needs a picture (exe 6D3C). The other sprites go on meanwhile.</summary>
    void UsePicture(int part) { }
    /// <summary>It has too many and lets go of one.</summary>
    void LeavePicture(int part) { }
    void ReportUnknown(string what);
}

/// <summary>
/// The sprites of one scene in drawing order, and their paths: a port of the stepping in ARCSPR02.DLL (segment 1; the address of
/// each routine is given where it is ported). Everything is timed by the clock: a pass does only what is due.
/// </summary>
public sealed class SpriteLayer(ISpriteHost host)
{
    const int MaxSprites = 250;
    /// <summary>In a step: "keep the current time".</summary>
    const ushort Keep = 0xFFFF;

    readonly List<Sprite> _sprites = [];
    bool _inScript; // a script of one sprite's path runs: no other one starts meanwhile
    int _cursor; // the sprite whose turn it is during a pass
    int _passes; // how many passes are under way, one inside the other

    /// <summary>Back to front.</summary>
    public IReadOnlyList<Sprite> Sprites => _sprites;

    // ---- The list ----

    /// <summary>Puts a sprite in front of the others of the same depth (10D0).</summary>
    public void Add(Sprite s)
    {
        if (_sprites.Count >= MaxSprites) throw new ScriptErrorException("too many sprites");
        Insert(s);
        if (s.Picture == null && s.Frames.Count > 0 && Fetch(s, s.Frames[0])) s.Picture = s.Frames[0]; // 1288
        s.Last = Math.Max(0, s.Frames.Count - 1);
        s.Animates = s.Last != s.First;
        s.UpdateBox();
        s.Active = true;
    }

    void Insert(Sprite s)
    {
        int at = _sprites.Count;
        while (at > 0 && _sprites[at - 1].Depth > s.Depth) at--;
        _sprites.Insert(at, s);
        if (IsRunning && _cursor >= at) _cursor++;
    }

    void Take(Sprite s)
    {
        int at = _sprites.IndexOf(s);
        if (at < 0) return;
        _sprites.RemoveAt(at);
        if (IsRunning && _cursor >= at) _cursor--;
    }

    public void Remove(Sprite s) { Take(s); s.Active = false; }
    public void Clear() { _sprites.Clear(); _cursor = 0; }

    public void SetDepth(Sprite s, int depth)
    {
        Take(s);
        s.Depth = depth;
        Insert(s);
    }

    /// <summary>
    /// One sprite takes over from another: what is shown, where, and the place in the drawing order (exe E8EE, spr 70EC, 7026).
    /// </summary>
    public void HandOver(Sprite from, Sprite to)
    {
        StopPath(from);
        from.FrameDue = false;
        if (!to.Shown)
        {
            (to.Picture, to.Shown, to.Box, to.X, to.Y, to.FrameDue) = (from.Picture, from.Shown, from.Box, from.X, from.Y, false);
            to.Painted = from.Painted; // nothing is painted here: the old look stays
            to.Together.Clear();
            to.Together.AddRange(from.Together);
            from.Picture = null;
            from.Together.Clear();
        }
        from.Shown = false;
        int old = _sprites.IndexOf(from), now = _sprites.IndexOf(to);
        if (old >= 0 && now > old && from.Depth == to.Depth) (_sprites[old], _sprites[now]) = (to, from);
    }

    /// <summary>Takes over the sprites of a saved state, in their drawing order.</summary>
    internal void Restore(IEnumerable<Sprite> sprites) { _sprites.Clear(); _sprites.AddRange(sprites); }

    public Sprite? HitAt(int x, int y) => _sprites.LastOrDefault(s => s.IsHit(x, y));

    // ---- One pass over all sprites (0024) ----

    /// <summary>While this is set, paths wait at steps that run scripts: during fades and file changes (6EE8).</summary>
    public bool HoldsScripts { get; set; }
    public bool IsRunning => _passes > 0;
    public bool InScript => _inScript;

    /// <summary>
    /// A step can start a pass inside the pass: a script waits for a fade, or a picture is loaded. The original keeps one place in the
    /// list for both. The inner pass begins where the outer one is, and at its end the place goes back to the start. So the outer pass
    /// takes the sprites after the first one again; and when the step was finished with that, it is the first sprite's path that moves on.
    /// </summary>
    public void Tick()
    {
        if (_cursor < 0) _cursor = 0;
        _passes++;
        try
        {
            for (; _cursor < _sprites.Count; _cursor++)
            {
                if (_cursor < 0) continue;
                var s = _sprites[_cursor];
                if (s.Step >= 0 && s.Active && !s.Paused && RunStep(s) && _cursor >= 0 && _cursor < _sprites.Count) Advance(_sprites[_cursor]);
            }
        }
        finally { (_cursor, _passes) = (0, _passes - 1); }
    }

    // ---- Showing and placing ----

    /// <summary>The original redraws here (36E0). This engine draws whole frames, so only a frame change that is due matters, and which way round the sprite is painted.</summary>
    void Refresh(Sprite s)
    {
        s.Moved = false;
        if (!s.Shown || !s.Drawn) return;
        if (s.FrameDue) ShowNextFrame(s);
        s.Painted = (s.MirrorX, s.MirrorY);
    }

    /// <summary>The whole screen is painted: with a new background, and when a fade begins or ends.</summary>
    public void PaintAll() { foreach (var s in _sprites) s.Painted = (s.MirrorX, s.MirrorY); }

    /// <summary>6766</summary>
    void ShowNextFrame(Sprite s)
    {
        s.Together.Clear();
        s.ShownFrame = s.NextFrame;
        s.NextFrame += s.Forward ? 1 : -1;
        if (s.Forward ? s.NextFrame > s.Last : s.NextFrame < s.Last) s.NextFrame = s.First;
        if ((uint)s.ShownFrame >= (uint)s.Frames.Count) return;
        var picture = s.Frames[s.ShownFrame];
        if (!Fetch(s, picture)) return;
        s.Picture = picture;
        s.UpdateBox();
        s.FrameDue = false;
    }

    const int MostAtHand = 20;

    /// <summary>
    /// Sees to it that a sprite has a picture it is about to show. When it has to be loaded first the sprite itself waits, and no script of
    /// another one's path begins. False when the sprite is gone or was given a new path meanwhile (637E, 62A2, 61A6).
    /// </summary>
    bool Fetch(Sprite s, SpritePicture picture)
    {
        int part = picture.Part;
        if (picture.Text != null || s.AtOnce.Contains(part)) return true;
        if (s.AtHand.Remove(part)) { s.AtHand.Insert(0, part); return true; }
        bool inScript = _inScript;
        (s.Active, s.InPathScript, _inScript) = (false, true, true);
        try { host.UsePicture(part); } finally { _inScript = inScript; }
        if (!_sprites.Contains(s) || !s.InPathScript) return false;
        (s.Active, s.InPathScript) = (true, false);
        if (s.AtHand.Count >= MostAtHand) { host.LeavePicture(s.AtHand[^1]); s.AtHand.RemoveAt(s.AtHand.Count - 1); }
        s.AtHand.Insert(0, part);
        return true;
    }

    /// <summary>Sets the range of an animation and returns how many frames it has, 0 when the sprite does not have them (667C).</summary>
    static int SetFrames(Sprite s, int start, int first, int last)
    {
        if ((uint)first >= (uint)s.Frames.Count || (uint)last >= (uint)s.Frames.Count) return 0;
        (s.First, s.Last, s.Animates, s.FrameDue, s.Forward) = (first, last, first != last, true, last >= first);
        bool inside = s.Forward ? start >= first && start <= last : start >= last && start <= first;
        s.NextFrame = inside ? start : first;
        return Math.Abs(last - first) + 1;
    }

    /// <summary>Shows one frame, or the current one when the number is too high (3B00).</summary>
    public void ShowFrame(Sprite s, int frame)
    {
        if (s.Shown && s.ShownFrame == frame) return;
        SetDrawn(s, true, false);
        s.Shown = s.Frames.Count > 0;
        if (frame < s.Frames.Count) (s.NextFrame, s.FrameDue) = (frame, true);
        else if (s.Picture == null) (s.NextFrame, s.FrameDue) = (s.ShownFrame, true);
        Refresh(s);
    }

    public void Hide(Sprite s) => s.Shown = false; // 39D2

    /// <summary>6706</summary>
    void SetDrawn(Sprite s, bool on, bool refresh)
    {
        if (s.Drawn == on) return;
        s.Drawn = on;
        if (!on) { s.Waiting = (s.X, s.Y, s.MirrorX, s.MirrorY); return; }
        (s.X, s.Y, s.MirrorX, s.MirrorY) = s.Waiting;
        if (!refresh) return;
        s.UpdateBox();
        Refresh(s);
    }

    /// <summary>380E</summary>
    public void SetPosition(Sprite s, int x, int y, bool relative, bool refresh = true)
    {
        if (s.FrameDue && s.Drawn) ShowNextFrame(s);
        if (!s.Drawn)
        {
            s.Waiting = s.Waiting with { X = (short)(relative ? s.Waiting.X + x : x), Y = (short)(relative ? s.Waiting.Y + y : y) };
            return;
        }
        if (relative) (x, y) = (x + s.X, y + s.Y);
        int dx = (short)x - s.X, dy = (short)y - s.Y;
        (s.X, s.Y) = ((short)x, (short)y);
        s.Box = s.Box.Moved(dx, dy);
        for (int i = 0; i < s.Together.Count; i++) s.Together[i] = (s.Together[i].Picture, s.Together[i].Box.Moved(dx, dy));
        if (refresh) Refresh(s);
    }

    void SetMirror(Sprite s, bool x, bool y)
    {
        if (!s.Drawn) { s.Waiting = s.Waiting with { MirrorX = x, MirrorY = y }; return; }
        (s.MirrorX, s.MirrorY) = (x, y);
    }

    /// <summary>A picture changed its contents, which happens to texts (S_055).</summary>
    public void PictureChanged(SpritePicture p)
    {
        foreach (var s in _sprites.Where(s => s.Frames.Contains(p))) s.UpdateBox();
    }

    /// <summary>Pausing keeps the time left until the next frame. The time of the next move is not corrected, as in the original (6400).</summary>
    public void Pause(Sprite? only, bool on)
    {
        foreach (var s in only != null ? [only] : _sprites.ToArray())
        {
            if (s.Paused == on) continue;
            if (on) s.PausedAt = host.Now; else s.NextFrameTime += host.Now - s.PausedAt;
            s.Paused = on;
        }
    }

    void SetFrameInterval(Sprite s, int ms) // 01CA
    {
        s.FrameInterval = (ushort)ms;
        s.NextMoveTime = host.Now + s.MoveInterval;
        s.NextFrameTime = host.Now + s.FrameInterval;
    }

    void SetMoveInterval(Sprite s, int ms) // 0276
    {
        s.MoveInterval = (ushort)ms;
        s.NextMoveTime = host.Now + s.MoveInterval;
        s.NextFrameTime = host.Now + s.FrameInterval;
    }

    // ---- Paths ----

    static ushort U16(byte[] p, int at) => BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(at));
    static short I16(byte[] p, int at) => (short)U16(p, at);
    static void Put(byte[] p, int at, int value) => BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(at), (ushort)value);

    /// <summary>Size in bytes of the step at a position, with its number (spr 0BD6). Steps 0x15 and 0x16 state their own.</summary>
    static int StepSizeAt(byte[] p, int at) => U16(p, at) switch { 0x15 => U16(p, at + 2), 0x16 => 2 * U16(p, at + 4) + 6, var kind => StepSize(kind) };

    static int StepSize(int kind) => kind switch
    {
        1 => 10, 2 => 16, 3 or 4 or 8 or 0x14 => 2, 5 => 30, 6 => 8, 7 => 10, 9 => 24, 0xA => 8, 0xB => 6, 0xC => 8, 0xD or 0xE or 0xF or 0x12 or 0x13 => 4,
        0x10 => 8, 0x11 => 6, 0x17 => 12, _ => throw new ScriptErrorException($"unknown path step {kind}"),
    };

    /// <summary>Forgets the sprite's path and everything that timed it (4D6C).</summary>
    public void StopPath(Sprite s)
    {
        (s.Path, s.Step) = ([], -1);
        s.Drawn = true;
        (s.NextMoveTime, s.NextFrameTime, s.MoveInterval, s.FrameInterval) = (0, 0, 0, 0);
        s.KeepsTime = s.ResumesAfterScript = s.EndLoops = false;
    }

    /// <summary>4DE8</summary>
    public void StartPath(Sprite s, ReadOnlySpan<byte> path)
    {
        if (path.IsEmpty) return;
        StopPath(s);
        s.Path = path.ToArray();
        Advance(s);
    }

    /// <summary>
    /// Which step of a path it is, counted from 0; -1 for none. In the original's memory every script call is 18 bytes long, with or without
    /// its six arguments (5408, 5B88). Here it has its real length. The files hold no such step.
    /// </summary>
    internal static int StepNumber(byte[] path, int step, bool original)
    {
        if (step < 0) return -1;
        int number = 0;
        for (int at = 0; at < step && at < path.Length; number++) at += original && U16(path, at) == 0x16 ? 18 : StepSizeAt(path, at);
        return number;
    }

    /// <summary>The steps of a sprite's path as numbers, the current one marked.</summary>
    public static string DescribePath(Sprite s) => DescribePath(s.Path, s.Step);

    public static string DescribePath(byte[] path, int step)
    {
        var text = new System.Text.StringBuilder("path");
        for (int at = 0; at < path.Length; at += StepSizeAt(path, at))
        {
            text.Append(at == step ? " >[" : " [").Append(U16(path, at));
            for (int i = at + 2; i + 1 < Math.Min(path.Length, at + StepSizeAt(path, at)); i += 2) text.Append(' ').Append((short)(U16(path, i) + (U16(path, i) > 0x159E ? 0x7531 : 0)));
            text.Append(']');
        }
        return text.ToString();
    }

    /// <summary>Finds the next step, going round loops on the way (422A). -1 at the end of the path.</summary>
    static int NextStep(Sprite s)
    {
        var p = s.Path;
        int at = s.Step < 0 ? 0 : s.Step + StepSizeAt(p, s.Step);
        while (at < p.Length)
        {
            if (U16(p, at) != 6) return at;
            int left = U16(p, at + 2);
            if (s.EndLoops || left == 1) { Put(p, at + 2, U16(p, at + 4)); at += StepSize(6); continue; }
            if (left != 0) Put(p, at + 2, left - 1); // 0 goes round for ever
            at = U16(p, at + 6);
        }
        return -1;
    }

    /// <summary>Moves on to the next step and prepares it. False when the path has ended (46A4).</summary>
    bool Advance(Sprite s)
    {
        s.Step = NextStep(s);
        if (s.Step < 0) { StopPath(s); return false; }
        var p = s.Path;
        int at = s.Step;
        switch (U16(p, at))
        {
            case 1:
                int first = V(p, at + 2);
                Put(p, at + 6, SetFrames(s, first, first, V(p, at + 4)));
                s.Moved = false;
                break;
            case 2:
                s.Moved = false;
                Put(p, at + 0xC, 0);
                break;
            case 5:
                PrepareCurve(s, p, at, V(p, at + 6), V(p, at + 8), V(p, at + 0xA), V(p, at + 0xC), V(p, at + 2), U16(p, at + 4) != 0);
                break;
            case 9:
                PrepareMove(s, p, at, V(p, at + 8), V(p, at + 0xA), V(p, at + 2), U16(p, at + 4) != 0, U16(p, at + 6) != 0);
                break;
            case 0xB: Put(p, at + 4, 0); break;
        }
        return true;
    }

    short V(byte[] p, int at) => host.Value(U16(p, at));

    static void PrepareCurve(Sprite s, byte[] p, int at, int x1, int y1, int x2, int y2, int steps, bool relative)
    {
        Put(p, at + 0xE, s.X); Put(p, at + 0x10, s.Y);
        if (relative) (x1, y1, x2, y2) = (x1 + s.X, y1 + s.Y, x2 + s.X, y2 + s.Y);
        Put(p, at + 0x12, x1); Put(p, at + 0x14, y1); Put(p, at + 0x16, x2); Put(p, at + 0x18, y2);
        Put(p, at + 0x1A, 0); Put(p, at + 0x1C, steps);
    }

    static void PrepareMove(Sprite s, byte[] p, int at, int x, int y, int steps, bool isSpeed, bool relative)
    {
        Put(p, at + 0xC, s.X); Put(p, at + 0xE, s.Y);
        if (relative) (x, y) = (x + s.X, y + s.Y);
        Put(p, at + 0x10, x); Put(p, at + 0x12, y); Put(p, at + 0x14, 0);
        if (isSpeed) // pixels per step: the longer side decides how many steps it takes (45D0)
        {
            int distance = Math.Max(Math.Abs((short)x - s.X), Math.Abs((short)y - s.Y)), speed = Math.Max(1, (int)(ushort)steps);
            steps = (distance + speed - 1) / speed;
        }
        Put(p, at + 0x16, steps);
    }

    /// <summary>The path steps that ran, for comparisons with the original.</summary>
    public SortedSet<int> Reached { get; } = [];

    /// <summary>Does what is due of the current step. True when the step is finished (4A3E).</summary>
    bool RunStep(Sprite s)
    {
        var p = s.Path;
        int at = s.Step;
        Reached.Add(U16(p, at));
        switch (U16(p, at))
        {
            case 1: SetDrawn(s, true, false); return Animate(s, p, at);
            case 2: SetDrawn(s, true, false); return ShowTogether(s, p, at);
            case 3 or 6 or 0x13: return true;
            case 4: host.Stamp(s); return true;
            case 5: SetDrawn(s, true, false); return Timed(s, () => StepAlongCurve(s, p, at));
            case 7: MirrorStep(s, p, at); return AfterPlacing(s);
            case 8: Hide(s); return true;
            case 9: SetDrawn(s, true, false); return Timed(s, () => StepAlongLine(s, p, at));
            case 0xA: SetDrawn(s, true, false); return MoveBy(s, p, at);
            case 0xB: return Wait(s, p, at);
            case 0xC:
                SetPosition(s, V(p, at + 2), V(p, at + 4), U16(p, at + 6) != 0, refresh: false);
                s.Moved = true;
                return AfterPlacing(s);
            case 0xD:
                s.KeepsTime = U16(p, at + 2) != 0;
                s.NextMoveTime = s.NextFrameTime = 0;
                return GoOn(s);
            case 0xE: SetDrawn(s, U16(p, at + 2) != 0, true); return true;
            case 0xF: SetFrameInterval(s, V(p, at + 2)); return GoOn(s);
            case 0x10: SetFrames(s, V(p, at + 2), V(p, at + 4), V(p, at + 6)); return GoOn(s);
            case 0x11:
                SetMoveInterval(s, V(p, at + 2));
                if (U16(p, at + 4) != 0) SetFrameInterval(s, V(p, at + 4));
                return GoOn(s);
            case 0x12: ShowFrame(s, U16(p, at + 2)); return true;
            case 0x14 or 0x15 or 0x16: RunScriptStep(s, p.AsSpan(at, StepSizeAt(p, at)).ToArray()); return false;
            case var kind: host.ReportUnknown($"path step 0x{kind:X2}"); return true;
        }
    }

    /// <summary>Steps that take no time are followed by the next one at once.</summary>
    bool GoOn(Sprite s) => !Advance(s) || RunStep(s);

    /// <summary>
    /// After placing or mirroring the next step follows in the same pass when it shows a picture of its own; otherwise the sprite
    /// appears in its new place first.
    /// </summary>
    bool AfterPlacing(Sprite s)
    {
        Advance(s);
        if (s.Moved) { Refresh(s); return false; }
        if (s.Step < 0) return false;
        s.NextFrameTime = 0;
        return RunStep(s);
    }

    void MirrorStep(Sprite s, byte[] p, int at) // 429C
    {
        var before = s.Drawn ? (s.MirrorX, s.MirrorY) : (s.Waiting.MirrorX, s.Waiting.MirrorY);
        var now = (V(p, at + 2) != 0, V(p, at + 4) != 0);
        SetMirror(s, now.Item1, now.Item2);
        int dx = V(p, at + 6), dy = V(p, at + 8);
        if (dx == 0 && dy == 0 && now == before) return;
        if (dx != 0 || dy != 0) SetPosition(s, dx, dy, relative: true, refresh: false);
        // The original works the places out again only for pictures shown together. A single picture follows with its next frame.
        if (s.Together.Count > 0) s.UpdateBox();
        s.Moved = true;
    }

    /// <summary>Sets the time of the next frame: from now, or from when this one was due.</summary>
    void NextFrameFromHere(Sprite s)
    {
        if (!s.KeepsTime || s.NextFrameTime == 0) s.NextFrameTime = host.Now;
        s.NextFrameTime += s.FrameInterval;
    }

    bool Animate(Sprite s, byte[] p, int at) // 360A
    {
        if (host.Now < s.NextFrameTime) return false;
        int left = U16(p, at + 6);
        if (left == 0) return true;
        if (U16(p, at + 8) != Keep) s.FrameInterval = (ushort)V(p, at + 8);
        NextFrameFromHere(s);
        s.FrameDue = s.Shown = true;
        Refresh(s);
        Put(p, at + 6, left - 1);
        return left == 1 && s.FrameInterval == 0;
    }

    bool ShowTogether(Sprite s, byte[] p, int at) // 0D3E
    {
        if (host.Now < s.NextFrameTime) return false;
        if (U16(p, at + 0xC) != 0) return true;
        if (U16(p, at + 0xA) != Keep) s.FrameInterval = (ushort)V(p, at + 0xA);
        NextFrameFromHere(s);
        var pictures = new List<SpritePicture>();
        for (int i = 0; i < U16(p, at + 0xE); i++)
        {
            int frame = V(p, at + 2 + 2 * i);
            if (frame == -1) continue;
            if ((uint)frame >= (uint)s.Frames.Count) return true;
            if (!Fetch(s, s.Frames[frame])) return true;
            pictures.Add(s.Frames[frame]);
        }
        s.Together.Clear();
        s.Together.AddRange(pictures.Select(q => (q, default(Box))));
        s.UpdateBox();
        s.Shown = true;
        s.FrameDue = false;
        s.Painted = (s.MirrorX, s.MirrorY);
        Put(p, at + 0xC, 1);
        return s.FrameInterval == 0;
    }

    bool Wait(Sprite s, byte[] p, int at) // 65DE
    {
        if (U16(p, at + 4) != 0) return host.Now >= s.NextFrameTime;
        Put(p, at + 4, 1);
        if (!s.KeepsTime || s.NextFrameTime == 0) s.NextFrameTime = host.Now;
        s.NextFrameTime += (ushort)V(p, at + 2);
        return false;
    }

    /// <summary>A running animation goes on while the sprite moves (both 187E and 3FFA).</summary>
    bool FrameTimeReached(Sprite s)
    {
        if (!s.Animates || host.Now < s.NextFrameTime) return false;
        s.FrameDue = true;
        NextFrameFromHere(s);
        return true;
    }

    void NextMoveFromHere(Sprite s)
    {
        if (!s.KeepsTime || s.NextMoveTime == 0) s.NextMoveTime = host.Now;
        s.NextMoveTime += s.MoveInterval;
    }

    bool Timed(Sprite s, Func<bool> move)
    {
        if (host.Now < s.NextMoveTime) { if (FrameTimeReached(s)) Refresh(s); return false; }
        NextMoveFromHere(s);
        FrameTimeReached(s);
        return move();
    }

    bool MoveBy(Sprite s, byte[] p, int at) // 40E8
    {
        bool frame = FrameTimeReached(s);
        if (host.Now < s.NextMoveTime) { if (frame) Refresh(s); return false; }
        NextMoveFromHere(s);
        SetPosition(s, V(p, at + 4), V(p, at + 6), U16(p, at + 2) != 0);
        return true;
    }

    bool StepAlongLine(Sprite s, byte[] p, int at) // 3F9E, 3F34
    {
        int i = U16(p, at + 0x14) + 1, steps = U16(p, at + 0x16);
        Put(p, at + 0x14, i);
        if (i <= steps)
        {
            var (x, y) = Geometry.OnLine(i, steps, I16(p, at + 0xC), I16(p, at + 0xE), I16(p, at + 0x10), I16(p, at + 0x12));
            SetPosition(s, x, y, relative: false);
        }
        return i >= steps;
    }

    /// <summary>A curve from the starting point through the first point, halfway, to the second.</summary>
    bool StepAlongCurve(Sprite s, byte[] p, int at) // 181C, 1754
    {
        int i = U16(p, at + 0x1A) + 1, steps = U16(p, at + 0x1C);
        Put(p, at + 0x1A, i);
        if (i <= steps)
        {
            var (x, y) = Geometry.OnCurve(i, steps, I16(p, at + 0xE), I16(p, at + 0x10), I16(p, at + 0x12), I16(p, at + 0x14), I16(p, at + 0x16), I16(p, at + 0x18));
            SetPosition(s, x, y, relative: false);
        }
        return i >= steps;
    }

    void RunScriptStep(Sprite s, byte[] step) // 449A
    {
        if (HoldsScripts || _inScript) return;
        _inScript = true;
        s.Active = false;
        s.InPathScript = s.ResumesAfterScript = true;
        try { host.RunPathScript(s, step); }
        finally { _inScript = false; }
        if (!_sprites.Contains(s) || !s.InPathScript) return;
        s.Active = true;
        s.InPathScript = false;
        if (s.ResumesAfterScript) Advance(s); // not when the script gave the sprite another path
        s.ResumesAfterScript = false;
    }

    // ---- Built-in functions 90 (at once) and 91 (added to the path), both 5952 ----

    static int Raw(int value) => value - 0x7531 & 0xFFFF;

    /// <summary>Puts a step at the end of the sprite's path, and starts it when the sprite has no step running (built-in 91).</summary>
    public void Append(Sprite s, int action, ReadOnlySpan<short> a)
    {
        byte[]? step = Build(action, a);
        if (step == null) { host.ReportUnknown($"path action {action} added"); return; }
        s.Path = [.. s.Path, .. step];
        if (s.Step < 0) Advance(s);
    }

    static byte[]? Build(int action, ReadOnlySpan<short> a)
    {
        if (action == 0x16) // a script with up to six arguments (5B88)
        {
            if (a.Length is < 1 or > 7) return null;
            var call = new byte[6 + 2 * (a.Length - 1)];
            Put(call, 0, action); Put(call, 2, Raw(a[0])); Put(call, 4, a.Length - 1);
            for (int i = 1; i < a.Length; i++) Put(call, 4 + 2 * i, Raw(a[i]));
            return call;
        }
        if (action is not (1 or 2 or 4 or 5 or 7 or 8 or 9 or 0xA or 0xB or 0xC or 0xD or 0xE or 0xF or 0x10 or 0x11 or 0x12)) return null;
        var p = new byte[StepSize(action)];
        Put(p, 0, action);
        int One(short v) => v != 0 ? 1 : 0;
        switch (action)
        {
            case 1: Put(p, 2, Raw(a[0])); Put(p, 4, Raw(a[1])); Put(p, 8, Raw(a[2])); break;
            case 2:
                for (int i = 0; i < a.Length - 1; i++) Put(p, 2 + 2 * i, Raw(a[i]));
                Put(p, 0xA, Raw(a[^1])); Put(p, 0xE, a.Length - 1);
                break;
            case 5: for (int i = 0; i < 4; i++) Put(p, 6 + 2 * i, Raw(a[i])); Put(p, 2, Raw(a[4])); Put(p, 4, One(a[5])); break;
            case 7: Put(p, 2, Raw(One(a[0]))); Put(p, 4, Raw(One(a[1]))); Put(p, 6, Raw(0)); Put(p, 8, Raw(0)); break;
            case 9: Put(p, 8, Raw(a[0])); Put(p, 0xA, Raw(a[1])); Put(p, 2, Raw(a[2])); Put(p, 4, One(a[3])); Put(p, 6, One(a[4])); break;
            case 0xA: Put(p, 4, Raw(a[0])); Put(p, 6, Raw(a[1])); Put(p, 2, One(a[2])); break;
            case 0xB: Put(p, 2, Raw(a[0])); break;
            case 0xC: Put(p, 2, Raw(a[0])); Put(p, 4, Raw(a[1])); Put(p, 6, a.Length > 2 ? One(a[2]) : 0); break;
            case 0xD or 0xE: Put(p, 2, One(a[0])); break;
            case 0xF: Put(p, 2, Raw(a[0])); break;
            case 0x10: for (int i = 0; i < 3; i++) Put(p, 2 + 2 * i, Raw(a[i])); break;
            case 0x11: Put(p, 2, Raw(a[0])); Put(p, 4, Raw(a[1])); break;
            case 0x12: Put(p, 2, a[0]); break;
        }
        return p;
    }

    /// <summary>Does a step now (built-in 90). Steps that need time replace the sprite's path, the others leave it running.</summary>
    public void Do(Sprite s, int action, ReadOnlySpan<short> a)
    {
        switch (action)
        {
            case 4: host.Stamp(s); break;
            case 7:
                var before = (s.MirrorX, s.MirrorY);
                SetMirror(s, a[0] != 0, a[1] != 0);
                if (!s.Drawn || before == (s.MirrorX, s.MirrorY)) break;
                if (s.Together.Count > 0) s.UpdateBox();
                Refresh(s);
                break;
            case 8: Hide(s); break;
            case 0xB: break;
            case 0xC: SetPosition(s, a[0], a[1], a.Length > 2 && a[2] != 0); break;
            case 0xD: s.KeepsTime = a[0] != 0; s.NextMoveTime = s.NextFrameTime = 0; break;
            case 0xE: SetDrawn(s, a[0] != 0, true); break;
            case 0xF: ChangeFrameInterval(s, a[0]); break;
            case 0x10: SetFrames(s, a[0], a[1], a[2]); break;
            case 0x11:
                if (s.HasPath) { s.NextMoveTime += (uint)(a[0] - (int)s.MoveInterval); s.MoveInterval = (uint)a[0]; } else SetMoveInterval(s, a[0]);
                ChangeFrameInterval(s, a[1]);
                break;
            case 0x12: ShowFrame(s, (ushort)a[0]); break;
            case 1 or 2 or 5 or 9 or 0xA: ReplacePath(s, action, a); break;
            case 0x16: // takes the place of the path like the steps above, but waits for its turn
                (s.Path, s.Step, s.ResumesAfterScript, s.EndLoops) = (Build(action, a) ?? [], -1, false, false);
                if (s.Path.Length > 0) Advance(s);
                break;
            default: host.ReportUnknown($"path action {action} at once"); break;
        }
    }

    void ChangeFrameInterval(Sprite s, int ms) // 5E58
    {
        if (!s.HasPath) { SetFrameInterval(s, ms); return; }
        s.NextFrameTime += (uint)(ms - (int)s.FrameInterval);
        s.FrameInterval = (uint)ms;
    }

    /// <summary>The new step becomes the whole path and runs at once; a step that is finished with that ends the path (5F86).</summary>
    void ReplacePath(Sprite s, int action, ReadOnlySpan<short> a)
    {
        (s.Path, s.Step, s.ResumesAfterScript, s.EndLoops) = ([], -1, false, false);
        var p = Build(action, a)!;
        // Here the step holds plain numbers where a path from a file holds operands; only the time is still read as an operand.
        switch (action)
        {
            case 1: Put(p, 6, SetFrames(s, a[0], a[0], a[1])); Put(p, 8, a[2]); break;
            case 5: PrepareCurve(s, p, 0, a[0], a[1], a[2], a[3], a[4], a[5] != 0); break;
            case 9: PrepareMove(s, p, 0, a[0], a[1], a[2], a[3] != 0, a[4] != 0); break;
            case 0xA: Put(p, 4, a[0]); Put(p, 6, a[1]); break;
        }
        (s.Path, s.Step) = (p, 0);
        if (RunStep(s)) StopPath(s);
    }
}
