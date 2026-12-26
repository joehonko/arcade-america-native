using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Platform;

/// <summary>The player's own copy of the game. Files are only ever opened for reading.</summary>
public sealed class GameFolder(string path)
{
    const string Name = "ARCADE", KnownFile = "ARCADE.BIN", Variable = "ARCADE_AMERICA_DIR";
    readonly Dictionary<string, GameFile> _opened = new(StringComparer.OrdinalIgnoreCase);

    public string FullPath { get; } = Path.GetFullPath(path);
    /// <summary>The game's own fonts, which its set-up program would install in Windows.</summary>
    public IEnumerable<string> Fonts => Directory.EnumerateFiles(FullPath, "*.TTF");

    public GameFile Open(string name)
    {
        lock (_opened) return _opened.TryGetValue(name, out var f) ? f : _opened[name] = GameFile.Open(Path.Combine(FullPath, name));
    }

    /// <summary>
    /// Opens a file for the running game. When it cannot be read (the CD is out or asleep, a drive was unplugged), the player is asked and it
    /// is tried again, so that the game does not end there; "no" ends it with the reason.
    /// </summary>
    /// <param name="tryAgain">Shows what is wrong; true: try again.</param>
    public GameFile Open(string name, Func<string, bool> tryAgain)
    {
        while (true)
            try { return Open(name); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (!tryAgain($"The game's file {name} cannot be read. If you play from the CD, put it back in the drive.\n\n{e.Message}")) throw;
            }
    }

    /// <summary>A place in the game's folder, where nothing is ever written.</summary>
    public bool Contains(string path) => (Path.GetFullPath(path) + Path.DirectorySeparatorChar).StartsWith(FullPath.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>True for the game's own files of pictures and scripts.</summary>
    public bool IsGameFile(string name)
    {
        try { Open(name); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return false; }
    }

    /// <summary>The mouse cursors inside the original program, by their number there.</summary>
    public Dictionary<int, MouseCursorPicture> ReadCursors() => MouseCursors.Read(File.ReadAllBytes(Path.Combine(FullPath, "ARCADE.EXE")));

    /// <summary>
    /// The settings files the original may have left: the one named, the one in Windows' folder, and those of otvdm (a program that runs
    /// 16-bit games), which has a Windows folder of its own, in an "otvdm..." folder next to the game or further up.
    /// </summary>
    public IReadOnlyList<string> FindOriginalSettings(string? named)
    {
        const string File7 = "7THLEVEL.INI", Windows = "WINDOWS";
        if (named != null) return File.Exists(named) ? [named] : [];
        var all = new List<string> { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), File7) };
        var usual = new EnumerationOptions { IgnoreInaccessible = true };
        for (var d = new DirectoryInfo(FullPath).Parent; d != null; d = d.Parent)
            foreach (var otvdm in d.EnumerateDirectories("otvdm*", usual))
                foreach (var inside in otvdm.EnumerateDirectories("*", usual).Prepend(otvdm)) all.Add(Path.Combine(inside.FullName, Windows, File7));
        return [.. all.Where(File.Exists)];
    }

    /// <summary>Looks at the place the player named, then in ARCADE_AMERICA_DIR, then for an ARCADE folder here or further up.</summary>
    public static GameFolder? Find(string? named)
    {
        named ??= Environment.GetEnvironmentVariable(Variable);
        if (!string.IsNullOrEmpty(named))
            return new[] { named, Path.Combine(named, Name) }.Where(d => File.Exists(Path.Combine(d, KnownFile))).Select(d => new GameFolder(d)).FirstOrDefault();
        foreach (string start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
            for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
                foreach (string folder in new[] { d.FullName, Path.Combine(d.FullName, Name) })
                    if (File.Exists(Path.Combine(folder, KnownFile))) return new GameFolder(folder);
        return null;
    }
}
