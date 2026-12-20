using System.Buffers.Binary;
using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Vm;

/// <summary>
/// The script variables, at the same 16-bit addresses as in the original's data segment. Scripts compute with addresses
/// (arrays are "address of the first variable plus twice the index"), so the layout is part of the behaviour.
/// </summary>
public sealed class DataSegment
{
    /// <summary>Global variable n is the word at Globals + 2n.</summary>
    public const int Globals = 0x1556;
    /// <summary>Global variables that belong to one .BIN file: 5001 words. Higher ones are shared by all files.</summary>
    public const int PerFileSize = 0x2712;
    /// <summary>Local variable n is the word at LocalBase - 2n. A called script moves the base down.</summary>
    const int FirstLocalBase = 0x4090;

    public const int Size = 0x10000;
    readonly byte[] _bytes = new byte[Size];

    /// <summary>Told about every word that is written: for recordings that are compared with the original.</summary>
    public Action<int, short>? Written { get; set; }

    public int LocalBase { get; set; } = FirstLocalBase;

    public void ResetLocals() => LocalBase = FirstLocalBase;

    public short this[int address]
    {
        get => BinaryPrimitives.ReadInt16LittleEndian(_bytes.AsSpan(address & 0xFFFE));
        set
        {
            if (_guard != null && _guarded[(address & 0xFFFE) >> 1]) value = _guard(address & 0xFFFE, this[address], value);
            BinaryPrimitives.WriteInt16LittleEndian(_bytes.AsSpan(address & 0xFFFE), value);
            Written?.Invoke(address & 0xFFFE, value);
        }
    }

    readonly bool[] _guarded = new bool[Size / 2];
    Func<int, short, short, short>? _guard;

    /// <summary>
    /// Lets the engine decide what is really stored in a few variables: it is given the address, the value there and the value written, and
    /// returns what to store. Null: everything is stored as written, as in the original.
    /// </summary>
    public void Guard(Func<int, short, short, short>? guard, params int[] variables)
    {
        Array.Clear(_guarded);
        _guard = guard;
        if (guard != null) foreach (int v in variables) _guarded[GlobalAddress(v) >> 1] = true;
    }

    public static int GlobalAddress(int variable) => Globals + 2 * variable;

    public short GetGlobal(int variable) => this[GlobalAddress(variable)];
    public void SetGlobal(int variable, int value) => this[GlobalAddress(variable)] = (short)value;

    /// <summary>The address of the variable an operand names.</summary>
    public int Address(ushort raw)
    {
        var o = new Operand(raw);
        return o.Kind switch
        {
            OperandKind.Local => LocalBase - 2 * o.Value,
            OperandKind.Global => GlobalAddress(o.Value),
            _ => throw new ScriptErrorException($"{o} is a number where a variable is needed"),
        };
    }

    public short Value(ushort raw)
    {
        var o = new Operand(raw);
        return o.Kind == OperandKind.Literal ? (short)o.Value : this[Address(raw)];
    }

    public byte[] SavePerFile() => _bytes.AsSpan(Globals, PerFileSize).ToArray();
    public void LoadPerFile(ReadOnlySpan<byte> saved) => saved.CopyTo(_bytes.AsSpan(Globals, PerFileSize));
    public void ClearPerFile() => _bytes.AsSpan(Globals, PerFileSize).Clear();

    internal void Sync(StateArchive a)
    {
        a.Mark("variables");
        byte[] bytes = _bytes;
        a.Sync(ref bytes);
        if (a.IsReading) bytes.CopyTo(_bytes.AsSpan());
        LocalBase = a.Sync(LocalBase);
    }
}

/// <summary>A script did something the original program stops for with an error message, or something this engine cannot run.</summary>
public class ScriptErrorException(string message) : Exception(message);

/// <summary>An operation, built-in function or path step that this engine does not have yet.</summary>
public sealed class UnknownOperationException(string message) : ScriptErrorException(message);
