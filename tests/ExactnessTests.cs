using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using ArcadeAmerica.Vm;
using Xunit;
using static ArcadeAmerica.Tests.TinyFile;

namespace ArcadeAmerica.Tests;

/// <summary>
/// Small oddities of the original that only show when both run side by side with the same clock, keys and random numbers (M8, aaprobe lockstep).
/// Each was seen in such a comparison and then read in the disassembly; tools/FORMAT.md, "What the comparison side by side has shown".
/// </summary>
public class ExactnessTests
{
    static Machine Run(Func<TinyFile, int> start)
    {
        var f = new TinyFile();
        var file = f.Build(start(f));
        var output = new NoOutput();
        var m = new Machine(new MachineSettings(_ => file, output, output, output));
        m.Start("TINY.BIN");
        return m;
    }

    static int Picture(TinyFile f, params byte[] pixels) => f.Add(ResourceType.Bitmap, [.. Words(0, 2, 2, 2, 0, 0, 0, 0, 0, 0), .. pixels]);
    static int OneSprite(TinyFile f) => f.Add(ResourceType.Sprite, Words(0, 1, 1, 0, 0, 0, N(5), 0, 0, 0, N(Picture(f, 1, 1, 1, 1)), 0, 0, 0, 0));

    [Fact]
    public void EveryTimerHasItsTurnWhenOneBeforeItEnds()
    {
        uint now = 0;
        var timers = new TimerList(() => now);
        for (ushort i = 1; i <= 4; i++) timers.Start(i, i, 10, repeats: i == 4);
        now = 10;
        var ran = new List<int>();
        timers.Run(script => { ran.Add(script); if (script == 3) { timers.Start(1, 1, 5, false); timers.Stop(1); } });
        Assert.Equal([1, 2, 3, 4], ran); // each of the first three leaves the list as it runs
        ran.Clear();
        timers.Start(5, 5, 0, repeats: true);
        now = 20;
        timers.Run(script => { ran.Add(script); if (script == 5) timers.Stop(4); });
        Assert.Equal([4, 5], ran);
    }

    [Fact]
    public void TimersThatWereNotStoppedAreMovedOnAllTheSame() // E86E
    {
        uint now = 1000;
        var timers = new TimerList(() => now);
        timers.Start(1, 1, 10, repeats: false);
        Assert.Equal(1000u, timers.Pause(false));
        int ran = 0;
        for (; ran == 0; now++) timers.Run(_ => ran++);
        Assert.Equal(2011u, now);
    }

    static PixelTest.Side Side(bool mirror, params byte[] row) => new(new Bitmap8(row.Length, 1, 0, 0, row), mirror ? row.Length - 2 : 0, 0, mirror, false);

    /// <summary>The right two columns of a mirrored picture are the left two of the picture as it is stored; the original compares those without turning them round.</summary>
    [Fact]
    public void AMirroredPictureIsNotTurnedRoundWhenPixelsAreCompared()
    {
        Assert.True(PixelTest.Meet(Side(true, 1, 0, 0, 0), Side(false, 1, 0), 2, 1)); // they do not touch on the screen
        Assert.False(PixelTest.Meet(Side(true, 1, 0, 0, 0), Side(false, 0, 1), 2, 1)); // they do
        Assert.True(PixelTest.Meet(Side(false, 1, 0, 0, 0), Side(false, 1, 0), 2, 1));
        Assert.False(PixelTest.Meet(Side(false, 1, 0, 0, 0), Side(false, 0, 1), 2, 1));
    }

    [Fact]
    public void AScriptToRunOnceComesAtTheStartOfTheNextRound() // D314 posts message 0x4C8
    {
        var m = Run(f =>
        {
            int once = f.Script(Expression(Set(1, 5)));
            return f.Script([0x13, N(1), N(f.Script([0x15, N(once)], Expression(Set(2, 1)))), 10, 0, 0]);
        });
        while (m.Data.GetGlobal(2) == 0) m.RunMillisecond();
        Assert.Equal(0, m.Data.GetGlobal(1));
        m.RunMillisecond();
        Assert.Equal(5, m.Data.GetGlobal(1));
    }

    [Fact]
    public void AScriptOnAPathWritesItsArgumentsIntoTheLocalsOfWhateverRuns() // CD10
    {
        int called = 0;
        var m = Run(f => { called = f.Script([0x2D]); return f.Script([0x02, N(OneSprite(f))]); });
        m.Data[m.Data.LocalBase] = 7;
        ((ISpriteHost)m).RunPathScript(m.Layer.Sprites.Single(), Words(0x16, N(called), 1, N(9)));
        Assert.Equal(9, m.Data[m.Data.LocalBase]);
    }

