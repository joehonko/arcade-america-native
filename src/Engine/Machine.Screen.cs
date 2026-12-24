using ArcadeAmerica.Formats;
using ArcadeAmerica.Vm;

namespace ArcadeAmerica.Engine;

/// <summary>Pictures, sprites, palette and fades.</summary>
public sealed partial class Machine
{
    /// <summary>
    /// The original has no pause between the steps of a palette fade. On the hardware of its time each palette change waited for the
    /// screen, 70 times a second, so that is taken here (hypothesis: only an old machine could show it).
    /// </summary>
    const int FadeStepMilliseconds = 14;

    readonly Dictionary<int, Bitmap8> _bitmaps = [];
    PictureMemory? _memory;
    PictureMemory Memory => _memory ??= new(TypeOf, PictureOf, WhileLoading);
    readonly Dictionary<int, Sprite> _sprites = [];
    readonly Dictionary<int, int> _clones = []; // number of the copy, number of the sprite it was made from
    GamePalette _palette = null!;
    Bitmap8? _background;
    Ground? _ground; // what the background was made from, for the display only
    byte _colour;
    Box? _clip;
    bool _isDark, _fadeInAfterStart, _inStartScript;
    (int Part, int Whole) _brightness = (0, 1);

    /// <summary>What is on the screen now.</summary>
    public FrameView View() => new FrameView(_brightness.Part == _brightness.Whole ? _palette : _palette.Dimmed(_brightness.Part, _brightness.Whole),
        _background, [.. Layer.Sprites.SelectMany(Items)]) { Clip = _clip, Colour = _colour, FullPalette = _palette, Brightness = _brightness, Ground = _ground };

    /// <summary>Watches the sprites for the option of smooth movement. It changes nothing: only <see cref="View"/> asks it.</summary>
    public SmoothMovement? Movement { get; set; }
    /// <summary>Gentler jumping (M6); null: the original.</summary>
    public JumpHelp? Jumps { get; set; }

    IEnumerable<DrawItem> Items(Sprite s) => Movement?.ShiftOf(s, Now) is { } shift && shift != default ? s.Items().Select(d => d with { ShiftX = shift.X, ShiftY = shift.Y }) : s.Items();

    public bool IsDark => _isDark;

    /// <summary>What a sprite is doing, for the development tools.</summary>
    public string Describe(int id) => !_sprites.TryGetValue(id, out var s) ? $"sprite {id} is not loaded"
        : $"sprite {id}: at {s.X},{s.Y} depth {s.Depth} {(s.Shown ? "shown" : "hidden")}, box {s.Box.Left},{s.Box.Top} to {s.Box.Right},{s.Box.Bottom}, pictures {string.Join(" ", s.PictureIds())}, frame {s.ShownFrame} next {s.NextFrame} ({s.First} to {s.Last}) every {s.FrameInterval}, moves every {s.MoveInterval}, {SpriteLayer.DescribePath(s)}";

    /// <summary>From where to where a shown sprite reaches to the sides, for checks.</summary>
    public (int Left, int Right)? WidthOf(int id) => _sprites.TryGetValue(id, out var s) && s.Shown ? (s.Box.Left, s.Box.Right) : null;

    /// <summary>Where a loaded sprite is, for checks.</summary>
    public (int X, int Y) PlaceOf(int id) => _sprites.TryGetValue(id, out var s) ? (s.X, s.Y) : default;

