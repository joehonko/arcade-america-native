using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>The picture of twice the size that HD art and smooth movement need. Everything here is made by the test, no game files.</summary>
public class FinePictureTests
{
    const int S = FineComposer.Scale, W = FineComposer.Width, H = FineComposer.Height;
    const uint Opaque = 0xFF000000, Red = Opaque | 200, Green = Opaque | 180 << 8;

    static readonly GamePalette Colours = GamePalette.Read([.. Enumerable.Range(0, GamePalette.Count * 4).Select(i => (byte)(i * 97 + i / 7))]);

    /// <summary>HD pictures that the test gives; nothing else has one.</summary>
    sealed class Given : IFinePictures
    {
        public readonly Dictionary<Bitmap8, FinePicture> Sprites = new(ReferenceEqualityComparer.Instance), Backgrounds = new(ReferenceEqualityComparer.Instance);
        public FinePicture? Background(Bitmap8 picture, GamePalette palette) => Backgrounds.GetValueOrDefault(picture);
        public FinePicture? Sprite(Bitmap8 picture, GamePalette palette) => Sprites.GetValueOrDefault(picture);
        public FinePicture? Text(DrawItem text, GamePalette palette) => null;
    }

    static Bitmap8 Noise(Random r, int width, int height, bool holes) => new(width, height, 0, 0, [.. Enumerable.Range(0, width * height).Select(_ => holes && r.Next(3) == 0 ? (byte)0 : (byte)r.Next(1, 256))]);
    static Bitmap8 Plain(int width, int height, byte colour) => new(width, height, 0, 0, [.. Enumerable.Repeat(colour, width * height)]);
    static FinePicture Filled(Bitmap8 like, Func<int, int, uint> pixel) => new(like.Width * S, like.Height * S, [.. Enumerable.Range(0, like.Width * like.Height * S * S).Select(i => pixel(i % (like.Width * S), i / (like.Width * S)))]);
    static uint[] Compose(FrameView view, IFinePictures? pictures = null, FineComposer? with = null) { var screen = new uint[W * H]; (with ?? new FineComposer()).Compose(view, pictures, screen); return screen; }

    static uint[] Reference(FrameView view)
    {
        byte[] small = ReferenceComposer.Compose(view), rgb = view.Palette.Rgb;
        var all = new uint[W * H];
        for (int i = 0; i < all.Length; i++)
        {
            int c = small[i / W / S * ReferenceComposer.Width + i % W / S];
            all[i] = Opaque | (uint)rgb[3 * c + 2] << 16 | (uint)rgb[3 * c + 1] << 8 | rgb[3 * c];
        }
        return all;
    }

    /// <summary>The colour at a place of the game's coordinates, with halves.</summary>
    static uint At(uint[] screen, double x, double y) => screen[(int)((y + ReferenceComposer.OriginY) * S) * W + (int)((x + ReferenceComposer.OriginX) * S)];

    [Fact]
    public void WithoutHdPicturesAndMovementItIsTheReferencePictureEnlarged()
    {
        var r = new Random(5);
        var composer = new FineComposer();
        for (int round = 0; round < 12; round++)
        {
            var items = Enumerable.Range(0, 40).Select(_ => new DrawItem(Noise(r, r.Next(1, 120), r.Next(1, 90), true), r.Next(-460, 440), r.Next(-340, 320), r.Next(2) == 0, r.Next(2) == 0)).ToList();
            int part = round % 3 == 0 ? 16 : r.Next(0, 17); // also in the middle of a fade
            var view = new FrameView(Colours.Dimmed(part, 16), round % 4 == 1 ? null : Noise(r, round % 4 == 2 ? 640 : 800, round % 4 == 2 ? 480 : 600, false), items)
            {
                FullPalette = Colours, Brightness = (part, 16), Colour = (byte)r.Next(256), Clip = round % 2 == 0 ? null : new Box(-200, -150, 250, 120),
            };
            Assert.True(Reference(view).AsSpan().SequenceEqual(Compose(view, round % 2 == 0 ? null : new Given(), composer)), $"round {round}");
        }
    }

    [Fact]
    public void AnHdPictureIsMirroredFadedAndLightenedLikeTheOriginalOne()
    {
        var picture = Plain(10, 6, 20);
        var given = new Given();
        given.Sprites[picture] = Filled(picture, (x, y) => Opaque | (uint)(x * 10) | (uint)(y * 10) << 8); // every pixel says where it is
        uint Corner(bool mirrorX, bool mirrorY) => At(Compose(new FrameView(Colours, null, [new DrawItem(picture, 5, 7, mirrorX, mirrorY)]), given), 5, 7);
        Assert.Equal([Opaque, Opaque | 190, Opaque | 110 << 8, Opaque | 190 | 110 << 8], [Corner(false, false), Corner(true, false), Corner(false, true), Corner(true, true)]);

        var half = Compose(new FrameView(Colours.Dimmed(1, 2), null, [new DrawItem(picture, 5, 7, true, true)]) { FullPalette = Colours, Brightness = (1, 2) }, given);
        Assert.Equal(Opaque | 95 | 55 << 8, At(half, 5, 7));

        var lighter = picture with { Pixels = [.. Enumerable.Repeat((byte)33, 60)] }; // what the option for the mouse makes of it
        var pointed = Compose(new FrameView(Colours, null, [new DrawItem(lighter, 5, 7, true, true) { LighterThan = picture }]), given);
        Assert.Equal(Opaque | (uint)PictureColour.Lighter(0) << 16 | (uint)PictureColour.Lighter(110) << 8 | (uint)PictureColour.Lighter(190), At(pointed, 5, 7));
    }

