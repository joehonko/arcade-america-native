using System.Text;
using ArcadeAmerica.Engine;

namespace ArcadeAmerica.Platform;

/// <summary>
/// The engine's own settings file, in the form of the original's 7THLEVEL.INI: [section] lines, then key=value lines. It is never
/// inside the game's folder.
/// </summary>
public sealed class SettingsFile : ISettings
{
    readonly Dictionary<string, SortedDictionary<string, string>> _sections = new(StringComparer.OrdinalIgnoreCase);
    readonly object _lock = new();
    readonly bool _unread; // the file is there and could not be read: it is left as it is

    public string FullPath { get; }
    /// <summary>What went wrong with reading the file, or null.</summary>
    public string? Problem { get; }
    public Action<string> Log { get; init; } = Console.Error.WriteLine;

    public static string StandardPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ArcadeAmericaEngine", "settings.ini");

    public SettingsFile(string path)
    {
        FullPath = Path.GetFullPath(path);
        if (!File.Exists(FullPath)) return;
        string section = "";
        try
        {
            foreach (string raw in File.ReadLines(FullPath, Encoding.Latin1))
            {
                string line = Decoded(raw);
                if (line is ['[', .., ']']) section = line[1..^1];
                else if (line.IndexOf('=') is > 0 and var at) Section(section)[line[..at]] = line[(at + 1)..];
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _unread = true;
            Problem = $"the settings could not be read, and changes to them are not kept: {e.Message}";
        }
    }

    static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true), Written = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// The file is UTF-8, since a folder's name can have any letters. Lines written up to version 1.0.0, and those of the original's own file,
    /// have one byte for each letter; they are hardly ever UTF-8 by chance, and stay as they are.
    /// </summary>
    static string Decoded(string line)
    {
        if (line.All(char.IsAscii) || line.Any(c => c > 0xFF)) return line; // more than a byte: a mark at the file's start has told its encoding already
        try { return Strict.GetString(Encoding.Latin1.GetBytes(line)); }
        catch (DecoderFallbackException) { return line; }
    }

    SortedDictionary<string, string> Section(string name) =>
        _sections.TryGetValue(name, out var s) ? s : _sections[name] = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public string? Read(string section, string key)
    {
        lock (_lock) return _sections.TryGetValue(section, out var s) ? s.GetValueOrDefault(key) : null;
    }

    /// <summary>Writes the whole file at once and swaps it in, so that a crash never leaves half a file.</summary>
    public void Write(string section, string key, string value)
    {
        lock (_lock)
        {
            var s = Section(section);
            if (s.GetValueOrDefault(key) == value) return;
            s[key] = value;
            if (_unread) return;
            var text = new StringBuilder();
            foreach (var (name, values) in _sections)
            {
                text.Append($"[{name}]\r\n");
                foreach (var (k, v) in values) text.Append($"{k}={v}\r\n");
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FullPath)!);
                using (var stream = new FileStream(FullPath + ".new", FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(Written.GetBytes(text.ToString()));
                    stream.Flush(flushToDisk: true); // whole on the disk before the swap, also when the power fails (as SaveFolder does)
                }
                File.Move(FullPath + ".new", FullPath, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log($"settings could not be saved: {e.Message}"); }
        }
    }
}
