using ArcadeAmerica.Platform;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>M7: the first start, the folder dialog and the messages for a missing or different game. Only stand-in files are written, in a folder of the test's own.</summary>
public sealed class GameChoiceTests : IDisposable
{
    readonly string _root = Directory.CreateTempSubdirectory("aa-choice").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    SettingsFile Settings() => new(Path.Combine(_root, "settings", "settings.ini"));

    /// <summary>A folder with stand-ins for the game's files: right names, wrong contents.</summary>
    string StandIn(string name, params string[] leaveOut)
    {
        string folder = Path.Combine(_root, name);
        Directory.CreateDirectory(folder);
        foreach (var k in GameVersion.Files.Where(k => !leaveOut.Contains(k.Name))) File.WriteAllText(Path.Combine(folder, k.Name), "stand-in");
        return folder;
    }

    sealed class Player(params string?[] picks) : IGameChooser
    {
        readonly Queue<string?> _picks = new(picks);
        public List<string> Said { get; } = [];
        public bool Again { get; init; } = true;
        public DifferentAnswer Answer { get; init; } = DifferentAnswer.Play;
        public int Dialogs { get; private set; }
        public string? PickFolder() { Dialogs++; return _picks.Count > 0 ? _picks.Dequeue() : null; }
        public bool TryAgain(string message) { Said.Add(message); return Again; }
        public DifferentAnswer Different(string message) { Said.Add(message); return Answer; }
        public void Tell(string message) => Said.Add(message);
    }

    /// <summary>The CD was taken out or a drive has gone to sleep: at the next change of location the program ended.</summary>
    [Fact]
    public void AFileThatCannotBeReadIsAskedForAgain()
    {
        var folder = new GameFolder(Path.Combine(_root, "cd")); // not there
        var said = new List<string>();
        var file = folder.Open("ARCVEG.BIN", problem =>
        {
            said.Add(problem);
            if (said.Count < 2) return true;
            Directory.CreateDirectory(folder.FullPath); // the CD is back
            File.WriteAllBytes(Path.Combine(folder.FullPath, "ARCVEG.BIN"), new TinyFile().Build(0, "ARCVEG.BIN").Data);
            return true;
        });
        Assert.Equal("ARCVEG.BIN", file.Name);
        Assert.Equal(2, said.Count);
        Assert.Contains("ARCVEG.BIN cannot be read", said[0]);
        Assert.Same(file, folder.Open("ARCVEG.BIN", _ => throw new InvalidOperationException()));
        Assert.Throws<FileNotFoundException>(() => folder.Open("ARCCAN.BIN", _ => false)); // the player gives up
    }

    [Fact]
    public void MissingFilesAreNamed()
    {
        var check = GameVersion.Check(StandIn("part", "ARCVEG.BIN", "ARCWOO.BIN", "ARCADE.EXE"), null, out _);
        Assert.Equal(GameState.Missing, check.State);
        Assert.Equal(["ARCVEG.BIN", "ARCWOO.BIN"], check.Files); // the program file is not needed: Windows' arrow stands in for its cursors
        Assert.Contains("Missing: ARCVEG.BIN, ARCWOO.BIN", check.Message);
    }

    [Fact]
    public void AnEmptyFolderSaysTheGameIsNotThere()
    {
        Directory.CreateDirectory(Path.Combine(_root, "empty"));
        var check = GameVersion.Check(Path.Combine(_root, "empty"), null, out _);
        Assert.StartsWith("Arcade America's files are not in this folder.", check.Message);
    }

    [Fact]
    public void OtherFilesAreADifferentVersion()
    {
        var check = GameVersion.Check(StandIn("other"), null, out _);
        Assert.Equal(GameState.Different, check.State);
        Assert.Equal(GameVersion.Files.Length, check.Files.Count);
        Assert.Contains("may still play", check.Message);
    }

    [Fact]
    public void TheDialogOpensWhenNothingIsFoundAndTheChoiceIsRemembered()
    {
        string cd = StandIn(Path.Combine("cd", "ARCADE"));
        var settings = Settings();
        var player = new Player(Path.Combine(_root, "cd")); // the CD's top folder: the game is in its ARCADE folder
        var chosen = GameChoice.Choose(null, false, settings, player, () => null);
        Assert.Equal(Path.GetFullPath(cd), chosen?.FullPath);
        Assert.Single(player.Said); // the stand-ins differ from the known version; the player plays anyway
        // next start: no dialog, no question, the folder from the settings
        var next = new Player();
        Assert.Equal(chosen!.FullPath, GameChoice.Choose(null, false, Settings(), next, () => null)?.FullPath);
        Assert.Equal(0, next.Dialogs);
        Assert.Empty(next.Said);
        // a file changed since: asked again
        File.WriteAllText(Path.Combine(cd, "ARCVEG.BIN"), "changed stand-in");
        var later = new Player();
        GameChoice.Choose(null, false, Settings(), later, () => null);
        Assert.Single(later.Said);
    }

