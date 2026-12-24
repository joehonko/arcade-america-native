using ArcadeAmerica.Formats;
using ArcadeAmerica.Vm;

namespace ArcadeAmerica.Engine;

/// <summary>
/// Saving and restoring everything the running game consists of, so that it goes on exactly as if nothing had happened. The state can be
/// taken between two rounds of the main loop only. While a fade holds the scripts there is no such moment; a fade is over in 1.4 seconds.
/// </summary>
public sealed partial class Machine
{
    /// <summary>Goes up with every change of what is saved or of its order.</summary>
    public const int StateVersion = 1;

    /// <summary>True when the state can be saved: no script is in the middle of something.</summary>
    public bool CanSave => !_fading && !HasEnded && Scripts.Running.Count == 0 && Layer is { IsRunning: false, InScript: false } && _file != null;

    /// <summary>The files of the game that the state depends on: the open one, and those left whose variables and texts are kept.</summary>
    public IReadOnlyList<string> FilesInUse => [.. _savedStrings.Keys.Append(File.Name).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];

    public void SaveState(Stream stream)
    {
        if (!CanSave) throw new InvalidOperationException("the game cannot be saved at this moment");
        Sync(StateArchive.Writer(stream));
    }

    /// <summary>
    /// Takes over a saved state. Only for a new machine that was not started. Nothing is heard before <see cref="ResumeAudio"/>, so that a
    /// state that turns out to be unusable does no harm.
    /// </summary>
    public void RestoreState(Stream stream)
    {
        if (_file != null) throw new InvalidOperationException("the machine has been started already");
        Sync(StateArchive.Reader(stream));
    }

    /// <summary>Another machine takes over the loudspeakers.</summary>
    public void StopAudio() { StopMusic(); StopAllSounds(); }

    /// <summary>Starts the sounds and the music of a restored state where they were.</summary>
    public void ResumeAudio()
    {
        double now = _audioPausedAt ?? Now;
        SendVolumes();
        foreach (var sound in _playing.Values) _settings.Audio.PlaySound(sound.Id, File.ReadSound(sound.Id), sound.Repeats, sound.FadeOut, now - sound.Began);
        if (_music != null) _settings.Audio.PlayMusic(File.ReadMusic(_music.Id), _music.Repeats, now - _music.Began);
        _settings.Audio.Pause(_audioPausedAt != null);
    }

    GameFile? _file => Scripts.HasFile ? Scripts.File : null;

    void Sync(StateArchive a)
    {
        a.Mark("files");
        string name = a.Sync(a.IsReading ? "" : File.Name);
        if (a.IsReading) Scripts.Open(_settings.OpenFile(name));
        SyncOptional(a, ref _previousFile);
        SyncOptional(a, ref _nextFile);
        a.Sync(ref _runOnce);
        SyncByName(a, _savedVariables, v => { a.Sync(ref v); return v; }, _ => []);
        SyncByName(a, _savedStrings, s => { s.Sync(a); return s; }, n => new StringStore(_settings.OpenFile(n)));
        if (a.IsReading) _strings = _savedStrings[name];
        Now = a.Sync(Now);
        Paused = a.Sync(Paused);
        Scripts.Sync(a);
        SyncInput(a);
        SyncSticks(a);
        SyncScreen(a);
        SyncAudio(a);
        a.Mark("end");
        Scripts.SyncRemains(a);
        SyncPictures(a);
        if (a.GoesOn) foreach (string file in _savedStrings.Keys.Order(StringComparer.OrdinalIgnoreCase).ToList()) _savedStrings[file].SyncRemains(a);
        SyncVolumesBefore(a);
        // The easier rules "every second loss": whether the next one counts. Without it each loading would give one loss for nothing
        if (a.GoesOn) for (int i = 0; i < _skipNext.Length; i++) a.Sync(ref _skipNext[i]);
    }

    static void SyncOptional(StateArchive a, ref string? text)
    {
        bool has = a.Sync(text != null);
        text = has ? a.Sync(text ?? "") : null;
    }

    static void SyncByName<T>(StateArchive a, Dictionary<string, T> all, Func<T, T> value, Func<string, T> empty)
    {
        var list = all.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Select(p => (p.Key, p.Value)).ToList();
        a.SyncList(list, e => { string key = a.Sync(e.Key ?? ""); return (key, value(a.IsReading ? empty(key) : e.Value)); }, () => default);
        if (a.IsReading) foreach (var (key, v) in list) all[key] = v;
    }

    // Sorted where the order has no meaning, so that equal states are equal bytes
    static void SyncNumbers(StateArchive a, ICollection<int> numbers)
    {
        var sorted = numbers.Order().ToList();
        a.SyncList(sorted, n => a.Sync(n), () => 0);
        if (a.IsReading) foreach (int n in sorted) numbers.Add(n);
    }

    static void SyncNumbers(StateArchive a, int[] numbers) { for (int i = 0; i < numbers.Length; i++) a.Sync(ref numbers[i]); }

