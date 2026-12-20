using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using ArcadeAmerica.Vm;
using Xunit;
using static ArcadeAmerica.Tests.TinyFile;

namespace ArcadeAmerica.Tests;

/// <summary>What levels need on top of the menu: touching sprites, aiming, curves, and the keyboard as the scripts' sticks.</summary>
public class LevelTests
{
    const int Left = 37, Up = 38, Right = 39, Down = 40, KeyZ = 90;

    static Machine Play(GameFile file)
    {
        var output = new NoOutput();
        var m = new Machine(new MachineSettings(_ => file, output, output, output));
        m.Start("TINY.BIN");
        return m;
    }

    /// <summary>A sprite with one picture of the given size; the colours are row by row, 0 is transparent.</summary>
    static int AddSprite(TinyFile f, int width, int height, params byte[] pixels)
    {
        int stride = width + 3 & ~3;
        int picture = f.Add(ResourceType.Bitmap, []);
        // The file keeps rows from the bottom up and filled to four bytes
        byte[] rows = [.. Enumerable.Range(0, height).Reverse().SelectMany(y => pixels.Skip(y * width).Take(width).Concat(new byte[stride - width]))];
        f.ReplaceData(picture, [.. Words(0, width, stride, height, 0, 0, 0, N(picture), 0, 0), .. rows]);
        return f.Add(ResourceType.Sprite, Words(0, 1, 1, 0, 0, 0, N(5), 0, 0, 0, N(picture), 0, 0, 0, 0));
    }

    static int[] MoveTo(int sprite, int x, int y) => [0x3F, N(sprite), N(x), N(y)];

    /// <summary>Two sprites; the second starts 10 to the right of the first. Returns the machine after both are shown and watched.</summary>
    static Machine Pair(int keep, out Sprite a, out Sprite b, params byte[] pixels)
    {
        var f = new TinyFile();
        int first = AddSprite(f, 2, 2, pixels), second = AddSprite(f, 2, 2, pixels);
        int touched = f.Script(Expression(Set(1, 1)));
        int path = f.Add(ResourceType.Path, Words(0x12, 0));
        int start = f.Script(MoveTo(first, 0, 0), MoveTo(second, 10, 0), [0x05, N(first), N(path), 0], [0x05, N(second), N(path), 0],
            [0x21, N(first), N(second), N(touched), 0, 0, keep, 0, 0]);
        var m = Play(f.Build(start));
        m.RunFor(5);
        (a, b) = (m.Layer.Sprites.Single(s => s.Id == first), m.Layer.Sprites.Single(s => s.Id == second));
        return m;
    }

    static readonly byte[] Full = [1, 1, 1, 1], Diagonal = [1, 0, 0, 1];

    [Fact]
    public void TouchingSpritesRunTheirScriptOnceUnlessTheyAreKept()
    {
        foreach (int keep in new[] { 0, 1 })
        {
            int runs = 0;
            var m = Pair(keep, out _, out var b, Full);
            m.Data.Written = (address, _) => { if (address == DataSegment.GlobalAddress(1)) runs++; };
            m.RunFor(20);
            Assert.Equal(0, runs);
            m.Layer.SetPosition(b, 1, 0, relative: false);
            m.RunFor(5);
            Assert.Equal(keep == 1 ? 5 : 1, runs);
        }
    }

    [Fact]
    public void OnlyVisiblePixelsTouch()
    {
        int runs = 0;
        var m = Pair(1, out _, out var b, Diagonal);
        m.Data.Written = (address, _) => { if (address == DataSegment.GlobalAddress(1)) runs++; };
        m.Layer.SetPosition(b, 1, 0, relative: false); // the boxes overlap, the diagonals do not
        m.RunFor(5);
        Assert.Equal(0, runs);
        m.Layer.SetPosition(b, 1, 1, relative: false);
        m.RunFor(1);
        Assert.Equal(1, runs);
        m.Layer.Hide(b);
        m.RunFor(5);
        Assert.Equal(1, runs);
    }

