using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// A motorway, expressway or ramp tube after ASTRA's directives (#2193, <c>docs/notes/tools/motorway-tunnels.md</c>):
/// the cross-section (kerbs, raised walkways, white-coated walls, a shotcrete vault or a cut-and-cover box where two
/// tubes share a middle wall), its own light (road shader style <see cref="GlowStyle"/>), luminaire rows with a
/// brighter entrance zone, guide lights in the kerbs, SOS niches, emergency exits, exit-distance signs, lane-signal
/// gantries and jet fans at ASTRA's spacing. All of it is static geometry in the tile's road mesh, built once with the
/// tile: no real lights, nothing per frame. Other bores keep <see cref="RoadMeshBuilder"/>'s plain arch.
/// </summary>
public static class TunnelBoreBuilder
{
    /// <summary>
    /// Road shader style of a tube's surfaces and fittings: lit by the tunnel's own lights, the glow in uv2.y
    /// (emission = colour x glow, by day and night). Any road surface with a glow takes no sun or sky in the road
    /// shader, only its glow, so a glow is the surface's brightness; this style also keeps the asphalt texture and the
    /// snow off.
    /// </summary>
    public const float GlowStyle = 9f;

    /// <summary>The carriageway inside a tube: lit by its lights (uv2.y of the ribbon, see <see cref="RoadMeshBuilder"/>).</summary>
    public const float RoadGlow = 2.4f;

    // ASTRA's numbers (sources in the note)
    public const float KerbHeight = 0.18f;          // FHB 24 001-10201, -10402
    public const float Walkway = 1.00f;             // ASTRA 11001 p.19-20: >= 1.00 m
    public const float WalkwayFall = 0.02f;         // 2 % toward the road (10201), over the 1 m
    public const float Coating = 4.0f;              // FHB 24 001-10303: white to >= 4 m over the walkway
    private const float MotorwayKerbHalf = 4.0f;    // 10201: 8.00 m between kerbs for two lanes
    private const float RampKerbHalf = 2.6f;
    private const float NicheSpacing = 150f;        // ASTRA 13010 §3.2.1
    private const float ExitSpacing = 300f;         // SIA 197/2 via FHB 24 001-10706
    private const float SignSpacing = 25f;          // 13010 §3.3.2
    private const float GantrySpacing = 300f;       // ASTRA 85012 p.17
    private const float FanSpacing = 250f;          // 13001 annex IV.3: >= 100 m apart
    private const float FanFromPortal = 80f;        // 13001 annex IV.3
    private const float FanMinPiece = 400f;
    /// <summary>The entrance (adaptation) zone, m from the mouth traffic enters by: our choice, SN 640551's lengths are paywalled.</summary>
    public const float EntranceZone = 150f;
    private const float Densify = 20f;
    /// <summary>The middle wall two tubes share where their lines run closer than both tubes' width (a cut-and-cover box).</summary>
    private const float MiddleWall = 0.5f;

    public static bool IsNational(RoadSegment s) =>
        RoadTunnels.IsBore(s) && s.Class is RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp;

    // ---------------------------------------------------------------- the profile

    /// <summary>One side of a ring, outward from the carriageway: kerb, walkway, wall foot to the wall's top, the vault.</summary>
    public readonly record struct Side(float Kerb, float Wall, bool Box);

    /// <summary>Points per side, kerb foot to the last vault point before the crown; a ring is both sides and the crown.</summary>
    private const int SidePoints = 8;

    /// <summary>Points of a ring, left kerb foot over the crown to the right kerb foot.</summary>
    public const int RingPoints = SidePoints * 2 + 1;

    private enum Surface { Kerb, Walk, Coat, Vault }

    private static readonly Surface[] SideEdges =
        [Surface.Kerb, Surface.Walk, Surface.Coat, Surface.Coat, Surface.Vault, Surface.Vault, Surface.Vault, Surface.Vault];

    /// <summary>The height the white coating reaches, over the road, for a crown of <paramref name="crown"/>.</summary>
    private static float CoatTop(float crown) => Mathf.Min(KerbHeight + WalkwayFall + Coating, crown - 0.8f);

    /// <summary>A side's eight points, (outward from the axis, up), the kerb foot first.</summary>
    private static void SidePointsOf(Side s, float crown, Span<Vector2> o)
    {
        float walk = KerbHeight + WalkwayFall, top = CoatTop(crown);
        float lean = s.Box ? 0f : 0.18f;
        o[0] = new Vector2(s.Kerb, -0.03f);
        o[1] = new Vector2(s.Kerb, KerbHeight);
        o[2] = new Vector2(s.Wall, walk);
        o[3] = new Vector2(s.Wall + lean / 3f, Mathf.Min(1.6f, (walk + top) * 0.5f));
        o[4] = new Vector2(s.Wall + lean, top);
        float xw = s.Wall + lean;
        if (s.Box)
        {
            o[5] = new Vector2(xw, crown - 0.45f);
            o[6] = new Vector2(xw - 0.45f, crown);
            o[7] = new Vector2(xw * 0.5f, crown);
            return;
        }
        float b = crown - top;
        for (int k = 1; k <= 3; k++)
        {
            float t = k * Mathf.Pi / 8f;
            o[4 + k] = new Vector2(xw * Mathf.Cos(t), top + b * Mathf.Sin(t));
        }
    }

