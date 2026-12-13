namespace UnitSport.Tools.RoadGen.Design;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Rewrite;

/// <summary>
/// A design planned on cells finer than the km tiles (#2123, <see cref="DesignArea.CellM"/>): the unit an edit's rebuild keeps or
/// replaces is a cell, so an edit in a dense km² plans its own neighbourhood again, not the whole km. The compiled design's raw
/// km pieces are joined back into whole lines and cut at the cells (as <c>--tiling-check</c> does, #1660: the stage sees no tile
/// edge but where it writes), the buildings moved into each cell's square, and the stage run on <see cref="GridUnits"/>; the
/// finished cells are merged back into km tiles (<see cref="Merge"/>), the export's and the game's frame. The game's own builds
/// never come here: they keep the km tiles (docs/notes/tools/roadgen-junction-rebuild.md).
/// </summary>
public sealed class CellRegion
{
    public required GridUnits Units { get; init; }
    /// <summary>Per cell the raw pieces of the lines crossing it (in the cell's frame) and their keys.</summary>
    public required Dictionary<TileId, List<(RoadSegment Segment, RawRoads.Key? Key)>> Roads { get; init; }
    /// <summary>The cells with roads, in id order (the stage's targets).</summary>
    public required List<TileId> Cells { get; init; }
    public required MemoryRegion Source { get; init; }

    private readonly Dictionary<TileId, BuildingTile?> _buildings = [];
    private readonly Dictionary<TileId, BuildingTile?> _km = [];

    /// <summary>The cells of a compiled design (its km raw tiles joined and cut again), on a grid of <paramref name="cellM"/> m from the plane's origin.</summary>
    public static CellRegion Of(CompiledDesign compiled, double cellM)
    {
        var units = new GridUnits(0, 0, 0, cellM) { Profile = compiled.Design.RulesId };
        var region = compiled.Region;
        var pieces = new List<LineJoin.Piece>();
        foreach (var id in region.RoadTiles)
        {
            if (!region.RawRoads.TryGetValue(id, out var raw)) continue;
            RoadTile tile;
            using (var ms = new MemoryStream(raw.Road, writable: false)) tile = RoadCodec.Decode(ms);
            var keys = raw.Keys is { } text ? RawRoads.ParseKeys(MemoryRegion.Lines(text).ToArray(), tile.Segments.Count) : null;
            for (int i = 0; i < tile.Segments.Count; i++) pieces.Add(new LineJoin.Piece(id, i, tile.Segments[i], keys?[i]));
        }
        var lines = LineJoin.Join(pieces, Lv95Units.Instance);
        // on the plane's lattice, as a source's points must be (#1691: every cell's frame reads them at one place)
        foreach (var line in lines)
            for (int i = 0; i < line.Points.Count; i++)
                line.Points[i] = line.Points[i] with { X = LineJoin.OnLattice(line.Points[i].X), Y = LineJoin.OnLattice(line.Points[i].Y) };
        var cells = new Dictionary<TileId, List<(RoadSegment, RawRoads.Key?)>>();
        foreach (var line in lines)
            foreach (var (cell, seg, key) in Diagnostics.TilingCheck.Cut(line, units))
                (cells.TryGetValue(cell, out var list) ? list : cells[cell] = []).Add((seg, key));
        return new CellRegion
        {
            Units = units, Roads = cells, Source = region,
            Cells = cells.Keys.OrderBy(c => c.E).ThenBy(c => c.N).ToList(),
        };
    }

    /// <summary>A cell's raw roads, a fresh copy (the stage writes into its segments).</summary>
    public (RoadTile? Tile, RawRoads.Key?[]? Keys) RoadsOf(TileId id)
    {
        if (!Roads.TryGetValue(id, out var list)) return (null, null);
        var segs = list.Select(p => new RoadSegment
        {
            Class = p.Segment.Class, Surface = p.Segment.Surface, Flags = p.Segment.Flags, Width = p.Segment.Width,
            Points = (float[])p.Segment.Points.Clone(), Attributes = p.Segment.Attributes,
        }).ToList();
        return (new RoadTile { Id = id, Segments = segs }, list.Select(p => p.Key).ToArray());
    }

