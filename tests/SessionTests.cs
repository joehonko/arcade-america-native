using System.Diagnostics;
using System.Runtime.CompilerServices;
using ArcadeAmerica.Engine;
using ArcadeAmerica.Shell;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>The program without its window: the game on its own thread in real time, the engine's menu over it, saving and loading.</summary>
public sealed class SessionTests : IDisposable
{
    const int F5 = 0x74, F9 = 0x78, F10 = 0x79, Enter = 0x0D, Down = 0x28, Esc = 0x1B, RightKey = 0x27;

    readonly string _folder = Directory.CreateTempSubdirectory("aa-session").FullName;
    readonly List<Machine> _machines = [];
    readonly List<string> _events = [];
    readonly GameSession _session;
    readonly EngineOptions _options;
    readonly PlayerShell _shell;
    readonly SaveFolder _saves;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    bool _active = true;

    Machine Now => _machines[^1];

    public SessionTests()
    {
        var silent = new NoOutput();
        var options = _options = new EngineOptions(new MemorySettings());
        var bindings = new Bindings(options);
        var input = new GameInput(bindings);
        _saves = new SaveFolder(Path.Combine(_folder, "saves"));
        _session = new GameSession(() =>
        {
            var m = new Machine(new MachineSettings(GameFiles.Open, silent, silent, silent) { CanPlay = n => n == "ARCALC.BIN" });
            lock (_machines) _machines.Add(m);
            return m;
        }, GameFiles.Open, "ARCALC.BIN", input, on => _events.Add(on ? "silent" : "sound"));
        _shell = new PlayerShell(_session, input, options, bindings, _saves, () => "");
    }

    public void Dispose() { _session.Stop(); Directory.Delete(_folder, recursive: true); }

    void Run(int milliseconds) { for (long end = _clock.ElapsedMilliseconds + milliseconds; _clock.ElapsedMilliseconds < end; Thread.Sleep(5)) _shell.Update(_clock.ElapsedMilliseconds, _active); }
    void Until(Func<bool> what, int most = 30_000, [CallerLineNumber] int line = 0) // only against a hang: a busy computer can starve the game thread for seconds
    {
        for (long end = _clock.ElapsedMilliseconds + most; !what(); Thread.Sleep(5))
        {
            _shell.Update(_clock.ElapsedMilliseconds, _active);
            Assert.True(_clock.ElapsedMilliseconds < end, $"too late: waited {most} ms at line {line}");
            Assert.Null(_session.Error);
        }
    }
    void Key(int key) { _shell.KeyDown(key); Run(40); _shell.KeyUp(key); Run(40); }

    /// <summary>A save made with other game files is refused. The sounds that follow are still those of the game that goes on (M8: the program ended there).</summary>
    [SkippableFact]
    public void ARefusedSaveLeavesTheRunningGameAsItIs()
    {
        GameFiles.Open("ARCALC.BIN");
        Assert.Equal("", _session.FileName);
        _session.Start();
        Until(() => _session.Moment != null);
        var foreign = new SavedGame(DateTime.Now, "", [("ARCALC.BIN", "another")], new SmallPicture(1, 1, [0, 0, 0]), [1, 2, 3]);
        string? answer = null;
        _session.Load(foreign, a => answer = a ?? "loaded");
        Until(() => answer != null);
        Assert.Contains("another version of the game files", answer);
        Assert.False(Now.Scripts.HasFile); // the machine that was made for it
        Assert.Equal("ARCALC.BIN", _session.FileName);
    }

    /// <summary>A save made with "villains off" holds the setting itself; after loading, the option of today counts.</summary>
    [SkippableTheory, InlineData(false), InlineData(true)]
    public void VillainsFollowTheOptionAndNotTheSave(bool off)
    {
        const int VillainsOff = 5110;
        GameFiles.Open("ARCALC.BIN");
        var silent = new NoOutput();
        var before = new Machine(new MachineSettings(GameFiles.Open, silent, silent, silent)) { Rules = new GameRules(VillainsOff: !off) };
        before.Start("ARCALC.BIN");
        before.RunFor(5000);
        while (!before.CanSave) before.RunMillisecond();
        Assert.Equal(off ? 0 : 1, before.Data.GetGlobal(VillainsOff));
        (_options.Lives, _options.VillainsOff) = (Supply.Unlimited, off);
        _session.Start();
        Until(() => _session.Moment != null);
        string? answer = null;
        _session.Load(SavedGame.Of(before, GameFiles.Open), a => answer = a ?? "loaded");
        Until(() => answer != null);
        Assert.Equal("loaded", answer);
        int now = -1;
        void Ask() => _session.Do(m => { if (ReferenceEquals(m, Now)) now = m.Data.GetGlobal(VillainsOff); }); // the old machine may still answer
        Until(() => { Ask(); return now != -1; });
        Assert.Equal(off ? 1 : 0, now);
    }

