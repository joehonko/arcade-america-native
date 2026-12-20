using System.Runtime.ExceptionServices;
using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Hd;

/// <summary>How far the conversion of a game file is. Pictures that were there before count too.</summary>
public sealed record HdProgress(string GameFile, int Done, int All);

/// <summary>
/// Makes the HD pictures of one game file after the other. Whatever is finished is kept, so it can be stopped at any time and goes on
/// where it was.
/// </summary>
public sealed class HdConverter(string folder, IEnlarger enlarger)
{
    /// <summary>One start of waifu2x takes about so many pixels. Its start costs 7 s, and what it is working on is lost in an interruption.</summary>
    const int PixelsAtOnce = 8_000_000;
    const int ColoursAndCover = 2;
    const string WorkFolder = "work-";

    public sealed record Item(int Id, HdKind Kind);
    sealed record Wanted(Item Item, GamePalette Palette, string Key);

    /// <summary>The pictures of a file and how each is used.</summary>
    public static IReadOnlyList<Item> ItemsOf(GameFile file)
    {
        const int Background = 0x06, LeastWidth = 640, LeastHeight = 400;
        var sprites = new HashSet<int>();
        var backgrounds = new HashSet<int>();
        void Named(HashSet<int> all, Operand operand)
        {
            if (operand.Kind != OperandKind.Literal || (uint)operand.ResourceId >= (uint)file.Resources.Count) return;
            int id = operand.ResourceId;
            if (file.Resources[id].Type == ResourceType.PlacedImage) id = file.ReadPlacedImage(id).Image.ResourceId;
            if (file.Resources[id].Type == ResourceType.Bitmap) all.Add(id);
        }
        foreach (var r in file.Resources)
            switch (r.Type)
            {
                case ResourceType.Sprite: foreach (var member in file.ReadSprite(r.Id).Members) Named(sprites, member); break;
                case ResourceType.Script or ResourceType.OperationList:
                    foreach (var i in r.Type == ResourceType.Script ? file.ReadScript(r.Id) : file.ReadOperationList(r.Id))
                        if (i.Operation == Background && i.Operands[0] == 0) Named(backgrounds, new Operand(BitConverter.ToUInt16(i.Operands, 2)));
                    break;
            }
        // Some scripts name their background by a variable, so every picture of that size counts as one
        foreach (var r in file.Resources.Where(r => r.Type == ResourceType.Bitmap))
            if (Bitmap8.SizeOf(file.Bytes(r)) is var (w, h) && w >= LeastWidth && h >= LeastHeight) backgrounds.Add(r.Id);
        return
        [
            .. backgrounds.Order().Select(id => new Item(id, HdKind.Background)),
            .. file.Resources.Where(r => r.Type == ResourceType.Bitmap && r.Size > 0 && (sprites.Contains(r.Id) || !backgrounds.Contains(r.Id))).Select(r => new Item(r.Id, HdKind.Sprite)),
        ];
    }

    /// <summary>
    /// The palettes a file plays with. Script 21 of every file loads the one whose number is in a variable (13 in most files, 14 in four), and
    /// other scripts put one or two numbers in there before. Compared with the running engine for the intro, the menu, the map and Alcatraz;
    /// the other files are built the same way. Where the game shows a picture with another palette, it stays the game's own.
    /// </summary>
    public static IReadOnlyList<GamePalette> PalettesOf(GameFile file)
    {
        const int LoadPalette = 0x60, Expression = 0x4C;
        const byte Variable = 0x04, Number = 0x01, Assign = 0x08; // tokens, the first two with a value of 16 bits
        var all = file.Resources.Where(r => r.Type is ResourceType.Script or ResourceType.OperationList).SelectMany(r => r.Type == ResourceType.Script ? file.ReadScript(r.Id) : file.ReadOperationList(r.Id)).ToList();
        var ids = new SortedSet<int>();
        void Found(int id) { if ((uint)id < (uint)file.Resources.Count && file.Resources[id].Type == ResourceType.Palette) ids.Add(id); }
        foreach (var operand in all.Where(i => i.Operation == LoadPalette).Select(i => new Operand(BitConverter.ToUInt16(i.Operands, 0))).Distinct())
        {
            if (operand.Kind == OperandKind.Literal) { Found(operand.ResourceId); continue; }
            byte[] assignment = [Variable, (byte)operand.Raw, (byte)(operand.Raw >> 8), Number];
            foreach (var i in all.Where(i => i.Operation == Expression))
                for (int at = 0; at + 6 < i.Operands.Length; at++)
                    if (i.Operands.AsSpan(at, 4).SequenceEqual(assignment) && i.Operands[at + 6] == Assign) Found(BitConverter.ToUInt16(i.Operands, at + 4));
        }
        return ids.Count == 0 ? [file.DefaultPalette] : [.. ids.Select(file.ReadPalette)];
    }

