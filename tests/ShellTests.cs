using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using ArcadeAmerica.Platform;
using ArcadeAmerica.Shell;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>The engine's own options, bindings and saved games, without the game.</summary>
public sealed class ShellTests : IDisposable
{
    readonly string _folder = Directory.CreateTempSubdirectory("aa-shell").FullName;
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    sealed class Memory : ISettings
    {
        public readonly Dictionary<(string, string), string> All = [];
        public string? Read(string section, string key) => All.GetValueOrDefault((section, key));
        public void Write(string section, string key, string value) => All[(section, key)] = value;
    }

    [Theory]
    [InlineData(800, 600, Scaling.Fit, 800, 600)]
    [InlineData(1920, 1080, Scaling.Fit, 1440, 1080)]
    [InlineData(1920, 1080, Scaling.Whole, 800, 600)]
    [InlineData(2560, 1440, Scaling.Whole, 1600, 1200)]
    [InlineData(3840, 2160, Scaling.Whole, 2400, 1800)]
    [InlineData(1000, 750, Scaling.Fit, 1000, 750)]
    [InlineData(500, 900, Scaling.Whole, 500, 375)]
    [InlineData(3440, 1440, Scaling.Fit, 1920, 1440)]
    public void ThePictureKeepsItsProportionsAndTheMouseHitsTheRightPixel(int width, int height, Scaling scaling, int expectedWidth, int expectedHeight)
    {
        var p = Placement.For(width, height, scaling);
        Assert.Equal((expectedWidth, expectedHeight), (p.Width, p.Height));
        Assert.InRange(p.X, 0, width - p.Width);
        Assert.InRange(p.Y, 0, height - p.Height);
        Assert.Equal((-ReferenceComposer.OriginX, -ReferenceComposer.OriginY), p.ToGame(p.X, p.Y));
        Assert.Equal((799 - ReferenceComposer.OriginX, 599 - ReferenceComposer.OriginY), p.ToGame(p.X + p.Width - 1, p.Y + p.Height - 1));
        if (p.Scale < 1) return;
        for (int x = -399; x <= 400; x++) Assert.Equal(x, p.ToGame(p.ToWindow(x, 0).X, 0).X);
        for (int y = -299; y <= 300; y++) Assert.Equal(y, p.ToGame(0, p.ToWindow(0, y).Y).Y);
    }

    [Fact]
    public void SettingsOfEarlierVersionsStayValidAndNonsenseIsTheDefault()
    {
        string file = Path.Combine(_folder, "settings.ini");
        File.WriteAllText(file, "[ArcadeAmerica]\r\nAudio=1\r\nSaveGame1Name=abc\r\n");
        var o = new EngineOptions(new SettingsFile(file));
        Assert.Equal((false, Scaling.Fit, Smoothing.Automatic, 100, false, TextFont.Original, false, 25), (o.FullScreen, o.Scaling, o.Smoothing, o.TextSize, o.TextOutline, o.TextFont, o.HoverColour, o.DeadZone));
        Assert.False(o.ChangesPictures);
        o.Scaling = Scaling.Whole;
        o.TextSize = 130;
        var again = new SettingsFile(file);
        Assert.Equal((Scaling.Whole, 130), (new EngineOptions(again).Scaling, new EngineOptions(again).TextSize));
        Assert.Equal(("1", "abc"), (again.Read("ArcadeAmerica", "Audio"), again.Read("ArcadeAmerica", "SaveGame1Name")));

        var broken = new Memory();
        foreach (string key in new[] { "FullScreen", "Scaling", "Smoothing", "TextSize", "TextFont", "DeadZone", "Pad.Jump", "Key.QuickSave" }) broken.All[("Engine", key)] = "77 nonsense";
        o = new EngineOptions(broken);
        Assert.Equal((false, Scaling.Fit, Smoothing.Automatic, 100, TextFont.Original, 25), (o.FullScreen, o.Scaling, o.Smoothing, o.TextSize, o.TextFont, o.DeadZone));
        var b = new Bindings(o);
        Assert.Equal([PadInput.A], b.PadOf(GameAction.Jump));
        Assert.Equal([0x74], b.KeysOf(GameAction.QuickSave));
    }

