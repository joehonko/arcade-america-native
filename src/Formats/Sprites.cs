using System.Buffers.Binary;

namespace ArcadeAmerica.Formats;

/// <summary>
/// Type 0x11. <see cref="Members"/> lists everything that belongs to the sprite: pictures, texts, but also its paths and sounds.
/// A sprite that loads late takes its pictures from the file when it shows them, and keeps the last twenty (exe 632E, spr 637E).
/// Frame numbers in paths count only the members that can be shown (pictures and texts).
/// </summary>
public sealed record SpriteDefinition(Operand Depth, bool LoadsLate, bool HasExtraColours, IReadOnlyList<Operand> Members)
{
    const int HeaderSize = 20;

    public static SpriteDefinition Read(ReadOnlySpan<byte> data)
    {
        int count = U16(data, 2);
        if (U16(data, 4) != count || data.Length != HeaderSize + 2 * count + 8) throw new InvalidDataException("unexpected sprite layout");
        var members = new Operand[count];
        for (int i = 0; i < count; i++) members[i] = new Operand(U16(data, HeaderSize + 2 * i));
        return new SpriteDefinition(new Operand(U16(data, 12)), data[16] != 0, data[18] != 0, members);
    }

    static ushort U16(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b[at..]);
}

/// <summary>Type 0xC: a picture used with a hotspot of its own.</summary>
public readonly record struct PlacedImage(Operand Image, int HotspotX, int HotspotY)
{
    public static PlacedImage Read(ReadOnlySpan<byte> data) => data.Length != 6 ? throw new InvalidDataException("unexpected placed image size")
        : new(new Operand(BinaryPrimitives.ReadUInt16LittleEndian(data)), BinaryPrimitives.ReadInt16LittleEndian(data[2..]), BinaryPrimitives.ReadInt16LittleEndian(data[4..]));
}

/// <summary>Type 0x12: a line of text shown as a sprite frame. Font and text are string operands.</summary>
public readonly record struct TextItem(int Colour, ushort Font, ushort Text, Operand PointSize, int OffsetX, int OffsetY, int MaxWidth, int MaxHeight, int Flags)
{
    public static TextItem Read(ReadOnlySpan<byte> data)
    {
        if (data.Length != 20) throw new InvalidDataException("unexpected text item size");
        return new(BinaryPrimitives.ReadUInt16LittleEndian(data), BinaryPrimitives.ReadUInt16LittleEndian(data[2..]), BinaryPrimitives.ReadUInt16LittleEndian(data[4..]),
            new Operand(BinaryPrimitives.ReadUInt16LittleEndian(data[6..])), BinaryPrimitives.ReadInt16LittleEndian(data[8..]), BinaryPrimitives.ReadInt16LittleEndian(data[10..]),
            BinaryPrimitives.ReadInt16LittleEndian(data[12..]), BinaryPrimitives.ReadInt16LittleEndian(data[14..]), BinaryPrimitives.ReadUInt16LittleEndian(data[16..]));
    }

    /// <summary>String operands with the top bit set are byte offsets in the file's string table; others are texts made while playing.</summary>
    public static bool IsStored(ushort text) => (text & 0x8000) != 0;
}

public enum StepKind
{
    Animate = 1, ShowTogether = 2, StampIntoBackground = 4, MoveBetween = 5, Loop = 6, Mirror = 7, Hide = 8, MoveTo = 9, MoveBy = 0xA, Wait = 0xB,
    SetPosition = 0xC, TimingMode = 0xD, HoldUpdates = 0xE, FrameTime = 0xF, FrameRange = 0x10, StepTime = 0x11, ShowFrame = 0x12,
    RunOperation = 0x15, CallScript = 0x16,
}

/// <summary>One step of a sprite path (type 0xF): the step number and the words after it.</summary>
public sealed record PathStep(StepKind Kind, IReadOnlyList<Operand> Words)
{
    /// <summary>Words per step, with the step number. Steps 0x15 and 0x16 state their own length.</summary>
    static int Length(ReadOnlySpan<byte> at) => U16(at, 0) switch
    {
        1 => 5, 2 => 8, 4 => 1, 5 => 15, 6 => 4, 7 => 5, 8 => 1, 9 => 12, 0xA => 4, 0xB => 3, 0xC => 4, 0xD => 2, 0xE => 2, 0xF => 2,
        0x10 => 4, 0x11 => 3, 0x12 => 2, 0x15 => U16(at, 2) / 2, 0x16 => U16(at, 4) + 3,
        var unknown => throw new InvalidDataException($"unknown path step {unknown}"),
    };

    public static IReadOnlyList<PathStep> ReadAll(ReadOnlySpan<byte> data)
    {
        var steps = new List<PathStep>();
        while (!data.IsEmpty)
        {
            int length = Length(data);
            var words = new Operand[length - 1];
            for (int i = 0; i < words.Length; i++) words[i] = new Operand(U16(data, 2 + 2 * i));
            steps.Add(new PathStep((StepKind)U16(data, 0), words));
            data = data[(2 * length)..];
        }
        return steps;
    }

    static ushort U16(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b[at..]);
}
