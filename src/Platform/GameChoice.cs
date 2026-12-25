using ArcadeAmerica.Engine;

namespace ArcadeAmerica.Platform;

/// <summary>What the player answers when the chosen game differs from the known version.</summary>
public enum DifferentAnswer { Play, ChooseAnother, Quit }

/// <summary>The window's side of choosing the game: the folder dialog and the messages. Kept apart so that the choice itself is tested.</summary>
public interface IGameChooser
{
    /// <summary>Null when the player closes the dialog.</summary>
    string? PickFolder();
    /// <summary>True: choose another folder; false: quit.</summary>
    bool TryAgain(string message);
    DifferentAnswer Different(string message);
    void Tell(string message);
}

/// <summary>
/// Finds the player's game at start (M7): the folder named with --game; the one chosen before (Game= in [Engine] of the settings);
/// ARCADE_AMERICA_DIR or an ARCADE folder next to the program; then the folder dialog. Every folder is checked against the known
/// version, and a folder the player chose or accepted is remembered with a stamp of its files, so they are not read again next time.
/// </summary>
public static class GameChoice
{
    public const string Section = "Engine", Key = "Game", StampKey = "GameStamp";
    const string Inside = "ARCADE";

    public static GameFolder? Choose(string? named, bool chooseAgain, ISettings settings, IGameChooser ui, Func<GameFolder?>? nearby = null, string? settingsPath = null)
    {
        nearby ??= () => GameFolder.Find(null);
        if (!string.IsNullOrEmpty(named))
        {
            if (Resolve(named) is not { } folder) { ui.Tell($"There is no game in {named}."); return null; }
            return Accept(folder, settings, ui, settingsPath, out bool again) ?? (again ? Pick(settings, ui, settingsPath) : null);
        }
        if (!chooseAgain)
        {
            var before = Saved(settings) is { } saved ? Resolve(saved) ?? new GameFolder(saved) : nearby();
            if (before != null)
            {
                if (Accept(before, settings, ui, settingsPath, out bool again) is { } fine) return fine;
                if (!again) return null;
            }
        }
        return Pick(settings, ui, settingsPath);
    }

    /// <summary>The folder in the settings. An empty or blank line, or one that a damaged file has made into no path at all, counts as none.</summary>
    static string? Saved(ISettings settings) => settings.Read(Section, Key) is { } saved && !string.IsNullOrWhiteSpace(saved) && !saved.Contains('\0') ? saved : null;

    static GameFolder? Pick(ISettings settings, IGameChooser ui, string? settingsPath)
    {
        while (true)
        {
            if (ui.PickFolder() is not { } picked)
            {
                ui.Tell("No game folder was chosen, so the game cannot start.\n\nStart this program again to choose your ARCADE folder or your Arcade America CD.");
                return null;
            }
            if (Accept(Resolve(picked) ?? new GameFolder(picked), settings, ui, settingsPath, out bool again) is { } fine) return fine;
            if (!again) return null;
        }
    }

    /// <summary>Checks a folder; null and <paramref name="again"/> when the player wants to choose another.</summary>
    static GameFolder? Accept(GameFolder folder, ISettings settings, IGameChooser ui, string? settingsPath, out bool again)
    {
        again = false;
        if (settingsPath != null && folder.Contains(settingsPath))
        {
            again = ui.TryAgain($"The settings file ({settingsPath}) may not be inside the game's folder: that folder is never changed.");
            return null;
        }
        string? remembered = Saved(settings) is { } saved && Same(saved, folder.FullPath) ? settings.Read(Section, StampKey) : null;
        var check = GameVersion.Check(folder.FullPath, remembered, out string stamp);
        switch (check.State)
        {
            case GameState.Missing:
                again = ui.TryAgain($"{check.Message}\n\nFolder: {folder.FullPath}");
                return null;
            case GameState.Different:
                switch (ui.Different($"{check.Message}\n\nFolder: {folder.FullPath}"))
                {
                    case DifferentAnswer.ChooseAnother: again = true; return null;
                    case DifferentAnswer.Quit: return null;
                }
                break;
        }
        settings.Write(Section, Key, folder.FullPath);
        settings.Write(Section, StampKey, stamp);
        return folder;
    }

    /// <summary>The folder itself when it holds ARCADE.BIN, or its ARCADE folder (the CD, or the folder an ISO was unpacked into).</summary>
    public static GameFolder? Resolve(string path) =>
        new[] { path, Path.Combine(path, Inside) }.FirstOrDefault(d => File.Exists(Path.Combine(d, GameVersion.Files[0].Name))) is { } d ? new GameFolder(d) : null;

    static bool Same(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
}
