using System.Security.Cryptography;
using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using ArcadeAmerica.Shell;
using ArcadeAmerica.Vm;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>
/// With the options for HD art and smooth movement off, the picture is the one from before they existed. The checksums below were made
/// with commit bf9531a, the last one without them: this same file was compiled and run there. Every 100 ms of play one picture of
/// 800 x 600 in true colours goes into them. New checksums since M8 (2026-12-22): played side by side with the original with one clock, sprites
/// began, waited and met some milliseconds differently (tools/FORMAT.md, "Both side by side with one clock"), and the engine now does as the
/// original. The opening, menu and map were then compared with the original's window: every pixel but the colour of texts is the same. The texts are blank here, because their shape belongs to Windows and not to the engine.
/// </summary>
public class SamePictureTests
{
    const uint Every = 100;

    /// <summary>What the window shows, as a checksum over all pictures of a run.</summary>
    sealed class Film : IDisposable
    {
        readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        readonly PictureOptions _display = new(new EngineOptions(new NoOutput()), new NoOutput());
        public int Pictures { get; private set; }

        public void Watch(Machine m) => m.AfterMillisecond = () =>
        {
            if (m.Now % Every != 0) return;
            var (x, y) = m.Pointer;
            var view = _display.Apply(new Moment(m.View(), m.Cursor, m.TargetAt(x, y), m.IsTyping, m.UsesSticks));
            _hash.AppendData(ReferenceComposer.ToRgb(ReferenceComposer.Compose(view), view.Palette));
            Pictures++;
        };

        public string Checksum => $"{Pictures} {Convert.ToHexString(_hash.GetCurrentHash())[..16]}";
        public void Dispose() => _hash.Dispose();
    }

    static Machine Start(string file, Film film)
    {
        GameFiles.Open(file);
        var silent = new NoOutput();
        var m = new Machine(new MachineSettings(GameFiles.Open, silent, silent, silent) { CanPlay = n => n is "ARCADE.BIN" or "ARCSETUP.BIN" or "ARCMAP.BIN" or "ARCALC.BIN", Clock = () => new DateTime(2026, 12, 13) });
        film.Watch(m);
        m.Start(file);
        return m;
    }

    [SkippableFact]
    public void AlcatrazLooksAsBefore()
    {
        using var film = new Film();
        var m = Start("ARCALC.BIN", film);
        var pilot = new Probe.Pilot(new Probe.PlayableEngine(m, m.Now), _ => { }) { Deadline = 600_000 };
        Assert.True(pilot.PlayDirect());
        m.RunFor(20_000);
        Assert.Equal("1583 80853A909AC66A5C", film.Checksum);
    }

    [SkippableFact]
    public void TheIntroLooksAsBefore()
    {
        using var film = new Film();
        Start("ARCADE.BIN", film).RunFor(150_000);
        Assert.Equal("1500 2A5641EF11ADA1D9", film.Checksum);
    }

    [SkippableFact]
    public void MenuAndMapLookAsBefore()
    {
        using var film = new Film();
        var m = Start("ARCSETUP.BIN", film);
        void Press(int key, uint wait) { m.Send(new InputEvent(InputKind.KeyDown, key)); m.RunFor(80); m.Send(new InputEvent(InputKind.KeyUp, key)); m.RunFor(wait); }
        m.RunFor(6000);
        foreach (int key in new int[] { 'O', 27, 'R', 27, 'P', 27, 'H', 27, 112, 27 }) Press(key, 3000);
        Press('S', 6000);
        int[] arrows = [37, 38, 39, 40];
        for (int i = 0; m.File.Name != "ARCALC.BIN" && m.Now < 400_000; i++) Press(arrows[i * 7 % 4], (uint)(200 + i * 37 % 500));
        m.RunFor(15_000);
        Assert.Equal(("ARCALC.BIN", "1469 6B25EC938DAED2A3"), (m.File.Name, film.Checksum));
    }
}
