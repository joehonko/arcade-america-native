using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ArcadeAmerica.Hd;

/// <summary>
/// Ties the helper programs (waifu2x, Whisper) to this one: Windows ends them with it, however it ends, also when it is killed. Without this a
/// helper went on alone until its picture or clip was done (M8). A job object does it: when its last handle closes, everything in it is ended.
/// </summary>
public static class HelperProgram
{
    static readonly nint Job = OperatingSystem.IsWindows() ? Create() : 0;

    /// <summary>Starts a program that ends with this one. The job is only a safety net: if Windows refuses it, the program runs all the same.</summary>
    public static Process Start(ProcessStartInfo start)
    {
        var process = Process.Start(start)!;
        if (Job != 0) try { AssignProcessToJobObject(Job, process.Handle); } catch (InvalidOperationException) { } // it has ended already
        return process;
    }

    static nint Create()
    {
        nint job = CreateJobObjectW(0, null);
        if (job == 0) return 0;
        var limits = new Limits { Flags = EndWithTheJob };
        return SetInformationJobObject(job, ExtendedLimits, ref limits, Marshal.SizeOf<Limits>()) ? job : 0; // never closed: that is Windows' part
    }

    const int ExtendedLimits = 9;
    const uint EndWithTheJob = 0x2000;

    /// <summary>JOBOBJECT_EXTENDED_LIMIT_INFORMATION.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct Limits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public nuint LeastMemory, MostMemory;
        public uint Processes;
        public nuint Affinity;
        public uint Priority, Scheduling;
        public ulong Reads, Writes, Others, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemory, JobMemory, PeakProcess, PeakJob;
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern nint CreateJobObjectW(nint security, string? name);
    [DllImport("kernel32")] static extern bool SetInformationJobObject(nint job, int kind, ref Limits limits, int size);
    [DllImport("kernel32")] static extern bool AssignProcessToJobObject(nint job, nint process);
}
