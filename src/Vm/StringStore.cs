using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Vm;

/// <summary>
/// Texts as scripts see them: 0 is no text, an operand with the top bit set is a byte offset in the file's own text table, and any
/// other number is a writable slot, counted from 1. There are as many slots as the file has texts.
/// </summary>
public sealed class StringStore(GameFile file)
{
    public const int SlotSize = 128;

    readonly string[] _slots = [.. Enumerable.Repeat("", file.Strings.Count)];

    public static bool IsStored(ushort text) => (text & 0x8000) != 0;

    public string? Get(ushort text)
    {
        if (text == 0) return null;
        return IsStored(text) ? file.StringAt(text & 0x7FFF) : _slots[Slot(text)];
    }

    public void Set(ushort text, string value)
    {
        if (text == 0 || IsStored(text)) throw new ScriptErrorException($"text {text:X4} cannot be changed");
        _slots[Slot(text)] = value.Length < SlotSize ? value : value[..(SlotSize - 1)];
    }

    public void Sync(StateArchive a)
    {
        if (a.Sync(_slots.Length) != _slots.Length) throw new InvalidDataException("the file has another number of texts");
        for (int i = 0; i < _slots.Length; i++) a.Sync(ref _slots[i]);
    }

    int Slot(ushort text) => text <= _slots.Length ? text - 1 : throw new ScriptErrorException($"there is no text slot {text}, only {_slots.Length}");
}
