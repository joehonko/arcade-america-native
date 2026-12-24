using System.Collections.Concurrent;
using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Probe;

/// <summary>
/// Finds ways through a location by trying: it keeps saved states of places it has reached, goes on from a seldom used one with a chance
/// move, and keeps the result when the place is new. It presses keys only, and every way it finds can be played again from the start.
/// See ExploreCommand.
/// </summary>
sealed class Explorer(Func<string, GameFile> open)
{
    const int Left = 37, Up = 38, Right = 39, Down = 40, Shoot = 90, Jump = 67, Pull = 16, Bump = 88;

    public sealed record Node(byte[] State, Node? Before, List<(uint Time, int Key, bool Down)> Keys, string File, int Room, int Piece, string Cell, int Lives, int Health, int Depth, uint Now, IReadOnlyDictionary<int, int> Values, int On, int X, int Y, bool Special)
    {
        public int Tries;
        public int Ammunition => Values[Pilot.Ammunition];
        /// <summary>The location is won: the scripts have chosen no next room.</summary>
        public bool Ended => Values[Layout.Of(File).NextRoom] == -1;
        public IEnumerable<(uint Time, int Key, bool Down)> AllKeys() { var all = new Stack<Node>(); for (var n = this; n != null; n = n.Before) all.Push(n); return all.SelectMany(n => n.Keys); }
    }

    readonly ConcurrentDictionary<string, GameFile> _files = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>All machines share one file that remembers its pictures; unpacking them again would take most of the time.</summary>
    GameFile Open(string name) => _files.GetOrAdd(name, n => { var f = open(n); return new GameFile(f.Name, f.Data) { KeepsPictures = true }; });

    readonly ConcurrentDictionary<string, ConcurrentDictionary<(int, int, int, bool, int), int>> _failures = new();

    /// <summary>Lives above this number may be lost on the way.</summary>
    public int LivesToKeep { get; init; } = 99;
    /// <summary>Variables that are asked for in the goal.</summary>
    public int[] Kept { get; set; } = [];
    public int[] Extra { get; set; } = [];
    /// <summary>When not empty: only places in these rooms are gone on from.</summary>
    public int[] Rooms { get; set; } = [];
    /// <summary>Places that are not worth keeping.</summary>
    public Func<Node, bool>? Useless { get; set; }
    public int DifficultyLevel { get; init; } = 1;
    public uint Seed { get; init; } = 1;
    /// <summary>Other numbers for the search itself; the game stays the same.</summary>
    public int Luck { get; init; } = 1;
    public int Ammunition { get; init; } = 10;
    /// <summary>What stands in the settings file at the start.</summary>
    public Dictionary<(string, string), string> Saved { get; init; } = [];
    /// <summary>Like the original under otvdm on a screen with all colours (<see cref="Machine.FadesWithoutPalette"/>), so that a run can be compared with it. Its keys file then has a line "early".</summary>
    public bool Fades { get; init; }

    /// <summary>Places worth going to, and how often to pull there, with a minus looking left: every third planned move goes to one of them.</summary>
    public (int Platform, int X, int Pulls)[] Hints { get; init; } = [];

    public static readonly DateTime Noon = new(2026, 12, 14, 12, 0, 0);

    public Machine New()
    {
        var silent = new NoOutput();
        foreach (var (key, value) in Saved) silent.Settings[key] = value;
        Machine m = null!;
        m = new Machine(new MachineSettings(Open, silent, silent, silent) { Seed = Seed, Clock = () => Noon.AddMilliseconds(m.Now) }) { FadesWithoutPalette = Fades };
        return m;
    }

    public static void StartAsleep(Machine m, string file)
    {
        m.Start(file);
        KeysFile.Early(m);
    }

    static byte[] Save(Machine m) { var s = new MemoryStream(); m.SaveState(s); return s.ToArray(); }

