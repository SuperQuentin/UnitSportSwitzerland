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

    /// <summary>The clearing's margin either side of the outermost lanes, m: the butt's 2 m overhang and its sloped end.</summary>
    public const double Side = 5;

    /// <summary>One rectangle: its corners on the Earth, and what tiles of the flat world it touches.</summary>
    public sealed class Zone
    {
        public required EcefPos[] Corners { get; init; }

        /// <summary>The corners in LV95 as east, north, east, north...: what a flat tile is asked (<see cref="TileId.Touches"/>, <see cref="TileId.Local"/>), nothing else reads them.</summary>
        public required double[] Lv95 { get; init; }

        /// <summary>Whether the zone's box reaches a tile.</summary>
        public bool Touches(TileId id)
        {
            double e0 = double.MaxValue, n0 = double.MaxValue, e1 = double.MinValue, n1 = double.MinValue;
            for (int i = 0; i < Lv95.Length; i += 2)
            {
                e0 = Math.Min(e0, Lv95[i]); e1 = Math.Max(e1, Lv95[i]);
                n0 = Math.Min(n0, Lv95[i + 1]); n1 = Math.Max(n1, Lv95[i + 1]);
            }
            return id.Touches(e0, n0, e1, n1);
        }

        /// <summary>The corners in a tile's own frame (x east, z south, metres from its north-west corner), for <c>StadiumClip.Inside</c> on the tile's local points: worked out once per tile.</summary>
        public (double X, double Z)[] Local(TileId id)
        {
            var local = new (double X, double Z)[Lv95.Length / 2];
            for (int i = 0; i < local.Length; i++) local[i] = id.Local(Lv95[2 * i], Lv95[2 * i + 1]);
            return local;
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

    private static Zone[] Build() => ShootingRanges.List.Select(r => Of(r)).ToArray();

    /// <summary>The zone of one row.</summary>
    public static Zone Of(ShootingRangeRecord row) => Of(row, 0);

    private static Zone Of(ShootingRangeRecord row, double grow)
    {
        var l = RangeLayout.Of(row);
        var (x0, x1, z0, z1) = Rectangle(l);
        (x0, x1, z0, z1) = (x0 - grow, x1 + grow, z0 - grow, z1 + grow);
        return Made([l.ToEcef(new(x0, 0, z0)), l.ToEcef(new(x1, 0, z0)), l.ToEcef(new(x1, 0, z1)), l.ToEcef(new(x0, 0, z1))]);
    }

    private static readonly Lazy<Zone[]> LoadedWalls = new(() => ShootingRanges.List.Where(r => r.ClearWalls).Select(WallsOf).OfType<Zone>().ToArray(), LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// The open lanes' ground of the rows whose line of fire a mapped wall crosses (the table's <c>walls</c> column, found by the sight pass): the walls of the road data are cut out there as
    /// a tile's roads are decoded (<c>StadiumClip.Walls</c>), on every peer.
    /// </summary>
    public static IReadOnlyList<Zone> WallZones => LoadedWalls.Value;

    /// <summary>The margin round the open lanes a wall is cut back to, m: more than half the thickest wall.</summary>
    public const double WallMargin = 0.6;

    /// <summary>The ground between a row's pads and its targets over its open lanes; null when it has none.</summary>
    public static Zone? WallsOf(ShootingRangeRecord row)
    {
        var l = RangeLayout.Of(row);
        var open = l.Lanes.Where(x => x.Firing != null && x.Shootable).ToList();
        if (open.Count == 0) return null;
        double half = l.PadWidthM / 2 + WallMargin, z1 = open.Max(x => x.Firing!.Value.Z) + RangeLayout.PadBehind + WallMargin;
        double t0 = open[0].Target.X - half, t1 = open[^1].Target.X + half, f0 = open[0].Firing!.Value.X - half, f1 = open[^1].Firing!.Value.X + half;
        return Made([l.ToEcef(new(t0, 0, 0)), l.ToEcef(new(t1, 0, 0)), l.ToEcef(new(f1, 0, z1)), l.ToEcef(new(f0, 0, z1))]);
    }

    private static Zone Made(EcefPos[] corners)
    {
        var lv95 = corners.SelectMany(c => { var (e, n, _) = SwissGeodesy.FromWgs84(Ellipsoid.Wgs84.ToGeodetic(c)); return new[] { e, n }; }).ToArray();
        return new Zone { Corners = corners, Lv95 = lv95 };
    }

    /// <summary>The zones whose rectangle lies within <paramref name="radiusM"/> of an Earth position (a leaf's anchor), for a leaf's trees.</summary>
    public static List<Zone> Near(EcefPos p, double radiusM) => Near(Zones, p, radiusM);

    /// <summary>As <see cref="Near(EcefPos, double)"/> for the wall zones.</summary>
    public static List<Zone> WallsNear(EcefPos p, double radiusM) => Near(WallZones, p, radiusM);

    /// <summary>How far a field cell's centre keeps from a range's ground, m: a field is drawn into the cells beside its own too, so a cell and a half (4 m cells), corner to corner.</summary>
    private const double CropMargin = 8.5;

    private static readonly Lazy<Zone[]> LoadedCrops = new(() => ShootingRanges.List.Select(r => Of(r, CropMargin)).ToArray(), LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Whether a field cell centred on a point of a tile's frame (X, Z) would grow onto a range's ground; null when no range is near the tile.</summary>
    public static Func<double, double, bool>? In(TileId id)
    {
        var zones = LoadedCrops.Value.Where(z => z.Touches(id)).Select(z => z.Local(id).Select(p => new Godot.Vector2((float)p.X, (float)p.Z)).ToArray()).ToList();
        return zones.Count == 0 ? null : (x, z) => zones.Any(q => UnitSport.Terrain.Stadiums.StadiumClip.Inside(q, new Godot.Vector2((float)x, (float)z)));
    }

    private static List<Zone> Near(IReadOnlyList<Zone> zones, EcefPos p, double radiusM)
    {
        var found = new List<Zone>();
        foreach (var z in zones)
            if (z.Corners[0].DistanceTo(p) <= radiusM + 500 || z.Corners[2].DistanceTo(p) <= radiusM + 500) found.Add(z);
        return found;
    }
}