    [Fact]
    public void AskingForThePicturesOfASpriteWithoutAnyLeavesALocalVariableAlone() // 95EC clears the first variable as if it were a global one
    {
        var m = Run(f =>
        {
            int id = f.Add(ResourceType.Sprite, Words(0, 0, 0, 0, 0, 0, N(5), 0, 0, 0, 0, 0, 0, 0));
            f.Variable(L(0), 3);
            return f.Script([0x02, N(id)], Expression(Set(L(0), 7)), [0x4B, N(id), L(0), 0, 0, 0], Expression(0x04, 1, 0, 0x02, (byte)L(0), (byte)(L(0) >> 8), 0x08));
        });
        Assert.Equal(7, m.Data.GetGlobal(1));
        Assert.Equal(0, m.Data.GetGlobal(L(0)));
    }

    /// <summary>Alcatraz takes a ghost away with its room by the function for copies, though it is none: it stayed on the screen here.</summary>
    [Fact]
    public void TheFunctionThatFreesCopiesUnloadsAnySprite() // 6796
    {
        int id = 0;
        var m = Run(f => { id = OneSprite(f); return f.Script([0x02, N(id)], Call(102, id)); });
        Assert.Empty(m.Layer.Sprites);
    }

    /// <summary>A shot in the air to the left ends: the figure looked to the right for 50 ms here, since the sprite that takes over is not mirrored but shows the old one's picture.</summary>
    [Fact]
    public void ASpriteThatTakesOverLooksAsTheOldOneWasPaintedUntilItIsPaintedItself() // E8EE, 70EC: nothing is painted
    {
        int old = 0, next = 0, swap = 0;
        var m = Run(f =>
        {
            (old, next) = (OneSprite(f), OneSprite(f));
            swap = f.Script(Call(90, next, 8), Call(90, old, 0x12, 0), Call(90, old, 7, 1, 0), [0x18, N(old), N(next), 0, 0, 0]);
            return f.Script([0x02, N(old)], [0x02, N(next)]);
        });
        m.RunFor(3000); // the fade at the start paints everything
        m.Scripts.Run((ushort)N(swap));
        var sprite = m.Layer.Sprites.Single(s => s.Id == next);
        Assert.False(sprite.MirrorX);
        Assert.True(sprite.Items().Single().MirrorX);
        m.Layer.Do(sprite, 0x12, [0]);
        m.Layer.Do(sprite, 0xC, [5, 5, 0]);
        Assert.False(sprite.Items().Single().MirrorX);
    }

    /// <summary>The White House on easy: a script ran a path on a copy of a missile that was already gone, and the program ended (M8). The original shows "Invalid resource" and closes too; here only that script ends, on purpose.</summary>
    [Fact]
    public void AScriptThatNamesNoResourceEndsAndTheGameGoesOn() // 69D4
    {
        int path = 0, load = 0;
        var log = new List<string>();
        var m = Run(f =>
        {
            int id = OneSprite(f);
            path = f.Script([0x05, N(999), N(999), 0], [0x02, N(id)]);
            load = f.Script([0x02, N(999)], [0x02, N(id)]);
            return f.Script([0x2D]);
        });
        Assert.Throws<InvalidDataException>(() => m.Scripts.Run((ushort)N(path))); // the tests and the automatic player want to know
        (m.Scripts.Unknown, m.Log) = (UnknownOperations.Log, log.Add);
        Assert.False(m.Scripts.Run((ushort)N(path)));
        Assert.False(m.Scripts.Run((ushort)N(load)));
        Assert.Equal(2, log.Count(l => l.Contains("there is no resource 999")));
        Assert.Empty(m.Layer.Sprites);
        Assert.False(m.HasEnded);
    }

    /// <summary>Path step 0xE holds what changes about a sprite back; the sprite itself stays. Oklahoma's tractors and a figure at a ladder disappeared for moments here.</summary>
    [Fact]
    public void ASpriteThatIsHeldStaysOnTheScreenWhereItWas() // spr 6706, 339E
    {
        int id = 0;
        var m = Run(f => { id = OneSprite(f); return f.Script([0x02, N(id)], [0x05, N(id), 0, 0], Call(90, id, 7, 1, 0), Call(90, id, 0x12, 0), Call(90, id, 14, 0), Call(90, id, 12, 50, 60)); });
        var before = Assert.Single(m.View().Items);
        m.Layer.Do(m.Layer.Sprites.Single(), 14, [1]);
        var after = Assert.Single(m.View().Items);
        Assert.Equal((50, 60), (after.Left - before.Left, after.Top - before.Top));
    }

    /// <summary>"Show a frame" without saying which takes the number that an earlier expression left behind on the stack.</summary>
    [Fact]
    public void AMissingArgumentIsWhatAnEarlierExpressionLeftBehind() // spr 5FAC
    {
        var m = Run(f =>
        {
            int id = f.Add(ResourceType.Sprite, Words(0, 2, 2, 0, 0, 0, N(5), 0, 0, 0, N(Picture(f, 1, 1, 1, 1)), N(Picture(f, 2, 2, 2, 2)), 0, 0, 0, 0));
            return f.Script([0x02, N(id)], [0x05, N(id), 0, 1], Call(90, id, 12, 1, 1), Call(90, id, 0x12));
        });
        Assert.Equal(1, m.Layer.Sprites.Single().ShownFrame);
    }

