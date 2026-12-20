namespace ArcadeAmerica.Formats;

/// <summary>The 236 colours a game file sets. They become palette entries 10 to 245; Windows owns the other twenty.</summary>
public sealed class GamePalette
{
    public const int First = 10, Count = 236;

    /// <summary>Red, green and blue of all 256 entries, three bytes each.</summary>
    public byte[] Rgb { get; } = new byte[256 * 3];

    // The standard Windows system colours at both ends of a 256-colour palette.
    static readonly uint[] SystemLow = [0x000000, 0x800000, 0x008000, 0x808000, 0x000080, 0x800080, 0x008080, 0xC0C0C0, 0xC0DCC0, 0xA6CAF0];
    static readonly uint[] SystemHigh = [0xFFFBF0, 0xA0A0A4, 0x808080, 0xFF0000, 0x00FF00, 0xFFFF00, 0x0000FF, 0xFF00FF, 0x00FFFF, 0xFFFFFF];

    public static GamePalette Read(ReadOnlySpan<byte> data)
    {
        if (data.Length < Count * 4) throw new InvalidDataException($"palette has {data.Length} bytes, expected {Count * 4}");
        var p = new GamePalette();
        for (int i = 0; i < 10; i++) { p.Set(i, SystemLow[i]); p.Set(246 + i, SystemHigh[i]); }
        for (int i = 0; i < Count; i++) data.Slice(i * 4, 3).CopyTo(p.Rgb.AsSpan((First + i) * 3));
        return p;
    }

    /// <summary>The same colours at part of their brightness, rounded as the original's fades do (exe 3CF8).</summary>
    public GamePalette Dimmed(int part, int whole)
    {
        var p = new GamePalette();
        for (int i = 0; i < Rgb.Length; i++) p.Rgb[i] = (byte)((Rgb[i] * part + whole / 2) / whole);
        return p;
    }

    void Set(int entry, uint rgb) { Rgb[entry * 3] = (byte)(rgb >> 16); Rgb[entry * 3 + 1] = (byte)(rgb >> 8); Rgb[entry * 3 + 2] = (byte)rgb; }
}
