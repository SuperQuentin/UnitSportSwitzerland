using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Road railings (#126): the <see cref="LinearPropType.Guardrail"/>, <see cref="LinearPropType.Fence"/>
/// and <see cref="LinearPropType.MedianDouble"/> props the network stage placed, drawn into the
/// road mesh and given collision. Convention in <see cref="RoadRailing"/>: the points are the rail's
/// road-side face line with the foot height and the rail's top above it, the road on their right,
/// the posts on their left.
///
/// <para>
/// A guardrail is its W-beam band, folded once toward the road so it catches the light like a
/// profile, on posts every <c>Param</c> metres; beside a motorway (#2197, <c>Variant</c>) ASTRA's box
/// profile instead, one box at 0.72 m or two up to 1.15 m on a wall; the median's DDLS is two
/// W-beams with one row of posts between them and a spacer from each post to both planks, drawn by
/// one of the pair. A fence is a top and a middle rail on thinner posts. A run's terminal is in its
/// points (the top falls to the ground): the band and the boxes shrink with it.
/// Posts run <see cref="RoadRailing.PostSink"/> below their foot so they meet the slope beside the
/// road. Collision is one vertical strip along the face, from below the foot to the top: a car
/// glances off it and a player cannot walk through, whatever the posts do between two points.
/// </para>
/// </summary>
public static class RailingBuilder
{
    private static readonly Color BeamColor = new(0.68f, 0.70f, 0.72f);   // galvanised steel
    private static readonly Color PostColor = new(0.52f, 0.54f, 0.56f);
    private static readonly Color FenceColor = new(0.30f, 0.33f, 0.34f);  // painted steel

    /// <summary>The beam's fold: its middle stands this far nearer the road than its edges.</summary>
    private const float Fold = 0.05f;

    private const float GuardPost = 0.10f;

    /// <summary>A DDLS spacer: its length along the rail and its height, round the band's middle.</summary>
    private const float SpacerLength = 0.08f, SpacerHeight = 0.22f;
    private const float FencePost = 0.06f;
    private const float FenceRail = 0.06f;

    /// <summary>The collision strip runs on this far below the foot.</summary>
    private const float CollisionBelow = 0.3f;

    public static void Append(RoadTile tile, List<Vector3> vertices, List<Color> colors, List<Vector2> uvs,
        List<Vector2> uv2s, List<int> indices)
    {
        foreach (var p in tile.LinearProps)
            if (RoadRailing.IsRailing(p)) AppendRail(p, vertices, colors, uvs, uv2s, indices);
    }

    /// <summary>
    /// A steel rail for a line that is not in a tile's props, such as a motorway bridge's Konsolkopf
    /// (#2194): the face polyline, its points' Y the foot, with the road to the right of the point order
    /// (reverse the points for the left edge). Variant <see cref="RoadRailing.VariantDoubleBox"/> is the
    /// 1.15 m LS 2x150'180 of structures, <see cref="RoadRailing.VariantBox"/> the 0.72 m box,
    /// <see cref="RoadRailing.VariantWBeam"/> the 0.75 m W-beam. Posts stand behind the face every 2 m.
    /// Draw it with <see cref="AppendRail"/> and collide with <see cref="AppendRailCollision"/>.
    /// </summary>
    public static RoadLinearProp Rail(IReadOnlyList<Vector3> face, byte variant = RoadRailing.VariantDoubleBox)
    {
        float top = variant switch
        {
            RoadRailing.VariantDoubleBox => RoadRailing.DoubleBoxTop,
            RoadRailing.VariantBox => RoadRailing.BoxTop,
            _ => RoadRailing.GuardrailTop,
        };
        var points = new float[face.Count * 4];
        for (int i = 0; i < face.Count; i++)
        {
            points[i * 4] = face[i].X; points[i * 4 + 1] = face[i].Y; points[i * 4 + 2] = face[i].Z; points[i * 4 + 3] = top;
        }
        return new RoadLinearProp
        {
            Type = LinearPropType.Guardrail, Variant = variant, Flags = PropFlags.Solid, Points = points,
            Thickness = variant == RoadRailing.VariantWBeam ? RoadRailing.PostSetback : RoadRailing.BoxDepth + 0.05f,
            Param = RoadRailing.GuardrailPostSpacing,
        };
    }

    /// <summary>One railing prop's beams and posts, in the road mesh's lists.</summary>
    public static void AppendRail(RoadLinearProp p, List<Vector3> vertices, List<Color> colors, List<Vector2> uvs,
        List<Vector2> uv2s, List<int> indices)
    {
        if (p.PointCount < 2) return;
        var beam = BeamColor.SrgbToLinear();
        var post = PostColor.SrgbToLinear();
        var fence = FenceColor.SrgbToLinear();
        {
            var (line, left, foot, top) = Outline(p);
            void Q(Color c, Vector3 a, Vector3 b, Vector3 cc, Vector3 d) => Quad(vertices, colors, uvs, uv2s, indices, c, a, b, cc, d);
            bool isFence = p.Type == LinearPropType.Fence;
            bool median = p.Type == LinearPropType.MedianDouble;
            int boxes = p.Type == LinearPropType.Guardrail ? p.Variant switch
            {
                RoadRailing.VariantBox => 1,
                RoadRailing.VariantDoubleBox => 2,
                _ => 0,
            } : 0;
            int n = line.Length;
            for (int i = 0; i < n - 1; i++)
            {
                int j = i + 1;
                if (isFence)
                {
                    foreach (float h in (ReadOnlySpan<float>)[1f, 0.5f])
                        Q(fence, At(line[i], foot[i] + top[i] * h - FenceRail), At(line[j], foot[j] + top[j] * h - FenceRail),
                            At(line[j], foot[j] + top[j] * h), At(line[i], foot[i] + top[i] * h));
                }
                else if (boxes > 0)
                {
                    // the box profile: a closed tube behind the face line, its top the system's top
                    Tube(Q, beam, line[i], line[j], left[i], left[j], foot[i] + top[i], foot[j] + top[j], foot[i], foot[j]);
                    if (boxes == 2)
                    {
                        // the lower box at the single system's height (0.72 of 1.15 m), shrinking with a terminal
                        const float Lower = RoadRailing.BoxTop / RoadRailing.DoubleBoxTop;
                        Tube(Q, beam, line[i], line[j], left[i], left[j], foot[i] + top[i] * Lower, foot[j] + top[j] * Lower, foot[i], foot[j]);
                    }
                }
                else
                {
                    // the band, its middle folded toward the road (right of the points); a terminal's
                    // low top squeezes it down onto the ground
                    Vector2 mi = line[i] - left[i] * Fold, mj = line[j] - left[j] * Fold;
                    float ti = foot[i] + top[i], tj = foot[j] + top[j];
                    float bi = Mathf.Max(foot[i] + 0.02f, ti - RoadRailing.BeamBand), bj = Mathf.Max(foot[j] + 0.02f, tj - RoadRailing.BeamBand);
                    float ci = (bi + ti) * 0.5f, cj = (bj + tj) * 0.5f;
                    Q(beam, At(line[i], bi), At(line[j], bj), At(mj, cj), At(mi, ci));
                    Q(beam, At(mi, ci), At(mj, cj), At(line[j], tj), At(line[i], ti));
                }
            }

            // the posts; a DDLS's partner plank leaves its posts to the beam that owns the row
            if (median && p.Variant == RoadRailing.MedianPlank) return;
            float spacing = p.Param > 0 ? p.Param : isFence ? RoadRailing.FencePostSpacing : RoadRailing.GuardrailPostSpacing;
            float size = isFence ? FencePost : GuardPost;
            float setback = isFence ? size * 0.5f : p.Thickness;
            var postColour = isFence ? fence : post;
            bool spacers = median && p.Variant == RoadRailing.MedianPosts;
            float next = 0, travelled = 0;
            for (int i = 0; i < n - 1; i++)
            {
                int j = i + 1;
                float len = line[i].DistanceTo(line[j]);
                if (len < 1e-4f) continue;
                var dir = (line[j] - line[i]) / len;
                var side = new Vector2(dir.Y, -dir.X);   // left of the points: behind the face
                for (; next <= travelled + len; next += spacing)
                {
                    float t = (next - travelled) / len;
                    var c = line[i].Lerp(line[j], t) + side * setback;
                    float f = Mathf.Lerp(foot[i], foot[j], t), h = Mathf.Lerp(top[i], top[j], t);
                    Box(Q, postColour, c, dir * (size * 0.5f), side * (size * 0.5f), f - RoadRailing.PostSink, f + h - (isFence ? 0f : 0.03f));
                    if (spacers && h > SpacerHeight)
                    {
                        // from this plank's back across the post to the partner's, at the band's middle
                        float mid = f + h - RoadRailing.BeamBand * 0.5f;
                        Box(Q, post, c, dir * (SpacerLength * 0.5f), side * (setback - Fold), mid - SpacerHeight * 0.5f, mid + SpacerHeight * 0.5f);
                    }
                }
                travelled += len;
            }
        }
    }

    /// <summary>
    /// A box profile between two stations: <see cref="RoadRailing.BoxDepth"/> deep behind the face line
    /// (the left normals), <see cref="RoadRailing.BoxHeight"/> high below its top, never below the foot.
    /// </summary>
    private static void Tube(Action<Color, Vector3, Vector3, Vector3, Vector3> q, Color colour, Vector2 a, Vector2 b,
        Vector2 leftA, Vector2 leftB, float topA, float topB, float footA, float footB)
    {
        float lowA = Mathf.Max(footA + 0.01f, topA - RoadRailing.BoxHeight), lowB = Mathf.Max(footB + 0.01f, topB - RoadRailing.BoxHeight);
        Vector2 ba = a + leftA * RoadRailing.BoxDepth, bb = b + leftB * RoadRailing.BoxDepth;
        q(colour, At(a, lowA), At(b, lowB), At(b, topB), At(a, topA));        // the face
        q(colour, At(a, topA), At(b, topB), At(bb, topB), At(ba, topA));      // the top
        q(colour, At(ba, lowA), At(bb, lowB), At(bb, topB), At(ba, topA));    // the back
        q(colour, At(a, lowA), At(ba, lowA), At(bb, lowB), At(b, lowB));      // the underside
    }

    /// <summary>
    /// Every system side by side (#2197), each a 30 m run with a terminal at both ends as the planner
    /// makes one: the W-beam of ordinary roads, a motorway's box profile, the two-box 1.15 m system of its
    /// walls, the median's DDLS pair and a fence.
    /// </summary>
    [Showcase("World", "Road railings (ASTRA systems)")]
    public static ArrayMesh Showcase()
    {
        var props = new List<RoadLinearProp>();
        void Run(LinearPropType type, byte variant, float top, float setback, float spacing, float z, bool reverse = false)
        {
            var pts = new List<float[]>();
            for (int k = 0; k <= 6; k++) pts.Add([k * 5f, 0, z, top]);
            if (reverse) pts.Reverse();
            pts = RoadRailing.Terminal(pts, RoadRailing.TerminalLength * 0.5, RoadRailing.TerminalFlare * 0.5, 1);
            pts.Reverse();
            pts = RoadRailing.Terminal(pts, RoadRailing.TerminalLength * 0.5, RoadRailing.TerminalFlare * 0.5, -1);
            pts.Reverse();
            props.Add(new RoadLinearProp { Type = type, Variant = variant, Flags = PropFlags.Solid, Thickness = setback,
                Param = spacing, Points = pts.SelectMany(v => v).ToArray() });
        }
        Run(LinearPropType.Guardrail, RoadRailing.VariantWBeam, RoadRailing.GuardrailTop, RoadRailing.PostSetback, RoadRailing.GuardrailPostSpacing, 0);
        Run(LinearPropType.Guardrail, RoadRailing.VariantBox, RoadRailing.BoxTop, RoadRailing.BoxDepth + 0.05f, RoadRailing.GuardrailPostSpacing, 3);
        Run(LinearPropType.Guardrail, RoadRailing.VariantDoubleBox, RoadRailing.DoubleBoxTop, RoadRailing.BoxDepth + 0.05f, RoadRailing.GuardrailPostSpacing, 6);
        // the DDLS: two planks back to back, 2 x MedianHalfGap apart, the one heading east owning the posts
        float half = (float)RoadRailing.MedianHalfGap;
        Run(LinearPropType.MedianDouble, RoadRailing.MedianPosts, RoadRailing.GuardrailTop, half, RoadRailing.MedianPostSpacing, 9 + half);
        Run(LinearPropType.MedianDouble, RoadRailing.MedianPlank, RoadRailing.GuardrailTop, half, RoadRailing.MedianPostSpacing, 9 - half, reverse: true);
        Run(LinearPropType.Fence, 0, RoadRailing.FenceTop, RoadRailing.PostSetback, RoadRailing.FencePostSpacing, 12);
        var tile = new RoadTile { Segments = [], LinearProps = props };
        var vertices = new List<Vector3>();
        var colors = new List<Color>();
        var uvs = new List<Vector2>();
        var uv2s = new List<Vector2>();
        var indices = new List<int>();
        Append(tile, vertices, colors, uvs, uv2s, indices);
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = colors.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    /// <summary>Collision for every railing: a vertical strip along its face, below the foot to the top.</summary>
    public static Vector3[] BuildCollisionFaces(RoadTile tile)
    {
        var faces = new List<Vector3>();
        foreach (var p in tile.LinearProps)
            if (RoadRailing.IsRailing(p) && (p.Flags & PropFlags.Solid) != 0) AppendRailCollision(p, faces);
        return faces.ToArray();
    }

    /// <summary>One railing's collision: a vertical strip along its face, below the foot to the top.</summary>
    public static void AppendRailCollision(RoadLinearProp p, List<Vector3> faces)
    {
        if (p.PointCount < 2) return;
        var (line, _, foot, top) = Outline(p);
        for (int i = 0; i < line.Length - 1; i++)
        {
            int j = i + 1;
            faces.Add(At(line[i], foot[i] - CollisionBelow)); faces.Add(At(line[j], foot[j] - CollisionBelow)); faces.Add(At(line[j], foot[j] + top[j]));
            faces.Add(At(line[i], foot[i] - CollisionBelow)); faces.Add(At(line[j], foot[j] + top[j])); faces.Add(At(line[i], foot[i] + top[i]));
        }
    }

    /// <summary>The face line in plan, its left normals (averaged at the joints), foot heights and tops.</summary>
    private static (Vector2[] Line, Vector2[] Left, float[] Foot, float[] Top) Outline(RoadLinearProp p)
    {
        int n = p.PointCount;
        var line = new Vector2[n];
        var left = new Vector2[n];
        var foot = new float[n];
        var top = new float[n];
        for (int i = 0; i < n; i++)
        {
            line[i] = new Vector2(p.Points[i * 4], p.Points[i * 4 + 2]);
            foot[i] = p.Points[i * 4 + 1];
            top[i] = p.Points[i * 4 + 3];
        }
        for (int i = 0; i < n; i++)
        {
            var dir = line[Math.Min(n - 1, i + 1)] - line[Math.Max(0, i - 1)];
            if (dir.LengthSquared() < 1e-8f) dir = Vector2.Right;
            dir = dir.Normalized();
            left[i] = new Vector2(dir.Y, -dir.X);   // X east and Z south (x, y here = X, Z)
        }
        return (line, left, foot, top);
    }

    /// <summary>An upright box with no top or bottom: four quads around <paramref name="c"/>.</summary>
    private static void Box(Action<Color, Vector3, Vector3, Vector3, Vector3> q, Color colour, Vector2 c,
        Vector2 along, Vector2 across, float y0, float y1)
    {
        var a = c - along - across; var b = c + along - across;
        var d = c + along + across; var e = c - along + across;
        q(colour, At(a, y0), At(b, y0), At(b, y1), At(a, y1));
        q(colour, At(b, y0), At(d, y0), At(d, y1), At(b, y1));
        q(colour, At(d, y0), At(e, y0), At(e, y1), At(d, y1));
        q(colour, At(e, y0), At(a, y0), At(a, y1), At(e, y1));
    }

    private static Vector3 At(Vector2 plan, float y) => new(plan.X, y, plan.Y);

    private static void Quad(List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s,
        List<int> indices, Color color, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        int i0 = vertices.Count;
        vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
        for (int k = 0; k < 4; k++) { colors.Add(color); uvs.Add(Vector2.Zero); uv2s.Add(Vector2.Zero); }
        // the road material is cull_disabled, so winding only needs to be consistent
        indices.Add(i0); indices.Add(i0 + 1); indices.Add(i0 + 2);
        indices.Add(i0); indices.Add(i0 + 2); indices.Add(i0 + 3);
    }
}
