using UnitSport.Terrain.Format;

namespace UnitSport.ShootingRange;

/// <summary>
/// The ground a real range keeps clear of the data's trees (#2407, stage 2, no Godot): one rectangle per row in the range's own frame, from
/// <see cref="Behind"/> m behind the targets (the butt) to the firing line along the whole line of fire (the Schussschneise), its width the lanes plus
/// <see cref="Side"/> m each side. A row of unknown facing clears a band round the targets only. Read where a tile's or leaf's trees are decoded
/// (<c>StadiumClip.Trees</c>, <c>StadiumLeaves.Clip</c>: the seam stadiums use), so every peer, the server too, sees the same trees.
/// </summary>
public static class RangeClearing
{
    /// <summary>How far behind the target line the butt reaches (its front 0.55 m, the wall, the crown and the back slope): 9 m.</summary>
    public const double Behind = 9;

    /// <summary>The clearing's margin either side of the outermost lanes, m.</summary>
    public const double Side = 1.5;

    /// <summary>One rectangle: its corners on the Earth and in LV95 (E, N), and the box of the latter.</summary>
    public sealed class Zone
    {
        public required EcefPos[] Corners { get; init; }

        /// <summary>The corners in LV95 (X east, Y north), what the flat world's tiles are keyed by: the one place the zone knows it.</summary>
        public required (double X, double Y)[] Flat { get; init; }

        /// <summary>Whether the zone's box reaches a tile.</summary>
        public bool Touches(TileId id)
        {
            double x0 = Flat.Min(p => p.X), x1 = Flat.Max(p => p.X), y0 = Flat.Min(p => p.Y), y1 = Flat.Max(p => p.Y);
            return id.Touches(x0, y0, x1, y1);
        }

        /// <summary>Whether a flat-world point (X east, Y north, LV95 m) lies inside (even-odd).</summary>
        public bool Contains(double x, double y)
        {
            bool inside = false;
            for (int i = 0, j = Flat.Length - 1; i < Flat.Length; j = i++)
            {
                var (a, b) = (Flat[i], Flat[j]);
                if ((a.Y > y) != (b.Y > y) && x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
            }
            return inside;
        }
    }

    private static readonly Lazy<Zone[]> Loaded = new(Build, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Every row's zone, in the list's order.</summary>
    public static IReadOnlyList<Zone> Zones => Loaded.Value;

    /// <summary>The rectangle of a layout, in the range's frame: X from the outermost lane's edge less <see cref="Side"/>, Z from -<see cref="Behind"/> to the firing line (6 m the other way when there is none).</summary>
    public static (double X0, double X1, double Z0, double Z1) Rectangle(RangeLayout l)
    {
        double x0 = l.Lanes[0].Target.X - l.PitchM / 2 - Side, x1 = l.Lanes[^1].Target.X + l.PitchM / 2 + Side;
        if (l.BothSides) return (x0, x1, -6, 6);
        double z1 = l.FiringLine is { } f ? Math.Max(f.A.Z, f.B.Z) : 6;
        return (x0, x1, -Behind, z1);
    }

    private static Zone[] Build() => ShootingRanges.List.Select(Of).ToArray();

    /// <summary>The zone of one row.</summary>
    public static Zone Of(ShootingRangeRecord row)
    {
        var l = RangeLayout.Of(row);
        var (x0, x1, z0, z1) = Rectangle(l);
        var corners = new[] { l.ToEcef(new(x0, 0, z0)), l.ToEcef(new(x1, 0, z0)), l.ToEcef(new(x1, 0, z1)), l.ToEcef(new(x0, 0, z1)) };
        var flat = corners.Select(c => { var (e, n, _) = SwissGeodesy.FromWgs84(Ellipsoid.Wgs84.ToGeodetic(c)); return (X: e, Y: n); }).ToArray();
        return new Zone { Corners = corners, Flat = flat };
    }

    /// <summary>Whether a flat-world point is inside any range's zone.</summary>
    public static bool InsideAny(double x, double y)
    {
        foreach (var z in Zones)
            if (z.Contains(x, y)) return true;
        return false;
    }

    /// <summary>The zones whose rectangle lies within <paramref name="radiusM"/> of an Earth position (a leaf's anchor), for a leaf's trees.</summary>
    public static List<Zone> Near(EcefPos p, double radiusM)
    {
        var found = new List<Zone>();
        foreach (var z in Zones)
            if (z.Corners[0].DistanceTo(p) <= radiusM + 500 || z.Corners[2].DistanceTo(p) <= radiusM + 500) found.Add(z);
        return found;
    }
}
