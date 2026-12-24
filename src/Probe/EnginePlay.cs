using System.Drawing;
using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using ArcadeAmerica.Hd;
using ArcadeAmerica.Platform;
using ArcadeAmerica.Shell;
using ArcadeAmerica.Vm;

namespace ArcadeAmerica.Probe;

/// <summary>
/// Runs the engine without a window and takes the same commands as a run of the original, so that one command file makes both series
/// of pictures. "wait" means milliseconds of the engine's clock, so this takes a fraction of the time.
/// aaprobe play ARCADE-folder outdir file.bin [settings.ini]
///   wait ms | waitvar n value ms | key vk [holdMs] | down vk | up vk | hold vk n =|<|> value ms | until n =|<|> value ms | pilot ms [mallet] [talks] [peaceful] [shots] | watch ms n n n | cursor | set n value | call script arguments | click x y | move x y | shot name | film name everyMs count | record file | vars n n n | sprite id | sounds on/off | room n
///   | option name value (a line of the section [Engine]; HdArt 1 and SmoothMovement 1 make pictures of 1600 x 1200) | hd folder (where the HD pictures are) | measure n (how long the next n pictures take, one every 7 ms of the game) | quit
/// </summary>
static class EnginePlay
{
    const int W = ReferenceComposer.Width, H = ReferenceComposer.Height;

