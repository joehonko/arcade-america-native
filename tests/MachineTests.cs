using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using ArcadeAmerica.Vm;
using Xunit;
using static ArcadeAmerica.Tests.TinyFile;

namespace ArcadeAmerica.Tests;

/// <summary>Runs the game's own scripts without a window. Expected values come from recordings of the original made on 2026-12-13.</summary>
public class MachineTests
{
    const int Escape = 27, Enter = 13, F1 = 112;

    static Machine Create(NoOutput output, List<string>? opened = null) => new(new MachineSettings(name => { opened?.Add(name); return GameFiles.Open(name); }, output, output, output));

    static void Press(Machine m, int key)
    {
        m.Send(new InputEvent(InputKind.KeyDown, key));
        m.Send(new InputEvent(InputKind.KeyUp, key));
    }

    static short[] Globals(Machine m, params int[] numbers) => [.. numbers.Select(n => m.Data.GetGlobal(n))];

    /// <summary>
    /// Which sprites' paths ran scripts, in order, from the day scene to the end of the intro. This is g5017 in the recording of the
    /// original, without 1643 and 2312: those are the original noting whose pictures it loads, which this engine does not do.
    /// </summary>
    static readonly int[] IntroEvents =
    [
        974, 1025, 977, 1025, 1088, 1109, 1025, 1109, 1025, 977, 1109, 1171, 977, 1109, 977, 1088, 977, 1109, 977, 1025, 1336, 977, 1109, 1311, 977,
        1301, 977, 1171, 1025, 1109, 1025, 1357, 1368, 1445, 1368, 1570, 1604, 1445, 1385, 1518, 1410, 1518, 1937, 1990, 2084, 1990, 2096, 2113, 2125,
        2153, 2169, 2166, 2169, 2213, 2231, 2247, 2263, 2292, 2391, 2292, 2420, 2432,
    ];

    [SkippableFact]
    public void TheIntroRunsInTheOriginalsOrderAndLeadsToTheMenu()
    {
        var files = new List<string>();
        var events = new List<int>();
        var m = Create(new NoOutput(), files);
        m.Data.Written = (address, value) => { if (address == DataSegment.GlobalAddress(5017) && (events.Count == 0 || events[^1] != value)) events.Add(value); };
        m.Start();
        Assert.Equal(["ARCADE.BIN"], files);
        m.RunFor(150_000);
        Assert.Equal(["ARCADE.BIN", "ARCSETUP.BIN"], files);
        Assert.Equal(IntroEvents, events.SkipWhile(e => e != 974));
        Assert.False(m.IsDark);
        Assert.Equal(0, m.Data.GetGlobal(2279)); // the main menu
    }

    [SkippableFact]
    public void SpaceSkipsTheIntro()
    {
        var files = new List<string>();
        var m = Create(new NoOutput(), files);
        m.Start();
        for (int i = 0; i < 20 && files.Count < 2; i++) { Press(m, ' '); m.RunFor(3000); }
        Assert.Equal("ARCSETUP.BIN", files[^1]);
    }

    /// <summary>The keys of the recording: O, then I, D, E, F, M, Enter. All variables had the recorded values; these are the ones about the options.</summary>
    [SkippableFact]
    public void OptionsChangeAndAreRememberedAsInTheOriginal()
    {
        int[] working = [2286, 2287, 2288, 2289, 2290, 2291], saved = [5109, 5112, 5113, 5031, 5094, 5114];
        var output = new NoOutput();
        var m = Create(output);
        m.Start("ARCSETUP.BIN");
        m.RunFor(3000);
        Assert.Equal([3, 0, 0, 1, 2, 0], Globals(m, saved));
        Press(m, 'O');
        m.RunFor(1000);
        Assert.Equal([3, 0, 0, 1, 2, 0], Globals(m, working));
        foreach (char key in "IDEFM") { Press(m, key); m.RunFor(1000); }
        Assert.Equal([1, 1, 0, 2, 0, 1], Globals(m, working));
        Press(m, Enter);
        m.RunFor(1000);
        Assert.Equal([1, 1, 0, 2, 0, 1], Globals(m, saved));
        // What the original wrote to 7THLEVEL.INI after the same keys
        string[] names = ["InputMethod1", "AmbientsOff", "Difficulty", "MusicSource", "ForeAudioOff", "BackAudioOff", "EffectsOff"];
        Assert.Equal(["1", "0", "2", "0", "1", "0", "1"], names.Select(n => output.Read("Arcade America", n)));

        var again = Create(output);
        again.Start("ARCSETUP.BIN");
        again.RunFor(3000);
        Assert.Equal([1, 1, 0, 2, 0, 1], Globals(again, saved));
    }

