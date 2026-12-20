using System.Runtime.InteropServices;
using System.Security.Cryptography;
using ArcadeAmerica.Formats;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>Compares the C# readers with the checksums written by tools/reference.js, for every resource in all 17 files.</summary>
public class FormatTests
{
    public static TheoryData<string> Files => FileReference.Names;

    static void Check(string file, string key, ResourceType type, Action<GameFile, Resource, IncrementalHash> add)
    {
        var game = GameFiles.Open(file);
        var reference = FileReference.All[file];
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var resources = game.Resources.Where(r => r.Type == type).ToList();
        Assert.Equal(reference.Counts.GetValueOrDefault(((int)type).ToString()), resources.Count);
        foreach (var r in resources) add(game, r, hash);
        if (resources.Count == 0) Assert.False(reference.Hashes.ContainsKey(key));
        else Assert.Equal(reference.Hashes[key], Convert.ToHexStringLower(hash.GetHashAndReset()));
    }

    static void Add(IncrementalHash h, params ReadOnlySpan<int> values) => h.AppendData(MemoryMarshal.AsBytes(values));

    [SkippableTheory, MemberData(nameof(Files))]
    public void Bitmaps(string file) => Check(file, "bitmaps", ResourceType.Bitmap, (g, r, h) =>
    { var b = g.ReadBitmap(r.Id); Add(h, b.Width, b.Height, b.HotspotX, b.HotspotY); h.AppendData(b.Pixels); });

    [SkippableTheory, MemberData(nameof(Files))]
    public void Sounds(string file)
    {
        foreach (var (key, order) in new[] { ("soundLowFirst", NibbleOrder.LowFirst), ("soundHighFirst", NibbleOrder.HighFirst) })
            Check(file, key, ResourceType.Sound, (g, r, h) =>
            {
                var s = g.ReadSound(r.Id);
                Assert.Equal((22050, 1), (s.SampleRate, s.Channels));
                h.AppendData(MemoryMarshal.AsBytes<short>(s.Decode(order)));
            });
    }

    [SkippableTheory, MemberData(nameof(Files))]
    public void Palettes(string file) => Check(file, "palettes", ResourceType.Palette, (g, r, h) =>
    {
        h.AppendData(g.Bytes(r));
        var rgb = g.ReadPalette(r.Id).Rgb;
        for (int i = 0; i < GamePalette.Count; i++) Assert.Equal(g.Bytes(r).Slice(4 * i, 3), rgb.AsSpan(3 * (GamePalette.First + i), 3));
    });

    [SkippableTheory, MemberData(nameof(Files))]
    public void Scripts(string file) => Check(file, "scripts", ResourceType.Script, (g, r, h) => Instructions(h, r, g.ReadScript(r.Id)));

    [SkippableTheory, MemberData(nameof(Files))]
    public void OperationLists(string file) => Check(file, "operationLists", ResourceType.OperationList, (g, r, h) => Instructions(h, r, g.ReadOperationList(r.Id)));

    static void Instructions(IncrementalHash h, Resource r, IReadOnlyList<Instruction> list)
    { foreach (var i in list) Add(h, r.Id, i.Offset, i.Operation, i.Operands.Length + 2); }

    [SkippableTheory, MemberData(nameof(Files))]
    public void PlacedImages(string file) => Check(file, "placedImages", ResourceType.PlacedImage, (g, r, h) =>
    {
        var p = g.ReadPlacedImage(r.Id);
        h.AppendData(MemoryMarshal.AsBytes<short>([(short)p.Image.Raw, (short)p.HotspotX, (short)p.HotspotY]));
        Assert.Equal(ResourceType.Bitmap, g.Resources[p.Image.ResourceId].Type);
    });

    [SkippableTheory, MemberData(nameof(Files))]
    public void Paths(string file) => Check(file, "paths", ResourceType.Path, (g, r, h) =>
    { foreach (var s in g.ReadPath(r.Id)) Add(h, [r.Id, (int)s.Kind, .. s.Words.Select(w => (int)w.Raw)]); });

    [SkippableTheory, MemberData(nameof(Files))]
    public void Sprites(string file) => Check(file, "sprites", ResourceType.Sprite, (g, r, h) =>
    {
        var s = g.ReadSprite(r.Id);
        Add(h, [r.Id, s.Depth.Raw, .. s.Members.Select(m => (int)m.Raw)]);
    });

    [SkippableTheory, MemberData(nameof(Files))]
    public void Texts(string file) => Check(file, "texts", ResourceType.Text, (g, r, h) =>
    {
        var t = g.ReadText(r.Id);
        var raw = MemoryMarshal.Cast<byte, ushort>(g.Bytes(r));
        Add(h, [r.Id, t.Colour, t.Font, t.Text, t.PointSize.Raw, (ushort)t.OffsetX, (ushort)t.OffsetY, raw[6], raw[7], t.Flags, raw[9]]);
    });

    [Theory]
    [InlineData(0x8AD4, OperandKind.Literal, 5)]
    [InlineData(0xFFFF, OperandKind.Literal, 30000)]
    [InlineData(0x13FD, OperandKind.Global, 5117)]
    [InlineData(0x13FE, OperandKind.Local, 0)]
    [InlineData(0x159E, OperandKind.Local, 416)]
    public void OperandEncoding(int raw, OperandKind kind, int value)
    {
        var o = new Operand((ushort)raw);
        Assert.Equal((kind, value), (o.Kind, o.Value));
    }
}
