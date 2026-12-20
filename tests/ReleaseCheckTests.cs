using System.IO.Compression;
using System.Text;
using ArcadeAmerica.Release;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>M7: the release check finds every kind of thing that may not be given away. Made-up zips only, in a folder of the test's own.</summary>
public sealed class ReleaseCheckTests : IDisposable
{
    readonly string _root = Directory.CreateTempSubdirectory("aa-release").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    static readonly string[] Personal = ["C:\\Users\\somebody", "somebody", "somebody@example.org"];

    string Zip(params (string Name, byte[] Data)[] extra)
    {
        string zip = Path.Combine(_root, $"r{Guid.NewGuid():N}.zip");
        using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
        var files = new List<(string, byte[])>
        {
            ("arcadeamerica.exe", "MZ our own program"u8.ToArray()), ("SDL2.dll", "MZ sdl"u8.ToArray()), ("README.txt", "How to play."u8.ToArray()),
            ("tips.txt", "Our tips."u8.ToArray()), ("LICENSE.txt", "MIT License"u8.ToArray()),
        };
        files.AddRange(extra);
        foreach (var (name, data) in files)
        {
            using var s = archive.CreateEntry(name.Contains('/') ? name : $"ArcadeAmerica-0.7.0/{name}").Open();
            s.Write(data);
        }
        return zip;
    }

    static List<string> Check(string zip, string? game = null) => ReleaseCheck.Check(zip, Personal, game);

    [Fact]
    public void AGoodReleasePasses() => Assert.Empty(Check(Zip()));

    [Theory]
    [InlineData("ARCVEG.BIN")] [InlineData("ARCADA02.DLL")] [InlineData("ARA_____.TTF")] [InlineData("7THLEVEL.INI")] [InlineData("title.png")]
    [InlineData("voice.wav")] [InlineData("theme.mid")] [InlineData("ARCALC.hdpack")] [InlineData("quick.aasave")] [InlineData("captions.txt")]
    [InlineData("settings.ini")] [InlineData("whisper-cli.exe")] [InlineData("ggml-small.en.bin")] [InlineData("waifu2x-ncnn-vulkan.exe")] [InlineData("ARCADE.EXE")]
    public void GameFilesAndThePlayersOwnFilesAreFound(string name) => Assert.NotEmpty(Check(Zip((name, [1, 2, 3]))));

    [Theory]
    [InlineData("ArcadeAmerica-0.7.0/saves/quick.txt")] [InlineData("ArcadeAmerica-0.7.0/hd/notes.txt")] [InlineData("ArcadeAmerica-0.7.0/whisper/readme.txt")]
    [InlineData("ArcadeAmerica-0.7.0/ARCADE/readme.txt")] [InlineData("Other/README.txt")]
    public void FoldersOfTheGameOrThePlayerAreFound(string name) => Assert.NotEmpty(Check(Zip((name, "x"u8.ToArray()))));

    [Fact]
    public void AGameFileUnderAnotherNameIsFoundByItsStart()
    {
        byte[] data = [(byte)'7', (byte)'L', (byte)'B', 1, 2, 0, 0, 0];
        Assert.Contains(Check(Zip(("CHANGELOG.txt", data))), p => p.Contains(".BIN files"));
    }

    [Fact]
    public void AFileEqualToOneInTheGameFolderIsFound()
    {
        string game = Directory.CreateDirectory(Path.Combine(_root, "game")).FullName;
        File.WriteAllText(Path.Combine(game, "AREADME.TXT"), "The original's own words.");
        Assert.Contains(Check(Zip(("CHANGELOG.txt", Encoding.UTF8.GetBytes("The original's own words."))), game), p => p.Contains("AREADME.TXT"));
    }

    [Fact]
    public void SoundsAndPicturesInsideTextAreFound()
    {
        Assert.Contains(Check(Zip(("speakers.txt", "RIFF....WAVEfmt "u8.ToArray()))), p => p.Contains("sound"));
        Assert.Contains(Check(Zip(("speakers.txt", [0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10]))), p => p.Contains("picture") || p.Contains("plain text"));
    }

    [Theory]
    [InlineData("token ghp_abcdefghijklmnopqrstuvwxyz0123456789")]
    [InlineData("AKIAABCDEFGHIJKLMNOP")]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----\nMIIEpAIBAAKCAQEAu1SU1LfVLPHCozMxH2Mo4lgOEePzNm0tRgeLezV6ffAt0gunVTLw")]
    [InlineData("password = hunter22")]
    public void SecretsAreFound(string text) => Assert.Contains(Check(Zip(("CHANGELOG.txt", Encoding.UTF8.GetBytes(text)))), p => p.Contains("secret") || p.Contains("password"));

    [Fact]
    public void WordsOfThisComputerAreFoundAlsoInsideTheProgram()
    {
        Assert.Contains(Check(Zip(("README.txt", "Built in C:\\Users\\Somebody\\src"u8.ToArray()))), p => p.Contains("word of this computer"));
        // a path in a program is usually stored as UTF-16
        string other = Path.Combine(_root, "program.zip");
        using (var archive = ZipFile.Open(other, ZipArchiveMode.Create))
        {
            foreach (var (name, data) in new[] { ("arcadeamerica.exe", Encoding.Unicode.GetBytes("xx somebody@example.org xx")), ("README.txt", "Hi"u8.ToArray()) })
            {
                using var s = archive.CreateEntry($"ArcadeAmerica-0.7.0/{name}").Open();
                s.Write(data);
            }
        }
        var problems = Check(other);
        Assert.Contains(problems, p => p.Contains("word of this computer"));
        Assert.DoesNotContain(problems, p => p.Contains("somebody@")); // the report does not repeat the word
    }

    [Fact]
    public void TheProgramAndTheGuideMustBeThere()
    {
        string zip = Path.Combine(_root, "empty.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create)) archive.CreateEntry("ArcadeAmerica-0.7.0/tips.txt");
        var problems = Check(zip);
        Assert.Contains("arcadeamerica.exe is missing", problems);
        Assert.Contains("README.txt is missing", problems);
    }

    /// <summary>The release made by `dotnet run --project src/Release` passes, when one has been made on this computer.</summary>
    [SkippableFact]
    public void TheMadeReleasePasses()
    {
        string? dist = null;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null && dist == null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "ArcadeAmerica.slnx"))) dist = Path.Combine(d.FullName, "dist");
        var zip = dist != null && Directory.Exists(dist) ? Directory.GetFiles(dist, "ArcadeAmerica-*-win-x64.zip").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault() : null;
        Skip.If(zip == null, "No release has been made here (dotnet run --project src/Release -c Release).");
        string repository = Path.GetDirectoryName(dist!)!;
        Assert.Empty(ReleaseCheck.Check(zip!, ReleaseCheck.PersonalWords(repository, null), GameFiles.Folder));
    }
}
