using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ArcadeAmerica.Platform;

namespace ArcadeAmerica.Release;

/// <summary>
/// The release check (M7): opens a built zip and names every reason it may not be given to anyone. Nothing of the game (art, sound, text,
/// scripts, captions, HD pictures, saves, the original's files), no tool the player fetches (waifu2x, Whisper), no secret and nothing of
/// this computer (the user's name, home folder, e-mail, the repository's place) may be inside. Only the files on the list may be there.
/// </summary>
public static partial class ReleaseCheck
{
    /// <summary>The whole list of what a release holds, inside one top folder.</summary>
    // SDL2.dll and openal.dll (MonoGame's window, input and sound) stay beside the program, so a player can replace them (OpenAL Soft is LGPL).
    public static readonly string[] Allowed = ["arcadeamerica.exe", "SDL2.dll", "openal.dll", "README.txt", "CHANGELOG.txt", "THIRD-PARTY-NOTICES.txt", "LICENSE.txt", "tips.txt", "speakers.txt"];
    static readonly string[] Needed = ["arcadeamerica.exe", "README.txt", "LICENSE.txt"];

    /// <summary>Kinds of file that hold the game or what is made from it, or the original's settings (see .gitignore).</summary>
    static readonly string[] GameKinds =
        [".bin", ".dll", ".drv", ".ttf", ".fot", ".ini", ".bmp", ".png", ".jpg", ".gif", ".ico", ".wav", ".mid", ".midi", ".hdpack", ".aasave", ".csv", ".srt", ".asm", ".iso", ".cue", ".lnk", ".inf"];
    /// <summary>Names (whole, or the start of a folder's name) of things made on the player's computer or fetched by the player.</summary>
    static readonly string[] MadeHereFolders = ["saves", "waifu2x", "whisper", "ggml", "models", "hd", "arcade", "art-tools", "otvdm", "testresults"];
    static readonly string[] MadeHereFiles = ["captions", "settings", "7thlevel", "ggml", "whisper", "waifu2x"];

    /// <summary>The start of each of the game's .BIN files ("7LB", then 1, 2).</summary>
    static readonly byte[] GameFileStart = [(byte)'7', (byte)'L', (byte)'B', 1, 2];
    static readonly (string What, byte[] Start)[] MediaStarts =
    [
        ("a sound (RIFF)", "RIFF"u8.ToArray()), ("a picture (PNG)", [0x89, (byte)'P', (byte)'N', (byte)'G']), ("music (MIDI)", "MThd"u8.ToArray()),
    ];

    [GeneratedRegex(@"ghp_[A-Za-z0-9]{36}|gho_[A-Za-z0-9]{36}|github_pat_[A-Za-z0-9_]{40,}|sk-ant-[A-Za-z0-9_\-]{20,}|sk-[A-Za-z0-9]{40,}|AKIA[0-9A-Z]{16}|xox[abp]-[A-Za-z0-9\-]{20,}|-----BEGIN [A-Z ]*PRIVATE KEY-----\s*[A-Za-z0-9+/=]{40}")]
    private static partial Regex Secret();
    [GeneratedRegex(@"(?i)password\s*[=:]\s*\S{4,}")]
    private static partial Regex PasswordLine();

