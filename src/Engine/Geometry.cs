namespace ArcadeAmerica.Engine;

/// <summary>The original's whole-number geometry. Angles are tenths of a degree: 0 down, 900 right, 1800 up, 2700 left.</summary>
public static class Geometry
{
    const int FullTurn = 3600, RightAngle = 900, TangentScale = 10000;
    /// <summary>The original's constant for radians to tenths of a degree (ARCADU02 data 269E). Exact would be 572.9578.</summary>
    const double AngleFactor = 572.9746936176986;

    /// <summary>Point i of n on a straight line (spr 3F34).</summary>
    public static (short X, short Y) OnLine(int i, int steps, short x0, short y0, short x1, short y1)
    {
        int Between(short from, short to) { int d = (short)(to - from) * i, half = steps / 2; return from + (d < 0 ? (d - half) / steps : (d + half) / steps); }
        return ((short)Between(x0, x1), (short)Between(y0, y1));
    }

    /// <summary>Point i of n on a curve that passes through the first point halfway and ends at the second (spr 1754).</summary>
    public static (short X, short Y) OnCurve(int i, int steps, short x0, short y0, short x1, short y1, short x2, short y2)
    {
        int t = ((i << 10) + steps / 2) / steps;
        int Between(short from, short through, short to)
        {
            int middle = (short)(through - from), end = (short)(to - from);
            return from + (short)(((long)(t * (0x400 - t)) * (short)(4 * middle - end) + (long)(t * t) * end) >> 20);
        }
        return ((short)Between(x0, x1, x2), (short)Between(y0, y1, y2));
    }

    /// <summary>The distance between two points, without its fraction (utl 1004).</summary>
    public static short Distance(short x0, short y0, short x1, short y1)
    {
        int dx = (short)(x0 - x1), dy = (short)(y0 - y1);
        return (short)Math.Sqrt(unchecked(dx * dx + dy * dy));
    }

    public static int NormalizeAngle(int angle) => (angle % FullTurn + FullTurn) % FullTurn; // utl D84

    /// <summary>The direction from (0, 0) to a point (utl D0E).</summary>
    public static int AngleTo(int dx, int dy)
    {
        int angle = (short)(Math.Atan2(dx, dy) * AngleFactor);
        return angle < 0 ? angle + FullTurn : angle;
    }

    /// <summary>The place where a ray leaves a box that it starts in (exe 73B0, 6E44).</summary>
    public static (short X, short Y) RayToEdge(short x, short y, int angle, Box box)
    {
        box = new Box(Math.Min(box.Left, box.Right), Math.Min(box.Top, box.Bottom), Math.Max(box.Left, box.Right), Math.Max(box.Top, box.Bottom));
        (int px, int py) = (Math.Clamp((int)x, box.Left, box.Right), Math.Clamp((int)y, box.Top, box.Bottom));
        (int ex, int ey) = Leave(px, py, NormalizeAngle(angle), box);
        return ((short)Math.Clamp(ex, box.Left, box.Right), (short)Math.Clamp(ey, box.Top, box.Bottom));
    }

    static (int X, int Y) Leave(int x, int y, int angle, Box box) // 6E44
    {
        switch (angle)
        {
            case 0: return (x, box.Bottom);
            case RightAngle: return (box.Right, y);
            case 2 * RightAngle: return (x, box.Top);
            case 3 * RightAngle: return (box.Left, y);
        }
        int quarter = angle / RightAngle;
        int cornerX = quarter <= 1 ? box.Right : box.Left, cornerY = quarter is 1 or 2 ? box.Top : box.Bottom;
        int dx = cornerX - x, dy = cornerY - y;
        if (dx == 0 && dy == 0) return (x, y);
        int corner = AngleTo(dx, dy);
        if (corner == angle) return (cornerX, cornerY);
        bool upright = corner < angle; // the ray leaves through the left or right side
        int rest = angle % RightAngle;
        if (quarter is 1 or 3)
        {
            upright = !upright;
            if (!upright) rest = RightAngle - rest;
            (dx, dy) = (-dx, -dy);
        }
        else if (upright) rest = RightAngle - rest;
        long tangent = (long)Math.Round(Math.Tan(rest * Math.PI / (2 * RightAngle)) * TangentScale);
        int Share(int length) { long v = unchecked((int)(length * tangent)); return (short)((v + (v > 0 ? TangentScale / 2 : -TangentScale / 2)) / TangentScale); }
        return upright ? (cornerX, y + Share(dx)) : (x + Share(dy), cornerY);
    }
}
