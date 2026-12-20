using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using ArcadeAmerica.Engine;

namespace ArcadeAmerica.Probe;

/// <summary>
/// Compares several pictures of the same place in the original and in the engine. What moves differs from picture to picture, so each
/// pixel counts by the colours it has: it is the same when one of its colours in the engine is one of its colours in the original.
/// </summary>
static class PictureCompare
{
    const int W = ReferenceComposer.Width, H = ReferenceComposer.Height;

    public static int Run(string originals, string engines, string pattern)
    {
        var a = Directory.GetFiles(originals, pattern).Select(Load).ToList();
        var b = Directory.GetFiles(engines, pattern).Select(Load).ToList();
        if (a.Count == 0 || b.Count == 0) { Console.Error.WriteLine("no pictures"); return 1; }
        int still = 0, same = 0, reached = 0;
        var box = new Rectangle();
        for (int i = 0; i < W * H; i++)
        {
            var x = a.Select(s => s[i * 3] << 16 | s[i * 3 + 1] << 8 | s[i * 3 + 2]).ToHashSet();
            var y = b.Select(s => s[i * 3] << 16 | s[i * 3 + 1] << 8 | s[i * 3 + 2]).ToHashSet();
            if (x.Overlaps(y)) reached++;
            if (x.Count > 1 || y.Count > 1) continue;
            still++;
            if (x.SetEquals(y)) { same++; continue; }
            var here = new Rectangle(i % W, i / W, 1, 1);
            box = box.IsEmpty ? here : Rectangle.Union(box, here);
        }
        Console.WriteLine($"{pattern}: {a.Count} and {b.Count} pictures; still in all of them {still} pixels, of these the same {100.0 * same / still:F2} % ({still - same} different{(box.IsEmpty ? "" : $", inside {box}")}); of all pixels {100.0 * reached / (W * H):F2} % share a colour");
        return 0;
    }

    /// <summary>The middle 800x600 of a screenshot. The game centres its picture on the screen; its window starts one pixel outside.</summary>
    public static byte[] Load(string file)
    {
        using var b = new Bitmap(file);
        int sw = b.Width - 1, sh = b.Height - 1, left = 1 + sw / 2 - W / 2, top = 1 + sh / 2 - H / 2;
        if (b.Width == W && b.Height == H) (left, top) = (0, 0); // one of the engine's own pictures
        var d = b.LockBits(new Rectangle(left, top, W, H), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        var rgb = new byte[W * H * 3]; var row = new byte[W * 3];
        for (int y = 0; y < H; y++)
        {
            Marshal.Copy(d.Scan0 + y * d.Stride, row, 0, row.Length);
            for (int x = 0; x < W; x++) for (int c = 0; c < 3; c++) rgb[(y * W + x) * 3 + c] = row[x * 3 + 2 - c];
        }
        b.UnlockBits(d);
        return rgb;
    }

    public static void Save(byte[] rgb, string file)
    {
        using var b = new Bitmap(W, H, PixelFormat.Format24bppRgb);
        var d = b.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        var row = new byte[W * 3];
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++) for (int c = 0; c < 3; c++) row[x * 3 + 2 - c] = rgb[(y * W + x) * 3 + c];
            Marshal.Copy(row, 0, d.Scan0 + y * d.Stride, row.Length);
        }
        b.UnlockBits(d);
        b.Save(file, ImageFormat.Png);
    }
}