    void RegisterScreen()
    {
        Scripts.Register(0x02, Load);
        Scripts.Register(0x03, Unload);
        Scripts.Register(0x05, RunPath);
        Scripts.Register(0x06, SetBackground);
        Scripts.Register(0x0A, op => { FadeIn(op.U16(2)); return true; });
        Scripts.Register(0x0B, op => { if (_inStartScript) _fadeInAfterStart = false; FadeOut(op.U16(2)); return true; });
        Scripts.Register(0x18, SwapSprites);
        Scripts.Register(0x19, op => { if (Existing(op.U16(2)) is { } s) s.EndLoops = op.Byte(4) != 0; return true; }); // 9196, spr 67E4
        Scripts.Register(0x1C, op => { if (Existing(op.U16(2)) is { } s) Layer.SetDepth(s, Scripts.Value(op.U16(4))); return true; });
        Scripts.Register(0x28, op => { var s = Existing(op.U16(2)); Store(op.U16(4), s?.X ?? 0); Store(op.U16(6), s?.Y ?? 0); return true; });
        Scripts.Register(0x2A, op => { _clip = new Box(Scripts.Value(op.U16(2)), Scripts.Value(op.U16(4)), Scripts.Value(op.U16(6)), Scripts.Value(op.U16(8))); return true; });
        Scripts.Register(0x37, SpriteRectangle);
        Scripts.Register(0x3F, op => { if (LoadSprite(op.U16(2)) is { } s) Layer.SetPosition(s, Scripts.Value(op.U16(4)), Scripts.Value(op.U16(6)), relative: false); return true; });
        Scripts.Register(0x44, op => { Store(op.U16(2), IsShown(op.U16(4)) ? 1 : 0); return true; });
        Scripts.Register(0x47, StampSprite);
        Scripts.Register(0x4B, op => // 95EC
        {
            if (Existing(op.U16(2)) is not { } s) return true;
            // The original clears the first variable as if it were always a global one. A local one keeps what it held when the sprite
            // shows no picture, and the global variable 5118 + n becomes 0 instead.
            Data.SetGlobal(op.U16(4), 0);
            int at = 4;
            foreach (int id in s.PictureIds()) { Store(op.U16(at), id); at += 2; }
            return true;
        });
        Scripts.Register(0x32, op => // 73B0
        {
            var (x, y) = Geometry.RayToEdge(Scripts.Value(op.U16(6)), Scripts.Value(op.U16(8)), Scripts.Value(op.U16(0xA)), ReadBox(op, 0xC));
            Store(op.U16(2), x);
            Store(op.U16(4), y);
            return true;
        });
        Scripts.RegisterBuiltIn(114, a => // 1622; the first two arguments are addresses
        {
            if (a[3] != 0) (Data[(ushort)a[0]], Data[(ushort)a[1]]) = Geometry.OnLine((ushort)a[2], (ushort)a[3], a[4], a[5], a[6], a[7]);
            return null;
        });
        Scripts.RegisterBuiltIn(115, a => // 16D6
        {
            if (a[3] != 0) (Data[(ushort)a[0]], Data[(ushort)a[1]]) = Geometry.OnCurve((ushort)a[2], (ushort)a[3], a[4], a[5], a[6], a[7], a[8], a[9]);
            return null;
        });
        Scripts.RegisterBuiltIn(126, a => Geometry.Distance(a[0], a[1], a[2], a[3]));
        Scripts.Register(0x60, op => { _palette = File.ReadPalette(Scripts.ResourceId(op.U16(2))); return true; });
        Scripts.RegisterBuiltIn(68, a => (short)(IsShown(Interpreter.Literal(a[0])) ? 1 : 0));
        Scripts.RegisterBuiltIn(90, a => { var given = WithBeyond(a[1], a[2..]); if (IsSprite(a[0])) Layer.Do(LoadSprite(Interpreter.Literal(a[0])), a[1], given); return null; });
        Scripts.RegisterBuiltIn(91, a => { var given = WithBeyond(a[1], Jumps is { } jumps ? jumps.Steer(this, a) : a[2..]); if (IsSprite(a[0])) Layer.Append(LoadSprite(Interpreter.Literal(a[0])), a[1], given); return null; });
        Scripts.RegisterBuiltIn(101, a => CloneSprite((ushort)a[0]));
        Scripts.RegisterBuiltIn(102, a =>
        {
            // Any sprite is unloaded, also one that is not a copy (6796). Alcatraz leaves it to this to take a ghost away with its room
            int id = (ushort)a[0];
            if (id >= File.Resources.Count && !_clones.ContainsKey(id) || TypeOf(id) != ResourceType.Sprite) return null;
            RemoveSprite(id);
            _clones.Remove(id);
            return null;
        });
        Scripts.RegisterBuiltIn(108, a =>
        {
            if (a[0] == 0) Layer.Pause(null, a[1] != 0);
            else if (Existing(Interpreter.Literal(a[0])) is { } s) Layer.Pause(s, a[1] != 0);
            return null;
        });
    }

    // ---- Resources ----

    ResourceType TypeOf(int id) => _clones.ContainsKey(id) ? ResourceType.Sprite
        : (uint)id < (uint)File.Resources.Count ? File.Resources[id].Type : throw new InvalidDataException($"{File.Name}: there is no resource {id}");

