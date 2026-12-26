using ArcadeAmerica.Engine;

namespace ArcadeAmerica.Shell;

/// <summary>A line of the engine's menu as the player sees it.</summary>
public sealed record MenuRow(string Label, string Value, string Hint, bool IsChoice, SaveSlot? Slot);

/// <summary>The engine's menu at one moment, for the window to draw.</summary>
public sealed record MenuView(string Title, IReadOnlyList<MenuRow> Rows, int Selected, int First, string Message, string Footer, SmallPicture? Picture);

/// <summary>What the menu can have done. Everything here happens while the game stands still.</summary>
public interface IMenuHost
{
    void GoOn();
    void SaveTo(int slot);
    void LoadFrom(SaveSlot slot);
    /// <summary>Takes over the saved games of the original. Returns what to tell the player.</summary>
    string ImportOriginal();
    /// <summary>The key the game's scripts expect for an action, 0 when there is none now.</summary>
    int GameKeyOf(GameAction action);
    /// <summary>Opens a location at its first room (1 Alcatraz to 11 Woodstock).</summary>
    void GoToLocation(int location);
    /// <summary>Goes back to the game and shows a tip for where the player is.</summary>
    void Hint() { }
}

/// <summary>
/// The engine's own menu. It looks different from the game's on purpose, and is drawn over the game while the game stands still. It knows
/// nothing of the window: places are in a picture of 800 x 600 (see the constants), and everything can be reached with keys, gamepad or mouse.
/// </summary>
public sealed class OptionsMenu(EngineOptions options, Bindings bindings, SaveFolder saves, IMenuHost host, HdArt? art = null)
{
    public const int Left = 90, Right = 710, RowsTop = 112, RowHeight = 34, RowsShown = 10, PictureLeft = 540, PictureTop = 120;

    enum Page { Main, Save, Load, Display, HdPictures, Sound, Text, Controls, PadButtons, Keys, Easier, Locations, Tips, TipsOf }
    sealed record Entry(string Label, string Value = "", string Hint = "", Action? Choose = null, Action<int>? Change = null, Action? Clear = null, SaveSlot? Slot = null);

    readonly Dictionary<Page, int> _places = [];
    Page _page;
    IReadOnlyList<Entry> _entries = [];
    IReadOnlyList<SaveSlot> _slots = [];
    int _selected, _first, _overwrite = -1;
    string _message = "";
    GameAction? _capture;
    bool _capturePad;
    PadStyle _style;
    bool _padLast;

    public bool IsCapturing => _capture != null;
    /// <summary>The buttons' names on the gamepad in use.</summary>
    public PadStyle Style { get => _style; set { if (_style != value) { _style = value; Build(); } } }
    /// <summary>The player used the gamepad last, so the hints name its buttons.</summary>
    public bool PadLast { get => _padLast; set => _padLast = value; }

    public void Open(string message = "") { (_page, _selected, _capture) = (Page.Main, 0, null); _places.Clear(); Go(Page.Main); _message = message; }

    void Go(Page page)
    {
        _places[_page] = _selected;
        _page = page;
        _overwrite = -1;
        _message = "";
        if (page is Page.Save or Page.Load) _slots = saves.ReadAll();
        if (page is Page.Display or Page.HdPictures) art?.Look();
        Build();
        _selected = Math.Min(_places.GetValueOrDefault(page), _entries.Count - 1);
        _first = 0;
        Show();
    }

    public MenuView View()
    {
        string a = InputNames.Of(PadInput.A, _style), b = InputNames.Of(PadInput.B, _style), y = InputNames.Of(PadInput.Y, _style);
        if (_page == Page.HdPictures) Build(); // the numbers go up while one looks at them
        var now = _entries[_selected];
        string footer = IsCapturing ? (_padLast && !_capturePad ? "" : "Esc: cancel")
            : _padLast ? $"{a}: choose   {b}: back{(now.Change != null ? "   Left/right: change" : "")}{(now.Clear != null ? $"   {y}: remove" : "")}"
            : $"Enter: choose   Esc: back{(now.Change != null ? "   Left/right: change" : "")}{(now.Clear != null ? "   Delete: remove" : "")}";
        string title = _page switch
        {
            Page.Main => "Engine options", Page.Save => "Save the game", Page.Load => "Load a saved game", Page.PadButtons => "Gamepad buttons", Page.Keys => "Keyboard", Page.HdPictures => "HD pictures", Page.Easier => "Easier play", Page.Locations => "Go to a location", Page.TipsOf => _tipsOf?.Name ?? "Tips", _ => _page.ToString(),
        };
        return new MenuView(title, [.. _entries.Select(e => new MenuRow(e.Label, e.Value, e.Hint, e.Change != null, e.Slot))], _selected, _first, _message, footer, now.Slot?.Game?.Picture);
    }

