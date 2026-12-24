using System.Security.Cryptography;
using ArcadeAmerica.Engine;
using ArcadeAmerica.Probe;
using ArcadeAmerica.Shell;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>
/// With every option of M6 off, the whole game stays as it is: every word the scripts write, in the same order, and the picture every
/// second of play. Until M8 the checksums were those of commit 51a40ef, the last one without M6, where this same file was compiled and
/// run: so M6 had changed nothing. M8 made the engine more exact (ROADMAP.md, M8), which needed a new run and new checksums; they were
/// made with the engine whose run was compared with the original variable by variable.
/// </summary>
[Trait("Category", "Slow")]
public class RelaxedOffTests
{
    const uint PictureEvery = 1000;

    [SkippableFact]
    public void TheWholeRunIsAsBeforeWithEveryOptionOff()
    {
        GameFiles.Open("ARCSETUP.BIN");
        var silent = new NoOutput();
        Machine m = null!;
        m = new Machine(new MachineSettings(GameFiles.Open, silent, silent, silent) { Seed = 1, Clock = () => Explorer.Noon.AddMilliseconds(m.Now) });
        using var writes = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var pictures = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new List<byte>(1 << 20);
        long count = 0;
        m.Data.Written = (address, value) =>
        {
            buffer.Add((byte)address); buffer.Add((byte)(address >> 8)); buffer.Add((byte)value); buffer.Add((byte)(value >> 8));
            count++;
            if (buffer.Count >= 1 << 20) { writes.AppendData(buffer.ToArray()); buffer.Clear(); }
        };
        var display = new PictureOptions(new EngineOptions(new NoOutput()), new NoOutput());
        int shown = 0;
        m.AfterMillisecond = () =>
        {
            if (m.Now % PictureEvery != 0) return;
            var (x, y) = m.Pointer;
            var view = display.Apply(new Moment(m.View(), m.Cursor, m.TargetAt(x, y), m.IsTyping, m.UsesSticks));
            pictures.AppendData(ReferenceComposer.ToRgb(ReferenceComposer.Compose(view), view.Palette));
            shown++;
        };
        m.Start("ARCSETUP.BIN");
        KeysFile.Replay(m, File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Runs", "whole-game.keys")));
        m.RunFor(5000);
        writes.AppendData(buffer.ToArray());
        string result = $"{count} {Convert.ToHexString(writes.GetCurrentHash())[..16]} {shown} {Convert.ToHexString(pictures.GetCurrentHash())[..16]}";
        // The pictures changed once in M8, the writes did not: a sprite is seen the way round it was last painted, as in the original (tools/FORMAT.md, "Pictures")
        const string Known = "28790660 647D35F41DCC370C 4005 362C65FBB72CACEA";
        Assert.True(result == Known, $"{result} instead of {Known}");
    }
}
