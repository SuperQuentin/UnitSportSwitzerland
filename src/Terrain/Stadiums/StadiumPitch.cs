using Godot;
using UnitSport.Core;
using UnitSport.Styles;

namespace UnitSport.Terrain.Stadiums;

/// <summary>
/// What a football stadium's grass holds (#3144): the lines (IFAB Law 1), an athletics track where
/// the seating front is an oval wide enough for one, two goals and four corner flags. In the stadium
/// frame like the builder's own parts (u across, v along the pitch, y up from it, the pitch level 0),
/// through the same <c>at</c>. The goals and flags are apart from the lines: a concert takes them
/// away (<c>ConcertDirector</c>). Nothing for an arena's floor or an open air's field.
///
/// <para>No two painted quads overlap: a line stops where it meets another, and the track is lanes
/// and lane lines side by side, so there is nothing to z-fight.</para>
/// </summary>
public static class StadiumPitch
{
    public const float LineWidth = 0.12f;
    /// <summary>The lines and the track over the grass; a concert's floor and its stage's grass lie higher still.</summary>
    public const float LineY = 0.03f, TrackY = 0.02f;

    public const float GoalWidth = 7.32f, GoalHeight = 2.44f;
    private const float NetDepth = 2f, FlagHeight = 1.5f;

    /// <summary>The track's inner edge: the bends' radius and half a straight (the standard 400 m oval).</summary>
    public const float TrackRadius = 36.5f, TrackHalfStraight = 42.195f;
    public const float LaneWidth = 1.22f;
    private const float LaneLine = 0.05f, TrackMargin = 0.5f;
    private const int BendSegments = 24;

    // sRGB
    private static readonly Color White = new(0.93f, 0.94f, 0.92f), Tartan = new(0.6f, 0.23f, 0.17f),
        Post = new(0.95f, 0.95f, 0.96f), Net = new(0.8f, 0.81f, 0.83f), Flag = new(0.92f, 0.75f, 0.1f);

    private static Color L(Color c) => c.SrgbToLinear() with { A = 0f };

    /// <summary>The pitch's lines and, where one fits, the track: paint, nothing solid.</summary>
    internal static void Markings(StadiumSpec s, StadiumBuilder.Geo g, Func<Vector2, float, Vector3> at)
    {
        if (s.Kind != VenueKind.Stadium) return;
        const float W = LineWidth, R = 9.15f, Spot = 0.11f, Corner = 1f;
        float x = s.PitchWidth / 2, z = s.PitchLength / 2;
        var white = L(White);
        Vector3 P(Vector2 uv) => at(uv, LineY);
        void Rect(float u0, float u1, float v0, float v1) =>
            g.Quad(P(new(u0, v0)), P(new(u0, v1)), P(new(u1, v1)), P(new(u1, v0)), white, solid: false);
        // an arc of line, its outer edge at radius r; each edge has its own ends, so it stops square against a line
        void Arc(Vector2 c, float r, Func<float, (float From, float To)> ends, int n)
        {
            var (i0, i1) = ends(r - W);
            var (o0, o1) = ends(r);
            Vector2 At(float radius, float a) => c + new Vector2(MathF.Cos(a), MathF.Sin(a)) * radius;
            for (int k = 0; k < n; k++)
            {
                float t0 = (float)k / n, t1 = (float)(k + 1) / n;
                g.Quad(P(At(r - W, Mathf.Lerp(i0, i1, t0))), P(At(r, Mathf.Lerp(o0, o1, t0))),
                    P(At(r, Mathf.Lerp(o0, o1, t1))), P(At(r - W, Mathf.Lerp(i0, i1, t1))), white, solid: false);
            }
        }
        // the part of a disc from a0 to a1, fanned from its chord or its centre
        void Disc(Vector2 c, Vector2 hub, float a0, float a1)
        {
            const int N = 8;
            for (int k = 0; k < N; k++)
            {
                float b0 = Mathf.Lerp(a0, a1, (float)k / N), b1 = Mathf.Lerp(a0, a1, (float)(k + 1) / N);
                var q = c + new Vector2(MathF.Cos(b1), MathF.Sin(b1)) * Spot;
                g.Quad(P(hub), P(c + new Vector2(MathF.Cos(b0), MathF.Sin(b0)) * Spot), P(q), P(q), white, solid: false);
            }
        }

        // goal lines, touch lines, halfway line
        Rect(-x, x, -z, -z + W);
        Rect(-x, x, z - W, z);
        Rect(-x, -x + W, -z + W, z - W);
        Rect(x - W, x, -z + W, z - W);
        Rect(-x + W, x - W, -W / 2, W / 2);
        // the centre circle and spot, either side of the halfway line
        float cut = MathF.Asin(W / 2 / Spot);
        for (int side = 0; side < 2; side++)
        {
            float from = side * MathF.PI;
            Arc(Vector2.Zero, R, r => (from + MathF.Asin(W / 2 / r), from + MathF.PI - MathF.Asin(W / 2 / r)), 24);
            var hub = new Vector2(0, side == 0 ? W / 2 : -W / 2);
            Disc(Vector2.Zero, hub, from + cut, from + MathF.PI - cut);
        }
        for (int end = -1; end <= 1; end += 2)
        {
            // the penalty area and the goal area: their depth from the goal line, their width from the posts
            void Area(float depth)
            {
                float half = GoalWidth / 2 + depth, front = z - depth;
                void End(float u0, float u1, float v0, float v1) => Rect(u0, u1, Math.Min(end * v0, end * v1), Math.Max(end * v0, end * v1));
                End(-half, half, front, front + W);
                End(-half, -half + W, front + W, z - W);
                End(half - W, half, front + W, z - W);
            }
            Area(16.5f);
            Area(5.5f);
            var spot = new Vector2(0, end * (z - 11f));
            Disc(spot, spot, 0, MathF.Tau);
            // the penalty arc, what is left of the circle outside the area
            float mid = -end * MathF.PI / 2;
            Arc(spot, R, r => { float a = MathF.Acos(5.5f / r); return (mid - a, mid + a); }, 16);
            for (int side = -1; side <= 1; side += 2)
            {
                float a0 = side > 0 ? (end > 0 ? MathF.PI : MathF.PI / 2) : (end > 0 ? 1.5f * MathF.PI : 0f);
                Arc(new Vector2(side * x, end * z), Corner, r => (a0 + MathF.Asin(W / r), a0 + MathF.PI / 2 - MathF.Asin(W / r)), 6);
            }
        }
        Track(s, g, at);
    }

