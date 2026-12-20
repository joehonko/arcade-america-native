using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Engine;

/// <summary>
/// A picture in true colours with twice the width and height of the game's one that it stands for. A pixel is red in the lowest byte,
/// then green, blue, and how much it covers (255 = all of what is behind it). Colours are not multiplied by that.
/// </summary>
public sealed record FinePicture(int Width, int Height, uint[] Pixels);

/// <summary>Where the fine composer gets its pictures. Null means that there is none: then the game's own one is drawn.</summary>
public interface IFinePictures
{
    /// <summary>Told what will be asked for next, so that a new room's pictures can be got ready together.</summary>
    void Prepare(FrameView frame) { }
    FinePicture? Background(Bitmap8 picture, GamePalette palette);
    FinePicture? Sprite(Bitmap8 picture, GamePalette palette);
    FinePicture? Text(DrawItem text, GamePalette palette);
}
