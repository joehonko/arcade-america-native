using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using ArcadeAmerica.Hd;
using ArcadeAmerica.Platform;
using ArcadeAmerica.Play;
using ArcadeAmerica.Shell;
using ArcadeAmerica.Vm;

// Plays the player's own copy of Arcade America.
// arcadeamerica [--game <ARCADE folder>] [--choose-game] [--settings <file>] [--fullscreen] [--start <file.bin>] [--original-settings <7THLEVEL.INI>]
// For checks: --trace <file> records the script variables, --shot <seconds> <file.png> saves a picture and closes, --input <file> takes the
// player's place (see Rehearsal). --make-captions writes the words of the speech next to the settings with Whisper, then ends.
string? Option(string name, int offset = 1) => Array.IndexOf(args, name) is >= 0 and var at && at + offset < args.Length ? args[at + offset] : null;

if (!OperatingSystem.IsWindows()) { Console.Error.WriteLine("This version runs on Windows only: it uses Windows' text and music functions."); return 1; }
const int PerMonitor = -4;
SetProcessDpiAwarenessContext(PerMonitor); // the window's pixels are the screen's: Windows does not enlarge the picture once more

var settings = new SettingsFile(Option("--settings") ?? SettingsFile.StandardPath);
if (settings.Problem != null) Show(char.ToUpper(settings.Problem[0]) + settings.Problem[1..]);
// M7: the folder named, the one chosen before, one near the program, or Windows' folder dialog; each checked against the known version
var folder = GameChoice.Choose(Option("--game"), args.Contains("--choose-game"), settings, new FolderPicker(), settingsPath: settings.FullPath);
if (folder == null) return 1;
if (settings.FullPath.StartsWith(folder.FullPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
{
    Show("The settings file may not be inside the original game's folder: that folder is never changed.");
    return 1;
}

string logFile = Path.ChangeExtension(settings.FullPath, ".log");
void Log(string text)
{
    lock (settings)
    {
        Console.Error.WriteLine(text);
        try { Directory.CreateDirectory(Path.GetDirectoryName(logFile)!); File.AppendAllText(logFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}{Environment.NewLine}"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

Log($"Arcade America engine {Version()}; the game in {folder.FullPath}");
using var text = new WindowsText(folder.Fonts);
using var music = new MidiMusic { Log = Log };
using var clips = new WaveMixer { Log = Log };
var sounds = new Sounds(clips, music);
TraceRecorder? trace = null;
PlayerShell? shell = null;
GameSession? game = null;
// captions (M6): the sound goes through a watch that notes which speech plays
var speech = new SpeechWatch(sounds, () => game?.FileName ?? "", () => Environment.TickCount64);
bool gaveUp = false;
GameFile OpenForGame(string name) => folder.Open(name, problem =>
{
    Log(problem.ReplaceLineEndings(" "));
    return !(gaveUp = !AskToTryAgain($"{problem}\n\nCancel ends the game. What you have not saved is lost then."));
});
Machine NewMachine()
{
    var m = new Machine(new MachineSettings(OpenForGame, speech, text, settings) { Seed = (uint)Environment.TickCount }) { Log = Log };
    m.Scripts.Unknown = UnknownOperations.Log;
    if (trace == null && Option("--trace") is { } traceFile) trace = new TraceRecorder(m, traceFile); // up to the first loading of a saved game
    return m;
}
var options = new EngineOptions(settings);
string hdFolder = Path.GetFullPath(options.HdFolder ?? HdFolder.Standard(settings.FullPath));
using var art = new HdArt(hdFolder, folder.Open, () => Waifu2x.Find(options.Waifu2x, AppContext.BaseDirectory, folder.FullPath), text,
    folder.Contains(hdFolder) ? "The folder for HD pictures may not be inside the original game's folder." : null, Log);
if (args.Contains("--fullscreen")) options.FullScreen = true;
sounds.Follow(options);
var bindings = new Bindings(options);
var input = new GameInput(bindings);
Action<bool> holdSounds = sounds.Hold;
game = new GameSession(NewMachine, OpenForGame, Option("--start") ?? Machine.FirstFile, input, on => { holdSounds(on); speech.Hold(on); });
shell = new PlayerShell(game, input, options, bindings, new SaveFolder(Path.Combine(Path.GetDirectoryName(settings.FullPath)!, "saves")),
    () => OriginalSaves.Import([.. folder.FindOriginalSettings(Option("--original-settings")).Select(f => new SettingsFile(f))], settings), art);
shell.UseTips(Tips.Load(AppContext.BaseDirectory, out var tipsProblem), tipsProblem);
string wordsPath = Path.Combine(Path.GetDirectoryName(settings.FullPath)!, Captioning.WordsFile);
WhisperCpp? FindWhisper() => WhisperCpp.Find(options.Whisper, AppContext.BaseDirectory, folder.FullPath);
var captionMaker = new CaptionMaker(folder.Open, [.. HdArt.Parts.Select(p => p.File)], wordsPath, FindWhisper);
shell.UseCaptions(new Captioning(speech, ClipLines.Read(Path.Combine(AppContext.BaseDirectory, Captioning.SpeakersFile)), wordsPath), captionMaker, () => FindWhisper() != null);
if (args.Contains("--make-captions")) // makes captions.txt next to the settings without opening the window, then ends
{
    captionMaker.Ended = Log;
    if (!captionMaker.Start()) { Log(captionMaker.Problem ?? "Captions are being made already."); return 1; }
    for (int last = -1; captionMaker.IsMaking; Thread.Sleep(1000))
        if (captionMaker.Done / 25 != last) { last = captionMaker.Done / 25; Log($"Captions: {captionMaker.Done} of {captionMaker.All} clips."); }
    return captionMaker.Problem == null ? 0 : 1;
}
(double, string)? shot = Option("--shot") is { } seconds && Option("--shot", 2) is { } file ? (double.Parse(seconds, CultureInfo.InvariantCulture), file) : null;
const double UsualDpi = 96;
using (var window = new GameWindow(game, shell, Cursors(), new Display(options, new PictureOptions(options, text), art), art, GetDpiForSystem() / UsualDpi) { Shot = shot, Log = Log })
{
    if (Option("--input") is { } commands) window.Rehearsal = new Rehearsal(commands) { Shell = shell, Shot = window.TakeShot, Resize = window.SetWindowSize, Quit = window.Exit, Measure = window.Measure, SetOption = options.Set, Playing = () => game.Moment?.IsPlaying == true };
    window.Run();
}
captionMaker.Stop();
game.Stop();
trace?.Dispose();
if (game.Error is not { } error) return 0;
Log(error.ToString());
if (gaveUp) return 1; // the player knows already
Show($"The game stopped because of an error:\n{error.Message}\n\nDetails are in {logFile}");
return 1;

// The game's own mouse cursors. Without the program file Windows' arrow does for all of them.
IReadOnlyDictionary<int, MouseCursorPicture> Cursors()
{
    try { return folder.ReadCursors(); }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
    {
        Log($"The mouse cursors could not be read: {e.Message}");
        return new Dictionary<int, MouseCursorPicture>();
    }
}

static string Version() => typeof(FolderPicker).Assembly.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
static void Show(string text) => MessageBoxW(0, text, "Arcade America", 0x30);
static bool AskToTryAgain(string text)
{
    const int RetryCancel = 5, Warning = 0x30, InFront = 0x50000, Retry = 4; // in front of the game's window, also in full screen: this runs on the game's thread
    return MessageBoxW(0, text, "Arcade America", RetryCancel | Warning | InFront) == Retry;
}
[DllImport("user32")] static extern bool SetProcessDpiAwarenessContext(nint context);
[DllImport("user32")] static extern int GetDpiForSystem();
[DllImport("user32", CharSet = CharSet.Unicode)] static extern int MessageBoxW(nint owner, string text, string title, int kind);
