using ArcadeAmerica.Vm;

namespace ArcadeAmerica.Engine;

public enum InputKind { KeyDown, KeyUp, Character, MouseMove, MouseDown, MouseUp, Focus }

/// <summary>
/// Something the player did, as Windows would report it. Keys have the Windows key numbers. Places are relative to the screen's
/// centre, like everything in the scripts. Code is the key, the character, the mouse button (1 left, 2 right) or 1 for "got the focus".
/// </summary>
public readonly record struct InputEvent(InputKind Kind, int Code, int X = 0, int Y = 0, bool Shift = false, bool Control = false);

/// <summary>Keyboard and mouse: which scripts they start (exe 2CFA to 3540, 3986, E3D0).</summary>
public sealed partial class Machine
{
    const int PauseKey = 0x13, MaxHotspots = 40;

    sealed class KeyScripts { public ushort Normal, Shift, Control, Released; public bool Disabled; }
    sealed class ClickRectangle(Box box) { public Box Box => box; public ushort Script; public bool Disabled; }
    sealed record Hotspot(Box Box, ushort Enter, ushort Leave);

    readonly Queue<InputEvent> _input = new();
    readonly Dictionary<int, KeyScripts> _keys = [];
    List<ClickRectangle> _clickRectangles = [];
    List<Hotspot> _hotspots = [];
    int _hotspot = -1; // the one the mouse is in
    ushort _keyFilter, _mouseScript, _pauseScript, _activationScript, _focusScript;
    int _cursor = 1;

    /// <summary>The game stands still after the Pause key.</summary>
    public bool Paused { get; private set; }
    /// <summary>For comparisons with the original (M8), which only looks for messages until Windows tells it that it is the active program (DS:5A9F).</summary>
    internal bool IsAsleep { get; set; }
    /// <summary>1 is Windows' arrow, 4 none, the others are pictures in ARCADE.EXE: 2 an arrow, 3 an hourglass, 5 to 8 unused by the scripts, 9 empty.</summary>
    public int Cursor => _cursor;

    public void Send(InputEvent input) => _input.Enqueue(input);

    void RegisterInput()
    {
        Scripts.Register(0x04, SetClickScript);
        Scripts.Register(0x0C, SetKeyScript);
        Scripts.Register(0x1D, op => { _activationScript = op.U16(2); return true; });
        Scripts.Register(0x1F, op => { _cursor = op.Byte(2); return true; });
        Scripts.Register(0x23, op => { _pauseScript = op.U16(2); return true; });
        Scripts.Register(0x3D, SetHotspot);
        Scripts.Register(0x40, op => { _mouseScript = op.U16(2); return true; });
        RegisterSticks();
        Scripts.RegisterBuiltIn(105, a =>
        {
            short before = _keyFilter == 0 ? (short)0 : Scripts.Value(_keyFilter);
            _keyFilter = a[0] == 0 ? (ushort)0 : Interpreter.Literal(a[0]);
            return before;
        });
        Scripts.RegisterBuiltIn(142, a => { _focusScript = a[0] == 0 ? (ushort)0 : Interpreter.Literal(a[0]); return null; });
    }

    /// <summary>How many messages the player's came before the two that the game sends itself: the switch to another file, and the script to run once.</summary>
    int _messagesBeforeSwitch, _messagesBeforeOnce;

    void HandleOneMessage()
    {
        bool switches = _nextFile != null && _messagesBeforeSwitch-- <= 0, once = _runOnce != 0 && _messagesBeforeOnce-- <= 0;
        if (switches && !HasEnded) { SwitchFile(_nextFile!); return; }
        if (once) // F7F0
        {
            Scripts.Run(_runOnce);
            Layer.Tick();
            _runOnce = 0;
            return;
        }
        if (!_input.TryDequeue(out var e)) return;
        Jumps?.Heard(this, e);
        Handle(e);
    }

