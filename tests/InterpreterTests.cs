using ArcadeAmerica.Formats;
using ArcadeAmerica.Vm;
using Xunit;
using static ArcadeAmerica.Tests.TinyFile;

namespace ArcadeAmerica.Tests;

public class InterpreterTests
{
    uint _now = 1000;

    Interpreter Open(TinyFile file)
    {
        var vm = new Interpreter(() => _now, 1);
        vm.Open(file.Build());
        return vm;
    }

    Interpreter Run(TinyFile file, int script)
    {
        var vm = Open(file);
        Assert.True(vm.Run(Interpreter.Literal(script)));
        return vm;
    }

    [Fact]
    public void ACallGetsItsOwnLocalsAndLeavesTheCallersAlone()
    {
        var f = new TinyFile();
        // callee: g1 = local 0, g2 = local 1; local 0 = 9 (local 0 is operand 13FE)
        int callee = f.Script(
            Expression(0x04, 1, 0, 0x02, 0xFE, 0x13, 0x08), Expression(0x04, 2, 0, 0x02, 0xFF, 0x13, 0x08), Expression(Set(L(0), 9)));
        int main = f.Script(Expression(Set(L(0), 5)), [0x01, N(callee), 3 | 2 << 8, L(0), N(7)], Expression(0x04, 3, 0, 0x02, 0xFE, 0x13, 0x08));
        var vm = Run(f, main);
        Assert.Equal((5, 7, 5), (vm.Data.GetGlobal(1), vm.Data.GetGlobal(2), vm.Data.GetGlobal(3)));
    }

    [Fact]
    public void AnExpressionCallUsesTheReturnedValueOrZero()
    {
        var f = new TinyFile();
        int answer = f.Script(Return(0x02, 0xFE, 0x13, 0x01, 2, 0, 0x13)), silent = f.Script([0x2C]);
        int main = f.Script(
            Expression(0x04, 1, 0, 0x01, (byte)answer, 0, 0x01, 21, 0, 0x0D, 2, 0, 1, 0, 0x08),
            Expression(0x04, 2, 0, 0x01, (byte)silent, 0, 0x01, 21, 0, 0x0D, 2, 0, 1, 0, 0x08));
        f.Variable(2, 55);
        var vm = Run(f, main);
        Assert.Equal((42, 0), (vm.Data.GetGlobal(1), vm.Data.GetGlobal(2)));
    }

    [Theory] // flags, g1, g2, true?
    [InlineData(0x01, 3, 3, true)]
    [InlineData(0x02, 5, 3, true)]   // "second is smaller"
    [InlineData(0x04, 5, 3, false)]
    [InlineData(0x08, 0, 0, false)]
    [InlineData(0x10, 4, 3, false)]
    [InlineData(0x20, 7, 2, true)]
    [InlineData(0x00, 1, 0, true)]
    [InlineData(0x81, 3, 3, false)]  // reversed
    public void OldStyleComparison(int test, int a, int b, bool expected)
    {
        var f = new TinyFile();
        int main = f.Script([0x26, 10 + 14, G(1), G(2), test], Expression(Set(3, 1)), [0x2D]); // jumps over the expression when false
        f.Replace(main, [0x26, 10 + 2 * Expression(Set(3, 1)).Length, G(1), G(2), test], Expression(Set(3, 1)), [0x2D]);
        f.Variable(1, a); f.Variable(2, b);
        var vm = Open(f);
        vm.Data.SetGlobal(1, a); vm.Data.SetGlobal(2, b);
        Assert.True(vm.Run(Interpreter.Literal(main)));
        Assert.Equal(expected ? 1 : 0, vm.Data.GetGlobal(3));
    }

    [Fact]
    public void CompareCallWithoutAScriptEndsTheCaller()
    {
        var f = new TinyFile();
        int main = f.Script([0x11, 0, 0, 0, N(1), N(1), 1], Expression(Set(1, 5)));
        Assert.Equal(0, Run(f, main).Data.GetGlobal(1));
    }

    [Fact]
    public void SwitchJumpsToTheMatchingCaseOrTheDefault()
    {
        int[] one = Expression(Set(2, 11)), other = Expression(Set(2, 22));
        int size = 2 * one.Length, table = 10 + 2 * size + 2 * 2; // op, case 1, return, default, return, table
        foreach (var (value, expected) in new[] { (4, 11), (5, 22) })
        {
            var f = new TinyFile();
            int main = f.Script([0x2B, N(value), table, 10 + size + 2, 1], one, [0x2C], other, [0x2C], [0x71, 4, 10]);
            Assert.Equal(expected, Run(f, main).Data.GetGlobal(2));
        }
    }

