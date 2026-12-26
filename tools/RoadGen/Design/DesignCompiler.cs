namespace UnitSport.Tools.RoadGen.Design;

using System.Globalization;
using System.Text;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Rewrite;

/// <summary>
/// A road of a compiled design: its TLM uuid, its LV95 points, and the segment every piece of it gets as the road extractor
/// would read it (class, surface, flags, attributes, width; <see cref="RoadSegment.Points"/> empty), draped <see cref="Height"/>
/// metres above sea level.
/// </summary>
public sealed record CompiledRoad(DesignRoad Road, string Uuid, (double E, double N)[] Points, RoadSegment Template, double Height)
{
    public bool IsTrack => Road.Kind != DesignRoadKind.Road;
    public RoadFlags Flags => Template.Flags;

    /// <summary>Metres over the area's ground <paramref name="along"/> metres along the road (#2324: its <see cref="DesignRoad.Rise"/>, interpolated; 0 when it has none).</summary>
    public double RiseAt(double along)
    {
        if (Road.Rise is not { } rise || rise.Count != Points.Length) return 0;
        double at = 0;
        for (int i = 1; i < Points.Length; i++)
        {
            double d = DesignCompiler.Dist(Points[i - 1], Points[i]);
            if (along <= at + d || i == Points.Length - 1)
                return rise[i - 1] + (rise[i] - rise[i - 1]) * Math.Clamp(d < 1e-9 ? 1 : (along - at) / d, 0, 1);
            at += d;
        }
        return rise[^1];
    }
}

/// <summary>
/// A design turned into what the network stage reads (#2069), all in memory: the raw extractor output per km tile
/// (<see cref="Region"/>: <c>.road</c> bytes and <c>.keys</c> text, the OSM overlay, nodes and tram stops as their files' text, the
/// box buildings, the flat ground, the cantons), and what the chunk directory holds besides (terrain, cover, trees, horizon,
/// manifest, places). <see cref="WriteChunks"/> and <see cref="WriteSources"/> put the same bytes in files, so the file build and
/// the in-memory one (<see cref="DesignBuild"/>) read the same input.
/// </summary>
public sealed class CompiledDesign
{
    public required RoadDesign Design { get; init; }
    /// <summary>The area's LV95 km tiles, E then N.</summary>
    public required List<TileId> Tiles { get; init; }
    public required int MinTileE { get; init; }
    public required int MaxTileE { get; init; }
    public required int MinTileN { get; init; }
    public required int MaxTileN { get; init; }
    public required double OriginE { get; init; }
    public required double OriginN { get; init; }
    public double Ground => Design.Area.Ground;
    public required List<CompiledRoad> Roads { get; init; }
    public required DesignZones Zones { get; init; }
    public required MemoryRegion Region { get; init; }
    /// <summary>The box buildings per km tile (every area tile, empty where none), as the building stage writes them.</summary>
    public required List<BuildingTile> BuildingTiles { get; init; }
    /// <summary>The signalised junctions as places (Tab finds them; no buildings counted, so no occasion or town sound picks them).</summary>
    public required PlaceIndex Places { get; init; }
    public required List<DesignError> Warnings { get; init; }
    /// <summary>The ground where it is not flat (#2324): embankments under raised roads, and what a caller lays in before building.</summary>
    public required DesignTerrain Terrain { get; init; }

    /// <summary>The ground at an LV95 point, metres above sea level.</summary>
    public double GroundAt(double e, double n) => Terrain.At(e, n);

    public CompiledRoad Road(string id) => Roads.First(r => r.Road.Id == id);

    /// <summary>A design point (metres from the origin) in LV95.</summary>
    public (double E, double N) Lv95(DesignPoint p) => (p.E + OriginE, p.N + OriginN);

    /// <summary>The stage's cantons: the zones' (an empty set when the design has none, never <c>switzerland.bin</c>'s).</summary>
    public TileRewriter.Cantons Cantons => TileRewriter.Cantons.Of(Zones.Tiles);

    /// <summary>
    /// The chunk directory's inputs: per tile flat terrain (full and coarse), cover (open grass and the zones' border band), no trees,
    /// the box buildings; the horizon, the manifest and <c>places.json</c>.
    /// </summary>
    public void WriteChunks(string dir)
    {
        ushort q = ChunkFormat.Quantize(Ground);
        float h = (float)ChunkFormat.Dequantize(q);
        var spawn = Design.Area.Spawn is { } s ? Lv95(s) : (OriginE + Design.Area.TilesE * 500.0, OriginN + Design.Area.TilesN * 500.0);
        var manifest = new TerrainManifest
        {
            SuggestedOriginLv95 = new Lv95Point { E = spawn.Item1, N = spawn.Item2 },
            BoundsLv95 = new Lv95Bounds
            {
                MinE = MinTileE * 1000.0, MinN = MinTileN * 1000.0, MaxE = (MaxTileE + 1) * 1000.0, MaxN = (MaxTileN + 1) * 1000.0,
            },
        };
        var horizon = new Dictionary<TileId, ushort[]>();
        int size = ChunkFormat.GridSize, coarse = (size - 1) / ChunkFormat.CoarseStride + 1;
        foreach (var id in Tiles)
        {
            var own = Terrain.Quantized(id);
            var grid = own is var (hq, lo, hi) ? new ChunkGrid(id, hq, lo, hi) : new ChunkGrid(id, Enumerable.Repeat(q, size * size).ToArray(), h, h);
            using (var fs = File.Create(Path.Combine(dir, ChunkFormat.ChunkFileName(id)))) ChunkCodec.Encode(grid, fs);
            using (var fs = File.Create(Path.Combine(dir, ChunkFormat.CoarseFileName(id))))
                ChunkCodec.Encode(own is null ? new ChunkGrid(id, Enumerable.Repeat(q, coarse * coarse).ToArray(), h, h, ChunkFormat.CoarseStride)
                    : grid.Decimate(ChunkFormat.CoarseStride), fs);
            using (var fs = File.Create(Path.Combine(dir, CoverFormat.FileName(id))))
                CoverFormat.Encode(id, Zones.BorderBand(id), fs);   // open grass, the canton borders' band (#1038)
            using (var fs = File.Create(Path.Combine(dir, TreeFormat.FileName(id)))) TreeFormat.Encode(id, [], fs);
            horizon[id] = HorizonFormat.Extract(grid);
            manifest.Tiles.Add(new ManifestTile { E = id.E, N = id.N, Min = grid.MinHeight, Max = grid.MaxHeight });
        }
        using (var fs = File.Create(Path.Combine(dir, HorizonFormat.FileName))) HorizonFormat.Encode(horizon, fs);
        File.WriteAllText(Path.Combine(dir, "manifest.json"), manifest.ToJson());
        foreach (var (id, bytes) in Region.Buildings) File.WriteAllBytes(Path.Combine(dir, BuildingFormat.FileName(id)), bytes);
        foreach (var (id, cells) in MouthHoles())
            using (var fs = File.Create(Path.Combine(dir, HoleFormat.FileName(id)))) HoleFormat.Encode(id, cells, fs);
        File.WriteAllText(Path.Combine(dir, PlaceIndex.FileName), Places.ToJson());
    }

