using System.Text;

namespace ArcadeAmerica.Hd;

/// <summary>
/// The finished pictures of one game file, in one file that can simply be copied to another computer. It only ever grows at its end, so
/// an interrupted conversion loses at most the last picture. Layout: a mark, the version, the recipe, the game file's name and checksum,
/// how many pictures there will be; then for each picture a mark, its key, length, checksum, and a PNG file.
/// </summary>
public sealed class HdPack : IDisposable
{
    public const string Extension = ".hdpack";
    const int Version = 1, KeySize = 16, EntryHead = 4 + KeySize + 4 + 4;
    static readonly byte[] Mark = Encoding.ASCII.GetBytes("AAHDPACK"), EntryMark = Encoding.ASCII.GetBytes("PICT");

    readonly FileStream _file;
    readonly object _lock = new();
    readonly Dictionary<string, (long At, int Length, uint Crc)> _entries = [];
    long _end;

    public string FullPath { get; }
    public string Recipe { get; }
    public string GameFile { get; }
    public string Fingerprint { get; }
    /// <summary>How many pictures the game file has.</summary>
    public int Expected { get; }

    /// <summary>The keys of the pictures that are there.</summary>
    public IReadOnlyCollection<string> Keys { get { lock (_lock) return [.. _entries.Keys]; } }
    public int Count { get { lock (_lock) return _entries.Count; } }
    public bool Has(string key) { lock (_lock) return _entries.ContainsKey(key); }

    public static string NameFor(string gameFile, string fingerprint) => $"{Path.GetFileNameWithoutExtension(gameFile).ToUpperInvariant()}-{fingerprint[..8]}{Extension}";

    /// <exception cref="InvalidDataException">It is not such a file, or of another version.</exception>
    HdPack(string path, FileStream file)
    {
        (FullPath, _file) = (path, file);
        try
        {
            using var r = new BinaryReader(file, Encoding.UTF8, leaveOpen: true);
            if (!r.ReadBytes(Mark.Length).AsSpan().SequenceEqual(Mark) || r.ReadInt32() != Version) throw new InvalidDataException($"{path} is not a file of HD pictures of this version");
            (Recipe, GameFile, Fingerprint, Expected) = (r.ReadString(), r.ReadString(), r.ReadString(), r.ReadInt32());
        }
        catch (Exception e) when (e is EndOfStreamException or FormatException) { throw new InvalidDataException($"{path} is damaged", e); } // cut off, or a text whose length makes no sense
        _end = file.Position;
        Refresh();
    }

    public static HdPack OpenToRead(string path)
    {
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        try { return new HdPack(path, file); } catch { file.Dispose(); throw; }
    }

    /// <summary>Opens the pack of a game file for adding pictures. One that does not fit any more is begun anew. Only one program can do this at a time.</summary>
    public static HdPack OpenToAdd(string folder, string gameFile, string fingerprint, int expected)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, NameFor(gameFile, fingerprint));
        var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
        try
        {
            if (file.Length > 0)
            {
                try
                {
                    var old = new HdPack(path, file);
                    if (old.Recipe == Hd.Recipe.Name && old.Fingerprint == fingerprint && old.Expected == expected)
                    {
                        old.ForgetDamaged();
                        file.SetLength(old._end); // what an interruption left unfinished
                        return old;
                    }
                }
                catch (InvalidDataException) { }
                file.SetLength(0);
                file.Position = 0;
            }
            using (var w = new BinaryWriter(file, Encoding.UTF8, leaveOpen: true))
            {
                w.Write(Mark); w.Write(Version); w.Write(Hd.Recipe.Name); w.Write(gameFile); w.Write(fingerprint); w.Write(expected);
            }
            file.Flush();
            file.Position = 0;
            return new HdPack(path, file);
        }
        catch { file.Dispose(); throw; }
    }

    /// <summary>Looks for pictures that were added meanwhile, also by another program.</summary>
    public void Refresh()
    {
        lock (_lock)
        {
            var head = new byte[EntryHead];
            while (_end + EntryHead <= _file.Length)
            {
                _file.Position = _end;
                _file.ReadExactly(head);
                int length = BitConverter.ToInt32(head, 4 + KeySize);
                if (!head.AsSpan(0, 4).SequenceEqual(EntryMark) || length <= 0 || _end + EntryHead + length > _file.Length) return; // the rest is not written yet
                _entries[Convert.ToHexString(head, 4, KeySize)] = (_end + EntryHead, length, BitConverter.ToUInt32(head, 8 + KeySize));
                _end += EntryHead + length;
            }
        }
    }

    void ForgetDamaged() { foreach (string key in Keys) if (Read(key) == null) lock (_lock) _entries.Remove(key); }

    /// <summary>The PNG file of a picture, or null when there is none or it is damaged.</summary>
    public byte[]? Read(string key)
    {
        lock (_lock)
        {
            if (!_entries.TryGetValue(key, out var e)) return null;
            var data = new byte[e.Length];
            _file.Position = e.At;
            _file.ReadExactly(data);
            return Png.Crc32(data) == e.Crc ? data : null;
        }
    }

    public void Add(string key, byte[] png)
    {
        lock (_lock)
        {
            var all = new byte[EntryHead + png.Length];
            EntryMark.CopyTo(all, 0);
            Convert.FromHexString(key).CopyTo(all, 4);
            BitConverter.TryWriteBytes(all.AsSpan(4 + KeySize), png.Length);
            BitConverter.TryWriteBytes(all.AsSpan(8 + KeySize), Png.Crc32(png));
            png.CopyTo(all, EntryHead);
            _file.Position = _end;
            _file.Write(all);
            _file.Flush();
            _entries[key] = (_end + EntryHead, png.Length, Png.Crc32(png));
            _end += all.Length;
        }
    }

    public void Dispose() => _file.Dispose();
}