    // ---- What the player does ----

    public void Move(int by)
    {
        if (IsCapturing) return;
        Select((_selected + by + _entries.Count) % _entries.Count);
    }

    void Select(int at)
    {
        if (at == _selected) return;
        (_selected, _overwrite, _message) = (at, -1, "");
        Show();
    }

    void Show() => _first = Math.Clamp(_first, Math.Max(0, _selected - RowsShown + 1), _selected);

    public void Change(int by) { if (!IsCapturing && _entries[_selected].Change is { } change) { _message = ""; change(by); Build(); } }

    public void Choose()
    {
        if (IsCapturing) return;
        var e = _entries[_selected];
        if (e.Choose != null) e.Choose();
        else if (e.Change != null) Change(1);
    }

    public void Remove() { if (!IsCapturing && _entries[_selected].Clear is { } clear) { _message = ""; clear(); Build(); } }

    public void Back()
    {
        if (IsCapturing) { _capture = null; _message = ""; }
        else if (_page == Page.Main) host.GoOn();
        else Go(_page is Page.PadButtons or Page.Keys ? Page.Controls : _page == Page.HdPictures ? Page.Display : _page == Page.Locations ? Page.Easier : _page == Page.TipsOf ? Page.Tips : Page.Main);
    }

    static int? RowAt(int x, int y) => x >= Left && x < Right && y >= RowsTop && y < RowsTop + RowsShown * RowHeight ? (y - RowsTop) / RowHeight : null;

    /// <summary>The mouse has moved to a place in the picture of 800 x 600.</summary>
    public void PointAt(int x, int y) { if (!IsCapturing && RowAt(x, y) is { } row && _first + row < _entries.Count) Select(_first + row); }

    public void Click(int x, int y, bool right)
    {
        if (IsCapturing) return;
        if (RowAt(x, y) is not { } row || _first + row >= _entries.Count) { if (right) Back(); return; }
        Select(_first + row);
        if (!right) Choose(); else if (_entries[_selected].Change != null) Change(-1); else Back();
    }

    public void Scroll(int rows)
    {
        if (IsCapturing) return;
        _first = Math.Clamp(_first + rows, 0, Math.Max(0, _entries.Count - RowsShown));
        _selected = Math.Clamp(_selected, _first, Math.Min(_entries.Count, _first + RowsShown) - 1);
    }

    /// <summary>A key or button while the menu waits for one.</summary>
    public void CaptureKey(int key)
    {
        const int Escape = 0x1B;
        if (_capture is not { } action) return;
        if (key == Escape) { Back(); return; }
        if (_capturePad) return;
        if (action != GameAction.EngineMenu && bindings.KeysOf(GameAction.EngineMenu) is [var only] && only == key) { _message = $"{InputNames.OfKey(key)} is the only key for this menu. Choose another one."; return; }
        Bound(action, bindings.BindKey(action, key), InputNames.OfKey(key));
    }

    public void CapturePad(PadInput input)
    {
        if (_capture is not { } action || !_capturePad) return;
        if (action != GameAction.EngineMenu && bindings.PadOf(GameAction.EngineMenu) is [var only] && only == input) { _message = $"{InputNames.Of(input, _style)} is the only button for this menu. Choose another one."; return; }
        Bound(action, bindings.Bind(action, input), InputNames.Of(input, _style));
    }

    void Bound(GameAction action, GameAction? before, string name)
    {
        _capture = null;
        _message = before is { } other ? $"{name} now belongs to \"{InputNames.Of(action)}\" and no longer to \"{InputNames.Of(other)}\"." : $"{name} now belongs to \"{InputNames.Of(action)}\".";
        Build();
    }