    public void Convert(GameFile file, Action<HdProgress> progress, CancellationToken stop = default)
    {
        // A picture without any of the colours in which the palettes differ has the same key in all of them
        var wanted = PalettesOf(file).SelectMany(palette => ItemsOf(file).AsParallel().AsOrdered().Select(i => new Wanted(i, palette, Recipe.KeyOf(i.Kind, file.ReadBitmap(i.Id), palette)))).DistinctBy(w => w.Key).ToList();
        int all = wanted.Count;
        HdPack pack;
        try { pack = HdPack.OpenToAdd(folder, file.Name, file.Fingerprint, all); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new ConversionException($"The folder for HD pictures cannot be written: {e.Message}"); }
        string work = Path.Combine(folder, $"{WorkFolder}{Environment.ProcessId}");
        using (pack)
            try
            {
                ClearAway();
                var waiting = new Queue<Wanted>(wanted.Where(w => !pack.Has(w.Key)));
                progress(new HdProgress(file.Name, pack.Count, all));
                while (waiting.Count > 0)
                {
                    stop.ThrowIfCancellationRequested();
                    var batch = new List<(Wanted Wanted, Bitmap8 Picture)>();
                    for (long pixels = 0; pixels < PixelsAtOnce && waiting.TryDequeue(out var next);)
                    {
                        var picture = file.ReadBitmap(next.Item.Id);
                        pixels += picture.Pixels.Length * (next.Item.Kind == HdKind.Sprite ? ColoursAndCover : 1);
                        batch.Add((next, picture));
                    }
                    Enlarge(batch, work, pack, n => progress(new HdProgress(file.Name, Math.Min(all, pack.Count + n), all)), stop);
                    progress(new HdProgress(file.Name, pack.Count, all));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new ConversionException($"The HD pictures could not be written: {e.Message}"); }
            finally { try { if (Directory.Exists(work)) Directory.Delete(work, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }

    /// <summary>Removes the work folders of converters that were killed.</summary>
    void ClearAway()
    {
        foreach (string old in Directory.GetDirectories(folder, WorkFolder + "*"))
        {
            if (!int.TryParse(Path.GetFileName(old).AsSpan(WorkFolder.Length), out int id)) continue;
            try { System.Diagnostics.Process.GetProcessById(id).Dispose(); } // it still runs, or another program has its number now: next time then
            catch (ArgumentException) { Directory.Delete(old, recursive: true); }
        }
    }

    void Enlarge(List<(Wanted Wanted, Bitmap8 Picture)> batch, string work, HdPack pack, Action<int> progress, CancellationToken stop)
    {
        if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
        string from = Directory.CreateDirectory(Path.Combine(work, "from")).FullName, to = Directory.CreateDirectory(Path.Combine(work, "to")).FullName;
        int files = 0;
        Parallel.For(0, batch.Count, new ParallelOptions { CancellationToken = stop }, i =>
        {
            var images = Recipe.Prepare(batch[i].Wanted.Item.Kind, batch[i].Picture, batch[i].Wanted.Palette);
            for (int part = 0; part < images.Count; part++) File.WriteAllBytes(Path.Combine(from, $"{i}-{part}.png"), Png.Write(images[part], System.IO.Compression.CompressionLevel.Fastest));
            Interlocked.Add(ref files, images.Count);
        });
        ExceptionDispatchInfo? ended = null;
        try { enlarger.Run(from, to, files, done => progress((int)((long)done * batch.Count / files)), stop); }
        catch (Exception e) when (e is ConversionException or OperationCanceledException) { ended = ExceptionDispatchInfo.Capture(e); }
        // Also after an interruption: what is complete is kept
        var finished = batch.Select((b, number) => (b, number)).AsParallel().Select(e => (e.b.Wanted.Key, Png: Finished(e.number, e.b.Wanted.Item.Kind, e.b.Picture))).ToList();
        foreach (var (key, png) in finished) if (png != null) pack.Add(key, png);
        ended?.Throw();
        if (finished.Count(f => f.Png == null) is > 0 and var missing) throw new ConversionException($"waifu2x left out {missing} of {batch.Count} pictures. Start the conversion again: what is finished stays.");

        byte[]? Finished(int number, HdKind kind, Bitmap8 picture)
        {
            try
            {
                var enlarged = Enumerable.Range(0, kind == HdKind.Background ? 1 : 2).Select(part => Png.Read(File.ReadAllBytes(Path.Combine(to, $"{number}-{part}.png")))).ToList();
                return Png.Write(Recipe.Finish(kind, picture, enlarged));
            }
            catch (Exception e) when (e is IOException or InvalidDataException) { return null; }
        }
    }
}