    /// <summary>Two pieces that touch, each with an edge that is half see-through, on a green ground.</summary>
    static uint[] TwoPieces(int apart, double shift)
    {
        var ground = Plain(800, 600, 30);
        Bitmap8 body = Plain(20, 20, 40), mouth = Plain(20, 20, 41);
        var given = new Given();
        static FinePicture Soft(Bitmap8 p) => Filled(p, (x, y) => (x == 0 || y == 0 || x == p.Width * S - 1 || y == p.Height * S - 1 ? 128u << 24 : Opaque) | 200);
        (given.Backgrounds[ground], given.Sprites[body], given.Sprites[mouth]) = (Filled(ground, (_, _) => Green), Soft(body), Soft(mouth));
        return Compose(new FrameView(Colours, ground, [new DrawItem(body, 0, 0, false, false) { ShiftX = shift }, new DrawItem(mouth, 20 + apart, 0, false, false) { ShiftX = shift }]), given);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-7.5)]
    [InlineData(3)]
    public void NoBackgroundShowsBetweenTwoPiecesOfAFigure(double shift)
    {
        var screen = TwoPieces(apart: 0, shift);
        for (double x = 1; x < 39; x += 0.5) Assert.Equal(Red, At(screen, x + shift, 10));
        // The edge against the background stays soft, also the last pixel beside the seam's end
        foreach (var (x, y) in new[] { (0.0, 10.0), (39.5, 10.0), (10.0, 0.0), (30.0, 19.5) }) Assert.NotEqual(Red, At(screen, x + shift, y));
    }

    [Fact]
    public void PiecesThatLieOnEachOtherOrApartKeepTheirSoftEdges()
    {
        var overlapping = TwoPieces(apart: -4, 0);
        Assert.Equal(Red, At(overlapping, 16, 10)); // the mouth's soft edge lies on the body
        var apart = TwoPieces(apart: 3, 0);
        Assert.NotEqual(Red, At(apart, 19.5, 10));
        Assert.Equal(Green, At(apart, 21, 10));
        Assert.NotEqual(Red, At(apart, 23, 10));
    }

    [Fact]
    public void AStampedPictureStaysInHdAndIsAddedOnlyOnce()
    {
        var background = Plain(800, 600, 30);
        Bitmap8 first = Plain(8, 8, 40), second = Plain(8, 8, 41);
        var given = new Given();
        (given.Backgrounds[background], given.Sprites[first]) = (Filled(background, (_, _) => Green), Filled(first, (x, _) => x == 0 ? 128u << 24 | 200 : Red));
        var ground = new Ground(background);
        FrameView View(Ground g) => new(Colours, background, []) { Ground = g }; // the game's own background would have the stamps in it
        var composer = new FineComposer();
        Assert.Equal(Green, At(Compose(View(ground), given, composer), 0, 0));
        ground = ground.With(new DrawItem(first, 0, 0, false, false));
        var one = Compose(View(ground), given, composer);
        Assert.Equal(Red, At(one, 1, 1));
        Assert.Equal(one, Compose(View(ground), given, composer)); // a soft edge stamped twice would be harder
        ground = ground.With(new DrawItem(second, 4, 4, false, false));
        var both = Compose(View(ground), given, composer);
        Assert.Equal(both, Compose(View(ground), given)); // added one by one, or all together
        Assert.Equal(Opaque | (uint)Colours.Rgb[125] << 16 | (uint)Colours.Rgb[124] << 8 | Colours.Rgb[123], At(both, 5, 5)); // the second has no HD picture
        Assert.Equal(Green, At(Compose(View(new Ground(background)), given, composer), 1, 1)); // and gone with a new background
    }

    [Fact]
    public void TheBackgroundOfASavedGameIsRecognised()
    {
        var r = new Random(2);
        Bitmap8 a = Noise(r, 800, 600, false), b = Noise(r, 800, 600, false);
        var same = Ground.Recognise(b with { Pixels = [.. b.Pixels] }, [a, b], Colours);
        Assert.Same(b, same.Picture);
        Assert.Null(same.Last);

        var stamped = b with { Pixels = [.. b.Pixels] };
        for (int y = 100; y < 160; y++) stamped.Pixels.AsSpan(y * 800 + 300, 90).Fill(77);
        var found = Ground.Recognise(stamped, [a, b], Colours);
        Assert.Same(b, found.Picture);
        var view = new FrameView(Colours, stamped, []);
        Assert.True(Reference(view).AsSpan().SequenceEqual(Compose(view with { Ground = found }, new Given())));

        var other = Noise(r, 800, 600, false);
        Assert.Same(other, Ground.Recognise(other, [a, b], Colours).Picture);
    }

    [Fact]
    public void AShiftMovesAPictureByHalfPixelsAndNothingElse()
    {
        var picture = Plain(4, 4, 40);
        var view = new FrameView(Colours, null, [new DrawItem(picture, 0, 0, false, false) { ShiftX = -2.5, ShiftY = 1 }]);
        var screen = Compose(view);
        uint behind = At(screen, -300, 0), seen = At(screen, 0, 2);
        Assert.NotEqual(behind, seen);
        Assert.Equal((behind, seen, seen, behind), (At(screen, -3, 2), At(screen, -2.5, 2), At(screen, 1, 2), At(screen, 1.5, 2)));
        Assert.Equal((behind, seen, seen, behind), (At(screen, 0, 0.5), At(screen, 0, 1), At(screen, 0, 4.5), At(screen, 0, 5)));
        Assert.True(Reference(view with { Items = [view.Items[0] with { ShiftX = 0, ShiftY = 0 }] }).AsSpan().SequenceEqual(Reference(view))); // the reference knows nothing of it
    }
}
