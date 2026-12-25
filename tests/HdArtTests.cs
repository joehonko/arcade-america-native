using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using ArcadeAmerica.Hd;
using ArcadeAmerica.Shell;
using Xunit;
using static ArcadeAmerica.Tests.TinyFile;

namespace ArcadeAmerica.Tests;

[CollectionDefinition(nameof(HdArtTests), DisableParallelization = true)]
public sealed class HdArtTestsRunAlone;

/// <summary>Making HD pictures, keeping them, and everything that can go wrong with them. waifu2x itself is replaced by a stand-in.</summary>
/// <remarks>
/// Run alone, after the others (2 to 3 seconds): making pictures hands its work to the shared thread pool and waits for all of it, and
/// the whole-game tests running beside it fill that pool's queue. Then the making waited behind them for over ten minutes; with the queue
/// filled on purpose, 121 s against 1.2 s (2026-12-16). In the game nothing else fills it.
/// </remarks>
[Collection(nameof(HdArtTests))]
public sealed class HdArtTests : IDisposable
{
    readonly string _folder = Directory.CreateTempSubdirectory("aa-hd").FullName;
    readonly List<string> _log = [];
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>Doubles every pixel. Can be told to stop early or to do damage.</summary>
    sealed class Doubler : IEnlarger
    {
        public int Files, StopAfter = int.MaxValue;
        public Action? Stopped;
        public void Run(string from, string to, int files, Action<int> progress, CancellationToken stop)
        {
            int done = 0;
            foreach (string f in Directory.GetFiles(from).Order())
            {
                if (done == StopAfter) { File.WriteAllBytes(Path.Combine(to, Path.GetFileName(f)), [1, 2, 3]); Stopped?.Invoke(); stop.ThrowIfCancellationRequested(); return; } // in the middle of a file
                var small = Png.Read(File.ReadAllBytes(f));
                var data = new byte[small.Data.Length * 4];
                for (int y = 0; y < small.Height * 2; y++)
                    for (int x = 0; x < small.Width * 2; x++)
                        for (int c = 0; c < small.Channels; c++) data[(y * small.Width * 2 + x) * small.Channels + c] = small.Data[(y / 2 * small.Width + x / 2) * small.Channels + c];
                File.WriteAllBytes(Path.Combine(to, Path.GetFileName(f)), Png.Write(new RawImage(small.Width * 2, small.Height * 2, small.Channels, data)));
                progress(++done);
                Files++;
            }
        }
    }

    /// <summary>A game file with sprites of 4 x 4 pixels, each in another colour with a hole in its corner.</summary>
    static GameFile Game(int pictures, int firstColour = 20, string name = "TINY.BIN")
    {
        var f = new TinyFile();
        for (int i = 0; i < pictures; i++) f.Add(ResourceType.Bitmap, [.. Words(0, 4, 4, 4, 0, 0, 0, 0, 0, 0), .. Enumerable.Range(0, 16).Select(p => p == 15 ? (byte)0 : (byte)(firstColour + i))]);
        return f.Build(name: name);
    }

    static readonly GamePalette Other = GamePalette.Read([.. Enumerable.Range(0, GamePalette.Count * 4).Select(i => (byte)(i * 31))]);
    HdLibrary Library() { var l = new HdLibrary(_folder, _log.Add); l.Refresh(); return l; }
    void Convert(GameFile game, IEnlarger by, List<HdProgress>? progress = null, CancellationToken stop = default) => new HdConverter(_folder, by).Convert(game, p => progress?.Add(p), stop);
    string Pack => Assert.Single(Directory.GetFiles(_folder));
    int Found(GameFile game) { using var l = Library(); return HdConverter.ItemsOf(game).Count(i => l.Sprite(game.ReadBitmap(i.Id), HdConverter.PalettesOf(game)[0]) != null); }

