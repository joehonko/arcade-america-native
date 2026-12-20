using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ArcadeAmerica.Probe;

/// <summary>
/// Records what one program plays, and nothing else, with Windows' process loopback. Mono, 16 bits. The file starts with silence up to the
/// moment recording began, so its time is the time since <c>clock</c> started.
/// </summary>
sealed class SoundCapture
{
    public const int Rate = 22050;
    const int Channels = 2;

    readonly Thread _thread;
    volatile bool _stop;
    Exception? _error;

    public SoundCapture(int pid, string path, Stopwatch clock)
    {
        _thread = new Thread(() => { try { Record(pid, path, clock); } catch (Exception e) { _error = e; } }) { IsBackground = true };
        _thread.Start();
    }

    public void Stop()
    {
        _stop = true;
        _thread.Join();
        if (_error != null) Console.WriteLine("! sound recording: " + _error.Message);
    }

    unsafe void Record(int pid, string path, Stopwatch clock)
    {
        var client = Activate(pid);
        var format = new WaveFormat { Tag = 1, Channels = Channels, Rate = Rate, BytesPerSecond = Rate * Channels * 2, Align = Channels * 2, Bits = 16 };
        const uint loopback = 0x20000, convert = 0x88000000;
        client.Initialize(0, loopback | convert, 5_000_000, 0, &format, 0);
        var service = typeof(IAudioCaptureClient).GUID;
        client.GetService(&service, out object o);
        var capture = (IAudioCaptureClient)o;
        client.Start();
        var samples = new List<short>();
        while (!_stop)
        {
            Thread.Sleep(10);
            for (capture.GetNextPacketSize(out uint waiting); waiting > 0; capture.GetNextPacketSize(out waiting))
            {
                capture.GetBuffer(out short* data, out uint frames, out uint flags, out _, out _);
                // Where Windows sends nothing, or at the start, silence keeps the file in step with the clock
                long now = clock.ElapsedMilliseconds * Rate / 1000 - frames;
                if (now - samples.Count > Rate / 5) samples.AddRange(new short[now - samples.Count]);
                for (int i = 0; i < frames; i++) samples.Add((flags & 2) != 0 ? (short)0 : (short)((data[2 * i] + data[2 * i + 1]) / 2));
                capture.ReleaseBuffer(frames);
            }
        }
        client.Stop();
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8); w.Write(36 + samples.Count * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(samples.Count * 2);
        w.Write(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(samples)));
    }

    static unsafe IAudioClient Activate(int pid)
    {
        int* options = stackalloc int[3] { 1, pid, 0 }; // process loopback, this process, with its children
        var variant = new BlobVariant { Type = 65, Size = 12, Data = (nint)options };
        var done = new Completion();
        var id = typeof(IAudioClient).GUID;
        Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback", &id, &variant, done, out var operation));
        if (!done.Event.WaitOne(5000)) throw new TimeoutException("Windows did not answer");
        operation.GetActivateResult(out int result, out object client);
        Marshal.ThrowExceptionForHR(result);
        return (IAudioClient)client;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct WaveFormat { public short Tag, Channels; public int Rate, BytesPerSecond; public short Align, Bits, Extra; }

    [StructLayout(LayoutKind.Sequential)]
    struct BlobVariant { public ushort Type; ushort _a, _b, _c; public int Size; public nint Data; }

    [ComVisible(true)]
    sealed class Completion : ICompletion, IAgile
    {
        public readonly ManualResetEvent Event = new(false);
        public void ActivateCompleted(IOperation operation) => Event.Set();
    }

    [DllImport("mmdevapi", CharSet = CharSet.Unicode)]
    static extern unsafe int ActivateAudioInterfaceAsync(string device, Guid* id, BlobVariant* options, ICompletion done, out IOperation operation);

    [ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAgile { }

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICompletion { void ActivateCompleted(IOperation operation); }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IOperation { void GetActivateResult(out int result, [MarshalAs(UnmanagedType.IUnknown)] out object client); }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    unsafe interface IAudioClient
    {
        void Initialize(int mode, uint flags, long duration, long period, WaveFormat* format, nint session);
        void GetBufferSize(out uint frames);
        void GetStreamLatency(out long latency);
        void GetCurrentPadding(out uint frames);
        void IsFormatSupported(int mode, WaveFormat* format, out nint closest);
        void GetMixFormat(out nint format);
        void GetDevicePeriod(out long standard, out long least);
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle(nint handle);
        void GetService(Guid* id, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    unsafe interface IAudioCaptureClient
    {
        void GetBuffer(out short* data, out uint frames, out uint flags, out ulong position, out ulong time);
        void ReleaseBuffer(uint frames);
        void GetNextPacketSize(out uint frames);
    }
}