    // ---- The pages ----

    void Build() => _entries = _page switch
    {
        Page.Save => Slots(save: true), Page.Load => Slots(save: false), Page.Display => Display(), Page.HdPictures => HdPictures(), Page.Sound => Sound(), Page.Text => Text(), Page.Controls => Controls(), Page.PadButtons => PadButtons(), Page.Keys => Keys(), Page.Easier => Easier(), Page.Locations => Locations(), Page.Tips => TipsPage(), Page.TipsOf => TipsOfPage(), _ => Main(),
    };

    Entry Leave() => new("Back", Choose: Back);
    static string OnOff(bool on) => on ? "On" : "Off";
    static T Next<T>(T now, int by) where T : struct, Enum { var all = Enum.GetValues<T>(); return all[(Array.IndexOf(all, now) + by + all.Length) % all.Length]; }

    IReadOnlyList<Entry> Main() =>
    [
        new("Go on playing", Hint: "The game stands still while this menu is open.", Choose: host.GoOn),
        new("Save", Hint: "Saves this very moment, wherever you are.", Choose: () => Go(Page.Save)),
        new("Load", Hint: "Goes on from a saved moment. The game you are playing now is lost.", Choose: () => Go(Page.Load)),
        new("Display", Hint: "Full screen, size, smoothing, smooth movement, HD art, colour blindness and flashing.", Choose: () => Go(Page.Display)),
        new("Sound", Hint: "Louder speech, how loud music and effects are, and captions.", Choose: () => Go(Page.Sound)),
        new("Text", Hint: "Larger or plainer text, and colours in menus.", Choose: () => Go(Page.Text)),
        new("Controls", Hint: "Gamepad and keyboard.", Choose: () => Go(Page.Controls)),
        new("Easier play", Hint: "More time, lives and ammunition, no villains, any location. All off: the original game.", Choose: () => Go(Page.Easier)),
        new("Tips", Hint: "Help when you are stuck, in three steps, and every location's tips folded.", Choose: () => Go(Page.Tips)),
    ];

    IReadOnlyList<Entry> Slots(bool save)
    {
        var all = new List<Entry>();
        foreach (var slot in _slots)
        {
            string value = slot.Game is { } g ? $"{g.Place}" : slot.Problem != null ? "cannot be used" : "empty";
            string hint = slot.Game is { } game ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Saved on {game.SavedAt:d MMMM yyyy, HH:mm:ss}") : slot.Problem ?? (save ? "Nothing is saved here yet." : "");
            Action? choose = save ? () => SaveTo(slot) : slot.Game != null ? () => host.LoadFrom(slot) : () => _message = slot.Problem ?? "Nothing is saved here.";
            all.Add(new Entry(slot.Name, value, hint, choose, Slot: slot));
        }
        if (!save) all.Add(new Entry("Saves of the original", "", "Copies them to the game's own \"Restore saved game\". The original's file is only read.", () => _message = host.ImportOriginal()));
        all.Add(Leave());
        return all;
    }

    void SaveTo(SaveSlot slot)
    {
        if (!slot.IsEmpty && _overwrite != slot.Number) { _overwrite = slot.Number; _message = $"{slot.Name} is in use. Choose it again to replace it."; return; }
        _overwrite = -1;
        host.SaveTo(slot.Number);
    }

    /// <summary>A save that the menu asked for is done, or not.</summary>
    public void Saved(string message) { if (_page == Page.Save) { _slots = saves.ReadAll(); Build(); } _message = message; }
    public void Tell(string message) => _message = message;