    /// <summary>
    /// The terrain quads each tunnel mouth opens (#2515, <c>TunnelCarver</c>'s punch in the real build): at a tunnel road's end that
    /// carries on into no other tunnel, where the ground meets the bore (<see cref="RoadTunnels.AtSurface"/>), from half a quad in front
    /// of it to <see cref="RoadTunnels.MouthInside"/> in, as wide as the bore. Per tile, its quads in order; none where no mouth is.
    /// </summary>
    public SortedDictionary<TileId, List<int>> MouthHoles()
    {
        var holes = new Dictionary<TileId, HashSet<int>>();
        var ends = new Dictionary<(double, double), int>();
        foreach (var r in Roads)
            if ((r.Flags & RoadFlags.Tunnel) != 0)
                foreach (var p in new[] { r.Points[0], r.Points[^1] }) ends[p] = ends.GetValueOrDefault(p) + 1;
        var area = new HashSet<TileId>(Tiles);
        foreach (var r in Roads)
        {
            if ((r.Flags & RoadFlags.Tunnel) == 0 || r.Points.Length < 2) continue;
            double half = RoadFormat.TunnelWidth(r.Template.Class, r.Template.Flags) * 0.5;
            float clear = RoadFormat.TunnelHeight(r.Template.Class);
            double length = 0;
            for (int i = 1; i < r.Points.Length; i++) length += DesignCompiler.Dist(r.Points[i - 1], r.Points[i]);
            foreach (bool atStart in new[] { true, false })
            {
                var end = atStart ? r.Points[0] : r.Points[^1];
                if (ends[end] != 1) continue;
                double y = r.Height + r.RiseAt(atStart ? 0 : length);
                if (!RoadTunnels.AtSurface(GroundAt(end.E, end.N), y, clear)) continue;
                // inward, over the first metres of the line
                var aim = end;
                for (int k = 1; k < r.Points.Length; k++)
                {
                    aim = atStart ? r.Points[k] : r.Points[r.Points.Length - 1 - k];
                    if (DesignCompiler.Dist(aim, end) >= RoadTunnels.MouthAim) break;
                }
                double d = DesignCompiler.Dist(aim, end);
                if (d < 1e-9) continue;
                double fx = (aim.E - end.E) / d, fy = (aim.N - end.N) / d, reach = Math.Max(half + RoadTunnels.MouthSide, RoadTunnels.MouthInside) + ChunkFormat.SpacingM;
                const int quads = HoleFormat.QuadsPerSide;
                for (int te = (int)Math.Floor((end.E - reach) / 1000); te <= (int)Math.Floor((end.E + reach) / 1000); te++)
                    for (int tn = (int)Math.Floor((end.N - reach) / 1000); tn <= (int)Math.Floor((end.N + reach) / 1000); tn++)
                    {
                        var id = new TileId(te, tn);
                        if (!area.Contains(id)) continue;
                        for (int row = 0; row < quads; row++)
                        {
                            double cn = (tn + 1) * 1000.0 - (row + 0.5) * ChunkFormat.SpacingM;
                            if (Math.Abs(cn - end.N) > reach) continue;
                            for (int col = 0; col < quads; col++)
                            {
                                double ce = te * 1000.0 + (col + 0.5) * ChunkFormat.SpacingM;
                                if (Math.Abs(ce - end.E) > reach) continue;
                                double along = (ce - end.E) * fx + (cn - end.N) * fy, across = -(ce - end.E) * fy + (cn - end.N) * fx;
                                if (!RoadTunnels.InMouth(along, across, half, ChunkFormat.SpacingM)) continue;
                                if (!holes.TryGetValue(id, out var set)) holes[id] = set = new HashSet<int>();
                                set.Add(HoleFormat.CellIndex(col, row));
                            }
                        }
                    }
            }
        }
        var sorted = new SortedDictionary<TileId, List<int>>(Comparer<TileId>.Create((a, b) => a.E != b.E ? a.E.CompareTo(b.E) : a.N.CompareTo(b.N)));
        foreach (var (id, set) in holes) sorted[id] = set.Order().ToList();
        return sorted;
    }

    /// <summary>The raw roads into <c>TEMP/roads_raw</c> (<see cref="RawRoads"/>) and the region's sources beside them.</summary>
    public void WriteSources(string tempDir)
    {
        string rawDir = RawRoads.DirFor(tempDir);
        Directory.CreateDirectory(rawDir);
        foreach (var id in Region.RoadTiles)
        {
            var (road, keys) = Region.RawRoads[id];
            File.WriteAllBytes(RawRoads.RoadPath(rawDir, id), road);
            if (keys is not null) File.WriteAllText(RawRoads.KeysPath(rawDir, id), keys);
        }
        WriteRegionFiles(tempDir);
    }

