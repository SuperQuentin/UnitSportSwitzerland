using System.Runtime.CompilerServices;

namespace UnitSport.Terrain.Format;

/// <summary>
/// Where a tile's sidewalk sides end, and how (#3355): the one rule the slab and its collision
/// (<c>RoadStreetBuilder</c>), the ground under it (<c>TerrainMeshBuilder.ComputeRoadBlend</c>), the things standing on it
/// (<see cref="KerbSlots"/>) and the walkers' lines (<c>LaneGraph</c>) all read, on every peer alike.
///
/// <para>
/// A side's end is open unless another segment meets that node carrying a sidewalk on the same side of the street. An open
/// end of a raised side <see cref="EndKind.Ramp"/>s down to the road over its last <see cref="RampM"/> (a third of a short
/// side at most): never a step to trip on, and nothing standing over the ground the road blend lowers beside a road. It
/// keeps its full height and a <see cref="EndKind.Face"/> where something raised stands past it to meet: a crossing's lowered
/// kerb (#711), a corner patch or another street's sidewalk just past it, a bridge or tunnel at its node, or the other end of
/// a gap under <see cref="GapM"/> (the planner leaves one where a house or wall reaches the kerb, <c>StreetPlanner.MergeShort</c>);
/// and a <see cref="EndKind.Wall"/> face down to the foot of a fill retaining wall past it, whose ground the blend frees.
/// </para>
///
/// <para>Plain C# over TerrainFormat (tools/BlendCheck compiles the blend); a tile's plan is made once and kept with it.</para>
/// </summary>
public static class SidewalkEnds
{
    /// <summary>An open end ramps down to the road over this much plan length: a 12 cm kerb at 5°, a 20 cm one at 8°.</summary>
    public const float RampM = 1.5f;

    /// <summary>
    /// A ramp's tip lies this far under the road, so it runs into the ground held just under the road past it (2 cm deeper than
    /// that hold) and no lip of its end shows over a sagging lattice (#3355).
    /// </summary>
    public const float RampSink = 0.05f;

    /// <summary>The height above the road of a ramp's surface whose full height is <paramref name="lift"/>, at <paramref name="share"/> of the ramp up from its tip.</summary>
    public static float Ramped(float lift, float share) => lift * share - RampSink * (1 - share);

    /// <summary>A short side ramps over at most this share of its length at each end.</summary>
    public const float RampShare = 1f / 3f;

    /// <summary>Two open ends facing each other closer than this are the two sides of a gap: neither ramps.</summary>
    public const float GapM = 3f;

    /// <summary>The point an end's surroundings are tested at lies this far past it.</summary>
    private const float Probe = 0.1f;

    /// <summary>A fill wall's face this near the end, past it, frees the ground there.</summary>
    private const float WallReach = 2f;

    /// <summary>An at-grade segment with something beside its carriageway on either side.</summary>
    public static bool Walks(RoadSegment s) =>
        s.PointCount >= 2 && RoadEmbankment.IsAtGrade(s)
        && (s.Attributes.Left.OuterDm > 0 || s.Attributes.Right.OuterDm > 0);

    /// <summary>Endpoint identity, quantised to a centimetre (as <c>RoadMeshBuilder.Key</c>).</summary>
    public static (int, int) Key(RoadSegment seg, int i) =>
        ((int)MathF.Round(seg.Points[i * 3] * 100f), (int)MathF.Round(seg.Points[i * 3 + 2] * 100f));

    /// <summary>What an open end of a raised side does.</summary>
    public enum EndKind : byte
    {
        /// <summary>Stands at full height with its face (as deep as the skirt) toward something raised past it.</summary>
        Face,
        /// <summary>Runs down to the road over <see cref="End.Length"/>.</summary>
        Ramp,
        /// <summary>Stands at full height, its face down to a fill wall's foot (<see cref="End.Foot"/>).</summary>
        Wall,
    }

