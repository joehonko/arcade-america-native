namespace ArcadeAmerica.Platform;

/// <summary>
/// How loud the kinds of sound are next to each other; 1 is the original's loudness. All of this is an addition of ours, and with
/// <see cref="Original"/> the sound is the original's to the last sample.
/// </summary>
/// <param name="Speech">How much louder speech becomes. Places that would be cut off are raised less.</param>
/// <param name="BehindSpeech">What is left of music and effects while somebody speaks.</param>
public sealed record SoundLevels(double Speech, double BehindSpeech, double Effects, double Music)
{
    public static readonly SoundLevels Original = new(1, 1, 1, 1);

    /// <summary>The loudest a raised clip gets: a little below the limit.</summary>
    const double Ceiling = 0.92 * short.MaxValue;

    /// <summary>
    /// Raises a whole clip. Around its loudest places it is raised less, evenly over a few hundredths of a second, so that nothing
    /// is cut off and nothing crackles.
    /// </summary>
    public static short[] Raise(short[] samples, double by, int rate)
    {
        int block = rate / 100; // the loudest sample of each hundredth of a second decides
        int blocks = (samples.Length + block - 1) / block;
        if (blocks == 0) return samples;
        var most = new double[blocks];
        for (int b = 0; b < blocks; b++)
        {
            double peak = 1;
            for (int i = b * block; i < Math.Min(samples.Length, (b + 1) * block); i++) peak = Math.Max(peak, Math.Abs((double)samples[i]));
            most[b] = Math.Clamp(Ceiling / peak, 1, by);
        }
        // Down in time before a loud place (5 blocks), slowly up again after it (30). Never above what the place itself allows
        double down = Math.Pow(by, 1 / 5.0), up = Math.Pow(by, 1 / 30.0);
        for (int b = 1; b < blocks; b++) most[b] = Math.Min(most[b], most[b - 1] * up);
        for (int b = blocks - 2; b >= 0; b--) most[b] = Math.Min(most[b], most[b + 1] * down);
        var raised = new short[samples.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            // Between the edges of two blocks the gain goes in a straight line; an edge has the smaller gain of its two blocks
            int b = i / block;
            double left = b == 0 ? most[0] : Math.Min(most[b - 1], most[b]), right = b == blocks - 1 ? most[b] : Math.Min(most[b], most[b + 1]);
            raised[i] = (short)Math.Clamp(samples[i] * (left + (right - left) * (i - b * block) / block), -short.MaxValue, short.MaxValue);
        }
        return raised;
    }
}
