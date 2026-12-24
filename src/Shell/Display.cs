using ArcadeAmerica.Engine;

namespace ArcadeAmerica.Shell;

/// <summary>
/// Turns a moment of the game into the pixels of the window's picture. Without HD art and smooth movement that is the reference picture of
/// 800 x 600, made exactly as before these options existed; with one of them the fine picture of 1600 x 1200.
/// </summary>
public sealed class Display(EngineOptions options, PictureOptions pictures, HdArt? art)
{
    readonly uint[] _small = new uint[ReferenceComposer.Width * ReferenceComposer.Height];
    uint[]? _large;
    FineComposer? _composer;
    readonly ScreenFilters _filters = new();

    /// <summary>HD art is wanted and there is some.</summary>
    public bool ShowsHdArt => options.HdArt && art is { HasPictures: true };

    /// <summary>Red is in the lowest byte of a pixel, then green, blue, and 255.</summary>
    /// <param name="elapsed">Milliseconds since the last picture, for reduced flashing.</param>
    public (int Width, int Height, uint[] Pixels) Draw(Moment moment, double elapsed = 1000.0 / 60)
    {
        var picture = pictures.Apply(moment);
        (_filters.Colours, _filters.ReducedFlashing) = (options.ColourFilter, options.ReducedFlashing);
        if (ShowsHdArt || options.SmoothMovement)
        {
            _composer ??= new FineComposer();
            _large ??= new uint[FineComposer.Width * FineComposer.Height];
            if (art != null) art.SoftEdges = options.SoftHdEdges;
            _composer.Version = art?.Version ?? 0;
            _composer.Compose(picture, ShowsHdArt ? art!.Pictures : null, _large);
            _filters.OnPicture(_large, _large.Length, recolour: true, elapsed);
            return (FineComposer.Width, FineComposer.Height, _large);
        }
        var palette = new uint[256];
        for (int i = 0; i < palette.Length; i++) palette[i] = 0xFF000000u | (uint)picture.Palette.Rgb[3 * i + 2] << 16 | (uint)picture.Palette.Rgb[3 * i + 1] << 8 | picture.Palette.Rgb[3 * i];
        _filters.OnPalette(palette);
        byte[] screen = ReferenceComposer.Compose(picture);
        for (int i = 0; i < screen.Length; i++) _small[i] = palette[screen[i]];
        _filters.OnPicture(_small, _small.Length, recolour: false, elapsed);
        return (ReferenceComposer.Width, ReferenceComposer.Height, _small);
    }
}
