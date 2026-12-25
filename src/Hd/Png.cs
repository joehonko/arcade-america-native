using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.CompilerServices;

namespace ArcadeAmerica.Hd;

/// <summary>An image with 8 bits a channel: 1 = grey, 3 = RGB, 4 = RGB and cover.</summary>
public sealed record RawImage(int Width, int Height, int Channels, byte[] Data);

/// <summary>Reads and writes the plain kinds of PNG files: 8 bits a channel, not interlaced.</summary>
public static class Png
{
    static readonly byte[] Signature = [0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10];
    const int MostPixels = 100_000_000;

    public static byte[] Write(RawImage image, CompressionLevel level = CompressionLevel.Optimal)
    {
        var (width, height, channels, data) = image;
        int stride = width * channels;
        var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, level, leaveOpen: true))
        {
            // Each line without a prediction (filter 0). The art is flat: the predictions would save a tenth and make unpacking take three times as long
            for (int y = 0; y < height; y++)
            {
                z.WriteByte(0);
                z.Write(data, y * stride, stride);
            }
        }
        var file = new MemoryStream();
        file.Write(Signature);
        var head = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head, width);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), height);
        (head[8], head[9]) = (8, channels switch { 1 => (byte)0, 3 => (byte)2, 4 => (byte)6, _ => throw new ArgumentException("channels") });
        Chunk(file, "IHDR", head);
        Chunk(file, "IDAT", packed.ToArray());
        Chunk(file, "IEND", []);
        return file.ToArray();
    }

    static void Chunk(Stream file, string name, byte[] data)
    {
        var all = new byte[data.Length + 12];
        BinaryPrimitives.WriteInt32BigEndian(all, data.Length);
        System.Text.Encoding.ASCII.GetBytes(name, all.AsSpan(4));
        data.CopyTo(all, 8);
        BinaryPrimitives.WriteUInt32BigEndian(all.AsSpan(data.Length + 8), Crc32(all.AsSpan(4, data.Length + 4)));
        file.Write(all);
    }

    static readonly uint[] CrcTable = [.. Enumerable.Range(0, 256).Select(n => { uint c = (uint)n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ c >> 1 : c >> 1; return c; })];

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint c = uint.MaxValue;
        foreach (byte b in data) c = CrcTable[(c ^ b) & 0xFF] ^ c >> 8;
        return ~c;
    }

    /// <exception cref="InvalidDataException">The file is damaged, unfinished, or of another kind.</exception>
    public static RawImage Read(ReadOnlySpan<byte> file)
    {
        if (file.Length < Signature.Length || !file[..Signature.Length].SequenceEqual(Signature)) throw new InvalidDataException("not a PNG file");
        int width = 0, height = 0, channels = 0;
        var packed = new MemoryStream();
        bool ended = false;
        for (int at = Signature.Length; !ended;)
        {
            if (at + 12 > file.Length) throw new InvalidDataException("the PNG file ends too early");
            int length = BinaryPrimitives.ReadInt32BigEndian(file[at..]);
            if (length < 0 || at + 12L + length > file.Length) throw new InvalidDataException("the PNG file ends too early");
            var data = file.Slice(at + 8, length);
            switch (System.Text.Encoding.ASCII.GetString(file.Slice(at + 4, 4)))
            {
                case "IHDR":
                    if (length < 13) throw new InvalidDataException("the PNG file is damaged");
                    (width, height) = (BinaryPrimitives.ReadInt32BigEndian(data), BinaryPrimitives.ReadInt32BigEndian(data[4..]));
                    channels = data[9] switch { 0 => 1, 2 => 3, 6 => 4, _ => throw new InvalidDataException("a kind of PNG that is not used here") };
                    if (data[8] != 8 || data[12] != 0 || width <= 0 || height <= 0 || (long)width * height > MostPixels) throw new InvalidDataException("a kind of PNG that is not used here");
                    break;
                case "IDAT": packed.Write(data); break;
                case "IEND": ended = true; break;
            }
            at += length + 12;
        }
        int stride = width * channels;
        var pixels = new byte[stride * height];
        packed.Position = 0;
        try
        {
            using var z = new ZLibStream(packed, CompressionMode.Decompress);
            var line = new byte[stride + 1];
            var empty = new byte[stride];
            for (int y = 0; y < height; y++)
            {
                z.ReadExactly(line);
                Unfilter(line[0], line.AsSpan(1), pixels.AsSpan(y * stride, stride), y == 0 ? empty : pixels.AsSpan((y - 1) * stride, stride), channels);
            }
        }
        catch (EndOfStreamException) { throw new InvalidDataException("the PNG file ends too early"); }
        return new RawImage(width, height, channels, pixels);
    }

    /// <summary>Compiled for speed at once: a drawing is unpacked while the player waits for it, and the first one counts too.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static void Unfilter(int filter, ReadOnlySpan<byte> line, Span<byte> row, ReadOnlySpan<byte> above, int channels)
    {
        line = line[..row.Length];
        above = above[..row.Length];
        switch (filter)
        {
            case 0: line.CopyTo(row); return;
            case 1:
                line[..channels].CopyTo(row);
                for (int i = channels; i < row.Length; i++) row[i] = (byte)(line[i] + row[i - channels]);
                return;
            case 2: for (int i = 0; i < row.Length; i++) row[i] = (byte)(line[i] + above[i]); return;
            case 3:
                for (int i = 0; i < channels; i++) row[i] = (byte)(line[i] + (above[i] >> 1));
                for (int i = channels; i < row.Length; i++) row[i] = (byte)(line[i] + (row[i - channels] + above[i] >> 1));
                return;
            case 4:
                for (int n = 0; n < channels; n++)
                {
                    int left = 0, corner = 0;
                    for (int i = n; i < row.Length; i += channels)
                    {
                        int up = above[i], a = up - corner, b = left - corner, c = Math.Abs(a + b);
                        a = Math.Abs(a); b = Math.Abs(b);
                        left = line[i] + (a <= b && a <= c ? left : b <= c ? up : corner) & 255;
                        row[i] = (byte)left;
                        corner = up;
                    }
                }
                return;
            default: throw new InvalidDataException("unknown PNG filter");
        }
    }
}
