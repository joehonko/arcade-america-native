using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using ArcadeAmerica.Shell;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>Alcatraz from start to finish with HD art and smooth movement. The scripts must not notice either of them.</summary>
public class BothOptionsTests
{
    const uint PictureEvery = 40;

    /// <summary>Stands in for the player's HD pictures: each of the game's own, doubled, with a soft edge around the sprites.</summary>
    internal sealed class Doubled : IFinePictures
    {
        readonly Dictionary<Bitmap8, FinePicture> _made = new(ReferenceEqualityComparer.Instance);
        public int Asked;
        public FinePicture? Background(Bitmap8 p, GamePalette palette) => Make(p, palette, 255);
        public FinePicture? Sprite(Bitmap8 p, GamePalette palette) => p.Width % 5 == 0 ? null : Make(p, palette, 0); // some are missing
        public FinePicture? Text(DrawItem text, GamePalette palette) => null;
        FinePicture Make(Bitmap8 p, GamePalette palette, uint hole)
        {
            Asked++;
            if (_made.TryGetValue(p, out var f)) return f;
            var pixels = new uint[p.Width * p.Height * 4];
            for (int i = 0; i < pixels.Length; i++)
            {
                int x = i % (p.Width * 2), y = i / (p.Width * 2), c = p.Pixels[y / 2 * p.Width + x / 2];
                uint cover = c == 0 ? hole : hole == 0 && (x == 0 || y == 0) ? 128u : 255;
                pixels[i] = cover << 24 | (uint)palette.Rgb[3 * c + 2] << 16 | (uint)palette.Rgb[3 * c + 1] << 8 | palette.Rgb[3 * c];
            }
            return _made[p] = new FinePicture(p.Width * 2, p.Height * 2, pixels);
        }
    }

    sealed record Result(bool Finished, uint End, long Variables, string State, double Furthest);

    static Result Play(bool hd, bool smooth)
    {
        GameFiles.Open("ARCALC.BIN");
        var silent = new NoOutput();
        Machine m = null!;
        // The scripts' clock goes with the machine: so every single variable can be compared, without exceptions
        m = new Machine(new MachineSettings(GameFiles.Open, silent, silent, silent) { CanPlay = n => n is "ARCSETUP.BIN" or "ARCMAP.BIN" or "ARCALC.BIN", Clock = () => new DateTime(2026, 12, 14).AddMilliseconds(m.Now) });
        if (smooth) m.Movement = new SmoothMovement();
        long variables = 17;
        m.Data.Written = (address, value) => variables = variables * 1000003 + address * 65537L + (ushort)value;
        var pictures = hd ? new Doubled() : null;
        var composer = new FineComposer();
        var screen = new uint[FineComposer.Width * FineComposer.Height];
        double furthest = 0;
        if (hd || smooth) m.AfterMillisecond = () =>
        {
            if (m.Now % PictureEvery != 0) return;
            var view = m.View();
            composer.Compose(view, pictures, screen);
            foreach (var d in view.Items) furthest = Math.Max(furthest, Math.Max(Math.Abs(d.ShiftX), Math.Abs(d.ShiftY)));
        };
        m.Start("ARCALC.BIN");
        var pilot = new Probe.Pilot(new Probe.PlayableEngine(m, m.Now), _ => { }) { Deadline = 600_000 };
        bool finished = pilot.PlayDirect();
        m.RunFor(20_000);
        var state = new MemoryStream();
        m.SaveState(state);
        if (hd) Assert.True(pictures!.Asked > 10_000);
        return new Result(finished, m.Now, variables, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(state.ToArray())), furthest);
    }

    static readonly Lazy<Result> Plain = new(() => Play(false, false));

    [SkippableTheory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [Trait("Category", "Slow")]
    public void AlcatrazIsTheSameGameWithTheOptions(bool hd, bool smooth)
    {
        var with = Play(hd, smooth);
        Assert.True(with.Finished);
        Assert.Equal(Plain.Value with { Furthest = 0 }, with with { Furthest = 0 });
        if (smooth) Assert.InRange(with.Furthest, 20, SmoothMovement.LongestStep); else Assert.Equal(0, with.Furthest);
    }

    [SkippableFact]
    public void AfterLoadingASavedGameEverythingStandsAtItsPlaceAndLooksTheSame()
    {
        GameFiles.Open("ARCALC.BIN");
        static Machine New() { var silent = new NoOutput(); return new Machine(new MachineSettings(GameFiles.Open, silent, silent, silent) { CanPlay = n => n == "ARCALC.BIN" }) { Movement = new SmoothMovement() }; }
        var m = New();
        m.Start("ARCALC.BIN");
        m.RunFor(40_000);
        m.Send(new InputEvent(InputKind.KeyDown, 39));
        while (!m.View().Items.Any(i => i.ShiftX != 0)) m.RunMillisecond();
        var saved = new MemoryStream();
        m.SaveState(saved);
        var plain = New(); // a save does not know about the options
        plain.Movement = null;
        plain.RestoreState(new MemoryStream(saved.ToArray()));
        var again = new MemoryStream();
        plain.SaveState(again);
        Assert.Equal(saved.ToArray(), again.ToArray());

        var n = New();
        n.RunFor(0);
        n.RestoreState(new MemoryStream(saved.ToArray()));
        Assert.All(n.View().Items, i => Assert.Equal((0.0, 0.0), (i.ShiftX, i.ShiftY)));
        n.RunMillisecond();
        Assert.DoesNotContain(n.View().Items, i => Math.Abs(i.ShiftX) > 1);
        uint[] before = new uint[FineComposer.Width * FineComposer.Height], after = new uint[before.Length];
        m.Movement = null;
        n.Movement = null;
        m.RunMillisecond();
        new FineComposer().Compose(m.View(), new Doubled(), before);
        new FineComposer().Compose(n.View(), new Doubled(), after);
        Assert.True(before.AsSpan().SequenceEqual(after));
        Assert.Equal(m.View().Ground!.Picture.Pixels, n.View().Ground!.Picture.Pixels);
    }
}