    public static bool Controls(Machine m) { if (!Layout.Has(m.File.Name)) return false; var l = Layout.Of(m.File.Name); int s = m.Data.GetGlobal(l.State); return (s is 7 or 4 or 9 or 3 or 5 or 6 or 12 or 14) && m.UsesSticks; }

    /// <summary>The small games inside Oklahoma and Miami, which know no figure: the search ends there.</summary>
    public static bool OtherRules(Node n) => n.Special;
    static bool HasOtherRules(Machine m) => Layout.Has(m.File.Name) && Layout.Of(m.File.Name).FromAbove && m.Data.GetGlobal(Pilot.Scene) == 10;

    string CellOf(Machine m)
    {
        var l = Layout.Of(m.File.Name);
        int G(int n) => m.Data.GetGlobal(n);
        if ((l.FromAbove || G(l.State) == 3) && m.PlaceOf(G(l.SpriteOfFigure)) is var (x, y)) return $"{m.File.Name} {G(Pilot.Scene)} {G(Pilot.PieceFound)} {(l.FromAbove ? -1 : G(l.StandsOn))} {x / 24} {y / 24} {string.Join(",", Extra.Select(G))}{(LivesToKeep < 99 ? "L" + G(Pilot.Lives) : "")}";
        return $"{m.File.Name} {G(Pilot.Scene)} {G(Pilot.PieceFound)} {G(l.StandsOn)} {G(l.X) / 30} {G(l.Y) / 40} {string.Join(",", Extra.Select(G))}{(LivesToKeep < 99 ? "L" + G(Pilot.Lives) : "")}";
    }

    Node Keep(Machine m, Node? before, List<(uint, int, bool)> keys) => new(Save(m), before, keys, m.File.Name, m.Data.GetGlobal(Pilot.Scene), m.Data.GetGlobal(Pilot.PieceFound), CellOf(m), m.Data.GetGlobal(Pilot.Lives), m.Data.GetGlobal(Pilot.Health), (before?.Depth ?? 0) + 1, m.Now, Kept.Append(Pilot.Ammunition).Append(Layout.Of(m.File.Name).NextRoom).Distinct().ToDictionary(g => g, g => (int)m.Data.GetGlobal(g)), Layout.Of(m.File.Name).FromAbove ? -1 : m.Data.GetGlobal(Layout.Of(m.File.Name).StandsOn), Figure(m).X, Figure(m).Y, HasOtherRules(m));

    static (int X, int Y) Figure(Machine m) { var l = Layout.Of(m.File.Name); return l.FromAbove ? m.PlaceOf(m.Data.GetGlobal(l.SpriteOfFigure)) : (m.Data.GetGlobal(l.X), m.Data.GetGlobal(l.Y)); }

    /// <summary>The start of a location, or the place where written keys (see ExploreCommand) lead to.</summary>
    public Node Begin(string file, IReadOnlyList<string> keys)
    {
        var m = New();
        m.Start(file);
        KeysFile.Replay(m, keys);
        for (int i = 0; i < 60000 && !(Controls(m) && m.CanSave); i++) m.RunMillisecond();
        m.RunFor(300);
        return Keep(m, null, []);
    }

    /// <summary>The machine for the automatic player: its keys are written down, and it stops when the room or a life is left.</summary>
    sealed class Player(Machine m, Action<int, bool> key, Func<int, bool> run) : IPlayable
    {
        public HashSet<int> Held { get; } = [];
        public int this[int global] => m.Data.GetGlobal(global);
        public void Key(int k, bool down) { if (down) Held.Add(k); else Held.Remove(k); key(k, down); }
        public void Wait(int milliseconds) { if (!run(milliseconds)) throw new OperationCanceledException(); }
        public (int X, int Y)? Place(int sprite) { foreach (var s in m.Layer.Sprites) if (s.Id == sprite && s.Shown) return (s.X, s.Y); return null; }
        public (int Left, int Right)? Width(int sprite) => m.WidthOf(sprite);
        public long Time => m.Now;
        public Layout Layout { get; } = Layout.Of(m.File.Name);
    }