    IReadOnlyList<Entry> Display() =>
    [
        new("Full screen", OnOff(options.FullScreen), "Alt+Enter does the same at any time.", Change: _ => options.FullScreen = !options.FullScreen),
        new("Size", options.Scaling == Scaling.Fit ? "As large as possible" : "Whole multiples", options.Scaling == Scaling.Fit ? "The proportions are always the original's." : "1x, 2x, 3x ... : every pixel is equally large, with more black around.",
            Change: by => options.Scaling = Next(options.Scaling, by)),
        new("Smoothing", options.Smoothing.ToString(), options.Smoothing switch
        {
            Smoothing.Smooth => "Soft edges at every size.", Smoothing.Sharp => "Clear edges at every size.", _ => "Soft only where the size is not a whole multiple.",
        }, Change: by => options.Smoothing = Next(options.Smoothing, by)),
        new("Smooth movement", OnOff(options.SmoothMovement), "Figures glide from step to step. How the game plays does not change.", Change: _ => options.SmoothMovement = !options.SmoothMovement),
        new("Colour blindness", options.ColourFilter switch { ColourFilter.RedWeak => "Red", ColourFilter.GreenWeak => "Green", ColourFilter.BlueWeak => "Blue", _ => "Off" }, options.ColourFilter switch
        {
            ColourFilter.RedWeak => "Colours easier to tell apart when red is hard to see (protanopia).", ColourFilter.GreenWeak => "Colours easier to tell apart when green is hard to see (deuteranopia, the most common).",
            ColourFilter.BlueWeak => "Colours easier to tell apart when blue and yellow are hard to see (tritanopia).", _ => "The original colours.",
        }, Change: by => options.ColourFilter = Next(options.ColourFilter, by)),
        new("Reduced flashing", OnOff(options.ReducedFlashing), options.ReducedFlashing ? "The whole picture never turns bright or dark suddenly: such changes take a quarter of a second." : "Flashes as in the original.", Change: _ => options.ReducedFlashing = !options.ReducedFlashing),
        .. art == null ? (Entry[])[] :
        [
            new("HD art", OnOff(options.HdArt), art.HasPictures ? "Finer pictures, made on this computer from your own game files." : "There are no HD pictures yet, so nothing changes. Make them under \"HD pictures\".", Change: _ => options.HdArt = !options.HdArt),
            new("HD edges", options.SoftHdEdges ? "Soft" : "Original", options.SoftHdEdges ? "HD figures without the stair steps and dots of the original's drawings." : "HD figures keep the outlines and dots of the original's drawings.", Change: _ => options.SoftHdEdges = !options.SoftHdEdges),
            new("HD pictures", art.IsMaking ? "being made" : art.HasPictures ? "" : "none yet", "See which parts of the game have HD pictures, and make them.", () => Go(Page.HdPictures)),
        ],
        Leave(),
    ];

    IReadOnlyList<Entry> HdPictures()
    {
        var parts = art!.State();
        bool complete = parts.All(p => p.All > 0 && p.Done >= p.All), found = art.HasWaifu2x;
        string hint = art.Problem ?? (art.IsMaking ? "Choose to stop. What is finished stays, and you can go on later." : complete ? "The whole game has HD pictures."
            : found ? "Takes minutes on a recent graphics card, much longer on an old one. You can play meanwhile."
            : "Needs the free program waifu2x. Unpack it into a folder \"waifu2x\" next to your ARCADE folder.");
        return
        [
            art.IsMaking ? new("Stop making pictures", "", hint, () => { art.Stop(); _message = "Stopping ..."; })
                : new(complete ? "Nothing is missing" : "Make the missing pictures", complete || found ? "" : "waifu2x not found", hint, () => { _message = complete ? "" : art.Make(); Build(); }),
            .. parts.Select(p => new Entry(p.Name, p.All == 0 ? "none" : p.Done >= p.All ? "complete" : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{p.Done} of {p.All}"),
                p.All > 0 && p.Done >= p.All ? "All of its pictures are there." : "Where a picture is missing, the game's own one is shown.")),
            Leave(),
        ];
    }

    IReadOnlyList<Entry> Sound()
    {
        static string Percent(int volume) => volume switch { 100 => "Original", 0 => "Off", _ => $"{volume} %" };
        static int Moved(int volume, int by) => (volume + by * EngineOptions.VolumeStep + 100 + EngineOptions.VolumeStep) % (100 + EngineOptions.VolumeStep);
        return
        [
            new("Speech", options.Speech.ToString(), options.Speech == Speech.Original ? "Talk is as loud as in the original." : "Talk is raised, and everything else goes down while somebody talks.", Change: by => options.Speech = Next(options.Speech, by)),
            new("Music", Percent(options.MusicVolume), "You hear the change when you go on playing.", Change: by => options.MusicVolume = Moved(options.MusicVolume, by)),
            new("Effects", Percent(options.EffectsVolume), "Everything that is neither talk nor music.", Change: by => options.EffectsVolume = Moved(options.EffectsVolume, by)),
            .. CaptionEntries(),
            Leave(),
        ];
    }

