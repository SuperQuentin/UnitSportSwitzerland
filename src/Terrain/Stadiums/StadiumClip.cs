using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Stadiums;

/// <summary>
/// A stadium owns its outline (#885): any data-building triangle whose centre falls inside a
/// catalogued stadium's facade is dropped as the tile is read, so the bowl is never shared with a
/// solid of the data. At Geneva that is a corner of the La Praille mall standing in the north-west
/// concourse; at Wankdorf it will be the whole 246 x 190 m solid the data draws the stadium as.
///
/// <para>
/// Done where a tile's buildings are decoded (<see cref="LocalChunkSource"/>,
/// <see cref="NetworkChunkSource"/>), not where they are drawn, so every consumer (mesh,
/// collision, doors, occluders, perches, interiors, loot) sees the same clipped tile on the server
/// and on every client, and building indices never change: a building wholly inside keeps its
/// place in the list with no triangles. Tiles away from any stadium come back as they were. Any
/// thread.
/// </para>
/// </summary>
public static class StadiumClip
{
    /// <summary>The tile's buildings without what stands inside a stadium; the same tile when nothing does.</summary>
    public static BuildingTile? Clip(BuildingTile? tile)
    {
        if (tile == null) return null;
        List<Building>? clipped = null;
        foreach (var s in StadiumCatalog.All)
        {
            // an open air keeps what stands on its ground (an airfield's hangars, a farm): only parked
            // cars and trees make way (#948)
            if (s.Kind == VenueKind.OpenAir) continue;
            var outline = StadiumBuilder.Outline(s, tile.Id);
            var (min, max) = Bounds(outline);
            // a building is stored by the tile holding its centre and may reach well past it
            const float reach = StadiumCatalog.Reach;
            if (max.X < -reach || min.X > ChunkFormat.TileSizeM + reach
                || max.Y < -reach || min.Y > ChunkFormat.TileSizeM + reach) continue;
            var list = clipped ?? tile.Buildings;
            for (int i = 0; i < list.Count; i++)
            {
                var b = list[i];
                if (Clip(b, outline, min, max) is { } kept)
                {
                    clipped ??= new List<Building>(tile.Buildings);
                    clipped[i] = kept;
                    list = clipped;
                }
            }
        }
        return clipped == null ? tile : tile.With(clipped);
    }

    /// <summary>The building without its triangles inside <paramref name="outline"/>, or null when it has none there.</summary>
    public static Building? Clip(Building b, Vector2[] outline, Vector2 min, Vector2 max)
    {
        var t = b.Triangles;
        List<float>? kept = null;
        for (int k = 0; k + 8 < t.Length; k += 9)
        {
            var c = new Vector2((t[k] + t[k + 3] + t[k + 6]) / 3f, (t[k + 2] + t[k + 5] + t[k + 8]) / 3f);
            bool inside = c.X >= min.X && c.X <= max.X && c.Y >= min.Y && c.Y <= max.Y && Inside(outline, c);
            if (inside)
            {
                if (kept == null)
                {
                    kept = new List<float>(t.Length);
                    for (int j = 0; j < k; j++) kept.Add(t[j]);
                }
            }
            else if (kept != null)
                for (int j = 0; j < 9; j++) kept.Add(t[k + j]);
        }
        if (kept == null) return null;
        // a solid the data has under construction is the stadium itself (THE HALL's): its remains are no building site, whose
        // crane and hoarding would stand in the bowl and before its gates (#3144)
        return new Building
        {
            Kind = b.Kind == BuildingKind.UnderConstruction ? BuildingKind.Other : b.Kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors,
            MinY = b.MinY, MaxY = b.MaxY, Triangles = kept.ToArray(), Shaft = b.Shaft, Dwellings = b.Dwellings,
        };
    }

    /// <summary>Every stadium's facade outline in LV95 (east, north), worked out once per stadium list (a course adds its own, #1396).</summary>
    private static (Vector2[] Poly, Vector2 Min, Vector2 Max, double E0, double N0)[] Lv95
    {
        get
        {
            var known = _lv95;
            if (ReferenceEquals(known.For, StadiumCatalog.All)) return known.Outlines;
            var all = StadiumCatalog.All;
            _lv95 = known = (all, Outlines(all));
            return known.Outlines;
        }
    }
    private static (StadiumSpec[]? For, (Vector2[] Poly, Vector2 Min, Vector2 Max, double E0, double N0)[] Outlines) _lv95 = (null, []);

