using System.Buffers.Binary;

namespace ArcadeAmerica.Formats;

/// <summary>What a mouse cursor does to a pixel.</summary>
public enum CursorPixel : byte { Black, White, Through, Inverted }

/// <summary>A black and white mouse cursor. The pixels are row by row from the top; the hotspot is the pixel that points.</summary>
public sealed record MouseCursorPicture(int Width, int Height, int HotspotX, int HotspotY, CursorPixel[] Pixels)
{
    public bool IsEmpty => Pixels.All(p => p == CursorPixel.Through);
}

/// <summary>Reads mouse cursors from a 16-bit Windows program, such as the player's ARCADE.EXE.</summary>
public static class MouseCursors
{
    const int CursorType = 0x8001, CursorGroupType = 0x800C, Numbered = 0x8000, Largest = 256;

    /// <summary>The cursors by the number the program loads them with. Cursors in more than two colours are left out.</summary>
    public static Dictionary<int, MouseCursorPicture> Read(byte[] program)
    {
        int U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(program.AsSpan(at));
        int I32(int at) => BinaryPrimitives.ReadInt32LittleEndian(program.AsSpan(at));

        int header = I32(0x3C);
        if (program[header] != 'N' || program[header + 1] != 'E') throw new InvalidDataException("not a 16-bit Windows program");
        int at = header + U16(header + 0x24), shift = U16(at);
        Dictionary<int, int> pictures = [], groups = [];
        for (at += 2; U16(at) is not 0 and var type;)
        {
            int count = U16(at + 2);
            at += 8;
            for (int i = 0; i < count; i++, at += 12)
            {
                int id = U16(at + 6);
                if ((id & Numbered) == 0) continue;
                if (type == CursorType) pictures[id & ~Numbered] = U16(at) << shift;
                else if (type == CursorGroupType) groups[id & ~Numbered] = U16(at) << shift;
            }
        }

        var result = new Dictionary<int, MouseCursorPicture>();
        foreach (var (id, group) in groups)
        {
            // The group lists its pictures for different screens; the first one's number is the last field of its entry
            if (U16(group + 4) == 0 || !pictures.TryGetValue(U16(group + 6 + 12), out int cursor)) continue;
            int bitmap = cursor + 4, width = I32(bitmap + 4), height = I32(bitmap + 8) / 2;
            if (U16(bitmap + 14) != 1) continue;
            if (width is < 1 or > Largest || height is < 1 or > Largest) throw new InvalidDataException($"a mouse cursor of {width} x {height} pixels");
            // Two masks from the bottom up: the colour, then where the screen shows through
            int stride = (width + 31) / 32 * 4, colour = bitmap + I32(bitmap) + 8, through = colour + stride * height;
            var pixels = new CursorPixel[width * height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int place = (height - 1 - y) * stride + x / 8, bit = 7 - x % 8;
                    pixels[y * width + x] = ((program[through + place] >> bit & 1) << 1 | program[colour + place] >> bit & 1) switch
                    {
                        0 => CursorPixel.Black, 1 => CursorPixel.White, 2 => CursorPixel.Through, _ => CursorPixel.Inverted,
                    };
                }
            result[id] = new MouseCursorPicture(width, height, U16(cursor), U16(cursor + 2), pixels);
        }
        return result;
    }
}