    /// <summary>The end of a ray must lie on the box's edge and in the ray's direction, as well as whole numbers allow.</summary>
    [Fact]
    public void ARayEndsOnTheEdgeInItsDirection()
    {
        var box = new Box(-400, -300, 400, 300);
        for (int angle = 0; angle < 3600; angle += 7)
        {
            var (x, y) = Geometry.RayToEdge(50, -20, angle, box);
            Assert.True(x == box.Left || x == box.Right || y == box.Top || y == box.Bottom, $"{angle}: {x},{y}");
            double length = Math.Sqrt((x - 50) * (x - 50) + (y + 20) * (y + 20));
            Assert.InRange(x, 50 + length * Math.Sin(angle * Math.PI / 1800) - 1.5, 50 + length * Math.Sin(angle * Math.PI / 1800) + 1.5);
            Assert.InRange(y, -20 + length * Math.Cos(angle * Math.PI / 1800) - 1.5, -20 + length * Math.Cos(angle * Math.PI / 1800) + 1.5);
        }
    }

    /// <summary>The values of the variables g4391 and g4392 in a recording of the original (2026-12-13): the jump into the level, ten steps.</summary>
    [Fact]
    public void ACurveHasTheOriginalsPoints()
    {
        (int, int)[] recorded = [(-419, 87), (-407, 62), (-395, 44), (-383, 33), (-371, 30), (-360, 33), (-348, 44), (-336, 62), (-324, 87), (-311, 120)];
        Assert.Equal(recorded, Enumerable.Range(1, 10).Select(i => { var (x, y) = Geometry.OnCurve(i, 10, -430, 120, -371, 30, -311, 120); return ((int)x, (int)y); }));
    }

    // ---- Sticks ----

    /// <summary>Attaches the keyboard to stick 0. Its script notes the code in g1; a double "up" sets g3.</summary>
    static Machine WithStick(out List<int> codes)
    {
        var f = new TinyFile();
        int moved = f.Script(Expression(0x04, 1, 0, 0x02, 0xFF, 0x13, 0x08)), twice = f.Script(Expression(Set(3, 1)));
        int[][] keys = [.. new[] { (3, Up), (5, Down), (7, Left), (6, Right), (1, KeyZ) }.Select(k => Call(107, 0, k.Item1, k.Item2))];
        int start = f.Script([.. keys, [0x53, N(0), N(0), 2, 0], [0x54, N(0), N(moved)], [0x52, N(0), N(0), N(twice), 0x33, 0xFF, 0, 0]]);
        var m = Play(f.Build(start));
        var seen = codes = [];
        m.Data.Written = (address, value) => { if (address == DataSegment.GlobalAddress(1)) seen.Add(value); };
        return m;
    }

    static void Key(Machine m, int key, bool down, uint wait = 5) { m.Send(new InputEvent(down ? InputKind.KeyDown : InputKind.KeyUp, key)); m.RunFor(wait); }

    [Fact]
    public void ArrowKeysGiveDirectionsAndOthersButtons()
    {
        var m = WithStick(out var codes);
        Key(m, Up, true); Key(m, Up, true); // key repeat does not count
        Key(m, Right, true);
        Key(m, KeyZ, true); Key(m, KeyZ, false);
        Assert.Equal([3, 10, 1, 0xFE], codes);
        codes.Clear();
        Key(m, Up, false, 100); // from a diagonal: the new direction counts only after 200 ms
        Assert.Empty(codes);
        m.RunFor(150);
        Assert.Equal([7], codes);
        codes.Clear();
        Key(m, Left, true); // both ways at once is the middle
        Key(m, Right, false, 250);
        Key(m, Left, false);
        Assert.Equal([0, 6, 0], codes);
    }

