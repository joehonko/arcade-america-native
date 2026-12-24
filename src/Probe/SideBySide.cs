using System.Drawing;
using System.Drawing.Drawing2D;

namespace ArcadeAmerica.Probe;

/// <summary>
/// aaprobe sides out.png "folder/name x y width height scale" ...: the same part of the original's and the engine's picture (name-original.png,
/// name-engine.png, as lockstep saves them) next to each other, one pair below the other.
/// </summary>
static class SideBySide
{
    const int Gap = 6;

    public static int Run(string to, IEnumerable<string> pairs)
    {
        var rows = new List<Bitmap>();
        foreach (string pair in pairs)
        {
            var a = pair.Split(' ');
            var from = new Rectangle(int.Parse(a[1]), int.Parse(a[2]), int.Parse(a[3]), int.Parse(a[4]));
            int scale = int.Parse(a[5]), wide = from.Width * scale, high = from.Height * scale;
            var row = new Bitmap(2 * wide + Gap, high);
            using var g = Graphics.FromImage(row);
            (g.InterpolationMode, g.PixelOffsetMode) = (InterpolationMode.NearestNeighbor, PixelOffsetMode.Half);
            using var original = new Bitmap(a[0] + "-original.png");
            using var engine = new Bitmap(a[0] + "-engine.png");
            g.DrawImage(original, new Rectangle(0, 0, wide, high), from, GraphicsUnit.Pixel);
            g.DrawImage(engine, new Rectangle(wide + Gap, 0, wide, high), from, GraphicsUnit.Pixel);
            rows.Add(row);
        }
        using var all = new Bitmap(rows.Max(r => r.Width), rows.Sum(r => r.Height + Gap));
        using (var g = Graphics.FromImage(all))
        {
            g.Clear(Color.Magenta);
            int y = 0;
            foreach (var row in rows) { g.DrawImage(row, 0, y, row.Width, row.Height); y += row.Height + Gap; row.Dispose(); }
        }
        all.Save(to);
        return 0;
    }
}
