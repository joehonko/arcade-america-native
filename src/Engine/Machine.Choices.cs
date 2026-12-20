using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Engine;

/// <summary>A place the scripts let the player click on: a sprite (with its number) or a rectangle of the screen (number 0).</summary>
public readonly record struct ClickTarget(Box Box, int Sprite)
{
    public (int X, int Y) Centre => ((Box.Left + Box.Right) / 2, (Box.Top + Box.Bottom) / 2);
}

/// <summary>
/// What the player can do at the moment, as far as the scripts have set it up. For the program around the machine only: to know what a
/// gamepad button should do, and what the mouse points at. Looking changes nothing.
/// </summary>
public sealed partial class Machine
{
    /// <summary>The scripts are moving a figure (or the car) by the sticks.</summary>
    public bool UsesSticks => !Paused && _textInput == 0 && _sticks.Any(s => s is { On: true, MoveScript: not 0 });

    public bool IsTyping => _textInput != 0;

    /// <summary>The text typed so far.</summary>
    public string Typed => _textInput == 0 ? "" : Text(_textInput).Text.TrimEnd(TypingMark);

    /// <summary>Where the mouse pointer is for the scripts.</summary>
    public (int X, int Y) Pointer => (Data.GetGlobal(MouseX), Data.GetGlobal(MouseY));

    public IReadOnlyList<int> KeysDown => [.. _keysDown];

    /// <summary>A script is waiting for this key, without Shift or Ctrl.</summary>
    public bool ListensTo(int key) => _textInput == 0 && _keys.TryGetValue(key, out var k) && !k.Disabled && k.Normal != 0;

    /// <summary>
    /// The key that the scripts have chosen for a stick's direction (3 up, 5 down, 7 left, 6 right) or button (1, 2, 4, 8). The original's
    /// own "Customize Keyboard" changes them.
    /// </summary>
    public int StickKeyOf(int part, int entry) => _slotKeys[part][Array.IndexOf(SlotCode, EntryCode[entry])];

    /// <summary>The places to click on, in no particular order.</summary>
    public IReadOnlyList<ClickTarget> ClickTargets()
    {
        if (Paused || _cursor is 3 or 4) return [];
        var all = new List<ClickTarget>();
        foreach (var s in Layer.Sprites)
            if (s is { ClickScript: not 0, ClickDisabled: false } && (s.Shown || s.HitsWhenHidden) && !s.Box.IsEmpty) all.Add(new ClickTarget(s.Box, s.Id));
        foreach (var r in _clickRectangles)
            if (r is { Script: not 0, Disabled: false } && !r.Box.IsEmpty) all.Add(new ClickTarget(r.Box, 0));
        return all;
    }

    /// <summary>The place a click here would go to, by the rules of MouseDown.</summary>
    public ClickTarget? TargetAt(int x, int y)
    {
        if (Paused || _cursor is 3 or 4) return null;
        if (Layer.HitAt(x, y) is { ClickDisabled: false, ClickScript: not 0 } s) return new ClickTarget(s.Box, s.Id);
        return _clickRectangles.LastOrDefault(r => r.Script != 0 && !r.Disabled && r.Box.Contains(x, y)) is { } r ? new ClickTarget(r.Box, 0) : null;
    }
}
