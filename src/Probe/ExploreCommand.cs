using ArcadeAmerica.Engine;
using ArcadeAmerica.Platform;

namespace ArcadeAmerica.Probe;

/// <summary>
/// aaprobe explore ARCADE-folder outdir file.bin seconds [goal=condition,condition] [out=keys file] [start=keys file] [vars=n,n] [rooms=n,n: only there] [difficulty=0] [ammo=n] [set=n:value,n:value] [fades] [ini=settings] [hints=platform:x:pulls,..] [keep=lives not to be lost] [tag=text] [seed=n] [luck=n: another search]
/// A condition is room:n, piece:n, file:NAME, health:n (at least), lives:n (at least), lost:n (lives at most) or gN:value. With a goal the keys that lead to it are
/// written to "out", those of "start" first; without one, the first way to every room to "file-room-piece.keys".
/// A keys file holds "file NAME", "set variable value" and "time key 1|0" (1 = down); lines with # are notes.
///
/// aaprobe guide ARCADE-folder start-keys out-keys < commands: see Guide.
/// aaprobe travel ARCADE-folder start-keys out-keys NEXT.BIN: from the results of a location over the map into the next one.
/// </summary>
static class ExploreCommand
{
    static string Line((uint Time, int Key, bool Down) k) => $"{k.Time} {k.Key} {(k.Down ? 1 : 0)}";

    static Func<Explorer.Node, bool> Condition(string text)
    {
        var (name, value) = (text[..text.IndexOf(':')], text[(text.IndexOf(':') + 1)..]);
        return name switch
        {
            "file" => n => n.File.Equals(value, StringComparison.OrdinalIgnoreCase),
            "room" => n => n.Room == int.Parse(value),
            "piece" => n => n.Piece == int.Parse(value),
            "health" => n => n.Health >= int.Parse(value),
            "ammo" => n => n.Ammunition >= int.Parse(value),
            "end" => n => n.Ended,
            "lives" => n => n.Lives >= int.Parse(value),
            "lost" => n => n.Lives <= int.Parse(value), // to find out how a life can be lost somewhere (with keep= and rooms=)
            _ when name[0] == 'b' => n => n.Values.TryGetValue(int.Parse(name[1..]), out int v) && (v & int.Parse(value)) == int.Parse(value), // these bits are set
            _ when name[0] == 'g' => n => n.Values.TryGetValue(int.Parse(name[1..]), out int v) && v == int.Parse(value),
            _ => throw new FormatException(text),
        };
    }