    IReadOnlyList<Entry> Text() =>
    [
        new("Text size", options.TextSize == 100 ? "Original" : $"up to {options.TextSize} %", "Each text grows as far as there is room for it.", Change: by => options.TextSize = Step(EngineOptions.TextSizes, options.TextSize, by)),
        new("Outline", OnOff(options.TextOutline), "A dark line around the letters.", Change: _ => options.TextOutline = !options.TextOutline),
        new("Letters", options.TextFont == TextFont.Original ? "Original" : "Plain", "Plain: simple letters instead of the game's own.", Change: by => options.TextFont = Next(options.TextFont, by)),
        new("Colour when pointed at", OnOff(options.HoverColour), "Menu entries light up under the mouse. The original does not do this.", Change: _ => options.HoverColour = !options.HoverColour),
        Leave(),
    ];

    static int Step(int[] all, int now, int by) => all[(Math.Max(0, Array.IndexOf(all, now)) + by + all.Length) % all.Length];

    IReadOnlyList<Entry> Controls() =>
    [
        new("Gamepad buttons", "", "See and change what each button does.", () => Go(Page.PadButtons)),
        new("Keyboard", "", "See and change the keys.", () => Go(Page.Keys)),
        new("Dead zone of the sticks", $"{options.DeadZone} %", "Larger if the figure walks by itself, smaller if the stick reacts late.",
            Change: by => options.DeadZone = Math.Clamp(options.DeadZone + by * EngineOptions.DeadZoneStep, EngineOptions.LeastDeadZone, EngineOptions.MostDeadZone)),
        .. EngineOptions.Toggleable.Select(a => new Entry(InputNames.Of(a), options.IsToggle(a) ? "Press once" : "Hold",
            options.IsToggle(a) ? "Press once to hold it, and once more to let go." : "Held as long as you hold the key or button, as in the original.", Change: _ => options.SetToggle(a, !options.IsToggle(a)))),
        Leave(),
    ];

    void Capture(GameAction action, bool pad) => (_capture, _capturePad, _message) = (action, pad, $"Press the {(pad ? "button" : "key")} for \"{InputNames.Of(action)}\" now.");

    IReadOnlyList<Entry> PadButtons() =>
    [
        .. Bindings.All.Select(a => new Entry(InputNames.Of(a), bindings.PadOf(a).Count == 0 ? "-" : string.Join(" or ", bindings.PadOf(a).Select(p => InputNames.Of(p, _style))),
            $"Up to {Bindings.MostPerAction} buttons. In menus, {InputNames.Of(PadInput.A, _style)} always chooses.", () => Capture(a, pad: true),
            Clear: a == GameAction.EngineMenu ? null : () => bindings.Clear(a))),
        new Entry("Back to the usual buttons", Choose: () => { bindings.ResetPad(); Build(); _message = "All buttons are as at the beginning."; }),
        Leave(),
    ];

    string KeyNames(GameAction action)
    {
        if (bindings.KeysOf(action) is { Count: > 0 } keys) return string.Join(" or ", keys.Select(InputNames.OfKey));
        return Bindings.IsEngineAction(action) ? "-" : host.GameKeyOf(action) is > 0 and var key ? InputNames.OfKey(key) : "the game's key";
    }

    IReadOnlyList<Entry> Keys() =>
    [
        .. Bindings.All.Select(a => new Entry(InputNames.Of(a), KeyNames(a),
            Bindings.IsEngineAction(a) ? "A key of the engine, not of the game." : bindings.KeysOf(a).Count > 0 ? "Your key. Remove it to have the game's own one again." : "The game's own key.", () => Capture(a, pad: false),
            Clear: a == GameAction.EngineMenu || bindings.KeysOf(a).Count == 0 ? null : () => bindings.ClearKeys(a))),
        new Entry("Back to the usual keys", Choose: () => { bindings.ResetKeys(); Build(); _message = "All keys are as at the beginning."; }),
        Leave(),
    ];

