using System.Buffers.Binary;

namespace ArcadeAmerica.Formats;

/// <summary>
/// The packing used for backgrounds: blocks with a 3-bit mode and 13-bit length. Mode 0 is stored,
/// 2, 3 and 4 are LZW with fixed 10, 11 or 12-bit codes, 7 ends the data.
/// </summary>
static class BlockLzw
{
    public static void Expand(ReadOnlySpan<byte> data, Span<byte> output)
    {
        int at = 0, written = 0;
        while (true)
        {
            int header = U16(data, at), mode = header >> 13, length = header & 0x1FFF;
            at += 2;
            if (mode == 7) break;
            if (mode == 0) { data.Slice(at, length).CopyTo(output[written..]); written += length; at += length; continue; }
            if (mode is not (2 or 3 or 4)) throw new InvalidDataException($"unknown block mode {mode}");
            for (int p = at, end = at + length; p < end;)
            {
                int chunk = U16(data, p);
                written += ExpandChunk(data.Slice(p + 2), chunk, mode + 8, output[written..]);
                p += 2 + chunk;
            }
            at += length;
        }
        if (written != output.Length) throw new InvalidDataException($"background has {written} bytes, expected {output.Length}");
    }

    static int ExpandChunk(ReadOnlySpan<byte> data, int length, int width, Span<byte> output)
    {
        int endCode = (1 << width) - 1, maxCode = endCode - 1, next = 256, previous = -1, written = 0, bit = 0, bits = length * 8 + 16;
        Span<ushort> prefix = stackalloc ushort[4096];
        Span<byte> suffix = stackalloc byte[4096], stack = stackalloc byte[4097];
        byte first = 0;
        while (bit + width <= bits && bit + width <= data.Length * 8)
        {
            int code = 0;
            for (int i = 0; i < width; i++, bit++) code = code << 1 | data[bit >> 3] >> (7 - (bit & 7)) & 1;
            if (code == endCode) break;
            if (previous < 0) { first = (byte)code; previous = code; output[written++] = first; continue; }
            int depth = 0, c = code;
            if (code >= next) { stack[depth++] = first; c = previous; }
            while (c > 255) { stack[depth++] = suffix[c]; c = prefix[c]; }
            first = (byte)c;
            stack[depth++] = first;
            while (depth > 0) output[written++] = stack[--depth];
            if (next <= maxCode) { prefix[next] = (ushort)previous; suffix[next] = first; next++; }
            previous = code;
        }
        return written;
    }

    static int U16(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b[at..]);
}