    /// <summary>A key as Windows tells of it: one that stands for a character is followed by a message with the character. For recorded runs.</summary>
    public void Press(int key, bool down)
    {
        Send(new InputEvent(down ? InputKind.KeyDown : InputKind.KeyUp, key));
        if (down && key is 8 or 9 or 13 or 27 or 32 or (>= 48 and <= 57) or (>= 65 and <= 90)) Send(new InputEvent(InputKind.Character, key is >= 'A' and <= 'Z' ? key + 32 : key));
    }

    /// <summary>An event of the engine's own (M6, gentler jumping): handled at once, as if it had come from the player.</summary>
    internal void Inject(InputEvent e) => Handle(e);

    void Handle(InputEvent e)
    {
        switch (e.Kind)
        {
            case InputKind.KeyDown: KeyDown(e); break;
            case InputKind.KeyUp:
                _keysDown.Remove(e.Code);
                if (_keyboardSticks && StickKeyUp(e.Code)) break;
                if (!Paused && _keys.TryGetValue(e.Code, out var k)) Scripts.RunIfSet(k.Released); break;
            case InputKind.Character: if (!Paused) TypeCharacter((char)e.Code); break;
            case InputKind.Focus:
                if (e.Code != 0) IsAsleep = false;
                if (e.Code == 0) _keysDown.Clear(); // the releases go to another window
                SuspendSticks(e.Code == 0);
                if (_focusScript != 0) Scripts.Call(_focusScript, 0, [Interpreter.Literal(e.Code)]);
                if (e.Code != 0) Scripts.RunIfSet(_activationScript);
                break;
            case InputKind.MouseMove:
                Data.SetGlobal(MouseX, e.X); Data.SetGlobal(MouseY, e.Y);
                if (!Paused && AllowsMouse(4)) FindHotspot();
                break;
            case InputKind.MouseDown: MouseDown(e); break;
            case InputKind.MouseUp: if (!Paused) AllowsMouse(2); break;
        }
    }

    /// <summary>A mouse script that returns 0 keeps the event for itself.</summary>
    bool AllowsMouse(int kind) => _mouseScript == 0 || Scripts.Ask(_mouseScript, kind) != 0;

    // ---- Keyboard ----

    void KeyDown(InputEvent e) // 329E
    {
        _keysDown.Add(e.Code);
        if (_keyboardSticks && StickKeyDown(e.Code)) return;
        if (e.Code == PauseKey) TogglePause();
        if (Paused) return;
        if (_keyFilter != 0 && Scripts.Ask(_keyFilter, e.Code) == 0) return;
        if (_textInput != 0 || !_keys.TryGetValue(e.Code, out var k) || k.Disabled) return;
        Scripts.RunIfSet(e.Shift ? k.Shift : e.Control ? k.Control : k.Normal);
    }

    void TogglePause() // 2A9A
    {
        if (_pauseScript == 0) PauseAudio(!Paused);
        else if (Scripts.Ask(_pauseScript, Paused ? 0 : 1) != 0) return;
        Paused = !Paused;
        SuspendSticks(Paused);
    }

    bool SetKeyScript(Op op) // 2CFA
    {
        IEnumerable<int> keys = op.U16(2) == 0 ? Enumerable.Range(0, 0x100) : [op.U16(2)];
        foreach (int key in keys)
        {
            if (!_keys.TryGetValue(key, out var k)) _keys[key] = k = new KeyScripts();
            k.Disabled = op.Byte(8) == 0 && op.Byte(9) != 0;
            if (op.Byte(8) != 0 || op.Byte(9) != 0) continue; // only switched on or off
            ushort script = op.U16(4);
            if (op.Byte(6) != 0) k.Control = script;
            else if (op.Byte(7) != 0) k.Shift = script;
            else if (op.Byte(0xA) != 0) k.Released = script;
            else k.Normal = script;
        }
        return true;
    }

    // ---- Mouse ----

