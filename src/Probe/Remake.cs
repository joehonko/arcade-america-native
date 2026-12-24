using System.Collections.Concurrent;
using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using ArcadeAmerica.Platform;

namespace ArcadeAmerica.Probe;

/// <summary>
/// Finds a run of the automatic player again after the engine has become more exact and the old keys no longer lead through. It follows the
/// old run, whose places were written down by the engine it was made with (play, "tour" with AA_TRACK): from a saved state it plays a piece
/// of the old keys from a place where the figure stands the same, and mends with chance moves (<see cref="Explorer"/>) what goes wrong.
/// aaprobe remake ARCADE-folder old-keys track out-keys [only=FILE.BIN: that location by itself, from its start] [fades] [careful] [arrive=n: health for a side file] [least=n: seconds in each room at least] [ini=settings] [seconds=n: for each part before a life may be lost] [luck=n] [start=keys: go on from there] [to=FILE.BIN: stop before it] [difficulty=n]
/// </summary>
sealed class Remake
{
    readonly record struct Spot(uint Time, string File, int Room, int Piece, int On, int X, int Y, int State, bool Controls, int Next, int Lives);
    sealed record Part(string File, int Room, int Piece, uint From, uint To, List<Spot> Spots, bool Last);
    sealed class Place(Explorer.Node node, uint old) { public readonly Explorer.Node Node = node; public readonly uint Old = old; public int Tries, Score; }
    /// <summary>A variable that went up or down step by step in a part of the old run, for example a giant's strength: how far the new run is.</summary>
    sealed record Mark(int Variable, List<(int Value, uint At)> Steps);
    readonly List<(uint From, string Where, List<Mark> Marks)> _marks = [];

    readonly List<(uint Time, int Key, bool Down)> _keys;
    readonly List<Part> _parts = [];
    readonly Explorer _explorer;
    readonly int _seconds, _luck, _threads = int.Parse(Environment.GetEnvironmentVariable("AA_THREADS") ?? "7");
    readonly Dictionary<uint, List<(int Key, bool Down)>> _at = [];
    /// <summary>"careful": look longer in each room for a way that keeps more health.</summary>
    bool _careful;
    /// <summary>"arrive": the least health to come into a side file with; New York's ape gives no piece to somebody who was hit at one health.</summary>
    int _arrive;
    /// <summary>"never": a variable of a file that must stay 0 there; New York's roof marks in one that the piece is lost.</summary>
    (string File, int Variable) _never;
    /// <summary>"least": so many seconds in each room at least, when careful, for a way that keeps more lives and health.</summary>
    int _least = 20;

    Remake(Explorer explorer, string[] keys, string track, int seconds, int luck)
    {
        (_explorer, _seconds, _luck) = (explorer, seconds, luck);
        _keys = [.. keys.Where(k => char.IsDigit(k[0])).Select(k => k.Split(' ')).Select(k => (uint.Parse(k[0]), int.Parse(k[1]), k[2] == "1"))];
        foreach (var (time, key, down) in _keys) { if (!_at.TryGetValue(time, out var l)) _at[time] = l = []; l.Add((key, down)); }
        foreach (string line in File.ReadLines(track))
        {
            var a = line.Split(' ');
            int N(int i) => int.Parse(a[i]);
            var s = new Spot(uint.Parse(a[0]), a[1], N(2), N(3), N(4), N(5), N(6), N(7), a[8] == "1", N(9), N(10));
            if (_parts.Count > 0 && _parts[^1] is var last && last.File == s.File && last.Room == s.Room && last.Piece == s.Piece) { last.Spots.Add(s); _parts[^1] = last with { To = s.Time, Last = s.Next == -1 }; }
            else if (s.Controls || _parts.Count > 0 && _parts[^1].File == s.File || s.File is "ARCNEW1.BIN" or "ARCMIA1.BIN" or "ARCOKL1.BIN") _parts.Add(new(s.File, s.Room, s.Piece, s.Time, s.Time, [s], false));
        }
        string marks = track.Replace("track-", "marks-");
        if (marks != track && File.Exists(marks)) foreach (string line in File.ReadLines(marks))
        {
            var a = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            uint from = uint.Parse(a[0]);
            _marks.Add((from, $"{a[1]} {a[2]} {a[3]}", [.. a.Skip(4).Select(x => x.Split(':')).Select(x => new Mark(int.Parse(x[0]), [.. x[1].Split(',').Select(y => y.Split('@')).Select(y => (int.Parse(y[0]), uint.Parse(y[1])))]))
                .Where(x => x.Variable is not (Pilot.Lives or Pilot.Health or Pilot.Ammunition or 5101 or 5092 or 5091 or 5093) && (x.Steps[1].At > from + 2500 || CountsDown(x)) && !IsClock(x))]));
        }
        explorer.Kept = [.. _marks.SelectMany(p => p.Marks).Select(x => x.Variable).Distinct()];
        _parts.RemoveAll(p => !p.Spots.Any(s => s.Controls) && !p.Last && p.To - p.From < 2500);
    }

