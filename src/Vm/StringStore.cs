using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Vm;

/// <summary>
/// Texts as scripts see them: 0 is no text, an operand with the top bit set is a byte offset in the file's own text table, and any
/// other number is a writable slot, counted from 1. There are as many slots as the file has texts.
/// A slot is a piece of memory: what lies behind the end of its present text stays there, and a script that writes a character at that end
/// brings it back. The game writes its passwords from the last character to the first in this way.
/// </summary>
public sealed class StringStore(GameFile file)
{
    public const int SlotSize = 128;

    readonly char[][] _slots = [.. file.Strings.Select(_ => new char[SlotSize])];

    public static bool IsStored(ushort text) => (text & 0x8000) != 0;

    public string? Get(ushort text)
    {
        if (text == 0) return null;
        return IsStored(text) ? file.StringAt(text & 0x7FFF) : Shown(_slots[Slot(text)]);
    }

    public void Set(ushort text, string value)
    {
        if (text == 0 || IsStored(text)) throw new ScriptErrorException($"text {text:X4} cannot be changed");
        Put(_slots[Slot(text)], value);
    }

    /// <summary>Writes one character of a slot, also behind the end of its text; 0 ends the text there.</summary>
    public void SetCharacter(ushort text, int at, char c) => _slots[Slot(text)][at] = c;

    static string Shown(char[] slot) => new(slot, 0, Math.Max(Array.IndexOf(slot, '\0'), 0));

    static void Put(char[] slot, string value)
    {
        int length = Math.Min(value.Length, SlotSize - 1);
        value.CopyTo(0, slot, 0, length);
        slot[length] = '\0';
    }

    public void Sync(StateArchive a)
    {
        if (a.Sync(_slots.Length) != _slots.Length) throw new InvalidDataException("the file has another number of texts");
        for (int i = 0; i < _slots.Length; i++) Put(_slots[i], a.Sync(Shown(_slots[i])));
    }

    /// <summary>What lies behind the texts of the slots. Not in states saved before 0.8.</summary>
    public void SyncRemains(StateArchive a)
    {
        foreach (var slot in _slots)
        {
            int from = Shown(slot).Length + 1;
            string rest = a.Sync(new string(slot, from, SlotSize - from).TrimEnd('\0'));
            Array.Clear(slot, from, SlotSize - from);
            rest.CopyTo(0, slot, from, Math.Min(rest.Length, SlotSize - from));
        }
    }

    int Slot(ushort text) => text <= _slots.Length ? text - 1 : throw new ScriptErrorException($"there is no text slot {text}, only {_slots.Length}");
}