    [Fact]
    public void AFolderWithoutTheGameAsksForAnother()
    {
        Directory.CreateDirectory(Path.Combine(_root, "photos"));
        string game = StandIn("game");
        var player = new Player(Path.Combine(_root, "photos"), game);
        Assert.Equal(Path.GetFullPath(game), GameChoice.Choose(null, false, Settings(), player, () => null)?.FullPath);
        Assert.Equal(2, player.Dialogs);
        Assert.StartsWith("Arcade America's files are not in this folder.", player.Said[0]);
    }

    [Fact]
    public void ClosingTheDialogSaysHowToStartAgain()
    {
        var player = new Player();
        Assert.Null(GameChoice.Choose(null, false, Settings(), player, () => null));
        Assert.Contains("Start this program again", player.Said.Single());
    }

    [Fact]
    public void ChoosingAnotherAfterADifferentVersion()
    {
        string first = StandIn("first"), second = StandIn("second");
        var player = new Player(first, second) { Answer = DifferentAnswer.ChooseAnother };
        Assert.Null(GameChoice.Choose(null, false, Settings(), player, () => null)); // both differ; the dialog is closed the third time
        Assert.Equal(3, player.Dialogs);
        var quits = new Player(first) { Answer = DifferentAnswer.Quit };
        Assert.Null(GameChoice.Choose(null, false, Settings(), quits, () => null));
        Assert.Equal(1, quits.Dialogs);
        Assert.Null(Settings().Read(GameChoice.Section, GameChoice.Key));
    }

    [Fact]
    public void ASavedFolderThatIsGoneAsksAgain()
    {
        var settings = Settings();
        settings.Write(GameChoice.Section, GameChoice.Key, Path.Combine(_root, "D-drive-without-the-CD"));
        string game = StandIn("game");
        var player = new Player(game);
        Assert.Equal(Path.GetFullPath(game), GameChoice.Choose(null, false, settings, player, () => null)?.FullPath);
        Assert.Contains("put it back in the drive", player.Said[0]);
    }

    /// <summary>The guide says that the line may be deleted; a player who only empties it, or a damaged file, must not end the program.</summary>
    [Theory, InlineData(""), InlineData("   "), InlineData("D:\\ARC\0ADE")]
    public void AnEmptyOrDamagedFolderInTheSettingsCountsAsNone(string saved)
    {
        string game = StandIn("game");
        Directory.CreateDirectory(Path.Combine(_root, "settings"));
        File.WriteAllText(Path.Combine(_root, "settings", "settings.ini"), $"[Engine]\r\nGame={saved}\r\n");
        Assert.Equal(Path.GetFullPath(game), GameChoice.Choose(null, false, Settings(), new Player(game), () => null)?.FullPath);
        Assert.Equal(Path.GetFullPath(game), Settings().Read(GameChoice.Section, GameChoice.Key));
    }

    [Fact]
    public void AFolderWithLettersOfAnyLanguageIsRemembered()
    {
        string game = StandIn(Path.Combine("Игры Łódź ゲーム é", "ARCADE"));
        Assert.NotNull(GameChoice.Choose(null, false, Settings(), new Player(game), () => null));
        var next = new Player();
        Assert.Equal(Path.GetFullPath(game), GameChoice.Choose(null, false, Settings(), next, () => null)?.FullPath);
        Assert.Equal(0, next.Dialogs);
        Assert.Empty(next.Said);
    }

    [Fact]
    public void ChooseGameOpensTheDialogEvenWithASavedFolder()
    {
        string first = StandIn("first"), second = StandIn("second");
        var settings = Settings();
        GameChoice.Choose(first, false, settings, new Player(), () => null);
        var player = new Player(second);
        Assert.Equal(Path.GetFullPath(second), GameChoice.Choose(null, true, settings, player, () => null)?.FullPath);
        Assert.Equal(Path.GetFullPath(second), settings.Read(GameChoice.Section, GameChoice.Key));
    }

    [Fact]
    public void ANamedFolderWithoutTheGameIsSaid()
    {
        var player = new Player();
        Assert.Null(GameChoice.Choose(Path.Combine(_root, "nothing"), false, Settings(), player, () => null));
        Assert.StartsWith("There is no game in", player.Said.Single());
        Assert.Equal(0, player.Dialogs);
    }

    [Fact]
    public void SettingsInsideTheGameAreRefused()
    {
        string game = StandIn("game");
        var player = new Player() { Again = false };
        string inside = Path.Combine(game, "settings.ini");
        Assert.Null(GameChoice.Choose(game, false, new SettingsFile(inside), player, () => null, inside));
        Assert.Contains("may not be inside the game's folder", player.Said.Single());
        Assert.False(File.Exists(inside));
    }

    /// <summary>The player's own copy is the known version: no question at all.</summary>
    [SkippableFact]
    public void ThePlayersCopyIsTheKnownVersion()
    {
        Skip.If(GameFiles.Folder == null, "The original game files are not here.");
        var check = GameVersion.Check(GameFiles.Folder!, null, out string stamp);
        Assert.Equal(GameState.Fine, check.State);
        Assert.Equal(GameVersion.Files.Length, stamp.Split(';').Length);
        var player = new Player();
        Assert.NotNull(GameChoice.Choose(Path.GetDirectoryName(GameFiles.Folder!), false, Settings(), player, () => null)); // the folder above, like the CD
        Assert.Empty(player.Said);
    }
}