    static bool IsBits(Mark x) => x.Variable is >= 5048 and <= 5080;

    /// <summary>One less each time, as a giant's strength.</summary>
    static bool CountsDown(Mark x) => x.Steps.Count > 3 && x.Steps[1].Value == x.Steps[0].Value - 1 && x.Steps[2].Value == x.Steps[0].Value - 2;

    /// <summary>What counts by itself, however the player does.</summary>
    static bool IsClock(Mark x) => x.Steps.Count > 4 && Enumerable.Range(2, x.Steps.Count - 2).Select(i => (int)(x.Steps[i].At - x.Steps[i - 1].At)).ToList() is var gaps && gaps.Max() - gaps.Min() <= 30;

    /// <summary>The machine plays the old keys from one of their times to another.</summary>
    uint Follow(uint from, uint to, Action<int, bool> key, Func<int, bool> run)
    {
        var held = new HashSet<int>();
        foreach (var (time, k, down) in _keys) { if (time >= from) break; if (down) held.Add(k); else held.Remove(k); }
        foreach (int k in held) key(k, true);
        bool going = true;
        uint t = from;
        for (; t < to && going; t++)
        {
            if (_at.TryGetValue(t, out var now)) foreach (var (k, down) in now) { key(k, down); if (down) held.Add(k); else held.Remove(k); }
            going = run(1);
        }
        foreach (int k in held) key(k, false);
        return t;
    }

    static bool Near(Spot s, Explorer.Node n, int far) => s.On == n.On && Math.Abs(s.X - n.X) <= far && Math.Abs(s.Y - n.Y) <= far;

    /// <summary>One try from a place: a piece of the old run, or a chance move. Null when it leads nowhere new.</summary>
    Place? Try(Place from, Part part, Random r, int keep, List<Mark> marks)
    {
        var node = from.Node;
        if (r.Next(100) < 72)
        {
            bool other = Explorer.OtherRules(node);
            uint ahead = r.Next(10) switch { 0 => uint.MaxValue, < 4 => 12000, _ => 2500 }; // too far ahead something that is needed is left out
            var fits = other
                ? part.Spots.FindAll(s => s.Time + 600 >= from.Old && s.Time <= from.Old + 600)
                : part.Spots.FindAll(s => s.Controls && Near(s, node, 14) && (ahead == uint.MaxValue || s.Time + 4000 >= from.Old && s.Time <= from.Old + ahead));
            if (!other && r.Next(3) == 0)
            {
                // Where the old run made a step that this one has not made yet
                var open = marks.SelectMany(x => x.Steps.Skip(1 + x.Steps.FindLastIndex(s => s.Value == node.Values[x.Variable]))).ToList();
                if (open.Count > 0) { uint then = open[r.Next(Math.Min(open.Count, 6))].At; fits = part.Spots.FindAll(s => s.Controls && Near(s, node, 14) && s.Time < then && s.Time + 8000 > then); }
            }
            if (fits.Count > 0)
            {
                var spot = r.Next(3) > 0 ? fits.MinBy(s => (Math.Abs((long)s.Time - from.Old) / 200, Math.Abs(s.X - node.X)))! : fits[r.Next(fits.Count)];
                uint length = (uint)(r.Next(3) switch { 0 => r.Next(300, 2500), 1 => r.Next(1000, 8000), _ => r.Next(4000, 40000) });
                uint to = Math.Min(spot.Time + length, part.To + 100);
                int wait = r.Next(3) == 0 ? 0 : r.Next(0, 900); // enemies are somewhere else at another time
                uint stopped = spot.Time;
                var after = _explorer.Play(node, (key, run) => { if (wait > 0 && !run(wait)) return; stopped = Follow(spot.Time, to, key, run); }, keep);
                if (after != null && (after.File != part.File || after.Room != part.Room || after.Piece != part.Piece)) return new(after, spot.Time + 12000 < from.Old || spot.Time > from.Old + 12000 ? from.Old : stopped);
                return after == null ? null : new(after, Matches(after, part, to) ? to : Math.Max(from.Old, Matches(after, part, spot.Time) ? spot.Time : 0));
            }
        }
        var moved = _explorer.Move(node, r, _ => { });
        return moved == null ? null : new(moved, from.Old);
    }

