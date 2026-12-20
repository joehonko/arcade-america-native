using ArcadeAmerica.Engine;

namespace ArcadeAmerica.Shell;

/// <summary>Where the game's picture is in the window, in the window's pixels, and how places in it become the scripts' places.</summary>
public readonly record struct Placement(int X, int Y, int Width, int Height)
{
    const int W = ReferenceComposer.Width, H = ReferenceComposer.Height;

    public double Scale => Width / (double)W;
    /// <summary>The picture's pixels are all equally large.</summary>
    public bool IsWhole => Width % W == 0 && Height % H == 0 && Width > 0;

    /// <summary>The proportions are always the original's. In a window smaller than the picture whole multiples do not exist: then it is fitted.</summary>
    public static Placement For(int windowWidth, int windowHeight, Scaling scaling)
    {
        double scale = Math.Max(0.01, Math.Min((double)windowWidth / W, (double)windowHeight / H));
        if (scaling == Scaling.Whole && scale >= 1) scale = Math.Floor(scale);
        int width = (int)Math.Round(W * scale), height = (int)Math.Round(H * scale);
        return new Placement((windowWidth - width) / 2, (windowHeight - height) / 2, width, height);
    }

    /// <summary>From a window pixel to the scripts' coordinates, which count from the middle of the screen. Also outside the picture.</summary>
    public (int X, int Y) ToGame(int windowX, int windowY) =>
        ((int)Math.Floor((windowX - X + 0.5) * W / Width) - ReferenceComposer.OriginX, (int)Math.Floor((windowY - Y + 0.5) * H / Height) - ReferenceComposer.OriginY);

    /// <summary>From a window pixel to a place in a picture of 800 x 600, counted from its corner.</summary>
    public (int X, int Y) ToPicture(int windowX, int windowY) { var (x, y) = ToGame(windowX, windowY); return (x + ReferenceComposer.OriginX, y + ReferenceComposer.OriginY); }

    /// <summary>The window pixel in the middle of a pixel of the game.</summary>
    public (int X, int Y) ToWindow(int gameX, int gameY) =>
        (X + (int)Math.Floor((gameX + ReferenceComposer.OriginX + 0.5) * Width / W), Y + (int)Math.Floor((gameY + ReferenceComposer.OriginY + 0.5) * Height / H));
}