    /// <summary>
    /// A whole ring across the tube, (x right of the drawing direction, y over the road), left kerb foot over the crown to
    /// the right kerb foot: the bore's own ring, and the portal face's inner edge (<see cref="RoadMeshBuilder.ComputeTunnelPortals"/>).
    /// </summary>
    public static Vector2[] Ring(Side left, Side right, float crown)
    {
        var ring = new Vector2[RingPoints];
        Span<Vector2> side = stackalloc Vector2[SidePoints];
        SidePointsOf(left, crown, side);
        for (int k = 0; k < SidePoints; k++) ring[k] = new Vector2(-side[k].X, side[k].Y);
        ring[SidePoints] = new Vector2(0, crown);
        SidePointsOf(right, crown, side);
        for (int k = 0; k < SidePoints; k++) ring[RingPoints - 1 - k] = side[k];
        return ring;
    }

    /// <summary>The wall's offset from the axis at height <paramref name="y"/> over the road (the coated part leans out).</summary>
    private static float WallAt(Side s, float crown, float y)
    {
        if (s.Box) return s.Wall;
        float walk = KerbHeight + WalkwayFall, top = CoatTop(crown), mid = Mathf.Min(1.6f, (walk + top) * 0.5f);
        return y <= mid
            ? s.Wall + 0.06f * Mathf.Clamp((y - walk) / Mathf.Max(mid - walk, 0.1f), 0f, 1f)
            : s.Wall + 0.06f + 0.12f * Mathf.Clamp((y - mid) / Mathf.Max(top - mid, 0.1f), 0f, 1f);
    }

    /// <summary>The kerb's offset from the axis: the ribbon's edge, at least ASTRA's 4.00 m a side, inside the bore's envelope.</summary>
    private static float KerbHalf(RoadSegment seg)
    {
        float least = seg.Class == RoadClass.Ramp ? RampKerbHalf : MotorwayKerbHalf;
        float most = RoadTunnels.HalfWidth(seg) - Walkway - 0.25f;
        return Mathf.Min(Mathf.Max(seg.Width * 0.5f, least), Mathf.Max(most, 1.5f));
    }

    /// <summary>
    /// A tube's sides at each point of its (extended, densified) path: kerb, wall and whether it is a box there. A side
    /// faces another bore closer than both tubes' width: the two share a middle wall halfway, the box of a cut-and-cover
    /// section (TLM draws the Bachet-de-Pesay cut's two carriageways 3 m apart).
    /// </summary>
    public static (Side Left, Side Right)[] Sides(RoadSegment seg, RoadTile tile, IReadOnlyList<Vector3> path)
    {
        float kerb = KerbHalf(seg), wall = kerb + Walkway;
        var result = new (Side, Side)[path.Count];
        for (int i = 0; i < path.Count; i++)
        {
            var p = path[i];
            var f = Forward(path, i);
            var side = new Vector3(-f.Z, 0, f.X);
            float left = wall, right = wall;
            bool boxL = false, boxR = false;
            foreach (var o in tile.Segments)
            {
                if (ReferenceEquals(o, seg) || !RoadTunnels.IsBore(o)) continue;
                float reach = wall + RoadTunnels.HalfWidth(o);
                if (!NearestFoot(o.Points, o.PointCount, p, out var foot, out float d) || d > reach || Mathf.Abs(foot.Y - p.Y) > 4f) continue;
                if (d < 0.5f) continue;   // the same line (a piece overlapping its neighbour at a seam)
                float mid = Mathf.Max(d * 0.5f - MiddleWall * 0.5f, kerb + 0.3f);
                if ((foot - p).Dot(side) < 0) { left = Mathf.Min(left, mid); boxL = true; }
                else { right = Mathf.Min(right, mid); boxR = true; }
            }
            // a box is a box on both sides: one roof slab
            bool box = boxL || boxR;
            result[i] = (new Side(kerb, left, box), new Side(kerb, right, box));
        }
        return result;
    }

    // ---------------------------------------------------------------- the path

    /// <summary>The path with points added so no stretch is longer than <see cref="Densify"/> (the light ramps, the twin walls).</summary>
    public static List<Vector3> Densified(IReadOnlyList<Vector3> path)
    {
        var dense = new List<Vector3>(path.Count * 2) { path[0] };
        for (int i = 1; i < path.Count; i++)
        {
            float l = path[i].DistanceTo(path[i - 1]);
            int steps = Math.Max(1, Mathf.CeilToInt(l / Densify));
            for (int k = 1; k <= steps; k++) dense.Add(path[i - 1].Lerp(path[i], k / (float)steps));
        }
        return dense;
    }

    private static Vector3 Forward(IReadOnlyList<Vector3> path, int i)
    {
        int m = path.Count;
        var f = i == 0 ? path[1] - path[0] : i == m - 1 ? path[m - 1] - path[m - 2] : path[i + 1] - path[i - 1];
        f.Y = 0;
        return f.LengthSquared() < 1e-8f ? Vector3.Forward : f.Normalized();
    }

