using System.Runtime.InteropServices;
using ArcadeAmerica.Platform;

namespace ArcadeAmerica.Play;

/// <summary>
/// The window's side of choosing the game (M7): Windows' own folder dialog and message boxes. What is chosen, checked and remembered is
/// decided in GameChoice, which is tested; this file only shows things.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
sealed class FolderPicker : IGameChooser
{
    const string Title = "Arcade America";
    bool _welcomed;

    public string? PickFolder()
    {
        if (!_welcomed)
        {
            _welcomed = true;
            Message("Welcome! This program plays your own copy of Arcade America (7th Level, 1996). The game itself is not included.\n\n" +
                "In the next window, choose the ARCADE folder of your installed game, or your Arcade America CD, or the folder you unpacked " +
                "the CD's ISO into. Your files are only read, never changed.", 0x40);
        }
        string? chosen = null;
        var thread = new Thread(() => chosen = Show()); // the dialog needs a thread of its own kind (single-threaded apartment)
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return chosen;
    }

    public bool TryAgain(string message) => Message(message + "\n\nPress Retry to choose another folder.", RetryCancel | Warning) == Retry;

    public DifferentAnswer Different(string message) =>
        Message(message + "\n\nYes: play anyway.\nNo: choose another folder.\nCancel: quit.", YesNoCancel | Warning) switch
        {
            Yes => DifferentAnswer.Play,
            No => DifferentAnswer.ChooseAnother,
            _ => DifferentAnswer.Quit,
        };

    public void Tell(string message) => Message(message, Warning);

    const int Warning = 0x30, RetryCancel = 5, YesNoCancel = 3, Retry = 4, Yes = 6, No = 7;
    static int Message(string text, int kind) => MessageBoxW(0, text, Title, kind);

    static string? Show()
    {
        const uint PickFolders = 0x20, FileSystemOnly = 0x40, PathMustExist = 0x800, FileSystemPath = 0x80058000;
        var dialog = (IFileDialog)new FileOpenDialog();
        try
        {
            dialog.GetOptions(out uint options);
            dialog.SetOptions(options | PickFolders | FileSystemOnly | PathMustExist);
            dialog.SetTitle("Choose your Arcade America folder (ARCADE), or the CD");
            dialog.SetOkButtonLabel("Use this folder");
            if (dialog.Show(0) != 0) return null; // closed
            dialog.GetResult(out var item);
            item.GetDisplayName(FileSystemPath, out var path);
            return path;
        }
        catch (COMException) { return null; }
        finally { Marshal.ReleaseComObject(dialog); }
    }

    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int MessageBoxW(nint owner, string text, string title, int kind);

    [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
    class FileOpenDialog;

    // the methods in the order of Windows' table (shobjidl.h); those not used are declared only to keep the order
    [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileDialog
    {
        [PreserveSig] int Show(nint owner);
        void SetFileTypes(uint count, nint types);
        void SetFileTypeIndex(uint index);
        void GetFileTypeIndex(out uint index);
        void Advise(nint events, out uint cookie);
        void Unadvise(uint cookie);
        void SetOptions(uint options);
        void GetOptions(out uint options);
        void SetDefaultFolder(IShellItem item);
        void SetFolder(IShellItem item);
        void GetFolder(out IShellItem item);
        void GetCurrentSelection(out IShellItem item);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        void GetResult(out IShellItem item);
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(nint context, ref Guid handler, ref Guid id, out nint result);
        void GetParent(out IShellItem parent);
        void GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    }
}
