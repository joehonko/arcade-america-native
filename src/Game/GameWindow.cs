using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using ArcadeAmerica.Shell;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace ArcadeAmerica.Play;

/// <summary>
/// The window: shows the game's pictures and the engine's menu, and passes on what the player does. Pictures are put together in
/// palette colours at the original's size, so that they are exactly those the tests and comparisons use, or with HD art and smooth movement
/// at twice that size (see Display). Alt+Enter: full screen.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
sealed class GameWindow : Microsoft.Xna.Framework.Game
{
    const int W = ReferenceComposer.Width, H = ReferenceComposer.Height;

    readonly GraphicsDeviceManager _graphics;
    readonly GameSession _game;
    readonly PlayerShell _shell;
    readonly EngineOptions _options;
    readonly IReadOnlyDictionary<int, MouseCursorPicture> _pictures;
    readonly Display _display;
    readonly HdArt _art;
    readonly FrameTimes _times = new();
    readonly Pads _pads = new();
    Point _windowed;
    SpriteBatch _batch = null!;
    Texture2D? _screen;
    RenderTarget2D? _enlarged;
    MenuDrawing _menu = null!;
    Cursors _cursors = null!;
    MouseCursor? _cursor;
    Moment? _shown;
    (int Options, int Art) _shownWith = (-1, -1);
    int _wheel;
    bool _fullScreen;
    string? _shotNow;

    /// <summary>For checks without a person: save the picture after so many seconds, then close.</summary>
    public (double Seconds, string File)? Shot { get; init; }
    public Rehearsal? Rehearsal { get; set; }

    /// <param name="display">Turns a moment of the game into what is shown: here the options for texts, colours, HD art and movement come in.</param>
    /// <param name="windowScale">Size of the window at the start, as a multiple of the original's.</param>
    public GameWindow(GameSession game, PlayerShell shell, IReadOnlyDictionary<int, MouseCursorPicture> cursors, Display display, HdArt art, double windowScale)
    {
        (_game, _shell, _options, _pictures, _display, _art) = (game, shell, shell.Options, cursors, display, art);
        var screen = GraphicsAdapter.DefaultAdapter.CurrentDisplayMode;
        double scale = Math.Min(windowScale, Math.Min((screen.Width - 40.0) / W, (screen.Height - 120.0) / H));
        _windowed = new Point((int)(W * scale), (int)(H * scale));
        _fullScreen = _options.FullScreen;
        _graphics = new GraphicsDeviceManager(this) { HardwareModeSwitch = false, IsFullScreen = _fullScreen };
        (_graphics.PreferredBackBufferWidth, _graphics.PreferredBackBufferHeight) = _fullScreen ? (screen.Width, screen.Height) : (_windowed.X, _windowed.Y);
        Window.AllowUserResizing = true;
        Window.Title = "Arcade America";
        Window.KeyDown += (_, e) => KeyPressed(e.Key);
        Window.KeyUp += (_, e) => _shell.KeyUp(WindowsKey(e.Key));
        Window.TextInput += (_, e) => _shell.Character(e.Character);
        _pads.Changed = _shell.PadChanged;
        _shell.MovePointer = p => { if (Rehearsal == null) Mouse.SetPosition(p.X, p.Y); };
    }

    protected override void LoadContent()
    {
        _batch = new SpriteBatch(GraphicsDevice);
        _cursors = new Cursors(GraphicsDevice, _pictures);
        _menu = new MenuDrawing(GraphicsDevice, _batch);
        _wheel = Mouse.GetState().ScrollWheelValue;
        if (Rehearsal != null) InactiveSleepTime = TimeSpan.Zero; // without a person the window has no focus, and would show half as many pictures
        _game.Start();
    }

    void KeyPressed(Keys key)
    {
        var now = Keyboard.GetState();
        if (key == Keys.Enter && (now.IsKeyDown(Keys.LeftAlt) || now.IsKeyDown(Keys.RightAlt))) { _options.FullScreen = !_options.FullScreen; return; }
        _shell.KeyDown(WindowsKey(key), shift: now.IsKeyDown(Keys.LeftShift) || now.IsKeyDown(Keys.RightShift), control: now.IsKeyDown(Keys.LeftControl) || now.IsKeyDown(Keys.RightControl));
    }