    /// <summary>All three choices in the recorded order. On Windows 3.1 the second one is left out.</summary>
    [SkippableFact]
    public void TheInputChoiceGoesRoundAsInTheOriginal()
    {
        var m = Create(new NoOutput());
        m.Start("ARCSETUP.BIN");
        m.RunFor(3000);
        Press(m, 'O');
        m.RunFor(1000);
        var values = new List<short>();
        for (int i = 0; i < 4; i++) { Press(m, 'I'); m.RunFor(1000); values.Add(m.Data.GetGlobal(2286)); }
        Assert.Equal([1, 2, 3, 1], values);
    }

    [SkippableFact]
    public void HelpAndPasswordsOpenAndReturnToTheMenu()
    {
        var m = Create(new NoOutput());
        m.Start("ARCSETUP.BIN");
        m.RunFor(3000);
        foreach (var (key, screen) in new[] { (F1, 4), ((int)'P', 3), ((int)'O', 1) })
        {
            Press(m, key);
            m.RunFor(5000);
            Assert.Equal(screen, m.Data.GetGlobal(2279));
            Press(m, Escape);
            m.RunFor(5000);
            Assert.Equal(0, m.Data.GetGlobal(2279));
        }
    }

    [SkippableFact]
    public void TheMenuRefusesThePauseKey() // its pause script answers 1
    {
        var m = Create(new NoOutput());
        m.Start("ARCSETUP.BIN");
        m.RunFor(3000);
        Press(m, 0x13);
        m.RunFor(10);
        Assert.False(m.Paused);
    }

    [Fact]
    public void ThePauseKeyStopsSpritesAndScripts()
    {
        var m = WithSprite(_ => [[0x11, N(10), 0], [9, N(100), 0, 0, N(1000), N(20), 0, 0, 0, 0, 0, 0]], out var s);
        m.RunFor(100);
        Press(m, 0x13);
        m.RunFor(10);
        Assert.True(m.Paused);
        int x = s.X;
        m.RunFor(5000);
        Assert.Equal(x, s.X);
        Press(m, 0x13);
        m.RunFor(12);
        Assert.False(m.Paused);
        Assert.InRange(s.X, x + 1, x + 30);
    }

    [SkippableFact]
    public void AClickOnOptionsDoesWhatItsKeyDoes()
    {
        var m = Create(new NoOutput());
        m.Start("ARCSETUP.BIN");
        m.RunFor(3000);
        var options = m.Layer.Sprites.Single(s => s.Id == 645);
        m.Send(new InputEvent(InputKind.MouseDown, 1, (options.Box.Left + options.Box.Right) / 2, (options.Box.Top + options.Box.Bottom) / 2));
        m.RunFor(1000);
        Assert.Equal(1, m.Data.GetGlobal(2279));
    }

    /// <summary>After a minute without input the original plays a level as a demonstration. Levels come with milestone 3.</summary>
    [SkippableFact]
    public void ALevelThatCannotBePlayedYetLeadsBackToAWorkingMenu()
    {
        var files = new List<string>();
        var refused = new List<string>();
        var output = new NoOutput();
        var m = new Machine(new MachineSettings(name => { files.Add(name); return GameFiles.Open(name); }, output, output, output) { CanPlay = name => name.StartsWith("ARCSETUP") });
        m.NotPlayable = refused.Add;
        m.Start("ARCSETUP.BIN");
        m.RunFor(70_000);
        Assert.Single(refused);
        Assert.Equal(["ARCSETUP.BIN", "ARCSETUP.BIN"], files);
        Press(m, 'O');
        m.RunFor(2000);
        Assert.Equal(1, m.Data.GetGlobal(2279));
        Press(m, Escape);
        m.RunFor(2000);
        Press(m, 'S'); // start a game
        m.RunFor(20_000);
        Assert.Equal(2, refused.Count);
    }

