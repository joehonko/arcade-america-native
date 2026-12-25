using ArcadeAmerica.Platform;
using ArcadeAmerica.Shell;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ArcadeAmerica.Play;

/// <summary>Draws the engine's menu and its short messages over the game, at the window's full resolution.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
sealed class MenuDrawing(GraphicsDevice device, SpriteBatch batch) : IDisposable
{
    const int MostTexts = 400;
    static readonly Color Text = new(235, 238, 242), Quiet = new(160, 170, 182), Mark = new(38, 96, 150), Panel = new(16, 20, 28), Message = new(255, 208, 110);

    readonly SmoothText _smooth = new();
    readonly Dictionary<(string, int, bool), Texture2D> _texts = [];
    readonly Texture2D _white = White(device);
    Texture2D? _picture;
    SmallPicture? _pictureOf;
    Placement _place;

    static Texture2D White(GraphicsDevice device) { var t = new Texture2D(device, 1, 1); t.SetData([Color.White]); return t; }

    int X(double x) => _place.X + (int)Math.Round(x * _place.Scale);
    int Y(double y) => _place.Y + (int)Math.Round(y * _place.Scale);
    Rectangle Box(double left, double top, double right, double bottom) => new(X(left), Y(top), X(right) - X(left), Y(bottom) - Y(top));

    /// <summary>
    /// Lets go of the texts when there are too many. To be called before the drawing of a picture begins: what was drawn is only sent to the
    /// graphics card at the end, and a text let go of in between would be a black box.
    /// </summary>
    public void LetGoOfOldTexts()
    {
        if (_texts.Count < MostTexts) return;
        foreach (var old in _texts.Values) old.Dispose();
        _texts.Clear();
    }

    Texture2D Texture(string text, int size, bool bold)
    {
        if (_texts.TryGetValue((text, size, bold), out var t)) return t;
        var (width, height, cover) = _smooth.Draw(text, size, bold);
        t = new Texture2D(device, width, height);
        t.SetData(cover.Select(c => new Color(c, c, c, c)).ToArray());
        return _texts[(text, size, bold)] = t;
    }

    /// <summary>One line. It is made smaller when it would be wider than its room.</summary>
    void Line(string text, double x, double y, double size, Color colour, double room, bool bold = false, double align = 0)
    {
        if (text.Length == 0) return;
        const int Least = 6;
        double s = size * _place.Scale, most = room * _place.Scale;
        var t = Texture(text, Math.Max(Least, (int)Math.Round(s)), bold);
        if (t.Width > most) t = Texture(text, Math.Max(Least, (int)(s * most / t.Width)), bold);
        batch.Draw(t, new Vector2((float)Math.Round(X(x) - align * t.Width), (float)Math.Round(Y(y) + (s - t.Height) / 2)), colour);
    }