    private static (Vector2[] Poly, Vector2 Min, Vector2 Max, double E0, double N0)[] Outlines(StadiumSpec[] all) => all.Select(s =>
    {
        // relative to the centre spot, so a float keeps centimetres
        var owner = StadiumCatalog.Owner(s);
        var poly = StadiumBuilder.Outline(s, owner)
            .Select(p =>
            {
                var (e, n) = owner.Global(p.X, p.Y);
                return new Vector2((float)(e - s.E), (float)(n - s.N));
            }).ToArray();
        var (min, max) = Bounds(poly);
        return (poly, min, max, s.E, s.N);
    }).ToArray();

    /// <summary>Whether an LV95 point is inside any stadium's facade: no parked vehicle, tree or prop stands there.</summary>
    public static bool InsideAny(double e, double n)
    {
        foreach (var (poly, min, max, e0, n0) in Lv95)
        {
            var p = new Vector2((float)(e - e0), (float)(n - n0));
            if (p.X >= min.X && p.X <= max.X && p.Y >= min.Y && p.Y <= max.Y && Inside(poly, p)) return true;
        }
        return false;
    }

    /// <summary>
    /// The tile's trees without those inside a stadium (the bowl stands on mapped ground) or inside a real shooting range's clearing
    /// (<see cref="ShootingRange.RangeClearing"/>, #2407: the butt, the line of fire and the apron); the same list when none is.
    /// </summary>
    public static List<TreeInstance>? Trees(TileId id, List<TreeInstance>? trees)
    {
        if (trees == null) return trees;
        if (Lv95.Any(o => id.Touches(o.E0 + o.Min.X, o.N0 + o.Min.Y, o.E0 + o.Max.X, o.N0 + o.Max.Y)))
            trees.RemoveAll(t =>
            {
                var (e, n) = id.Global(t.X, t.Z);
                return InsideAny(e, n);
            });
        // the zones as polygons in the tile's own frame, once per tile, tested like a stadium's outline
        var ranges = ShootingRange.RangeClearing.Zones.Where(z => z.Touches(id)).Select(z => z.Local(id).Select(p => new Vector2((float)p.X, (float)p.Z)).ToArray()).ToList();
        if (ranges.Count > 0)
            trees.RemoveAll(t => ranges.Any(z => Inside(z, new Vector2(t.X, t.Z))));
        return trees;
    }

    /// <summary>
    /// The tile's roads without the mapped walls standing in a real shooting range's open lanes (<see cref="ShootingRange.RangeClearing.WallZones"/>, #2407): each wall keeps what lies
    /// outside. The tile itself, changed in place: it is fresh from its bytes.
    /// </summary>
    public static RoadTile? Walls(RoadTile? roads)
    {
        if (roads == null) return null;
        var zones = ShootingRange.RangeClearing.WallZones.Where(z => z.Touches(roads.Id)).Select(z => z.Local(roads.Id).Select(p => new Vector2((float)p.X, (float)p.Z)).ToArray()).ToList();
        CutWalls(roads, zones);
        CutRoads(roads, StadiumCatalog.All.Where(s => s.Kind != VenueKind.OpenAir)
            .Select(s => StadiumBuilder.Outline(s, roads.Id)).Where(o => Near(o, roads.Id)).ToList());
        return roads;
    }

    /// <summary>Whether an outline in a tile's frame reaches that tile or what hangs over its edges.</summary>
    private static bool Near(Vector2[] outline, TileId id)
    {
        var (min, max) = Bounds(outline);
        const float reach = StadiumCatalog.Reach;
        return max.X >= -reach && min.X <= ChunkFormat.TileSizeM + reach && max.Y >= -reach && min.Y <= ChunkFormat.TileSizeM + reach;
    }

    /// <summary>A surface street, track, path or square: what a bowl takes from the road data (#3144). Not a tunnel, bridge or railway.</summary>
    private static bool Street(RoadSegment s) => s.Class <= RoadClass.Square && (s.Flags & (RoadFlags.Tunnel | RoadFlags.Bridge)) == 0;

