using ArcadeAmerica.Engine;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>Gentler jumping (M6) on Alcatraz's first room: the player starts at -311,114 on a platform that ends at x -141.</summary>
public class JumpHelpTests
{
    const int X = 4391, Y = 4392, State = 595, JumpKey = 'C', RightKey = 0x27;
    const int Stands = 7, Jumps = 2;

    static Machine Ready(JumpHelp? help)
    {
        GameFiles.Open("ARCALC.BIN");
        var silent = new NoOutput();
        var m = new Machine(new MachineSettings(GameFiles.Open, silent, silent, silent) { Clock = () => new DateTime(2026, 12, 17) }) { Jumps = help };
        m.Start("ARCALC.BIN");
        while (m.Data.GetGlobal(Y) != 114 && m.Now < 60_000) m.RunMillisecond();
        m.RunFor(1500);
        Assert.Equal((-311, 114, Stands), (m.Data.GetGlobal(X), m.Data.GetGlobal(Y), m.Data.GetGlobal(State)));
        return m;
    }

    static void Down(Machine m, int key) => m.Send(new InputEvent(InputKind.KeyDown, key));
    static void Up(Machine m, int key) => m.Send(new InputEvent(InputKind.KeyUp, key));
    static void Until(Machine m, Func<bool> what, uint most = 5000) { for (uint end = m.Now + most; !what(); m.RunMillisecond()) Assert.True(m.Now < end); }

    /// <summary>Walks right off the platform's end, and presses jump a little after the fall began.</summary>
    static (Machine M, byte[]? Rewind) WalkOffAndJumpLate(JumpHelp? help, uint late)
    {
        var m = Ready(help);
        Down(m, RightKey);
        Until(m, () => m.Data.GetGlobal(State) == 18);
        m.RunFor(late);
        Down(m, JumpKey);
        m.RunFor(2);
        return (m, help?.TakeRewind());
    }

    [SkippableFact]
    public void AJumpJustAfterAnEdgeGoesBackToTheEdgeAndJumps()
    {
        var (original, none) = WalkOffAndJumpLate(null, 60);
        Assert.Null(none);
        original.RunFor(100);
        Assert.NotEqual(Jumps, original.Data.GetGlobal(State)); // in the original the press is lost: the figure falls

        var help = new JumpHelp { Grace = true };
        var (m, rewind) = WalkOffAndJumpLate(help, 60);
        Assert.NotNull(rewind);
        var silent = new NoOutput();
        var again = new Machine(new MachineSettings(GameFiles.Open, silent, silent, silent) { Clock = () => new DateTime(2026, 12, 17) }) { Jumps = help };
        again.RestoreState(new MemoryStream(rewind));
        Assert.True(m.Now - again.Now is > 60 and <= JumpHelp.GraceTime + JumpHelp.SnapshotEvery);
        Assert.Contains(RightKey, again.KeysDown);
        Down(again, JumpKey);
        Until(again, () => again.Data.GetGlobal(State) == Jumps, 200);
        Assert.True(again.Data.GetGlobal(X) <= -130); // from the platform, not from the air beside it
    }

    [SkippableFact]
    public void TooLateIsStillLate()
    {
        var (_, rewind) = WalkOffAndJumpLate(new JumpHelp { Grace = true }, JumpHelp.GraceTime + 20);
        Assert.Null(rewind);
    }

    /// <summary>Jumps in place, and taps jump again shortly before landing.</summary>
    static int JumpsWithAnEarlyPress(JumpHelp? help)
    {
        var m = Ready(help);
        int jumps = 0, last = Stands;
        m.AfterMillisecond = () => { int s = m.Data.GetGlobal(State); if (s == Jumps && last != Jumps) jumps++; last = s; };
        Down(m, JumpKey); m.RunFor(40); Up(m, JumpKey);
        Until(m, () => m.Data.GetGlobal(Y) < 100);
        Until(m, () => m.Data.GetGlobal(Y) >= 91 && m.Data.GetGlobal(State) == Jumps); // falling again, about 120 ms before landing
        Down(m, JumpKey); m.RunFor(40); Up(m, JumpKey);
        m.RunFor(2000);
        return jumps;
    }

