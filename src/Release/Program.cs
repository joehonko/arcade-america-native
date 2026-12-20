using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using ArcadeAmerica.Platform;
using ArcadeAmerica.Release;

// The release (M7). Nothing is uploaded or published: the zip stays in dist/ of this repository.
//   dotnet run --project src/Release -c Release                 builds the program, makes dist/ArcadeAmerica-<version>-win-x64.zip, checks it
//   dotnet run --project src/Release -c Release -- check <zip>  checks any zip again
// The check also compares with the player's game when it is found (--game <folder>, ARCADE_AMERICA_DIR, or an ARCADE folder up from here).
string? Option(string name) => Array.IndexOf(args, name) is >= 0 and var at && at + 1 < args.Length ? args[at + 1] : null;

string repository = FindRepository();
string version = typeof(ReleaseCheck).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
string? game = GameFolder.Find(Option("--game"))?.FullPath;
var personal = ReleaseCheck.PersonalWords(repository, Git("config user.email"));

if (args is ["check", var given, ..]) return Check(given);

string dist = Path.Combine(repository, "dist"), publish = Path.Combine(dist, "publish"), top = $"ArcadeAmerica-Native-{version}";
string zip = Path.Combine(dist, $"{top}-win-x64.zip");
if (Directory.Exists(publish)) Directory.Delete(publish, recursive: true);
Directory.CreateDirectory(dist);
Console.WriteLine($"Building Arcade America {version} for 64-bit Windows, with .NET inside...");
int built = Run("dotnet", $"publish \"{Path.Combine(repository, "src", "Game", "Game.csproj")}\" -c Release -r win-x64 --self-contained true " +
    "-p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=false -p:DebugType=none -p:DebugSymbols=false -p:GenerateDocumentationFile=false " +
    $"-p:Deterministic=true -p:PathMap=\"{repository}=.\" -o \"{publish}\"");
if (built != 0) { Console.Error.WriteLine("The build failed."); return built; }
File.Copy(Path.Combine(repository, "LICENSE"), Path.Combine(publish, "LICENSE.txt"), overwrite: true);
foreach (string text in new[] { "README.txt", "CHANGELOG.txt", "THIRD-PARTY-NOTICES.txt" })
    File.Copy(Path.Combine(repository, "release", text), Path.Combine(publish, text), overwrite: true);
if (File.Exists(zip)) File.Delete(zip);
using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
    foreach (string file in Directory.EnumerateFiles(publish).Order(StringComparer.OrdinalIgnoreCase))
        archive.CreateEntryFromFile(file, $"{top}/{Path.GetFileName(file)}", CompressionLevel.SmallestSize);
Console.WriteLine($"Made {zip} ({new FileInfo(zip).Length / 1024.0 / 1024:0.0} MB).");
return Check(zip);

int Check(string file)
{
    Console.WriteLine($"Checking {file}{(game != null ? $" (and against the game in {game})" : " (the game was not found: only the known sizes and hashes are compared)")}...");
    var problems = ReleaseCheck.Check(file, personal, game);
    using (var archive = ZipFile.OpenRead(file))
        foreach (var entry in archive.Entries) Console.WriteLine($"  {entry.FullName,-50} {entry.Length,12:N0} bytes");
    if (problems.Count == 0) { Console.WriteLine("The release check passed: nothing of the game, no secrets, nothing of this computer, only the files on the list."); return 0; }
    foreach (string p in problems) Console.Error.WriteLine($"  PROBLEM: {p}");
    Console.Error.WriteLine($"The release check failed ({problems.Count} problems). Do not give this zip to anyone.");
    return 2;
}

static string FindRepository()
{
    foreach (string start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "ArcadeAmerica.slnx"))) return d.FullName;
    throw new InvalidOperationException("Run this inside the repository (the folder with ArcadeAmerica.slnx).");
}

static int Run(string program, string arguments)
{
    using var process = Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false })!;
    process.WaitForExit();
    return process.ExitCode;
}

static string? Git(string arguments)
{
    try
    {
        using var process = Process.Start(new ProcessStartInfo("git", arguments) { UseShellExecute = false, RedirectStandardOutput = true })!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0 ? output.Trim() : null;
    }
    catch (System.ComponentModel.Win32Exception) { return null; }
}
