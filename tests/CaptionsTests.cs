using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using ArcadeAmerica.Shell;
using Xunit;

namespace ArcadeAmerica.Tests;

[CollectionDefinition(nameof(CaptionsTests), DisableParallelization = true)]
public sealed class CaptionsTestsRunAlone;

/// <summary>Captions (M6): who speaks, and the words from a captions file made by a speech-to-text program, here a stand-in for Whisper.</summary>
/// <remarks>
/// Run alone, after the others. The caption maker's thread is below normal priority, as in the game; with the whole-game tests filling every
/// core it got only scraps of time, and the stand-in test ran out of its fixed 60 seconds twice in full runs while the game was also running
/// (M7, 2026-12-20). With 32 busy loops on 16 cores: 4 to 5 s below normal against 1 s at normal priority, 0.7 s on a quiet computer.
/// So the test makes at normal priority, waits for the maker's own end without spinning, and runs alone.
/// </remarks>
[Collection(nameof(CaptionsTests))]
public sealed class CaptionsTests : IDisposable
{
    readonly string _folder = Directory.CreateTempSubdirectory("aa-captions").FullName;
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>Gives every clip made-up words, and counts the calls.</summary>
    sealed class StandIn : ITranscriber
    {
        public int Calls;
        public string? Transcribe(short[] samples, int rate) { Calls++; return $"words of {samples.Length} samples at {rate}"; }
    }

    sealed class Nobody : IMenuHost
    {
        public void GoOn() { }
        public void SaveTo(int slot) { }
        public void LoadFrom(SaveSlot slot) { }
        public string ImportOriginal() => "";
        public int GameKeyOf(GameAction action) => 0;
        public void GoToLocation(int location) { }
    }

    [Fact]
    public void TheFileIsPlainAndTheLinesAreFoundByClip()
    {
        string path = Path.Combine(_folder, "lines.txt");
        File.WriteAllLines(path, ["# a remark", "ARCALC 2526: The ghosts", "arcalc.bin 17:  Somebody  ", "ARCVEG *: A showman", "ARCVEG 5:", "not a line", "ARCMAP x: no"]);
        var lines = ClipLines.Read(path);
        Assert.Equal("The ghosts", lines.Of("ARCALC.BIN", 2526));
        Assert.Equal("Somebody", lines.Of("ARCALC", 17));
        Assert.Equal("A showman", lines.Of("ARCVEG.BIN", 99));
        Assert.Equal("", lines.Of("ARCVEG.BIN", 5)); // the name alone
        Assert.Null(lines.Of("ARCALC.BIN", 1));
        Assert.Equal("[The ghosts]", Captioning.Line("The ghosts", ""));
        Assert.Equal("[Someone speaks]", Captioning.Line(null, null));
        Assert.Equal("The ghosts: boo", Captioning.Line("The ghosts", "boo"));
    }

    [SkippableFact]
    public void TheGhostsAreNamedWhileTheyLaughInAlcatrazsOpening()
    {
        GameFiles.Open("ARCALC.BIN");
        var silent = new NoOutput();
        Machine m = null!;
        var watch = new SpeechWatch(silent, () => m.File.Name, () => m.Now);
        m = new Machine(new MachineSettings(GameFiles.Open, watch, silent, silent));
        m.Start("ARCALC.BIN");
        Spoken? heard = null;
        for (int i = 0; i < 15_000 && heard == null; i++) { m.RunFor(1); heard = watch.Now; }
        Assert.Equal(("ARCALC.BIN", 5462), (heard?.File, heard?.Clip)); // their laughter (ROADMAP M3: Verified by recording)
        var captions = new Captioning(watch, ClipLines.Read(Path.Combine(AppContext.BaseDirectory, Captioning.SpeakersFile)), Path.Combine(_folder, "captions.txt"));
        Assert.Equal("[The ghosts, laughing]", captions.Now(0));
        File.WriteAllText(captions.WordsPath, "ARCALC 5462: boo\n");
        Assert.Equal("The ghosts, laughing: boo", captions.Now(10_000)); // read again after a change
    }