    /// <summary>
    /// One open end of a raised side: its segment, side and end; what it does; the ramp's length or the wall's foot; the
    /// end's point on the centreline, the unit direction out past it, and the unit direction across the side (right of the
    /// drawing direction, times -1 on the left); the side's band from / to (from the centreline along that across) and its
    /// height there.
    /// </summary>
    public readonly record struct End(int Seg, bool Right, bool AtStart, EndKind Kind, float Length, float Foot,
        float X, float Y, float Z, float OutX, float OutZ, float AcrossX, float AcrossZ, float From, float To, float Lift);

    /// <summary>The ends of a tile's sidewalk-carrying segments, by node.</summary>
    public sealed class Index
    {
        private readonly RoadTile _tile;
        private readonly Dictionary<(int, int), List<(int Seg, bool AtStart)>> _ends = new();

        /// <param name="walks">Which segments carry a sidewalk (the slab leaves out an Engadin tile's flush lanes).</param>
        public Index(RoadTile tile, Func<RoadSegment, bool> walks)
        {
            _tile = tile;
            for (int s = 0; s < tile.Segments.Count; s++)
            {
                var seg = tile.Segments[s];
                if (!walks(seg)) continue;
                foreach (bool atStart in (ReadOnlySpan<bool>)[true, false])
                {
                    var key = Key(seg, atStart ? 0 : seg.PointCount - 1);
                    if (!_ends.TryGetValue(key, out var list)) _ends[key] = list = new List<(int, bool)>();
                    list.Add((s, atStart));
                }
            }
        }

        /// <summary>
        /// Whether another segment meets this end and carries a sidewalk on the same side of the street. A side with a
        /// vertical kerb next to a crossing's lowered one (#711) ends there (its end face closes the step between the two
        /// kerbs) unless <paramref name="anyKerb"/>: then any sidewalk there counts.
        /// </summary>
        public bool Continues(int s, bool atStart, bool right, bool anyKerb = false)
        {
            var seg = _tile.Segments[s];
            if (!_ends.TryGetValue(Key(seg, atStart ? 0 : seg.PointCount - 1), out var list)) return false;
            foreach (var (other, otherAtStart) in list)
            {
                if (other == s) continue;
                var o = _tile.Segments[other].Attributes;
                // end to start runs the same way: same side; end to end or start to start: the other side
                bool sameWay = atStart != otherAtStart;
                var theirs = sameWay == right ? o.Right : o.Left;
                if (theirs.OuterDm > 0 && (anyKerb || !(o.Has(RoadAttrFlags.LoweredKerbs) && !seg.Attributes.Has(RoadAttrFlags.LoweredKerbs))))
                    return true;
            }
            return false;
        }
    }

    private static readonly ConditionalWeakTable<RoadTile, Plan> Plans = new();

    /// <summary>The tile's plan, made once (by whichever reader asks first) and kept with the tile.</summary>
    public static Plan Of(RoadTile tile) => Plans.GetValue(tile, t => new Plan(t));

    /// <summary>
    /// Gives <paramref name="copy"/> (a moved copy of a tile) the plan of the tile it was copied from, moved by
    /// <paramref name="point"/> as its points were: the leaf blend merges eight neighbours' copies per leaf, and making
    /// each copy's plan again cost more than the rest of the ends (#3355).
    /// </summary>
    public static void Adopt(RoadTile copy, Plan plan, Func<float, float, float, (float X, float Y, float Z)> point) =>
        Plans.AddOrUpdate(copy, plan.Moved(point));

    /// <summary>Every open end of a tile's raised sides and what it does.</summary>
    public sealed class Plan
    {
        private const float Cell = 8f;
        private readonly End[] _ends;
        private readonly Dictionary<(int Seg, bool Right, bool AtStart), int> _at = new();
        private readonly Dictionary<long, List<int>> _ramps = new();

        public IReadOnlyList<End> Ends => _ends;

        /// <summary>A plan without ends: what a tile with no open end has.</summary>
        public static readonly Plan None = new(Array.Empty<End>());

