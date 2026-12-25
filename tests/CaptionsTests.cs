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

    /// <summary>The engine's menu and the game's own pause hold the sound; the caption goes on with it, at the same words.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void ACaptionOutlastsAPauseWithItsSpeech(bool menu)
    {
        long now = 1000;
        var watch = new SpeechWatch(new NoOutput(), () => "ARCALC.BIN", () => now);
        void Pause(bool on) { if (menu) watch.Hold(on); else watch.Pause(on); }
        watch.PlaySound(5, new SoundClip(22050, 1, new byte[22050 * 5 / 2]) { Priority = 100 }, 0, 0); // five seconds
        now += 1000;
        Pause(true);
        now += 20_000;
        Assert.Equal(1000, now - Assert.Single(watch.Playing).Since);
        Pause(false);
        now += 3000;
        Assert.Equal(4000, now - Assert.Single(watch.Playing).Since);
        now += 2000;
        Assert.Empty(watch.Playing);
    }

    sealed class Deaf : ITranscriber { public string? Transcribe(short[] samples, int rate) => null; }

    /// <summary>The maker has a thread of its own, where an error that nobody expects ends the whole program.</summary>
    [Fact]
    public void ADamagedGameFileStopsTheMakingAndNotTheProgram()
    {
        var file = new TinyFile();
        file.Add(ResourceType.Sound, new byte[10]); // cut off in its head
        var game = file.Build();
        string? said = null;
        var maker = new CaptionMaker(_ => game, ["TINY.BIN"], Path.Combine(_folder, "captions.txt"), () => new Deaf()) { Ended = text => said = text };
        Assert.True(maker.Start());
        Assert.True(SpinWait.SpinUntil(() => !maker.IsMaking, 10_000));
        Assert.Contains("resource 1 is damaged", said);
        Assert.NotNull(maker.Problem);
    }

    /// <summary>The Sound page of the menu looks for Whisper each time. (An administrator can open every folder: then this shows nothing.)</summary>
    [Fact]
    public void AFolderThatCannotBeOpenedDoesNotStopTheSearchForWhisper()
    {
        string locked = Path.Combine(_folder, "whisper-1", "locked");
        Directory.CreateDirectory(locked);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(locked, 0);
        try { Assert.Null(WhisperCpp.Find(null, _folder)); }
        finally { if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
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
        int heard = standIn.Calls;
        Assert.InRange(heard, speech * 9 / 10, speech); // a clip that is there twice is heard once
        Assert.Equal((speech, speech), (maker.Done, maker.All));
        Assert.Equal($"Captions are made: {speech} clips.", ended.Single());
        var lines = ClipLines.Read(path);
        Assert.Equal(speech, lines.Count);
        Assert.StartsWith("words of ", lines.Of("ARCALC", 2526));

        // the player corrects one line; making again changes nothing and asks for nothing
        File.WriteAllText(path, File.ReadAllText(path).Replace(lines.Of("ARCALC", 2526)!, "corrected"));
        Assert.True(maker.Start());
        WaitForTheEnd();
        Assert.Equal(heard, standIn.Calls);
        Assert.Equal("corrected", ClipLines.Read(path).Of("ARCALC", 2526));
    }

    /// <summary>Stopping used to wait for the clip Whisper was busy with, up to two minutes, and quitting left it running (M8).</summary>
    [SkippableFact]
    public void StoppingEndsWhisperInTheMiddleOfAClipAndWritesNoLineForIt()
    {
        GameFiles.Open("ARCALC.BIN");
        string slow = Path.Combine(_folder, "whisper-cli.cmd"), path = Path.Combine(_folder, "captions.txt"), started = Path.Combine(_folder, "started");
        File.WriteAllText(slow, $"@echo x > \"{started}\"\r\n@ping -n 60 127.0.0.1 > nul\r\n");
        var maker = new CaptionMaker(GameFiles.Open, ["ARCALC.BIN"], path, () => new WhisperCpp(slow, "model")) { Priority = ThreadPriority.Normal };
        string? ended = null;
        maker.Ended = text => ended = text;
        Assert.True(maker.Start());
        Assert.True(SpinWait.SpinUntil(() => File.Exists(started), 60_000));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        maker.Stop();
        Assert.False(maker.IsMaking);
        Assert.InRange(watch.ElapsedMilliseconds, 0, 5000);
        Assert.StartsWith("Making captions stopped", ended);
        Assert.False(File.Exists(path)); // no empty line, so the clip is made next time
        Assert.True(maker.Start()); // and it can go on
        maker.Stop();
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
        Assert.Equal("scene words", captions.Now(m.Now));
        m.RunFor(1500);
        if (watch.Now == null) Assert.Equal("more scene words", captions.Now(m.Now)); // unless speech plays over it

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

    static byte[] Heard(params (string Text, double Sure)[] parts) => System.Text.Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new
    {
        transcription = parts.Select(p => new { text = p.Text, tokens = new[] { new { text = "[_BEG_]", p = 0.01 }, new { text = p.Text, p = p.Sure } } }),
    }));

    /// <summary>Whisper gives a short noise words too: it is unsure of them, or they are what it writes for silence (M8, heard in the game's 198 short clips).</summary>
    [Fact]
    public void WordsOfAShortNoiseCountOnlyWhenTheyAreSure()
    {
        Assert.Equal("Look out!", WhisperCpp.Sure(Heard((" - Look out!", 0.9))));
        Assert.Null(WhisperCpp.Sure(Heard((" Look out!", 0.3))));
        Assert.Null(WhisperCpp.Sure(Heard((" you", 0.99))));
        Assert.Null(WhisperCpp.Sure(Heard((" Thank you.", 0.99))));
        Assert.Null(WhisperCpp.Sure(Heard((" *thud*", 0.99))));
        Assert.Null(WhisperCpp.Sure([.. Heard((" Look out!", 0.9))[..^4]]));
    }

    sealed class CountingEar : ITranscriber
    {
        public int Heard, Doubted;
        public string? Transcribe(short[] samples, int rate) => "words";
        public IReadOnlyList<Said> Parts(short[] samples, int rate, bool doubt, CancellationToken stop) { Heard++; if (doubt) Doubted++; return [new Said(0, "words")]; }
    }

    [SkippableFact]
    public void ACallThatIsInManyFilesIsHeardOnceAndNoisesAreDoubted()
    {
        string[] files = ["ARCWOO.BIN", "ARCADE.BIN", "ARCMAP.BIN"];
        foreach (string file in files) GameFiles.Open(file);
        var clips = CaptionMaker.ClipsOf(GameFiles.Open, files).ToList();
        var ear = new CountingEar();
        var maker = new CaptionMaker(GameFiles.Open, files, Path.Combine(_folder, "captions.txt"), () => ear) { Priority = ThreadPriority.Normal };
        using var ended = new ManualResetEventSlim();
        maker.Ended = _ => ended.Set();
        Assert.True(maker.Start());
        Assert.True(ended.Wait(60_000));
        Assert.Equal(clips.Count, maker.Done);
        Assert.InRange(ear.Heard, 1, clips.Count - 1);
        Assert.InRange(ear.Doubted, 1, ear.Heard - 1);
        var lines = ClipLines.Read(Path.Combine(_folder, "captions.txt"));
        Assert.All(clips, c => Assert.True(lines.Has(c.File, c.Clip)));
    }
}
