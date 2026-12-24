using ArcadeAmerica.Formats;
using ArcadeAmerica.Vm;

namespace ArcadeAmerica.Engine;

/// <summary>What the machine needs from the program around it.</summary>
public sealed record MachineSettings(Func<string, GameFile> OpenFile, IAudioOutput Audio, ITextRenderer Text, ISettings Saved)
{
    /// <summary>The seed of the random numbers; the original takes the time of day.</summary>
    public uint Seed { get; init; } = 1;
    /// <summary>The clock the scripts can read.</summary>
    public Func<DateTime> Clock { get; init; } = () => DateTime.Now;
    /// <summary>Files whose scripts the engine does not know well enough yet. The machine goes to the menu instead.</summary>
    public Func<string, bool> CanPlay { get; init; } = _ => true;
}

/// <summary>
/// The running game: it opens a file, runs its start script and then goes round the original's main loop (exe, seg 2 at 0). The
/// original goes round as fast as it can and takes every time from the clock; this one goes round once for each millisecond of its own
/// clock, so that the same input always gives the same result. Nothing here knows about windows or threads.
/// </summary>
public sealed partial class Machine : ISpriteHost
{
    /// <summary>The file the original starts with.</summary>
    public const string FirstFile = "ARCADE.BIN";
    const string MenuFile = "ARCSETUP.BIN";
    const int StartScript = 0, StandardFadeSpeed = 100;

    readonly MachineSettings _settings;
    readonly Dictionary<string, byte[]> _savedVariables = new(StringComparer.OrdinalIgnoreCase);
    string? _previousFile, _nextFile;
    ushort _runOnce;

    public Interpreter Scripts { get; }
    public SpriteLayer Layer { get; }
    public DataSegment Data => Scripts.Data;
    public GameFile File => Scripts.File;
    public uint Now { get; private set; }
    /// <summary>True when the scripts ended the program.</summary>
    public bool HasEnded { get; private set; }
    /// <summary>Called after each millisecond of the machine's clock, also while a fade holds the scripts. A window waits here.</summary>
    public Action? AfterMillisecond { get; set; }
    /// <summary>Told when the game asked for a file that cannot be played yet.</summary>
    public Action<string>? NotPlayable { get; set; }
    public Action<string> Log { get => Scripts.Log; set => Scripts.Log = value; }

    public Machine(MachineSettings settings)
    {
        _settings = settings;
        Scripts = new Interpreter(() => Now, settings.Seed);
        Layer = new SpriteLayer(this);
        Now = 1000; // 0 means "not set yet" in the sprites' timing
        RegisterGeneral();
        RegisterScreen();
        RegisterInput();
        RegisterAudio();
        RegisterTexts();
        RegisterCollisions();
    }

    // System variables the scripts read (g5001 and up are shared by all files)
    const int LastButton = 5001, ScreenWidth = 5003, ScreenHeight = 5004, MouseX = 5005, MouseY = 5006, ClickX = 5007, ClickY = 5008,
        RunMode = 5011, AudioState = 5012, Processor = 5013, Always1 = 5014, AlsoAlways1 = 5015, Joysticks = 5016, CurrentSprite = 5017;

    /// <summary>For comparisons (M8): starts at a file with the variables that all files share as the original has them, screen size and all.</summary>
    public void Start(string file, Func<int, short> shared)
    {
        for (int n = LastButton; n <= LastShared; n++) Data.SetGlobal(n, shared(n));
        Open(file);
    }

    const int LastShared = 5521;

    /// <summary>Starts the game at a file: the first one, or another one for tests.</summary>
    public void Start(string file = FirstFile)
    {
        Data.SetGlobal(ScreenWidth, ReferenceComposer.Width);
        Data.SetGlobal(ScreenHeight, ReferenceComposer.Height);
        Data.SetGlobal(AudioState, 1);
        Data.SetGlobal(Processor, 4);
        Data.SetGlobal(Always1, 1);
        Data.SetGlobal(AlsoAlways1, 1);
        if (LocationOf(file) is > 0 and var location)
        {
            foreach (var (variable, value) in NewGame) Data.SetGlobal(variable, value);
            Data.SetGlobal(Location, location);
        }
        SendVolumes(); // as the player left them the last time
        Open(file);
    }

