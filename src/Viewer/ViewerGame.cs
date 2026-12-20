using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace ArcadeAmerica.Viewer;

/// <summary>
/// Shows one sprite with its paths playing. Keys: Left/Right sprite (Shift = 10 at a time),
/// Up/Down path, F next file, Space pause, Escape close. The state is shown in the window's title.
/// </summary>
sealed class ViewerGame : Game
{
    const int W = ReferenceComposer.Width, H = ReferenceComposer.Height, ShotDelayMs = 1000;

    readonly string _folder;
    readonly string? _shot;
    readonly string[] _files;
    readonly Dictionary<Bitmap8, Texture2D> _textures = new(ReferenceEqualityComparer.Instance);
    SpriteBatch _batch = null!;
    RenderTarget2D _screen = null!;
    KeyboardState _before;

    int _file, _index, _pathIndex, _shownFor;
    bool _paused;
    GameFile _game = null!;
    List<int> _sprites = [];
    GamePalette _palette = null!;
    SpriteImages? _sprite;
    PathPlayer? _player;
    FrameView _frame = null!;

    public ViewerGame(string folder, string? file, int sprite, string? shot)
    {
        (_folder, _shot) = (folder, shot);
        _files = [.. Directory.GetFiles(folder, "ARC*.BIN").Select(f => Path.GetFileName(f)!).Order(StringComparer.OrdinalIgnoreCase)];
        _file = Math.Max(0, Array.FindIndex(_files, f => f.Equals(file ?? "ARCALC.BIN", StringComparison.OrdinalIgnoreCase)));
        _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = W, PreferredBackBufferHeight = H };
        Window.AllowUserResizing = true;
        IsMouseVisible = true;
        OpenFile(sprite);
    }

    protected override void LoadContent()
    {
        _batch = new SpriteBatch(GraphicsDevice);
        _screen = new RenderTarget2D(GraphicsDevice, W, H);
    }

    void OpenFile(int sprite = -1)
    {
        _game = GameFile.Open(Path.Combine(_folder, _files[_file]));
        _sprites = [.. _game.Resources.Where(r => r.Type == ResourceType.Sprite).Select(r => r.Id)];
        _index = Math.Max(0, _sprites.IndexOf(sprite));
        _palette = _game.DefaultPalette;
        Select();
    }

    void Select()
    {
        foreach (var t in _textures.Values) t.Dispose();
        _textures.Clear();
        if (_sprites.Count == 0) { _frame = new FrameView(_palette, null, []); return; }
        _sprite = new SpriteImages(_game, _sprites[_index]);
        _pathIndex = _sprite.Paths.Count == 0 ? -1 : Math.Clamp(_pathIndex, 0, _sprite.Paths.Count - 1);
        _player = _pathIndex < 0 ? null : new PathPlayer(_sprite, _game.ReadPath(_sprite.Paths[_pathIndex]));
        Window.Title = $"{_files[_file]} sprite {_sprite.Id} ({_index + 1}/{_sprites.Count}), {_sprite.Frames.Count} frames, depth {_sprite.Depth}, "
            + (_player == null ? "no path" : $"path {_sprite.Paths[_pathIndex]} ({_pathIndex + 1}/{_sprite.Paths.Count})");
    }

    protected override void Update(GameTime time)
    {
        var keys = Keyboard.GetState();
        bool Pressed(Keys k) => keys.IsKeyDown(k) && !_before.IsKeyDown(k);
        int Wrap(int v, int n) => n == 0 ? 0 : (v % n + n) % n;
        int step = keys.IsKeyDown(Keys.LeftShift) || keys.IsKeyDown(Keys.RightShift) ? 10 : 1;
        if (Pressed(Keys.Escape)) Exit();
        if (Pressed(Keys.Space)) _paused = !_paused;
        if (Pressed(Keys.F)) { _file = Wrap(_file + 1, _files.Length); OpenFile(); }
        else if (Pressed(Keys.Right)) { _index = Wrap(_index + step, _sprites.Count); _pathIndex = 0; Select(); }
        else if (Pressed(Keys.Left)) { _index = Wrap(_index - step, _sprites.Count); _pathIndex = 0; Select(); }
        else if (_sprite is { Paths.Count: > 0 } s && (Pressed(Keys.Down) || Pressed(Keys.Up)))
        { _pathIndex = Wrap(_pathIndex + (Pressed(Keys.Down) ? 1 : -1), s.Paths.Count); Select(); }
        _before = keys;
        if (_sprite != null) _frame = SpriteFrame(_paused ? 0 : time.ElapsedGameTime.Milliseconds);
        base.Update(time);
    }

    FrameView SpriteFrame(int milliseconds)
    {
        if (milliseconds > 0) _player?.Update(milliseconds);
        IReadOnlyList<int> showing = _player?.Showing ?? (_sprite!.Frames.Count > 0 ? [0] : []);
        var items = showing.Where(f => _sprite!.Frames[f] != null).Select(f => _sprite!.Frames[f]!.Value)
            .Select(f => DrawItem.Place(f.Picture, f.HotspotX, f.HotspotY, _player?.X ?? 0, _player?.Y ?? 0, _player?.MirrorX ?? false, _player?.MirrorY ?? false));
        return new FrameView(_palette, null, [.. items]);
    }

    protected override void Draw(GameTime time)
    {
        GraphicsDevice.SetRenderTarget(_screen);
        GraphicsDevice.Clear(new Color(70, 70, 90));
        _batch.Begin(samplerState: SamplerState.PointClamp);
        if (_frame.Background is { } b) _batch.Draw(Texture(b, opaque: true), new Vector2((W - b.Width) / 2, (H - b.Height) / 2), Color.White);
        foreach (var i in _frame.Items)
            _batch.Draw(Texture(i.Picture, opaque: false), new Vector2(i.Left + ReferenceComposer.OriginX, i.Top + ReferenceComposer.OriginY), null, Color.White, 0, Vector2.Zero, 1,
                (i.MirrorX ? SpriteEffects.FlipHorizontally : 0) | (i.MirrorY ? SpriteEffects.FlipVertically : 0), 0);
        _batch.End();
        GraphicsDevice.SetRenderTarget(null);

        GraphicsDevice.Clear(Color.Black);
        var view = GraphicsDevice.Viewport;
        float scale = Math.Min(view.Width / (float)W, view.Height / (float)H);
        int width = (int)(W * scale), height = (int)(H * scale);
        _batch.Begin(samplerState: scale == 1 ? SamplerState.PointClamp : SamplerState.LinearClamp, blendState: BlendState.Opaque);
        _batch.Draw(_screen, new Rectangle((view.Width - width) / 2, (view.Height - height) / 2, width, height), Color.White);
        _batch.End();

        _shownFor += time.ElapsedGameTime.Milliseconds;
        if (_shot != null && _shownFor >= ShotDelayMs)
        {
            using (var f = File.Create(_shot)) _screen.SaveAsPng(f, W, H);
            Exit();
        }
        base.Draw(time);
    }

    Texture2D Texture(Bitmap8 p, bool opaque)
    {
        if (_textures.TryGetValue(p, out var t)) return t;
        var colours = new Color[p.Pixels.Length];
        for (int i = 0; i < colours.Length; i++)
        {
            int c = p.Pixels[i];
            if (c != 0 || opaque) colours[i] = new Color(_frame.Palette.Rgb[3 * c], _frame.Palette.Rgb[3 * c + 1], _frame.Palette.Rgb[3 * c + 2]);
        }
        t = new Texture2D(GraphicsDevice, p.Width, p.Height);
        t.SetData(colours);
        return _textures[p] = t;
    }
}
