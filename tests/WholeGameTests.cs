using ArcadeAmerica.Engine;
using ArcadeAmerica.Probe;
using ArcadeAmerica.Shell;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>The automatic player's recorded run through the whole game, from "Start new game" on medium to the good ending (M5).</summary>
[Trait("Category", "Slow")] // the whole game, played: run without them with --filter "Category!=Slow"
public class WholeGameTests
{
    const int Location = 5104, Pieces = 5100, Hour = 5091, Ending = 199;

    /// <summary>The same seed and clock as the probe that recorded the keys; an unknown operation throws.</summary>
    static Machine New(IEnumerable<string>? run = null, string start = "ARCSETUP.BIN")
    {
        GameFiles.Open("ARCSETUP.BIN");
        var silent = new NoOutput();
        foreach (var (section, name, value) in KeysFile.Settings(run ?? [])) silent.Write(section, name, value);
        Machine m = null!;
        m = new Machine(new MachineSettings(GameFiles.Open, silent, silent, silent) { Seed = 1, Clock = () => Explorer.Noon.AddMilliseconds(m.Now) });
        m.Start(start);
        return m;
    }

    static IEnumerable<string> Keys(string run) => File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Runs", run + ".keys"));
    static void Replay(Machine m) => KeysFile.Replay(m, Keys("whole-game"));

    [SkippableFact]
    public void TheRecordedRunReachesTheGoodEndingWithNothingUnknown()
    {
        var m = New();
        var files = new List<string>();
        string last = "";
        m.AfterMillisecond = () => { if (m.File.Name != last) files.Add(last = m.File.Name); };
        Replay(m);
        m.RunFor(5000);

        string[] locations = ["ARCALC.BIN", "ARCVEG.BIN", "ARCCAN.BIN", "ARCRUS.BIN", "ARCOKL.BIN", "ARCALA.BIN", "ARCMAR.BIN", "ARCMIA.BIN", "ARCWAS.BIN", "ARCNEW.BIN", "ARCNEW1.BIN", "ARCWOO.BIN"];
        Assert.Equal(locations, files.Where(locations.Contains).Distinct());
        Assert.Equal(11, m.Data.GetGlobal(Location));
        Assert.Equal(1023, m.Data.GetGlobal(Pieces)); // all ten pieces
        Assert.True(m.Data.GetGlobal(Hour) < 13);
        Assert.Equal(1, m.Data.GetGlobal(Ending)); // the good ending (ARCWOO 2773)
    }

    /// <summary>The whole game on another difficulty: all ten pieces and the good ending (M8). Easy: Miami's three posts must all be down, New York's ape wants 10 hits.</summary>
    [SkippableTheory, InlineData("easy", 0)]
    public void TheWholeGameOnAnotherDifficulty(string run, int difficulty)
    {
        var keys = Keys(run).ToList();
        var m = New(keys);
        KeysFile.Replay(m, keys);
        m.RunFor(5000);
        Assert.Equal(difficulty, m.Data.GetGlobal(5031));
        Assert.Equal(11, m.Data.GetGlobal(Location));
        Assert.Equal(1023, m.Data.GetGlobal(Pieces));
        Assert.Equal(1, m.Data.GetGlobal(Ending));
    }

