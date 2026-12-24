using System.Runtime.InteropServices;

namespace ArcadeAmerica.Probe;

/// <summary>
/// Keeps the original silent while it is played next to the engine for hours. Only the program started here is muted, in Windows' own volume
/// list, and never while its sound is recorded. Windows remembers that for the private copy, so it is taken back at the end.
/// </summary>
sealed class Silence : IDisposable
{
    readonly int _pid;
    readonly Thread _thread;
    volatile bool _stop;

    public Silence(int pid)
    {
        _pid = pid;
        _thread = new Thread(() => { while (!_stop) { Mute(true); Thread.Sleep(40); } Mute(false); }) { IsBackground = true };
        _thread.Start();
    }

    public void Dispose() { _stop = true; _thread.Join(); }

    void Mute(bool on)
    {
        try
        {
            var all = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            all.GetDefaultAudioEndpoint(0, 1, out var device);
            var id = typeof(IAudioSessionManager2).GUID;
            device.Activate(ref id, 1, 0, out object o);
            ((IAudioSessionManager2)o).GetSessionEnumerator(out var sessions);
            sessions.GetCount(out int count);
            for (int i = 0; i < count; i++)
            {
                sessions.GetSession(i, out object session);
                ((IAudioSessionControl2)session).GetProcessId(out int pid);
                var none = Guid.Empty;
                if (pid == _pid) ((ISimpleAudioVolume)session).SetMute(on, ref none);
            }
        }
        catch (COMException) { } // no sound device, or one that has just gone
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator { void Unused(); void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device); }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice { void Activate(ref Guid id, int context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object o); }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2 { void Unused1(); void Unused2(); void GetSessionEnumerator(out IAudioSessionEnumerator sessions); }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator { void GetCount(out int count); void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session); }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        void Unused1(); void Unused2(); void Unused3(); void Unused4(); void Unused5(); void Unused6(); void Unused7(); void Unused8(); void Unused9(); void Unused10(); void Unused11();
        void GetProcessId(out int pid);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISimpleAudioVolume { void Unused1(); void Unused2(); void SetMute(bool on, ref Guid context); }
}
