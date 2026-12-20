using ArcadeAmerica.Engine;

namespace ArcadeAmerica.Shell;

/// <summary>
/// Takes over the saved games of the original. It keeps 20 of them in 7THLEVEL.INI as a name and 19 characters, and the game's own list
/// "Restore saved game" reads ours from the engine's settings in the same form (scripts 528, 529; ROADMAP.md, M4). So copying the two
/// lines is all. The original's file is only read, and no save of the engine is replaced.
/// </summary>
public static class OriginalSaves
{
    const string Section = "Arcade America", EmptyName = "Empty Game Slot";
    const int Places = 20, InfoLength = 19, Zero = 35, HighestPlace = 11; // each character is a number plus 35; place 0 is saved as 36

    static (string Name, string Info)? Read(ISettings settings, int place)
    {
        if (settings.Read(Section, $"SaveGame{place}Name") is not { Length: > 0 } name || name == EmptyName) return null;
        if (settings.Read(Section, $"SaveGame{place}Info") is not { } info) return null;
        string plain = TextFormat.Unescape(info);
        return plain.Length == InfoLength && plain.All(c => c is >= (char)Zero and < (char)(Zero + 64)) && plain[0] - Zero <= 2 && plain[7] - Zero - 1 <= HighestPlace ? (name, info) : null;
    }

    /// <summary>Returns what to tell the player.</summary>
    public static string Import(IReadOnlyList<ISettings> originals, ISettings ours)
    {
        if (originals.Count == 0) return "No settings file of the original (7THLEVEL.INI) was found.";
        var known = new List<(string, string)>();
        var free = new Queue<int>();
        for (int i = 1; i <= Places; i++) if (Read(ours, i) is { } s) known.Add(s); else free.Enqueue(i);
        int copied = 0, left = 0, there = 0;
        foreach (var original in originals)
            for (int i = 1; i <= Places; i++)
            {
                if (Read(original, i) is not { } save) continue;
                if (known.Contains(save)) { there++; continue; }
                if (!free.TryDequeue(out int place)) { left++; continue; }
                ours.Write(Section, $"SaveGame{place}Name", save.Name);
                ours.Write(Section, $"SaveGame{place}Info", save.Info);
                known.Add(save);
                copied++;
            }
        return left > 0 ? $"{copied} copied. There is no room for {left} more: all {Places} places of the game's list are in use."
            : copied > 0 ? $"{copied} copied. You find them in the game's menu under \"Restore saved game\"."
            : there > 0 ? "All of them have been copied before." : "The original has no saved games.";
    }
}
