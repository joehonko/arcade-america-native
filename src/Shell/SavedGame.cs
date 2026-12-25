using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Shell;

/// <summary>A saved game cannot be used. The message is for the player.</summary>
public sealed class SaveProblemException(string message) : Exception(message);

/// <summary>A small picture of the moment, three bytes for each pixel.</summary>
public sealed record SmallPicture(int Width, int Height, byte[] Rgb)
{
    const int Part = 5;

    public static SmallPicture Of(FrameView view)
    {
        byte[] screen = ReferenceComposer.Compose(view);
        int w = ReferenceComposer.Width / Part, h = ReferenceComposer.Height / Part;
        var rgb = new byte[w * h * 3];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                for (int c = 0; c < 3; c++)
                {
                    int sum = 0;
                    for (int j = 0; j < Part; j++)
                        for (int i = 0; i < Part; i++) sum += view.Palette.Rgb[3 * screen[(y * Part + j) * ReferenceComposer.Width + x * Part + i] + c];
                    rgb[3 * (y * w + x) + c] = (byte)(sum / (Part * Part));
                }
        return new SmallPicture(w, h, rgb);
    }
}

/// <summary>
/// The running game at one moment, with what the player wants to know about it. In a file: a mark, the version, the description, the
/// compressed state, and a checksum over all of it.
/// </summary>
public sealed record SavedGame(DateTime SavedAt, string Place, IReadOnlyList<(string Name, string Fingerprint)> Files, SmallPicture Picture, byte[] State)
{
    /// <summary>Version of the file's layout. The state has a number of its own.</summary>
    const int Layout = 1, ChecksumSize = 32;
    static readonly byte[] FileMark = Encoding.ASCII.GetBytes("AAENGINESAVE");

    public static SavedGame Of(Machine machine, Func<string, GameFile> open)
    {
        var state = new MemoryStream();
        machine.SaveState(state);
        return new SavedGame(DateTime.Now, PlaceOf(machine), [.. machine.FilesInUse.Select(n => (n, open(n).Fingerprint))], SmallPicture.Of(machine.View()), state.ToArray());
    }

    static string PlaceOf(Machine machine)
    {
        const int Room = 5028, Lives = 5105;
        int room = machine.Data.GetGlobal(Room), lives = machine.Data.GetGlobal(Lives) - 1; // the panel shows one less, too
        string file = machine.File.Name.ToUpperInvariant();
        switch (file) { case "ARCADE.BIN": return "Intro"; case "ARCSETUP.BIN": return "Main menu"; case "ARCMAP.BIN": return "On the road"; case "ARCWOO.BIN": return "Woodstock"; }
        // Each place has its ordinary rooms first, then the hidden ones; what comes after those is the end of the place or its second file
        var (name, rooms, hidden) = file switch
        {
            "ARCALC.BIN" => ("Alcatraz", 4, 3), "ARCVEG.BIN" => ("Las Vegas", 5, 3), "ARCCAN.BIN" => ("Grand Canyon", 4, 1), "ARCRUS.BIN" => ("Mount Rushmore", 4, 2), "ARCOKL.BIN" => ("Oklahoma", 9, 0),
            "ARCALA.BIN" => ("Alamo", 4, 2), "ARCMAR.BIN" => ("Mardi Gras", 4, 2), "ARCMIA.BIN" => ("Miami", 9, 0), "ARCWAS.BIN" => ("Washington", 4, 3), "ARCNEW.BIN" => ("New York", 4, 1),
            "ARCOKL1.BIN" => ("Oklahoma", 0, 99), "ARCMIA1.BIN" => ("Miami", 0, 99), "ARCNEW1.BIN" => ("New York", 0, 99), _ => (machine.File.Name, 0, 0),
        };
        return name + (room < 0 || room >= rooms + hidden ? "" : room < rooms ? $", room {room + 1}, {Left()}" : $", hidden room, {Left()}");

        string Left() => $"{lives} extra {(lives == 1 ? "life" : "lives")}";
    }

