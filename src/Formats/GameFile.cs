using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text;

namespace ArcadeAmerica.Formats;

public enum ResourceType
{
    Bitmap = 1, Music = 4, Sound = 9, OperationList = 0xB, PlacedImage = 0xC, Palette = 0xE,
    Path = 0xF, Script = 0x10, Sprite = 0x11, Text = 0x12,
}

/// <summary>One entry of a file's index. <see cref="Offset"/> is a position in the whole file.</summary>
public readonly record struct Resource(int Id, ResourceType Type, int Offset, int Size);

/// <summary>A read-only "7LB" resource file of the original game. The layout is described in tools/FORMAT.md.</summary>
public sealed class GameFile
{
    const int IndexTable = 0xE2, VariableTable = 0xFA, StringTable = 0x102, ScriptTable = 0x10A, PaletteTable = 0x112;
    const int IndexEntrySize = 10;

    readonly byte[] _data;
    public byte[] Data => _data;

    public string Name { get; }
    public IReadOnlyList<Resource> Resources { get; }
    /// <summary>Starting values of the script variables.</summary>
    public IReadOnlyList<(int Variable, short Value)> InitialVariables { get; }
    /// <summary>Numbered texts. Scripts refer to them by byte offset, see <see cref="StringAt"/>.</summary>
    public IReadOnlyList<string> Strings { get; }

    readonly (int Offset, int Size) _strings, _palette;

    public GameFile(string name, byte[] data)
    {
        if (data.Length < 0x11A || Encoding.ASCII.GetString(data, 0, 3) != "7LB")
            throw new InvalidDataException($"{name} is not a 7LB resource file");
        Name = name;
        _data = data;
        var index = Section(IndexTable);
        var variables = Section(VariableTable);
        _strings = Section(StringTable);
        var scripts = Section(ScriptTable);
        _palette = Section(PaletteTable);

        var resources = new List<Resource>(index.Size / IndexEntrySize);
        for (int at = index.Offset; at + IndexEntrySize <= index.Offset + index.Size; at += IndexEntrySize)
        {
            int type = U16(at), offset = (int)U32(at + 2), size = (int)U32(at + 6);
            // Pictures, music and sounds are placed from the start of the file, everything else from the script section.
            bool absolute = type is 1 or 4 or 9;
            if (!absolute) offset += scripts.Offset;
            if (offset < 0 || size < 0 || offset + (long)size > data.Length)
                throw new InvalidDataException($"{name}: resource {resources.Count} lies outside the file");
            resources.Add(new Resource(resources.Count, (ResourceType)type, offset, size));
        }
        Resources = resources;

        var initial = new List<(int, short)>();
        for (int at = variables.Offset; at + 4 <= variables.Offset + variables.Size; at += 4) initial.Add((U16(at), I16(at + 2)));
        InitialVariables = initial;

        var strings = new List<string>();
        for (int at = _strings.Offset, end = at + _strings.Size; at < end;)
        {
            int zero = Array.IndexOf(data, (byte)0, at, end - at);
            if (zero < 0) zero = end;
            strings.Add(Encoding.Latin1.GetString(data, at, zero - at));
            at = zero + 1;
        }
        Strings = strings;
    }

    /// <summary>Tells this file from any other: a saved game fits only the files it was made with.</summary>
    public string Fingerprint => _fingerprint ??= Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(_data));
    string? _fingerprint;

    public static GameFile Open(string path) => new(Path.GetFileName(path), File.ReadAllBytes(path));

    (int Offset, int Size) Section(int at)
    {
        uint offset = U32(at), size = U32(at + 4);
        if ((long)offset + size > _data.Length) throw new InvalidDataException($"{Name}: section at {at:X} lies outside the file");
        return ((int)offset, (int)size);
    }

    int U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(at));
    short I16(int at) => BinaryPrimitives.ReadInt16LittleEndian(_data.AsSpan(at));
    uint U32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(_data.AsSpan(at));

    public ReadOnlySpan<byte> Bytes(Resource r) => _data.AsSpan(r.Offset, r.Size);

    public Resource Find(int id, ResourceType type)
    {
        if ((uint)id >= (uint)Resources.Count) throw new InvalidDataException($"{Name}: there is no resource {id}");
        var r = Resources[id];
        return r.Type == type ? r : throw new InvalidDataException($"{Name}: resource {id} is {r.Type}, expected {type}");
    }

    /// <summary>The text at a byte offset in the string table, as used by string operands.</summary>
    public string StringAt(int offset)
    {
        if ((uint)offset >= (uint)_strings.Size) throw new InvalidDataException($"{Name}: no text at {offset}");
        int at = _strings.Offset + offset, end = _strings.Offset + _strings.Size, zero = Array.IndexOf(_data, (byte)0, at, end - at);
        return Encoding.Latin1.GetString(_data, at, (zero < 0 ? end : zero) - at);
    }

    /// <summary>The palette the file itself starts with.</summary>
    public GamePalette DefaultPalette => GamePalette.Read(_data.AsSpan(_palette.Offset, _palette.Size));

    /// <summary>Keeps every picture that was read. For programs that run many machines on the same file.</summary>
    public bool KeepsPictures { get; init; }
    readonly ConcurrentDictionary<int, Bitmap8> _pictures = new();
    public Bitmap8 ReadBitmap(int id) => KeepsPictures ? _pictures.GetOrAdd(id, Read) : Read(id);
    Bitmap8 Read(int id) { var r = Find(id, ResourceType.Bitmap); return Bitmap8.Read(_data.AsMemory(r.Offset, r.Size)); }
    public MusicTrack ReadMusic(int id) => MusicTrack.Read(Bytes(Find(id, ResourceType.Music)));
    public GamePalette ReadPalette(int id) => GamePalette.Read(Bytes(Find(id, ResourceType.Palette)));
    public SoundClip ReadSound(int id) => SoundClip.Read(Bytes(Find(id, ResourceType.Sound)));
    public SpriteDefinition ReadSprite(int id) => SpriteDefinition.Read(Bytes(Find(id, ResourceType.Sprite)));
    public PlacedImage ReadPlacedImage(int id) => PlacedImage.Read(Bytes(Find(id, ResourceType.PlacedImage)));
    public TextItem ReadText(int id) => TextItem.Read(Bytes(Find(id, ResourceType.Text)));
    public IReadOnlyList<PathStep> ReadPath(int id) => PathStep.ReadAll(Bytes(Find(id, ResourceType.Path)));
    public IReadOnlyList<Instruction> ReadScript(int id) => Instruction.ReadAll(Bytes(Find(id, ResourceType.Script)));
    public IReadOnlyList<Instruction> ReadOperationList(int id) => Instruction.ReadAll(Bytes(Find(id, ResourceType.OperationList)));
}
