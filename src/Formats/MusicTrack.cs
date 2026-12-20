using System.Buffers.Binary;

namespace ArcadeAmerica.Formats;

/// <summary>
/// Type 4: 6 bytes of header (u32 size of the rest, u16 id), then 4 bytes per entry. An entry with any of its top four bits set is a
/// pause of so many milliseconds (the top bit does not count); any other is a MIDI message, status first (aud 1B38).
/// </summary>
public sealed record MusicTrack(IReadOnlyList<MusicEvent> Events, int Milliseconds)
{
    const int HeaderSize = 6, ShortestPause = 3;

    public static MusicTrack Read(ReadOnlySpan<byte> data)
    {
        int size = BinaryPrimitives.ReadInt32LittleEndian(data);
        if (size != data.Length - HeaderSize || size % 4 != 0) throw new InvalidDataException("unexpected music layout");
        var events = new List<MusicEvent>();
        int time = 0;
        for (int at = HeaderSize; at < data.Length; at += 4)
        {
            uint entry = BinaryPrimitives.ReadUInt32LittleEndian(data[at..]);
            if ((entry & 0xF000_0000) == 0) { events.Add(new MusicEvent(time, (int)entry)); continue; }
            int pause = (int)(entry & 0x7FFF_FFFF);
            if (pause != 0) time += Math.Max(pause, ShortestPause); // the original's timer takes nothing shorter
        }
        return new MusicTrack(events, time);
    }
}

/// <summary>A MIDI message, packed as Windows takes it: status in the low byte, then two data bytes.</summary>
public readonly record struct MusicEvent(int Time, int Message);
