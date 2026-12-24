using System.Diagnostics;
using System.Text;
using ArcadeAmerica.Engine;
using ArcadeAmerica.Platform;
using ArcadeAmerica.Vm;

namespace ArcadeAmerica.Probe;

/// <summary>
/// Plays the original and the engine side by side, millisecond by millisecond, with the same clock, the same random numbers and the same keys,
/// and compares every script variable after every round (M8). Works on the process the probe started from the private copy.
/// </summary>
sealed class Lockstep(GameMemory memory, OriginalSprites sprites, Steering original, Machine engine, Action<int, bool> press, Action<string> say)
{
    int _locals;
    const int Active = 0x5A9F;
    bool _awake;
    int Rounds;
    string _file = "";
    (int From, int Stack) _asked;
    /// <summary>Tell where in the original the question for a message comes from, when that changes: a round within a round shows by its stack.</summary>
    public bool Asks { get; init; }
    const int LocalsAt = 0x10E0, RandomAt = 0x33C, LastVariable = 5523, CurrentSprite = 5017;
    /// <summary>The time of day, which the scripts keep in these, and the two that differ between any two runs (FORMAT.md, M4).</summary>
    public static bool IsWall(int variable) => Wall.Contains(variable);
    static readonly HashSet<int> Wall = [56, 57, 58, 59, 60, 65, 61, 62, 63, 64, 66, 67, CurrentSprite, 5520, 5521, 5522, 5523];
    readonly Dictionary<int, (uint Since, bool Told)> _different = [];
    readonly Dictionary<int, (int Script, uint At)> _wroteLast = [];
    readonly byte[] _was = new byte[2 * (LastVariable + 1)];
    bool _randomDiffers;

    public int Told { get; private set; }
    public int Most { get; init; } = 40;
    /// <summary>Differences that are gone within so many milliseconds are left out.</summary>
    public int Patience { get; init; } = 3;
    /// <summary>Make the engine go on with the original's values after a difference was told, so that the next one is a new one.</summary>
    public bool Mend { get; init; }
    public uint Began { get; private set; }

    public void Begin()
    {
        Began = engine.Now;
        if (!sprites.Find()) say("the original's sprites cannot be found; its data may be lost when it moves");
        engine.Data.Written = (at, _) => { int n = (at - DataSegment.Globals) / 2; if (n is >= 0 and <= LastVariable) _wroteLast[n] = (engine.Scripts.Running.Count > 0 ? engine.Scripts.Running.Peek() : -1, engine.Now); };
        engine.AfterMillisecond = () =>
        {
            for (Last = original.Step(); Last == Steering.Hold.Time; Last = original.Step()) Waited++; // time that passes in the original only
        };
        engine.FadesWithoutPalette = true;
        if (Draws) engine.Scripts.Random.Drawn = () => _drawn.Add(string.Join("<", engine.Scripts.Running.Take(4)));
        if (Sprites) engine.Loading = id => say($"{Time}: the engine loads {id} from script {string.Join("<", engine.Scripts.Running)}{(engine.Layer.IsRunning ? " in a pass" : "")}");
        engine.Scripts.Entered = script => { if (Watch.Contains(script) || Watch.Contains(0) && (int)(engine.Now - Began) >= From) say($"{Time}: script {script} ({engine.Data[engine.Data.LocalBase]}, {engine.Data[engine.Data.LocalBase - 2]}) from {string.Join("<", engine.Scripts.Running)}{(engine.Layer.IsRunning ? " in the pass over the sprites, " + engine.Data.GetGlobal(CurrentSprite) : "")}"); if (_ran.Count == 0 || _ran.Last().Script != script) _ran.Enqueue((engine.Now, script)); while (_ran.Count > 400) _ran.Dequeue(); };
        TakeRandom();
    }

    /// <summary>Scripts of which the engine tells how they were started.</summary>
    public HashSet<int> Watch { get; init; } = [];
    /// <summary>Tell about every random number drawn, in both.</summary>
    public bool Draws { get; init; }
    readonly List<string> _drawn = [];
    uint _randomBefore;
    string _where = "";
    /// <summary>Variables told every half second.</summary>
    public HashSet<int> Show { get; init; } = [];
    readonly Queue<(uint At, int Script)> _ran = [];
    /// <summary>Milliseconds the original spent in loops of its own that the engine does not know.</summary>
    public int Waited { get; private set; }

    public Steering.Hold Last { get; private set; }

    /// <summary>The engine goes on with the original's random numbers.</summary>
    public void TakeRandom() => engine.Scripts.Random.State = BitConverter.ToUInt32(original.Read(memory.Base + RandomAt, 4));