    public static int Run(string folder, string outDir, string file, int seconds, string[] options)
    {
        Directory.CreateDirectory(outDir);
        string? Option(string name) => options.FirstOrDefault(o => o.StartsWith(name + "="))?[(name.Length + 1)..];
        string[] List(string name) => (Option(name) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        var game = GameFolder.Find(folder) ?? throw new DirectoryNotFoundException(folder);
        var goals = List("goal");
        var explorer = new Explorer(game.Open)
        {
            Extra = [.. List("vars").Select(int.Parse)],
            Kept = [.. goals.Where(g => g[0] is 'g' or 'b').Select(g => int.Parse(g[1..g.IndexOf(':')]))],
            Rooms = [.. List("rooms").Select(int.Parse)],
            Hints = [.. List("hints").Select(h => h.Split(':').Select(int.Parse).ToArray()).Select(h => (h[0], h[1], h.Length > 2 ? h[2] : 0))],
            LivesToKeep = int.Parse(Option("keep") ?? "99"),
            DifficultyLevel = int.Parse(Option("difficulty") ?? "1"),
            Ammunition = int.Parse(Option("ammo") ?? "10"),
            Luck = int.Parse(Option("luck") ?? "1"),
            Seed = uint.Parse(Option("seed") ?? "1"),
            Fades = options.Contains("fades"),
            Saved = Option("ini") is { } ini ? Remake.ReadSettings(ini) : [],
        };
        var set = List("set").Select(p => p.Split(':').Select(int.Parse).ToArray()).ToArray();
        string[]? keys = Option("start") is { } s ? File.ReadAllLines(s) : null;
        if (keys?.FirstOrDefault(k => k.StartsWith("file ")) is { } first) file = first[5..];
        string[] head = keys != null ? [.. keys.Where(k => k[0] != '#')] : [$"file {file}", $"set 5031 {explorer.DifficultyLevel}", $"set {Pilot.Ammunition} {explorer.Ammunition}", .. set.Select(v => $"set {v[0]} {v[1]}")];
        var start = explorer.Begin(file, head);
        Console.WriteLine($"start {start.Cell}, health {start.Health}, lives {start.Lives}, at {start.Now}");
        void Write(string path, Explorer.Node node) => File.WriteAllLines(path, [.. head, .. node.AllKeys().Select(Line), $"# {node.Cell}, health {node.Health}, lives {node.Lives}, at {node.Now}"]);
        var conditions = goals.Select(Condition).ToArray();
        var (firsts, goal) = explorer.Explore(start, seconds, conditions.Length == 0 ? null : n => conditions.All(c => c(n)), Console.WriteLine);
        if (goal != null) { Console.WriteLine($"goal: {goal.Cell}, health {goal.Health}, lives {goal.Lives}, {goal.Now / 1000} s of play"); if (Option("out") is { } to) Write(to, goal); return 0; }
        foreach (var (name, node) in firsts.Where(f => f.Value != start)) Write(Path.Combine(outDir, name.Replace(".BIN", "").Replace(' ', '-') + Option("tag") + ".keys"), node);
        return conditions.Length == 0 ? 0 : 1;
    }

    /// <summary>The machine for the automatic player, with every key written down.</summary>
    sealed class Recorder(Machine m, List<string> keys) : IPlayable
    {
        readonly PlayableEngine _engine = new(m, 0);
        public int this[int global] => _engine[global];
        public void Key(int key, bool down) { keys.Add(Line((m.Now, key, down))); _engine.Key(key, down); }
        public void Wait(int milliseconds) => _engine.Wait(milliseconds);
        public (int X, int Y)? Place(int sprite) => _engine.Place(sprite);
        public (int Left, int Right)? Width(int sprite) => ((IPlayable)_engine).Width(sprite);
        public long Time => _engine.Time;
        public Layout Layout => _engine.Layout;
    }

    /// <summary>
    /// Goes on by hand: commands from the input, one a line. mallet | fetch | direct (Alcatraz), go x platform ms, pull x platform variable value ms
    /// (goes there and pulls until the variable has the value), key k ms, down k, up k, wait ms, until variable value ms, talk; "now" first: no waiting until the player can move.
    /// </summary>
    public static int Guide(string folder, string from, string to)
    {
        var game = GameFolder.Find(folder) ?? throw new DirectoryNotFoundException(folder);
        List<string> keys = [.. File.ReadAllLines(from).Where(k => k[0] != '#')];
        var m = new Explorer(game.Open).New();
        m.Start(keys.First(k => k.StartsWith("file "))[5..]);
        KeysFile.Replay(m, keys);
        // "now" as the first command: goes on at once, as when the player sits in something that moves him.
        string? first = Console.ReadLine();
        if (first != "now") { for (int i = 0; i < 60000 && !Explorer.Controls(m); i++) m.RunMillisecond(); m.RunFor(300); }
        var player = new Recorder(m, keys);
        bool talks = false, good = true;
        for (string? line = first == "now" ? Console.ReadLine() : first; good && line != null; line = Console.ReadLine())
        {
            var a = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (a.Length == 0) continue;
            int N(int i) => int.Parse(a[i]);
            Pilot Pilot(int milliseconds) => new(player, Console.WriteLine) { Learns = true, Deadline = m.Now + milliseconds, Talks = talks, Patience = 100 };
            bool Until(int milliseconds) { for (int i = 0; i < milliseconds && m.Data.GetGlobal(N(a.Length - 3)) != N(a.Length - 2); i++) m.RunMillisecond(); return m.Data.GetGlobal(N(a.Length - 3)) == N(a.Length - 2); }
            switch (a[0])
            {
                case "talk": talks = true; break;
                case "mallet": good = Pilot(600_000).PlayWithMallet(); break;
                case "fetch": good = Pilot(600_000).FetchMallet(); break;
                case "direct": good = Pilot(600_000).PlayDirect(); break;
                case "go": { bool there = false; good = Pilot(N(3)).Reach(line, N(1), N(2), () => there = true, () => there); break; }
                case "pull": { var p = Pilot(N(5)); good = p.Reach(line, N(1), N(2), () => p.PullAt(N(1)), () => m.Data.GetGlobal(N(3)) == N(4)) || m.Data.GetGlobal(N(3)) == N(4); break; }
                case "key": player.Key(N(1), true); m.RunFor((uint)N(2)); player.Key(N(1), false); break;
                case "wait": m.RunFor((uint)N(1)); break;
                case "down": player.Key(N(1), true); break;
                case "up": player.Key(N(1), false); break;
                case "until": good = Until(N(3)); break;
                default: throw new FormatException(line);
            }
            if (!good) Console.WriteLine("failed: " + line);
        }
        int G(int n) => m.Data.GetGlobal(n);
        File.WriteAllLines(to, [.. keys, $"# {m.File.Name} at {m.Now}"]);
        Console.WriteLine($"{m.Now} ms: {m.File.Name} room {G(Pilot.Scene)}, piece {G(Pilot.PieceFound)}, on {G(player.Layout.StandsOn)} at {G(player.Layout.X)},{G(player.Layout.Y)}, health {G(Pilot.Health)}, lives {G(Pilot.Lives)}, ammunition {G(Pilot.Ammunition)}");
        return good ? 0 : 1;
    }

    public static int Travel(string folder, string from, string to, string next, string? settings)
    {
        var game = GameFolder.Find(folder) ?? throw new DirectoryNotFoundException(folder);
        return Travel(new Explorer(game.Open) { Saved = settings == null ? [] : Remake.ReadSettings(settings) }, from, to, next);
    }

    public static int Travel(Explorer explorer, string from, string to, string next)
    {
        string[] keys = [.. File.ReadAllLines(from).Where(k => k[0] != '#')];
        var m = explorer.New();
        m.Start(keys.First(k => k.StartsWith("file "))[5..]);
        KeysFile.Replay(m, keys);
        var pressed = new List<(uint, int, bool)>();
        string at = m.File.Name;
        uint until = m.Now + 900_000;
        while (m.Now < until && !(m.File.Name.Equals(next, StringComparison.OrdinalIgnoreCase) && Explorer.Controls(m)))
        {
            void Press(int key, uint milliseconds) { pressed.Add((m.Now, key, true)); m.Press(key, true); m.RunFor(milliseconds); pressed.Add((m.Now, key, false)); m.Press(key, false); }
            if (m.File.Name != at) Console.WriteLine($"{m.Now} ms: {at} -> {at = m.File.Name}");
            if (!m.File.Name.Equals(next, StringComparison.OrdinalIgnoreCase)) Press(m.File.Name.Equals("ARCMAP.BIN", StringComparison.OrdinalIgnoreCase) ? 39 : 13, 80);
            m.RunFor(1900);
            if (m.HasEnded) { Console.WriteLine("the game has ended"); return 1; }
        }
        Console.WriteLine($"{m.Now} ms: {m.File.Name}, location {m.Data.GetGlobal(5104)}, pieces {m.Data.GetGlobal(5100)}, clock {m.Data.GetGlobal(5091)}:{m.Data.GetGlobal(5092):D2}, lives {m.Data.GetGlobal(Pilot.Lives)}, ammunition {m.Data.GetGlobal(Pilot.Ammunition)}");
        File.WriteAllLines(to, [.. keys, .. pressed.Select(Line), $"# {m.File.Name} at {m.Now}"]);
        return m.File.Name.Equals(next, StringComparison.OrdinalIgnoreCase) ? 0 : 1;
    }
}
