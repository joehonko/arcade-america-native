using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using ArcadeAmerica.Platform;
using ArcadeAmerica.Shell;

namespace ArcadeAmerica.Play;

/// <summary>Passes the machine's orders on to Windows' sound output and synthesizer.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
sealed class Sounds(WaveMixer clips, MidiMusic music) : IAudioOutput
{
    readonly object _lock = new();
    bool _pausedByGame, _held;
    SoundLevels _levels = SoundLevels.Original;
    int _musicVolume = 0xFFFF;
    double _behindSpeech = 1;

    /// <summary>The engine's own options. Anything but "Original" is an addition of ours.</summary>
    public void Follow(EngineOptions options) { Use(options); options.Changed += () => Use(options); }

    void Use(EngineOptions options)
    {
        var (speech, behind) = options.Speech switch { Speech.Louder => (1.6, 0.6), Speech.Loudest => (2.5, 0.35), _ => (1.0, 1.0) };
        lock (_lock) { _levels = new SoundLevels(speech, behind, options.EffectsVolume / 100.0, options.MusicVolume / 100.0); ApplyMusic(); }
        clips.SetLevels(_levels);
        clips.MusicBehindSpeech ??= left => { lock (_lock) { _behindSpeech = left; ApplyMusic(); } };
    }

    /// <summary>A synthesizer's volume counts twice (General MIDI: half of it is a quarter of the loudness), hence the root.</summary>
    void ApplyMusic() => music.SetVolume((int)(_musicVolume * Math.Sqrt(_levels.Music * _behindSpeech)));

    public void PlaySound(int id, SoundClip clip, int repeats, int fadeOut, double from = 0) => clips.Play(id, clip, repeats, fadeOut, from);
    public void StopSound(int id) => clips.Stop(id);
    public void PlayMusic(MusicTrack track, int repeats, double from = 0) => music.Play(track, repeats, from);
    public void StopMusic() => music.Stop();
    public void Pause(bool on) { lock (_lock) { _pausedByGame = on; Apply(); } }
    /// <summary>The engine's menu is open: silence, whatever the game says about its own pause.</summary>
    public void Hold(bool on) { lock (_lock) { _held = on; Apply(); } }
    void Apply() { clips.Pause(_pausedByGame || _held); music.Pause(_pausedByGame || _held); }
    public void SetVolume(int sound, int musicVolume) { clips.SetVolume(sound); lock (_lock) { _musicVolume = musicVolume; ApplyMusic(); } }
}