    /// <summary>
    /// The game puts its ten-letter password into a text of eight stars, from the last letter to the first. Here the tenth was lost on every
    /// screen that showed one, up to 0.7.2 (scripts 376 and 378).
    /// </summary>
    [Fact]
    public void ATextIsAPieceOfMemoryThatKeepsWhatIsBehindItsEnd() // 1800
    {
        var f = new TinyFile();
        int stars = f.Text("********");
        for (int i = 0; i < 3; i++) f.Text("x");
        var file = f.Build(f.Script([0x38, 1, stars, 0, .. new int[12]], Call(117, 1, 10, 0), Call(117, 1, 9, 'J'), Call(117, 1, 8, 'I')));
        var output = new NoOutput();
        var m = new Machine(new MachineSettings(_ => file, output, output, output));
        m.Start("TINY.BIN");
        Assert.Equal("********IJ", m.Texts.Get(1));

        var texts = new StringStore(file);
        texts.Set(1, "********");
        texts.SetCharacter(1, 9, 'J');
        var state = new MemoryStream();
        var writer = StateArchive.Writer(state);
        texts.Sync(writer);
        texts.SyncRemains(writer);
        state.Position = 0;
        var reader = StateArchive.Reader(state);
        texts = new StringStore(file);
        texts.Sync(reader);
        texts.SyncRemains(reader);
        Assert.Equal("********", texts.Get(1));
        texts.SetCharacter(1, 8, 'I');
        Assert.Equal("********IJ", texts.Get(1));
    }

    sealed class VolumeEar : IAudioOutput
    {
        public readonly List<(int, int)> Volumes = [];
        public void PlaySound(int id, ArcadeAmerica.Formats.SoundClip clip, int repeats, int fadeOut, double from = 0) { }
        public void StopSound(int id) { }
        public void PlayMusic(ArcadeAmerica.Formats.MusicTrack track, int repeats, double from = 0) { }
        public void StopMusic() { }
        public void Pause(bool on) { }
        public void SetVolume(int sound, int music) => Volumes.Add((sound, music));
    }

    /// <summary>The keys + and - go on from silence while the sound is off, and the original writes them down for the next start (M8, seen in the data of its sound library).</summary>
    [Fact]
    public void VolumeKeysAreHeardWhileTheSoundIsOffAndAreRemembered()
    {
        var f = new TinyFile();
        int up = f.Script([0x5D, 1]), down = f.Script([0x5D, 0]), off = f.Script([0x35, 0xFF]), musicDown = f.Script([0x5D, 0x200]);
        var file = f.Build(f.Script([0x2D]));
        var output = new NoOutput();
        Machine New() => new(new MachineSettings(_ => file, output, output, output));
        var m = New();
        m.Start("TINY.BIN");
        void Run(params int[] scripts) { foreach (int s in scripts) m.Scripts.Run((ushort)N(s)); }
        const int Step = 0xFFFF / 31;
        Assert.Equal((0xFFFF, 0xFFFF, false), (m.Volumes.Sound, m.Volumes.Music, m.Volumes.Muted));
        Run(down, musicDown);
        Assert.Equal((30 * Step, 29 * Step), (m.Volumes.Sound, m.Volumes.Music));
        Run(off);
        Assert.Equal((0, 0, true), (m.Volumes.Sound, m.Volumes.Music, m.Volumes.Muted));
        Run(up);
        Assert.Equal((Step, Step, true), (m.Volumes.Sound, m.Volumes.Music, m.Volumes.Muted));
        using var state = new MemoryStream();
        m.SaveState(state);
        Run(off);
        Assert.Equal((30 * Step, 29 * Step, false), (m.Volumes.Sound, m.Volumes.Music, m.Volumes.Muted));
        state.Position = 0;
        m = New();
        m.RestoreState(state);
        Assert.True(m.Volumes.Muted);
        Run(off);
        Assert.Equal((30 * Step, 29 * Step, false), (m.Volumes.Sound, m.Volumes.Music, m.Volumes.Muted));
        Assert.Equal((Step, Step), (New().Volumes.Sound, New().Volumes.Music)); // the last ones that a key has set
        // Making a machine, as for a save that then cannot be loaded, leaves the running one's volume alone; starting it does not
        var ear = new VolumeEar();
        var second = new Machine(new MachineSettings(_ => file, ear, output, output));
        Assert.Empty(ear.Volumes);
        second.Start("TINY.BIN");
        Assert.Equal((Step, Step), Assert.Single(ear.Volumes));
        for (int i = 0; i < 3; i++) Run(down);
        Run(off, down);
        Assert.Equal(0xFFFF, New().Volumes.Sound); // silence is not remembered
    }
}
