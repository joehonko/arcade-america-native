namespace ArcadeAmerica.Shell;

/// <summary>Everything on a gamepad that can be pressed. The sticks' directions count as buttons, and so do the triggers.</summary>
[Flags]
public enum PadInput
{
    None = 0, A = 1, B = 2, X = 4, Y = 8, LeftShoulder = 0x10, RightShoulder = 0x20, Back = 0x40, Start = 0x80, LeftStick = 0x100, RightStick = 0x200,
    DPadUp = 0x400, DPadDown = 0x800, DPadLeft = 0x1000, DPadRight = 0x2000, LeftTrigger = 0x4000, RightTrigger = 0x8000,
    StickUp = 0x10000, StickDown = 0x20000, StickLeft = 0x40000, StickRight = 0x80000,
    RightStickUp = 0x100000, RightStickDown = 0x200000, RightStickLeft = 0x400000, RightStickRight = 0x800000,
}

/// <summary>A gamepad at one moment. Sticks go from -1 to 1, right and up are positive; triggers from 0 to 1. Buttons holds only real buttons.</summary>
public readonly record struct PadState(PadInput Buttons, float X = 0, float Y = 0, float RightX = 0, float RightY = 0, float LeftTrigger = 0, float RightTrigger = 0);

/// <summary>
/// Turns sticks and triggers into pressed or not. A stick counts from the edge of the dead zone on and is let go a little further in, so
/// that a worn stick does not flicker at the edge. The game knows eight directions; straight ones get more room than diagonals, because
/// a diagonal while walking or climbing is rarely meant.
/// </summary>
public sealed class PadReader
{
    const float TriggerOn = 0.35f, TriggerOff = 0.25f, LetGoAt = 0.8f;
    const double DiagonalWidth = 34, Extra = 4; // degrees; the direction it has now keeps a little more

    PadInput _left, _right;
    bool _leftTrigger, _rightTrigger;

    /// <summary>In parts of the stick's way, 0 to 1.</summary>
    public float DeadZone { get; set; } = EngineOptions.UsualDeadZone / 100f;

    public PadInput Read(PadState s)
    {
        _left = Direction(s.X, s.Y, _left);
        _right = Direction(s.RightX, s.RightY, _right);
        _leftTrigger = s.LeftTrigger >= (_leftTrigger ? TriggerOff : TriggerOn);
        _rightTrigger = s.RightTrigger >= (_rightTrigger ? TriggerOff : TriggerOn);
        return s.Buttons | _left | (PadInput)((int)_right << 4) | (_leftTrigger ? PadInput.LeftTrigger : 0) | (_rightTrigger ? PadInput.RightTrigger : 0);
    }

    PadInput Direction(float x, float y, PadInput before)
    {
        if (Math.Sqrt(x * x + y * y) < (before != 0 ? DeadZone * LetGoAt : DeadZone)) return 0;
        double angle = Math.Atan2(y, x) * 180 / Math.PI; // 0 right, 90 up
        PadInput best = 0;
        double least = double.MaxValue;
        for (int i = 0; i < 8; i++)
        {
            var direction = Directions[i];
            double off = Math.Abs(Math.IEEERemainder(angle - 45 * i, 360));
            // How far outside its own part of the circle: the parts are as wide as given above, so the nearest border decides
            double outside = off - (i % 2 == 1 ? DiagonalWidth / 2 : (90 - DiagonalWidth) / 2) - (direction == before ? Extra : 0);
            if (outside < least) (best, least) = (direction, outside);
        }
        return best;
    }

    static readonly PadInput[] Directions =
    [
        PadInput.StickRight, PadInput.StickRight | PadInput.StickUp, PadInput.StickUp, PadInput.StickLeft | PadInput.StickUp,
        PadInput.StickLeft, PadInput.StickLeft | PadInput.StickDown, PadInput.StickDown, PadInput.StickRight | PadInput.StickDown,
    ];
}