    /// <summary>One round in both, then the comparison. False when enough differences were told.</summary>
    public bool Round()
    {
        int waited = Waited;
        engine.RunMillisecond();
        if (Waited != waited) say($"{Time}: the original waited {Waited - waited} ms by itself");
        if (Sprites && sprites.Pass() is { Depth: not 0 } pass) say($"{Time}: held in a pass, depth {pass.Depth}, at sprite {pass.At}, {Last}, {original.Asked}");
        if (Asks && original.Asked != _asked) say($"{Time}: the original asks for a message from {(_asked = original.Asked).From:x}, stack {_asked.Stack:x}, {Last}");
        if (engine.File.Name != _file) say($"{Time}: now in {_file = engine.File.Name}");
        string where = $"room {engine.Data.GetGlobal(Pilot.Scene)}, piece {engine.Data.GetGlobal(Pilot.PieceFound)}, lives {engine.Data.GetGlobal(Pilot.Lives)}, health {engine.Data.GetGlobal(Pilot.Health)}";
        if (Show.Count > 0 && engine.Now % 500 == 0) say($"at {engine.Now}: " + string.Join(" ", Show.Select(n => engine.Data.GetGlobal(n))));
        if (where != _where) say($"{Time} ({engine.Now}): {_where = where}");
        bool awake = original.Read(memory.Base + Active, 1)[0] != 0;
        if (awake != _awake || Rounds == 0) say($"{Time}: the original {(awake ? "is awake" : "has gone to sleep")}");
        _awake = awake; Rounds++;
        Compare();
        if (Sprites) CompareSprites();
        if (Rounds >= From && Rounds < From + 40 && From > 0 && Window?.Read() is { } shown)
        {
            var v = engine.View();
            int here = PictureNumber(ReferenceComposer.ToRgb(ReferenceComposer.Compose(v), v.FullPalette)), there = PictureNumber(shown);
            say($"{Time}: picture {there} in the original, {here} in the engine");
        }
        if (Pictures > 0 && Rounds >= From && (Rounds % Pictures == 0 || _drawnBefore != null)) ComparePictures();
        return Told < Most;
    }

    public void Key(int key, bool down)
    {
        engine.Press(key, down);
        original.Holds(key, down);
        press(key, down);
    }

    void Compare()
    {
        if (!memory.StillLive()) { memory.Rescan(); say($"{Time}: the data segment moved to {memory.Base:x}"); }
        var there = original.Read(memory.Base + DataSegment.Globals, 2 * (LastVariable + 1));
        for (int n = 1; n <= LastVariable; n++)
        {
            short o = BitConverter.ToInt16(there, 2 * n), e = engine.Data.GetGlobal(n);
            if (o == e) { if (_different.Count > 0) _different.Remove(n); continue; }
            if (Wall.Contains(n)) continue;
            if (!_different.TryGetValue(n, out var d)) { _different[n] = d = (engine.Now, false); if (Patience > 0) continue; }
            if (d.Told || engine.Now - d.Since < Patience) continue;
            _different[n] = d with { Told = true };
            if (Told++ == 0) say("the engine's scripts in the last rounds: " + LastRan(400));
            var (script, at) = _wroteLast.GetValueOrDefault(n, (-1, 0u));
            say($"{Time}: g{n} original {o}, engine {e}, since {d.Since - Began} ms; the engine wrote it last in script {script} at {(int)(at - Began)} ms");
            if (Mend) engine.Data.SetGlobal(n, o);
        }
        there.CopyTo(_was, 0);
        int locals = BitConverter.ToUInt16(original.Read(memory.Base + LocalsAt, 2));
        if (locals != _locals) say($"{Time}: the original's locals begin at {locals:x}, the engine's at {engine.Data.LocalBase:x}");
        _locals = locals;
        uint random = BitConverter.ToUInt32(original.Read(memory.Base + RandomAt, 4));
        if (Draws && (random != _randomBefore || _drawn.Count > 0))
        {
            int count = 0;
            for (uint r = _randomBefore; r != random && count < 99; count++) r = r * 214013 + 2531011;
            say($"{Time}: drawn: original {count}, engine {_drawn.Count} ({string.Join(", ", _drawn)})");
            _drawn.Clear();
        }
        _randomBefore = random;
        bool differs = random != engine.Scripts.Random.State;
        if (differs && !_randomDiffers) say($"{Time}: the random numbers part, room {engine.Data.GetGlobal(Pilot.Scene)}{Ahead(random)}; the engine ran {LastRan(40)}");
        _randomDiffers = differs;
    }

