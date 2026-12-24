using System.Buffers.Binary;
using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Engine;

/// <summary>
/// Whether visible pixels of two pictures lie on each other, with the original's faults, which games of skill feel (spr 234B):
/// a mirrored picture is looked at in the right part but not turned round, and between two packed pictures columns are lost at the
/// right edge, or one picture slips a column, when a transparent stretch is skipped.
/// </summary>
static class PixelTest
{
    /// <summary>One of the two: where the common part begins in it, as it is shown.</summary>
    public readonly record struct Side(Bitmap8 Picture, int Left, int Top, bool MirrorX, bool MirrorY)
    {
        /// <summary>The same in the picture as it is stored.</summary>
        public (int X, int Y) Stored(int width, int height) => (MirrorX ? Picture.Width - Left - width : Left, MirrorY ? Picture.Height - Top - height : Top);
    }

    public static bool Meet(Side a, Side b, int width, int height)
    {
        if (width == 0 || height == 0) return false;
        var (ax, ay) = a.Stored(width, height);
        var (bx, by) = b.Stored(width, height);
        bool packed = a.Picture.IsPacked && b.Picture.IsPacked;
        for (int row = height - 1; row >= 0; row--)
            if (packed ? PackedRowsMeet(a.Picture, ax, ay + row, b.Picture, bx, by + row, width) : RowsMeet(a.Picture, ax, ay + row, b.Picture, bx, by + row, width)) return true;
        return false;
    }

    static bool RowsMeet(Bitmap8 a, int ax, int ay, Bitmap8 b, int bx, int by, int width)
    {
        var p = a.Pixels.AsSpan(ay * a.Width + ax, width);
        var q = b.Pixels.AsSpan(by * b.Width + bx, width);
        for (int i = 0; i < width; i++) if (p[i] != 0 && q[i] != 0) return true;
        return false;
    }

    /// <summary>A place in a packed row: in a stretch of one colour, or of single pixels.</summary>
    ref struct Reader(ReadOnlySpan<byte> data, int at)
    {
        readonly ReadOnlySpan<byte> _data = data;
        int _at = at;
        byte _left;
        bool _single;

        byte Next() => (uint)_at < (uint)_data.Length ? _data[_at++] : (byte)0;
        public readonly byte Colour => (uint)_at < (uint)_data.Length ? _data[_at] : (byte)0;
        public readonly bool IsClearStretch => !_single && Colour == 0;
        public readonly int Left => _left;

        public void Fetch()
        {
            byte n = Next();
            _single = n > 0x7F;
            _left = !_single ? n : n == 0xFF ? Next() : (byte)(n ^ 0xFF);
        }

        /// <summary>Past a stretch altogether; the next one is not read yet.</summary>
        public void Leave() => _at++;

        /// <summary>Goes on by so many pixels, from the beginning of a stretch that was just read or from inside one.</summary>
        public bool Skip(int count, bool first)
        {
            for (int tries = 0; tries < 4096; tries++)
            {
                if (first) Fetch();
                first = true;
                _at += _single ? _left : 1;
                count -= _left;
                if (count >= 0) continue;
                _at += _single ? count : -1;
                _left = (byte)-count;
                return true;
            }
            return false; // the original would never come back
        }

        /// <summary>Takes one pixel.</summary>
        public byte Take()
        {
            byte colour = Colour;
            if (_single) _at++;
            if (--_left != 0) return colour;
            if (!_single) _at++;
            Fetch();
            return colour;
        }
    }

    static bool PackedRowsMeet(Bitmap8 a, int ax, int ay, Bitmap8 b, int bx, int by, int width)
    {
        Reader p = Row(a, ay), q = Row(b, by);
        if (!p.Skip(ax, true) || !q.Skip(bx, true)) return false;
        for (int left = width; --left >= 0;)
        {
            if (q.IsClearStretch)
            {
                int clear = q.Left;
                left -= clear;
                if (left <= 0) return false;
                q.Leave();
                if (!p.Skip(clear, false)) return false;
                q.Fetch();
                continue;
            }
            byte colour = q.Take();
            if (p.IsClearStretch)
            {
                int clear = p.Left;
                left -= clear;
                if (left <= 0) return false;
                p.Leave();
                if (!q.Skip(clear, false)) return false; // q has gone on by one already
                p.Fetch();
                continue;
            }
            if (p.Take() != 0 && colour != 0) return true;
        }
        return false;
    }

    static Reader Row(Bitmap8 b, int y) => new(b.Packed.Span, BinaryPrimitives.ReadUInt16LittleEndian(b.Packed.Span[(2 * y)..]));
}
