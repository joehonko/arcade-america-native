namespace ArcadeAmerica.Engine;

/// <summary>How the location's countdown runs: as in the original, at half its speed, or not at all.</summary>
public enum Countdown { Normal, Slower, Off }
/// <summary>How lives, ammunition or health are used up: as in the original, only every second loss, or never.</summary>
public enum Supply { Normal, Generous, Unlimited }

/// <summary>Easier rules than the original's (M6). Every one is off in <see cref="Original"/>; then the game is exactly the original.</summary>
public sealed record GameRules(Countdown Countdown = Countdown.Normal, Supply Lives = Supply.Normal, Supply Ammunition = Supply.Normal, Supply Health = Supply.Normal, bool VillainsOff = false)
{
    public static readonly GameRules Original = new();
}

/// <summary>
/// The easier rules work around the scripts, which stay as they are: the engine decides what is stored when a script writes one of the
/// few variables that count down (ROADMAP.md, M6). A loss is a single step down as the scripts write it: a second off the countdown
/// (timer script 1963 in ARCVEG), one life (death script 1714), one shot, or a hit's damage. Everything else they write (a new game,
/// a password, a save, a level's reward) is stored as written.
/// </summary>
public sealed partial class Machine
{
    const int Countdown = 5101, Lives = 5105, Health = 5106, Ammunition = 5108, VillainsOff = 5110;

    GameRules _rules = GameRules.Original;
    // For "every second loss": whether the next one counts, one for each variable
    readonly bool[] _skipNext = new bool[4];

    /// <summary>The rules from now on. Setting the original's rules again leaves the game exactly as the scripts make it.</summary>
    public GameRules Rules
    {
        get => _rules;
        set
        {
            if (value == _rules) return;
            bool villainsBefore = _rules.VillainsOff;
            _rules = value;
            if (value == GameRules.Original) Data.Guard(null);
            else Data.Guard(Decide, Countdown, Lives, Health, Ammunition, VillainsOff);
            // The original's leftover setting, which its menu no longer reads: the levels still do (ROADMAP.md, M6)
            if (value.VillainsOff != villainsBefore) Data.SetGlobal(VillainsOff, value.VillainsOff ? 1 : 0);
        }
    }

    /// <summary>
    /// For a machine that has taken over a saved state: the player's rules of today count. A save made with "villains off" holds the setting
    /// itself (g5110), which would otherwise stay on.
    /// </summary>
    public void FollowRules(GameRules rules)
    {
        Rules = rules;
        if (!rules.VillainsOff && Data.GetGlobal(VillainsOff) != 0) Data.SetGlobal(VillainsOff, 0);
    }

    short Decide(int address, short before, short written)
    {
        int variable = (address - Vm.DataSegment.Globals) / 2;
        switch (variable)
        {
            case Countdown: return written == before - 1 ? Lose(0, _rules.Countdown switch { Engine.Countdown.Slower => Supply.Generous, Engine.Countdown.Off => Supply.Unlimited, _ => Supply.Normal }, before, written) : written;
            case Lives: return written == before - 1 ? Lose(1, _rules.Lives, before, written) : written;
            case Ammunition: return written == before - 1 ? Lose(2, _rules.Ammunition, before, written) : written;
            // A hit, or death. When the time has run out, the scripts kill by setting the health to 0: that must still happen
            case Health: return written < before && Data.GetGlobal(Countdown) > 0 ? Lose(3, _rules.Health, before, written) : written;
            case VillainsOff: return _rules.VillainsOff ? (short)1 : written;
        }
        return written;
    }

    short Lose(int which, Supply supply, short before, short written)
    {
        switch (supply)
        {
            case Supply.Unlimited: return before;
            case Supply.Generous:
                _skipNext[which] = !_skipNext[which];
                return _skipNext[which] ? written : before;
            default: return written;
        }
    }
}

public sealed partial class Machine
{
    /// <summary>The locations by number, as the game's location select (F10) offers them: Alcatraz 1 to Woodstock 11.</summary>
    public static IReadOnlyList<string> LocationNames { get; } =
        ["Alcatraz", "Las Vegas", "Grand Canyon", "Mount Rushmore", "Oklahoma", "The Alamo", "Mardi Gras", "Miami", "Washington", "New York", "Woodstock"];

    /// <summary>
    /// Opens a location at its first room, as the developers' scripts 322 to 332 do that every file still has (g5104 = the location,
    /// no piece found, room 0, then that location's file). From the intro or the menu, or after the last life, the game is a new one
    /// first: lives, health, ammunition and the clock as the map gives them to Alcatraz, the menu's difficulty and controls kept.
    /// </summary>
    public void GoToLocation(int location)
    {
        string file = Locations.First(l => l.Location == location).File;
        bool fresh = LocationOf(File.Name) == 0 && !File.Name.Equals("ARCMAP.BIN", StringComparison.OrdinalIgnoreCase) || Data.GetGlobal(Lives) <= 0;
        if (fresh)
            foreach (var (variable, value) in NewGame)
                if (variable != 5031 && (variable is not (5109 or 5094) || Data.GetGlobal(variable) == 0)) Data.SetGlobal(variable, value);
        Data.SetGlobal(Location, location);
        Data.SetGlobal(5103, 0);
        Data.SetGlobal(5028, 0);
        Data.SetGlobal(Countdown, 600);
        if (_rules.VillainsOff) Data.SetGlobal(VillainsOff, 1);
        if (Paused) PauseAudio(false); // the Pause key had silenced it, and nothing in the new place would let it go on
        Paused = false;
        AskForFile(file);
    }
}