    public static int Run(string folder, string outDir, string file, string? settings)
    {
        Directory.CreateDirectory(outDir);
        var game = GameFolder.Find(folder) ?? throw new DirectoryNotFoundException(folder);
        using var text = new WindowsText(game.Fonts);
        var silent = new NoOutput();
        var sounds = new SoundLog();
        Machine m = null!;
        m = new Machine(new MachineSettings(game.Open, sounds, text, settings == null ? silent : new SettingsFile(settings)) { Seed = uint.Parse(Environment.GetEnvironmentVariable("AA_SEED") ?? "1"), Clock = () => Explorer.Noon.AddMilliseconds(m.Now) });
        m.Scripts.Unknown = UnknownOperations.Log;
        m.Log = t => Console.WriteLine($"!! {m.Now - 1000} ms: {t}");
        m.NotPlayable = n => Console.WriteLine($"{m.Now - 1000} ms: {n} cannot be played yet, back to the menu");
        TraceRecorder? recorder = null;
        var options = new EngineOptions(new NoOutput());
        HdArt? art = null;
        uint start = m.Now;
        sounds.Time = () => m.Now - start;
        // AA_FADES: begins as in a comparison with the original, for runs that were found with "fades"
        if (Environment.GetEnvironmentVariable("AA_FADES") != null) { m.FadesWithoutPalette = true; Explorer.StartAsleep(m, file); } else m.Start(file);
        for (string? line; (line = Console.ReadLine()) != null;)
        {
            var a = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (a.Length == 0 || a[0].StartsWith('#')) continue;
            if (a[0] == "quit") break;
            int N(int i) => int.Parse(a[i]);
            switch (a[0])
            {
                case "wait": m.RunFor((uint)N(1)); break;
                case "key":
                    m.Send(new InputEvent(InputKind.KeyDown, N(1)));
                    if (N(1) is 8 or 13 or 27 or >= 32 and < 96) m.Send(new InputEvent(InputKind.Character, N(1)));
                    m.RunFor(a.Length > 2 ? (uint)N(2) : 80);
                    m.Send(new InputEvent(InputKind.KeyUp, N(1)));
                    break;
                case "down": m.Send(new InputEvent(InputKind.KeyDown, N(1))); break;
                case "up": m.Send(new InputEvent(InputKind.KeyUp, N(1))); break;
                case "waitvar":
                    {
                        uint from = m.Now;
                        while (m.Data.GetGlobal(N(1)) != N(2) && m.Now - from < N(3)) m.RunMillisecond();
                        Console.WriteLine($"{m.Now - start} ms: waitvar g{N(1)}={m.Data.GetGlobal(N(1))} after {m.Now - from} ms");
                        break;
                    }
                case "hold": // keeps a key down until a variable has a value
                    {
                        uint from = m.Now;
                        m.Send(new InputEvent(InputKind.KeyDown, N(1)));
                        while (!Holds(m.Data.GetGlobal(N(2)), a[3], N(4)) && m.Now - from < N(5)) m.RunMillisecond();
                        m.Send(new InputEvent(InputKind.KeyUp, N(1)));
                        m.RunFor(20);
                        Console.WriteLine($"{m.Now - start} ms: held {a[1]} for {m.Now - from} ms, g{a[2]}={m.Data.GetGlobal(N(2))}");
                        break;
                    }
                case "until":
                    {
                        uint from = m.Now;
                        while (!Holds(m.Data.GetGlobal(N(1)), a[2], N(3)) && m.Now - from < N(4)) m.RunMillisecond();
                        if (m.Now - from >= N(4)) Console.WriteLine($"{m.Now - start} ms: in vain: {line}, g{a[1]}={m.Data.GetGlobal(N(1))}");
                        break;
                    }
                case "pilot": // the automatic player, for at most so many milliseconds; stops at the results
                    {
                        var pilot = new Pilot(new PlayableEngine(m, start), Console.WriteLine) { Deadline = m.Now - start + N(1), Talks = a.Contains("talks"), ShootsWithin = a.Contains("peaceful") ? 0 : 220, StopsWithin = a.Contains("peaceful") ? 0 : 150,
                            Arrived = a.Contains("shots") ? room => { for (int i = 0; i < 6; i++) { m.RunFor(300); Save(m, Path.Combine(outDir, $"room{room}-{i}.png")); } } : null };
                        Console.WriteLine("pilot: " + ((a.Contains("mallet") ? pilot.PlayWithMallet() : pilot.PlayDirect()) ? "finished" : "failed"));
                        break;
                    }
                case "replay": KeysFile.Replay(m, File.ReadLines(a[1])); Console.WriteLine($"{m.Now - start} ms: {m.File.Name} room {m.Data.GetGlobal(Pilot.Scene)} lives {m.Data.GetGlobal(Pilot.Lives)}"); break; // the keys the explorer wrote, right after the start
                case "tour": // tour file n n: like replay, and prints where the player pulled, and what stood there when the room, the piece or one of the variables changed
                    {
                        (int, int, string, string) Where() => (m.Data.GetGlobal(Pilot.Scene), m.Data.GetGlobal(Pilot.PieceFound), m.File.Name, string.Join(" ", a.Skip(2).Select(v => m.Data.GetGlobal(int.Parse(v)))));
                        var (at, last, told) = (Where(), "", 0);
                        Action? before = m.AfterMillisecond;
                        m.AfterMillisecond = () =>
                        {
                            var l = Layout.Of(m.File.Name);
                            int G(int n) => m.Data.GetGlobal(n);
                            int state = G(l.State);
                            string now = $"room {G(Pilot.Scene)}: on {G(l.StandsOn)} at {G(l.X)},{G(l.Y)} looks {(G(l.Faces) == 1 ? "right" : "left")} state {state}, health {G(Pilot.Health)}, lives {G(Pilot.Lives)}";
                            if (state == 15 && told != 15) Console.WriteLine($"{m.Now - start} ms: pulls, {now}");
                            told = state;
                            if (Where() != at) { Console.WriteLine($"{m.Now - start} ms: {last} -> {at = Where()}"); }
                            last = now;
                        };
                        KeysFile.Replay(m, File.ReadLines(a[1]));
                        m.AfterMillisecond = before;
                        break;
                    }
                case "room": m.Scripts.Call(Interpreter.Literal(Layout.Of(m.File.Name).FirstRoomScript + N(1)), 0, []); break; // the developers' way; in the original it needs the copies of probe-setup.js
                case "reach": // reach x platform ms [key]: goes there by itself, then presses a key
                    {
                        int x = N(1), on = N(2); bool there = false;
                        var pilot = new Pilot(new PlayableEngine(m, start), Console.WriteLine) { Learns = true, Deadline = m.Now - start + N(3), Talks = true, Patience = 80 };
                        pilot.Reach(line, x, on, () => there = true, () => there);
                        if (a.Length > 4) { m.Send(new InputEvent(InputKind.KeyDown, N(4))); m.RunFor(60); m.Send(new InputEvent(InputKind.KeyUp, N(4))); }
                        break;
                    }
                case "find": // find value value: variables next to each other with these values
                    for (int i = 1; i < 5524; i++) if (a.Skip(1).Select((v, k) => i + k < 5524 && m.Data.GetGlobal(i + k) == int.Parse(v)).All(same => same)) Console.Write($"g{i} ");
                    Console.WriteLine();
                    break;
                case "platforms":
                    var lay = Layout.Of(m.File.Name);
                    for (int i = 0; i < m.Data.GetGlobal(lay.Count); i++) Console.WriteLine($"  {i}: kind {m.Data.GetGlobal(lay.Kind + i)} {m.Data.GetGlobal(lay.Left + i)},{m.Data.GetGlobal(lay.Top + i)} {m.Data.GetGlobal(lay.Right + i)},{m.Data.GetGlobal(lay.Bottom + i)}");
                    Console.WriteLine($"  player {m.Data.GetGlobal(lay.X)},{m.Data.GetGlobal(lay.Y)} on {m.Data.GetGlobal(lay.StandsOn)} state {m.Data.GetGlobal(lay.State)}");
                    break;
                case "cursor": Console.WriteLine($"{m.Now - 1000} ms: cursor {m.Cursor}"); break;
                case "scripts": // plays n ms and names every script as it begins, with those that called it
                    m.Scripts.Entered = script => Console.WriteLine($"{m.Now - start} ms: script {script} from {string.Join("<", m.Scripts.Running)}{(m.Layer.IsRunning ? " in the pass over the sprites" : "")}");
                    m.RunFor((uint)N(1));
                    m.Scripts.Entered = null;
                    break;
                case "watch": // prints variables each time one of them changes
                    for (int i = 0, end = N(1); i < end; i++)
                    {
                        string Now() => string.Join(" ", a.Skip(2).Select(v => m.Data.GetGlobal(int.Parse(v))));
                        string before = Now();
                        m.RunMillisecond();
                        if (Now() != before) Console.WriteLine($"{m.Now - start} ms: {Now()}");
                    }
                    break;
                case "set": m.Data.SetGlobal(N(1), (short)N(2)); break; // not possible in the original
                case "rules": // rules Countdown=Off Lives=Unlimited ... VillainsOff=1: the relaxed rules of M6
                    m.Rules = a.Skip(1).Select(r => r.Split('=')).Aggregate(GameRules.Original, (r, kv) => kv[0] switch
                    {
                        "Countdown" => r with { Countdown = Enum.Parse<Countdown>(kv[1]) }, "Lives" => r with { Lives = Enum.Parse<Supply>(kv[1]) }, "Ammunition" => r with { Ammunition = Enum.Parse<Supply>(kv[1]) },
                        "Health" => r with { Health = Enum.Parse<Supply>(kv[1]) }, "VillainsOff" => r with { VillainsOff = kv[1] == "1" }, _ => throw new ArgumentException(kv[0]),
                    });
                    break;
                case "goto": m.GoToLocation(N(1)); break;
                case "call": m.Scripts.Call(Interpreter.Literal(N(1)), 0, [.. a.Skip(2).Select(x => Interpreter.Literal(int.Parse(x)))]); break;
                case "click": m.Send(new InputEvent(InputKind.MouseDown, 1, N(1), N(2))); m.RunFor(80); m.Send(new InputEvent(InputKind.MouseUp, 1, N(1), N(2))); break;
                case "move": m.Send(new InputEvent(InputKind.MouseMove, 0, N(1), N(2))); break;
                case "activate": m.Send(new InputEvent(InputKind.Focus, 1)); break;
                case "shot": Save(m, Path.Combine(outDir, a[1] + ".png")); break;
                case "film":
                    for (int i = 0; i < N(3); i++) { Save(m, Path.Combine(outDir, $"{a[1]}-{m.Now - start:D6}.png")); m.RunFor((uint)N(2)); }
                    break;
                case "record": recorder?.Dispose(); recorder = a[1] == "stop" ? null : new TraceRecorder(m, Path.Combine(outDir, a[1])); break;
                case "vars": Console.WriteLine($"{m.Now - start} ms: " + string.Join(" ", a.Skip(1).Select(v => $"g{v}={m.Data.GetGlobal(int.Parse(v))}"))); break;
                case "type": foreach (char c in a[1]) m.Send(new InputEvent(InputKind.Character, c == '\\' ? 13 : c)); m.RunFor(300); break; // \ is Enter
                case "choices": // what the player can do now
                    Console.WriteLine($"{m.Now - start} ms: {m.File.Name} sticks {m.UsesSticks} typing {m.IsTyping} cursor {m.Cursor} keys {string.Join(" ", Enumerable.Range(1, 255).Where(m.ListensTo))}");
                    Console.WriteLine("  stick keys " + string.Join(" ", new[] { 3, 5, 7, 6, 1, 2 }.Select(e => m.StickKeyOf(0, e))) + " | " + string.Join(" ", new[] { 3, 5, 7, 6, 1, 2 }.Select(e => m.StickKeyOf(1, e))));
                    foreach (var t in m.ClickTargets()) Console.WriteLine($"  target {t.Sprite} {t.Box}");
                    break;
                case "look": // look <size> <outline 0|1> <Original|Plain> <hover 0|1>: the engine's options for the pictures from now on
                    (options.TextSize, options.TextOutline, options.TextFont, options.HoverColour) = (N(1), a[2] == "1", Enum.Parse<TextFont>(a[3]), a[4] == "1");
                    s_look = new Display(options, new PictureOptions(options, text), art);
                    break;
                case "hd": art?.Dispose(); art = new HdArt(a[1], game.Open, () => null, text, null, Console.WriteLine); break;
                case "option":
                    options.Set(a[1], a[2]);
                    m.Movement = options.SmoothMovement ? m.Movement ?? new SmoothMovement() : null;
                    s_look = new Display(options, new PictureOptions(options, text), art);
                    break;
                case "measure":
                    {
                        s_look ??= new Display(options, new PictureOptions(options, text), art);
                        var times = new List<double>();
                        for (int i = 0; i < N(1); i++)
                        {
                            m.RunFor(7);
                            long began = System.Diagnostics.Stopwatch.GetTimestamp();
                            s_look.Draw(Now(m));
                            times.Add(System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds);
                        }
                        double first = times[0];
                        times.Sort();
                        Console.WriteLine($"{times.Count} pictures: the first {first:F1} ms, half below {times[times.Count / 2]:F2}, 99 % below {times[times.Count * 99 / 100]:F2}, longest {times[^1]:F1}; HD pictures in memory {(art?.Memory ?? 0) / 1e6:F0} MB");
                        break;
                    }
                case "texts": foreach (var d in m.View().Items) if (d.Text is { } l) Console.WriteLine($"  {d.Sprite} [{d.Left} {d.Top} {d.Left + d.Picture.Width} {d.Top + d.Picture.Height}] {l.Font} {l.Size} col {l.Colour} max {l.MaxWidth}x{l.MaxHeight} flags {l.Flags:x} \"{l.Text.Replace("\r", "/").Replace("\n", "/")}\""); break;
                case "items": foreach (var d in m.View().Items) Console.WriteLine($"  {d.Sprite} [{d.Left} {d.Top} {d.Left + d.Picture.Width} {d.Top + d.Picture.Height}] colours {string.Join(",", d.Picture.Pixels.Where(c => c != 0).Distinct().Order().Take(6))} {(d.Text == null ? "picture" : "text")}"); break;
                case "hdmissing": // the drawn pictures that have no HD picture: on the background, then the sprites
                    {
                        var v = m.View();
                        var stamps = v.Ground?.StampsAfter(null) ?? [];
                        if (v.Ground != null && art!.Pictures.Background(v.Ground.Picture, v.FullPalette) == null) Console.WriteLine($"  background {v.Ground.Picture.Width}x{v.Ground.Picture.Height}");
                        foreach (var (d, where) in stamps.Select(d => (d, "stamp")).Concat(v.Items.Select(d => (d, "sprite"))))
                            if (d.Text == null && art!.Pictures.Sprite(d.LighterThan ?? d.Picture, v.FullPalette) == null) Console.WriteLine($"  {where} {d.Sprite} at {d.Left},{d.Top} {d.Picture.Width}x{d.Picture.Height}");
                        break;
                    }
                case "stamps": { var v = m.View(); foreach (var d in v.Ground?.StampsAfter(null) ?? []) Console.WriteLine($"  stamp {d.Sprite} at {d.Left},{d.Top} {d.Picture.Width}x{d.Picture.Height}"); foreach (var d in v.Items) Console.WriteLine($"  sprite {d.Sprite} at {d.Left},{d.Top} {d.Picture.Width}x{d.Picture.Height}"); break; }
                case "hdpic": // hdpic sprite file.png: the sprite's HD picture, and how many of its pixels are partly see-through
                    {
                        var v = m.View();
                        var d = v.Items.First(i => i.Sprite == N(1));
                        var fine = art!.Pictures.Sprite(d.LighterThan ?? d.Picture, v.FullPalette)!;
                        var rgba = new byte[fine.Pixels.Length * 4];
                        for (int i = 0; i < fine.Pixels.Length; i++) (rgba[4 * i], rgba[4 * i + 1], rgba[4 * i + 2], rgba[4 * i + 3]) = ((byte)fine.Pixels[i], (byte)(fine.Pixels[i] >> 8), (byte)(fine.Pixels[i] >> 16), (byte)(fine.Pixels[i] >> 24));
                        File.WriteAllBytes(Path.Combine(outDir, a[2]), Png.Write(new RawImage(fine.Width, fine.Height, 4, rgba), System.IO.Compression.CompressionLevel.Fastest));
                        Console.WriteLine($"  {fine.Width}x{fine.Height}: {fine.Pixels.Count(c => c >> 24 is > 0 and < 255)} partly see-through, {fine.Pixels.Count(c => c >> 24 == 0)} see-through");
                        break;
                    }
                case "sprites": foreach (var sp in m.Layer.Sprites) Console.WriteLine(m.Describe(sp.Id)); break; // every loaded sprite, with its path
                case "pairs": foreach (var l in m.DescribePairs()) Console.WriteLine("  " + l); break;
                case "sprite": Console.WriteLine(m.Describe(N(1))); break;
                case "sounds": sounds.On = a[1] == "on"; break;
                case "font" or "time" or "windows": break; // only for the original
                default: Console.WriteLine("? " + a[0]); break;
            }
        }
        recorder?.Dispose();
        art?.Dispose();
        return 0;
    }