    /// <summary>Random keys and clicks all over the menu, as no person would do it. An unknown operation or a wrong script stops the test.</summary>
    [SkippableTheory]
    [InlineData(1), InlineData(2), InlineData(3), InlineData(4), InlineData(5), InlineData(6)]
    public void RandomPlayInTheMenuMeetsNothingUnknown(int seed)
    {
        int[] keys = [.. "ABCDFGHIKMOPRSUX0123456789 ".Select(c => (int)c), Escape, Enter, F1, 8, 9, 33, 34, 37, 38, 39, 40, 106, 107, 109];
        var random = new Random(seed);
        var output = new NoOutput();
        var m = new Machine(new MachineSettings(GameFiles.Open, output, output, output) { Seed = (uint)seed, CanPlay = n => n == "ARCSETUP.BIN" });
        m.Start("ARCSETUP.BIN");
        for (int i = 0; i < 200 && !m.HasEnded; i++)
        {
            for (int j = 0; j < 4; j++) m.Send(new InputEvent(InputKind.MouseMove, 0, random.Next(-250, 250), random.Next(-280, 280)));
            if (random.Next(4) == 0 && m.Layer.Sprites.Count > 0)
            {
                var box = m.Layer.Sprites[random.Next(m.Layer.Sprites.Count)].Box;
                m.Send(new InputEvent(InputKind.MouseDown, 1, (box.Left + box.Right) / 2, (box.Top + box.Bottom) / 2));
            }
            else
            {
                int key = keys[random.Next(keys.Length)];
                m.Send(new InputEvent(InputKind.KeyDown, key, Control: random.Next(8) == 0));
                m.Send(new InputEvent(InputKind.Character, key));
                m.Send(new InputEvent(InputKind.KeyUp, key));
            }
            m.RunFor((uint)random.Next(10, 2500));
            ReferenceComposer.Compose(m.View());
        }
    }

    /// <summary>The table may only call an operation verified when the engine runs it.</summary>
    [Fact]
    public void EveryVerifiedOperationIsKnown()
    {
        var output = new NoOutput();
        var m = new Machine(new MachineSettings(_ => throw new FileNotFoundException(), output, output, output));
        foreach (string[] row in System.IO.File.ReadLines("OPERATIONS.md").Where(l => l.StartsWith("| 0x") || l.StartsWith("| call#")).Select(l => l.Split('|', StringSplitOptions.TrimEntries)))
        {
            if (row[5] != "Verified" || row[2] == "case") continue;
            if (row[1].StartsWith("0x")) Assert.True(m.Scripts.Knows(Convert.ToInt32(row[1], 16)), row[1]);
            else Assert.Contains(int.Parse(row[1][5..]), m.Scripts.RegisteredBuiltIns);
        }
    }

    // ---- Sounds ----

    sealed class Heard : IAudioOutput
    {
        public readonly List<string> Log = [];
        public void PlaySound(int id, SoundClip clip, int repeats, int fadeOut, double from = 0) => Log.Add($"+{id}");
        public void StopSound(int id) => Log.Add($"-{id}");
        public void PlayMusic(MusicTrack track, int repeats, double from = 0) { }
        public void StopMusic() { }
        public void Pause(bool on) { }
        public void SetVolume(int sound, int music) { }
    }

    /// <summary>A sound recording of the original shows the same: the ringing 609 repeats for ever, but is silent from the moment 967 starts, and 968 cuts off 2461.</summary>
    [SkippableFact]
    public void TheRingingInTheIntroStopsWhenTheTalkingStarts()
    {
        var heard = new Heard();
        var other = new NoOutput();
        var m = new Machine(new MachineSettings(GameFiles.Open, heard, other, other));
        m.Start();
        m.RunFor(90_000);
        Assert.Equal(["+608", "-608", "+609", "-609", "+967", "-967", "+2461", "-2461", "+968"], heard.Log.Take(9));
    }