    [SkippableFact]
    public void TheStandInWritesEveryClipOnceAndCorrectionsStay()
    {
        GameFiles.Open("ARCALC.BIN");
        string path = Path.Combine(_folder, "captions.txt");
        var standIn = new StandIn();
        var maker = new CaptionMaker(GameFiles.Open, ["ARCALC.BIN"], path, () => standIn) { Priority = ThreadPriority.Normal };
        var ended = new List<string>();
        using var end = new SemaphoreSlim(0);
        maker.Ended = text => { lock (ended) ended.Add(text); end.Release(); };
        void WaitForTheEnd()
        {
            // the maker says when it ends; the limit only keeps a broken maker from holding the run forever
            Assert.True(end.Wait(TimeSpan.FromMinutes(10)), $"The maker did not end: {maker.Done} of {maker.All} clips, {standIn.Calls} calls.");
            SpinWait.SpinUntil(() => !maker.IsMaking, 10_000); // its thread ends right after saying so
        }
        int speech = CaptionMaker.ClipsOf(GameFiles.Open, ["ARCALC.BIN"]).Count();
        Assert.InRange(speech, 1, 200);
        Assert.True(maker.Start());
        WaitForTheEnd();
        Assert.Equal(speech, standIn.Calls);
        Assert.Equal((speech, speech), (maker.Done, maker.All));
        Assert.Equal($"Captions are made: {speech} clips.", ended.Single());
        var lines = ClipLines.Read(path);
        Assert.Equal(speech, lines.Count);
        Assert.StartsWith("words of ", lines.Of("ARCALC", 2526));

        // the player corrects one line; making again changes nothing and asks for nothing
        File.WriteAllText(path, File.ReadAllText(path).Replace(lines.Of("ARCALC", 2526)!, "corrected"));
        Assert.True(maker.Start());
        WaitForTheEnd();
        Assert.Equal(speech, standIn.Calls);
        Assert.Equal("corrected", ClipLines.Read(path).Of("ARCALC", 2526));
    }

    [Fact]
    public void WithoutWhisperTheGameSaysWhatIsMissingAndMakesNothing()
    {
        var options = new EngineOptions(new MemorySettings());
        var maker = new CaptionMaker(_ => throw new FileNotFoundException(), ["ARCALC.BIN"], Path.Combine(_folder, "captions.txt"), () => null);
        Assert.False(maker.Start());
        Assert.Equal("Whisper was not found.", maker.Problem);
        var menu = new OptionsMenu(options, new Bindings(options), new SaveFolder(Path.Combine(_folder, "saves")), new Nobody())
        {
            Captioning = new Captioning(new SpeechWatch(new NoOutput(), () => "", () => 0), new ClipLines(), Path.Combine(_folder, "captions.txt")),
            CaptionMaker = maker, HasWhisper = () => false,
        };
        menu.Open();
        for (int i = 0; menu.View().Rows[menu.View().Selected].Label != "Sound"; i++) { Assert.True(i < 20); menu.Move(1); }
        menu.Choose();
        var rows = menu.View().Rows;
        var captions = rows.Single(r => r.Label == "Captions");
        Assert.Equal("Off", captions.Value);
        Assert.Contains("need Whisper", captions.Hint);
        Assert.DoesNotContain(rows, r => r.Label == "Make captions");
        Assert.False(options.Captions);
    }

