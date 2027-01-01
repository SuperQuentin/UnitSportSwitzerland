using Microsoft.Data.Sqlite;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Turns the exported swissBUILDINGS3D GeoPackage into per-tile .bldg files, joining the
/// GWR building register on the way.
///
/// The join is spatial, not by key: swissBUILDINGS3D 3.0 Beta declares an EGID field but
/// leaves it entirely null, so we match each solid against GWR building points falling
/// inside its footprint (~96% hit rate in testing).
/// </summary>
public sealed class BuildingExtractor
{
    /// <summary>
    /// Where the solids come from: the GeoPackage GDAL used to export, or the FileGDB itself
    /// (#537), read by <see cref="FileGdb"/>. Both yield the same thing — an OBJEKTART and the
    /// rings of one solid — so everything below this line is unaware of which it is.
    /// </summary>
    private readonly Func<double, double, double, double, IEnumerable<(string? Objektart, List<GeoPackageReader.Ring> Rings)>> _solids;
    private readonly List<GwrPoint> _gwr = new();
    private readonly Dictionary<(int, int), List<GwrPoint>> _gwrGrid = new();
    private const double GwrCellSize = 100.0;

    /// <summary>The register's raw periods (GBAUP) by EGID (#2775), beside the exact years; never folded into them.</summary>
    private readonly Dictionary<uint, ushort> _periods = new();

    /// <summary>The solids another record speaks for (<see cref="SolidRecord"/>, #3104): the EGID they carry to that record's.</summary>
    private readonly Dictionary<uint, uint> _spokenFor = new();

    /// <summary>The solids an old house stands under (<see cref="SolidRecord.OldestUnder"/>, #3151): their period is the first one.</summary>
    private readonly HashSet<uint> _oldUnder = new();

    /// <summary>The solids a house from before 1919 under their roof made old (#3151; the log).</summary>
    public int MadeOld { get; private set; }

    /// <summary>Whether an LV95 point is in a small place (<see cref="SolidRecord.OldShareSmallPlace"/>); null: every place is a town's.</summary>
    public Func<double, double, bool>? SmallPlace { get; set; }

    /// <summary>Where each solid with an old house under it is written, one CSV row (solid, record, old house, E, N, share, box area, year, period, made old); null: nowhere.</summary>
    public TextWriter? OldUnderLog { get; set; }
    public int SpokenFor { get; private set; }

    /// <summary>
    /// Depth of the building base below our terrain after normalisation. The source
    /// solids include a foundation block, so a little burial is correct — what is not
    /// correct is letting its depth vary with the mismatch between swisstopo's terrain
    /// and ours, which buried some buildings by over 5 m.
    /// </summary>
    private const double FoundationDepth = 0.8;

    /// <summary>Reads the solids from an exported GeoPackage (what GDAL used to produce).</summary>
    public BuildingExtractor(string gpkgPath, string? gwrSqlitePath)
        : this(gwrSqlitePath) => _solids = (minE, minN, maxE, maxN) => FromGeoPackage(gpkgPath, minE, minN, maxE, maxN);

    /// <summary>
    /// Reads the solids straight out of the swissBUILDINGS3D FileGDB zips (#537), with no GDAL and
    /// no intermediate GeoPackage: one conversion step fewer, and nothing to install.
    /// </summary>
    public BuildingExtractor(IReadOnlyList<string> gdbZips, string workDir, string? gwrSqlitePath)
        : this(gwrSqlitePath) => _solids = (minE, minN, maxE, maxN) => FromFileGdb(gdbZips, workDir, minE, minN, maxE, maxN);

    private BuildingExtractor(string? gwrSqlitePath)
    {
        _solids = null!;
        if (gwrSqlitePath != null && File.Exists(gwrSqlitePath))
            LoadGwr(gwrSqlitePath);
    }

    /// <summary>
    /// Each sheet's extent once it has been looked at, and null for one with no buildings layer.
    /// Lives on the extractor because it is reused across batches — which is the whole point.
    /// </summary>
    private readonly Dictionary<string, (double MinE, double MinN, double MaxE, double MaxN)?> _sheetBounds = new();

    private static bool Overlaps((double MinE, double MinN, double MaxE, double MaxN) b,
        double minE, double minN, double maxE, double maxN) =>
        b.MinE < maxE && b.MaxE > minE && b.MinN < maxN && b.MaxN > minN;