    public void Draw(MenuView menu, Placement place, Rectangle window)
    {
        _place = place;
        const int Top = 40, Bottom = 560, Edge = 60, Wide = OptionsMenu.Right - OptionsMenu.Left;
        batch.Draw(_white, window, Color.Black * 0.6f);
        batch.Draw(_white, Box(Edge, Top, 800 - Edge, Bottom), Panel * 0.95f);
        batch.Draw(_white, Box(Edge, Top, 800 - Edge, Top + 3), Mark);
        Line(menu.Title, OptionsMenu.Left, 58, 34, Text, Wide, bold: true);
        double right = menu.Rows.Any(r => r.Slot != null) ? OptionsMenu.PictureLeft - 16 : OptionsMenu.Right;
        for (int i = 0; i < OptionsMenu.RowsShown && menu.First + i < menu.Rows.Count; i++)
        {
            var row = menu.Rows[menu.First + i];
            bool selected = menu.First + i == menu.Selected;
            double y = OptionsMenu.RowsTop + i * OptionsMenu.RowHeight;
            if (selected) batch.Draw(_white, Box(OptionsMenu.Left, y + 1, right, y + OptionsMenu.RowHeight - 1), Mark);
            double middle = row.Value.Length == 0 ? right - 12 : row.Slot != null ? OptionsMenu.Left + 118 : OptionsMenu.Left + 290;
            Line(row.Label, OptionsMenu.Left + 12, y + 5, 24, Text, middle - OptionsMenu.Left - 20);
            Line(row.IsChoice && selected ? $"◄ {row.Value} ►" : row.Value, right - 12, y + 6, 22, selected ? Text : Quiet, right - middle - 12, align: 1);
        }
        if (menu.First > 0) Line("▲", 400, OptionsMenu.RowsTop - 18, 16, Quiet, 50, align: 0.5);
        if (menu.First + OptionsMenu.RowsShown < menu.Rows.Count) Line("▼", 400, OptionsMenu.RowsTop + OptionsMenu.RowsShown * OptionsMenu.RowHeight, 16, Quiet, 50, align: 0.5);
        if (menu.Picture is { } picture)
        {
            if (!ReferenceEquals(picture, _pictureOf))
            {
                _picture?.Dispose();
                _picture = new Texture2D(device, picture.Width, picture.Height);
                _picture.SetData(Enumerable.Range(0, picture.Width * picture.Height).Select(i => new Color(picture.Rgb[3 * i], picture.Rgb[3 * i + 1], picture.Rgb[3 * i + 2])).ToArray());
                _pictureOf = picture;
            }
            batch.Draw(_picture, Box(OptionsMenu.PictureLeft, OptionsMenu.PictureTop, OptionsMenu.Right, OptionsMenu.PictureTop + 127.5), Color.White);
        }
        // a hint may take up to three lines (the tips pages): the message then waits below them
        var hint = Wrap(menu.Rows[menu.Selected].Hint, Math.Max(6, (int)Math.Round(19 * _place.Scale)), Wide * _place.Scale, 3);
        for (int i = 0; i < hint.Count; i++) Line(hint[i], OptionsMenu.Left, 470 - (hint.Count - 1) * 8 + i * 22, 19, Quiet, Wide);
        Line(menu.Message, OptionsMenu.Left, 494, 20, Message, Wide);
        Line(menu.Footer, OptionsMenu.Left, 528, 18, Quiet, Wide);
    }

    /// <summary>
    /// A notice or a caption of up to three lines, wrapped at words, at the bottom of the picture. (Tips are longer than the engine's other messages.)
    /// </summary>
    public void DrawNotice(string text, Placement place, double bottom = 584)
    {
        _place = place;
        const double Size = 22, Room = 720, LineHeight = 28;
        int size = Math.Max(6, (int)Math.Round(Size * place.Scale));
        var lines = Wrap(text, size, Room * place.Scale, 3);
        double width = Math.Min(Room, lines.Max(l => Texture(l, size, false).Width) / place.Scale);
        double top = bottom - 29 - (lines.Count - 1) * LineHeight;
        batch.Draw(_white, Box(400 - width / 2 - 14, top - 7, 400 + width / 2 + 14, bottom), Panel * 0.85f);
        for (int i = 0; i < lines.Count; i++) Line(lines[i], 400, top + i * LineHeight, Size, Text, Room, align: 0.5);
    }

    /// <summary>Words into lines no wider than <paramref name="room"/> pixels; the last line takes what is left (Line makes it smaller).</summary>
    List<string> Wrap(string text, int size, double room, int most)
    {
        var lines = new List<string>();
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string line = "";
        for (int i = 0; i < words.Length; i++)
        {
            string longer = line.Length == 0 ? words[i] : line + " " + words[i];
            if (line.Length > 0 && Texture(longer, size, false).Width > room && lines.Count < most - 1) { lines.Add(line); line = words[i]; }
            else line = longer;
        }
        lines.Add(line);
        return lines;
    }

    /// <summary>"Show me" (M6): a ring of four bars around a place of the game's picture, given in window pixels.</summary>
    public void DrawMark(int x, int y, double scale)
    {
        int r = (int)Math.Round(44 * scale), t = Math.Max(2, (int)Math.Round(4 * scale));
        var colour = Message;
        batch.Draw(_white, new Rectangle(x - r, y - r, 2 * r, t), colour);
        batch.Draw(_white, new Rectangle(x - r, y + r - t, 2 * r, t), colour);
        batch.Draw(_white, new Rectangle(x - r, y - r, t, 2 * r), colour);
        batch.Draw(_white, new Rectangle(x + r - t, y - r, t, 2 * r), colour);
    }

    public void Dispose()
    {
        foreach (var t in _texts.Values) t.Dispose();
        _white.Dispose();
        _picture?.Dispose();
        _smooth.Dispose();
    }
}
