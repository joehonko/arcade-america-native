using System.Globalization;
using ArcadeAmerica.Engine;

namespace ArcadeAmerica.Shell;

/// <summary>Fit: as large as the window allows. Whole: only whole multiples of 800 x 600, so that every pixel is equally large.</summary>
public enum Scaling { Fit, Whole }
/// <summary>Automatic: smooth only where the size is not a whole multiple. Sharp keeps the edges of pixels at any size.</summary>
public enum Smoothing { Automatic, Smooth, Sharp }
public enum TextFont { Original, Plain }
/// <summary>Louder and Loudest raise speech and lower everything else while somebody speaks.</summary>
public enum Speech { Original, Louder, Loudest }

/// <summary>
/// The engine's own options. They are kept in a section of their own in the settings file, next to the sections of the original, which
/// the game's scripts read and write. A value that is missing or makes no sense is the default, so that older settings stay valid.
/// </summary>
public sealed class EngineOptions(ISettings saved)
{
    public const string Section = "Engine";
    public static readonly int[] TextSizes = [100, 115, 130, 150];
    public const int VolumeStep = 10;
    public const int LeastDeadZone = 5, MostDeadZone = 60, DeadZoneStep = 5, UsualDeadZone = 25;

    /// <summary>Goes up with every change, so that a picture is drawn anew.</summary>
    public int Version { get; private set; }
    /// <summary>A value has changed.</summary>
    public event Action? Changed;

    public bool FullScreen { get => Flag("FullScreen"); set => Set("FullScreen", value ? "1" : "0"); }
    public Scaling Scaling { get => Choice<Scaling>("Scaling"); set => Set("Scaling", value.ToString()); }
    public Smoothing Smoothing { get => Choice<Smoothing>("Smoothing"); set => Set("Smoothing", value.ToString()); }
    /// <summary>Pictures of twice the size, made from the player's own files on this computer, see HdArt.</summary>
    public bool HdArt { get => Flag("HdArt"); set => Set("HdArt", value ? "1" : "0"); }
    /// <summary>The outlines of HD figures without the original's stair steps, see SoftEdges (M8).</summary>
    public bool SoftHdEdges { get => Flag("SoftHdEdges"); set => Set("SoftHdEdges", value ? "1" : "0"); }
    /// <summary>Figures glide between the places where the scripts put them.</summary>
    public bool SmoothMovement { get => Flag("SmoothMovement"); set => Set("SmoothMovement", value ? "1" : "0"); }
    /// <summary>Where the HD pictures are, and waifu2x (the program or its folder). Null: the usual places. Only changed in the file itself.</summary>
    public string? HdFolder => Read("HdFolder") is { } named && !string.IsNullOrWhiteSpace(named) && !named.Contains('\0') ? named : null; // blank or damaged: none
    public string? Waifu2x => Read("Waifu2x");
    /// <summary>In percent of the original's size.</summary>
    public int TextSize { get => Number("TextSize", 100, TextSizes[0], TextSizes[^1]); set => Set("TextSize", value); }
    public bool TextOutline { get => Flag("TextOutline"); set => Set("TextOutline", value ? "1" : "0"); }
    public TextFont TextFont { get => Choice<TextFont>("TextFont"); set => Set("TextFont", value.ToString()); }
    /// <summary>What the mouse points at in a menu changes its colour. An addition: the original does not do this.</summary>
    public bool HoverColour { get => Flag("HoverColour"); set => Set("HoverColour", value ? "1" : "0"); }
    /// <summary>An addition: in the original some of the talk is hard to hear over the effects and the music.</summary>
    public Speech Speech { get => Choice<Speech>("Speech"); set => Set("Speech", value.ToString()); }
    /// <summary>In percent of the original's loudness.</summary>
    public int EffectsVolume { get => Number("EffectsVolume", 100, 0, 100); set => Set("EffectsVolume", value); }
    public int MusicVolume { get => Number("MusicVolume", 100, 0, 100); set => Set("MusicVolume", value); }
    /// <summary>In percent of the stick's way.</summary>
    public int DeadZone { get => Number("DeadZone", UsualDeadZone, LeastDeadZone, MostDeadZone); set => Set("DeadZone", value); }

