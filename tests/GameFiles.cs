using System.Text.Json;
using ArcadeAmerica.Formats;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>
/// Finds the player's own copy of the game: the folder in ARCADE_AMERICA_DIR, or an ARCADE folder next to the repository.
/// Tests that need it are reported as skipped when it is missing, never as passed.
/// </summary>
static class GameFiles
{
    public static readonly string? Folder = Locate();
    static readonly Dictionary<string, GameFile> Opened = [];

    /// <summary>For the whole suite.</summary>
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void AskForNormalSpeed() => Probe.ProcessSpeed.AskForNormal();

    static string? Locate()
    {
        if (Environment.GetEnvironmentVariable("ARCADE_AMERICA_DIR") is { Length: > 0 } named) return Directory.Exists(named) ? named : null;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "ARCADE", "ARCADE.BIN"))) return Path.Combine(d.FullName, "ARCADE");
        return null;
    }

    public static GameFile Open(string name)
    {
        Skip.If(Folder == null, "The original game files are not here. Set ARCADE_AMERICA_DIR to the ARCADE folder.");
        lock (Opened) return Opened.TryGetValue(name, out var f) ? f : Opened[name] = GameFile.Open(Path.Combine(Folder!, name));
    }
}

sealed record FileReference(Dictionary<string, int> Counts, Dictionary<string, string> Hashes)
{
    public static readonly IReadOnlyDictionary<string, FileReference> All =
        JsonSerializer.Deserialize<Dictionary<string, FileReference>>(File.ReadAllText("reference.json"), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    public static TheoryData<string> Names => new(All.Keys);
}