    [Fact]
    public void AConvertedPictureIsFoundAndKeepsItsShape()
    {
        var game = Game(3);
        var progress = new List<HdProgress>();
        Convert(game, new Doubler(), progress);
        Assert.Equal((3, 3), (progress[^1].Done, progress[^1].All));
        using var library = Library();
        var picture = game.ReadBitmap(1);
        var fine = library.Sprite(picture, game.DefaultPalette)!;
        Assert.Equal((8, 8), (fine.Width, fine.Height));
        Assert.Equal([.. picture.Pixels.Select(p => p == 0 ? 0u : 255u)], Enumerable.Range(0, 16).Select(i => fine.Pixels[i / 4 * 2 * 8 + i % 4 * 2] >> 24));
        Assert.Null(library.Background(picture, game.DefaultPalette)); // not made as a background
        Assert.Null(library.Sprite(picture, Other));                   // nor for other colours
        Assert.Null(library.Sprite(Game(1, 99).ReadBitmap(1), game.DefaultPalette)); // nor for another picture
        Assert.Empty(Directory.GetDirectories(_folder));
        Assert.Empty(_log);
    }

    [Fact]
    public void AnInterruptedConversionKeepsWhatIsDoneAndGoesOnThere()
    {
        var game = Game(10);
        var stop = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => Convert(game, new Doubler { StopAfter = 9, Stopped = stop.Cancel }, stop: stop.Token)); // two files for each picture
        Assert.Equal(4, Found(game));
        Assert.Empty(Directory.GetDirectories(_folder));

