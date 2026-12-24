using ArcadeAmerica.Engine;

namespace ArcadeAmerica.Probe;

/// <summary>Keys written down with their times, so that a way through the game can be played again exactly.</summary>
static class KeysFile
{
    /// <summary>The first line "early": the run begins and fades as the original does next to the engine (Lockstep), so that it can be compared with it.</summary>
    public static void Early(Machine m)
    {
        (m.FadesWithoutPalette, m.IsAsleep) = (true, true);
        m.RunMillisecond();
        m.Send(new InputEvent(InputKind.Focus, 1));
    }

    /// <summary>The lines "with Section/Name=value": what stood in the game's settings when the run was found, such as its difficulty.</summary>
    public static IEnumerable<(string Section, string Name, string Value)> Settings(IEnumerable<string> lines) =>
        from line in lines where line.StartsWith("with ") let slash = line.IndexOf('/') let middle = line.IndexOf('=') select (line[5..slash], line[(slash + 1)..middle], line[(middle + 1)..]);

    /// <summary>Presses keys at the written times: "set variable value", then "time key 1|0". "file NAME", "with" and lines with # are for the reader.</summary>
    public static void Replay(Machine m, IEnumerable<string> lines)
    {
        foreach (string line in lines)
        {
            if (line.StartsWith('#') || line.StartsWith("file ") || line.StartsWith("with ")) continue;
            var a = line.Split(' ');
            if (a[0] == "early") { Early(m); continue; }
            if (a[0] == "set") { m.Data.SetGlobal(int.Parse(a[1]), short.Parse(a[2])); continue; }
            for (uint at = uint.Parse(a[0]); m.Now < at;) m.RunMillisecond();
            m.Press(int.Parse(a[1]), a[2] == "1");
        }
    }
}
