using ArcadeAmerica.Formats;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace ArcadeAmerica.Play;

/// <summary>The mouse cursors the scripts choose from (operation 0x1F), taken from the player's ARCADE.EXE and as large as the picture is shown.</summary>
sealed class Cursors(GraphicsDevice device, IReadOnlyDictionary<int, MouseCursorPicture> pictures)
{
    const int Arrow = 1, None = 4;
    readonly Dictionary<(int, int), MouseCursor> _made = [];

    /// <summary>The cursor for a number of operation 0x1F, or null when none is to be seen.</summary>
    public MouseCursor? Get(int shape, double scale)
    {
        if (shape == None) return null;
        // exe 014D to 01EC: which of the program's cursors belongs to which number
        int resource = shape switch { 2 => 1001, 3 => 1002, 5 => 1003, 6 => 1004, 7 => 1005, 8 => 1006, 9 => 1007, _ => 0 };
        if (shape == Arrow || !pictures.TryGetValue(resource, out var picture)) return MouseCursor.Arrow;
        if (picture.IsEmpty) return null;
        int times = Math.Clamp((int)Math.Round(scale), 1, 4);
        return _made.TryGetValue((shape, times), out var made) ? made : _made[(shape, times)] = Make(picture, times);
    }

    MouseCursor Make(MouseCursorPicture p, int times)
    {
        int width = p.Width * times, height = p.Height * times;
        var colours = new Color[width * height];
        for (int i = 0; i < colours.Length; i++)
            colours[i] = p.Pixels[i / width / times * p.Width + i % width / times] switch
            {
                CursorPixel.White => Color.White, CursorPixel.Through => Color.Transparent, _ => Color.Black,
            };
        using var texture = new Texture2D(device, width, height);
        texture.SetData(colours);
        return MouseCursor.FromTexture2D(texture, p.HotspotX * times, p.HotspotY * times);
    }
}
