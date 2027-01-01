using Microsoft.Data.Sqlite;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Rewrite;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Extracts swissTLM3D roads and railways for a set of tiles into .road files.
/// Geometry is clipped to tile boundaries and draped onto the terrain heightfield so
/// roads sit on the ground the game actually renders, rather than on TLM's own Z
/// (which comes from a different height model and would float or sink).
/// </summary>
public sealed class RoadExtractor
{
    private const double DrapeOffset = 0.35; // metres above the terrain surface

    /// <summary>
    /// Extra lift per road class, so ribbons that share ground do not fight for depth.
    ///
    /// <para>
    /// TLM centrelines meet exactly at a junction: an exit ramp starts on the motorway
    /// centreline, a side road ends on the through road. Both are draped from the same
    /// heightfield with the same offset, so their ribbons come out coplanar and the
    /// overlap tears into flickering stripes wherever they cross. Ordering them by class
    /// puts the bigger road on top — 1.2 cm per class step is invisible at this fidelity
    /// but decisive for the depth test.
    /// </para>
    ///
    /// <para>
    /// The arithmetic only makes sense for the ordered road classes 0..12. The aerial, water
    /// and wall families that follow are not part of that ordering and would come out
    /// negative, sinking a stream into the ground.
    /// </para>
    /// </summary>
    private static double ClassLift(RoadClass cls)
    {
        // own Z; nothing to bias
        if (RoadFormat.IsAerial(cls) || RoadFormat.IsWall(cls)) return 0;
        if (RoadFormat.IsWatercourse(cls)) return 0.06;         // just clear of the terrain
        return (12 - (int)cls) * 0.012;
    }

    /// <summary>
    /// Max spacing between draped points. TLM3D puts vertices only where the road
    /// changes direction, so a straight run can span 50 m+; sampling the terrain only at
    /// those vertices makes the ribbon cut through every bump in between and appear
    /// dashed. Roughly 2 samples per terrain cell (2 m grid) tracks the ground closely.
    /// </summary>
    private const double MaxDrapeSpacing = 4.0;

    /// <summary>
    /// Length over which a bridge deck or tunnel invert eases into the draped road at a
    /// real abutment or portal. Without it the surveyed structure height meets the draped
    /// approach at a step, and the carriageway visibly breaks.
    ///
    /// The blend is applied as a *decaying offset measured at the abutment*, never as an
    /// interpolation toward the ground under each deck point. The latter is what the first
    /// version did, and on a span shorter than 2x this length the two end blends overlap
    /// and pull the middle of the deck down toward the river bed — a deep V in the middle
    /// of a viaduct, which is exactly the artefact this constant was meant to remove.
    /// </summary>
    private const double EndBlendM = 9.0;

    /// <summary>
    /// Largest step an approach may ramp through to reach a deck. Beyond this something is
    /// wrong with one of the two heights and it is safer to leave the join alone than to
    /// throw the road tens of metres into the air.
    /// </summary>
    private const double MaxApproachStep = 20.0;

    /// <summary>Tolerance for deciding two polyline endpoints are the same place, in metres.</summary>
    private const double JoinTolerance = 0.1;

    /// <summary>Keeps each segment within the u16 point count of the .road format.</summary>
    private const int MaxPointsPerSegment = 4096;

    private static readonly string[] RoadColumns =
    {
        "uuid", "objektart", "belagsart", "wanderwege",
        "verkehrsbeschraenkung", "richtungsgetrennt", "kunstbaute",
        // v3 attributes; value domains in docs/notes/tools/tlm-road-attribute-domains.md
        "kreisel", "verkehrsbedeutung", "eigentuemer", "stufe",
    };

    private static readonly string[] RailColumns =
    {
        "objektart", "kunstbaute", "anzahl_spuren", "verkehrsmittel",
        "zahnradbahn", "standseilbahn", "ausser_betrieb", "auf_strasse",
        // #2063: the row's key for the OSM rail overlay, and TLM's siding flag (a track's role where OSM gives none)
        "uuid", "anschlussgleis",
    };

    /// <summary>Aerial ropeways carry only the type and the geometry.</summary>
    private static readonly string[] TypeOnlyColumns = { "objektart" };