    [Fact]
    public void ComputeRoundsItsDivision()
    {
        var f = new TinyFile();
        int main = f.Script([0x10, G(1), 3, N(7), 0, 0, N(4), 3, 0, N(8), 4, 0]);
        var vm = Open(f);
        vm.Run(Interpreter.Literal(main));
        Assert.Equal(4, vm.Data.GetGlobal(1));
    }

    [Fact]
    public void RotationTakesTheScriptsInTurn()
    {
        var f = new TinyFile();
        int Add(int n) => f.Script(Expression(0x04, 1, 0, 0x02, 1, 0, 0x01, 10, 0, 0x13, 0x01, (byte)n, 0, 0x11, 0x08)); // g1 = g1 * 10 + n
        int a = Add(1), b = Add(2), c = Add(3);
        int main = f.Script([0x17, 3, N(a), N(b), N(c), 0, 0, 0, 0]);
        var vm = Open(f);
        for (int i = 0; i < 4; i++) vm.Run(Interpreter.Literal(main));
        Assert.Equal(1231, vm.Data.GetGlobal(1));
    }

    [Fact]
    public void TimersRunWhenDueAndKeepTheirTimeWhilePaused()
    {
        var f = new TinyFile();
        int count = f.Script(Expression(0x04, 1, 0, 0x21)), once = f.Script(Expression(0x04, 2, 0, 0x21));
        int main = f.Script([0x13, N(1), N(count), 100, 0, 1 << 8], [0x13, N(2), N(once), N(150), 0, 1]);
        var vm = Run(f, main);
        void At(uint time) { _now = time; vm.RunTimers(); }
        At(1099); Assert.Equal(0, vm.Data.GetGlobal(1));
        At(1100); Assert.Equal(1, vm.Data.GetGlobal(1));
        At(1160); Assert.Equal((1, 1), (vm.Data.GetGlobal(1), vm.Data.GetGlobal(2)));
        vm.Timers.Pause(true);
        At(5000);
        vm.Timers.Pause(false);
        At(5039); Assert.Equal(1, vm.Data.GetGlobal(1));
        At(5040); Assert.Equal((2, 1), (vm.Data.GetGlobal(1), vm.Data.GetGlobal(2)));
    }

    [Fact]
    public void PostedCallsWaitForTheMainLoop()
    {
        var f = new TinyFile();
        int target = f.Script(Expression(0x04, 1, 0, 0x02, 0xFE, 0x13, 0x08));
        var vm = Run(f, f.Script([0x1E, N(target), N(6), N(0)]));
        Assert.Equal(0, vm.Data.GetGlobal(1));
        vm.RunPostedCalls();
        Assert.Equal((6, 0), (vm.Data.GetGlobal(1), vm.Posted.Count));
    }

    [Fact]
    public void UnknownThingsStopTestsAndAreNamedInPlay()
    {
        var f = new TinyFile();
        int main = f.Script([0x55, 0, 0, 0], Expression(0x01, 99, 0, 0x0C, 0, 0, 0, 0), Expression(Set(1, 3)));
        var vm = Open(f);
        var e = Assert.Throws<UnknownOperationException>(() => vm.Run(Interpreter.Literal(main)));
        Assert.Contains("0x55", e.Message);

        var log = new List<string>();
        (vm.Unknown, vm.Log) = (UnknownOperations.Log, log.Add);
        Assert.True(vm.Run(Interpreter.Literal(main)));
        vm.Run(Interpreter.Literal(main));
        Assert.Equal(3, vm.Data.GetGlobal(1));
        Assert.Equal(2, log.Count); // once each
        Assert.Contains("#99", log[1]);
    }

    [Fact]
    public void EndlessRecursionIsAnError()
    {
        var f = new TinyFile();
        int self = f.Script([0x2C]);
        f.Replace(self, [0x01, N(self), 0]);
        Assert.Throws<ScriptErrorException>(() => Run(f, self));
    }

    [Fact]
    public void RandomNumbersAreThoseOfTheOriginalsLibrary() // the well-known first numbers for seed 1
    {
        var r = new MsRandom(1);
        Assert.Equal([41, 18467, 6334, 26500, 19169], Enumerable.Range(0, 5).Select(_ => r.Next()));
    }
}
