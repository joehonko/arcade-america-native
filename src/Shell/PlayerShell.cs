using System.Collections.Concurrent;

namespace ArcadeAmerica.Shell;

[Flags] public enum MouseButtons { None = 0, Left = 1, Right = 2 }

/// <summary>
/// Decides who gets what the player does: the game, or the engine's menu over it. The window tells it everything that happens and asks
/// what to show. All of it runs on the window's thread; what the game's thread has to say comes through a queue.
/// </summary>
public sealed class PlayerShell : IMenuHost
{
    const int Enter = 0x0D, Escape = 0x1B, Space = 0x20, UpKey = 0x26, DownKey = 0x28, LeftKey = 0x25, RightKey = 0x27, Delete = 0x2E, PageUp = 0x21, PageDown = 0x22;
    const long NoticeTime = 3000, RepeatAfter = 400, RepeatEvery = 100;
    /// <summary>While Windows rebuilds the window after a change of the display, it takes the focus away for a moment.</summary>
    const long DisplayChangeTime = 1500;

    enum Mode { Playing, Menu, WaitsForPress }

    readonly GameSession _session;
    readonly GameInput _input;
    readonly EngineOptions _options;
    readonly Bindings _bindings;
    readonly SaveFolder _saves;
    readonly Func<string> _import;
    readonly OptionsMenu _menu;
    readonly HdArt? _art;
    readonly PadReader _padReader = new();
    readonly ConcurrentQueue<Action> _toDo = new();
    readonly HashSet<int> _keys = [];
    PadInput _pad;
    MouseButtons _mouse;
    (int X, int Y) _mouseAt;
    Mode _mode;
    long _now, _padRepeatAt, _noticeUntil, _focusFrom;
    bool _charactersToGame, _enterIsForDisplay, _active, _focusSent, _everActive;
    string _notice = "";
    int _width = 800, _height = 600;

    public PlayerShell(GameSession session, GameInput input, EngineOptions options, Bindings bindings, SaveFolder saves, Func<string> importOriginal, HdArt? art = null)
    {
        (_session, _input, _options, _bindings, _saves, _import) = (session, input, options, bindings, saves, importOriginal);
        _menu = new OptionsMenu(options, bindings, saves, this, art);
        _art = art;
        if (art != null) art.Ended = text => { if (_mode == Mode.Menu) _menu.Tell(text); else Tell(text, 6000); };
        input.EngineAction = a => _toDo.Enqueue(() => Do(a));
        input.PointerMoved = (x, y) => _toDo.Enqueue(() => MovePointer?.Invoke(Place.ToWindow(x, y)));
    }

    /// <summary>The gamepad has moved the pointer to a place in the window.</summary>
    public Action<(int X, int Y)>? MovePointer { get; set; }

    public bool IsMenuOpen => _mode == Mode.Menu;
    public MenuView? Menu => _mode == Mode.Menu ? _menu.View() : null;
    /// <summary>A line to show over the game, or null.</summary>
    public string? Notice => _mode == Mode.WaitsForPress ? "Loaded. Hold a direction if you want to, then press any button to go on." : _now < _noticeUntil ? _notice : null;
    public EngineOptions Options => _options;

    public void Resize(int width, int height) => (_width, _height) = (Math.Max(1, width), Math.Max(1, height));
    /// <summary>Where the game's picture is in the window.</summary>
    public Placement Place => Placement.For(_width, _height, _options.Scaling);
    /// <summary>Where the engine's menu is: always as large as it fits.</summary>
    public Placement MenuPlace => Placement.For(_width, _height, Scaling.Fit);

    /// <summary>Shows a line for a while. From any thread.</summary>
    public void Tell(string text, long time = NoticeTime) => _toDo.Enqueue(() => (_notice, _noticeUntil) = (text, _now + time));

    public void DisplayChanges() => _focusFrom = _now + DisplayChangeTime;

    // ---- Every picture ----

