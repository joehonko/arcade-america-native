using System.Text;

namespace ArcadeAmerica.Probe;

/// <summary>The data segment of the original's sound library, to see what the volume keys and the pause change there (M8).</summary>
sealed class OriginalSound(nint process)
{
    // The names of the settings it reads from 7THLEVEL.INI stand at the start of its data
    static readonly byte[] Names = Encoding.ASCII.GetBytes("cdaudio\0CdVolume\0\0MidiVolume\0");
    const int NamesAt = 0x10, Length = 0x3000;
    readonly List<(nint At, byte[] Was)> _copies = [];

    void Find()
    {
        nint address = 0;
        while (Native.VirtualQueryEx(process, address, out var m, 48) != 0)
        {
            bool writable = m.state == 0x1000 && (m.protect & 0x101) == 0 && (m.protect & 0xCC) != 0;
            if (writable && m.size < 0x10000000 && GameMemory.ReadFrom(process, m.baseAddress, (int)m.size) is { } b)
                for (int i = 0; (i = b.AsSpan(i).IndexOf(Names) is >= 0 and var n ? i + n : -1) >= 0; i++)
                    if (GameMemory.ReadFrom(process, m.baseAddress + i - NamesAt, Length) is { } data) _copies.Add((m.baseAddress + i - NamesAt, data));
            address = m.baseAddress + m.size;
            if (address > 0x7FFF0000) break;
        }
    }

    /// <summary>The words that changed since the last look, as "offset old>new".</summary>
    public string Changes()
    {
        if (_copies.Count == 0) { Find(); return $"{_copies.Count} places found"; }
        var text = new StringBuilder();
        for (int c = 0; c < _copies.Count; c++)
        {
            var (at, was) = _copies[c];
            if (GameMemory.ReadFrom(process, at, Length) is not { } now) { text.Append(" gone;"); continue; }
            for (int i = 0; i + 1 < Length; i += 2)
                if (now[i] != was[i] || now[i + 1] != was[i + 1]) text.Append($" {i:x}:{BitConverter.ToUInt16(was, i):x}>{BitConverter.ToUInt16(now, i):x}");
            _copies[c] = (at, now);
        }
        return text.ToString();
    }
}
