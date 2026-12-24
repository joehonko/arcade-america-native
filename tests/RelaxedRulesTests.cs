using ArcadeAmerica.Engine;
using ArcadeAmerica.Probe;
using ArcadeAmerica.Shell;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>The easier rules of M6: countdown, lives, ammunition, health, villains and location select (ROADMAP.md, M6).</summary>
public class RelaxedRulesTests
{
    const int Countdown = 5101, Lives = 5105, Health = 5106, Ammunition = 5108, VillainsOff = 5110, Location = 5104, Room = 5028;

    static Machine Start(string file, GameRules rules)
    {
        GameFiles.Open(file);
        var silent = new NoOutput();
        var m = new Machine(new MachineSettings(GameFiles.Open, silent, silent, silent) { Clock = () => new DateTime(2026, 12, 17) });
        m.Rules = rules;
        m.Start(file);
        return m;
    }

    static void Key(Machine m, int key, uint hold = 80, uint after = 600) { m.Send(new InputEvent(InputKind.KeyDown, key)); m.RunFor(hold); m.Send(new InputEvent(InputKind.KeyUp, key)); m.RunFor(after); }

    [SkippableTheory, InlineData(Engine.Countdown.Normal, 20), InlineData(Engine.Countdown.Slower, 10), InlineData(Engine.Countdown.Off, 0)]
    public void TheCountdownRunsAsChosen(Countdown countdown, int lost)
    {
        var m = Start("ARCALC.BIN", new GameRules(Countdown: countdown));
        m.RunFor(36_000); // the opening scene is over, the clock runs
        int before = m.Data.GetGlobal(Countdown);
        m.RunFor(20_000);
        Assert.Equal(lost, before - m.Data.GetGlobal(Countdown));
    }

    /// <summary>When the time is up the scripts kill (health 0, ARCVEG 1963); two of those deaths, one after the other.</summary>
    [SkippableTheory, InlineData(Supply.Normal, 5, 4, 3), InlineData(Supply.Generous, 5, 4, 4), InlineData(Supply.Unlimited, 5, 5, 5)]
    public void LivesAreLostAsChosen(Supply lives, int first, int second, int third)
    {
        var m = Start("ARCALC.BIN", new GameRules(Lives: lives, Health: Supply.Unlimited)); // unlimited health does not keep the time from killing
        m.RunFor(36_000);
        var seen = new List<int> { m.Data.GetGlobal(Lives) };
        for (int i = 0; i < 2; i++) { m.Data.SetGlobal(Countdown, 2); m.RunFor(15_000); seen.Add(m.Data.GetGlobal(Lives)); }
        Assert.Equal([first, second, third], seen);
    }

    [SkippableTheory, InlineData(Supply.Normal, 6), InlineData(Supply.Generous, 3), InlineData(Supply.Unlimited, 0)]
    public void ShotsUseAmmunitionAsChosen(Supply ammunition, int used)
    {
        var m = Start("ARCALC.BIN", new GameRules(Ammunition: ammunition));
        m.RunFor(36_000);
        int before = m.Data.GetGlobal(Ammunition);
        for (int i = 0; i < 6; i++) Key(m, 'Z');
        Assert.Equal(used, before - m.Data.GetGlobal(Ammunition));
    }

