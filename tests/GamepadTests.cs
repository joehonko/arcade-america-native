using ArcadeAmerica.Engine;
using ArcadeAmerica.Shell;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>The game played through the gamepad's buttons, by the same way they take in the program.</summary>
public class GamepadTests
{
    sealed class Memory : ISettings
    {
        readonly Dictionary<(string, string), string> _all = [];
        public IEnumerable<string> Values => _all.Values;
        public string? Read(string section, string key) => _all.GetValueOrDefault((section, key));
        public void Write(string section, string key, string value) => _all[(section, key)] = value;
    }

    [ThreadStatic] static Memory? t_saved;

    static (Machine, GameInput, Bindings) New(string file, uint seed = 1)
    {
        var silent = new NoOutput();
        var saved = t_saved = new Memory();
        var m = new Machine(new MachineSettings(GameFiles.Open, silent, silent, saved) { Seed = seed, CanPlay = n => n is "ARCALC.BIN" or "ARCMAP.BIN" or "ARCSETUP.BIN" or "ARCADE.BIN" });
        var bindings = new Bindings(new EngineOptions(saved));
        var input = new GameInput(bindings);
        input.Attach(m, restored: false);
        m.Start(file);
        return (m, input, bindings);
    }

    /// <summary>Holds the buttons that stand for the automatic player's keys. The gamepad is read every 16 ms, as in the window.</summary>
    sealed class ByGamepad(Machine machine, GameInput input, Bindings bindings, bool stick) : Probe.IPlayable
    {
        const int Frame = 16;
        readonly Probe.PlayableEngine _engine = new(machine, machine.Now);
        readonly PadReader _reader = new();
        readonly HashSet<PadInput> _down = [];
        int _sinceRead;

        public int this[int global] => _engine[global];
        public (int X, int Y)? Place(int sprite) => _engine.Place(sprite);
        public long Time => _engine.Time;
        public Engine.Layout Layout => _engine.Layout;

        public void Key(int key, bool down)
        {
            var action = Bindings.All.First(a => !Bindings.IsEngineAction(a) && input.KeyOf(a) == key);
            var button = bindings.PadOf(action) is { Count: > 1 } two && stick ? two[1] : bindings.PadOf(action)[0];
            if (down) _down.Add(button); else _down.Remove(button);
            Read();
        }

        void Read()
        {
            float On(PadInput p) => _down.Contains(p) ? 0.9f : 0;
            var buttons = _down.Where(p => p < PadInput.LeftTrigger).Aggregate(PadInput.None, (a, b) => a | b);
            input.Pad(_reader.Read(new PadState(buttons, On(PadInput.StickRight) - On(PadInput.StickLeft), On(PadInput.StickUp) - On(PadInput.StickDown), LeftTrigger: On(PadInput.LeftTrigger), RightTrigger: On(PadInput.RightTrigger))), machine.Now);
            _sinceRead = 0;
        }

        public void Wait(int milliseconds)
        {
            for (; milliseconds > 0; milliseconds--)
            {
                machine.RunMillisecond();
                if (++_sinceRead >= Frame) Read();
            }
        }
    }

    [SkippableTheory, InlineData(false, false), InlineData(true, false), InlineData(false, true)]
    public void AlcatrazCanBeFinishedOnAGamepad(bool stick, bool mallet)
    {
        var (m, input, bindings) = New("ARCALC.BIN");
        if (mallet) m.Data.SetGlobal(5031, 0);
        var pilot = new Probe.Pilot(new ByGamepad(m, input, bindings, stick), _ => { }) { Deadline = 600_000, ShootsWithin = mallet ? 300 : 220, StopsWithin = mallet ? 250 : 150 };
        Assert.True(mallet ? pilot.PlayWithMallet() : pilot.PlayDirect());
    }

    static void Press(Machine m, GameInput input, PadInput what, uint then = 500)
    {
        input.Pad(what, m.Now);
        m.RunFor(80);
        input.Pad(0, m.Now);
        m.RunFor(then);
    }

