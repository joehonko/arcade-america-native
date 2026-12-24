using ArcadeAmerica.Engine;
namespace ArcadeAmerica.Probe;

/// <summary>What the automatic player can do: look at script variables, press keys, wait. The same for the engine and the original.</summary>
interface IPlayable
{
    int this[int global] { get; }
    void Key(int key, bool down);
    void Wait(int milliseconds);
    /// <summary>The place of a sprite that is shown. The original keeps them where the probe cannot look: always null there.</summary>
    (int X, int Y)? Place(int sprite);
    /// <summary>From where to where a shown sprite reaches, if the game can tell.</summary>
    (int Left, int Right)? Width(int sprite) => null;
    /// <summary>Milliseconds since the start.</summary>
    long Time { get; }
    /// <summary>Where the open file keeps the variables of its figures.</summary>
    Layout Layout { get; }
}

/// <summary>
/// Plays the rooms of Alcatraz (ARCALC.BIN) by itself, with the keyboard only: it reads the platforms the scripts have set up and finds
/// a way over ladders and gaps. It is for checking that the level can be finished. It knows nothing about the level beyond what is here.
/// </summary>
sealed class Pilot(IPlayable game, Action<string> log)
{
    public const int Scene = 5028, Lives = 5105, Health = 5106, Ammunition = 5108, PieceFound = 5103;
    int X => game.Layout.X; int Y => game.Layout.Y; int State => game.Layout.State; int StandsOn => game.Layout.StandsOn; int Faces => game.Layout.Faces;
    const int LeftKey = 37, UpKey = 38, RightKey = 39, DownKey = 40, ShootKey = 90, JumpKey = 67, PullKey = 16;
    const int Standing = 7, Walking = 4, StandHeight = 31, LadderKind = 5, RopeKind = 9;

    /// <summary>The long jump in steps of 42 ms: 15 to the side, and this far down from the start. After the last one the fall is straight.</summary>
    static readonly int[] Jump = [-25, -35, -45, -53, -58, -58, -51, -37, -23, -9, 6];
    const int Catches = 26, StepWidth = 15, StepWidthLetGo = 6;

    record struct Platform(int Id, int Kind, int Left, int Top, int Right, int Bottom) { public readonly bool Under(int x) => x >= Left && x <= Right; }
    /// <summary>One way to another platform: from where, which keys.</summary>
    record struct Way(int To, int From, int Key, bool Jumps, int ArrivesAt, int LetGoAt = 0);

    /// <summary>For places it was not made for: learns from ways that failed, and goes over from one platform to the next that touches it. The
    /// recorded runs through Alcatraz need it off, because it presses other keys.</summary>
    public bool Learns { get; init; }
    /// <summary>How often a way was tried and did not lead where it should. Every failure makes it longer in the plans, so that another one is tried.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<(int Scene, int From, int To, bool Jumps, int Place), int> Failures { get; init; } = new();
    (int, int, int, bool, int) Key(int from, Way w) => (game[Scene], from, w.To, w.Jumps, w.From / 16);
    /// <summary>All places of a platform together: after a few failures from different ones the whole way is doubtful.</summary>
    (int, int, int, bool, int) Pair(int from, Way w) => (game[Scene], from, w.To, w.Jumps, int.MinValue);
    const int CostOfFailure = 250;

    List<Platform> _platforms = [];
    /// <summary>Those that catch a fall, from top to bottom.</summary>
    Platform[] _catching = [];
    readonly Dictionary<int, List<Way>> _ways = [];
    List<Way> Ways(int from) => _ways.TryGetValue(from, out var known) ? known : _ways[from] = [.. WaysFrom(_platforms[from])];