    /// <param name="sounds">Mixes and priority of the sounds 1, 2, ... They start one after the other.</param>
    static string PlayInTurn(params (bool Mixes, int Priority)[] sounds)
    {
        var f = new TinyFile();
        var ids = sounds.Select(s => f.Add(ResourceType.Sound, [.. Words(2205, 0, s.Mixes ? 0x100 : 0, 1, s.Priority, 0, 1, 1, 22050, 0, 44100, 0, 2, 16), .. new byte[2205]])).ToList();
        var file = f.Build(f.Script([.. ids.Select(id => (int[])[0x08, N(id), 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0])]));
        var heard = new Heard();
        var other = new NoOutput();
        var m = new Machine(new MachineSettings(_ => file, heard, other, other));
        m.Start("TINY.BIN");
        return string.Join(" ", heard.Log);
    }

    [Fact]
    public void SoundsEndOthersOrWaitAccordingToTheirMarks()
    {
        Assert.Equal("+1 -1 +2", PlayInTurn((false, 1), (false, 1)));
        Assert.Equal("+1 +2 +3", PlayInTurn((true, 1), (false, 1), (true, 1)));
        Assert.Equal("+1", PlayInTurn((false, 100), (false, 1)));
        Assert.Equal("+1", PlayInTurn((false, 100), (true, 1)));
        Assert.Equal("+1 +2", PlayInTurn((false, 100), (true, 0)));
    }

    // ---- Sprite paths, with files made here ----

    /// <summary>Path step 0x15: an operation inside the path.</summary>
    static int[] RunOnPath(byte[] tokens) { var op = Expression(tokens); return [0x15, 2 * op.Length + 4, .. op]; }

    static Machine WithSprite(Func<TinyFile, int[][]> path, out Sprite sprite, int frames = 3)
    {
        var f = new TinyFile();
        var pictures = Enumerable.Range(0, frames).Select(i => f.Add(ResourceType.Bitmap, [.. Words(0, 2, 2, 2, 0, 0, 0, 0, 0, 0), 1, 1, 1, 1])).ToList();
        int id = f.Add(ResourceType.Sprite, Words([0, frames, frames, 0, 0, 0, N(5), 0, 0, 0, .. pictures.Select(N), 0, 0, 0, 0]));
        int steps = f.Add(ResourceType.Path, [.. path(f).SelectMany(Words)]);
        int start = f.Script([0x3F, N(id), N(10), N(20)], [0x05, N(id), N(steps), 0], [0x0B, 1]);
        var file = f.Build(start);
        var output = new NoOutput();
        var m = new Machine(new MachineSettings(_ => file, output, output, output));
        m.Start("TINY.BIN");
        sprite = m.Layer.Sprites.Single();
        return m;
    }

    [Fact]
    public void AnimationShowsEachFrameForItsTime()
    {
        var m = WithSprite(_ => [[1, N(0), N(2), 0, N(50)], [8]], out var s);
        var seen = new List<int>();
        for (int i = 0; i < 160; i++) { m.RunMillisecond(); seen.Add(s.Shown ? s.Frames.ToList().IndexOf(s.Picture!) : -1); }
        Assert.Equal([0, 1, 2, -1], seen.Distinct());
        Assert.Equal((50, 50), (seen.Count(f => f == 0), seen.Count(f => f == 1)));
        // "Hide" comes when the last frame has had its time: the original waits for it in the next step
        Assert.InRange(seen.Count(f => f == 2), 50, 51);
    }

    [Fact]
    public void MovingToAPlaceTakesTheGivenSteps()
    {
        var m = WithSprite(_ => [[0x11, N(10), 0], [9, N(4), 0, 0, N(30), N(20), 0, 0, 0, 0, 0, 0]], out var s);
        var places = new List<int>();
        for (int i = 0; i < 60; i++) { m.RunMillisecond(); if (places.Count == 0 || places[^1] != s.X) places.Add(s.X); }
        Assert.Equal([10, 15, 20, 25, 30], places);
        Assert.Equal(20, s.Y);
    }

    [Fact]
    public void LoopsRepeatAndPathsRunScripts()
    {
        var m = WithSprite(f => [[0xB, N(10), 0], RunOnPath(Set(1, 7)), [6, 3, 3, 0]], out _);
        m.RunFor(200);
        Assert.Equal(7, m.Data.GetGlobal(1));
    }
}