    // ---- Relaxed rules (M6): each one off by default, and then the game is the original ----
    public Countdown Countdown { get => Choice<Countdown>("Countdown"); set => Set("Countdown", value.ToString()); }
    public Supply Lives { get => Choice<Supply>("Lives"); set => Set("Lives", value.ToString()); }
    public Supply Ammunition { get => Choice<Supply>("Ammunition"); set => Set("Ammunition", value.ToString()); }
    public Supply Health { get => Choice<Supply>("Health"); set => Set("Health", value.ToString()); }
    /// <summary>The original's own leftover setting "VillainsOff", which its menu no longer reads.</summary>
    public bool VillainsOff { get => Flag("VillainsOff"); set => Set("VillainsOff", value ? "1" : "0"); }

    /// <summary>The rules for the game's machine, made anew only after a change.</summary>
    public GameRules Rules
    {
        get
        {
            if (_rulesOf != Version) (_rules, _rulesOf) = (new GameRules(Countdown, Lives, Ammunition, Health, VillainsOff), Version);
            return _rules == GameRules.Original ? GameRules.Original : _rules;
        }
    }
    GameRules _rules = GameRules.Original;
    int _rulesOf = -1;

    /// <summary>Gentler jumping (M6): a jump pressed a little too early, or a little after walking off an edge, still counts.</summary>
    public bool JumpBuffer { get => Flag("JumpBuffer"); set => Set("JumpBuffer", value ? "1" : "0"); }
    public bool JumpGrace { get => Flag("JumpGrace"); set => Set("JumpGrace", value ? "1" : "0"); }
    public static readonly int[] AirControls = [100, 125, 150, 200];
    /// <summary>In percent of the original's sideways steps in the air.</summary>
    public int AirControl { get => Number("AirControl", 100, 100, AirControls[^1]); set => Set("AirControl", value); }

    /// <summary>Accessibility (M6): colours for colour blindness, and no sudden flashes of the whole picture (ScreenFilters).</summary>
    public ColourFilter ColourFilter { get => Choice<ColourFilter>("ColourFilter"); set => Set("ColourFilter", value.ToString()); }
    public bool ReducedFlashing { get => Flag("ReducedFlashing"); set => Set("ReducedFlashing", value ? "1" : "0"); }

    /// <summary>Tips (M6): the tip key and menu, "show me" marks and pauses, quiet nudges after two minutes without progress.</summary>
    public bool Tips { get => Flag("Tips"); set => Set("Tips", value ? "1" : "0"); }
    public bool ShowMe { get => Flag("ShowMe"); set => Set("ShowMe", value ? "1" : "0"); }
    /// <summary>Captions (M6): who speaks, and the words from the player's own captions file; Whisper: where whisper.cpp is, if not found by itself.</summary>
    public bool Captions { get => Flag("Captions"); set => Set("Captions", value ? "1" : "0"); }
    public string? Whisper => Read("Whisper");
    public bool QuietNudges { get => Flag("QuietNudges"); set => Set("QuietNudges", value ? "1" : "0"); }

    public static readonly int[] GameSpeeds = [50, 60, 70, 80, 90, 100];
    /// <summary>In percent of the original's speed.</summary>
    public int GameSpeed { get => Number("GameSpeed", 100, GameSpeeds[0], 100); set => Set("GameSpeed", value); }
    /// <summary>The actions that may be switched from holding to pressing once to hold and once more to let go.</summary>
    public static readonly GameAction[] Toggleable = [GameAction.Shoot, GameAction.Jump, GameAction.Pull];
    /// <summary>Pressed once, the action is held until it is pressed again.</summary>
    public bool IsToggle(GameAction action) => Flag("Toggle." + action);
    public void SetToggle(GameAction action, bool on) => Set("Toggle." + action, on ? "1" : "0");

    public bool ChangesPictures => TextSize != 100 || TextOutline || TextFont != TextFont.Original || HoverColour;

    /// <summary>A list of names, or null when the player has not chosen any.</summary>
    internal string? Read(string key) => saved.Read(Section, key) is { Length: > 0 } s ? s : null;

    /// <summary>For the menu and for checks: changes a line of the section.</summary>
    public void Set(string key, string value)
    {
        Version++;
        saved.Write(Section, key, value);
        Changed?.Invoke();
    }

    void Set(string key, int value) => Set(key, value.ToString(CultureInfo.InvariantCulture));
    bool Flag(string key) => Read(key) == "1";
    T Choice<T>(string key) where T : struct, Enum => Enum.TryParse(Read(key), ignoreCase: true, out T v) && Enum.IsDefined(v) ? v : default;
    int Number(string key, int usual, int least, int most) =>
        int.TryParse(Read(key), NumberStyles.None, CultureInfo.InvariantCulture, out int v) && v >= least && v <= most ? v : usual;
}
