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
        public required (double E, double N)[] Lv95 { get; init; }
        public required (double MinE, double MinN, double MaxE, double MaxN) Box { get; init; }

        /// <summary>Whether an LV95 point lies inside (even-odd, in LV95 metres).</summary>
        public bool Contains(double e, double n)
        {
            if (e < Box.MinE || e > Box.MaxE || n < Box.MinN || n > Box.MaxN) return false;
            bool inside = false;
            for (int i = 0, j = Lv95.Length - 1; i < Lv95.Length; j = i++)
            {
                var (a, b) = (Lv95[i], Lv95[j]);
                if ((a.N > n) != (b.N > n) && e < (b.E - a.E) * (n - a.N) / (b.N - a.N) + a.E) inside = !inside;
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
        var lv = corners.Select(c => SwissGeodesy.FromWgs84(Ellipsoid.Wgs84.ToGeodetic(c))).Select(p => (p.E, p.N)).ToArray();
        return new Zone
        {
            Corners = corners,
            Lv95 = lv,
            Box = (lv.Min(p => p.E), lv.Min(p => p.N), lv.Max(p => p.E), lv.Max(p => p.N)),
        };
    }

    /// <summary>Whether an LV95 point is inside any range's zone.</summary>
    public static bool InsideAny(double e, double n)
    {
        foreach (var z in Zones)
            if (z.Contains(e, n)) return true;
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