    /// <summary>What a given play leads to; it ends when the room or a life is left.</summary>
    public Node? Play(Node from, Action<Action<int, bool>, Func<int, bool>> play, int livesToKeep)
    {
        var m = New();
        m.RestoreState(new MemoryStream(from.State));
        var keys = new List<(uint, int, bool)>();
        bool going = true;
        void Key(int k, bool down) { keys.Add((m.Now, k, down)); m.Press(k, down); }
        bool Run(int ms)
        {
            for (int i = 0; going && i < ms; i++) { m.RunMillisecond(); if (m.HasEnded || m.File.Name != from.File || m.Data.GetGlobal(Pilot.Scene) != from.Room || m.Data.GetGlobal(Pilot.Lives) < from.Lives) going = false; }
            return going;
        }
        try { play(Key, Run); return Finish(m, from, keys, going, livesToKeep); }
        catch (Exception e) when (Keep(e, from, keys, m.Now)) { throw; }
    }

    /// <summary>One chance move.</summary>
    public Node? Move(Node from, Random r, Action<string> log)
    {
        var m = New();
        var keys = new List<(uint, int, bool)>();
        try { return Move(m, keys, from, r); }
        catch (Exception e) when (Keep(e, from, keys, m.Now)) { throw; }
    }

    /// <summary>AA_ERRORS names a folder for the keys that led from the start of the search to a script error.</summary>
    static bool Keep(Exception e, Node from, List<(uint, int, bool)> keys, uint now)
    {
        if (Environment.GetEnvironmentVariable("AA_ERRORS") is not { } folder) return false;
        var way = new List<List<(uint, int, bool)>> { keys };
        for (var n = from; n != null; n = n.Before) way.Insert(0, n.Keys);
        File.WriteAllLines(Path.Combine(folder, $"error-{Guid.NewGuid():N}.keys"), [$"# {e.Message} at {now} in {from.File} room {from.Room}", .. way.SelectMany(w => w).Select(k => $"{k.Item1} {k.Item2} {(k.Item3 ? 1 : 0)}")]);
        return false;
    }