    private static bool NearestFoot(float[] pts, int count, Vector3 p, out Vector3 foot, out float distance)
    {
        distance = float.MaxValue;
        foot = default;
        for (int i = 0; i + 1 < count; i++)
        {
            var a = new Vector3(pts[i * 3], pts[i * 3 + 1], pts[i * 3 + 2]);
            var b = new Vector3(pts[i * 3 + 3], pts[i * 3 + 4], pts[i * 3 + 5]);
            var ab = (b - a) with { Y = 0 };
            float l2 = ab.LengthSquared();
            float t = l2 < 1e-8f ? 0f : Mathf.Clamp(((p - a) with { Y = 0 }).Dot(ab) / l2, 0f, 1f);
            var q = a.Lerp(b, t);
            float d = ((q - p) with { Y = 0 }).Length();
            if (d < distance) { distance = d; foot = q; }
        }
        return distance < float.MaxValue;
    }

    // ---------------------------------------------------------------- the build

    /// <summary>Colours (sRGB) of the tube's surfaces and fittings.</summary>
    private static readonly Color KerbColour = new(0.74f, 0.73f, 0.70f);     // light cement-grey polymer concrete (10402)
    private static readonly Color WalkColour = new(0.52f, 0.51f, 0.49f);
    private static readonly Color CoatColour = new(0.93f, 0.93f, 0.90f);     // RAL 9010 or lighter (10303)
    private static readonly Color VaultColour = new(0.47f, 0.46f, 0.45f);    // shotcrete
    private static readonly Color FloorColour = new(0.30f, 0.29f, 0.28f);
    private static readonly Color LampColour = new(1.00f, 0.95f, 0.82f);
    private static readonly Color Orange = new(0.89f, 0.37f, 0.05f);         // RAL 2004 (13010 §3.2.2)
    private static readonly Color DoorOrange = new(0.78f, 0.30f, 0.04f);
    private static readonly Color Green = new(0.00f, 0.43f, 0.25f);          // RAL 6029 (13010 §3.3.4)
    private static readonly Color SignBlue = new(0.00f, 0.32f, 0.62f);
    private static readonly Color White = new(0.97f, 0.97f, 0.95f);
    private static readonly Color Steel = new(0.33f, 0.34f, 0.35f);
    private static readonly Color FanGrey = new(0.62f, 0.63f, 0.62f);

    private static float GlowOf(Surface s) => s switch
    {
        Surface.Kerb => 0.9f,
        Surface.Walk => 0.9f,
        Surface.Coat => 0.85f,
        _ => 0.85f,
    };

    /// <summary>How much brighter the tube's surfaces are at <paramref name="fromEntry"/> m from the mouth traffic enters by.</summary>
    public static float ZoneLight(float fromEntry) =>
        fromEntry < 0 ? 1f : 1f + 0.6f * (1f - Mathf.SmoothStep(0f, 1f, fromEntry / EntranceZone));

    /// <summary>
    /// The tube along <paramref name="extended"/> (the centreline run out past its ends, <c>ExtendedTunnelPath</c>):
    /// <paramref name="startMouth"/>/<paramref name="endMouth"/> say which ends are mouths (the entrance zone, no fans
    /// near a portal), <paramref name="crown"/> is the clear height.
    /// </summary>
    /// <summary>What <see cref="Append"/> placed along a piece (checks and tests).</summary>
    public readonly record struct TubeStats(int Rings, int Lamps, int GuideLights, int Niches, int Exits, int Signs, int Gantries, int Fans);