    public long Deadline { get; init; }
    /// <summary>Prints every decision.</summary>
    public bool Talks { get; init; }
    /// <summary>How near an enemy must be to be shot at, and to stop for on the way. Which values live longest is a matter of luck.</summary>
    public int ShootsWithin { get; init; } = 220;
    public int StopsWithin { get; init; } = 150;
    /// <summary>How many tenths of a second to wait for a way, for instance for a moving platform.</summary>
    public int Patience { get; init; } = 20;
    bool Late => game.Time > Deadline;

    void ReadPlatforms()
    {
        var before = _platforms;
        _platforms = [];
        var l = game.Layout;
        for (int i = 0; i < game[l.Count]; i++)
            // Planks that hang in the air have no rectangle, only a place; the feet are 5 below it
            if (Learns && game[l.Left + i] == 0 && game[l.Right + i] == 0 && game.Width(game[l.SpriteOfPlatform + i]) is { } wide) _platforms.Add(new(i, game[l.Kind + i], wide.Left, game[l.PlaceY + i] + 5, wide.Right, game[l.PlaceY + i] + 20));
            else _platforms.Add(new(i, game[l.Kind + i], game[l.Left + i], game[l.Top + i], game[l.Right + i], game[l.Bottom + i]));
        if (_platforms.SequenceEqual(before)) return;
        _ways.Clear();
        _catching = [.. _platforms.Where(p => p.Kind is not (LadderKind or RopeKind)).OrderBy(p => p.Top)];
    }

    bool Until(Func<bool> done, int milliseconds)
    {
        for (long end = game.Time + milliseconds; game.Time < end; game.Wait(5)) if (done()) return true;
        return done();
    }

    bool Stands => game[State] is Standing or Walking && game[StandsOn] >= 0;

    void Tap(int key, int milliseconds = 60) { game.Key(key, true); game.Wait(milliseconds); game.Key(key, false); }

    /// <summary>The platform a fall from here ends on: its number and the place; -1 = the water.</summary>
    (int Id, int X) Falls(int x, int feet, ReadOnlySpan<(int X, int Feet)> way)
    {
        int start = feet;
        foreach (var (nx, next) in way)
        {
            // A platform catches the feet on the way down, and from a little below on any way
            foreach (var p in _catching)
                if (p.Under(nx) && (next > feet && p.Top >= feet && p.Top <= next || p.Top < start && next >= p.Top && next - p.Top <= Catches)) return (p.Id, nx);
            (x, feet) = (nx, next);
        }
        foreach (var p in _catching) if (p.Top >= feet && p.Under(x)) return (p.Id, x);
        return (-1, x);
    }

    /// <summary>"Steering in the air" of the engine's options, in percent (JumpHelp.AirControl): the jumps reach further by as much.</summary>
    public int AirControl { get; init; } = 100;
    int Steered(int step) => step * AirControl / 100;

    IEnumerable<Way> WaysFrom(Platform p)
    {
        var jump = new (int, int)[Jump.Length];
        foreach (var ladder in _platforms.Where(l => l.Kind == LadderKind))
        {
            int x = (ladder.Left + ladder.Right) / 2;
            if (!p.Under(x)) continue;
            bool atTop = Math.Abs(ladder.Top - p.Top) <= 8, atBottom = Math.Abs(ladder.Bottom - p.Bottom) <= 8;
            if (!atTop && !atBottom) continue;
            foreach (var q in _platforms.Where(q => q.Kind != LadderKind && q.Id != p.Id && q.Under(x)))
                if (atTop ? Math.Abs(ladder.Bottom - q.Bottom) <= 8 : Math.Abs(ladder.Top - q.Top) <= 8) yield return new(q.Id, x, atTop ? DownKey : UpKey, false, x);
        }
        foreach (int side in new[] { -1, 1 })
        {
            int key = side < 0 ? LeftKey : RightKey, edge = side < 0 ? p.Left : p.Right;
            // The next one may touch this one, like the ropes of Las Vegas with their posts
            if (Learns) foreach (var q in _platforms.Where(q => q.Kind != LadderKind && q.Id != p.Id && Math.Abs(q.Top - p.Top) <= 12 && q.Under(edge + 8 * side)))
                yield return new(q.Id, edge, key, false, edge + 8 * side);
            var (id, at) = Falls(edge + 3 * side, p.Top + 1, []);
            if (id >= 0 && id != p.Id) yield return new(id, edge, key, false, at);
            for (int x = p.Left + 10; x <= p.Right - 10; x += 8)
                for (int held = Jump.Length; held >= 2; held -= 2)
                {
                    (int from, int steps) = (x, held);
                    for (int i = 0; i < Jump.Length; i++) jump[i] = (from + side * (Steered(StepWidth) * Math.Min(i, steps) + Steered(StepWidthLetGo) * Math.Max(0, i - steps)), p.Top + Jump[i]);
                    (id, at) = Falls(x, p.Top, jump);
                    if (id >= 0 && id != p.Id && at > _platforms[id].Left + 8 && at < _platforms[id].Right - 8) yield return new(id, x, key, true, at, x + side * Steered(StepWidth) * held);
                }
        }
    }