    Node? Move(Machine m, List<(uint, int, bool)> keys, Node from, Random r)
    {
        m.RestoreState(new MemoryStream(from.State));
        void Key(int k, bool down) { keys.Add((m.Now, k, down)); m.Press(k, down); }
        bool Run(int ms)
        {
            for (int i = 0; i < ms; i++) { m.RunMillisecond(); if (m.HasEnded || m.File.Name != from.File || m.Data.GetGlobal(Pilot.Scene) != from.Room || m.Data.GetGlobal(Pilot.Lives) < from.Lives) return false; }
            return true;
        }
        int moves = r.Next(1, Layout.Of(from.File).FromAbove ? 7 : 4);
        bool going = true;
        if (r.Next(2) == 0) // with a plan: to a chance place on a chance platform, by the rules of the automatic player
        {
            var player = new Player(m, Key, Run);
            var pilot = new Pilot(player, _ => { }) { Learns = true, Deadline = m.Now + (uint)r.Next(3000, 20000), Patience = r.Next(5, 80), Failures = _failures.GetOrAdd(from.File, _ => new()) };
            var places = pilot.Places();
            if (places.Count > 0)
            {
                var (id, left, right) = places[r.Next(places.Count)];
                int x = r.Next(Math.Max(-390, left + 5), Math.Max(Math.Max(-389, left + 6), Math.Min(390, right - 5)));
                int side = 0, pulls = r.Next(2) == 0 ? 0 : r.Next(3) == 0 ? r.Next(2, 8) : 1; // some handles want several pulls, and each alone leads to no new place
                if (Hints.Length > 0 && r.Next(3) == 0 && Hints[r.Next(Hints.Length)] is var hint && places.Any(p => p.Id == hint.Platform)) (id, x, pulls, side) = (hint.Platform, hint.X, Math.Abs(hint.Pulls), Math.Sign(hint.Pulls));
                try { pilot.Reach("", x, id, () => { }, () => Math.Abs(m.Data.GetGlobal(player.Layout.X) - x) < 12 && m.Data.GetGlobal(player.Layout.StandsOn) == id); }
                catch (OperationCanceledException) { going = false; }
                foreach (int k in player.Held) Key(k, false);
                moves = r.Next(0, 2);
                if (going && side != 0 && m.Data.GetGlobal(player.Layout.Faces) == 1 != side > 0) { Key(side > 0 ? Right : Left, true); going = Run(40); Key(side > 0 ? Right : Left, false); if (going) going = Run(200); }
                if (going && pulls == 0 && r.Next(4) == 0) // a bump to either side, for doors such as New York's
                {
                    int turn = r.Next(2) == 0 ? Left : Right;
                    Key(turn, true); going = Run(40); Key(turn, false);
                    if (going) { Key(Bump, true); going = Run(60); Key(Bump, false); }
                }
                for (; going && pulls > 0; pulls--) { Key(Pull, true); going = Run(60); Key(Pull, false); for (int wait = 0; going && wait < 4000 && !Controls(m); wait += 10) going = Run(10); }
            }
        }
        for (int i = 0; i < moves && going; i++)
        {
            int way = r.Next(2) == 0 ? Left : Right;
            int what = r.Next(100);
            if (Layout.Of(from.File).FromAbove && what < 75) { way = Left + r.Next(4); Key(way, true); going = Run(r.Next(60, 1600)); Key(way, false); }
            else if (Layout.Of(from.File).FromAbove && what < 90) { way = Left + r.Next(4); Key(way, true); going = Run(r.Next(30, 120)); Key(way, false); if (going) { Key(Shoot, true); going = Run(80); Key(Shoot, false); } }
            else if (Layout.Of(from.File).FromAbove && what < 98) { way = Left + r.Next(4); int act = r.Next(3) == 0 ? Jump : Pull; Key(way, true); going = Run(r.Next(30, 400)); Key(way, false); if (going) { Key(act, true); going = Run(60); Key(act, false); } } // pushes over what it stands in front of
            else if (what < 30) { Key(way, true); going = Run(r.Next(40, 900)); Key(way, false); }
            else if (what < 55) { Key(way, true); Key(Jump, true); going = Run(120); Key(Jump, false); if (going) going = Run(r.Next(0, 700)); Key(way, false); }
            else if (what < 60) { Key(Jump, true); going = Run(120); Key(Jump, false); }
            else if (what < 80) { int k = r.Next(2) == 0 ? Up : Down; Key(k, true); going = Run(r.Next(100, 1800)); Key(k, false); }
            else if (what < 87) { Key(Pull, true); going = Run(60); Key(Pull, false); }
            else if (what < 89) { Key(Bump, true); going = Run(60); Key(Bump, false); }
            else if (what < 95) { Key(Up, true); going = Run(150); if (going) { Key(Shoot, true); going = Run(r.Next(60, 900)); Key(Shoot, false); } Key(Up, false); }
            else if (what < 97) { Key(Shoot, true); going = Run(r.Next(40, 600)); Key(Shoot, false); }
            else going = Run(r.Next(100, 1500));
            // Held by something, such as the Alamo's turning cannons: shots at chance moments lead on
            bool shoots = r.Next(2) == 0;
            for (int wait = 0; going && wait < (shoots ? 9000 : 2500) && !Controls(m); wait += 10)
            {
                if (shoots && r.Next(120) == 0) { Key(Shoot, true); going = Run(60); Key(Shoot, false); }
                if (going) going = Run(10);
            }
        }
        return Finish(m, from, keys, going, LivesToKeep);
    }