    public static TubeStats Append(RoadSegment seg, RoadTile tile, IReadOnlyList<Vector3> extended, float crown,
        bool startMouth, bool endMouth,
        List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s, List<int> indices,
        Fitting? only = null)
    {
        if (extended.Count < 2) return default;
        var path = Densified(extended);
        int m = path.Count;
        var sides = Sides(seg, tile, path);
        var along = new float[m];
        for (int i = 1; i < m; i++) along[i] = along[i - 1] + ((path[i] - path[i - 1]) with { Y = 0 }).Length();
        float length = along[^1];

        // traffic's way: a one-way carriageway's, or the drawing's when two-way or unknown (both mouths are entrances then)
        sbyte oneWay = seg.Attributes.OneWay;
        bool alongDrawing = oneWay >= 0;
        float FromEntry(float s)
        {
            float best = float.MaxValue;
            if (startMouth && oneWay >= 0) best = Math.Min(best, s);
            if (endMouth && oneWay <= 0) best = Math.Min(best, length - s);
            return best == float.MaxValue ? -1f : best;
        }

        var sink = new Sink(vertices, colors, uvs, uv2s, indices);

        // the rings, an edge strip each so each surface keeps its own colour
        var rings = new Vector3[m][];
        var zone = new float[m];
        for (int i = 0; i < m; i++)
        {
            var f = Forward(path, i);
            var right = new Vector3(-f.Z, 0, f.X);
            var ring = Ring(sides[i].Left, sides[i].Right, crown);
            rings[i] = new Vector3[RingPoints];
            for (int k = 0; k < RingPoints; k++) rings[i][k] = path[i] + right * ring[k].X + Vector3.Up * ring[k].Y;
            zone[i] = ZoneLight(FromEntry(along[i]));
        }
        for (int e = 0; e < RingPoints - 1; e++)
        {
            var surface = e < SidePoints ? SideEdges[e] : SideEdges[RingPoints - 2 - e];
            var colour = surface switch
            {
                Surface.Kerb => KerbColour, Surface.Walk => WalkColour, Surface.Coat => CoatColour, _ => VaultColour,
            };
            float glow = GlowOf(surface);
            int start = vertices.Count;
            for (int i = 0; i < m; i++)
            {
                sink.Vertex(rings[i][e], colour, glow * zone[i]);
                sink.Vertex(rings[i][e + 1], colour, glow * zone[i]);
            }
            for (int i = 0; i < m - 1; i++)
            {
                int a = start + i * 2;
                indices.Add(a); indices.Add(a + 2); indices.Add(a + 1);
                indices.Add(a + 1); indices.Add(a + 2); indices.Add(a + 3);
            }
        }
        // the floor between the kerbs, just under the road ribbon: the ground is the bore's roof (#119)
        {
            int start = vertices.Count;
            for (int i = 0; i < m; i++)
            {
                var f = Forward(path, i);
                var right = new Vector3(-f.Z, 0, f.X);
                var down = new Vector3(0, -0.03f, 0);
                sink.Vertex(path[i] - right * (sides[i].Left.Kerb + 0.05f) + down, FloorColour, 0.35f * zone[i]);
                sink.Vertex(path[i] + right * (sides[i].Right.Kerb + 0.05f) + down, FloorColour, 0.35f * zone[i]);
            }
            for (int i = 0; i < m - 1; i++)
            {
                int a = start + i * 2;
                indices.Add(a); indices.Add(a + 2); indices.Add(a + 1);
                indices.Add(a + 1); indices.Add(a + 2); indices.Add(a + 3);
            }
        }

        // the fittings, placed by distance along the piece (a tile seam restarts the count: a piece does not know its
        // neighbour's chainage)
        var frame = new Frames(path, along, sides, crown);
        int travel = alongDrawing ? 1 : -1;   // +1: the travel's right is the drawing's right
        int lamps = Lamps(frame, length, FromEntry, sink);
        int guides = GuideLights(frame, length, FromEntry, startMouth || endMouth, sink);
        if (only is { } one)   // the model viewer's samples: that fitting alone, halfway
        {
            float half = length * 0.5f;
            switch (one)
            {
                case Fitting.Niche: Niche(frame, half, travel, travel, sink); break;
                case Fitting.Exit: Exit(frame, half, -travel, travel, sink); break;
                case Fitting.Signs: DistanceSign(frame, half, travel, travel, sink); DistanceSign(frame, half, -travel, travel, sink); break;
                case Fitting.Gantry: Gantry(frame, half, travel, sink); break;
                case Fitting.Fans: JetFans(frame, half, sink); break;
            }
            return new TubeStats(m, lamps, guides, one == Fitting.Niche ? 1 : 0, one == Fitting.Exit ? 1 : 0,
                one == Fitting.Signs ? 2 : 0, one == Fitting.Gantry ? 1 : 0, one == Fitting.Fans ? 2 : 0);
        }
        var niches = new List<float>();
        var exits = new List<float>();
        for (float s = 50f; s <= length - 20f; s += NicheSpacing) if (s >= 20f) { niches.Add(s); Niche(frame, s, travel, travel, sink); }
        for (float s = 125f; s <= length - 20f; s += ExitSpacing) { exits.Add(s); Exit(frame, s, -travel, travel, sink); }
        int signs = 0, gantries = 0, fans = 0;
        for (float s = SignSpacing * 0.5f; s <= length - 5f; s += SignSpacing)
            foreach (int wall in new[] { -1, 1 })
            {
                var near = wall == travel ? niches : exits;
                if (near.Any(n => Mathf.Abs(n - s) < 4f)) continue;
                DistanceSign(frame, s, wall, travel, sink);
                signs++;
            }
        if (crown >= 5.8f)
            for (float s = 275f; s <= length - 30f; s += GantrySpacing) { Gantry(frame, s, travel, sink); gantries++; }
        if (crown >= 5.6f && length >= FanMinPiece)
            for (float s = 175f; s <= length - 20f; s += FanSpacing)
            {
                if (startMouth && s < FanFromPortal || endMouth && length - s < FanFromPortal) continue;
                JetFans(frame, s, sink);
                fans += 2;
            }
        return new TubeStats(m, lamps, guides, niches.Count, exits.Count, signs, gantries, fans);
    }

    /// <summary>
    /// A tube's walls and walkways as collision triangles along <paramref name="line"/> (the extended centreline): the
    /// walkway top from a 45° kerb chamfer out to the wall, the wall from the walkway up to the crown.
    /// </summary>
    public static IEnumerable<Vector3> CollisionFaces(RoadSegment seg, RoadTile tile, IReadOnlyList<Vector3> line)
    {
        if (line.Count < 2) yield break;
        float crown = RoadTunnels.ClearHeight(seg, tile), walk = KerbHeight + WalkwayFall;
        var sides = Sides(seg, tile, line);
        // per point and side: kerb foot, chamfer top, wall foot, wall top
        var pts = new Vector3[line.Count, 2, 4];
        for (int i = 0; i < line.Count; i++)
        {
            var f = Forward(line, i);
            var r = new Vector3(-f.Z, 0, f.X);
            for (int w = 0; w < 2; w++)
            {
                var side = w == 0 ? sides[i].Left : sides[i].Right;
                float sign = w == 0 ? -1f : 1f;
                var p = line[i];
                pts[i, w, 0] = p + r * (sign * side.Kerb);
                pts[i, w, 1] = p + r * (sign * (side.Kerb + KerbHeight)) + Vector3.Up * KerbHeight;
                pts[i, w, 2] = p + r * (sign * side.Wall) + Vector3.Up * walk;
                pts[i, w, 3] = p + r * (sign * side.Wall) + Vector3.Up * crown;
            }
        }
        for (int i = 0; i + 1 < line.Count; i++)
            for (int w = 0; w < 2; w++)
                for (int k = 0; k < 3; k++)
                {
                    Vector3 a = pts[i, w, k], b = pts[i + 1, w, k], c = pts[i + 1, w, k + 1], d = pts[i, w, k + 1];
                    yield return a; yield return b; yield return c;
                    yield return a; yield return c; yield return d;
                }
    }