    /// <param name="active">The window has the focus.</param>
    public void Update(long now, bool active)
    {
        _now = now;
        _art?.Update(now);
        _session.SmoothMovement = _options.SmoothMovement;
        _session.Rules = _options.Rules;
        _session.Speed = _options.GameSpeed;
        _session.Jumping = (_options.JumpBuffer, _options.JumpGrace, _options.AirControl);
        if (_togglesOf != _options.Version)
        {
            _togglesOf = _options.Version;
            var toggles = EngineOptions.Toggleable.Where(_options.IsToggle).ToHashSet();
            if (!toggles.SetEquals(_toggles)) { _toggles = toggles; _session.Send(i => i.Toggles(toggles)); }
        }
        while (_toDo.TryDequeue(out var what)) what();
        KeepTips();
        if (_active && !active)
        {
            _keys.Clear();
            _mouse = 0;
            if (now >= _focusFrom) _enterIsForDisplay = false; // its release goes to another window
        }
        _active = active;
        _everActive |= active;
        // The scripts stop without the focus and skip the running scene when it comes back, as in the original. The window's first one is
        // not a return, and neither is what happens while the engine's menu is open or the display changes.
        if (!_everActive || _mode != Mode.Playing || now < _focusFrom) return;
        if (!_focusSent) _focusSent = _hadFocus = active;
        if (active != _hadFocus) { _hadFocus = active; _session.Send(i => i.Focus(active)); }
    }
    bool _hadFocus;
    int _togglesOf = -1;
    HashSet<GameAction> _toggles = [];

    // ---- The player's devices ----

    /// <summary>Alt+Enter changes to full screen and back, once for each press. Nothing of it reaches the game or the menu, where Enter confirms.</summary>
    public void KeyDown(int key, bool shift = false, bool control = false, bool alt = false)
    {
        if (key == Enter && (alt || _enterIsForDisplay))
        {
            if (!_enterIsForDisplay) _options.FullScreen = !_options.FullScreen;
            _enterIsForDisplay = true;
            _charactersToGame = false; // the character that Windows makes of it comes next
            return;
        }
        bool repeat = !_keys.Add(key);
        _charactersToGame = _mode == Mode.Playing;
        if (_mode == Mode.Playing) _menu.PadLast = false;
        switch (_mode)
        {
            case Mode.Playing: _session.Send(i => i.Key(key, true, shift, control)); break;
            case Mode.WaitsForPress: if (!repeat) Press(_bindings.ActionOfKey(key), IsDirectionKey(key)); break;
            case Mode.Menu: if (_menu.IsCapturing) { if (!repeat) _menu.CaptureKey(key); } else MenuKey(key, repeat); break;
        }
    }

    public void KeyUp(int key)
    {
        if (key == Enter && _enterIsForDisplay) { _enterIsForDisplay = false; return; }
        _keys.Remove(key);
        if (_mode == Mode.Playing) _session.Send(i => i.Key(key, false));
    }

    /// <summary>A character that Windows made of the last key. True: the game gets it.</summary>
    public bool Character(char c)
    {
        if (_mode != Mode.Playing || !_charactersToGame) return false;
        _session.Send(i => i.Character(c));
        return true;
    }

    void MenuKey(int key, bool repeat)
    {
        _menu.PadLast = false;
        switch (key)
        {
            case UpKey: _menu.Move(-1); return;
            case DownKey: _menu.Move(1); return;
            case LeftKey: _menu.Change(-1); return;
            case RightKey: _menu.Change(1); return;
            case PageUp: _menu.Scroll(-OptionsMenu.RowsShown); return;
            case PageDown: _menu.Scroll(OptionsMenu.RowsShown); return;
        }
        if (repeat) return;
        if (key is Enter or Space) _menu.Choose();
        else if (key == Escape) _menu.Back();
        else if (key == Delete) _menu.Remove();
        else if (_bindings.ActionOfKey(key) == GameAction.EngineMenu) GoOn();
    }

