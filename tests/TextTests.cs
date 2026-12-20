using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using Xunit;
using static ArcadeAmerica.Tests.TinyFile;

namespace ArcadeAmerica.Tests;

public class TextTests
{
    [Theory]
    [InlineData("%06d", 42, "000042")]
    [InlineData("(%d)", -3, "(-3)")]
    [InlineData("%2d%%", 7, " 7%")]
    [InlineData("%-4d|", 7, "7   |")]
    [InlineData("%u", -1, "65535")]
    [InlineData("%c", 65, "A")]
    public void NumbersAreFormattedAsWindowsDoes(string format, int value, string expected) => Assert.Equal(expected, TextFormat.Format(format, (short)value));

    [Fact]
    public void FormatsTakeTextsAndNumbersInTurn() => Assert.Equal("Key5=ABC", TextFormat.Format("Key%d=%s", (short)5, "ABC"));

    [Theory]
    [InlineData("12abc", 12)]
    [InlineData(" -7", -7)]
    [InlineData("x", 0)]
    public void NumbersAreReadLikeTheCLibrary(string text, int expected) => Assert.Equal(expected, TextFormat.ToNumber(text));

    [Fact]
    public void SettingsSurviveTheirHidingAndEscapes()
    {
        const string s = "a \"b\"\\\n\t~";
        Assert.Equal(s, TextFormat.Unescape(TextFormat.Escape(s)));
        Assert.Equal(s, TextFormat.Decode(TextFormat.Encode(s, 'A'), 'A'));
    }

    [Fact]
    public void MusicEntriesAreMessagesOrPauses()
    {
        var track = MusicTrack.Read([.. Words(20, 0, 7), .. Words(0x3C90, 0x40, 100, 0x8000, 0x3C80, 0, 1, 0x8000, 0x3C90, 0x40)]);
        Assert.Equal([(0, 0x403C90), (100, 0x3C80), (103, 0x403C90)], track.Events.Select(e => (e.Time, e.Message))); // 3 ms is the shortest pause
        Assert.Equal(103, track.Milliseconds);
    }

    /// <summary>
    /// In nearly every piece each note that starts also ends, and the lengths are sensible: 12.5 seconds for the menu, up to 5 minutes for
    /// levels. The exceptions are in the files themselves: ARCOKL's piece ends some notes by other means, and four bytes of ARCMIA1's first
    /// piece are damaged (entry at byte 28642; the same piece in ARCMIA.BIN is whole).
    /// </summary>
    [SkippableFact]
    public void AllMusicOfTheGameCanBeRead()
    {
        int pieces = 0;
        var unbalanced = new HashSet<(int, int)>();
        Skip.If(GameFiles.Folder == null, "The original game files are not here.");
        foreach (string path in Directory.GetFiles(GameFiles.Folder!, "ARC*.BIN"))
        {
            var file = GameFiles.Open(Path.GetFileName(path));
            foreach (var r in file.Resources.Where(r => r.Type == ResourceType.Music))
            {
                var track = file.ReadMusic(r.Id);
                if (Path.GetFileName(path) == "ARCMIA1.BIN" && r.Id == 1991) continue;
                Assert.InRange(track.Milliseconds, 5_000, 300_000);
                int on = track.Events.Count(e => (e.Message & 0xF0) == 0x90 && e.Message >> 16 != 0), off = track.Events.Count(e => (e.Message & 0xF0) == 0x80 || (e.Message & 0xF0) == 0x90 && e.Message >> 16 == 0);
                if (on != off) unbalanced.Add((on, off));
                pieces++;
            }
        }
        Assert.True(pieces > 20);
        Assert.Equal([(5645, 4371)], unbalanced);
        Assert.Equal(12_513, GameFiles.Open("ARCSETUP.BIN").ReadMusic(608).Milliseconds);
    }
}
