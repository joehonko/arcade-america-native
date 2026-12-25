using ArcadeAmerica.Engine;

namespace ArcadeAmerica.Shell;

/// <summary>
/// Stands between the player's devices and the machine. The scripts know keys and a mouse only, so everything ends as one of those: they
/// treat their "joystick" and their "keyboard" in the same way (ROADMAP.md, M4), and a gamepad as keys loses nothing.
/// <para>What a gamepad does depends on what the scripts wait for. While they move a figure, the player's bindings count. In menus the
/// direction pad goes from one thing to click on to the next and A clicks; in lists up and down are the arrow keys; where a name is
/// typed, up and down choose a letter.</para>
/// Everything here runs on the game's thread, between two rounds of the machine.
/// </summary>
public sealed class GameInput(Bindings bindings)
{
    const int Enter = 0x0D, Escape = 0x1B, Space = 0x20, Backspace = 8, UpKey = 0x26, DownKey = 0x28, PageUp = 0x21, PageDown = 0x22, PauseKey = 0x13;
    const long RepeatAfter = 400, RepeatEvery = 120;
    const string Letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-.' ";

    const PadInput Confirms = PadInput.A | PadInput.Start, Cancels = PadInput.B | PadInput.Back;
    const PadInput Ups = PadInput.DPadUp | PadInput.StickUp, Downs = PadInput.DPadDown | PadInput.StickDown, Lefts = PadInput.DPadLeft | PadInput.StickLeft, Rights = PadInput.DPadRight | PadInput.StickRight;

    /// <summary>Which game key each held key or button has become. The same one is let go later, whatever has changed meanwhile.</summary>
    readonly Dictionary<int, int> _heldKeys = [];
    readonly Dictionary<PadInput, int> _heldPad = [];
    readonly HashSet<int> _usedKeys = [];
    PadInput _pad, _used; // buttons down, and those that have had their effect and wait to be let go
    long _repeatAt;
    bool _byKeys; // the last move in a menu was by arrow keys, so A is Enter

    Machine _machine = null!;
    /// <summary>Game keys of the actions that are pressed once to hold and once more to let go (M6), and those of them held now.</summary>
    readonly HashSet<int> _latched = [];
    IReadOnlySet<GameAction> _toggles = new HashSet<GameAction>();
    string _latchedIn = "";

    /// <summary>The actions to toggle from now on. What is held by a toggle is let go.</summary>
    public void Toggles(IReadOnlySet<GameAction> actions) { _toggles = actions; LetGoOfToggles(); }

    bool IsToggled(int gameKey) => _latched.Contains(gameKey) || _toggles.Count > 0 && _machine.UsesSticks && _toggles.Any(a => KeyOf(a) == gameKey);

    void LetGoOfToggles()
    {
        if (_latched.Count == 0) return;
        var all = _latched.ToList();
        _latched.Clear();
        foreach (int k in all) LetGo(k);
    }

    /// <summary>The player pressed one of the engine's own keys or buttons.</summary>
    public Action<GameAction>? EngineAction { get; set; }
    /// <summary>The gamepad has moved the mouse pointer, in the scripts' coordinates.</summary>
    public Action<int, int>? PointerMoved { get; set; }

    /// <summary>The machine to send to. A new one has been restored from a saved state: the keys that were down then are let go.</summary>
    public void Attach(Machine machine, bool restored)
    {
        _machine = machine;
        _heldKeys.Clear(); _heldPad.Clear(); _usedKeys.Clear(); _latched.Clear();
        _used = 0;
        if (restored) foreach (int key in machine.KeysDown) SendKey(key, false);
    }

    /// <summary>
    /// The game went back a moment (gentler jumping): the new machine gets what is held now, and the jump the player has just pressed.
    /// </summary>
    public void TakeOver(Machine machine, int jumpKey)
    {
        _machine = machine;
        var held = _heldKeys.Values.Concat(_heldPad.Values).Concat(_latched).ToHashSet();
        foreach (int key in machine.KeysDown) if (!held.Contains(key)) SendKey(key, false);
        if (machine.KeysDown.Contains(jumpKey)) SendKey(jumpKey, false);
        foreach (int key in held) if (key != jumpKey && !machine.KeysDown.Contains(key)) SendKey(key, true);
        SendKey(jumpKey, true);
        if (!held.Contains(jumpKey)) SendKey(jumpKey, false);
    }

    // ---- Keyboard and mouse ----

