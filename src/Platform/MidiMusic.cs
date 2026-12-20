using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Platform;

/// <summary>
/// Plays the game's music on Windows' own synthesizer, as the original does. It has its own thread, so that the music keeps time
/// whatever the window does. Loudness is applied to each channel's volume messages, which leaves the program's other sounds alone.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class MidiMusic : IDisposable
{
    const int AnyDevice = -1, Channels = 16, Controller = 0xB0, VolumeController = 7, AllNotesOff = 0x7B, UsualVolume = 100, Loudest = 0xFFFF;

    readonly object _lock = new();
    readonly Thread _thread;
    readonly int[] _channelVolume = [.. Enumerable.Repeat(UsualVolume, Channels)];
    nint _device;
    // The piece being played. A new one gets a new number, which tells the thread to drop the old one
    MusicTrack? _track;
    int _repeats, _number, _volume = Loudest;
    double _from;
    bool _paused, _closing;

    public Action<string> Log { get; init; } = Console.Error.WriteLine;

    public MidiMusic()
    {
        _thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "music" };
        _thread.Start();
    }

    /// <param name="from">Milliseconds since it began, for a saved game: instruments and volumes are set as they were then, the notes start from there.</param>
    public void Play(MusicTrack track, int repeats, double from = 0) => Change(() => (_track, _repeats, _from) = (track, repeats, from));
    public void Stop() => Change(() => _track = null);

    void Change(Action change)
    {
        lock (_lock) { change(); _number++; Monitor.PulseAll(_lock); }
    }

    public void Pause(bool on)
    {
        lock (_lock) { _paused = on; Monitor.PulseAll(_lock); }
    }

    public void SetVolume(int volume)
    {
        lock (_lock)
        {
            if (volume == _volume) return;
            _volume = volume;
            for (int c = 0; c < Channels; c++) SendVolume(c);
        }
    }

    void Run()
    {
        timeBeginPeriod(1);
        int playing = -1, next = 0, rounds = 0;
        double position = 0; // milliseconds from the start of the piece
        var clock = Stopwatch.StartNew();
        lock (_lock)
        {
            while (!_closing)
            {
                if (playing != _number)
                {
                    Silence();
                    (playing, next, position, rounds) = (_number, 0, 0, 0);
                    if (_track != null && !Open()) _track = null;
                    Array.Fill(_channelVolume, UsualVolume);
                    for (int c = 0; c < Channels; c++) SendVolume(c);
                    if (_track != null && _from > 0)
                    {
                        (rounds, position) = Start(_track, _from);
                        foreach (int message in SetUpMessages(_track, rounds, position)) Send(message);
                        while (next < _track.Events.Count && _track.Events[next].Time <= position) next++;
                    }
                    clock.Restart();
                }
                if (_track == null || _paused)
                {
                    Silence();
                    Monitor.Wait(_lock);
                    clock.Restart();
                    continue;
                }
                position += clock.Elapsed.TotalMilliseconds;
                clock.Restart();
                while (next < _track.Events.Count && _track.Events[next].Time <= position) Send(_track.Events[next++].Message);
                if (next == _track.Events.Count && position >= _track.Milliseconds)
                {
                    if (_repeats >= 0 && rounds++ >= _repeats) { _track = null; continue; }
                    position -= _track.Milliseconds;
                    next = 0;
                }
                Monitor.Wait(_lock, 1);
            }
            Silence();
        }
        if (_device != 0) midiOutClose(_device);
        timeEndPeriod(1);
    }

    /// <summary>How often a piece has been played to its end after so long, and where in it that is.</summary>
    static (int Rounds, double Position) Start(MusicTrack track, double from) =>
        track.Milliseconds <= 0 ? (0, 0) : ((int)(from / track.Milliseconds), from % track.Milliseconds);

    /// <summary>Everything up to a place in the piece except notes: without it the rest would be played by the wrong instruments.</summary>
    public static IEnumerable<int> SetUpMessages(MusicTrack track, int rounds, double position)
    {
        const int NoteOff = 0x80, NoteOn = 0x90, NotePressure = 0xA0;
        // After a repeat the end of the piece has had its effect too
        return track.Events.Where(e => rounds > 0 && e.Time > position).Concat(track.Events.Where(e => e.Time <= position))
            .Select(e => e.Message).Where(m => (m & 0xF0) is not (NoteOff or NoteOn or NotePressure));
    }

    bool Open()
    {
        if (_device != 0) return true;
        int error = midiOutOpen(out _device, AnyDevice, 0, 0, 0);
        if (error != 0) { _device = 0; Log($"no music: Windows' synthesizer does not open (error {error})"); }
        return error == 0;
    }

    void Send(int message)
    {
        if ((message & 0xF0) == Controller && (message >> 8 & 0x7F) == VolumeController)
        {
            _channelVolume[message & 15] = message >> 16 & 0x7F;
            SendVolume(message & 15);
        }
        else if (_device != 0) midiOutShortMsg(_device, message);
    }

    void SendVolume(int channel)
    {
        if (_device != 0) midiOutShortMsg(_device, Controller | channel | VolumeController << 8 | (int)((long)_channelVolume[channel] * _volume / Loudest) << 16);
    }

    void Silence()
    {
        if (_device != 0) for (int c = 0; c < Channels; c++) midiOutShortMsg(_device, Controller | c | AllNotesOff << 8);
    }

    public void Dispose()
    {
        lock (_lock) { _closing = true; Monitor.PulseAll(_lock); }
        _thread.Join(2000);
    }

    [DllImport("winmm")] static extern int midiOutOpen(out nint device, int id, nint callback, nint instance, int flags);
    [DllImport("winmm")] static extern int midiOutShortMsg(nint device, int message);
    [DllImport("winmm")] static extern int midiOutClose(nint device);
    [DllImport("winmm")] static extern int timeBeginPeriod(int period);
    [DllImport("winmm")] static extern int timeEndPeriod(int period);
}
