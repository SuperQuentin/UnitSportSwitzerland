using System.Buffers.Binary;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Bounded reader of a GeoPackage polygon blob (#3565): unlike <see cref="GeoPackageReader.ParsePolygons"/> it keeps
/// holes, strokes the survey's arcs and trusts no count in the file. Anything wrong throws
/// <see cref="InvalidDataException"/>; nothing of a bad feature is used.
/// </summary>
public static class CadastreGeometry
{
    // LV95, with room around Switzerland
    public const double MinE = 2_480_000, MaxE = 2_840_000, MinN = 1_070_000, MaxN = 1_300_000;

    public const int MaxParts = 1_000, MaxRings = 5_000, MaxPoints = 500_000;

    private const double ArcTolerance = 0.1;   // metres between an arc and its chords

    private ref struct Wkb
    {
        public ReadOnlySpan<byte> Data;
        public int At, Points, Stroked;

        private ReadOnlySpan<byte> Take(int n)
        {
            if (n > Data.Length - At) throw new InvalidDataException("truncated geometry");
            var s = Data.Slice(At, n);
            At += n;
            return s;
        }

        /// <summary>The byte order and type of the next geometry.</summary>
        public (uint Type, int Dims, bool Little) Header()
        {
            byte order = Take(1)[0];
            if (order > 1) throw new InvalidDataException("bad byte order");
            bool little = order == 1;
            uint type = U32(little);
            bool z = (type & 0x80000000) != 0, m = (type & 0x40000000) != 0;
            type &= 0x3FFFFFFF;   // an embedded SRID (0x20000000) stays set, and no type matches it
            z |= type / 1000 is 1 or 3;
            m |= type / 1000 is 2 or 3;
            if (type >= 4000) throw new InvalidDataException("unsupported geometry type");
            return (type % 1000, 2 + (z ? 1 : 0) + (m ? 1 : 0), little);
        }

        public uint U32(bool little) =>
            little ? BinaryPrimitives.ReadUInt32LittleEndian(Take(4)) : BinaryPrimitives.ReadUInt32BigEndian(Take(4));

        private double F64(bool little) =>
            little ? BinaryPrimitives.ReadDoubleLittleEndian(Take(8)) : BinaryPrimitives.ReadDoubleBigEndian(Take(8));

        public int Count(bool little, int max, string what)
        {
            uint n = U32(little);
            return n <= (uint)max ? (int)n : throw new InvalidDataException($"too many {what}");
        }

        public (double E, double N)[] PointList(bool little, int dims)
        {
            int n = Count(little, MaxPoints - Points, "points");
            if ((long)n * dims * 8 > Data.Length - At) throw new InvalidDataException("truncated geometry");
            var points = new (double E, double N)[n];
            for (int i = 0; i < n; i++)
            {
                points[i] = Checked(F64(little), F64(little));
                Take((dims - 2) * 8);
            }
            Points += n;
            return points;
        }
    }

    private static (double E, double N) Checked(double e, double n) =>
        e is >= MinE and <= MaxE && n is >= MinN and <= MaxN   // false for NaN and infinities
            ? (e, n) : throw new InvalidDataException("coordinate outside LV95");

    /// <summary>The polygons of a blob, each as outer ring then holes, in the SRS <paramref name="srsId"/>.</summary>
    public static List<(double E, double N)[][]> Parse(byte[] blob, int srsId)
    {
        if (blob.Length < 8 || blob[0] != 'G' || blob[1] != 'P') throw new InvalidDataException("not a GeoPackage geometry");
        byte flags = blob[3];
        int srs = (flags & 1) != 0
            ? BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(4))
            : BinaryPrimitives.ReadInt32BigEndian(blob.AsSpan(4));
        if (srs != srsId) throw new InvalidDataException("geometry in another SRS than its layer");
        int envelope = ((flags >> 1) & 7) switch
        {
            0 => 0, 1 => 32, 2 or 3 => 48, 4 => 64,
            _ => throw new InvalidDataException("bad envelope"),
        };
        var into = new List<(double E, double N)[][]>();
        if ((flags & 0x10) != 0) return into;   // an empty geometry
        if (8 + envelope > blob.Length) throw new InvalidDataException("truncated geometry");
        var wkb = new Wkb { Data = blob.AsSpan(8 + envelope) };
        ReadSurface(ref wkb, into, 0);
        return into;
    }

    private static void ReadSurface(ref Wkb wkb, List<(double E, double N)[][]> into, int depth)
    {
        var (type, dims, little) = wkb.Header();
        switch (type)
        {
            case 3:    // Polygon
            case 10:   // CurvePolygon: every ring is a geometry of its own
            {
                int count = wkb.Count(little, MaxRings, "rings");
                if (count == 0) return;
                if (into.Count >= MaxParts) throw new InvalidDataException("too many parts");
                var rings = new List<(double E, double N)[]>();
                for (int i = 0; i < count; i++)
                {
                    var ring = type == 3 ? wkb.PointList(little, dims) : ReadCurve(ref wkb, true);
                    if (ring.Length < 4) throw new InvalidDataException("ring with fewer than 4 points");
                    // arcs add points the file does not hold, so the chords are capped too
                    if ((wkb.Stroked += ring.Length) > MaxPoints) throw new InvalidDataException("too many points");
                    rings.Add(ring);
                }
                into.Add(rings.ToArray());
                break;
            }

            case 6:    // MultiPolygon
            case 7:    // GeometryCollection
            case 12:   // MultiSurface
            {
                if (depth >= 2) throw new InvalidDataException("geometry nested too deep");
                int count = wkb.Count(little, MaxParts, "parts");
                for (int i = 0; i < count; i++) ReadSurface(ref wkb, into, depth + 1);
                break;
            }

            default:
                throw new InvalidDataException("not a polygon");
        }
    }

    /// <summary>A ring of a curve polygon: a line string, a circular string, or (once) a compound of both.</summary>
    private static (double E, double N)[] ReadCurve(ref Wkb wkb, bool compound)
    {
        var (type, dims, little) = wkb.Header();
        switch (type)
        {
            case 2: return wkb.PointList(little, dims);
            case 8: return Stroke(wkb.PointList(little, dims));
            case 9 when compound:
            {
                int count = wkb.Count(little, MaxRings, "curve pieces");
                var points = new List<(double E, double N)>();
                for (int i = 0; i < count; i++)
                {
                    var piece = ReadCurve(ref wkb, false);
                    int from = points.Count > 0 && piece.Length > 0 && points[^1] == piece[0] ? 1 : 0;
                    for (int j = from; j < piece.Length; j++) points.Add(piece[j]);
                    if (points.Count > MaxPoints) throw new InvalidDataException("too many points");
                }
                return points.ToArray();
            }
            default:
                throw new InvalidDataException("unsupported curve");
        }
    }

    /// <summary>A circular string (start, middle, end, middle, end, ...) as chords.</summary>
    private static (double E, double N)[] Stroke((double E, double N)[] arcs)
    {
        if (arcs.Length < 3 || arcs.Length % 2 == 0) throw new InvalidDataException("bad circular string");
        var points = new List<(double E, double N)> { arcs[0] };
        for (int i = 0; i + 2 < arcs.Length; i += 2)
        {
            var (a, b, c) = (arcs[i], arcs[i + 1], arcs[i + 2]);
            // the circle through the three, relative to the start
            double bx = b.E - a.E, by = b.N - a.N, cx = c.E - a.E, cy = c.N - a.N;
            double cross = bx * cy - by * cx;
            bool full = a == c && a != b;
            if (!full && Math.Abs(cross) < 1e-6)
            {
                points.Add(b);
                points.Add(c);
                continue;
            }
            double ux = bx / 2, uy = by / 2;
            if (!full)
            {
                double b2 = bx * bx + by * by, c2 = cx * cx + cy * cy;
                ux = (cy * b2 - by * c2) / (2 * cross);
                uy = (bx * c2 - cx * b2) / (2 * cross);
            }
            double radius = Math.Sqrt(ux * ux + uy * uy);
            double start = Math.Atan2(-uy, -ux), sweep = Math.Atan2(cy - uy, cx - ux) - start;
            if (full) sweep = Math.Tau;
            else if (cross > 0 && sweep <= 0) sweep += Math.Tau;
            else if (cross < 0 && sweep >= 0) sweep -= Math.Tau;
            double step = 2 * Math.Acos(Math.Max(-1, 1 - ArcTolerance / radius));
            int n = step > 0 ? (int)Math.Clamp(Math.Ceiling(Math.Abs(sweep) / step), 2, 256) : 256;
            for (int k = 1; k < n; k++)
            {
                double at = start + sweep * k / n;
                points.Add(Checked(a.E + ux + radius * Math.Cos(at), a.N + uy + radius * Math.Sin(at)));
            }
            points.Add(c);
            if (points.Count > MaxPoints) throw new InvalidDataException("too many points");
        }
        return points.ToArray();
    }
}