    void MouseDown(InputEvent e) // 2E22
    {
        if (Paused || _cursor is 3 or 4) return;
        Data.SetGlobal(LastButton, e.Code);
        Data.SetGlobal(ClickX, e.X); Data.SetGlobal(ClickY, e.Y);
        if (!AllowsMouse(1)) return;
        ushort script = 0, on = 0;
        if (Layer.HitAt(e.X, e.Y) is { ClickDisabled: false, ClickScript: not 0 } sprite) (script, on) = (sprite.ClickScript, Interpreter.Literal(sprite.Id));
        else script = _clickRectangles.LastOrDefault(r => r.Script != 0 && !r.Disabled && r.Box.Contains(e.X, e.Y))?.Script ?? 0;
        if (script != 0) Scripts.Posted.Add(script, on, 0);
    }

    bool SetClickScript(Op op) // 30EC, 2B16, 2916
    {
        bool disable = op.Byte(0x10) != 0, enable = op.Byte(0xF) != 0;
        if (op.Byte(0xE) != 0)
        {
            foreach (var s in _sprites.Values)
                if (enable || disable) s.ClickDisabled = !enable; else s.ClickScript = op.U16(4);
            if (enable || disable) _clickRectangles.ForEach(r => r.Disabled = !enable); else if (op.U16(4) == 0) _clickRectangles.Clear();
            return true;
        }
        if (op.U16(2) != 0)
        {
            var sprite = LoadSprite(op.U16(2));
            sprite.ClickDisabled = disable;
            if (!disable && !enable) sprite.ClickScript = op.U16(4);
            return true;
        }
        var box = ReadBox(op, 6);
        var rectangle = _clickRectangles.Find(r => r.Box == box);
        if (rectangle == null) _clickRectangles.Add(rectangle = new ClickRectangle(box));
        rectangle.Disabled = disable;
        if (!disable && !enable) rectangle.Script = ScriptNow(op.U16(4));
        return true;
    }

    Box ReadBox(Op op, int at) => new(Scripts.Value(op.U16(at)), Scripts.Value(op.U16(at + 2)), Scripts.Value(op.U16(at + 4)), Scripts.Value(op.U16(at + 6)));

    bool SetHotspot(Op op) // 392A
    {
        if (op.Byte(0xE) != 0) { _hotspots.Clear(); _hotspot = -1; return true; }
        var box = ReadBox(op, 2);
        int at = _hotspots.FindIndex(h => h.Box == box);
        if (op.U16(0xA) == 0) { if (at >= 0) { _hotspots.RemoveAt(at); _hotspot = -1; } return true; }
        var hotspot = new Hotspot(box, ScriptNow(op.U16(0xA)), ScriptNow(op.U16(0xC)));
        if (at >= 0) _hotspots[at] = hotspot;
        else if (_hotspots.Count < MaxHotspots) _hotspots.Add(hotspot);
        if (box.Contains(Data.GetGlobal(MouseX), Data.GetGlobal(MouseY))) FindHotspot();
        return true;
    }

    /// <summary>A script named by a variable is looked up at once: the variable may be a local one, gone when the script runs.</summary>
    ushort ScriptNow(ushort raw) => raw == 0 ? (ushort)0 : Interpreter.Literal(Scripts.Value(raw));

    void FindHotspot() // 2686
    {
        int now = _hotspots.FindLastIndex(h => h.Box.Contains(Data.GetGlobal(MouseX), Data.GetGlobal(MouseY)));
        if (now == _hotspot) return;
        if (_hotspot >= 0 && _hotspots[_hotspot].Leave != 0) Scripts.Posted.Add(_hotspots[_hotspot].Leave, Interpreter.Literal(0), 0);
        if (now >= 0 && _hotspots[now].Enter != 0) Scripts.Posted.Add(_hotspots[now].Enter, Interpreter.Literal(1), 0);
        _hotspot = now;
    }
}
