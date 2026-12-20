using ArcadeAmerica.Shell;
using Microsoft.Xna.Framework.Input;

namespace ArcadeAmerica.Play;

/// <summary>Reads the gamepads. Any of them can be used; the one used last counts and gives the buttons their names.</summary>
sealed class Pads
{
    static readonly (Buttons, PadInput)[] Known =
    [
        (Buttons.A, PadInput.A), (Buttons.B, PadInput.B), (Buttons.X, PadInput.X), (Buttons.Y, PadInput.Y), (Buttons.LeftShoulder, PadInput.LeftShoulder), (Buttons.RightShoulder, PadInput.RightShoulder),
        (Buttons.Back, PadInput.Back), (Buttons.Start, PadInput.Start), (Buttons.LeftStick, PadInput.LeftStick), (Buttons.RightStick, PadInput.RightStick),
        (Buttons.DPadUp, PadInput.DPadUp), (Buttons.DPadDown, PadInput.DPadDown), (Buttons.DPadLeft, PadInput.DPadLeft), (Buttons.DPadRight, PadInput.DPadRight),
    ];
    const float ClearlyMoved = 0.6f;

    readonly Dictionary<int, string> _names = [];
    int _used = -1;

    /// <summary>A gamepad came (with its name) or went.</summary>
    public Action<string, bool>? Changed { get; set; }

    public (PadState State, PadStyle Style) Read()
    {
        PadState now = default;
        for (int i = 0; i < GamePad.MaximumGamePadCount; i++)
        {
            var s = GamePad.GetState(i, GamePadDeadZone.None);
            if (!s.IsConnected)
            {
                if (_names.Remove(i, out string? gone) && _used == i) { _used = -1; Changed?.Invoke(gone, false); }
                continue;
            }
            if (!_names.ContainsKey(i)) { _names[i] = GamePad.GetCapabilities(i).DisplayName ?? "unnamed"; Changed?.Invoke(_names[i], true); }
            PadInput down = 0;
            foreach (var (button, input) in Known) if (s.IsButtonDown(button)) down |= input;
            var state = new PadState(down, s.ThumbSticks.Left.X, s.ThumbSticks.Left.Y, s.ThumbSticks.Right.X, s.ThumbSticks.Right.Y, s.Triggers.Left, s.Triggers.Right);
            if (_used < 0 || down != 0 || Math.Abs(state.X) > ClearlyMoved || Math.Abs(state.Y) > ClearlyMoved || state.RightTrigger > ClearlyMoved || state.LeftTrigger > ClearlyMoved) _used = i;
            if (_used == i) now = state;
        }
        return (now, InputNames.StyleOf(_names.GetValueOrDefault(_used, "")));
    }
}
