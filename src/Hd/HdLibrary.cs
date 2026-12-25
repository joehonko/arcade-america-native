using System.Runtime.CompilerServices;
using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Hd;

/// <summary>
/// The HD pictures on the disk, for drawing. A picture is unpacked when it is first needed, and those not seen for the longest time are
/// let go when they take too much memory. Whatever is missing or damaged is simply not there: then the game's own picture is drawn.
/// </summary>
public sealed class HdLibrary(string folder, Action<string>? log = null) : IFinePictures, IDisposable
{
    /// <summary>In bytes. All pictures of Alcatraz together would take 320 MB.</summary>
    public long MostMemory { get; init; } = 400_000_000;

    sealed class Known { public GamePalette? Palette; public string Key = ""; }
    sealed record Loaded(string Key, FinePicture Picture) { public long Size => Picture.Pixels.Length * 4L; }

    readonly Dictionary<string, HdPack> _packs = new(StringComparer.OrdinalIgnoreCase);
    readonly ConditionalWeakTable<Bitmap8, Known>[] _keys = [[], []]; // by HdKind
    readonly Dictionary<string, LinkedListNode<Loaded>> _loaded = [];
    readonly LinkedList<Loaded> _byUse = [];
    readonly HashSet<string> _missing = [];

    /// <summary>The option "HD edges: Soft", see <see cref="Hd.SoftEdges"/>.</summary>
    public bool SoftEdges { get => _soft; set { if (_soft == value) return; _soft = value; _loaded.Clear(); _byUse.Clear(); Memory = 0; } }
    bool _soft;

    public string Folder => folder;
    public long Memory { get; private set; }
    /// <summary>The texts are made by the program, which has the fonts.</summary>
    public Func<DrawItem, GamePalette, FinePicture?>? Texts { get; init; }
    public IReadOnlyCollection<HdPack> Packs => _packs.Values;
    public bool IsEmpty => _packs.Values.All(p => p.Count == 0);

    /// <summary>Looks for new packs and new pictures in the known ones. True when there is something new.</summary>
    public bool Refresh()
    {
        int before = _packs.Values.Sum(p => p.Count);
        string[] files;
        try { files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*" + HdPack.Extension) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log?.Invoke($"HD pictures: {e.Message}"); return false; }
        foreach (string gone in _packs.Keys.Except(files, StringComparer.OrdinalIgnoreCase).ToList()) { _packs[gone].Dispose(); _packs.Remove(gone); }
        foreach (string file in files)
            try
            {
                if (_packs.TryGetValue(file, out var known)) { known.Refresh(); continue; }
                var pack = HdPack.OpenToRead(file);
                if (pack.Recipe == Recipe.Name) _packs[file] = pack;
                else { log?.Invoke($"{file} was made by another version of the converter and is not used"); pack.Dispose(); }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { log?.Invoke($"HD pictures: {e.Message}"); }
        _missing.Clear();
        return _packs.Values.Sum(p => p.Count) != before;
    }

    public FinePicture? Background(Bitmap8 picture, GamePalette palette) => Find(HdKind.Background, picture, palette);
    public FinePicture? Sprite(Bitmap8 picture, GamePalette palette) => Find(HdKind.Sprite, picture, palette);
    public FinePicture? Text(DrawItem text, GamePalette palette) => Texts?.Invoke(text, palette);

    string KeyOf(HdKind kind, Bitmap8 picture, GamePalette palette)
    {
        var known = _keys[(int)kind].GetOrCreateValue(picture);
        if (!ReferenceEquals(known.Palette, palette)) (known.Palette, known.Key) = (palette, Recipe.KeyOf(kind, picture, palette));
        return known.Key;
    }

    /// <summary>In a new room dozens of pictures are needed at once. Unpacking them side by side makes the pause a fraction as long.</summary>
    public void Prepare(FrameView frame)
    {
        if (_packs.Count == 0) return;
        var wanted = new Dictionary<string, Bitmap8>();
        void Want(HdKind kind, Bitmap8 p) { string key = KeyOf(kind, p, frame.FullPalette); if (!_loaded.ContainsKey(key) && !_missing.Contains(key)) wanted[key] = p; }
        if ((frame.Ground?.Picture ?? frame.Background) is { } background) Want(HdKind.Background, background);
        foreach (var d in frame.Items) if (d.Text == null) Want(HdKind.Sprite, d.LighterThan ?? d.Picture);
        if (wanted.Count < 2) return;
        var all = wanted.ToArray();
        var made = new FinePicture?[all.Length];
        Parallel.For(0, all.Length, i => made[i] = Load(all[i].Key, all[i].Value, frame.FullPalette));
        for (int i = 0; i < all.Length; i++) Keep(all[i].Key, made[i]);
    }

    FinePicture? Find(HdKind kind, Bitmap8 picture, GamePalette palette)
    {
        if (_packs.Count == 0) return null;
        string key = KeyOf(kind, picture, palette);
        if (_loaded.TryGetValue(key, out var node))
        {
            if (node != _byUse.First) { _byUse.Remove(node); _byUse.AddFirst(node); }
            return node.Value.Picture;
        }
        if (_missing.Contains(key)) return null;
        return Keep(key, Load(key, picture, palette));
    }

    FinePicture? Keep(string key, FinePicture? fine)
    {
        if (fine == null) { _missing.Add(key); return null; }
        var loaded = new Loaded(key, fine);
        _loaded[key] = _byUse.AddFirst(loaded);
        Memory += loaded.Size;
        while (Memory > MostMemory && _byUse.Count > 1) { var last = _byUse.Last!.Value; _byUse.RemoveLast(); _loaded.Remove(last.Key); Memory -= last.Size; }
        return fine;
    }

    FinePicture? Load(string key, Bitmap8 picture, GamePalette palette)
    {
        foreach (var pack in _packs.Values)
        {
            if (!pack.Has(key)) continue;
            try
            {
                if (pack.Read(key) is not { } png) { Tell($"An HD picture in {pack.FullPath} is damaged. Make the missing pictures again to repair it."); continue; }
                var image = Png.Read(png);
                if (image.Width != picture.Width * Recipe.Scale || image.Height != picture.Height * Recipe.Scale || image.Channels < 3) continue;
                var pixels = new uint[image.Width * image.Height];
                var d = image.Data;
                if (image.Channels == 3) for (int i = 0, at = 0; i < pixels.Length; i++, at += 3) pixels[i] = 0xFF000000u | (uint)d[at + 2] << 16 | (uint)d[at + 1] << 8 | d[at];
                else for (int i = 0, at = 0; i < pixels.Length; i++, at += 4) pixels[i] = (uint)d[at + 3] << 24 | (uint)d[at + 2] << 16 | (uint)d[at + 1] << 8 | d[at];
                if (_soft && image.Channels == 4) { Hd.SoftEdges.RemoveDots(picture, palette, pixels); Hd.SoftEdges.Apply(picture, pixels); }
                return new FinePicture(image.Width, image.Height, pixels);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or ObjectDisposedException) { Tell($"HD pictures: {e.Message}"); }
        }
        return null;

        void Tell(string line) { lock (_missing) log?.Invoke(line); }
    }

    public void Dispose() { foreach (var p in _packs.Values) p.Dispose(); _packs.Clear(); }
}
