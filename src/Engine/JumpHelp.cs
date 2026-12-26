namespace ArcadeAmerica.Engine;

/// <summary>
/// Gentler jumping (M6), around the scripts, which stay as they are. Movement belongs to the scripts entirely: a key changes their joystick,
/// and its script starts a path for the figure (ARCVEG 1725, 1718 for a jump, 1720 for a fall; ROADMAP.md, M6). So:
/// <list type="bullet">
/// <item>Buffered jumps: a jump pressed while the figure is in the air or busy is lost in the original. Here it is pressed again for the scripts
/// as soon as the figure stands or walks, if that comes within <see cref="BufferTime"/>.</item>
/// <item>Grace at edges: a jump pressed within <see cref="GraceTime"/> after walking off an edge takes the game back to its last moment on
/// the ground, and the jump is pressed there. The machine cannot go back by itself: it offers that state (<see cref="TakeRewind"/>), and the
/// program around it starts a new machine from it, as when a saved game is loaded. Only for a figure that walked off: when a platform gives
/// way under one that stands, the last copy can be seconds old (<see cref="FreshFor"/>), and the jump is lost as in the original.</item>
/// <item>Air control: the sideways steps of the player's jumps and falls are made larger by <see cref="AirControl"/> percent (built-in 91,
/// step 9, only for the player's sprite while it jumps or falls). The original already steers in the air; this steers further.</item>
/// </list>
/// Rooms seen from above (Oklahoma, Miami) have no jumps; nothing is done there.
/// </summary>
public sealed class JumpHelp
{
    public const int BufferTime = 250, GraceTime = 150, SnapshotEvery = 40, NearEnd = 45;
    /// <summary>How old the copy may be when the fall begins. After walking off an edge it was at most 60 ms old in all the recorded runs.</summary>
    public const int FreshFor = 100;
    const int Walks = 4, Stands = 7, Jumps = 2, Falls = 16, BeginsToFall = 18, StepTo = 9;

    public bool Buffer { get; init; }
    public bool Grace { get; init; }
    /// <summary>100: the original's steps.</summary>
    public int AirControl { get; init; } = 100;

    string _file = "";
    Layout? _layout;
    bool _wasGrounded, _jumpHeld;
    uint _leftAt, _snapAt, _pendingUntil, _releaseAt;
    byte[]? _snapshot, _rewind;

    /// <summary>How many copies of the game "Late jumps" has kept (for the cost test).</summary>
    public int Copies { get; private set; }

    public bool IsOn => Buffer || Grace || AirControl != 100;

    /// <summary>A state to go back to, with the jump to press there; once.</summary>
    public byte[]? TakeRewind() { var r = _rewind; _rewind = null; return r; }

    Layout? LayoutOf(Machine m)
    {
        if (m.File.Name != _file)
        {
            _file = m.File.Name;
            _layout = Layout.Has(_file) && !Layout.Of(_file).FromAbove ? Layout.Of(_file) : null;
            (_snapshot, _pendingUntil, _wasGrounded) = (null, 0, false);
        }
        return _layout;
    }

    static int Player(Machine m, Layout l) => m.Data.GetGlobal(177 + l.Shift);
    static int StateOf(Machine m, Layout l) => m.Data.GetGlobal(l.State + Player(m, l));
    /// <summary>The scripts take no stick changes while this is 1 (ARCVEG 1725: g626 of the figure).</summary>
    static bool Busy(Machine m, Layout l) => m.Data.GetGlobal(627 + l.Shift + Player(m, l)) == 1;
    static bool InAir(int state) => state is Jumps or Falls or BeginsToFall;

    /// <summary>
    /// A copy of the game takes about 7 ms and half a megabyte (measured 2026-12-19), so it is kept only where the figure can walk off: while
    /// it walks within <see cref="NearEnd"/> pixels of an end of the platform it stands on (rectangles g3867 to g3963, FORMAT.md).
    /// </summary>
    static bool NearAnEnd(Machine m, Layout l)
    {
        int platform = m.Data.GetGlobal(l.StandsOn + Player(m, l)), x = m.Data.GetGlobal(l.X);
        if (platform < 0) return false;
        return x - m.Data.GetGlobal(l.Left + platform) < NearEnd || m.Data.GetGlobal(l.Right + platform) - x < NearEnd;
    }

    /// <summary>An event of the player, before the machine handles it.</summary>
    internal void Heard(Machine m, InputEvent e)
    {
        if (e.Kind is not (InputKind.KeyDown or InputKind.KeyUp) || LayoutOf(m) is not { } l || e.Code != m.StickKeyOf(0, 2)) return;
        if (e.Kind == InputKind.KeyUp) { _jumpHeld = false; return; }
        if (_jumpHeld) return; // the key's repeat
        _jumpHeld = true;
        int state = StateOf(m, l);
        if (Grace && state is Falls or BeginsToFall && _snapshot != null && m.Now - _leftAt <= GraceTime && _snapAt <= _leftAt && _leftAt - _snapAt <= FreshFor) { _rewind = _snapshot; _snapshot = null; return; }
        if (Buffer && (InAir(state) || Busy(m, l))) _pendingUntil = m.Now + BufferTime;
    }

    /// <summary>After every millisecond of the machine.</summary>
    internal void Watch(Machine m)
    {
        if (LayoutOf(m) is not { } l) return;
        int state = StateOf(m, l);
        bool grounded = state is Walks or Stands;
        if (_wasGrounded && state == BeginsToFall) _leftAt = m.Now;
        _wasGrounded = grounded;
        if (Grace && state == Walks && NearAnEnd(m, l) && m.Now - _snapAt >= SnapshotEvery && m.CanSave)
        {
            var s = new MemoryStream();
            m.SaveState(s);
            (_snapshot, _snapAt) = (s.ToArray(), m.Now);
            Copies++;
        }
        int jump = m.StickKeyOf(0, 2);
        if (_releaseAt != 0 && m.Now >= _releaseAt) { _releaseAt = 0; if (!_jumpHeld) m.Inject(new InputEvent(InputKind.KeyUp, jump)); }
        if (_pendingUntil == 0) return;
        if (m.Now > _pendingUntil) { _pendingUntil = 0; return; }
        if (!grounded || Busy(m, l)) return;
        _pendingUntil = 0;
        // A press for the scripts: let go first if the key is still down, so that they see a change
        if (m.KeysDown.Contains(jump)) m.Inject(new InputEvent(InputKind.KeyUp, jump));
        m.Inject(new InputEvent(InputKind.KeyDown, jump));
        _releaseAt = m.Now + 60;
    }

    /// <summary>The values of a step added to a sprite's path (built-in 91): larger sideways steps for the player in the air.</summary>
    internal ReadOnlySpan<short> Steer(Machine m, ReadOnlySpan<short> a)
    {
        if (AirControl == 100 || a.Length < 3 || a[1] != StepTo || LayoutOf(m) is not { } l) return a[2..];
        if (a[0] != m.Data.GetGlobal(l.SpriteOfFigure + Player(m, l)) || !InAir(StateOf(m, l))) return a[2..];
        var steered = a[2..].ToArray();
        steered[0] = (short)(steered[0] * AirControl / 100);
        return steered;
    }
}