    static void SyncByNumber<T>(StateArchive a, IDictionary<int, T> all, Func<T, T> value, Func<T> empty)
    {
        var list = all.OrderBy(p => p.Key).Select(p => (p.Key, p.Value)).ToList();
        a.SyncList(list, e => (Key: a.Sync(e.Key), Value: value(e.Value)), () => (Key: 0, Value: empty()));
        if (a.IsReading) foreach (var (key, v) in list) all[key] = v;
    }

    void SyncInput(StateArchive a)
    {
        a.Mark("input");
        var waiting = _input.ToList();
        a.SyncList(waiting, e => new InputEvent((InputKind)a.Sync((int)e.Kind), a.Sync(e.Code), a.Sync(e.X), a.Sync(e.Y), a.Sync(e.Shift), a.Sync(e.Control)), () => default);
        if (a.IsReading) foreach (var e in waiting) _input.Enqueue(e);
        SyncByNumber(a, _keys, k => { a.Sync(ref k.Normal); a.Sync(ref k.Shift); a.Sync(ref k.Control); a.Sync(ref k.Released); a.Sync(ref k.Disabled); return k; }, () => new KeyScripts());
        a.SyncList(_clickRectangles, r => new ClickRectangle(r.Box.Sync(a)) { Script = a.Sync(r.Script), Disabled = a.Sync(r.Disabled) }, () => new ClickRectangle(default));
        a.SyncList(_hotspots, h => new Hotspot(h.Box.Sync(a), a.Sync(h.Enter), a.Sync(h.Leave)), () => new Hotspot(default, 0, 0));
        a.Sync(ref _hotspot);
        a.Sync(ref _keyFilter); a.Sync(ref _mouseScript); a.Sync(ref _pauseScript); a.Sync(ref _activationScript); a.Sync(ref _focusScript);
        a.Sync(ref _cursor);
        a.SyncList(_pairs, p => new Pair(a.Sync(p.A), a.Sync(p.B))
        {
            Script = a.Sync(p.Script), Argument1 = a.Sync(p.Argument1), Argument2 = a.Sync(p.Argument2),
            Keep = a.Sync(p.Keep), AEvenHidden = a.Sync(p.AEvenHidden), BEvenHidden = a.Sync(p.BEvenHidden), SameDepthOnly = a.Sync(p.SameDepthOnly),
        }, () => new Pair(0, 0));
    }

    void SyncSticks(StateArchive a)
    {
        a.Mark("sticks");
        foreach (var s in _sticks)
        {
            a.Sync(ref s.Presses); a.Sync(ref s.Direction); a.Sync(ref s.Buttons); a.Sync(ref s.Kind); a.Sync(ref s.Source);
            a.Sync(ref s.MoveScript); a.Sync(ref s.On); a.Sync(ref s.Held);
            a.SyncList(s.Sequences, q => new SequenceScript { Id = a.Sync(q.Id), Script = a.Sync(q.Script), Value = a.Sync(q.Value), Mask = a.Sync(q.Mask), On = a.Sync(q.On) }, () => new SequenceScript());
        }
        SyncNumbers(a, _sourceOwner);
        SyncByNumber(a, _stickKeys, k => { a.Sync(ref k.Stick); a.Sync(ref k.Code); a.Sync(ref k.Ready); return k; }, () => new StickKey());
        SyncNumbers(a, _keysDown);
        a.SyncList(_stickTimers, t => (a.Sync(t.Id), a.Sync(t.Due)), () => default);
        a.Sync(ref _keyboardSticks);
        foreach (int[] keys in _slotKeys) SyncNumbers(a, keys);
    }

    /// <summary>Which pictures are loaded for which sprite. A save made before 0.8 ends earlier: then what a sprite has is taken to be all it shows.</summary>
    void SyncPictures(StateArchive a)
    {
        if (!a.GoesOn)
        {
            foreach (var s in Layer.Sprites) foreach (var f in s.Frames) if (f.Text == null && Memory.Has(f.Part) && s.AtOnce.Add(f.Part)) Memory.Use(f.Part);
            return;
        }
        a.Mark("pictures");
        Memory.Sync(a);
        foreach (var s in Layer.Sprites) { SyncNumbers(a, s.AtOnce); a.SyncList(s.AtHand, n => a.Sync(n), () => 0); }
    }

