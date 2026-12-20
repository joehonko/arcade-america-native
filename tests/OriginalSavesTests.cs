using ArcadeAmerica.Engine;
using ArcadeAmerica.Platform;
using ArcadeAmerica.Shell;
using ArcadeAmerica.Vm;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>The original's own saved games (20 places in its settings) and passwords. Its scripts do all of it; these tests prove they can.</summary>
public sealed class OriginalSavesTests : IDisposable
{
    const int WritePassword = 376, ReadPassword = 377, LoadSlot = 528, SaveSlot = 529;
    const int Difficulty = 5031, Seconds = 5093, Minutes = 5092, Hours = 5091, Gold = 5100, Location = 5104, Ammo = 5108, Lives = 5105;
    static readonly int[] Kept = [Difficulty, Seconds, Minutes, Hours, Gold, Location];

    readonly string _folder = Directory.CreateTempSubdirectory("aa-original").FullName;
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    static Machine New(string file, ISettings settings)
    {
        var silent = new NoOutput();
        var m = new Machine(new MachineSettings(GameFiles.Open, silent, silent, settings) { CanPlay = n => n is "ARCALC.BIN" or "ARCMAP.BIN" or "ARCSETUP.BIN" });
        m.Start(file);
        m.RunFor(3000);
        return m;
    }

    static void Set(Machine m, params (int, short)[] values) { foreach (var (n, v) in values) m.Data.SetGlobal(n, v); }
    static int[] Get(Machine m, params int[] numbers) => [.. numbers.Select(n => (int)m.Data.GetGlobal(n))];

    [SkippableTheory]
    [InlineData(0, 5, 2, 1234, 1, 1)]
    [InlineData(1, 59, 59, 9999, 3, 2)]
    [InlineData(2, 0, 10, 0, 100, 7)]
    public void APasswordGivesBackWhatItWasMadeFrom(short difficulty, short seconds, short minutes, short hours, short gold, short location)
    {
        var m = New("ARCSETUP.BIN", new NoOutput());
        Set(m, (Difficulty, difficulty), (Seconds, seconds), (Minutes, minutes), (Hours, hours), (Gold, gold), (Location, location));
        m.Scripts.Call(Interpreter.Literal(WritePassword), 0, []);
        Assert.All(Enumerable.Range(140, 10), n => Assert.Contains((char)m.Data.GetGlobal(n), "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789"));
        Set(m, [.. Kept.Select(n => (n, (short)0))]);
        m.Scripts.Call(Interpreter.Literal(ReadPassword), 0, [Interpreter.Literal(location)]);
        Assert.Equal([difficulty, seconds, minutes, hours, gold, location], Get(m, Kept));
    }

    /// <summary>Saved by the level's scripts, kept in the settings file, chosen in the menu's list by keys and by gamepad: the map begins with the same game.</summary>
    [SkippableTheory, InlineData(false), InlineData(true)]
    public void ASaveOfTheOriginalsOwnIsRestoredFromTheMenu(bool gamepad)
    {
        GameFiles.Open("ARCALC.BIN");
        string file = Path.Combine(_folder, "settings.ini");
        var level = New("ARCALC.BIN", new SettingsFile(file));
        (int, short)[] values = [(Difficulty, 2), (Seconds, 34), (Minutes, 12), (Hours, 27), (Gold, 5), (Location, 1), (Ammo, 77), (Lives, 8)];
        Set(level, values);
        level.Scripts.Call(Interpreter.Literal(SaveSlot), 0, [Interpreter.Literal(1)]);
        var saved = new SettingsFile(file);
        Assert.Equal(19, TextFormat.Unescape(saved.Read("Arcade America", "SaveGame1Info")!).Length);
        saved.Write("Arcade America", "SaveGame1Name", "TEST");

        var menu = New("ARCSETUP.BIN", new SettingsFile(file));
        var input = new GameInput(new Bindings(new EngineOptions(new NoOutput())));
        input.Attach(menu, restored: false);
        menu.RunFor(5000);
        void Press(int key, PadInput pad)
        {
            if (gamepad && pad != 0) input.Pad(pad, menu.Now); else input.Key(key, true);
            menu.RunFor(80);
            if (gamepad && pad != 0) input.Pad(0, menu.Now); else input.Key(key, false);
        }
        Press('R', 0);
        menu.RunFor(5000);
        Press(0x28, PadInput.DPadDown); // to the second place and back
        menu.RunFor(500);
        Press(0x26, PadInput.DPadUp);
        menu.RunFor(500);
        Press(0x0D, PadInput.A);
        for (int i = 0; i < 20_000 && menu.File.Name != "ARCMAP.BIN"; i++) menu.RunMillisecond();
        Assert.Equal("ARCMAP.BIN", menu.File.Name);
        // The map counts the location on to the next one.
        Assert.Equal([.. values.Select(v => v.Item1 == Location ? v.Item2 + 1 : v.Item2)], Get(menu, [.. values.Select(v => v.Item1)]));
    }
}

public class OriginalSavesImportTests
{
    const string Section = "Arcade America", Good = "%E/Xa(#%0$'+#######";

    [Fact]
    public void SavesOfTheOriginalAreCopiedToFreePlacesOnlyAndOnce()
    {
        var original = new NoOutput();
        void Put(NoOutput to, int place, string name, string info) { ((ISettings)to).Write(Section, $"SaveGame{place}Name", name); ((ISettings)to).Write(Section, $"SaveGame{place}Info", info); }
        Put(original, 1, "Empty Game Slot", "$##,####7#'(#######");
        Put(original, 2, "ANN", Good);
        Put(original, 3, "BROKEN", "%E/");
        Put(original, 20, "BEN", Good);
        var before = original.Settings.ToDictionary();
        var ours = new NoOutput();
        Put(ours, 1, "MINE", Good);
        Assert.StartsWith("2 copied", OriginalSaves.Import([original], ours));
        Assert.Equal(["MINE", "ANN", "BEN"], Enumerable.Range(1, 3).Select(i => ((ISettings)ours).Read(Section, $"SaveGame{i}Name")));
        Assert.Contains("before", OriginalSaves.Import([original], ours));
        Assert.Equal(before, original.Settings);
        for (int i = 4; i <= 20; i++) Put(ours, i, $"M{i}", Good);
        Put(original, 5, "EVE", Good);
        Assert.Contains("no room for 1", OriginalSaves.Import([original], ours));
        Assert.Contains("No settings file", OriginalSaves.Import([], ours));
        Assert.Contains("has no saved games", OriginalSaves.Import([new NoOutput()], new NoOutput()));
    }
}