    /// <summary>
    /// Cuts the surface streets and paths of a road tile out of the convex zones (a bowl's facade outlines, in the tile's
    /// frame), with their junction caps, sidewalks, paint and furniture there. Segments keep their index (rail platforms and
    /// switches name them): a street's first piece takes its place, the others go to the end, one wholly inside stays as a
    /// wall of no length, which nothing draws or drives. Junctions keep theirs too, emptied.
    /// </summary>
    public static void CutRoads(RoadTile roads, IReadOnlyList<Vector2[]> zones)
    {
        foreach (var zone in zones)
        {
            var (min, max) = Bounds(zone);
            bool In(float x, float z) => x >= min.X && x <= max.X && z >= min.Y && z <= max.Y && Inside(zone, new Vector2(x, z));
            for (int i = 0, n = roads.Segments.Count; i < n; i++)
            {
                var seg = roads.Segments[i];
                if (!Street(seg) || seg.PointCount < 2) continue;
                var pieces = Outside(seg.Points, zone);
                if (pieces == null) continue;
                RoadSegment Piece(float[] p)
                {
                    // a new end is a dead end: no right of way or control there, and no transition over the piece
                    bool start = p[0] == seg.Points[0] && p[2] == seg.Points[2], end = p[^3] == seg.Points[^3] && p[^1] == seg.Points[^1];
                    var flags = seg.Attributes.Flags & ~RoadAttrFlags.InTransition;
                    if (!start) flags &= ~RoadAttrFlags.YieldAtStart;
                    if (!end) flags &= ~RoadAttrFlags.YieldAtEnd;
                    return new RoadSegment
                    {
                        Class = seg.Class, Surface = seg.Surface, Flags = seg.Flags, Width = seg.Width, Points = p, Rail = seg.Rail, Slab = seg.Slab,
                        Attributes = seg.Attributes with { Flags = flags, StartControl = start ? seg.Attributes.StartControl : null, EndControl = end ? seg.Attributes.EndControl : null },
                    };
                }
                roads.Segments[i] = pieces.Count > 0 ? Piece(pieces[0])
                    : new RoadSegment { Class = RoadClass.Wall, Points = [.. seg.Points[..3], .. seg.Points[..3]] };
                foreach (var more in pieces.Skip(1)) roads.Segments.Add(Piece(more));
                roads.Transitions.RemoveAll(t => ReferenceEquals(t.Segment, seg));
                roads.Paint.RemoveAll(p => p.IsOf(seg));
            }

            // the triangles of a surface whose middle is outside the zone; null when none goes
            ushort[]? Kept(float[] v, ushort[] indices)
            {
                var kept = new List<ushort>(indices.Length);
                for (int k = 0; k + 2 < indices.Length; k += 3)
                {
                    int a = indices[k] * 3, b = indices[k + 1] * 3, c = indices[k + 2] * 3;
                    if (!In((v[a] + v[b] + v[c]) / 3, (v[a + 2] + v[b + 2] + v[c + 2]) / 3)) kept.AddRange(indices.AsSpan(k, 3));
                }
                return kept.Count == indices.Length ? null : [.. kept];
            }
            for (int i = 0; i < roads.Junctions.Count; i++)
            {
                var j = roads.Junctions[i];
                if (j.Layer == 0 && Kept(j.Vertices, j.Indices) is { } kept)
                    roads.Junctions[i] = new RoadJunction { Class = j.Class, Layer = j.Layer, Vertices = kept.Length == 0 ? [] : j.Vertices, Indices = kept };
            }
            for (int i = roads.AreaProps.Count - 1; i >= 0; i--)
            {
                var a = roads.AreaProps[i];
                if (Kept(a.Vertices, a.Indices) is not { } kept) continue;
                if (kept.Length == 0) roads.AreaProps.RemoveAt(i);
                else roads.AreaProps[i] = new RoadAreaProp { Type = a.Type, Variant = a.Variant, Flags = a.Flags, Height = a.Height, Vertices = a.Vertices, Indices = kept };
            }
            roads.Paint.RemoveAll(p => Enumerable.Range(0, p.Vertices.Length / 3).Any(k => In(p.Vertices[k * 3], p.Vertices[k * 3 + 2])));
            roads.PointProps.RemoveAll(p => In(p.X, p.Z));
            roads.LinearProps.RemoveAll(p => Enumerable.Range(0, p.PointCount).All(k => In(p.Points[k * 4], p.Points[k * 4 + 2])));
        }
    }