    /// <summary>Only sprites and texts have a state of their own. Everything else is read when it is needed.</summary>
    bool Load(Op op)
    {
        ushort raw = op.U16(2);
        switch (TypeOf(Scripts.ResourceId(raw)))
        {
            case ResourceType.Sprite: LoadSprite(raw); break;
            case ResourceType.Text: Text(raw); break;
            default: Memory.Load(Scripts.ResourceId(raw)); break;
        }
        return true;
    }

    bool Unload(Op op)
    {
        int id = Scripts.ResourceId(op.U16(2));
        switch (TypeOf(id))
        {
            case ResourceType.Sprite: RemoveSprite(id); break;
            case ResourceType.Text: ForgetText(id); break;
            case ResourceType.Sound: EndSound(id); break;
            case ResourceType.Music: if (_music?.Id == id) StopMusic(); break;
            default: Memory.Forget(id); break;
        }
        return true;
    }

    Sprite? Existing(ushort raw) => _sprites.GetValueOrDefault(Scripts.ResourceId(raw));

    Bitmap8 Picture(int id)
    {
        if (_bitmaps.TryGetValue(id, out var b)) return b;
        return _bitmaps[id] = File.ReadBitmap(id);
    }

    /// <summary>
    /// Loading a picture took a while, so the original lets the sprites go on meanwhile, without their scripts (6C46, F4AC).
    /// Levels count on it: they start the platforms and measure them after the next picture. The original takes one pass before loading and
    /// one after every full 8 KB as long as something is left to read (res 7B0).
    /// </summary>
    void WhileLoading(int id)
    {
        const int Part = 0x2000;
        Loading?.Invoke(id);
        bool held = Layer.HoldsScripts;
        Layer.HoldsScripts = true;
        for (int left = File.Find(id, ResourceType.Bitmap).Size; left > 0; left -= Part) Layer.Tick();
        Layer.HoldsScripts = held;
    }

    void ISpriteHost.UsePicture(int part) { Memory.Load(part); Memory.Use(part); }
    void ISpriteHost.LeavePicture(int part) => Memory.Leave(part);

    /// <summary>Told when the sprites go on because something is loaded, for comparisons with the original.</summary>
    public Action<int>? Loading { get; set; }

    /// <summary>
    /// The steps 0x11 (intervals) and 0x12 (show a frame) can be given one value less than they take. The original reads it all the same
    /// (spr 5ED8, 5FAC: they count the sprite and the action as well), from what an earlier expression left behind. So a landing in
    /// Alcatraz begins with one frame of a picture that has nothing to do with it.
    /// </summary>
    ReadOnlySpan<short> WithBeyond(short action, ReadOnlySpan<short> given) =>
        action == 0x12 && given.Length == 0 || action == 0x11 && given.Length == 1 ? (short[])[.. given, Scripts.BeyondArguments] : given;

    /// <summary>The original loads what a script names only if it is a sprite, and otherwise does nothing (660A). The finale of Las Vegas names resource 0 when it is opened without having won.</summary>
    bool IsSprite(short number) => TypeOf(Scripts.ResourceId(Interpreter.Literal(number))) == ResourceType.Sprite;

    Sprite LoadSprite(ushort raw)
    {
        int id = Scripts.ResourceId(raw);
        if (_sprites.TryGetValue(id, out var sprite)) return sprite;
        var data = File.Bytes(File.Find(_clones.GetValueOrDefault(id, id), ResourceType.Sprite));
        var definition = SpriteDefinition.Read(data);
        var frames = new List<SpritePicture>();
        var atOnce = new List<int>();
        foreach (var member in definition.Members) // no file of the game names a member by a variable
        {
            int part = Scripts.ResourceId(member.Raw);
            if (!definition.LoadsLate) Memory.Load(part);
            if (Memory.Has(part)) { Memory.Use(part); atOnce.Add(part); }
            if (TypeOf(part) == ResourceType.Text) frames.Add(Text(member.Raw).Picture);
            else if (PictureFor(part) is { } picture) frames.Add(picture);
        }
        sprite = NewSprite(id, Scripts.Value(definition.Depth.Raw), frames, data);
        _sprites[id] = sprite;
        sprite.AtOnce.UnionWith(atOnce);
        Layer.Add(sprite);
        return sprite;
    }

