using UnitSport.Terrain.Format;

namespace UnitSport.ShootingRange;

/// <summary>
/// The real shooting ranges (#2407): every swissTLM3D target line with the firing line facing it, from
/// <c>shooting_ranges.tsv.gz</c> (written by <c>TerrainPreprocessor --shooting-ranges</c>, embedded in the game assembly), so
/// the list is there before the first tile and the same on the server and every client. Rows are found by their Earth
/// position (the leaf holding the target line's or the firing line's middle), never by an LV95 tile. Sources, method, numbers
/// and how to regenerate: <c>docs/notes/terrain/shooting-ranges.md</c>.
/// </summary>
public static class ShootingRanges
{
    /// <summary>The embedded list's resource name (<c>UnitSportSwitzerland.csproj</c>).</summary>
    public const string ResourceName = "shooting_ranges.tsv.gz";

    /// <summary>The widest search <see cref="Near"/> takes, m: a level-14 leaf is about 610 m a side and the nine round a point cover 550 m of lines up to 100 m long.</summary>
    public const double MaxRadius = 500;

    private static readonly Lazy<Index> Loaded = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Every row, sorted as the file is (by the first target end's E, N and id). Empty if the resource is missing.</summary>
    public static IReadOnlyList<ShootingRangeRecord> List => Loaded.Value.Rows;

    /// <summary>The rows of one facility (<see cref="ShootingRangeRecord.Facility"/>): its target lines of every distance. Empty for an unknown id.</summary>
    public static IReadOnlyList<ShootingRangeRecord> Facility(string facilityId) =>
        Loaded.Value.ByFacility.TryGetValue(facilityId, out var rows) ? rows : Array.Empty<ShootingRangeRecord>();

    /// <summary>
    /// The rows standing round a row, whatever facility they are filed under, itself among them: those whose ground (a circle round the target and firing lines' ends with
    /// <see cref="AroundMargin"/> for butts and steps) meets its own. The 300 m range of a place is often a facility of its own beside its 50 and 25 m ones, so what stands in a line
    /// of fire is found by where it stands. In the list's order, so every peer reads the same.
    /// </summary>
    public static IReadOnlyList<ShootingRangeRecord> Around(ShootingRangeRecord row) => Around(row, Loaded.Value.Rows, Loaded.Value.Circles);

    /// <summary>As <see cref="Around(ShootingRangeRecord)"/> among the rows given, their <see cref="Circle"/>s beside them.</summary>
    public static IReadOnlyList<ShootingRangeRecord> Around(ShootingRangeRecord row, IReadOnlyList<ShootingRangeRecord> rows, IReadOnlyList<(EcefPos Centre, double Radius)> circles)
    {
        var mine = Circle(row);
        var found = new List<ShootingRangeRecord>();
        for (int i = 0; i < rows.Count; i++)
            if (circles[i].Centre.DistanceTo(mine.Centre) <= circles[i].Radius + mine.Radius) found.Add(rows[i]);
        return found;
    }

    /// <summary>What a range's butt, steps and canopy reach past its lines' ends, m.</summary>
    public const double AroundMargin = 12;

    /// <summary>The circle round a row's lines: centre and radius, m.</summary>
    public static (EcefPos Centre, double Radius) Circle(ShootingRangeRecord row)
    {
        var points = new[] { row.TargetA, row.TargetB, row.FiringA ?? row.TargetA, row.FiringB ?? row.TargetB }.Select(p => p.Geo.ToEcef()).ToArray();
        var c = new EcefPos(points.Average(p => p.X), points.Average(p => p.Y), points.Average(p => p.Z));
        return (c, points.Max(p => p.DistanceTo(c)) + AroundMargin);
    }

    /// <summary>
    /// The rows whose target line or firing line passes within <paramref name="radiusM"/> of an Earth position, nearest first
    /// (then by id). Found through the leaves round the position, never by scanning every row.
    /// </summary>
    public static List<ShootingRangeRecord> Near(EcefPos p, double radiusM)
    {
        if (!(radiusM >= 0 && radiusM <= MaxRadius)) throw new ArgumentOutOfRangeException(nameof(radiusM), radiusM, $"0..{MaxRadius} m");
        var index = Loaded.Value;
        var key = CubeKey.FromEcef(p, Core.CelestialBody.EarthLeafLevel);
        var found = new SortedSet<(double Distance, int Row)>();
        var seen = new HashSet<int>();
        foreach (var k in key.Neighbours().Prepend(key))
        {
            if (!index.ByLeaf.TryGetValue(k, out var cell)) continue;
            foreach (int i in cell)
            {
                if (!seen.Add(i)) continue;
                var r = index.Rows[i];
                double d = Distance(p, r.TargetA, r.TargetB);
                if (r.FiringA is { } fa && r.FiringB is { } fb) d = Math.Min(d, Distance(p, fa, fb));
                if (d <= radiusM) found.Add((d, i));
            }
        }
        return found.Select(x => index.Rows[x.Row]).ToList();
    }

    /// <summary>The distance from a position to the segment between two points, in a straight line through the Earth (metres).</summary>
    public static double Distance(EcefPos p, ShootingPoint a, ShootingPoint b)
    {
        var pa = a.Geo.ToEcef();
        var ab = b.Geo.ToEcef() - pa;
        var ap = p - pa;
        double l2 = ab.X * ab.X + ab.Y * ab.Y + ab.Z * ab.Z;
        double u = l2 < 1e-9 ? 0 : Math.Clamp((ap.X * ab.X + ap.Y * ab.Y + ap.Z * ab.Z) / l2, 0, 1);
        double dx = ap.X - u * ab.X, dy = ap.Y - u * ab.Y, dz = ap.Z - u * ab.Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    /// <summary>Rows from a stream in the file's format (the checks' and tests' own).</summary>
    internal static Index Parse(Stream s) => new(ShootingRangeFormat.Read(s));

    internal sealed class Index
    {
        public readonly List<ShootingRangeRecord> Rows;
        public readonly Dictionary<CubeKey, int[]> ByLeaf;
        public readonly Dictionary<string, ShootingRangeRecord[]> ByFacility;
        public readonly (EcefPos Centre, double Radius)[] Circles;

        public Index(List<ShootingRangeRecord> rows)
        {
            Rows = rows;
            // a row stands in the leaf of its target line's middle and, when resolved, of its firing line's
            var cells = new Dictionary<CubeKey, List<int>>();
            for (int i = 0; i < rows.Count; i++)
            {
                Add(cells, Mid(rows[i].TargetA, rows[i].TargetB), i);
                if (rows[i].FiringA is { } a && rows[i].FiringB is { } b) Add(cells, Mid(a, b), i);
            }
            ByLeaf = cells.ToDictionary(c => c.Key, c => c.Value.ToArray());
            Circles = rows.Select(Circle).ToArray();
            ByFacility = rows.GroupBy(r => r.Facility).ToDictionary(g => g.Key, g => g.ToArray());
        }

        private static (double Lat, double Lon) Mid(ShootingPoint a, ShootingPoint b) => ((a.Geo.Lat + b.Geo.Lat) / 2, (a.Geo.Lon + b.Geo.Lon) / 2);

        private static void Add(Dictionary<CubeKey, List<int>> cells, (double Lat, double Lon) m, int row)
        {
            var key = CubeKey.FromLatLon(m.Lat, m.Lon, Core.CelestialBody.EarthLeafLevel);
            if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<int>();
            if (list.Count == 0 || list[^1] != row) list.Add(row);
        }
    }

    private static Index Load()
    {
        using var s = typeof(ShootingRanges).Assembly.GetManifestResourceStream(ResourceName);
        // a build without the file has no ranges; a file that does not parse is a build error, thrown to the first caller
        return s == null ? new Index(new List<ShootingRangeRecord>()) : Parse(s);
    }
}
