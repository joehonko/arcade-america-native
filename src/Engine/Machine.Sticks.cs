using ArcadeAmerica.Vm;

namespace ArcadeAmerica.Engine;

/// <summary>
/// The game's sticks (exe 3F9A to 5400). The scripts move the player by the directions and buttons of "stick" 0 and 1. A stick can be a real
/// joystick, or a part of the keyboard: eight keys that the scripts choose. Only the keyboard exists here: a gamepad is turned into keys before (Shell, GameInput).
/// A direction is one number: 0 middle, 3 up, 5 down, 6 left, 7 right, 9 up left, 10 up right, 11 down left, 12 down right. Buttons are bits.
/// </summary>
public sealed partial class Machine
{
    const int JoystickKind = 1, KeyboardKind = 2, MouseKind = 5, MaxButtonScripts = 50;
    const uint DiagonalDelay = 200; // letting go of a diagonal rarely happens with both keys at once
    const uint SequenceTime = 200; // the original reads 7THLEVEL.INI here; the game never writes the entry

    /// <summary>A script that runs after a sequence of presses, such as "up, up". Value and mask are compared with the last two presses.</summary>
    sealed class SequenceScript { public ushort Id, Script; public int Value, Mask; public bool On; }

    sealed class Stick
    {
        public int Presses, Direction, Buttons, Kind, Source;
        public ushort MoveScript;
        public bool On;
        public readonly List<SequenceScript> Sequences = [];
        public byte Held; // which of the four arrows are down: 1 up, 2 down, 4 right, 8 left
    }

    /// <summary>What a key does at the moment. Ready is false from the press until the release: key repeat does not count.</summary>
    sealed class StickKey { public int Stick, Code; public bool Ready; }

    Stick[] _sticks = [new(), new()];
    readonly int[] _sourceOwner = new int[6]; // which stick uses source 1, 2 (keyboard), 3, 4 (joystick), 5 (mouse)
    readonly Dictionary<int, StickKey> _stickKeys = [];
    readonly HashSet<int> _keysDown = [];
    readonly List<(int Id, uint Due)> _stickTimers = []; // 0 and 1: a diagonal was let go on this part of the keyboard; 2 and 3: the time for a sequence on stick 0 or 1 is over
    bool _keyboardSticks;

    // The keys of the two keyboard parts: four arrows as high bits, four buttons as low bits. Entry numbers are those of call#107.
    static readonly int[] EntryCode = [0, 0x01, 0x02, 0x10, 0x04, 0x20, 0x40, 0x80, 0x08];
    static readonly int[] SlotCode = [0x10, 0x20, 0x80, 0x40, 0x01, 0x02, 0x04, 0x08];
    readonly int[][] _slotKeys = [[0x46, 0x56, 0x43, 0x42, 0x31, 0x32, 0x33, 0x34], [0x26, 0x28, 0x25, 0x27, 0x39, 0x30, 0xBD, 0xBB]];

    const int Impossible = 0x88; // two opposite arrows
    static readonly byte[] DirectionOf = [0, 3, 5, Impossible, 7, 10, 12, Impossible, 6, 9, 11, Impossible, Impossible, Impossible, Impossible, Impossible];

    void RegisterSticks()
    {
        Scripts.Register(0x48, _ => true); // the script of a real stick's direction or button (D676, read by 4CE4 and 4F18 only)
        Scripts.Register(0x52, SetSequenceScript);
        Scripts.Register(0x53, SetUpStick);
        Scripts.Register(0x54, op => { StickOf(op.U16(2)).MoveScript = op.U16(4) == 0 ? (ushort)0 : Interpreter.Literal(Scripts.Value(op.U16(4))); return true; });
        Scripts.Register(0x58, op => // 46A4
        {
            var s = StickOf(op.U16(2));
            Store(op.U16(4), s.Direction); Store(op.U16(6), s.Buttons);
            Store(op.U16(8), 0); // 1 after a sequence that was kept back; the operation that keeps them back is not in the game
            return true;
        });
        Scripts.RegisterBuiltIn(107, a => // 540C
        {
            if (a[1] is >= 1 and <= 8) _slotKeys[a[0]][Array.IndexOf(SlotCode, EntryCode[a[1]])] = a[2] & 0xFF;
            return null;
        });
    }