    /// <summary>The fittings along a tube, for the model viewer's samples (<see cref="Sample"/>).</summary>
    public enum Fitting { None, Niche, Exit, Signs, Gantry, Fans }

    /// <summary>
    /// A straight sample tube for the model viewer (<c>TerrainShowcase</c>): <paramref name="length"/> m of a two-lane
    /// motorway tube with its carriageway and lines, entered at its start when <paramref name="entrance"/>, one
    /// <paramref name="fitting"/> halfway; with <paramref name="twin"/> a second tube's line that far to the left
    /// (closer than both tubes: the cut-and-cover box with a middle wall).
    /// </summary>
    public static (Vector3[] Vertices, Color[] Colors, Vector2[] Uvs, Vector2[] Uv2s, int[] Indices) Sample(float length, bool entrance,
        Fitting fitting, float twin = 0f)
    {
        float[] Line(float x) => [x, 0f, 0f, x, 0f, -length];
        var seg = new RoadSegment { Class = RoadClass.Motorway, Flags = RoadFlags.Tunnel, Width = 8f, Points = Line(0f),
            Attributes = new RoadAttributes(OneWay: 1, LanesForward: 2) };
        var tile = new RoadTile { Id = new TileId(0, 0), Segments = [seg] };
        if (twin > 0) tile.Segments.Add(new RoadSegment { Class = RoadClass.Motorway, Flags = RoadFlags.Tunnel, Width = 8f, Points = Line(-twin) });
        var v = new List<Vector3>();
        var c = new List<Color>();
        var uv = new List<Vector2>();
        var uv2 = new List<Vector2>();
        var ix = new List<int>();
        var path = new List<Vector3> { new(0, 0, 0), new(0, 0, -length) };
        Append(seg, tile, path, RoadFormat.TunnelHeight(RoadClass.Motorway), entrance, false, v, c, uv, uv2, ix, fitting);
        // the carriageway and its lines (the game draws them from the tile's ribbon and paint)
        var sink = new Sink(v, c, uv, uv2, ix);
        var asphalt = new Color(0.26f, 0.26f, 0.25f);   // RoadMeshBuilder.ColorFor's motorway
        var mid = Vector3.Forward * (length * 0.5f);
        sink.Quad(mid, Vector3.Right, Vector3.Forward, 4f, length * 0.5f, asphalt, RoadGlow);
        var paint = new Color(0.92f, 0.92f, 0.90f);
        foreach (float x in new[] { -3.75f, 3.75f })
            sink.Quad(mid + new Vector3(x, 0.01f, 0), Vector3.Right, Vector3.Forward, 0.1f, length * 0.5f, paint, RoadGlow);
        for (float z = 3f; z < length - 3f; z += 12f)   // the dashed lane line
            sink.Quad(new Vector3(0, 0.01f, -z - 3f), Vector3.Right, Vector3.Forward, 0.075f, 3f, paint, RoadGlow);
        return (v.ToArray(), c.ToArray(), uv.ToArray(), uv2.ToArray(), ix.ToArray());
    }

    // ---------------------------------------------------------------- fittings

    /// <summary>Luminaires: two rows at the vault's springing, 6 m apart; the entrance zone 2 m apart with a counter-beam row over the axis.</summary>
    private static int Lamps(Frames frame, float length, Func<float, float> fromEntry, Sink sink)
    {
        int count = 0;
        for (float s = 1.5f; s < length - 1f;)
        {
            float entry = fromEntry(s);
            bool entrance = entry >= 0 && entry < EntranceZone;
            var (p, f, r, sides) = frame.At(s);
            float glow = entrance ? 4.0f : 3.0f;
            foreach (int w in new[] { -1, 1 })
            {
                var side = w < 0 ? sides.Left : sides.Right;
                if (side.Box) continue;
                float x = (side.Wall + 0.18f) * 0.86f, y = CoatTop(frame.Crown) + 0.35f * (frame.Crown - CoatTop(frame.Crown)) - 0.08f;
                sink.Box(p + r * (w * x) + Vector3.Up * y, r, Vector3.Up, f, new Vector3(0.16f, 0.05f, 0.6f), LampColour, glow, top: false);
            }
            if (sides.Left.Box)   // a box: lamp rows on the roof slab
                foreach (int w in new[] { -1, 1 })
                    sink.Box(p + r * (w * 1.9f) + Vector3.Up * (frame.Crown - 0.06f), r, Vector3.Up, f, new Vector3(0.16f, 0.05f, 0.6f), LampColour, glow, top: false);
            if (entrance && entry < EntranceZone * 0.67f)
                sink.Box(p + Vector3.Up * (frame.Crown - 0.12f), r, Vector3.Up, f, new Vector3(0.22f, 0.06f, 0.5f), LampColour, 4.5f, top: false);
            s += entrance ? 2f : 6f;
            count++;
        }
        return count;
    }