    /// <summary>The mouse as it is now, in the window's pixels.</summary>
    public void Mouse(int x, int y, MouseButtons down, int wheel = 0)
    {
        bool moved = (x, y) != _mouseAt;
        var changed = down ^ _mouse;
        (_mouseAt, _mouse) = ((x, y), down);
        if (_mode == Mode.Playing)
        {
            var (gx, gy) = Place.ToGame(x, y);
            if (moved) _session.Send(i => i.MouseMove(gx, gy));
            if ((changed & MouseButtons.Left) != 0) _session.Send(i => i.MouseButton(1, (down & MouseButtons.Left) != 0, gx, gy));
            if ((changed & MouseButtons.Right) != 0) _session.Send(i => i.MouseButton(2, (down & MouseButtons.Right) != 0, gx, gy));
            return;
        }
        var pressed = changed & down;
        if (_mode == Mode.WaitsForPress) { if (pressed != 0) Press(null, false); return; }
        var (mx, my) = MenuPlace.ToPicture(x, y);
        if (moved) _menu.PointAt(mx, my);
        if (wheel != 0) _menu.Scroll(-Math.Sign(wheel));
        if (pressed != 0) { _menu.PadLast = false; _menu.Click(mx, my, right: (pressed & MouseButtons.Right) != 0); }
    }

    /// <summary>The gamepad as it is now; nothing pressed when there is none or the window is not in front.</summary>
    public void Pad(PadState state, PadStyle style)
    {
        _padReader.DeadZone = _options.DeadZone / 100f;
        var down = _padReader.Read(state);
        var pressed = down & ~_pad;
        _pad = down;
        if (pressed != 0) { _menu.Style = style; _menu.PadLast = true; }
        long now = _now;
        switch (_mode)
        {
            case Mode.Playing: if (down != 0 || pressed != 0 || !_padQuiet) _session.Send(i => i.Pad(down, now)); _padQuiet = down == 0; break;
            case Mode.WaitsForPress:
                foreach (var input in GameInput.Each(pressed)) { var a = _bindings.ActionOf(input); Press(a, a is GameAction.Left or GameAction.Right or GameAction.Up or GameAction.Down); if (_mode != Mode.WaitsForPress) break; }
                break;
            case Mode.Menu: MenuPad(down, pressed); break;
        }
    }
    bool _padQuiet = true;

    void MenuPad(PadInput down, PadInput pressed)
    {
        const PadInput Ways = PadInput.DPadUp | PadInput.StickUp | PadInput.DPadDown | PadInput.StickDown | PadInput.DPadLeft | PadInput.StickLeft | PadInput.DPadRight | PadInput.StickRight;
        if (_menu.IsCapturing) { foreach (var input in GameInput.Each(pressed)) { _menu.CapturePad(input); break; } return; }
        var acts = pressed;
        if (pressed != 0) _padRepeatAt = _now + RepeatAfter;
        else if ((down & Ways) != 0 && _now >= _padRepeatAt) { acts = down & Ways; _padRepeatAt = _now + RepeatEvery; }
        if ((acts & (PadInput.DPadUp | PadInput.StickUp)) != 0) _menu.Move(-1);
        else if ((acts & (PadInput.DPadDown | PadInput.StickDown)) != 0) _menu.Move(1);
        else if ((acts & (PadInput.DPadLeft | PadInput.StickLeft)) != 0) _menu.Change(-1);
        else if ((acts & (PadInput.DPadRight | PadInput.StickRight)) != 0) _menu.Change(1);
        else if ((acts & PadInput.A) != 0) _menu.Choose();
        else if ((acts & (PadInput.B | PadInput.Back)) != 0) _menu.Back();
        else if ((acts & PadInput.Y) != 0) _menu.Remove();
        else if ((acts & PadInput.Start) != 0 || GameInput.Each(acts).Any(i => _bindings.ActionOf(i) == GameAction.EngineMenu)) GoOn();
    }