    /// <summary>The OSM overlay, the OSM nodes and the tram stops (#1711, D1: the LV95 build and the leaves' read the same ones).</summary>
    public void WriteRegionFiles(string tempDir)
    {
        Directory.CreateDirectory(tempDir);
        File.WriteAllText(Path.Combine(tempDir, "osm_overlay.tsv"), Region.OsmOverlay);
        File.WriteAllText(Path.Combine(tempDir, "tram_stops.tsv"), Region.TramStops);
        File.WriteAllText(Path.Combine(tempDir, OsmNodesReader.FileName), Region.OsmNodes);
        if (Region.TransitLines.Length > 0) File.WriteAllText(Path.Combine(tempDir, "transit_lines.json"), Region.TransitLines);
    }

    /// <summary>The stage's options for the file build of <see cref="WriteChunks"/> and <see cref="WriteSources"/>.</summary>
    public TileRewriter.Options FileOptions(string tempDir, bool newJunctions = true, bool writeJunctions = true, int blockSize = 6) => new(
        BlockSize: blockSize,
        RawDir: RawRoads.DirFor(tempDir), OsmOverlay: Path.Combine(tempDir, "osm_overlay.tsv"), TramStops: Path.Combine(tempDir, "tram_stops.tsv"),
        TransitLines: Region.TransitLines.Length > 0 ? Path.Combine(tempDir, "transit_lines.json") : null,
        NewJunctions: newJunctions, WriteJunctions: writeJunctions,
        Cantons: Cantons, Decorate: Zones.MarkBorders, GantryFacts: Path.Combine(tempDir, "gantry_facts.tsv"),
        Rules: Rules);

    /// <summary>
    /// The rules the design's tiles are built under (#2265: its <c>rules</c>; #2482: a zone's own, <see cref="DesignZone.Rules"/>);
    /// null = Switzerland's everywhere, the units' own.
    /// </summary>
    public Func<TileId, RulesProfileId>? Rules
    {
        get
        {
            var rules = Design.RulesId;
            var zoned = new Dictionary<TileId, RulesProfileId>();
            foreach (var z in Design.Zones)
                if (z.Rules is { } name && RulesProfile.TryParse(name, out var id)) zoned[new TileId(MinTileE + z.TileE, MinTileN + z.TileN)] = id;
            if (zoned.Count == 0) return rules is not RulesProfileId.Switzerland ? _ => rules : null;
            return tile => zoned.TryGetValue(tile, out var id) ? id : rules;
        }
    }

    /// <summary>The km tiles a road's pieces lie in, as the build cuts it.</summary>
    public IEnumerable<TileId> TilesOf(CompiledRoad road) => DesignCompiler.SplitAtTiles(road.Points).Select(p => p.Tile).Distinct();
}

/// <summary>
/// Compiles a <see cref="RoadDesign"/> (#2069): validated, then each road cut at the km tiles, densified and draped as the road
/// extractor leaves it, its TLM values through the extractor's own parsers (<see cref="RoadFormat"/>), a key per piece (uuid, part
/// 0, metres along); the OSM overlay a row per stretch (sorted by uuid), the nodes a <c>highway=traffic_signals</c> per signal
/// node and a <c>highway=crossing</c> per crossing, as the OSM conflation writes them.
/// </summary>
public static class DesignCompiler
{
    // the road extractor's drape (RoadExtractor.DrapeOffset, ClassLift) and densifying (MaxDrapeSpacing)
    private const double DrapeOffset = 0.35;
    /// <summary>At most this far between a raw line's points: the extractor's drape spacing.</summary>
    public const double MaxDrapeSpacing = 4.0;