    /// <summary><c>verlauf</c> says whether the channel is on the surface or in a pipe.</summary>
    private static readonly string[] WaterColumns = { "objektart", "verlauf" };

    private readonly string? _gpkgPath;
    private readonly HashSet<string> _cycleUuids = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _mtbUuids = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A line from a source other than swissTLM3D (#2217, OSM's ways outside Switzerland): on the space's plane, its heights
    /// above sea level used only where it is a structure (bridge, tunnel), keyed for its overlay row like a TLM line.
    /// </summary>
    public sealed record SourceLine(GeoPackageReader.Polyline Line, RoadClass Cls, RoadSurface Surface, RoadFlags Flags,
        float Width, RoadAttributes Attr, string Uuid, int Part)
    {
        /// <summary>
        /// Windows where the drape is lowered to a straight line between two ground heights (#3309: under a deck the DTM keeps),
        /// or raised to it (#3381: an approach across a lower line's cutting, at its bridge's end).
        /// </summary>
        public Notch[]? Notches { get; init; }
    }

    /// <summary>
    /// A window of a draped line: from <see cref="From"/> to <see cref="To"/> metres along it, the line lies no higher (#3309), or
    /// with <see cref="Raise"/> no lower (#3381), than straight between the ground heights <see cref="ZFrom"/> and
    /// <see cref="ZTo"/> (plus the drape's lift).
    /// </summary>
    public readonly record struct Notch(double From, double To, double ZFrom, double ZTo, bool Raise = false);

    /// <summary>An extractor of other sources' lines alone (no swissTLM3D, #2217).</summary>
    public RoadExtractor() { }

    public RoadExtractor(string gpkgPath, string? routeKeysPath)
    {
        _gpkgPath = gpkgPath;
        if (routeKeysPath != null && File.Exists(routeKeysPath))
            LoadRouteKeys(routeKeysPath);
    }

    public int CycleKeyCount => _cycleUuids.Count;
    public int MtbKeyCount => _mtbUuids.Count;

    private void LoadRouteKeys(string path)
    {
        using var conn = GeoPackageReader.Open(path);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "select uuid, kind from route_key";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            string uuid = r.GetString(0);
            if (r.GetString(1) == "cycle") _cycleUuids.Add(uuid);
            else _mtbUuids.Add(uuid);
        }
    }

    /// <summary>
    /// Extracts the space's written tiles (<see cref="IRoadSpace{TTile}.Tiles"/>): the LV95 build's km tiles, or a
    /// work frame's leaves. Its ground (<see cref="IRoadSpace{TTile}.Ground"/>) returns the terrain altitude at a
    /// plane position, or null where there is none (the road keeps its TLM Z when a whole piece has none).
    /// </summary>
    public Extraction<TTile> Extract<TTile>(IRoadSpace<TTile> space, IReadOnlyList<SourceLine>? lines = null) where TTile : struct, IEquatable<TTile>
    {
        var pass = new Extraction<TTile>(this, space, lines);
        pass.Run();
        return pass;
    }

    private static (long, long) JoinKey(double e, double n) =>
        ((long)Math.Round(e / JoinTolerance), (long)Math.Round(n / JoinTolerance));

    /// <summary>One extraction over a space: its tiles, holes and source keys, and the state the lines share while it runs.</summary>
    public sealed class Extraction<TTile> where TTile : struct, IEquatable<TTile>
    {
        private readonly RoadExtractor _owner;
        private readonly IRoadSpace<TTile> _space;
        private readonly Func<double, double, double?> _heightOf;

        private readonly IReadOnlyList<SourceLine>? _lines;

        internal Extraction(RoadExtractor owner, IRoadSpace<TTile> space, IReadOnlyList<SourceLine>? lines = null)
        {
            _owner = owner;
            _lines = lines;
            _space = space;
            _heightOf = space.Ground.Sample;
        }

        /// <summary>The extracted tiles, every written tile (empty ones too).</summary>
        public Dictionary<TTile, RoadTile> Tiles { get; private set; } = new();

        /// <summary>Terrain quads to drop so tunnel portals are open, per written tile that has any.</summary>
        public Dictionary<TTile, HashSet<int>> Holes { get; } = new();

