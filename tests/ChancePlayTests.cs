using ArcadeAmerica.Engine;
using ArcadeAmerica.Vm;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>
/// The bug hunt of M8: chance play everywhere, with chance difficulty, rules, jumping options, pauses, clicks, typing, a lost focus and saves.
/// An unknown operation, a wrong script or a program error ends it with the seed that leads there; and a save that is loaded has to go on
/// exactly like the game it was made from. A few seeds in the normal suite; AA_CHANCE_MINUTES makes it go on with new ones that long.
/// </summary>
[Trait("Category", "Slow")]
public class ChancePlayTests
{
    static readonly string[] Files = ["ARCSETUP", "ARCMAP", "ARCCALC", "ARCCAN", "ARCVEG", "ARCRUS", "ARCOKL", "ARCOKL1", "ARCALA", "ARCMAR", "ARCMIA", "ARCMIA1", "ARCWAS", "ARCNEW", "ARCNEW1", "ARCWOO"];

    static byte[] State(Machine m) { var s = new MemoryStream(); m.SaveState(s); return s.ToArray(); }

    static T Any<T>(Random r) where T : struct, Enum => Enum.GetValues<T>()[r.Next(Enum.GetValues<T>().Length)];

    static readonly HashSet<string> Seen = [];

    /// <summary>One game of about two minutes of play.</summary>
    static void Play(int seed)
    {
        var r = new Random(seed);
        string file = Files[r.Next(Files.Length)].Replace("ARCCALC", "ARCALC") + ".BIN";
        var silent = new NoOutput();
        bool easier = r.Next(2) == 0;
        var rules = !easier ? GameRules.Original : new GameRules(Any<Countdown>(r), Any<Supply>(r), Any<Supply>(r), Any<Supply>(r), r.Next(2) == 0);
        // Each with settings of its own: what one writes there the other must not read
        Machine New(uint s) { Machine m = null!; var own = new NoOutput(); foreach (var (k, v) in silent.Settings) own.Settings[k] = v; if (s != 77) silent = own; m = new Machine(new MachineSettings(GameFiles.Open, own, own, own) { Seed = s, Clock = () => Probe.Explorer.Noon.AddMilliseconds(m.Now) }); return m; }
        var m = New((uint)seed);
        m.Rules = rules;
        // The machine keeps no save of what the jumping options know, so they are left out where saves are compared
        if (seed % 3 == 0) m.Jumps = new JumpHelp { Buffer = r.Next(2) == 0, AirControl = new[] { 100, 125, 150, 200 }[r.Next(4)] };
        m.Start(file);
        m.Data.SetGlobal(5031, r.Next(3));
        m.RunFor((uint)r.Next(200, 3000));
        m.Send(new InputEvent(InputKind.Focus, 1));
        m.RunFor(14_000);
        if (Layout.Has(file) && Layout.Of(file).FirstRoomScript is > 0 and var first && r.Next(4) > 0 && m.File.Name == file)
        {
            int room = r.Next(0, 6);
            if (room > 0 && RoomsOf(file) > room) m.Scripts.Call(Interpreter.Literal(first + room), 0, []);
        }
        int[] often = [37, 38, 39, 40, 'Z', 'C', 16, 'X'], seldom = [27, 13, 112, 113, 0x13, ' ', 'Y', 'N', 'O', 'P', 'R', 'S', 'M', 'D', 'H', 'E', 9, 8, 187, 189, 107, 109];
        int seldomOneIn = Layout.Has(file) ? 40 : 3;
        for (int i = 0; i < 260 && !m.HasEnded; i++)
        {
            lock (Seen) Seen.Add($"{m.File.Name} {m.Data.GetGlobal(5028)}");
            if (Layout.Has(m.File.Name) && i % 15 == 0 && r.Next(3) > 0) m.Data.SetGlobal(Probe.Pilot.Lives, 5);
            bool save = m.Jumps == null && i % 60 == 30;
            for (int t = 0; save && !m.CanSave && t < 5000; t++) m.RunMillisecond();
            byte[]? before = save && m.CanSave ? State(m) : null;
            Machine? other = null;
            if (before != null) { other = New(77); other.RestoreState(new MemoryStream(before)); other.Rules = rules; }
            void Both(Action<Machine> what) { what(m); if (other != null) what(other); }
            for (int step = before == null ? 1 : 12; step > 0; step--)
            {
                int kind = r.Next(100), key = r.Next(seldomOneIn) == 0 ? seldom[r.Next(seldom.Length)] : often[r.Next(often.Length)], second = often[r.Next(often.Length)];
                int hold = r.Next(10, 700), x = r.Next(-400, 400), y = r.Next(-300, 300);
                if (kind < 4) Both(g => { g.Send(new InputEvent(InputKind.Focus, 0)); g.RunFor(300); g.Send(new InputEvent(InputKind.Focus, 1)); });
                else if (kind < (seldomOneIn == 3 ? 40 : 8)) Both(g => { g.Send(new InputEvent(InputKind.MouseMove, 0, x, y)); g.RunFor(20); g.Send(new InputEvent(InputKind.MouseDown, 0, x, y)); g.RunFor(60); g.Send(new InputEvent(InputKind.MouseUp, 0, x, y)); g.RunFor(200); });
                else Both(g => { g.Press(key, true); g.RunFor((uint)(hold / 2)); g.Press(second, true); g.RunFor((uint)hold); g.Press(key, false); g.Press(second, false); g.RunFor(40); });
                if (m.Paused && r.Next(2) == 0) Both(g => { g.Press(0x13, true); g.Press(0x13, false); g.RunFor(30); });
            }
            if (other != null)
            {
                for (int t = 0; !m.HasEnded && !m.CanSave && t < 5000; t++) { m.RunMillisecond(); other.RunMillisecond(); }
                if (!m.HasEnded && m.CanSave) Assert.True(other.CanSave && State(m).AsSpan().SequenceEqual(State(other)), $"a save in {m.File.Name}, scene {m.Data.GetGlobal(5028)}, at {m.Now} ms did not go on exactly ({rules}): {Difference(m, other)}");
            }
            if (i % 10 == 0) ReferenceComposer.Compose(m.View());
        }
    }

