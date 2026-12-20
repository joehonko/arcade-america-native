using ArcadeAmerica.Engine;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using ArcadeAmerica.Probe;

// Development tool: runs the original game on a separate, hidden desktop and reads its script variables.
// aaprobe run <otvdmw.exe> <game.exe> <outdir> [file.bin]
// then one command per line on standard input (or from a file piped in):
//   wait <ms> | vars n n n | shot <name> | key <vk> [holdMs] | down <vk> | up <vk> | windows
//   hold <vk> <n> =|<|> <value> <ms>   (keeps a key down until variable n has the value, or for the time given)
//   pilot <ms> [talks] [shots]   (plays Alcatraz by itself)
//   until <n> =|<|> <value> <ms>   (waits for a variable)
//   record <file> | record stop   (every change of the whole data segment, while other commands run; works from launch on)
//   listen <file.wav> | listen stop   (records what the game plays; the time in the file is the time since launch)
//   font <file>   (makes a font file available to all programs until the probe ends; the original's menu needs both of its TTFs)
//   film <name> <everyMs> <count>   (a series of screenshots, named by the time since launch)
//   trace <file> <ms> n n n   (records every change of the listed variables) | dump <file> | quit
// The process memory is only ever opened for reading.

if (args.Length == 4 && args[0] == "compare") return PictureCompare.Run(args[1], args[2], args[3]); // compare <folder of the original's pictures> <folder of the engine's> <name, for instance room1-*.png>
if (args.Length == 7 && args[0] == "sheet") return ContactSheet.Run(args[1], int.Parse(args[2]), int.Parse(args[3]), int.Parse(args[4]), args[5], args[6]); // sheet <out.png> <columns> <width> <every> <folder> <pattern>
if (args.Length >= 4 && args[0] == "play") return EnginePlay.Run(args[1], args[2], args[3], args.Length > 4 ? args[4] : null); // play <ARCADE folder> <outdir> <file.bin> [settings.ini] < commands
if (args.Length >= 5 && args[0] == "explore") return ExploreCommand.Run(args[1], args[2], args[3], int.Parse(args[4]), args[5..]); // explore <ARCADE folder> <outdir> <file.bin> <seconds> [name=value ...]
if (args.Length == 5 && args[0] == "travel") return ExploreCommand.Travel(args[1], args[2], args[3], args[4]);
if (args.Length == 4 && args[0] == "guide") return ExploreCommand.Guide(args[1], args[2], args[3]);
if (args.Length >= 6 && args[0] == "follow") return FilmCompare.Run(args[1], args[2], args[3], args[4], int.Parse(args[5]), args.Length > 6 ? int.Parse(args[6]) : -1); // follow <film folder> <ARCADE folder> <outdir> <file.bin> <ms> [activateMs]
if (args.Length >= 3 && args[0] == "match") return EnginePlay.Match(args[1], args[2], args.Length > 3 ? args[3] : null); // match <original.png> <engine.png> [difference.png]
if (args.Length < 4 || args[0] != "run") { Console.Error.WriteLine("usage: aaprobe run otvdmw.exe game.exe outdir [file.bin]"); return 2; }
var (vdm, game, outDir) = (args[1], args[2], args[3]);
Directory.CreateDirectory(outDir);
const string DesktopName = "aaprobe";
nint desk = Native.CreateDesktopW(DesktopName, 0, 0, 0, Native.DesktopAll, 0);
if (desk == 0 || !Native.SetThreadDesktop(desk)) { Console.Error.WriteLine("desktop failed " + Marshal.GetLastWin32Error()); return 1; }
Native.timeBeginPeriod(1);