    /// <summary>
    /// Cuts every wall of a road tile (<see cref="RoadFormat.IsWall"/>) out of the convex zones, in the tile's frame. Segments are named by their index elsewhere in the tile, so a wall's first
    /// kept piece takes its place, the others go to the end, and a wall wholly inside stays as a piece of no length.
    /// </summary>
    public static void CutWalls(RoadTile roads, IReadOnlyList<Vector2[]> zones)
    {
        foreach (var zone in zones)
            for (int i = 0, n = roads.Segments.Count; i < n; i++)
            {
                var seg = roads.Segments[i];
                if (!RoadFormat.IsWall(seg.Class) || seg.PointCount < 2) continue;
                var pieces = Outside(seg.Points, zone);
                if (pieces == null) continue;
                RoadSegment Piece(float[] points) => new()
                {
                    Class = seg.Class, Surface = seg.Surface, Flags = seg.Flags, Width = seg.Width, Points = points, Attributes = seg.Attributes, Rail = seg.Rail,
                };
                roads.Segments[i] = Piece(pieces.Count > 0 ? pieces[0] : [.. seg.Points[..3], .. seg.Points[..3]]);
                foreach (var more in pieces.Skip(1)) roads.Segments.Add(Piece(more));
            }
    }

    /// <summary>The runs of a polyline (xyz triples) outside a convex polygon; null when none of it is inside.</summary>
    private static List<float[]>? Outside(float[] p, Vector2[] zone)
    {
        var pieces = new List<float[]>();
        var run = new List<float>();
        bool cut = false;
        void End()
        {
            if (run.Count >= 6) pieces.Add(run.ToArray());
            run.Clear();
        }
        void Add(Vector3 v)
        {
            if (run.Count >= 3 && run[^3] == v.X && run[^2] == v.Y && run[^1] == v.Z) return;
            run.Add(v.X); run.Add(v.Y); run.Add(v.Z);
        }
        for (int i = 0; i + 5 < p.Length; i += 3)
        {
            var a = new Vector3(p[i], p[i + 1], p[i + 2]);
            var b = new Vector3(p[i + 3], p[i + 4], p[i + 5]);
            var (t0, t1) = Within(new Vector2(a.X, a.Z), new Vector2(b.X, b.Z), zone);
            if (t1 <= t0) { Add(a); Add(b); continue; }
            cut = true;
            if (t0 > 0) { Add(a); Add(a.Lerp(b, t0)); }
            End();
            if (t1 < 1) { Add(a.Lerp(b, t1)); Add(b); }
        }
        End();
        return cut ? pieces : null;
    }

    /// <summary>The part of a-b inside a convex polygon of either winding, as fractions (empty, T1 not over T0, when it misses).</summary>
    private static (float T0, float T1) Within(Vector2 a, Vector2 b, Vector2[] poly)
    {
        float t0 = 0, t1 = 1, area = 0;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++) area += poly[j].Cross(poly[i]);
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
        {
            // the signed distance inside edge j-i, at both ends
            var edge = (poly[i] - poly[j]) * (area < 0 ? -1 : 1);
            float da = edge.Cross(a - poly[j]), db = edge.Cross(b - poly[j]);
            if (da < 0 && db < 0) return (1, 0);
            if (da < 0) t0 = Math.Max(t0, da / (da - db));
            else if (db < 0) t1 = Math.Min(t1, da / (da - db));
        }
        return (t0, t1);
    }

    /// <summary>Even-odd test of a point against a closed polygon (x, z).</summary>
    public static bool Inside(Vector2[] poly, Vector2 p)
    {
        bool inside = false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
        {
            var (a, b) = (poly[i], poly[j]);
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }
        return inside;
    }

    public static (Vector2 Min, Vector2 Max) Bounds(Vector2[] poly)
    {
        var min = new Vector2(float.MaxValue, float.MaxValue);
        var max = new Vector2(float.MinValue, float.MinValue);
        foreach (var p in poly)
        {
            min = min.Min(p);
            max = max.Max(p);
        }
        return (min, max);
    }
}
