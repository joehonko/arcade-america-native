using System.Runtime.InteropServices;
using ArcadeAmerica.Platform;

namespace ArcadeAmerica.Play;

/// <summary>
/// The window's side of choosing the game (M7): Windows' own folder dialog, and messages with our own button names. What is chosen, checked and remembered is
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

    public bool TryAgain(string message) =>
        Ask(message, "Choose another folder", "Quit") switch
        {
            null => MessageBoxW(0, message + "\n\nDo you want to choose another folder?", Title, YesNo | Warning) == Yes,
            var answer => answer == 0,
        };

    public DifferentAnswer Different(string message) =>
        Ask(message, "Play anyway", "Choose another folder", "Quit") switch
        {
            // Windows' own buttons can only ask one thing; whoever wants neither closes the folder dialog that follows
            null => MessageBoxW(0, message + "\n\nDo you want to play anyway?", Title, YesNo | Warning) == Yes ? DifferentAnswer.Play : DifferentAnswer.ChooseAnother,
            0 => DifferentAnswer.Play,
            1 => DifferentAnswer.ChooseAnother,
            _ => DifferentAnswer.Quit,
        };

    public void Tell(string message) => Message(message, Warning);

    const int Warning = 0x30, YesNo = 4, Yes = 6;
    static void Message(string text, int kind) => MessageBoxW(0, text, Title, kind);

    /// <summary>
    /// A warning with our own words on the buttons: those of a message box are named by Windows in the player's language, so our text could
    /// not speak of them (M8). The number of the button; closing the window counts as the last one, which quits. Null when Windows cannot
    /// show such a dialog.
    /// </summary>
    static unsafe int? Ask(string message, params string[] answers)
    {
        const int FirstButton = 100;
        const uint CanBeClosed = 0x8, SizeToContent = 0x1000000;
        var texts = answers.Append(message).Append(Title).Select(Marshal.StringToHGlobalUni).ToArray();
        try
        {
            var buttons = stackalloc DialogButton[answers.Length];
            for (int i = 0; i < answers.Length; i++) buttons[i] = new DialogButton { Id = FirstButton + i, Text = texts[i] };
            var dialog = new Dialog
            {
                Size = (uint)sizeof(Dialog), Flags = CanBeClosed | SizeToContent, Title = texts[^1], Content = texts[^2], Icon = WarningIcon,
                ButtonCount = (uint)answers.Length, Buttons = (nint)buttons, DefaultButton = FirstButton,
            };
            if (TaskDialogIndirect(&dialog, out int pressed, 0, 0) != 0) return null;
            return pressed >= FirstButton && pressed < FirstButton + answers.Length ? pressed - FirstButton : answers.Length - 1;
        }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException) { return null; }
        finally { foreach (nint t in texts) Marshal.FreeHGlobal(t); }
    }

    const nint WarningIcon = 0xFFFF; // TD_WARNING_ICON

    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct DialogButton { public int Id; public nint Text; }

    /// <summary>TASKDIALOGCONFIG of commctrl.h, which is packed without gaps.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct Dialog
    {
        public uint Size; public nint Owner, Instance; public uint Flags, CommonButtons; public nint Title, Icon, Instruction, Content;
        public uint ButtonCount; public nint Buttons; public int DefaultButton; public uint RadioCount; public nint Radios; public int DefaultRadio;
        public nint Verification, Expanded, ExpandedControl, CollapsedControl, FooterIcon, Footer, Callback, CallbackData; public uint Width;
    }

    [DllImport("comctl32")] static extern unsafe int TaskDialogIndirect(Dialog* config, out int button, nint radio, nint verified);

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