    public void Key(int key, bool down, bool shift = false, bool control = false)
    {
        if (_latched.Count > 0 && _machine.File.Name != _latchedIn) LetGoOfToggles(); // another place of the game
        if (!down)
        {
            _usedKeys.Remove(key);
            if (_heldKeys.Remove(key, out int was)) LetGo(was);
            return;
        }
        if (_usedKeys.Contains(key)) return;
        if (_heldKeys.TryGetValue(key, out int held)) { SendKey(held, true, shift, control); return; } // key repeat, which counts for the scripts
        if (Translate(key) is not { } gameKey) return;
        if (IsToggled(gameKey)) { _usedKeys.Add(key); Flip(gameKey); return; }
        bool already = IsHeld(gameKey);
        _heldKeys[key] = gameKey;
        if (!already) SendKey(gameKey, true, shift, control);
    }

    int? Translate(int key)
    {
        const int FirstFunctionKey = 0x70;
        var action = bindings.ActionOfKey(key);
        if (_machine.IsTyping && key < FirstFunctionKey) return key;
        if (action is { } a && Bindings.IsEngineAction(a)) { _usedKeys.Add(key); EngineAction?.Invoke(a); return null; }
        // Elsewhere the letters are the menus' short cuts: only in play do chosen keys move the figure
        if (action is { } chosen && (_machine.UsesSticks || !IsStickAction(chosen))) return KeyOf(chosen);
        // The game's own key of an action that the player has moved to another key does nothing any more
        foreach (var other in Bindings.All)
            if (!Bindings.IsEngineAction(other) && bindings.KeysOf(other).Count > 0 && KeyOf(other) == key && (_machine.UsesSticks || !IsStickAction(other))) return null;
        return key;
    }

    static readonly GameAction[] Directions = [GameAction.Left, GameAction.Right, GameAction.Up, GameAction.Down];
    static bool IsStickAction(GameAction action) => action <= GameAction.Special;

    /// <summary>The key the scripts expect for an action now.</summary>
    public int KeyOf(GameAction action) => action switch
    {
        GameAction.Up => _machine.StickKeyOf(0, 3), GameAction.Down => _machine.StickKeyOf(0, 5), GameAction.Left => _machine.StickKeyOf(0, 7), GameAction.Right => _machine.StickKeyOf(0, 6),
        GameAction.Shoot => _machine.StickKeyOf(0, 1), GameAction.Jump => _machine.StickKeyOf(0, 2), GameAction.Special => _machine.StickKeyOf(1, 1), GameAction.Pull => _machine.StickKeyOf(1, 2),
        GameAction.Confirm => Enter, GameAction.Skip => Space, GameAction.Back => Escape, GameAction.Pause => PauseKey, _ => 0,
    };

    public void Character(char c) => _machine.Send(new InputEvent(InputKind.Character, c));
    public void MouseMove(int x, int y) { _byKeys = false; _machine.Send(new InputEvent(InputKind.MouseMove, 0, x, y)); }
    public void MouseButton(int button, bool down, int x, int y) => _machine.Send(new InputEvent(down ? InputKind.MouseDown : InputKind.MouseUp, button, x, y));

    /// <summary>The window has got or lost the focus: the releases of held keys go to another program, and the scripts are told.</summary>
    public void Focus(bool on)
    {
        if (!on) { _heldKeys.Clear(); _heldPad.Clear(); _latched.Clear(); _usedKeys.Clear(); _used = _pad; } // the scripts let go of everything, also of what a toggle holds
        _machine.Send(new InputEvent(InputKind.Focus, on ? 1 : 0));
    }

    /// <summary>
    /// The engine's menu is closed: what was let go meanwhile is let go now. What is down now and was not before belonged to the menu and
    /// has no effect until it is pressed again. After loading a saved game the directions do count, so that a jump goes on as it was meant.
    /// </summary>
    public void Resume(IReadOnlyCollection<int> keysDown, PadInput pad, bool takeOver)
    {
        foreach (var (key, gameKey) in _heldKeys.ToList()) if (!keysDown.Contains(key)) { _heldKeys.Remove(key); LetGo(gameKey); }
        foreach (var (input, gameKey) in _heldPad.ToList()) if ((pad & input) == 0) { _heldPad.Remove(input); LetGo(gameKey); }
        _pad = pad;
        _usedKeys.Clear();
        bool play = takeOver && _machine.UsesSticks;
        foreach (int key in keysDown)
            if (play && !(bindings.ActionOfKey(key) is { } own && Bindings.IsEngineAction(own)) && Translate(key) is { } gameKey && Directions.Any(a => KeyOf(a) == gameKey)) Key(key, true);
            else if (!_heldKeys.ContainsKey(key)) _usedKeys.Add(key);
        _used = pad;
        foreach (var input in Each(pad))
            if (_heldPad.ContainsKey(input) || play && bindings.ActionOf(input) is { } action && Directions.Contains(action)) _used &= ~input;
    }

