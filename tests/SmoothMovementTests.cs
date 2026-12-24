using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>Figures glide between the places the scripts put them at, and only there. Distances are pixels of the game, times milliseconds.</summary>
public class SmoothMovementTests
{
    const int Position = 0xC, Speed = 0x11, Frame = 0x12, Hide = 8;

    sealed class Host : ISpriteHost
    {
        public uint Now { get; set; } = 1000;
        public short Value(ushort operand) => (short)(operand - 0x7531);
        public void RunPathScript(Sprite sprite, byte[] step) { }
        public void Stamp(Sprite sprite) { }
        public void ReportUnknown(string what) => throw new InvalidOperationException(what);
    }

    readonly Host _host = new();
    readonly SpriteLayer _layer;
    readonly SmoothMovement _movement = new();
    Bitmap8 _room = Plain(4, 4);

    public SmoothMovementTests() => _layer = new SpriteLayer(_host);

    static Bitmap8 Plain(int width, int height) => new(width, height, 0, 0, [.. Enumerable.Repeat((byte)9, width * height)]);

    Sprite Add(int x, int y, int speed, params Bitmap8[] frames)
    {
        if (frames.Length == 0) frames = [Plain(40, 60)];
        var s = new Sprite(_layer.Sprites.Count + 1, 5, [.. frames.Select((f, i) => new SpritePicture(i + 1, () => (f, f.HotspotX, f.HotspotY)))]);
        _layer.Add(s);
        _layer.SetPosition(s, x, y, relative: false);
        _layer.ShowFrame(s, 0);
        if (speed > 0) _layer.Do(s, Speed, [(short)speed, 0]);
        Pass(1);
        return s;
    }

    void Pass(int ms) { for (int i = 0; i < ms; i++) { _host.Now++; _movement.Watch(_layer.Sprites, _room, _host.Now); } }
    void Move(Sprite s, int x, int y) => _layer.Do(s, Position, [(short)x, (short)y, 1]);
    /// <summary>Where the sprite is seen.</summary>
    (double X, double Y) Seen(Sprite s) { var (x, y) = _movement.ShiftOf(s, _host.Now); return (s.X + x, s.Y + y); }

    [Fact]
    public void AStepBecomesAnEvenGlideUntilTheNextStepIsDue()
    {
        var s = Add(0, 0, 70);
        double last = 0;
        for (int step = 1; step <= 5; step++)
        {
            Move(s, 15, 0);
            for (int ms = 0; ms < 70; ms++)
            {
                Pass(1);
                double x = Seen(s).X;
                Assert.InRange(x - last, 0, 15 / 70.0 + 0.001); // never back, never faster
                Assert.InRange(s.X - x, 0, 15); // never more than one step behind, never ahead
                last = x;
            }
        }
        Pass(1);
        Assert.Equal((75.0, 0.0), Seen(s)); // it arrives, and stands exactly where the scripts have it
        Pass(500);
        Assert.Equal((75.0, 0.0), Seen(s));
    }

    [Fact]
    public void AReversalStartsWhereTheFigureIsSeen()
    {
        var s = Add(0, 0, 70);
        Move(s, 15, 0);
        Pass(36);
        var before = Seen(s);
        Move(s, -15, 0);
        Pass(1);
        Assert.InRange(Math.Abs(Seen(s).X - before.X), 0, 0.5);
        Pass(71);
        Assert.Equal((0.0, 0.0), Seen(s));
    }

    [Theory]
    [InlineData(101, 0)]
    [InlineData(0, -300)]
    public void NothingGlidesThroughAJumpToAnotherPlace(int x, int y)
    {
        var s = Add(0, 0, 70);
        Move(s, 15, 0);
        Pass(20);
        Move(s, x, y);
        Pass(1);
        Assert.Equal((15.0 + x, y), Seen(s));
        Move(s, 15, 0); // the first step after it glides again
        Pass(1);
        Assert.InRange(Seen(s).X, 15 + x, 15 + x + 1);
    }

    [Fact]
    public void APlaceSetByAScriptWithoutAMovementIsTakenAtOnce()
    {
        var s = Add(0, 0, speed: 0);
        Move(s, 40, 10);
        Pass(1);
        Assert.Equal((40.0, 10.0), Seen(s));
    }

    [Fact]
    public void NothingGlidesIntoANewRoomOrOutOfHiding()
    {
        var s = Add(0, 0, 70);
        Move(s, 15, 0);
        Pass(10);
        _room = Plain(4, 4);
        Move(s, 60, 0);
        Pass(1);
        Assert.Equal((75.0, 0.0), Seen(s));
        Move(s, 15, 0);
        Pass(10);
        _layer.Do(s, Hide, []);
        Pass(5);
        Move(s, 30, 0);
        _layer.Do(s, Frame, [0]);
        Pass(1);
        Assert.Equal((s.X, (double)s.Y), Seen(s));
    }

    [Fact]
    public void AStepOfTheAnchorAloneDoesNotMoveTheFigure()
    {
        // Two drawings of the same ghost: the second has its anchor 65 pixels further right, and the script moves the sprite 65 pixels to make up for it
        var drawing = Plain(40, 60);
        var s = Add(0, 0, 125, drawing, drawing with { HotspotX = -65 });
        int left = s.Box.Left;
        Move(s, 65, 0);
        _layer.Do(s, Frame, [1]);
        Assert.Equal(left, s.Box.Left);
        Pass(1);
        Assert.Equal(default, _movement.ShiftOf(s, _host.Now));
    }

    [Fact]
    public void ThePiecesOfAFigureStayTogether()
    {
        Sprite body = Add(0, 0, 70), arm = Add(10, 0, 90), mouth = Add(5, -10, 0);
        for (int step = 0; step < 4; step++)
        {
            foreach (var s in new[] { body, arm }) Move(s, 15, 0); // each knows another time until its next step
            Pass(35);
            Assert.Equal(_movement.ShiftOf(body, _host.Now), _movement.ShiftOf(arm, _host.Now));
            Assert.NotEqual(default, _movement.ShiftOf(body, _host.Now));
            Pass(55);
        }
        // The fire of a gun appears in the middle of a glide, on the figure that is seen and not where it is going to be
        Move(body, 15, 0);
        Pass(20);
        var fire = Add(body.X + 5, 0, 0);
        Assert.Equal(_movement.ShiftOf(body, _host.Now), _movement.ShiftOf(fire, _host.Now));
        var far = Add(300, 200, 0);
        Assert.Equal(default, _movement.ShiftOf(far, _host.Now));
        Assert.Equal(default, _movement.ShiftOf(mouth, _host.Now));
    }
}
