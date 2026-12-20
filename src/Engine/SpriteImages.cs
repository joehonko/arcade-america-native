using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Engine;

/// <summary>A picture with the hotspot it is shown with.</summary>
public readonly record struct SpriteFrame(Bitmap8 Picture, int HotspotX, int HotspotY);

/// <summary>A sprite with its frames decoded. Frame numbers are those used by the sprite's paths.</summary>
public sealed class SpriteImages
{
    public int Id { get; }
    /// <summary>Low numbers are drawn first, behind the others.</summary>
    public int Depth { get; }
    /// <summary>Null where the frame is a text: drawing texts needs the game's fonts and comes with milestone 2.</summary>
    public IReadOnlyList<SpriteFrame?> Frames { get; }
    /// <summary>The paths listed with the sprite.</summary>
    public IReadOnlyList<int> Paths { get; }

    public SpriteImages(GameFile file, int id)
    {
        Id = id;
        var definition = file.ReadSprite(id);
        // Variable 0 stands for "no value" and is always 0.
        Depth = definition.Depth.Kind == OperandKind.Literal ? definition.Depth.Value : 0;
        var frames = new List<SpriteFrame?>();
        var paths = new List<int>();
        foreach (var member in definition.Members)
        {
            int resource = member.ResourceId;
            switch (file.Resources[resource].Type)
            {
                case ResourceType.Bitmap:
                    var b = file.ReadBitmap(resource);
                    frames.Add(new SpriteFrame(b, b.HotspotX, b.HotspotY));
                    break;
                case ResourceType.PlacedImage:
                    var placed = file.ReadPlacedImage(resource);
                    frames.Add(new SpriteFrame(file.ReadBitmap(placed.Image.ResourceId), placed.HotspotX, placed.HotspotY));
                    break;
                case ResourceType.Text: frames.Add(null); break;
                case ResourceType.Path: paths.Add(resource); break;
            }
        }
        (Frames, Paths) = (frames, paths);
    }
}