    // ---- Easier play (M6): every switch is off at first, and with all of them off the game is the original ----

    static string Supplies(Supply s) => s switch { Supply.Generous => "Generous", Supply.Unlimited => "Unlimited", _ => "Normal" };
    static string SupplyHint(Supply s, string what) => s switch
    {
        Supply.Generous => $"Only every second {what} counts.", Supply.Unlimited => $"No {what} counts.", _ => "As in the original.",
    };

    IReadOnlyList<Entry> Easier() =>
    [
        new("Countdown", options.Countdown.ToString(), options.Countdown switch
        {
            Countdown.Slower => "The clock of each location runs at half speed.", Countdown.Off => "The clock of each location stands still. The show at Woodstock still waits for nobody.", _ => "As in the original: ten minutes for each location.",
        }, Change: by => options.Countdown = Next(options.Countdown, by)),
        new("Lives", Supplies(options.Lives), SupplyHint(options.Lives, "lost life"), Change: by => options.Lives = Next(options.Lives, by)),
        new("Ammunition", Supplies(options.Ammunition), SupplyHint(options.Ammunition, "shot"), Change: by => options.Ammunition = Next(options.Ammunition, by)),
        new("Health", Supplies(options.Health), SupplyHint(options.Health, "hit"), Change: by => options.Health = Next(options.Health, by)),
        new("Villains", options.VillainsOff ? "Off" : "On", options.VillainsOff ? "The original's own hidden setting: most enemies stay away. Takes effect in the next room." : "As in the original.", Change: _ => options.VillainsOff = !options.VillainsOff),
        new("Early jumps", OnOff(options.JumpBuffer), "A jump pressed a moment before landing still happens when you land.", Change: _ => options.JumpBuffer = !options.JumpBuffer),
        new("Late jumps", OnOff(options.JumpGrace), "A jump pressed a moment after walking off an edge still jumps from the edge.", Change: _ => options.JumpGrace = !options.JumpGrace),
        new("Steering in the air", options.AirControl == 100 ? "Original" : $"{options.AirControl} %", options.AirControl == 100 ? "As in the original." : "Left and right carry you further while jumping or falling.",
            Change: by => options.AirControl = Step(EngineOptions.AirControls, options.AirControl, by)),
        new("Game speed", options.GameSpeed == 100 ? "Original" : $"{options.GameSpeed} %", options.GameSpeed == 100 ? "As fast as the original." : "Everything in the game moves slower. Sounds and music keep their own speed.",
            Change: by => options.GameSpeed = Step(EngineOptions.GameSpeeds, options.GameSpeed, by)),
        new("Go to a location", "", "Starts any location at its first room.", () => Go(Page.Locations)),
        Leave(),
    ];

    IReadOnlyList<Entry> Locations() =>
    [
        .. ArcadeAmerica.Engine.Machine.LocationNames.Select((name, i) => new Entry(name, "", i == 10 ? "The end of the trip: one of the three endings." : "Your lives, score and pieces stay as they are; from the menu it is a new game.",
            () => host.GoToLocation(i + 1))),
        Leave(),
    ];

    // ---- Tips (M6): off at first; our own words from tips.txt ----

    /// <summary>The tips the menu shows, and why there are none if so.</summary>
    public Tips Tips { get; set; } = new();
    public string? TipsProblem { get; set; }
    TipLocation? _tipsOf;
    readonly Dictionary<object, int> _revealed = [];

    IReadOnlyList<Entry> TipsPage() =>
    [
        new("Tips", OnOff(options.Tips), TipsProblem ?? (options.Tips ? $"The tip key ({KeyNames(GameAction.Hint)}) or \"Tip for here\" helps where you are. Press again for more." : "No help: the original game."),
            Change: _ => options.Tips = !options.Tips),
        .. options.Tips ? (Entry[])
        [
            new("Tip for here", "", "Goes back to the game and shows a tip for where you are. Choose it again for a clearer one.", host.Hint),
            new("Show me", OnOff(options.ShowMe), options.ShowMe ? "The clearest tip also marks the place for a moment, and the game waits." : "Tips are words only.", Change: _ => options.ShowMe = !options.ShowMe),
            new("Quiet nudges", OnOff(options.QuietNudges), options.QuietNudges ? "When you seem stuck for two minutes, a gentle nudge appears by itself." : "Tips only when you ask.", Change: _ => options.QuietNudges = !options.QuietNudges),
        ] : [],
        .. Tips.Pages().Select(p => new Entry(p.Main.Name, "", "Every step of this location, folded: choose a step to unfold it a little more.", () => { _tipsOf = p.Main; Go(Page.TipsOf); })),
        Leave(),
    ];