    public string LastRan(int count) => string.Join(" ", _ran.TakeLast(count).GroupBy(r => r.At).Select(g => $"[{g.Key - Began}] " + string.Join(" ", g.Select(r => r.Script))));

    readonly Dictionary<string, (uint Since, bool Told)> _look = [];
    /// <summary>Compare the sprites as well: their order, places, pictures, times and the steps of their paths.</summary>
    public bool Sprites { get; init; }
    public int SpritesTold { get; private set; }
    public int MostSprites { get; init; } = 40;

    void CompareSprites()
    {
        var there = sprites.Read(original.Clock);
        if (there == null) { Differs("the sprites cannot be found", true, ""); return; }
        var here = engine.Layer.Sprites.Select(s => new OriginalSprites.State(s.Id, s.Depth, s.X, s.Y, Edge(s, s.Box.Left), Edge(s, s.Box.Top), Edge(s, s.Box.Right), Edge(s, s.Box.Bottom), s.MirrorX, s.MirrorY, s.Shown, s.Drawn, s.Active, s.Paused, s.First, s.Last, s.NextFrame, s.ShownFrame,
            OriginalSprites.Since(s.NextMoveTime, engine.Now - 1), OriginalSprites.Since(s.NextFrameTime, engine.Now - 1), SpriteLayer.StepNumber(s.Path, s.Step, false), s.Frames.Count, s.FrameDue, s.Moved, s.Picture != null)).ToList();
        foreach (int id in Look)
        {
            var (o, e) = (there.Find(s => s.Id == id), here.Find(s => s.Id == id));
            if (_looked.TryGetValue(id, out var was) && Still(was.Original, o) && Still(was.Engine, e)) { _looked[id] = (o, e); continue; }
            _looked[id] = (o, e);
            say($"{Time}: look {id}\n   original {o}\n   engine   {e}{(o == e ? " the same" : "")}");
        }
        bool sameList = there.Select(s => s.Id).SequenceEqual(here.Select(s => s.Id));
        Differs("order", !sameList, sameList ? "" : $"original {string.Join(" ", there.Select(s => $"{s.Id}/{s.Depth}"))}\n   engine {string.Join(" ", here.Select(s => $"{s.Id}/{s.Depth}"))}");
        if (sameList) for (int i = 0; i < here.Count; i++) Differs($"sprite {i}: {here[i].Id}", there[i] != here[i], $"\n   original {there[i]}\n   engine   {here[i]}\n   original {sprites.Path(i)}\n   engine {SpriteLayer.DescribePath(engine.Layer.Sprites[i])}");
    }

    /// <summary>Compare what the window shows as well, every so many milliseconds; 0 is never.</summary>
    public int Pictures { get; init; }
    public OriginalWindow? Window { get; init; }
    public Action<string, byte[]>? Save { get; init; }
    public int PicturesCompared { get; private set; }
    public int PicturesDifferent { get; private set; }
    public long PixelsDifferent { get; private set; }
    /// <summary>Forty rounds of which every picture is told, by numbers: a new number for each new picture.</summary>
    public int From { get; init; }
    readonly List<byte[]> _seen = [];
    int PictureNumber(byte[] p) { int i = _seen.FindIndex(s => s.AsSpan().SequenceEqual(p)); if (i < 0) { i = _seen.Count; _seen.Add(p); Save?.Invoke($"n{i}", p); say($"{Time}: new picture {i}; shown: {string.Join(" | ", engine.Layer.Sprites.Where(s => s.Shown).Select(s => $"{s.Id} at {s.X},{s.Y} drawn {s.Drawn} picture {s.ShownFrame} due {s.FrameDue} next {s.NextFrame} together {s.Together.Count}"))}"); } return i; }
    string _place = "";
    (byte[] Picture, byte[]? Texts)? _drawnBefore;
    readonly Dictionary<byte, Dictionary<int, int>> _textColours = [];
    public int WithTexts { get; private set; }
    /// <summary>For each colour of texts in the engine, the colours at the same pixels in the original with how often: when the letters have the same shape it is one, or one for each screen.</summary>
    public string TextColours => string.Join("; ", _textColours.Select(c => $"{c.Key}: " + string.Join(" ", c.Value.OrderByDescending(o => o.Value).Take(6).Select(o => $"{o.Key:x6}x{o.Value}")) + (c.Value.Count > 6 ? $" and {c.Value.Count - 6} more" : "")));
    /// <summary>Windows draws some changes only as the next round begins: a picture counts as the same when it is the engine's one round later, or still its last one.</summary>
    public int PicturesLate { get; private set; }

