namespace ArcadeAmerica.Probe;

/// <summary>
/// Where the original's data segments are now (M8). otvdm moves a segment when it grows and leaves the old copy in memory, so the contents alone
/// do not tell which one is in use. Its table of segments does: the places in memory that hold the addresses of both segments, close together.
/// </summary>
sealed class Segments(nint process)
{
    nint _first, _second;

    public nint First => Address(_first);
    public nint Second => Address(_second);
    public bool Known => _first != 0;

    nint Address(nint entry) => GameMemory.ReadFrom(process, entry, 4) is { } b ? BitConverter.ToInt32(b) : 0;

    /// <summary>Takes the addresses of the two segments while both are known.</summary>
    public bool Learn(nint first, nint second)
    {
        List<nint> one = [], two = [];
        nint address = 0;
        while (Native.VirtualQueryEx(process, address, out var m, 48) != 0)
        {
            bool writable = m.state == 0x1000 && (m.protect & 0x101) == 0 && (m.protect & 0xCC) != 0;
            if (writable && m.size < 0x10000000 && GameMemory.ReadFrom(process, m.baseAddress, (int)m.size) is { } b)
                for (int i = 0; i + 3 < b.Length; i += 4)
                {
                    int value = BitConverter.ToInt32(b, i);
                    if (value == first) one.Add(m.baseAddress + i);
                    if (value == second) two.Add(m.baseAddress + i);
                }
            address = m.baseAddress + m.size;
            if (address > 0x7FFF0000) break;
        }
        var pairs = one.SelectMany(_ => two, (a, b) => (a, b)).Where(p => Math.Abs(p.a - p.b) < 0x10000).OrderBy(p => Math.Abs(p.a - p.b)).ToList();
        Console.WriteLine($"segments: {one.Count} and {two.Count} places, {pairs.Count} pairs: {string.Join(" ", pairs.Take(6).Select(p => $"{p.a:x}/{p.b:x}"))}");
        if (pairs.Count == 0) return false;
        (_first, _second) = pairs[0];
        return true;
    }
}