    const int Location = 5104;

    /// <summary>The files of the locations in the game's order (script 587 and the map's 6275), with the second files of three of them.</summary>
    static readonly (string File, int Location)[] Locations =
    [
        ("ARCALC.BIN", 1), ("ARCVEG.BIN", 2), ("ARCCAN.BIN", 3), ("ARCRUS.BIN", 4), ("ARCOKL.BIN", 5), ("ARCOKL1.BIN", 5), ("ARCALA.BIN", 6),
        ("ARCMAR.BIN", 7), ("ARCMIA.BIN", 8), ("ARCMIA1.BIN", 8), ("ARCWAS.BIN", 9), ("ARCNEW.BIN", 10), ("ARCNEW1.BIN", 10), ("ARCWOO.BIN", 11),
    ];

    /// <summary>The number of the location a file belongs to (g5104); 0 for the intro, the menu and the map.</summary>
    public static int LocationOf(string file) => Locations.FirstOrDefault(l => l.File.Equals(file, StringComparison.OrdinalIgnoreCase)).Location;

    /// <summary>
    /// What the menu and the map leave for the first level (ARCMAP script 6254, ARCSETUP's standard options): a level that finds no location
    /// in g5104 goes back to the intro. Used when a level is started directly, for tests and work on the engine.
    /// </summary>
    static readonly (int Variable, int Value)[] NewGame =
    [
        (5105, 5), (5106, 4), (5108, 10), // lives, health, ammunition
        (5109, 3), // input: keyboard
        (5031, 1), // difficulty: normal
        (5101, 600), // countdown; the second files of a location go on with that of the first
        (5094, 2), // music from the game's files
        (5091, 9), (5092, 0), (5093, 0), // time until the show
        (5028, 0), (5098, 0), (5100, 0), (5103, 0), (5034, 0),
    ];

    /// <summary>Ends all scripts as soon as possible; the window is closing.</summary>
    public void Stop() => (Scripts.Aborted, HasEnded) = (true, true);

    public void RunFor(uint milliseconds)
    {
        for (uint end = Now + milliseconds; Now < end && !HasEnded;) RunMillisecond();
    }

    /// <summary>One round of the main loop: one message, then everything that is due, in the original's order.</summary>
    public void RunMillisecond()
    {
        HandleOneMessage();
        if (!Paused && !IsAsleep)
        {
            Layer.Tick();
            Scripts.RunTimers();
            RunStickTimers();
            CheckPairs();
            EndSounds();
            Scripts.RunPostedCalls();
        }
        PassMillisecond();
    }

    void PassMillisecond()
    {
        Now++;
        Movement?.Watch(Layer.Sprites, _ground?.Picture, Now);
        Jumps?.Watch(this);
        AfterMillisecond?.Invoke();
    }

    // ---- Files (C6FC, C586) ----

    void Open(string name)
    {
        var file = _settings.OpenFile(name);
        (_clickRectangles, _hotspots, _hotspot) = ([], [], -1);
        _keys.Clear();
        _pairs.Clear();
        ClearSticks();
        (_mouseScript, _keyFilter, _pauseScript, _activationScript, _focusScript, _runOnce, _textInput) = (0, 0, 0, 0, 0, 0, 0);
        _cursor = 1;
        Scripts.Open(file);
        _bitmaps.Clear(); Memory.Clear(); _sprites.Clear(); _texts.Clear(); _clones.Clear();
        if (!_savedStrings.TryGetValue(name, out var strings)) _savedStrings[name] = strings = new StringStore(file);
        _strings = strings;
        Data.ClearPerFile();
        if (_savedVariables.TryGetValue(name, out var saved)) Data.LoadPerFile(saved);
        else foreach (var (variable, value) in file.InitialVariables) Data.SetGlobal(variable, value);
        _palette = file.DefaultPalette;
        (_isDark, _fadeInAfterStart, _inStartScript) = (true, true, true);
        Scripts.Run(Interpreter.Literal(StartScript));
        _inStartScript = false;
        if (_fadeInAfterStart) FadeIn(StandardFadeSpeed);
    }