    void ComparePictures()
    {
        if (Window?.Read() is not { } there) return;
        var view = engine.View();
        var colours = view.FullPalette.Rgb;
        var mine = ReferenceComposer.ToRgb(ReferenceComposer.Compose(view), view.FullPalette);
        var writing = view.Items.Where(i => i.Text != null).ToList();
        var texts = writing.Count == 0 ? null : ReferenceComposer.Compose(view with { Background = null, Colour = 0, Items = writing });
        if (texts != null) WithTexts++;
        for (int i = 0; texts != null && i < texts.Length; i++)
            if (texts[i] != 0 && mine.AsSpan(3 * i, 3).SequenceEqual(colours.AsSpan(3 * texts[i], 3)))
            {
                // The pixel shows the text: the original's colour for this colour of texts, wherever it is seen
                int o = there[3 * i] << 16 | there[3 * i + 1] << 8 | there[3 * i + 2];
                if (!_textColours.TryGetValue(texts[i], out var many)) _textColours[texts[i]] = many = [];
                many[o] = many.GetValueOrDefault(o) + 1;
            }
        if (_drawnBefore is { } before)
        {
            _drawnBefore = null;
            if (Same(there, mine, texts) || Same(there, before.Picture, before.Texts)) { PicturesCompared++; PicturesLate++; _place = ""; return; }
        }
        else if (!Same(there, mine, texts)) { _drawnBefore = (mine, texts); return; }
        // Under otvdm texts have wrong colours (FORMAT.md, M4): their shapes are compared, by the colour being one and the same all over a text
        int different = 0, left = int.MaxValue, top = left, right = -1, bottom = -1;
        for (int i = 0; i < mine.Length; i += 3)
        {
            if (mine[i] == there[i] && mine[i + 1] == there[i + 1] && mine[i + 2] == there[i + 2]) continue;
            if (texts != null && texts[i / 3] != 0) continue;
            different++;
            int x = i / 3 % ReferenceComposer.Width, y = i / 3 / ReferenceComposer.Width;
            (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
        }
        PicturesCompared++;
        if (different == 0) { _place = ""; return; }
        PicturesDifferent++; PixelsDifferent += different;
        string place = $"{left},{top} to {right},{bottom}";
        if (place == _place || PicturesDifferent > 60) return; // the same place as in the picture before
        _place = place;
        say($"{Time}: {different} pixels of the picture differ, from {place}");
        Save?.Invoke($"p{engine.Now - Began}-original", there);
        Save?.Invoke($"p{engine.Now - Began}-engine", mine);
    }

    /// <summary>The same picture, texts aside.</summary>
    static bool Same(byte[] there, byte[] mine, byte[]? texts)
    {
        if (there.AsSpan().SequenceEqual(mine)) return true;
        if (texts == null) return false;
        for (int i = 0; i < mine.Length; i++) if (mine[i] != there[i] && texts[i / 3] == 0) return false;
        return true;
    }

    static int Edge(Sprite s, int at) => s.Shown ? at : 0;

    /// <summary>Sprites of which every change is told, in both.</summary>
    public HashSet<int> Look { get; init; } = [];
    readonly Dictionary<int, (OriginalSprites.State? Original, OriginalSprites.State? Engine)> _looked = [];
    static bool Still(OriginalSprites.State? was, OriginalSprites.State? now) => was == now || was != null && now != null && was with { Move = now.Move, Frame = now.Frame } == now;

    void Differs(string what, bool now, string how)
    {
        if (!now) { _look.Remove(what); return; }
        if (!_look.TryGetValue(what, out var d)) _look[what] = d = (engine.Now, false);
        if (d.Told || engine.Now - d.Since < Patience) return;
        _look[what] = d with { Told = true };
        if (SpritesTold++ < MostSprites) say($"{Time}: {what}, since {d.Since - Began} ms: {how}");
    }

    /// <summary>Which of the two has drawn more random numbers.</summary>
    string Ahead(uint random)
    {
        uint a = random, b = engine.Scripts.Random.State;
        for (int i = 1; i <= 50; i++)
        {
            a = a * 214013 + 2531011; b = b * 214013 + 2531011;
            if (b == random) return $" (the original has drawn {i} more)";
            if (a == engine.Scripts.Random.State) return $" (the engine has drawn {i} more)";
        }
        return "";
    }

    public string Time => $"{engine.Now - Began} ms";
}