    IReadOnlyList<Entry> TipsOfPage()
    {
        var main = _tipsOf!;
        var all = new List<Entry>();
        foreach (var location in Tips.Pages().First(p => p.Main == main) is var page ? [page.Main, .. page.Sides] : (IEnumerable<TipLocation>)[])
            foreach (var step in location.Steps)
            {
                int level = _revealed.GetValueOrDefault(step);
                string name = (location == main ? "" : location.Name + (step.When.Count > 0 ? ", " : "")) + StepName(step);
                all.Add(new Entry(name, level == 0 ? "folded" : $"{level} of 3", level == 0 ? "Choose to see a gentle tip." : step.Text(level),
                    () => { _revealed[step] = Math.Min(3, level + 1); Build(); }));
            }
        foreach (var secret in main.Secrets)
        {
            bool open = _revealed.ContainsKey(secret);
            all.Add(new Entry("A secret", open ? "" : "folded", open ? secret : "Something hidden, not needed to finish. Choose to see it.", () => { _revealed[secret] = 1; Build(); }));
        }
        foreach (var (ending, i) in main.Endings.Select((e, i) => (e, i)))
        {
            bool open = _revealed.ContainsKey(ending);
            all.Add(new Entry($"Ending {i + 1}", open ? "" : "folded", open ? ending : "Choose to see how to reach it.", () => { _revealed[ending] = 1; Build(); }));
        }
        all.Add(Leave());
        return all;
    }

    static string StepName(TipStep step)
    {
        var parts = new List<string>();
        foreach (var c in step.When)
            parts.Add(c.Kind switch
            {
                "room" => c.Values.Length > 3 ? "Anywhere" : (c.Values.Length == 1 ? "Room " : "Rooms ") + string.Join(", ", c.Values.Select(v => v + 1)),
                "piece" => c.Values[0] == 0 ? "piece not found" : "with the piece",
                _ => "later",
            });
        return parts.Count == 0 ? "The way through" : string.Join(", ", parts.Distinct());
    }

    // ---- Captions (M6) ----

    /// <summary>What the captions entries show; none in tests that do not need them.</summary>
    public Captioning? Captioning { get; set; }
    public CaptionMaker? CaptionMaker { get; set; }
    public Func<bool>? HasWhisper { get; set; }

    IEnumerable<Entry> CaptionEntries()
    {
        int words = Captioning?.WithWords ?? 0;
        bool whisper = HasWhisper?.Invoke() == true, making = CaptionMaker?.IsMaking == true;
        string what = words > 0 ? $"Who speaks, and the words of {words} clips from your captions file." : whisper ? "Who speaks. For the words too, choose \"Make captions\"." :
            "Who speaks. The words need Whisper (a folder \"whisper...\" with whisper-cli.exe and a model, next to the program), which is not there.";
        yield return new("Captions", OnOff(options.Captions), options.Captions ? what : "No captions, as in the original. " + what, Change: _ => options.Captions = !options.Captions);
        if (whisper || making)
            yield return new("Make captions", making ? $"{CaptionMaker!.Done} of {CaptionMaker.All}" : "",
                making ? "Whisper is writing the words on this computer. Choose to stop; it goes on later where it stopped." :
                $"Whisper writes the words of every speech into {Captioning?.WordsPath ?? Captioning.WordsFile}, on this computer. Correct it with any text editor.",
                () => { if (CaptionMaker!.IsMaking) CaptionMaker.Stop(); else if (!CaptionMaker.Start()) _message = CaptionMaker.Problem ?? ""; Build(); });
    }
}