    /// <summary>
    /// The original can keep one sprite on the screen meanwhile, as a loading picture (C6FC, 6938, 6194). No file of the game uses that: all
    /// 0x12 operations let go of it, and the sprites marked for it (one in each level) bring no colours of their own.
    /// </summary>
    void SwitchFile(string name)
    {
        _nextFile = null;
        if (!_settings.CanPlay(name)) // the rest of the game comes with later milestones; the menu is the place to go on from
        {
            NotPlayable?.Invoke(name);
            name = MenuFile;
        }
        string current = File.Name;
        _savedVariables[current] = Data.SavePerFile();
        _previousFile = current;
        StopMusic();
        FadeOut(StandardFadeSpeed);
        StopAllSounds();
        Layer.Clear();
        (_background, _ground, _clip) = (null, null, null);
        Open(name);
    }

    bool RunFile(Op op)
    {
        if (op.Byte(0x13) != 0) // back to the file before this one; the first file has none, and that ends the game
        {
            if (_previousFile == null) HasEnded = true; else AskForFile(_previousFile);
            return true;
        }
        AskForFile(FileName(op));
        return true;
    }

    static string FileName(Op op)
    {
        int length = 0;
        while (length < 0x10 && op.Byte(2 + length) != 0) length++;
        return System.Text.Encoding.Latin1.GetString(op.Code, op.At + 2, length);
    }

    /// <summary>The switch itself is a message of the original to itself (0x4C9): it waits for the next round, and for the messages that came before. Keys and typing end at once (93F8).</summary>
    void AskForFile(string name)
    {
        (_nextFile, _messagesBeforeSwitch) = (name, _input.Count + (_runOnce != 0 ? 1 : 0));
        _keys.Clear();
        if (_textInput != 0) EndTyping(cancel: true);
        foreach (var sound in _playing.Values) sound.DoneScript = 0;
    }

    void RegisterGeneral()
    {
        Scripts.Register(0x0D, _ => HasEnded = true);
        Scripts.Register(0x12, RunFile);
        Scripts.Register(0x15, op => { (_runOnce, _messagesBeforeOnce) = (op.U16(2), _input.Count + (_nextFile != null ? 1 : 0)); return true; });
        Scripts.Register(0x46, ReadClock);
        Scripts.RegisterBuiltIn(46, a =>
        {
            int low = Math.Min(a[0], a[1]), high = Math.Max(a[0], a[1]);
            return (short)(low + Scripts.Random.Next() % (high - low + 1));
        });
        Scripts.RegisterBuiltIn(98, a => (short)Math.Abs((int)a[0]));
        Scripts.RegisterBuiltIn(109, a => { PauseTimers(a[0] != 0); return null; });
        Scripts.RegisterBuiltIn(144, _ => 95); // the Windows version, 95 or 31. Under otvdm the original sees 95 too
    }

    bool ReadClock(Op op)
    {
        var t = _settings.Clock();
        Store(op.U16(2), t.Hour);
        Store(op.U16(4), t.Minute);
        Store(op.U16(6), t.Second);
        Store(op.U16(8), t.Millisecond / 10);
        return true;
    }

    /// <summary>Stores a result in the variable an operand names; 0 means that nobody wants it.</summary>
    void Store(ushort variable, int value) { if (variable != 0) Data[Data.Address(variable)] = (short)value; }

    // ---- What sprite paths ask for ----

    short ISpriteHost.Value(ushort operand) => Scripts.Value(operand);
    void ISpriteHost.ReportUnknown(string what) => Scripts.ReportUnknown(what);

    void ISpriteHost.RunPathScript(Sprite sprite, byte[] step) // CE06
    {
        if (Scripts.Aborted) return;
        Data.SetGlobal(CurrentSprite, sprite.Id);
        switch (step[0])
        {
            case 0x14: break; // lets go of the loading picture, see SwitchFile. No path of the game has this step
            case 0x15: Scripts.RunSingle(step[4..]); break;
            case 0x16:
                var op = new Op(step, 0);
                var arguments = new ushort[op.U16(4)];
                for (int i = 0; i < arguments.Length; i++) arguments[i] = op.U16(6 + 2 * i);
                Scripts.Call(op.U16(2), 0, arguments); // CD10: the arguments go into the locals of whatever script runs now
                break;
        }
    }
}
