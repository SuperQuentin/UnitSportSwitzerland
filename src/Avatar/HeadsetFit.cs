using System.Runtime.CompilerServices;
using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// How a pair of headphones sits on a figure's head (#2342): the cups' line over the head's base (<paramref name="Centre"/>, in the head's own frame, m: X its side, Y up,
/// −Z the way it faces), half the width between the cups, how far the band's top stands off that line, and how far the band leans back from straight over the crown (rad).
/// </summary>
public readonly record struct HeadsetFit(Vector3 Centre, float Half, float Rise, float Tilt)
{
    /// <summary>The cups' size against a plain head's: a fursuit's head is twice as big, and so are the cups on it.</summary>
    public float Size => Mathf.Clamp(Half / 0.105f, 0.9f, 2.6f);

    public HeadsetFit Lerp(in HeadsetFit to, float u) =>
        new(Centre.Lerp(to.Centre, u), Mathf.Lerp(Half, to.Half, u), Mathf.Lerp(Rise, to.Rise, u), Mathf.Lerp(Tilt, to.Tilt, u));

    /// <summary>The band is an arch flatter than an ellipse: |x|^n + y^n = 1.</summary>
    public const float Arch = 2.6f;

    // how far the band may lean back, a degree of it costing this much of the head's size: it goes over the crown unless something tall stands there
    private const float LeanCost = 0.0012f;

    private static readonly ConditionalWeakTable<FigureSkin, object> Known = new();

    /// <summary>
    /// The fit on a look's head, measured on its mesh at rest (once per look): where the head, its hair, fur and ears, and a hat on it cross the plane of the band. It leans
    /// back until nothing tall is in its way, so with a wide hat it passes behind the head under the brim; ears stand before it.
    /// </summary>
    public static HeadsetFit Of(FigureSkin skin) => (HeadsetFit)Known.GetValue(skin, s => Measure(s));

    /// <summary>A figure's head in its own space, unscaled: <see cref="Centre"/> is in this frame.</summary>
    public static Transform3D HeadOf(SkinnedFigure figure) => new(figure.HeadPose.Basis.Orthonormalized(), figure.HeadPose.Origin);

    private static HeadsetFit Measure(FigureSkin skin)
    {
        var turn = new Transform3D(new Basis(Vector3.Up, Mathf.Pi), Vector3.Zero);
        var rest = turn * skin.BindInverse[HumanMeshBuilder.BoneHead].AffineInverse() * turn;
        var shape = skin.Body.Shape;
        float k = shape.Head * rest.Basis.Y.Length() / 0.19f, vs = shape.Fur switch { 1 => 0.92f, 2 => 1.14f, _ => 1f };
        // over a plain head's ears; over a suit's cheek fluff
        var centre = new Vector3(0, (shape.Fur > 0 ? 0.130f * vs : 0.095f) * k, 0.004f * k);
        float bare = shape.Fur switch { 1 => 0.131f, 2 => 0.144f, 3 => 0.118f, _ => 0.087f } * k;
        var into = new Transform3D(rest.Basis.Orthonormalized(), rest.Origin).AffineInverse();
        var tris = Triangles(skin.Mesh, into);

        float half = bare;
        foreach (var p in Section(tris, centre, 0f, 0.03f * k))
            if (Mathf.Abs(p.Y) < 0.035f * k) half = Mathf.Max(half, Mathf.Abs(p.X));
        // a hanging ear or long hair stands out farther than cups are ever pulled: they press on it
        half = Mathf.Min(half, bare + 0.03f * k) + 0.004f * k;

        float best = float.MaxValue, rise = 0, tilt = 0;
        for (int deg = 0; deg <= 110; deg += 10)
        {
            float lean = Mathf.DegToRad(deg), need = 0.10f * k;
            bool across = false;   // something stands out past the head just there, a hat's brim: the band's legs would go through it
            foreach (var p in Section(tris, centre, lean, 0.016f * k))
            {
                float x = Mathf.Abs(p.X) / half;
                across |= x > 1.15f && p.Y > 0.02f * k && p.Y < 0.12f * k;
                if (p.Y <= 0 || x > 0.75f) continue;   // farther out the arch comes down steeply: hair there is pressed flat
                need = Mathf.Max(need, p.Y / Mathf.Pow(1f - Mathf.Pow(x, Arch), 1f / Arch));
            }
            float cost = need + deg * LeanCost * k + (across ? 0.15f * k : 0f);
            if (cost < best) (best, rise, tilt) = (cost, need + 0.010f * k, lean);
        }
        return new HeadsetFit(centre, half, rise, tilt);
    }

    /// <summary>The mesh's triangles that hang on the head's bone, in the head's frame.</summary>
    private static List<Vector3> Triangles(ArrayMesh mesh, Transform3D into)
    {
        var list = new List<Vector3>();
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
        {
            var arrays = mesh.SurfaceGetArrays(s);
            if (arrays.Count == 0 || arrays[(int)Mesh.ArrayType.Bones].VariantType == Variant.Type.Nil) continue;
            var v = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var bones = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
            var weights = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
            var index = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            int n = index.Length > 0 ? index.Length : v.Length;
            int At(int i) => index.Length > 0 ? index[i] : i;
            bool Head(int i) => bones[i * 4] == HumanMeshBuilder.BoneHead && weights[i * 4] > 0.5f;
            for (int t = 0; t + 2 < n; t += 3)
            {
                int a = At(t), b = At(t + 1), c = At(t + 2);
                if (!Head(a) || !Head(b) || !Head(c)) continue;
                list.Add(into * v[a]);
                list.Add(into * v[b]);
                list.Add(into * v[c]);
            }
        }
        return list;
    }

    /// <summary>Where the triangles cross a slab <paramref name="wide"/> to each side of the band's plane, as (across the head, out along the band's lean).</summary>
    private static IEnumerable<Vector2> Section(List<Vector3> tris, Vector3 centre, float lean, float wide)
    {
        var (sn, cs) = Mathf.SinCos(lean);
        var up = new Vector3(0, cs, sn);
        var normal = new Vector3(0, -sn, cs);
        const int along = 6;
        for (int t = 0; t < tris.Count; t += 3)
            for (int o = -1; o <= 1; o++)
            {
                // where one of three planes cuts the triangle: a stretch from edge to edge, taken in steps (a hat's brim is a few large ones)
                Vector2 from = default;
                int cuts = 0;
                for (int e = 0; e < 3; e++)
                {
                    var p = tris[t + e] - centre;
                    var q = tris[t + (e + 1) % 3] - centre;
                    float dp = normal.Dot(p) - o * wide, dq = normal.Dot(q) - o * wide;
                    if (dp * dq >= 0) continue;
                    var x = p.Lerp(q, dp / (dp - dq));
                    var cut = new Vector2(x.X, up.Dot(x));
                    if (cuts++ == 0) { from = cut; continue; }
                    for (int i = 0; i <= along; i++) yield return from.Lerp(cut, i / (float)along);
                    break;
                }
            }
    }
}
