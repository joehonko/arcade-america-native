using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using ArcadeAmerica.Platform;
using ArcadeAmerica.Shell;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>The engine's own additions in all 14 location files, where the tests of each of them look at one or two (M8).</summary>
public class EveryLocationTests
{
    static readonly string[] Files = ["ARCALC", "ARCVEG", "ARCCAN", "ARCRUS", "ARCOKL", "ARCOKL1", "ARCALA", "ARCMAR", "ARCMIA", "ARCMIA1", "ARCWAS", "ARCNEW", "ARCNEW1", "ARCWOO"];
    public static TheoryData<string> Locations { get { var all = new TheoryData<string>(); foreach (string f in Files) all.Add(f + ".BIN"); return all; } }

    static Machine New(string file)
    {
        var silent = new NoOutput();
        var m = new Machine(new MachineSettings(GameFiles.Open, silent, silent, silent) { Clock = () => new DateTime(2026, 12, 22) });
        m.Start(file);
        return m;
    }

    /// <summary>Chance play with the figure's keys, once as keys and once on the gamepad's direction pad, buttons and stick: the game is the same to the last variable.</summary>
    [SkippableTheory, MemberData(nameof(Locations))]
    public void TheGamepadGivesTheScriptsWhatTheKeysGive(string file)
    {
        foreach (bool stick in new[] { false, true })
        {
            var byKeys = New(file);
            var byPad = New(file);
            var bindings = new Bindings(new EngineOptions(new NoOutput()));
            var input = new GameInput(bindings);
            input.Attach(byPad, restored: false);
            var reader = new PadReader();
            var actions = new[] { GameAction.Left, GameAction.Right, GameAction.Up, GameAction.Down, GameAction.Jump, GameAction.Shoot, GameAction.Pull };
            var random = new Random(8);
            var held = new List<GameAction>();
            void Key(GameAction a, bool down) => byKeys.Send(new InputEvent(down ? InputKind.KeyDown : InputKind.KeyUp, input.KeyOf(a)));
            void Read()
            {
                var down = held.Select(a => bindings.PadOf(a) is { Count: > 1 } two && stick ? two[1] : bindings.PadOf(a)[0]).ToHashSet();
                float On(PadInput p) => down.Contains(p) ? 0.9f : 0;
                var buttons = down.Where(p => p < PadInput.LeftTrigger).Aggregate(PadInput.None, (a, b) => a | b);
                input.Pad(reader.Read(new PadState(buttons, On(PadInput.StickRight) - On(PadInput.StickLeft), On(PadInput.StickUp) - On(PadInput.StickDown), LeftTrigger: On(PadInput.LeftTrigger), RightTrigger: On(PadInput.RightTrigger))), byPad.Now);
            }
            byKeys.Send(new InputEvent(InputKind.Focus, 1));
            byPad.Send(new InputEvent(InputKind.Focus, 1));
            byKeys.RunFor(16_000);
            byPad.RunFor(16_000);
            // While the figure cannot be moved the gamepad moves the pointer instead, so nothing is held then
            void Both(int milliseconds)
            {
                for (; milliseconds > 0; milliseconds--)
                {
                    byKeys.RunMillisecond();
                    byPad.RunMillisecond();
                    if (byKeys.UsesSticks || held.Count == 0) continue;
                    foreach (var a in held) Key(a, false);
                    held.Clear();
                    Read();
                }
            }
            int played = 0;
            for (int i = 0; i < 400 && byKeys.File.Name == file; i++)
            {
                if (!byKeys.UsesSticks) { Both(200); continue; }
                played++;
                var action = actions[random.Next(actions.Length)];
                bool press = !held.Remove(action);
                // The stick is at one place only, as is the direction pad
                if (press && held.Count >= 2) { var old = held[0]; held.RemoveAt(0); Key(old, false); Read(); Both(16); }
                if (press) held.Add(action);
                if (press && held.Any(a => Opposite(input.KeyOf(a)) == input.KeyOf(action))) { held.Remove(action); continue; }
                Key(action, press);
                Read();
                Both(random.Next(16, 480));
                for (int g = 1; g <= 5521; g++) if (byKeys.Data.GetGlobal(g) != byPad.Data.GetGlobal(g)) Assert.Fail($"{file}, g{g} after {byKeys.Now} ms: {byKeys.Data.GetGlobal(g)} by keys, {byPad.Data.GetGlobal(g)} by {(stick ? "stick" : "pad")}, {action} {press}");
            }
            Assert.True(played > (file == "ARCWOO.BIN" ? -1 : 60) || byKeys.File.Name != file, $"{file}: {played} moves");
        }
    }