    static string Difference(Machine a, Machine b)
    {
        if (!b.CanSave) return "the other cannot be saved now";
        var variables = Enumerable.Range(1, 5521).Where(n => a.Data.GetGlobal(n) != b.Data.GetGlobal(n)).Take(8).Select(n => $"g{n} {a.Data.GetGlobal(n)} and {b.Data.GetGlobal(n)}").ToList();
        byte[] p = State(a), q = State(b);
        int at = Enumerable.Range(0, Math.Min(p.Length, q.Length)).FirstOrDefault(i => p[i] != q[i], -1);
        var text = System.Text.Encoding.Latin1.GetString(p, 0, Math.Max(at, 0));
        var part = System.Text.RegularExpressions.Regex.Matches(text, "files|end|expressions|pictures|screen|audio|input|scripts|layer|sprites|texts|sticks|pairs|timers").LastOrDefault();
        return $"{string.Join(", ", variables)}; byte {at} of {p.Length} and {q.Length}, {at - part?.Index} after \"{part?.Value}\"";
    }

    static int RoomsOf(string file) => file switch { "ARCALC.BIN" => 7, "ARCVEG.BIN" => 7, _ => 5 };

    static void PlayAll(IEnumerable<int> seeds)
    {
        GameFiles.Open("ARCALC.BIN");
        var wrong = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var under = new System.Collections.Concurrent.ConcurrentDictionary<int, System.Diagnostics.Stopwatch>();
        // A play that never ends is a fault, too: it is named, and the test does not wait for it
        const double LongestMinutes = 5;
        var all = Task.Run(() => Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(seeds, System.Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering), new ParallelOptions { MaxDegreeOfParallelism = int.Parse(Environment.GetEnvironmentVariable("AA_THREADS") ?? "4") }, seed =>
        {
            under[seed] = System.Diagnostics.Stopwatch.StartNew();
            try { Play(seed); } catch (Exception e) { wrong.Enqueue($"seed {seed}: {e.GetType().Name} {e.Message}\n{string.Join("\n", (e.StackTrace ?? "").Split('\n').Take(4))}"); }
            under.TryRemove(seed, out _);
        }));
        while (!all.Wait(1000))
            if (under.FirstOrDefault(u => u.Value.Elapsed.TotalMinutes > LongestMinutes) is { Value: not null } stuck) { wrong.Enqueue($"seed {stuck.Key}: did not end within {LongestMinutes} minutes"); break; }
        File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "chance-play-wrong.txt"), wrong);
        Assert.True(wrong.IsEmpty, $"{wrong.Count} plays went wrong:\n{string.Join("\n", wrong.Take(12))}");
    }

    [SkippableFact]
    public void NothingGoesWrongAnywhere() => PlayAll(Enumerable.Range(1, 24));

    /// <summary>Only when it is asked for, with AA_CHANCE_MINUTES; AA_CHANCE_FROM is the first seed, to repeat one.</summary>
    [SkippableFact]
    public void NothingGoesWrongForHours()
    {
        Skip.If(!double.TryParse(Environment.GetEnvironmentVariable("AA_CHANCE_MINUTES"), out double minutes), "only with AA_CHANCE_MINUTES");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int plays = 0;
        IEnumerable<int> Seeds() { for (int s = int.Parse(Environment.GetEnvironmentVariable("AA_CHANCE_FROM") ?? "1000"); clock.Elapsed.TotalMinutes < minutes; s++) { plays++; yield return s; } }
        try { PlayAll(Seeds()); }
        finally { File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "chance-play.txt"), [$"{plays} plays", .. Seen.Order()]); }
    }
}