    /// <summary>LED guide lights in both kerbs: 12.5 m apart in the entrance zones and in a short tube, 25 m in the interior (ASTRA 13015 p.25).</summary>
    private static int GuideLights(Frames frame, float length, Func<float, float> fromEntry, bool hasMouth, Sink sink)
    {
        int count = 0;
        for (float s = 3f; s < length - 1f;)
        {
            var (p, f, r, sides) = frame.At(s);
            foreach (int w in new[] { -1, 1 })
            {
                var side = w < 0 ? sides.Left : sides.Right;
                sink.Box(p + r * (w * (side.Kerb + 0.08f)) + Vector3.Up * (KerbHeight + 0.015f), r, Vector3.Up, f,
                    new Vector3(0.05f, 0.02f, 0.07f), White, 6f, top: true);
            }
            float entry = fromEntry(s);
            bool close = entry >= 0 && entry < EntranceZone || hasMouth && length < 300f;
            s += close ? 12.5f : 25f;
            count++;
        }
        return count;
    }

    /// <summary>An SOS niche on wall <paramref name="wall"/> (-1 left of the drawing, +1 right): orange door and surround, the two lit signs at right angles.</summary>
    private static void Niche(Frames frame, float s, int wall, int travel, Sink sink)
    {
        var (p, f, r, sides) = frame.At(s);
        var side = wall < 0 ? sides.Left : sides.Right;
        float walk = KerbHeight + WalkwayFall;
        // the surround: 1.80 m door (FHB 24 001-10703) and 0.8 m of orange either side, 3.0 m high
        sink.WallPanel(p, f, r, wall, side, frame.Crown, 1.7f, walk, walk + 3.0f, 0.02f, Orange, 0.9f);
        sink.WallPanel(p, f, r, wall, side, frame.Crown, 0.9f, walk, walk + 2.3f, 0.035f, DoorOrange, 0.85f);
        sink.WallPanel(p + f * 0.0f, f, r, wall, side, frame.Crown, 0.3f, walk + 1.35f, walk + 1.85f, 0.05f, new Color(0.55f, 0.66f, 0.72f), 0.9f);
        // the signs, lit from inside, at right angles to the road: Telefon (SSV 4.81) over Feuerlöscher (4.92), lower edge 2.35 m
        float lower = walk + 2.35f;
        foreach (var (y0, symbol) in new[] { (lower, new Color(0.08f, 0.08f, 0.09f)), (lower + 0.72f, new Color(0.85f, 0.10f, 0.08f)) })
        {
            var sym = y0 == lower ? new Color(0.85f, 0.10f, 0.08f) : new Color(0.08f, 0.08f, 0.09f);
            float x0 = WallAt(side, frame.Crown, y0 + 0.35f) - 0.02f;
            var centre = p + r * (wall * (x0 - 0.27f)) + Vector3.Up * (y0 + 0.35f) - f * (travel * 1.2f);
            sink.Box(centre, r, Vector3.Up, f, new Vector3(0.25f, 0.35f, 0.02f), SignBlue, 1.6f, top: true);
            foreach (int face in new[] { -1, 1 })
            {
                sink.Quad(centre + f * (face * 0.022f), r, Vector3.Up, 0.18f, 0.18f, White, 1.6f);
                sink.Quad(centre + f * (face * 0.024f), r, Vector3.Up, 0.07f, 0.09f, sym, 1.2f);
            }
        }
    }

    /// <summary>An emergency exit on wall <paramref name="wall"/>: green door, white and green surround, the lit green bars, sign 4.95.</summary>
    private static void Exit(Frames frame, float s, int wall, int travel, Sink sink)
    {
        var (p, f, r, sides) = frame.At(s);
        var side = wall < 0 ? sides.Left : sides.Right;
        float walk = KerbHeight + WalkwayFall;
        sink.WallPanel(p, f, r, wall, side, frame.Crown, 1.9f, walk, walk + 3.3f, 0.02f, Green, 0.9f);
        sink.WallPanel(p, f, r, wall, side, frame.Crown, 1.4f, walk, walk + 3.0f, 0.03f, White, 0.85f);
        sink.WallPanel(p, f, r, wall, side, frame.Crown, 0.65f, walk, walk + 2.25f, 0.04f, Green, 0.9f);
        // sign SSV 4.95 over the door: a white figure through a white door frame, on green
        sink.WallPanel(p, f, r, wall, side, frame.Crown, 0.55f, walk + 2.42f, walk + 2.88f, 0.04f, Green, 2.2f);
        sink.WallPanel(p - f * 0.2f, f, r, wall, side, frame.Crown, 0.1f, walk + 2.5f, walk + 2.8f, 0.05f, White, 2.2f);
        sink.WallPanel(p + f * 0.22f, f, r, wall, side, frame.Crown, 0.14f, walk + 2.5f, walk + 2.8f, 0.05f, White, 2.2f);
        // the lit bars either side, floor to 2 m, triangular, 30 cm out, three white strobes each
        foreach (int end in new[] { -1, 1 })
        {
            float a = end * 0.85f;
            float x0 = WallAt(side, frame.Crown, walk + 1f) - 0.02f;
            var foot = p + f * a + r * (wall * x0) + Vector3.Up * walk;
            var b1 = foot - f * 0.13f;
            var b2 = foot + f * 0.13f;
            var apex = foot - r * (wall * 0.3f);
            sink.Prism(b1, b2, apex, 2.0f, Green, 3.2f);
            for (int k = 0; k < 3; k++)
                sink.Box(apex + r * (wall * 0.02f) + Vector3.Up * (0.55f + 0.6f * k), r, Vector3.Up, f, new Vector3(0.04f, 0.06f, 0.04f), White, 5f, top: true);
        }
    }

