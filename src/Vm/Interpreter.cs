using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Vm;

/// <summary>An operation outside the interpreter's own control flow. False ends the script and all its callers, as in the original.</summary>
public delegate bool OperationHandler(Op op);

/// <summary>What an unknown operation does: stop with a clear error (tests), or be written to the log by name and passed over (play).</summary>
public enum UnknownOperations { Fail, Log }

/// <summary>
/// Runs scripts: operation dispatch (exe CF88), control flow, script calls, posted calls and timers. Everything that touches the
/// screen, sound or files is registered by the engine through <see cref="Register"/> and <see cref="RegisterBuiltIn"/>.
/// </summary>
public sealed class Interpreter
{
    const int MaxDepth = 30;

    readonly Dictionary<int, OperationHandler> _operations = [];
    readonly Dictionary<int, BuiltIn> _builtIns = [];
    readonly Dictionary<int, byte[]> _code = [];
    readonly HashSet<string> _reported = [];
    readonly Evaluator _evaluator;
    GameFile? _file;
    short _returned;

    public DataSegment Data { get; } = new();
    public MsRandom Random { get; }
    public TimerList Timers { get; }
    public PostedCalls Posted { get; } = new();
    public UnknownOperations Unknown { get; set; } = UnknownOperations.Fail;
    public Action<string> Log { get; set; } = _ => { };
    /// <summary>Set to end every running script, for instance when the program closes.</summary>
    public bool Aborted { get; set; }
    /// <summary>The scripts running now, innermost last: for error messages.</summary>
    public Stack<int> Running { get; } = new();
    /// <summary>Told about every script that starts, for comparisons with the original.</summary>
    public Action<int>? Entered { get; set; }

    public Interpreter(Func<uint> now, uint seed)
    {
        Random = new MsRandom(seed);
        Timers = new TimerList(now);
        _evaluator = new Evaluator(Data, CallBuiltIn, CallFromExpression);
    }

    public bool HasFile => _file != null;
    public GameFile File => _file ?? throw new InvalidOperationException("no file is open");

    public void Open(GameFile file)
    {
        _file = file;
        _code.Clear();
        Data.ResetLocals();
        Timers.Clear();
        Posted.Clear();
    }

    public void Register(int operation, OperationHandler handler) => _operations.Add(operation, handler);
    public void RegisterBuiltIn(int function, BuiltIn handler) => _builtIns.Add(function, handler);
    public IReadOnlyCollection<int> RegisteredBuiltIns => _builtIns.Keys;
    public bool Knows(int operation) => operation is 0x01 or 0x10 or 0x11 or 0x13 or 0x14 or 0x16 or 0x17 or 0x1E or 0x22 or 0x25 or 0x26 or 0x2B or 0x2C or 0x2D
        or 0x4C or 0x4D or 0x4E or 0x4F or 0x59 or 0x71 || _operations.ContainsKey(operation);

    public short Value(ushort raw) => Data.Value(raw);
    /// <summary>A value operand that names a resource.</summary>
    public int ResourceId(ushort raw) => (ushort)Data.Value(raw);
    /// <summary>The operand that stands for a fixed number.</summary>
    public static ushort Literal(int number) => (ushort)(number - 0x7531);

    // ---- Running scripts ----

    /// <summary>The bytes of a script or operation list. They are kept while the file is open: some operations count inside themselves.</summary>
    public byte[] Code(int id, ResourceType type)
    {
        if (_code.TryGetValue(id, out var code)) return code;
        return _code[id] = File.Bytes(File.Find(id, type)).ToArray();
    }

    /// <summary>Runs a script without arguments, in the caller's locals (exe D7FA).</summary>
    public bool Run(ushort script)
    {
        if (Aborted) return false;
        int id = ResourceId(script);
        var code = Code(id, ResourceType.Script);
        if (Running.Count + 1 >= MaxDepth) throw new ScriptErrorException($"scripts call each other too deeply: {string.Join(" ", Running)}");
        Running.Push(id);
        Entered?.Invoke(id);
        try { return RunCode(code); }
        catch (ScriptErrorException e) when (!e.Data.Contains("script"))
        {
            e.Data["script"] = $"{File.Name}, scripts {string.Join(" < ", Running)}";
            throw;
        }
        // A number that names no resource of the kind wanted: the original says "Invalid resource" and closes (exe F360). Here only the script ends, on purpose (FORMAT.md)
        catch (InvalidDataException e) when (Unknown == UnknownOperations.Log)
        {
            Log($"{e.Message}, scripts {string.Join(" < ", Running)}");
            return false;
        }
        finally { Running.Pop(); }
    }