    static Sprite NewSprite(int id, int depth, IReadOnlyList<SpritePicture> frames, ReadOnlySpan<byte> data) => new(id, depth, frames)
    {
        ClickScript = (ushort)(data[0] | data[1] << 8), ClickDisabled = data[14] != 0, HitsWholeBox = data[15] != 0, HitsWhenHidden = data[19] != 0,
    };

    SpritePicture? PictureFor(int part) => TypeOf(part) switch
    {
        ResourceType.Bitmap => new SpritePicture(part, () => { var b = Picture(part); return (b, b.HotspotX, b.HotspotY); }) { Part = part },
        ResourceType.PlacedImage => new SpritePicture(PictureOf(part), () => { var p = File.ReadPlacedImage(part); return (Picture(Scripts.ResourceId(p.Image.Raw)), p.HotspotX, p.HotspotY); }) { Part = part },
        _ => null,
    };

    int PictureOf(int placedImage) => Scripts.ResourceId(File.ReadPlacedImage(placedImage).Image.Raw);

    void RemoveSprite(int id)
    {
        if (!_sprites.Remove(id, out var sprite)) return;
        Layer.Remove(sprite);
        foreach (var member in SpriteDefinition.Read(File.Bytes(File.Find(_clones.GetValueOrDefault(id, id), ResourceType.Sprite))).Members) // 5B06
        {
            int part = Scripts.ResourceId(member.Raw);
            switch (TypeOf(part))
            {
                case ResourceType.Bitmap or ResourceType.PlacedImage: Memory.Leave(part); break;
                case ResourceType.Sound: EndSound(part); break;
                case ResourceType.Music: if (_music?.Id == part) StopMusic(); break;
            }
        }
        foreach (int text in _texts.Where(t => sprite.Frames.Contains(t.Value.Picture) && !_sprites.Values.Any(s => s.Frames.Contains(t.Value.Picture))).Select(t => t.Key).ToList())
            ForgetText(text);
    }

    short? CloneSprite(int id)
    {
        if (TypeOf(id) != ResourceType.Sprite) return 0;
        int copy = File.Resources.Count;
        while (_clones.ContainsKey(copy)) copy++;
        _clones[copy] = _clones.GetValueOrDefault(id, id);
        LoadSprite(Interpreter.Literal(copy));
        return (short)copy;
    }

    // ---- Sprites ----

    bool IsShown(ushort raw) => Existing(raw) is { Shown: true }; // 6A74

    bool SwapSprites(Op op) // EF9E
    {
        if (Existing(op.U16(2)) is not { } from) return true;
        if (Scripts.ResourceId(op.U16(4)) != from.Id)
        {
            Layer.HandOver(from, LoadSprite(op.U16(4)));
            if (op.Byte(0xA) != 0) RemoveSprite(from.Id);
        }
        RunPath(op.U16(4), op.U16(6), op.Byte(0xB) != 0);
        return Scripts.RunIfSet(op.U16(8));
    }

    bool RunPath(Op op) { RunPath(op.U16(2), op.U16(4), op.Byte(6) != 0); return true; }

    void RunPath(ushort spriteRaw, ushort path, bool hideFirst) // AB38
    {
        if (path == 0 && Existing(spriteRaw) == null) return;
        var sprite = LoadSprite(spriteRaw);
        if (hideFirst) Layer.Hide(sprite);
        if (path == 0) Layer.StopPath(sprite);
        else Layer.StartPath(sprite, File.Bytes(File.Find(Scripts.ResourceId(path), ResourceType.Path)));
    }

    bool SpriteRectangle(Op op)
    {
        if (Existing(op.U16(2)) is not { } s) return true;
        Store(op.U16(4), s.Box.Left);
        Store(op.U16(6), s.Box.Top);
        Store(op.U16(8), s.Box.Right);
        Store(op.U16(10), s.Box.Bottom);
        return true;
    }

    // ---- Background ----

    bool SetBackground(Op op)
    {
        int mode = op.U16(2);
        if (mode == 0 && op.U16(0xA) != 0 && Scripts.Value(op.U16(0xA)) is var kind and not 0) Scripts.ReportUnknown($"background transition {kind}");
        _background = mode == 0 ? BackgroundPicture(Scripts.ResourceId(op.U16(4))) : null;
        _ground = _background == null ? null : new Ground(_background);
        _colour = mode == 1 ? (byte)Scripts.Value(op.U16(8)) : (byte)0;
        Layer.PaintAll();
        return true;
    }