    [Fact]
    public void ADoublePressRunsItsScriptWhenItIsFastEnough()
    {
        foreach (uint pause in new uint[] { 20, 300 })
        {
            var m = WithStick(out _);
            Key(m, Up, true); Key(m, Up, false, pause); Key(m, Up, true); Key(m, Up, false, 300);
            Assert.Equal(pause == 20 ? 1 : 0, m.Data.GetGlobal(3));
        }
    }

    [Fact]
    public void ThePausedGameLetsGoOfTheStickAndTakesTheKeysDownAfterwards()
    {
        var m = WithStick(out var codes);
        Key(m, Right, true);
        Key(m, 0x13, true); Key(m, 0x13, false, 50);
        Key(m, 0x13, true); Key(m, 0x13, false, 50);
        Assert.Equal([7, 0, 7], codes);
    }

    /// <summary>90 does a step now, and what is left of the path is forgotten when the step takes time; 91 adds a step to the end.</summary>
    [Theory, InlineData(90), InlineData(91)]
    public void AStepIsDoneAtOnceOrAppended(int function)
    {
        var f = new TinyFile();
        int sprite = AddSprite(f, 2, 2, Full);
        int path = f.Add(ResourceType.Path, Words(0x0B, N(100), 0, 0x0C, N(30), N(0), 0));
        var m = Play(f.Build(f.Script([0x05, N(sprite), N(path), 0], Call(function, sprite, 0x0C, 50, 0, 0), [0x0B, 1])));
        Assert.Equal(function == 90 ? 50 : 0, m.Layer.Sprites.Single().X);
        var places = new List<int>();
        for (int i = 0; i < 200; i++) { m.RunMillisecond(); if (places.Count == 0 || places[^1] != m.Layer.Sprites.Single().X) places.Add(m.Layer.Sprites.Single().X); }
        Assert.Equal(function == 90 ? [50, 30] : [0, 30, 50], places);
    }

    /// <summary>The riders of Las Vegas' turning rope find their picture by the number of the placed bitmap, not of the bitmap behind it.</summary>
    [Fact]
    public void ASpriteNamesItsPlacedPictureByTheNumberOfThePlace()
    {
        var f = new TinyFile();
        int bitmap = f.Add(ResourceType.Bitmap, [.. Words(0, 4, 4, 1, 0, 0, 0, 0, 0, 0), 1, 1, 1, 1]);
        int placed = f.Add(ResourceType.PlacedImage, Words(N(bitmap), 1, 0));
        int sprite = f.Add(ResourceType.Sprite, Words(0, 1, 1, 0, 0, 0, N(5), 0, 0, 0, N(placed), 0, 0, 0, 0));
        int path = f.Add(ResourceType.Path, Words(0x12, 0));
        var m = Play(f.Build(f.Script([0x05, N(sprite), N(path), 0], [0x4B, N(sprite), G(1)])));
        Assert.Equal(placed, m.Data.GetGlobal(1));
    }

    /// <summary>An endless loop in a path is left at its next turn once the script has asked for it.</summary>
    [Fact]
    public void ALoopOfAPathEndsWhenTheScriptSaysSo()
    {
        var f = new TinyFile();
        int sprite = AddSprite(f, 2, 2, Full);
        int path = f.Add(ResourceType.Path, Words(0x0B, N(10), 0, 0x06, 0, 0, 0, 0x0C, N(50), N(0), 0));
        int leave = f.Script([0x19, N(sprite), 1]);
        var m = Play(f.Build(f.Script([0x05, N(sprite), N(path), 0])));
        m.RunFor(200);
        Assert.Equal(0, m.Layer.Sprites.Single().X);
        m.Scripts.Call(Interpreter.Literal(leave), 0, []);
        m.RunFor(20);
        Assert.Equal(50, m.Layer.Sprites.Single().X);
    }