    public bool RunIfSet(ushort script) => script == 0 || Run(script);

    bool RunCode(byte[] code)
    {
        for (int at = 0, left = code.Length; ;)
        {
            int advance = Step(new Op(code, at));
            if (advance == Failed || Aborted) return false;
            if (advance == 0) return true;
            at += advance;
            left = (short)(left - advance);
            if (left <= 0) return true;
        }
    }

    /// <summary>Runs a script with arguments in a new frame of locals (exe CEA2). Arguments are operands, read in the caller's frame.</summary>
    public bool Call(ushort script, int locals, ReadOnlySpan<ushort> arguments)
    {
        int id = ResourceId(script);
        int at = Data.LocalBase - 2 * locals;
        foreach (ushort argument in arguments) { Data[at] = Value(argument); at -= 2; }
        Data.LocalBase -= 2 * locals;
        try { return Run(Literal(id)); }
        finally { Data.LocalBase += 2 * locals; }
    }

    /// <summary>Calls an event script with one number and gives back its return value, which is 0 when it returns none.</summary>
    public short Ask(ushort script, int argument)
    {
        short kept = _returned;
        _returned = 0;
        Call(script, 0, [Literal(argument)]);
        (short answer, _returned) = (_returned, kept);
        return answer;
    }

    /// <summary>Runs one operation given as bytes, for path steps that carry an operation.</summary>
    public bool RunSingle(byte[] code) => Step(new Op(code, 0)) != Failed && !Aborted;

    void RunPosted((ushort Script, ushort A, ushort B) call)
    {
        // The original counts the arguments that are not zero, so a zero first argument hides the second one.
        Span<ushort> arguments = [call.A, call.B];
        Call(call.Script, 0, arguments[..((call.A != 0 ? 1 : 0) + (call.B != 0 ? 1 : 0))]);
    }

    /// <summary>Runs what timers and posted calls have waiting, in the original's order. The sprite pass comes before, see Machine.</summary>
    public void RunTimers() => Timers.Run(script => Run(script));
    public void RunPostedCalls() => Posted.Run(RunPosted);

    // ---- Saving ----

    /// <summary>What the last expressions left on their stack (<see cref="Evaluator.Beyond"/>). It came later than the rest, so it stands at the end of a saved state.</summary>
    public void SyncRemains(StateArchive a)
    {
        if (!a.GoesOn) return;
        a.Mark("expressions");
        var remains = _evaluator.Remains.Select(v => (int)v).ToList();
        a.SyncList(remains, v => a.Sync(v), () => 0);
        if (a.IsReading) _evaluator.Remains = [.. remains.Select(v => (short)v)];
    }

    /// <summary>What the original finds behind the arguments when a built-in function was given too few of them.</summary>
    public short BeyondArguments => _evaluator.Beyond;

    /// <summary>
    /// Writes or reads the state between two rounds of the main loop, when no script is running. The file must be open already. Of the
    /// scripts' bytes only those are kept that the counters inside them have changed.
    /// </summary>
    public void Sync(StateArchive a)
    {
        if (Running.Count != 0) throw new InvalidOperationException("a script is running");
        Data.Sync(a);
        a.Mark("scripts");
        a.Sync(ref _returned);
        Random.Sync(a);
        Timers.Sync(a);
        Posted.Sync(a);
        var changes = new List<(int Id, int Type, int At, int Value)>();
        if (!a.IsReading)
            foreach (var (id, code) in _code.OrderBy(c => c.Key))
            {
                var type = File.Resources[id].Type;
                var original = File.Bytes(File.Find(id, type));
                for (int i = 0; i < code.Length; i++) if (code[i] != original[i]) changes.Add((id, (int)type, i, code[i]));
            }
        a.SyncList(changes, c => (a.Sync(c.Id), a.Sync(c.Type), a.Sync(c.At), a.Sync(c.Value)), () => default);
        if (a.IsReading) foreach (var (id, type, at, value) in changes) Code(id, (ResourceType)type)[at] = (byte)value;
    }

