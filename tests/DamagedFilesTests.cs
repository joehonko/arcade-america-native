using System.Text;
using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using ArcadeAmerica.Platform;
using ArcadeAmerica.Shell;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>The bug hunt of M8: settings and captions that are damaged, cut off or held by another program. The game goes on; what can be used is used. Saves are in ShellTests, HD packs in HdArtTests.</summary>
public sealed class DamagedFilesTests : IDisposable
{
    readonly string _folder = Directory.CreateTempSubdirectory("aa-damaged").FullName;
    string At(string name) => Path.Combine(_folder, name);
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    static byte[] Damage(byte[] whole, Random r)
    {
        var b = (byte[])whole.Clone();
        for (int n = r.Next(1, 12); n > 0; n--) b[r.Next(b.Length)] = (byte)r.Next(256);
        return r.Next(3) == 0 ? b[..r.Next(b.Length)] : b;
    }

    [Fact]
    public void DamagedSettingsStillGiveUsableOptions()
    {
        var names = typeof(EngineOptions).GetProperties().Where(p => p.CanWrite).Select(p => p.Name).ToArray();
        byte[] whole = Encoding.Latin1.GetBytes("[Engine]\r\n" + string.Concat(names.Select((n, i) => $"{n}={(i % 3 == 0 ? "1" : i % 3 == 1 ? "150" : "Unlimited")}\r\n")) + "Key.Jump=C,Pad.A\r\n[audio]\r\nsound=31\r\nmusic=20\r\n");
        var r = new Random(5);
        for (int i = 0; i < 400; i++)
        {
            File.WriteAllBytes(At("s.ini"), Damage(whole, r));
            var options = new EngineOptions(new SettingsFile(At("s.ini")));
            foreach (var p in typeof(EngineOptions).GetProperties()) p.GetValue(options); // none of them fails
            Assert.InRange(options.TextSize, 100, 150);
            Assert.InRange(options.GameSpeed, 50, 100);
            Assert.InRange(options.AirControl, 100, 200);
            _ = new Bindings(options);
        }
    }

