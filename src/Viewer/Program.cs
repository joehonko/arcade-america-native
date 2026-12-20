using ArcadeAmerica.Viewer;

// aaviewer [ARCADE folder] [--file ARCALC.BIN] [--sprite 2647] [--shot picture.png]
// --shot saves what the window shows after one second and closes it.
string? folder = null, file = null, shot = null; int sprite = -1;
for (int i = 0; i < args.Length; i++)
    switch (args[i])
    {
        case "--file": file = args[++i]; break;
        case "--sprite": sprite = int.Parse(args[++i]); break;
        case "--shot": shot = args[++i]; break;
        default: folder = args[i]; break;
    }
folder ??= FindGame();
if (folder == null || !File.Exists(Path.Combine(folder, "ARCADE.BIN")))
{
    Console.Error.WriteLine("The original game files were not found. Start the viewer with the path of your ARCADE folder.");
    return 1;
}
using var game = new ViewerGame(folder, file, sprite, shot);
game.Run();
return 0;

static string? FindGame()
{
    for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        if (File.Exists(Path.Combine(d.FullName, "ARCADE", "ARCADE.BIN"))) return Path.Combine(d.FullName, "ARCADE");
    return null;
}
