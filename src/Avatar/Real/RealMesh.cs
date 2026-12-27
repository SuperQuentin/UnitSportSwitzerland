using Godot;

namespace UnitSport.Avatar.Real;

/// <summary>What a vertex of a realistic figure is, for its shader (<c>CUSTOM1.w</c> = −kind; <c>shaders/common/real_person.gdshaderinc</c>).</summary>
public enum RealKind
{
    /// <summary>x: metres to the garment's edge; y: how loose it hangs (folds); z: 0 trunk, 1 arm, 2 leg.</summary>
    Cloth = 10,
    /// <summary>The head's skin: x the vertex's column in the face's moves, y its rest normal (<c>RealBody.MoveMark</c>), z how much hair grows there; UV on the face's picture, UV2 the face (<c>RealBody.FaceCode</c>).</summary>
    Face = 11,
    Skin = 12,
    /// <summary>xyz: from the eye's middle over its radius. The colour is the iris.</summary>
    Eye = 13,
    /// <summary>Teeth and the inside of the mouth.</summary>
    Mouth = 14,
    /// <summary>The lashes (a card): as <see cref="Face"/>. The brows are drawn on the skin.</summary>
    Brow = 15,
    /// <summary>A hair card: x its picture's layer, y how near the roots.</summary>
    Hair = 16,
    /// <summary>x the light and dark of the shoe's picture there; z 1 on a shoe (UV its place on the foot, UV2 which shoe and its sole's colour), 0 on a boot's shaft.</summary>
    Shoe = 17,
    /// <summary>A helmet: y 0 lacquer, 1 its visor, 2 rubber and foam.</summary>
    Shell = 18,
}

/// <summary>A realistic figure standing at rest (author space, +Z forward), every vertex on up to four bones; three levels of triangles.</summary>
public sealed class RealMesh
{
    public readonly List<Vector3> P = new(), Nor = new();
    /// <summary>Linear, the cloth's finish in its alpha.</summary>
    public readonly List<Color> Col = new();
    public readonly List<Vector2> UV = new(), UV2 = new();
    public readonly List<Vector4> Mark = new();
    public readonly List<Bones4> Bones = new();
    public readonly List<int>[] Tri = [new(), new(), new()];
    public RealForm Form = null!;
    /// <summary>For the grip check only (null otherwise): the hand's part of the vertices on one, 0 the palm, 1-4 index to little finger, 5 the thumb.</summary>
    public Dictionary<int, int>? HandPart;

    public int Add(Vector3 p, Vector3 n, Color c, RealKind kind, Vector3 mark, in Bones4 b, Vector2 uv = default, Vector2 uv2 = default)
    {
        P.Add(p); Nor.Add(n); Col.Add(c); UV.Add(uv); UV2.Add(uv2); Bones.Add(b);
        Mark.Add(new Vector4(mark.X, mark.Y, mark.Z, -(int)kind));
        return P.Count - 1;
    }

    /// <summary>The edge length each level is drawn from (<see cref="Mesh.ArrayType"/>'s levels of detail): about 12 and 35 m on a full screen.</summary>
    public static readonly float[] Edge = [0f, 0.0125f, 0.036f];

    /// <summary>
    /// The way up along the surface: what the shader turns a face's moves by. It works the same one out from the rest normal
    /// (<c>rp_tangent</c>, <c>shaders/common/real_person.gdshaderinc</c>): change both together.
    /// </summary>
    public static Vector3 Tangent(Vector3 n)
    {
        var u = Mathf.Abs(n.Y) < 0.9f ? Vector3.Up : Vector3.Back;
        return (u - n * n.Dot(u)).Normalized();
    }

    /// <summary>The finest level that has triangles.</summary>
    public int First => Tri[0].Count > 0 ? 0 : Tri[1].Count > 0 ? 1 : 2;
}

/// <summary>Up to four bones and their weights, the heaviest first.</summary>
public struct Bones4
{
    public int A, B, C, D;
    public float Wa, Wb, Wc, Wd;

    public static Bones4 One(int bone) => new() { A = bone, Wa = 1f };

    public void Add(int bone, float w)
    {
        if (w <= 1e-4f) return;
        if (Wa > 0f && A == bone) { Wa += w; return; }
        if (Wb > 0f && B == bone) { Wb += w; return; }
        if (Wc > 0f && C == bone) { Wc += w; return; }
        if (Wd > 0f && D == bone) { Wd += w; return; }
        if (Wa == 0f) { A = bone; Wa = w; }
        else if (Wb == 0f) { B = bone; Wb = w; }
        else if (Wc == 0f) { C = bone; Wc = w; }
        else if (Wd == 0f) { D = bone; Wd = w; }
        else if (w > Mathf.Min(Mathf.Min(Wa, Wb), Mathf.Min(Wc, Wd)))
        {
            float m = Mathf.Min(Mathf.Min(Wa, Wb), Mathf.Min(Wc, Wd));
            if (Wa == m) { A = bone; Wa = w; } else if (Wb == m) { B = bone; Wb = w; } else if (Wc == m) { C = bone; Wc = w; } else { D = bone; Wd = w; }
        }
    }