        internal Plan(RoadTile tile)
        {
            var index = new Index(tile, Walks);
            var transitions = SegmentSections.TransitionsOf(tile);
            var structures = new HashSet<(int, int)>();
            foreach (var seg in tile.Segments)
                if (seg.PointCount >= 2 && !RoadEmbankment.IsAtGrade(seg))
                {
                    structures.Add(Key(seg, 0));
                    structures.Add(Key(seg, seg.PointCount - 1));
                }
            var around = new Surroundings(tile);
            var ends = new List<End>();
            var probes = new List<(float X, float Z)>();
            for (int s = 0; s < tile.Segments.Count; s++)
            {
                var seg = tile.Segments[s];
                if (!Walks(seg)) continue;
                SegmentSections? sections = null;
                float length = -1;
                foreach (bool right in (ReadOnlySpan<bool>)[false, true])
                    foreach (bool atStart in (ReadOnlySpan<bool>)[true, false])
                    {
                        if ((right ? seg.Attributes.Right : seg.Attributes.Left).OuterDm == 0 || index.Continues(s, atStart, right)) continue;
                        sections ??= SegmentSections.Of(seg, transitions[s]);
                        var profiles = right ? sections.RightProfile : sections.LeftProfile;
                        int i = atStart ? 0 : seg.PointCount - 1, j = atStart ? 1 : seg.PointCount - 2;
                        var prof = profiles.Length > i ? profiles[i] : null;
                        if (prof is null) continue;
                        int k0 = Array.FindIndex(prof.H, h => h > 0), k1 = Array.FindLastIndex(prof.H, h => h > 0);
                        if (k0 < 0) continue;   // flush: nothing stands up
                        float px = seg.Points[i * 3], py = seg.Points[i * 3 + 1], pz = seg.Points[i * 3 + 2];
                        float ux = px - seg.Points[j * 3], uz = pz - seg.Points[j * 3 + 2], ul = MathF.Sqrt(ux * ux + uz * uz);
                        if (ul < 1e-6f) continue;
                        ux /= ul; uz /= ul;
                        // across as RoadStreetBuilder.Build lays it: right of the drawing direction (X east, Z south)
                        float fx = atStart ? -ux : ux, fz = atStart ? -uz : uz, sign = right ? 1f : -1f;
                        float ax = -fz * sign, az = fx * sign;
                        float from = right ? sections.SideRight[i] : -sections.SideLeft[i], to = from + prof.Width;
                        float lift = 0;
                        foreach (float h in prof.H) lift = MathF.Max(lift, h);
                        // the middle of the raised part, a little past the end
                        float mid = from + (prof.D[Math.Max(0, k0 - 1)] + prof.D[k1]) * 0.5f;
                        float qx = px + ax * mid + ux * Probe, qz = pz + az * mid + uz * Probe;
                        var kind = EndKind.Ramp;
                        float foot = float.NaN;
                        if (structures.Contains(Key(seg, i)) || index.Continues(s, atStart, right, anyKerb: true) || around.Covered(qx, qz, s))
                            kind = EndKind.Face;
                        else if (around.WallFoot(px + ax * mid + ux * 0.5f, pz + az * mid + uz * 0.5f) is float f && f < py - 0.05f)
                            (kind, foot) = (EndKind.Wall, f);
                        if (length < 0) length = PlanLength(seg);
                        ends.Add(new End(s, right, atStart, kind, MathF.Min(RampM, length * RampShare), foot,
                            px, py, pz, ux, uz, ax, az, from, to, lift));
                        probes.Add((qx, qz));
                    }
            }
            // the two ends of a gap face each other: neither ramps down to rise again
            var order = Enumerable.Range(0, ends.Count).OrderBy(e => probes[e].X).ToArray();
            for (int oa = 0; oa < order.Length; oa++)
                for (int ob = oa + 1; ob < order.Length && probes[order[ob]].X - probes[order[oa]].X <= GapM; ob++)
                {
                    int a = order[oa], b = order[ob];
                    float dx = probes[b].X - probes[a].X, dz = probes[b].Z - probes[a].Z, d = MathF.Sqrt(dx * dx + dz * dz);
                    if (d < 0.05f || d > GapM) continue;
                    if ((ends[a].OutX * dx + ends[a].OutZ * dz) / d < 0.8f || -(ends[b].OutX * dx + ends[b].OutZ * dz) / d < 0.8f) continue;
                    if (ends[a].Kind == EndKind.Ramp) ends[a] = ends[a] with { Kind = EndKind.Face };
                    if (ends[b].Kind == EndKind.Ramp) ends[b] = ends[b] with { Kind = EndKind.Face };
                }
            _ends = ends.ToArray();
            Lay();
        }

