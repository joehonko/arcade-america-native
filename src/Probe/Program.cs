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
//   steer | step <n> | poke <n> <value> | seed <n>   (M8: takes the clock into our hands, see Steering.cs; n milliseconds on; changes a variable; sets the random numbers)
//   silent | loud | early [clock]   (M8: mutes this process only; takes the clock before the game starts)
//   lockstep <ARCADE folder> <file.bin> <ms> [keys file] [options]   (M8: the engine beside it with the same clock, keys and random numbers, every variable compared; tools/FORMAT.md)
// The process memory is only opened for writing by steer, poke, seed and lockstep, and only of the process started here from the private copy.

ProcessSpeed.AskForNormal();
if (args.Length > 2 && args[0] == "sides") return SideBySide.Run(args[1], args.Skip(2));
if (args.Length == 4 && args[0] == "compare") return PictureCompare.Run(args[1], args[2], args[3]); // compare <folder of the original's pictures> <folder of the engine's> <name, for instance room1-*.png>
if (args.Length == 7 && args[0] == "sheet") return ContactSheet.Run(args[1], int.Parse(args[2]), int.Parse(args[3]), int.Parse(args[4]), args[5], args[6]); // sheet <out.png> <columns> <width> <every> <folder> <pattern>
if (args.Length >= 4 && args[0] == "play") return EnginePlay.Run(args[1], args[2], args[3], args.Length > 4 ? args[4] : null); // play <ARCADE folder> <outdir> <file.bin> [settings.ini] < commands
if (args.Length >= 5 && args[0] == "explore") return ExploreCommand.Run(args[1], args[2], args[3], int.Parse(args[4]), args[5..]); // explore <ARCADE folder> <outdir> <file.bin> <seconds> [name=value ...]
if (args.Length >= 5 && args[0] == "remake") return Remake.Run(args[1], args[2], args[3], args[4], args[5..]);
if (args.Length is 5 or 6 && args[0] == "travel") return ExploreCommand.Travel(args[1], args[2], args[3], args[4], args.Length > 5 ? args[5] : null);
if (args.Length == 4 && args[0] == "guide") return ExploreCommand.Guide(args[1], args[2], args[3]);
if (args.Length >= 6 && args[0] == "follow") return FilmCompare.Run(args[1], args[2], args[3], args[4], int.Parse(args[5]), args.Length > 6 ? int.Parse(args[6]) : -1); // follow <film folder> <ARCADE folder> <outdir> <file.bin> <ms> [activateMs]
if (args.Length >= 3 && args[0] == "match") return EnginePlay.Match(args[1], args[2], args.Length > 3 ? args[3] : null); // match <original.png> <engine.png> [difference.png]
if (args.Length < 4 || args[0] != "run") { Console.Error.WriteLine("usage: aaprobe run otvdmw.exe game.exe outdir [file.bin]"); return 2; }
var (vdm, game, outDir) = (args[1], args[2], args[3]);
Directory.CreateDirectory(outDir);
string DesktopName = "aaprobe" + Environment.ProcessId; // several can run side by side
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
Steering? steering = null;
bool early = false;
Silence? silence = null;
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
    silence?.Dispose();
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
        case "shot": Shot(a[1], printed: steering == null); break; // PrintWindow would wait for the held program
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
        // For dialogs of the engine's own program: every part of its windows, a text into one part, a press on one
        case "parts": foreach (var w in Windows()) { Console.WriteLine(Describe(w)); foreach (var c in Parts(w)) Console.WriteLine($"  id={Native.GetDlgCtrlID(c)} {Describe(c)}"); } break;
        case "settext": // settext <class> <id> <text>
            foreach (var c in Windows().Where(Native.IsWindowVisible).SelectMany(Parts).Where(c => Native.IsWindowVisible(c) && ClassOf(c) == a[1] && Native.GetDlgCtrlID(c) == int.Parse(a[2])))
                Console.WriteLine($"settext {c:x}: {Native.SendMessageW(c, 0xC, 0, string.Join(' ', a.Skip(3)))}");
            break;
        case "press": // press <text of the button>
            {
                string want = string.Join(' ', a.Skip(1));
                var button = Windows().Where(Native.IsWindowVisible).SelectMany(Parts).FirstOrDefault(c => ClassOf(c) == "Button" && Native.IsWindowVisible(c) && TextOf(c).Replace("&", "") == want);
                Console.WriteLine(button == 0 ? $"no button '{want}'" : $"pressed '{want}'"); if (button != 0) Native.PostMessageW(button, 0xF5, 0, 0); break;
            }
        case "silent": silence ??= new Silence(pi.pid); break;
        case "loud": silence?.Dispose(); silence = null; break;
        case "early": steering = Steering.FromTheStart(pi.pid, a.Length > 1 ? uint.Parse(a[1]) : 0); early = true; Console.WriteLine($"steering since the start, clock {steering.Clock}"); break;
        case "steer": steering = new Steering(pi.pid); steering.Begin(); Console.WriteLine($"steering, clock {steering.Clock}"); break;
        case "asked": { var c = new Dictionary<(int, int), int>(); for (int i = 0; i < int.Parse(a[1]); i++) { steering!.Step(); c[steering.Asked] = c.GetValueOrDefault(steering.Asked) + 1; } foreach (var (k, v) in c) Console.WriteLine($"{k.Item1:x} {k.Item2:x}: {v}"); break; }
        case "step": { var t = Stopwatch.StartNew(); int[] holds = new int[3]; for (int i = 0; i < int.Parse(a[1]); i++) holds[(int)steering!.Step()]++; Console.WriteLine($"stepped {a[1]} ms in {t.ElapsedMilliseconds} ms: {holds[1]} rounds, {holds[2]} waits for the time"); break; }
        case "poke": if (memory.Find()) (steering ??= new Steering(pi.pid)).Write(memory.Base + ArcadeAmerica.Vm.DataSegment.GlobalAddress(int.Parse(a[1])), BitConverter.GetBytes(short.Parse(a[2]))); break;
        case "seed": if (memory.Find()) (steering ??= new Steering(pi.pid)).Write(memory.Base + 0x33C, BitConverter.GetBytes(uint.Parse(a[1]))); break;
        case "lockstep": Beside(a); break;
        case "alone": Alone(a[1], int.Parse(a[2]), uint.Parse(a[3]), [.. a.Skip(4).Select(int.Parse)]); break;
        case "ended": Console.WriteLine($"ended {Process.GetProcesses().All(p => p.Id != pi.pid)}"); break;
        case "activate": Native.PostMessageW(Main(), 0x1C, 1, 0); break; // the game pauses itself until told it is the active program
        case "peek": Console.WriteLine("peek " + string.Join(" ", a.Skip(1).Select(x => $"{x}={memory.Byte(Convert.ToInt32(x, 16))}"))); break;
        case "trace": Trace(a[1], int.Parse(a[2]), a.Skip(3).Select(int.Parse).ToArray()); break;
        default: Console.WriteLine("? " + a[0]); break;
    }
}