    // ---- Dispatch ----

    const int Failed = int.MinValue;

    /// <summary>Runs one operation and returns how far to move on: 0 ends the script normally.</summary>
    int Step(Op op)
    {
        int length = op.Length;
        bool ok = true;
        Reached.Add(op.Number);
        switch (op.Number)
        {
            case 0x01: ok = CallOperation(op); break;
            case 0x10: Compute(op); break;
            case 0x11: return CompareCall(op, length);
            case 0x13: Timers.Start(op.U16(2), op.U16(4), op.Byte(0xA) != 0 ? (ushort)Value(op.U16(6)) : op.U32(6), op.Byte(0xB) != 0); break;
            case 0x14: if (op.Byte(4) != 0) Timers.Clear(); else Timers.Stop(op.U16(2)); break;
            case 0x16: ok = RandomCall(op); break;
            case 0x17: ok = RotateCall(op); break;
            case 0x1E: Posted.Add(Literal(Value(op.U16(2))), Literal(Value(op.U16(4))), Literal(Value(op.U16(6)))); break;
            case 0x22: ok = CallFromBlock(op); break;
            case 0x25: return op.I16(2);
            case 0x26: return Compare(op.Byte(8), Value(op.U16(4)), Value(op.U16(6))) ? length : op.I16(2);
            case 0x2B: return Choose(op, Value(op.U16(2)));
            case 0x2C: return 0;
            case 0x2D: break;
            case 0x4C: _evaluator.Evaluate(op.Code, op.At + 4); break;
            case 0x4D or 0x4F: return _evaluator.Evaluate(op.Code, op.At + 6) != 0 ? length : op.I16(2);
            case 0x4E: return Choose(op, _evaluator.Evaluate(op.Code, op.At + 10));
            case 0x59: _returned = _evaluator.Evaluate(op.Code, op.At + 4); return 0;
            default:
                if (_operations.TryGetValue(op.Number, out var handler)) { ok = handler(op); break; }
                ReportUnknown($"operation 0x{op.Number:X2}");
                break;
        }
        return ok ? length : Failed;
    }

    /// <summary>The operations run so far; built-in functions count from 0x1000. Shows what a test or a session has really reached.</summary>
    public SortedSet<int> Reached { get; } = [];

    public void ReportUnknown(string what)
    {
        string text = $"{what} is not known yet (script {(Running.Count > 0 ? Running.Peek() : -1)} in {_file?.Name})";
        if (Unknown == UnknownOperations.Fail) throw new UnknownOperationException(text);
        if (_reported.Add(text)) Log(text);
    }

    bool CallOperation(Op op)
    {
        Span<ushort> arguments = stackalloc ushort[op.Byte(5)];
        for (int i = 0; i < arguments.Length; i++) arguments[i] = op.U16(6 + 2 * i);
        return Call(op.U16(2), op.Byte(4), arguments);
    }

    short CallFromExpression(int script, int locals, short[] arguments)
    {
        for (int i = 0; i < arguments.Length; i++) Data[Data.LocalBase - 2 * locals - 2 * i] = arguments[i];
        Data.LocalBase -= 2 * locals;
        short kept = _returned;
        _returned = 0;
        try { Run(Literal(script)); return _returned; }
        finally { (_returned, Data.LocalBase) = (kept, Data.LocalBase + 2 * locals); }
    }

    short? CallBuiltIn(int function, short[] arguments)
    {
        Reached.Add(0x1000 + function);
        if (_builtIns.TryGetValue(function, out var handler)) return handler(arguments);
        ReportUnknown($"built-in function #{function}");
        return null;
    }

    // ---- Older forms of control flow and arithmetic ----

    /// <summary>The comparison used by operations 0x11 and 0x26 (exe 8E20). The flags are tried in this order, and 0x80 reverses the answer.</summary>
    static bool Compare(int test, short a, short b)
    {
        bool result =
            (test & 0x01) != 0 ? a == b :
            (test & 0x02) != 0 ? b < a :
            (test & 0x04) != 0 ? b > a :
            (test & 0x08) != 0 ? (a | b) != 0 :
            (test & 0x10) != 0 ? (a & b) != 0 :
            (test & 0x20) != 0 ? b == 0 ? throw new ScriptErrorException("division by zero") : a % b != 0 :
            a != 0;
        return result != ((test & 0x80) != 0);
    }

