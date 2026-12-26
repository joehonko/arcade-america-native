namespace ArcadeAmerica.Shell;

/// <summary>Colours made easier to tell apart for one kind of colour blindness (M6). Off: the original colours.</summary>
public enum ColourFilter { Off, RedWeak, GreenWeak, BlueWeak }

/// <summary>
/// Changes to the finished picture for accessibility (M6), after everything else is drawn. With both off, nothing is touched.
/// <para>Colour filters: "daltonizing". The colours a person with the chosen colour blindness would see are worked out with the matrices of
/// Machado, Oliveira and Fernandes (2009, full severity); what is lost is moved into colours that person still tells apart. The matrices are
/// used directly on the picture's values rather than on linear light: a simplification, which shifts colours a little more than the paper's
/// method would.</para>
/// <para>Reduced flashing: the picture's average brightness may change only <see cref="BrightnessPerSecond"/> a second. A larger jump, such as
/// the whole screen turning white, is spread over about a quarter of a second, so the picture cannot go from black to white and back more than
/// about twice a second (guidelines for people with photosensitive epilepsy say at most three). Weaker flashes are made softer, not fewer: a
/// grey picture that changes a little five times a second still does. No such place was found in the game (65 minutes of recorded play).
/// Movement of small things is not slowed, as it changes the average little.</para>
/// </summary>
public sealed class ScreenFilters
{
    /// <summary>In steps of 0 to 255 a second.</summary>
    public const double BrightnessPerSecond = 960;

    uint[]? _shown;
    int _shownMean = -1;
    double _waited; // milliseconds that have not been used for a change yet

    public ColourFilter Colours { get; set; }
    public bool ReducedFlashing { get; set; }

    /// <summary>Changes the colours of a palette of 256 (the 800 x 600 picture), which is cheaper than changing every pixel.</summary>
    public void OnPalette(uint[] palette)
    {
        if (Colours != ColourFilter.Off) Recolour(palette, palette.Length, Matrix(Colours));
    }

    /// <summary>Changes the finished picture in place; <paramref name="elapsed"/> is the time since the last picture, in milliseconds.</summary>
    public void OnPicture(uint[] pixels, int count, bool recolour, double elapsed)
    {
        if (recolour && Colours != ColourFilter.Off)
        {
            var m = Matrix(Colours);
            const int Rows = 64;
            int each = (count + Rows - 1) / Rows;
            Parallel.For(0, Rows, r => { int from = r * each; if (from < count) Recolour(pixels.AsSpan(from, Math.Min(each, count - from)), m); });
        }
        if (ReducedFlashing) Steady(pixels, count, elapsed);
        else _shownMean = -1;
    }

    void Steady(uint[] pixels, int count, double elapsed)
    {
        int mean = Mean(pixels, count);
        if (_shown == null || _shown.Length != count || _shownMean < 0)
        {
            _shown = (uint[])pixels.Clone();
            (_shownMean, _waited) = (mean, 0);
            return;
        }
        // On a very fast monitor so little is allowed for each picture that rounding would leave nothing of it, and the picture would never
        // change: then the time is saved up, and the picture before stays for these few milliseconds
        const int LeastStep = 4;
        _waited = Math.Min(100, _waited + Math.Max(0, elapsed));
        int allowed = (int)(BrightnessPerSecond * _waited / 1000);
        int change = mean - _shownMean;
        if (Math.Abs(change) > allowed && allowed < LeastStep)
        {
            Array.Copy(_shown, pixels, count);
            return;
        }
        _waited = 0;
        if (Math.Abs(change) > allowed)
        {
            int k = allowed * 256 / Math.Abs(change); // the share of the new picture, in 256ths
            var shown = _shown;
            Parallel.For(0, 64, r =>
            {
                int each = (count + 63) / 64, from = r * each, to = Math.Min(count, from + each);
                for (int i = from; i < to; i++) pixels[i] = Blend(shown[i], pixels[i], k);
            });
            mean = Mean(pixels, count);
        }
        Array.Copy(pixels, _shown, count);
        _shownMean = mean;
    }

    static uint Blend(uint old, uint now, int k)
    {
        uint r = (uint)(((int)(old & 0xFF) * (256 - k) + (int)(now & 0xFF) * k) >> 8);
        uint g = (uint)(((int)(old >> 8 & 0xFF) * (256 - k) + (int)(now >> 8 & 0xFF) * k) >> 8);
        uint b = (uint)(((int)(old >> 16 & 0xFF) * (256 - k) + (int)(now >> 16 & 0xFF) * k) >> 8);
        return 0xFF000000u | b << 16 | g << 8 | r;
    }

    /// <summary>The average brightness, 0 to 255, of every 7th pixel.</summary>
    public static int Mean(uint[] pixels, int count)
    {
        long sum = 0; int n = 0;
        for (int i = 0; i < count; i += 7, n++) { uint p = pixels[i]; sum += (54 * (p & 0xFF) + 183 * (p >> 8 & 0xFF) + 19 * (p >> 16 & 0xFF)) >> 8; }
        return n == 0 ? 0 : (int)(sum / n);
    }

    static void Recolour(uint[] colours, int count, int[] m) => Recolour(colours.AsSpan(0, count), m);

    static void Recolour(Span<uint> colours, int[] m)
    {
        for (int i = 0; i < colours.Length; i++)
        {
            uint p = colours[i];
            int r = (int)(p & 0xFF), g = (int)(p >> 8 & 0xFF), b = (int)(p >> 16 & 0xFF);
            int nr = Math.Clamp((m[0] * r + m[1] * g + m[2] * b) >> 12, 0, 255);
            int ng = Math.Clamp((m[3] * r + m[4] * g + m[5] * b) >> 12, 0, 255);
            int nb = Math.Clamp((m[6] * r + m[7] * g + m[8] * b) >> 12, 0, 255);
            colours[i] = (p & 0xFF000000u) | (uint)nb << 16 | (uint)ng << 8 | (uint)nr;
        }
    }

    static readonly int[][] Matrices = [[], Make(ColourFilter.RedWeak), Make(ColourFilter.GreenWeak), Make(ColourFilter.BlueWeak)];

    static int[] Matrix(ColourFilter f) => Matrices[(int)f];

    /// <summary>The whole change as one matrix in 4096ths: colour + shift × (colour − seen).</summary>
    public static int[] Make(ColourFilter f)
    {
        double[] seen = f switch
        {
            ColourFilter.RedWeak => [0.152286, 1.052583, -0.204868, 0.114503, 0.786281, 0.099216, -0.003882, -0.048116, 1.051998],
            ColourFilter.GreenWeak => [0.367322, 0.860646, -0.227968, 0.280085, 0.672501, 0.047413, -0.011820, 0.042940, 0.968881],
            _ => [1.255528, -0.076749, -0.178779, -0.078411, 0.930809, 0.147602, 0.004733, 0.691367, 0.303900],
        };
        // what red or green weakness loses goes into green and blue; what blue weakness loses, into red and green
        double[] shift = f == ColourFilter.BlueWeak ? [1, 0, 0.7, 0, 1, 0.7, 0, 0, 0] : [0, 0, 0, 0.7, 1, 0, 0.7, 0, 1];
        var result = new int[9];
        for (int row = 0; row < 3; row++)
            for (int col = 0; col < 3; col++)
            {
                double lost = 0;
                for (int k = 0; k < 3; k++) lost += shift[row * 3 + k] * ((k == col ? 1 : 0) - seen[k * 3 + col]);
                result[row * 3 + col] = (int)Math.Round(((row == col ? 1 : 0) + lost) * 4096);
            }
        return result;
    }
}