    /// <summary>Rooms with two doors to the same neighbour: it must be the door of the old run.</summary>
    static bool Enters(Explorer.Node n, Part into, bool ends) => ends || into.Spots.Find(s => s.Controls) is not { File: not null } first || into.Spots.Exists(s => s.Time >= first.Time && s.Time < first.Time + 3000 && Math.Abs(s.X - n.X) <= 80 && Math.Abs(s.Y - n.Y) <= 80);

    static bool Matches(Explorer.Node n, Part part, uint time) => part.Spots.Exists(s => s.Time + 100 >= time && s.Time <= time + 100 && (Near(s, n, 16) || Explorer.OtherRules(n)));

    (Explorer.Node Node, int Part)? Do(Explorer.Node start, int at, int keep, int seconds, int luck, bool lenient, bool free)
    {
        var part = _parts[at];
        if (Explorer.OtherRules(start) && part.Piece == 0)
        {
            // Oklahoma's motorbike: the only question is when the jump key goes down
            const int Step = 25, JumpKey = 67;
            var rides = new Explorer.Node?[320];
            Parallel.For(0, rides.Length, new ParallelOptions { MaxDegreeOfParallelism = _threads }, i => rides[i] = _explorer.Play(start, (key, run) => { if (!run(1 + i * Step)) return; key(JumpKey, true); run(4000); key(JumpKey, false); run(6000); }, 0));
            var good = Enumerable.Range(0, rides.Length).Where(i => rides[i] is { } n && n.Piece > start.Piece).ToList();
            Console.WriteLine($"  the ride, from {start.Now} ms: the jump key works from {(good.Count == 0 ? "no time" : $"{good[0] * Step} to {good[^1] * Step} ms")}; {rides.Count(n => n == null)} without an answer; lives {string.Join(" ", rides.Where(n => n != null).Select(n => $"{n!.Lives}/{n.Room}/{n.Piece}").Distinct())}");
            if (good.Count > 0) return (rides[good[good.Count / 2]]!, at + 1);
        }
        var marks = _marks.Where(x => x.Where == $"{part.File} {part.Room} {part.Piece}" && x.From + 5000 >= part.From && x.From <= part.To).SelectMany(x => x.Marks).ToList();
        int Score(Explorer.Node n) => marks.Sum(x => (IsBits(x) ? 5 : 1) * Reached(x, n.Values[x.Variable]));
        // What counts down one by one may begin higher than in the old run (New York's ape: 25 hits on hard, 15 on medium): the way there counts too
        static int Reached(Mark x, int value)
        {
            int at = x.Steps.FindLastIndex(s => s.Value == value);
            return at >= 0 ? at : CountsDown(x) && value > x.Steps[0].Value && value < x.Steps[0].Value + 50 ? x.Steps[0].Value - value : 0;
        }
        int most = int.MinValue;
        bool Fit(Explorer.Node n) => n.File == part.File || n.File.Length <= "ARCNEW.BIN".Length || n.Health >= _arrive;
        // On the way into a side file: too little health is of no use any more, unless a life may still be lost, which gives it all back
        bool toSide = at + 1 < _parts.Count && _parts[at + 1].File is var side && side != part.File && side.Length > "ARCNEW.BIN".Length;
        bool Lost(Explorer.Node n) => n.File == _never.File && n.Values[_never.Variable] != 0 || toSide && n.File == part.File && n.Health < _arrive && n.Lives <= keep;
        // What stands once in a location gets a bit when it is gone; some doors open only when enough of them are gone.
        // What the old run had cleared before it came here does not count: this room cannot give it any more
        var gone = marks.Where(IsBits).ToList();
        bool Cleared(Explorer.Node n) => gone.All(x => (x.Steps[^1].Value & ~x.Steps[0].Value & ~n.Values[x.Variable]) == 0);
        double done = double.MaxValue;
        var cells = new Dictionary<string, Place>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        (Explorer.Node, int)? found = null;
        long tries = 0; uint furthest = 0;
        var left = new ConcurrentDictionary<string, int>(); // where a try left the room without this being the way of the old run
        string Cell(Place p) => $"{p.Score} {p.Old / 3000} {p.Node.On} {p.Node.X / 30} {p.Node.Y / 40} {p.Node.Lives}";
        var first = new Place(start, part.Spots.Find(s => s.Controls) is { File: not null } c ? c.Time : part.From);
        first.Score = Score(start);
        cells[Cell(first)] = first;
        static uint Level(Place p) => (uint)(p.Score + 200) * 10000 + p.Old / 3000;
        var levels = new SortedDictionary<uint, List<Place>> { [Level(first)] = [first] };
        bool Goal(Explorer.Node n, out int next)
        {
            next = at + 1;
            if (part.Last) return n.Ended;
            for (; next < _parts.Count && next < at + 3 && (next == at + 1 || _parts[next - 1].Room == part.Room && _parts[next - 1].File == part.File); next++) if (_parts[next] is var p && p.File == n.File && p.Room == n.Room && p.Piece == n.Piece && (p.Room != part.Room || p.Piece != part.Piece || p.File != part.File)) return true;
            return false;
        }
        if (free)
        {
            // Without the old run: chance moves alone, in this room only. What stands once in a location belongs to the place
            (_explorer.Rooms, _explorer.Extra, _explorer.Useless) = ([part.Room], [.. gone.Select(x => x.Variable).Distinct()], Lost);
            bool Leaves(Explorer.Node n) => n.Lives >= keep && Fit(n) && Goal(n, out int next) && Enters(n, _parts[Math.Min(next, _parts.Count - 1)], part.Last) && (lenient || Cleared(n));
            var way = _explorer.Explore(start, seconds, Leaves, _ => { }, _threads).Goal;
            (_explorer.Rooms, _explorer.Extra, _explorer.Useless) = ([], [], null);
            Console.WriteLine($"  {part.File} room {part.Room} piece {part.Piece}, freely: {(way == null ? "not found" : $"done, lives {way.Lives}, health {way.Health}")}, {clock.Elapsed.TotalSeconds:F0} s");
            return way != null && Goal(way, out int then) ? (way, then) : null;
        }
        Parallel.For(0, _threads, new ParallelOptions { MaxDegreeOfParallelism = _threads }, t =>
        {
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
            var r = new Random(1000 * luck + t);
            while (clock.Elapsed.TotalSeconds < Math.Min(seconds, done))
            {
                Place from;
                lock (cells)
                {
                    // A third of the threads goes on from anywhere: the furthest places may all be dead ends
                    int back = 0; if (t % 3 == 2) back = r.Next(levels.Count); else while (back < levels.Count - 1 && r.Next(100) < 45) back++;
                    var level = levels.ElementAt(levels.Count - 1 - back).Value;
                    from = level[r.Next(level.Count)];
                    for (int i = 0; i < 4; i++) { var n = level[r.Next(level.Count)]; if (n.Tries < from.Tries) from = n; }
                    from.Tries++;
                }
                Place? to;
                try { to = Try(from, part, r, keep, marks); } catch (Exception e) { Console.WriteLine($"!! {e.Message}"); continue; }
                Interlocked.Increment(ref tries);
                if (to == null || to.Node.Lives < keep || to.Node.Health <= 0 || Lost(to.Node)) continue; // no health: it is dying, on its last life
                // Whoever leaves much earlier than the old run has left something out
                if (Goal(to.Node, out int next) && Fit(to.Node) && Enters(to.Node, _parts[Math.Min(next, _parts.Count - 1)], part.Last) && (to.Old + 5000 >= part.To || clock.Elapsed.TotalSeconds > 0.7 * seconds) && (lenient || Cleared(to.Node)))
                {
                    // A little longer than the first way took, for one that keeps more health
                    lock (cells)
                    {
                        if (found is not var (best, _) || (to.Node.Lives, to.Node.Health, to.Node.Ammunition).CompareTo((best.Lives, best.Health, best.Ammunition)) > 0) found = (to.Node, next);
                        if (done == double.MaxValue) done = part.Last ? 0 : _careful ? Math.Max(_least, clock.Elapsed.TotalSeconds * 4) : clock.Elapsed.TotalSeconds * 1.5 + 4;
                        if (found.Value.Item1.Health >= 4) done = 0;
                    }
                    continue;
                }
                if (to.Node.File != part.File || to.Node.Room != part.Room || to.Node.Piece != part.Piece) { left.AddOrUpdate($"{to.Node.File} {to.Node.Room} {to.Node.Piece}, lives {to.Node.Lives}, health {to.Node.Health}, at {to.Node.X / 100 * 100},{to.Node.Y / 100 * 100} on {to.Node.On}{(Goal(to.Node, out _) ? ", not yet " + string.Join(" ", gone.Where(x => (x.Steps[^1].Value & ~to.Node.Values[x.Variable]) != 0).Select(x => $"g{x.Variable}:{x.Steps[^1].Value & ~to.Node.Values[x.Variable]}")) : "")}", 1, (_, n) => n + 1); continue; }
                to.Score = Score(to.Node);
                // A lost life puts the figure back at the beginning, with full health
                if (to.Node.Lives < from.Node.Lives) to = new(to.Node, part.Spots.Find(s => s.Controls && Near(s, to.Node, 40)) is { File: not null } again ? again.Time : first.Old) { Score = to.Score };
                lock (cells)
                {
                    most = Math.Max(most, to.Score);
                    string cell = Cell(to);
                    if (cells.TryGetValue(cell, out var old)) { if ((to.Node.Health, to.Node.Ammunition).CompareTo((old.Node.Health, old.Node.Ammunition)) <= 0) continue; levels[Level(old)].Remove(old); }
                    cells[cell] = to;
                    if (!levels.TryGetValue(Level(to), out var level)) levels[Level(to)] = level = [];
                    level.Add(to);
                    foreach (uint empty in levels.Where(l => l.Value.Count == 0).Select(l => l.Key).ToList()) levels.Remove(empty);
                    furthest = Math.Max(furthest, to.Old);
                }
            }
        });
        Console.WriteLine($"  {part.File} room {part.Room} piece {part.Piece}{(part.Last ? " to the end" : "")}: {(found is var (n2, _) ? $"done, lives {n2.Lives}, health {n2.Health}" : $"not found; furthest {(furthest - part.From) / 1000.0:F0} s of {(part.To - part.From) / 1000.0:F0}")}, {tries} tries, {cells.Count} places, {most} of {marks.Sum(x => x.Steps.Count - 1)} steps, {clock.Elapsed.TotalSeconds:F0} s");
        if (found == null && !left.IsEmpty) Console.WriteLine($"    left to {string.Join("; ", left.OrderByDescending(l => l.Value).Take(6).Select(l => $"{l.Key}: {l.Value}"))}");
        if (found == null) Furthest = cells.Values.MaxBy(p => (p.Score, p.Old, p.Node.Lives, p.Node.Health))!.Node;
        return found;
    }

