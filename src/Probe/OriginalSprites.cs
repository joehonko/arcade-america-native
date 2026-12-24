namespace ArcadeAmerica.Probe;

/// <summary>The original's sprites, read from the data segment of its S_001@SPR.DLL (offsets: FORMAT.md, "Sprites in memory"; M8).</summary>
sealed class OriginalSprites(nint process, Steering original, GameMemory memory)
{
    const int LayerAt = 0xE56, List = 0x88A, Count = 0x87C, SpriteSize = 0x66;
    readonly Segments _segments = new(process);
    nint _base;
    int _layer;

    public record State(int Id, int Depth, int X, int Y, int Left, int Top, int Right, int Bottom, bool MirrorX, bool MirrorY, bool Shown, bool Drawn, bool Active, bool Paused, int First, int Last, int Next, int Now, uint Move, uint Frame, int Step, int Pictures, bool Due, bool Moved, bool Has);

    bool Live()
    {
        if (_base == 0) return false;
        if (_segments.Known)
        {
            _base = _segments.Second;
            _layer = BitConverter.ToUInt16(original.Read(memory.Base + LayerAt, 2));
        }
        var b = GameMemory.ReadFrom(process, _base + _layer, 6);
        return b != null && BitConverter.ToUInt16(b, 4) == _layer + List;
    }

    public bool Find()
    {
        if (Live()) return true;
        _layer = BitConverter.ToUInt16(original.Read(memory.Base + LayerAt, 2));
        _base = 0;
        nint address = 0;
        while (Native.VirtualQueryEx(process, address, out var m, 48) != 0)
        {
            bool writable = m.state == 0x1000 && (m.protect & 0x101) == 0 && (m.protect & 0xCC) != 0;
            if (writable && m.size < 0x10000000 && GameMemory.ReadFrom(process, m.baseAddress, (int)m.size) is { } b)
                for (int i = 0; i + Count + 2 < b.Length; i += 2)
                {
                    int start = BitConverter.ToUInt16(b, i + 4);
                    if (start != _layer + List || BitConverter.ToUInt16(b, i) < start) continue;
                    if (BitConverter.ToUInt16(b, i + 2) != start + 2 * BitConverter.ToUInt16(b, i + Count) || BitConverter.ToUInt16(b, i + Count) > 250) continue;
                    _base = m.baseAddress + i - _layer;
                    if (!_segments.Learn(memory.Base, _base)) continue;
                    memory.Now = () => _segments.First;
                    return true;
                }
            address = m.baseAddress + m.size;
            if (address > 0x7FFF0000) break;
        }
        Console.WriteLine($"no sprites for layer {_layer:x}");
        return false;
    }

    /// <summary>How deep the original is in passes over its sprites now, and at which one.</summary>
    public (int Depth, int At) Pass()
    {
        if (!Find()) return (-1, -1);
        int cursor = BitConverter.ToUInt16(original.Read(_base + _layer, 2));
        return (BitConverter.ToUInt16(original.Read(_base + _layer + 0x882, 2)), (cursor - _layer - List) / 2);
    }

    /// <summary>Back to front. Times count from the given moment, 0 when not set.</summary>
    public List<State>? Read(uint now)
    {
        if (!Find()) return null;
        var segment = GameMemory.ReadFrom(process, _base, 0x10000) ?? ReadPart();
        if (segment == null) return null;
        int U(int at) => at + 1 < segment.Length ? BitConverter.ToUInt16(segment, at) : 0;
        uint T(int at) { uint t = (uint)(U(at) | U(at + 2) << 16); return Since(t, now); }
        var all = new List<State>();
        for (int i = 0; i < U(_layer + Count); i++)
        {
            int s = U(_layer + List + 2 * i);
            if (s + SpriteSize > segment.Length) return null;
            bool B(int at) => segment[s + at] != 0;
            int Edge(int at) => B(0x54) ? (short)U(s + at) : 0; // where a hidden one is does not count: the engine finds that out when it is shown
            all.Add(new(U(s + 0x42) - 0x8ACF & 0xFFFF, (short)U(s + 0x3C), (short)U(s), (short)U(s + 2), Edge(8), Edge(10), Edge(12), Edge(14), B(0x3E), B(0x3F), B(0x54), B(0x5C), B(0x62), B(0x63), U(s + 0x4E), U(s + 0x50), U(s + 0x4C), U(s + 0x4A), T(s + 0x18), T(s + 0x1C),
                Step(segment, U(s + 0x36), U(s + 0x3A), U(s + 0x38)), U(s + 0x46), B(0x57), B(0x55), (U(s + 0x2C) | U(s + 0x2E)) != 0));
        }
        return all;
    }

    /// <summary>A time as it is counted from now. Small ones were never a time of the clock: a step that was only just begun has its interval there.</summary>
    public static uint Since(uint time, uint now) => time < 1000 ? time : time - now;

    static int Step(byte[] segment, int start, int end, int step) =>
        step == 0 ? -1 : start <= step && step < end && end <= segment.Length ? Engine.SpriteLayer.StepNumber(segment[start..end], step - start, true) : -2;

    /// <summary>The steps of a sprite's path, the current one marked.</summary>
    public string Path(int index)
    {
        int U(int at) => BitConverter.ToUInt16(original.Read(_base + at, 2));
        int s = U(_layer + List + 2 * index), start = U(s + 0x36), end = U(s + 0x3A), step = U(s + 0x38);
        if (step == 0 || end <= start) return "no path";
        try { return Engine.SpriteLayer.DescribePath(original.Read(_base + start, end - start), step - start); } catch (Exception e) when (e is Vm.ScriptErrorException or ArgumentException) { return e.Message; }
    }

    byte[]? ReadPart()
    {
        for (int size = 0x10000 - (int)(_base & 0xFFF); size > 0x1000; size -= 0x1000) if (GameMemory.ReadFrom(process, _base, size) is { } b) return b; // up to the end of a page
        return null;
    }
}