        var rest = new Doubler();
        var progress = new List<HdProgress>();
        Convert(game, rest, progress);
        Assert.Equal((4, 12, 10), (progress[0].Done, rest.Files, Found(game)));
        var nothing = new Doubler();
        Convert(game, nothing);
        Assert.Equal(0, nothing.Files);
    }

    [Fact]
    public void WhenWaifu2xLeavesPicturesOutTheRestIsKeptAndThePlayerIsTold()
    {
        var game = Game(5);
        Assert.Contains("waifu2x left out", Assert.Throws<ConversionException>(() => Convert(game, new Doubler { StopAfter = 4 })).Message);
        Assert.Equal(2, Found(game));
    }

    [Fact]
    public void WorkOfAProgramThatWasKilledIsClearedAway()
    {
        string old = Directory.CreateDirectory(Path.Combine(_folder, "work-99999999")).FullName;
        File.WriteAllText(Path.Combine(old, "x.png"), "x");
        Convert(Game(1), new Doubler());
        Assert.False(Directory.Exists(old));
    }

    [Fact]
    public void ACutOrDamagedPackLosesOnlyTheDamagedPicturesAndIsRepaired()
    {
        var game = Game(6);
        Convert(game, new Doubler());
        byte[] whole = File.ReadAllBytes(Pack);

        File.WriteAllBytes(Pack, whole[..^20]); // the computer went off while the last one was being written
        Assert.Equal(5, Found(game));

        byte[] damaged = [.. whole];
        damaged[whole.Length / 2] ^= 0x55;
        File.WriteAllBytes(Pack, damaged);
        Assert.InRange(Found(game), 2, 5);

        Convert(game, new Doubler());
        Assert.Equal(6, Found(game));

        foreach (byte[] nonsense in new byte[][] { [], [1, 2, 3], [.. Enumerable.Repeat((byte)7, 5000)], whole[..30] })
        {
            File.WriteAllBytes(Pack, nonsense);
            Assert.Equal(0, Found(game));
            Convert(game, new Doubler());
            Assert.Equal(6, Found(game));
        }
    }

    /// <summary>Whatever is changed in a pack, the game goes on without the pictures that are lost.</summary>
    [Fact]
    public void NoDamageToAPackIsAnError()
    {
        Convert(Game(2), new Doubler());
        byte[] whole = File.ReadAllBytes(Pack);
        string pack = Pack;
        byte[] endless = [.. whole];
        endless.AsSpan(12, 5).Fill(0xFF); // the length of the first text
        File.WriteAllBytes(pack, endless);
        Assert.Equal(0, Found(Game(2)));
        var r = new Random(3);
        for (int i = 0; i < 300; i++)
        {
            byte[] damaged = [.. whole];
            for (int n = r.Next(1, 8); n > 0; n--) damaged[r.Next(i % 2 == 0 ? 150 : whole.Length)] = (byte)(r.Next(2) == 0 ? 0xFF : r.Next(256));
            File.WriteAllBytes(pack, damaged);
            Found(Game(2));
        }
    }

    [Fact]
    public void APngWithACutHeadIsDamaged()
    {
        byte[] png = Png.Write(new RawImage(2, 2, 3, new byte[12]));
        png[11] = 5; // the length of its head
        Assert.Throws<InvalidDataException>(() => Png.Read(png));
    }

    [Fact]
    public void PicturesOfAnotherVersionOfTheGameOrTheConverterAreNotUsed()
    {
        var game = Game(2);
        Convert(game, new Doubler());
        Assert.Equal(0, Found(Game(2, 50)));
        // Another recipe: the same file with another name of the recipe in its head
        byte[] pack = File.ReadAllBytes(Pack);
        int at = pack.AsSpan().IndexOf("r1 "u8);
        Assert.True(at > 0);
        pack[at + 1] = (byte)'9';
        File.WriteAllBytes(Pack, pack);
        Assert.Equal(0, Found(game));
        Assert.Contains(_log, l => l.Contains("another version of the converter"));
        Convert(game, new Doubler());
        Assert.Equal(2, Found(game));
    }

    [Fact]
    public void MemoryHasALimitAndWhatWasLetGoComesBack()
    {
        var game = Game(20);
        Convert(game, new Doubler());
        using var library = new HdLibrary(_folder) { MostMemory = 5 * 8 * 8 * 4 };
        library.Refresh();
        for (int round = 0; round < 2; round++)
            for (int i = 1; i <= 20; i++)
            {
                Assert.NotNull(library.Sprite(game.ReadBitmap(i), game.DefaultPalette));
                Assert.InRange(library.Memory, 1, library.MostMemory);
            }
    }

    [Fact]
    public void SoftEdgesChangeOnlyWhileTheyAreOnAndNeedNoNewPictures()
    {
        var game = Game(1);
        Convert(game, new Doubler());
        using var library = Library();
        uint[] Pixels() => library.Sprite(game.ReadBitmap(1), game.DefaultPalette)!.Pixels;
        var before = Pixels();
        library.SoftEdges = true;
        Assert.NotEqual(before, Pixels());
        library.SoftEdges = false;
        Assert.Equal(before, Pixels());
    }

    [Fact]
    public void NewPicturesAppearWhileTheGameRuns()
    {
        var game = Game(4);
        using var library = Library();
        Assert.True(library.IsEmpty);
        Assert.Null(library.Sprite(game.ReadBitmap(1), game.DefaultPalette));
        Convert(game, new Doubler());
        Assert.True(library.Refresh());
        Assert.NotNull(library.Sprite(game.ReadBitmap(1), game.DefaultPalette));
        Assert.False(library.Refresh());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    public void PngFilesComeBackAsTheyWere(int channels)
    {
        var r = new Random(channels);
        var data = new byte[37 * 23 * channels];
        r.NextBytes(data);
        byte[] file = Png.Write(new RawImage(37, 23, channels, data));
        Assert.Equal(data, Png.Read(file).Data);
        foreach (int length in new[] { 0, 8, 40, file.Length / 2, file.Length - 1 }) Assert.Throws<InvalidDataException>(() => Png.Read(file.AsSpan(0, length)));
    }

    /// <summary>waifu2x writes lines with all five filters of PNG; the program that wrote this one did so too.</summary>
    [Fact]
    public void PngFiltersAreUndone()
    {
        const int Width = 9, Height = 10, Channels = 3, Stride = Width * Channels;
        var data = new byte[Stride * Height];
        new Random(1).NextBytes(data);
        var lines = new MemoryStream();
        for (int y = 0; y < Height; y++)
        {
            int filter = y % 5;
            lines.WriteByte((byte)filter);
            for (int i = 0; i < Stride; i++)
            {
                int left = i >= Channels ? data[y * Stride + i - Channels] : 0, up = y > 0 ? data[(y - 1) * Stride + i] : 0, corner = i >= Channels && y > 0 ? data[(y - 1) * Stride + i - Channels] : 0;
                int p = left + up - corner, a = Math.Abs(p - left), b = Math.Abs(p - up), c = Math.Abs(p - corner);
                int guess = filter switch { 0 => 0, 1 => left, 2 => up, 3 => (left + up) / 2, _ => a <= b && a <= c ? left : b <= c ? up : corner };
                lines.WriteByte((byte)(data[y * Stride + i] - guess));
            }
        }
        var packed = new MemoryStream();
        using (var z = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true)) z.Write(lines.ToArray());
        byte[] empty = Png.Write(new RawImage(Width, Height, Channels, data));
        int at = empty.AsSpan().IndexOf("IDAT"u8) - 4;
        byte[] length = BitConverter.GetBytes((int)packed.Length);
        Array.Reverse(length);
        byte[] file = [.. empty[..at], .. length, .. "IDAT"u8, .. packed.ToArray(), 0, 0, 0, 0, .. empty[^12..]];
        Assert.Equal(data, Png.Read(file).Data);
    }

    [Fact]
    public void Waifu2xIsFoundWhereThePlayerPutsIt()
    {
        string game = Directory.CreateDirectory(Path.Combine(_folder, "Games", "ARCADE")).FullName;
        Assert.Null(Waifu2x.Find(Path.Combine(_folder, "nowhere"), game));
        string there = Directory.CreateDirectory(Path.Combine(_folder, "Games", "waifu2x", "waifu2x-ncnn-vulkan-2025")).FullName;
        string program = Path.Combine(there, Waifu2x.FileName);
        File.WriteAllText(program, "");
        Assert.Equal(program, Waifu2x.Find(null, game)?.Program);
        Assert.Equal(program, Waifu2x.Find(there, game)?.Program);
        Assert.Equal(program, Waifu2x.Find(program, game)?.Program);
        Assert.Null(Waifu2x.Find(Path.Combine(_folder, "nowhere"), game)); // a wrong path is not replaced in silence
    }

    /// <summary>The intro, the menu with its pages, the map and Alcatraz: every background they show has an HD picture.</summary>
    [SkippableTheory]
    [InlineData("ARCADE.BIN")]
    [InlineData("ARCSETUP.BIN")]
    [InlineData("ARCMAP.BIN")]
    [InlineData("ARCALC.BIN")]
    public void TheConverterKnowsThePalettesTheGamePlaysWith(string file)
    {
        var game = GameFiles.Open(file);
        var made = HdConverter.PalettesOf(game).SelectMany(p => HdConverter.ItemsOf(game).Select(i => Recipe.KeyOf(i.Kind, game.ReadBitmap(i.Id), p))).ToHashSet();
        var silent = new NoOutput();
        var m = new Machine(new MachineSettings(GameFiles.Open, silent, silent, silent) { CanPlay = n => n is "ARCADE.BIN" or "ARCSETUP.BIN" or "ARCMAP.BIN" or "ARCALC.BIN" });
        int seen = 0;
        var missing = new HashSet<string>();
        m.AfterMillisecond = () =>
        {
            if (m.Now % 200 != 0 || m.File.Name != file || m.View() is not { Ground: { } ground } view) return;
            seen++;
            if (!made.Contains(Recipe.KeyOf(HdKind.Background, ground.Picture, view.FullPalette))) missing.Add($"background at {m.Now}");
            foreach (var d in view.Items) if (d.Text == null && !made.Contains(Recipe.KeyOf(HdKind.Sprite, d.Picture, view.FullPalette))) missing.Add($"sprite {d.Sprite} {d.Picture.Width}x{d.Picture.Height}");
        };
        // The map is opened from the menu, because alone it goes to the intro
        m.Start(file == "ARCMAP.BIN" ? "ARCSETUP.BIN" : file);
        m.RunFor(8000);
        foreach (int key in new int[] { 'O', 27, 'R', 27, 'P', 27, 'H', 27, 112, 27, 'S' })
        {
            if (file is not "ARCSETUP.BIN" && key != 'S' || file is "ARCADE.BIN" or "ARCALC.BIN") continue;
            m.Send(new InputEvent(InputKind.KeyDown, key)); m.RunFor(80); m.Send(new InputEvent(InputKind.KeyUp, key)); m.RunFor(3000);
        }
        m.RunFor(file == "ARCADE.BIN" ? 150_000u : 40_000);
        Assert.True(seen > 50, $"{seen} pictures");
        Assert.Empty(missing);
    }

    // ---- The menu ----

    sealed class Nobody : IMenuHost
    {
        public void GoOn() { }
        public void SaveTo(int slot) { }
        public void LoadFrom(SaveSlot slot) { }
        public string ImportOriginal() => "";
        public int GameKeyOf(GameAction action) => 0;
        public void GoToLocation(int location) { }
    }

    static void To(OptionsMenu menu, string label) { for (int i = 0; menu.View() is var v && v.Rows[v.Selected].Label != label; i++) { Assert.True(i < v.Rows.Count, label); menu.Move(1); } }

    [Fact]
    public void BothOptionsAreOffAtFirstAndTheMenuSaysWhatIsMissing()
    {
        var silent = new NoOutput();
        var options = new EngineOptions(silent);
        Assert.Equal((false, false), (options.HdArt, options.SmoothMovement));
        IEnlarger? enlarger = null;
        using var art = new HdArt(_folder, n => Game(2, name: n), () => enlarger, silent);
        var menu = new OptionsMenu(options, new Bindings(options), new SaveFolder(Path.Combine(_folder, "saves")), new Nobody(), art);
        menu.Open();
        To(menu, "Display"); menu.Choose();
        To(menu, "Smooth movement"); menu.Change(1);
        Assert.Equal(("1", true), (silent.Settings[("Engine", "SmoothMovement")], options.SmoothMovement));
        To(menu, "HD art"); menu.Change(1);
        Assert.True(options.HdArt);
        Assert.Contains("no HD pictures yet", menu.View().Rows[menu.View().Selected].Hint);
        Assert.False(options.SoftHdEdges);
        To(menu, "HD edges"); menu.Change(1);
        Assert.Equal(("1", true), (silent.Settings[("Engine", "SoftHdEdges")], options.SoftHdEdges));

        To(menu, "HD pictures"); menu.Choose();
        Assert.Equal("HD pictures", menu.View().Title);
        Assert.Equal("waifu2x not found", menu.View().Rows[0].Value);
        menu.Choose();
        Assert.Contains("waifu2x was not found", menu.View().Message);
        Assert.False(art.IsMaking);

        enlarger = new Doubler();
        string? told = null;
        art.Ended = t => told = t;
        menu.Choose();
        // Making the pictures runs on its own thread: no fixed time, but once the making has stopped the very next Update must tell the
        // end. The long limit is only against a hang.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; told == null; i++)
        {
            bool making = art.IsMaking;
            art.Update(i * 100_000L);
            if (told != null) break;
            Assert.True(making, "the making ended without telling");
            Assert.True(clock.ElapsedMilliseconds < 600_000, "still making after ten minutes");
            Thread.Sleep(20);
        }
        Assert.Equal("All HD pictures are ready.", told);
        Assert.True(art.HasPictures);
        Assert.Equal(HdArt.Parts.Length, menu.View().Rows.Count(r => r.Value == "complete"));
    }

    [Fact]
    public void WithoutPicturesTheDisplayIsTheOriginalOneAndAProblemIsShown()
    {
        var silent = new NoOutput();
        var options = new EngineOptions(silent) { HdArt = true };
        using var art = new HdArt(Path.Combine(_folder, "none"), _ => Game(2), () => null, silent);
        var display = new Display(options, new PictureOptions(options, silent), art);
        var moment = new Moment(new FrameView(Other, null, []), 0, null, false, false);
        Assert.Equal((800, 600), (display.Draw(moment).Width, display.Draw(moment).Height));
        options.SmoothMovement = true;
        Assert.Equal((1600, 1200), (display.Draw(moment).Width, display.Draw(moment).Height));
        using var refused = new HdArt(_folder, _ => Game(2), () => new Doubler(), silent, "not there");
        Assert.Equal("not there", refused.Make());
        Assert.False(refused.HasPictures);
    }
}