    bool IsDirectionKey(int key) => new[] { GameAction.Left, GameAction.Right, GameAction.Up, GameAction.Down }.Any(a => _bindings.KeysOf(a).Contains(key) || _bindings.KeysOf(a).Count == 0 && GameKeyOf(a) == key);

    /// <summary>After loading the game waits, so that the player can take hold of the controls first.</summary>
    void Press(GameAction? action, bool isDirection)
    {
        if (isDirection) return;
        if (action == GameAction.EngineMenu) OpenMenu();
        else Play(takeOver: true);
    }

    // ---- The engine's own actions ----

    void Do(GameAction action)
    {
        if (_mode != Mode.Playing) return;
        switch (action)
        {
            case GameAction.EngineMenu: OpenMenu(); break;
            case GameAction.QuickSave: Save(SaveSlot.Quick, fromMenu: false); break;
            case GameAction.Hint: Hint(); break;
            case GameAction.QuickLoad:
                var slot = _saves.Read(SaveSlot.Quick);
                if (slot.Game == null) Tell(slot.Problem ?? "There is no quick save yet.");
                else Load(slot, e => Tell(e));
                break;
        }
    }

    public void OpenMenu(string message = "")
    {
        _session.Hold(true);
        _mode = Mode.Menu;
        _menu.Open(message);
    }

    /// <summary>A gamepad was plugged in or pulled out. When the one in use is gone, the game waits.</summary>
    public void PadChanged(string name, bool connected)
    {
        string text = connected ? $"Gamepad connected: {name}" : "The gamepad is gone.";
        if (!connected && _mode == Mode.Playing && _menu.PadLast) OpenMenu(text);
        else if (_mode == Mode.Menu) _menu.Tell(text);
        else Tell(text);
    }

    public void GoOn() => Play(takeOver: false);

    void Play(bool takeOver)
    {
        _mode = Mode.Playing;
        _charactersToGame = false;
        int[] keys = [.. _keys];
        var pad = _pad;
        _padQuiet = false;
        _session.Send(i => i.Resume(keys, pad, takeOver));
        _session.Hold(false);
    }

    void IMenuHost.SaveTo(int slot) => Save(slot, fromMenu: true);

    void Save(int slot, bool fromMenu)
    {
        string name = slot == SaveSlot.Quick ? "Quick save" : $"Slot {slot}";
        bool answered = false;
        _session.Save((game, problem) =>
        {
            answered = true;
            if (game != null) try { _saves.Write(slot, game); } catch (SaveProblemException e) { problem = e.Message; }
            string text = problem ?? $"{name}: saved.";
            _toDo.Enqueue(() => { if (_mode == Mode.Menu) _menu.Saved(text); else (_notice, _noticeUntil) = (text, _now + NoticeTime); });
        });
        if (!fromMenu) return;
        // The game stands still. If it stands in the middle of a fade, it has to go on to the end of it.
        _menu.Tell("Saving ...");
        long until = Environment.TickCount64 + 300;
        while (!Volatile.Read(ref answered) && Environment.TickCount64 < until) Thread.Sleep(2);
        if (!answered) { GoOn(); Tell("It will be saved as soon as this change of scene is over."); }
    }

    void IMenuHost.LoadFrom(SaveSlot slot) => Load(slot, e => _menu.Tell(e));

    void Load(SaveSlot slot, Action<string> failed) => _session.Load(slot.Game!, problem => _toDo.Enqueue(() =>
    {
        if (problem != null) { failed(problem); return; }
        _session.Hold(true);
        _mode = Mode.WaitsForPress;
    }));

    string IMenuHost.ImportOriginal() => _import();

    void IMenuHost.GoToLocation(int location)
    {
        _session.Do(m => m.GoToLocation(location));
        GoOn();
    }

    public int GameKeyOf(GameAction action) => _input.KeyOf(action);

    // ---- Captions (M6) ----

    Captioning? _captioning;