// alone <keys file> <ms> <ms a round> <variables>: only the original, as on a computer that needs that long for a round; tells when one of the variables changes
void Alone(string file, int ms, uint by, int[] variables)
{
    steering!.Begin();
    memory.Find();
    if (early) steering.Again();
    if (!new OriginalSprites(proc, steering, memory).Find()) Console.WriteLine("its data may be lost when it moves");
    Native.PostMessageW(Main(), 0x1C, 1, 0);
    var keys = File.ReadLines(file).Where(l => l.Length > 0 && char.IsDigit(l[0])).Select(l => l.Split(' ').Select(int.Parse).ToArray()).ToList();
    foreach (var set in File.ReadLines(file).Where(l => l.StartsWith("set ")).Select(l => l.Split(' ')))
        steering.Write(memory.Base + ArcadeAmerica.Vm.DataSegment.GlobalAddress(int.Parse(set[1])), BitConverter.GetBytes(short.Parse(set[2])));
    uint began = steering.Clock;
    string before = "";
    for (int next = 0; steering.Clock - began < ms;)
    {
        for (; next < keys.Count && keys[next][0] <= steering.Clock - began; next++) { steering.Holds(keys[next][1], keys[next][2] == 1); Key(keys[next][1], keys[next][2] == 1); }
        steering.Step(by);
        string now = string.Join(" ", variables.Select(n => $"g{n}={memory.Var(n)}"));
        if (now != before) Console.WriteLine($"{steering.Clock - began}: {now}");
        before = now;
    }
}