    Explorer.Node? Furthest;

    static string Line((uint Time, int Key, bool Down) k) => $"{k.Time} {k.Key} {(k.Down ? 1 : 0)}";

    public static Dictionary<(string, string), string> ReadSettings(string ini)
    {
        var saved = new Dictionary<(string, string), string>();
        string section = "";
        foreach (string line in File.ReadLines(ini)) if (line.StartsWith('[')) section = line.Trim('[', ']', ' '); else if (line.IndexOf('=') is > 0 and var i) saved[(section, line[..i])] = line[(i + 1)..];
        return saved;
    }

    public static int Run(string folder, string oldKeys, string track, string outKeys, string[] options)
    {
        string? Option(string name) => options.FirstOrDefault(o => o.StartsWith(name + "="))?[(name.Length + 1)..];
        var game = GameFolder.Find(folder) ?? throw new DirectoryNotFoundException(folder);
        var saved = Option("ini") is { } ini ? ReadSettings(ini) : [];
        int luck = int.Parse(Option("luck") ?? "1"), seconds = int.Parse(Option("seconds") ?? "120");
        var explorer = new Explorer(game.Open) { Saved = saved, Fades = options.Contains("fades"), LivesToKeep = 1, Seed = uint.Parse(Option("seed") ?? "1") };
        var old = File.ReadAllLines(oldKeys).Where(k => k.Length > 0 && k[0] != '#').ToArray();
        var remake = new Remake(explorer, old, track, seconds, luck) { _careful = options.Contains("careful"), _arrive = int.Parse(Option("arrive") ?? "0"), _least = int.Parse(Option("least") ?? "20") };
        if (Option("never")?.Split(':') is [var never, var variable]) { remake._never = (never, int.Parse(variable)); explorer.Kept = [.. explorer.Kept, int.Parse(variable)]; }
        string? only = Option("only"), to = Option("to");
        List<string> head;
        Explorer.Node node;
        if (Option("start") is { } startKeys) { head = [.. File.ReadAllLines(startKeys).Where(k => k.Length > 0 && k[0] != '#')]; node = explorer.Begin(head.First(k => k.StartsWith("file "))[5..], head); }
        else if (only != null) { head = [$"file {only}"]; if (explorer.Fades) head.Add("early"); if (Option("difficulty") is { } d) head.Add($"set 5031 {d}"); node = explorer.Begin(only, head); }
        else
        {
            // The old keys as far as the first location
            var m = explorer.New();
            string first = old.First(k => k.StartsWith("file "));
            head = [first];
            if (explorer.Fades) head.Add("early");
            m.Start(first[5..]);
            if (explorer.Fades) KeysFile.Early(m);
            foreach (string line in old.Skip(1)) { KeysFile.Replay(m, [line]); if (m.File.Name == remake._parts[0].File) break; head.Add(line); }
            node = explorer.Begin(first[5..], head);
        }
        int at = only != null && Option("start") == null ? remake._parts.FindIndex(p => p.File == only) : remake._parts.FindIndex(p => p.File == node.File && p.Room == node.Room && p.Piece == node.Piece);
        Console.WriteLine($"start {node.File} room {node.Room}, lives {node.Lives}, health {node.Health}, ammunition {node.Ammunition}, at {node.Now}, part {at} of {remake._parts.Count}");
        bool good = true;
        int failed = 0, backs = int.Parse(Option("backs") ?? "12");
        int again = 0;
        Explorer.Node? best = null;
        var before = new List<(Explorer.Node Node, int At)>(); // where the parts of this location began
        while (good && at < remake._parts.Count)
        {
            var part = remake._parts[at];
            if (at == remake._parts.Count - 1 && !part.Last) break; // the old run ended soon after it got here
            (Explorer.Node Node, int Part)? next = null;
            for (int keep = remake._careful && node.Health <= 2 && node.Lives > 3 ? node.Lives - 1 : node.Lives, round = 0; next == null && round < 6; round++) { next = remake.Do(node, at, Math.Max(1, keep), round == 0 ? seconds : seconds * 2, luck + 10 * round + 100 * failed, failed > backs / 2 && round >= 4, round % 2 == 1); if (round % 2 == 1 && keep > 1) keep--; }
            if (next == null && failed < backs)
            {
                File.WriteAllLines(outKeys + ".far", [.. head, .. remake.Furthest!.AllKeys().Select(Line), $"# at {remake.Furthest.Now}"]);
                File.WriteAllLines(outKeys + ".from", [.. head, .. node.AllKeys().Select(Line), $"# at {node.Now}"]);
                // Not from this state: back by one part, then by two, and on another way from there
                failed++;
                int back = remake._careful && failed % 3 == 0 ? before.Count : Math.Min(before.Count, 1 + failed % 3); // careful: now and then from the beginning, since lives lost early are missing later
                if (back > 0) { (node, at) = before[^back]; before.RemoveRange(before.Count - back, back); }
                Console.WriteLine($"  back to {node.File} room {node.Room} piece {node.Piece}, lives {node.Lives}, health {node.Health}");
                continue;
            }
            before.Add((node, at));
            if (next == null) { good = false; File.WriteAllLines(outKeys + ".far", [.. head, .. remake.Furthest!.AllKeys().Select(Line), $"# at {remake.Furthest.Now}"]); break; }
            (node, at) = next.Value;
            if (only != null) File.WriteAllLines(outKeys + ".part", [.. head, .. node.AllKeys().Select(Line), $"# at {node.Now}, {node.File} room {node.Room} piece {node.Piece}"]); // to go on from with start=, should the search be ended
            if (!part.Last) continue;
            if (best == null || node.Lives > best.Lives) best = node;
            int wanted = at < remake._parts.Count && only == null ? Math.Min(int.Parse(Option("wanted") ?? "3"), remake._parts[at].Spots[0].Lives) : 0;
            if (best.Lives < wanted && again++ < 4)
            {
                // Too few lives left for the rest of the game: the whole location once more, on another way
                (node, at) = before[0]; before.Clear(); failed = again;
                Console.WriteLine($"  {best.Lives} lives are left, {wanted} are wanted: from {node.File} room {node.Room} again, lives {node.Lives}");
                continue;
            }
            (node, best, again) = (best, null, 0);
            before.Clear(); failed = 0;
            if (at >= remake._parts.Count || only != null || remake._parts[at].File == to) break;
            // Over the map; the keys so far are played again, because the search keeps only states
            string so = outKeys + ".part";
            File.WriteAllLines(so, [.. head, .. node.AllKeys().Select(Line)]);
            if (ExploreCommand.Travel(explorer, so, so, remake._parts[at].File) != 0) { good = false; break; }
            head = [.. File.ReadAllLines(so).Where(k => k[0] != '#')];
            node = explorer.Begin(head.First(k => k.StartsWith("file "))[5..], head);
            Console.WriteLine($"{node.File}: lives {node.Lives}, health {node.Health}, ammunition {node.Ammunition}, at {node.Now}");
        }
        File.WriteAllLines(outKeys, ["# Our own key presses, found by the automatic player (aaprobe remake). No game content.", .. head, .. node.AllKeys().Select(Line), $"# {node.File} room {node.Room}, piece {node.Piece}, health {node.Health}, lives {node.Lives}, at {node.Now}"]);
        Console.WriteLine($"{(good ? "whole" : "STOPPED")}: {node.File} room {node.Room} piece {node.Piece}, lives {node.Lives}, {node.Now / 1000} s of play");
        return good ? 0 : 1;
    }
}