    /// <summary>Levels measure their platforms right after starting them, and count on the picture that is loaded in between.</summary>
    [Fact]
    public void SpritesGoOnWhileAPictureIsLoadedButRunNoScripts()
    {
        var f = new TinyFile();
        int sprite = AddSprite(f, 2, 2, Full);
        int picture = f.Add(ResourceType.Bitmap, [.. Words(0, 4, 4, 1, 0, 0, 0, 0, 0, 0), 1, 1, 1, 1]);
        int script = f.Script(Expression(Set(1, 1)));
        int path = f.Add(ResourceType.Path, Words(0x0C, N(30), N(0), 0, 0x16, N(script), 0));
        int start = f.Script([0x05, N(sprite), N(path), 0], [0x06, 0, N(picture), 0, 0, 0, 0, 0], [0x28, N(sprite), G(5), G(6)], Expression(0x04, 7, 0, 0x02, 1, 0, 0x08), [0x0B, 1]);
        var m = Play(f.Build(start));
        Assert.Equal((30, 0), (m.Data.GetGlobal(5), m.Data.GetGlobal(7)));
        m.RunFor(5);
        Assert.Equal(1, m.Data.GetGlobal(1));
    }

    /// <summary>
    /// The automatic player goes through the four rooms with the keyboard, and leaves the results with Enter for the map. With the detour to
    /// the mallet it plays the easy level: it is not good enough for more.
    /// </summary>
    [SkippableTheory, InlineData(false), InlineData(true)]
    public void AlcatrazCanBeFinished(bool mallet)
    {
        const int Difficulty = 5031;
        var output = new NoOutput();
        var files = new List<string>();
        var m = new Machine(new MachineSettings(GameFiles.Open, output, output, output) { CanPlay = n => n == "ARCALC.BIN" }) { NotPlayable = files.Add };
        m.Start("ARCALC.BIN");
        if (mallet) m.Data.SetGlobal(Difficulty, 0);
        var log = new System.Text.StringBuilder();
        var pilot = new Probe.Pilot(new Probe.PlayableEngine(m, m.Now), s => log.AppendLine(s)) { Deadline = 600_000, ShootsWithin = mallet ? 300 : 220, StopsWithin = mallet ? 250 : 150 };
        Assert.True(mallet ? pilot.PlayWithMallet() : pilot.PlayDirect(), log.ToString());
        Assert.Equal(mallet ? 1 : 0, m.Data.GetGlobal(Probe.Pilot.PieceFound));
        for (int i = 0; i < 30 && files.Count == 0; i++) { m.RunFor(2000); Key(m, 13, true); Key(m, 13, false); }
        Assert.Equal(["ARCMAP.BIN"], files);
    }

    /// <summary>Random keys in every room, with the pause, help and question screens. An unknown operation or a wrong script stops the test.</summary>
    [SkippableTheory, InlineData(0), InlineData(1), InlineData(2), InlineData(3), InlineData(4), InlineData(5), InlineData(6)]
    public void RandomPlayInARoomMeetsNothingUnknown(int room)
    {
        const int FirstRoomScript = 2434; // and the next ones: the developers' way to each room
        int[] often = [Left, Up, Right, Down, KeyZ, 67, 16, 88], seldom = [27, 13, 112, 113, 0x13, ' ', 'Y', 'N', 'O'];
        for (int seed = 0; seed < 3; seed++)
        {
            var random = new Random(10 * room + seed);
            var output = new NoOutput();
            var places = new HashSet<(int, int)>();
            Machine? m = null;
            for (int i = 0; i < 400; i++)
            {
                if (m == null)
                {
                    m = new Machine(new MachineSettings(GameFiles.Open, output, output, output) { CanPlay = n => n == "ARCALC.BIN" }) { NotPlayable = _ => m = null }; // left for the map: start again
                    m.Start("ARCALC.BIN");
                    m.Data.SetGlobal(5031, seed);
                    m.RunFor(500);
                    m.Send(new InputEvent(InputKind.Focus, 1)); // skips the scene at the beginning
                    m.RunFor(14_000);
                    if (room > 0) m.Scripts.Call(Interpreter.Literal(FirstRoomScript + room), 0, []);
                }
                var now = m;
                places.Add((m.Data.GetGlobal(4391), m.Data.GetGlobal(4392)));
                if (i % 10 == 0) m.Data.SetGlobal(Probe.Pilot.Lives, 5);
                var keys = random.Next(40) == 0 ? seldom : often;
                int key = keys[random.Next(keys.Length)], second = often[random.Next(often.Length)];
                Key(now, key, true, (uint)random.Next(10, 200));
                Key(now, second, true, (uint)random.Next(20, 700));
                Key(now, key, false, (uint)random.Next(10, 100));
                Key(now, second, false, (uint)random.Next(10, 100));
                if (now.Paused || i % 20 == 0) foreach (int leave in new[] { now.Paused ? 0x13 : 0, 'N', 13 }) Key(now, leave, true);
                if (i % 10 == 0) ReferenceComposer.Compose(now.View());
            }
            Assert.True(places.Count > 50, $"the player hardly moved: {places.Count} places, seed {seed}");
        }
    }