    public static bool Holds(int value, string relation, int other) => relation switch { "=" => value == other, "<" => value < other, ">" => value > other, _ => throw new FormatException(relation) };

    /// <summary>Prints what would be heard: start, stop, pause.</summary>
    sealed class SoundLog : IAudioOutput
    {
        public Func<uint> Time = () => 0;
        public bool On;
        void Print(string what) { if (On) Console.WriteLine($"{Time(),7} ms: {what}"); }
        public void PlaySound(int id, SoundClip clip, int repeats, int fadeOut, double from = 0) => Print($"sound {id} starts, {clip.Milliseconds:F0} ms, repeats {repeats}{(clip.IsSpeech ? ", speech" : "")}");
        public void StopSound(int id) => Print($"sound {id} is stopped");
        public void PlayMusic(MusicTrack track, int repeats, double from = 0) => Print($"music starts, {track.Milliseconds:F0} ms, repeats {repeats}");
        public void StopMusic() => Print("music is stopped");
        public void Pause(bool on) => Print(on ? "sound pauses" : "sound goes on");
        public void SetVolume(int sound, int music) => Print($"volume {sound} {music}");
    }

    static Display? s_look;

    static Moment Now(Machine m) { var (x, y) = m.Pointer; return new Moment(m.View(), m.Cursor, m.TargetAt(x, y), m.IsTyping, m.UsesSticks); }