    [Fact]
    public void LongClipsHaveTimedLinesAndSoundsAloneAreNoWords()
    {
        string path = Path.Combine(_folder, "captions.txt");
        ClipLines.Append(path, "ARCADE.BIN", 12, [new Said(0, "first"), new Said(4.25, "second"), new Said(9, "third")]);
        ClipLines.Append(path, "ARCADE.BIN", 13, [new Said(0, "alone")]);
        File.AppendAllText(path, "ARCWOO 7@2.5: later only\n");
        Assert.Contains("ARCADE 12@4.3: second", File.ReadAllText(path)); // one decimal
        var lines = ClipLines.Read(path);
        Assert.Equal(3, lines.Count);
        Assert.Equal("first", lines.Of("ARCADE", 12, 0));
        Assert.Equal("first", lines.Of("ARCADE", 12, 4000));
        Assert.Equal("second", lines.Of("ARCADE", 12, 4300));
        Assert.Equal("third", lines.Of("ARCADE", 12, 60_000));
        Assert.Equal("alone", lines.Of("ARCADE", 13, 5000));
        Assert.Null(lines.Of("ARCWOO", 7, 1000)); // nothing said yet
        Assert.Equal("later only", lines.Of("ARCWOO", 7, 3000));
        Assert.True(lines.Has("ARCWOO", 7));

        Assert.False(ClipLines.HasWords("[door opens]"));
        Assert.False(ClipLines.HasWords(" (upbeat music) [MUSIC PLAYING] *sigh* ♪ "));
        Assert.False(ClipLines.HasWords(null));
        Assert.True(ClipLines.HasWords("[music] Hello there"));
        Assert.False(ClipLines.HasWords("♪ la la ♪ ♪ and on"));
        Assert.True(ClipLines.HasWords("Hey! ♪ la la ♪"));

        var parts = WhisperCpp.ReadCsv(["start,end,text", "0,3200,\" Hi, \"\"you\"\".\"", "3200,7000,\"\"", "7000,9100,\" Bye\""]);
        Assert.Equal([new Said(0, "Hi, \"you\"."), new Said(7, "Bye")], parts);
    }

    [SkippableFact]
    public void TheOpeningSceneShowsItsWordsAndSoundsAloneShowNothing()
    {
        GameFiles.Open("ARCALC.BIN");
        Assert.False(GameFiles.Open("ARCALC.BIN").ReadSound(5463).IsSpeech); // a scene of talk and music in one recording (M3)
        Assert.True(SpeechWatch.MayHoldWords(GameFiles.Open("ARCALC.BIN").ReadSound(5463)));
        var silent = new NoOutput();
        Machine m = null!;
        var watch = new SpeechWatch(silent, () => m.File.Name, () => m.Now);
        m = new Machine(new MachineSettings(GameFiles.Open, watch, silent, silent));
        m.Start("ARCALC.BIN");
        for (int i = 0; i < 15_000 && watch.Playing.All(s => s.Clip != 5463); i++) m.RunFor(1);
        var scene = watch.Playing.Single(s => s.Clip == 5463);
        Assert.False(scene.IsSpeech);
        string path = Path.Combine(_folder, "captions.txt");
        Assert.Null(new Captioning(watch, new ClipLines(), path).Now(m.Now)); // no words for the scene: nothing, not "Someone speaks"
        File.WriteAllText(path, "ARCALC 5463: scene words\nARCALC 5463@1.0: more scene words\n");
        var captions = new Captioning(watch, new ClipLines(), path);
        Assert.Equal("Someone speaks: scene words", captions.Now(m.Now));
        m.RunFor(1500);
        if (watch.Now == null) Assert.Equal("Someone speaks: more scene words", captions.Now(m.Now)); // unless speech plays over it

        // speech whose line only describes a sound shows nothing, unless we name who it is
        var speech = new Spoken("ARCALC.BIN", 5462, long.MaxValue);
        File.WriteAllText(path, "ARCALC 5462: [door opens]\n");
        var quiet = new SpeechWatch(silent, () => "ARCALC.BIN", () => 0);
        quiet.PlaySound(5462, GameFiles.Open("ARCALC.BIN").ReadSound(5462), 1, 0);
        Assert.Null(new Captioning(quiet, new ClipLines(), path).Now(0));
        var named = new ClipLines(); named.Set("ARCALC", 5462, "The ghosts");
        Assert.Equal("The ghosts: [door opens]", new Captioning(quiet, named, path).Now(0));
        Assert.Equal("ARCALC.BIN", speech.File);
    }

    [Fact]
    public void ResamplingKeepsTheLength()
    {
        var samples = Enumerable.Range(0, 22050).Select(i => (short)(i % 100)).ToArray();
        Assert.Equal(16000, WhisperCpp.Resample(samples, 22050, 16000).Length);
    }
}