    /// <summary>The km tiles under a cell's square, grown by <paramref name="grow"/> m.</summary>
    public IEnumerable<TileId> KmUnder(TileId cell, double grow)
    {
        double w = Units.West(cell) - grow, n = Units.North(cell) + grow, e = w + GridUnits.Box + 2 * grow, s = n - GridUnits.Box - 2 * grow;
        for (int te = (int)Math.Floor(w / 1000); te <= (int)Math.Floor(e / 1000); te++)
            for (int tn = (int)Math.Floor(s / 1000); tn <= (int)Math.Floor(n / 1000); tn++)
                yield return new TileId(te, tn);
    }

    /// <summary>
    /// The buildings over a cell's square, moved into its frame on the plane's lattice (#1691, as <c>--tiling-check</c> moves them:
    /// a wall rasterises into the same 0.5 m cells wherever the cell is); null where none.
    /// </summary>
    public BuildingTile? BuildingsOf(TileId cell)
    {
        if (_buildings.TryGetValue(cell, out var known)) return known;
        double west = Units.West(cell), north = Units.North(cell);
        var list = new List<Building>();
        foreach (var id in KmUnder(cell, 50))
        {
            if (!_km.TryGetValue(id, out var bt))
            {
                bt = null;
                if (Source.Buildings.TryGetValue(id, out var bytes))
                    using (var ms = new MemoryStream(bytes, writable: false)) bt = BuildingCodec.Decode(ms);
                _km[id] = bt;
            }
            if (bt is null) continue;
            foreach (var b in bt.Buildings)
            {
                var t = b.Triangles;
                double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue;
                for (int q = 0; q + 2 < t.Length; q += 3)
                {
                    double x = id.MinE + t[q], y = id.MaxN - t[q + 2];
                    (x0, x1, y0, y1) = (Math.Min(x0, x), Math.Max(x1, x), Math.Min(y0, y), Math.Max(y1, y));
                }
                if (x1 < west || x0 > west + GridUnits.Box || y1 < north - GridUnits.Box || y0 > north) continue;
                var moved = new float[t.Length];
                for (int q = 0; q + 2 < t.Length; q += 3)
                    (moved[q], moved[q + 1], moved[q + 2]) = ((float)(LineJoin.OnLattice(id.MinE + t[q]) - west), t[q + 1],
                        (float)(north - LineJoin.OnLattice(id.MaxN - t[q + 2])));
                list.Add(new Building { Kind = b.Kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors, MinY = b.MinY, MaxY = b.MaxY, Triangles = moved });
            }
        }
        return _buildings[cell] = list.Count == 0 ? null : new BuildingTile { Id = cell, Buildings = list };
    }

    /// <summary>The ground over cells: the design's flat km ground under them.</summary>
    public IGround? GroundOver(IReadOnlyCollection<TileId> cells) =>
        Lv95TileGround.Over(Source.Grid, cells.SelectMany(c => KmUnder(c, 0)).Distinct().ToList());

    /// <summary>The km tile a cell lies in (its middle's).</summary>
    public TileId KmOf(TileId cell)
    {
        var (x, y) = Units.FromGrid(cell.E + 0.5, cell.N + 0.5);
        return TileId.FromLv95(x, y);
    }

