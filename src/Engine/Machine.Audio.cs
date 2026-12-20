using ArcadeAmerica.Formats;
using ArcadeAmerica.Vm;

namespace ArcadeAmerica.Engine;

/// <summary>
/// Sounds and music. The length of each comes from its data, so "done" happens at the same moment in every run, with or without
/// loudspeakers.
/// </summary>
public sealed partial class Machine
{
    /// <summary>The original knows 32 steps of loudness.</summary>
    const int LoudestStep = 31;

    sealed class Playing(int id, double length, int repeats, ushort doneScript)
    {
        public bool Mixes { get; init; }
        public int Priority { get; init; }
        public int Id => id;
        public int Repeats { get; } = repeats;
        public ushort DoneScript { get; set; } = doneScript;
        /// <summary>When it ends, in milliseconds of the machine's clock. Never, when it repeats for ever.</summary>
        public double End = double.PositiveInfinity;
        public double Length => Repeats < 0 ? double.PositiveInfinity : length * (Repeats + 1.0);
        /// <summary>How long it plays once, when it began, and how long its end fades: needed to go on in the middle after loading a saved state.</summary>
        public double Once => length;
        public double Began;
        public int FadeOut { get; init; }
    }

    // In the order they were started: sounds that end together run their scripts in this order
    readonly OrderedDictionary<int, Playing> _playing = [];
    readonly Dictionary<int, SoundClip> _clips = [];
    Playing? _music;
    uint? _audioPausedAt;
    bool _muted;
    int _soundVolume = LoudestStep, _musicVolume = LoudestStep;

    void RegisterAudio()
    {
        Scripts.Register(0x08, PlaySound);
        Scripts.Register(0x09, _ => true); // opening and closing the sound card: there is nothing to share any more
        Scripts.Register(0x0E, _ => true); // the same for the music device
        Scripts.Register(0x0F, op => { if (op.U16(2) == 0) StopAllSounds(); else EndSound(Scripts.ResourceId(op.U16(2))); return true; });
        Scripts.Register(0x35, op => { _muted = (sbyte)op.Byte(2) < 0 ? !_muted : op.Byte(2) != 0; SendVolumes(); return true; });
        Scripts.Register(0x50, PlayMusic);
        Scripts.Register(0x51, op => { if (op.U16(2) == 0 || _music?.Id == Scripts.ResourceId(op.U16(2))) StopMusic(); return true; });
        Scripts.Register(0x5D, ChangeVolume);
        Scripts.RegisterBuiltIn(112, a => { PauseAudio(a[0] != 0); return null; });
    }

    bool PlaySound(Op op) // 909A: the options start at +4
    {
        int id = Scripts.ResourceId(op.U16(2));
        if (!_clips.TryGetValue(id, out var clip))
        {
            WhileLoading(id, ResourceType.Sound);
            _clips[id] = clip = File.ReadSound(id);
        }
        // ARCADA02 3A42: a mixed clip of priority 0 is always let through
        if ((!clip.Mixes || clip.Priority != 0) && _playing.Values.Any(p => p.Priority > clip.Priority)) return true;
        ushort script = op.Byte(7) != 0 && op.U16(0x1A) != 0 ? Interpreter.Literal(Scripts.Value(op.U16(0x1A))) : (ushort)0;
        if (op.Byte(6) != 0) Scripts.ReportUnknown("sound with a volume of its own");
        for (int i = 0xA; i < 0x1A; i += 2)
            if (i is not (0xE or 0x10) && op.U16(i) != 0) { Scripts.ReportUnknown($"sound option at +{i:X}"); break; } // fade in, delay: no file uses them
        int fadeOut = op.U16(0xE) | op.U16(0x10) << 16; // 3822: the volume goes down evenly over the last milliseconds
        var sound = new Playing(id, clip.Milliseconds, op.I16(4), script == Interpreter.Literal(0) ? (ushort)0 : script) { Mixes = clip.Mixes, Priority = clip.Priority, FadeOut = fadeOut };
        if (!clip.Mixes) // 3BD6: their done scripts do not run
            foreach (var other in _playing.Values.Where(p => !p.Mixes && p.Id != id).ToList()) EndSound(other.Id);
        sound.Began = _audioPausedAt ?? Now;
        sound.End = sound.Began + sound.Length;
        _playing[id] = sound;
        _settings.Audio.PlaySound(id, clip, sound.Repeats, fadeOut);
        return true;
    }

    void EndSound(int id) { if (_playing.Remove(id)) _settings.Audio.StopSound(id); }

    void StopAllSounds() { foreach (int id in _playing.Keys.ToList()) EndSound(id); _clips.Clear(); }

    bool PlayMusic(Op op) // 9D3E: the options start at +4
    {
        int id = Scripts.ResourceId(op.U16(2));
        StopMusic();
        var track = File.ReadMusic(id);
        ushort script = op.Byte(6) != 0 && op.U16(8) != 0 ? Interpreter.Literal(Scripts.Value(op.U16(8))) : (ushort)0;
        _music = new Playing(id, track.Milliseconds, op.I16(4), script);
        _music.Began = _audioPausedAt ?? Now;
        _music.End = _music.Began + _music.Length;
        _settings.Audio.PlayMusic(track, _music.Repeats);
        return true;
    }

    void StopMusic()
    {
        if (_music == null) return;
        _music = null;
        _settings.Audio.StopMusic();
    }

    /// <summary>What has played to its end runs its script. Stopped sounds do not.</summary>
    void EndSounds()
    {
        if (_audioPausedAt != null) return;
        if (_playing.Count > 0)
            foreach (var sound in _playing.Values.Where(s => s.End <= Now).ToList())
            {
                _playing.Remove(sound.Id);
                if (sound.DoneScript != 0) Scripts.Posted.Add(sound.DoneScript, Interpreter.Literal(sound.Id), 0);
            }
        if (_music is not { } music || music.End > Now) return;
        _music = null;
        if (music.DoneScript != 0) Scripts.Posted.Add(music.DoneScript, Interpreter.Literal(music.Id), 0);
    }

    void PauseAudio(bool on)
    {
        if (on == _audioPausedAt.HasValue) return;
        if (!on)
        {
            double wait = Now - _audioPausedAt!.Value;
            foreach (var sound in _playing.Values.Append(_music)) if (sound != null) (sound.Began, sound.End) = (sound.Began + wait, sound.End + wait);
        }
        _audioPausedAt = on ? Now : null;
        _settings.Audio.Pause(on);
    }

    bool ChangeVolume(Op op) // A4DA; group 3 is a third device that the game never opens
    {
        int group = op.Byte(3);
        int Step(int v) => Math.Clamp(v + (op.Byte(2) != 0 ? 1 : -1), 0, LoudestStep);
        if (group is 0 or 1) _soundVolume = Step(_soundVolume);
        if (group is 0 or 2) _musicVolume = Step(_musicVolume);
        SendVolumes();
        return true;
    }

    void SendVolumes()
    {
        int Loudness(int step) => _muted ? 0 : step * 0xFFFF / LoudestStep;
        _settings.Audio.SetVolume(Loudness(_soundVolume), Loudness(_musicVolume));
    }
}