var si = new Native.StartupInfo { desktop = DesktopName };
si.cb = Marshal.SizeOf(si);
var cmd = new StringBuilder($"\"{vdm}\" \"{game}\"" + (args.Length > 4 ? " " + args[4] : ""));
if (!Native.CreateProcessW(null, cmd, 0, 0, false, 0, 0, Path.GetDirectoryName(game), ref si, out var pi)) { Console.Error.WriteLine("start failed " + Marshal.GetLastWin32Error()); return 1; }
Console.WriteLine($"started pid {pi.pid}");
nint proc = Native.OpenProcess(Native.ProcessRead, false, pi.pid);
var memory = new GameMemory(proc);
var sinceLaunch = Stopwatch.StartNew();
Recorder? recorder = null;
SoundCapture? capture = null;
var fonts = new List<string>();
try
{
    string? line;
    while ((line = Console.ReadLine()) != null)
    {
        var a = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (a.Length == 0 || a[0].StartsWith('#')) continue;
        if (a[0] == "quit") break;
        try { Run(a); } catch (Exception e) { Console.WriteLine($"! {line}: {e.Message}"); }
    }
}
finally
{
    recorder?.Stop();
    capture?.Stop();
    try { Process.GetProcessById(pi.pid).Kill(); } catch { }
    foreach (string font in fonts) Native.RemoveFontResourceW(font);
}
return 0;

