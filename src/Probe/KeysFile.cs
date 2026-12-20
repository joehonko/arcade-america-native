using ArcadeAmerica.Engine;

namespace ArcadeAmerica.Probe;

/// <summary>Keys written down with their times, so that a way through the game can be played again exactly.</summary>
static class KeysFile
{
    /// <summary>Presses keys at the written times: "set variable value", then "time key 1|0". "file NAME" and lines with # are for the reader.</summary>
    public static void Replay(Machine m, IEnumerable<string> lines)
    {
        foreach (string line in lines)
        {
            if (line.StartsWith('#') || line.StartsWith("file ")) continue;
            var a = line.Split(' ');
            if (a[0] == "set") { m.Data.SetGlobal(int.Parse(a[1]), short.Parse(a[2])); continue; }
            for (uint at = uint.Parse(a[0]); m.Now < at;) m.RunMillisecond();
            m.Send(new InputEvent(a[2] == "1" ? InputKind.KeyDown : InputKind.KeyUp, int.Parse(a[1])));
        }
    }
}