    bool IsHeld(int gameKey) => _heldKeys.ContainsValue(gameKey) || _heldPad.ContainsValue(gameKey) || _latched.Contains(gameKey);

    void Flip(int gameKey)
    {
        if (_latched.Remove(gameKey)) LetGo(gameKey);
        else { bool already = IsHeld(gameKey); _latched.Add(gameKey); _latchedIn = _machine.File.Name; if (!already) SendKey(gameKey, true); }
    }
    void LetGo(int gameKey) { if (!IsHeld(gameKey)) SendKey(gameKey, false); }
    void SendKey(int key, bool down, bool shift = false, bool control = false) => _machine.Send(new InputEvent(down ? InputKind.KeyDown : InputKind.KeyUp, key, Shift: shift, Control: control));
    void Tap(int key) { SendKey(key, true); SendKey(key, false); }

    // ---- Gamepad ----

    internal static IEnumerable<PadInput> Each(PadInput all) { for (int bit = 1; bit <= (int)PadInput.RightStickRight; bit <<= 1) if (((int)all & bit) != 0) yield return (PadInput)bit; }

    /// <summary>The buttons that are down now. Called again and again, also when nothing has changed.</summary>
    /// <param name="now">Milliseconds of any steady clock, for repeating.</param>
    public void Pad(PadInput down, long now)
    {
        var pressed = down & ~_pad;
        _pad = down;
        _used &= down;
        if (_latched.Count > 0 && _machine.File.Name != _latchedIn) LetGoOfToggles(); // another place of the game
        foreach (var (input, gameKey) in _heldPad.ToList()) if ((down & input) == 0) { _heldPad.Remove(input); LetGo(gameKey); }

        if (!_machine.IsTyping)
            foreach (var input in Each(pressed & ~_used))
                if (bindings.ActionOf(input) is { } action && Bindings.IsEngineAction(action)) { _used |= input; EngineAction?.Invoke(action); }

        if (_machine.UsesSticks)
        {
            // Not only what is pressed just now: a direction that was down before the figure could move counts from now on, as with keys
            foreach (var input in Each(down & ~_used))
            {
                if (_heldPad.ContainsKey(input) || bindings.ActionOf(input) is not { } action) continue;
                int key = KeyOf(action);
                if (IsToggled(key)) { if ((pressed & input) != 0) Flip(key); continue; }
                if (!IsHeld(key)) SendKey(key, true);
                _heldPad[input] = key;
            }
            return;
        }
        var again = PadInput.None;
        if (pressed != 0) _repeatAt = now + RepeatAfter;
        else if (now >= _repeatAt) { again = down & (Ups | Downs | Lefts | Rights); _repeatAt = now + RepeatEvery; }
        var acts = pressed & ~_used | again;
        if (acts == 0) return;
        if (_machine.IsTyping) Spell(acts); else MenuPress(acts);
    }

    void MenuPress(PadInput acts)
    {
        bool list = _machine.ListensTo(UpKey) && _machine.ListensTo(DownKey);
        if ((acts & (Ups | Downs)) != 0 && list) { _used |= acts & ~(Ups | Downs); _byKeys = true; Tap((acts & Ups) != 0 ? UpKey : DownKey); return; }
        if ((acts & (Ups | Downs | Lefts | Rights)) != 0)
        {
            if (MovePointer((acts & Rights) != 0 ? 1 : (acts & Lefts) != 0 ? -1 : 0, (acts & Downs) != 0 ? 1 : (acts & Ups) != 0 ? -1 : 0)) _used |= acts & ~(Ups | Downs | Lefts | Rights);
            return;
        }
        foreach (var input in Each(acts))
        {
            var action = bindings.ActionOf(input);
            _used |= input;
            if (action == GameAction.Back || action != GameAction.EngineMenu && (input & Cancels) != 0) Tap(Escape);
            else if (action == GameAction.Pause) Tap(PauseKey);
            else if (action == GameAction.Skip) Tap(Space);
            else if (action == GameAction.Confirm || (input & PadInput.A) != 0) Confirm();
            else if ((input & PadInput.LeftTrigger) != 0 && _machine.ListensTo(PageUp)) Tap(PageUp);
            else if ((input & PadInput.RightTrigger) != 0 && _machine.ListensTo(PageDown)) Tap(PageDown);
            else _used &= ~input; // nothing to do here: it may mean something in a moment
        }
    }