    /// <summary>The original's own way into the level: "start new game" in the menu, the drive over the map with random keys, the opening scene.</summary>
    [SkippableFact]
    public void StartingANewGameLeadsOverTheMapIntoAlcatraz()
    {
        const int Location = 5104;
        int[] keys = [Left, Up, Right, Down, KeyZ, 67, 16, 88];
        for (int seed = 0; seed < 3; seed++)
        {
            var random = new Random(seed);
            var output = new NoOutput();
            var notPlayable = new List<string>();
            var m = new Machine(new MachineSettings(GameFiles.Open, output, output, output) { Seed = 1_000_000u * (uint)seed, CanPlay = n => n is "ARCSETUP.BIN" or "ARCMAP.BIN" or "ARCALC.BIN" }) { NotPlayable = notPlayable.Add };
            m.Start("ARCSETUP.BIN");
            m.RunFor(8000);
            Key(m, 'S', true); Key(m, 'S', false);
            while (m.File.Name != "ARCALC.BIN" && m.Now < 400_000)
            {
                int key = keys[random.Next(keys.Length)];
                Key(m, key, true, (uint)random.Next(50, 600));
                Key(m, key, false, (uint)random.Next(10, 300));
            }
            while (m.Data.GetGlobal(4392) != 114 && m.Now < 500_000) m.RunMillisecond(); // the player stands in the first room
            Assert.Equal(("ARCALC.BIN", 1, 0), (m.File.Name, m.Data.GetGlobal(Location), m.Data.GetGlobal(5028)));
            Assert.Equal(114, m.Data.GetGlobal(4392));
            Assert.Empty(notPlayable);
        }
    }

    [SkippableFact]
    public void ThePlayerWalksAndJumpsAsInTheRecording()
    {
        var output = new NoOutput();
        var m = new Machine(new MachineSettings(GameFiles.Open, output, output, output) { CanPlay = n => n == "ARCALC.BIN" });
        m.Start("ARCALC.BIN");
        while (m.Data.GetGlobal(4392) != 114 && m.Now < 60_000) m.RunMillisecond();
        m.RunFor(1500);
        // Places of the player, in the order the original had them. The first one differs by 1: see ROADMAP.md, milestone 3.
        Assert.Equal((-310, 114), (m.Data.GetGlobal(4391), m.Data.GetGlobal(4392)));
        Assert.Equal([-295, -280, -265], Places(Right, 250, 4391));
        Assert.Equal([-280, -295, -310], Places(Left, 250, 4391));
        Assert.Equal([99, 89, 79], Places(Up, 250, 4392));

        List<int> Places(int key, uint hold, int variable)
        {
            var places = new List<int>();
            m.Data.Written = (address, value) => { if (address == DataSegment.GlobalAddress(variable) && (places.Count == 0 || places[^1] != value)) places.Add(value); };
            int before = m.Data.GetGlobal(variable);
            Key(m, key, true, hold);
            Key(m, key, false, 1500);
            m.Data.Written = null;
            return [.. places.SkipWhile(p => p == before)];
        }
    }
}