    public Bones4 Normalised()
    {
        float s = Wa + Wb + Wc + Wd;
        if (s <= 1e-6f) return One(0);
        var o = this;
        o.Wa /= s; o.Wb /= s; o.Wc /= s; o.Wd /= s;
        return o;
    }

    public static Bones4 Mix(in Bones4 a, in Bones4 b, float t)
    {
        var o = new Bones4();
        o.Add(a.A, a.Wa * (1 - t)); o.Add(a.B, a.Wb * (1 - t)); o.Add(a.C, a.Wc * (1 - t)); o.Add(a.D, a.Wd * (1 - t));
        o.Add(b.A, b.Wa * t); o.Add(b.B, b.Wb * t); o.Add(b.C, b.Wc * t); o.Add(b.D, b.Wd * t);
        return o.Normalised();
    }
}

/// <summary>
/// How far a realistic figure's dressed surface is from its bones, so that what is laid on it (a collar, a belt, a badge, a skirt, a hat)
/// sits on the real surface: rings round the trunk, the arm, the leg and the head, cut from the figure's own mesh at rest.
/// </summary>
public sealed class RealForm
{
    public const int TrunkRings = 33, Round = 24, LimbRings = 21, LimbRound = 12, HeadRings = 19;
    /// <summary>The trunk's rings, spine 0 to 4, angle 0 at the figure's left (+X), a quarter turn the front.</summary>
    public readonly float[,] Trunk = new float[TrunkRings, Round];
    /// <summary>The limbs' rings, limb parameter 0 to 2, angle 0 outward (+X on the +X side), a quarter turn the front.</summary>
    public readonly float[,] Arm = new float[LimbRings, LimbRound], Leg = new float[LimbRings, LimbRound];
    /// <summary>The bald head's rings from the chin to the crown.</summary>
    public readonly float[,] Head = new float[HeadRings, Round];
    /// <summary>Heights over the head's base, metres: the chin, the eyes, the crown; the ear's middle (x, y, z from the base).</summary>
    public float Chin, Eyes, Crown;
    public Vector3 Ear;
    /// <summary>How thick the hair lies over the ears and on the crown.</summary>
    public float HairSide, HairTop;
    public float Neck;

    private static float At(float[,] t, float row, float angle)
    {
        int rows = t.GetLength(0), cols = t.GetLength(1);
        row = Mathf.Clamp(row, 0f, rows - 1.001f);
        float a = Mathf.PosMod(angle, Mathf.Tau) / Mathf.Tau * cols;
        int r = (int)row, c = (int)a % cols, c1 = (c + 1) % cols;
        float fr = row - r, fa = a - (int)a;
        return Mathf.Lerp(Mathf.Lerp(t[r, c], t[r, c1], fa), Mathf.Lerp(t[r + 1, c], t[r + 1, c1], fa), fr);
    }

    public float TrunkAt(float s, float angle) => At(Trunk, s * (TrunkRings - 1) / 4f, angle);
    public float LimbAt(bool arm, float t, float angle) => At(arm ? Arm : Leg, t * (LimbRings - 1) / 2f, angle);

    /// <summary>The mean radius of a limb at <paramref name="t"/>.</summary>
    public float LimbRadius(bool arm, float t)
    {
        float s = 0f;
        for (int k = 0; k < LimbRound; k++) s += LimbAt(arm, t, Mathf.Tau * k / LimbRound);
        return s / LimbRound;
    }

    /// <summary>The classic head's profile height (chin −0.022, eyes 0.100, crown 0.250) as this head's, metres over its base.</summary>
    public float HeadY(float y) => y <= 0.1f ? Mathf.Lerp(Chin, Eyes, (y + 0.022f) / 0.122f) : Mathf.Lerp(Eyes, Crown, (y - 0.1f) / 0.15f);

    /// <summary>The head's radius at a classic profile height.</summary>
    public float HeadAt(float y, float angle)
    {
        float over = Mathf.Max(y - 0.250f, 0f);
        return At(Head, (HeadY(y) - Chin) / (Crown - Chin) * (HeadRings - 1), angle) - over * 0.5f;
    }
}
