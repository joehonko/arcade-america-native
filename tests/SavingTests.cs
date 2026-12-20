using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using ArcadeAmerica.Vm;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>
/// Saving at any moment and going on in a new engine must give exactly the same game as not saving. "The same" is taken at its word: the
/// complete state, byte by byte, and every change of a script variable on the way.
/// </summary>
public class SavingTests
{
    sealed record Run(List<(uint Time, InputEvent Event)> Events, Action<Machine> Begin, uint Seed, uint End);

    static readonly DateTime Noon = new(2026, 12, 13, 12, 0, 0);

    static Machine New(uint seed, NoOutput? output = null, IAudioOutput? audio = null)
    {
        output ??= new NoOutput();
        // The scripts' clock goes with the machine, not with the time of the test
        Machine m = null!;
        return m = new Machine(new MachineSettings(GameFiles.Open, audio ?? output, output, output)
        {
            Seed = seed, Clock = () => Noon.AddMilliseconds(m.Now), CanPlay = n => n is "ARCALC.BIN" or "ARCMAP.BIN" or "ARCSETUP.BIN" or "ARCADE.BIN",
        });
    }

    static byte[] State(Machine m) { var s = new MemoryStream(); m.SaveState(s); return s.ToArray(); }

    /// <summary>Goes on to a time with the keys of the run. Returns a number made of every change of a variable, in order.</summary>
    static long Continue(Machine m, Run run, uint to)
    {
        long changes = 17;
        m.Data.Written = (address, value) => changes = changes * 1000003 + address * 65537L + (ushort)value;
        int next = run.Events.FindIndex(e => e.Time >= m.Now);
        while (m.Now < to)
        {
            for (; next >= 0 && next < run.Events.Count && run.Events[next].Time <= m.Now; next++) m.Send(run.Events[next].Event);
            m.RunMillisecond();
        }
        m.Data.Written = null;
        return changes;
    }

    static void ToAMomentForSaving(Machine m) => Assert.True(m.CanSave); // between two rounds there is always one; fades hold RunMillisecond itself

    /// <summary>Saves at many moments of a run, restores each one into a new machine and lets it play on.</summary>
    static HashSet<(string File, int Room)> Check(Run run, IReadOnlyList<uint> moments, uint playOn)
    {
        var whole = New(run.Seed);
        run.Begin(whole);
        var places = new HashSet<(string, int)>();
        var saves = new List<(uint Time, byte[] State)>();
        var between = new List<long>();
        foreach (uint moment in moments)
        {
            between.Add(Continue(whole, run, moment));
            ToAMomentForSaving(whole);
            saves.Add((whole.Now, State(whole)));
            places.Add((whole.File.Name, whole.Data.GetGlobal(5028)));
        }
        for (int i = 0; i < saves.Count; i++)
        {
            var m = New(99); // another seed: the saved one must win
            m.RestoreState(new MemoryStream(saves[i].State));
            Assert.Equal(saves[i].Time, m.Now);
            Assert.True(saves[i].State.AsSpan().SequenceEqual(State(m)), $"state changed by saving at {saves[i].Time}");
            m.View();
            for (int j = i + 1; j < saves.Count && saves[j - 1].Time < saves[i].Time + playOn; j++)
            {
                Assert.True(between[j] == Continue(m, run, moments[j]), $"variables differ between {saves[j - 1].Time} and {saves[j].Time} after a save at {saves[i].Time}");
                Assert.True(Difference(saves[j].State, State(m)) == null, $"{Difference(saves[j].State, State(m))} at {saves[j].Time} after a save at {saves[i].Time}");
            }
        }
        return places;
    }

