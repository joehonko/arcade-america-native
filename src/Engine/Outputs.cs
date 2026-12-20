using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Engine;

/// <summary>Where the machine's sounds go. The machine itself knows how long each one lasts, so nothing is reported back.</summary>
public interface IAudioOutput
{
    /// <summary>Starts a clip, from the beginning if it plays already. Repeats: how often it starts again, -1 for ever. The volume goes down evenly over the last milliseconds when fadeOut is not 0. From: milliseconds since it began, all repeats counted; not 0 only when a saved game goes on.</summary>
    void PlaySound(int id, SoundClip clip, int repeats, int fadeOut, double from = 0);
    void StopSound(int id);
    void PlayMusic(MusicTrack track, int repeats, double from = 0);
    void StopMusic();
    void Pause(bool on);
    /// <summary>0 is silent, 65535 is full.</summary>
    void SetVolume(int sound, int music);
}

/// <summary>Draws a text as a picture in one palette colour on the transparent colour 0.</summary>
public interface ITextRenderer
{
    /// <param name="size">As Windows takes it: positive = height of the line, negative = height of the letters.</param>
    /// <param name="flags">As Windows takes them: 1 centred, 2 right, 0x10 break lines.</param>
    Bitmap8 Draw(string font, int size, string text, byte colour, int maxWidth, int maxHeight, int flags);
}

/// <summary>Settings that survive the program, by section and key.</summary>
public interface ISettings
{
    string? Read(string section, string key);
    void Write(string section, string key, string value);
}

/// <summary>For tests and tools: no sound, plain boxes for texts, settings that are forgotten.</summary>
public sealed class NoOutput : IAudioOutput, ITextRenderer, ISettings
{
    public Dictionary<(string, string), string> Settings { get; } = [];

    public void PlaySound(int id, SoundClip clip, int repeats, int fadeOut, double from = 0) { }
    public void StopSound(int id) { }
    public void PlayMusic(MusicTrack track, int repeats, double from = 0) { }
    public void StopMusic() { }
    public void Pause(bool on) { }
    public void SetVolume(int sound, int music) { }

    public Bitmap8 Draw(string font, int size, string text, byte colour, int maxWidth, int maxHeight, int flags)
    {
        int width = Math.Max(1, text.Length * Math.Abs(size) / 2), height = Math.Max(1, Math.Abs(size));
        var pixels = new byte[width * height];
        Array.Fill(pixels, colour);
        return new Bitmap8(width, height, 0, 0, pixels);
    }

    public string? Read(string section, string key) => Settings.GetValueOrDefault((section, key));
    public void Write(string section, string key, string value) => Settings[(section, key)] = value;
}