    /// <summary>The lanes of the track the seating front has room for: eight, down to four, else none.</summary>
    public static int Lanes(StadiumSpec s)
    {
        // the pitch inside the track, and the track's bends and straights inside the rounded front
        if (s.Kind != VenueKind.Stadium) return 0;
        float cu = s.FrontHalfU - s.FrontCorner, cv = s.FrontHalfV - s.FrontCorner;
        for (int lanes = 8; lanes >= 4; lanes--)
        {
            float r = TrackRadius + lanes * LaneWidth;
            bool fits = r <= s.FrontHalfU - TrackMargin;
            for (int k = 0; fits && k <= BendSegments; k++)
            {
                float a = MathF.PI * k / BendSegments;
                float u = MathF.Abs(MathF.Cos(a) * r), v = TrackHalfStraight + MathF.Sin(a) * r;
                float du = Math.Max(0f, u - cu), dv = Math.Max(0f, v - cv);
                fits = v <= s.FrontHalfV - TrackMargin && MathF.Sqrt(du * du + dv * dv) <= s.FrontCorner - TrackMargin;
            }
            if (fits) return lanes;
        }
        return 0;
    }

    private static void Track(StadiumSpec s, StadiumBuilder.Geo g, Func<Vector2, float, Vector3> at)
    {
        int lanes = Lanes(s);
        if (lanes == 0) return;
        // once round: the two bends, the straights closing them
        var path = new List<(Vector2 C, Vector2 Out)>();
        for (int end = 0; end < 2; end++)
            for (int k = 0; k <= BendSegments; k++)
            {
                float a = MathF.PI * (end + (float)k / BendSegments);
                path.Add((new Vector2(0, end == 0 ? TrackHalfStraight : -TrackHalfStraight), new Vector2(MathF.Cos(a), MathF.Sin(a))));
            }
        Color tartan = L(Tartan), white = L(White);
        void Ring(float r0, float r1, Color c)
        {
            for (int i = 0; i < path.Count; i++)
            {
                var (a, b) = (path[i], path[(i + 1) % path.Count]);
                g.Quad(at(a.C + a.Out * r0, TrackY), at(a.C + a.Out * r1, TrackY), at(b.C + b.Out * r1, TrackY), at(b.C + b.Out * r0, TrackY), c, solid: false);
            }
        }
        float r = TrackRadius;
        for (int lane = 0; lane < lanes; lane++, r += LaneWidth)
        {
            Ring(r, r + LaneLine, white);
            Ring(r + LaneLine, r + LaneWidth, tartan);
        }
        Ring(r, r + LaneLine, white);
    }