    /// <summary>The automatic player's run is hit three times in Alcatraz's second and third rooms (health 4 to 3, a burger, then 4 to 2; with half the hits the last one costs the first point).</summary>
    [SkippableTheory, InlineData(Supply.Normal, 2), InlineData(Supply.Generous, 3), InlineData(Supply.Unlimited, 4)]
    public void HitsCostHealthAsChosen(Supply health, int least)
    {
        GameFiles.Open("ARCSETUP.BIN");
        var silent = new NoOutput();
        Machine m = null!;
        m = new Machine(new MachineSettings(GameFiles.Open, silent, silent, silent) { Seed = 1, Clock = () => Explorer.Noon.AddMilliseconds(m.Now) }) { Rules = new GameRules(Health: health) };
        m.Start("ARCSETUP.BIN");
        int lowest = 4;
        m.AfterMillisecond = () => { if (m.File.Name == "ARCALC.BIN") lowest = Math.Min(lowest, m.Data.GetGlobal(Health)); };
        KeysFile.Replay(m, File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Runs", "whole-game.keys")).TakeWhile(l => !(l[0] is >= '0' and <= '9') || uint.Parse(l.Split(' ')[0]) < 175_000));
        Assert.Equal("ARCALC.BIN", m.File.Name);
        Assert.Equal(least, lowest);
    }

    /// <summary>The original's leftover setting VillainsOff (g5110): Las Vegas's first room builds no enemies with it.</summary>
    [SkippableFact]
    public void WithoutVillainsTheFirstRoomOfLasVegasHasFewerFigures()
    {
        int Figures(bool off) { var m = Start("ARCVEG.BIN", new GameRules(VillainsOff: off)); m.RunFor(40_000); Assert.Equal(off ? 1 : 0, m.Data.GetGlobal(VillainsOff)); return m.View().Items.Count; }
        Assert.True(Figures(true) < Figures(false));
    }

    [Fact]
    public void TheOriginalsRulesWriteNothingAndSwitchingVillainsOffAndOnAgainRestoresTheSetting()
    {
        var silent = new NoOutput();
        var m = new Machine(new MachineSettings(_ => throw new InvalidOperationException(), silent, silent, silent));
        int writes = 0;
        m.Data.Written = (_, _) => writes++;
        m.Rules = GameRules.Original;
        Assert.Equal(0, writes);
        m.Rules = new GameRules(VillainsOff: true);
        m.Data.SetGlobal(VillainsOff, 0); // a script that sets it back, like the demonstration's
        Assert.Equal(1, m.Data.GetGlobal(VillainsOff));
        m.Rules = GameRules.Original;
        Assert.Equal(0, m.Data.GetGlobal(VillainsOff));
        m.Data.SetGlobal(Lives, 5);
        m.Data.SetGlobal(Lives, 4);
        Assert.Equal(4, m.Data.GetGlobal(Lives));
    }

    /// <summary>Location select from the menu: a new game in that location's first room, with the menu's difficulty.</summary>
    [SkippableFact]
    public void EveryLocationCanBeChosenFromTheMenu()
    {
        string[] files = ["ARCALC.BIN", "ARCVEG.BIN", "ARCCAN.BIN", "ARCRUS.BIN", "ARCOKL.BIN", "ARCALA.BIN", "ARCMAR.BIN", "ARCMIA.BIN", "ARCWAS.BIN", "ARCNEW.BIN", "ARCWOO.BIN"];
        for (int location = 1; location <= 11; location++)
        {
            var m = Start("ARCSETUP.BIN", GameRules.Original);
            m.RunFor(10_000);
            int difficulty = m.Data.GetGlobal(5031);
            m.GoToLocation(location);
            m.RunFor(20_000);
            Assert.Equal((files[location - 1], location, 0, difficulty), (m.File.Name, (int)m.Data.GetGlobal(Location), (int)m.Data.GetGlobal(Room), (int)m.Data.GetGlobal(5031)));
            if (location < 11) Assert.Equal((5, 10), (m.Data.GetGlobal(Lives), m.Data.GetGlobal(Ammunition)));
        }
    }

    [SkippableFact]
    public void ChoosingALocationInPlayKeepsLivesAndPieces()
    {
        var m = Start("ARCALC.BIN", GameRules.Original);
        m.RunFor(36_000);
        m.Data.SetGlobal(Lives, 7);
        m.Data.SetGlobal(5100, 1);
        m.GoToLocation(9);
        m.RunFor(20_000);
        Assert.Equal(("ARCWAS.BIN", 7, 1), (m.File.Name, (int)m.Data.GetGlobal(Lives), (int)m.Data.GetGlobal(5100)));
    }

    [Fact]
    public void TheOptionsMakeTheRulesAndStartAsTheOriginal()
    {
        var options = new EngineOptions(new MemorySettings());
        Assert.Same(GameRules.Original, options.Rules);
        options.Countdown = Engine.Countdown.Off;
        options.Ammunition = Supply.Generous;
        Assert.Equal(new GameRules(Countdown: Engine.Countdown.Off, Ammunition: Supply.Generous), options.Rules);
        options.Countdown = Engine.Countdown.Normal;
        options.Ammunition = Supply.Normal;
        Assert.Same(GameRules.Original, options.Rules);
    }
}

/// <summary>Settings kept in memory, for the tests of the options.</summary>
sealed class MemorySettings : ArcadeAmerica.Engine.ISettings
{
    readonly Dictionary<(string, string), string> _all = [];
    public string? Read(string section, string key) => _all.GetValueOrDefault((section, key));
    public void Write(string section, string key, string value) => _all[(section, key)] = value;
}

/// <summary>The automatic player's whole run (M5) with each easier rule, and all of them together: it still reaches the good ending.</summary>
[Trait("Category", "Slow")]
public class RelaxedWholeGameTests
{
    /// <summary>
    /// The recorded keys follow the run only where the rules leave its way as it was. With more ammunition or health they do not: the run
    /// punches when it has no shots left (ARCVEG 1725), and a hit that costs no health takes another time. Those rules are played by the
    /// automatic player instead, which looks where it is (below).
    /// </summary>
    public static TheoryData<string> AllRules => ["Countdown=Slower", "Countdown=Off", "Lives=Generous", "Lives=Unlimited", "Countdown=Off Lives=Unlimited"];

