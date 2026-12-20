using System.Drawing;
using System.Drawing.Imaging;

namespace ArcadeAmerica.Probe;

/// <summary>Puts a series of screenshots on one page, with their names, to look through a recording quickly.</summary>
static class ContactSheet
{
    // sheet <out.png> <columns> <width> <every> <folder> <pattern>
    public static int Run(string output, int columns, int width, int every, string folder, string pattern)
    {
        var files = Directory.GetFiles(folder, pattern).Order().Where((_, i) => i % every == 0).ToArray();
        if (files.Length == 0) { Console.Error.WriteLine("no pictures"); return 1; }
        using var first = Image.FromFile(files[0]);
        int height = width * first.Height / first.Width, rows = (files.Length + columns - 1) / columns;
        using var sheet = new Bitmap(columns * width, rows * (height + 12));
        using var g = Graphics.FromImage(sheet);
        using var font = new Font("Arial", 7);
        for (int i = 0; i < files.Length; i++)
        {
            using var picture = Image.FromFile(files[i]);
            int x = i % columns * width, y = i / columns * (height + 12);
            g.DrawImage(picture, x, y + 12, width, height);
            g.DrawString(Path.GetFileNameWithoutExtension(files[i]), font, Brushes.White, x, y);
        }
        sheet.Save(output, ImageFormat.Png);
        return 0;
    }
}