    /// <summary>MonoGame uses Windows' key numbers, but tells left and right apart where Windows' messages do not.</summary>
    static int WindowsKey(Keys key) => key switch
    {
        Keys.LeftShift or Keys.RightShift => 0x10,
        Keys.LeftControl or Keys.RightControl => 0x11,
        Keys.LeftAlt or Keys.RightAlt => 0x12,
        _ => (int)key,
    };

    protected override void Update(GameTime time)
    {
        if (_game.HasEnded) Exit();
        ApplyDisplay();
        // Normally 60 pictures a second. Movement is smooth only with one for each of the monitor's own; that is what the graphics card waits for
        if (IsFixedTimeStep == _options.SmoothMovement) IsFixedTimeStep = !_options.SmoothMovement;
        var size = GraphicsDevice.PresentationParameters;
        _shell.Resize(size.BackBufferWidth, size.BackBufferHeight);
        long now = Environment.TickCount64;
        Rehearsal?.Update(now);
        bool active = Rehearsal?.Active ?? IsActive;
        _shell.Update(now, active);
        var (pad, style) = _pads.Read();
        if (Rehearsal is { HasVirtualPad: false }) (pad, style) = (Rehearsal.Pad, PadStyle.Xbox);
        _shell.Pad(active ? pad : default, style);
        if (active) PassMouse();
        ChooseCursor();
        base.Update(time);
    }

    void ApplyDisplay()
    {
        if (_fullScreen == _options.FullScreen) return;
        _fullScreen = _options.FullScreen;
        _shell.DisplayChanges();
        var screen = GraphicsDevice.Adapter.CurrentDisplayMode;
        if (_fullScreen) _windowed = Window.ClientBounds.Size;
        (_graphics.PreferredBackBufferWidth, _graphics.PreferredBackBufferHeight) = _fullScreen ? (screen.Width, screen.Height) : (_windowed.X, _windowed.Y);
        _graphics.IsFullScreen = _fullScreen;
        _graphics.ApplyChanges();
    }

    void PassMouse()
    {
        if (Rehearsal != null)
        {
            if (Rehearsal.Mouse is not { } m) return;
            var (x, y) = (_shell.IsMenuOpen ? _shell.MenuPlace : _shell.Place).ToWindow(m.X - ReferenceComposer.OriginX, m.Y - ReferenceComposer.OriginY);
            _shell.Mouse(x, y, Rehearsal.Buttons);
            return;
        }
        var now = Mouse.GetState();
        var down = (now.LeftButton == ButtonState.Pressed ? MouseButtons.Left : 0) | (now.RightButton == ButtonState.Pressed ? MouseButtons.Right : 0);
        int wheel = now.ScrollWheelValue - _wheel;
        _wheel = now.ScrollWheelValue;
        _shell.Mouse(now.X, now.Y, down, wheel);
    }

    void ChooseCursor()
    {
        const int Arrow = 1;
        var cursor = _shell.IsMenuOpen ? MouseCursor.Arrow : _cursors.Get(_game.Moment?.Cursor ?? Arrow, _shell.Place.Scale);
        if (cursor != null && cursor != _cursor) Mouse.SetCursor(_cursor = cursor);
        if (IsMouseVisible != (cursor != null)) IsMouseVisible = cursor != null;
    }

    long _pictureAt;