    /// <summary>The first step of the shortest way to a place on a platform.</summary>
    Way? Plan(int from, int x, int to)
    {
        var best = new Dictionary<int, (int Cost, int X, Way First)>();
        var queue = new PriorityQueue<int, int>();
        void Offer(int at, int cost, Way? first)
        {
            foreach (var w in Ways(at))
            {
                int c = cost + Math.Abs(w.From - (first == null ? x : best[at].X)) + (w.Key is UpKey or DownKey ? 100 : w.Jumps ? (_platforms[at].Kind == RopeKind ? 900 : 60) : 200) + CostOfFailure * (Failures.GetValueOrDefault(Key(at, w)) + Failures.GetValueOrDefault(Pair(at, w)) * 2 / 3);
                if (w.To == from || best.TryGetValue(w.To, out var b) && b.Cost <= c) continue;
                best[w.To] = (c, w.ArrivesAt, first ?? w);
                queue.Enqueue(w.To, c);
            }
        }
        Offer(from, 0, null);
        while (queue.TryDequeue(out int at, out int cost))
        {
            if (cost > best[at].Cost) continue;
            if (at == to) return best[at].First;
            Offer(at, cost, best[at].First);
        }
        return null;
    }

    const int Figures = 8;

    /// <summary>The nearest other figure at the player's height, as a distance to the side; 0 = none.</summary>
    int Threat(int reach)
    {
        int nearest = 0;
        for (int i = 1; i < Figures; i++)
        {
            int kind = game[game.Layout.KindOfFigure + i];
            if ((Learns ? kind is 0 or 1 : kind != 3) || game.Place(game[game.Layout.SpriteOfFigure + i]) is not { } at || Math.Abs(at.Y - game[Y]) > 35) continue;
            int d = at.X - game[X];
            if (d != 0 && Math.Abs(d) <= reach && (nearest == 0 || Math.Abs(d) < Math.Abs(nearest))) nearest = d;
        }
        return nearest;
    }

    /// <summary>
    /// With unlimited ammunition: go on now although somebody is near. In the original the shots run out sooner or later, which ends the waiting
    /// for somebody whom they do not hit; without an end the player stood there and shot until it had lost its lives (M8, Alcatraz).
    /// </summary>
    long _goesOnUntil;
    bool WouldShoot => game[Ammunition] > 0 && game.Time >= _goesOnUntil;

    /// <summary>Shoots while somebody is near. Standing only.</summary>
    void Defend()
    {
        const int GoesOnFor = 4000;
        int before = game[Ammunition];
        for (int shots = 0; Stands && WouldShoot && Threat(ShootsWithin) is var d and not 0; shots++)
        {
            if (shots == 6) { if (game[Ammunition] >= before) _goesOnUntil = game.Time + GoesOnFor; return; }
            if (d < 0 != (game[Faces] != 1)) { Tap(d < 0 ? LeftKey : RightKey, 40); Until(() => game[State] == Standing, 300); }
            Tap(ShootKey, 40);
            Until(() => game[State] == Standing, 600);
        }
    }