    Stick StickOf(ushort raw) => _sticks[Scripts.Value(raw)];

    void ClearSticks() // C62A; the chosen keys stay
    {
        _sticks = [new(), new()];
        Array.Clear(_sourceOwner);
        _stickKeys.Clear();
        _stickTimers.Clear();
        _keyboardSticks = false;
    }

    bool SetUpStick(Op op) // 496C
    {
        int number = Scripts.Value(op.U16(2));
        var s = _sticks[number];
        if (s.Source != 0 && _sourceOwner[s.Source] == number)
        {
            SwitchSource(s, op.Byte(7) != 0);
            s.On = op.Byte(7) != 0;
        }
        if (op.Byte(8) != 0) LetGo(s, number);
        if (op.Byte(7) != 0 || op.Byte(8) != 0) return true;
        // "Input: JoyStick" in the original's Options. Both kinds lead to the same scripts (ARCALC 1806, ARCMAP 6271), and a gamepad comes
        // here as keys, so a joystick is the part of the keyboard with the same number. Otherwise the figure would stand still.
        s.Kind = op.Byte(6) == JoystickKind ? KeyboardKind : op.Byte(6);
        int source = Scripts.Value(op.U16(4));
        s.Source = s.Kind switch { KeyboardKind => source + 1, MouseKind => MouseKind, _ => s.Source };
        if (s.Kind == MouseKind) Log("a stick moved by the mouse is not supported");
        if (s.Kind != 0) _sourceOwner[s.Source] = number;
        s.On = s.Kind != 0;
        SwitchSource(s, s.On);
        _keyboardSticks = _sticks.Any(k => k.Kind == KeyboardKind);
        return true;
    }

    void SwitchSource(Stick s, bool on) // 41CE, 538A
    {
        if (s.Kind != KeyboardKind) return;
        int part = s.Source - 1;
        foreach (int key in _stickKeys.Where(k => k.Value.Stick == part).Select(k => k.Key).ToList()) _stickKeys.Remove(key);
        if (!on) return;
        _sticks[part].Held = 0;
        for (int i = 0; i < SlotCode.Length; i++)
        {
            int key = _slotKeys[part][i];
            _stickKeys[key] = new StickKey { Stick = part, Code = SlotCode[i], Ready = true };
            if (_keysDown.Contains(key)) StickKeyDown(key);
        }
    }

    /// <summary>The player paused or left the window (4C0E): all is let go, and comes back as the keys are then.</summary>
    void SuspendSticks(bool away)
    {
        for (int i = 0; i < _sticks.Length; i++)
            if (_sticks[i].On) { if (away) LetGo(_sticks[i], i); else SwitchSource(_sticks[i], true); }
    }

    void LetGo(Stick s, int number) // 421E
    {
        (int buttons, int direction) = (s.Buttons, s.Direction);
        (s.Buttons, s.Direction) = (0, 0);
        if (s.MoveScript == 0) return;
        for (int bit = 1; bit <= 8; bit <<= 1) if ((buttons & bit) != 0) PostStick(s.MoveScript, number, ~bit & 0xFF);
        if (direction != 0) PostStick(s.MoveScript, number, 0);
    }

    void PostStick(ushort script, int stick, int code) => Scripts.Posted.Add(script, Interpreter.Literal(stick), Interpreter.Literal(code));

    /// <summary>True when the key belongs to a stick and nothing else may have it.</summary>
    bool StickKeyDown(int key) // 51E8
    {
        if (Paused || !_stickKeys.TryGetValue(key, out var k) || !k.Ready) return false;
        k.Ready = false;
        if (k.Code < 0x10) { Pressed(k.Stick, k.Code); return true; }
        var s = _sticks[k.Stick];
        int before = DirectionOf[s.Held];
        s.Held |= (byte)(k.Code >> 4);
        StopStickTimer(k.Stick);
        int now = DirectionOf[s.Held];
        if (now != Impossible) Pressed(k.Stick, now);
        else if (before != Impossible) Pressed(k.Stick, 0);
        return true;
    }

