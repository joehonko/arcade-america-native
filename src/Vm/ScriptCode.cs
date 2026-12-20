using System.Buffers.Binary;
using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Vm;

/// <summary>
/// One operation in a script's bytes. Operand positions are byte offsets from the operation number, as in OPERATIONS.md.
/// The bytes can be written to: a few operations keep a counter inside themselves.
/// </summary>
public readonly record struct Op(byte[] Code, int At)
{
    public int Number => U16(0);
    public ushort U16(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(Code.AsSpan(At + offset));
    public short I16(int offset) => (short)U16(offset);
    public uint U32(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(Code.AsSpan(At + offset));
    public byte Byte(int offset) => Code[At + offset];
    public void SetByte(int offset, int value) => Code[At + offset] = (byte)value;
    public int Length => Instruction.LengthAt(Code.AsSpan(At));
}