        private Plan(End[] ends)
        {
            _ends = ends;
            Lay();
        }

        /// <summary>This plan moved by <paramref name="point"/> (a rigid move: its directions follow two points each).</summary>
        internal Plan Moved(Func<float, float, float, (float X, float Y, float Z)> point)
        {
            var moved = new End[_ends.Length];
            for (int e = 0; e < moved.Length; e++)
            {
                var end = _ends[e];
                var p = point(end.X, end.Y, end.Z);
                var o = point(end.X + end.OutX, end.Y, end.Z + end.OutZ);
                var a = point(end.X + end.AcrossX, end.Y, end.Z + end.AcrossZ);
                float ox = o.X - p.X, oz = o.Z - p.Z, ol = MathF.Sqrt(ox * ox + oz * oz);
                float ax = a.X - p.X, az = a.Z - p.Z, al = MathF.Sqrt(ax * ax + az * az);
                float foot = float.IsNaN(end.Foot) ? float.NaN : end.Foot + (p.Y - end.Y);
                moved[e] = end with { X = p.X, Y = p.Y, Z = p.Z, OutX = ox / ol, OutZ = oz / ol, AcrossX = ax / al, AcrossZ = az / al, Foot = foot };
            }
            return new Plan(moved);
        }

        /// <summary>The ends by side, and the ramps by the cells their footprints touch.</summary>
        private void Lay()
        {
            for (int e = 0; e < _ends.Length; e++)
            {
                var end = _ends[e];
                _at[(end.Seg, end.Right, end.AtStart)] = e;
                if (end.Kind != EndKind.Ramp) continue;
                // the cells the ramp's footprint touches
                float r = end.Length + MathF.Max(MathF.Abs(end.From), MathF.Abs(end.To));
                for (int cz = (int)MathF.Floor((end.Z - r) / Cell); cz <= (int)MathF.Floor((end.Z + r) / Cell); cz++)
                    for (int cx = (int)MathF.Floor((end.X - r) / Cell); cx <= (int)MathF.Floor((end.X + r) / Cell); cx++)
                    {
                        long key = ((long)cz << 32) ^ (uint)cx;
                        if (!_ramps.TryGetValue(key, out var list)) _ramps[key] = list = new List<int>();
                        list.Add(e);
                    }
            }
        }

        /// <summary>The open end of segment <paramref name="seg"/>'s side there, or null where the side carries on (or stands flush).</summary>
        public End? At(int seg, bool right, bool atStart) => _at.TryGetValue((seg, right, atStart), out int e) ? _ends[e] : null;

        /// <summary>
        /// The height above the road of something on a sidewalk at (x, z) whose top is <paramref name="lift"/> there: on a
        /// ramp's footprint (and half a metre either side of its band) the ramp's share of it, else <paramref name="lift"/>.
        /// </summary>
        public float LiftAt(float x, float z, float lift)
        {
            if (_ramps.Count == 0) return lift;
            long key = ((long)(int)MathF.Floor(z / Cell) << 32) ^ (uint)(int)MathF.Floor(x / Cell);
            if (!_ramps.TryGetValue(key, out var list)) return lift;
            foreach (int e in list)
            {
                var end = _ends[e];
                float dx = x - end.X, dz = z - end.Z;
                float back = -(dx * end.OutX + dz * end.OutZ), across = dx * end.AcrossX + dz * end.AcrossZ;
                if (back < -0.05f || back >= end.Length || across < end.From - 0.5f || across > end.To + 0.5f) continue;
                return Ramped(lift, Math.Clamp(back / end.Length, 0f, 1f));
            }
            return lift;
        }
    }

