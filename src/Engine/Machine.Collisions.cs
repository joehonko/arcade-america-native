using ArcadeAmerica.Vm;

namespace ArcadeAmerica.Engine;

/// <summary>Pairs of sprites that are watched for touching (exe 3540, 3802).</summary>
public sealed partial class Machine
{
    sealed class Pair(int a, int b)
    {
        public int A => a;
        public int B => b;
        public int Script, Argument1, Argument2;
        public bool Keep, AEvenHidden, BEvenHidden, SameDepthOnly;
    }

    readonly List<Pair> _pairs = [];

    void RegisterCollisions() => Scripts.Register(0x21, WatchPair);

    bool WatchPair(Op op) // 3540
    {
        if (op.Byte(0xD) != 0) { _pairs.Clear(); return true; }
        if (TypeOf(Scripts.ResourceId(op.U16(2))) != Formats.ResourceType.Sprite || TypeOf(Scripts.ResourceId(op.U16(4))) != Formats.ResourceType.Sprite) return false;
        (int a, int b) = (Scripts.ResourceId(op.U16(2)), Scripts.ResourceId(op.U16(4)));
        (bool aHidden, bool bHidden) = (op.Byte(0xE) != 0, op.Byte(0xF) != 0);
        // The original puts the two in the order of their operand words; the order does not matter otherwise.
        if (Interpreter.Literal(b) < Interpreter.Literal(a)) (a, b, aHidden, bHidden) = (b, a, bHidden, aHidden);
        int at = _pairs.FindIndex(p => p.A == a && p.B == b);
        int script = op.U16(6) == 0 ? 0 : (ushort)Scripts.Value(op.U16(6));
        if (script == 0)
        {
            // A pair that is not watched can be removed too: the original first adds it.
            if (at >= 0) _pairs.RemoveAt(at);
            return true;
        }
        if (at < 0) { at = _pairs.Count; _pairs.Add(new Pair(a, b)); }
        var pair = _pairs[at];
        pair.Script = script;
        // An argument 0 in the operation means "none". The pair keeps operands, so a value of 0 is a number like any other.
        pair.Argument1 = op.U16(8) == 0 ? 0 : Interpreter.Literal(Scripts.Value(op.U16(8)));
        pair.Argument2 = op.U16(0xA) == 0 ? 0 : Interpreter.Literal(Scripts.Value(op.U16(0xA)));
        (pair.Keep, pair.AEvenHidden, pair.BEvenHidden, pair.SameDepthOnly) = (op.Byte(0xC) != 0, aHidden, bHidden, op.Byte(0x10) != 0);
        return true;
    }

    /// <summary>The pairs that are watched, for checks: "a b script keep touching".</summary>
    public IEnumerable<string> DescribePairs() => _pairs.Select(p => $"{p.A} {p.B} script {p.Script} keep {p.Keep} touching {(_sprites.TryGetValue(p.A, out var a) && _sprites.TryGetValue(p.B, out var b) ? Sprite.Touch(a, b, p.AEvenHidden, p.BEvenHidden, p.SameDepthOnly) : (bool?)null)}");

    /// <summary>One look at all pairs in each round of the main loop. A pair that is not kept is forgotten when its sprites touch.</summary>
    void CheckPairs() // 3802
    {
        for (int i = 0; i < _pairs.Count; i++)
        {
            var p = _pairs[i];
            if (!_sprites.TryGetValue(p.A, out var a) || !_sprites.TryGetValue(p.B, out var b)) continue;
            if (!Sprite.Touch(a, b, p.AEvenHidden, p.BEvenHidden, p.SameDepthOnly)) continue;
            // As with timers, the pair that takes the place of a removed one waits for the next round.
            if (!p.Keep) _pairs.RemoveAt(i);
            Scripts.Posted.Add(Interpreter.Literal(p.Script), (ushort)p.Argument1, (ushort)p.Argument2);
        }
    }
}