    /// <summary>An exit-distance sign (SSV 4.94): afterglow white on green, centre 1.0 m over the walkway.</summary>
    private static void DistanceSign(Frames frame, float s, int wall, int travel, Sink sink)
    {
        var (p, f, r, sides) = frame.At(s);
        var side = wall < 0 ? sides.Left : sides.Right;
        float y = KerbHeight + WalkwayFall + 1.0f;
        sink.WallPanel(p, f, r, wall, side, frame.Crown, 0.32f, y - 0.17f, y + 0.17f, 0.02f, Green, 1.1f);
        sink.WallPanel(p, f, r, wall, side, frame.Crown, 0.24f, y + 0.05f, y + 0.09f, 0.03f, White, 1.3f);
        sink.WallPanel(p, f, r, wall, side, frame.Crown, 0.24f, y - 0.09f, y - 0.05f, 0.03f, White, 1.3f);
    }

    /// <summary>A lane-signal gantry: a beam wall to wall and a signal box per lane, a green arrow down toward traffic.</summary>
    private static void Gantry(Frames frame, float s, int travel, Sink sink)
    {
        var (p, f, r, sides) = frame.At(s);
        float left = sides.Left.Wall, right = sides.Right.Wall;
        float y = 5.45f;
        var mid = p + r * ((right - left) * 0.5f);
        sink.Box(mid + Vector3.Up * (y + 0.12f), r, Vector3.Up, f, new Vector3((left + right) * 0.5f, 0.12f, 0.12f), Steel, 0.8f, top: false);
        float kerbL = sides.Left.Kerb, kerbR = sides.Right.Kerb, width = kerbL + kerbR;
        int lanes = Math.Max(1, Mathf.RoundToInt(width / 4.0f));
        var toward = -f * travel;   // the face traffic sees
        for (int k = 0; k < lanes; k++)
        {
            float x = -kerbL + (k + 0.5f) * width / lanes;
            var c = p + r * x + Vector3.Up * (y - 0.3f);
            sink.Box(c, r, Vector3.Up, f, new Vector3(0.32f, 0.3f, 0.14f), new Color(0.10f, 0.10f, 0.11f), 0.3f, top: true);
            var face = c + toward * 0.145f;
            // the arrow: a shaft and a head pointing down
            sink.Quad(face + Vector3.Up * 0.08f, r, Vector3.Up, 0.04f, 0.1f, new Color(0.15f, 1f, 0.35f), 4f);
            sink.Tri(face + r * 0.14f - Vector3.Up * 0.02f, face - r * 0.14f - Vector3.Up * 0.02f, face - Vector3.Up * 0.2f, new Color(0.15f, 1f, 0.35f), 4f);
        }
    }

