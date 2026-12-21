using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Shell;

/// <summary>
/// A plain list of lines by clip, "ARCALC 2526: text", one per line; # begins a remark. Used twice (M6): for our own names of who speaks
/// (<c>speakers.txt</c>, next to the program, may be committed: it holds no words of the game), and for the player's own words of speech
/// (<c>captions.txt</c> next to the settings, made on their computer with a speech-to-text program and never committed). "ARCALC *" is
/// the line for every clip of that file without one of its own. "ARCADE 12@8.5: text" is a line that shows from 8.5 seconds into the clip, for
/// long scenes.
/// </summary>
public sealed class ClipLines
{
    readonly ConcurrentDictionary<(string File, int Clip), string> _lines = new();
    readonly ConcurrentDictionary<string, string> _anyOf = new();
    readonly ConcurrentDictionary<(string File, int Clip), (int From, string Text)[]> _timed = new();

    public int Count => _lines.Keys.Union(_timed.Keys).Count();

    public static ClipLines Read(string path)
    {
        var lines = new ClipLines();
        if (!File.Exists(path)) return lines;
        foreach (var raw in File.ReadAllLines(path))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            int colon = line.IndexOf(':'), space = line.IndexOf(' ');
            if (colon < 0 || space < 0 || space > colon) continue; // not ours: left alone
            string file = Key(line[..space]), clip = line[(space + 1)..colon].Trim(), text = line[(colon + 1)..].Trim();
            int at = clip.IndexOf('@');
            if (clip == "*") { if (text.Length > 0) lines._anyOf[file] = text; }
            else if (at > 0 && int.TryParse(clip[..at], NumberStyles.None, CultureInfo.InvariantCulture, out int c)
                && double.TryParse(clip[(at + 1)..], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double seconds))
                lines._timed.AddOrUpdate((file, c), [((int)Math.Round(seconds * 1000), text)], (_, old) => [.. old.Append(((int)Math.Round(seconds * 1000), text)).OrderBy(t => t.Item1)]);
            else if (int.TryParse(clip, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) lines._lines[(file, n)] = text;
        }
        return lines;
    }

    static string Key(string file) => file.Trim().Replace(".BIN", "", StringComparison.OrdinalIgnoreCase).ToUpperInvariant();

    /// <summary>The line for a clip; empty when the player wants the speaker's name alone; null when there is none.</summary>
    public string? Of(string file, int clip) => Of(file, clip, 0);

    /// <summary>The line for a moment of a clip, in milliseconds from its start: the last timed line begun by then, else the clip's line.</summary>
    public string? Of(string file, int clip, double at)
    {
        if (_timed.TryGetValue((Key(file), clip), out var timed))
        {
            var begun = timed.LastOrDefault(t => t.From <= at);
            if (begun.Text != null) return begun.Text;
            if (!_lines.ContainsKey((Key(file), clip))) return null; // before the first line: nothing said yet
        }
        return _lines.TryGetValue((Key(file), clip), out var text) ? text : _anyOf.GetValueOrDefault(Key(file));
    }

    public bool Has(string file, int clip) => _lines.ContainsKey((Key(file), clip)) || _timed.ContainsKey((Key(file), clip));

    public void Set(string file, int clip, string text) => _lines[(Key(file), clip)] = text;

    /// <summary>Adds a line at the end of the file, so that the player's own changes to the others stay as they are.</summary>
    public static void Append(string path, string file, int clip, string text)
    {
        bool fresh = !File.Exists(path);
        using var writer = new StreamWriter(path, append: true);
        if (fresh)
        {
            writer.WriteLine("# The words of the game's speech, made on this computer with a speech-to-text program (Engine options, Sound, Captions).");
            writer.WriteLine("# One line per clip: file, clip number, a colon, the words. Correct anything it heard wrong; an empty line after the colon shows the name alone.");
            writer.WriteLine("# \"FILE 12@8.5:\" is a line that shows from 8.5 seconds into a long clip. A line that only describes a sound, as [music], or is all between ♪ marks shows nothing.");
        }
        writer.WriteLine($"{Key(file)} {clip}: {text.ReplaceLineEndings(" ").Trim()}");
    }

    /// <summary>Adds the parts of a long clip, each with the second it begins at; one part is a plain line.</summary>
    public static void Append(string path, string file, int clip, IReadOnlyList<Said> parts)
    {
        if (parts.Count <= 1) { Append(path, file, clip, parts.Count == 0 ? "" : parts[0].Text); return; }
        Append(path, file, clip, parts[0].Text);
        using var writer = new StreamWriter(path, append: true);
        foreach (var part in parts.Skip(1))
            writer.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{Key(file)} {clip}@{part.Seconds:0.0}: {part.Text.ReplaceLineEndings(" ").Trim()}"));
    }

