namespace ArcadeAmerica.Shell;

/// <summary>What the player can do. The first group goes to the game's scripts as keys, the last three are the engine's own.</summary>
public enum GameAction { Left, Right, Up, Down, Jump, Shoot, Pull, Special, Confirm, Skip, Back, Pause, EngineMenu, QuickSave, QuickLoad, Hint }

/// <summary>
/// Which keys and gamepad buttons belong to an action. Each input belongs to one action only: giving it to another one takes it away from
/// the first. An action without keys of its own keeps the game's key, which the original's "Customize Keyboard" can change.
/// </summary>
public sealed class Bindings
{
    public const int MostPerAction = 2;
    const string KeyPrefix = "Key.", PadPrefix = "Pad.", Nothing = "none";

    public static readonly IReadOnlyList<GameAction> All = Enum.GetValues<GameAction>();

    static readonly Dictionary<GameAction, PadInput[]> UsualPad = new()
    {
        [GameAction.Left] = [PadInput.DPadLeft, PadInput.StickLeft], [GameAction.Right] = [PadInput.DPadRight, PadInput.StickRight],
        [GameAction.Up] = [PadInput.DPadUp, PadInput.StickUp], [GameAction.Down] = [PadInput.DPadDown, PadInput.StickDown],
        [GameAction.Jump] = [PadInput.A], [GameAction.Shoot] = [PadInput.X, PadInput.RightTrigger], [GameAction.Pull] = [PadInput.B], [GameAction.Special] = [PadInput.Y],
        [GameAction.Confirm] = [PadInput.LeftShoulder], [GameAction.Skip] = [PadInput.RightShoulder], [GameAction.Back] = [PadInput.Back], [GameAction.Pause] = [],
        [GameAction.EngineMenu] = [PadInput.Start], [GameAction.QuickSave] = [], [GameAction.QuickLoad] = [], [GameAction.Hint] = [],
    };
    // The keys of the engine's own actions; the game's scripts use none of them. F10 = 0x79, F5 = 0x74, F9 = 0x78, F7 = 0x76 (the scripts use F1 to F3)
    static readonly Dictionary<GameAction, int[]> UsualKeys = new() { [GameAction.EngineMenu] = [0x79], [GameAction.QuickSave] = [0x74], [GameAction.QuickLoad] = [0x78], [GameAction.Hint] = [0x76] };

    readonly EngineOptions _options;
    readonly Dictionary<GameAction, PadInput[]> _pad = [];
    readonly Dictionary<GameAction, int[]> _keys = [];

    public Bindings(EngineOptions options)
    {
        _options = options;
        foreach (var action in All)
        {
            _pad[action] = Parse<PadInput>(options.Read(PadPrefix + action), s => Enum.TryParse(s, out PadInput p) && Enum.IsDefined(p) && p != 0 ? p : null) ?? UsualPad[action];
            _keys[action] = Parse<int>(options.Read(KeyPrefix + action), s => int.TryParse(s, out int k) && k is > 0 and < 256 ? k : null) ?? UsualKeys.GetValueOrDefault(action, []);
        }
    }

    static T[]? Parse<T>(string? text, Func<string, T?> one) where T : struct
    {
        if (text == null) return null;
        if (text == Nothing) return [];
        var all = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(one).ToList();
        return all.Contains(null) || all.Count == 0 ? null : [.. all.Select(v => v!.Value).Take(MostPerAction)]; // damaged: the usual ones
    }

    public static bool IsEngineAction(GameAction action) => action >= GameAction.EngineMenu;

    public IReadOnlyList<PadInput> PadOf(GameAction action) => _pad[action];
    /// <summary>The keys the player chose. None for the game's actions means: the game's own key.</summary>
    public IReadOnlyList<int> KeysOf(GameAction action) => _keys[action];
    public GameAction? ActionOf(PadInput input) => Find(_pad, input);
    public GameAction? ActionOfKey(int key) => Find(_keys, key);

    static GameAction? Find<T>(Dictionary<GameAction, T[]> all, T input)
    {
        foreach (var (action, inputs) in all) if (inputs.Contains(input)) return action;
        return null;
    }

    /// <summary>Adds an input to an action; the oldest goes when there are too many. Returns the action that has lost it, if any.</summary>
    public GameAction? Bind(GameAction action, PadInput input) => Bind(_pad, PadPrefix, action, input);
    public GameAction? BindKey(GameAction action, int key) => Bind(_keys, KeyPrefix, action, key);

    GameAction? Bind<T>(Dictionary<GameAction, T[]> all, string prefix, GameAction action, T input) where T : struct
    {
        var before = Find(all, input);
        if (before == action) return null;
        if (before is { } other) Change(all, prefix, other, [.. all[other].Where(i => !i.Equals(input))]);
        Change(all, prefix, action, [.. all[action].Append(input).TakeLast(MostPerAction)]);
        return before;
    }

    /// <summary>No gamepad button any more; for a key, the game's own one again.</summary>
    public void Clear(GameAction action) => Change(_pad, PadPrefix, action, []);
    public void ClearKeys(GameAction action) => Change(_keys, KeyPrefix, action, []);

    void Change<T>(Dictionary<GameAction, T[]> all, string prefix, GameAction action, T[] inputs) where T : struct
    {
        all[action] = inputs;
        _options.Set(prefix + action, inputs.Length == 0 ? Nothing : string.Join(' ', inputs));
    }

    public void ResetPad()
    {
        foreach (var action in All) { _pad[action] = UsualPad[action]; _options.Set(PadPrefix + action, ""); }
    }

