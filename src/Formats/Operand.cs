namespace ArcadeAmerica.Formats;

public enum OperandKind { Literal, Global, Local }

/// <summary>
/// A 16-bit value operand, used by scripts and by the resource tables: a number, or the number of a variable.
/// </summary>
public readonly record struct Operand(ushort Raw)
{
    const int FirstLocal = 0x13FE, LastVariable = 0x159E, LiteralOffset = 0x7531;
    /// <summary>Marks "nothing here" or "keep the current value" in path steps.</summary>
    public const ushort None = 0xFFFF;

    public OperandKind Kind => Raw > LastVariable ? OperandKind.Literal : Raw >= FirstLocal ? OperandKind.Local : OperandKind.Global;

    /// <summary>The number itself for a literal, otherwise the number of the variable.</summary>
    public int Value => Kind switch
    {
        OperandKind.Literal => (short)(Raw + LiteralOffset),
        OperandKind.Local => Raw - FirstLocal,
        _ => Raw,
    };

    /// <summary>The literal as a resource number (0 to 65535).</summary>
    public int ResourceId => Kind == OperandKind.Literal ? (ushort)(Raw + LiteralOffset)
        : throw new InvalidDataException($"{this} is a variable, not a fixed resource number");

    public override string ToString() => Kind switch { OperandKind.Literal => $"#{Value}", OperandKind.Local => $"L{Value}", _ => $"g{Value}" };
}