    bool StickKeyUp(int key) // 5292
    {
        if (Paused || !_stickKeys.TryGetValue(key, out var k)) return false;
        k.Ready = true;
        if (k.Code < 0x10) { Pressed(k.Stick, ~k.Code & 0xFF); return true; }
        int stick = k.Stick;
        var s = _sticks[stick];
        int before = DirectionOf[s.Held];
        s.Held &= (byte)~(k.Code >> 4);
        if (s.Held != 0 && before != Impossible) StartStickTimer(stick, DiagonalDelay);
        else { StopStickTimer(stick); TakeDirection(stick); }
        return true;
    }

    void TakeDirection(int stick) // 5358
    {
        if (DirectionOf[_sticks[stick].Held] is var now and not Impossible) Pressed(stick, now);
    }

    void Pressed(int part, int code) // 4402
    {
        int number = _sourceOwner[part + 1];
        var s = _sticks[number];
        bool isPress = true;
        switch (code)
        {
            case 0: s.Direction = 0; isPress = false; break;
            case 1 or 2 or 4 or 8: s.Buttons |= code; break;
            case 0xF7 or 0xFB or 0xFD or 0xFE: s.Buttons &= code; isPress = false; break;
            default: s.Direction = code; break;
        }
        if (_textInput != 0) return;
        if (s.MoveScript != 0) PostStick(s.MoveScript, number, code);
        if (!isPress) return;
        if (s.Presses == 0) StartStickTimer(number + 2, SequenceTime);
        s.Presses = ((s.Presses & 0xFF) << 4) + code;
    }

    void EndSequence(int number) // 42BC; the second list it knows (436A) is filled by no operation the game uses
    {
        var s = _sticks[number];
        int presses = s.Presses;
        s.Presses = 0;
        if (s.Sequences.Find(q => (presses & q.Mask) == q.Value && q.On && q.Script != 0) is { } found)
            Scripts.Posted.Add(found.Script, Interpreter.Literal(number), found.Id);
    }

    bool SetSequenceScript(Op op) // 45E0, 40F6
    {
        var list = StickOf(op.U16(2)).Sequences;
        ushort script = op.U16(6);
        if (op.Byte(0xC) != 0) // all of them
        {
            if (op.Byte(0xD) != 0 || op.Byte(0xE) != 0) list.ForEach(q => q.On = op.Byte(0xD) != 0);
            else if (script == 0) list.Clear();
            else list.ForEach(q => q.Script = script);
            return true;
        }
        int at = list.FindIndex(q => q.Id == op.U16(4));
        if (at < 0 && list.Count >= MaxButtonScripts) return true;
        if (op.Byte(0xD) != 0 || op.Byte(0xE) != 0) { if (at >= 0) list[at].On = op.Byte(0xD) != 0; }
        else if (script == 0) { if (at >= 0) list.RemoveAt(at); }
        else if (op.U16(8) == 0) { if (at >= 0) list[at].Script = script; }
        else
        {
            int value = op.U16(8), place = list.FindIndex(q => q.Value <= value); // longest sequences first
            list.Insert(place < 0 ? list.Count : place, new SequenceScript { Id = op.U16(4), Script = script, Value = value, Mask = op.U16(0xA), On = true });
        }
        return true;
    }

    // ---- The engine's own timers (E6D0, E5A4, E7EE); they stand still with the scripts' timers ----

    void StartStickTimer(int id, uint milliseconds)
    {
        var timer = (id, Now + milliseconds);
        int at = _stickTimers.FindIndex(t => t.Id == id);
        if (at >= 0) _stickTimers[at] = timer; else _stickTimers.Add(timer);
    }

    void StopStickTimer(int id) => _stickTimers.RemoveAll(t => t.Id == id);

    void PauseTimers(bool on) // E86E
    {
        uint waited = Scripts.Timers.Pause(on);
        for (int i = 0; i < _stickTimers.Count; i++) _stickTimers[i] = _stickTimers[i] with { Due = _stickTimers[i].Due + waited };
    }

    void RunStickTimers()
    {
        if (Scripts.Timers.IsPaused) return;
        for (int i = 0; i < _stickTimers.Count; i++)
        {
            var t = _stickTimers[i];
            if (Now < t.Due) continue;
            _stickTimers.RemoveAt(i--);
            if (t.Id < 2) TakeDirection(t.Id); else EndSequence(t.Id - 2);
        }
    }
}
