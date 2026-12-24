using System.Runtime.InteropServices;

namespace ArcadeAmerica.Play;

/// <summary>
/// A gamepad that exists only inside SDL, for checks without hardware (Rehearsal): what it does takes the same way through SDL and
/// MonoGame as a real one. Buttons and axes are SDL's numbers for game controllers.
/// </summary>
sealed class VirtualPad
{
    const int GameController = 1, Axes = 6, Buttons = 15;
    int _index = -1;
    nint _pad;

    /// <param name="name">As another make's gamepad is called in SDL, for the names of its buttons.</param>
    public unsafe void Plug(string? name = null)
    {
        fixed (byte* called = System.Text.Encoding.UTF8.GetBytes((name ?? "Virtual Controller") + '\0'))
        {
            var d = new Description { Version = 1, Type = GameController, Axes = Axes, Buttons = Buttons, Name = called };
            _index = SDL_JoystickAttachVirtualEx(&d);
        }
        if (_index < 0) throw new InvalidOperationException("SDL has no virtual gamepad: " + Marshal.PtrToStringUTF8(SDL_GetError()));
        _pad = SDL_JoystickOpen(_index);
        SDL_JoystickSetVirtualAxis(_pad, 4, short.MinValue); // triggers rest at the lowest value
        SDL_JoystickSetVirtualAxis(_pad, 5, short.MinValue);
    }

    public void Unplug() { SDL_JoystickClose(_pad); SDL_JoystickDetachVirtual(_index); }
    public void Button(int button, bool down) => SDL_JoystickSetVirtualButton(_pad, button, (byte)(down ? 1 : 0));
    public void Axis(int axis, short value) => SDL_JoystickSetVirtualAxis(_pad, axis, value);

    [StructLayout(LayoutKind.Sequential)]
    unsafe struct Description // SDL_VirtualJoystickDesc
    {
        public ushort Version, Type, Axes, Buttons, Hats, Vendor, Product, Padding;
        public uint ButtonMask, AxisMask;
        public byte* Name;
        public nint UserData, Update, SetPlayerIndex, Rumble, RumbleTriggers, SetLed, SendEffect;
    }

    const string Sdl = "SDL2";
    [DllImport(Sdl)] static extern unsafe int SDL_JoystickAttachVirtualEx(Description* description);
    [DllImport(Sdl)] static extern int SDL_JoystickDetachVirtual(int index);
    [DllImport(Sdl)] static extern nint SDL_JoystickOpen(int index);
    [DllImport(Sdl)] static extern void SDL_JoystickClose(nint pad);
    [DllImport(Sdl)] static extern int SDL_JoystickSetVirtualButton(nint pad, int button, byte value);
    [DllImport(Sdl)] static extern int SDL_JoystickSetVirtualAxis(nint pad, int axis, short value);
    [DllImport(Sdl)] static extern nint SDL_GetError();
}
