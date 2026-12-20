namespace ArcadeAmerica.Engine;

/// <summary>
/// Where a location's file keeps the variables of its figures and platforms. All locations were built from the same scripts, but each file
/// numbers its variables by itself; aligning equal scripts shows that two numbers are enough: how far the first block is
/// moved, and where the place of figure 0 is. FirstRoomScript and the ones after it are the developers' way to each room.
/// </summary>
public sealed record Layout(int Shift, int X, int FirstRoomScript = 0)
{
    /// <summary>Numbers of Alcatraz (ARCALC.BIN), on which all others are based.</summary>
    const int PlaceInAlcatraz = 4391;

    static readonly Dictionary<string, Layout> Files = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ARCALC.BIN"] = new(0, PlaceInAlcatraz, 2434), ["ARCVEG.BIN"] = new(-1, 3597, 2541), ["ARCCAN.BIN"] = new(-1, 3468, 2024), ["ARCRUS.BIN"] = new(-1, 3468, 2422),
        ["ARCOKL.BIN"] = new(-1, 3642, 2158), ["ARCOKL1.BIN"] = new(-1, 3545), ["ARCALA.BIN"] = new(-1, 3468, 2034), ["ARCMAR.BIN"] = new(0, 3497, 2543),
        ["ARCMIA.BIN"] = new(0, 4056, 2718), ["ARCMIA1.BIN"] = new(-1, 3544), ["ARCWAS.BIN"] = new(-1, 3468, 2290), ["ARCNEW.BIN"] = new(0, 3545, 2892), ["ARCNEW1.BIN"] = new(-1, 3595),
    };

    public static bool Has(string file) => Files.ContainsKey(file);
    public static Layout Of(string file) => Files.TryGetValue(file, out var layout) ? layout : Files["ARCALC.BIN"];

    /// <summary>Files whose rooms are seen from above: the figure goes in all four directions and stands on nothing.</summary>
    public bool FromAbove => FirstRoomScript is 2158 or 2718;
    public int Y => X + 1;
    public int State => 595 + Shift;
    public int StandsOn => 643 + Shift;
    public int Faces => 747 + Shift;
    public int SpriteOfFigure => 179 + Shift;
    public int KindOfFigure => 187 + Shift;
    public int Count => 999 + Shift;
    public int NextRoom => 1115 + Shift;
    public int Kind => X - 908;
    public int PlaceX => Kind + 128;
    public int PlaceY => Kind + 160;
    public int SpriteOfPlatform => Kind + 706;
    public int Left => Kind + 384;
    public int Top => Kind + 416;
    public int Right => Kind + 448;
    public int Bottom => Kind + 480;
}
