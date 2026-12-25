using System.Buffers.Binary;

namespace ArcadeAmerica.Formats;

public enum NibbleOrder { LowFirst, HighFirst }

/// <summary>An IMA ADPCM clip: 28 bytes of header, then two samples per byte.</summary>
public sealed record SoundClip(int SampleRate, int Channels, byte[] Encoded)
{
    const int HeaderSize = 28, MixMark = 5, PriorityMark = 8, WaveFormat = 12;

    /// <summary>Plays together with others. A clip without this mark ends every other one without it.</summary>
    public bool Mixes { get; init; }
    /// <summary>A clip is not started while one with a higher number plays.</summary>
    public int Priority { get; init; }

    /// <summary>
    /// Somebody talks. The files do not say so; this is our reading of their marks, only for the engine's own "Speech" option (Hypothesis,
    /// seen in Alcatraz): whoever talks has a priority of 100 or more and is not to be interrupted by the effects, which have 0, 1 or 50.
    /// Three clips that play over others with priority 0 are talk over a scene, the ghosts in the opening of Alcatraz among them.
    /// </summary>
    public bool IsSpeech => Priority >= 100 || Mixes && Priority == 0;

    // Verified: the original's decoder takes the low nibble first, and the listening check (roadmap M1a) confirmed it.
    public const NibbleOrder OriginalOrder = NibbleOrder.LowFirst;

    static readonly int[] Steps =
    [
        7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143, 157, 173,
        190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066,
        2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818,
        18500, 20350, 22385, 24623, 27086, 29794, 32767,
    ];
    static readonly int[] IndexChange = [-1, -1, -1, -1, 2, 4, 6, 8];

    public static SoundClip Read(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadInt32LittleEndian(data[(WaveFormat + 4)..]) <= 0 ? throw new InvalidDataException("a sound without a sample rate") : new(
        BinaryPrimitives.ReadInt32LittleEndian(data[(WaveFormat + 4)..]), BinaryPrimitives.ReadUInt16LittleEndian(data[(WaveFormat + 2)..]), data[HeaderSize..].ToArray())
    {
        Mixes = data[MixMark] != 0,
        Priority = BinaryPrimitives.ReadUInt16LittleEndian(data[PriorityMark..]),
    };

    public double Milliseconds => Encoded.Length * 2000.0 / SampleRate;

    public short[] Decode(NibbleOrder order = OriginalOrder)
    {
        var samples = new short[Encoded.Length * 2];
        int value = 0, index = 0, at = 0;
        foreach (byte b in Encoded)
        {
            int low = b & 15, high = b >> 4;
            Next(order == NibbleOrder.LowFirst ? low : high);
            Next(order == NibbleOrder.LowFirst ? high : low);
        }
        return samples;

        void Next(int n)
        {
            int step = Steps[index], change = step >> 3;
            if ((n & 4) != 0) change += step;
            if ((n & 2) != 0) change += step >> 1;
            if ((n & 1) != 0) change += step >> 2;
            value = Math.Clamp((n & 8) != 0 ? value - change : value + change, short.MinValue, short.MaxValue);
            index = Math.Clamp(index + IndexChange[n & 7], 0, Steps.Length - 1);
            samples[at++] = (short)value;
        }
    }
}
