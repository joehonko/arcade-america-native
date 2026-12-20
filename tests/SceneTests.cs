using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using Xunit;

namespace ArcadeAmerica.Tests;

public class SceneTests
{
    /// <summary>
    /// Platforms and ladders collide by the rectangles of their sprites. The expected values were read from the running original
    /// (variables g3867, g3899, g3931 and g3963, filled by script 1760; script 1761 stretches ladders to both platforms). Here the
    /// level's own scripts fill them. Right and bottom are one past the last pixel.
    /// </summary>
    [SkippableFact]
    public void PlatformsAndLaddersAreWhereTheOriginalHasThem()
    {
        var output = new NoOutput();
        var m = new Machine(new MachineSettings(GameFiles.Open, output, output, output));
        m.Start("ARCALC.BIN");
        m.RunFor(45_000);
        short G(int i) => m.Data.GetGlobal(i);
        var all = Enumerable.Range(0, G(999)).Select(i => (Ladder: G(3483 + i) == 5, (int)G(3867 + i), (int)G(3899 + i), (int)G(3931 + i), (int)G(3963 + i))).Order().ToArray();
        (bool, int, int, int, int)[] original =
        [
            (false, -346, 145, -141, 162), (false, -38, 176, 280, 193), (false, -173, 43, 225, 59), (false, -204, -53, -94, -36),
            (false, -25, -53, 47, -36), (false, 66, -103, 105, -86), (false, -352, -142, -86, -126), (false, 129, -142, 263, -126),
            (true, -316, -142, -283, 162), (true, -166, -53, -133, 59), (true, 4, 43, 37, 193),
        ];
        Assert.Equal(original.Order(), all);
    }

    /// <summary>The numbers and hotspots were read from the player's program with another reader (cursor resources 1001 to 1007).</summary>
    [SkippableFact]
    public void TheGamesOwnMouseCursorsAreReadFromItsProgram()
    {
        GameFiles.Open("ARCADE.BIN");
        var cursors = MouseCursors.Read(File.ReadAllBytes(Path.Combine(GameFiles.Folder!, "ARCADE.EXE")));
        Assert.Equal([(1001, 10, 5), (1002, 10, 4), (1003, 15, 15), (1004, 20, 14), (1005, 2, 0), (1006, 14, 17), (1007, 10, 5)],
            cursors.OrderBy(c => c.Key).Select(c => (c.Key, c.Value.HotspotX, c.Value.HotspotY)));
        Assert.All(cursors.Values, c => Assert.Equal((32, 32), (c.Width, c.Height)));
        Assert.Equal([1007], cursors.Where(c => c.Value.IsEmpty).Select(c => c.Key));
        Assert.Equal(CursorPixel.White, cursors[1001].Pixels[5 * 32 + 10]); // the arrow points with its tip, alone in its row
        Assert.Equal(1, cursors[1001].Pixels.Skip(5 * 32).Take(32).Count(p => p != CursorPixel.Through));
    }

    [Theory]
    [InlineData(5, 0, -2)]  // odd sizes are centred
    [InlineData(4, 0, -1)]  // even sizes round toward zero
    [InlineData(4, 3, 2)]
    public void PicturesAreCentredOnTheirHotspot(int size, int hotspot, int expected)
    {
        var item = DrawItem.Place(new Bitmap8(size, size, 0, 0, new byte[size * size]), hotspot, hotspot, 0, 0);
        Assert.Equal((expected, expected), (item.Left, item.Top));
    }
}
