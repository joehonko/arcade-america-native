using System.Diagnostics;
using ArcadeAmerica.Engine;
using ArcadeAmerica.Shell;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>Hold or toggle, and the game's speed (M6).</summary>
public class EasierControlsTests
{
    const int Shoot = 'Z', Jump = 'C', RightKey = 0x27;

    static (Machine, GameInput, EngineOptions) Playing()
    {
        GameFiles.Open("ARCALC.BIN");
        var silent = new NoOutput();
        var m = new Machine(new MachineSettings(GameFiles.Open, silent, silent, silent));
        m.Start("ARCALC.BIN");
        m.RunFor(36_000);
        Assert.True(m.UsesSticks);
        var options = new EngineOptions(new MemorySettings());
        var input = new GameInput(new Bindings(options));
        input.Attach(m, restored: false);
        return (m, input, options);
    }

    [SkippableFact]
    public void AToggledActionIsHeldFromOnePressToTheNext()
    {
        var (m, input, _) = Playing();
        input.Toggles(new HashSet<GameAction> { GameAction.Shoot });
        Assert.Equal(Shoot, input.KeyOf(GameAction.Shoot));
        input.Key(Shoot, true); m.RunFor(50); input.Key(Shoot, false); m.RunFor(400);
        Assert.Contains(Shoot, m.KeysDown); // held after it was let go
        input.Key(Shoot, true); m.RunFor(50);
        input.Key(Shoot, true); m.RunFor(50); // the key's repeat changes nothing
        Assert.DoesNotContain(Shoot, m.KeysDown);
        input.Key(Shoot, false); m.RunFor(50);
        Assert.DoesNotContain(Shoot, m.KeysDown);
        input.Key(Shoot, true); m.RunFor(50); input.Key(Shoot, false); m.RunFor(50);
        Assert.Contains(Shoot, m.KeysDown);
        input.Toggles(new HashSet<GameAction>());
        m.RunFor(50);
        Assert.DoesNotContain(Shoot, m.KeysDown);
        // The others are held as before
        input.Key(RightKey, true); m.RunFor(50);
        Assert.Contains(RightKey, m.KeysDown);
        input.Key(RightKey, false); m.RunFor(50);
        Assert.DoesNotContain(RightKey, m.KeysDown);
    }

    [SkippableFact]
    public void TogglesWorkWithTheGamepadAndAreLetGoWhenSwitchedOff()
    {
        var (m, input, _) = Playing();
        input.Toggles(new HashSet<GameAction> { GameAction.Jump });
        input.Pad(PadInput.A, 0); m.RunFor(50); input.Pad(0, 60); m.RunFor(50);
        Assert.Contains(Jump, m.KeysDown);
        input.Toggles(new HashSet<GameAction>());
        m.RunFor(50);
        Assert.DoesNotContain(Jump, m.KeysDown);
        input.Pad(PadInput.A, 200); m.RunFor(50);
        Assert.Contains(Jump, m.KeysDown);
        input.Pad(0, 260); m.RunFor(50);
        Assert.DoesNotContain(Jump, m.KeysDown);
    }

    [Fact]
    public void TheOptionsKeepTheToggles()
    {
        var options = new EngineOptions(new MemorySettings());
        Assert.All(EngineOptions.Toggleable, a => Assert.False(options.IsToggle(a)));
        Assert.Equal(100, options.GameSpeed);
        options.SetToggle(GameAction.Pull, true);
        options.GameSpeed = 70;
        Assert.True(options.IsToggle(GameAction.Pull));
        Assert.Equal(70, options.GameSpeed);
    }

    /// <summary>In real time: at half speed the game's clock goes about half as fast (loosely, a busy computer can hold the game's thread up).</summary>
    [SkippableFact]
    public void AtHalfSpeedTheGamesTimeGoesHalfAsFast()
    {
        GameFiles.Open("ARCALC.BIN");
        var silent = new NoOutput();
        Machine? m = null;
        var input = new GameInput(new Bindings(new EngineOptions(silent)));
        var session = new GameSession(() => m = new Machine(new MachineSettings(GameFiles.Open, silent, silent, silent)), GameFiles.Open, "ARCALC.BIN", input, _ => { });
        try
        {
            session.Start();
            var clock = Stopwatch.StartNew();
            while (m == null || m.Now < 3000) { Thread.Sleep(10); Assert.True(clock.ElapsedMilliseconds < 30_000); }
            double Rate()
            {
                uint from = m.Now;
                var watch = Stopwatch.StartNew();
                Thread.Sleep(1500);
                return (m.Now - from) / (double)watch.ElapsedMilliseconds;
            }
            double full = Rate();
            session.Speed = 50;
            Thread.Sleep(100);
            double half = Rate();
            Assert.InRange(half / full, 0.35, 0.65);
        }
        finally { session.Stop(); }
    }
}
