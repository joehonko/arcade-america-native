using ArcadeAmerica.Engine;
using ArcadeAmerica.Platform;

namespace ArcadeAmerica.Probe;

/// <summary>
/// Compares a film of the original (pictures named name-milliseconds.png) with the running engine. The two never agree to the
/// millisecond, so for each picture this looks for the engine's moment that fits best, near the moment of the picture before.
/// aaprobe follow film-folder ARCADE-folder outdir file.bin lastMs [activateMs]
/// activateMs: when the original was told that it is the active program (the probe's "activate"). Its scripts skip a scene then.
/// </summary>
static class FilmCompare
{
    const int W = ReferenceComposer.Width, H = ReferenceComposer.Height, Every = 20, Coarse = 5, Ahead = 6000;

    public static int Run(string film, string folder, string outDir, string file, int lastMs, int activateMs)
    {
        Directory.CreateDirectory(outDir);
        var small = new List<int[]>();
        Play(folder, file, lastMs, activateMs, (_, rgb) => small.Add(Shrink(rgb)));
        var pictures = Directory.GetFiles(film, "*-*.png").Order().Select(p => (Path: p, Time: int.Parse(Path.GetFileNameWithoutExtension(p).Split('-')[^1]))).ToList();
        var found = new List<(string Path, int Time, int Engine)>();
        int last = 0, lastTime = 0;
        foreach (var (path, time) in pictures)
        {
            var original = Shrink(PictureCompare.Load(path));
            if (original.Distinct().Count() < 3) continue; // dark: fits anywhere
            // Never back in time, and at most a little further than the original has moved on
            int from = last, to = Math.Min(small.Count - 1, last + (time - lastTime + Ahead) / Every);
            int expected = last + (time - lastTime) / Every;
            int best = Enumerable.Range(from, to - from + 1).MinBy(i => Different(original, small[i]) * 100 + Math.Abs(i - expected));
            (last, lastTime) = (best, time);
            found.Add((path, time, best));
        }
        // The second run compares whole pictures
        var byFrame = found.ToLookup(f => f.Engine);
        var results = new List<(int Time, int Engine, double Same)>();
        Play(folder, file, lastMs, activateMs, (index, rgb) =>
        {
            foreach (var (path, time, _) in byFrame[index])
            {
                var original = PictureCompare.Load(path);
                int same = 0;
                for (int i = 0; i < W * H; i++) if (original.AsSpan(3 * i, 3).SequenceEqual(rgb.AsSpan(3 * i, 3))) same++;
                results.Add((time, index * Every, 100.0 * same / (W * H)));
                if (same < 0.99 * W * H) PictureCompare.Save(rgb, Path.Combine(outDir, Path.GetFileName(path)));
            }
        });
        foreach (var (time, engine, same) in results.OrderBy(r => r.Time)) Console.WriteLine($"{time,7} ms  engine {engine,7} ms  difference {engine - time,6}  identical {same:F2} %");
        Console.WriteLine($"{results.Count} pictures: {results.Count(r => r.Same == 100)} identical, {results.Count(r => r.Same >= 99)} at least 99 %, {results.Count(r => r.Same < 95)} below 95 %");
        return 0;
    }

    static void Play(string folder, string file, int lastMs, int activateMs, Action<int, byte[]> frame)
    {
        var game = GameFolder.Find(folder) ?? throw new DirectoryNotFoundException(folder);
        using var text = new WindowsText(game.Fonts);
        var silent = new NoOutput();
        var m = new Machine(new MachineSettings(game.Open, silent, text, silent));
        uint start = m.Now;
        // Fades hold the machine, so pictures are taken from its clock
        m.AfterMillisecond = () =>
        {
            uint t = m.Now - start - 1;
            if (t % Every != 0 || t > lastMs) return;
            var view = m.View();
            frame((int)t / Every, ReferenceComposer.ToRgb(ReferenceComposer.Compose(view), view.Palette));
        };
        m.Start(file);
        while (m.Now - start <= lastMs && !m.HasEnded)
        {
            if (activateMs >= 0 && m.Now - start >= activateMs) { m.Send(new InputEvent(InputKind.Focus, 1)); activateMs = -1; }
            m.RunMillisecond();
        }
    }

    static int[] Shrink(byte[] rgb)
    {
        var s = new int[W / Coarse * (H / Coarse)];
        for (int y = 0, i = 0; y < H; y += Coarse)
            for (int x = 0; x < W; x += Coarse, i++) { int at = 3 * (y * W + x); s[i] = rgb[at] << 16 | rgb[at + 1] << 8 | rgb[at + 2]; }
        return s;
    }

    static int Different(int[] a, int[] b)
    {
        int n = 0;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) n++;
        return n;
    }
}
