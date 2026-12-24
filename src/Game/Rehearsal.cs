using System.Globalization;
using ArcadeAmerica.Shell;

namespace ArcadeAmerica.Play;

/// <summary>
/// Takes the player's place for checks without a person (--input file): one command per line, handed to the same places as the real devices.
/// wait ms | play (waits until the player can move) | key n [ms] | down n | up n | text abc | pad A+DPadLeft [ms] | paddown A+X | padup | stick x y
/// | plug [name] / unplug / button n 0|1 / axis n value (a virtual gamepad in SDL) | mouse x y (the game's pixels,
/// from the corner of 800 x 600) | click | window w h | active 0/1 | shot file | say text | measure ms
/// (writes into settings.log how fast the pictures come) | option name value (a line of the section [Engine]) | quit
/// </summary>
sealed class Rehearsal(string file)
{
    const int PressTime = 80, Gap = 60;
    readonly Queue<string[]> _commands = new(File.ReadLines(file).Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(a => a.Length > 0 && !a[0].StartsWith('#')));
    readonly Queue<(long At, Action Do)> _later = new();
    long _waitUntil;

    public PadState Pad { get; private set; }
    public bool Active { get; private set; } = true;
    public (int X, int Y)? Mouse { get; private set; }
    public MouseButtons Buttons { get; private set; }
    public required PlayerShell Shell { get; init; }
    public required Action<string> Shot { get; init; }
    public required Action<int, int> Resize { get; init; }
    public required Action Quit { get; init; }
    public required Action<bool> Measure { get; init; }
    public required Action<string, string> SetOption { get; init; }
    public required Func<bool> Playing { get; init; }
    VirtualPad? _virtual;
    bool _untilPlay;
    /// <summary>The gamepad comes from SDL, not from here.</summary>
    public bool HasVirtualPad => _virtual != null;

    static int Int(string s) => int.Parse(s, CultureInfo.InvariantCulture);
    static float Float(string s) => float.Parse(s, CultureInfo.InvariantCulture);
    static PadInput Inputs(string s) => Enum.Parse<PadInput>(s.Replace('+', ','));

    void LetGo(long now, string[] a, int at, Action what)
    {
        int time = a.Length > at ? Int(a[at]) : PressTime;
        _later.Enqueue((now + time, what));
        _later.Enqueue((now + time + Gap, () => { }));
    }

    public void Update(long now)
    {
        while (_later.TryPeek(out var l) && l.At <= now) { _later.Dequeue(); l.Do(); }
        if (_untilPlay && !Playing()) return;
        _untilPlay = false;
        while (now >= _waitUntil && _later.Count == 0 && _commands.TryDequeue(out var a))
            switch (a[0])
            {
                case "wait": _waitUntil = now + Int(a[1]); break;
                case "play": _untilPlay = true; return;
                case "key": Shell.KeyDown(Int(a[1])); Shell.Character((char)Int(a[1])); LetGo(now, a, 2, () => Shell.KeyUp(Int(a[1]))); break;
                case "down": Shell.KeyDown(Int(a[1])); break;
                case "up": Shell.KeyUp(Int(a[1])); break;
                case "text": foreach (char c in a[1]) { Shell.KeyDown(char.ToUpperInvariant(c)); Shell.Character(c); Shell.KeyUp(char.ToUpperInvariant(c)); } break;
                case "pad": { var before = Pad; Pad = Pad with { Buttons = Pad.Buttons | Inputs(a[1]) }; LetGo(now, a, 2, () => Pad = Pad with { Buttons = before.Buttons }); break; }
                case "paddown": Pad = Pad with { Buttons = Inputs(a[1]) }; break;
                case "padup": Pad = default; break;
                case "stick": Pad = Pad with { X = Float(a[1]), Y = Float(a[2]) }; break;
                case "plug": _virtual = new VirtualPad(); _virtual.Plug(a.Length > 1 ? string.Join(' ', a.Skip(1)) : null); break;
                case "unplug": _virtual!.Unplug(); break;
                case "button": _virtual!.Button(Int(a[1]), a[2] == "1"); break;
                case "axis": _virtual!.Axis(Int(a[1]), short.Parse(a[2], CultureInfo.InvariantCulture)); break;
                case "mouse": Mouse = (Int(a[1]), Int(a[2])); return;
                case "click": Buttons = MouseButtons.Left; LetGo(now, a, 1, () => Buttons = 0); break;
                case "window": Resize(Int(a[1]), Int(a[2])); return;
                case "active": Active = a[1] == "1"; return;
                case "shot": Shot(a[1]); _waitUntil = now + Gap; break;
                case "measure": Measure(true); _waitUntil = now + Int(a[1]); _later.Enqueue((_waitUntil, () => Measure(false))); break;
                case "option": SetOption(a[1], a[2]); return;
                case "say": Console.WriteLine(string.Join(' ', a.Skip(1))); break;
                case "quit": Quit(); return;
                default: throw new InvalidDataException($"unknown command {a[0]}");
            }
    }
}
