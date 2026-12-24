using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;
using ArcadeAmerica.Hd;

namespace ArcadeAmerica.Shell;

/// <summary>One part of the game and how many of its HD pictures there are. All is 0 when nobody has counted them yet.</summary>
public sealed record HdPart(string Name, int Done, int All);

/// <summary>
/// The HD pictures for the player: where they are, what is missing, and making them while the game goes on. Everything here is called on
/// the window's thread; only the making itself runs beside it.
/// </summary>
public sealed class HdArt : IDisposable
{
    /// <summary>All files of the game. What every player sees first comes first, then the places in the order of the journey.</summary>
    public static readonly (string File, string Name)[] Parts =
    [
        ("ARCALC.BIN", "Alcatraz"), ("ARCSETUP.BIN", "Menu"), ("ARCMAP.BIN", "Map"), ("ARCADE.BIN", "Intro"), ("ARCVEG.BIN", "Las Vegas"), ("ARCCAN.BIN", "Grand Canyon"), ("ARCRUS.BIN", "Mount Rushmore"),
        ("ARCOKL.BIN", "Oklahoma"), ("ARCOKL1.BIN", "Oklahoma, second part"), ("ARCALA.BIN", "Alamo"), ("ARCMAR.BIN", "Mardi Gras"), ("ARCMIA.BIN", "Miami"), ("ARCMIA1.BIN", "Miami, second part"),
        ("ARCWAS.BIN", "Washington"), ("ARCNEW.BIN", "New York"), ("ARCNEW1.BIN", "New York, second part"), ("ARCWOO.BIN", "Woodstock"),
    ];
    const long LookEvery = 2000;

    readonly Func<string, GameFile> _open;
    readonly Func<IEnlarger?> _enlarger;
    readonly HdLibrary _library;
    readonly object _lock = new();
    Thread? _thread;
    CancellationTokenSource? _stop;
    HdProgress? _progress;
    string? _ended;
    long _lookAt;

    /// <param name="enlarger">Finds waifu2x; null when it is not there.</param>
    /// <param name="problem">Why the folder cannot be used, or null.</param>
    public HdArt(string folder, Func<string, GameFile> open, Func<IEnlarger?> enlarger, ITextRenderer texts, string? problem = null, Action<string>? log = null)
    {
        (_open, _enlarger, Problem) = (open, enlarger, problem);
        _library = new HdLibrary(folder, log) { Texts = new FineTexts(texts).Draw };
        if (problem == null) _library.Refresh();
    }

    public string? Problem { get; }
    public string Folder => _library.Folder;
    public bool HasPictures => Problem == null && !_library.IsEmpty;
    public IFinePictures Pictures => _library;
    /// <summary>Goes up when there are new pictures.</summary>
    public int Version { get; private set; }
    /// <summary>The option "HD edges".</summary>
    public bool SoftEdges { get => _library.SoftEdges; set { if (_library.SoftEdges == value) return; _library.SoftEdges = value; Version++; } }
    public bool HasWaifu2x => _enlarger() != null;
    public bool IsMaking => _thread is { IsAlive: true };
    /// <summary>In bytes: the unpacked pictures kept for drawing.</summary>
    public long Memory => _library.Memory;
    /// <summary>Told when the making has ended, with a line for the player. On the window's thread.</summary>
    public Action<string>? Ended { get; set; }

    public void Update(long now)
    {
        string? ended;
        lock (_lock) (ended, _ended) = (_ended, null);
        if (ended != null || IsMaking && now >= _lookAt)
        {
            _lookAt = now + LookEvery;
            if (_library.Refresh()) Version++;
        }
        if (ended != null) Ended?.Invoke(ended);
    }

    /// <summary>Counts again, for a menu that is being opened: another program may have made pictures meanwhile.</summary>
    public void Look() { if (Problem == null && _library.Refresh()) Version++; }

    public IReadOnlyList<HdPart> State()
    {
        HdProgress? now;
        lock (_lock) now = IsMaking ? _progress : null;
        return [.. Parts.Select(p =>
        {
            if (now != null && now.GameFile.Equals(p.File, StringComparison.OrdinalIgnoreCase)) return new HdPart(p.Name, now.Done, now.All);
            var pack = _library.Packs.FirstOrDefault(k => k.GameFile.Equals(p.File, StringComparison.OrdinalIgnoreCase) && Fits(k));
            return new HdPart(p.Name, pack?.Count ?? 0, pack?.Expected ?? 0);
        })];

        bool Fits(HdPack pack)
        {
            try { return _open(pack.GameFile).Fingerprint == pack.Fingerprint; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return false; }
        }
    }

    /// <summary>Makes whatever is missing. Returns what to tell the player.</summary>
    public string Make()
    {
        if (Problem != null) return Problem;
        if (IsMaking) return "The pictures are being made already.";
        if (_enlarger() is not { } enlarger) return "waifu2x was not found, see below.";
        var stop = _stop = new CancellationTokenSource();
        _progress = null;
        _thread = new Thread(() =>
        {
            string text;
            try
            {
                var converter = new HdConverter(Folder, enlarger);
                foreach (var (file, _) in Parts) converter.Convert(_open(file), p => { lock (_lock) _progress = p; }, stop.Token);
                text = "All HD pictures are ready.";
            }
            catch (OperationCanceledException) { text = "Stopped. What is finished stays."; }
            catch (Exception e) when (e is ConversionException or IOException or UnauthorizedAccessException or InvalidDataException or AggregateException) { text = e.Message; }
            lock (_lock) _ended = text;
        }) { IsBackground = true, Name = "HD pictures", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
        return "The pictures are being made. You can go on playing meanwhile.";
    }

    public void Stop() => _stop?.Cancel();

    public void Dispose()
    {
        const int Patience = 15_000; // what is being put away should get onto the disk
        _stop?.Cancel();
        _thread?.Join(Patience);
        _library.Dispose();
    }
}