    /// <summary>The program made a path of whatever stood there, and ended before its window opened.</summary>
    [Theory, InlineData(null, null), InlineData("", null), InlineData("  ", null), InlineData("a\0b", null), InlineData(@"D:\HD", @"D:\HD")]
    public void ABlankOrDamagedFolderForHdPicturesCountsAsNone(string? written, string? expected)
    {
        var settings = new Memory();
        if (written != null) settings.All[("Engine", "HdFolder")] = written;
        Assert.Equal(expected, new EngineOptions(settings).HdFolder);
    }

    [Fact]
    public void AnInputBelongsToOneActionOnlyAndEverythingCanBeReset()
    {
        var saved = new Memory();
        var b = new Bindings(new EngineOptions(saved));
        Assert.All(Enum.GetValues<PadInput>().Where(p => p != 0), p => Assert.True(Bindings.All.Count(a => b.PadOf(a).Contains(p)) <= 1));
        Assert.Equal(GameAction.Pull, b.Bind(GameAction.Jump, PadInput.B));
        Assert.Equal([PadInput.A, PadInput.B], b.PadOf(GameAction.Jump));
        Assert.Empty(b.PadOf(GameAction.Pull));
        Assert.Null(b.Bind(GameAction.Jump, PadInput.B));
        Assert.Equal(GameAction.Special, b.Bind(GameAction.Jump, PadInput.Y));
        Assert.Equal([PadInput.B, PadInput.Y], b.PadOf(GameAction.Jump)); // two at most: the oldest goes
        Assert.Null(b.BindKey(GameAction.Jump, 'K'));
        Assert.Equal(GameAction.Jump, b.BindKey(GameAction.Shoot, 'K'));
        var again = new Bindings(new EngineOptions(saved));
        Assert.Equal([PadInput.B, PadInput.Y], again.PadOf(GameAction.Jump));
        Assert.Empty(again.PadOf(GameAction.Pull)); // taken away stays taken away
        Assert.Equal(GameAction.Shoot, again.ActionOfKey('K'));
        again.ResetPad();
        again.ResetKeys();
        again = new Bindings(new EngineOptions(saved));
        Assert.Equal([PadInput.B], again.PadOf(GameAction.Pull));
        Assert.Null(again.ActionOfKey('K'));
    }

    [Fact]
    public void TheStickHasADeadZoneThatDoesNotFlickerAndEightDirections()
    {
        var r = new PadReader { DeadZone = 0.25f };
        PadInput At(double angle, double far) => r.Read(new PadState(0, (float)(far * Math.Cos(angle * Math.PI / 180)), (float)(far * Math.Sin(angle * Math.PI / 180))));
        Assert.Equal(PadInput.None, At(0, 0.24));
        Assert.Equal(PadInput.StickRight, At(0, 0.26));
        Assert.Equal(PadInput.StickRight, At(0, 0.22)); // still counts a little further in
        Assert.Equal(PadInput.None, At(0, 0.15));
        Assert.Equal(PadInput.None, At(0, 0.22));
        PadInput[] straight = [PadInput.StickRight, PadInput.StickUp, PadInput.StickLeft, PadInput.StickDown];
        for (int i = 0; i < 4; i++)
        {
            foreach (int off in new[] { -20, 0, 20 }) { At(0, 0); Assert.Equal(straight[i], At(90 * i + off, 1)); }
            At(0, 0);
            Assert.Equal(straight[i] | straight[(i + 1) % 4], At(90 * i + 45, 1));
        }
        At(0, 0);
        Assert.Equal(PadInput.RightTrigger, r.Read(new PadState(0, RightTrigger: 0.5f)));
        Assert.Equal(PadInput.RightStickDown, r.Read(new PadState(0, RightY: -1)));
    }

    static SavedGame Sample(byte fill = 7) => new(new DateTime(2026, 12, 13, 20, 0, 0), "Alcatraz, room 2, 3 extra lives", [("ARCALC.BIN", "AB12")], new SmallPicture(2, 1, [1, 2, 3, 4, 5, 6]), [.. Enumerable.Repeat(fill, 5000)]);