    Node? Finish(Machine m, Node from, List<(uint, int, bool)> keys, bool going, int livesToKeep)
    {
        if (m.HasEnded) return null;
        if (m.File.Name == from.File && m.Data.GetGlobal(Pilot.Lives) < Math.Min(from.Lives, livesToKeep)) return null;
        if (!going) // another room: wait until it can be played
        {
            string file = m.File.Name; int room = m.Data.GetGlobal(Pilot.Scene);
            for (int i = 0; i < 40000 && !(Controls(m) && m.CanSave) && !m.HasEnded && !(m.CanSave && HasOtherRules(m)); i++) m.RunMillisecond();
            m.RunFor(300);
            if (m.HasEnded) return null;
        }
        for (int i = 0; i < 3000 && !m.CanSave; i++) m.RunMillisecond();
        return m.CanSave ? Keep(m, from, keys) : null;
    }

    /// <summary>Goes on until the goal or the time is reached. Returns the first node of every room and piece.</summary>
    public (Dictionary<string, Node> Firsts, Node? Goal) Explore(Node start, int seconds, Func<Node, bool>? goal, Action<string> log, int threads = 0)
    {
        var cells = new ConcurrentDictionary<string, Node> { [start.Cell] = start };
        var firsts = new ConcurrentDictionary<string, Node> { [$"{start.File} {start.Room} {start.Piece}"] = start };
        var rooms = new List<List<Node>> { new() { start } };
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Node? found = null;
        long tries = 0;
        Parallel.For(0, threads == 0 ? int.Parse(Environment.GetEnvironmentVariable("AA_THREADS") ?? "5") : threads, t =>
        {
            var r = new Random(1000 * Luck + t);
            if (Environment.GetEnvironmentVariable("AA_P") != "1") Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
            while (clock.Elapsed.TotalSeconds < seconds && found == null)
            {
                Node from;
                lock (rooms)
                {
                    // Of a few chance ones the least used, younger rooms more often
                    var room = rooms[r.Next(3) > 0 ? rooms.Count - 1 : r.Next(rooms.Count)];
                    from = room[r.Next(room.Count)];
                    for (int i = 0; i < 4; i++) { var n = room[r.Next(room.Count)]; if (n.Tries < from.Tries) from = n; }
                    from.Tries++;
                }
                Node? to;
                try { to = Move(from, r, log); } catch (Exception e) { log($"!! {from.Cell}: {e.Message} {e.Data["script"]}"); continue; }
                Interlocked.Increment(ref tries);
                if (to == null || Useless?.Invoke(to) == true) continue;
                if (firsts.TryAdd($"{to.File} {to.Room} {to.Piece}", to)) log($"{clock.Elapsed.TotalSeconds:F0} s, {tries} tries, {cells.Count} places: new {to.Cell} after {to.Depth} moves, {to.Now / 1000} s of play, lives {to.Lives}, health {to.Health}");
                bool better = false;
                if (cells.TryAdd(to.Cell, to) || (better = cells[to.Cell] is var old && (to.Lives, to.Health, to.Ammunition).CompareTo((old.Lives, old.Health, old.Ammunition)) > 0 && cells.TryUpdate(to.Cell, to, old))) if (Rooms.Length == 0 || Rooms.Contains(to.Room)) lock (rooms) { var room = rooms.Find(l => l[0].File == to.File && l[0].Room == to.Room && l[0].Piece == to.Piece); if (better) room?.RemoveAll(n => n.Cell == to.Cell); if (room == null) rooms.Add([to]); else room.Add(to); }
                if (goal?.Invoke(to) == true) found = to;
            }
        });
        log($"{tries} tries, {cells.Count} places, rooms {string.Join(" | ", firsts.Keys.Order())}");
        foreach (var g in cells.Values.GroupBy(n => $"{n.File} {n.Room} {n.Piece}").OrderBy(g => g.Key)) log($"  {g.Key}: {g.Count()} places, platforms {string.Join(" ", g.Select(n => n.Cell.Split(' ')[3]).Distinct().OrderBy(int.Parse))}");
        return (new(firsts), found);
    }
}
