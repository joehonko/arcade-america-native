using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using ArcadeAmerica.Shell;
using Xunit;
using static ArcadeAmerica.Tests.TinyFile;

namespace ArcadeAmerica.Tests;

/// <summary>Keys, the focus and the pause with a stand-in for the game: a small file in which a script moves a figure by the keyboard.</summary>
public class InputWithoutTheGameTests
{
    const int F5 = 0x74, PauseKey = 0x13;

    static (Machine, GameInput, List<GameAction>) Playing()
    {
        GameFile Make(string name)
        {
            var file = new TinyFile();
            int move = file.Script([0x2C]);
            return file.Build(file.Script([0x53, N(0), N(0), 2, 0], [0x54, N(0), N(move)], [0x2C]), name);
        }
        var silent = new NoOutput();
        var m = new Machine(new MachineSettings(Make, silent, silent, silent));
        m.Start("ARCALC.BIN");
        m.RunFor(2000);
        Assert.True(m.UsesSticks);
        var asked = new List<GameAction>();
        var input = new GameInput(new Bindings(new EngineOptions(new NoOutput()))) { EngineAction = asked.Add };
        input.Attach(m, restored: false);
        return (m, input, asked);
    }

    /// <summary>The mark at the end of a typed text is an underscore, too: the original takes away only that one (exe E37C, E1CA).</summary>
    [Fact]
    public void AnUnderscoreCanBeTyped()
    {
        var file = new TinyFile();
        int text = file.Add(ResourceType.Text, Words(1, file.Text("Arial"), file.Text(""), N(12), 0, 0, 0, 0, 0, 0));
        var game = file.Build(file.Script([0x36, N(text), 0, 0, 0, 10], [0x2C]));
        var silent = new NoOutput();
        var m = new Machine(new MachineSettings(_ => game, silent, silent, silent));
        m.Start("TINY.BIN");
        m.RunFor(100);
        Assert.True(m.IsTyping);
        void Type(string all) { foreach (char c in all) m.Send(new InputEvent(InputKind.Character, c)); m.RunFor(100); }
        Type("a_b__");
        Assert.Equal("a_b__", m.Typed);
        Type("\b\bc");
        Assert.Equal("a_bc", m.Typed);
    }

    /// <summary>The scripts let go of everything when the window loses the focus, so the next press holds again.</summary>
    [Fact]
    public void AToggleStartsAnewAfterTheFocusWasElsewhere()
    {
        var (m, input, _) = Playing();
        int shoot = input.KeyOf(GameAction.Shoot);
        void Press() { input.Key(shoot, true); input.Key(shoot, false); m.RunFor(50); }
        input.Toggles(new HashSet<GameAction> { GameAction.Shoot });
        Press();
        Assert.Contains(shoot, m.KeysDown);
        input.Focus(false); input.Focus(true); m.RunFor(50);
        Assert.DoesNotContain(shoot, m.KeysDown);
        Press();
        Assert.Contains(shoot, m.KeysDown);
        Press();
        Assert.DoesNotContain(shoot, m.KeysDown);
    }

    [Fact]
    public void AKeyLetGoInAnotherWindowWorksAtItsNextPress()
    {
        var (_, input, asked) = Playing();
        input.Key(F5, true);
        input.Focus(false); // its release goes to the other window
        input.Focus(true);
        input.Key(F5, true);
        Assert.Equal([GameAction.QuickSave, GameAction.QuickSave], asked);
    }

    /// <summary>"Press any button to go on" after loading: with F5 it replaced the quick save, with F9 it loaded once more.</summary>
    [Fact]
    public void GoingOnAfterLoadingDoesNothingElse()
    {
        var (m, input, asked) = Playing();
        int right = input.KeyOf(GameAction.Right);
        input.Resume([F5, right], PadInput.None, takeOver: true);
        m.RunFor(50);
        Assert.Empty(asked);
        Assert.Contains(right, m.KeysDown); // a direction does count
        input.Key(F5, true); // its repeat
        Assert.Empty(asked);
        input.Key(F5, false);
        input.Key(F5, true);
        Assert.Equal([GameAction.QuickSave], asked);
    }

    [Fact]
    public void AnotherLocationChosenDuringThePauseIsHeard()
    {
        var (m, _, _) = Playing();
        m.Press(PauseKey, true);
        m.Press(PauseKey, false);
        m.RunFor(20);
        Assert.True(m.Paused && m.Volumes.Paused);
        m.GoToLocation(2);
        m.RunFor(4000);
        Assert.Equal("ARCVEG.BIN", m.File.Name);
        Assert.False(m.Paused || m.Volumes.Paused);
    }
}