    // The tiles of the batch being extracted. A batch is not a rectangle when the map is made of
    // separate areas, and a sheet between two of them overlaps the batch's box without holding a
    // single building for it (#678).
    private ISourceRegion? _region;

    private bool Wanted((double MinE, double MinN, double MaxE, double MaxN) b,
        double minE, double minN, double maxE, double maxN) =>
        Overlaps(b, minE, minN, maxE, maxN) && (_region?.Touches(b.MinE, b.MaxE, b.MinN, b.MaxN) ?? true);

    private static IEnumerable<(string?, List<GeoPackageReader.Ring>)> FromGeoPackage(
        string gpkgPath, double minE, double minN, double maxE, double maxN)
    {
        using var conn = GeoPackageReader.Open(gpkgPath);
        using var cmd = GeoPackageReader.BboxQuery(conn, "buildings",
            new[] { "OBJEKTART" }, minE, minN, maxE, maxN);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            string? objektart = reader.IsDBNull(0) ? null : reader.GetString(0);
            if (reader.IsDBNull(1)) continue;
            var rings = GeoPackageReader.ParsePolygons((byte[])reader.GetValue(1));
            if (rings.Count > 0) yield return (objektart, rings);
        }
    }

    /// <summary>
    /// The same solids out of the FileGDB. Each multipatch part is one face, which is exactly the
    /// ring shape the rest of this class already works on, so the geometry needs no conversion
    /// beyond flattening. Filtering is by the solid's own vertices rather than an index: a sheet
    /// holds a few thousand buildings, and skipping the spatial index keeps the reader small.
    /// </summary>
    private IEnumerable<(string?, List<GeoPackageReader.Ring>)> FromFileGdb(
        IReadOnlyList<string> gdbZips, string workDir, double minE, double minN, double maxE, double maxN)
    {
        foreach (string zip in gdbZips)
        {
            // A sheet covers about 4.4 x 3 km and a batch of tiles about 400 km², so nearly every
            // sheet is irrelevant to nearly every batch. Its extent is in the geometry field
            // descriptor, so this costs one header read the first time and nothing afterwards —
            // without it a nationwide build decodes all 14.4 GB of sheets once per batch (#570).
            if (_sheetBounds.TryGetValue(zip, out var known))
            {
                if (known is not { } cached || !Wanted(cached, minE, minN, maxE, maxN)) continue;
            }

            using var gdb = FileGdb.OpenZip(zip, workDir);
            if (!gdb.Has("Building_solid")) { _sheetBounds[zip] = null; continue; }
            using var table = gdb.OpenTable("Building_solid");
            int shape = table.FieldIndex("SHAPE"), kind = table.FieldIndex("OBJEKTART");
            if (shape < 0 || table.Grid is not { } grid) { _sheetBounds[zip] = null; continue; }

            _sheetBounds[zip] = grid.Bounds;
            if (!Wanted(grid.Bounds, minE, minN, maxE, maxN)) continue;

            foreach (var row in table.Rows())
            {
                if (row.Blob(shape) is not { } blob) continue;
                var decoded = FileGdbGeometry.DecodeMultiPatch(blob, grid);
                if (decoded.Vertices.Count == 0) continue;

                bool touches = false;
                foreach (var v in decoded.Vertices)
                    if (v.X >= minE && v.X <= maxE && v.Y >= minN && v.Y <= maxN) { touches = true; break; }
                if (!touches) continue;

                var rings = new List<GeoPackageReader.Ring>(decoded.Parts.Count);
                foreach (var part in decoded.Parts)
                {
                    var xyz = new double[part.Count * 3];
                    for (int i = 0; i < part.Count; i++)
                    {
                        var v = decoded.Vertices[part.Start + i];
                        xyz[i * 3] = v.X; xyz[i * 3 + 1] = v.Y; xyz[i * 3 + 2] = v.Z;
                    }
                    rings.Add(new GeoPackageReader.Ring(xyz));
                }
                yield return (kind >= 0 ? row.Text(kind) : null, rings);
            }
        }
    }

    public int CadastreCount => _gwr.Count;

    /// <summary>The buildings carry the register's years (#2775): the GWR was read.</summary>
    public bool RegisterYears => _gwr.Count > 0;

    /// <summary>The solids carry the register's dwellings (#3305): the GWR was read.</summary>
    public bool RegisterDwellings => _gwr.Count > 0;

    /// <summary>The periods of <paramref name="buildings"/> (#2775, <see cref="BuildingTile.Periods"/>); null without the GWR.</summary>
    public Dictionary<uint, ushort>? PeriodsOf(IEnumerable<Building> buildings) =>
        RegisterYears ? BuildingYears.PeriodsOf(buildings, egid => _oldUnder.Contains(egid) ? SolidRecord.OldPeriod : _periods.GetValueOrDefault(_spokenFor.GetValueOrDefault(egid, egid))) : null;
    public int Matched { get; private set; }
    public int Total { get; private set; }

    private void LoadGwr(string path)
    {
        using var conn = GeoPackageReader.Open(path);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select EGID, GKODE, GKODN, GKLAS, GBAUJ, GASTW, GANZWHG, GBAUP, GAREA, GSTAT
            from building where GKODE is not null and GKODN is not null
            """;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var p = new GwrPoint(
                (uint)r.GetInt64(0), r.GetDouble(1), r.GetDouble(2),
                r.IsDBNull(3) ? null : r.GetInt32(3),
                r.IsDBNull(4) ? null : r.GetInt32(4),
                r.IsDBNull(5) ? null : r.GetInt32(5),
                r.IsDBNull(6) ? null : r.GetInt32(6),
                r.IsDBNull(8) ? null : r.GetInt32(8), r.IsDBNull(9) || r.GetInt32(9) == 1004);
            _gwr.Add(p);
            if (!r.IsDBNull(7) && RegisterAge.Of(null, r.GetInt32(7)).Period is var period and not 0) _periods[p.Egid] = period;
            var key = ((int)(p.E / GwrCellSize), (int)(p.N / GwrCellSize));
            if (!_gwrGrid.TryGetValue(key, out var list))
                _gwrGrid[key] = list = new List<GwrPoint>();
            list.Add(p);
        }
    }

    public int Reseated { get; private set; }
    public double MaxLift { get; private set; }

    /// <summary>
    /// Every building owned by one of <paramref name="space"/>'s tiles (#1507): solids read through its source box and
    /// region, cleaned and joined to GWR in their own LV95 coordinates, then placed through the space: plane, owner
    /// tile, ground, local frame.
    /// </summary>
    public Dictionary<TTile, List<Building>> Extract<TTile>(IFeatureSpace<TTile> space) where TTile : notnull
    {
        var result = space.Tiles.ToDictionary(t => t, _ => new List<Building>());
        if (space.Tiles.Count == 0) return result;

        var (minE, minN, maxE, maxN) = space.SourceBox(Lv95Source.Instance);
        _region = space.SourceRegion(Lv95Source.Instance);

        foreach (var (objektart, rings) in _solids(minE, minN, maxE, maxN))
            if (rings.Count > 0)
                AddBuilding(space, result, objektart, rings);
        // a solid on two overlapping sheets came out twice (SolidTwins)
        foreach (var list in result.Values) Twins += SolidTwins.Drop(list);

        return result;
    }

    /// <summary>Solids dropped as another solid read again from an overlapping sheet (<see cref="SolidTwins"/>).</summary>
    public int Twins { get; private set; }

    public int StrayFaces { get; private set; }
    public int StrayBuildings { get; private set; }

    /// <summary>The solid without the faces that are another place's (<see cref="SolidStrays"/>).</summary>
    private List<GeoPackageReader.Ring> DropStrayFaces(List<GeoPackageReader.Ring> rings)
    {
        if (SolidStrays.Find(rings.ConvertAll(r => r.Xyz)) is not { } stray) return rings;
        var kept = rings.Where((_, i) => !stray[i]).ToList();
        StrayFaces += rings.Count - kept.Count;
        StrayBuildings++;
        return kept;
    }

    private void AddBuilding<TTile>(IFeatureSpace<TTile> space, Dictionary<TTile, List<Building>> result, string? objektart,
        List<GeoPackageReader.Ring> rings) where TTile : notnull
    {
        rings = DropStrayFaces(rings);
        double minE = double.MaxValue, maxE = double.MinValue;
        double minN = double.MaxValue, maxN = double.MinValue;
        // every ring point on the space's plane (LV95 itself in the LV95 build), and the lowest
        double minZ = double.MaxValue;
        int triCount = 0;
        var placed = new double[rings.Count][];

        foreach (var ring in rings)
        {
            // a closed ring of n points describes n-1 distinct corners
            int corners = ring.Count - 1;
            if (corners < 3) continue;
            triCount += corners - 2;
            for (int i = 0; i < ring.Count; i++)
            {
                double e = ring.Xyz[i * 3], n = ring.Xyz[i * 3 + 1];
                if (e < minE) minE = e;
                if (e > maxE) maxE = e;
                if (n < minN) minN = n;
                if (n > maxN) maxN = n;
            }
        }
        if (triCount == 0) return;
        // the owner holds the centre, and the region holds the owner: a solid centred outside it is another run's,
        // known before its every vertex is projected (a frame's query box is its whole 20 km cell)
        if (_region != null && !_region.Touches((minE + maxE) * 0.5, (minN + maxN) * 0.5)) return;

        for (int r = 0; r < rings.Count; r++)
        {
            var ring = rings[r];
            if (ring.Count - 1 < 3) continue;
            var p = placed[r] = new double[ring.Count * 3];
            for (int i = 0; i < ring.Count; i++)
            {
                var (x, y, z) = space.FromSource(Lv95Source.Instance, ring.Xyz[i * 3], ring.Xyz[i * 3 + 1], ring.Xyz[i * 3 + 2]);
                p[i * 3] = x; p[i * 3 + 1] = y; p[i * 3 + 2] = z;
                if (z < minZ) minZ = z;
            }
        }

        // a building belongs to the tile containing its centre; it is never split, so it
        // stays whole when neighbouring tiles stream in and out. The centre and the re-seat grid
        // below are the source box's (LV95 axes), taken onto the plane (#1507)
        double cE = (minE + maxE) * 0.5, cN = (minN + maxN) * 0.5;
        var (ox, oy, _) = space.FromSource(Lv95Source.Instance, cE, cN, minZ);
        if (!space.TryOwner(ox, oy, out var tile)) return;
        var bucket = result[tile];

        var near = new List<GwrPoint>();
        var match = FindCadastre(minE, minN, maxE, maxN, cE, cN, near);
        // the nearest record names the solid; what it is comes from the largest building under its roof (#3104)
        var says = SolidRecord.Of(rings.ConvertAll(r => r.Xyz), match, near, objektart);
        if (says != match && match != null && says != null)
        {
            SpokenFor++;
            _spokenFor[match.Egid] = says.Egid;
        }
        // an old house under the roof keeps the solid old (#3151): its year (or none) and the first period, whatever newer record
        // speaks for the solid's kind and storeys
        int? year = says?.Year;
        bool saysOld = year is > 1 and < SolidRecord.OldBefore || year is null or 0 && _periods.GetValueOrDefault(says?.Egid ?? 0) == SolidRecord.OldPeriod;
        if (match != null && !saysOld && SolidRecord.OldestUnder(rings.ConvertAll(r => r.Xyz), near, egid => _periods.GetValueOrDefault(egid), out var share) is { } old)
        {
            bool made = share >= (SmallPlace?.Invoke(cE, cN) == true ? SolidRecord.OldShareSmallPlace : SolidRecord.OldShare);
            OldUnderLog?.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{match.Egid},{says?.Egid},{old.Egid},{cE:F0},{cN:F0},{share:F3},{(maxE - minE) * (maxN - minN):F0},{says?.Year},{_periods.GetValueOrDefault(says?.Egid ?? 0)},{(made ? 1 : 0)}"));
            if (made)
            {
                year = old.Year is > 1 ? old.Year : null;
                if (_oldUnder.Add(match.Egid)) MadeOld++;
            }
        }
        // counted here, not per query row: the batch bbox also returns buildings owned by
        // tiles in other batches, which are skipped above and must not dilute the match rate
        Total++;
        if (match != null) Matched++;

        // Re-seat the solid on our own heightfield. Sampling a 3x3 grid over the footprint
        // and taking the median keeps a building on a slope from being driven by one
        // outlying corner. The grid is the source's (#1507): its box in LV95's own axes, each
        // point taken onto the plane, so a work frame (turned ~1° from grid north) samples the
        // ground where the LV95 build does; on a slope the median of a turned grid moved
        // buildings by tens of centimetres.
        double lift = 0;
        var samples = new List<double>(9);
        for (int gy = 0; gy <= 2; gy++)
            for (int gx = 0; gx <= 2; gx++)
            {
                var (sx, sy, _) = space.FromSource(Lv95Source.Instance, minE + (maxE - minE) * gx / 2.0,
                                                   minN + (maxN - minN) * gy / 2.0, minZ);
                double? h = space.Ground.Sample(sx, sy);
                if (h.HasValue) samples.Add(h.Value);
            }
        if (samples.Count > 0)
        {
            samples.Sort();
            double ground = samples[samples.Count / 2];
            lift = (ground - FoundationDepth) - minZ;
            if (Math.Abs(lift) > 0.05)
            {
                Reseated++;
                MaxLift = Math.Max(MaxLift, Math.Abs(lift));
            }
        }

        // every ring point in the tile's frame once; the solid's height range is theirs
        float lowY = float.MaxValue, highY = float.MinValue;
        var local = new float[rings.Count][];
        for (int r = 0; r < rings.Count; r++)
        {
            if (placed[r] is not { } p) continue;
            var l = local[r] = new float[p.Length];
            for (int i = 0; i < p.Length; i += 3)
            {
                var (x, y, z) = space.ToLocal(tile, p[i], p[i + 1], p[i + 2] + lift);
                l[i] = x; l[i + 1] = y; l[i + 2] = z;
                if (y < lowY) lowY = y;
                if (y > highY) highY = y;
            }
        }

        var tris = new float[triCount * 9];
        int w = 0;
        for (int r = 0; r < rings.Count; r++)
        {
            if (local[r] is not { } l) continue;
            int corners = rings[r].Count - 1;
            // fan-triangulate; source faces are already triangles so this is usually a no-op
            for (int i = 1; i < corners - 1; i++)
            {
                WriteVertex(tris, ref w, l, 0);
                WriteVertex(tris, ref w, l, i);
                WriteVertex(tris, ref w, l, i + 1);
            }
        }

        bucket.Add(new Building
        {
            Kind = BuildingFormat.Classify(objektart, says?.Gklas, says?.Dwellings),
            Egid = match?.Egid ?? 0,
            YearBuilt = (ushort)Math.Clamp(year ?? 0, 0, ushort.MaxValue),
            Floors = (byte)Math.Clamp(says?.Floors ?? 0, 0, 255),
            Dwellings = (ushort)Math.Min(SolidRecord.DwellingsUnder(rings.ConvertAll(r => r.Xyz), near), ushort.MaxValue),
            MinY = lowY,
            MaxY = highY,
            Triangles = tris,
        });
    }

    private static void WriteVertex(float[] tris, ref int w, float[] local, int index)
    {
        tris[w++] = local[index * 3];
        tris[w++] = local[index * 3 + 1];
        tris[w++] = local[index * 3 + 2];
    }

    /// <summary>The GWR point nearest the middle of the solid's box, of those in it, which are added to <paramref name="near"/>.</summary>
    private GwrPoint? FindCadastre(double minE, double minN, double maxE, double maxN,
        double cE, double cN, List<GwrPoint> near)
    {
        GwrPoint? best = null;
        double bestD2 = double.MaxValue;
        int e0 = (int)(minE / GwrCellSize), e1 = (int)(maxE / GwrCellSize);
        int n0 = (int)(minN / GwrCellSize), n1 = (int)(maxN / GwrCellSize);

        for (int e = e0; e <= e1; e++)
            for (int n = n0; n <= n1; n++)
            {
                if (!_gwrGrid.TryGetValue((e, n), out var list)) continue;
                foreach (var p in list)
                {
                    if (p.E < minE - 1 || p.E > maxE + 1 || p.N < minN - 1 || p.N > maxN + 1) continue;
                    near.Add(p);
                    double d2 = (p.E - cE) * (p.E - cE) + (p.N - cN) * (p.N - cN);
                    if (d2 < bestD2) { bestD2 = d2; best = p; }
                }
            }
        return best;
    }
}
