using System.Text;

namespace ArcadeAmerica.Probe;

/// <summary>Finds the original's data segment by its fixed texts and reads script variables from it (read only).</summary>
sealed class GameMemory(nint process)
{
    // Offsets inside the data segment of ARCADE.EXE, from the disassembly (tools/FORMAT.md).
    const int VarsAt = 0x1556, SegmentSize = 0x10000;
    static readonly (int at, string text)[] Anchors = [(0x10, "VIEW_CLASS"), (0x6C, "RtLibFree"), (0x1CC, "7THLEVEL.INI")];
    const int ScreenWidth = 5003, ScreenHeight = 5004;

    nint _base;
    public nint Base { get => Now is { } now && now() is var at and not 0 ? at : _base; private set => _base = value; }
    /// <summary>Where the segment is now, once that is known without searching (<see cref="Segments"/>).</summary>
    public Func<nint>? Now { get; set; }
    public bool Found => Base != 0;

    public bool Find()
    {
        if (Found && Live(Base)) return true;
        Rescan();
        return Found;
    }

    public bool StillLive() => Live(Base);

    public void Rescan()
    {
        Base = 0;
        var candidates = new List<nint>();
        var key = Encoding.ASCII.GetBytes(Anchors[0].text + "\0");
        nint address = 0;
        while (Native.VirtualQueryEx(process, address, out var m, 48) != 0)
        {
            bool readable = m.state == 0x1000 && (m.protect & 0x101) == 0 && (m.protect & 0xEE) != 0;
            if (readable && m.size < 0x10000000)
            {
                var b = Read(m.baseAddress, (int)m.size);
                for (int i = 0; b != null; i++)
                {
                    int k = b.AsSpan(i).IndexOf(key); if (k < 0) break; i += k;
                    nint at = m.baseAddress + i - Anchors[0].at;
                    if (Matches(at)) candidates.Add(at);
                }
            }
            address = m.baseAddress + m.size;
            if (address > 0x7FFF0000) break;
        }
        Candidates = candidates;
        foreach (var c in candidates) if (Live(c)) { Base = c; break; }
    }
    public List<nint> Candidates { get; private set; } = [];
    public string DescribeCandidate(nint c) => $"screen {VarAt(c, ScreenWidth)}x{VarAt(c, ScreenHeight)} active {Read(c + 0x5A9F, 1)?[0]} g5101={VarAt(c, 5101)}";

    /// <summary>
    /// The file image of the segment, and old copies left behind when the segment moves, can be in memory as well.
    /// The live one has a screen size and an intact text at the far end of the segment as well.
    /// </summary>
    bool Live(nint c)
    {
        int w = VarAt(c, ScreenWidth), h = VarAt(c, ScreenHeight);
        return Matches(c) && w >= 320 && w < 8000 && h >= 200 && h < 8000;
    }

    bool Matches(nint at) => Anchors.All(a => Read(at + a.at, a.text.Length) is { } b && Encoding.ASCII.GetString(b) == a.text);
    public short Var(int n) => VarAt(Base, n);
    short VarAt(nint seg, int n) => Read(seg + VarsAt + 2 * n, 2) is { } b ? BitConverter.ToInt16(b) : (short)0;

    /// <summary>Reads the span holding all the variables in one call, so the values belong together as far as possible.</summary>
    public void Vars(int[] n, short[] into)
    {
        int lo = n.Min(), hi = n.Max();
        var b = Read(Base + VarsAt + 2 * lo, 2 * (hi - lo + 1)) ?? throw new InvalidOperationException("memory gone");
        for (int i = 0; i < n.Length; i++) into[i] = BitConverter.ToInt16(b, 2 * (n[i] - lo));
    }
    public int Byte(int at) => Read(Base + at, 1)?[0] ?? -1;
    public byte[] Segment()
    {
        for (int size = SegmentSize; size > 0x1000; size -= 0x1000) if (Read(Base, size) is { } b) return b;
        return [];
    }

    byte[]? Read(nint at, int size) => ReadFrom(process, at, size);

    public static unsafe byte[]? ReadFrom(nint process, nint at, int size)
    {
        var b = new byte[size];
        fixed (byte* p = b) return Native.ReadProcessMemory(process, at, p, size, out nint got) && got == size ? b : null;
    }
}