    public void ResetKeys()
    {
        foreach (var action in All) { _keys[action] = UsualKeys.GetValueOrDefault(action, []); _options.Set(KeyPrefix + action, ""); }
    }
}

/// <summary>Names for the player.</summary>
public static class InputNames
{
    public static string Of(GameAction action) => action switch
    {
        GameAction.Pull => "Pull / belly bump", GameAction.Special => "Second action", GameAction.Confirm => "Confirm (Enter)", GameAction.Skip => "Skip scene (Space)",
        GameAction.Back => "Leave / back (Esc)", GameAction.Pause => "Pause the game", GameAction.EngineMenu => "Engine options", GameAction.QuickSave => "Quick save", GameAction.QuickLoad => "Quick load", GameAction.Hint => "Tip",
        _ => action.ToString(),
    };

    /// <summary>
    /// What stands on the buttons depends on the make. SDL tells of A, B, X and Y by their place, except on Nintendo's gamepads: there by the letter
    /// on the button (its hint SDL_GAMECONTROLLER_USE_BUTTON_LABELS, on by default), so they have their own names (M8; before, A was called B).
    /// </summary>
    public static string Of(PadInput input, PadStyle style = PadStyle.Xbox) => (input, style) switch
    {
        (PadInput.A, PadStyle.PlayStation) => "Cross", (PadInput.B, PadStyle.PlayStation) => "Circle", (PadInput.X, PadStyle.PlayStation) => "Square", (PadInput.Y, PadStyle.PlayStation) => "Triangle",
        (PadInput.LeftShoulder, PadStyle.PlayStation) => "L1", (PadInput.RightShoulder, PadStyle.PlayStation) => "R1", (PadInput.LeftTrigger, PadStyle.PlayStation) => "L2", (PadInput.RightTrigger, PadStyle.PlayStation) => "R2",
        (PadInput.LeftShoulder, PadStyle.Nintendo) => "L", (PadInput.RightShoulder, PadStyle.Nintendo) => "R", (PadInput.LeftTrigger, PadStyle.Nintendo) => "ZL", (PadInput.RightTrigger, PadStyle.Nintendo) => "ZR",
        (PadInput.LeftShoulder, _) => "LB", (PadInput.RightShoulder, _) => "RB", (PadInput.LeftTrigger, _) => "LT", (PadInput.RightTrigger, _) => "RT",
        (PadInput.Back, PadStyle.PlayStation) => "Share", (PadInput.Start, PadStyle.PlayStation) => "Options", (PadInput.Back, PadStyle.Nintendo) => "Minus", (PadInput.Start, PadStyle.Nintendo) => "Plus",
        (PadInput.Back, _) => "View (Back)", (PadInput.Start, _) => "Menu (Start)",
        (PadInput.LeftStick, _) => "Left stick pressed", (PadInput.RightStick, _) => "Right stick pressed",
        (PadInput.DPadUp, _) => "D-pad up", (PadInput.DPadDown, _) => "D-pad down", (PadInput.DPadLeft, _) => "D-pad left", (PadInput.DPadRight, _) => "D-pad right",
        (PadInput.StickUp, _) => "Left stick up", (PadInput.StickDown, _) => "Left stick down", (PadInput.StickLeft, _) => "Left stick left", (PadInput.StickRight, _) => "Left stick right",
        (PadInput.RightStickUp, _) => "Right stick up", (PadInput.RightStickDown, _) => "Right stick down", (PadInput.RightStickLeft, _) => "Right stick left", (PadInput.RightStickRight, _) => "Right stick right",
        _ => input.ToString(),
    };

    public static PadStyle StyleOf(string name) =>
        name.Contains("PlayStation", StringComparison.OrdinalIgnoreCase) || name.Contains("DualShock", StringComparison.OrdinalIgnoreCase) || name.Contains("DualSense", StringComparison.OrdinalIgnoreCase) || name.StartsWith("PS", StringComparison.Ordinal) ? PadStyle.PlayStation
        : name.Contains("Nintendo", StringComparison.OrdinalIgnoreCase) || name.Contains("Switch", StringComparison.OrdinalIgnoreCase) || name.Contains("Joy-Con", StringComparison.OrdinalIgnoreCase) ? PadStyle.Nintendo : PadStyle.Xbox;

    /// <summary>The name of a key by its Windows number.</summary>
    public static string OfKey(int key) => key switch
    {
        0x08 => "Backspace", 0x09 => "Tab", 0x0D => "Enter", 0x10 => "Shift", 0x11 => "Ctrl", 0x12 => "Alt", 0x13 => "Pause", 0x14 => "Caps Lock", 0x1B => "Esc", 0x20 => "Space",
        0x21 => "Page Up", 0x22 => "Page Down", 0x23 => "End", 0x24 => "Home", 0x25 => "Left arrow", 0x26 => "Up arrow", 0x27 => "Right arrow", 0x28 => "Down arrow", 0x2D => "Insert", 0x2E => "Delete",
        >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A => ((char)key).ToString(),
        >= 0x60 and <= 0x69 => $"Numpad {key - 0x60}", 0x6A => "Numpad *", 0x6B => "Numpad +", 0x6D => "Numpad -", 0x6E => "Numpad .", 0x6F => "Numpad /",
        >= 0x70 and <= 0x7B => $"F{key - 0x6F}",
        _ => $"Key {key}",
    };
}

public enum PadStyle { Xbox, PlayStation, Nintendo }
