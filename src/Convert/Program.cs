using System.Diagnostics;
using ArcadeAmerica.Hd;
using ArcadeAmerica.Platform;

// Makes the HD pictures from the player's own game files, also on another computer: the folder it fills can be copied.
// aaconvert [--game <ARCADE folder>] [--waifu2x <folder>] [--to <folder>] [all | <file.bin> ...]
// Without a file name: Alcatraz, the menu, the map and the intro. Ctrl+C stops; what is finished stays, and the next start goes on from there.
string[] usual = ["ARCALC.BIN", "ARCSETUP.BIN", "ARCADE.BIN", "ARCMAP.BIN"], known = ["--game", "--waifu2x", "--to"];
var options = new Dictionary<string, string>();
var names = new List<string>();
for (int i = 0; i < args.Length; i++)
{
    if (known.Contains(args[i]) && i + 1 < args.Length) options[args[i]] = args[++i];
    else if (args[i].StartsWith('-')) return Fail("aaconvert [--game <ARCADE folder>] [--waifu2x <folder>] [--to <folder>] [all | <file.bin> ...]");
    else names.Add(args[i]);
}
var game = GameFolder.Find(options.GetValueOrDefault("--game"));
if (game == null) return Fail("The original game was not found. Name its ARCADE folder with --game.");
var waifu2x = Waifu2x.Find(options.GetValueOrDefault("--waifu2x"), AppContext.BaseDirectory, game.FullPath, Environment.CurrentDirectory);
if (waifu2x == null) return Fail($"waifu2x was not found. It is a free program: get the Windows version from {Waifu2x.Source}/releases, unpack it, and name its folder with --waifu2x.");
string folder = Path.GetFullPath(options.GetValueOrDefault("--to") ?? HdFolder.Standard(SettingsFile.StandardPath));
if (game.Contains(folder)) return Fail("The HD pictures may not go into the original game's folder: that folder is never changed.");
if (names is ["all"]) names = [.. Directory.GetFiles(game.FullPath, "*.BIN").Select(f => Path.GetFileName(f)).Where(game.IsGameFile).OrderByDescending(n => usual.Contains(n, StringComparer.OrdinalIgnoreCase))];
if (names.Count == 0) names = [.. usual];

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
Console.WriteLine($"game: {game.FullPath}\nwaifu2x: {waifu2x.Program}\nHD pictures go to: {folder}");
var converter = new HdConverter(folder, waifu2x);
try
{
    foreach (string name in names)
    {
        var time = Stopwatch.StartNew();
        int first = -1, last = -1;
        converter.Convert(game.Open(name), p =>
        {
            if (first < 0) first = p.Done;
            if (p.Done == last) return;
            last = p.Done;
            string left = p.Done > first && p.Done < p.All ? $", about {Math.Ceiling(time.Elapsed.TotalMinutes / (p.Done - first) * (p.All - p.Done))} min left" : "";
            Console.Write($"\r{p.GameFile}: {p.Done} of {p.All} pictures{left}          ");
        }, stop.Token);
        Console.WriteLine($"\r{name}: complete, {last} pictures, {time.Elapsed.TotalSeconds:F0} s                         ");
    }
    return 0;
}
catch (OperationCanceledException) { return Fail("\nStopped. What is finished stays; start it again to go on."); }
catch (Exception e) when (e is ConversionException or IOException or InvalidDataException or AggregateException) { return Fail($"\n{e.GetBaseException().Message}"); }

static int Fail(string text) { Console.Error.WriteLine(text); return 1; }
