using System.Diagnostics;

namespace ArcadeAmerica.Hd;

/// <summary>Something that enlarges a folder of PNG files to twice their size. A test has its own.</summary>
public interface IEnlarger
{
    /// <param name="progress">Told how many files are done.</param>
    void Run(string from, string to, int files, Action<int> progress, CancellationToken stop);
}

/// <summary>The conversion cannot go on. The message is for the player.</summary>
public sealed class ConversionException(string message) : Exception(message);

/// <summary>
/// waifu2x-ncnn-vulkan, a free program by nihui (MIT licence) that the player gets separately: it is not part of this repository.
/// </summary>
public sealed class Waifu2x(string program) : IEnlarger
{
    public const string FileName = "waifu2x-ncnn-vulkan.exe", Source = "https://github.com/nihui/waifu2x-ncnn-vulkan";
    /// <summary>The first file takes longest: the graphics card's programs are built before it (7 s here, more on the first start).</summary>
    static readonly TimeSpan MostWithoutResult = TimeSpan.FromMinutes(4), MostAfterLast = TimeSpan.FromSeconds(6);

    public string Program => program;

    /// <summary>
    /// The place the player named (the program or its folder); otherwise a folder "waifu2x..." next to one of the given folders or further
    /// up, also inside a folder "art-tools" there.
    /// </summary>
    public static Waifu2x? Find(string? named, params string[] near)
    {
        if (!string.IsNullOrWhiteSpace(named)) return File.Exists(named) ? new Waifu2x(Path.GetFullPath(named)) : InFolder(named);
        foreach (string start in near)
            for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
                foreach (string place in new[] { d.FullName, Path.Combine(d.FullName, "art-tools") })
                    if (Folders(place, "waifu2x*").Select(InFolder).FirstOrDefault(w => w != null) is { } found) return found;
        return null;
    }

    static IEnumerable<string> Folders(string place, string pattern) =>
        Directory.Exists(place) ? Directory.EnumerateDirectories(place, pattern, new EnumerationOptions { IgnoreInaccessible = true }) : [];

    static Waifu2x? InFolder(string folder) =>
        Folders(folder, "*").Prepend(folder).Select(f => Path.Combine(f, FileName)).Where(File.Exists).Select(f => new Waifu2x(Path.GetFullPath(f))).FirstOrDefault();

    public void Run(string from, string to, int files, Action<int> progress, CancellationToken stop)
    {
        var start = new ProcessStartInfo(program) { WorkingDirectory = Path.GetDirectoryName(program)!, CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (string a in (string[])["-i", from, "-o", to, "-j", "2:2:4", .. Recipe.Arguments]) start.ArgumentList.Add(a);
        Process process;
        try { process = HelperProgram.Start(start); }
        catch (System.ComponentModel.Win32Exception e) { throw new ConversionException($"waifu2x could not be started: {e.Message}"); }
        using (process)
        {
            string lastLine = "";
            // It has to be read all the time, or the program waits for ever
            DataReceivedEventHandler read = (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data) && !e.Data.Contains('%') && !e.Data.StartsWith('[')) lastLine = e.Data; };
            process.ErrorDataReceived += read;
            process.OutputDataReceived += read;
            process.BeginErrorReadLine();
            process.BeginOutputReadLine();
            try
            {
                try { process.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                var sinceResult = Stopwatch.StartNew();
                for (int done = 0; !process.WaitForExit(200);)
                {
                    stop.ThrowIfCancellationRequested();
                    int now = Directory.EnumerateFiles(to).Count();
                    if (now != done) { done = now; progress(done); sinceResult.Restart(); }
                    // On some graphics cards (Intel UHD 770 here) it finishes its work and then never ends
                    if (done >= files && sinceResult.Elapsed > MostAfterLast) return;
                    if (sinceResult.Elapsed > MostWithoutResult) throw new ConversionException("waifu2x does not answer any more. Update the graphics driver, or start the conversion again: what is finished stays.");
                }
                progress(Directory.EnumerateFiles(to).Count());
                if (process.ExitCode != 0) throw new ConversionException($"waifu2x stopped with error {process.ExitCode}. {lastLine}".Trim());
            }
            finally { if (!process.HasExited) try { process.Kill(); process.WaitForExit(5000); } catch (InvalidOperationException) { } }
        }
    }
}