    /// <param name="personal">Words of this computer that may not appear (user name, home folder, e-mail, the repository's place).</param>
    /// <param name="gameFolder">The player's game, when here: no file may equal one of its files.</param>
    public static List<string> Check(string zip, IReadOnlyCollection<string> personal, string? gameFolder)
    {
        var problems = new List<string>();
        var gameHashes = GameHashes(gameFolder);
        using var archive = ZipFile.OpenRead(zip);
        var tops = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            string[] parts = entry.FullName.Split('/', '\\', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;
            tops.Add(parts[0]);
            string name = parts[^1], where = entry.FullName;
            bool folder = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\');
            foreach (string part in parts.Skip(1).SkipLast(folder ? 0 : 1))
                if (MadeHereFolders.Any(m => part.StartsWith(m, StringComparison.OrdinalIgnoreCase)))
                    problems.Add($"{where}: a folder like those of the game or the player's own files ({part})");
            if (folder) continue;
            if (parts.Length != 2) { problems.Add($"{where}: everything belongs directly in the one top folder"); }
            string kind = Path.GetExtension(name).ToLowerInvariant();
            if (GameKinds.Contains(kind) && !Allowed.Contains(name, StringComparer.OrdinalIgnoreCase)) problems.Add($"{where}: a kind of file that holds the game or what is made from it ({kind})");
            if (MadeHereFiles.Any(m => Path.GetFileNameWithoutExtension(name).StartsWith(m, StringComparison.OrdinalIgnoreCase))) problems.Add($"{where}: a file made on the player's computer ({name})");
            if (!Allowed.Contains(name, StringComparer.OrdinalIgnoreCase)) problems.Add($"{where}: not on the list of what a release holds");
            else found.Add(name);
            byte[] data = Read(entry);
            string hash = Convert.ToHexStringLower(SHA256.HashData(data));
            if (GameVersion.Files.FirstOrDefault(k => k.Size == data.Length && k.Sha256 == hash) is { } known) problems.Add($"{where}: the game's own {known.Name}");
            if (gameHashes.TryGetValue(hash, out string? same)) problems.Add($"{where}: the same as {same} in the game's folder");
            if (data.AsSpan().IndexOf(GameFileStart) >= 0) problems.Add($"{where}: holds the start of one of the game's .BIN files");
            if (kind == ".txt")
            {
                if (data.Contains((byte)0)) problems.Add($"{where}: not plain text");
                foreach (var (what, start) in MediaStarts)
                    if (data.AsSpan().IndexOf(start) >= 0) problems.Add($"{where}: holds {what}");
            }
            string latin = Encoding.Latin1.GetString(data), wide = Encoding.Unicode.GetString(data), wideOdd = data.Length > 1 ? Encoding.Unicode.GetString(data, 1, data.Length - 1) : "";
            foreach (string text in new[] { latin, wide, wideOdd })
            {
                if (Secret().Match(text) is { Success: true } s) problems.Add($"{where}: holds what looks like a secret key ({s.Value[..Math.Min(8, s.Value.Length)]}…)");
                if (kind == ".txt" && PasswordLine().IsMatch(text)) problems.Add($"{where}: holds a password");
                foreach (string word in personal.Where(p => p.Length >= 3))
                    if (text.Contains(word, StringComparison.OrdinalIgnoreCase)) problems.Add($"{where}: holds a word of this computer ({Hide(word)})");
            }
        }
        if (tops.Count != 1) problems.Add($"the zip should hold one top folder, not {tops.Count}");
        foreach (string need in Needed.Where(n => !found.Contains(n))) problems.Add($"{need} is missing");
        return [.. problems.Distinct()];
    }

    /// <summary>The words of this computer that may not be in a release.</summary>
    public static List<string> PersonalWords(string repository, string? email)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var words = new List<string> { home, home.Replace('\\', '/'), Path.GetFullPath(repository).TrimEnd('\\', '/'), Path.GetFullPath(repository).TrimEnd('\\', '/').Replace('\\', '/') };
        if (Environment.UserName is { Length: >= 3 } user) words.Add(user);
        if (!string.IsNullOrWhiteSpace(email)) words.Add(email.Trim());
        return [.. words.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Only the first and last letters, so the report itself does not repeat the word.</summary>
    static string Hide(string word) => word.Length <= 4 ? new string('*', word.Length) : $"{word[0]}{new string('*', word.Length - 2)}{word[^1]}";

    static byte[] Read(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    static Dictionary<string, string> GameHashes(string? folder)
    {
        var hashes = new Dictionary<string, string>();
        if (folder == null || !Directory.Exists(folder)) return hashes;
        foreach (string file in Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
        {
            using var stream = File.OpenRead(file);
            hashes.TryAdd(Convert.ToHexStringLower(SHA256.HashData(stream)), Path.GetRelativePath(folder, file));
        }
        return hashes;
    }
}