    [Fact]
    public void ASavedGameComesBackFromItsFileAndAnyDamageIsNoticed()
    {
        byte[] bytes = Sample().ToBytes();
        var back = SavedGame.FromBytes(bytes);
        Assert.Equal((Sample().SavedAt, Sample().Place), (back.SavedAt, back.Place));
        Assert.Equal(Sample().State, back.State);
        Assert.Equal(Sample().Picture.Rgb, back.Picture.Rgb);
        Assert.Equal(Sample().Files, back.Files);
        for (int i = 0; i < bytes.Length; i++)
        {
            var damaged = (byte[])bytes.Clone();
            damaged[i] ^= 0x10;
            Assert.Throws<SaveProblemException>(() => SavedGame.FromBytes(damaged));
            Assert.Throws<SaveProblemException>(() => SavedGame.FromBytes(bytes[..i]));
        }
    }

    [Fact]
    public void AnotherVersionIsRefusedWithAMessage()
    {
        byte[] bytes = Sample().ToBytes();
        const int StateVersionAt = 16;
        Assert.Equal(Machine.StateVersion, BitConverter.ToInt32(bytes, StateVersionAt));
        bytes[StateVersionAt]++;
        System.Security.Cryptography.SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes.AsSpan(bytes.Length - 32));
        Assert.Contains("another version of the engine", Assert.Throws<SaveProblemException>(() => SavedGame.FromBytes(bytes)).Message);
    }

    /// <summary>A save that somebody has made or changed with a program has a right checksum and can hold anything.</summary>
    [Fact]
    public void ASaveWithARightChecksumAndNonsenseInsideIsRefusedToo()
    {
        byte[] Signed(byte[] body) => [.. body, .. System.Security.Cryptography.SHA256.HashData(body)];
        byte[] endless = Sample().ToBytes()[..^32];
        endless.AsSpan(28, 5).Fill(0xFF); // the length of the place's name
        Assert.Throws<SaveProblemException>(() => SavedGame.FromBytes(Signed(endless)));
        Assert.Throws<SaveProblemException>(() => SavedGame.FromBytes((Sample() with { Picture = new SmallPicture(160, 120, [1, 2, 3]) }).ToBytes())); // the menu would read past its end
        Assert.Throws<SaveProblemException>(() => SavedGame.FromBytes((Sample() with { Picture = new SmallPicture(0, 0, []) }).ToBytes()));
    }

    /// <summary>A crash while writing leaves the half file beside the old one. A disk that refuses to write leaves the old one, too.</summary>
    [Fact]
    public void AnInterruptedSaveNeverCostsTheOldOne()
    {
        var f = new SaveFolder(Path.Combine(_folder, "saves"));
        Assert.All(f.ReadAll(), s => Assert.True(s.IsEmpty));
        f.Write(1, Sample());
        File.WriteAllBytes(Path.Combine(f.FullPath, "slot1.aasave.new"), [1, 2, 3]);
        Assert.Equal(Sample().State, f.Read(1).Game!.State);
        f.Write(1, Sample(9)); // the remains of the crash are no obstacle
        Assert.Equal(9, f.Read(1).Game!.State[0]);
        using (File.Open(Path.Combine(f.FullPath, "slot1.aasave"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Throws<SaveProblemException>(() => f.Write(1, Sample(3)));
        Assert.Equal(9, f.Read(1).Game!.State[0]);
        File.WriteAllBytes(Path.Combine(f.FullPath, "slot2.aasave"), [5, 5]);
        Assert.NotNull(f.Read(2).Problem);
        Assert.True(f.Read(3).IsEmpty);
        Assert.Equal(SaveFolder.Slots + 1, f.ReadAll().Count);
    }

    sealed class Host : IMenuHost
    {
        public readonly List<string> Log = [];
        public void GoOn() => Log.Add("go on");
        public void SaveTo(int slot) => Log.Add($"save {slot}");
        public void LoadFrom(SaveSlot slot) => Log.Add($"load {slot.Number}");
        public string ImportOriginal() => "imported";
        public int GameKeyOf(GameAction action) => action == GameAction.Jump ? 'C' : 0;
        public void GoToLocation(int location) => Log.Add($"go to {location}");
    }

    [Fact]
    public void EveryPageOfTheMenuCanBeReachedAndLeftAndSavingAsksBeforeReplacing()
    {
        var options = new EngineOptions(new Memory());
        var bindings = new Bindings(options);
        var folder = new SaveFolder(Path.Combine(_folder, "saves"));
        folder.Write(2, Sample());
        var host = new Host();
        var menu = new OptionsMenu(options, bindings, folder, host);
        menu.Open();
        void ChooseRow(string label) { for (int i = 0; menu.View().Rows[menu.View().Selected].Label != label; i++) { Assert.True(i < 40, label); menu.Move(1); } menu.Choose(); }
        foreach (string page in new[] { "Save", "Load", "Display", "Sound", "Text", "Controls" })
        {
            ChooseRow(page);
            Assert.NotEqual("Engine options", menu.View().Title);
            for (int i = 0; i < 30; i++) { menu.Move(1); var v = menu.View(); Assert.InRange(v.Selected - v.First, 0, OptionsMenu.RowsShown - 1); }
            menu.Back();
            Assert.Equal("Engine options", menu.View().Title);
        }
        ChooseRow("Save");
        ChooseRow("Slot 1");
        ChooseRow("Slot 2");
        Assert.Equal(["save 1"], host.Log);
        Assert.Contains("again", menu.View().Message);
        menu.Choose();
        Assert.Equal(["save 1", "save 2"], host.Log);
        menu.Back();
        ChooseRow("Load");
        ChooseRow("Slot 1");
        ChooseRow("Slot 2");
        Assert.Equal("load 2", host.Log[^1]);
        menu.Back();

        ChooseRow("Controls");
        ChooseRow("Gamepad buttons");
        ChooseRow("Jump");
        Assert.True(menu.IsCapturing);
        menu.CapturePad(PadInput.Start); // the only way into this menu
        Assert.True(menu.IsCapturing);
        menu.CapturePad(PadInput.B);
        Assert.Contains("no longer to \"Pull", menu.View().Message);
        Assert.Equal(GameAction.Jump, bindings.ActionOf(PadInput.B));
        ChooseRow("Back to the usual buttons");
        Assert.Equal(GameAction.Pull, bindings.ActionOf(PadInput.B));
        menu.Back();
        ChooseRow("Keyboard");
        ChooseRow("Jump");
        menu.CaptureKey(0x79); // F10
        Assert.True(menu.IsCapturing);
        menu.CaptureKey('K');
        Assert.Equal(GameAction.Jump, bindings.ActionOfKey('K'));
        menu.Back(); menu.Back(); menu.Back();
        Assert.Equal("go on", host.Log[^1]);
    }

    [Fact]
    public void TheSoundPageStartsAtTheOriginalAndItsVolumesGoRound()
    {
        var options = new EngineOptions(new Memory());
        int changes = 0;
        options.Changed += () => changes++;
        var menu = new OptionsMenu(options, new Bindings(options), new SaveFolder(_folder), new Host());
        menu.Open();
        while (menu.View().Rows[menu.View().Selected].Label != "Sound") menu.Move(1);
        menu.Choose();
        Assert.Equal(["Original", "Original", "Original", "Off", ""], menu.View().Rows.Select(r => r.Value));
        changes = 0;
        menu.Change(1);
        Assert.Equal((Speech.Louder, 1), (options.Speech, changes));
        menu.Move(1);
        menu.Change(1);
        Assert.Equal((0, "Off"), (options.MusicVolume, menu.View().Rows[1].Value));
        menu.Change(-1);
        menu.Change(-1);
        Assert.Equal((90, 100), (options.MusicVolume, options.EffectsVolume));
    }

    [Fact]
    public void TheMouseChoosesTheRowUnderIt()
    {
        var menu = new OptionsMenu(new EngineOptions(new Memory()), new Bindings(new EngineOptions(new Memory())), new SaveFolder(_folder), new Host());
        menu.Open();
        menu.Click(200, OptionsMenu.RowsTop + 3 * OptionsMenu.RowHeight + 5, right: false);
        Assert.Equal("Display", menu.View().Title);
        menu.Click(200, OptionsMenu.RowsTop + OptionsMenu.RowHeight + 5, right: false);
        Assert.Equal("Whole multiples", menu.View().Rows[1].Value);
        menu.Click(5, 5, right: true);
        Assert.Equal("Engine options", menu.View().Title);
    }
}