    /// <summary>Alt+Enter while a name was typed also accepted it, and held down it flipped the display again and again.</summary>
    [Fact]
    public void AltEnterChangesTheDisplayOnceAndIsNoEnterForTheGame()
    {
        const int Alt = 0x12;
        bool Press(int key, bool alt = false) { _shell.KeyDown(key, alt: alt); return _shell.Character('\r'); } // as MonoGame tells of it: the key, then the character
        _shell.KeyDown(Alt, alt: true);
        for (int i = 0; i < 5; i++) Assert.False(Press(Enter, alt: true)); // held: Windows repeats it
        Assert.False(Press(Enter)); // Alt was let go first
        Assert.True(_options.FullScreen);
        _shell.KeyUp(Enter);
        _shell.KeyUp(Alt);
        Assert.False(Press(Enter, alt: true));
        Assert.False(_options.FullScreen);
        _shell.KeyUp(Enter);
        Assert.True(Press(Enter)); // one meant for the game
        Assert.False(_options.FullScreen);
    }

    /// <summary>Saves in the middle of a fade; returns when the save waits for the fade's end.</summary>
    void SaveWhileItCannot(Action<SavedGame?, string?> answer)
    {
        bool waits = false;
        void Try() => _session.Do(m => { if (!waits && !m.CanSave) { waits = true; _session.Save(answer); } });
        Until(() => { Try(); return Volatile.Read(ref waits); });
    }

    /// <summary>"It will be saved as soon as this change of scene is over": also when the player closes the window before that.</summary>
    [SkippableFact]
    public void ASaveThatWaitsForAFadeIsMadeBeforeTheProgramEnds()
    {
        GameFiles.Open("ARCALC.BIN");
        _session.Start();
        Until(() => _session.Moment != null);
        var answers = new List<string>();
        SaveWhileItCannot((game, problem) => { lock (answers) answers.Add(game != null ? "first" : problem!); });
        _session.Save((game, problem) => { lock (answers) answers.Add(game != null ? "second" : problem!); });
        _session.Hold(true); // the menu may be open
        _session.Stop();
        Assert.Equal(["first", "second"], answers);
    }

    [SkippableFact]
    public void ASaveThatWaitsWhenAnotherGameIsLoadedIsNotLostSilently()
    {
        GameFiles.Open("ARCALC.BIN");
        var silent = new NoOutput();
        var other = new Machine(new MachineSettings(GameFiles.Open, silent, silent, silent));
        other.Start("ARCALC.BIN");
        other.RunFor(5000);
        while (!other.CanSave) other.RunMillisecond();
        var saved = SavedGame.Of(other, GameFiles.Open);
        _session.Start();
        Until(() => _session.Moment != null);
        string? answer = null, loaded = null;
        SaveWhileItCannot((game, problem) => answer = game != null ? "saved" : problem);
        _session.Load(saved, a => loaded = a ?? "loaded");
        Until(() => loaded != null);
        Assert.Equal("loaded", loaded);
        Assert.NotNull(answer);
    }

    [SkippableFact]
    public void ThePlayerSavesStopsAndGoesOn()
    {
        GameFiles.Open("ARCALC.BIN");
        _session.Start();
        Until(() => _session.Moment != null);

        // The menu holds the game's time and silences it. Losing the focus meanwhile means nothing to the scripts, which would skip a scene
        _shell.KeyDown(F10);
        Until(() => _shell.IsMenuOpen);
        _shell.KeyUp(F10);
        Run(50);
        uint held = Now.Now;
        _active = false;
        Run(300);
        _active = true;
        Run(100);
        Assert.Equal(held, Now.Now);
        Assert.Equal(["silent"], _events);

        Key(Down);
        Key(Enter); // Save
        Key(Down);
        Key(Enter); // Slot 1, at once or after the fade that begins the level
        Until(() => _saves.Read(1).Game != null);
        if (_shell.IsMenuOpen) { Key(Esc); Key(Esc); }
        Assert.False(_shell.IsMenuOpen);
        Until(() => Now.Now > held + 200);
        Assert.Equal("sound", _events[^1]);

        // Quick save and quick load: a new machine at the moment of the save, which waits for the player
        uint before = Now.Now; // the save is made between these two readings, however slowly this thread runs
        _shell.KeyDown(F5);
        Until(() => _saves.Read(SaveSlot.Quick).Game != null);
        _shell.KeyUp(F5);
        uint saved = Now.Now;
        Run(500);
        _shell.KeyDown(F9);
        Until(() => _machines.Count == 2 && _session.IsHeld);
        _shell.KeyUp(F9);
        Run(100);
        Assert.InRange(Now.Now, before - 400, saved + 60);
        held = Now.Now;
        Run(200);
        Assert.Equal(held, Now.Now);
        Assert.Contains("press any button", _shell.Notice);
        _shell.KeyDown(RightKey); // a direction alone does not end the wait
        Run(100);
        Assert.Equal(held, Now.Now);
        _shell.KeyDown(0x20);
        Until(() => Now.Now > held + 100);

        // A save from other game files is refused, and the running game goes on
        var good = _saves.Read(1).Game!;
        _saves.Write(SaveSlot.Quick, good with { Files = [("ARCALC.BIN", "0000")] });
        Key(F9);
        Until(() => _shell.Notice?.Contains("another version of the game files") == true);
        Assert.False(_session.IsHeld);
        _saves.Write(SaveSlot.Quick, good with { State = good.State[..^500] });
        Key(F9);
        Until(() => _shell.Notice?.Contains("cannot be used") == true);
        var running = _machines[1]; // the later ones were only tried
        held = running.Now;
        Until(() => running.Now > held + 100);
        Assert.Null(_session.Error);
    }
}
