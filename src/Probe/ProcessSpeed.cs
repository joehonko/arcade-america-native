using System.Runtime.InteropServices;

namespace ArcadeAmerica.Probe;

public static class ProcessSpeed
{
    [DllImport("kernel32", SetLastError = true)] static extern bool SetProcessInformation(nint process, int what, uint[] value, int size);
    [DllImport("kernel32")] static extern nint GetCurrentProcess();

    /// <summary>
    /// This process asks for normal speed. Windows 11 keeps programs without a window on the slow economy cores while the program that
    /// started them is not in front (measured 2026-12-22: 4 of 16 processors busy, the others idle), and long searches work against a clock.
    /// </summary>
    public static void AskForNormal()
    {
        const int PowerThrottling = 4; // version 1, ExecutionSpeed under our control, and off
        if (OperatingSystem.IsWindows()) SetProcessInformation(GetCurrentProcess(), PowerThrottling, [1, 1, 0], 12);
    }
}
