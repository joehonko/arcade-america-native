using ArcadeAmerica.Formats;
using ArcadeAmerica.Platform;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>What is heard when clips play together. No sound output is needed.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class WaveMixerTests : IDisposable
{
    const int Rate = 22050;
    readonly WaveMixer _mixer = new(plays: false);
    static readonly SoundClip Rising = Clip(0x77), Falling = Clip(0xFF);

    public void Dispose() => _mixer.Dispose();

    static SoundClip Clip(byte b, int length = 20) => new(Rate, 1, [.. Enumerable.Repeat(b, length)]);

    short[] Next(int count)
    {
        var heard = new short[count];
        _mixer.Mix(heard);
        return heard;
    }

    [Fact]
    public void AClipIsHeardAsItIsStoredAndThenEnds()
    {
        _mixer.Play(1, Falling, 0, 0);
        Assert.Equal([.. Falling.Decode().Select(s => Math.Max(s, (short)-short.MaxValue)), 0, 0], Next(42));
        Assert.All(Next(10), s => Assert.Equal(0, s));
    }

    /// <summary>A saved game goes on in the middle of a clip: what is heard is the rest of what would have been heard.</summary>
    [Theory, InlineData(0, 0.5), InlineData(2, 2.5), InlineData(-1, 8.5)]
    public void AClipGoesOnInTheMiddle(int repeats, double lengths)
    {
        _mixer.Play(1, Rising, repeats, 0);
        int skipped = (int)(lengths * 40);
        Next(skipped);
        var rest = Next(60);
        _mixer.Stop(1);
        _mixer.Play(1, Rising, repeats, 0, (skipped + 0.1) * 1000 / Rate);
        Assert.Equal(rest, Next(60));
    }

    [Fact]
    public void MusicGoesOnWithItsInstrumentsButWithoutOldNotes()
    {
        const int Program = 0xC0 | 5 << 8, Note = 0x90 | 60 << 8, Volume = 0xB0 | 7 << 8, LateProgram = 0xC0 | 9 << 8;
        var track = new MusicTrack([new(0, Program), new(10, Note), new(20, Volume), new(50, LateProgram)], 60);
        Assert.Equal([Program, Volume], MidiMusic.SetUpMessages(track, 0, 30));
        Assert.Equal([Volume, LateProgram, Program], MidiMusic.SetUpMessages(track, 1, 15));
    }

    [Fact]
    public void ClipsAreAddedUpAndCutOffAtTheLimit()
    {
        _mixer.Play(1, Rising, 0, 0);
        _mixer.Play(2, Rising, 0, 0);
        Assert.Equal(Rising.Decode().Select(s => (short)Math.Min(2 * s, short.MaxValue)), Next(40));
    }

    [Fact]
    public void RepeatsStopAndRestart()
    {
        var once = Clip(0x10, 3).Decode();
        _mixer.Play(1, Clip(0x10, 3), 1, 0);
        Assert.Equal([.. once, .. once, 0], Next(13));
        _mixer.Play(2, Clip(0x10, 3), -1, 0);
        Assert.Equal([.. once, .. once, .. once, .. once], Next(24));
        _mixer.Play(2, Clip(0x10, 3), -1, 0);
        Assert.Equal(once, Next(6));
        _mixer.Stop(2);
        Assert.Equal(new short[6], Next(6));
    }

    [Fact]
    public void APauseLosesNothing()
    {
        var all = Rising.Decode();
        _mixer.Play(1, Rising, 0, 0);
        Assert.Equal(all[..10], Next(10));
        _mixer.Pause(true);
        Assert.Equal(new short[10], Next(10));
        _mixer.Pause(false);
        Assert.Equal(all[10..20], Next(10));
    }

    static SoundClip Speech(byte b, int length) => Clip(b, length) with { Priority = 100 };

    [Fact]
    public void EffectsGoDownWhileSomebodySpeaksAndComeBack()
    {
        var music = new List<double>();
        _mixer.MusicBehindSpeech = music.Add;
        _mixer.SetLevels(new(1, 0.5, 0.8, 1));
        _mixer.Play(1, Clip(0x77, 11), -1, 0); // 22 samples that end at the top; it starts again and again
        double before = Next(2205).Max(s => (double)s);
        Assert.Empty(music);
        _mixer.Play(2, Speech(0x80, 5000), 0, 0); // nearly silent
        Next(2205);
        Assert.Equal(0.5, music[^1], 6);
        Assert.Equal(0.5, Next(2205).Max(s => (double)s) / before, 1);
        _mixer.Stop(2);
        for (int i = 0; i < 60; i++) Next(220);
        Assert.Equal(1, music[^1], 6);
        Assert.Equal(before, Next(2205).Max(s => (double)s));
    }

    [Fact]
    public void RaisedSpeechIsLouderButNeverCutOffAndStaysInStep()
    {
        // A quiet tone with a loud part in the middle
        var tone = Enumerable.Range(0, Rate).Select(i => (short)(Math.Sin(i * 0.2) * (i is > 10000 and < 12000 ? 30000 : 4000))).ToArray();
        var raised = SoundLevels.Raise(tone, 2.5, Rate);
        Assert.Equal(tone.Length, raised.Length);
        Assert.InRange(raised.Max(s => Math.Abs((int)s)), 29000, 31000);
        Assert.Equal(2.5, (double)raised[500..1500].Max() / tone[500..1500].Max(), 2);
        // The gain never jumps: no crackle
        double last = 2.5;
        for (int i = 0; i < tone.Length; i++)
        {
            if (Math.Abs((int)tone[i]) < 2000) continue;
            double gain = (double)raised[i] / tone[i];
            Assert.InRange(gain - last, -0.05, 0.05);
            last = gain;
        }
    }

    /// <summary>The marks of the clips as they are in the game's files.</summary>
    [Fact]
    public void TalkIsToldFromEffectsByTheMarks()
    {
        Assert.True(Speech(0, 1).IsSpeech);
        Assert.True((Clip(0) with { Mixes = true, Priority = 0 }).IsSpeech);
        Assert.False((Clip(0) with { Mixes = true, Priority = 1 }).IsSpeech);
        Assert.False((Clip(0) with { Mixes = true, Priority = 50 }).IsSpeech);
        Assert.False(Clip(0).IsSpeech);
    }

    [Fact]
    public void LoudnessAndFadeOut()
    {
        var all = Rising.Decode();
        _mixer.SetVolume(0);
        _mixer.Play(1, Rising, 0, 0);
        Assert.Equal(new short[10], Next(10));
        _mixer.SetVolume(0xFFFF);
        Assert.Equal(all[10..20], Next(10));
        _mixer.Play(1, Rising, 0, 1); // the last 22 samples
        var heard = Next(40);
        Assert.Equal(all[..18], heard[..18]);
        Assert.Equal((short)(all[29] * 11 / 22), heard[29]);
        Assert.Equal((short)(all[39] / 22), heard[39]);
    }
}
