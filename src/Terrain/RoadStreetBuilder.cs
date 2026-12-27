using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Sidewalks (#119) and separated bike paths (#120): what the v3 <see cref="RoadSide"/> of a
/// segment holds beside its carriageway, as the network stage (<c>StreetPlanner</c>) wrote it,
/// drawn and given collision. A side is laid out by <see cref="RoadStreetSection"/>, shared with
/// the network stage: a profile of (distance from the ribbon's edge, height above the road)
/// points, its pieces coloured as kerb face, sidewalk, flush paving, grass or path. Its inner
/// edge is the ribbon's edge (offset exactly as <c>RoadMeshBuilder.AppendSegment</c> offsets it,
/// per-vertex bisector), its outer edge gets a skirt reaching under the ground the road blend
/// leaves there. Ends where the side stops get an end face; where the next piece carries it on,
/// nothing.
///
/// <para>
/// Collision is the profile's tops and kerbs, in the two-sided bridge-deck body, with every
/// vertical kerb <b>chamfered</b> 45° (<see cref="RoadStreetSection.Chamfered"/>) and so are the
/// open ends: a foot capsule of 0.32 m meets a vertical 12 cm step at 51°, at the edge of its 52°
/// <c>FloorMaxAngle</c>, and would stop dead at some kerbs; a 45° chamfer it walks up. Cars
/// (0.85 m) meet even a vertical one at 31°. The sloped kerbs beside a bike path are their own
/// ramp. Flush paving needs none: the heightfield under it is the road's. The ground under a
/// slab is the road blend's (raised to the side's outer height a lattice cell in from its edge,
/// <c>ComputeRoadBlend</c>), so walking off the outer edge carries on level.
/// </para>
/// </summary>
public static class RoadStreetBuilder
{
    private static readonly Color SidewalkColor = new Color(0.47f, 0.47f, 0.46f);   // asphalt, a shade lighter than the road
    private static readonly Color KerbColor = new Color(0.70f, 0.69f, 0.66f);       // granite kerbstones
    private static readonly Color PavingColor = new Color(0.56f, 0.53f, 0.48f);     // flush paving
    private static readonly Color PathColor = new Color(0.40f, 0.40f, 0.41f);       // bike path: asphalt, a shade darker than the sidewalk
    private static readonly Color GrassColor = new Color(0.33f, 0.42f, 0.22f);      // verge and buffer strips

    /// <summary>The skirt runs this far below the top: the visual ground sits 0.35 m under the road.</summary>
    private const float Skirt = 0.6f;

    /// <summary>The collision kerb rises over this much plan distance (45° for a 12 cm kerb).</summary>
    public const float Chamfer = 0.12f;

    public static bool HasSidewalk(RoadSegment s) =>
        s.PointCount >= 2 && RoadEmbankment.IsAtGrade(s)
        && (s.Attributes.Left.OuterDm > 0 || s.Attributes.Right.OuterDm > 0);

    /// <summary>
    /// One side of one segment: the ribbon's edge points, the unit vector out across the side at
    /// each, the forward direction, the profile at each (#818: one shape along the side, its widths
    /// per point; the same object at every point of an ordinary segment), and whether each end is open.
    /// </summary>
    private readonly record struct Side(Vector3[] Edge, Vector3[] Across, Vector3[] Forward,
        RoadStreetSection.Profile[] Profiles, bool OpenStart, bool OpenEnd)
    {
        /// <summary>Its sidewalk is paving stones (an old town's, #2276), not asphalt.</summary>
        public bool Paved { get; init; }

        /// <summary>The side's shape: its surfaces and heights, the same at every point.</summary>
        public RoadStreetSection.Profile Profile => Profiles[0];

        /// <summary>The profile point <paramref name="k"/> of <paramref name="ps"/> at vertex <paramref name="i"/>.</summary>
        public Vector3 At(RoadStreetSection.Profile[] ps, int i, int k) => Edge[i] + Across[i] * ps[i].D[k] + new Vector3(0, ps[i].H[k], 0);

        /// <summary>The same point on the road surface (height 0 above the road).</summary>
        public Vector3 Base(RoadStreetSection.Profile[] ps, int i, int k) => Edge[i] + Across[i] * ps[i].D[k];

        public bool Raised => Profile.H.Any(h => h > 0);

        /// <summary>Piece <paramref name="k"/> of the profile has no extent at vertices i and i + 1 (a band a transition closed).</summary>
        public bool Empty(RoadStreetSection.Profile[] ps, int i, int k) =>
            ps[i].D[k + 1] - ps[i].D[k] < 1e-4f && ps[i + 1].D[k + 1] - ps[i + 1].D[k] < 1e-4f && Math.Abs(ps[i].H[k + 1] - ps[i].H[k]) < 1e-4f;
    }

    private static Color ColorOf(StreetSurface s) => s switch
    {
        StreetSurface.Kerb => KerbColor,
        StreetSurface.Paving => PavingColor,
        StreetSurface.Track => PathColor,
        StreetSurface.Verge or StreetSurface.Buffer => GrassColor,
        _ => SidewalkColor,
    };

    /// <summary>Appends every sidewalk and bike path of the tile to a road mesh under construction.</summary>
    public static void Append(RoadTile tile, bool[] oldTown, List<Vector3> vertices, List<Color> colors, List<Vector2> uvs,
        List<Vector2> uv2s, List<int> indices)
    {
        var top = SidewalkColor.SrgbToLinear();
        var kerb = KerbColor.SrgbToLinear();
        var paving = PavingColor.SrgbToLinear();
        var flush = new FlushCorners(tile);
        foreach (var side in Sides(tile, oldTown))
        {
            var p = side.Profile;
            var ps = side.Profiles;
            int n = side.Edge.Length, last = p.Count - 1;
            var drop = new Vector3(0, -Skirt, 0);
            for (int k = 0; k < last; k++)
            {
                var color = ColorOf(p.Surface[k]).SrgbToLinear();
                // flush paving is paving stones; an old town's sidewalk too (#2276)
                float style = p.Surface[k] == StreetSurface.Paving || (p.Surface[k] == StreetSurface.Sidewalk && side.Paved)
                    ? StreetGround.PavingStyle : 0f;
                for (int i = 0; i < n - 1; i++)
                    if (!side.Empty(ps, i, k))
                        Quad(vertices, colors, uvs, uv2s, indices, color, side.At(ps, i, k), side.At(ps, i + 1, k), side.At(ps, i + 1, k + 1), side.At(ps, i, k + 1), style);
            }
            for (int i = 0; i < n - 1; i++)
                Quad(vertices, colors, uvs, uv2s, indices, kerb, side.At(ps, i, last), side.At(ps, i + 1, last), side.At(ps, i + 1, last) + drop, side.At(ps, i, last) + drop);
            if (!side.Raised) continue;
            foreach (var (open, i) in (ReadOnlySpan<(bool, int)>)[(side.OpenStart, 0), (side.OpenEnd, n - 1)])
            {
                if (!open) continue;
                for (int k = 0; k < last; k++)
                    if (ps[i].D[k + 1] - ps[i].D[k] > 1e-4f)
                        Quad(vertices, colors, uvs, uv2s, indices, kerb, side.Base(ps, i, k), side.At(ps, i, k), side.At(ps, i, k + 1), side.Base(ps, i, k + 1));
            }
        }

        // junction corners (APRP), and a path's bands carried through a junction (#120): the top,
        // and a face down every open edge (kerb or outer, the same skirt)
        foreach (var area in tile.AreaProps)
        {
            if (!StreetAreas.Is(area.Type) || area.Vertices.Length < 9 || flush.Drops(area)) continue;
            var up = new Vector3(0, area.Height, 0);
            var down = new Vector3(0, area.Height - Skirt, 0);
            var surface = area.Type == AreaPropType.Kerb ? kerb
                : area.Type == AreaPropType.BikePath ? PathColor.SrgbToLinear()
                : area.Type == AreaPropType.Grass ? GrassColor.SrgbToLinear() : area.Height > 0 ? top : paving;
            // a corner's top as its sidewalks (#2276): paving stones in an old town, flush paving always
            int cell = StreetGround.CellOf(area.Vertices[0], area.Vertices[2]);
            bool walk = area.Type is not (AreaPropType.Kerb or AreaPropType.BikePath or AreaPropType.Grass);
            float style = walk && (area.Height <= 0 || (cell >= 0 && oldTown[cell])) ? StreetGround.PavingStyle : 0f;
            for (int k = 0; k + 2 < area.Indices.Length; k += 3)
            {
                int i0 = vertices.Count;
                for (int m = 0; m < 3; m++)
                {
                    vertices.Add(Vertex(area, area.Indices[k + m]) + up);
                    colors.Add(surface); uvs.Add(Vector2.Zero); uv2s.Add(new Vector2(style, 0f));
                }
                indices.Add(i0); indices.Add(i0 + 1); indices.Add(i0 + 2);
            }
            foreach (var (a, b) in OpenEdges(area))
                Quad(vertices, colors, uvs, uv2s, indices, kerb, Vertex(area, a) + up, Vertex(area, b) + up, Vertex(area, b) + down, Vertex(area, a) + down);
        }
    }

    private static Vector3 Vertex(RoadAreaProp area, int i) =>
        new(area.Vertices[i * 3], area.Vertices[i * 3 + 1], area.Vertices[i * 3 + 2]);

    /// <summary>The polygon's outline: triangle edges no other triangle shares.</summary>
    private static List<(int, int)> OpenEdges(RoadAreaProp area)
    {
        var count = new Dictionary<(int, int), int>();
        for (int k = 0; k + 2 < area.Indices.Length; k += 3)
            for (int m = 0; m < 3; m++)
            {
                int a = area.Indices[k + m], b = area.Indices[k + (m + 1) % 3];
                var key = a < b ? (a, b) : (b, a);
                count[key] = count.GetValueOrDefault(key) + 1;
            }
        return count.Where(kv => kv.Value == 1).Select(kv => kv.Key).ToList();
    }

    /// <summary>
    /// Collision triangles for every raised side: its chamfered profile, and the open ends from
    /// the road up to it, pulled in like the kerb. Goes into the bridge-deck body, which is two-sided.
    /// </summary>
    public static Vector3[] BuildCollisionFaces(RoadTile tile)
    {
        var faces = new List<Vector3>();
        var flush = new FlushCorners(tile);
        foreach (var side in Sides(tile))
        {
            if (!side.Raised) continue;
            // each point's profile chamfered (once for an ordinary side's one profile)
            var ps = new RoadStreetSection.Profile[side.Profiles.Length];
            for (int i = 0; i < ps.Length; i++)
                ps[i] = i > 0 && ReferenceEquals(side.Profiles[i], side.Profiles[i - 1]) ? ps[i - 1] : RoadStreetSection.Chamfered(side.Profiles[i]);
            var p = ps[0];
            int n = side.Edge.Length, count = p.Count;
            var top = new Vector3[n, count];
            for (int i = 0; i < n; i++)
                for (int k = 0; k < count; k++)
                    top[i, k] = side.At(ps, i, k);
            float length = 0;
            for (int i = 1; i < n; i++) length += side.Edge[i].DistanceTo(side.Edge[i - 1]);
            float pull = Math.Min(Chamfer, length * 0.25f);
            for (int k = 0; k < count; k++)
            {
                if (p.H[k] <= 0) continue;
                if (side.OpenStart) top[0, k] += side.Forward[0] * pull;
                if (side.OpenEnd) top[n - 1, k] -= side.Forward[n - 1] * pull;
            }

            for (int k = 0; k + 1 < count; k++)
            {
                for (int i = 0; i < n - 1; i++)
                    if (!side.Empty(ps, i, k))
                        Tri(faces, top[i, k], top[i + 1, k], top[i + 1, k + 1], top[i, k + 1]);
                if (side.OpenStart && ps[0].D[k + 1] - ps[0].D[k] >= 1e-4f)
                    Tri(faces, side.Base(ps, 0, k), side.Base(ps, 0, k + 1), top[0, k + 1], top[0, k]);
                if (side.OpenEnd && ps[n - 1].D[k + 1] - ps[n - 1].D[k] >= 1e-4f)
                    Tri(faces, side.Base(ps, n - 1, k), side.Base(ps, n - 1, k + 1), top[n - 1, k + 1], top[n - 1, k]);
            }
        }

        // junction corners: the top and its edges, vertical (a corner patch is a few metres across)
        foreach (var area in tile.AreaProps)
        {
            if (!StreetAreas.IsSolid(area) || flush.Drops(area)) continue;
            var up = new Vector3(0, area.Height, 0);
            for (int k = 0; k + 2 < area.Indices.Length; k += 3)
            {
                faces.Add(Vertex(area, area.Indices[k]) + up);
                faces.Add(Vertex(area, area.Indices[k + 1]) + up);
                faces.Add(Vertex(area, area.Indices[k + 2]) + up);
            }
            foreach (var (a, b) in OpenEdges(area))
                Tri(faces, Vertex(area, a), Vertex(area, b), Vertex(area, b) + up, Vertex(area, a) + up);
        }
        return faces.ToArray();
    }

    /// <summary>
    /// The junction corners an Engadin tile leaves out (#2533): a corner among lanes that lost their kerbs
    /// (<see cref="StreetGround.Flush(TileId, RoadSegment)"/>), with no kerbed street's end within <see cref="Reach"/> of it.
    /// Nothing anywhere else.
    /// </summary>
    private readonly struct FlushCorners
    {
        public const float Reach = 12f;
        private readonly List<Vector2>? _kerbed, _flush;

        public FlushCorners(RoadTile tile)
        {
            if (!EngadinHouses.At(tile.Id)) return;
            _kerbed = new(); _flush = new();
            foreach (var s in tile.Segments)
            {
                if (s.PointCount < 2) continue;
                bool flush = StreetGround.Flush(tile.Id, s);
                if (!flush && !HasSidewalk(s)) continue;
                var list = flush ? _flush : _kerbed;
                list.Add(new Vector2(s.Points[0], s.Points[2]));
                int l = (s.PointCount - 1) * 3;
                list.Add(new Vector2(s.Points[l], s.Points[l + 2]));
            }
        }

        public bool Drops(RoadAreaProp area)
        {
            if (_flush is null || _flush.Count == 0 || area.Vertices.Length < 3) return false;
            var at = new Vector2(area.Vertices[0], area.Vertices[2]);
            foreach (var p in _kerbed!) if (p.DistanceTo(at) < Reach) return false;
            foreach (var p in _flush) if (p.DistanceTo(at) < Reach) return true;
            return false;
        }
    }

    /// <summary>Every side of the tile with something beside its carriageway, with whether each end is open (nothing carries on there).</summary>
    private static IEnumerable<Side> Sides(RoadTile tile, bool[]? oldTown = null)
    {
        // endpoint -> (segment, at its start) for the continuation test
        var ends = new Dictionary<(int, int), List<(int Seg, bool AtStart)>>();
        for (int s = 0; s < tile.Segments.Count; s++)
        {
            var seg = tile.Segments[s];
            if (!HasSidewalk(seg) || StreetGround.Flush(tile.Id, seg)) continue;
            foreach (bool atStart in (ReadOnlySpan<bool>)[true, false])
            {
                var key = Key(seg, atStart ? 0 : seg.PointCount - 1);
                if (!ends.TryGetValue(key, out var list)) ends[key] = list = new List<(int, bool)>();
                list.Add((s, atStart));
            }
        }

        var transitions = SegmentSections.TransitionsOf(tile);
        for (int s = 0; s < tile.Segments.Count; s++)
        {
            var seg = tile.Segments[s];
            if (!HasSidewalk(seg) || StreetGround.Flush(tile.Id, seg)) continue;
            // the section at each point: the segment's sides, or its transition's bands (#818)
            var sections = SegmentSections.Of(seg, transitions[s]);
            foreach (bool right in new[] { false, true })
            {
                var profiles = right ? sections.RightProfile : sections.LeftProfile;
                if (profiles.Length == 0 || profiles[0] is null) continue;
                yield return Build(seg, right, sections,
                    !Continues(tile, ends, s, atStart: true, right), !Continues(tile, ends, s, atStart: false, right))
                    with { Paved = oldTown is not null && StreetGround.PavedSidewalk(seg, oldTown) };
            }
        }
    }

    /// <summary>
    /// Whether another segment meets this end and carries a sidewalk on the same side of the street. A side with a vertical kerb
    /// next to a crossing's lowered one (#711) ends there: its end face closes the step between the two kerbs.
    /// </summary>
    private static bool Continues(RoadTile tile, Dictionary<(int, int), List<(int Seg, bool AtStart)>> ends,
        int s, bool atStart, bool right)
    {
        var seg = tile.Segments[s];
        if (!ends.TryGetValue(Key(seg, atStart ? 0 : seg.PointCount - 1), out var list)) return false;
        foreach (var (other, otherAtStart) in list)
        {
            if (other == s) continue;
            var o = tile.Segments[other].Attributes;
            // end to start runs the same way: same side; end to end or start to start: the other side
            bool sameWay = atStart != otherAtStart;
            var theirs = sameWay == right ? o.Right : o.Left;
            if (theirs.OuterDm > 0 && !(o.Has(RoadAttrFlags.LoweredKerbs) && !seg.Attributes.Has(RoadAttrFlags.LoweredKerbs))) return true;
        }
        return false;
    }

    private static Side Build(RoadSegment seg, bool right, SegmentSections sections, bool openStart, bool openEnd)
    {
        int n = seg.PointCount;
        var pts = new Vector3[n];
        for (int i = 0; i < n; i++) pts[i] = new Vector3(seg.Points[i * 3], seg.Points[i * 3 + 1], seg.Points[i * 3 + 2]);
        float sign = right ? 1f : -1f;
        var profiles = right ? sections.RightProfile : sections.LeftProfile;
        var inner = new Vector3[n];
        var outer = new Vector3[n];
        var across = new Vector3[n];
        var forward = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            // as RoadMeshBuilder.AppendSegment: bisector of the neighbours, no miter
            var f = i == 0 ? pts[1] - pts[0] : i == n - 1 ? pts[n - 1] - pts[n - 2] : pts[i + 1] - pts[i - 1];
            f.Y = 0;
            if (f.LengthSquared() < 1e-8f) f = Vector3.Forward;
            f = f.Normalized();
            across[i] = new Vector3(-f.Z, 0, f.X) * sign;
            // where the side starts: the ribbon's edge, past a turn lane's widening (#120), or a transition's kerb (#818)
            float start = right ? sections.SideRight[i] : -sections.SideLeft[i];
            inner[i] = pts[i] + across[i] * start;
            outer[i] = pts[i] + across[i] * (start + profiles[i]!.Width);
            forward[i] = f;
        }
        // a transition's bands change width along it: every line of its profile is held to the tolerance, not only the two edges
        var keep = sections.Varies ? Simplify(Enumerable.Range(0, profiles[0]!.Count).Select(k => Line(k)).ToArray()) : Simplify([inner, outer]);
        return new Side(keep.Select(k => inner[k]).ToArray(), keep.Select(k => across[k]).ToArray(),
            keep.Select(k => forward[k]).ToArray(), keep.Select(k => profiles[k]!).ToArray(), openStart, openEnd);

        Vector3[] Line(int k)
        {
            var line = new Vector3[n];
            for (int i = 0; i < n; i++) line[i] = inner[i] + across[i] * profiles[i]!.D[k];
            return line;
        }
    }

    /// <summary>A slab vertex may be dropped if both edges and the height stay this close to the chord.</summary>
    private const float PlanTolerance = 0.015f, HeightTolerance = 0.01f;

    /// <summary>
    /// The vertices worth keeping: the centrelines come from the network stage at 5 cm chords and
    /// draped every few metres, and a slab copying every one of them tripled a city tile's road
    /// triangles and made its kerb collision 24 times the bridges'. Greedy: a run is extended while
    /// every vertex it skips lies within <see cref="PlanTolerance"/> of both edge chords and
    /// <see cref="HeightTolerance"/> of the height chord. The kerb stays on the ribbon's edge to
    /// within the tolerance, and every line between the two edges (a band of the profile) too: it
    /// is their blend.
    /// </summary>
    private static List<int> Simplify(Vector3[][] lines)
    {
        int n = lines[0].Length;
        var keep = new List<int> { 0 };
        int from = 0;
        for (int to = 2; to < n; to++)
        {
            bool fits = true;
            for (int k = from + 1; k < to && fits; k++)
                foreach (var line in lines)
                    if (!(fits = Near(line[from], line[to], line[k]))) break;
            if (fits) continue;
            keep.Add(to - 1);
            from = to - 1;
        }
        if (n > 1) keep.Add(n - 1);
        return keep;
    }

    /// <summary>Whether p lies within tolerance of the chord a-b: in plan, and in height at its position along it.</summary>
    private static bool Near(Vector3 a, Vector3 b, Vector3 p)
    {
        var ab = new Vector2(b.X - a.X, b.Z - a.Z);
        var ap = new Vector2(p.X - a.X, p.Z - a.Z);
        float l2 = ab.LengthSquared();
        float t = l2 < 1e-8f ? 0 : Math.Clamp(ap.Dot(ab) / l2, 0, 1);
        if ((ap - ab * t).Length() > PlanTolerance) return false;
        return Math.Abs(a.Y + (b.Y - a.Y) * t - p.Y) <= HeightTolerance;
    }

    /// <summary>Endpoint identity, quantised to a centimetre (as <c>RoadMeshBuilder.Key</c>).</summary>
    private static (int, int) Key(RoadSegment seg, int i) =>
        ((int)MathF.Round(seg.Points[i * 3] * 100f), (int)MathF.Round(seg.Points[i * 3 + 2] * 100f));

    private static void Quad(List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s,
        List<int> indices, Color color, Vector3 a, Vector3 b, Vector3 c, Vector3 d, float style = 0f)
    {
        int i0 = vertices.Count;
        vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
        for (int k = 0; k < 4; k++) { colors.Add(color); uvs.Add(Vector2.Zero); uv2s.Add(new Vector2(style, 0f)); }
        // the road material is cull_disabled, so winding only needs to be consistent
        indices.Add(i0); indices.Add(i0 + 1); indices.Add(i0 + 2);
        indices.Add(i0); indices.Add(i0 + 2); indices.Add(i0 + 3);
    }

    private static void Tri(List<Vector3> faces, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        faces.Add(a); faces.Add(b); faces.Add(c);
        faces.Add(a); faces.Add(c); faces.Add(d);
    }
}