    (int X, int Y) Pointer => _machine.Pointer;

    void Confirm()
    {
        bool enter = _machine.ListensTo(Enter);
        if (!(_byKeys && enter) && _machine.TargetAt(Pointer.X, Pointer.Y) != null) Click();
        else if (enter) Tap(Enter);
        else if (_machine.ListensTo(Space)) Tap(Space);
        else if (_machine.ClickTargets().Count > 0) MovePointer(0, 0); // the first press shows where the pointer is
        else { Tap(Enter); Tap(Space); }
    }

    void Click()
    {
        var (x, y) = Pointer;
        MouseButton(1, true, x, y);
        MouseButton(1, false, x, y);
    }

    /// <summary>Puts the pointer on the next thing to click on in a direction; without a direction, or from nowhere, on the nearest to the top.</summary>
    bool MovePointer(int dx, int dy)
    {
        var all = _machine.ClickTargets();
        if (all.Count == 0) return false;
        _byKeys = false;
        var here = _machine.TargetAt(Pointer.X, Pointer.Y);
        ClickTarget? best = null;
        if (here == null || dx == 0 && dy == 0) best = all.OrderBy(t => t.Box.Top).ThenBy(t => t.Box.Left).First();
        else
        {
            var (x, y) = here.Value.Centre;
            double least = double.MaxValue;
            foreach (var t in all)
            {
                if (t == here) continue;
                var (tx, ty) = t.Centre;
                // Along the way counts once, beside it twice; what lies more beside than ahead is another direction
                int ahead = (tx - x) * dx + (ty - y) * dy;
                int beside = dx != 0 ? Gap(here.Value.Box.Top, here.Value.Box.Bottom, t.Box.Top, t.Box.Bottom) : Gap(here.Value.Box.Left, here.Value.Box.Right, t.Box.Left, t.Box.Right);
                if (ahead <= 4 || beside > 2 * ahead) continue;
                double far = ahead + 2.0 * beside + 0.1 * Math.Abs(dx != 0 ? ty - y : tx - x);
                if (far < least) (best, least) = (t, far);
            }
        }
        if (best is not { } target) return true;
        var (px, py) = PointOn(target);
        _machine.Send(new InputEvent(InputKind.MouseMove, 0, px, py));
        PointerMoved?.Invoke(px, py);
        return true;
    }

    static int Gap(int a0, int a1, int b0, int b1) => Math.Max(0, Math.Max(b0 - a1, a0 - b1));

    /// <summary>
    /// A point of the target that a click really reaches: letters have holes, and postcards lie on each other. The middle if it will do,
    /// otherwise the nearest point to it on a grid.
    /// </summary>
    (int X, int Y) PointOn(ClickTarget target)
    {
        var (cx, cy) = target.Centre;
        if (_machine.TargetAt(cx, cy) == target) return (cx, cy);
        (int X, int Y) best = (cx, cy);
        int least = int.MaxValue;
        for (int y = target.Box.Top; y < target.Box.Bottom; y += 2)
            for (int x = target.Box.Left; x < target.Box.Right; x += 2)
            {
                int far = (x - cx) * (x - cx) + (y - cy) * (y - cy);
                if (far < least && _machine.TargetAt(x, y) == target) (best, least) = ((x, y), far);
            }
        return best;
    }

    // ---- Typing a name: up and down change the last letter, right or A adds one, left or B takes one away, Start is Enter ----

    void Spell(PadInput acts)
    {
        _used |= acts & ~(Ups | Downs | Lefts | Rights);
        string typed = _machine.Typed;
        if ((acts & (Ups | Downs)) != 0)
        {
            if (typed.Length == 0) { Character(Letters[0]); return; }
            int at = Letters.IndexOf(char.ToUpperInvariant(typed[^1])), step = (acts & Ups) != 0 ? -1 : 1;
            Character((char)Backspace);
            Character(Letters[(Math.Max(at, 0) + step + Letters.Length) % Letters.Length]);
        }
        else if ((acts & (Rights | PadInput.A)) != 0) Character(typed.Length == 0 ? Letters[0] : typed[^1] == ' ' ? Letters[0] : typed[^1]);
        else if ((acts & (Lefts | PadInput.B)) != 0) Character((char)Backspace);
        else if ((acts & PadInput.Start) != 0) Character('\r');
        else if ((acts & PadInput.Back) != 0) Character('\x1B');
    }
}