    /// <summary>With shots that do not run out the automatic player once shot for ever at somebody it could not hit; now it goes on after six (M8).</summary>
    public static TheoryData<string> PilotRules => ["", "Ammunition=Unlimited", "Ammunition=Unlimited Health=Unlimited", "Ammunition=Generous", "Health=Generous", "Health=Unlimited", "VillainsOff=1",
        "Countdown=Off Lives=Unlimited Ammunition=Unlimited Health=Unlimited VillainsOff=1"];

    /// <summary>The automatic player of M3 finishes Alcatraz by both of its ways with these rules.</summary>
    [SkippableTheory, MemberData(nameof(PilotRules))]
    public void TheAutomaticPlayerFinishesAlcatraz(string rules)
    {
        foreach (bool mallet in new[] { false, true })
        {
            GameFiles.Open("ARCALC.BIN");
            var silent = new NoOutput();
            var m = new Machine(new MachineSettings(GameFiles.Open, silent, silent, silent) { CanPlay = n => n is "ARCALC.BIN" or "ARCMAP.BIN" }) { Rules = Parse(rules) };
            m.Start("ARCALC.BIN");
            if (mallet) m.Data.SetGlobal(5031, 0); // the automatic player takes the way to the mallet on easy only (LevelTests)
            int least = 99;
            m.AfterMillisecond = () => least = Math.Min(least, m.Data.GetGlobal(5106));
            var log = new System.Text.StringBuilder();
            var pilot = new Pilot(new PlayableEngine(m, m.Now), s => log.AppendLine(s)) { Deadline = 600_000, ShootsWithin = mallet && !rules.Contains("Ammunition") ? 300 : rules.StartsWith("Ammunition=G") ? 250 : 220, StopsWithin = mallet && !rules.Contains("Ammunition") ? 250 : 150 };
            Assert.True(mallet ? pilot.PlayWithMallet() : pilot.PlayDirect(), $"{rules}, mallet {mallet}: {log}");
            if (rules.Contains("Health=Unlimited")) Assert.Equal(4, least);
        }
    }

    internal static GameRules Parse(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(r => r.Split('=')).Aggregate(GameRules.Original, (r, kv) => kv[0] switch
    {
        "Countdown" => r with { Countdown = Enum.Parse<Countdown>(kv[1]) }, "Lives" => r with { Lives = Enum.Parse<Supply>(kv[1]) }, "Ammunition" => r with { Ammunition = Enum.Parse<Supply>(kv[1]) },
        "Health" => r with { Health = Enum.Parse<Supply>(kv[1]) }, "VillainsOff" => r with { VillainsOff = kv[1] == "1" }, _ => throw new ArgumentException(kv[0]),
    });

    [SkippableTheory, MemberData(nameof(AllRules))]
    public void TheWholeRunStillReachesTheGoodEnding(string rules)
    {
        GameFiles.Open("ARCSETUP.BIN");
        var silent = new NoOutput();
        Machine m = null!;
        m = new Machine(new MachineSettings(GameFiles.Open, silent, silent, silent) { Seed = 1, Clock = () => Explorer.Noon.AddMilliseconds(m.Now) }) { Rules = Parse(rules) };
        m.Start("ARCSETUP.BIN");
        int fewestLives = 99;
        m.AfterMillisecond = () => fewestLives = Math.Min(fewestLives, m.Data.GetGlobal(5105) is > 0 and var l ? l : 99);
        KeysFile.Replay(m, File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Runs", "whole-game.keys")));
        m.RunFor(5000);
        Assert.Equal((11, 1023, 1), (m.Data.GetGlobal(5104), m.Data.GetGlobal(5100), m.Data.GetGlobal(199)));
    }
}