    [Fact]
    public void SettingsThatCannotBeReadAreToldAndLeftAlone()
    {
        const string Text = "[Engine]\r\nTextSize=130\r\n";
        File.WriteAllText(At("s.ini"), Text);
        SettingsFile settings;
        using (File.Open(At("s.ini"), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) settings = new SettingsFile(At("s.ini"));
        Assert.NotNull(settings.Problem);
        settings.Write("Engine", "TextSize", "150");
        Assert.Equal("150", settings.Read("Engine", "TextSize"));
        Assert.Equal(Text, File.ReadAllText(At("s.ini"))); // the player's other settings would be lost
        Assert.Null(new SettingsFile(At("s.ini")).Problem);
    }

    [Fact]
    public void DamagedCaptionsLoseOnlyTheDamagedLines()
    {
        byte[] whole = Encoding.UTF8.GetBytes("# words\nARCALC 12: You are late.\nARCALC 12@8.5: Go!\nARCVEG *: Dealer\n" + string.Concat(Enumerable.Range(20, 40).Select(n => $"ARCWAS {n}: number {n}\n")));
        var r = new Random(6);
        for (int i = 0; i < 400; i++)
        {
            File.WriteAllBytes(At("c.txt"), Damage(whole, r));
            var lines = ClipLines.Read(At("c.txt"));
            for (int n = 0; n < 70; n++) { ClipLines.HasWords(lines.Of("ARCWAS.BIN", n, 9000)); lines.Of("ARCALC.BIN", n, 9000); }
        }
        // A last line without its end does not swallow the next one
        File.WriteAllText(At("c.txt"), "ARCALC 1: cut o");
        ClipLines.Append(At("c.txt"), "ARCALC.BIN", 2, "whole");
        Assert.Equal(("cut o", "whole"), (ClipLines.Read(At("c.txt")).Of("ARCALC.BIN", 1), ClipLines.Read(At("c.txt")).Of("ARCALC.BIN", 2)));
    }

    /// <summary>Whatever is wrong with a picture, a sound or a script, those who read the file are told in the one way they expect (InvalidDataException).</summary>
    [Fact]
    public void DamagedResourcesAreAlwaysToldAsInvalidData()
    {
        static byte[] W(params int[] words) => TinyFile.Words(words);
        (ResourceType Type, byte[] Data, Action<GameFile> Read)[] all =
        [
            (ResourceType.Bitmap, [.. W(0, 4, 4, 2, 0x80, 1, 1, 0, 0, 0, 4, 7), 4, 9, 0, 251, 1, 2, 3, 4, 0], f => f.ReadBitmap(1)),
            (ResourceType.Bitmap, [.. W(0, 4, 4, 2, 0, 1, 1, 0, 0, 0, 0x4000 | 10, 8), 0, 64, 16, 4, 1, 0, 64, 0xFF, 0, 0xE0, 0, 0], f => f.ReadBitmap(1)),
            (ResourceType.Sound, [.. W(0, 0, 0, 0, 0, 0, 1, 1, 22050, 0, 0, 0, 0, 0), 1, 2, 3, 4], f => f.ReadSound(1).Decode()),
            (ResourceType.Music, [.. BitConverter.GetBytes(8), 0, 0, .. new byte[8]], f => f.ReadMusic(1)),
            (ResourceType.Path, W(1, 0, 5, 0, 9, 0x15, 8, 0, 0, 0x16, 0, 2, 1, 1, 0xB, 3, 0), f => f.ReadPath(1)),
            (ResourceType.Script, W(0x4C, 8, 1, 0, 0x26, 1, 2, 3, 4, 0x2C), f => f.ReadScript(1)),
            (ResourceType.Sprite, W(0, 2, 2, 0, 0, 0, 0, 0, 0, 0, 5, 6, 0, 0, 0, 0), f => f.ReadSprite(1)),
            (ResourceType.Bitmap, W(0, 0xFFFF, 0xFFFF, 0xFFFF, 0x80, 0, 0, 0, 0, 0), f => f.ReadBitmap(1)),
        ];
        var r = new Random(7);
        foreach (var (type, whole, read) in all)
            for (int i = 0; i < 500; i++)
            {
                var file = new TinyFile();
                file.Add(type, i == 0 ? whole : Damage(whole, r));
                try { read(file.Build()); } catch (InvalidDataException) { }
            }
    }

    /// <summary>The program starts without the game's cursors when ARCADE.EXE makes no sense.</summary>
    [Fact]
    public void ACursorOfAnImpossibleSizeIsInvalidData()
    {
        var exe = new byte[0x400];
        void Put(int at, params int[] words) => TinyFile.Words(words).CopyTo(exe, at);
        Put(0x3C, 0x80); Put(0x80, 'N' | 'E' << 8); Put(0xA4, 0x40);
        Put(0xC0, 0, 0x8001, 1, 0, 0, 0x200, 0, 0, 0x8001, 0, 0, 0x800C, 1, 0, 0, 0x180, 0, 0, 0x8002, 0, 0, 0);
        Put(0x180, 0, 1, 1, 32, 64, 1, 1, 0, 0, 1);
        Put(0x200, 3, 4, 40, 0, 32, 0, 64, 0, 1, 1);
        Assert.Equal((32, 32), MouseCursors.Read(exe)[2] is var c ? (c.Width, c.Height) : default);
        Put(0x208, 0xFFFF, 0xFFFF); // a width of -1
        Assert.Throws<InvalidDataException>(() => MouseCursors.Read(exe));
        Put(0x208, 0, 0x4000);
        Assert.Throws<InvalidDataException>(() => MouseCursors.Read(exe));
    }

    /// <summary>The words are made while the game is played, and the player may have the file open.</summary>
    [SkippableFact]
    public void CaptionsBeingWrittenOrHeldDoNotStopTheGame()
    {
        long now = 10_000;
        var watch = new SpeechWatch(new NoOutput(), () => "ARCALC.BIN", () => now);
        File.WriteAllText(At("c.txt"), "ARCALC 7: first\n");
        var captions = new Captioning(watch, new ClipLines(), At("c.txt"));
        watch.PlaySound(7, Speech(), -1, 0);
        Assert.Equal("first", captions.Now(now));
        using (var maker = new StreamWriter(At("c.txt"), append: true)) // held as the maker does
        {
            maker.Write("ARCALC 8: second\n");
            maker.Flush();
            File.SetLastWriteTimeUtc(At("c.txt"), DateTime.UtcNow.AddSeconds(5));
            now += 3000;
            Assert.Equal("first", captions.Now(now));
        }
        File.WriteAllText(At("c.txt"), "ARCALC 7: corrected\n");
        File.SetLastWriteTimeUtc(At("c.txt"), DateTime.UtcNow.AddSeconds(9));
        using (File.Open(At("c.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) // held by a program that shares nothing
        {
            now += 3000;
            Assert.Equal("first", captions.Now(now));
        }
        now += 3000;
        Assert.Equal("corrected", captions.Now(now));
    }

    static SoundClip Speech() => GameFiles.Open("ARCALC.BIN").ReadSound(5462); // the ghosts' laughter
}