    /// <summary>The two goals on the goal lines and the four corner flags; posts and bars are solid.</summary>
    internal static void Goals(StadiumSpec s, StadiumBuilder.Geo g, Func<Vector2, float, Vector3> at)
    {
        if (s.Kind != VenueKind.Stadium) return;
        float x = s.PitchWidth / 2, z = s.PitchLength / 2;
        // a short run-off (Brügglifeld: 0.5 m behind the goal line) holds a shallower net
        float depth = Math.Clamp(s.FrontHalfV - z - 0.1f, 0.3f, NetDepth);
        Color post = L(Post), net = L(Net), flag = L(Flag);
        const float R = LineWidth / 2, Cell = 0.6f;
        for (int end = -1; end <= 1; end += 2)
        {
            // u, how far behind the goal line's middle, height
            Vector3 P(float u, float back, float y) => at(new Vector2(u, end * (z - R + back)), y);
            var across = (P(1, 0, 0) - P(0, 0, 0)).Normalized();
            float inner = GoalWidth / 2, postU = inner + R, bar = GoalHeight + R;
            foreach (float u in new[] { -postU, postU })
                Round(g, P(u, 0, 0), P(u, 0, bar + R), R, post, solid: true);
            Round(g, P(-postU, 0, bar), P(postU, 0, bar), R, post, solid: true);
            if (!g.Mesh) continue;
            // the net: thin members over the top, down the back and along the sides
            var up = (P(0, 0, 1) - P(0, 0, 0)).Normalized();
            void Thread(Vector3 a, Vector3 b, Vector3 side, float t = 0.02f) => g.Beam(a, b, side, t, t, net, solid: false);
            int n = (int)MathF.Ceiling(2 * postU / Cell);
            for (int k = 0; k <= n; k++)
            {
                float u = -postU + 2 * postU * k / n;
                Thread(P(u, 0, bar), P(u, depth, bar), across);
                Thread(P(u, depth, 0), P(u, depth, bar), across, 0.018f);
            }
            int rows = (int)MathF.Ceiling(bar / Cell);
            for (int k = 1; k <= rows; k++)
            {
                float y = bar * k / rows;
                // a hair thinner than what they cross, so no two faces share a plane
                Thread(P(-postU, depth, y), P(postU, depth, y), up, 0.016f);
                foreach (float u in new[] { -postU, postU }) Thread(P(u, 0, y), P(u, depth, y), up, 0.016f);
            }
            foreach (float u in new[] { -postU, postU })
                Thread(P(u, depth / 2, 0), P(u, depth / 2, bar), across, 0.018f);
        }
        foreach (float su in new[] { -1f, 1f })
            foreach (float sv in new[] { -1f, 1f })
            {
                var foot = new Vector2(su * (x - R), sv * (z - R));
                Round(g, at(foot, 0), at(foot, FlagHeight), 0.025f, post, solid: false);
                var tip = foot + new Vector2(-su * 0.4f, 0);
                g.Quad(at(foot, FlagHeight), at(tip, FlagHeight - 0.14f), at(tip, FlagHeight - 0.14f), at(foot, FlagHeight - 0.28f), flag, solid: false);
            }
    }

    /// <summary>An eight-sided bar from <paramref name="a"/> to <paramref name="b"/>, its ends closed.</summary>
    private static void Round(StadiumBuilder.Geo g, Vector3 a, Vector3 b, float radius, Color col, bool solid)
    {
        const int N = 8;
        var axis = (b - a).Normalized();
        var s = axis.Cross(Math.Abs(axis.Y) < 0.9f ? Vector3.Up : Vector3.Right).Normalized() * radius;
        var t = axis.Cross(s);
        Vector3 O(int i) => s * MathF.Cos(Mathf.Tau * i / N) + t * MathF.Sin(Mathf.Tau * i / N);
        for (int i = 0; i < N; i++)
        {
            g.Quad(a + O(i), a + O(i + 1), b + O(i + 1), b + O(i), col, solid);
            g.Quad(a, a + O(i + 1), a + O(i), a, col, solid: false);
            g.Quad(b, b + O(i), b + O(i + 1), b, col, solid: false);
        }
    }

    [Showcase("Terrain", "Stadium pitch")]
    private static IEnumerable<(string, Func<Node3D>)> Showcase() =>
        new[] { StadiumCatalog.Geneva, StadiumCatalog.Letzigrund }.Select(s => (s.Name, (Func<Node3D>)(() =>
        {
            var g = new StadiumBuilder.Geo(mesh: true, collision: false);
            Vector3 At(Vector2 uv, float y) => new(uv.X, y, uv.Y);
            Markings(s, g, At);
            Goals(s, g, At);
            return new MeshInstance3D { Name = "Pitch", Mesh = ChunkNode.ToPropMesh(g.Data()!, StyleKit.Material(MaterialRole.Prop)) };
        })));
}
