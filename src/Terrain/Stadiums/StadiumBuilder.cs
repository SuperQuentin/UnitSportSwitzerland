using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Styles;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Stadiums;

/// <summary>
/// Builds a stadium (#885) from its <see cref="StadiumSpec"/>: the bowl swept round the seating
/// front (rows on every tier, aisles, gates tunnelling under the stand to the pitch), the back
/// walls, the facade on its pillars, the roof with its translucent ring and solar panels, and a
/// truss on every pillar. One prop-material mesh of vertex colours, and collision faces that join
/// the tile's both-sided road cells like a building site's shell (#608).
///
/// <para>
/// Cheap by design, for a stadium in every canton: a row is a tread and a riser per seat block, no
/// seat is modelled (the garnet tread and the darker riser read as rows of seats from any
/// distance), and the walkable stand is one ramp per tier and block rather than one face per step:
/// the ramp lies on the nosings, so a foot is never more than half a riser off the drawn step.
/// Geneva is about 20 k triangles and 1.5 k collision faces.
/// </para>
///
/// <para>
/// Tile-local coordinates, like every tile builder: x = E − MinE, y = height, z = MaxN − N. The
/// tile holding the centre spot builds the whole stadium (<see cref="StadiumCatalog.Owner"/>), so
/// the bowl may reach into the next tile. Any thread.
/// </para>
/// </summary>
public static class StadiumBuilder
{
    /// <summary>A tile's stadiums: the mesh (null when not asked for), the collision faces, the seats counted, and the
    /// gates' glowing strips and lettering (<see cref="Dress"/>).</summary>
    public sealed record StadiumBuild(PierMeshBuilder.MeshData? Mesh, Vector3[] Faces, int Capacity,
        PierMeshBuilder.MeshData? Lit = null, IReadOnlyList<GateSign>? Signs = null);

    /// <summary>How far walls run down below the pitch, so uneven ground never shows a gap under them.</summary>
    private const float Skirt = 3f;
    /// <summary>Segments in each rounded corner of the bowl.</summary>
    private const int CornerSegments = StadiumGround.CornerSegments;
    /// <summary>A gate tunnel keeps this much headroom under the first row it leaves standing.</summary>
    private const float GateClearance = 0.6f;

    private enum Seg : byte { Seat, Aisle, Gate, Corner, Vomitory, Stair }

    /// <summary>A vomitory's floor and a stair's flight climb at most this steeply (tan 35° and 33°).</summary>
    private const float VomitorySlope = 0.7f, StairSlope = 0.65f;
    /// <summary>A stair's step, m.</summary>
    private const float StairRise = 0.3f;

    /// <summary>A point of the seating front, its outward normal, the facade's distance out there, and what the segment starting here is.</summary>
    private readonly record struct Station(Vector2 P, Vector2 Out, float Depth, Seg Kind, StadiumSide Side);

    private static ShaderMaterial? _lamp;

