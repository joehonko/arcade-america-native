using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using ArcadeAmerica.Platform;
using Xunit;

namespace ArcadeAmerica.Tests;

public sealed class SettingsFileTests : IDisposable
{
    readonly string _folder = Directory.CreateTempSubdirectory("aa-settings").FullName;
    string Path => System.IO.Path.Combine(_folder, "new", "settings.ini");
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void ValuesAreThereForTheNextProgram()
    {
        var first = new SettingsFile(Path);
        Assert.Null(first.Read("A", "b"));
        first.Write("A", "b", "1=2 ;[x]");
        first.Write("Other", "b", "é");
        var next = new SettingsFile(Path);
        Assert.Equal("1=2 ;[x]", next.Read("a", "B")); // Windows does not tell upper from lower case here
        Assert.Equal("é", next.Read("Other", "b"));
    }

    /// <summary>Up to version 1.0.0 the file had one byte for each letter, as the original's has.</summary>
    [Fact]
    public void AFileOfAnEarlierVersionKeepsItsLetters()
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        File.WriteAllBytes(Path, System.Text.Encoding.Latin1.GetBytes("[Engine]\r\nGame=C:\\Jeux\\été\r\n"));
        Assert.Equal("C:\\Jeux\\été", new SettingsFile(Path).Read("Engine", "Game"));
        new SettingsFile(Path).Write("Engine", "Other", "Игры");
        Assert.Equal(("C:\\Jeux\\été", "Игры"), (new SettingsFile(Path).Read("Engine", "Game"), new SettingsFile(Path).Read("Engine", "Other")));
    }

    /// <summary>Change an option in the menu, close, start again: the whole way from the key to the file and back.</summary>
    [SkippableFact]
    public void OptionsAreRememberedAfterARestart()
    {
        short Difficulty(bool change)
        {
            var output = new NoOutput();
            var m = new Machine(new MachineSettings(GameFiles.Open, output, output, new SettingsFile(Path)));
            m.Start("ARCSETUP.BIN");
            m.RunFor(3000);
            if (change)
                foreach (int key in new[] { 'O', 'D', 13 }) { m.Send(new InputEvent(InputKind.KeyDown, key)); m.Send(new InputEvent(InputKind.KeyUp, key)); m.RunFor(1000); }
            return m.Data.GetGlobal(5031);
        }
        short before = Difficulty(change: false);
        short changed = Difficulty(change: true);
        Assert.NotEqual(before, changed);
        Assert.Equal(changed, Difficulty(change: false));
    }

    /// <summary>Letters, size and one colour. That the shapes equal the original's was checked with screenshots, see FORMAT.md.</summary>
    [SkippableFact]
    public void TextsAreDrawnInTheGamesOwnFont()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Windows' text functions are needed.");
        Skip.If(GameFiles.Folder == null, "The original game files are not here.");
        if (!OperatingSystem.IsWindows()) return;
        using var text = new WindowsText(new GameFolder(GameFiles.Folder!).Fonts);
        Assert.True(text.Has("ArcadeAmerica"));
        var picture = text.Draw("ArcadeAmerica", 24, "&Options", 13, 0, 0, 0);
        Assert.InRange(picture.Width, 80, 120);
        Assert.Equal(25, picture.Height);
        Assert.Equal([0, 13], picture.Pixels.Distinct().Order().Select(p => (int)p));
    }
}