    public static TheoryData<string> OnHard => [.. Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Runs"), "hard-*.keys").Select(f => Path.GetFileNameWithoutExtension(f))];

    /// <summary>Each location on hard from its start to its end, with the 5 lives, 10 shots and 4 health that a password gives (M8).</summary>
    [SkippableTheory, MemberData(nameof(OnHard))]
    public void EveryLocationCanBeWonOnHard(string run)
    {
        var keys = Keys(run).ToList();
        var m = New(keys, keys.First(k => k.StartsWith("file "))[5..]);
        KeysFile.Replay(m, keys);
        Assert.Equal(2, m.Data.GetGlobal(5031));
        Assert.Equal(-1, m.Data.GetGlobal(Layout.Of(m.File.Name).NextRoom)); // won: there is no next room
        Assert.Equal(1, m.Data.GetGlobal(5103)); // with its piece
        Assert.InRange(m.Data.GetGlobal(5105), 1, 9);
        m.RunFor(3000);
    }

    /// <summary>The other two endings of ARCWOO 2773: g199 = 3 and script 2300 with 0 when pieces are missing, g199 = 2 and 2300 with 1 when the clock has passed 13:00.</summary>
    [SkippableTheory, InlineData("missing-pieces", false, 447, 3), InlineData("whole-game", true, 1023, 2)]
    public void TheOtherEndings(string run, bool late, int pieces, int ending)
    {
        var m = New();
        var keys = Keys(run).ToList();
        // Late: playing slowly enough for two more hours on the game's clock is not practical, so the clock is set on the map before Woodstock (a test setting, not play)
        if (late) keys.Insert(keys.FindIndex(k => k[0] is >= '0' and <= '9' && uint.Parse(k.Split(' ')[0]) >= 3_975_000), "set 5091 13");
        KeysFile.Replay(m, keys);
        m.RunFor(5000);
        Assert.Equal(11, m.Data.GetGlobal(Location));
        Assert.Equal(pieces, m.Data.GetGlobal(Pieces));
        Assert.Equal(ending, m.Data.GetGlobal(Ending));
        m.RunFor(60_000); // the ending plays on without anything unknown
    }

    /// <summary>A point on each location's postcard in the password screen, where no other card lies (by location number).</summary>
    static readonly Dictionary<int, (int X, int Y)> Postcards = new() { [2] = (0, -100), [3] = (220, -110), [4] = (220, 20), [5] = (-50, 0), [6] = (-200, 30), [7] = (-250, 150), [8] = (-80, 100), [9] = (70, 110), [10] = (260, 150), [11] = (60, 250) };

    /// <summary>Each password the run is given at the end of a location, typed on the next location's postcard in a new game, opens that location with the pieces won so far (the original's rules, FORMAT.md).
    /// The scripts' own check (ARCSETUP 377) refuses pieces from 2 to the power of the location upward, but Oklahoma's piece is bit 7 and Miami's bit 8 (ARCOKL 2174 sets them by location).
    /// So the passwords after Oklahoma, the Alamo, Mardi Gras and Miami are refused when they carry Oklahoma's piece. The original refuses them too (Verified on its own postcard, M8).</summary>
    [SkippableFact]
    public void EveryPasswordOfTheRunLeadsOnFromItsLocation()
    {
        var run = New();
        var given = new List<(int Location, int Pieces, string Password)>();
        run.AfterMillisecond = () =>
        {
            if (!Layout.Has(run.File.Name)) return;
            int first = 141 + Layout.Of(run.File.Name).Shift; // the password's ten characters: g140 to g149 in most files, one further in the others
            if (run.Data.GetGlobal(first + 9) == 0) return;
            string word = new([.. Enumerable.Range(first, 10).Select(g => (char)run.Data.GetGlobal(g))]);
            if (given.Count == 0 || given[^1].Password != word) given.Add((run.Data.GetGlobal(Location), run.Data.GetGlobal(Pieces), word));
        };
        Replay(run);
        Assert.Equal(Enumerable.Range(1, 10), given.Select(g => g.Location));

        foreach (var (location, pieces, password) in given)
        {
            var m = New();
            m.RunFor(20_000); // the menu
            Key(m, 'P');
            m.RunFor(3000);
            var (x, y) = Postcards[location + 1];
            Click(m, x, y);
            m.RunFor(2000);
            foreach (char c in password + "\r") m.Send(new InputEvent(InputKind.Character, c));
            m.RunFor(3000);
            Click(m, 180, -200); // done
            m.RunFor(30_000);
            bool accepted = pieces < 1 << location;
            Assert.True((accepted ? location + 1 : 0) == m.Data.GetGlobal(Location), $"{password} after location {location}");
            Assert.Equal(accepted ? pieces : 0, m.Data.GetGlobal(Pieces));
        }
    }

    /// <summary>Saving and loading in every location: the run is saved about once a minute; each save, loaded into a new machine with another seed, plays on with the same keys to the next save and must be equal to it there (M4's saves, now in every file).</summary>
    [SkippableFact]
    public void TheRunGoesOnExactlyAfterASaveInEveryLocation()
    {
        var keys = Keys("whole-game").Where(k => k[0] is >= '0' and <= '9').Select(k => k.Split(' ')).Select(a => (Time: uint.Parse(a[0]), Event: new InputEvent(a[2] == "1" ? InputKind.KeyDown : InputKind.KeyUp, int.Parse(a[1])))).ToList();
        void PlayTo(Machine m, uint to)
        {
            for (int next = keys.FindIndex(k => k.Time >= m.Now); m.Now < to; m.RunMillisecond())
                for (; next >= 0 && next < keys.Count && keys[next].Time <= m.Now; next++) m.Send(keys[next].Event);
        }
        static byte[] State(Machine m) { var s = new MemoryStream(); m.SaveState(s); return s.ToArray(); }

        var whole = New();
        KeysFile.Early(whole); // as the run's first line says
        var saves = new List<(uint Time, string File, byte[] State)>();
        for (uint t = 30_000; t < keys[^1].Time; t += 61_000) { PlayTo(whole, t); Assert.True(whole.CanSave); saves.Add((whole.Now, whole.File.Name, State(whole))); }
        Assert.Subset(saves.Select(s => s.File).ToHashSet(), new HashSet<string> { "ARCALC.BIN", "ARCVEG.BIN", "ARCCAN.BIN", "ARCRUS.BIN", "ARCOKL.BIN", "ARCALA.BIN", "ARCMAR.BIN", "ARCMIA.BIN", "ARCWAS.BIN", "ARCNEW.BIN", "ARCMAP.BIN" });
        for (int i = 0; i + 1 < saves.Count; i++)
        {
            var silent = new NoOutput();
            Machine m = null!;
            m = new Machine(new MachineSettings(GameFiles.Open, silent, silent, silent) { Seed = 99, Clock = () => Explorer.Noon.AddMilliseconds(m.Now) }) { FadesWithoutPalette = true }; // another seed: the saved one must win
            m.RestoreState(new MemoryStream(saves[i].State));
            PlayTo(m, saves[i + 1].Time);
            Assert.True(saves[i + 1].State.AsSpan().SequenceEqual(State(m)), $"a save at {saves[i].Time} in {saves[i].File} did not go on exactly");
        }
    }

    /// <summary>
    /// Miami's hidden bonus ARCMIA1 (ARCMIA 2755, 2758, 2759), played: two logs close the whirlpool in screen 2 until reed switch 46 has
    /// been knocked (bit 16 of g5051). That reed hangs in the bottom strip of screen 3, which is only reached from screen 0 below it. The
    /// run swims up there, knocks the reed, goes back through screens 0 and 1 into the whirlpool, crosses the bonus and comes back.
    /// </summary>
    [SkippableFact]
    public void MiamisHiddenBonusIsPlayedAndLeadsBack()
    {
        var m = New();
        var files = new List<string>();
        string last = "";
        m.AfterMillisecond = () => { if (m.File.Name != last) files.Add(last = m.File.Name); };
        KeysFile.Replay(m, Keys("miami-bonus"));
        m.RunFor(3000);
        Assert.Equal(["ARCMIA.BIN", "ARCMIA1.BIN", "ARCMIA.BIN"], files.SkipWhile(f => f != "ARCMIA.BIN"));
        Assert.DoesNotContain(Keys("miami-bonus"), k => k.StartsWith("set"));
        Assert.Equal(1, m.Data.GetGlobal(5095)); // the bonus is used
        Assert.Equal(2, m.Data.GetGlobal(5028)); // back in screen 2
    }

    /// <summary>Oklahoma's hidden bonus ARCOKL1, played: through the hole in the ground into the cave and out again.</summary>
    [SkippableFact]
    public void OklahomasHiddenBonusIsPlayedAndLeadsBack()
    {
        var m = New();
        var files = new List<string>();
        string last = "";
        m.AfterMillisecond = () => { if (m.File.Name != last) files.Add(last = m.File.Name); };
        KeysFile.Replay(m, Keys("oklahoma-bonus"));
        m.RunFor(3000);
        Assert.DoesNotContain(Keys("oklahoma-bonus"), k => k.StartsWith("set"));
        Assert.Equal(["ARCOKL.BIN", "ARCOKL1.BIN", "ARCOKL.BIN"], files.SkipWhile(f => f != "ARCOKL.BIN"));
    }

    /// <summary>
    /// Washington's hidden bonus room 2 (ARCWAS 2377, 2585, 2586, 2263, 2265, 2589), played: in the Pentagon (room 1) every enemy beaten
    /// while stunned counts (g4426); with more than two, the launcher box over the top-left platform opens a short window in which
    /// standing on that platform pulls the player into room 2. The window expiring resets the count. The run beats two enemies, climbs
    /// to the platform, beats the third there, is pulled in, crosses the room and comes back through its portal to room 1.
    /// </summary>
    [SkippableFact]
    public void WashingtonsHiddenBonusIsPlayedAndLeadsBack()
    {
        var m = New();
        var rooms = new List<int>();
        m.AfterMillisecond = () => { if (m.File.Name == "ARCWAS.BIN") { int r = m.Data.GetGlobal(5028); if (rooms.Count == 0 || rooms[^1] != r) rooms.Add(r); } };
        KeysFile.Replay(m, Keys("washington-bonus"));
        m.RunFor(6000);
        Assert.DoesNotContain(Keys("washington-bonus"), k => k.StartsWith("set"));
        Assert.Equal([1, 2, 1], rooms.SkipWhile(r => r != 1).Take(3));
    }

    /// <summary>
    /// The Alamo's hidden room 3 (ARCALA 2956, 2957, 2967, 3116, 3118, 3194), played: in room 2 the horseshoe sticking out of the barrel
    /// at the top middle, touched, opens a window of 5 seconds in which the top-left platform, where room 2 begins, takes the player into
    /// room 3. Its purple door leads back to room 2, where the horseshoe then does nothing until room 2 is entered another way.
    /// </summary>
    [SkippableFact]
    public void TheAlamosHiddenRoomIsPlayedAndLeadsBack()
    {
        var m = New();
        var rooms = new List<int>();
        m.AfterMillisecond = () => { if (m.File.Name == "ARCALA.BIN") { int r = m.Data.GetGlobal(5028); if (rooms.Count == 0 || rooms[^1] != r) rooms.Add(r); } };
        KeysFile.Replay(m, Keys("alamo-bonus"));
        m.RunFor(6000);
        Assert.DoesNotContain(Keys("alamo-bonus"), k => k.StartsWith("set"));
        Assert.Equal([2, 3, 2], rooms.SkipWhile(r => r != 2).Take(3));
    }

    /// <summary>HD pictures and smooth movement through the whole run (M4b): the scripts must not notice them, so the game ends in exactly the same state.</summary>
    [SkippableFact]
    public void TheWholeRunIsTheSameGameWithHdPicturesAndSmoothMovement()
    {
        static string Play(bool options)
        {
            var m = New();
            if (options)
            {
                m.Movement = new SmoothMovement();
                var pictures = new BothOptionsTests.Doubled();
                var composer = new FineComposer();
                var screen = new uint[FineComposer.Width * FineComposer.Height];
                m.AfterMillisecond = () => { if (m.Now % 200 == 0) composer.Compose(m.View(), pictures, screen); };
            }
            Replay(m);
            m.RunFor(5000);
            Assert.Equal(1, m.Data.GetGlobal(Ending));
            var state = new MemoryStream();
            m.SaveState(state);
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(state.ToArray()));
        }
        Assert.Equal(Play(false), Play(true));
    }

    static void Key(Machine m, int key) { m.Send(new InputEvent(InputKind.KeyDown, key)); m.RunFor(100); m.Send(new InputEvent(InputKind.KeyUp, key)); }
    static void Click(Machine m, int x, int y) { m.Send(new InputEvent(InputKind.MouseDown, 1, x, y)); m.RunFor(80); m.Send(new InputEvent(InputKind.MouseUp, 1, x, y)); }
}