        /// <summary>
        /// Where each emitted segment came from, aligned with <see cref="RoadTile.Segments"/>: the TLM
        /// uuid, the part (LineString index) and the 2D distance along that part to the segment's
        /// first point, in the key format of the OSM overlay (docs/notes/tools/osm-overlay.md).
        /// Null for features that are not TLM road lines. Read by the road network stage.
        /// </summary>
        public Dictionary<TTile, List<RawRoads.Key?>> SourceKeys { get; } = new();

        /// <summary>One TLM line with its resolved attributes, held until the join index is built.</summary>
        private sealed record PendingLine(GeoPackageReader.Polyline Line, RoadClass Cls,
            RoadSurface Surface, RoadFlags Flags, float Width, RoadAttributes Attr, string? Uuid, int Part, Notch[]? Notches = null)
        {
            public bool IsStructure => (Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0;
        }

        private readonly List<PendingLine> _pending = new();
        private readonly HashSet<(long, long)> _openEnds = new(), _lonelyTunnelEnds = new();

        /// <summary>
        /// The portals of a tunnel line: its ends that meet a road or a rail, or nothing, where the bore
        /// meets the surface (<see cref="RoadTunnels.AtSurface"/>: not a gap in an underground line).
        /// </summary>
        private List<(double E, double N)> Portals(GeoPackageReader.Polyline line, RoadClass cls)
        {
            var portals = new List<(double E, double N)>();
            foreach (int i in new[] { 0, line.Count - 1 })
            {
                var key = JoinKey(line.E[i], line.N[i]);
                if (!_openEnds.Contains(key) && !_lonelyTunnelEnds.Contains(key)) continue;
                double ground = _heightOf(line.E[i], line.N[i]) ?? double.NaN;
                if (!RoadTunnels.AtSurface(ground, line.Z[i], RoadFormat.TunnelHeight(cls))) continue;
                portals.Add((line.E[i], line.N[i]));
            }
            return portals;
        }

        /// <summary>
        /// Surveyed height at each structure endpoint, so an approach road knows what it has to
        /// meet. Keyed on the position rounded to <see cref="JoinTolerance"/>.
        /// </summary>
        private readonly Dictionary<(long, long), double> _structureEnds = new();

        /// <summary>How many structure endpoints share a position — two means a mid-span join.</summary>
        private readonly Dictionary<(long, long), int> _structureEndCount = new();

        internal Dictionary<TTile, RoadTile> Run()
        {
            var tiles = _space.Tiles;
            var result = tiles.ToDictionary(t => t, _space.NewTile);
            Tiles = result;
            if (tiles.Count == 0) return result;

            _pending.Clear();
            SourceKeys.Clear();
            foreach (var t in tiles) SourceKeys[t] = new List<RawRoads.Key?>();
            _structureEnds.Clear();
            _structureEndCount.Clear();

            if (_owner._gpkgPath is { } gpkg)
            {
                // lines look at their neighbours (bridge ends, tunnel portals), hence the ring
                var region = _space.Lv95Region(TileRegion.RingM);
                using var conn = GeoPackageReader.Open(gpkg);
                ExtractRoads(conn, region);
                ExtractRailways(conn, region);
                ExtractAerial(conn, region);
                ExtractWatercourses(conn, region);
                ExtractDefences(conn, region);
            }
            // other sources' lines (#2217), after TLM's: the same drape, structure ends, portals and keys
            foreach (var l in _lines ?? [])
                if (l.Line.Count >= 2)
                    _pending.Add(new PendingLine(l.Line, l.Cls, l.Surface, l.Flags, l.Width, l.Attr, l.Uuid, l.Part, l.Notches));

            // Where a deck or bore ends, note the height it ends at. The approach road is a
            // separate TLM feature, so this is the only way it can learn what to ramp up to —
            // and ramping the approach is what keeps the deck itself dead flat.
            foreach (var p in _pending)
            {
                if (!p.IsStructure) continue;
                foreach (int i in new[] { 0, p.Line.Count - 1 })
                {
                    var key = JoinKey(p.Line.E[i], p.Line.N[i]);
                    _structureEnds[key] = p.Line.Z[i];
                    _structureEndCount[key] = _structureEndCount.GetValueOrDefault(key) + 1;
                }
            }

            // Every end of a non-tunnel line, and how many tunnel lines end at each point: a tunnel
            // end that meets a road or a rail (or nothing at all) is a portal; one that only meets
            // the next tunnel feature is not, and no ground is carved there.
            _openEnds.Clear();
            var tunnelEnds = new Dictionary<(long, long), int>();
            foreach (var p in _pending)
                foreach (int i in new[] { 0, p.Line.Count - 1 })
                {
                    var key = JoinKey(p.Line.E[i], p.Line.N[i]);
                    if ((p.Flags & RoadFlags.Tunnel) != 0) tunnelEnds[key] = tunnelEnds.GetValueOrDefault(key) + 1;
                    else _openEnds.Add(key);
                }
            _lonelyTunnelEnds.Clear();
            foreach (var (key, count) in tunnelEnds) if (count == 1) _lonelyTunnelEnds.Add(key);

            foreach (var p in _pending)
                Emit(p, result);

            _pending.Clear();
            return result;
        }

        private void ExtractRoads(SqliteConnection conn, ISourceRegion region)
        {
            foreach (var reader in GeoPackageReader.TileRows(conn, "tlm_strassen_strasse", "geom", RoadColumns, region))
            {
                string? uuid = reader.IsDBNull(0) ? null : reader.GetString(0);
                if (RoadFormat.IsNotDrivableSurface(Str(reader, 1))) continue;
                var cls = RoadFormat.ParseClass(Str(reader, 1));
                var surface = RoadFormat.ParseSurface(Str(reader, 2));
                var flags = RoadFormat.ParseFlags(Str(reader, 3), Str(reader, 6), Str(reader, 4), Str(reader, 5));

                if (uuid != null)
                {
                    if (_owner._cycleUuids.Contains(uuid)) flags |= RoadFlags.Cycle;
                    if (_owner._mtbUuids.Contains(uuid)) flags |= RoadFlags.MountainBike;
                }

                var attr = new RoadAttributes(
                    Flags: RoadFormat.ParseAttrFlags(Str(reader, 7), Str(reader, 9)),
                    Layer: RoadFormat.LayerFor(Str(reader, 10), flags),
                    Priority: RoadFormat.PriorityFor(cls, Str(reader, 8)),
                    WidthCm: RoadFormat.NominalWidthCm(Str(reader, 1)));
                Collect(reader, cls, surface, flags, RoadFormat.WidthFor(cls, flags), attr, uuid);
            }
        }

        /// <summary>
        /// Aerial ropeways. These keep their surveyed Z — see <see cref="RoadFormat.IsAerial"/> —
        /// so unlike everything else here the height is the answer, not a starting point.
        /// </summary>
        private void ExtractAerial(SqliteConnection conn, ISourceRegion region)
        {
            foreach (var reader in GeoPackageReader.TileRows(conn, "tlm_oev_uebrige_bahn", "geom", TypeOnlyColumns, region))
            {
                if (RoadFormat.ParseAerial(Str(reader, 0)) is not { } cls) continue;
                Collect(reader, cls, RoadSurface.Unknown, RoadFlags.None, RoadFormat.DefaultWidth(cls));
            }
        }

        /// <summary>
        /// Watercourses. Draped like a road, because their surveyed Z sits on the ground anyway —
        /// measured against our own heightfield, the median offset is −0.14 m.
        /// </summary>
        private void ExtractWatercourses(SqliteConnection conn, ISourceRegion region)
        {
            foreach (var reader in GeoPackageReader.TileRows(conn, "tlm_gewaesser_fliessgewaesser", "geom", WaterColumns, region))
            {
                if (RoadFormat.ParseWatercourse(Str(reader, 0)) is not { } cls) continue;

                // A culverted channel is in a pipe under the ground. TLM maps them as ordinary
                // watercourses and they are not a small share: 179 of the 423 around Riddes alone.
                // Drawing them puts streams down the middle of village streets.
                if (Str(reader, 1) is { } verlauf
                    && verlauf.StartsWith("Unterirdisch", StringComparison.Ordinal)) continue;

                Collect(reader, cls, RoadSurface.Natural, RoadFlags.None, RoadFormat.DefaultWidth(cls));
            }
        }

        /// <summary>
        /// Protective works and walls. Like ropeways these keep their surveyed Z, because for an
        /// avalanche barrier that Z is the top of the structure; the mesh builder grows each wall
        /// from the terrain up to it.
        /// </summary>
        private void ExtractDefences(SqliteConnection conn, ISourceRegion region)
        {
            foreach (var reader in GeoPackageReader.TileRows(conn, "tlm_bauten_verbauung", "geom", TypeOnlyColumns, region))
            {
                if (RoadFormat.ParseDefence(Str(reader, 0)) is not { } cls) continue;
                Collect(reader, cls, RoadSurface.Unknown, RoadFlags.None, RoadFormat.DefaultWidth(cls));
            }

            foreach (var reader in GeoPackageReader.TileRows(conn, "tlm_bauten_mauer", "geom", TypeOnlyColumns, region))
                Collect(reader, RoadClass.Wall, RoadSurface.Unknown, RoadFlags.None,
                    RoadFormat.DefaultWidth(RoadClass.Wall));
        }

        private void ExtractRailways(SqliteConnection conn, ISourceRegion region)
        {
            foreach (var reader in GeoPackageReader.TileRows(conn, "tlm_oev_eisenbahn", "geom", RailColumns, region))
            {
                string? objektart = Str(reader, 0);
                var flags = RoadFormat.ParseFlags(null, Str(reader, 1), null, null);

                if (objektart != null && objektart.StartsWith("Schmalspur", StringComparison.Ordinal))
                    flags |= RoadFlags.NarrowGauge;
                if (!reader.IsDBNull(2) && reader.GetInt32(2) >= 2)
                    flags |= RoadFlags.DoubleTrack;
                if (Str(reader, 3) is "Tram" or "Metro")
                    flags |= RoadFlags.Tramway;
                if (IsTrue(Str(reader, 4))) flags |= RoadFlags.RackRailway;
                if (IsTrue(Str(reader, 5))) flags |= RoadFlags.Funicular;
                if (IsTrue(Str(reader, 6))) flags |= RoadFlags.Disused;

                // formation is wider for double track
                float width = (flags & RoadFlags.DoubleTrack) != 0 ? 9.0f
                    : (flags & RoadFlags.NarrowGauge) != 0 ? 3.6f : 4.6f;

                // auf_strasse: the track runs in a street (#124); the network stage embeds it
                var attrFlags = IsTrue(Str(reader, 7)) ? RoadAttrFlags.OnStreet : RoadAttrFlags.None;
                var more = IsTrue(Str(reader, 9)) ? RoadAttrFlags2.RailSiding : RoadAttrFlags2.None;
                Collect(reader, RoadClass.Railway, RoadSurface.Unknown, flags, width,
                    new RoadAttributes(Flags: attrFlags, Layer: RoadFormat.LayerFor(null, flags), More: more), uuid: Str(reader, 8));
            }
        }

        private void Collect(GeoPackageReader.Row reader, RoadClass cls, RoadSurface surface,
            RoadFlags flags, float width, RoadAttributes attr = default, string? uuid = null)
        {
            int geomIndex = reader.FieldCount - 1;
            if (reader.IsDBNull(geomIndex)) return;

            var parts = GeoPackageReader.ParseLines((byte[])reader.GetValue(geomIndex));
            for (int part = 0; part < parts.Count; part++)
                if (parts[part].Count >= 2)
                    _pending.Add(new PendingLine(_space.FromLv95(parts[part]), cls, surface, flags, width, attr, uuid, part));
        }

        private void Emit(PendingLine p, Dictionary<TTile, RoadTile> result)
        {
            var (line, cls, surface, flags, width) = (p.Line, p.Cls, p.Surface, p.Flags, p.Width);
            {
                // 2D distance along the TLM part to the current piece's first point (overlay key)
                double pieceFrom = 0;
                foreach (var piece in _space.Split(line))
                {
                    double from = pieceFrom;
                    for (int i = 1; i < piece.Points.Count; i++)
                        pieceFrom += Math.Sqrt(
                            (piece.Points[i].E - piece.Points[i - 1].E) * (piece.Points[i].E - piece.Points[i - 1].E) +
                            (piece.Points[i].N - piece.Points[i - 1].N) * (piece.Points[i].N - piece.Points[i - 1].N));
                    // a portal just off the written tiles still opens their quads within reach (the cube's frames)
                    if ((flags & RoadFlags.Tunnel) != 0 && _space.Carves(piece.Tile))
                        TunnelCarver.Carve(piece.Points, RoadFormat.TunnelWidth(cls, flags), _space, Holes, Portals(line, cls));
                    if (!result.TryGetValue(piece.Tile, out var tile)) continue;

                    // bridges, tunnels and aerial ropeways keep their surveyed height; everything
                    // else is draped so it follows the terrain the player actually walks on. For a
                    // cableway the Z *is* the answer — draping one would lay the cable on the ground.
                    bool useOwnZ = (flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0
                        || RoadFormat.IsAerial(cls) || RoadFormat.IsWall(cls);
                    // structures need densifying too, otherwise the end blend has nowhere to
                    // interpolate across.
                    //
                    // An aerial ropeway is the one thing that must NOT be densified. Densifying
                    // exists to give the drape enough samples to follow the ground, and a cable is
                    // not draped — but the renderer puts a tower under every vertex, so a 4 m
                    // spacing turns a gondola line into a picket fence marching up the mountain.
                    // The surveyed vertices are already exactly where the real pylons are, because
                    // that is where a cable changes direction.
                    var dense = RoadFormat.IsAerial(cls) ? piece.Points : Densify(piece.Points);

                    // cumulative distance, used to ease structure heights into the approach
                    var along = new double[dense.Count];
                    for (int i = 1; i < dense.Count; i++)
                        along[i] = along[i - 1] + Math.Sqrt(
                            (dense[i].E - dense[i - 1].E) * (dense[i].E - dense[i - 1].E) +
                            (dense[i].N - dense[i - 1].N) * (dense[i].N - dense[i - 1].N));
                    double total = along[^1];

                    var draped = DrapeHeights(dense, _heightOf, DrapeOffset + ClassLift(cls));
                    LimitGrade(dense, draped, MaxGrade(cls, flags));
                    if (p.Notches != null && !useOwnZ) Lower(p.Notches, from, along, draped, DrapeOffset + ClassLift(cls));

                    // A DRAPED road that ends where a deck or bore begins ramps up to meet it.
                    // Moving the approach, not the structure, is what keeps the deck flat: it is
                    // the embankment that climbs to a bridge in the real world, and swissALTI3D
                    // does not model that embankment, so the drape sits too low by exactly this
                    // much. Structures themselves get no blend at all.
                    double deltaStart = 0, deltaEnd = 0;
                    if (!useOwnZ)
                    {
                        deltaStart = ApproachDelta(piece.AtLineStart, dense[0], draped[0]);
                        deltaEnd = ApproachDelta(piece.AtLineEnd, dense[^1], draped[^1]);
                    }
                    // never let the two ramps meet in the middle of a short piece
                    double blendLen = Math.Min(EndBlendM, Math.Max(total * 0.5, 0.5));

                    // point counts are u16 in the file format; emit in chunks that share a
                    // vertex so the ribbon stays visually continuous across the split
                    for (int start = 0; start < dense.Count - 1; start += MaxPointsPerSegment - 1)
                    {
                        int count = Math.Min(MaxPointsPerSegment, dense.Count - start);
                        var pts = new float[count * 3];
                        for (int i = 0; i < count; i++)
                        {
                            int gi = start + i;
                            var (e, n, z) = dense[gi];
                            // A deck or bore is exactly its surveyed height, end to end. The
                            // approach carries the whole mismatch, fading it out inland.
                            double y = useOwnZ
                                ? z
                                : draped[gi]
                                  + deltaStart * Falloff(along[gi], blendLen)
                                  + deltaEnd * Falloff(total - along[gi], blendLen);

                            (pts[i * 3 + 0], pts[i * 3 + 1], pts[i * 3 + 2]) = _space.ToTile(piece.Tile, e, n, y);
                        }

                        tile.Segments.Add(new RoadSegment
                        {
                            Class = cls, Surface = surface, Flags = flags, Width = width, Points = pts,
                            Attributes = p.Attr,
                        });
                        SourceKeys[piece.Tile].Add(p.Uuid is null ? null
                            : new RawRoads.Key(p.Uuid, p.Part, from + along[start]));
                    }
                }
            }
        }

        /// <summary>
        /// How far this end of a draped road has to rise (or fall) to meet the structure that
        /// continues from it. Zero unless the end really is a true polyline end that coincides
        /// with a deck or bore endpoint.
        /// </summary>
        private double ApproachDelta(bool atTrueEnd, (double E, double N, double Z) end, double draped)
        {
            if (!atTrueEnd) return 0;
            if (!_structureEnds.TryGetValue(JoinKey(end.E, end.N), out double structureZ)) return 0;
            double delta = structureZ - draped;
            return Math.Abs(delta) <= MaxApproachStep ? delta : 0;
        }
    }

    /// <summary>
    /// Steepest gradient a draped centreline of this class is allowed to take, as rise over
    /// run. Deliberately about double the real-world maximum — the point is not to enforce
    /// engineering standards but to reject terrain the road cannot possibly be following.
    /// </summary>
    private static double MaxGrade(RoadClass cls, RoadFlags flags)
    {
        // stairs and via ferrata really do go straight up
        if ((flags & RoadFlags.Stairs) != 0) return double.MaxValue;
        if (cls == RoadClass.Railway)
            return (flags & (RoadFlags.RackRailway | RoadFlags.Funicular)) != 0 ? 1.2 : 0.12;
        // an Alpinwanderweg is allowed to be near-vertical; a marked footpath is not
        if ((flags & RoadFlags.MountainHiking) != 0) return 1.2;
        return cls switch
        {
            RoadClass.Motorway or RoadClass.Expressway => 0.20,
            RoadClass.Track => 0.50,
            RoadClass.Path or RoadClass.Link or RoadClass.Unknown => 0.55,

            // A mountain stream really does fall over a cliff, so clamping it to a road's
            // gradient would lift the bed clear of the gorge it runs in. A bisse is the
            // opposite case: it was dug to hold a near-constant fall, so a steep step in one
            // is a drape artefact and gets clamped like a road.
            RoadClass.Watercourse or RoadClass.DryChannel => 2.0,
            RoadClass.Bisse => 0.30,

            _ => 0.35,
        };
    }

    /// <summary>A draped piece starting <paramref name="from"/> metres along its line, lowered or raised in each window it reaches (#3309, #3381).</summary>
    internal static void Lower(Notch[] notches, double from, double[] along, double[] y, double lift)
    {
        // a window's ends are distances along the source line, this piece's are summed over its densified points:
        // a line's last point can land a hair past a window that ends there, and must still be in it (#3396: an
        // approach whose end at its bridge kept the old drape got the whole step back as its end blend, a bump)
        const double Edge = 0.01;
        for (int i = 0; i < y.Length; i++)
        {
            double m = from + along[i];
            foreach (var n in notches)
            {
                if (m < n.From - Edge || m > n.To + Edge) continue;
                double t = Math.Clamp((m - n.From) / Math.Max(n.To - n.From, 1e-6), 0, 1);
                double z = n.ZFrom + (n.ZTo - n.ZFrom) * t + lift;
                if (n.Raise ? z > y[i] : z < y[i]) y[i] = z;
            }
        }
    }

    /// <summary>
    /// Pulls each interior vertex back inside the gradient its neighbours allow.
    ///
    /// A TLM centreline that runs along the lip of a cliff samples the heightfield either
    /// side of a near-vertical face, so a path at 2400 m picks up a 100 m step between two
    /// vertices 4 m apart — a spike the road obviously does not have. Only interior points
    /// move, and only far enough to satisfy the bound, so a genuinely steep alpine track is
    /// left exactly as draped. Several passes let a wider excursion erode from both sides.
    /// </summary>
    private static void LimitGrade(List<(double E, double N, double Z)> pts, double[] y, double maxGrade)
    {
        if (double.IsPositiveInfinity(maxGrade) || maxGrade == double.MaxValue || y.Length < 3) return;

        for (int pass = 0; pass < 24; pass++)
        {
            bool changed = false;
            for (int i = 1; i < y.Length - 1; i++)
            {
                double back = Dist(pts[i - 1], pts[i]);
                double fwd = Dist(pts[i], pts[i + 1]);
                double lo = Math.Max(y[i - 1] - maxGrade * back, y[i + 1] - maxGrade * fwd);
                double hi = Math.Min(y[i - 1] + maxGrade * back, y[i + 1] + maxGrade * fwd);
                if (lo > hi) continue;   // neighbours already disagree by more than the bound
                double clamped = Math.Clamp(y[i], lo, hi);
                if (Math.Abs(clamped - y[i]) > 1e-6) { y[i] = clamped; changed = true; }
            }
            if (!changed) break;
        }
    }

    private static double Dist((double E, double N, double Z) a, (double E, double N, double Z) b)
        => Math.Sqrt((b.E - a.E) * (b.E - a.E) + (b.N - a.N) * (b.N - a.N));

    /// <summary>
    /// 1 at the abutment, smoothly 0 at <paramref name="len"/> and beyond. Smoothstep, so
    /// the deck leaves the abutment with zero slope change and the join shows no kink.
    /// </summary>
    private static double Falloff(double distance, double len)
    {
        if (distance >= len) return 0;
        double t = Math.Clamp(distance / len, 0, 1);
        return 1 - t * t * (3 - 2 * t);
    }

    /// <summary>
    /// Draped height per point, with gaps filled in.
    ///
    /// <paramref name="heightOf"/> returns null wherever the heightfield is not loaded —
    /// most often at a tile boundary that falls on the edge of the current batch. Taking
    /// TLM's own Z there instead mixes two different height models mid-polyline, and since
    /// they disagree by metres the road grows a spike at that one vertex. Interpolating
    /// across the gap from the neighbours keeps the ribbon continuous; TLM Z is used only
    /// if the whole piece missed the heightfield.
    /// </summary>
    private static double[] DrapeHeights(List<(double E, double N, double Z)> pts,
        Func<double, double, double?> heightOf, double offset)
    {
        int n = pts.Count;
        var y = new double[n];
        var known = new bool[n];

        for (int i = 0; i < n; i++)
        {
            double? h = heightOf(pts[i].E, pts[i].N);
            if (h != null) { y[i] = h.Value + offset; known[i] = true; }
        }

        int firstKnown = Array.IndexOf(known, true);
        if (firstKnown < 0)
        {
            for (int i = 0; i < n; i++) y[i] = pts[i].Z + offset;
            return y;
        }

        for (int i = 0; i < firstKnown; i++) y[i] = y[firstKnown];
        int lastKnown = Array.LastIndexOf(known, true);
        for (int i = lastKnown + 1; i < n; i++) y[i] = y[lastKnown];

        // interior runs of unknowns: straight line between the bracketing known heights
        int gapStart = -1;
        for (int i = firstKnown; i <= lastKnown; i++)
        {
            if (!known[i]) { if (gapStart < 0) gapStart = i; continue; }
            if (gapStart >= 0)
            {
                double a = y[gapStart - 1], b = y[i];
                int span = i - (gapStart - 1);
                for (int k = gapStart; k < i; k++)
                    y[k] = a + (b - a) * (k - (gapStart - 1)) / span;
                gapStart = -1;
            }
        }
        return y;
    }

    /// <summary>Inserts intermediate vertices so no span exceeds <see cref="MaxDrapeSpacing"/>.</summary>
    private static List<(double E, double N, double Z)> Densify(List<(double E, double N, double Z)> pts)
    {
        var outPts = new List<(double, double, double)>(pts.Count * 2);
        for (int i = 0; i < pts.Count - 1; i++)
        {
            var a = pts[i];
            var b = pts[i + 1];
            outPts.Add(a);

            double len = Math.Sqrt((b.E - a.E) * (b.E - a.E) + (b.N - a.N) * (b.N - a.N));
            int steps = (int)Math.Ceiling(len / MaxDrapeSpacing);
            // guard against absurd vertex counts on very long straight runs
            steps = Math.Min(steps, 512);
            for (int s = 1; s < steps; s++)
            {
                double t = (double)s / steps;
                outPts.Add((a.E + (b.E - a.E) * t, a.N + (b.N - a.N) * t, a.Z + (b.Z - a.Z) * t));
            }
        }
        outPts.Add(pts[^1]);
        return outPts;
    }

    private static string? Str(GeoPackageReader.Row r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    /// <summary>TLM3D booleans arrive as German words, not 0/1.</summary>
    private static bool IsTrue(string? v) => v is "Wahr" or "true" or "Ja" or "1";
}