    private static float PlanLength(RoadSegment seg)
    {
        float l = 0;
        for (int i = 1; i < seg.PointCount; i++)
        {
            float dx = seg.Points[i * 3] - seg.Points[i * 3 - 3], dz = seg.Points[i * 3 + 2] - seg.Points[i * 3 - 1];
            l += MathF.Sqrt(dx * dx + dz * dz);
        }
        return l;
    }

    /// <summary>What may stand past an end: corner patches, other streets' sidewalk bands, fill walls; hashed by 8 m cells.</summary>
    private sealed class Surroundings
    {
        private const float Cell = 8f;
        private readonly RoadTile _tile;
        private readonly Dictionary<long, List<(int Kind, int Item, int Part)>> _cells = new();

        public Surroundings(RoadTile tile)
        {
            _tile = tile;
            for (int a = 0; a < tile.AreaProps.Count; a++)
            {
                var area = tile.AreaProps[a];
                if (!StreetAreas.Is(area.Type) || area.Vertices.Length < 9) continue;
                for (int k = 0; k + 2 < area.Indices.Length; k += 3)
                {
                    float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
                    for (int m = 0; m < 3; m++)
                    {
                        int v = area.Indices[k + m] * 3;
                        x0 = MathF.Min(x0, area.Vertices[v]); x1 = MathF.Max(x1, area.Vertices[v]);
                        z0 = MathF.Min(z0, area.Vertices[v + 2]); z1 = MathF.Max(z1, area.Vertices[v + 2]);
                    }
                    Add(x0, z0, x1, z1, (0, a, k));
                }
            }
            for (int s = 0; s < tile.Segments.Count; s++)
            {
                var seg = tile.Segments[s];
                if (!Walks(seg)) continue;
                float reach = Math.Max(seg.Width, seg.Attributes.WidthCm / 100f) * 0.5f + Math.Max(seg.Attributes.Left.Reach, seg.Attributes.Right.Reach) + 0.2f;
                for (int i = 0; i + 1 < seg.PointCount; i++)
                {
                    float ax = seg.Points[i * 3], az = seg.Points[i * 3 + 2], bx = seg.Points[i * 3 + 3], bz = seg.Points[i * 3 + 5];
                    Add(MathF.Min(ax, bx) - reach, MathF.Min(az, bz) - reach, MathF.Max(ax, bx) + reach, MathF.Max(az, bz) + reach, (1, s, i));
                }
            }
            for (int w = 0; w < tile.LinearProps.Count; w++)
            {
                var wall = tile.LinearProps[w];
                if (wall.Type != LinearPropType.RetainingWallFill) continue;
                for (int i = 0; i + 1 < wall.PointCount; i++)
                {
                    float ax = wall.Points[i * 4], az = wall.Points[i * 4 + 2], bx = wall.Points[i * 4 + 4], bz = wall.Points[i * 4 + 6];
                    Add(MathF.Min(ax, bx) - WallReach, MathF.Min(az, bz) - WallReach, MathF.Max(ax, bx) + WallReach, MathF.Max(az, bz) + WallReach, (2, w, i));
                }
            }
        }

        private void Add(float x0, float z0, float x1, float z1, (int, int, int) item)
        {
            for (int cz = (int)MathF.Floor(z0 / Cell); cz <= (int)MathF.Floor(z1 / Cell); cz++)
                for (int cx = (int)MathF.Floor(x0 / Cell); cx <= (int)MathF.Floor(x1 / Cell); cx++)
                {
                    long key = ((long)cz << 32) ^ (uint)cx;
                    if (!_cells.TryGetValue(key, out var list)) _cells[key] = list = new();
                    list.Add(item);
                }
        }