    /// <summary>The design compiled; throws <see cref="DesignException"/> with every error when it has any.</summary>
    public static CompiledDesign Compile(RoadDesign design)
    {
        var warnings = DesignValidator.Check(design);
        var area = design.Area;
        double oe = area.Origin.E, on = area.Origin.N;
        int e0 = (int)Math.Floor(oe / 1000), n0 = (int)Math.Floor(on / 1000);
        int e1 = e0 + area.TilesE - 1, n1 = n0 + area.TilesN - 1;
        var tiles = new List<TileId>();
        var omit = (area.Omit ?? []).Select(o => (e0 + o.TileE, n0 + o.TileN)).ToHashSet();
        for (int e = e0; e <= e1; e++)
            for (int n = n0; n <= n1; n++)
                if (!omit.Contains((e, n))) tiles.Add(new TileId(e, n));
        var zones = new DesignZones(e0, e1, n0, n1, design.Zones.Where(z => z.Canton.Length > 0)
            .ToDictionary(z => (e0 + z.TileE, n0 + z.TileN), z => z.Canton));
        (double E, double N) Lv95(DesignPoint p) => (p.E + oe, p.N + on);

        var roads = design.Roads.Select(r =>
        {
            var (template, y) = Template(r, area.Ground);
            return new CompiledRoad(r, "{" + design.Ids.UuidPrefix + "-" + r.Id + "}", r.Points.Select(Lv95).ToArray(), template, y);
        }).ToList();

        var region = new MemoryRegion
        {
            OsmOverlay = Overlay(design, roads, e0, n0, e1, n1),
            OsmNodes = Nodes(design, roads, e0, n0, e1, n1, Lv95),
            TramStops = TramStops(design, Lv95),
            TransitLines = TransitLines(design, Lv95),
        };
        WriteRawRoads(region, roads);

        // the ground (#2324): an embankment under every raised at-grade road
        var terrain = new DesignTerrain(area.Ground);
        foreach (var r in roads)
        {
            if (r.IsTrack || r.Road.Rise is not { } rise || rise.Count != r.Points.Length || (r.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0) continue;
            terrain.Embankment(r.Points, rise, r.Template.Width * 0.5);
        }
        // hills (#2515), every at-grade road and track through them in its cutting, square at a tunnel's mouth
        if (design.Hills is { Count: > 0 } hills)
        {
            var built = new HashSet<TileId>(tiles);
            foreach (var hill in hills) terrain.Hill(hill, hill.Ridge.Select(Lv95).ToList(), built.Contains);
            var tunnelEnds = new HashSet<(double, double)>();
            foreach (var r in roads)
                if ((r.Flags & RoadFlags.Tunnel) != 0) { tunnelEnds.Add(r.Points[0]); tunnelEnds.Add(r.Points[^1]); }
            foreach (var r in roads)
            {
                if ((r.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0) continue;
                var rise = r.Road.Rise is { } rs && rs.Count == r.Points.Length ? rs : null;
                // at least as wide as the class's tunnel: a mouth opens onto the cutting's floor, its slopes past the portal's face
                double half = Math.Max(r.Template.Width, RoadFormat.TunnelWidth(r.Template.Class, r.Template.Flags)) * 0.5;
                terrain.Cutting(r.Points, rise, half, tunnelEnds.Contains(r.Points[0]), tunnelEnds.Contains(r.Points[^1]));
            }
            terrain.LayHills();
        }

        var buildingTiles = BuildingTilesOf(tiles, design.Buildings.Select(b => (Lv95(b.Min), Lv95(b.Max), b.Height, KindOf(b.Use))).ToList(), area.Ground);
        foreach (var tile in buildingTiles)
        {
            using var ms = new MemoryStream();
            BuildingCodec.Encode(tile, ms);
            region.Buildings[tile.Id] = ms.ToArray();
        }
        // the ground: one flat grid's heights shared by every flat area tile (ChunkGrid keeps them as given), the terrain's own
        // grid on the others (read when the stage asks, so a caller's terrain laid in after compiling counts)
        ushort q = ChunkFormat.Quantize(area.Ground);
        float h = (float)ChunkFormat.Dequantize(q);
        var heights = Enumerable.Repeat(q, ChunkFormat.GridSize * ChunkFormat.GridSize).ToArray();
        var area_ = new HashSet<TileId>(tiles);
        var own = new Dictionary<TileId, ChunkGrid>();
        region.Grid = id =>
        {
            if (!area_.Contains(id)) return null;
            lock (own)
            {
                if (own.TryGetValue(id, out var g)) return g;
                g = terrain.Quantized(id) is var (hq, lo, hi) ? new ChunkGrid(id, hq, lo, hi) : new ChunkGrid(id, heights, h, h);
                own[id] = g;
                return g;
            }
        };
        region.Cantons = TileRewriter.Cantons.Of(zones.Tiles);

        var places = new PlaceIndex();
        foreach (var s in design.Signals)
        {
            var (e, n) = Lv95(s.At);
            places.Places.Add(new Place { Name = s.Id, Canton = zones.CantonAt(e, n) ?? "", E = e, N = n, Kind = PlaceKind.Town });
        }
        foreach (var p in design.Places ?? [])   // named places (#2515), after the signals
        {
            var (e, n) = Lv95(p.At);
            places.Places.Add(new Place { Name = p.Id, Canton = zones.CantonAt(e, n) ?? "", E = e, N = n, Kind = PlaceKind.Town });
        }

        return new CompiledDesign
        {
            Design = design, Tiles = tiles, MinTileE = e0, MaxTileE = e1, MinTileN = n0, MaxTileN = n1, OriginE = oe, OriginN = on,
            Roads = roads, Zones = zones, Region = region, BuildingTiles = buildingTiles, Places = places, Warnings = warnings, Terrain = terrain,
        };
    }

    /// <summary>The segment a road's pieces get and the height they are draped at, through the extractor's own parsers.</summary>
    private static (RoadSegment Template, float Y) Template(DesignRoad road, double ground)
    {
        bool track = road.Kind != DesignRoadKind.Road;
        var trackFlags = (road.Kind == DesignRoadKind.Tram ? RoadFlags.Tramway : RoadFlags.None)
            | (road.Tracks == 2 ? RoadFlags.DoubleTrack : RoadFlags.None) | (road.NarrowGauge ? RoadFlags.NarrowGauge : RoadFlags.None)
            // a track's structure (#2515: a rail tunnel), as the extractor reads kunstbaute for both
            | (road.Structure is { } st ? RoadFormat.ParseFlags(null, st, null, "Falsch") : RoadFlags.None);
        var cls = track ? RoadClass.Railway : RoadFormat.ParseClass(road.Class);
        var surface = track ? RoadSurface.Unknown : RoadFormat.ParseSurface("Hart");
        var flags = track ? trackFlags : RoadFormat.ParseFlags(null, road.Structure, null, road.Divided ? "Wahr" : "Falsch");
        // a rail line as the extractor writes it (#1052): its formation's width, auf_strasse
        var attr = track
            ? new RoadAttributes(Flags: road.OnStreet ? RoadAttrFlags.OnStreet : RoadAttrFlags.None, Layer: RoadFormat.LayerFor(null, flags))
            : new RoadAttributes(
                Flags: RoadFormat.ParseAttrFlags(road.Ring ? "Wahr" : "Falsch", road.Owner),
                Layer: RoadFormat.LayerFor(road.Structure is null ? "0" : null, flags),
                Priority: RoadFormat.PriorityFor(cls, road.Importance),
                WidthCm: RoadFormat.NominalWidthCm(road.Class));
        float width = track
            ? (flags & RoadFlags.DoubleTrack) != 0 ? 9.0f : (flags & RoadFlags.NarrowGauge) != 0 ? 3.6f : 4.6f
            : RoadFormat.WidthFor(cls, flags);
        float y = (float)(ground + DrapeOffset + (12 - (int)cls) * 0.012);
        return (new RoadSegment { Class = cls, Surface = surface, Flags = flags, Width = width, Points = [], Attributes = attr }, y);
    }

    /// <summary>
    /// A piece's width as the extractor writes it: the template's (TLM's class width, 0.55 x for a divided carriageway), except
    /// that a divided road whose stretch over most of the piece gives a <c>width</c> is that wide (#2153). The network stage keeps
    /// a divided ordinary road at the extractor's width, since TLM's pairs lie too close for more (#700); a design draws each
    /// carriageway where it is, so its width is the design's. An explicit cross section (#2113) is left to its own path.
    /// </summary>
    private static float CarriagewayWidth(CompiledRoad road, double from, double to)
    {
        var r = road.Road;
        if (road.IsTrack || !r.Divided || r.Stretches is not { Count: > 0 } rows) return road.Template.Width;
        double length = Math.Max(to - from, 0.1), bestOverlap = 0;
        DesignStretch? best = null;
        foreach (var row in rows)
        {
            double overlap = Math.Min(to, row.To) - Math.Max(from, row.From);
            if (overlap > bestOverlap) (bestOverlap, best) = (overlap, row);
        }
        return best is { Width: { } w } && bestOverlap >= 0.5 * length && DesignProfiles.Of(r, best) is null ? (float)w : road.Template.Width;
    }

    /// <summary>
    /// The roads as the road extractor leaves them in <c>roads_raw/</c>: clipped to tiles, densified, draped on the flat ground, a
    /// key per segment (uuid, part 0, along-line metre); each tile encoded as its file would be.
    /// </summary>
    private static void WriteRawRoads(MemoryRegion region, List<CompiledRoad> roads)
    {
        var segments = new SortedDictionary<(int E, int N), (List<RoadSegment> Segments, List<RawRoads.Key?> Keys)>();
        foreach (var road in roads)
        {
            var t = road.Template;
            float y = (float)road.Height;
            double along = 0;
            foreach (var (tile, piece) in SplitAtTiles(road.Points))
            {
                var dense = Densify(piece);
                var pts = new float[dense.Count * 3];
                double at = along;
                for (int i = 0; i < dense.Count; i++)
                {
                    if (i > 0) at += Dist(dense[i - 1], dense[i]);
                    pts[i * 3] = (float)(dense[i].E - tile.MinE);
                    pts[i * 3 + 1] = y + (float)road.RiseAt(at);
                    pts[i * 3 + 2] = (float)(tile.MaxN - dense[i].N);
                }
                if (!segments.TryGetValue((tile.E, tile.N), out var into)) segments[(tile.E, tile.N)] = into = (new(), new());
                // the piece's end, summed as the keys always were
                double end = along;
                for (int i = 1; i < piece.Count; i++) end += Dist(piece[i - 1], piece[i]);
                into.Segments.Add(new RoadSegment
                {
                    Class = t.Class, Surface = t.Surface, Flags = t.Flags, Width = CarriagewayWidth(road, along, end), Points = pts, Attributes = t.Attributes,
                });
                into.Keys.Add(new RawRoads.Key(road.Uuid, 0, along));
                along = end;
            }
        }
        foreach (var ((e, n), (list, keys)) in segments)
        {
            var id = new TileId(e, n);
            using var ms = new MemoryStream();
            RoadCodec.Encode(new RoadTile { Id = id, Segments = list }, ms);
            region.RawRoads[id] = (ms.ToArray(), RawRoads.KeysText(keys));
            region.RoadTiles.Add(id);
        }
    }

    internal static double Dist((double E, double N) a, (double E, double N) b) =>
        Math.Sqrt((b.E - a.E) * (b.E - a.E) + (b.N - a.N) * (b.N - a.N));

    /// <summary>A polyline cut where it crosses a tile edge, the crossing point ending one piece and starting the next.</summary>
    internal static List<(TileId Tile, List<(double E, double N)> Piece)> SplitAtTiles(IReadOnlyList<(double E, double N)> line)
    {
        var pieces = new List<(TileId Tile, List<(double E, double N)> Piece)>();
        for (int i = 1; i < line.Count; i++)
        {
            var (a, b) = (line[i - 1], line[i]);
            var cuts = new List<double> { 0, 1 };
            Crossings(a.E, b.E, cuts);
            Crossings(a.N, b.N, cuts);
            cuts.Sort();
            for (int k = 1; k < cuts.Count; k++)
            {
                var p = At(cuts[k - 1]);
                var q = At(cuts[k]);
                var tile = TileId.FromLv95((p.E + q.E) / 2, (p.N + q.N) / 2);
                if (pieces.Count == 0 || pieces[^1].Tile != tile) pieces.Add((tile, new() { p }));
                pieces[^1].Piece.Add(q);
            }

            (double E, double N) At(double t) => t == 0 ? a : t == 1 ? b : (a.E + (b.E - a.E) * t, a.N + (b.N - a.N) * t);
        }
        return pieces;

        static void Crossings(double from, double to, List<double> into)
        {
            for (double k = Math.Floor(Math.Min(from, to) / 1000) + 1; k * 1000 < Math.Max(from, to); k++)
                into.Add((k * 1000 - from) / (to - from));
        }
    }

    /// <summary>At most <see cref="MaxDrapeSpacing"/> between points, as the extractor drapes.</summary>
    private static List<(double E, double N)> Densify(List<(double E, double N)> piece)
    {
        var dense = new List<(double E, double N)> { piece[0] };
        for (int i = 1; i < piece.Count; i++)
        {
            var (a, b) = (piece[i - 1], piece[i]);
            int steps = Math.Max(1, (int)Math.Ceiling(Dist(a, b) / MaxDrapeSpacing));
            for (int s = 1; s <= steps; s++)
                dense.Add((a.E + (b.E - a.E) * s / steps, a.N + (b.N - a.N) * s / steps));
        }
        return dense;
    }

    /// <summary>The point <paramref name="along"/> metres along a line.</summary>
    internal static (double E, double N) PointAlong((double E, double N)[] points, double along)
    {
        for (int i = 1; i < points.Length; i++)
        {
            double d = Dist(points[i - 1], points[i]);
            if (along <= d || i == points.Length - 1)
            {
                double t = d < 1e-9 ? 0 : Math.Clamp(along / d, 0, 1);
                return (points[i - 1].E + (points[i].E - points[i - 1].E) * t, points[i - 1].N + (points[i].N - points[i - 1].N) * t);
            }
            along -= d;
        }
        return points[^1];
    }

    internal static double Length((double E, double N)[] points)
    {
        double total = 0;
        for (int i = 1; i < points.Length; i++) total += Dist(points[i - 1], points[i]);
        return total;
    }

    private static string Header(string kind, RoadDesign d, int e0, int n0, int e1, int n1) => string.Create(CultureInfo.InvariantCulture,
        $"# {kind} pbf={d.Name} tlm={d.Name} bbox={e0 * 1000},{n0 * 1000},{(e1 + 1) * 1000},{(n1 + 1) * 1000} synthetic ({d.Label})\n");

    private static string Lanes(List<List<string>>? lanes) => lanes is null ? "" : string.Join('|', lanes.Select(l => string.Join(';', l)));
    private static string Values(List<string>? values, char by) => values is null ? "" : string.Join(by, values);
    private static string Count(int? n) => n?.ToString(CultureInfo.InvariantCulture) ?? "";

    /// <summary><c>osm_overlay.tsv</c> (format: docs/notes/tools/osm-overlay.md): a row per stretch (one over each road without), sorted by uuid.</summary>
    private static string Overlay(RoadDesign d, List<CompiledRoad> roads, int e0, int n0, int e1, int n1)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        // the bus lanes' columns (overlay v5/v6, #1107, with an empty trolley_wire), then the explicit cross sections' profile column
        // (v7, #2113): each written only by a design that has one, so every other design's overlay stays as it was (v4)
        bool bus = roads.Any(r => !r.IsTrack && r.Road.Stretches?.Any(s => s.BusLeft is not null || s.BusRight is not null) == true);
        bool profiles = DesignProfiles.Any(d);
        sb.Append(Header(profiles ? "osm_overlay v7" : bus ? "osm_overlay v6" : "osm_overlay v4", d, e0, n0, e1, n1));
        sb.Append("uuid\tpart\tfrom_m\tto_m\tosm_way\tdir\thighway\toneway\tlanes\tlanes_fwd\tlanes_bwd\twidth"
            + "\tsidewalk_left\tsidewalk_right\tcycleway_left\tcycleway_right\tturn_lanes_fwd\tturn_lanes_bwd\troundabout\ttram\tmaxspeed_fwd\tmaxspeed_bwd\tbicycle_lanes_fwd\tbicycle_lanes_bwd"
            + "\tdestination_fwd\tdestination_bwd\tdestination_lanes_fwd\tdestination_lanes_bwd" + (bus || profiles ? "\tbus_left\tbus_right\ttrolley_wire" : "")
            + (profiles ? "\tprofile" : "") + "\n");
        long way = d.Ids.OsmIdBase;
        foreach (var road in roads.Where(r => !r.IsTrack).OrderBy(r => r.Uuid, StringComparer.Ordinal))
        {
            var r = road.Road;
            double length = Length(road.Points);
            var rows = r.Stretches is { Count: > 0 } s ? s : [new DesignStretch { From = 0, To = length }];
            // a road's own profile holds between its stretches too: the gaps get a row of their own
            if (r.Profile is not null && r.Stretches is { Count: > 0 }) rows = WithGaps(r.Stretches, length);
            foreach (var row in rows)
            {
                var (sidewalkLeft, sidewalkRight) = SidewalkSides(row.Sidewalk ?? r.Sidewalk);
                sidewalkLeft = row.SidewalkLeft ?? sidewalkLeft;
                sidewalkRight = row.SidewalkRight ?? sidewalkRight;
                string cycleway = row.Cycleway ?? r.Cycleway ?? "";
                string cyclewayLeft = row.CyclewayLeft ?? cycleway, cyclewayRight = row.CyclewayRight ?? cycleway;
                string width = row.Width is { } w ? w.ToString("0.##", inv) : "";
                string oneWay = OneWayColumn(r.OneWay), lanes = Count(row.Lanes), lanesFwd = Count(row.LanesForward), lanesBwd = Count(row.LanesBackward);
                string turnFwd = Lanes(row.TurnForward), turnBwd = Lanes(row.TurnBackward), profile = "";
                if (DesignProfiles.Of(r, row) is { } strips)
                {
                    // the columns the rules read, as the profile has them, so every planner sees one picture
                    var x = DesignProfiles.ToSection(strips);
                    profile = x.Text;
                    if (oneWay == "") oneWay = x.OneWay > 0 ? "1" : x.OneWay < 0 ? "-1" : "0";
                    (lanes, lanesFwd, lanesBwd) = ("", Count(x.LanesForward), Count(x.LanesBackward));
                    width = x.CarriagewayWidth.ToString("0.##", inv);
                    var (left, right) = (x.Side(right: false), x.Side(right: true));
                    (sidewalkLeft, sidewalkRight) = (left.SidewalkDm > 0 ? "yes" : "no", right.SidewalkDm > 0 ? "yes" : "no");
                    (cyclewayLeft, cyclewayRight) = (Cycleway(left), Cycleway(right));
                    // turn:lanes per direction, left to right for that direction's drivers: the backward lanes seen from the far end
                    var fwdLanes = strips.Where(z => z.Kind == "lane" && z.Travel == "forward").Select(z => z.Turn ?? []).ToList();
                    var bwdLanes = strips.Where(z => z.Kind == "lane" && z.Travel == "backward").Select(z => z.Turn ?? []).Reverse().ToList();
                    turnFwd = fwdLanes.Any(t => t.Count > 0) ? Lanes(fwdLanes) : "";
                    turnBwd = bwdLanes.Any(t => t.Count > 0) ? Lanes(bwdLanes) : "";
                    // (#2930) a stretch's own turn lanes, more than the profile has that way: the pockets beside them, as a merged
                    // dual carriageway's row has OSM's
                    if (row.TurnForward is { } tf && tf.Count > fwdLanes.Count) turnFwd = Lanes(tf);
                    if (row.TurnBackward is { } tb && tb.Count > bwdLanes.Count) turnBwd = Lanes(tb);
                }
                sb.Append(inv, $"{road.Uuid}\t0\t{row.From:F1}\t{row.To:F1}\t{++way}\t+\t{r.Highway}\t{oneWay}\t{lanes}\t{lanesFwd}\t{lanesBwd}\t{width}")
                    .Append(inv, $"\t{sidewalkLeft}\t{sidewalkRight}\t{cyclewayLeft}\t{cyclewayRight}\t{turnFwd}\t{turnBwd}\t0\t{(row.Tram ? 1 : 0)}\t\t\t{Values(row.BikeForward, '|')}\t{Values(row.BikeBackward, '|')}")
                    .Append(inv, $"\t{Values(row.DestinationForward, ';')}\t{Values(row.DestinationBackward, ';')}\t{Lanes(row.DestinationLanesForward)}\t{Lanes(row.DestinationLanesBackward)}")
                    // (a profile has no bus lane, #2113: its row none either, as the validator warns)
                    .Append(bus || profiles ? (profile != "" ? "\t\t\t" : $"\t{row.BusLeft}\t{row.BusRight}\t") : "")
                    .Append(profiles ? $"\t{profile}\n" : "\n");
            }
        }
        return sb.ToString();
    }

    /// <summary>A side's <c>cycleway</c> column as an explicit profile has it (#2113): a path, a painted lane at the edge, or none.</summary>
    private static string Cycleway(RoadSide side) => side.HasTrack ? "track" : side.HasLane ? "lane" : "no";

    /// <summary>The stretches with a bare one in every gap between them (and before and after), in order.</summary>
    private static List<DesignStretch> WithGaps(List<DesignStretch> stretches, double length)
    {
        var all = new List<DesignStretch>();
        double at = 0;
        foreach (var s in stretches)
        {
            if (s.From > at + 0.05) all.Add(new DesignStretch { From = at, To = s.From });
            all.Add(s);
            at = Math.Max(at, s.To);
        }
        if (length > at + 0.05) all.Add(new DesignStretch { From = at, To = length });
        return all;
    }

    /// <summary>The overlay's <c>oneway</c> column (#2090): <c>1</c> along the drawing, <c>-1</c> against, <c>0</c> two-way, empty unknown (<c>OsmOverlayReader</c> reads no <c>yes</c>).</summary>
    internal static string OneWayColumn(string? oneWay) => oneWay switch
    {
        "yes" or "1" or "true" => "1",
        "-1" => "-1",
        "no" => "0",
        _ => "",
    };

    /// <summary>A both-sides OSM <c>sidewalk</c> as the overlay's two per-side columns (#2090), in the values <c>OsmOverlayReader</c> reads.</summary>
    internal static (string Left, string Right) SidewalkSides(string? sidewalk) => sidewalk switch
    {
        null => ("", ""),
        "yes" => ("yes", "yes"),   // the test region's value, written as before
        "both" => ("yes", "yes"),
        "left" => ("yes", "no"),
        "right" => ("no", "yes"),
        "none" => ("no", "no"),
        var v => (v, v),           // no, separate
    };

    /// <summary>
    /// <c>osm_nodes.tsv</c>: a <c>highway=traffic_signals</c> node on each signal node (at the end of the first road ending there,
    /// else starting there), sorted by uuid as the conflation writes them; then the crossing nodes, each an approach to the nearer end.
    /// </summary>
    private static string Nodes(RoadDesign d, List<CompiledRoad> roads, int e0, int n0, int e1, int n1, Func<DesignPoint, (double E, double N)> lv95)
    {
        var inv = CultureInfo.InvariantCulture;
        var rows = new List<(string Uuid, string Text)>();
        long id = d.Ids.OsmIdBase + 100;
        var carriageways = roads.Where(r => !r.IsTrack).ToList();
        foreach (var (je, jn) in d.Signals.SelectMany(s => (s.Nodes ?? [s.At]).Select(lv95)))
        {
            var (road, atEnd) = carriageways.Select(r => (r, true)).FirstOrDefault(x => Dist(x.r.Points[^1], (je, jn)) < DesignValidator.NodeSnap);
            if (road is null) (road, atEnd) = (carriageways.First(r => Dist(r.Points[0], (je, jn)) < DesignValidator.NodeSnap), false);
            double along = atEnd ? Length(road.Points) : 0;
            rows.Add((road.Uuid, string.Create(inv,
                $"signal\t{++id}\t{je:F1}\t{jn:F1}\t{road.Uuid}\t0\t{along:F1}\tnode\t{(atEnd ? "end" : "start")}\t{je:F1}\t{jn:F1}\t\t\t\t\t\thighway=traffic_signals\n")));
        }
        // stop signs (#2228): a highway=stop on the node for each road arriving there that stops (stop=all: every road)
        foreach (var stop in d.Stops ?? [])
        {
            var (je, jn) = lv95(stop.At);
            foreach (var road in carriageways)
            {
                if (!stop.All && !(stop.Roads?.Contains(road.Road.Id) ?? false)) continue;
                bool atEnd = Dist(road.Points[^1], (je, jn)) < DesignValidator.NodeSnap;
                if (!atEnd && Dist(road.Points[0], (je, jn)) >= DesignValidator.NodeSnap) continue;
                double along = atEnd ? Length(road.Points) : 0;
                string value = stop.All ? "all" : "", tags = stop.All ? "highway=stop;stop=all" : "highway=stop";
                rows.Add((road.Uuid, string.Create(inv,
                    $"stop\t{++id}\t{je:F1}\t{jn:F1}\t{road.Uuid}\t0\t{along:F1}\tnode\t{(atEnd ? "end" : "start")}\t{je:F1}\t{jn:F1}\t\t{value}\t\t\t\t{tags}\n")));
            }
        }
        // turn restrictions (#2228): one via the node, from-road and to-road both ending there
        foreach (var r in d.Restrictions ?? [])
        {
            var (je, jn) = lv95(r.At);
            (CompiledRoad Road, bool AtEnd)? End(string roadId)
            {
                foreach (var road in carriageways)
                {
                    if (road.Road.Id != roadId) continue;
                    if (Dist(road.Points[^1], (je, jn)) < DesignValidator.NodeSnap) return (road, true);
                    if (Dist(road.Points[0], (je, jn)) < DesignValidator.NodeSnap) return (road, false);
                }
                return null;
            }
            if (End(r.From) is not var (from, fromEnd) || End(r.To) is not var (to, toEnd))
                throw new InvalidOperationException($"restrictions[{r.Id}]: roads {r.From} and {r.To} must both end at its node");
            double along = fromEnd ? Length(from.Points) : 0;
            var (fe, fn) = fromEnd ? from.Points[^1] : from.Points[0];
            // a timed ban (#2265): the row's tags carry its condition, as P2's OSM import writes restriction:conditional
            if (r.Conditional is { } cond && (cond.Contains(';') || cond.Contains('\t')))
                throw new InvalidOperationException($"restrictions[{r.Id}].conditional: one rule, no ';' ({cond})");
            string rowTags = r.Conditional is { } c ? $"conditional={c}" : "";
            rows.Add((from.Uuid, string.Create(inv,
                $"restriction\t{++id}\t{je:F1}\t{jn:F1}\t{from.Uuid}\t0\t{along:F1}\tvia\t{(fromEnd ? "end" : "start")}\t{fe:F1}\t{fn:F1}\t\t{r.Kind}\t{to.Uuid}\t0\t{(toEnd ? "end" : "start")}\t{rowTags}\n")));
        }
        var sb = new StringBuilder();
        sb.Append(Header("osm_nodes v1", d, e0, n0, e1, n1));
        sb.Append("kind\tosm_id\te\tn\tuuid\tpart\talong_m\tjunction\tline_end\tend_e\tend_n\tdir\tvalue\tto_uuid\tto_part\tto_end\ttags\n");
        foreach (var (_, text) in rows.OrderBy(r => r.Uuid, StringComparer.Ordinal)) sb.Append(text);
        // the crossing nodes (#700): on their road, an approach to the road end within 30 m
        var byId = roads.ToDictionary(r => r.Road.Id, StringComparer.Ordinal);
        long crossingId = d.Ids.OsmIdBase + 500;
        foreach (var c in d.Crossings.OrderBy(c => byId[c.Road].Uuid, StringComparer.Ordinal))
        {
            var road = byId[c.Road];
            double length = Length(road.Points);
            var (e, n) = PointAlong(road.Points, c.Along);
            bool atEnd = length - c.Along < c.Along;
            var end = atEnd ? road.Points[^1] : road.Points[0];
            string tags = c.Tags is null ? "highway=crossing;crossing=" + c.Kind : string.Join(';', c.Tags.Select(t => t.Key + "=" + t.Value));
            sb.Append(inv, $"crossing\t{++crossingId}\t{e:F1}\t{n:F1}\t{road.Uuid}\t0\t{c.Along:F1}\tapproach\t{(atEnd ? "end" : "start")}\t{end.E:F1}\t{end.N:F1}\t\t{c.Kind}\t\t\t\t{tags}\n");
        }
        return sb.ToString();
    }

    /// <summary><c>tram_stops.tsv</c>: a point per stop, as swissTLM3D gives a stop.</summary>
    /// <summary>
    /// The bus stops (#2514) as the timetable's file has them: a line of its own per stop, its route a straight 40 m through the stop
    /// the way the buses drive, no trip (no bus runs in a design). Empty without stops.
    /// </summary>
    private static string TransitLines(RoadDesign d, Func<DesignPoint, (double E, double N)> lv95)
    {
        if (d.BusStops is not { Count: > 0 } stops) return "";
        const double half = 20;
        var file = new TransitLineFile();
        foreach (var s in stops)
        {
            var (e, n) = lv95(s.At);
            var (te, tn) = lv95(s.Toward);
            double len = Math.Sqrt((te - e) * (te - e) + (tn - n) * (tn - n));
            if (len < 1e-6) continue;
            var (ue, un) = ((te - e) / len, (tn - n) / len);
            var route = new[] { SwissGeodesy.ToEcef(e - ue * half, n - un * half, 0), SwissGeodesy.ToEcef(e + ue * half, n + un * half, 0) };
            file.Lines.Add(new TransitLineBuilder("design-" + s.Id, s.Id).Pattern(s.Name ?? s.Id, route).Stop(s.Name ?? s.Id, half, s.Side >= 0 ? 1 : -1, s.Id).Build());
        }
        return file.ToJson();
    }

    private static string TramStops(RoadDesign d, Func<DesignPoint, (double E, double N)> lv95)
    {
        var sb = new StringBuilder("name\te\tn\n");
        foreach (var s in d.TramStops)
        {
            var (e, n) = lv95(s.At);
            sb.Append(CultureInfo.InvariantCulture, $"{s.Name ?? s.Id}\t{e:F2}\t{n:F2}\n");
        }
        return sb.ToString();
    }

    /// <summary>Box buildings (walls and a flat roof) as the building stage writes them, in the tile of their middle: tile-local triangles, X east, Y up, Z south.</summary>
    /// <summary>A design building's GWR kind from its <see cref="DesignBuilding.Use"/> (#2374): flats unless it says otherwise.</summary>
    internal static BuildingKind KindOf(string? use) => use?.ToLowerInvariant() switch
    {
        "commercial" => BuildingKind.Commercial,
        "civic" => BuildingKind.Civic,
        "house" => BuildingKind.House,
        _ => BuildingKind.Apartment,
    };

    internal static List<BuildingTile> BuildingTilesOf(List<TileId> tiles,
        List<((double E, double N) Min, (double E, double N) Max, double Height, BuildingKind Kind)> boxes, double ground)
    {
        var result = new List<BuildingTile>();
        foreach (var id in tiles)
        {
            var list = new List<Building>();
            foreach (var (min, max, height, kind) in boxes.Where(b => TileId.FromLv95((b.Min.E + b.Max.E) * 0.5, (b.Min.N + b.Max.N) * 0.5) == id))
            {
                float x0 = (float)(min.E - id.MinE), x1 = (float)(max.E - id.MinE);
                float z0 = (float)(id.MaxN - max.N), z1 = (float)(id.MaxN - min.N);   // z0 north
                float y0 = (float)ground, y1 = (float)(ground + height);
                var t = new List<float>();
                void Quad(float ax, float az, float bx, float bz)   // a wall from a to b, outward on its left seen from above
                {
                    t.AddRange([ax, y0, az, bx, y0, bz, bx, y1, bz]);
                    t.AddRange([ax, y0, az, bx, y1, bz, ax, y1, az]);
                }
                Quad(x0, z0, x1, z0);   // north
                Quad(x1, z0, x1, z1);   // east
                Quad(x1, z1, x0, z1);   // south
                Quad(x0, z1, x0, z0);   // west
                t.AddRange([x0, y1, z0, x0, y1, z1, x1, y1, z1]);   // roof
                t.AddRange([x0, y1, z0, x1, y1, z1, x1, y1, z0]);
                list.Add(new Building { Kind = kind, Floors = (byte)Math.Round(height / 3), MinY = y0, MaxY = y1, Triangles = [.. t] });
            }
            result.Add(new BuildingTile { Id = id, Buildings = list });
        }
        return result;
    }
}