    int CompareCall(Op op, int length)
    {
        ushort target;
        if (Compare(op.Byte(0xC), Value(op.U16(8)), Value(op.U16(0xA)))) target = op.U16(2);
        else if (op.Byte(6) != 0) target = op.U16(4);
        else return length;
        if (target == 0) return 0; // no script here means "end this one"
        return Run(target) ? length : Failed;
    }

    /// <summary>Finds a value in a table of "case" entries and returns the jump that belongs to it.</summary>
    static int Choose(Op op, short value)
    {
        int table = op.U16(4), count = op.Byte(8);
        for (int i = 0; i < count; i++)
            if (op.I16(table + 6 * i + 2) == value) return op.I16(table + 6 * i + 4);
        return op.I16(6);
    }

    void Compute(Op op)
    {
        int value = Value(op.U16(2));
        for (int i = 0, at = 6; i < op.U16(4); i++, at += 6)
        {
            int n = Value(op.U16(at));
            if (op.Byte(at + 4) != 0) n = -n;
            value = op.Byte(at + 2) switch
            {
                0 => n,
                1 => value + n,
                2 => value - n,
                3 => value * n,
                4 => n == 0 ? 0 : (value + Math.Abs(n) / 2) / n,
                5 => value | n,
                6 => value & n,
                7 => n == 0 ? throw new ScriptErrorException("division by zero") : value % n,
                _ => 0,
            };
        }
        Data[Data.Address(op.U16(2))] = (short)value;
    }

    // ---- Lists of operations and choices ----

    int ListLength(ushort list)
    {
        var code = Code(ResourceId(list), ResourceType.OperationList);
        int count = 0;
        for (int at = 0; at < code.Length; at += new Op(code, at).Length) count++;
        return count;
    }

    /// <summary>Runs entry number <paramref name="index"/> of an operation list (exe D858).</summary>
    public bool RunListEntry(ushort list, int index)
    {
        var code = Code(ResourceId(list), ResourceType.OperationList);
        for (int at = 0; at < code.Length; index--)
        {
            var op = new Op(code, at);
            if (index == 0) return Step(op) != Failed && !Aborted;
            at += op.Length;
        }
        return false;
    }

    bool CallFromBlock(Op op)
    {
        ushort list = op.U16(2);
        int count = ListLength(list), index = (ushort)Value(op.U16(6)), address = Data.Address(op.U16(6));
        if (count == 0) return false;
        bool ok = index < count ? RunListEntry(list, index) : op.Byte(8) == 0 || Run(op.U16(4));
        if (op.Byte(9) != 0) Data[address] = (short)(index + 1 < count ? index + 1 : 0);
        return ok;
    }

    bool RandomCall(Op op)
    {
        bool list = op.Byte(0x10) != 0;
        int count = list ? ListLength(op.U16(4)) : op.Byte(2);
        if (count == 0) return false;
        int pick = Random.Next() % count;
        if (pick == op.Byte(3) && ++pick >= count) pick = 0;
        op.SetByte(3, pick);
        return list ? RunListEntry(op.U16(4), pick) : Run(op.U16(4 + 2 * pick));
    }

    bool RotateCall(Op op)
    {
        if (op.Byte(0x10) != 0)
        {
            int count = ListLength(op.U16(4)), index = op.Byte(3);
            if (count == 0) return false;
            op.SetByte(3, index + 1 < count ? index + 1 : 0);
            return RunListEntry(op.U16(4), index);
        }
        if (op.Byte(2) <= op.Byte(3)) op.SetByte(3, 0);
        ushort script = op.U16(4 + 2 * op.Byte(3));
        // A script that itself starts with a rotation keeps its turn until that one has gone round.
        var first = new Op(Code(ResourceId(script), ResourceType.Script), 0);
        if (first.Number != 0x17 || first.Byte(2) == first.Byte(3)) op.SetByte(3, op.Byte(3) + 1);
        return Run(script);
    }
}