    [SkippableFact]
    public void AJumpPressedJustBeforeLandingIsKept()
    {
        Assert.Equal(1, JumpsWithAnEarlyPress(null));
        Assert.Equal(2, JumpsWithAnEarlyPress(new JumpHelp { Buffer = true }));
    }

    /// <summary>A long jump to the right from standing: how far the figure gets before it stands again.</summary>
    static int LongJump(JumpHelp? help)
    {
        var m = Ready(help);
        Down(m, RightKey); Down(m, JumpKey); m.RunFor(40); Up(m, JumpKey);
        Until(m, () => m.Data.GetGlobal(State) == Jumps);
        Until(m, () => m.Data.GetGlobal(State) != Jumps, 3000);
        Up(m, RightKey);
        return m.Data.GetGlobal(X) + 310;
    }

    [SkippableFact]
    public void MoreAirControlCarriesFurther()
    {
        int original = LongJump(null), same = LongJump(new JumpHelp()), further = LongJump(new JumpHelp { AirControl = 150 });
        Assert.Equal(original, same);
        Assert.True(further > original, $"{original} {further}");
    }
}

public class JumpHelpCostTests
{
    /// <summary>"Late jumps" keeps a copy of the game (about 7 ms and 577 KB on a quiet computer, measured 2026-12-19) only while the figure walks
    /// near the end of a platform. Over the automatic player's first 160 s that must be rare: under one copy per 2 s of play on average.</summary>
    [SkippableFact]
    public void CopiesAreKeptOnlyNearEdges()
    {
        GameFiles.Open("ARCSETUP.BIN");
        var silent = new NoOutput();
        Machine m = null!;
        var help = new JumpHelp { Grace = true };
        m = new Machine(new MachineSettings(GameFiles.Open, silent, silent, silent) { Seed = 1, Clock = () => Probe.Explorer.Noon.AddMilliseconds(m.Now) }) { Jumps = help };
        m.Start("ARCSETUP.BIN");
        Probe.KeysFile.Replay(m, File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Runs", "whole-game.keys")).TakeWhile(l => !(l[0] is >= '0' and <= '9') || uint.Parse(l.Split(' ')[0]) < 160_000));
        Assert.Equal("ARCALC.BIN", m.File.Name);
        Assert.InRange(help.Copies, 1, 80);
        Console.WriteLine($"copies in 160 s: {help.Copies}");
    }
}

/// <summary>The automatic player of M3 finishes Alcatraz with buffered jumps and, since it counts it in (M8), with stronger steering in the air. (The grace at edges needs the program
/// around the machine to go back in time, which the automatic player does not do; JumpHelpTests check it.)</summary>
[Trait("Category", "Slow")]
public class JumpHelpPilotTests
{
    /// <param name="everything">Also every easier rule at once: no countdown, unlimited lives, ammunition and health, no villains (M6 step 9).</param>
    [SkippableTheory, InlineData(true, 100, false), InlineData(true, 100, true), InlineData(false, 125, false), InlineData(false, 150, false), InlineData(false, 200, false), InlineData(false, 150, true)]
    public void TheAutomaticPlayerFinishesAlcatraz(bool buffer, int air, bool everything)
    {
        GameFiles.Open("ARCALC.BIN");
        var silent = new NoOutput();
        var m = new Machine(new MachineSettings(GameFiles.Open, silent, silent, silent) { CanPlay = n => n is "ARCALC.BIN" or "ARCMAP.BIN" }) { Jumps = new JumpHelp { Buffer = buffer, AirControl = air } };
        if (everything) m.Rules = new GameRules(Countdown.Off, Supply.Unlimited, Supply.Unlimited, Supply.Unlimited, VillainsOff: true);
        m.Start("ARCALC.BIN");
        var log = new System.Text.StringBuilder();
        var pilot = new Probe.Pilot(new Probe.PlayableEngine(m, m.Now), s => log.AppendLine(s)) { Deadline = 600_000, ShootsWithin = 220, StopsWithin = 150, AirControl = air };
        Assert.True(pilot.PlayDirect(), log.ToString());
    }
}