        private List<(int Kind, int Item, int Part)>? Near(float x, float z) =>
            _cells.TryGetValue(((long)(int)MathF.Floor(z / Cell) << 32) ^ (uint)(int)MathF.Floor(x / Cell), out var l) ? l : null;

        /// <summary>Whether (x, z) lies on a corner patch, or in the sidewalk band of a street other than <paramref name="self"/>.</summary>
        public bool Covered(float x, float z, int self)
        {
            if (Near(x, z) is not { } items) return false;
            foreach (var (kind, item, part) in items)
            {
                if (kind == 0)
                {
                    var area = _tile.AreaProps[item];
                    int a = area.Indices[part] * 3, b = area.Indices[part + 1] * 3, c = area.Indices[part + 2] * 3;
                    if (InTriangle(x, z, area.Vertices[a], area.Vertices[a + 2], area.Vertices[b], area.Vertices[b + 2], area.Vertices[c], area.Vertices[c + 2]))
                        return true;
                }
                else if (kind == 1 && item != self && InBand(_tile.Segments[item], part, x, z)) return true;
            }
            return false;
        }

        /// <summary>The foot of the lowest fill wall whose face passes within reach of (x, z), or null.</summary>
        public float? WallFoot(float x, float z)
        {
            if (Near(x, z) is not { } items) return null;
            float? foot = null;
            foreach (var (kind, item, part) in items)
            {
                if (kind != 2) continue;
                var p = _tile.LinearProps[item].Points;
                float ax = p[part * 4], az = p[part * 4 + 2], bx = p[part * 4 + 4], bz = p[part * 4 + 6];
                float abx = bx - ax, abz = bz - az, l2 = abx * abx + abz * abz;
                float t = l2 < 1e-8f ? 0 : Math.Clamp(((x - ax) * abx + (z - az) * abz) / l2, 0f, 1f);
                float dx = x - (ax + abx * t), dz = z - (az + abz * t);
                if (dx * dx + dz * dz > WallReach * WallReach) continue;
                float f = p[part * 4 + 1] + (p[part * 4 + 5] - p[part * 4 + 1]) * t;
                foot = foot is float g ? MathF.Min(g, f) : f;
            }
            return foot;
        }

        /// <summary>Whether (x, z) lies in the band beside piece <paramref name="i"/>'s carriageway that its sidewalk side holds.</summary>
        private static bool InBand(RoadSegment seg, int i, float x, float z)
        {
            var at = seg.Attributes;
            float half = Math.Max(seg.Width, at.WidthCm / 100f) * 0.5f;
            float ax = seg.Points[i * 3], az = seg.Points[i * 3 + 2];
            float abx = seg.Points[i * 3 + 3] - ax, abz = seg.Points[i * 3 + 5] - az, l2 = abx * abx + abz * abz;
            if (l2 < 1e-8f) return false;
            float px = x - ax, pz = z - az;
            float t = (px * abx + pz * abz) / l2;
            if (t <= 0 || t >= 1) return false;
            float dx = px - abx * t, dz = pz - abz * t, d = MathF.Sqrt(dx * dx + dz * dz);
            // right of the drawing direction (RoadStreetBuilder.Build's across) when the cross product is positive
            var side = abx * pz - abz * px > 0 ? at.Right : at.Left;
            float outer = side.OuterDm / 10f + Math.Max(side.ShiftStartCm, side.ShiftEndCm) / 100f;
            return side.OuterDm > 0 && d > half - 0.2f && d < half + outer + 0.2f;
        }

        private static bool InTriangle(float px, float pz, float ax, float az, float bx, float bz, float cx, float cz)
        {
            float d1 = (px - bx) * (az - bz) - (ax - bx) * (pz - bz);
            float d2 = (px - cx) * (bz - cz) - (bx - cx) * (pz - cz);
            float d3 = (px - ax) * (cz - az) - (cx - ax) * (pz - az);
            return !((d1 < 0 || d2 < 0 || d3 < 0) && (d1 > 0 || d2 > 0 || d3 > 0));
        }
    }
}
