using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Hd;

/// <summary>
/// The outline of an HD sprite, worked out anew from the game's own picture (M8, option "HD edges"). waifu2x gives the shape back almost
/// black and white, so the original's stair steps come out twice as large and stand out against bright backgrounds. Here the shape is
/// smoothed first and then cut at half its height with a ramp one fine pixel wide. The colours come from the HD picture, whose colours go on
/// beyond the edge. Details one pixel wide, which the smoothing would swallow, keep waifu2x's outline. No new HD pictures are needed.
/// </summary>
public static class SoftEdges
{
    /// <summary>In pixels of the game. Chosen by eye among 0.7, 1.0, 1.2 and 1.5 on Washington's curtains and telephone: less leaves steps, more rounds corners.</summary>
    const double Sigma = 1.2;
    const int Reach = 4, Scale = Recipe.Scale;
    const double Swallowed = 0.35;

    /// <summary>
    /// Sprites went to waifu2x with their dots, the patterns that stand for a colour the palette does not have, and it kept them. The dots that
    /// stand on every second pixel (as on Alcatraz's stone platforms) are evened out in the game's picture, and what that changes there is
    /// changed here in the HD picture.
    /// </summary>
    public static void RemoveDots(Bitmap8 picture, GamePalette palette, uint[] pixels)
    {
        int width = picture.Width, height = picture.Height;
        byte[] p = picture.Pixels;
        byte At(int x, int y) => x >= 0 && y >= 0 && x < width && y < height ? p[y * width + x] : (byte)0;
        // A dot stands alone in one other colour, and the same dot comes again two pixels further, at least twice
        var dotted = new bool[p.Length];
        bool any = false;
        for (int y = 1; y < height - 1; y++)
            for (int x = 1; x < width - 1; x++)
            {
                byte dot = p[y * width + x], round = p[y * width + x - 1];
                if (dot == 0 || round == 0 || round == dot || At(x + 1, y) != round || At(x, y - 1) != round || At(x, y + 1) != round) continue;
                int again = 0;
                foreach (var (u, v) in Around) if (At(x + 2 * u, y + 2 * v) == dot && At(x + u, y + v) == round) again++;
                if (again < 2) continue;
                any = true;
                for (int v = -1; v <= 1; v++) for (int u = -1; u <= 1; u++) if (At(x + u, y + v) == round || (u, v) == (0, 0)) dotted[(y + v) * width + x + u] = true;
            }
        if (!any) return;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                if (!dotted[y * width + x]) continue;
                Span<int> sum = [0, 0, 0];
                int all = 0;
                for (int v = -1; v <= 1; v++)
                    for (int u = -1; u <= 1; u++)
                        if (x + u >= 0 && y + v >= 0 && x + u < width && y + v < height && dotted[(y + v) * width + x + u])
                        {
                            int weight = (2 - Math.Abs(u)) * (2 - Math.Abs(v)), colour = 3 * p[(y + v) * width + x + u];
                            all += weight;
                            for (int channel = 0; channel < 3; channel++) sum[channel] += weight * palette.Rgb[colour + channel];
                        }
                for (int v = 0; v < Scale; v++)
                    for (int u = 0; u < Scale; u++)
                    {
                        int at = (y * Scale + v) * width * Scale + x * Scale + u;
                        uint c = pixels[at], made = c & 0xFF000000;
                        for (int channel = 0; channel < 3; channel++)
                            made |= (uint)Math.Clamp((int)(c >> 8 * channel & 255) + sum[channel] / all - palette.Rgb[3 * p[y * width + x] + channel], 0, 255) << 8 * channel;
                        pixels[at] = made;
                    }
            }
    }
    static readonly (int, int)[] Around = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    /// <param name="pixels">The HD picture, twice as wide and high; its highest byte is the cover, which is replaced.</param>
    public static void Apply(Bitmap8 picture, uint[] pixels)
    {
        int width = picture.Width, height = picture.Height, wide = width * Scale, high = height * Scale;
        // The weights for the two places of a fine pixel in its pixel of the game
        var weights = new double[Scale][];
        for (int phase = 0; phase < Scale; phase++)
        {
            double at = (phase + 0.5) / Scale - 0.5;
            var w = Enumerable.Range(-Reach, 2 * Reach + 1).Select(o => Math.Exp(-(o - at) * (o - at) / (2 * Sigma * Sigma))).ToArray();
            double all = w.Sum();
            weights[phase] = [.. w.Select(v => v / all)];
        }
        // How far the smoothed value of a straight edge moves in half a fine pixel: so a straight edge stays sharp
        double half = 0.5 * (1.0 / Scale) / (Sigma * Math.Sqrt(2 * Math.PI));
        var rows = new double[wide * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < wide; x++)
            {
                double sum = 0;
                for (int o = -Reach; o <= Reach; o++) if (x / Scale + o is >= 0 and var nx && nx < width && picture.Pixels[y * width + nx] != 0) sum += weights[x % Scale][o + Reach];
                rows[y * wide + x] = sum;
            }
        var cover = new double[wide * high];
        for (int y = 0; y < high; y++)
            for (int x = 0; x < wide; x++)
            {
                double sum = 0;
                for (int o = -Reach; o <= Reach; o++) if (y / Scale + o is >= 0 and var ny && ny < height) sum += weights[y % Scale][o + Reach] * rows[ny * wide + x];
                cover[y * wide + x] = Math.Clamp((sum - 0.5) / (2 * half) + 0.5, 0, 1);
            }
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                double mean = 0;
                for (int v = 0; v < Scale; v++) for (int u = 0; u < Scale; u++) mean += cover[(y * Scale + v) * wide + x * Scale + u] / (Scale * Scale);
                bool solid = picture.Pixels[y * width + x] != 0, lost = solid ? mean < Swallowed : mean > 1 - Swallowed;
                for (int v = 0; v < Scale; v++)
                    for (int u = 0; u < Scale; u++)
                    {
                        int at = (y * Scale + v) * wide + x * Scale + u;
                        uint now = (uint)Math.Round(255 * cover[at]), before = pixels[at] >> 24;
                        if (lost) now = solid ? Math.Max(now, before) : Math.Min(now, before);
                        pixels[at] = pixels[at] & 0xFFFFFF | now << 24;
                    }
            }
    }
}