    /// <summary>A pair of jet fans under the crown, 0.9 m across, 30 cm clear of it (ASTRA 13001 annex IV.3).</summary>
    private static void JetFans(Frames frame, float s, Sink sink)
    {
        var (p, f, r, sides) = frame.At(s);
        var mid = p + r * ((sides.Right.Wall - sides.Left.Wall) * 0.5f);
        foreach (int w in new[] { -1, 1 })
        {
            var c = mid + r * (w * 1.15f) + Vector3.Up * (frame.Crown - 0.35f - 0.45f);
            sink.Cylinder(c, f, r, 0.45f, 1.9f, FanGrey, new Color(0.08f, 0.08f, 0.09f), 0.8f);
            sink.Box(c + Vector3.Up * 0.55f, r, Vector3.Up, f, new Vector3(0.05f, 0.12f, 1.2f), Steel, 0.8f, top: false);
        }
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>The frame at a distance along the densified path: point, forward, right, sides.</summary>
    private sealed class Frames(List<Vector3> path, float[] along, (Side Left, Side Right)[] sides, float crown)
    {
        public float Crown => crown;

        public (Vector3 P, Vector3 F, Vector3 R, (Side Left, Side Right) Sides) At(float s)
        {
            int i = Array.BinarySearch(along, s);
            if (i < 0) i = Math.Max(0, ~i - 1);
            i = Math.Min(i, path.Count - 2);
            float l = Mathf.Max(along[i + 1] - along[i], 1e-3f);
            float t = Mathf.Clamp((s - along[i]) / l, 0f, 1f);
            var f = ((path[i + 1] - path[i]) with { Y = 0 }).Normalized();
            if (!f.IsFinite() || f.LengthSquared() < 0.5f) f = Vector3.Forward;
            var near = t < 0.5f ? sides[i] : sides[i + 1];
            return (path[i].Lerp(path[i + 1], t), f, new Vector3(-f.Z, 0, f.X), near);
        }
    }

    /// <summary>Writes tube geometry into the road mesh's lists, style <see cref="GlowStyle"/>, glow in uv2.y.</summary>
    private sealed class Sink(List<Vector3> v, List<Color> c, List<Vector2> uv, List<Vector2> uv2, List<int> ix)
    {
        public void Vertex(Vector3 p, Color srgb, float glow)
        {
            v.Add(p);
            c.Add(srgb.SrgbToLinear());
            uv.Add(Vector2.Zero);
            uv2.Add(new Vector2(GlowStyle, glow));
        }

        /// <summary>A quad centred at <paramref name="centre"/> spanning ±<paramref name="hu"/> along u and ±<paramref name="hv"/> along v.</summary>
        public void Quad(Vector3 centre, Vector3 u, Vector3 w, float hu, float hv, Color colour, float glow)
        {
            int a = v.Count;
            Vertex(centre - u * hu - w * hv, colour, glow);
            Vertex(centre + u * hu - w * hv, colour, glow);
            Vertex(centre + u * hu + w * hv, colour, glow);
            Vertex(centre - u * hu + w * hv, colour, glow);
            ix.Add(a); ix.Add(a + 1); ix.Add(a + 2);
            ix.Add(a); ix.Add(a + 2); ix.Add(a + 3);
        }

        public void Tri(Vector3 a, Vector3 b, Vector3 d, Color colour, float glow)
        {
            int i = v.Count;
            Vertex(a, colour, glow); Vertex(b, colour, glow); Vertex(d, colour, glow);
            ix.Add(i); ix.Add(i + 1); ix.Add(i + 2);
        }

        /// <summary>A box on axes (x, y, z) with half extents <paramref name="h"/>; its top face left out when nobody sees it.</summary>
        public void Box(Vector3 centre, Vector3 x, Vector3 y, Vector3 z, Vector3 h, Color colour, float glow, bool top)
        {
            Quad(centre - y * h.Y, x, z, h.X, h.Z, colour, glow);
            if (top) Quad(centre + y * h.Y, x, z, h.X, h.Z, colour, glow);
            Quad(centre - x * h.X, z, y, h.Z, h.Y, colour, glow);
            Quad(centre + x * h.X, z, y, h.Z, h.Y, colour, glow);
            Quad(centre - z * h.Z, x, y, h.X, h.Y, colour, glow);
            Quad(centre + z * h.Z, x, y, h.X, h.Y, colour, glow);
        }

        /// <summary>
        /// A flat panel on a wall: ±<paramref name="half"/> along the tube round <paramref name="p"/>, from
        /// <paramref name="y0"/> to <paramref name="y1"/> over the road, <paramref name="off"/> in front of the wall
        /// (which leans: each edge sits on it at its own height).
        /// </summary>
        public void WallPanel(Vector3 p, Vector3 f, Vector3 r, int wall, Side side, float crown, float half, float y0, float y1,
            float off, Color colour, float glow)
        {
            float x0 = WallAt(side, crown, y0) - off, x1 = WallAt(side, crown, y1) - off;
            var b = p + r * (wall * x0) + Vector3.Up * y0;
            var t = p + r * (wall * x1) + Vector3.Up * y1;
            int a = v.Count;
            Vertex(b - f * half, colour, glow);
            Vertex(b + f * half, colour, glow);
            Vertex(t + f * half, colour, glow);
            Vertex(t - f * half, colour, glow);
            ix.Add(a); ix.Add(a + 1); ix.Add(a + 2);
            ix.Add(a); ix.Add(a + 2); ix.Add(a + 3);
        }

        /// <summary>A triangular prism standing on the walkway: base edge b1-b2 on the wall, apex out, <paramref name="height"/> tall.</summary>
        public void Prism(Vector3 b1, Vector3 b2, Vector3 apex, float height, Color colour, float glow)
        {
            var up = Vector3.Up * height;
            foreach (var (a, b) in new[] { (b1, apex), (apex, b2) })
            {
                int i = v.Count;
                Vertex(a, colour, glow); Vertex(b, colour, glow); Vertex(b + up, colour, glow); Vertex(a + up, colour, glow);
                ix.Add(i); ix.Add(i + 1); ix.Add(i + 2);
                ix.Add(i); ix.Add(i + 2); ix.Add(i + 3);
            }
            Tri(b1 + up, b2 + up, apex + up, colour, glow);
        }

        /// <summary>An octagonal cylinder along <paramref name="axis"/>, radius <paramref name="radius"/>, ±<paramref name="half"/> long, dark ends.</summary>
        public void Cylinder(Vector3 centre, Vector3 axis, Vector3 across, float radius, float half, Color colour, Color ends, float glow)
        {
            var up = across.Cross(axis).Normalized();
            if (up.Y < 0) up = -up;
            Span<Vector3> ring = stackalloc Vector3[8];
            for (int k = 0; k < 8; k++)
            {
                float t = k * Mathf.Tau / 8f;
                ring[k] = across * (Mathf.Cos(t) * radius) + up * (Mathf.Sin(t) * radius);
            }
            for (int k = 0; k < 8; k++)
            {
                var a = ring[k];
                var b = ring[(k + 1) % 8];
                int i = v.Count;
                Vertex(centre + a - axis * half, colour, glow);
                Vertex(centre + b - axis * half, colour, glow);
                Vertex(centre + b + axis * half, colour, glow);
                Vertex(centre + a + axis * half, colour, glow);
                ix.Add(i); ix.Add(i + 1); ix.Add(i + 2);
                ix.Add(i); ix.Add(i + 2); ix.Add(i + 3);
                Tri(centre - axis * half, centre + a - axis * half, centre + b - axis * half, ends, glow * 0.5f);
                Tri(centre + axis * half, centre + b + axis * half, centre + a + axis * half, ends, glow * 0.5f);
            }
        }
    }
}
