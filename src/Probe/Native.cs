using System.Runtime.InteropServices;
using System.Text;

namespace ArcadeAmerica.Probe;

/// <summary>Win32 calls used by the probe. Process memory is opened for reading only, except by Steering (M8), for the process the probe started.</summary>
static class Native
{
    public const uint DesktopAll = 0x01FF, ProcessRead = 0x0410;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct StartupInfo
    {
        public int cb; public string? reserved; public string? desktop; public string? title;
        public int x, y, w, h, cx, cy, fill, flags; public short show, cbReserved2; public nint reserved2, hIn, hOut, hErr;
    }
    [StructLayout(LayoutKind.Sequential)] public struct ProcessInfo { public nint process, thread; public int pid, tid; }
    [StructLayout(LayoutKind.Sequential)]
    public struct MemInfo { public nint baseAddress, allocationBase; public uint allocProtect, pad; public nint size; public uint state, protect, type, pad2; }
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int l, t, r, b; }

    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern nint CreateDesktopW(string name, nint device, nint devmode, int flags, uint access, nint sa);
    [DllImport("user32", SetLastError = true)] public static extern bool SetThreadDesktop(nint desktop);
    public delegate bool EnumProc(nint hwnd, nint arg);
    [DllImport("user32")] public static extern bool EnumDesktopWindows(nint desktop, EnumProc proc, nint arg);
    [DllImport("user32")] public static extern bool EnumChildWindows(nint parent, EnumProc proc, nint arg);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int GetClassNameW(nint hwnd, StringBuilder s, int max);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int GetWindowTextW(nint hwnd, StringBuilder s, int max);
    [DllImport("user32")] public static extern int GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32")] public static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] public static extern bool GetWindowRect(nint hwnd, out Rect r);
    [DllImport("user32")] public static extern bool PostMessageW(nint hwnd, uint msg, nint w, nint l);
    [DllImport("user32")] public static extern int GetDlgCtrlID(nint hwnd);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern nint SendMessageW(nint hwnd, uint msg, nint w, string l);
    [DllImport("user32")] public static extern uint MapVirtualKeyW(uint code, uint type);
    [DllImport("user32")] public static extern bool PrintWindow(nint hwnd, nint hdc, uint flags);
    [DllImport("user32")] public static extern nint GetDC(nint hwnd);
    [DllImport("user32")] public static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32")] public static extern bool BitBlt(nint d, int x, int y, int w, int h, nint s, int sx, int sy, uint rop);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool CreateProcessW(string? app, StringBuilder cmd, nint pa, nint ta, bool inherit, uint flags, nint env, string? dir, ref StartupInfo si, out ProcessInfo pi);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] public static extern int AddFontResourceW(string file);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] public static extern bool RemoveFontResourceW(string file);
    [DllImport("kernel32", SetLastError = true)] public static extern nint OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32")] public static extern nint VirtualQueryEx(nint p, nint address, out MemInfo info, nint len);
    [DllImport("kernel32")] public static extern unsafe bool ReadProcessMemory(nint p, nint address, void* buffer, nint size, out nint read);
    [DllImport("winmm")] public static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm")] public static extern uint timeGetTime();
    [DllImport("kernel32")] public static extern unsafe bool WriteProcessMemory(nint p, nint address, void* buffer, nint size, out nint written);
    [DllImport("kernel32")] public static extern nint VirtualAllocEx(nint p, nint address, nint size, uint kind, uint protect);
    [DllImport("ntdll")] public static extern int NtSuspendProcess(nint process);
    [DllImport("ntdll")] public static extern int NtResumeProcess(nint process);
    [DllImport("kernel32")] public static extern bool VirtualProtectEx(nint p, nint address, nint size, uint protect, out uint before);
    [DllImport("psapi")] public static extern bool EnumProcessModulesEx(nint p, [Out] nint[] modules, int size, out int needed, uint which);
    [DllImport("psapi", CharSet = CharSet.Unicode)] public static extern int GetModuleBaseNameW(nint p, nint module, StringBuilder name, int max);
}
