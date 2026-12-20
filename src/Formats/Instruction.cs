using System.Buffers.Binary;

namespace ArcadeAmerica.Formats;

/// <summary>One script operation: its number, where it starts in the script, and the bytes after the number.</summary>
public sealed record Instruction(int Operation, int Offset, byte[] Operands)
{
    // Fixed lengths in bytes with the operation number, for the operations the game files use.
    static readonly Dictionary<int, int> FixedLengths = Build(
        (2, [0x0D, 0x2C, 0x2D, 0x45]),
        (4, [0x02, 0x03, 0x09, 0x0A, 0x0B, 0x0E, 0x15, 0x1D, 0x1F, 0x23, 0x25, 0x35, 0x40, 0x43, 0x51, 0x5D, 0x60, 0x6A]),
        (6, [0x14, 0x19, 0x1A, 0x1B, 0x1C, 0x20, 0x2F, 0x41, 0x42, 0x44, 0x47, 0x48, 0x49, 0x54, 0x57, 0x5E, 0x71, 0x8D, 0x8F]),
        (8, [0x05, 0x0F, 0x1E, 0x24, 0x27, 0x28, 0x29, 0x2E, 0x34, 0x39, 0x3A, 0x3F, 0x55]),
        (10, [0x07, 0x22, 0x26, 0x2A, 0x2B, 0x30, 0x3B, 0x3C, 0x46, 0x50, 0x53, 0x58]),
        (12, [0x0C, 0x13, 0x18, 0x31, 0x36, 0x37, 0x4B, 0x61]),
        (14, [0x11, 0x5C]), (16, [0x06, 0x3D, 0x52, 0x56]), (18, [0x04, 0x16, 0x17, 0x21, 0x77]),
        (20, [0x12, 0x32]), (22, [0x3E]), (24, [0x10]), (28, [0x08]), (32, [0x38]));

    static Dictionary<int, int> Build(params (int Length, int[] Operations)[] groups) =>
        groups.SelectMany(g => g.Operations.Select(op => (op, g.Length))).ToDictionary(e => e.op, e => e.Length);

    /// <summary>Length in bytes of the operation that starts here, with its number.</summary>
    public static int LengthAt(ReadOnlySpan<byte> at)
    {
        int op = U16(at, 0);
        return op switch
        {
            0x01 => 2 * (at[5] + 3),                // a call: one word per argument
            0x4C or 0x4E or 0x59 => U16(at, 2),     // these state their own length
            0x4D or 0x4F => U16(at, 4),
            _ => FixedLengths.TryGetValue(op, out int length) ? length : throw new InvalidDataException($"unknown operation {op:X2}"),
        };
    }

    public static IReadOnlyList<Instruction> ReadAll(ReadOnlySpan<byte> script)
    {
        var list = new List<Instruction>();
        for (int at = 0; at < script.Length;)
        {
            int length = LengthAt(script[at..]);
            if (length < 2 || at + length > script.Length) throw new InvalidDataException($"operation at {at} runs past the end");
            list.Add(new Instruction(U16(script, at), at, script.Slice(at + 2, length - 2).ToArray()));
            at += length;
        }
        return list;
    }

    static int U16(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b[at..]);
}