    /// <summary>Words, and not only a description of a sound such as "[door opens]" or "(music)", which speech-to-text writes for effects, nor
    /// singing between ♪ marks, which it mostly gets wrong in the game's jingles.</summary>
    public static bool HasWords(string? text) =>
        text != null && System.Text.RegularExpressions.Regex.Replace(text, @"\[[^\]]*\]|\([^)]*\)|\*[^*]*\*|♪[^♪]*(♪|$)", "").Any(char.IsLetter);
}

/// <summary>What is said now, for the captions: the file and clip, since and until when (milliseconds of the program's clock), and whether
/// the engine counts it as speech (<see cref="SoundClip.IsSpeech"/>) or it is a longer clip that may hold talk, such as a scene.</summary>
public sealed record Spoken(string File, int Clip, long Until, long Since = 0, bool IsSpeech = true);

/// <summary>A part of what a clip says, from a second of it on.</summary>
public sealed record Said(double Seconds, string Text);

/// <summary>
/// Passes everything on to the real sound and notes which speech plays (M6, captions), and which longer clips that may hold talk, as the
/// scenes of the opening and the ending, which are one recording of talk and music. The game's scripts know nothing of it.
/// </summary>
public sealed class SpeechWatch(IAudioOutput inner, Func<string> file, Func<long> clock) : IAudioOutput
{
    /// <summary>Clips this long or longer may hold talk though the engine does not count them as speech (Hypothesis: scenes, M6).</summary>
    public const double LongClip = 2000;
    volatile Spoken[] _playing = [];

    /// <summary>A clip whose words may be captioned: speech, or a long clip.</summary>
    public static bool MayHoldWords(SoundClip clip) => clip.IsSpeech || clip.Milliseconds >= LongClip;

    /// <summary>The newest speech playing now, if any.</summary>
    public Spoken? Now => Playing.LastOrDefault(s => s.IsSpeech);

    /// <summary>Everything playing now that may hold words, oldest first.</summary>
    public IReadOnlyList<Spoken> Playing { get { long now = clock(); return [.. _playing.Where(s => now < s.Until)]; } }

    public void PlaySound(int id, SoundClip clip, int repeats, int fadeOut, double from = 0)
    {
        inner.PlaySound(id, clip, repeats, fadeOut, from);
        if (!MayHoldWords(clip)) return;
        long now = clock();
        var spoken = new Spoken(file(), id, now + (long)Math.Max(1500, clip.Milliseconds - from + 400), now - (long)from, clip.IsSpeech);
        _playing = [.. _playing.Where(s => s.Clip != id && now < s.Until), spoken];
    }

    public void StopSound(int id)
    {
        inner.StopSound(id);
        if (_playing.Any(s => s.Clip == id)) _playing = [.. _playing.Where(s => s.Clip != id)];
    }

    public void PlayMusic(MusicTrack track, int repeats, double from = 0) => inner.PlayMusic(track, repeats, from);
    public void StopMusic() => inner.StopMusic();
    public void Pause(bool on) => inner.Pause(on);
    public void SetVolume(int sound, int music) => inner.SetVolume(sound, music);
}

/// <summary>Turns speech into words. The words stay on the player's computer.</summary>
public interface ITranscriber
{
    /// <summary>The words of a clip of 16-bit mono sound, or null when nothing could be made of it.</summary>
    string? Transcribe(short[] samples, int rate);

    /// <summary>The words in parts, each with the second it begins at; by default one part.</summary>
    IReadOnlyList<Said> Parts(short[] samples, int rate) => Transcribe(samples, rate) is { Length: > 0 } text ? [new Said(0, text)] : [];
}

/// <summary>
/// whisper.cpp (https://github.com/ggml-org/whisper.cpp), a speech-to-text program the player may put next to the engine, as waifu2x for HD
/// art: a folder "whisper..." with whisper-cli.exe and a model file ggml-*.bin. Not in this repository; the engine works without it.
/// </summary>
public sealed class WhisperCpp(string program, string model) : ITranscriber
{
    public const string FileName = "whisper-cli.exe", Source = "https://github.com/ggml-org/whisper.cpp";
    const int Rate = 16000;
    static readonly TimeSpan Most = TimeSpan.FromMinutes(2);

    public string Program => program;
    public string Model => model;