    static void Save(Machine m, string path)
    {
        if (s_look == null) { var frame = m.View(); PictureCompare.Save(ReferenceComposer.ToRgb(ReferenceComposer.Compose(frame), frame.Palette), path); return; }
        var (width, height, pixels) = s_look.Draw(Now(m));
        var rgb = new byte[pixels.Length * 3];
        for (int i = 0; i < pixels.Length; i++) (rgb[3 * i], rgb[3 * i + 1], rgb[3 * i + 2]) = ((byte)pixels[i], (byte)(pixels[i] >> 8), (byte)(pixels[i] >> 16));
        File.WriteAllBytes(path, Png.Write(new RawImage(width, height, 3, rgb), System.IO.Compression.CompressionLevel.Fastest));
    }

    /// <summary>aaprobe match original.png engine.png [difference.png]: how many pixels are equal.</summary>
    public static int Match(string original, string engine, string? difference)
    {
        byte[] a = PictureCompare.Load(original), b = PictureCompare.Load(engine);
        var diff = new byte[a.Length];
        int same = 0, near = 0;
        var box = new Rectangle(W, H, 0, 0);
        for (int i = 0; i < W * H; i++)
        {
            int d = 0;
            for (int c = 0; c < 3; c++) d = Math.Max(d, Math.Abs(a[3 * i + c] - b[3 * i + c]));
            if (d == 0) { same++; continue; }
            if (d <= 8) { near++; diff[3 * i + 1] = 90; continue; }
            diff[3 * i] = 255;
            (int x, int y) = (i % W, i / W);
            box = box.Width == 0 ? new Rectangle(x, y, 1, 1) : Rectangle.Union(box, new Rectangle(x, y, 1, 1));
        }
        Console.WriteLine($"{Path.GetFileName(original)}: identical {100.0 * same / (W * H):F2} %, within 8 levels {near}, different {W * H - same - near}{(box.Width > 0 ? $", inside {box}" : "")}");
        if (difference != null) PictureCompare.Save(diff, difference);
        return 0;
    }
}