    /// <summary>Puts the state into a new machine. The player's files must be those it was made with.</summary>
    public void Restore(Machine machine, Func<string, GameFile> open)
    {
        foreach (var (name, fingerprint) in Files)
        {
            string now;
            try { now = open(name).Fingerprint; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { throw new SaveProblemException($"This save needs {name}, which cannot be read."); }
            if (now != fingerprint) throw new SaveProblemException($"This save was made with another version of the game files ({name} is different).");
        }
        try { machine.RestoreState(new MemoryStream(State)); }
        catch (Exception e) when (e is not OutOfMemoryException) { throw new SaveProblemException($"This save cannot be used: {e.Message}"); }
    }

    public byte[] ToBytes()
    {
        var all = new MemoryStream();
        using (var w = new BinaryWriter(all, Encoding.UTF8, leaveOpen: true))
        {
            w.Write(FileMark);
            w.Write(Layout);
            w.Write(Machine.StateVersion);
            w.Write(SavedAt.ToBinary());
            w.Write(Place);
            w.Write(Files.Count);
            foreach (var (name, fingerprint) in Files) { w.Write(name); w.Write(fingerprint); }
            w.Write(Picture.Width); w.Write(Picture.Height);
            WriteCompressed(w, Picture.Rgb);
            WriteCompressed(w, State);
        }
        all.Write(SHA256.HashData(all.ToArray()));
        return all.ToArray();
    }

    static void WriteCompressed(BinaryWriter w, byte[] data)
    {
        var packed = new MemoryStream();
        using (var z = new DeflateStream(packed, CompressionLevel.Fastest, leaveOpen: true)) z.Write(data);
        w.Write(data.Length);
        w.Write((int)packed.Length);
        w.Write(packed.ToArray());
    }

    static byte[] ReadCompressed(BinaryReader r)
    {
        const int Most = 100_000_000;
        int length = r.ReadInt32(), packed = r.ReadInt32();
        if (length is < 0 or > Most || packed is < 0 or > Most) throw new InvalidDataException();
        var data = new byte[length];
        using var z = new DeflateStream(new MemoryStream(r.ReadBytes(packed)), CompressionMode.Decompress);
        z.ReadExactly(data);
        return data;
    }

    public static SavedGame FromBytes(byte[] data)
    {
        const string Damaged = "This save is damaged.";
        if (data.Length < FileMark.Length + 8 + ChecksumSize || !data.AsSpan(0, FileMark.Length).SequenceEqual(FileMark)) throw new SaveProblemException(Damaged);
        if (!SHA256.HashData(data.AsSpan(0, data.Length - ChecksumSize)).AsSpan().SequenceEqual(data.AsSpan(data.Length - ChecksumSize))) throw new SaveProblemException(Damaged);
        using var r = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
        r.ReadBytes(FileMark.Length);
        if (r.ReadInt32() != Layout || r.ReadInt32() != Machine.StateVersion) throw new SaveProblemException("This save was made by another version of the engine.");
        try
        {
            var savedAt = DateTime.FromBinary(r.ReadInt64());
            string place = r.ReadString();
            var files = new List<(string, string)>();
            for (int i = r.ReadInt32(); i > 0; i--) files.Add((r.ReadString(), r.ReadString()));
            int width = r.ReadInt32(), height = r.ReadInt32();
            byte[] rgb = ReadCompressed(r);
            if (width <= 0 || height <= 0 || rgb.Length != 3L * width * height) throw new InvalidDataException();
            return new SavedGame(savedAt, place, files, new SmallPicture(width, height, rgb), ReadCompressed(r));
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or FormatException) { throw new SaveProblemException(Damaged); }
    }
}

/// <summary>One place for a saved game: empty, filled, or with a file that cannot be used.</summary>
public sealed record SaveSlot(int Number, SavedGame? Game, string? Problem)
{
    /// <summary>The slot of quick save.</summary>
    public const int Quick = 0;
    public string Name => Number == Quick ? "Quick save" : $"Slot {Number}";
    public bool IsEmpty => Game == null && Problem == null;
}

/// <summary>The saved games: files in a folder next to the settings, never in the game's folder.</summary>
public sealed class SaveFolder(string path)
{
    public const int Slots = 8;

    public string FullPath { get; } = Path.GetFullPath(path);
    string FileOf(int slot) => Path.Combine(FullPath, slot == SaveSlot.Quick ? "quick.aasave" : $"slot{slot}.aasave");

    public SaveSlot Read(int slot)
    {
        string file = FileOf(slot);
        if (!File.Exists(file)) return new SaveSlot(slot, null, null);
        try { return new SaveSlot(slot, SavedGame.FromBytes(File.ReadAllBytes(file)), null); }
        catch (SaveProblemException e) { return new SaveSlot(slot, null, e.Message); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new SaveSlot(slot, null, $"This save cannot be read: {e.Message}"); }
    }

    public IReadOnlyList<SaveSlot> ReadAll() => [.. Enumerable.Range(SaveSlot.Quick, Slots + 1).Select(Read)];

    /// <summary>The new file is complete on the disk before it takes the place of the old one: whatever happens, one of them is whole.</summary>
    public void Write(int slot, SavedGame game)
    {
        string file = FileOf(slot), part = file + ".new";
        try
        {
            Directory.CreateDirectory(FullPath);
            using (var stream = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(game.ToBytes());
                stream.Flush(flushToDisk: true);
            }
            File.Move(part, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new SaveProblemException($"The game could not be saved: {e.Message}"); }
    }
}
