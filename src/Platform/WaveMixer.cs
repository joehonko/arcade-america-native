using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Platform;

/// <summary>
/// Plays the game's clips. It adds them up as the original does (ARCADA02 11E4: a plain sum, cut off at the limits) and sends the sum
/// through Windows' ordinary sound output, the one the original and the music use. That matters for the loudness: on a computer whose
/// sound driver raises ordinary program sound, clips sent another way are too soft next to the music.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed unsafe class WaveMixer : IDisposable
{
    const int Rate = 22050, Buffers = 6, SamplesPerBuffer = Rate / 100, AnyDevice = -1, TellByEvent = 0x50000, Done = 1, RetryMs = 1000, Loudest = 0xFFFF;

    sealed class Voice(short[] samples, int repeats, bool speaks)
    {
        public readonly short[] Stored = samples;
        public readonly bool Speaks = speaks;
        public short[] Samples = samples;
        public int Repeats = repeats, At;

        public void Set(double raised) => Samples = Speaks && raised > 1 ? SoundLevels.Raise(Stored, raised, Rate) : Stored;
    }

    /// <summary>The other sounds go down within 60 ms when somebody speaks, and come back within half a second.</summary>
    const double DownPerSecond = 1 / 0.06, UpPerSecond = 1 / 0.5;

    readonly object _lock = new();
    readonly Dictionary<int, Voice> _voices = [];
    readonly Thread? _thread;
    int _volume = Loudest;
    SoundLevels _levels = SoundLevels.Original;
    double _behind = 1; // what is left of the other sounds at this moment
    bool _paused;
    volatile bool _closing;

    public Action<string> Log { get; init; } = Console.Error.WriteLine;
    /// <summary>What is to be left of the music from now on, because somebody speaks or has finished. Comes from the sound thread.</summary>
    public Action<double>? MusicBehindSpeech { get; set; }

    /// <param name="plays">False: nothing is sent to Windows, for tests of <see cref="Mix"/>.</param>
    public WaveMixer(bool plays = true)
    {
        if (!plays) return;
        _thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "sounds" };
        _thread.Start();
    }

    /// <param name="repeats">How often again; below 0 for ever.</param>
    /// <param name="fadeOut">Milliseconds at the end over which a clip played once goes silent.</param>
    /// <param name="from">Milliseconds since it began, for a saved game that goes on in the middle of a clip.</param>
    public void Play(int id, SoundClip clip, int repeats, int fadeOut, double from = 0)
    {
        // Verified: all 1,753 clips are like this
        if (clip.SampleRate != Rate || clip.Channels != 1) { Log($"sound {id} is not played: {clip.SampleRate} Hz, {clip.Channels} channels"); return; }
        var samples = clip.Decode();
        if (samples.Length == 0) return;
        if (fadeOut > 0 && repeats == 0)
        {
            long length = (long)fadeOut * Rate / 1000;
            for (long i = Math.Max(0, samples.Length - length); i < samples.Length; i++) samples[i] = (short)(samples[i] * (samples.Length - i) / length);
        }
        long at = (long)(Math.Max(0, from) * Rate / 1000), rounds = at / samples.Length;
        if (repeats >= 0 && rounds > repeats) return; // it is over already
        var voice = new Voice(samples, repeats < 0 ? repeats : repeats - (int)rounds, clip.IsSpeech) { At = (int)(at % samples.Length) };
        lock (_lock) { voice.Set(_levels.Speech); _voices[id] = voice; }
    }

    public void Stop(int id) { lock (_lock) _voices.Remove(id); }
    public void Pause(bool on) { lock (_lock) _paused = on; }
    /// <summary>0 to 65535.</summary>
    public void SetVolume(int volume) { lock (_lock) _volume = volume; }

    public void SetLevels(SoundLevels levels)
    {
        lock (_lock)
        {
            if (levels == _levels) return;
            _levels = levels;
            foreach (var voice in _voices.Values) voice.Set(levels.Speech);
        }
    }

    /// <summary>The next piece of what is heard.</summary>
    public void Mix(Span<short> into)
    {
        into.Clear();
        double before, after;
        lock (_lock)
        {
            if (_paused) return;
            before = _behind;
            double wanted = _voices.Values.Any(v => v.Speaks) ? _levels.BehindSpeech : 1, seconds = (double)into.Length / Rate;
            after = _behind = Math.Clamp(wanted, before - DownPerSecond * seconds, before + UpPerSecond * seconds);
            double from = before * _levels.Effects, to = after * _levels.Effects;
            foreach (var (id, voice) in _voices)
            {
                bool asStored = voice.Speaks || from == 1 && to == 1;
                for (int i = 0; i < into.Length; i++)
                {
                    if (voice.At == voice.Samples.Length)
                    {
                        if (voice.Repeats == 0) { _voices.Remove(id); break; }
                        if (voice.Repeats > 0) voice.Repeats--;
                        voice.At = 0;
                    }
                    int sample = voice.Samples[voice.At++];
                    if (!asStored) sample = (int)(sample * (from + (to - from) * i / into.Length));
                    into[i] = (short)Math.Clamp(into[i] + sample, -short.MaxValue, short.MaxValue);
                }
            }
            if (_volume != Loudest) foreach (ref short s in into) s = (short)((long)s * _volume / Loudest);
        }
        if (after != before) MusicBehindSpeech?.Invoke(after);
    }

    void Run()
    {
        bool told = false;
        while (!_closing)
        {
            int error = PlayUntilAnError();
            if (_closing) return;
            if (!told) Log($"no sound: Windows' sound output does not work (error {error}); trying again");
            told = true;
            // What should have been heard meanwhile is not heard late
            lock (_lock) foreach (var (id, voice) in _voices) if (voice.Repeats >= 0) _voices.Remove(id);
            Thread.Sleep(RetryMs);
        }
    }

    int PlayUntilAnError()
    {
        var format = new WaveFormat { Tag = 1, Channels = 1, Rate = Rate, BytesPerSecond = Rate * 2, Align = 2, Bits = 16 };
        using var free = new AutoResetEvent(false); // Windows sets it when a buffer has been played
        int error = waveOutOpen(out nint device, AnyDevice, &format, free.SafeWaitHandle.DangerousGetHandle(), 0, TellByEvent);
        if (error != 0) return error;
        int size = sizeof(WaveHeader);
        var headers = (WaveHeader*)NativeMemory.AllocZeroed(Buffers, (nuint)size);
        var samples = (short*)NativeMemory.AllocZeroed(Buffers * SamplesPerBuffer, sizeof(short));
        for (int i = 0; i < Buffers && error == 0; i++)
        {
            headers[i].Data = (nint)(samples + i * SamplesPerBuffer);
            headers[i].Length = SamplesPerBuffer * sizeof(short);
            error = waveOutPrepareHeader(device, headers + i, size);
            headers[i].Flags |= Done;
        }
        for (int next = 0; !_closing && error == 0;)
        {
            if ((Volatile.Read(ref headers[next].Flags) & Done) == 0) { free.WaitOne(100); continue; }
            Mix(new Span<short>((void*)headers[next].Data, SamplesPerBuffer));
            headers[next].Flags &= ~Done;
            error = waveOutWrite(device, headers + next, size);
            next = (next + 1) % Buffers;
        }
        waveOutReset(device);
        for (int i = 0; i < Buffers; i++) waveOutUnprepareHeader(device, headers + i, size);
        // A device that is gone may still hold the memory: then it is better lost than freed
        if (waveOutClose(device) == 0) { NativeMemory.Free(headers); NativeMemory.Free(samples); }
        return error;
    }

    public void Dispose()
    {
        _closing = true;
        _thread?.Join(2000);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct WaveFormat { public short Tag, Channels; public int Rate, BytesPerSecond; public short Align, Bits, Extra; }

    [StructLayout(LayoutKind.Sequential)]
    struct WaveHeader { public nint Data; public int Length, Recorded; public nint User; public int Flags, Loops; public nint Next, Reserved; }

    [DllImport("winmm")] static extern int waveOutOpen(out nint device, int id, WaveFormat* format, nint callback, nint instance, int flags);
    [DllImport("winmm")] static extern int waveOutPrepareHeader(nint device, WaveHeader* header, int size);
    [DllImport("winmm")] static extern int waveOutUnprepareHeader(nint device, WaveHeader* header, int size);
    [DllImport("winmm")] static extern int waveOutWrite(nint device, WaveHeader* header, int size);
    [DllImport("winmm")] static extern int waveOutReset(nint device);
    [DllImport("winmm")] static extern int waveOutClose(nint device);
}