// The original stands still at first, until it is told that it is the active program. There the engine joins it.
string Exit() { try { var p = Process.GetProcessById(pi.pid); p.WaitForExit(2000); return p.HasExited ? p.ExitCode.ToString("x") : "still there"; } catch (Exception e) { return e.Message; } }
void Beside(string[] a)
{
    steering ??= new Steering(pi.pid);
    steering.Begin();
    if (!memory.Find()) { Console.WriteLine("lockstep: data segment not found"); return; }
    var game = ArcadeAmerica.Platform.GameFolder.Find(a[1]) ?? throw new DirectoryNotFoundException(a[1]);
    using var text = new ArcadeAmerica.Platform.WindowsText(game.Fonts);
    string ini = Path.Combine(Path.GetDirectoryName(vdm)!, "WINDOWS", "7THLEVEL.INI"), copy = Path.Combine(outDir, "engine.ini");
    if (File.Exists(ini)) File.Copy(ini, copy, true);
    var m = new Machine(new MachineSettings(game.Open, new NoOutput(), text, new ArcadeAmerica.Platform.SettingsFile(copy)) { Seed = steering.Clock & 0xFFFF });
    m.Scripts.Unknown = ArcadeAmerica.Vm.UnknownOperations.Log;
    m.Log = t => Console.WriteLine("engine: " + t);
    m.FadesWithoutPalette = true;
    var usual = new Machine(new MachineSettings(game.Open, new NoOutput(), text, new ArcadeAmerica.Platform.SettingsFile(copy)) { Seed = steering.Clock & 0xFFFF }) { FadesWithoutPalette = true };
    usual.Start(a[2]);
    // The same screen and the same hour of the game as in runs without the original
    if (early) foreach (int n in (int[])[5003, 5004, 5091]) steering.Write(memory.Base + ArcadeAmerica.Vm.DataSegment.GlobalAddress(n), BitConverter.GetBytes(usual.Data.GetGlobal(n)));
    m.Start(a[2], n => memory.Var(n));
    if (early) Console.WriteLine("not as the engine starts by itself: " + string.Join(", ", Enumerable.Range(1, 5522).Where(n => usual.Data.GetGlobal(n) != m.Data.GetGlobal(n)).Select(n => $"g{n} {m.Data.GetGlobal(n)} for {usual.Data.GetGlobal(n)}")));
    var both = new Lockstep(memory, new OriginalSprites(proc, steering, memory), steering, m, Key, Console.WriteLine) { Pictures = Numbers("pictures=").FirstOrDefault(), From = Numbers("from=").FirstOrDefault(), Window = new OriginalWindow(Main), Save = (name, rgb) => PictureCompare.Save(rgb, Path.Combine(outDir, name + ".png")), Mend = a.Contains("mend"), Sprites = a.Contains("sprites"), Draws = a.Contains("draws"), Asks = a.Contains("asks"), Patience = a.Contains("strict") ? 0 : 3, Most = a.Contains("strict") ? 200 : 40, Look = Numbers("look="), Show = Numbers("show="), Watch = [.. a.Where(x => x.StartsWith("watch=")).SelectMany(x => x[6..].Split(',')).Select(int.Parse)] };
    HashSet<int> Numbers(string option) => [.. a.Where(x => x.StartsWith(option)).SelectMany(x => x[option.Length..].Split(',')).Select(int.Parse)];
    m.IsAsleep = early;
    m.RunMillisecond(); // the original has just begun its round: the engine is one ahead when both are compared
    // The scripts let the timers go on when the program wakes up, without having stopped them: that moves them on by the time since the last stop,
    // and at the start by the time since the computer was started (E86E). The engine's clock has just been started
    if (early) steering.Write(memory.Base + 0x10F2, BitConverter.GetBytes(steering.Clock + 1 - m.Now));
    if (early) steering.Again(); // both have done the first round at the moment of the start
    both.Begin();
    Native.PostMessageW(Main(), 0x1C, 1, 0);
    // The original may have other messages to read before the one that wakes it: "focus=" says in which round it comes
    uint focus = (uint)Numbers("focus=").FirstOrDefault();
    if (focus == 0) m.Send(new InputEvent(InputKind.Focus, 1));
    // Keys of the automatic player (explore, remake) count from the start of the engine, chance keys from here
    uint zero = a.Length > 4 && File.Exists(a[4]) && File.ReadLines(a[4]).Any(l => l.StartsWith("file ")) ? 0 : both.Began;
    var keys = a.Length > 4 && File.Exists(a[4]) ? File.ReadLines(a[4]).Where(l => l.Length > 0 && char.IsDigit(l[0])).SelectMany(Events).ToList() : [];
    foreach (var set in a.Length > 4 && File.Exists(a[4]) ? File.ReadLines(a[4]).Where(l => l.StartsWith("set ")).Select(l => l.Split(' ')) : [])
    {
        m.Data.SetGlobal(int.Parse(set[1]), short.Parse(set[2]));
        steering.Write(memory.Base + ArcadeAmerica.Vm.DataSegment.GlobalAddress(int.Parse(set[1])), BitConverter.GetBytes(short.Parse(set[2])));
    }
    // "time key 1|0"; also "time click x y" (from the middle of the screen) and "time type TEXT", ten letters a second, with an Enter for $;
    // "time sound" tells what changed in the data of the original's sound library, next to the engine's volumes
    var sound = new OriginalSound(proc);
    static IEnumerable<int[]> Events(string line)
    {
        var a = line.Split(' ');
        int at = int.Parse(a[0]);
        if (a[1] == "click") return [[at, -1, int.Parse(a[2]), int.Parse(a[3])]];
        if (a[1] == "sound") return [[at, -2, 0]];
        if (a[1] == "type") return a[2].SelectMany((c, i) => (int[][])[[at + 100 * i, c == '$' ? 13 : char.ToUpperInvariant(c), 1], [at + 100 * i + 50, c == '$' ? 13 : char.ToUpperInvariant(c), 0]]);
        return [[.. a.Select(int.Parse)]];
    }
    var t = Stopwatch.StartNew();
    int next = 0, mateNext = 0, answered = 0;
    (int At, nint Where, int X, int Y) held = default;
    Machine? mate = null;
    while (m.Now - both.Began < int.Parse(a[3]) && !m.HasEnded)
    {
        for (; next < keys.Count && keys[next][0] <= m.Now - zero; next++)
        {
            var k = keys[next];
            if (k[1] == -2) { Console.WriteLine($"{both.Time}: the engine's volumes {m.Volumes}, the original's sound data {sound.Changes()}"); continue; }
            if (k[1] != -1) { both.Key(k[1], k[2] == 1); continue; }
            Native.GetWindowRect(Main(), out var r); // it fills the screen, with the game in the middle
            held = (k[0] + 80, k[2] + (r.r - r.l) / 2 | k[3] + (r.b - r.t) / 2 << 16, k[2], k[3]);
            Native.PostMessageW(Main(), 0x201, 1, held.Where);
            m.Send(new InputEvent(InputKind.MouseDown, 1, held.X, held.Y));
        }
        if (held.At != 0 && held.At <= m.Now - zero)
        {
            Native.PostMessageW(Main(), 0x202, 0, held.Where);
            m.Send(new InputEvent(InputKind.MouseUp, 1, held.X, held.Y));
            held = default;
        }
        if (focus != 0 && m.Now - both.Began + 1 == focus) m.Send(new InputEvent(InputKind.Focus, 1));
        if (a.Contains("mate") && m.Now == both.Began)
        {
            // A third one that begins as the runs of "explore" and "remake" do
            mate = new Explorer(game.Open) { Fades = true, Saved = Remake.ReadSettings(copy) }.New();
            Explorer.StartAsleep(mate, a[2]);
            if (a.Length > 4 && File.Exists(a[4])) KeysFile.Replay(mate, [.. File.ReadLines(a[4]).Where(l => l.StartsWith("set "))]);
        }
        if (mate != null)
        {
            for (; mateNext < keys.Count && keys[mateNext][0] <= mate.Now - zero; mateNext++) mate.Press(keys[mateNext][1], keys[mateNext][2] == 1);
            if (mate.Now != m.Now) { Console.WriteLine($"the third one is at {mate.Now}, not {m.Now}"); mate = null; }
            else if (Enumerable.Range(1, 5522).Where(n => n is not (5005 or 5006) && !Lockstep.IsWall(n) && mate.Data.GetGlobal(n) != m.Data.GetGlobal(n)).Take(8).ToList() is { Count: > 0 } other)
            { Console.WriteLine($"{both.Time} ms: the third one differs: " + string.Join(", ", other.Select(n => $"g{n} {mate.Data.GetGlobal(n)} for {m.Data.GetGlobal(n)}"))); mate = null; }
            else mate.RunMillisecond();
        }
        try { if (!both.Round()) { Console.WriteLine("enough differences"); break; } }
        catch (TimeoutException e)
        {
            Console.WriteLine($"{e.Message} at {both.Time}, room {memory.Var(5101)}/{m.Data.GetGlobal(5101)}; {Process.GetProcessById(pi.pid).Threads.Cast<ProcessThread>().Count(p => p.ThreadState == System.Diagnostics.ThreadState.Running)} threads run; the engine's last scripts: {both.LastRan(60)}; its windows:");
            foreach (var w in Windows().Where(Native.IsWindowVisible)) { Console.WriteLine(Describe(w)); foreach (var c in Parts(w)) Console.WriteLine($"  {Describe(c)}"); }
            // A message of the original's stops it until somebody answers: seen once, then on
            if (Windows().Find(w => Native.IsWindowVisible(w) && ClassOf(w) == "#32770") is not 0 and var box && answered++ < 5)
            {
                foreach (var c in Parts(box).Where(c => ClassOf(c) == "Button").Take(1)) Native.PostMessageW(c, 0xF5, 0, 0); // BM_CLICK
                Thread.Sleep(1000);
                Console.WriteLine($"{both.Time}: the message was answered");
                continue;
            }
            break;
        }
        catch (InvalidOperationException e) { Console.WriteLine($"the original has gone at {both.Time}, room {memory.Var(5101)}/{m.Data.GetGlobal(5101)}, exit code {Exit()}: {e.Message}"); break; }
    }
    Console.WriteLine($"reached: operations {string.Join(" ", m.Scripts.Reached.Where(n => n < 0x1000).Select(n => n.ToString("X2")))}; functions {string.Join(" ", m.Scripts.Reached.Where(n => n >= 0x1000).Select(n => n - 0x1000))}; path steps {string.Join(" ", m.Layer.Reached.Select(n => n.ToString("X2")))}");
    if (both.PicturesCompared > 0) Console.WriteLine($"pictures: {both.PicturesCompared} compared, {both.PicturesLate} a round late, {both.PicturesDifferent} different, {100.0 * both.PixelsDifferent / both.PicturesCompared / (ReferenceComposer.Width * ReferenceComposer.Height):F3} % of the pixels; {both.WithTexts} with texts, colours {both.TextColours}");
    Console.WriteLine($"lockstep: {both.Time} in {t.ElapsedMilliseconds} ms, {both.Told} differences, room {m.Data.GetGlobal(Pilot.Scene)}");
}

List<nint> Windows()
{
    var l = new List<nint>();
    Native.EnumDesktopWindows(desk, (w, _) => { Native.GetWindowThreadProcessId(w, out int p); if (p == pi.pid) l.Add(w); return true; }, 0);
    return l;
}
List<nint> Parts(nint w) { var l = new List<nint>(); Native.EnumChildWindows(w, (c, _) => { l.Add(c); return true; }, 0); return l; }
string ClassOf(nint w) { var s = new StringBuilder(128); Native.GetClassNameW(w, s, 128); return s.ToString(); }
string TextOf(nint w) { var s = new StringBuilder(256); Native.GetWindowTextW(w, s, 256); return s.ToString(); }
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