    /// <summary>
    /// Finished cells merged into their km tiles (<paramref name="only"/>: those km tiles alone), each cell's records moved from its
    /// frame into the km tile's (a translation, headings kept) and appended in cell order. Decoded from the cells' bytes, so the
    /// cells kept stay as they were.
    /// </summary>
    public static Dictionary<TileId, BuiltTile> Merge(IReadOnlyDictionary<TileId, BuiltTile> cells, CellRegion grid, IReadOnlySet<TileId>? only,
        Action<RoadTile>? decorate)
    {
        var byKm = new SortedDictionary<(int E, int N), List<TileId>>();
        foreach (var cell in cells.Keys)
        {
            var km = grid.KmOf(cell);
            if (only is not null && !only.Contains(km)) continue;
            (byKm.TryGetValue((km.E, km.N), out var list) ? list : byKm[(km.E, km.N)] = []).Add(cell);
        }
        var result = new Dictionary<TileId, BuiltTile>();
        foreach (var ((e, n), list) in byKm)
        {
            var id = new TileId(e, n);
            var merged = new RoadTile { Id = id, Segments = [] };
            foreach (var cell in list.OrderBy(c => c.E).ThenBy(c => c.N))
            {
                RoadTile t;
                using (var ms = new MemoryStream(cells[cell].Bytes, writable: false)) t = RoadCodec.Decode(ms);
                LeafRecords.Map(t, new Shift((float)(grid.Units.West(cell) - id.MinE), (float)(id.MaxN - grid.Units.North(cell))));
                merged.Flags |= t.Flags;
                // a lane's and a path's junction by its index in the tile's signals: past the cells before
                short before = (short)merged.Signals.Count;
                foreach (var a in t.Approaches) if (a.Signal >= 0) LeafRecords.Prop(a, nameof(RoadApproach.Signal), (short)(a.Signal + before));
                foreach (var p in t.JunctionPaths) if (p.Signal >= 0) LeafRecords.Prop(p, nameof(RoadJunctionPath.Signal), (short)(p.Signal + before));
                merged.Segments.AddRange(t.Segments);
                merged.Junctions.AddRange(t.Junctions);
                merged.Paint.AddRange(t.Paint);
                foreach (var pp in t.PointProps) merged.PointProps.Add(TileCut.Renamed(pp, t, merged));   // #2242: a blade's name into the merged table
                merged.LinearProps.AddRange(t.LinearProps);
                merged.AreaProps.AddRange(t.AreaProps);
                merged.Signals.AddRange(t.Signals);
                merged.Approaches.AddRange(t.Approaches);
                merged.Transitions.AddRange(t.Transitions);
                merged.Parking.AddRange(t.Parking);
                merged.JunctionPaths.AddRange(t.JunctionPaths);
                merged.CatenarySupports.AddRange(t.CatenarySupports);
                merged.CatenaryWires.AddRange(t.CatenaryWires);
            }
            decorate?.Invoke(merged);
            using var o = new MemoryStream();
            RoadCodec.Encode(merged, o);
            result[id] = new BuiltTile(merged, o.ToArray());
        }
        return result;
    }

    /// <summary>A cell's frame into its km tile's: a shift by whole lattice steps (both frames' corners on the 2 m lattice), headings kept.</summary>
    private sealed class Shift(float dx, float dz) : LeafRecords.IMap
    {
        public (float X, float Y, float Z) Point(float x, float y, float z) => (x + dx, y, z + dz);
        public float Godot(float heading, float x, float y, float z) => heading;
        public float Math(float angle, float x, float y, float z) => angle;
    }
}

/// <summary>The stage's loop over a <see cref="CellRegion"/>: blocks of cells, the cells wanted finished, the rest context.</summary>
public sealed class CellTileLoop : ITileLoop
{
    public IReadOnlyList<HashSet<TileId>> Blocks { get; }
    public HashSet<TileId> Wanted { get; }
    public TileRewriter.Inputs Inputs { get; }
    public Dictionary<TileId, (RoadTile Tile, byte[] Bytes)> Output { get; } = [];

    public CellTileLoop(CellRegion grid, IReadOnlyList<TileId> targets, int blockCells, IReadOnlySet<TileId>? wanted, TileRewriter.Inputs inputs)
    {
        Wanted = new HashSet<TileId>(wanted is null ? targets : targets.Where(wanted.Contains));
        // (a block holding no wanted cell writes nothing: left out)
        Blocks = targets.GroupBy(c => (Math.Floor(c.E / (double)blockCells), Math.Floor(c.N / (double)blockCells)))
            .OrderBy(g => g.Key.Item2).ThenBy(g => g.Key.Item1).Select(g => g.ToHashSet()).Where(b => b.Overlaps(Wanted)).ToList();
        Inputs = inputs;
    }

    public void Write(RoadTile tile, byte[] bytes) => Output[tile.Id] = (tile, bytes);
    public void Finish() { }
}