    /// <summary>A placed picture can be a background too; its hotspot does not count then (1A0).</summary>
    Bitmap8 BackgroundPicture(int id)
    {
        if (TypeOf(id) == ResourceType.PlacedImage) id = Scripts.ResourceId(File.ReadPlacedImage(id).Image.Raw);
        if (Memory.Has(id)) return Picture(id);
        WhileLoading(id); // each time again: a background is not kept
        return File.ReadBitmap(id);
    }

    bool StampSprite(Op op)
    {
        var sprites = op.U16(2) == 0 ? Layer.Sprites.ToList() : Existing(op.U16(2)) is { } one ? [one] : [];
        foreach (var s in sprites) Stamp(s, keep: op.Byte(4) != 0);
        return true;
    }

    void ISpriteHost.Stamp(Sprite sprite) => Stamp(sprite, keep: false);

    /// <summary>Puts what a sprite shows into the background for good. Unless it is kept, the sprite is then hidden and its path is over. Nothing happens to a hidden sprite, or without a background (spr 0426).</summary>
    public void Stamp(Sprite sprite, bool keep)
    {
        if (_background == null || !sprite.Shown) return;
        // Drawn on a copy: the picture itself may be shown again later.
        var b = _background = _background with { Pixels = (byte[])_background.Pixels.Clone() };
        int left = (ReferenceComposer.Width - b.Width) / 2 - ReferenceComposer.OriginX, top = (ReferenceComposer.Height - b.Height) / 2 - ReferenceComposer.OriginY;
        foreach (var item in sprite.Items())
        {
            _ground = _ground?.With(item);
            for (int y = 0; y < item.Picture.Height; y++)
                for (int x = 0; x < item.Picture.Width; x++)
                {
                    byte c = item.ColourAt(x, y);
                    int bx = item.Left + x - left, by = item.Top + y - top;
                    if (c != 0 && (uint)bx < (uint)b.Width && (uint)by < (uint)b.Height) b.Pixels[by * b.Width + bx] = c;
                }
        }
        if (keep) return;
        Layer.Hide(sprite);
        Layer.StopPath(sprite);
    }

    // ---- Fades (3F30, 3D42, 3E3C): the scripts wait for them, the sprites go on ----

    static int FadeSteps(int speed) => speed is >= 1 and <= 100 ? speed : 100;

    void FadeIn(int speed)
    {
        _fadeInAfterStart = true;
        if (!_isDark) return;
        int steps = FadedWithoutPalette(speed) ? 0 : FadeSteps(speed);
        for (int i = 1; i <= steps && !HasEnded; i++) FadeStep(i, steps);
        (_isDark, _brightness) = (false, (1, 1));
        Layer.PaintAll();
    }

    void FadeOut(int speed)
    {
        _fadeInAfterStart = false;
        if (_isDark) return;
        int steps = FadedWithoutPalette(speed) ? 0 : FadeSteps(speed);
        for (int i = steps - 2; i >= 0 && !HasEnded; i--) FadeStep(i, steps);
        (_isDark, _brightness) = (true, (0, 1));
    }

    /// <summary>
    /// For comparisons with the original side by side (M8). On a screen without a palette, and so under otvdm, the original fades with a growing or
    /// shrinking rectangle that never waits: 30 steps at full speed, with one pass over the sprites before each but the first (3D42, 3E3C, 3B56, 3BEA).
    /// </summary>
    public bool FadesWithoutPalette { get; set; }

    bool FadedWithoutPalette(int speed)
    {
        if (!FadesWithoutPalette) return false;
        bool held = Layer.HoldsScripts;
        Layer.HoldsScripts = true;
        for (int i = Math.Max(2, (FadeSteps(speed) * 30 + 50) / 100); i > 1; i--) Layer.Tick();
        Layer.HoldsScripts = held;
        return true;
    }

    bool _fading;

    void FadeStep(int part, int whole)
    {
        bool held = Layer.HoldsScripts;
        Layer.HoldsScripts = true;
        Layer.Tick();
        Layer.HoldsScripts = held;
        _brightness = (part, whole);
        _fading = true;
        for (int i = 0; i < FadeStepMilliseconds; i++) PassMillisecond();
        _fading = false;
    }
}