    /// <summary>
    /// Adds a stadium's glowing strips and its lettering to its mesh (<paramref name="mesh"/>, made if null): two more
    /// surfaces, no node, nothing per frame. The letters are the shop signs' glyphs, lit at night by their shader.
    /// Main thread.
    /// </summary>
    public static ArrayMesh? Dress(ArrayMesh? mesh, PierMeshBuilder.MeshData? lit, IReadOnlyList<GateSign>? signs, Node host)
    {
        if (lit != null)
        {
            _lamp ??= StreetLights.LampMaterial();
            if (mesh == null) mesh = ChunkNode.ToPropMesh(lit, _lamp);
            else ChunkNode.WithPiers(mesh, lit, _lamp);
        }
        if (signs is not { Count: > 0 }) return mesh;
        var ink = new SignMesh();
        foreach (var s in signs)
        {
            float width = StreetSignBuilder.TextWidth(s.Text, s.Band);
            float band = width > s.MaxWidth ? s.Band * s.MaxWidth / width : s.Band;
            StreetSignBuilder.Text(s.At, s.Text, band, 0f, s.Ink, ink);
        }
        if (ink.Commit(uvs: true) is not { } words) return mesh;
        mesh ??= new ArrayMesh();
        using var gate = Core.RenderGate.Hold();
        using var arrays = words.SurfaceGetArrays(0);
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, ShopSignAtlas.Material(host));
        words.Dispose();
        return mesh;
    }

    /// <summary>The stadiums whose centre spot lies in this tile, or null when there are none or nothing is asked for.</summary>
    public static StadiumBuild? Build(TileId id, ChunkGrid? grid, bool mesh, bool collision)
    {
        if (!mesh && !collision) return null;
        Geo? g = null;
        int capacity = 0;
        foreach (var s in StadiumCatalog.OwnedBy(id))
        {
            g ??= new Geo(mesh, collision);
            float ground = grid != null ? (float)grid.SampleMeshHeight(s.E, s.N) : 0f;
            var frame = Frame(s, id, ground);
            // the ground round the bowl, over the pitch: where a gate's passage has to start
            Func<Vector2, float>? outside = grid == null ? null : uv =>
            {
                var p = frame(uv, 0);
                var (e, n) = id.Global(p.X, p.Z);
                return (float)grid.SampleMeshHeight(e, n) - ground;
            };
            capacity += Sweep(s, g, frame, outside);
        }
        return g == null ? null : g.Built(capacity);
    }

    /// <summary>
    /// One stadium in its own frame on a given ground (#3144): <paramref name="raw"/> the bare ground over the pitch,
    /// <paramref name="road"/> the distance to the nearest carriageway's edge. The check's; an open air follows the ground.
    /// </summary>
    public static StadiumBuild BuildLocal(StadiumSpec s, Func<Vector2, float> raw, Func<Vector2, float>? road, bool mesh = true, bool collision = true,
        Func<Vector2, float>? building = null) =>
        BuildIn(s, (uv, y) => new Vector3(uv.X, y, uv.Y), raw, Plan(s, raw, road, building), mesh, collision);

    /// <summary>How the bowl meets the ground (<see cref="StadiumGround"/>); null for an open air.</summary>
    public static StadiumGround? Plan(StadiumSpec s, Func<Vector2, float> raw, Func<Vector2, float>? road = null,
        Func<Vector2, float>? building = null)
    {
        if (s.Kind == VenueKind.OpenAir) return null;
        float[] depths = [s.DepthNorth, s.DepthEast, s.DepthSouth, s.DepthWest];
        var slabH = new float[4];
        var slabFrom = new float[4];
        for (int side = 0; side < 4; side++)
        {
            slabH[side] = slabFrom[side] = float.NaN;
            if (s.Tiers.Length < 2) continue;
            var t0 = s.Tiers[0];
            var t1 = s.Tiers[1];
            int rows = RowsHere(t0, t0.Gap, depths[side], depths[side]);
            float from = t0.Gap + rows * t0.RowDepth + t1.Gap;
            if (rows == 0 || RowsHere(t1, from, depths[side], depths[side]) == 0) continue;
            slabH[side] = t0.Step + (rows - 1) * t0.Riser;
            slabFrom[side] = from;
        }
        var soffit = new List<(float, float)>();
        var low = s.Tiers[0];
        int lowRows = RowsHere(low, low.Gap, depths.Min(), depths.Min());
        for (int r = 0; r <= lowRows; r += Math.Max(1, lowRows / 4))
            soffit.Add((low.Gap + r * low.RowDepth, low.Step + r * low.RowDepth / (lowRows * low.RowDepth) * (lowRows - 1) * low.Riser - (low.Riser + 0.2f)));
        // the walkways over the club level, under the tier they lead under
        var walkways = new List<StadiumGround.Walkway>();
        for (int side = 0; side < 4; side++)
        {
            float d = 0, h = 0, depth = depths[side];
            for (int t = 0; t < s.Tiers.Length; t++)
            {
                var tier = s.Tiers[t];
                int rows = RowsHere(tier, d + tier.Gap, depth, depth);
                if (rows == 0) break;
                d += tier.Gap;
                if (t >= 2)
                    walkways.Add(new StadiumGround.Walkway(side, h, d, h + tier.Step - (tier.Riser + 0.2f),
                        (rows - 1) * tier.Riser / (rows * tier.RowDepth), d + rows * tier.RowDepth));
                d += rows * tier.RowDepth;
                h += tier.Step + (rows - 1) * tier.Riser;
            }
        }
        // the stair segments: a side door may open into each
        var doors = new List<(int, float, float)>();
        var st = Stations(s);
        for (int i = 0; i < st.Count; i++)
        {
            var a = st[i];
            if (a.Kind == Seg.Stair) doors.Add(((int)a.Side, Along(a.Side, a.P), Along(a.Side, st[(i + 1) % st.Count].P)));
        }
        return new StadiumGround(new StadiumGround.Shape
        {
            Walkways = [.. walkways], Doors = [.. doors],
            HalfU = s.FrontHalfU, HalfV = s.FrontHalfV, Corner = s.FrontCorner, Depths = depths, SlabHeight = slabH, SlabFrom = slabFrom,
            Gates = s.Gates.Where(g => StadiumGates.HasGate(s, g)).Select(g => (int)g).ToArray(),
            GateWidth = s.GateWidth, PillarDepth = s.Columns > 0 ? s.ColumnSize.Y + 0.1f : 0f, Soffit = [.. soffit],
        }, raw, road, building);
    }

    /// <summary>A point's place along its side from the middle, the way <see cref="StadiumGround.Straight"/> runs.</summary>
    private static float Along(StadiumSide side, Vector2 p) => side switch
    {
        StadiumSide.North => p.X, StadiumSide.East => p.Y, StadiumSide.South => -p.X, _ => -p.Y,
    };

    /// <summary>The planned side door of a stair segment (its first station's).</summary>
    private static StadiumGround.Door? DoorOf(StadiumGround plan, Station a) => a.Kind != Seg.Stair ? null
        : plan.Doors.FirstOrDefault(d => d.Side == (int)a.Side && Along(a.Side, a.P) <= (d.From + d.To) / 2 && d.To > Along(a.Side, a.P));

    /// <summary>One stadium in its own frame (u, y, v), the centre spot at the origin: the model viewer's and the check's.</summary>
    public static StadiumBuild BuildLocal(StadiumSpec s, bool mesh = true, bool collision = true)
    {
        var g = new Geo(mesh, collision);
        int capacity = Sweep(s, g, (uv, y) => new Vector3(uv.X, y, uv.Y));
        return g.Built(capacity);
    }

    /// <summary>
    /// One stadium in a frame of the caller's (#1723: a leaf's anchor frame): <paramref name="frame"/> maps the stadium frame's
    /// (u, v) and a height over the pitch into it, <paramref name="outside"/> gives the ground round the bowl over the pitch.
    /// </summary>
    public static StadiumBuild BuildIn(StadiumSpec s, Func<Vector2, float, Vector3> frame, Func<Vector2, float>? outside, StadiumGround? plan,
        bool mesh, bool collision)
    {
        var g = new Geo(mesh, collision);
        int capacity = Sweep(s, g, frame, outside, plan);
        return g.Built(capacity);
    }

    /// <summary>The facade's outline in the stadium frame (u, v), round the bowl.</summary>
    public static Vector2[] OutlineUv(StadiumSpec s) => Stations(s).Select(st => st.P + st.Out * st.Depth).ToArray();

    /// <summary>The facade's outline in <paramref name="id"/>'s frame (x, z), round the bowl: what the stadium owns (<see cref="StadiumClip"/>).</summary>
    public static Vector2[] Outline(StadiumSpec s, TileId id)
    {
        var frame = Frame(s, id, 0f);
        return OutlineUv(s).Select(uv => { var p = frame(uv, 0); return new Vector2(p.X, p.Z); }).ToArray();
    }

    /// <summary>A seat found in the stadium frame: the hip's place, the way it faces, and heights (<see cref="StadiumSeats"/>).</summary>
    public readonly record struct SeatHit(Vector2 Hip, Vector2 Facing, int Tier, int Row, int Place, float HipOverRamp, float Drop);

    /// <summary>The hip sits this far behind its row's nosing, and this far over its tread.</summary>
    private const float HipBack = 0.3f, HipLift = 0.05f;

    /// <summary>
    /// The seat at a point of the stadium frame: the segment it is in (a seat block, a corner or a
    /// stair's), the row under it by its distance out from the seating front, the place along the row
    /// snapped to a seat's width. The tier walk mirrors <see cref="Stand"/>.
    /// </summary>
    public static SeatHit? SeatAt(StadiumSpec s, Vector2 uv)
    {
        var st = Stations(s);
        for (int i = 0; i < st.Count; i++)
        {
            var a = st[i];
            if (a.Kind is not (Seg.Seat or Seg.Corner or Seg.Stair)) continue;
            var b = st[(i + 1) % st.Count];
            var n = (a.Out + b.Out).Normalized();
            float d = (uv - (a.P + b.P) / 2).Dot(n);
            if (d < 0 || d > Math.Min(a.Depth, b.Depth)) continue;
            Vector2 pa = a.P + a.Out * d, pb = b.P + b.Out * d, along = pb - pa;
            float len = along.Length();
            if (len < 0.1f) continue;
            float t = (uv - pa).Dot(along) / (len * len);
            if (t < 0 || t > 1) continue;
            // off the segment's line sideways (a corner's chord), it is not this segment
            if (Math.Abs((uv - pa).Dot(n)) > 1.5f) continue;

            float td = 0, th = 0;
            for (int k = 0; k < s.Tiers.Length; k++)
            {
                var tier = s.Tiers[k];
                int rows = RowsHere(tier, td + tier.Gap, a.Depth, b.Depth);
                if (rows == 0) return null;
                td += tier.Gap;
                th += tier.Step;
                float end = td + rows * tier.RowDepth;
                if (d >= td && d < end)
                {
                    int r = (int)((d - td) / tier.RowDepth);
                    if (r < 1) return null;
                    float hr = th + r * tier.Riser, dHip = td + r * tier.RowDepth + HipBack;
                    float ramp = th + (d - td) / (rows * tier.RowDepth) * (rows - 1) * tier.Riser;
                    // the place along the row, at the hip's distance out
                    Vector2 ha = a.P + a.Out * dHip, hb = b.P + b.Out * dHip;
                    float rowLen = ha.DistanceTo(hb);
                    int places = Math.Max(1, (int)(rowLen / s.SeatWidth));
                    int place = Math.Clamp((int)(t * places), 0, places - 1);
                    var hip = ha.Lerp(hb, (place + 0.5f) / places);
                    if (hip.DistanceTo(pa.Lerp(pb, t) + n * (dHip - d)) > StadiumSeats.Reach) return null;
                    return new SeatHit(hip, -n, k, r, place, hr + HipLift - ramp, tier.Riser + HipLift);
                }
                th += (rows - 1) * tier.Riser;
                td = end;
            }
            return null;
        }
        return null;
    }

    /// <summary>
    /// Every seat place of the bowl, a spacing apart along each row (1 = every seat), in the stadium
    /// frame: the hip's point (y the tread's height over the pitch) and the way it faces. Seat blocks,
    /// corners and stairs' segments; not the aisles, gates or vomitories. The crowd sits here.
    /// </summary>
    public static IEnumerable<(Vector3 Pos, Vector2 Facing)> Seats(StadiumSpec s, int spacing = 1)
    {
        var st = Stations(s);
        for (int i = 0; i < st.Count; i++)
        {
            var a = st[i];
            if (a.Kind is not (Seg.Seat or Seg.Corner or Seg.Stair)) continue;
            var b = st[(i + 1) % st.Count];
            var n = (a.Out + b.Out).Normalized();
            float d = 0, h = 0;
            foreach (var tier in s.Tiers)
            {
                int rows = RowsHere(tier, d + tier.Gap, a.Depth, b.Depth);
                if (rows == 0) break;
                d += tier.Gap;
                h += tier.Step;
                for (int r = 0; r < rows; r++)
                {
                    float dHip = d + r * tier.RowDepth + HipBack, hr = h + r * tier.Riser;
                    Vector2 ha = a.P + a.Out * dHip, hb = b.P + b.Out * dHip;
                    int places = (int)(ha.DistanceTo(hb) / s.SeatWidth);
                    for (int k = (r % 2) * (spacing / 2); k < places; k += Math.Max(1, spacing))
                    {
                        var p = ha.Lerp(hb, (k + 0.5f) / places);
                        yield return (new Vector3(p.X, hr, p.Y), -n);
                    }
                }
                d += rows * tier.RowDepth;
                h += (rows - 1) * tier.Riser;
            }
        }
    }

    /// <summary>The stadium frame (u across, v along the pitch, y up from it) into tile-local metres.</summary>
    private static Func<Vector2, float, Vector3> Frame(StadiumSpec s, TileId id, float ground)
    {
        float a = Mathf.DegToRad(s.LocalAzimuthDeg);
        var u = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
        var v = new Vector3(-MathF.Sin(a), 0, MathF.Cos(a));
        var (sx, sz) = id.Local(s.E, s.N);
        var origin = new Vector3((float)sx, ground, (float)sz);
        return (uv, y) => origin + u * uv.X + v * uv.Y + new Vector3(0, y, 0);
    }

    [Showcase("Terrain", "Stadium")]
    private static IEnumerable<(string, Func<Node3D>)> Showcase() =>
        StadiumCatalog.Real.Append(Fixture.FunCourse.Arena).Select(s => (s.Name, (Func<Node3D>)(() =>
        {
            var node = new MeshInstance3D { Name = "Stadium" };
            var built = BuildLocal(s, collision: false);
            node.Mesh = Dress(ChunkNode.ToPropMesh(built.Mesh!, StyleKit.Material(MaterialRole.Prop)), built.Lit, built.Signs, node);
            return node;
        })));

    // ---- the seating front, walked once round -------------------------------------------------

    /// <summary>
    /// The stations round the seating front, clockwise from above starting at the north-west end
    /// of the north side: each side cut into seat blocks with an aisle between two and a gate in
    /// its middle when it has one, each corner into <see cref="CornerSegments"/> arcs.
    /// </summary>
    private static List<Station> Stations(StadiumSpec s) => StationCache.GetValue(s, MakeStations);

    /// <summary>The stations of each spec, made once: the seat query asks for them every frame.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<StadiumSpec, List<Station>> StationCache = new();

    private static List<Station> MakeStations(StadiumSpec s)
    {
        var list = new List<Station>();
        float hu = s.FrontHalfU, hv = s.FrontHalfV, rc = s.FrontCorner;

        float DepthAt(Vector2 n)
        {
            float Sq(float x) => x > 0 ? x * x : 0f;
            return s.DepthNorth * Sq(-n.Y) + s.DepthEast * Sq(n.X) + s.DepthSouth * Sq(n.Y) + s.DepthWest * Sq(-n.X);
        }
        void Add(Vector2 p, Vector2 n, Seg kind, StadiumSide side) => list.Add(new Station(p, n, DepthAt(n), kind, side));
        // a block holds a vomitory in its middle, or the side's stair (stairBlock, -1 the last)
        void Blocks(StadiumSide side, Vector2 start, Vector2 dir, Vector2 n, float from, float len, int stairBlock)
        {
            int k = Math.Max(1, (int)MathF.Round((len + s.AisleWidth) / (s.BlockLength + s.AisleWidth)));
            float block = (len - (k - 1) * s.AisleWidth) / k, at = from;
            if (stairBlock < 0) stairBlock = k - 1;
            for (int b = 0; b < k; b++)
            {
                bool stair = b == stairBlock && s.Tiers.Length > 1;
                float inner = stair ? s.StairWidth : s.VomitoryRows.Length > 0 ? s.VomitoryWidth : 0f;
                if (inner > 0 && block > inner + 4f)
                {
                    float half = (block - inner) / 2;
                    Add(start + dir * at, n, Seg.Seat, side);
                    Add(start + dir * (at + half), n, stair ? Seg.Stair : Seg.Vomitory, side);
                    Add(start + dir * (at + half + inner), n, Seg.Seat, side);
                }
                else Add(start + dir * at, n, Seg.Seat, side);
                at += block;
                if (b < k - 1)
                {
                    Add(start + dir * at, n, Seg.Aisle, side);
                    at += s.AisleWidth;
                }
            }
        }
        void Side(StadiumSide side, Vector2 start, Vector2 dir, Vector2 n, float len)
        {
            if (Array.IndexOf(s.Gates, side) >= 0 && StadiumGates.HasGate(s, side))
            {
                float half = (len - s.GateWidth) / 2;
                // the stairs beside the gate, one each way
                Blocks(side, start, dir, n, 0, half, stairBlock: -1);
                Add(start + dir * half, n, Seg.Gate, side);
                Blocks(side, start, dir, n, half + s.GateWidth, half, stairBlock: 0);
            }
            else Blocks(side, start, dir, n, 0, len, stairBlock: (int)MathF.Round(len / (s.BlockLength + s.AisleWidth)) / 2);
        }
        void Corner(StadiumSide side, Vector2 c, float a0)
        {
            for (int i = 0; i < CornerSegments; i++)
            {
                float a = Mathf.DegToRad(a0 + 90f * i / CornerSegments);
                var n = new Vector2(MathF.Cos(a), MathF.Sin(a));
                Add(c + n * rc, n, Seg.Corner, side);
            }
        }

        // u east, v south: the normal (cos a, sin a) turns clockwise seen from above as a grows
        Side(StadiumSide.North, new(-hu + rc, -hv), new(1, 0), new(0, -1), 2 * (hu - rc));
        Corner(StadiumSide.North, new(hu - rc, -hv + rc), -90f);
        Side(StadiumSide.East, new(hu, -hv + rc), new(0, 1), new(1, 0), 2 * (hv - rc));
        Corner(StadiumSide.East, new(hu - rc, hv - rc), 0f);
        Side(StadiumSide.South, new(hu - rc, hv), new(-1, 0), new(0, 1), 2 * (hu - rc));
        Corner(StadiumSide.South, new(-hu + rc, hv - rc), 90f);
        Side(StadiumSide.West, new(-hu, hv - rc), new(0, -1), new(-1, 0), 2 * (hv - rc));
        Corner(StadiumSide.West, new(-hu + rc, -hv + rc), 180f);
        return list;
    }

    // ---- the sweep ----------------------------------------------------------------------------

    /// <summary>Sweeps one stadium into <paramref name="g"/>; returns the seats it counted.</summary>
    /// <param name="outside">The ground's height over the pitch at a point of the frame, or null for flat ground.</param>
    /// <param name="plan">How the bowl meets the ground (the leaves'), or null: the floor on the ground, no forecourt.</param>
    private static int Sweep(StadiumSpec s, Geo g, Func<Vector2, float, Vector3> at, Func<Vector2, float>? outside = null, StadiumGround? plan = null)
    {
        var st = Stations(s);
        var c = new Palette(s);
        float capacity = 0;
        if (s.Kind == VenueKind.OpenAir)
        {
            OpenAirFence(s, g, at, st, c, outside);
            return s.ConcertCapacity;
        }
        // the side doors are numbered clockwise from north, a shut one keeping its number
        int doors = 0;
        for (int i = 0; i < st.Count; i++)
        {
            var a = st[i];
            var b = st[(i + 1) % st.Count];
            var q = new SegmentQuads(g, at, a, b);
            // a gate's headroom counts from the ground at its mouth: the street round a stadium
            // often stands above the pitch, and the tunnel runs down under the stand to it
            float gateTop = s.GateHeight;
            var way = a.Kind == Seg.Gate ? plan?.Gates.FirstOrDefault(x => x.Side == (int)a.Side) : null;
            if (a.Kind == Seg.Gate && plan != null)
            {
                gateTop += Math.Max(0f, plan.Levels[(int)a.Side]);
                // a flight down to the concourse passes under the stand: the passage clears its head
                if (way is { Access: StadiumGround.Access.Steps }) gateTop = Math.Max(gateTop, way.Outer + 2.4f);
            }
            else if (a.Kind == Seg.Gate && outside != null)
                gateTop += Math.Max(0f, Math.Max(outside(a.P + a.Out * a.Depth), outside(b.P + b.Out * b.Depth)));
            // the ground under the segment, d out from the seating front, over the pitch
            var mid = (a.P + b.P) / 2;
            var midN = (a.Out + b.Out).Normalized();
            float Ground(float d) => plan != null ? plan.Floor(mid + midN * d) : outside == null ? 0f : Math.Max(0f, outside(mid + midN * d));
            var door = plan == null ? null : DoorOf(plan, a);
            string? label = a.Kind == Seg.Gate ? StadiumGates.Letter(s, a.Side)
                : a.Kind == Seg.Stair ? (++doors).ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
            capacity += Stand(s, q, a.Kind, c, gateTop, Ground, plan, way, door);
            Roof(s, q, a.Kind, c);
            if (plan == null) Facade(s, q, a.Kind, c, gateTop, Ground, label);
            else
            {
                // a side door with a flight takes its own half of the segment, the stair up to the club level the other
                if (door is { Split: true })
                {
                    var (lane, mouth) = (q.Part(0f, 0.5f), q.Part(0.5f, 1f));
                    PlannedFacade(s, lane, c, gateTop, plan, null, null, null);
                    PlannedFacade(s, mouth, c, gateTop, plan, null, door, label);
                    Concourse(lane, c, plan, null);
                    Concourse(mouth, c, plan, door);
                }
                else
                {
                    PlannedFacade(s, q, c, gateTop, plan, way, door, label);
                    Concourse(q, c, plan, null);
                }
                Forecourt(q, c, plan);
            }
            // the concourse's concrete floor, a hair over the ground it follows (the ground is the walk)
            if (g.Mesh && plan == null)
            {
                const int Strips = 6;
                const float Lift = 0.12f;
                float GroundAt(Station st, float d) => outside == null ? 0f : Math.Max(0f, outside(st.P + st.Out * d));
                float far = Math.Min(a.Depth, b.Depth) - 0.1f;
                for (int k = 0; k < Strips; k++)
                {
                    float d0 = far * k / Strips + 0.2f, d1 = far * (k + 1) / Strips;
                    q.Quad(q.Pt(true, d0, GroundAt(a, d0) + Lift), q.Pt(false, d0, GroundAt(b, d0) + Lift),
                        q.Pt(false, d1, GroundAt(b, d1) + Lift), q.Pt(true, d1, GroundAt(a, d1) + Lift), c.Floor, solid: false);
                }
            }
            if (s.Kiosks && a.Kind == Seg.Seat && b.Kind == Seg.Vomitory && (i & 2) == 0) Kiosk(q, c, Ground);
        }
        if (plan != null)
        {
            foreach (var gate in plan.Gates) GateWorks(s, g, at, plan, gate, c);
            // a side door over the concourse: its floor inside at the ground's height and the flight from it
            foreach (var door in plan.Doors)
                if (door.Split && door.Outer > door.Level)
                    Inside(g, at, plan, door.Side, door.From, door.To, door.Access, door.Outer, door.Target, float.NaN, c);
        }
        Pillars(s, g, at, st, c, plan);
        // the pitch's paint, only where the ground is flat under it: graded to the plan, or none (the viewer's)
        if (g.Mesh && (plan != null || outside == null)) StadiumPitch.Markings(s, g, at);
        if (s.Kind == VenueKind.Arena) ArenaLidAndFloor(s, g, at, c);
        return (int)capacity;
    }

    /// <summary>
    /// An arena (#948): the roof closed over the opening (a lid inside the roof's thickness, so where it
    /// overlaps the roof at the corners it hides inside it), its ceiling, and the floor over the pitch,
    /// walked on (concrete over the ice for a concert).
    /// </summary>
    private static void ArenaLidAndFloor(StadiumSpec s, Geo g, Func<Vector2, float, Vector3> at, Palette c)
    {
        float x = s.FrontHalfU + s.RoofInset + s.RoofRing + 0.5f, z = s.FrontHalfV + s.RoofInset + s.RoofRing + 0.5f;
        float lid = s.RoofInner - s.RoofThickness * 0.5f, ceiling = s.RoofInner - s.RoofThickness + 0.02f;
        Vector3 P(float u, float v, float y) => at(new Vector2(u, v), y);
        g.Quad(P(-x, -z, lid), P(x, -z, lid), P(x, z, lid), P(-x, z, lid), c.Roof, solid: true);
        g.Quad(P(-x, z, ceiling), P(x, z, ceiling), P(x, -z, ceiling), P(-x, -z, ceiling), c.RoofUnder, solid: false);
        float fx = s.FrontHalfU, fz = s.FrontHalfV;
        g.Quad(P(-fx, -fz, FloorLift), P(fx, -fz, FloorLift), P(fx, fz, FloorLift), P(-fx, fz, FloorLift), c.ArenaFloor, solid: true);
    }

    /// <summary>How far an arena's floor stands over the pitch level: over the ground's own small rises under it.</summary>
    public const float FloorLift = 0.1f;

    /// <summary>
    /// An open-air ground (#948): no bowl, a 2.2 m fence round the seating front following the ground
    /// as it lies (Gurten and the Sittertobel are on slopes), left open where the row has its gates.
    /// </summary>
    private static void OpenAirFence(StadiumSpec s, Geo g, Func<Vector2, float, Vector3> at, List<Station> st, Palette c, Func<Vector2, float>? outside)
    {
        const float Height = 2.2f;
        float Gr(Vector2 p) => outside?.Invoke(p) ?? 0f;
        for (int i = 0; i < st.Count; i++)
        {
            var a = st[i];
            var b = st[(i + 1) % st.Count];
            if (a.Kind == Seg.Gate || Array.IndexOf(s.OpenSides, a.Side) >= 0) continue;
            float ga = Gr(a.P), gb = Gr(b.P);
            g.Quad(at(a.P, ga - 0.3f), at(b.P, gb - 0.3f), at(b.P, gb + Height), at(a.P, ga + Height), c.Fence, solid: true);
            g.Quad(at(a.P, ga + Height), at(b.P, gb + Height), at(b.P, gb - 0.3f), at(a.P, ga - 0.3f), c.Fence, solid: false);
        }
    }

    /// <summary>
    /// The tiers of one segment, the back wall over them, and what a segment of its kind holds
    /// besides: a gate's tunnel to the pitch, a vomitory climbing into each tier, a stair from the
    /// ground to the club level. The club level is a floor behind the second tier's front wall, at
    /// its walkway's height, out to the facade. Returns the seats it holds.
    /// </summary>
    /// <param name="ground">The ground's height over the pitch, <c>d</c> out from the seating front.</param>
    private static float Stand(StadiumSpec s, SegmentQuads q, Seg kind, Palette c, float gateTop, Func<float, float> ground,
        StadiumGround? plan, StadiumGround.Gate? way, StadiumGround.Door? door)
    {
        bool gate = kind == Seg.Gate, aisle = kind == Seg.Aisle, vom = kind == Seg.Vomitory, stair = kind == Seg.Stair;
        var tread = aisle ? c.Concrete : c.Seat;
        var riser = aisle ? c.ConcreteDark : c.SeatAlt;
        float seats = 0, d = 0, h = 0;
        bool tunnelClosed = !gate;
        float roofedFrom = float.NaN;
        float slabH = float.NaN, slabFrom = 0;
        for (int t = 0; t < s.Tiers.Length; t++)
        {
            var tier = s.Tiers[t];
            int rows = RowsHere(tier, d + tier.Gap, q.A.Depth, q.B.Depth);
            if (rows == 0) break;
            float walkH = h;
            if (tier.Gap > 0)
            {
                if (!gate || h >= gateTop) q.Flat(d, d + tier.Gap, h, c.Concrete, solid: true);
                d += tier.Gap;
            }
            if (t > 0 && float.IsNaN(slabH))
            {
                slabH = walkH;
                slabFrom = d;
            }
            float top = h + tier.Step;
            float wallFrom = t > 0 ? h : plan == null ? -Skirt : plan.Bottom(q.A.P + q.A.Out * d, q.B.P + q.B.Out * d);
            if (gate) wallFrom = Math.Max(wallFrom, gateTop);
            // the walkway a gate from high ground leads to: the next tier's front is open there, under its soffit
            if (gate && t >= 2 && way is { Deck: > 0 } && Math.Abs(h - way.Target) < 0.01f) wallFrom = Math.Max(wallFrom, h + tier.Step - tier.Riser - 0.2f);
            if (wallFrom < top) q.Wall(d, wallFrom, top, t == 0 ? c.Concrete : c.Glazing, solid: true);
            h = top;

            // this tier's vomitory: its floor from the mouth at row k down and out to the floor
            // under the tier (the ground, or the club level), the rows over it left out
            int k = vom && t < s.VomitoryRows.Length && s.VomitoryRows[t] >= 0 && s.VomitoryRows[t] < rows ? s.VomitoryRows[t] : -1;
            float kd = d + k * tier.RowDepth, kh = h + k * tier.Riser;
            float under = t == 0 ? ground(d + rows * tier.RowDepth) : slabH;
            // a vomitory too steep to climb inside the facade is not dug: the tier is reached from its walkway
            // on a planned floor, the floor where the vomitory lands
            if (k >= 0 && t == 0 && plan != null) under = ground(kd + Math.Max(0f, kh - under) / VomitorySlope);
            if (k >= 0 && kd + Math.Max(0f, kh - under) / VomitorySlope > Math.Min(q.A.Depth, q.B.Depth) - 0.5f) k = -1;
            float backD = k >= 0 ? kd + Math.Max(0f, kh - under) / VomitorySlope : 0f;
            float Floor(float x) => x <= kd ? kh : x >= backD ? under : kh + (under - kh) * (x - kd) / Math.Max(1e-3f, backD - kd);
            float tierD = d, tierH = h;
            float RampAt(float x) => tierH + (x - tierD) / (rows * tier.RowDepth) * (rows - 1) * tier.Riser;
            float soffit = tier.Riser + 0.2f;

            // the rows, in runs between holes: each run walked as one ramp, with a soffit under it
            float runD = float.NaN, runH = 0, lastD = 0, lastH = 0;
            void CloseRun()
            {
                if (float.IsNaN(runD)) return;
                q.Ramp(runD, runH, lastD, lastH);
                q.Quad(q.Pt(true, runD, runH - soffit), q.Pt(false, runD, runH - soffit),
                    q.Pt(false, lastD, lastH - soffit), q.Pt(true, lastD, lastH - soffit), c.ConcreteDark, solid: false);
                runD = float.NaN;
            }
            bool holed = false;
            for (int r = 0; r < rows; r++)
            {
                float hr = h + r * tier.Riser, d0 = d + r * tier.RowDepth, d1 = d0 + tier.RowDepth;
                if (gate && hr < gateTop + GateClearance) continue;
                if (k >= 0 && r >= k && hr < Floor(d0) + s.Headroom)
                {
                    CloseRun();
                    holed = true;
                    continue;
                }
                if (!tunnelClosed)
                {
                    // the gate's tunnel: its ceiling from the pitch to the first row left standing, a
                    // lintel over its mouth, and that row's front down to the ceiling
                    q.Flat(0, d0, gateTop, c.ConcreteDark, solid: true);
                    // (planned: as high as a parapet)
                    q.Wall(0, gateTop, gateTop + (plan == null ? GateClearance : 0.9f), c.Concrete, solid: true);
                    roofedFrom = d0;
                    // (at a tier's first row its own front wall already rises from the ceiling: no second, coplanar one)
                    if (r > 0) q.Wall(d0, gateTop, hr, c.Concrete, solid: true);
                    tunnelClosed = true;
                }
                if (holed)
                {
                    // the vomitory's lintel: the first row past the hole, down to its soffit
                    q.Wall(d0, hr - soffit, hr, c.Concrete, solid: true);
                    holed = false;
                }
                if (float.IsNaN(runD))
                {
                    runD = d0;
                    runH = hr;
                }
                lastD = d1;
                lastH = hr;
                q.Flat(d0, d1, hr, (r & 1) == 0 ? tread : tread.Darkened(0.04f), solid: false);
                if (r < rows - 1) q.Wall(d1, hr, hr + tier.Riser, riser, solid: false);
                if (!aisle) seats += q.LengthAt(d0 + tier.RowDepth / 2) / s.SeatWidth;
            }
            CloseRun();

            if (k >= 0)
            {
                // the vomitory's floor, and its two side walls up to the stand
                q.Quad(q.Pt(true, kd, kh), q.Pt(false, kd, kh), q.Pt(false, backD, under), q.Pt(true, backD, under), c.Concrete, solid: true);
                foreach (bool atA in Sides)
                    q.Quad(q.Pt(atA, kd, kh), q.Pt(atA, backD, under), q.Pt(atA, backD, RampAt(backD)), q.Pt(atA, kd, RampAt(kd)), c.ConcreteDark, solid: true);
            }
            d += rows * tier.RowDepth;
            h += (rows - 1) * tier.Riser;
        }
        if (plan != null && !float.IsNaN(roofedFrom)) TunnelSides(s, q, c, roofedFrom, gateTop, ground);

        // the back of the top row, up to the roof's underside
        float roofA = RoofTop(s, d, q.A.Depth) - s.RoofThickness, roofB = RoofTop(s, d, q.B.Depth) - s.RoofThickness;
        // (a planned flight passes over a low stand's back: its wall starts over the passage)
        float backFrom = gate && plan != null ? Math.Max(h, gateTop) : h;
        q.Quad(q.Pt(true, d, backFrom), q.Pt(false, d, backFrom), q.Pt(false, d, roofB), q.Pt(true, d, roofA), c.Concrete, solid: true);

        if (!float.IsNaN(slabH))
        {
            // the club level, out to the facade; a stair's segment has its flight instead of the outer part
            float endA = q.A.Depth - 0.3f, endB = q.B.Depth - 0.3f;
            // a gate with a flight inside keeps the club level behind it (#3144); a deck passes high over it
            float Behind(float outer, float target) => Math.Max(slabFrom, q.A.Depth - StadiumGround.InsideFlat - Math.Abs(outer - target) / StadiumGround.FlightSlope);
            if (way is { Access: StadiumGround.Access.Upper or StadiumGround.Access.Steps } && float.IsNaN(way.Deck))
                endA = endB = Behind(way.Outer, way.Target);
            float stairFoot = Math.Min(q.A.Depth, q.B.Depth) - 1.2f;
            // a stair needs its run between the club level's edge and the facade: on a shallow side (#948,
            // kybunpark) its top step landed on the walkway; there the club level goes on to the facade
            if (stair && stairFoot - Math.Max(0f, slabH - ground(stairFoot)) / StairSlope < slabFrom + 1f) stair = false;
            void Club(SegmentQuads on, bool flight, float endA, float endB)
            {
                if (flight)
                {
                    float foot = stairFoot, footH = ground(foot);
                    float land = foot - Math.Max(0f, slabH - footH) / StairSlope;
                    int steps = Math.Max(1, (int)MathF.Ceiling((slabH - footH) / StairRise));
                    float run = (foot - land) / steps, rise = (slabH - footH) / steps;
                    for (int i = 0; i < steps; i++)
                    {
                        // from the landing outwards and down: step i's tread, and the riser below its outer edge
                        float x0 = land + i * run, y = slabH - i * rise;
                        on.Flat(x0, x0 + run, y, (i & 1) == 0 ? c.Concrete : c.ConcreteDark, solid: false);
                        on.Wall(x0 + run, y - rise, y, c.ConcreteDark, solid: false);
                    }
                    on.Ramp(land, slabH, foot, footH);
                    endA = endB = land;
                }
                on.Quad(on.Pt(true, slabFrom, slabH), on.Pt(false, slabFrom, slabH), on.Pt(false, endB, slabH), on.Pt(true, endA, slabH), c.Floor, solid: true);
                on.Quad(on.Pt(true, slabFrom, slabH - 0.4f), on.Pt(false, slabFrom, slabH - 0.4f),
                    on.Pt(false, endB, slabH - 0.4f), on.Pt(true, endA, slabH - 0.4f), c.ConcreteDark, solid: false);
            }
            if (door is { Split: true })
            {
                // the door's half has no stair: the club level runs to the facade, or to where the door's flight meets it
                float end = door.Outer > door.Level ? Behind(door.Outer, door.Target) : q.A.Depth - 0.3f;
                Club(q.Part(0f, 0.5f), stair, endA, endB);
                Club(q.Part(0.5f, 1f), false, end, end);
            }
            else Club(q, stair, endA, endB);
        }
        return seats;
    }

    private static readonly bool[] Sides = { true, false };

    /// <summary>The headroom under the next stand from which a gate's tunnel is open to the concourse.</summary>
    private const float SideHeadroom = 2.4f;

    /// <summary>
    /// A planned gate tunnel's sides (#3144), from the pitch to the first row left standing over it: a wall from the floor
    /// while the next stand is too low to walk under, then only from its soffit up, so people walk from the gate into the
    /// concourse; and a parapet where the tunnel's top stands over the next rows.
    /// </summary>
    private static void TunnelSides(StadiumSpec s, SegmentQuads q, Palette c, float to, float gateTop, Func<float, float> ground)
    {
        var tier = s.Tiers[0];
        int rows = RowsHere(tier, tier.Gap, q.A.Depth, q.B.Depth);
        // the next stand's nosings d out: the first tier's ramp, the walkway and the next tiers above its height
        float Row(float d)
        {
            float at = 0, h = 0;
            foreach (var t in s.Tiers)
            {
                int n = RowsHere(t, at + t.Gap, q.A.Depth, q.B.Depth);
                if (n == 0) break;
                at += t.Gap;
                if (d < at) return h;
                h += t.Step;
                float end = at + n * t.RowDepth;
                if (d < end) return h + (d - at) / (end - at) * (n - 1) * t.Riser;
                h += (n - 1) * t.Riser;
                at = end;
            }
            return h;
        }
        float Soffit(float d) => d < tier.Gap || rows == 0 ? float.NegativeInfinity : Row(d) - (tier.Riser + 0.2f);
        bool open = false;
        int steps = Math.Max(1, (int)MathF.Ceiling(to));
        for (int i = 0; i < steps; i++)
        {
            float d0 = to * i / steps, d1 = to * (i + 1) / steps;
            open |= Soffit(d0) - ground(d0) >= SideHeadroom;
            float top = gateTop + (Row(d0) < gateTop ? 0.9f : 0f);
            float y0 = open ? Soffit(d0) : ground(d0) - 0.05f, y1 = open ? Soffit(d1) : ground(d1) - 0.05f;
            if (y0 >= top && y1 >= top) continue;
            foreach (bool atA in Sides)
                q.Quad(q.Pt(atA, d0, Math.Min(y0, top)), q.Pt(atA, d1, Math.Min(y1, top)), q.Pt(atA, d1, top), q.Pt(atA, d0, top), c.ConcreteDark, solid: true);
        }
    }

    /// <summary>
    /// The concourse's floor over one segment of a planned bowl (#3144), solid, its strips sharing their edges with each
    /// other and the next segment's; behind a side door under it, down to the ground there, walled off on both sides.
    /// </summary>
    private static void Concourse(SegmentQuads q, Palette c, StadiumGround plan, StadiumGround.Door? door)
    {
        var (a, b) = (q.A, q.B);
        bool down = door != null && door.Outer < door.Level;
        float Height(Station x, float d) => down ? plan.DoorFloor(door!, d) : plan.Floor(x.P + x.Out * d);
        float[] da = plan.FloorSteps(a.Out), db = plan.FloorSteps(b.Out);
        if (down)
        {
            float inner = a.Depth - StadiumGround.InsideFlat, start = inner - (door!.Level - door.Outer) / StadiumGround.FlightSlope;
            da = db = da.Append(start).Append(inner).Order().ToArray();
        }
        Vector3 On(Station x, bool atA, float d) => q.Pt(atA, d, Height(x, d));
        for (int k = 0; k + 1 < da.Length; k++)
        {
            q.Quad(On(a, true, da[k]), On(b, false, db[k]), On(b, false, db[k + 1]), On(a, true, da[k + 1]), c.Floor, solid: true);
            if (!down) continue;
            foreach (bool atA in Sides)
            {
                var x = atA ? a : b;
                float d0 = da[k], d1 = da[k + 1], y0 = Height(x, d0), y1 = Height(x, d1), top = door!.Level + 0.9f;
                if (Math.Min(y0, y1) < door.Level - 0.01f)
                    q.Quad(q.Pt(atA, d0, y0), q.Pt(atA, d1, y1), q.Pt(atA, d1, top), q.Pt(atA, d0, top), c.ConcreteDark, solid: true);
            }
        }
    }

    /// <summary>The facade over one segment of a planned bowl (#3144): down into the ground, a gate's or a side door's opening where its access puts it.</summary>
    private static void PlannedFacade(StadiumSpec s, SegmentQuads q, Palette c, float gateTop, StadiumGround plan, StadiumGround.Gate? way,
        StadiumGround.Door? door, string? label)
    {
        var (a, b) = (q.A, q.B);
        Vector2 fa = a.P + a.Out * a.Depth, fb = b.P + b.Out * b.Depth;
        float bottom = plan.Bottom(fa, fb), level = plan.LevelAt((fa + fb) / 2);
        // the opening's sill and the facade's foot over it; no sill where it stays shut
        float sill = float.NaN, plinth = s.GateHeight + Math.Max(0f, level);
        if (way is { Access: not StadiumGround.Access.Closed })
        {
            bool high = way.Access is StadiumGround.Access.Upper or StadiumGround.Access.Steps;
            sill = high ? way.Outer : way.Level;
            plinth = high ? way.Outer + 3.6f : gateTop;
        }
        else if (door is { Access: not StadiumGround.Access.Closed })
        {
            sill = door.Split ? door.Outer : door.Level;
            plinth = door.Split ? door.Outer + 3.6f : door.Level + 3f;
        }
        void Band(float y0, float y1, Color col) => q.Quad(q.Pt(true, a.Depth, y0), q.Pt(false, b.Depth, y0), q.Pt(false, b.Depth, y1), q.Pt(true, a.Depth, y1), col, solid: true);
        if (float.IsNaN(sill)) Band(bottom, plinth, c.Plinth);
        else
        {
            if (sill > bottom) Band(bottom, sill, c.Plinth);
            Band(plinth - 0.6f, plinth, c.Steel);
            if (label != null) Portal(s, q, c, sill, plinth - 0.6f, label, way != null);
        }
        if (plinth < s.RoofOuter) Band(plinth, s.RoofOuter, c.Facade);
    }

    /// <summary>
    /// The portal round an opening that fills this segment (#3144): jambs and a header proud of the facade with the
    /// gate's letter and the venue's name, a lit strip under it; a side door's a thin frame and its number. Drawn only:
    /// nothing of it stands in the opening or far enough out to be walked into.
    /// </summary>
    private static void Portal(StadiumSpec s, SegmentQuads q, Palette c, float sill, float clear, string label, bool gate)
    {
        var g = q.Geo;
        if (!g.Mesh) return;
        var (a, b) = (q.A, q.B);
        float width = (a.P + a.Out * a.Depth).DistanceTo(b.P + b.Out * b.Depth);
        Vector3 P(float x, float y, float d) => q.Pt(true, a.Depth + d, y).Lerp(q.Pt(false, b.Depth + d, y), x / width);
        foreach (var p in StadiumGates.Parts(width, sill, clear, s.RoofOuter - 0.05f, gate))
        {
            if (p.Kind == PortalKind.Strip)
            {
                g.Lit.Quad(P(p.X0, p.Y0, p.Out), P(p.X1, p.Y0, p.Out), P(p.X1, p.Y1, p.Out), P(p.X0, p.Y1, p.Out), c.Lamp, solid: false);
                continue;
            }
            // (no back: it is against the wall; a jamb's top is under the header)
            g.Quad(P(p.X0, p.Y0, p.Out), P(p.X1, p.Y0, p.Out), P(p.X1, p.Y1, p.Out), P(p.X0, p.Y1, p.Out), c.Portal, solid: false);
            foreach (float x in (float[])[p.X0, p.X1])
                g.Quad(P(x, p.Y0, 0), P(x, p.Y0, p.Out), P(x, p.Y1, p.Out), P(x, p.Y1, 0), c.Portal, solid: false);
            if (p.Kind != PortalKind.Header) continue;
            foreach (float y in (float[])[p.Y0, p.Y1])
                g.Quad(P(p.X0, y, 0), P(p.X1, y, 0), P(p.X1, y, p.Out), P(p.X0, y, p.Out), c.Portal, solid: false);

            // the lettering, over the strip; right of someone looking at it is from B to A
            float foot = p.Y0 + (gate ? StadiumGates.StripHeight + 0.02f : 0f), high = p.Y1 - foot;
            if (high < 0.25f) continue;
            var face = P(width / 2, foot + high / 2, p.Out + StadiumGates.TextLift);
            var up = (P(width / 2, foot + high / 2 + 1f, p.Out) - P(width / 2, foot + high / 2, p.Out)).Normalized();
            var outward = (P(width / 2, foot, p.Out + 1f) - P(width / 2, foot, p.Out)).Normalized();
            var at = new Transform3D(new Basis(up.Cross(outward).Normalized(), up, outward), face);
            float wide = p.X1 - p.X0;
            if (!gate)
            {
                g.Signs.Add(new GateSign(at, label, wide - 0.2f, high * 0.85f, c.Ink));
                continue;
            }
            const float Edge = 0.25f, LetterRoom = 0.8f;
            g.Signs.Add(new GateSign(at.TranslatedLocal(new Vector3(-wide / 2 + Edge + LetterRoom / 2, 0, 0)), label, LetterRoom, high * 0.95f, c.Ink));
            float room = wide - 2 * Edge - LetterRoom - 0.25f;
            g.Signs.Add(new GateSign(at.TranslatedLocal(new Vector3(wide / 2 - Edge - room / 2, 0, 0)), StadiumGates.Name(s.Name), room,
                high * 0.72f, c.Ink));
        }
    }

    /// <summary>The forecourt outside one segment's facade: a solid paved strip onto the ground, with a short skirt.</summary>
    private static void Forecourt(SegmentQuads q, Palette c, StadiumGround plan)
    {
        var (a, b) = (q.A, q.B);
        Vector2 fa = a.P + a.Out * a.Depth, fb = b.P + b.Out * b.Depth;
        // (closely: the strip is straight between its stations, the ground under it graded to the plan's finer ring)
        int n = Math.Max(1, (int)MathF.Ceiling(fa.DistanceTo(fb)));
        (Vector3 In, Vector3 Out, Vector3 Down) Edge(int i)
        {
            float t = (float)i / n;
            Vector2 p = fa.Lerp(fb, t), nn = a.Out.Lerp(b.Out, t).Normalized();
            float w = plan.Width(p), y = plan.Apron(p, 1);
            // (the skirt reaches the ground where that is cut beside a building)
            return (q.At(p, plan.Apron(p, 0)), q.At(p + nn * w, y), q.At(p + nn * w, Math.Min(y - 0.6f, plan.Bottom(p + nn * w, p + nn * w))));
        }
        var last = Edge(0);
        for (int i = 1; i <= n; i++)
        {
            var next = Edge(i);
            q.Quad(last.In, next.In, next.Out, last.Out, c.Paving, solid: true);
            q.Quad(last.Down, next.Down, next.Out, last.Out, c.Paving, solid: true);
            last = next;
        }
    }

    /// <summary>
    /// A planned gate's structures (#3144): a raised one's landing over the gate's width, its stair and ramp along the
    /// facade, masonry down into the ground, railed; a high one's floor inside the facade and the flight from it.
    /// </summary>
    private static void GateWorks(StadiumSpec s, Geo g, Func<Vector2, float, Vector3> at, StadiumGround plan, StadiumGround.Gate gate, Palette c)
    {
        if (gate.Access is StadiumGround.Access.Closed or StadiumGround.Access.Level) return;
        int side = gate.Side;
        float depth = s.Depth((StadiumSide)side), half = s.GateWidth / 2;
        Vector2 Uv(float x, float d) => plan.ByGate(side, x, d);
        Vector3 P(float x, float d, float y) => at(Uv(x, d), y);
        // an upright panel from (x0, d0) to (x1, d1), its foot and head at each end
        void Panel(float x0, float d0, float lo0, float hi0, float x1, float d1, float lo1, float hi1, Color col, bool solid) =>
            g.Quad(P(x0, d0, lo0), P(x1, d1, lo1), P(x1, d1, hi1), P(x0, d0, hi0), col, solid);
        void Top(float x0, float d0, float y0, float x1, float d1, float y1, Color col, bool solid) =>
            g.Quad(P(x0, d0, y0), P(x1, d0, y1), P(x1, d1, y1), P(x0, d1, y0), col, solid);

        if (gate.Access != StadiumGround.Access.Raised)
        {
            Inside(g, at, plan, side, -half, half, gate.Access, gate.Outer, gate.Target, gate.Deck, c);
            return;
        }
        float level = gate.Level, from = plan.BandFrom(side), edge = from + gate.Band, width = gate.RunWidth;
        float bottom = plan.Bottom(Uv(-half, edge), Uv(half, edge));
        void Railed(float x0, float d0, float x1, float d1) =>
            Parapet(g, P(x0, d0, level), P(x1, d1, level), P(x0, d0, level + Rail), P(x1, d1, level + Rail), c.Metal);
        Top(-half, depth, level, half, edge, level, c.Masonry, solid: true);
        Panel(-half, edge, bottom, level, half, edge, bottom, level, c.Masonry, solid: true);
        Railed(-half, edge, half, edge);
        foreach (int sign in (int[])[-1, 1])
        {
            float x = sign * half, foot = plan.Bottom(Uv(x, depth), Uv(x, edge));
            Panel(x, depth, foot, level, x, edge, foot, level, c.Masonry, solid: true);
            Railed(x, depth, x, from);
            if (!gate.Runs.Any(r => r.Sign == sign)) Railed(x, from, x, from + width);
            if (gate.Band > width + 0.05f) Railed(x, from + width, x, edge);
        }
        foreach (var run in gate.Runs)
            for (int i = 0; i + 1 < run.Profile.Length; i++)
            {
                float x0 = run.Sign * run.Profile[i].X, y0 = run.Profile[i].Y, x1 = run.Sign * run.Profile[i + 1].X, y1 = run.Profile[i + 1].Y;
                float foot = Math.Min(plan.Bottom(Uv(x0, from), Uv(x1, from)), plan.Bottom(Uv(x0, from + width), Uv(x1, from + width)));
                Flight(g, (t, w, y) => P(t, w, y), x0, y0, x1, y1, from, from + width, foot, run.Stair && y0 - y1 > 0.01f, float.NegativeInfinity, c);
            }
    }

    /// <summary>A parapet's height.</summary>
    private const float Rail = 1f;

    /// <summary>
    /// A parapet between the feet <paramref name="a"/>, <paramref name="b"/> and the tops over them: solid as a whole,
    /// drawn as an open metal railing (posts, a top rail, a mid rail) so what is behind it reads.
    /// </summary>
    private static void Parapet(Geo g, Vector3 a, Vector3 b, Vector3 topA, Vector3 topB, Color metal)
    {
        g.Solid(a, b, topB, topA);
        float length = a.DistanceTo(b);
        if (!g.Mesh || length < 0.05f) return;
        var along = (b - a).Normalized();
        int posts = Math.Max(1, (int)MathF.Ceiling(length / 1.6f));
        for (int i = 0; i <= posts; i++)
        {
            float t = (float)i / posts;
            g.Beam(a.Lerp(b, t), topA.Lerp(topB, t), along, 0.07f, 0.07f, metal, solid: false);
        }
        g.Beam(topA, topB, Vector3.Up, 0.08f, 0.08f, metal, solid: false);
        g.Beam(a.Lerp(topA, 0.5f), b.Lerp(topB, 0.5f), Vector3.Up, 0.045f, 0.045f, metal, solid: false);
    }

    /// <summary>
    /// Behind a high opening <paramref name="x0"/>-<paramref name="x1"/> along a side: the floor inside at the ground's
    /// height, the flight from it to <paramref name="target"/>, and out to a walkway under the next tier (<paramref
    /// name="deck"/> its edge, NaN without) the deck there.
    /// </summary>
    private static void Inside(Geo g, Func<Vector2, float, Vector3> at, StadiumGround plan, int side, float x0, float x1,
        StadiumGround.Access access, float outer, float target, float deck, Palette c)
    {
        float depth = plan.Of.Depths[side], inner = depth - StadiumGround.InsideFlat, end = inner - Math.Abs(outer - target) / StadiumGround.FlightSlope;
        Vector2 Uv(float x, float d) => plan.ByGate(side, x, d);
        Vector3 P(float x, float d, float y) => at(Uv(x, d), y);
        float mid = (x0 + x1) / 2, floor = plan.Floor(Uv(mid, inner)), low = Math.Min(outer, target);
        // high over the concourse it is a deck, open under; else closed down to the floor
        float foot = low - floor > SideHeadroom + 0.1f ? low - 0.4f : Math.Min(floor, plan.Floor(Uv(mid, end))) - 0.1f;
        float upTo = access == StadiumGround.Access.Upper ? target : float.NegativeInfinity, head = Math.Max(outer, upTo) + Rail;
        g.Quad(P(x0, inner, outer), P(x1, inner, outer), P(x1, depth, outer), P(x0, depth, outer), c.Floor, solid: true);
        foreach (float x in (float[])[x0, x1])
        {
            // the wall up to the parapet's foot drawn, the parapet a railing; solid over both as one face
            float sill = Math.Max(foot, head - Rail);
            g.Solid(P(x, inner, foot), P(x, depth, foot), P(x, depth, head), P(x, inner, head));
            g.Quad(P(x, inner, foot), P(x, depth, foot), P(x, depth, sill), P(x, inner, sill), c.ConcreteDark, solid: false);
            if (g.Mesh) Parapet(new Geo(g, collision: false), P(x, inner, sill), P(x, depth, sill), P(x, inner, head), P(x, depth, head), c.Metal);
        }
        Flight(g, (t, w, y) => P(w, t, y), inner, outer, end, target, x0, x1, foot, Math.Abs(outer - target) > 0.01f, upTo, c);
        if (float.IsNaN(deck) || end - deck < 0.05f) return;
        g.Quad(P(x0, deck, target), P(x1, deck, target), P(x1, end, target), P(x0, end, target), c.Floor, solid: true);
        g.Quad(P(x0, deck, target - 0.4f), P(x1, deck, target - 0.4f), P(x1, end, target - 0.4f), P(x0, end, target - 0.4f), c.ConcreteDark, solid: false);
        foreach (float x in (float[])[x0, x1])
        {
            g.Solid(P(x, deck, target - 0.4f), P(x, end, target - 0.4f), P(x, end, target + Rail), P(x, deck, target + Rail));
            g.Quad(P(x, deck, target - 0.4f), P(x, end, target - 0.4f), P(x, end, target), P(x, deck, target), c.ConcreteDark, solid: false);
            if (g.Mesh) Parapet(new Geo(g, collision: false), P(x, deck, target), P(x, end, target), P(x, deck, target + Rail), P(x, end, target + Rail), c.Metal);
        }
    }

    /// <summary>
    /// A flight, a ramp or a level run from a to b, between the two edges w0 and w1, placed by <paramref name="q"/> (along,
    /// across, height), closed and railed at both, the parapets as high as <paramref name="upTo"/> at least; stairs drawn
    /// step by step, walked as one ramp.
    /// </summary>
    private static void Flight(Geo g, Func<float, float, float, Vector3> q, float a, float ya, float b, float yb, float w0, float w1,
        float foot, bool stairs, float upTo, Palette c)
    {
        if (stairs)
        {
            int steps = Math.Max(1, (int)MathF.Ceiling(Math.Abs(ya - yb) / StairRise));
            float run = (b - a) / steps, rise = (yb - ya) / steps;
            for (int i = 0; i < steps; i++)
            {
                // the tread at the higher end of its step, the riser at its lower
                float x0 = a + i * run, x1 = x0 + run, high = ya + (rise < 0 ? i : i + 1) * rise, next = rise < 0 ? x1 : x0;
                // its nosing light, the flight's first and last step yellow: side by side with the tread, not over it
                bool end = i == 0 || i == steps - 1;
                float nose = next - MathF.CopySign(Math.Min(end ? 0.16f : 0.08f, Math.Abs(run) / 2), next == x1 ? run : -run);
                float back = next == x1 ? x0 : x1;
                g.Quad(q(back, w0, high), q(nose, w0, high), q(nose, w1, high), q(back, w1, high), c.Masonry, solid: false);
                g.Quad(q(nose, w0, high), q(next, w0, high), q(next, w1, high), q(nose, w1, high), end ? c.Yellow : c.Nosing, solid: false);
                g.Quad(q(next, w0, high - Math.Abs(rise)), q(next, w1, high - Math.Abs(rise)), q(next, w1, high), q(next, w0, high), c.MasonryDark, solid: false);
            }
        }
        else
        {
            // a ramp with a light edge along both sides
            float e0 = w0 + MathF.CopySign(0.12f, w1 - w0), e1 = w1 - MathF.CopySign(0.12f, w1 - w0);
            foreach (var (from, to, col) in (ReadOnlySpan<(float, float, Color)>)[(w0, e0, c.Nosing), (e0, e1, c.Masonry), (e1, w1, c.Nosing)])
                g.Quad(q(a, from, ya), q(b, from, yb), q(b, to, yb), q(a, to, ya), col, solid: false);
        }
        g.Solid(q(a, w0, ya), q(b, w0, yb), q(b, w1, yb), q(a, w1, ya));
        foreach (float w in (float[])[w0, w1])
        {
            g.Quad(q(a, w, foot), q(b, w, foot), q(b, w, yb), q(a, w, ya), c.Masonry, solid: true);
            // the parapet, as high as the club level beside it where the flight climbs to it: a wall up to there, railed
            float ha = Math.Max(ya, upTo), hb = Math.Max(yb, upTo);
            g.Solid(q(a, w, ya), q(b, w, yb), q(b, w, hb + Rail), q(a, w, ha + Rail));
            if (ha > ya || hb > yb) g.Quad(q(a, w, ya), q(b, w, yb), q(b, w, hb), q(a, w, ha), c.ConcreteDark, solid: false);
            if (g.Mesh) Parapet(new Geo(g, collision: false), q(a, w, ha), q(b, w, hb), q(a, w, ha + Rail), q(b, w, hb + Rail), c.Metal);
        }
    }

    /// <summary>A kiosk against the facade inside, in the ground concourse: a white box, a garnet band, a dark hatch facing in.</summary>
    private static void Kiosk(SegmentQuads q, Palette c, Func<float, float> ground)
    {
        float depth = Math.Min(q.A.Depth, q.B.Depth);
        float back = depth - 0.3f, front = depth - 2.6f, y0 = ground(front) - 0.2f, y1 = ground(front) + 3f;
        // a point along the segment (0 at A, 1 at B), d out, at height y
        Vector3 P(float along, float d, float y) => q.Pt(true, d, y).Lerp(q.Pt(false, d, y), along);
        const float A0 = 0.1f, A1 = 0.9f;
        q.Quad(P(A0, front, y0), P(A1, front, y0), P(A1, front, y1), P(A0, front, y1), c.Kiosk, solid: true);
        q.Quad(P(A0, back, y0), P(A0, front, y0), P(A0, front, y1), P(A0, back, y1), c.Kiosk, solid: true);
        q.Quad(P(A1, front, y0), P(A1, back, y0), P(A1, back, y1), P(A1, front, y1), c.Kiosk, solid: true);
        q.Quad(P(A0, back, y1), P(A0, front, y1), P(A1, front, y1), P(A1, back, y1), c.Kiosk, solid: true);
        // the band and the hatch, a hair in front of the face
        float f = front - 0.03f;
        q.Quad(P(A0, f, y1 - 0.7f), P(A1, f, y1 - 0.7f), P(A1, f, y1), P(A0, f, y1), c.Seat, solid: false);
        q.Quad(P(A0 + 0.1f, f, y0 + 1.2f), P(A1 - 0.1f, f, y0 + 1.2f), P(A1 - 0.1f, f, y1 - 0.9f), P(A0 + 0.1f, f, y1 - 0.9f), c.Glazing, solid: false);
    }

    /// <summary>Room kept behind a segment's top row, for its back wall and the concourse.</summary>
    private const float BackRoom = 1.5f;

    /// <summary>
    /// How many of a tier's rows a segment holds, its first row <paramref name="d"/> out: the ends of an
    /// arena are shallower than its sides, and their tiers stop where the facade comes (#948). Under
    /// two, the tier is not built there. <see cref="Stand"/>, <see cref="SeatAt"/> and <see cref="Seats"/> agree.
    /// </summary>
    private static int RowsHere(StadiumTier tier, float d, float depthA, float depthB)
    {
        int rows = Math.Clamp((int)((Math.Min(depthA, depthB) - BackRoom - d) / tier.RowDepth), 0, tier.Rows);
        return rows < 2 ? 0 : rows;
    }

    /// <summary>The roof's top at <paramref name="d"/> out from the seating front, where the facade is <paramref name="depth"/> out.</summary>
    private static float RoofTop(StadiumSpec s, float d, float depth) =>
        s.RoofInner + (s.RoofOuter - s.RoofInner) * Math.Clamp((d - s.RoofInset) / Math.Max(1f, depth - s.RoofInset), 0f, 1f);

    /// <summary>The roof over one segment: the translucent ring, the sheet, its underside, the inner fascia, panels.</summary>
    private static void Roof(StadiumSpec s, SegmentQuads q, Seg kind, Palette c)
    {
        float din = s.RoofInset, ring = din + s.RoofRing, th = s.RoofThickness;
        var (A, B) = (q.A, q.B);
        Vector3 Top(bool a, float d) => q.Pt(a, d, RoofTop(s, d, a ? A.Depth : B.Depth));
        Vector3 Under(bool a, float d) => q.Pt(a, d, RoofTop(s, d, a ? A.Depth : B.Depth) - th);
        Vector3 Edge(bool a) => Top(a, a ? A.Depth : B.Depth);
        Vector3 EdgeUnder(bool a) => Under(a, a ? A.Depth : B.Depth);

        if (s.RoofRing > 0)
        {
            q.Quad(Top(true, din), Top(false, din), Top(false, ring), Top(true, ring), c.RoofRing, solid: true);
            q.Quad(Under(true, din), Under(false, din), Under(false, ring), Under(true, ring), c.RoofRingUnder, solid: false);
        }
        q.Quad(Top(true, ring), Top(false, ring), Edge(false), Edge(true), c.Roof, solid: true);
        q.Quad(Under(true, ring), Under(false, ring), EdgeUnder(false), EdgeUnder(true), c.RoofUnder, solid: false);
        q.Quad(Under(true, din), Under(false, din), Top(false, din), Top(true, din), c.Steel, solid: true);

        if (s.Solar && kind != Seg.Corner)
        {
            const float Lift = 0.08f;
            float p0 = ring + 2f;
            Vector3 Panel(bool a, float d) => Top(a, d) + Vector3.Up * Lift;
            float endA = A.Depth - 3f, endB = B.Depth - 3f;
            if (endA > p0 && endB > p0)
                q.Quad(Panel(true, p0), Panel(false, p0), q.Pt(false, endB, RoofTop(s, endB, B.Depth) + Lift),
                    q.Pt(true, endA, RoofTop(s, endA, A.Depth) + Lift), c.Solar, solid: false);
        }
    }

    /// <summary>The facade over one segment, from below ground to the roof's edge; a gate's passage left open.</summary>
    private static void Facade(StadiumSpec s, SegmentQuads q, Seg kind, Palette c, float gateTop, Func<float, float> ground,
        string? label)
    {
        float da = q.A.Depth, db = q.B.Depth;
        // a gate's passage, or the door at a stair's foot, 3 m over the ground there
        bool open = kind is Seg.Gate or Seg.Stair;
        float plinth = kind == Seg.Gate ? gateTop : kind == Seg.Stair ? ground(Math.Min(da, db)) + 3f : s.GateHeight;
        if (!open)
            q.Quad(q.Pt(true, da, -Skirt), q.Pt(false, db, -Skirt), q.Pt(false, db, plinth), q.Pt(true, da, plinth), c.Plinth, solid: true);
        else
        {
            // the lintel over the passage
            q.Quad(q.Pt(true, da, plinth - 0.6f), q.Pt(false, db, plinth - 0.6f), q.Pt(false, db, plinth), q.Pt(true, da, plinth), c.Steel, solid: true);
            if (label != null) Portal(s, q, c, ground(Math.Min(da, db)), plinth - 0.6f, label, kind == Seg.Gate);
        }
        q.Quad(q.Pt(true, da, plinth), q.Pt(false, db, plinth), q.Pt(false, db, s.RoofOuter), q.Pt(true, da, s.RoofOuter), c.Facade, solid: true);
    }

    /// <summary>
    /// The pillars, evenly spaced round the facade, each rising through the roof's edge and carrying
    /// a truss under the roof out to the inner edge, a strut under it, and a tie down onto the roof.
    /// </summary>
    private static void Pillars(StadiumSpec s, Geo g, Func<Vector2, float, Vector3> at, List<Station> st, Palette c, StadiumGround? plan)
    {
        if (s.Columns <= 0 || !g.Mesh && !g.Collision) return;
        foreach (var (seg, t) in PillarPlaces(s, st, plan))
        {
            var A = st[seg];
            var B = st[(seg + 1) % st.Count];
            var p = A.P.Lerp(B.P, t);
            var nrm = A.Out.Lerp(B.Out, t).Normalized();
            float depth = Mathf.Lerp(A.Depth, B.Depth, t);
            var tangent = new Vector2(-nrm.Y, nrm.X);

            Vector3 P(float d, float y) => at(p + nrm * d, y);
            var side = (at(p + tangent, 0) - at(p, 0)).Normalized();

            // the pillar, just outside the facade, from below ground to the top
            float off = depth + s.ColumnSize.Y / 2 + 0.1f;
            float bottom = plan?.Bottom(p + nrm * off, p + nrm * off) ?? -1f;
            g.Beam(P(off, bottom), P(off, s.ColumnTop), side, s.ColumnSize.X, s.ColumnSize.Y, c.Steel, solid: true);
            if (!g.Mesh) continue;
            // the truss under the roof, the strut that carries it, the tie onto the roof
            float th = s.RoofThickness, inner = s.RoofInset + 0.5f, mid = (s.RoofInset + depth) / 2;
            float underOut = s.RoofOuter - th - 0.7f, underIn = RoofTop(s, inner, depth) - th - 0.7f;
            g.Beam(P(depth, underOut), P(inner, underIn), side, 0.5f, 1.2f, c.Steel, solid: false);
            g.Beam(P(depth, s.RoofOuter - 12f), P(mid, RoofTop(s, mid, depth) - th - 0.7f), side, 0.35f, 0.35f, c.Steel, solid: false);
            float tieAt = s.RoofInset + (depth - s.RoofInset) * 0.45f;
            g.Beam(P(off, s.ColumnTop - 0.5f), P(tieAt, RoofTop(s, tieAt, depth)), side, 0.25f, 0.25f, c.Steel, solid: false);
        }
    }

    /// <summary>
    /// Where the pillars stand: evenly spaced round the facade, as the segment and the way along it. On a planned bowl one
    /// that would stand in front of an open gate, its landing or a side door, or on a street ending there, slides to the
    /// nearest free place (#3144).
    /// </summary>
    private static List<(int Seg, float T)> PillarPlaces(StadiumSpec s, List<Station> st, StadiumGround? plan)
    {
        int n = st.Count;
        var cum = new float[n + 1];
        Vector2 F(int i) => st[i % n].P + st[i % n].Out * st[i % n].Depth;
        for (int i = 0; i < n; i++) cum[i + 1] = cum[i] + F(i).DistanceTo(F(i + 1));
        float total = cum[n];
        (int Seg, float T) At(float want)
        {
            want = Mathf.PosMod(want, total);
            int seg = 0;
            while (seg < n - 1 && cum[seg + 1] < want) seg++;
            return (seg, (want - cum[seg]) / Math.Max(1e-4f, cum[seg + 1] - cum[seg]));
        }
        float margin = s.ColumnSize.X / 2 + 0.1f;
        // (a pillar also clear of the portal beside an opening)
        float clearOfPortal = margin + StadiumGates.Gap + StadiumGates.Jamb;
        var taken = new List<float>();
        var places = new List<(int, float)>();
        for (int k = 0; k < s.Columns; k++)
        {
            float want = (k + 0.5f) * total / s.Columns, found = want;
            // without a plan, off the segments that hold a gate or a door
            bool AtOpening(float x)
            {
                for (int i = 0; i < n; i++)
                    if (st[i].Kind is Seg.Gate or Seg.Stair
                        && Mathf.PosMod(x - cum[i] + clearOfPortal, total) < cum[i + 1] - cum[i] + 2 * clearOfPortal) return true;
                return false;
            }
                for (float off = 0; off < total / 2; off += 0.25f)
                {
                    bool Free(float x)
                    {
                        var (seg, t) = At(x);
                        var (a, b) = (st[seg], st[(seg + 1) % n]);
                        var foot = F(seg).Lerp(F(seg + 1), t) + a.Out.Lerp(b.Out, t).Normalized() * (s.ColumnSize.Y / 2 + 0.1f);
                        bool clear = plan == null ? !AtOpening(x) : !plan.InGate(F(seg).Lerp(F(seg + 1), t), clearOfPortal) && plan.Road(foot) > margin;
                        return clear && taken.All(o => Math.Abs(o - x) > s.ColumnSize.X + 0.2f);
                    }
                    if (Free(want + off)) { found = want + off; break; }
                    if (Free(want - off)) { found = want - off; break; }
                }
            taken.Add(found);
            places.Add(At(found));
        }
        return places;
    }

    /// <summary>The pillars' centres in the stadium frame.</summary>
    public static IEnumerable<Vector2> PillarFeet(StadiumSpec s, StadiumGround? plan)
    {
        var st = Stations(s);
        foreach (var (seg, t) in s.Columns > 0 ? PillarPlaces(s, st, plan) : [])
        {
            var A = st[seg];
            var B = st[(seg + 1) % st.Count];
            float off = Mathf.Lerp(A.Depth, B.Depth, t) + s.ColumnSize.Y / 2 + 0.1f;
            yield return A.P.Lerp(B.P, t) + A.Out.Lerp(B.Out, t).Normalized() * off;
        }
    }

    // ---- geometry ---------------------------------------------------------------------------------

    /// <summary>The colours of one stadium, raw linear as the prop shader takes them, no glow.</summary>
    private sealed class Palette(StadiumSpec s)
    {
        private static Color L(Color x, float shade = 1f) => new Color(x.R * shade, x.G * shade, x.B * shade).SrgbToLinear() with { A = 0f };
        /// <summary>The portals, their lettering and lit strip; the stairs' masonry, nosings and railings (<see cref="StadiumGates"/>).</summary>
        public readonly Color Portal = L(StadiumGates.PortalColour(s.Seat, s.Facade)), Ink = L(StadiumGates.Ink(StadiumGates.PortalColour(s.Seat, s.Facade))),
            Lamp = L(new Color(1f, 0.92f, 0.7f)) with { A = 0.5f }, Masonry = L(StadiumGates.Masonry(s.Facade)), MasonryDark = L(StadiumGates.Masonry(s.Facade), 0.8f),
            Nosing = L(new Color(0.98f, 0.98f, 0.96f)), Yellow = L(new Color(0.98f, 0.76f, 0.05f)), Metal = L(new Color(0.2f, 0.21f, 0.24f));
        public readonly Color Seat = L(s.Seat), SeatAlt = L(s.SeatAlt), Concrete = L(s.Concrete), ConcreteDark = L(s.Concrete, 0.8f),
            Glazing = L(s.Glazing), Floor = L(s.Concrete, 0.9f), Kiosk = L(new Color(0.9f, 0.9f, 0.88f)), Roof = L(s.Roof), RoofUnder = L(s.Roof, 0.78f), RoofRing = L(s.RoofRingColor),
            RoofRingUnder = L(s.RoofRingColor, 1.08f), Steel = L(s.Steel), Facade = L(s.Facade), Plinth = L(s.Plinth), Solar = L(s.SolarColor),
            ArenaFloor = L(s.ArenaFloor), Fence = L(s.Fence), Paving = L(new Color(s.Concrete.R * 1.08f, s.Concrete.G * 1.02f, s.Concrete.B * 0.93f));
    }

    /// <summary>Quads between two stations, by distance out from the seating front and height.</summary>
    private readonly struct SegmentQuads(Geo g, Func<Vector2, float, Vector3> at, Station a, Station b)
    {
        public Station A => a;
        public Station B => b;
        public Geo Geo => g;

        public Vector3 Pt(bool atA, float d, float y) => atA ? at(a.P + a.Out * d, y) : at(b.P + b.Out * d, y);

        /// <summary>The share <paramref name="t0"/>-<paramref name="t1"/> of the way from A to B, on a straight.</summary>
        public SegmentQuads Part(float t0, float t1) =>
            new(g, at, a with { P = a.P.Lerp(b.P, t0) }, a with { P = a.P.Lerp(b.P, t1), Kind = b.Kind });

        /// <summary>A point of the stadium frame.</summary>
        public Vector3 At(Vector2 uv, float y) => at(uv, y);

        public void Quad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Color col, bool solid) => g.Quad(p0, p1, p2, p3, col, solid);

        /// <summary>A level strip from <paramref name="d0"/> out to <paramref name="d1"/>.</summary>
        public void Flat(float d0, float d1, float y, Color col, bool solid) =>
            g.Quad(Pt(true, d0, y), Pt(false, d0, y), Pt(false, d1, y), Pt(true, d1, y), col, solid);

        /// <summary>An upright strip at <paramref name="d"/> out.</summary>
        public void Wall(float d, float y0, float y1, Color col, bool solid) =>
            g.Quad(Pt(true, d, y0), Pt(false, d, y0), Pt(false, d, y1), Pt(true, d, y1), col, solid);

        /// <summary>The collision of a tier: one slope on its nosings.</summary>
        public void Ramp(float d0, float y0, float d1, float y1) =>
            g.Solid(Pt(true, d0, y0), Pt(false, d0, y0), Pt(false, d1, y1), Pt(true, d1, y1));

        /// <summary>The segment's length <paramref name="d"/> out from the seating front: longer round a corner.</summary>
        public float LengthAt(float d) => (a.P + a.Out * d).DistanceTo(b.P + b.Out * d);
    }

    /// <summary>The mesh lists and collision triangles being built; the concert stage (#885) builds with it too.</summary>
    internal sealed class Geo(bool mesh, bool collision)
    {
        public readonly List<Vector3> Vertices = new();
        public readonly List<Color> Colors = new();
        public readonly List<int> Indices = new();
        public readonly List<Vector3> Faces = new();
        /// <summary>The portals' lettering.</summary>
        public readonly List<GateSign> Signs = new();
        private Geo? _lit;

        /// <summary>What glows at night, drawn with the lamps' material.</summary>
        public Geo Lit => _lit ??= new Geo(mesh, false);

        /// <summary>The same mesh, its quads drawn only: for a part whose collision is added as one face.</summary>
        public Geo(Geo of, bool collision) : this(of.Mesh, collision) =>
            (Vertices, Colors, Indices) = (of.Vertices, of.Colors, of.Indices);

        public StadiumBuild Built(int capacity) => new(Data(), Faces.ToArray(), capacity, _lit?.Data(), Signs);

        public bool Mesh => mesh;
        public bool Collision => collision;

        public PierMeshBuilder.MeshData? Data() =>
            mesh && Vertices.Count > 0 ? new PierMeshBuilder.MeshData(Vertices.ToArray(), Colors.ToArray(), Indices.ToArray()) : null;

        /// <summary>A quad, shaded by the way it faces (the prop shader draws both sides), solid if asked.</summary>
        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col, bool solid)
        {
            if (mesh)
            {
                var n = (c - a).Cross(b - d);
                n = n.LengthSquared() > 1e-10f ? n.Normalized() : Vector3.Up;
                float shade = 0.72f + 0.28f * Math.Abs(n.Y) + 0.06f * n.X;
                var shaded = new Color(col.R * shade, col.G * shade, col.B * shade, col.A);
                int i = Vertices.Count;
                Vertices.Add(a); Vertices.Add(b); Vertices.Add(c); Vertices.Add(d);
                for (int k = 0; k < 4; k++) Colors.Add(shaded);
                Indices.Add(i); Indices.Add(i + 1); Indices.Add(i + 2);
                Indices.Add(i); Indices.Add(i + 2); Indices.Add(i + 3);
            }
            if (solid) Solid(a, b, c, d);
        }

        /// <summary>A quad that is collision only.</summary>
        public void Solid(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            if (!collision) return;
            Faces.Add(a); Faces.Add(b); Faces.Add(c);
            Faces.Add(a); Faces.Add(c); Faces.Add(d);
        }

        /// <summary>A box round <paramref name="centre"/>, turned by <paramref name="basis"/>: six quads.</summary>
        public void Box(Vector3 centre, Vector3 size, Basis basis, Color col, bool solid)
        {
            var h = size / 2;
            Vector3 P(float x, float y, float z) => centre + basis * new Vector3(x * h.X, y * h.Y, z * h.Z);
            Quad(P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1), col, solid);
            Quad(P(-1, -1, 1), P(1, -1, 1), P(1, -1, -1), P(-1, -1, -1), col, solid);
            Quad(P(-1, -1, 1), P(-1, 1, 1), P(1, 1, 1), P(1, -1, 1), col, solid);
            Quad(P(1, -1, -1), P(1, 1, -1), P(-1, 1, -1), P(-1, -1, -1), col, solid);
            Quad(P(1, -1, 1), P(1, 1, 1), P(1, 1, -1), P(1, -1, -1), col, solid);
            Quad(P(-1, -1, -1), P(-1, 1, -1), P(-1, 1, 1), P(-1, -1, 1), col, solid);
        }

        /// <summary>A square-section member from <paramref name="a"/> to <paramref name="b"/>, <paramref name="w"/> wide along <paramref name="side"/>.</summary>
        public void Beam(Vector3 a, Vector3 b, Vector3 side, float w, float h, Color col, bool solid)
        {
            var axis = (b - a).Normalized();
            var s = (side - axis * side.Dot(axis)).Normalized() * (w / 2);
            var up = axis.Cross(s).Normalized() * (h / 2);
            Vector3 A(int i) => a + (i is 0 or 3 ? -s : s) + (i < 2 ? -up : up);
            Vector3 B(int i) => b + (i is 0 or 3 ? -s : s) + (i < 2 ? -up : up);
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                Quad(A(i), A(j), B(j), B(i), col, solid);
            }
            Quad(B(0), B(1), B(2), B(3), col, solid);
        }
    }
}