    /// <summary>Walks on the platform the player stands on. False when something else happened on the way.</summary>
    bool WalkTo(int x, int tolerance = 8)
    {
        for (int tries = 0; tries < 20; tries++)
        {
            if (!Stands) return false;
            Defend();
            int d = x - game[X];
            if (Math.Abs(d) <= tolerance) return true;
            int key = d < 0 ? LeftKey : RightKey, on = game[StandsOn];
            game.Key(key, true);
            // A step of the walk is 15 wide; the key is let go early enough for the last one
            Until(() => !Stands || game[StandsOn] != on || Threat(StopsWithin) != 0 && WouldShoot || (d < 0 ? game[X] - x : x - game[X]) <= 7, 6000);
            game.Key(key, false);
            game.Wait(90);
        }
        return Stands && Math.Abs(x - game[X]) <= 2 * tolerance;
    }

    void Take(Way way)
    {
        var target = _platforms[way.To];
        if (way.Key is UpKey or DownKey)
        {
            if (!WalkTo(way.From)) return;
            int scene = game[Scene], feet = target.Top - StandHeight;
            game.Key(way.Key, true);
            Until(() => game[Scene] != scene || (game[StandsOn] == way.To && Math.Abs(game[Y] - feet) <= 6) || game[State] > 24, 5000);
            game.Key(way.Key, false);
            game.Wait(150);
            return;
        }
        if (way.Jumps)
        {
            if (!WalkTo(way.From)) return;
            game.Key(way.Key, true);
            game.Key(JumpKey, true);
            game.Wait(120);
            game.Key(JumpKey, false);
            Until(() => Stands || (way.Key == LeftKey ? game[X] <= way.LetGoAt + 4 : game[X] >= way.LetGoAt - 4), 1500);
            game.Key(way.Key, false);
        }
        else
        {
            int on = game[StandsOn];
            game.Key(way.Key, true);
            Until(() => game[StandsOn] != on || !Stands, 5000);
            game.Key(way.Key, false);
        }
        Until(() => Stands, 2500);
    }

    /// <summary>Where one can stand now: the platforms with their edges.</summary>
    public IReadOnlyList<(int Id, int Left, int Right)> Places() { ReadPlatforms(); return [.. _platforms.Where(p => p.Kind != LadderKind).Select(p => (p.Id, p.Left, p.Right))]; }

    /// <summary>Goes to a place and does something there, as often as needed, until the goal is reached.</summary>
    public bool Reach(string goal, int x, int platform, Action act, Func<bool> done)
    {
        int scene = game[Scene], lives = game[Lives], stuck = 0;
        while (!Late)
        {
            if (done()) { log($"{game.Time} ms: {goal}: done. Lives {game[Lives]}, health {game[Health]}, ammunition {game[Ammunition]}"); return true; }
            if (game[Lives] != lives) { log($"{game.Time} ms: {goal}: lives {lives} -> {game[Lives]}"); lives = game[Lives]; if (lives <= 0) return false; }
            if (game[Scene] != scene) { log($"{game.Time} ms: {goal}: came to scene {game[Scene]} instead"); return false; }
            if (!Stands) { game.Wait(20); continue; }
            ReadPlatforms();
            int on = game[StandsOn];
            if (on >= _platforms.Count || _platforms[on].Kind == LadderKind) { Tap(UpKey, 200); continue; }
            if (Talks) log($"{game.Time} ms: on {on} at {game[X]},{game[Y]}, health {game[Health]}, next {(on == platform ? "act" : Plan(on, game[X], platform))}");
            if (on == platform) { if (WalkTo(x)) act(); continue; }
            if (Plan(on, game[X], platform) is { } way)
            {
                stuck = 0;
                Take(way);
                if (Learns && game[Scene] == scene && Stands && game[StandsOn] is var now && now != way.To && (way.Jumps || now != on)) { Failures.AddOrUpdate(Key(on, way), 1, (_, n) => n + 1); Failures.AddOrUpdate(Pair(on, way), 1, (_, n) => n + 1); }
            }
            else if (stuck++ < Patience) game.Wait(100);
            else { log($"{game.Time} ms: {goal}: no way from platform {on} to {platform} among {string.Join(" | ", _platforms.Select(p => $"{p.Id}:{p.Kind} {p.Left},{p.Top} {p.Right},{p.Bottom}"))}"); return false; }
        }
        log($"{game.Time} ms: {goal}: too late. Scene {game[Scene]}, at {game[X]},{game[Y]} on {game[StandsOn]}, state {game[State]}");
        return false;
    }

