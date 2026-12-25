using ArcadeAmerica.Engine;
using ArcadeAmerica.Probe;
using ArcadeAmerica.Shell;
using System.Diagnostics;
using Xunit;

namespace ArcadeAmerica.Tests;

public class TipsTests
{
    static Tips Ours() => Tips.Load(AppContext.BaseDirectory, out var problem) is var t && problem == null ? t : throw new Xunit.Sdk.XunitException(problem);

    static TipPlace At(string file, int room, int piece = 0, Dictionary<int, short>? globals = null) =>
        new(file, room, piece, n => globals != null && globals.TryGetValue(n, out var v) ? v : (short)0, 5);

    [Fact]
    public void OurTipsReadWithoutMistakesAndEveryLocationHasThem()
    {
        var tips = Ours();
        foreach (var file in new[] { "ARCALC", "ARCVEG", "ARCCAN", "ARCRUS", "ARCOKL", "ARCOKL1", "ARCALA", "ARCMAR", "ARCMIA", "ARCMIA1", "ARCWAS", "ARCNEW", "ARCNEW1" })
            Assert.NotEmpty(tips.LocationOf(file)!.Steps);
        Assert.Equal(3, tips.LocationOf("ARCWOO")!.Endings.Count);
        Assert.Equal(11, tips.Pages().Count());
    }

    [Fact]
    public void TheFirstStepThatHoldsIsChosen()
    {
        var tips = Ours();
        Assert.Equal("room 6", tips.Choose(At("ARCALC", 2, piece: 0))!.Leads.ToString());
        Assert.Equal("room 3", tips.Choose(At("ARCALC", 2, piece: 1))!.Leads.ToString());
        Assert.Null(tips.Choose(At("ARCMAP", 0)));
    }

    [Fact]
    public void BitsAndVariablesAreRead()
    {
        var tips = Ours();
        // Oklahoma: until three of the four leaning stalks are down, that is the tip; after it the way into the bush
        var none = At("ARCOKL", 3);
        var three = At("ARCOKL", 3, globals: new() { [5050] = 0x3000, [5051] = 1 });
        Assert.Contains("stalks", tips.Choose(none)!.Nudge);
        Assert.Equal("room 10", tips.Choose(three)!.Leads.ToString());
        var steps = Tips.Parse("[ARCX] X\nwhen g4544<3 => if g4544 >= 3\n nudge: a\n place: b\n action: c\n");
        Assert.NotNull(steps.Choose(At("ARCX", 0)));
        Assert.Null(steps.Choose(At("ARCX", 0, globals: new() { [4544] = 3 }))); // done already: no tip
    }

    /// <summary>The player may edit the file. This one was read without a word and ended the game when a tip was asked for.</summary>
    [Fact]
    public void ACommaWithoutANumberIsAMistake() =>
        Assert.Contains("line 2: a number is missing", Assert.Throws<FormatException>(() => Tips.Parse("[ARCX] X\nwhen piece , => room 1\n nudge: a\n place: b\n action: c\n")).Message);

    [Theory, InlineData("[ARCX] X\nwhen room => room 1\n nudge: a\n place: b\n action: c\n", 2), InlineData("[ARCX] X\nwhen room 1 => room 2\n nudge: a\n", 2),
        InlineData("nudge: a\n", 1), InlineData("[ARCX] X\nwhen room 1 => nowhere\n", 2), InlineData("[ARCX] X\nwhen room 1 => room 2\n show: 1\n", 3)]
    public void MistakesInTheFileAreNamedWithTheirLine(string text, int line)
    {
        var e = Assert.Throws<FormatException>(() => Tips.Parse(text));
        Assert.Contains($"line {line}", e.Message);
    }

    [Fact]
    public void WithoutTheFileThereAreNoTipsAndTheReasonIsSaid()
    {
        var tips = Tips.Load(Path.Combine(Path.GetTempPath(), "no such folder " + Guid.NewGuid()), out var problem);
        Assert.Empty(tips.Locations);
        Assert.Equal("tips.txt is missing.", problem);
    }
}

/// <summary>
/// The tips against the automatic player's runs (M6): at every change of file, room or piece, the tip shown just before must have named
/// that very step (or a room on its way), and no tip may be about something already done. Changes after a lost life are not counted.
/// </summary>
[Trait("Category", "Slow")]
public class TipsFollowTheRunsTests
{
    public static TheoryData<string, string> Runs => new() { { "whole-game", "" }, { "miami-bonus", "ARCMIA1" }, { "washington-bonus", "ARCWAS 2" }, { "alamo-bonus", "ARCALA 3" }, { "oklahoma-bonus", "ARCOKL1" } };

