using ArcadeAmerica.Formats;
using ArcadeAmerica.Hd;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>The option "HD edges: Soft" (M8), with pictures made here.</summary>
public class SoftEdgesTests
{
    static Bitmap8 Picture(int width, int height, Func<int, int, int> colour) => new(width, height, 0, 0, [.. Enumerable.Range(0, width * height).Select(i => (byte)colour(i % width, i / width))]);

    /// <summary>As waifu2x gives a shape back: every pixel doubled, no half cover.</summary>
    static uint[] Doubled(Bitmap8 p, GamePalette palette)
    {
        var fine = new uint[p.Pixels.Length * 4];
        for (int y = 0; y < p.Height * 2; y++)
            for (int x = 0; x < p.Width * 2; x++)
            {
                int c = p.Pixels[y / 2 * p.Width + x / 2];
                fine[y * p.Width * 2 + x] = (c == 0 ? 0 : 0xFF000000) | (uint)palette.Rgb[3 * c + 2] << 16 | (uint)palette.Rgb[3 * c + 1] << 8 | palette.Rgb[3 * c];
            }
        return fine;
    }

    static readonly GamePalette Colours = GamePalette.Read([.. Enumerable.Range(0, GamePalette.Count * 4).Select(i => (byte)(i * 7))]);

    static uint[] Soft(Bitmap8 p) { var fine = Doubled(p, Colours); SoftEdges.Apply(p, fine); return fine; }
    static uint Cover(uint[] fine, int width, int x, int y) => fine[y * width * 2 + x] >> 24;

    [Fact]
    public void StraightEdgesStaySharpAndColoursStay()
    {
        var box = Picture(30, 30, (x, y) => x is >= 10 and < 20 && y is >= 10 and < 20 ? 5 : 0);
        var (before, after) = (Doubled(box, Colours), Soft(box));
        for (int x = 0; x < 60; x++) Assert.InRange((int)Cover(after, 30, x, 30), x is >= 20 and < 40 ? 250 : 0, x is >= 20 and < 40 ? 255 : 5);
        for (int i = 0; i < before.Length; i++) Assert.Equal(before[i] & 0xFFFFFF, after[i] & 0xFFFFFF);
    }

    [Fact]
    public void AStairBecomesASlope()
    {
        // One step down for two to the side, as the hem of Washington's curtains
        var stair = Picture(40, 30, (x, y) => y < 5 + x / 2 ? 5 : 0);
        double Rough(uint[] fine)
        {
            // How far the lower edge is from a straight line, in fine pixels, away from the picture's border
            var bottom = Enumerable.Range(16, 40).Select(x => (X: x, Y: Enumerable.Range(0, 60).Sum(y => Cover(fine, 40, x, y) / 255.0))).ToList();
            double middle = bottom.Average(b => b.Y - b.X / 2.0);
            return bottom.Max(b => Math.Abs(b.Y - b.X / 2.0 - middle));
        }
        double before = Rough(Doubled(stair, Colours)), after = Rough(Soft(stair));
        Assert.True(before > 0.7 && after < before / 3, $"{before} {after}");
    }

    [Fact]
    public void LinesAndDotsOneWideAreKept()
    {
        var thin = Picture(30, 30, (x, y) => x == 15 || (x, y) == (5, 5) ? 5 : 0);
        var fine = Soft(thin);
        Assert.Equal((255u, 255u), (Cover(fine, 30, 30, 30), Cover(fine, 30, 31, 30)));
        Assert.Equal(255u, Cover(fine, 30, 10, 10));
        var slit = Soft(Picture(30, 30, (x, y) => x == 15 ? 0 : 5));
        Assert.Equal((0u, 0u), (Cover(slit, 30, 30, 30), Cover(slit, 30, 31, 30)));
    }

    [Fact]
    public void DotsOnEverySecondPixelAreEvenedOutAndNothingElseChanges()
    {
        // Left: dots on every second pixel. Right: one dot alone, and a pattern of another kind
        var p = Picture(40, 20, (x, y) => x < 20 ? x % 2 == 1 && y % 2 == 1 ? 9 : 5 : (x, y) == (30, 10) ? 9 : 5);
        var (before, after) = (Doubled(p, Colours), Doubled(p, Colours));
        SoftEdges.RemoveDots(p, Colours, after);
        int Red(uint[] fine, int x, int y) => (int)(fine[y * 80 + x] & 255);
        var inside = Enumerable.Range(6, 20).SelectMany(x => Enumerable.Range(8, 20).Select(y => (x, y))).ToList();
        int Range(uint[] fine) => inside.Max(q => Red(fine, q.x, q.y)) - inside.Min(q => Red(fine, q.x, q.y));
        Assert.True(Range(before) > 20 && Range(after) <= 1, $"{Range(before)} {Range(after)}");
        for (int y = 0; y < 40; y++) for (int x = 44; x < 80; x++) Assert.Equal(before[y * 80 + x], after[y * 80 + x]);
    }
}
