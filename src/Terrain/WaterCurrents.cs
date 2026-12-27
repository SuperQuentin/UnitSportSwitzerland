using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// What the realistic styles' water knows of the place it is drawn at (#2792): the current and the kind of water, per
/// vertex of a water mesh (<see cref="WaterMeshBuilder.MeshData.Flows"/>, <see cref="WaterMeshBuilder.MeshData.Bodies"/>;
/// read by <c>shaders/body/water_real.gdshaderinc</c>, by no other style). Looks only: what swims or floats asks
/// <c>World.WaterField</c>. Plain and thread-safe, a tile's worker calls it.
///
/// <para>
/// The current comes from the mapped watercourses (<c>.road</c> lines): the Aare is among them as a centreline, though the
/// water layer draws it. A line runs downhill, whichever way it was drawn, at the speed its fall gives a river (Manning);
/// one with no fall (an axis through a lake) has none.
/// </para>
/// </summary>
public static class WaterCurrents
{
    /// <summary>The kinds, as the shader blends them.</summary>
    public const float Stream = 0f, Lake = 1f / 3f, River = 2f / 3f, Glacier = 1f;

    /// <summary>A river no glacier feeds: dark, green-grey, between a stream and a lake.</summary>
    public const float Lowland = 0.2f;

    /// <summary>
    /// The rivers turquoise with rock flour (<see cref="River"/>), as rough courses in LV95 km: the Aare from its glacier to
    /// the Rhine, the Rhône down to Lake Geneva. The map's lines carry no names.
    /// </summary>
    private static readonly (float E, float N)[][] Turquoise =
    [
        [(2660, 1173), (2657, 1175), (2650, 1177), (2632, 1170), (2614, 1178), (2608, 1191), (2600, 1199), (2592, 1202), (2587, 1210),
            (2580, 1211), (2584, 1219), (2595, 1221), (2607, 1228), (2616, 1231), (2625, 1233), (2635, 1245), (2645, 1249), (2657, 1259), (2659, 1273)],
        [(2669, 1153), (2642, 1129), (2634, 1127), (2607, 1126), (2593, 1119), (2571, 1106), (2566, 1118), (2556, 1138)],
    ];

    /// <summary>A river's kind by where it runs (LV95 metres): within 3 km of a turquoise one's course it is taken for it.</summary>
    public static float RiverBody(double e, double n)
    {
        var at = new Vector2((float)(e / 1000 - 2600), (float)(n / 1000 - 1200));
        foreach (var course in Turquoise)
            for (int i = 1; i < course.Length; i++)
            {
                Vector2 a = new(course[i - 1].E - 2600, course[i - 1].N - 1200), b = new(course[i].E - 2600, course[i].N - 1200);
                float t = Math.Clamp((at - a).Dot(b - a) / (b - a).LengthSquared(), 0f, 1f);
                if (at.DistanceSquaredTo(a.Lerp(b, t)) < 9f) return River;
            }
        return Lowland;
    }

    /// <summary>A line's current reaches this far to its sides, metres.</summary>
    public const float ReachM = 48f;

    /// <summary>Lakes from this altitude up are milky with rock flour, as most under a glacier are.</summary>
    public const float GlacierLakeM = 1750f;

    /// <summary>The fall under which a line has no current: a lake's axis, or the heights' own rounding.</summary>
    private const float LeastFall = 0.0002f;

    private const float Cell = 16f;

    /// <summary>Known lakes by their level (metres, within 2: far leaves round it) that are not Lake Geneva's clear blue-green.</summary>
    private static readonly (float Level, float Body)[] Known =
    [
        (563.7f, 0.86f),   // Brienz: turquoise with the Aare's rock flour
        (557.6f, 0.50f),   // Thun, clearer after it
    ];

    /// <summary>The kind of a lake by the altitude of its surface.</summary>
    public static float LakeBody(float level)
    {
        foreach (var (at, body) in Known)
            if (MathF.Abs(level - at) < 2f) return body;
        return level >= GlacierLakeM ? Glacier : Lake;
    }

    /// <summary>A colour as the shader reads it: the body, half a channel's width, its fall; alpha 0 says that it is told.</summary>
    public static Color Body(float body, float halfWidth = 0f, float fall = 0f) =>
        new(body, Math.Clamp(halfWidth / 8f, 0f, 1f), Math.Clamp(fall, 0f, 1f), 0f);

    /// <summary>A wide river's mean speed from its fall (rise over run), m/s.</summary>
    public static float Speed(float fall) => fall < LeastFall ? 0f : Math.Clamp(40f * MathF.Sqrt(fall), 0.3f, 3.2f);

    /// <summary>
    /// Every vertex's current (x, z in the mesh's frame, m/s) and body, for still water's lattice. <paramref name="roads"/>
    /// in the vertices' own frame, as <see cref="WaterMeshBuilder"/> takes them; <paramref name="seaLevel"/> the sea's height
    /// in it (a leaf's heights stand on the ellipsoid, 50 m under the sea in Switzerland); <paramref name="river"/> the kind of its
    /// rivers (<see cref="RiverBody"/>), by the flat tile's own place when not given.
    /// </summary>
    public static (Vector2[] Flows, Color[] Bodies) Tell(IReadOnlyList<Vector3> vertices, RoadTile? roads, float seaLevel = 0f, float? river = null)
    {
        float kind = river ?? (roads == null ? Lowland : RiverBody(roads.Id.E * 1000.0 + 500, roads.Id.N * 1000.0 + 500));
        var flows = new Vector2[vertices.Count];
        var bodies = new Color[vertices.Count];
        var field = roads == null ? null : Field.Of(roads);
        for (int i = 0; i < vertices.Count; i++)
        {
            var v = vertices[i];
            float lake = LakeBody(v.Y - seaLevel), share = 0f;
            if (field != null) (flows[i], share) = field.At(v.X, v.Z);
            bodies[i] = Body(lake + (kind - lake) * share);
        }
        return (flows, bodies);
    }