    protected override void Draw(GameTime time)
    {
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_game.Moment is { } moment && (!ReferenceEquals(moment, _shown) || _shownWith != (_options.Version, _art.Version)))
        {
            (_shown, _shownWith) = (moment, (_options.Version, _art.Version));
            long at = System.Diagnostics.Stopwatch.GetTimestamp();
            double elapsed = _pictureAt == 0 ? 1000.0 / 60 : (at - _pictureAt) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            _pictureAt = at;
            var (width, height, pixels) = _display.Draw(moment, elapsed);
            if (_screen == null || _screen.Width != width) { _screen?.Dispose(); _screen = new Texture2D(GraphicsDevice, width, height); }
            _screen.SetData(pixels);
        }
        _times.Shown(began);
        GraphicsDevice.Clear(Color.Black);
        if (_screen != null)
        {
            var place = _shell.Place;
            // The HD pictures have pixels of their own; the game's enlarged ones are equally large at any whole multiple of the original's size
            bool whole = _display.ShowsHdArt ? place.Width % _screen.Width == 0 : place.IsWhole;
            double scale = place.Width / (double)_screen.Width;
            // Sharp at a size that is no whole multiple: first enlarge every pixel to the next whole multiple, then shrink softly
            bool sharp = _options.Smoothing == Smoothing.Sharp && !whole && scale > 1;
            if (sharp) Enlarge((int)Math.Ceiling(scale));
            bool points = whole && _options.Smoothing != Smoothing.Smooth;
            GraphicsDevice.Clear(Color.Black);
            _batch.Begin(samplerState: points ? SamplerState.PointClamp : SamplerState.LinearClamp, blendState: BlendState.Opaque);
            _batch.Draw(sharp ? _enlarged : _screen, new Rectangle(place.X, place.Y, place.Width, place.Height), Color.White);
            _batch.End();
        }
        var menu = _shell.Menu;
        string? notice = _shell.Notice;
        var mark = menu == null ? _shell.Mark : null;
        string? caption = menu == null ? _shell.Caption : null;
        if (menu != null || notice != null || mark != null || caption != null)
        {
            _menu.LetGoOfOldTexts();
            _batch.Begin(samplerState: SamplerState.LinearClamp, blendState: BlendState.AlphaBlend);
            if (mark is { } at)
            {
                var place = _shell.Place;
                double scale = place.Width / 800.0;
                _menu.DrawMark(place.X + (int)Math.Round(at.X * scale), place.Y + (int)Math.Round(at.Y * scale), scale);
            }
            if (menu != null) _menu.Draw(menu, _shell.MenuPlace, GraphicsDevice.Viewport.Bounds);
            else
            {
                // the caption at the bottom; a notice at the same time goes above it
                if (caption != null) _menu.DrawNotice(caption, _shell.MenuPlace);
                if (notice != null) _menu.DrawNotice(notice, _shell.MenuPlace, caption != null ? 584 - 40 - 28 * 2 : 584);
            }
            _batch.End();
        }
        if (_shotNow is { } file) { _shotNow = null; SaveShot(file); }
        if (Shot is { } shot && time.TotalGameTime.TotalSeconds >= shot.Seconds) { SaveShot(shot.File); Exit(); }
        base.Draw(time);
    }

    void Enlarge(int times)
    {
        if (_enlarged == null || _enlarged.Width != _screen!.Width * times)
        {
            _enlarged?.Dispose();
            _enlarged = new RenderTarget2D(GraphicsDevice, _screen!.Width * times, _screen.Height * times);
        }
        GraphicsDevice.SetRenderTarget(_enlarged);
        _batch.Begin(samplerState: SamplerState.PointClamp, blendState: BlendState.Opaque);
        _batch.Draw(_screen, _enlarged.Bounds, Color.White);
        _batch.End();
        GraphicsDevice.SetRenderTarget(null);
    }

    public Action<string>? Log { get; init; }

    /// <summary>Begins to measure the pictures, or ends it and says what came out.</summary>
    public void Measure(bool on)
    {
        if (on) { _times.Start(); return; }
        var bounds = Window.ClientBounds;
        Log?.Invoke($"HD art {_options.HdArt}, smooth movement {_options.SmoothMovement}, window {bounds.Width} x {bounds.Height}: {_times.Report(_art.Memory)}");
    }

    /// <summary>Saves the next picture.</summary>
    public void TakeShot(string file) => _shotNow = file;

    public void SetWindowSize(int width, int height)
    {
        (_graphics.PreferredBackBufferWidth, _graphics.PreferredBackBufferHeight) = (width, height);
        _graphics.ApplyChanges();
    }

    void SaveShot(string file)
    {
        int w = GraphicsDevice.PresentationParameters.BackBufferWidth, h = GraphicsDevice.PresentationParameters.BackBufferHeight;
        var pixels = new Color[w * h];
        GraphicsDevice.GetBackBufferData(pixels);
        using var picture = new Texture2D(GraphicsDevice, w, h);
        picture.SetData(pixels);
        using var stream = File.Create(file);
        picture.SaveAsPng(stream, w, h);
    }

    protected override void OnExiting(object sender, ExitingEventArgs args)
    {
        _game.Stop();
        _menu?.Dispose();
        base.OnExiting(sender, args);
    }
}