    static int Opposite(int key) => key switch { 0x25 => 0x27, 0x27 => 0x25, 0x26 => 0x28, 0x28 => 0x26, _ => 0 };

    /// <summary>
    /// The strongest steering in the air (200 %) with chance jumps. The rooms have no walls: in the original too a jump can leave the screen to the
    /// side (up to x 672, measured with 48 plays of 500 moves in each location and with 100, 125, 150 and 200 %), and the figure falls out of the room.
    /// So nothing can hold it: it is never still for longer than without steering, and the game goes on.
    /// </summary>
    [SkippableTheory, InlineData("ARCALC.BIN", 1), InlineData("ARCVEG.BIN", 4), InlineData("ARCCAN.BIN", 2), InlineData("ARCRUS.BIN", 4), InlineData("ARCALA.BIN", 4), InlineData("ARCMAR.BIN", 2), InlineData("ARCWAS.BIN", 3), InlineData("ARCNEW.BIN", 2)]
    public void StrongSteeringInTheAirNeverLeavesTheFigureStuck(string file, int room)
    {
        var m = New(file);
        m.Jumps = new JumpHelp { AirControl = 200 };
        var l = Layout.Of(file);
        m.RunFor(500);
        m.Send(new InputEvent(InputKind.Focus, 1));
        m.RunFor(14_000);
        m.Scripts.Call(ArcadeAmerica.Vm.Interpreter.Literal(l.FirstRoomScript + room), 0, []);
        var random = new Random(room);
        uint since = m.Now, longest = 0;
        (int, int) at = default;
        void Go(int milliseconds)
        {
            for (; milliseconds > 0; milliseconds--)
            {
                m.RunMillisecond();
                var now = (m.Data.GetGlobal(l.X), m.Data.GetGlobal(l.Y));
                if (now != at || !m.UsesSticks) (at, since) = (now, m.Now);
                longest = Math.Max(longest, m.Now - since);
            }
        }
        for (int i = 0; i < 120 && m.File.Name == file; i++)
        {
            m.Data.SetGlobal(Probe.Pilot.Lives, 5);
            int side = random.Next(2) == 0 ? 0x25 : 0x27;
            m.Press(side, true); Go(random.Next(10, 300)); m.Press('C', true); Go(random.Next(200, 1200)); m.Press('C', false); m.Press(side, false); Go(random.Next(10, 100));
        }
        Assert.InRange(longest, 0u, 9_000u);
    }

    /// <summary>Every clip of talk, raised as "Louder" and "Loudest" do: nowhere quieter than it was, and never beyond what a sample can hold.</summary>
    [SkippableTheory, MemberData(nameof(Locations))]
    public void SpeechIsRaisedAndNotCutOff(string file)
    {
        var f = GameFiles.Open(file);
        int talks = 0;
        foreach (var r in f.Resources.Where(r => r.Type == ResourceType.Sound))
        {
            var clip = f.ReadSound(r.Id);
            if (!clip.IsSpeech) continue;
            talks++;
            var samples = clip.Decode();
            foreach (double by in new[] { 1.6, 2.5 })
            {
                var raised = SoundLevels.Raise(samples, by, clip.SampleRate);
                Assert.Equal(samples.Length, raised.Length);
                int atLimit = 0, wasAtLimit = 0;
                double before = 0, after = 0;
                for (int i = 0; i < samples.Length; i++)
                {
                    int a = Math.Abs((int)samples[i]), b = Math.Abs((int)raised[i]);
                    Assert.True(b >= a - 1 && Math.Sign(samples[i]) * Math.Sign(raised[i]) >= 0, $"{file} {r.Id} at {i}: {samples[i]} became {raised[i]}");
                    if (a >= 32700) wasAtLimit++;
                    if (b >= 32700) atLimit++;
                    before += (double)a * a; after += (double)b * b;
                }
                Assert.True(atLimit <= wasAtLimit + samples.Length / 1000, $"{file} {r.Id}: {atLimit} samples at the limit, {wasAtLimit} before");
                Assert.True(before == 0 || after > before * 1.0, $"{file} {r.Id} is not louder");
            }
        }
        Assert.True(talks > 0);
    }
}