    /// <summary>
    /// A channel's two banks at each of its points <paramref name="from"/> .. <paramref name="to"/> (xyz triples), added to
    /// <paramref name="into"/>: the metres along it, counted downstream whichever way the line was drawn, the metres across.
    /// </summary>
    public static void Channel(float[] points, int from, int to, float half, List<(Vector2 Flow, Color Body)> into)
    {
        float down = points[from * 3 + 1] >= points[(to - 1) * 3 + 1] ? 1f : -1f, metres = 0f;
        for (int i = from; i < to; i++)
        {
            if (i > from) metres += Flat(points, i);
            var body = Body(Stream, half, Fall(points, i, down));
            into.Add((new Vector2(metres * down, -half), body));
            into.Add((new Vector2(metres * down, half), body));
        }
    }

    /// <summary>The level metres from the point before.</summary>
    private static float Flat(float[] p, int i)
    {
        float x = p[i * 3] - p[i * 3 - 3], z = p[i * 3 + 2] - p[i * 3 - 1];
        return MathF.Sqrt(x * x + z * z);
    }

    /// <summary>How steeply a channel falls round one of its points: over 3 m at least each way, or a draped line's steps read as rapids.</summary>
    private static float Fall(float[] p, int at, float down)
    {
        int a = at, b = at, last = p.Length / 3 - 1;
        float up = 0f, on = 0f;
        for (; a > 0 && up < 3f; a--) up += Flat(p, a);
        for (; b < last && on < 3f; b++) on += Flat(p, b + 1);
        return up + on < 0.5f ? 0f : MathF.Max(0f, (p[a * 3 + 1] - p[b * 3 + 1]) * down / (up + on));
    }

    /// <summary>The currents of a tile's lines on a 16 m lattice, a margin round it.</summary>
    private sealed class Field
    {
        private const int Margin = 4, Side = (int)(1000 / Cell) + 2 + 2 * Margin;
        private readonly Vector2[] _sum = new Vector2[Side * Side];
        private readonly float[] _weight = new float[Side * Side];

        public static Field? Of(RoadTile roads)
        {
            Field? field = null;
            foreach (var seg in roads.Segments)
            {
                if (seg.Class != RoadClass.Watercourse || (seg.Flags & RoadFlags.Tunnel) != 0 || seg.PointCount < 2) continue;
                var p = seg.Points;
                int n = seg.PointCount;
                float run = 0f;
                for (int i = 1; i < n; i++) run += Flat(p, i);
                float drop = p[1] - p[(n - 1) * 3 + 1];
                float speed = run < 1f ? 0f : Speed(MathF.Abs(drop) / run);
                if (speed <= 0f) continue;
                field ??= new Field();
                for (int i = 1; i < n; i++)
                {
                    float len = Flat(p, i);
                    if (len < 0.01f) continue;
                    var a = new Vector2(p[i * 3 - 3], p[i * 3 - 1]);
                    var b = new Vector2(p[i * 3], p[i * 3 + 2]);
                    var flow = (b - a) / len * (drop >= 0 ? speed : -speed);
                    int steps = Math.Max(1, (int)(len / (Cell * 0.5f)));
                    for (int s = 0; s < steps; s++) field.Stamp(a.Lerp(b, (s + 0.5f) / steps), flow, len / steps);
                }
            }
            return field;
        }

        private void Stamp(Vector2 at, Vector2 flow, float metres)
        {
            float u = at.X / Cell + Margin, v = at.Y / Cell + Margin;
            const int R = (int)(ReachM / Cell);
            for (int r = (int)v - R; r <= (int)v + R + 1; r++)
                for (int c = (int)u - R; c <= (int)u + R + 1; c++)
                {
                    if ((uint)r >= Side || (uint)c >= Side) continue;
                    float d2 = ((c - u) * (c - u) + (r - v) * (r - v)) * Cell * Cell;
                    if (d2 > ReachM * ReachM) continue;
                    float w = metres / Cell * MathF.Exp(-d2 / 450f);
                    _sum[r * Side + c] += flow * w;
                    _weight[r * Side + c] += w;
                }
        }

        /// <summary>The current here, and how much of a river it is, 0..1.</summary>
        public (Vector2 Flow, float River) At(float x, float z)
        {
            float u = Math.Clamp(x / Cell + Margin, 0f, Side - 1.001f), v = Math.Clamp(z / Cell + Margin, 0f, Side - 1.001f);
            int c = (int)u, r = (int)v;
            float fu = u - c, fv = v - r;
            var sum = Vector2.Zero;
            float weight = 0f;
            for (int k = 0; k < 4; k++)
            {
                float w = ((k & 1) == 0 ? 1 - fu : fu) * ((k >> 1) == 0 ? 1 - fv : fv);
                int i = (r + (k >> 1)) * Side + c + (k & 1);
                sum += _sum[i] * w;
                weight += _weight[i] * w;
            }
            if (weight < 1e-4f) return (Vector2.Zero, 0f);
            float river = Math.Clamp(weight * 12f, 0f, 1f);
            return (sum / weight * river, river);
        }
    }
}
