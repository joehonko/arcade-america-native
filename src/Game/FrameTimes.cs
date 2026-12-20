using System.Diagnostics;
using System.Globalization;

namespace ArcadeAmerica.Play;

/// <summary>Measures the window's pictures for checks without a person: how often they come, how long making one takes, and memory.</summary>
sealed class FrameTimes
{
    readonly List<double> _between = [], _making = [];
    long _last, _began;

    public void Start() { _between.Clear(); _making.Clear(); (_last, _began) = (0, Stopwatch.GetTimestamp()); }

    /// <param name="made">When the work for this picture began.</param>
    public void Shown(long made)
    {
        if (_began == 0) return;
        long now = Stopwatch.GetTimestamp();
        _making.Add(Stopwatch.GetElapsedTime(made, now).TotalMilliseconds);
        if (_last != 0) _between.Add(Stopwatch.GetElapsedTime(_last, now).TotalMilliseconds);
        _last = now;
    }

    public string Report(long pictureMemory)
    {
        double seconds = Stopwatch.GetElapsedTime(_began).TotalSeconds;
        _began = 0;
        static string Of(List<double> all)
        {
            if (all.Count == 0) return "-";
            var sorted = all.Order().ToList();
            return string.Create(CultureInfo.InvariantCulture, $"average {all.Average():F2}, 99 % below {sorted[all.Count * 99 / 100]:F2}, longest {sorted[^1]:F2} ms");
        }
        using var process = Process.GetCurrentProcess();
        return string.Create(CultureInfo.InvariantCulture, $"{_making.Count / seconds:F1} pictures a second; between two: {Of(_between)}; making one: {Of(_making)}; memory {process.PrivateMemorySize64 / 1e6:F0} MB, HD pictures {pictureMemory / 1e6:F0} MB");
    }
}