    /// <param name="only">For the runs to the hidden bonuses: only the tips in that file, or that file's room, are followed.</param>
    [SkippableTheory, MemberData(nameof(Runs))]
    public void EveryTipNamesTheNextStepTheRunTakes(string run, string only)
    {
        var tips = Tips.Load(AppContext.BaseDirectory, out var problem);
        Assert.Null(problem);
        GameFiles.Open("ARCSETUP.BIN");
        var silent = new NoOutput();
        Machine m = null!;
        m = new Machine(new MachineSettings(GameFiles.Open, silent, silent, silent) { Seed = 1, Clock = () => Explorer.Noon.AddMilliseconds(m.Now) });
        m.Start("ARCSETUP.BIN");
        var wrong = new List<string>();
        var used = new HashSet<TipStep>();
        (string, int, int) last = ("", -99, -99);
        TipPlace? before = null;
        TipStep? shown = null;
        m.AfterMillisecond = () =>
        {
            var now = (m.File.Name, m.Data.GetGlobal(TipPlace.RoomVariable), m.Data.GetGlobal(TipPlace.PieceVariable));
            if (now == last) return;
            last = now;
            var place = TipPlace.Of(m);
            bool In(TipPlace? p) => p != null && (only == p.File || only == $"{p.File} {p.Room}");
            bool followed = only == "" || In(before); // the way into a hidden bonus is a secret, not a step
            if (shown != null && before != null && followed && place.Lives >= before.Lives
                && !shown.Leads.IsMet(before, place) && !(place.File == before.File && shown.Via.Contains(place.Room)))
                wrong.Add($"{m.Now} ms: {before.File} room {before.Room} piece {before.Piece} (line {shown.Line}, leads {shown.Leads}) went to {place.File} room {place.Room} piece {place.Piece}");
            shown = tips.Choose(place);
            if (shown != null) used.Add(shown);
            else if ((only == "" || In(place)) && tips.LocationOf(place.File) is { Steps.Count: > 0 } && place.Room >= 0) wrong.Add($"{m.Now} ms: no tip for {place.File} room {place.Room} piece {place.Piece}");
            before = place;
        };
        KeysFile.Replay(m, File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Runs", run + ".keys")));
        m.RunFor(5000);
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        if (only == "") Assert.True(used.Count >= 55, $"{used.Count} tips used");
    }
}

/// <summary>The tip key in the running program (M6): off at first; then a nudge, the place, the action with "show me", and the pause ends.</summary>
public sealed class TipKeyTests : IDisposable
{
    const int F7 = 0x76;
    readonly GameSession _session;
    readonly PlayerShell _shell;
    readonly EngineOptions _options = new(new MemorySettings());
    readonly List<string> _events = [];
    readonly Stopwatch _clock = Stopwatch.StartNew();

    public TipKeyTests()
    {
        var silent = new NoOutput();
        var bindings = new Bindings(_options);
        var input = new GameInput(bindings);
        _session = new GameSession(() => new Machine(new MachineSettings(GameFiles.Open, silent, silent, silent) { CanPlay = n => n == "ARCALC.BIN" }),
            GameFiles.Open, "ARCALC.BIN", input, on => _events.Add(on ? "silent" : "sound"));
        _shell = new PlayerShell(_session, input, _options, bindings, new SaveFolder(Path.Combine(Path.GetTempPath(), "aa-tips-" + Guid.NewGuid())), () => "");
        _shell.UseTips(Tips.Parse("[ARCALC] Alcatraz\nwhen room 0 => room 1\n nudge: one\n place: two\n action: three\n show: 10 20\nsecret: four\n"), null);
    }

    public void Dispose() => _session.Stop();

    void Until(Func<bool> what, int most = 30_000, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        for (long end = _clock.ElapsedMilliseconds + most; !what(); Thread.Sleep(5))
        {
            _shell.Update(_clock.ElapsedMilliseconds, true);
            Assert.True(_clock.ElapsedMilliseconds < end, $"too late: waited {most} ms at line {line}");
            Assert.Null(_session.Error);
        }
    }

    void Press(int key) { _shell.KeyDown(key); _shell.Update(_clock.ElapsedMilliseconds, true); _shell.KeyUp(key); }

    [SkippableFact]
    public void EachPressTellsMoreAndShowMeMarksThePlace()
    {
        GameFiles.Open("ARCALC.BIN");
        _session.Start();
        Until(() => _session.Moment != null);
        Press(F7);
        Until(() => _shell.Notice?.StartsWith("Tips are off", StringComparison.Ordinal) == true);
        (_options.Tips, _options.ShowMe) = (true, true);
        foreach (var text in new[] { "one", "two" }) { Press(F7); Until(() => _shell.Notice == text); }
        Assert.Null(_shell.Mark);
        Press(F7);
        Until(() => _shell.Notice == "three");
        Assert.Equal((ArcadeAmerica.Engine.ReferenceComposer.OriginX + 10, ArcadeAmerica.Engine.ReferenceComposer.OriginY + 20), _shell.Mark);
        Assert.Equal(["silent"], _events); // the game waits while the place is shown
        Until(() => _shell.Mark == null, 10_000);
        Assert.Equal(["silent", "sound"], _events);
        Press(F7);
        Until(() => _shell.Notice == "A secret, if you like: four");
    }
}
