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
/// leaves there. Where the next piece carries it on, nothing. Where the side stops, its
/// <see cref="SidewalkEnds"/> plan says how (#3355): it ramps down to the road over its last metre,
/// a skirt under its end; or it keeps its full height and an end face as deep as the skirt (the
/// road blend lowers the drawn ground past an end too, and a face stopping at the road's height
/// stood over air), down to the foot of a fill wall past it.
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

    public static bool HasSidewalk(RoadSegment s) => SidewalkEnds.Walks(s);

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

        /// <summary>Its first / last vertex is an open end ramped down to the road (#3355): a skirt under it, no end face.</summary>
        public bool RampStart { get; init; }
        public bool RampEnd { get; init; }

        /// <summary>How far under its top the end face at the first / last vertex reaches (#3355): the skirt's depth, or a fill wall's foot.</summary>
        public float StartDepth { get; init; } = Skirt;
        public float EndDepth { get; init; } = Skirt;

        /// <summary>The side's shape: its surfaces and heights, the same at every point.</summary>
        public RoadStreetSection.Profile Profile => Profiles[0];

        /// <summary>The profile point <paramref name="k"/> of <paramref name="ps"/> at vertex <paramref name="i"/>.</summary>
        public Vector3 At(RoadStreetSection.Profile[] ps, int i, int k) => Edge[i] + Across[i] * ps[i].D[k] + new Vector3(0, ps[i].H[k], 0);

        /// <summary>The same point on the road surface (height 0 above the road).</summary>
        public Vector3 Base(RoadStreetSection.Profile[] ps, int i, int k) => Edge[i] + Across[i] * ps[i].D[k];

        /// <summary>Somewhere along it the side stands above the road (a ramped end's own profile is flat).</summary>
        public bool Raised => Profiles.Any(q => q.H.Any(h => h > 0));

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
            foreach (var (open, depth, i) in (ReadOnlySpan<(bool, float, int)>)[(side.OpenStart, side.StartDepth, 0), (side.OpenEnd, side.EndDepth, n - 1)])
            {
                if (!open) continue;
                // from the top (a ramp's end: the road) down as far as the skirt or a wall's foot: past the end the drawn
                // ground lies under the road (#3355)
                var down = new Vector3(0, -depth, 0);
                for (int k = 0; k < last; k++)
                    if (ps[i].D[k + 1] - ps[i].D[k] > 1e-4f)
                        Quad(vertices, colors, uvs, uv2s, indices, kerb, side.At(ps, i, k), side.At(ps, i, k + 1), side.At(ps, i, k + 1) + down, side.At(ps, i, k) + down);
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
            // a ramped end (#3355) lies on the road already: nothing to pull in, no face
            for (int k = 0; k < count; k++)
            {
                if (side.OpenStart && !side.RampStart && ps[0].H[k] > 0) top[0, k] += side.Forward[0] * pull;
                if (side.OpenEnd && !side.RampEnd && ps[n - 1].H[k] > 0) top[n - 1, k] -= side.Forward[n - 1] * pull;
            }

            for (int k = 0; k + 1 < count; k++)
            {
                for (int i = 0; i < n - 1; i++)
                    if (!side.Empty(ps, i, k))
                        Tri(faces, top[i, k], top[i + 1, k], top[i + 1, k + 1], top[i, k + 1]);
                if (side.OpenStart && !side.RampStart && ps[0].D[k + 1] - ps[0].D[k] >= 1e-4f)
                    Tri(faces, side.Base(ps, 0, k), side.Base(ps, 0, k + 1), top[0, k + 1], top[0, k]);
                if (side.OpenEnd && !side.RampEnd && ps[n - 1].D[k + 1] - ps[n - 1].D[k] >= 1e-4f)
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
        var ends = new SidewalkEnds.Index(tile, seg => HasSidewalk(seg) && !StreetGround.Flush(tile.Id, seg));
        var plan = SidewalkEnds.Of(tile);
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
                var side = Build(seg, right, sections,
                    !ends.Continues(s, atStart: true, right), !ends.Continues(s, atStart: false, right))
                    with { Paved = oldTown is not null && StreetGround.PavedSidewalk(seg, oldTown) };
                yield return side.Raised ? Ended(side, plan.At(s, right, atStart: true), plan.At(s, right, atStart: false)) : side;
            }
        }
    }

    /// <summary>
    /// The side with its open ends as the plan has them (#3355): a ramp down to the road, or a face down to a wall's foot. An
    /// end the plan sees carried on (by an Engadin flush lane, which the slab leaves out) keeps its face.
    /// </summary>
    private static Side Ended(Side side, SidewalkEnds.End? start, SidewalkEnds.End? end)
    {
        float top(int i) => side.Profiles[i].H.Max();
        if (side.OpenStart && start is { Kind: SidewalkEnds.EndKind.Wall } ws)
            side = side with { StartDepth = Math.Max(Skirt, side.Edge[0].Y + top(0) - ws.Foot + WallSink) };
        if (side.OpenEnd && end is { Kind: SidewalkEnds.EndKind.Wall } we)
            side = side with { EndDepth = Math.Max(Skirt, side.Edge[^1].Y + top(side.Edge.Length - 1) - we.Foot + WallSink) };
        // a free end's face (a ramp's tip, a standing end) reaches deeper than the skirt alongside: where the leaf keeps its ground
        // past it (a bank, TerrainMeshBuilder.HoldRoundEnds) it still meets the ground; where the ground is held it is buried
        if (side.OpenStart && start is { Kind: not SidewalkEnds.EndKind.Wall }) side = side with { StartDepth = EndSkirt };
        if (side.OpenEnd && end is { Kind: not SidewalkEnds.EndKind.Wall }) side = side with { EndDepth = EndSkirt };
        float rs = side.OpenStart && start is { Kind: SidewalkEnds.EndKind.Ramp } a ? a.Length : 0f;
        float re = side.OpenEnd && end is { Kind: SidewalkEnds.EndKind.Ramp } b ? b.Length : 0f;
        return Ramp(side, rs, re);
    }

    /// <summary>How deep a free end's face reaches (#3355): past the ground of nearly every bank its hold is dropped on.</summary>
    private const float EndSkirt = 2.0f;

    /// <summary>A face down to a wall's foot reaches this far under it, into the ground there.</summary>
    private const float WallSink = 0.1f;

    /// <summary>
    /// The side with its ends ramped down to the road over <paramref name="start"/> / <paramref name="end"/> metres (0: not)
    /// (#3355): a vertex inserted where the ramp meets the full height, and every profile height before it scaled by its
    /// plan distance from the end over the ramp's length, so the end itself lies on the road. Mesh and collision are both
    /// built from it; <see cref="SidewalkEnds.Plan.LiftAt"/> is the same law for what stands or walks on it.
    /// </summary>
    private static Side Ramp(Side side, float start, float end)
    {
        if (start < 0.05f && end < 0.05f) return side;
        var e = side.Edge.ToList();
        var a = side.Across.ToList();
        var f = side.Forward.ToList();
        var p = side.Profiles.ToList();
        if (start >= 0.05f) RampFirst(e, a, f, p, start);
        if (end >= 0.05f)
        {
            e.Reverse(); a.Reverse(); f.Reverse(); p.Reverse();
            RampFirst(e, a, f, p, end);
            e.Reverse(); a.Reverse(); f.Reverse(); p.Reverse();
        }
        return side with
        {
            Edge = e.ToArray(), Across = a.ToArray(), Forward = f.ToArray(), Profiles = p.ToArray(),
            RampStart = start >= 0.05f, RampEnd = end >= 0.05f,
        };
    }

    private static float Plan(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

    /// <summary>Ramps the first <paramref name="ramp"/> metres of the lists down to the road, a vertex inserted where it ends.</summary>
    private static void RampFirst(List<Vector3> e, List<Vector3> a, List<Vector3> f, List<RoadStreetSection.Profile> p, float ramp)
    {
        float run = 0;
        int i = 1;
        for (; i < e.Count; i++)
        {
            float l = Plan(e[i], e[i - 1]);
            if (run + l >= ramp - 0.02f)
            {
                if (run + l > ramp + 0.02f)
                {
                    float t = (ramp - run) / l;
                    e.Insert(i, e[i - 1].Lerp(e[i], t));
                    a.Insert(i, a[i - 1].Lerp(a[i], t).Normalized());
                    f.Insert(i, f[i - 1].Lerp(f[i], t).Normalized());
                    p.Insert(i, Lerp(p[i - 1], p[i], t));
                }
                break;
            }
            run += l;
        }
        // heights from just under the road at the end (into the ground held there) to the full profile at the ramp's top
        float d = 0;
        for (int k = 0; k < Math.Min(i, e.Count); k++)
        {
            if (k > 0) d += Plan(e[k], e[k - 1]);
            p[k] = Scaled(p[k], Math.Clamp(d / ramp, 0f, 1f));
        }
    }

    private static RoadStreetSection.Profile Scaled(RoadStreetSection.Profile q, float s) =>
        s >= 1f ? q : new() { D = q.D, H = q.H.Select(h => SidewalkEnds.Ramped(h, s)).ToArray(), Surface = q.Surface };

    private static RoadStreetSection.Profile Lerp(RoadStreetSection.Profile a, RoadStreetSection.Profile b, float t)
    {
        if (ReferenceEquals(a, b) || a.Count != b.Count) return t < 0.5f ? a : b;
        var d = new float[a.Count];
        var h = new float[a.Count];
        for (int k = 0; k < a.Count; k++) { d[k] = a.D[k] + (b.D[k] - a.D[k]) * t; h[k] = a.H[k] + (b.H[k] - a.H[k]) * t; }
        return new() { D = d, H = h, Surface = a.Surface };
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