    /// <summary>The folder the player named; otherwise a folder "whisper..." next to one of the given folders or further up, also in "art-tools".</summary>
    public static WhisperCpp? Find(string? named, params string[] near)
    {
        if (!string.IsNullOrWhiteSpace(named)) return InFolder(File.Exists(named) ? Path.GetDirectoryName(Path.GetFullPath(named))! : named);
        foreach (string start in near)
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                foreach (var place in new[] { dir.FullName, Path.Combine(dir.FullName, "art-tools") })
                {
                    if (!Directory.Exists(place)) continue;
                    foreach (var folder in Directory.EnumerateDirectories(place, "whisper*"))
                        if (InFolder(folder) is { } found) return found;
                }
        return null;
    }

    static WhisperCpp? InFolder(string folder)
    {
        if (!Directory.Exists(folder)) return null;
        string? program = Directory.EnumerateFiles(folder, FileName, SearchOption.AllDirectories).FirstOrDefault();
        string? model = Directory.EnumerateFiles(folder, "ggml-*.bin", SearchOption.AllDirectories).OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
        return program != null && model != null ? new WhisperCpp(program, model) : null;
    }

    /// <summary>Clips at least this long are captioned in timed parts.</summary>
    const double PartsFrom = 8;

    public string? Transcribe(short[] samples, int rate) => Parts(samples, rate) is { Count: > 0 } parts ? string.Join(" ", parts.Select(p => p.Text)) : null;

    public IReadOnlyList<Said> Parts(short[] samples, int rate)
    {
        var parts = Run(samples, rate);
        if (parts.Count <= 1 || samples.Length < PartsFrom * rate) return parts.Count == 0 ? [] : [new Said(0, string.Join(" ", parts.Select(p => p.Text)))];
        return parts;
    }

    List<Said> Run(short[] samples, int rate)
    {
        string folder = Directory.CreateTempSubdirectory("aa-speech").FullName;
        try
        {
            string wave = Path.Combine(folder, "clip.wav"), output = Path.Combine(folder, "clip");
            WriteWave(wave, Resample(samples, rate, Rate), Rate);
            var start = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in new[] { "-m", model, "-f", wave, "-ocsv", "-of", output, "-l", "en" }) start.ArgumentList.Add(a);
            using var process = Process.Start(start)!;
            process.OutputDataReceived += (_, _) => { };
            process.ErrorDataReceived += (_, _) => { };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            if (!process.WaitForExit(Most)) { process.Kill(entireProcessTree: true); return []; }
            return File.Exists(output + ".csv") ? ReadCsv(File.ReadAllLines(output + ".csv")) : [];
        }
        finally { try { Directory.Delete(folder, recursive: true); } catch (IOException) { } }
    }

    /// <summary>whisper.cpp's csv: a heading, then start and end in milliseconds and the words in quotes.</summary>
    public static List<Said> ReadCsv(IEnumerable<string> lines)
    {
        var parts = new List<Said>();
        foreach (string line in lines.Skip(1))
        {
            int a = line.IndexOf(','), b = a < 0 ? -1 : line.IndexOf(',', a + 1);
            if (b < 0 || !long.TryParse(line[..a], NumberStyles.None, CultureInfo.InvariantCulture, out long from)) continue;
            string text = line[(b + 1)..].Trim();
            if (text.Length >= 2 && text[0] == '"' && text[^1] == '"') text = text[1..^1].Replace("\"\"", "\"");
            text = text.Trim();
            if (text.Length > 0) parts.Add(new Said(from / 1000.0, text));
        }
        return parts;
    }

    /// <summary>Straight lines between the samples: enough for speech.</summary>
    public static short[] Resample(short[] samples, int from, int to)
    {
        if (from == to) return samples;
        var result = new short[(int)((long)samples.Length * to / from)];
        for (int i = 0; i < result.Length; i++)
        {
            double at = (double)i * from / to;
            int a = (int)at, b = Math.Min(a + 1, samples.Length - 1);
            result[i] = (short)Math.Round(samples[a] + (samples[b] - samples[a]) * (at - a));
        }
        return result;
    }

    static void WriteWave(string path, short[] samples, int rate)
    {
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8); w.Write(36 + samples.Length * 2); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(samples.Length * 2);
        foreach (var s in samples) w.Write(s);
    }
}

/// <summary>
/// Makes the words of every clip of the game that may hold talk (speech, and long clips such as scenes) with a transcriber, in a thread of its own, and adds each to the captions file at once,
/// so that stopping loses nothing. Clips that already have a line are left alone, also ones the player corrected.
/// </summary>
public sealed class CaptionMaker(Func<string, GameFile> open, IReadOnlyList<string> files, string captionsPath, Func<ITranscriber?> transcriber)
{
    Thread? _thread;
    volatile bool _stop;