void Run(string[] a)
{
    switch (a[0])
    {
        case "wait": Thread.Sleep(int.Parse(a[1])); break;
        case "waitvar":
            {
                int n = int.Parse(a[1]), want = int.Parse(a[2]); var t = Stopwatch.StartNew();
                while (t.ElapsedMilliseconds < int.Parse(a[3]) && !(memory.Find() && memory.Var(n) == want)) Thread.Sleep(20);
                Console.WriteLine($"waitvar g{n}={(memory.Found ? memory.Var(n) : -1)} after {t.ElapsedMilliseconds} ms"); break;
            }
        case "vars":
            if (!memory.Find()) { Console.WriteLine("vars: data segment not found"); break; }
            Console.WriteLine($"@{memory.Base:x} " + string.Join(" ", a.Skip(1).Select(v => $"g{v}={memory.Var(int.Parse(v))}")));
            break;
        case "dump": File.WriteAllBytes(Path.Combine(outDir, a[1]), memory.Segment()); break;
        case "windows": foreach (var w in Windows()) Console.WriteLine(Describe(w)); break;
        case "shot": Shot(a[1]); break;
        case "key": Key(int.Parse(a[1]), true); Thread.Sleep(a.Length > 2 ? int.Parse(a[2]) : 80); Key(int.Parse(a[1]), false); break;
        case "hold": // keeps a key down until a variable has a value
            {
                var t = Stopwatch.StartNew();
                Key(int.Parse(a[1]), true);
                while (t.ElapsedMilliseconds < int.Parse(a[5]) && !(memory.Find() && EnginePlay.Holds(memory.Var(int.Parse(a[2])), a[3], int.Parse(a[4])))) Thread.Sleep(5);
                Key(int.Parse(a[1]), false);
                Thread.Sleep(20);
                Console.WriteLine($"held {a[1]} for {t.ElapsedMilliseconds} ms, g{a[2]}={memory.Var(int.Parse(a[2]))}"); break;
            }
        case "pilot": // the automatic player. It cannot see the sprites here, so it never shoots
            {
                var original = new PlayableOriginal(memory, Key, sinceLaunch, () => Layout.Of(args.Length > 4 ? args[4] : "ARCALC.BIN"));
                var pilot = new Pilot(original, Console.WriteLine) { Deadline = sinceLaunch.ElapsedMilliseconds + int.Parse(a[1]), Talks = a.Contains("talks"),
                    Arrived = a.Contains("shots") ? room => { for (int i = 0; i < 3; i++) { Thread.Sleep(300); Shot($"room{room}-{i}"); } } : null };
                Console.WriteLine("pilot: " + (pilot.PlayDirect() ? "finished" : "failed"));
                break;
            }
        case "until":
            {
                var t = Stopwatch.StartNew();
                while (t.ElapsedMilliseconds < int.Parse(a[4]) && !(memory.Find() && EnginePlay.Holds(memory.Var(int.Parse(a[1])), a[2], int.Parse(a[3])))) Thread.Sleep(5);
                if (t.ElapsedMilliseconds >= int.Parse(a[4])) Console.WriteLine($"in vain: {string.Join(' ', a)}, g{a[1]}={memory.Var(int.Parse(a[1]))}");
                break;
            }
        case "room": // see probe-setup.js. While a room is being loaded the key is lost
            for (int tries = 0; tries < 6 && (tries == 0 || !memory.Find() || memory.Var(Pilot.Scene) != int.Parse(a[1])); tries++) { int which = "012MNP678"[int.Parse(a[1])]; Key(which, true); Thread.Sleep(80); Key(which, false); for (int i = 0; i < 80 && memory.Var(Pilot.Scene) != int.Parse(a[1]); i++) Thread.Sleep(50); }
            break;
        case "down": Key(int.Parse(a[1]), true); break;
        case "up": Key(int.Parse(a[1]), false); break;
        case "click":
            {
                nint l = int.Parse(a[1]) | int.Parse(a[2]) << 16; var w = Main();
                Native.PostMessageW(w, 0x200, 0, l); Native.PostMessageW(w, 0x201, 1, l); Thread.Sleep(80); Native.PostMessageW(w, 0x202, 0, l); break;
            }
        case "post": Native.PostMessageW(Main(), Convert.ToUInt32(a[1], 16), int.Parse(a[2]), int.Parse(a[3])); break;
        case "fulltrace": FullTrace(a[1], int.Parse(a[2])); break;
        case "record":
            recorder?.Stop();
            recorder = a[1] == "stop" ? null : new Recorder(proc, Path.Combine(outDir, a[1]));
            recorder?.Start();
            break;
        case "listen":
            capture?.Stop();
            capture = a[1] == "stop" ? null : new SoundCapture(pi.pid, Path.Combine(outDir, a[1]), sinceLaunch);
            break;
        case "film":
            for (int i = 0; i < int.Parse(a[3]); i++)
            {
                var t = Stopwatch.StartNew();
                Shot($"{a[1]}-{sinceLaunch.ElapsedMilliseconds:D6}", printed: false);
                Thread.Sleep(Math.Max(0, int.Parse(a[2]) - (int)t.ElapsedMilliseconds));
            }
            break;
        case "font": if (Native.AddFontResourceW(a[1]) > 0) fonts.Add(a[1]); else Console.WriteLine("font not loaded: " + a[1]); break;
        case "time": Console.WriteLine($"time {sinceLaunch.ElapsedMilliseconds} ms since launch"); break;
        case "candidates":
            memory.Rescan();
            foreach (var c in memory.Candidates) Console.WriteLine($"  {c:x} {memory.DescribeCandidate(c)}{(c == memory.Base ? " <- live" : "")}");
            break;
        case "activate": Native.PostMessageW(Main(), 0x1C, 1, 0); break; // the game pauses itself until told it is the active program
        case "peek": Console.WriteLine("peek " + string.Join(" ", a.Skip(1).Select(x => $"{x}={memory.Byte(Convert.ToInt32(x, 16))}"))); break;
        case "trace": Trace(a[1], int.Parse(a[2]), a.Skip(3).Select(int.Parse).ToArray()); break;
        default: Console.WriteLine("? " + a[0]); break;
    }
}