    void SyncScreen(StateArchive a)
    {
        a.Mark("screen");
        var loaded = Memory.Loaded.ToHashSet(); // saves made before 0.8 know only this much; the rest follows at the end
        SyncNumbers(a, loaded);
        if (a.IsReading) { Memory.Clear(); foreach (int id in loaded) Memory.Remember(id); }
        SyncByNumber(a, _clones, n => a.Sync(n), () => 0);

        // Texts first, since sprites show them. One that its sprite has left behind can still be shown by another one.
        var all = _sprites.Values.ToList();
        var texts = _texts.Values.OrderBy(t => t.Id).Select(t => (Live: t, Known: true)).ToList();
        foreach (var p in all.SelectMany(s => s.Frames.Append(s.Picture).Concat(s.Together.Select(t => (SpritePicture?)t.Picture))))
            if (p?.Text is LiveText t && !texts.Exists(e => e.Live == t)) texts.Add((t, false));
        a.SyncList(texts, t =>
        {
            int id = a.Sync(t.Live?.Id ?? 0);
            var live = a.IsReading ? NewText(id) : t.Live!;
            (live.Text, live.Colour) = (a.Sync(live.Text), (byte)a.Sync((int)live.Colour));
            return (live, a.Sync(t.Known));
        }, () => default);
        if (a.IsReading) foreach (var (live, known) in texts) if (known) _texts[live.Id] = live;

        // A picture is a text of that list, or made again from its resource; -1 and 0 mean none and not a text
        SpritePicture? Picture(SpritePicture? p)
        {
            int text = a.Sync(p == null ? -2 : p.Text is LiveText t ? texts.FindIndex(e => e.Live == t) : -1);
            if (text == -2) return null;
            if (text >= 0) return texts[text].Live.Picture;
            int part = a.Sync(p?.Part ?? 0);
            return a.IsReading ? PictureFor(part) ?? throw new InvalidDataException($"resource {part} is not a picture") : p;
        }

        var order = Layer.Sprites.ToList();
        a.SyncList(order, s =>
        {
            int id = a.Sync(s?.Id ?? 0);
            var frames = s?.Frames.ToList() ?? [];
            a.SyncList(frames, f => Picture(f)!, () => null!);
            if (a.IsReading) s = NewSprite(id, 0, frames, File.Bytes(File.Find(_clones.GetValueOrDefault(id, id), ResourceType.Sprite)));
            s!.Sync(a, Picture);
            return s;
        }, () => null!);
        if (a.IsReading)
        {
            Layer.Restore(order);
            foreach (var s in order) _sprites[s.Id] = s;
        }

        byte[] colours = a.IsReading ? [] : _palette.Rgb;
        a.Sync(ref colours);
        if (a.IsReading) { _palette = new GamePalette(); colours.CopyTo(_palette.Rgb, 0); }
        if (a.Sync(_background != null))
        {
            (int width, int height, byte[] pixels) = (a.Sync(_background?.Width ?? 0), a.Sync(_background?.Height ?? 0), _background?.Pixels ?? []);
            a.Sync(ref pixels);
            if (a.IsReading) _ground = Ground.Recognise(_background = new Bitmap8(width, height, 0, 0, pixels), PicturesOfSize(width, height), _palette);
        }
        a.Sync(ref _colour);
        if (a.Sync(_clip != null)) _clip = (_clip ?? default).Sync(a);
        a.Sync(ref _isDark); a.Sync(ref _fadeInAfterStart);
        _brightness = (a.Sync(_brightness.Part), a.Sync(_brightness.Whole));

        a.Mark("typing");
        a.Sync(ref _textInput); a.Sync(ref _typedTarget); a.Sync(ref _typedScript);
        a.Sync(ref _typedLength); a.Sync(ref _typedDigits); a.Sync(ref _typedBefore);
    }

    IEnumerable<Bitmap8> PicturesOfSize(int width, int height) =>
        File.Resources.Where(r => r.Type == ResourceType.Bitmap && Bitmap8.SizeOf(File.Bytes(r)) == (width, height)).Select(r => File.ReadBitmap(r.Id));

    void SyncAudio(StateArchive a)
    {
        a.Mark("sound");
        var loaded = _clips.Keys.ToList();
        SyncNumbers(a, loaded);
        if (a.IsReading) foreach (int id in loaded) _clips[id] = File.ReadSound(id);
        Playing Sync(Playing p) => new(a.Sync(p.Id), a.Sync(p.Once), a.Sync(p.Repeats), a.Sync(p.DoneScript))
        {
            Mixes = a.Sync(p.Mixes), Priority = a.Sync(p.Priority), FadeOut = a.Sync(p.FadeOut), Began = a.Sync(p.Began), End = a.Sync(p.End),
        };
        var playing = _playing.Values.ToList();
        a.SyncList(playing, Sync, () => new Playing(0, 0, 0, 0));
        if (a.IsReading) foreach (var p in playing) _playing[p.Id] = p;
        if (a.Sync(_music != null)) _music = Sync(_music ?? new Playing(0, 0, 0, 0));
        if (a.Sync(_audioPausedAt != null)) _audioPausedAt = a.Sync(_audioPausedAt ?? 0);
        a.Sync(ref _muted);
        a.Sync(ref _soundVolume); a.Sync(ref _musicVolume);
        if (!a.IsReading) return;
        // Saved before version 0.8: steps of 0 to 31, also while the sound is off
        if (_soundVolume <= LoudestStep && _musicVolume <= LoudestStep) (_soundVolume, _musicVolume) = (_soundVolume * Loudest / LoudestStep, _musicVolume * Loudest / LoudestStep);
        (_soundBefore, _musicBefore) = (_soundVolume, _musicVolume);
    }

    /// <summary>The volumes to go back to when the sound is off; at the end of a saved state, since they came later than the rest.</summary>
    void SyncVolumesBefore(StateArchive a)
    {
        if (a.GoesOn) { a.Sync(ref _soundBefore); a.Sync(ref _musicBefore); }
        else if (_muted) (_soundVolume, _musicVolume) = (0, 0);
    }
}
