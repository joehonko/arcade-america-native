using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using ArcadeAmerica.Platform;
using ArcadeAmerica.Shell;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>Larger and plainer texts must fit wherever the game shows one, and must leave the game itself alone.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class PictureOptionsTests : IDisposable
{
    readonly WindowsText? _text = GameFiles.Folder == null ? null : new WindowsText(Directory.GetFiles(GameFiles.Folder, "*.TTF"));
    public void Dispose() => _text?.Dispose();

    Machine New(string file)
    {
        GameFiles.Open(file);
        var silent = new NoOutput();
        var m = new Machine(new MachineSettings(GameFiles.Open, silent, _text!, silent) { CanPlay = n => n is "ARCALC.BIN" or "ARCMAP.BIN" or "ARCSETUP.BIN", Clock = () => new DateTime(2026, 12, 13) });
        m.Start(file);
        return m;
    }

    static Moment Now(Machine m) { var (x, y) = m.Pointer; return new Moment(m.View(), m.Cursor, m.TargetAt(x, y), m.IsTyping, m.UsesSticks); }

    static EngineOptions Options(int size, TextFont font, bool outline = false, bool hover = false) => new(new NoOutput()) { TextSize = size, TextFont = font, TextOutline = outline, HoverColour = hover };

    static Box? Ink(DrawItem d)
    {
        int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
        for (int i = 0; i < d.Picture.Pixels.Length; i++)
            if (d.Picture.Pixels[i] != 0) { int x = d.Left + i % d.Picture.Width, y = d.Top + i / d.Picture.Width; (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x + 1), Math.Max(bottom, y + 1)); }
        return right == int.MinValue ? null : new Box(left, top, right, bottom);
    }

    static bool Touch(Box a, Box b) => a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

    static readonly EngineOptions[] Looks = [.. from size in EngineOptions.TextSizes from font in Enum.GetValues<TextFont>() where size != 100 || font != TextFont.Original select Options(size, font)];

    /// <summary>Returns how many texts have grown at the largest size.</summary>
    int Check(Machine m, string place)
    {
        var moment = Now(m);
        var before = moment.View.Items;
        var old = before.Select(d => d.Text == null ? null : Ink(d)).ToArray();
        Assert.Contains(old, b => b != null);
        int grown = 0;
        // Behind a window of the game
        bool Hidden(int i, Box ink) => before.Skip(i + 1).Any(w => w.Text == null && w.Left <= ink.Left && w.Top <= ink.Top && w.Left + w.Picture.Width >= ink.Right && w.Top + w.Picture.Height >= ink.Bottom);
        foreach (var look in Looks)
        {
            var after = new PictureOptions(look, _text!).Apply(moment).Items;
            Assert.Equal(before.Count, after.Count);
            var ink = after.Select(d => d.Text == null ? null : Ink(d)).ToArray();
            for (int i = 0; i < ink.Length; i++)
            {
                if (after[i].Text == null) { Assert.Equal(before[i], after[i]); continue; }
                if (ink[i] is not { } a || old[i] is not { } o || Hidden(i, o)) continue;
                string what = $"{place}, {look.TextSize} % {look.TextFont}: \"{after[i].Text!.Text}\" {a}, before {o}";
                Assert.True(a.Left >= Math.Min(o.Left - 1, -399) && a.Top >= Math.Min(o.Top - 1, -299) && a.Right <= Math.Max(o.Right + 1, 401) && a.Bottom <= Math.Max(o.Bottom + 1, 301), $"outside: {what}");
                // Inside the game's own window, if it stood in one
                foreach (var window in before.Where(w => w.Text == null && w.Picture.Width is > 200 and < 500 && w.Picture.Height > 200))
                    if (o.Left >= window.Left && o.Right <= window.Left + window.Picture.Width && o.Top >= window.Top && o.Bottom <= window.Top + window.Picture.Height)
                        Assert.True(a.Left >= window.Left && a.Right <= window.Left + window.Picture.Width && a.Top >= window.Top && a.Bottom <= window.Top + window.Picture.Height, $"leaves its window: {what}");
                for (int j = 0; j < i; j++)
                    if (ink[j] is { } b && old[j] is { } p && !Touch(o, p) && !Hidden(j, p)) Assert.False(Touch(a, b), $"touches \"{after[j].Text!.Text}\" {b}: {what}");
                if (look is { TextSize: 150, TextFont: TextFont.Original } && a.Right - a.Left > o.Right - o.Left) grown++;
            }
        }
        return grown;
    }

    /// <summary>Chance play in each location, with its pause, help and question screens (M8).</summary>
    [SkippableTheory, MemberData(nameof(EveryLocationTests.Locations), MemberType = typeof(EveryLocationTests))]
    public void EnlargedTextsFitInEveryLocation(string file)
    {
        GameFiles.Open(file);
        var silent = new NoOutput();
        var m = new Machine(new MachineSettings(GameFiles.Open, silent, _text!, silent) { Clock = () => new DateTime(2026, 12, 13) });
        m.Start(file);
        m.Send(new InputEvent(InputKind.Focus, 1));
        m.RunFor(15_000);
        var random = new Random(3);
        int[] often = [37, 38, 39, 40, 'Z', 'C', 16], seldom = [27, 112, 113, 0x13, 'N'];
        int grown = 0;
        for (int i = 0; i < 160 && m.File.Name == file; i++)
        {
            int key = random.Next(12) == 0 ? seldom[random.Next(seldom.Length)] : often[random.Next(often.Length)];
            m.Press(key, true); m.RunFor((uint)random.Next(20, 700)); m.Press(key, false); m.RunFor(60);
            if (m.File.Name == file && i % 4 == 0 && m.View().Items.Any(d => d.Text != null && Ink(d) != null)) grown += Check(m, $"{file} at {m.Now}");
            if (m.Paused) { m.Press(0x13, true); m.Press(0x13, false); m.RunFor(200); }
        }
        Assert.True(grown > 0 || file is "ARCWOO.BIN", $"no text has grown in {file}");
    }

    static void Press(Machine m, int key) { m.Send(new InputEvent(InputKind.KeyDown, key)); m.RunFor(80); m.Send(new InputEvent(InputKind.KeyUp, key)); m.RunFor(4000); }

    [SkippableFact]
    public void EnlargedTextsFitInTheMenuAndItsWindows()
    {
        const int Esc = 27, F1 = 112, PageDown = 34;
        var m = New("ARCSETUP.BIN");
        m.RunFor(5000);
        Assert.True(Check(m, "menu") >= 8);
        Press(m, 'O');
        Assert.True(Check(m, "options") >= 7);
        foreach (int change in new int[] { 'D', 'D', 'D', 'M', 'I', 'F', 'E' }) { Press(m, change); Check(m, $"options after {(char)change}"); }
        Press(m, Esc); Press(m, 'R');
        Assert.True(Check(m, "restore") > 0);
        Press(m, Esc); Press(m, 'P');
        Check(m, "password");
        Press(m, Esc); Press(m, F1);
        for (int page = 0; page < 4; page++) { Check(m, $"help {page}"); Press(m, PageDown); }
        Press(m, Esc); Press(m, 'H');
        Check(m, "high scores");
    }

    [SkippableFact]
    public void EnlargedTextsFitInTheLevelAndOnTheResults()
    {
        const int Focused = 1, Clock = 2155;
        var m = New("ARCALC.BIN");
        m.RunFor(500);
        m.Send(new InputEvent(InputKind.Focus, Focused));
        while (!m.View().Items.Any(d => d.Sprite == Clock) && m.Now < 100_000) m.RunMillisecond();
        m.RunFor(1500);
        Assert.True(Check(m, "panel") >= 3);
        // The running clock keeps its size
        var options = new PictureOptions(Options(150, TextFont.Original), _text!);
        var sizes = new HashSet<int>();
        var log = new List<string>();
        for (int i = 0; i < 40; i++) { m.RunFor(700); foreach (var d in options.Apply(Now(m)).Items) if (d.Sprite == Clock && sizes.Add(d.Text!.Size)) log.Add($"{i}: {d.Text.Size} with " + string.Join(", ", m.View().Items.Where(p => p.Top < -200).Select(p => $"{p.Sprite} [{p.Left} {p.Top} {p.Left + p.Picture.Width} {p.Top + p.Picture.Height}] {p.Text?.Text}"))); }
        Assert.True(sizes.Count == 1, string.Join("; ", log));

        m = New("ARCALC.BIN");
        var pilot = new Probe.Pilot(new Probe.PlayableEngine(m, m.Now), _ => { }) { Deadline = 600_000, ShootsWithin = 220, StopsWithin = 150 };
        Assert.True(pilot.PlayDirect());
        m.RunFor(53_000);
        Assert.Contains(m.View().Items, d => d.Text?.Text.Contains("Password") == true);
        Assert.True(Check(m, "results") > 0);
    }

    sealed class Scores : ISettings
    {
        // Wide letters and long numbers: the worst that can stand in the table and in the list of saved games
        public string? Read(string section, string key) =>
            key.StartsWith("HiScore") ? key.EndsWith("Name") ? "WWWWWWWW" : key.EndsWith("Time") ? " 3:58:45" : "988888" :
            key.StartsWith("SaveGame") && key.EndsWith("Name") ? "WWWWWWWW" : null;
        public void Write(string section, string key, string value) { }
    }

    [SkippableFact]
    public void EnlargedTextsFitInFilledListsAndWhereANameIsTyped()
    {
        GameFiles.Open("ARCSETUP.BIN");
        var silent = new NoOutput();
        Machine Filled(string file) { var m = new Machine(new MachineSettings(GameFiles.Open, silent, _text!, new Scores()) { CanPlay = n => n is "ARCALC.BIN" or "ARCMAP.BIN" or "ARCSETUP.BIN" }); m.Start(file); m.RunFor(5000); return m; }

        var scores = Filled("ARCSETUP.BIN");
        Press(scores, 'H');
        Assert.Contains(scores.View().Items, d => d.Text?.Text.Contains("WWWWWWWW") == true);
        Check(scores, "filled high scores");
        var restore = Filled("ARCSETUP.BIN");
        Press(restore, 'R');
        Assert.Contains(restore.View().Items, d => d.Text?.Text.Contains("WWWWWWWW") == true);
        Check(restore, "filled restore");

        var over = New("ARCALC.BIN");
        while (!over.UsesSticks && over.Now < 60_000) over.RunMillisecond();
        over.RunFor(3000);
        over.Data.SetGlobal(5029, 5000); // points
        over.Data.SetGlobal(5105, 1); // the last life
        over.Data.SetGlobal(5101, 1); // one second left
        while (!over.IsTyping && over.Now < 200_000) over.RunMillisecond();
        Assert.True(over.IsTyping);
        over.RunFor(1000);
        Check(over, "name");
        foreach (char c in "WWWWWWWW") { over.Send(new InputEvent(InputKind.Character, c)); over.RunFor(100); }
        Assert.Equal("WWWWWWWW", over.Typed);
        Check(over, "longest name");
    }

    [SkippableFact]
    public void PointingAtAnEntryChangesItsColourOnlyWhenWanted()
    {
        const int Entry = 639;
        var m = New("ARCSETUP.BIN");
        m.RunFor(5000);
        m.Send(new InputEvent(InputKind.MouseMove, 0, 0, -80));
        m.RunFor(50);
        var moment = Now(m);
        Assert.Equal(Entry, moment.PointedAt!.Value.Sprite);
        Assert.Same(moment.View, new PictureOptions(Options(100, TextFont.Original), _text!).Apply(moment));
        var after = new PictureOptions(Options(100, TextFont.Original, hover: true), _text!).Apply(moment);
        for (int i = 0; i < after.Items.Count; i++)
            if (after.Items[i].Sprite == Entry) Assert.NotEqual(moment.View.Items[i].Text!.Colour, after.Items[i].Text!.Colour);
            else Assert.Equal(moment.View.Items[i], after.Items[i]);
        Assert.Same(moment.View, new PictureOptions(Options(100, TextFont.Original, hover: true), _text!).Apply(moment with { PointedAt = null }) is var none && none.Items.SequenceEqual(moment.View.Items) ? moment.View : none);
    }

    /// <summary>The pictures of the game are only read: the same game with and without the options goes on in the same way.</summary>
    [SkippableFact]
    public void LookingThroughTheOptionsChangesNothingInTheGame()
    {
        long Run(PictureOptions? options)
        {
            var m = New("ARCALC.BIN");
            long changes = 17;
            m.Data.Written = (address, value) => changes = changes * 1000003 + address * 65537L + (ushort)value;
            for (int i = 0; i < 1500; i++) { m.RunFor(16); var moment = Now(m); options?.Apply(moment); }
            return changes;
        }
        Assert.Equal(Run(null), Run(new PictureOptions(Options(150, TextFont.Plain, outline: true, hover: true), _text!)));
    }
}