    static void Until(Machine m, Func<bool> what, uint most)
    {
        uint end = m.Now + most;
        while (!what() && m.Now < end) m.RunMillisecond();
        Assert.True(what(), $"not after {most} ms in {m.File.Name}");
    }

    /// <summary>Intro, menu, map and the beginning of the level with nothing but the gamepad.</summary>
    [SkippableFact]
    public void TheWayFromTheIntroIntoTheLevelNeedsOnlyTheGamepad()
    {
        var (m, input, _) = New("ARCADE.BIN");
        for (int i = 0; i < 60 && m.File.Name == "ARCADE.BIN"; i++) Press(m, input, PadInput.A, 2000);
        Assert.Equal("ARCSETUP.BIN", m.File.Name);
        Until(m, () => m.ClickTargets().Count > 0, 60_000);
        m.RunFor(3000);
        var seen = new HashSet<int>();
        for (int i = 0; i < 12; i++)
        {
            Press(m, input, i < 6 ? PadInput.DPadDown : PadInput.DPadUp, 200);
            if (m.TargetAt(m.Pointer.X, m.Pointer.Y) is { } t) seen.Add(t.Sprite);
        }
        Assert.True(seen.Count >= 4, $"only {seen.Count} of {m.ClickTargets().Count} entries can be reached");
        for (int i = 0; i < 8; i++) Press(m, input, PadInput.DPadUp, 200); // the first entry starts a new game
        for (int i = 0; i < 40 && m.File.Name != "ARCMAP.BIN"; i++) Press(m, input, PadInput.A, 2000);
        Assert.Equal("ARCMAP.BIN", m.File.Name);
        Until(m, () => m.UsesSticks, 120_000);
    }

    /// <summary>Game over with enough points: the name for the high scores is spelled with up and down.</summary>
    [SkippableFact]
    public void ANameForTheHighScoresCanBeSpelled()
    {
        var (m, input, _) = New("ARCALC.BIN");
        Until(m, () => m.UsesSticks, 60_000);
        m.RunFor(3000);
        m.Data.SetGlobal(5029, 5000); // points
        m.Data.SetGlobal(5105, 1); // the last life
        m.Data.SetGlobal(5101, 1); // one second left
        Until(m, () => m.IsTyping, 60_000);
        m.RunFor(500);
        while (m.Typed.Length > 0) Press(m, input, PadInput.B, 100);
        Press(m, input, PadInput.DPadUp, 100);
        Assert.Equal("A", m.Typed);
        Press(m, input, PadInput.DPadDown, 100);
        Assert.Equal("B", m.Typed);
        Press(m, input, PadInput.A, 100);
        Press(m, input, PadInput.StickUp, 100);
        Press(m, input, PadInput.DPadRight, 100);
        Assert.Equal("BAA", m.Typed);
        Press(m, input, PadInput.B, 100);
        Press(m, input, PadInput.Start, 100);
        Assert.False(m.IsTyping);
        m.RunFor(5000);
        Assert.Contains("BA", t_saved!.Values.SelectMany(v => new[] { v, TextFormat.Decode(v, 'A') }));
    }

    /// <summary>The results card after the level: its buttons are reached and OK leads on to the map.</summary>
    [SkippableFact]
    public void TheResultsCardIsLeftWithTheGamepad()
    {
        var (m, input, bindings) = New("ARCALC.BIN");
        var pilot = new Probe.Pilot(new ByGamepad(m, input, bindings, stick: true), _ => { }) { Deadline = 600_000, ShootsWithin = 220, StopsWithin = 150 };
        Assert.True(pilot.PlayDirect());
        for (int i = 0; i < 60 && m.File.Name == "ARCALC.BIN"; i++) Press(m, input, PadInput.A, 3000);
        Assert.Equal("ARCMAP.BIN", m.File.Name);
    }