    /// <summary>The player must look at what they pull.</summary>
    public void PullAt(int x)
    {
        int scene = game[Scene];
        if (game[Faces] != 1) { WalkTo(x - 30); WalkTo(x); return; }
        Tap(PullKey);
        Until(() => game[Scene] != scene, 400);
        Until(() => game[Scene] != scene || Stands, 3000);
    }

    /// <summary>Pulls the rope under the "exit" sign.</summary>
    bool Exit(int rope, int platform)
    {
        int x = rope - 22, next = game[Scene] == 3 ? Finale : game[Scene] + 1;
        int scene = game[Scene];
        return Reach($"exit of scene {scene}", x, platform, () => PullAt(x), () => game[Scene] != scene) && Until(() => game[Scene] == next && (next == Finale || Stands), 30_000) && Arrive();
    }

    /// <summary>Called in every room the player has entered, for instance to take pictures.</summary>
    public Action<int>? Arrived { get; init; }

    bool Arrive()
    {
        Arrived?.Invoke(game[Scene]);
        return true;
    }

    const int Finale = 7;

    const int Portal = 801, MalletRoom = 6;

    /// <summary>
    /// The way with the piece the location is about, a mallet: in the third room a handle on the toilet opens, after some pulls, a hole to a
    /// room with the mallet on top. A hole leads back. With the mallet the finale ends differently.
    /// </summary>
    public bool PlayWithMallet()
    {
        Until(() => game[Scene] == 0 && Stands && game[game.Layout.Count] > 0, 40_000);
        return Exit(206, 10) && Exit(227, 12) && FetchMallet() && Exit(263, 9) && Exit(191, 12) && game[Scene] == Finale && Until(() => game[game.Layout.NextRoom] == -1, 60_000);
    }

    /// <summary>The detour from the third room and back to it.</summary>
    public bool FetchMallet()
    {
        while (game[Scene] != MalletRoom)
        {
            if (!Reach("handle", 108, 11, () => PullAt(108), () => game.Place(Portal) != null)) return false;
            if (!Reach("hole", 240, 12, () => game.Wait(100), () => game[Scene] == MalletRoom || game.Place(Portal) == null)) return false;
        }
        Until(() => Stands, 10_000);
        return Reach("mallet", 0, 9, () => PullAt(0), () => game[PieceFound] == 1)
            && Reach("hole back", 270, 6, () => PullAt(270), () => game[Scene] == 2) && Until(() => Stands, 10_000);
    }

    /// <summary>The short way: the four rooms one after the other, then the finale, which needs no player. Ends when the results are coming.</summary>
    public bool PlayDirect()
    {
        Until(() => game[Scene] == 0 && Stands && game[game.Layout.Count] > 0, 40_000);
        Arrive();
        return Exit(206, 10) && Exit(227, 12) && Exit(263, 9) && Exit(191, 12) && game[Scene] == Finale && Until(() => game[game.Layout.NextRoom] == -1, 60_000);
    }
}