List<nint> Windows()
{
    var l = new List<nint>();
    Native.EnumDesktopWindows(desk, (w, _) => { Native.GetWindowThreadProcessId(w, out int p); if (p == pi.pid) l.Add(w); return true; }, 0);
    return l;
}
string Describe(nint w)
{
    var c = new StringBuilder(128); var t = new StringBuilder(256);
    Native.GetClassNameW(w, c, 128); Native.GetWindowTextW(w, t, 256); Native.GetWindowRect(w, out var r);
    return $"{w:x} class={c} text={t} visible={Native.IsWindowVisible(w)} {r.l},{r.t} {r.r - r.l}x{r.b - r.t}";
}
nint Main() => Windows().Where(Native.IsWindowVisible).OrderByDescending(w => { Native.GetWindowRect(w, out var r); return (r.r - r.l) * (r.b - r.t); }).First();

void Key(int vk, bool down)
{
    uint scan = Native.MapVirtualKeyW((uint)vk, 0);
    Native.PostMessageW(Main(), down ? 0x100u : 0x101u, vk, unchecked((nint)(int)(1 | scan << 16 | (down ? 0 : 0xC0000000u))));
}

void Shot(string name, bool printed = true)
{
    nint w = Main(); Native.GetWindowRect(w, out var r);
    using var bmp = new Bitmap(r.r - r.l, r.b - r.t, PixelFormat.Format24bppRgb);
    using (var g = Graphics.FromImage(bmp))
    {
        nint d = g.GetHdc(), s = Native.GetDC(w);
        Native.BitBlt(d, 0, 0, bmp.Width, bmp.Height, s, 0, 0, 0x00CC0020);
        Native.ReleaseDC(w, s); g.ReleaseHdc(d);
    }
    bmp.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
    if (!printed) return;
    using var bmp2 = new Bitmap(bmp.Width, bmp.Height, PixelFormat.Format24bppRgb);
    using (var g = Graphics.FromImage(bmp2)) { nint d = g.GetHdc(); Native.PrintWindow(w, d, 2); g.ReleaseHdc(d); }
    bmp2.Save(Path.Combine(outDir, name + "-print.png"), ImageFormat.Png);
    Console.WriteLine($"shot {name} {bmp.Width}x{bmp.Height}");
}

void Trace(string file, int ms, int[] vars)
{
    if (!memory.Find()) { Console.WriteLine("trace: data segment not found"); return; }
    using var f = new StreamWriter(Path.Combine(outDir, file));
    f.WriteLine("us," + string.Join(",", vars.Select(v => "g" + v)));
    var last = new short[vars.Length]; var now = new short[vars.Length]; bool first = true;
    var t = Stopwatch.StartNew(); long reads = 0, rows = 0;
    while (t.ElapsedMilliseconds < ms)
    {
        memory.Vars(vars, now); reads++;
        if (!first && now.AsSpan().SequenceEqual(last)) continue;
        first = false; now.CopyTo(last, 0); rows++;
        f.WriteLine((t.ElapsedTicks * 1000000 / Stopwatch.Frequency) + "," + string.Join(",", now));
    }
    Console.WriteLine($"trace {file}: {rows} changes, {reads} reads in {ms} ms");
}

// Every changed word of the whole data segment: records of (int microseconds, ushort offset, short value).
void FullTrace(string file, int ms)
{
    if (!memory.Find()) { Console.WriteLine("fulltrace: data segment not found"); return; }
    using var f = new BinaryWriter(File.Create(Path.Combine(outDir, file)));
    var last = memory.Segment(); var t = Stopwatch.StartNew(); long reads = 0, n = 0;
    while (t.ElapsedMilliseconds < ms)
    {
        int us = (int)(t.ElapsedTicks * 1000000 / Stopwatch.Frequency);
        var now = memory.Segment(); reads++;
        if (now.Length != last.Length || now.AsSpan().SequenceEqual(last)) continue;
        for (int i = 0; i + 1 < now.Length; i += 2)
            if (now[i] != last[i] || now[i + 1] != last[i + 1]) { f.Write(us); f.Write((ushort)i); f.Write(BitConverter.ToInt16(now, i)); n++; }
        last = now;
    }
    Console.WriteLine($"fulltrace {file}: {n} changes, {reads} reads of {last.Length} bytes in {ms} ms");
}
