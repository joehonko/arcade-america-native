using System.Buffers.Binary;

namespace ArcadeAmerica.Formats;

/// <summary>A picture in palette colours, top row first. Colour 0 is transparent in sprites.</summary>
public sealed record Bitmap8(int Width, int Height, int HotspotX, int HotspotY, byte[] Pixels)
{
    const int HeaderSize = 20, RleFlag = 0x80, LzwFlag = 0, MostPixels = 16_000_000; // the game's largest pictures have half a million

    /// <summary>The rows as the file packs them, for a picture that is packed row by row: the original compares such pictures without unpacking them.</summary>
    public ReadOnlyMemory<byte> Packed { get; init; }
    public bool IsPacked => !Packed.IsEmpty;

    /// <summary>A picture from a file, which keeps its packed rows. The memory is not copied.</summary>
    public static Bitmap8 Read(ReadOnlyMemory<byte> data)
    {
        var picture = Read(data.Span);
        return (U16(data.Span, 8) & RleFlag) != 0 ? picture with { Packed = data[HeaderSize..] } : picture;
    }

    /// <summary>The size alone, without unpacking the picture.</summary>
    public static (int Width, int Height) SizeOf(ReadOnlySpan<byte> data) => data.Length < HeaderSize ? (0, 0) : (U16(data, 2), U16(data, 6));

    public static Bitmap8 Read(ReadOnlySpan<byte> data)
    {
        int width = U16(data, 2), stride = U16(data, 4), height = U16(data, 6), flags = U16(data, 8);
        if ((long)Math.Max(width, stride) * height > MostPixels) throw new InvalidDataException($"a bitmap of {width} x {height} pixels is too large");
        var pixels = new byte[width * height];
        var body = data[HeaderSize..];
        if ((flags & RleFlag) != 0) ReadRle(body, width, height, pixels);
        else
        {
            if (stride < width) throw new InvalidDataException("bitmap stride is smaller than its width");
            var raw = new byte[stride * height];
            if (body.Length == raw.Length) body.CopyTo(raw);
            else BlockLzw.Expand(body, raw);
            for (int y = 0; y < height; y++) raw.AsSpan((height - 1 - y) * stride, width).CopyTo(pixels.AsSpan(y * width));
        }
        return new Bitmap8(width, height, I16(data, 10), I16(data, 12), pixels);
    }

    /// <summary>A table of row positions, then per row: 0 = end, 1-127 = repeat the next byte, 255 = count and bytes, else 255-n bytes.</summary>
    static void ReadRle(ReadOnlySpan<byte> body, int width, int height, byte[] pixels)
    {
        for (int y = 0; y < height; y++)
        {
            int p = U16(body, 2 * y), x = 0;
            var row = pixels.AsSpan(y * width, width);
            for (int n; (n = body[p++]) != 0;)
            {
                if (n < 128) { row.Slice(x, n).Fill(body[p++]); x += n; continue; }
                int count = n == 255 ? body[p++] : 255 - n;
                body.Slice(p, count).CopyTo(row[x..]);
                p += count; x += count;
            }
            if (x != width) throw new InvalidDataException($"bitmap row {y} has {x} pixels, expected {width}");
        }
    }

    static int U16(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b[at..]);
    static int I16(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadInt16LittleEndian(b[at..]);
}
