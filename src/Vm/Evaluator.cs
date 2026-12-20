using System.Buffers.Binary;

namespace ArcadeAmerica.Vm;

/// <summary>
/// A built-in function called from an expression. Returns null when the function has no result: the original then leaves the
/// function's own number as the value.
/// </summary>
public delegate short? BuiltIn(ReadOnlySpan<short> arguments);

/// <summary>Evaluates the original's expressions (exe 1F74): a stack machine on 16-bit numbers, one byte per token.</summary>
public sealed class Evaluator(DataSegment data, Func<int, short[], short?> callBuiltIn, Func<int, int, short[], short> callScript)
{
    readonly List<short> _stack = [];

    public short Evaluate(byte[] code, int at)
    {
        int bottom = _stack.Count;
        try
        {
            for (byte token; (token = code[at]) != 0;) at = Run(token, code, at + 1);
            return _stack.Count > bottom ? _stack[bottom] : throw new ScriptErrorException("an expression has no value");
        }
        finally { _stack.RemoveRange(bottom, _stack.Count - bottom); }
    }

    static ushort U16(byte[] code, int at) => BinaryPrimitives.ReadUInt16LittleEndian(code.AsSpan(at));

    void Push(int value) => _stack.Add((short)value);
    short Pop() { short v = _stack[^1]; _stack.RemoveAt(_stack.Count - 1); return v; }
    int PopAddress() => (ushort)Pop();

    int Run(byte token, byte[] code, int at)
    {
        int a, b;
        switch (token)
        {
            case 0x01: Push((short)U16(code, at)); return at + 2;
            case 0x02: Push(data[data.Address(U16(code, at))]); return at + 2;
            case 0x03: b = Pop(); a = PopAddress(); Push(data[a + 2 * b & 0xFFFF]); return at;      // a[b]
            case 0x04: Push(data.Address(U16(code, at))); return at + 2;
            case 0x05: Push(data[PopAddress()]); return at;
            case 0x06: b = Pop(); a = PopAddress(); Push(a + 2 * b); return at;                      // &a[b]
            case 0x08: b = Pop(); a = PopAddress(); data[a] = (short)b; Push(b); return at;
            case 0x0C: CallBuiltIn(U16(code, at + 2)); return at + 4;
            case 0x0D: CallScript(U16(code, at), U16(code, at + 2)); return at + 4;
            case 0x0E: Push(-Pop()); return at;
            case 0x0F: Push(Pop() == 0 ? 1 : 0); return at;
            case 0x10: Push(~Pop()); return at;
            case 0x21: a = PopAddress(); data[a]++; Push(data[a]); return at;
            case 0x22: a = PopAddress(); Push(data[a]); data[a]++; return at;
            case 0x23: a = PopAddress(); data[a]--; Push(data[a]); return at;
            case 0x24: a = PopAddress(); Push(data[a]); data[a]--; return at;
            // Short cuts for || and &&: skip the right side when the left one decides. The distance counts from its own place.
            case 0x25: if (_stack[^1] == 0) return at + 2; Push(1); return at + U16(code, at);
            case 0x26: if (_stack[^1] != 0) return at + 2; Push(0); return at + U16(code, at);
            case 0x27: Push(data[(ushort)_stack[^1]]); return at;
            case >= 0x11 and <= 0x20: b = Pop(); a = Pop(); Push(Combine(token, a, b)); return at;
            default: throw new UnknownOperationException($"unknown expression token {token:X2}");
        }
    }

    static int Combine(byte token, int a, int b) => token switch
    {
        0x11 => a + b,
        0x12 => a - b,
        0x13 => a * b,
        0x14 or 0x15 when b == 0 => throw new ScriptErrorException("division by zero"),
        0x14 => a / b,
        0x15 => a % b,
        0x16 => a == b ? 1 : 0,
        0x17 => a <= b ? 1 : 0,
        0x18 => a < b ? 1 : 0,
        0x19 => a >= b ? 1 : 0,
        0x1A => a > b ? 1 : 0,
        0x1B => a != b ? 1 : 0,
        0x1C => a != 0 && b != 0 ? 1 : 0,
        0x1D => a != 0 || b != 0 ? 1 : 0,
        0x1E => a & b,
        0x1F => a | b,
        _ => a ^ b,
    };

    short[] PopArguments(int count)
    {
        var arguments = _stack.GetRange(_stack.Count - count, count).ToArray();
        _stack.RemoveRange(_stack.Count - count, count);
        return arguments;
    }

    void CallBuiltIn(int count)
    {
        var arguments = PopArguments(count);
        short function = Pop();
        Push(callBuiltIn(function, arguments) ?? function);
    }

    void CallScript(int locals, int count)
    {
        var arguments = PopArguments(count);
        int script = Pop();
        Push(callScript(script, locals, arguments));
    }
}