    /// <summary>Says in which part two states differ, or null.</summary>
    static string? Difference(byte[] a, byte[] b)
    {
        int at = a.AsSpan().CommonPrefixLength(b);
        if (at == a.Length && at == b.Length) return null;
        string[] parts = ["variables", "scripts", "timers", "posted calls", "input", "sticks", "screen", "typing", "sound", "end"];
        var last = parts.Select(p => (Part: p, At: a.AsSpan(0, at).LastIndexOf([(byte)p.Length, .. System.Text.Encoding.ASCII.GetBytes(p)]))).MaxBy(p => p.At);
        return $"the states ({a.Length} and {b.Length} bytes) differ {at - last.At} bytes into '{last.Part}': {Convert.ToHexString(a.AsSpan(at, Math.Min(12, a.Length - at)))} and {Convert.ToHexString(b.AsSpan(at, Math.Min(12, b.Length - at)))}";
    }

    static List<uint> Moments(int seed, uint from, uint to, uint apart)
    {
        var random = new Random(seed);
        var all = new List<uint>();
        for (uint t = from; t < to; t += (uint)random.Next(1, (int)(2 * apart))) all.Add(t);
        return all;
    }

    sealed class Recorder(Machine machine, List<(uint, InputEvent)> events) : Probe.IPlayable
    {
        readonly Probe.PlayableEngine _engine = new(machine, machine.Now);
        public int this[int global] => _engine[global];
        public void Key(int key, bool down) { events.Add((machine.Now, new InputEvent(down ? InputKind.KeyDown : InputKind.KeyUp, key))); _engine.Key(key, down); }
        public void Wait(int milliseconds) => _engine.Wait(milliseconds);
        public (int X, int Y)? Place(int sprite) => _engine.Place(sprite);
        public long Time => _engine.Time;
        public Engine.Layout Layout => _engine.Layout;
    }

    /// <summary>The automatic player finishes Alcatraz; then its keys are played again, with saves about every second from the first room to the results.</summary>
    [SkippableTheory, InlineData(false), InlineData(true)]
    [Trait("Category", "Slow")]
    public void AlcatrazGoesOnExactlyAfterASaveAtAnyMoment(bool mallet)
    {
        void Begin(Machine m) { m.Start("ARCALC.BIN"); if (mallet) m.Data.SetGlobal(5031, 0); }
        var first = New(1);
        Begin(first);
        uint start = first.Now;
        var events = new List<(uint, InputEvent)>();
        var pilot = new Probe.Pilot(new Recorder(first, events), _ => { }) { Deadline = 600_000, ShootsWithin = mallet ? 300 : 220, StopsWithin = mallet ? 250 : 150 };
        Assert.True(mallet ? pilot.PlayWithMallet() : pilot.PlayDirect());
        var run = new Run(events, Begin, 1, first.Now);
        var places = Check(run, Moments(5, start, run.End, 1000), 4000);
        int[] rooms = mallet ? [0, 1, 2, 3, 6, 7] : [0, 1, 2, 3, 7];
        Assert.Superset(rooms.Select(r => ("ARCALC.BIN", r)).ToHashSet(), places);
    }

    [SkippableTheory, InlineData(0), InlineData(1), InlineData(2), InlineData(3), InlineData(4), InlineData(5), InlineData(6)]
    public void RandomPlayGoesOnExactlyInEveryRoom(int room)
    {
        int[] keys = [37, 38, 39, 40, 90, 67, 16, 88, 37, 39, 37, 39, 'P', 13, 112, 113, 0x13, 0x13];
        var random = new Random(room);
        var events = new List<(uint, InputEvent)>();
        void Begin(Machine m)
        {
            m.Start("ARCALC.BIN");
            m.RunFor(500);
            m.Send(new InputEvent(InputKind.Focus, 1));
            m.RunFor(14_000);
            if (room > 0) m.Scripts.Call(Interpreter.Literal(2434 + room), 0, []);
        }
        var probe = New(1);
        Begin(probe);
        uint start = probe.Now, end = start + 40_000;
        for (uint t = start; t < end; t += (uint)random.Next(20, 250))
        {
            int key = keys[random.Next(keys.Length)];
            events.Add((t, new InputEvent(InputKind.KeyDown, key)));
            events.Add((t + (uint)random.Next(20, 600), new InputEvent(InputKind.KeyUp, key)));
        }
        events.Sort((a, b) => a.Item1.CompareTo(b.Item1));
        var places = Check(new Run(events, Begin, 1, end), Moments(room, start, end, 700), 3000);
        Assert.Contains(("ARCALC.BIN", room), places);
    }

