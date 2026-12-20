using ArcadeAmerica.Engine;
using ArcadeAmerica.Probe;
using ArcadeAmerica.Vm;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>Every location of the game after Alcatraz, which has its own tests in LevelTests.</summary>
public class LocationTests
{
    const int Difficulty = 5031;

    /// <summary>Location files and how many rooms the developers' shortcuts open; the second files have only their one room.</summary>
    static readonly (string File, int Rooms)[] Locations =
        [("ARCVEG", 9), ("ARCCAN", 5), ("ARCRUS", 6), ("ARCOKL", 9), ("ARCOKL1", 1), ("ARCALA", 6), ("ARCMAR", 5), ("ARCMIA", 9), ("ARCMIA1", 1), ("ARCWAS", 7), ("ARCNEW", 4), ("ARCNEW1", 1)];

    public static TheoryData<string, int> Rooms
    {
        get
        {
            var all = new TheoryData<string, int>();
            foreach (var (file, rooms) in Locations) for (int room = 0; room < rooms; room++) all.Add(file, room);
            return all;
        }
    }

    /// <summary>Random keys in every room on all three difficulties. An unknown operation or a wrong script stops the test.</summary>
    [SkippableTheory, MemberData(nameof(Rooms))]
    public void RandomPlayInARoomMeetsNothingUnknown(string name, int room)
    {
        string file = name + ".BIN";
        int[] often = [37, 38, 39, 40, 90, 67, 16, 88], seldom = [27, 13, 112, 113, 0x13, ' ', 'Y', 'N', 'O'];
        var layout = Layout.Of(file);
        for (int difficulty = 0; difficulty < 3; difficulty++)
        {
            var random = new Random(100 * name.Sum(c => c) + 10 * room + difficulty);
            var output = new NoOutput();
            var places = new HashSet<(int, int)>();
            Machine? m = null;
            int starts = 0;
            for (int i = 0; i < 150; i++)
            {
                if (m == null)
                {
                    m = new Machine(new MachineSettings(GameFiles.Open, output, output, output) { Seed = (uint)random.Next(), CanPlay = n => n.Equals(file, StringComparison.OrdinalIgnoreCase) }) { NotPlayable = _ => m = null };
                    m.Start(file); starts++;
                    m.Data.SetGlobal(Difficulty, (short)difficulty);
                    for (int wait = 0; wait < 60_000 && m is { } starting && !Explorer.Controls(starting); wait++) m.RunMillisecond();
                    m?.RunFor(3000);
                    if (m != null && room > 0) { m.Scripts.Call(Interpreter.Literal(layout.FirstRoomScript + room), 0, []); m.RunFor(4000); }
                    if (m == null) continue;
                }
                var now = m;
                places.Add(m.PlaceOf(m.Data.GetGlobal(layout.SpriteOfFigure)));
                if (i % 10 == 0) m.Data.SetGlobal(Pilot.Lives, 5);
                m.Data.SetGlobal(Pilot.Health, 4);
                var keys = random.Next(40) == 0 ? seldom : often;
                int key = keys[random.Next(keys.Length)], second = often[random.Next(often.Length)];
                if (layout.FromAbove) { int way = 37 + random.Next(4); Key(now, way, true, (uint)random.Next(100, 1500)); Key(now, way, false, 10); }
                Key(now, key, true, (uint)random.Next(10, 200));
                Key(now, second, true, (uint)random.Next(20, 700));
                Key(now, key, false, (uint)random.Next(10, 100));
                Key(now, second, false, (uint)random.Next(10, 100));
                if (now.Paused || i % 20 == 0) foreach (int leave in new[] { now.Paused ? 0x13 : 0, 'N', 13 }) Key(now, leave, true, 100);
                if (i % 10 == 0) ReferenceComposer.Compose(now.View());
                if (now.HasEnded) m = null;
            }
            Assert.True(places.Count > (layout.FromAbove ? 1 : 2) || name == "ARCVEG" && room == 8, $"the player hardly moved: {places.Count} places, {starts} starts, difficulty {difficulty}"); // room 8 is only the finale of Las Vegas
        }
    }

    static void Key(Machine m, int key, bool down, uint wait) { if (key != 0) m.Send(new InputEvent(down ? InputKind.KeyDown : InputKind.KeyUp, key)); m.RunFor(wait); }
}
