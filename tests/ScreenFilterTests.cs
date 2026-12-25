using ArcadeAmerica.Shell;
using Xunit;

namespace ArcadeAmerica.Tests;

public class ScreenFilterTests
{
    static uint Rgb(int r, int g, int b) => 0xFF000000u | (uint)b << 16 | (uint)g << 8 | (uint)r;
    static (int R, int G, int B) Parts(uint p) => ((int)(p & 0xFF), (int)(p >> 8 & 0xFF), (int)(p >> 16 & 0xFF));

    static uint[] Noise(int n)
    {
        var random = new Random(5);
        return Enumerable.Range(0, n).Select(_ => Rgb(random.Next(256), random.Next(256), random.Next(256))).ToArray();
    }

    [Fact]
    public void WithBothOffNothingChanges()
    {
        var filters = new ScreenFilters();
        var pixels = Noise(10_000);
        var before = (uint[])pixels.Clone();
        filters.OnPalette(pixels);
        filters.OnPicture(pixels, pixels.Length, recolour: true, 16);
        var black = new uint[pixels.Length];
        filters.OnPicture(black, black.Length, recolour: true, 16);
        Assert.Equal(before, pixels);
        Assert.All(black, p => Assert.Equal(0u, p));
    }

    /// <summary>What a person with full deuteranopia sees (Machado 2009), to check the filter from the other side.</summary>
    static (double, double, double) SeenWithoutGreen(uint p)
    {
        var (r, g, b) = Parts(p);
        return (0.367322 * r + 0.860646 * g - 0.227968 * b, 0.280085 * r + 0.672501 * g + 0.047413 * b, -0.011820 * r + 0.042940 * g + 0.968881 * b);
    }

    static double Apart((double, double, double) a, (double, double, double) b) =>
        Math.Sqrt(Math.Pow(a.Item1 - b.Item1, 2) + Math.Pow(a.Item2 - b.Item2, 2) + Math.Pow(a.Item3 - b.Item3, 2));

    [Fact]
    public void RedAndGreenAreFurtherApartForSomeoneWhoCannotSeeGreen()
    {
        uint red = Rgb(190, 60, 40), green = Rgb(70, 150, 40);
        double before = Apart(SeenWithoutGreen(red), SeenWithoutGreen(green));
        var colours = new[] { red, green };
        new ScreenFilters { Colours = ColourFilter.GreenWeak }.OnPalette(colours);
        double after = Apart(SeenWithoutGreen(colours[0]), SeenWithoutGreen(colours[1]));
        Assert.True(after > before * 1.5, $"{before:F0} {after:F0}");
    }

    [Theory, InlineData(ColourFilter.RedWeak), InlineData(ColourFilter.GreenWeak), InlineData(ColourFilter.BlueWeak)]
    public void GreysStayGrey(ColourFilter filter)
    {
        var greys = Enumerable.Range(0, 256).Select(v => Rgb(v, v, v)).ToArray();
        new ScreenFilters { Colours = filter }.OnPalette(greys);
        for (int v = 0; v < 256; v++)
        {
            var (r, g, b) = Parts(greys[v]);
            Assert.True(Math.Abs(r - v) <= 3 && Math.Abs(g - v) <= 3 && Math.Abs(b - v) <= 3, $"{v}: {r} {g} {b}");
        }
    }

    [Fact]
    public void TheWholePictureTurningWhiteTakesAQuarterOfASecond()
    {
        var filters = new ScreenFilters { ReducedFlashing = true };
        const int N = 4000;
        filters.OnPicture(Enumerable.Repeat(Rgb(0, 0, 0), N).ToArray(), N, false, 16.7);
        var means = new List<int>();
        for (int frame = 0; frame < 30; frame++)
        {
            var white = Enumerable.Repeat(Rgb(255, 255, 255), N).ToArray();
            filters.OnPicture(white, N, false, 16.7);
            means.Add(ScreenFilters.Mean(white, N));
        }
        Assert.InRange(means[0], 1, 20);
        Assert.True(means.Zip(means.Skip(1)).All(p => p.Second - p.First <= 17), string.Join(" ", means));
        Assert.InRange(means.IndexOf(means.First(m => m >= 250)), 12, 18);
        Assert.Equal(255, means[^1]);
    }

    /// <summary>The picture stayed black for ever when there were 480 or more in a second.</summary>
    [Theory, InlineData(4.2), InlineData(2.0), InlineData(1.0), InlineData(0.2)]
    public void OnAVeryFastMonitorTheScreenStillTurnsWhiteInAThirdOfASecond(double each)
    {
        var filters = new ScreenFilters { ReducedFlashing = true };
        const int N = 4000;
        filters.OnPicture(Enumerable.Repeat(Rgb(0, 0, 0), N).ToArray(), N, false, each);
        double time = 0;
        for (int mean = 0; mean < 250; time += each)
        {
            Assert.InRange(time, 0, 600);
            var white = Enumerable.Repeat(Rgb(255, 255, 255), N).ToArray();
            filters.OnPicture(white, N, false, each);
            mean = ScreenFilters.Mean(white, N);
        }
        Assert.InRange(time, 200, 600);
    }

    [Fact]
    public void FlickeringEveryFrameBecomesASteadyGrey()
    {
        var filters = new ScreenFilters { ReducedFlashing = true };
        const int N = 4000;
        var means = new List<int>();
        for (int frame = 0; frame < 60; frame++)
        {
            int v = frame % 2 == 0 ? 0 : 255;
            var p = Enumerable.Repeat(Rgb(v, v, v), N).ToArray();
            filters.OnPicture(p, N, false, 16.7);
            means.Add(ScreenFilters.Mean(p, N));
        }
        Assert.True(means.Max() <= 20, string.Join(" ", means));
    }

    [Fact]
    public void SmallThingsMovingAreNotSlowed()
    {
        var filters = new ScreenFilters { ReducedFlashing = true };
        const int N = 40_000;
        for (int frame = 0; frame < 10; frame++)
        {
            var p = Enumerable.Repeat(Rgb(20, 20, 20), N).ToArray();
            for (int i = 0; i < 400; i++) p[(frame * 997 + i) % N] = Rgb(255, 255, 255); // a bright figure of 1 % of the picture
            var before = (uint[])p.Clone();
            filters.OnPicture(p, N, false, 16.7);
            Assert.Equal(before, p);
        }
    }
}