    sealed class Heard : IAudioOutput
    {
        public readonly List<string> Log = [];
        public void PlaySound(int id, SoundClip clip, int repeats, int fadeOut, double from = 0) => Log.Add($"sound {id} repeats {repeats} from {from}");
        public void StopSound(int id) => Log.Add($"stop {id}");
        public void PlayMusic(MusicTrack track, int repeats, double from = 0) => Log.Add($"music {track.Milliseconds} from {from}");
        public void StopMusic() => Log.Add("no music");
        public void Pause(bool on) => Log.Add($"pause {on}");
        public void SetVolume(int sound, int music) => Log.Add($"volume {sound} {music}");
    }

    /// <summary>The menu's music and the opening speech go on at the moment of the save, and are silent until the state is taken over.</summary>
    [SkippableFact]
    public void SoundsAndMusicGoOnWhereTheyWere()
    {
        var before = new Heard();
        var m = New(1, audio: before);
        m.Start("ARCSETUP.BIN");
        while (!before.Log.Exists(l => l.StartsWith("music"))) m.RunMillisecond();
        uint began = m.Now;
        m.RunFor(5000);
        var after = new Heard();
        var n = New(1, audio: after);
        n.RestoreState(new MemoryStream(State(m)));
        Assert.Empty(after.Log);
        n.ResumeAudio();
        string music = Assert.Single(after.Log, l => l.StartsWith("music"));
        Assert.Equal(before.Log.Last(l => l.StartsWith("music")).Split(' ')[1], music.Split(' ')[1]);
        Assert.InRange(double.Parse(music.Split(' ')[3]), m.Now - began, m.Now - began + 1500); // the scripts start it before the fade, which holds the last round

        m = New(1, audio: before);
        m.Start("ARCALC.BIN");
        before.Log.Clear();
        while (!before.Log.Exists(l => l.StartsWith("sound"))) m.RunMillisecond();
        m.RunFor(300);
        after.Log.Clear();
        n = New(1, audio: after);
        n.RestoreState(new MemoryStream(State(m)));
        n.ResumeAudio();
        Assert.Contains(after.Log, l => l.StartsWith(before.Log.Last(b => b.StartsWith("sound")).Split(" from")[0]) && double.Parse(l.Split("from ")[1]) is > 290 and < 2000);
    }

    /// <summary>From the intro over the menu, Options, a list, the map and back into the level: the other files, texts, typing and file changes.</summary>
    [SkippableFact]
    public void TheIntroTheMenuAndTheMapGoOnExactly()
    {
        var events = new List<(uint, InputEvent)>();
        uint t = 20_000;
        void Press(int key, uint after) { events.Add((t, new InputEvent(InputKind.KeyDown, key))); events.Add((t + 5, new InputEvent(InputKind.Character, key))); events.Add((t + 60, new InputEvent(InputKind.KeyUp, key))); t += after; }
        for (int i = 0; i < 10; i++) Press(' ', 2500);
        foreach (int key in new int[] { 'O', 'D', 27, 'H', 27, 'R', 40, 40, 27, 'P', 27, 112, 27 }) Press(key, 3000);
        events.Add((t, new InputEvent(InputKind.MouseMove, 0, 10, 20)));
        Press('S', 12_000);
        var random = new Random(3);
        int[] keys = [37, 38, 39, 40];
        while (t < 180_000) Press(keys[random.Next(4)], (uint)random.Next(100, 900));
        events.Sort((a, b) => a.Item1.CompareTo(b.Item1));
        var places = Check(new Run(events, m => m.Start(), 1, t), Moments(1, 1200, t, 1500), 4000);
        Assert.Superset(new HashSet<string> { "ARCADE.BIN", "ARCSETUP.BIN", "ARCMAP.BIN" }, places.Select(p => p.File).ToHashSet());
    }
}