    public int Done { get; private set; }
    public int All { get; private set; }
    public bool IsMaking => _thread is { IsAlive: true };
    /// <summary>Below normal in the game, so that making captions does not take time from the play.</summary>
    public ThreadPriority Priority { get; init; } = ThreadPriority.BelowNormal;
    public string? Problem { get; private set; }
    /// <summary>Called on the maker's thread when it ends, with what to tell the player.</summary>
    public Action<string>? Ended { get; set; }

    /// <summary>Every clip of the given files that may hold talk.</summary>
    public static IEnumerable<(string File, int Clip)> ClipsOf(Func<string, GameFile> open, IEnumerable<string> files)
    {
        foreach (string name in files)
        {
            GameFile file;
            try { file = open(name); } catch (FileNotFoundException) { continue; }
            foreach (var r in file.Resources.Where(r => r.Type == ResourceType.Sound))
                if (SpeechWatch.MayHoldWords(file.ReadSound(r.Id))) yield return (name, r.Id);
        }
    }

    public bool Start()
    {
        if (IsMaking) return false;
        var t = transcriber();
        if (t == null) { Problem = "Whisper was not found."; return false; }
        (_stop, Problem, Done, All) = (false, null, 0, 0);
        _thread = new Thread(() => Make(t)) { IsBackground = true, Name = "captions", Priority = Priority };
        _thread.Start();
        return true;
    }

    public void Stop() { _stop = true; _thread?.Join(); }

    void Make(ITranscriber t)
    {
        try
        {
            var have = ClipLines.Read(captionsPath);
            var clips = ClipsOf(open, files).ToList();
            All = clips.Count;
            Done = clips.Count(c => have.Has(c.File, c.Clip));
            foreach (var (name, clip) in clips)
            {
                if (_stop) break;
                if (have.Has(name, clip)) continue;
                var sound = open(name).ReadSound(clip);
                ClipLines.Append(captionsPath, name, clip, t.Parts(sound.Decode(), sound.SampleRate));
                Done++;
            }
            Ended?.Invoke(_stop ? "Making captions stopped; it goes on where it stopped next time." : $"Captions are made: {Done} clips.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Problem = e.Message;
            Ended?.Invoke("Making captions stopped: " + e.Message);
        }
    }
}

/// <summary>
/// The captions the player sees (M6): who speaks, in our own words (speakers.txt), and after the name the words, if the player has a line
/// for the clip in captions.txt. That file is read again when it changes, so corrections show at once. A long clip that is not speech, such
/// as a scene, shows only when it has words; so does speech whose line only describes a sound, unless we name who it is.
/// </summary>
public sealed class Captioning(SpeechWatch watch, ClipLines speakers, string wordsPath)
{
    public const string SpeakersFile = "speakers.txt", WordsFile = "captions.txt";
    const long LookEvery = 2000;
    ClipLines _words = ClipLines.Read(wordsPath);
    DateTime _wordsOf = File.Exists(wordsPath) ? File.GetLastWriteTimeUtc(wordsPath) : default;
    long _lookedAt;

    public string WordsPath => wordsPath;
    /// <summary>How many clips have a line of words.</summary>
    public int WithWords { get { Fresh(Environment.TickCount64); return _words.Count; } }

    /// <summary>The caption for what is said now, or null.</summary>
    public string? Now(long now)
    {
        var playing = watch.Playing;
        if (playing.Count == 0) return null;
        Fresh(now);
        for (int i = playing.Count - 1; i >= 0; i--)
        {
            var spoken = playing[i];
            string? who = speakers.Of(spoken.File, spoken.Clip), words = _words.Of(spoken.File, spoken.Clip, now - spoken.Since);
            if (ClipLines.HasWords(words)) return Line(who, words);
            if (spoken.IsSpeech && (who != null || string.IsNullOrEmpty(words))) return Line(who, words);
        }
        return null;
    }

    public static string Line(string? speaker, string? words) => (speaker ?? "Someone speaks", words) switch
    {
        (var who, null or "") => $"[{who}]",
        (var who, var said) => $"{who}: {said}",
    };

    void Fresh(long now)
    {
        if (now - _lookedAt < LookEvery) return;
        _lookedAt = now;
        var at = File.Exists(wordsPath) ? File.GetLastWriteTimeUtc(wordsPath) : default;
        if (at != _wordsOf) (_words, _wordsOf) = (ClipLines.Read(wordsPath), at);
    }
}