    /// <summary>Captions, given by the program at start; the maker of the words, when Whisper may be used.</summary>
    public void UseCaptions(Captioning captioning, CaptionMaker? maker, Func<bool> hasWhisper)
    {
        _captioning = captioning;
        (_menu.Captioning, _menu.CaptionMaker, _menu.HasWhisper) = (captioning, maker, hasWhisper);
        if (maker != null) maker.Ended = text => _toDo.Enqueue(() => { if (_mode == Mode.Menu) _menu.Tell(text); else Tell(text, 6000); });
    }

    /// <summary>The caption to show now, while the game plays.</summary>
    public string? Caption => _options.Captions && _mode == Mode.Playing ? _captioning?.Now(Environment.TickCount64) : null;

    // ---- Tips (M6) ----

    const long ShowMeTime = 2500, NudgeAfter = 120_000, LookEvery = 5000, SameTipFor = 90_000;
    Tips _tips = new();
    TipStep? _tipShown, _watched;
    int _tipLevel;
    long _tipAt, _watchedSince, _lookAt, _markUntil;
    bool _nudged;
    (int X, int Y)? _mark;

    /// <summary>Our tips (tips.txt next to the program), given by the program at start; and why there are none if so.</summary>
    public void UseTips(Tips tips, string? problem) { _tips = tips; (_menu.Tips, _menu.TipsProblem) = (tips, problem); }

    /// <summary>"Show me": a place in the picture of 800 x 600 to mark, while the game waits.</summary>
    public (int X, int Y)? Mark => _now < _markUntil ? _mark : null;

    void IMenuHost.Hint() { GoOn(); Hint(); }

    void Hint()
    {
        if (!_options.Tips) { Tell("Tips are off. They can be switched on in the engine options, under Tips."); return; }
        _session.Do(m => { var place = TipPlace.Of(m); _toDo.Enqueue(() => ShowTip(place)); });
    }

    /// <summary>The first press gives a gentle nudge; pressing again for the same step tells more, and after the clearest a secret, if any.</summary>
    void ShowTip(TipPlace place)
    {
        var step = _tips.Choose(place);
        if (step == null) { Tell(_tips.LocationOf(place.Location) is { } l && l.Endings.Count > 0 ? "Nothing to do here: the ending depends on your pieces and the time." : "No tips here.", 4000); return; }
        var secrets = _tips.LocationOf(place.Location)?.Secrets ?? [];
        int most = secrets.Count > 0 ? 4 : 3;
        _tipLevel = step == _tipShown && _now - _tipAt < SameTipFor ? Math.Min(most, _tipLevel + 1) : 1;
        (_tipShown, _tipAt) = (step, _now);
        string text = _tipLevel == 4 ? "A secret, if you like: " + secrets[0] : step.Text(_tipLevel);
        Tell(text, 4000 + 60L * text.Length);
        if (_tipLevel == 3 && _options.ShowMe && step.Show is { } at)
        {
            (_mark, _markUntil) = ((ArcadeAmerica.Engine.ReferenceComposer.OriginX + at.X, ArcadeAmerica.Engine.ReferenceComposer.OriginY + at.Y), _now + ShowMeTime);
            _session.Hold(true);
        }
    }

    /// <summary>Called in every Update: ends a "show me" pause, and gives quiet nudges.</summary>
    void KeepTips()
    {
        if (_markUntil != 0 && _now >= _markUntil) { _markUntil = 0; if (_mode == Mode.Playing) _session.Hold(false); }
        if (!_options.Tips || !_options.QuietNudges || _mode != Mode.Playing || _now < _lookAt) return;
        _lookAt = _now + LookEvery;
        _session.Do(m => { var place = TipPlace.Of(m); _toDo.Enqueue(() => Watch(place)); });
    }

    void Watch(TipPlace place)
    {
        var step = _tips.Choose(place);
        if (step != _watched) { (_watched, _watchedSince, _nudged) = (step, _now, false); return; }
        if (step == null || _nudged || _now - _watchedSince < NudgeAfter || _now < _noticeUntil) return;
        _nudged = true;
        Tell(step.Nudge, 5000);
    }
}