    /// <summary>The game's own SAVE on the results card: slot, name and back, with the gamepad only.</summary>
    [SkippableFact]
    public void TheGamesOwnSaveOnTheResultsCardWorksWithTheGamepad()
    {
        const int SaveButton = 106;
        var (m, input, bindings) = New("ARCALC.BIN");
        var pilot = new Probe.Pilot(new ByGamepad(m, input, bindings, stick: false), _ => { }) { Deadline = 600_000, ShootsWithin = 220, StopsWithin = 150 };
        Assert.True(pilot.PlayDirect());
        Until(m, () => !m.UsesSticks && m.ClickTargets().Any(t => t.Sprite == SaveButton), 120_000);
        m.RunFor(2000);
        for (int i = 0; i < 4 && m.TargetAt(m.Pointer.X, m.Pointer.Y)?.Sprite != SaveButton; i++) Press(m, input, PadInput.DPadLeft);
        Assert.Equal(SaveButton, m.TargetAt(m.Pointer.X, m.Pointer.Y)?.Sprite);
        Press(m, input, PadInput.A, 3000);
        Press(m, input, PadInput.DPadDown); // the second slot
        Press(m, input, PadInput.A, 3000);
        Assert.True(m.IsTyping, "no name is asked for");
        Press(m, input, PadInput.A, 200);
        Press(m, input, PadInput.Start, 5000);
        Assert.False(m.IsTyping);
        Assert.Equal("A", t_saved!.Read("Arcade America", "SaveGame2Name"));
        Assert.Equal(19, t_saved.Read("Arcade America", "SaveGame2Info")?.Length);
    }

    /// <summary>What was pressed in the engine's menu does not reach the game, and what was let go there is let go.</summary>
    [SkippableFact]
    public void NothingLeaksOutOfTheEnginesMenu()
    {
        var (m, input, _) = New("ARCALC.BIN");
        Until(m, () => m.UsesSticks, 60_000);
        input.Key(0x27, true);
        input.Pad(PadInput.X, m.Now);
        m.RunFor(50);
        Assert.Equal([0x27, 'Z'], m.KeysDown.Order().ToArray());
        input.Resume([0x0D], PadInput.A, takeOver: false); // both let go, the menu closed with Enter or A
        input.Pad(PadInput.A, m.Now);
        m.RunFor(50);
        Assert.Empty(m.KeysDown);
        input.Pad(0, m.Now);
        input.Pad(PadInput.A, m.Now);
        m.RunFor(50);
        Assert.Equal(['C'], m.KeysDown.ToArray());

        input.Resume([0x27, 0x20], 0, takeOver: true); // after loading: the direction counts, the key that ended the wait does not
        m.RunFor(50);
        Assert.Equal([0x27], m.KeysDown.ToArray());
    }

    /// <summary>"Input: JoyStick" in the original's Options leads to the same keys, so nobody is left without controls.</summary>
    [SkippableFact]
    public void TheOriginalsJoystickSettingKeepsTheControls()
    {
        static int Walk(short kind)
        {
            var (m, input, _) = New("ARCALC.BIN");
            for (int i = 0; i < 60_000 && !m.UsesSticks; i++) m.RunMillisecond();
            const int Input = 635, SetUpInput = 1806;
            m.Data.SetGlobal(Input, kind);
            m.Scripts.Call(Vm.Interpreter.Literal(SetUpInput), 0, [Vm.Interpreter.Literal(1)]);
            m.RunFor(100);
            int before = m.Data.GetGlobal(4391);
            input.Pad(PadInput.DPadRight, m.Now);
            m.RunFor(600);
            return m.Data.GetGlobal(4391) - before;
        }
        const short Joystick = 1, Keyboard = 3;
        Assert.True(Walk(Keyboard) > 20);
        Assert.Equal(Walk(Keyboard), Walk(Joystick));
    }
}
