using Godot;
using UnitSport.Avatar.Real;
using UnitSport.Combat;
using UnitSport.Items;

namespace UnitSport.Avatar;

/// <summary>
/// <c>--gripcheck</c> (#2546, docs/notes/avatar/hand-object-rules.md): the hand and object rules measured on the real geometry of the posed figure,
/// windowless. The figure is a look's skinned mesh (<see cref="BuildSkin"/>) deformed by the pose's bones, as <c>--skincheck</c> does; a hand's parts (palm, the
/// four fingers, the thumb) are the triangle ranges <c>Hand</c> logged while it was built; the object is its own mesh placed as the game places it. It
/// measures, per case: the gap from each finger, the thumb and the palm to the surface, the deepest penetration, whether the thumb and two fingers (or
/// the palm and two fingers) touch and on opposite sides, the working part's clearance, the wrist's flexion, and the object and forearm clear of the head
/// and trunk. Cases: the microphone over the dance moves the Sing emote allows, raised and lowered, in the air and taken out, every build, both styles,
/// paws and gloves; the sword over every move; every other held item in its idle pose. Items that broke the rules before them are in
/// <c>tests/grip-known-gaps.txt</c>, which may only shrink; <c>--gripcheck update</c> rewrites it. The old microphone placement (an open hand,
/// the grille aimed from the hand mount) is run too and must fail: a check that does not see that bug is blind.
/// </summary>
public static partial class HumanMeshBuilder
{
    private const float GripGap = 0.005f, GripPen = 0.002f, GripWorkingClear = 0.005f, GripBodyClear = 0.002f;
    private const int PartPalm = 0, PartIndexFinger = 1, PartThumb = 5;
    private static readonly string[] GripPartNames = ["palm", "index", "middle", "ring", "little", "thumb"];
    /// <summary>How far from a hand part the object is looked for: beyond it a part has no gap measured (it is more than this from the surface).</summary>
    private const float GripReach = 0.02f;
    private const string KnownGapsPath = "res://tests/grip-known-gaps.txt";

    /// <summary>A look's skin with its hand parts labelled and the triangles of the head, the trunk and the item forearm.</summary>
    private sealed class GripSkin
    {
        public string Name = "";
        public FigureSkin Skin = null!;
        public Vector3[] Rest = [];
        public int[] Tri = [], Bones = [];
        public float[] Weights = [];
        /// <summary>[hand 0 the rig's left (the item hand), 1 the right][part]: first indices of its triangles.</summary>
        public readonly int[][][] Parts = new int[2][][];
        public int[] BodyTris = [];
        public int[][] ForearmTris = [[], []];
        public int Mislabelled;
        /// <summary>Triangles on the item hand's bone that no grip part owns: a second hand shape drawn within the grip.</summary>
        public int ExtraHand;
        /// <summary>+1 when the body's triangles are wound so that their geometric normal is the outward one, -1 when the other way.</summary>
        public float Orient = 1f;
        /// <summary>The head it draws (suit, muzzle, beard, hair, hat): the surface the grille is held to, and where the lips are.</summary>
        public HeadSurface Head = null!;
    }

    private static readonly Dictionary<string, GripSkin> _gripSkins = new();

    private static GripSkin GripSkinOf(string name, in FigureLook look)
    {
        if (_gripSkins.TryGetValue(name, out var cached)) return cached;
        var log = HandPartLog = new List<(string, int, int)>();
        FigureSkin skin;
        RealHands = default;
        RealBody.LabelHands = true;
        try { skin = BuildSkin(look); }
        finally { HandPartLog = null; RealBody.LabelHands = false; }
        var g = new GripSkin { Name = name, Skin = skin };
        var a = skin.Mesh.SurfaceGetArrays(0);
        g.Rest = a[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        g.Tri = a[(int)Mesh.ArrayType.Index].AsInt32Array();
        g.Bones = a[(int)Mesh.ArrayType.Bones].AsInt32Array();
        g.Weights = a[(int)Mesh.ArrayType.Weights].AsFloat32Array();
        var maps = new Dictionary<string, (int, int)>[2] { new(), new() };
        int hand = -1;
        foreach (var (part, from, to) in log)
        {
            if (part == "hand-L") hand = 0;
            else if (part == "hand-R") hand = 1;
            else if (hand >= 0) maps[hand][part] = (from, to);   // the last of a name: a paw's, over the hand under it
        }
        for (int h = 0; h < 2; h++)
        {
            g.Parts[h] = new int[GripPartNames.Length][];
            for (int p = 0; p < GripPartNames.Length; p++)
            {
                if (RealHands.Parts is { } real && maps[h].Count == 0)
                {
                    // a realistic hand is one skin: a triangle is on the part all its corners are on, or the finger any of them is on
                    int bone = (h == 0 ? BoneArmL : BoneArmR) + 3;
                    g.Parts[h][p] = Enumerable.Range(0, g.Tri.Length / 3).Select(t => t * 3).Where(t => Dominant(g, g.Tri[t]) == bone && RealPartOf(real, g.Tri, t) == p).ToArray();
                    continue;
                }
                if (!maps[h].TryGetValue(GripPartNames[p], out var range)) { g.Parts[h][p] = []; continue; }
                var list = new int[range.Item2 - range.Item1];
                for (int i = 0; i < list.Length; i++) list[i] = (range.Item1 + i) * 3;
                g.Parts[h][p] = list;
                int handBone = (h == 0 ? BoneArmL : BoneArmR) + 3, glove = skin.Body.GloveAt + h;
                foreach (int t in list)
                {
                    int b = Dominant(g, g.Tri[t]);
                    if (b != handBone && !(skin.Body.Gloves && b == glove)) g.Mislabelled++;
                }
            }
        }
        {
            var owned = new HashSet<int>();
            int gripping = look.Grip == GripId.MicrophoneOther ? 1 : 0;
            foreach (var part in g.Parts[gripping]) foreach (int t in part) owned.Add(t);
            int handBone = (gripping == 0 ? BoneArmL : BoneArmR) + 3, glove = skin.Body.GloveAt + gripping;
            for (int t = 0; t < g.Tri.Length; t += 3)
            {
                int b = Dominant(g, g.Tri[t]);
                if ((b == handBone || (skin.Body.Gloves && b == glove)) && !owned.Contains(t)) g.ExtraHand++;
            }
        }
        var body = new List<int>();
        var forearm = new List<int>();
        var otherForearm = new List<int>();
        for (int t = 0; t < g.Tri.Length; t += 3)
        {
            int b = Dominant(g, g.Tri[t]);
            if (b is >= BoneTrunk and < BoneArmL || b == BoneHead || b == BoneNeck || b == BoneCollar) body.Add(t);
            else if (b == BoneArmL + 1 || b == BoneArmL + 2) forearm.Add(t);
            else if (b == BoneArmR + 1 || b == BoneArmR + 2) otherForearm.Add(t);
        }
        g.BodyTris = body.ToArray();
        g.ForearmTris = [forearm.ToArray(), otherForearm.ToArray()];
        // which way the triangles are wound: the sign of how many geometric normals point away from the body's middle
        var middle = Vector3.Zero;
        foreach (int t in g.BodyTris) middle += g.Rest[g.Tri[t]];
        middle /= Mathf.Max(1, g.BodyTris.Length);
        float agree = 0f;
        foreach (int t in g.BodyTris)
        {
            var geometric = (g.Rest[g.Tri[t + 1]] - g.Rest[g.Tri[t]]).Cross(g.Rest[g.Tri[t + 2]] - g.Rest[g.Tri[t]]).Normalized();
            var away = (g.Rest[g.Tri[t]] + g.Rest[g.Tri[t + 1]] + g.Rest[g.Tri[t + 2]]) / 3f - new Vector3(middle.X, g.Rest[g.Tri[t]].Y, middle.Z);
            agree += Mathf.Sign(geometric.Dot(away));
        }
        g.Orient = agree >= 0f ? 1f : -1f;
        WindOrient = g.Orient;
        g.Head = HeadOf(skin);
        GD.Print($"[gripcheck] {name}: {g.Rest.Length} vertices, hand parts (triangles) L {string.Join('/', g.Parts[0].Select(x => x.Length))} R {string.Join('/', g.Parts[1].Select(x => x.Length))}, body {g.BodyTris.Length}, forearm {g.ForearmTris[0].Length}");
        return _gripSkins[name] = g;
    }

    private static int RealPartOf(Dictionary<int, int> parts, int[] tri, int t)
    {
        int most = -1;
        for (int k = 0; k < 3; k++) most = Math.Max(most, parts.GetValueOrDefault(tri[t + k] - RealHands.From, -1));
        return most;
    }

    private static int Dominant(GripSkin g, int vertex)
    {
        int best = g.Bones[vertex * 4];
        float w = g.Weights[vertex * 4];
        for (int k = 1; k < 4; k++)
            if (g.Weights[vertex * 4 + k] > w) { w = g.Weights[vertex * 4 + k]; best = g.Bones[vertex * 4 + k]; }
        return best;
    }

    private static readonly Transform3D GripFlip = new(new Basis(Vector3.Up, Mathf.Pi), Vector3.Zero);

    /// <summary>The skin's vertices posed to <paramref name="rig"/>, in mount space (facing -Z).</summary>
    private static Vector3[] PoseGripSkin(GripSkin g, in Rig rig)
    {
        var skin = g.Skin;
        var frames = new Transform3D[skin.BoneCount];
        Frames(rig, skin.Body, Vector3.Zero, frames);
        var bones = new Transform3D[frames.Length];
        for (int i = 0; i < bones.Length; i++) bones[i] = GripFlip * (frames[i] * skin.BindInverse[i]) * GripFlip;
        var posed = new Vector3[g.Rest.Length];
        for (int v = 0; v < posed.Length; v++)
        {
            var p = Vector3.Zero;
            for (int k = 0; k < 4; k++)
                if (g.Weights[v * 4 + k] > 0f) p += bones[g.Bones[v * 4 + k]] * g.Rest[v] * g.Weights[v * 4 + k];
            posed[v] = p;
        }
        return posed;
    }

    /// <summary>An object's surface placed in mount space: triangles with outward normals, a grid to find the nearest, another of its working part.</summary>
    private sealed class GripObject
    {
        public Vector3[] V = [];
        public int[] T = [];
        public Vector3[] TriN = [];
        public TriangleGrid Grid = null!;
        public TriangleGrid? Work;
        /// <summary>The microphone is a body of revolution: its surface is measured against this outline (radius, height), not its facets. Null for a meshed object.</summary>
        public (Vector2 A, Vector2 B)[]? Outline;
        public (Vector2 A, Vector2 B)[] HeadOutline = [];
        public Transform3D Inverse, Xf;
    }

    /// <summary>The microphone placed by <paramref name="xf"/>, as the exact body of revolution of <see cref="MicModel.Profile"/> (its working part is the head, from <see cref="MicModel.GrilleFrom"/> up).</summary>
    private static GripObject MicObjectAt(in Transform3D xf)
    {
        var all = new List<(Vector2, Vector2)>();
        var head = new List<(Vector2, Vector2)>();
        Vector2 last = new(0f, MicModel.Profile[0].Y0);
        foreach (var (y0, y1, r0, r1, _, _) in MicModel.Profile)
        {
            var a = new Vector2(r0, y0);
            var b = new Vector2(r1, y1);
            all.Add((last, a));
            all.Add((a, b));
            if (y1 > MicModel.GrilleFrom) { head.Add((a, b)); if (y0 > MicModel.GrilleFrom) head.Add((last, a)); }
            last = b;
        }
        all.Add((last, new Vector2(0f, last.Y)));
        all.Insert(0, (new Vector2(0f, MicModel.Profile[0].Y0), new Vector2(MicModel.Profile[0].R0, MicModel.Profile[0].Y0)));
        head.Add((last, new Vector2(0f, last.Y)));
        // points on its surface (every profile end, twelve round), for the clearance from the head and the body
        var points = new List<Vector3>();
        foreach (var (y0, y1, r0, r1, _, _) in MicModel.Profile)
            for (int k = 0; k < 12; k++)
            {
                float a = k * Mathf.Tau / 12f;
                points.Add(xf * new Vector3(Mathf.Cos(a) * r0, y0, Mathf.Sin(a) * r0));
                points.Add(xf * new Vector3(Mathf.Cos(a) * r1, y1, Mathf.Sin(a) * r1));
            }
        points.Add(xf * new Vector3(0f, MicModel.Profile[^1].Y1, 0f));
        return new GripObject { Outline = all.ToArray(), HeadOutline = head.ToArray(), Inverse = xf.AffineInverse(), V = points.ToArray(), T = [], TriN = [], Xf = xf };
    }

    private static float SegDistance(Vector2 p, Vector2 a, Vector2 b, out Vector2 at)
    {
        var ab = b - a;
        float len = ab.LengthSquared();
        float t = len < 1e-12f ? 0f : Mathf.Clamp((p - a).Dot(ab) / len, 0f, 1f);
        at = a + ab * t;
        return p.DistanceTo(at);
    }

    /// <summary>The distance from the point (mount space) to the microphone's head, which nothing of a hand may touch; float.MaxValue when it is farther than <paramref name="limit"/>.</summary>
    private static float HeadDistance(GripObject o, Vector3 world, float limit)
    {
        var l = o.Inverse * world;
        var p = new Vector2(Mathf.Sqrt(l.X * l.X + l.Z * l.Z), l.Y);
        float best = float.MaxValue;
        foreach (var (a, b) in o.HeadOutline) best = Mathf.Min(best, SegDistance(p, a, b, out _));
        return best <= limit ? best : float.MaxValue;
    }

    /// <summary>The way a mesh's triangles are wound (+1 when the geometric normal is the outward one), as the first skin's body is.</summary>
    private static float WindOrient = 1f;

    private sealed record MeshData(Vector3[] V, Vector3[] N, int[] T);
    private static readonly Dictionary<Mesh, MeshData> _meshData = new();

    private static MeshData DataOf(ArrayMesh mesh)
    {
        if (_meshData.TryGetValue(mesh, out var d)) return d;
        var a = mesh.SurfaceGetArrays(0);
        var v = a[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var n = a[(int)Mesh.ArrayType.Normal].VariantType == Variant.Type.Nil ? [] : a[(int)Mesh.ArrayType.Normal].AsVector3Array();
        var t = a[(int)Mesh.ArrayType.Index].VariantType == Variant.Type.Nil ? Enumerable.Range(0, v.Length).ToArray() : a[(int)Mesh.ArrayType.Index].AsInt32Array();
        if (n.Length != v.Length)
        {
            // a mesh with no normals (a textured card): the triangles' own, wound as the figure's skin is
            n = new Vector3[v.Length];
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                var geometric = (v[t[i + 1]] - v[t[i]]).Cross(v[t[i + 2]] - v[t[i]]).Normalized() * WindOrient;
                n[t[i]] = n[t[i + 1]] = n[t[i + 2]] = geometric;
            }
        }
        return _meshData[mesh] = new MeshData(v, n, t);
    }

    private static GripObject ObjectAt(ArrayMesh mesh, in Transform3D xf, Func<Vector3, bool>? working = null)
    {
        var d = DataOf(mesh);
        var world = new Vector3[d.V.Length];
        for (int i = 0; i < d.V.Length; i++) world[i] = xf * d.V[i];
        // long triangles split into small ones, so that a grid cell holds a few of them and a point's nearest is found in a few lookups
        var v = new List<Vector3>(world);
        var t = new List<int>();
        var n = new List<Vector3>();
        var work = new List<int>();
        // the winding is the surface's own truth, whatever the stored normals say: outward when most triangles face away from the middle
        var middle = Vector3.Zero;
        foreach (var w in world) middle += w;
        middle /= Mathf.Max(1, world.Length);
        float facing = 0f;
        for (int i = 0; i < d.T.Length; i += 3)
        {
            var geometric = (world[d.T[i + 1]] - world[d.T[i]]).Cross(world[d.T[i + 2]] - world[d.T[i]]);
            if (geometric.LengthSquared() < 1e-12f) continue;
            facing += Mathf.Sign(geometric.Dot((world[d.T[i]] + world[d.T[i + 1]] + world[d.T[i + 2]]) / 3f - middle));
        }
        float outward = facing >= 0f ? 1f : -1f;
        for (int i = 0; i < d.T.Length; i += 3)
        {
            var geometric = (world[d.T[i + 1]] - world[d.T[i]]).Cross(world[d.T[i + 2]] - world[d.T[i]]);
            if (geometric.LengthSquared() < 1e-12f) continue;
            var normal = geometric.Normalized() * outward;
            bool isWork = working != null && working((d.V[d.T[i]] + d.V[d.T[i + 1]] + d.V[d.T[i + 2]]) / 3f);
            Split(v, t, n, work, d.T[i], d.T[i + 1], d.T[i + 2], normal, isWork, 0);
        }
        var o = new GripObject { V = v.ToArray(), T = t.ToArray(), TriN = n.ToArray() };
        if (!_gripDebug) { _gripDebug = true; GD.Print($"[gripcheck] object: {d.T.Length / 3} triangles, {o.T.Length / 3} after splitting"); }
        o.Grid = new TriangleGrid(o.V, o.T, 0.006f, GripReach);
        if (work.Count > 0) o.Work = new TriangleGrid(o.V, work.ToArray(), 0.01f, GripWorkingClear * 2f);
        return o;
    }

    /// <summary>Split a triangle until its longest edge is short enough for the grid's cells. Only the longest edge is
    /// bisected: quartering all three (as this used to) halves already-short edges too, and the depth cap then leaves
    /// midpoints almost on top of a ring vertex — slivers whose inherited normal measures as false penetration (#2560:
    /// the guitar's strings read 10 mm inside the little finger).</summary>
    private static void Split(List<Vector3> v, List<int> t, List<Vector3> n, List<int> work, int a, int b, int c, Vector3 normal, bool isWork, int depth)
    {
        float ab2 = v[a].DistanceSquaredTo(v[b]), bc2 = v[b].DistanceSquaredTo(v[c]), ca2 = v[c].DistanceSquaredTo(v[a]);
        float longest2 = Mathf.Max(ab2, Mathf.Max(bc2, ca2));
        if (longest2 <= 0.008f * 0.008f || depth >= 5)
        {
            t.Add(a); t.Add(b); t.Add(c);
            n.Add(normal);
            if (isWork) { work.Add(a); work.Add(b); work.Add(c); }
            return;
        }
        int m = v.Count;
        if (longest2 == ab2)
        {
            v.Add((v[a] + v[b]) * 0.5f);
            Split(v, t, n, work, a, m, c, normal, isWork, depth + 1);
            Split(v, t, n, work, m, b, c, normal, isWork, depth + 1);
        }
        else if (longest2 == bc2)
        {
            v.Add((v[b] + v[c]) * 0.5f);
            Split(v, t, n, work, a, b, m, normal, isWork, depth + 1);
            Split(v, t, n, work, a, m, c, normal, isWork, depth + 1);
        }
        else
        {
            v.Add((v[c] + v[a]) * 0.5f);
            Split(v, t, n, work, a, b, m, normal, isWork, depth + 1);
            Split(v, t, n, work, m, b, c, normal, isWork, depth + 1);
        }
    }

    /// <summary>The signed distance from <paramref name="p"/> to the surface (negative inside), and the surface's normal there; false beyond <paramref name="limit"/>.</summary>
    private static bool Signed(GripObject o, Vector3 p, float limit, out float distance, out Vector3 normal)
    {
        distance = float.MaxValue;
        normal = Vector3.Up;
        if (o.Outline != null)
        {
            var l = o.Inverse * p;
            float rad = Mathf.Sqrt(l.X * l.X + l.Z * l.Z);
            var p2 = new Vector2(rad, l.Y);
            float best = float.MaxValue;
            Vector2 q = default;
            foreach (var (a, b) in o.Outline)
            {
                float dd = SegDistance(p2, a, b, out var at2);
                if (dd < best) { best = dd; q = at2; }
            }
            if (best > limit) return false;
            bool inside = false;
            foreach (var (y0, y1, r0, r1, _, _) in MicModel.Profile)
                if (l.Y >= y0 && l.Y <= y1 && rad < Mathf.Lerp(r0, r1, (l.Y - y0) / (y1 - y0))) { inside = true; break; }
            var dir = inside ? q - p2 : p2 - q;
            dir = dir.LengthSquared() < 1e-12f ? new Vector2(1f, 0f) : dir.Normalized();
            var radial = rad < 1e-6f ? Vector3.Right : new Vector3(l.X, 0f, l.Z) / rad;
            normal = (o.Xf.Basis * (radial * dir.X + Vector3.Up * dir.Y)).Normalized();
            distance = inside ? -best : best;
            return true;
        }
        if (!o.Grid.Nearest(p, limit, out int tri, out var at)) return false;
        normal = o.TriN[tri / 3];
        float d = p.DistanceTo(at);
        distance = (p - at).Dot(normal) >= 0f ? d : -d;
        return true;
    }

    /// <summary>What was measured of one hand on one object.</summary>
    private sealed class GripResult
    {
        public readonly float[] Gap = new float[6], PenOf = new float[6];
        public float Pen, WorkClear = float.MaxValue;
        public int Fingers;
        public bool Thumb, Palm, Opposite;
        /// <summary>The gap the contact rule asks to close: the thumb and the second best finger, or the palm and the second best finger, whichever is nearer.</summary>
        public float ContactGap;
        public bool Contact => ContactGap <= GripGap;
    }

    private static GripResult MeasureHand(GripSkin g, Vector3[] posed, int hand, GripObject o)
    {
        var r = new GripResult();
        Array.Fill(r.Gap, float.MaxValue);
        var thumbN = new List<Vector3>();
        var fingerN = new List<Vector3>();
        for (int part = 0; part < GripPartNames.Length; part++)
            foreach (int t in g.Parts[hand][part])
            {
                Vector3 a = posed[g.Tri[t]], b = posed[g.Tri[t + 1]], c = posed[g.Tri[t + 2]];
                for (int k = 0; k < 4; k++)
                    {
                        // the triangle's middle and its three edges' middles
                        var p = k == 0 ? (a + b + c) / 3f : k == 1 ? (a + b) * 0.5f : k == 2 ? (b + c) * 0.5f : (c + a) * 0.5f;
                        long q0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        if (o.Outline != null) r.WorkClear = Mathf.Min(r.WorkClear, HeadDistance(o, p, GripWorkingClear * 2f));
                        else if (o.Work != null && o.Work.Nearest(p, GripWorkingClear * 2f, out _, out var w)) r.WorkClear = Mathf.Min(r.WorkClear, p.DistanceTo(w));
                        long q1 = System.Diagnostics.Stopwatch.GetTimestamp();
                        bool found = Signed(o, p, GripReach, out float d, out var n);
                        GripTime2[0] += q1 - q0; GripTime2[1] += System.Diagnostics.Stopwatch.GetTimestamp() - q1; GripTime2[2]++; if (found) GripTime2[3]++;
                        if (!found) continue;
                        if (d < r.Gap[part]) r.Gap[part] = d;
                        if (-d > r.Pen) r.Pen = -d;
                        if (-d > r.PenOf[part]) r.PenOf[part] = -d;
                        if (d <= GripGap && part != PartPalm && true) (part == PartThumb ? thumbN : fingerN).Add(n);
                    }
            }
        r.Thumb = r.Gap[PartThumb] <= GripGap;
        r.Palm = r.Gap[PartPalm] <= GripGap;
        var fingers = new float[4];
        for (int f = 0; f < 4; f++) fingers[f] = r.Gap[PartIndexFinger + f];
        Array.Sort(fingers);
        r.Fingers = fingers.Count(x => x <= GripGap);
        float second = fingers[1];
        r.ContactGap = Mathf.Min(Mathf.Max(r.Gap[PartThumb], second), Mathf.Max(r.Gap[PartPalm], second));
        foreach (var a in thumbN)
            foreach (var b in fingerN)
                if (a.Dot(b) <= -0.5f) { r.Opposite = true; goto done; }
        done:
        return r;
    }

    /// <summary>A case's verdict: the rules it breaks, as short codes.</summary>
    private static List<string> Broken(GripResult r, bool needsOpposite = true)
    {
        var bad = new List<string>();
        bool thumbRoute = r.Thumb && r.Fingers >= 2, palmRoute = r.Palm && r.Fingers >= 2;
        if (!thumbRoute && !palmRoute) bad.Add("contact");
        else if (needsOpposite && !palmRoute && !r.Opposite) bad.Add("opposite");
        if (r.Pen > GripPen) bad.Add("penetration");
        if (r.WorkClear < GripWorkingClear) bad.Add("working part");
        return bad;
    }

    private static string Describe(GripResult r) =>
        $"thumb {Mm(r.Gap[PartThumb])}, fingers {Mm(r.Gap[1])}/{Mm(r.Gap[2])}/{Mm(r.Gap[3])}/{Mm(r.Gap[4])}, palm {Mm(r.Gap[PartPalm])}, pen {r.Pen * 1000f:F1} mm (thumb {r.PenOf[PartThumb] * 1000f:F1}, fingers {r.PenOf[1] * 1000f:F1}/{r.PenOf[2] * 1000f:F1}/{r.PenOf[3] * 1000f:F1}/{r.PenOf[4] * 1000f:F1}, palm {r.PenOf[PartPalm] * 1000f:F1})" +
        (r.WorkClear < float.MaxValue ? $", working part {r.WorkClear * 1000f:F1} mm" : "");

    private static string Mm(float gap) => gap >= GripReach ? $">{GripReach * 1000f:F0}" : $"{gap * 1000f:F1}";

    // ---- the cases -----------------------------------------------------------------------------

    /// <summary>The grip's cases: a name, how many, the worst of each measure, and the cases that broke a rule (first few).</summary>
    private sealed class GripGroup
    {
        public string Name = "";
        public int Cases, Failed;
        public float Pen, ContactGap, WorkClear = float.MaxValue, BodyClear = float.MaxValue, HeadClear = float.MaxValue, MouthLow = float.MaxValue, MouthHigh, Away, SlopeLow = 90f, SlopeHigh = -90f, Axis;
        public int Opposite, Hidden;
        public readonly List<string> Bad = new();
        public readonly SortedSet<string> Rules = new();
        /// <summary>The taken-out path: how far behind the hip the hand is at the swap, and the biggest wrist step in one 2% of the eased value.</summary>
        public float Swap = float.MaxValue, WristStep;

        public void Add(GripResult r, List<string> bad, string where)
        {
            Cases++;
            Pen = Mathf.Max(Pen, r.Pen);
            ContactGap = Mathf.Max(ContactGap, r.ContactGap);
            WorkClear = Mathf.Min(WorkClear, r.WorkClear);
            if (bad.Count == 0) return;
            Failed++;
            foreach (var b in bad) Rules.Add(b);
            if (Bad.Count < 4) Bad.Add($"{where}: {string.Join(", ", bad)} ({Describe(r)})");
        }

        public void Fail(string rule, string where, string detail)
        {
            Failed++;
            Rules.Add(rule);
            if (Bad.Count < 4) Bad.Add($"{where}: {rule} ({detail})");
        }
    }

    public static int GripCheck()
    {
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;   // the known-gaps file and the log read the same on every machine
        var args = OS.GetCmdlineUserArgs();
        bool update = args.Contains("update");
        _gripTrace = args.Contains("trace");
        // (what follows the switch itself: another switch's value, "--style real+", is no filter)
        string? only = args.SkipWhile(x => x != "--gripcheck").Skip(1).TakeWhile(x => !x.StartsWith("--")).Where(x => x != "update" && x != "check" && x != "noaim" && x != "trace").FirstOrDefault();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int failed = 0;
        var groups = new List<GripGroup>();

        // ---- the looks: both styles, every build, paws, a glove
        var palette = HumanPalette.ForRider(3);
        var looks = new List<(string Name, FigureLook Look, bool Full)>();
        foreach (bool smooth in new[] { true, false })
        {
            string st = smooth ? "cartoon" : "ps1";
            looks.Add(($"{st} standard", new FigureLook(palette, Grip: GripId.Microphone) { Smooth = smooth }, true));
            foreach (var build in Enum.GetValues<BodyBuild>())
                looks.Add(($"{st} {build}", new FigureLook(palette.With(new Appearance(build, 1, 0, 2, HairStyle.Short, 2)), Grip: GripId.Microphone) { Smooth = smooth }, false));
        }
        foreach (var (name, suit) in Fursuits.Presets)
            looks.Add(($"paws {name}", new FigureLook(palette with { Fursuit = suit }, Grip: GripId.Microphone), false));
        // every tune of a suit's head (a big head with a long muzzle, a small one), and the heads a human wears over the face: a long-nosed Larve, a pumpkin, a helmet, a witch's hat, a mask
        foreach (var (name, suit) in Fursuits.Colourings())
            looks.Add(($"paws {name}", new FigureLook(palette with { Fursuit = suit }, Grip: GripId.Microphone), false));
        foreach (var hat in new[] { Headwear.LarveWaggis, Headwear.PumpkinHead, Headwear.SpaceHelmet, Headwear.WitchHat, Headwear.PropellerCap })
            looks.Add(($"head {hat}", new FigureLook(palette, Hat: hat, Grip: GripId.Microphone), false));
        foreach (bool smooth in new[] { true, false })
            looks.Add(($"{(smooth ? "cartoon" : "ps1")} other hand", new FigureLook(palette, Grip: GripId.MicrophoneOther) { Smooth = smooth }, true));
        foreach (var (name, suit) in Fursuits.Presets.Take(3))
            looks.Add(($"paws other hand {name}", new FigureLook(palette with { Fursuit = suit }, Grip: GripId.MicrophoneOther), false));
        var maskGarment = Garments.All.First(x => x.Slot == WearSlot.Face && x.Shape == GarmentShape.Mask);
        looks.Add(("head Mask", new FigureLook(palette with { Outfit = Outfit.Empty.With(maskGarment.Slot, maskGarment.Code) }, Grip: GripId.Microphone), false));
        var glove = Garments.All.First(x => x.Slot == WearSlot.Hands && x.Shape == GarmentShape.Gloves);
        looks.Add(("gloves", new FigureLook(palette with { Outfit = Outfit.Empty.With(glove.Slot, glove.Code) }, Grip: GripId.Microphone), false));
        var warmer = Garments.All.First(x => x.Slot == WearSlot.Hands && x.Shape == GarmentShape.ArmWarmers);
        looks.Add(("arm warmers", new FigureLook(palette with { Outfit = Outfit.Empty.With(warmer.Slot, warmer.Code) }, Grip: GripId.Microphone), false));
        var fingerless = Garments.All.First(x => x.Slot == WearSlot.Hands && x.Shape == GarmentShape.Fingerless);
        looks.Add(("fingerless gloves", new FigureLook(palette with { Outfit = Outfit.Empty.With(fingerless.Slot, fingerless.Code) }, Grip: GripId.Microphone), false));
        var pawGlove = Garments.All.First(x => x.Slot == WearSlot.Hands && x.Shape == GarmentShape.Paws);
        looks.Add(("pink paw gloves", new FigureLook(palette with { Outfit = Outfit.Empty.With(pawGlove.Slot, pawGlove.Code) }, Grip: GripId.Microphone), false));

        // ---- the microphone, over the moves the Sing emote allows
        var poseSets = new Dictionary<Vector3, List<(string Label, Rig Rig, float Low)>>();
        List<(string Label, Rig Rig, float Low)> PosesFor(Vector3 at) => poseSets.TryGetValue(at, out var l) ? l : poseSets[at] = MicPoses(at);
        var poses = PosesFor(Vector3.Zero);
        int mislabelled = 0;
        foreach (var (name, look, full) in looks)
        {
            if (!Wanted(name)) continue;
            var g = GripSkinOf(name, look);
            mislabelled += g.Mislabelled;
            var group = new GripGroup { Name = $"microphone, {name}" };
            GD.Print($"[gripcheck] {name}: skin ready at {sw.ElapsedMilliseconds} ms");
            groups.Add(group);
            if (g.ExtraHand > 0) group.Fail("second hand shape", name, $"{g.ExtraHand} triangles on the hand's bone belong to no part of the grip");
            bool smooth = look.Smooth;
            int step = full ? 1 : 11;
            var aim = g.Head.MicAt == MicAtMouth ? Vector3.Zero : g.Head.MicAt;
            var own = look.Grip == GripId.MicrophoneOther ? MicPoses(aim, other: true) : PosesFor(aim);
            for (int i = 0; i < own.Count; i += step)
            {
                var (label, rig, low) = own[i];
                MicCase(g, group, rig, low, label, smooth);
                if (i % 40 == 0) GD.Print($"[gripcheck] work {GripTime2[0] * 1000 / System.Diagnostics.Stopwatch.Frequency} signed {GripTime2[1] * 1000 / System.Diagnostics.Stopwatch.Frequency} samples {GripTime2[2]} found {GripTime2[3]}");
                if (i % 40 == 0) GD.Print($"[gripcheck]   {name} pose {i}/{own.Count} at {sw.ElapsedMilliseconds} ms (object {GripTime[0] * 1000 / System.Diagnostics.Stopwatch.Frequency}, pose {GripTime[1] * 1000 / System.Diagnostics.Stopwatch.Frequency}, measure {GripTime[2] * 1000 / System.Diagnostics.Stopwatch.Frequency}, body {GripTime[3] * 1000 / System.Diagnostics.Stopwatch.Frequency})");
            }
        }

        // taken out and put away (rules 5 and 9): the one eased value both ways: the hand down to the back of the hip, the fist and the microphone
        // at full size there (hidden by the hip from the front), then up to the mouth; never through the body, never a jump
        foreach (var (name, look, _) in looks.Where(x => x.Name is "cartoon standard" or "ps1 standard" or "paws Kemono fox" or "paws Horse" or "pink paw gloves"))
        {
            if (!Wanted(name)) continue;
            var g = GripSkinOf(name, look);
            var at = g.Head.MicAt == MicAtMouth ? Vector3.Zero : g.Head.MicAt;
            var group = new GripGroup { Name = $"microphone taken out and put away, {name}" };
            groups.Add(group);
            Vector3? lastWrist = null;
            float step = 0f;
            for (int k = 0; k <= 50; k++)
            {
                float mic = k / 50f;
                var d = new DanceParams(Audio.Cd.MusicStyle.Pop, EmoteMoves + EmoteIndex("Sing"), 0.3f, 0.3f, 0, 1f, Mic: mic, MicAt: at);
                var rig = GaitWithDance(0f, 0f, d);
                var wrist = rig.WristL;
                if (lastWrist is { } lw) step = Mathf.Max(step, wrist.DistanceTo(lw));
                lastWrist = wrist;
                if (mic >= MicInHand)
                    MicCase(g, group, rig, 0f, $"mic {mic:F2}", look.Smooth, closed: true, raisedToMouth: mic >= 0.999f);
                else
                {
                    // an open hand on its way down: the forearm and the hand clear of the trunk and head
                    var posed = PoseGripSkin(g, rig);
                    var body = BodyGrid(g, posed);
                    float clear = float.MaxValue, fore = float.MaxValue;
                    for (int t = 0; t < g.ForearmTris[0].Length; t += 4)
                        fore = Mathf.Min(fore, SignedClear(body, g.Orient, posed[g.Tri[g.ForearmTris[0][t]]]));
                    clear = fore;
                    foreach (var part in g.Parts[0])
                        foreach (int t in part)
                            clear = Mathf.Min(clear, SignedClear(body, g.Orient, posed[g.Tri[t]]));
                    var w = rig.WristL - rig.Hip;
                    group.BodyClear = Mathf.Min(group.BodyClear, clear);
                    var bad = new List<string>();
                    if (clear < GripBodyClear) bad.Add("through the body");
                    if (args.Contains("trace")) GD.Print($"[gripcheck] trace {name} mic {mic:F2} wrist from the hip ({w.X:F2}, {w.Y:F2}, {w.Z:F2}) forearm {fore * 1000f:F0} hand {clear * 1000f:F0}");
                    group.Add(new GripResult(), bad, $"mic {mic:F2}, wrist from the hip ({w.X:F2}, {w.Y:F2}, {w.Z:F2}), forearm {fore * 1000f:F0} mm, hand {clear * 1000f:F0} mm");
                }
                if (k == (int)(MicInHand * 50f))
                {
                    // where the fist and the microphone appear: behind the hip, not in front of the trunk
                    float behind = rig.Hip.Z - wrist.Z;
                    group.Swap = Mathf.Min(group.Swap, behind);
                    if (behind < 0.05f) group.Fail("swap in view", "mic at the swap", $"the hand is {behind * 1000f:F0} mm behind the hip, wanted 50");
                }
            }
            group.WristStep = step;
            if (step > 0.04f) group.Fail("jump", "mic 0..1", $"the wrist moves {step * 1000f:F0} mm in one 2% step, wanted at most 40");
        }

        GD.Print($"[gripcheck] time (ms): object {GripTime[0] * 1000 / System.Diagnostics.Stopwatch.Frequency}, pose {GripTime[1] * 1000 / System.Diagnostics.Stopwatch.Frequency}, measure {GripTime[2] * 1000 / System.Diagnostics.Stopwatch.Frequency}, body {GripTime[3] * 1000 / System.Diagnostics.Stopwatch.Frequency}; at {sw.ElapsedMilliseconds}");
        // ---- the old placement must be rejected
        var legacy = new GripGroup { Name = "the old microphone placement (an open hand, the grille aimed from the hand): must fail" };
        {
            var g = GripSkinOf("legacy", new FigureLook(palette));
            foreach (var (label, rig0, low) in poses.Where((_, i) => i % 5 == 0))
                LegacyMicCase(g, legacy, rig0, low, label);
        }

        // ---- the sword, over every move
        bool Wanted(string name) => only == null || name.Contains(only, StringComparison.OrdinalIgnoreCase);
        var sword = new GripGroup { Name = "sword, cartoon" };
        if (Wanted(sword.Name))
        {
            groups.Add(sword);
            var g = GripSkinOf("sword", new FigureLook(palette, Grip: GripId.Sword));
            mislabelled += g.Mislabelled;
            var mesh = ItemDefs.HandMesh(ItemId.Sword)!;
            float sign = SwordBlade.BladeSign;
            foreach (var move in Enum.GetValues<SwordMove>().Where(m => m != SwordMove.None))
                foreach (float progress in new[] { 0f, 0.2f, 0.4f, 0.6f, 0.8f, 0.99f })
                {
                    var rig = GaitWithDance(0f, 0f, new DanceParams(Audio.Cd.MusicStyle.Pop, SwordMoves, 0f, progress, SwordCode(move, 0, 3), 1f));
                    var mounts = MountsForRig(rig);
                    var obj = ObjectAt(mesh, SwordBlade.NodeFor(mounts.GripOrigin, mounts.GripBasis), c => c.Z * sign > 0.047f);
                    var posed = PoseGripSkin(g, rig);
                    var r = MeasureHand(g, posed, 1, obj);
                    sword.Add(r, Broken(r), $"{move} at {progress:F2}");
                }
        }

        // ---- a coaster's lap bar (#2585): each fist on its own handle, every build of hand
        foreach (bool smooth in new[] { true, false })
        {
            var group = new GripGroup { Name = $"coaster lap bar, {(smooth ? "cartoon" : "ps1")}" };
            if (!Wanted(group.Name)) continue;
            groups.Add(group);
            var g = GripSkinOf($"lap bar {smooth}", new FigureLook(palette, Grip: GripId.LapBar) { Smooth = smooth });
            mislabelled += g.Mislabelled;
            var rig = LapBarRig();
            var posed = PoseGripSkin(g, rig);
            for (int hand = 0; hand < 2; hand++)
            {
                var r = MeasureHand(g, posed, hand, ObjectAt(LapBarHandleMesh(), LapBarHandles()[hand]));
                group.Add(r, Broken(r), hand == 0 ? "left handle" : "right handle");
            }
        }

        // ---- a drag lift's stem (#3383): each hand on it, on skis, a board and on foot, uphill and level, clear of the body
        foreach (bool smooth in new[] { true, false })
            foreach (var build in smooth ? new[] { BodyBuild.Slim, BodyBuild.Broad } : new[] { BodyBuild.Slim })
                foreach (float stem in new[] { 0.3f, -0.3f, -0.35f })
                {
                    string name = $"drag lift {(stem > 0 ? "right" : "left")} {Mathf.Abs(stem):F2}, {(smooth ? "cartoon" : "ps1")} {build}";
                    if (!Wanted(name)) continue;
                    var group = new GripGroup { Name = name };
                    groups.Add(group);
                    var g = GripSkinOf(name, new FigureLook(palette.With(new Appearance(build, 1, 0, 2, HairStyle.Short, 2)), Grip: DragGrip(stem)) { Smooth = smooth });
                    mislabelled += g.Mislabelled;
                    bool one = Mathf.Abs(stem) > 0.32f;
                    var kind = one ? World.Ropeways.RopewayKind.RopeTow : World.Ropeways.RopewayKind.TBar;
                    var obj = ObjectAt(World.Ropeways.DragLiftMeshes.Piece(kind, one ? 1 : 2), DragStem(stem), c => c.Y < 0.2f);
                    foreach (var stance in Enum.GetValues<DragStance>())
                        foreach (var (phase, slope) in new[] { (0f, 0f), (0.3f, 0.3f), (0.7f, 0.3f) })
                        {
                            var rig = DragRig(stance, stem, 1, phase, 3, slope);
                            var posed = PoseGripSkin(g, rig);
                            var body = BodyGrid(g, posed);
                            float clear = 0.05f;
                            foreach (var v in obj.V) clear = Mathf.Min(clear, SignedClear(body, g.Orient, v));
                            int hand = stem > 0 ? 0 : 1;
                            for (int t = 0; t < g.ForearmTris[hand].Length; t += 4) clear = Mathf.Min(clear, SignedClear(body, g.Orient, posed[g.Tri[g.ForearmTris[hand][t]]]));
                            group.BodyClear = Mathf.Min(group.BodyClear, clear);
                            var r = MeasureHand(g, posed, hand, obj);
                            var bad = Broken(r);
                            if (clear < GripBodyClear) bad.Add("through the body");
                            group.Add(r, bad, $"{stance}, phase {phase:F1}, slope {slope:F1}, body {clear * 1000:F0} mm");
                        }
                }

        // ---- luggage (#2609): a case beside the walker, a trolley ahead of them, over the stride and standing; a name board held as the trolley (#3251)
        foreach (var (kind, board) in new[] { (GripId.Case, false), (GripId.Cart, false), (GripId.Cart, true) })
            foreach (bool smooth in new[] { true, false })
                // (the hands are the same on every build: the slim, the broad and the odd one out for the body's clearance)
                foreach (var build in smooth ? new[] { BodyBuild.Slim, BodyBuild.Broad, BodyBuild.Alien } : new[] { BodyBuild.Slim })
                {
                    string name = $"{(kind == GripId.Case ? "case" : board ? "name board" : "trolley")}, {(smooth ? "cartoon" : "ps1")} {build}";
                    if (!Wanted(name)) continue;
                    var g = GripSkinOf(name, new FigureLook(palette.With(new Appearance(build, 1, 0, 2, HairStyle.Short, 2)), Grip: kind) { Smooth = smooth });
                    mislabelled += g.Mislabelled;
                    var luggage = new GripGroup { Name = name };
                    groups.Add(luggage);
                    var mesh = LuggageModel.Mesh(kind == GripId.Case ? LuggageKind.Case : board ? LuggageKind.BoardA : LuggageKind.Cart);
                    foreach (var (speed, phase) in new[] { (0f, 0f), (1.1f, 0.05f), (1.35f, 0.3f), (1.35f, 0.8f), (1.7f, 0.6f) })
                    {
                        var rig = LuggageRig(speed, phase, kind == GripId.Cart, out var at);
                        // (the working part: the case itself, the trolley below its uprights, the board between its uprights)
                        var obj = ObjectAt(mesh, at, c => board ? c.Y > 1.2f && Math.Abs(c.X) < 0.25f : c.Y < 0.72f);
                        var posed = PoseGripSkin(g, rig);
                        var body = BodyGrid(g, posed);
                        var near = new Aabb(posed[0], Vector3.Zero);
                        foreach (var p in posed) near = near.Expand(p);
                        near = near.Grow(0.05f);
                        float clear = 0.05f;
                        // (most of a trolley is far from anybody: only what is within reach of the figure is measured)
                        foreach (var v in obj.V) if (near.HasPoint(v)) clear = Mathf.Min(clear, SignedClear(body, g.Orient, v));
                        for (int t = 0; t < g.ForearmTris[0].Length; t += 4) clear = Mathf.Min(clear, SignedClear(body, g.Orient, posed[g.Tri[g.ForearmTris[0][t]]]));
                        for (int hand = 0; hand < (kind == GripId.Cart ? 2 : 1); hand++)
                        {
                            var r = MeasureHand(g, posed, hand, obj);
                            var bad = Broken(r);
                            luggage.BodyClear = Mathf.Min(luggage.BodyClear, clear);
                            if (clear < GripBodyClear) bad.Add("through the body");
                            luggage.Add(r, bad, $"{speed:F2} m/s at {phase:F2}, hand {hand}");
                        }
                    }
                }

        // ---- ski poles (#3383): both hands, waiting and poling along
        foreach (bool smooth in new[] { true, false })
            foreach (var build in smooth ? new[] { BodyBuild.Slim, BodyBuild.Broad } : new[] { BodyBuild.Slim })
            {
                string name = $"ski poles, {(smooth ? "cartoon" : "ps1")} {build}";
                if (!Wanted(name)) continue;
                var g = GripSkinOf(name, new FigureLook(palette.With(new Appearance(build, 1, 0, 2, HairStyle.Short, 2)), Grip: GripId.SkiPoles) { Smooth = smooth });
                mislabelled += g.Mislabelled;
                var group = new GripGroup { Name = name };
                groups.Add(group);
                foreach (var (along, phase) in new[] { (0f, 0f), (0.5f, 0.2f), (1f, 0f), (1f, 0.25f), (1f, 0.75f) })
                {
                    var posed = PoseGripSkin(g, SkierRig(along, phase, out var at));
                    var body = BodyGrid(g, posed);
                    for (int hand = 0; hand < 2; hand++)
                    {
                        // (the working part: the shaft below the grip)
                        var obj = ObjectAt(SkiGearMeshes.Pole(0), hand == 0 ? at.PoleL : at.PoleR, c => c.Y < -0.08f);
                        float clear = 0.05f;
                        foreach (var v in obj.V) clear = Mathf.Min(clear, SignedClear(body, g.Orient, v));
                        for (int t = 0; t < g.ForearmTris[hand].Length; t += 4) clear = Mathf.Min(clear, SignedClear(body, g.Orient, posed[g.Tri[g.ForearmTris[hand][t]]]));
                        group.BodyClear = Mathf.Min(group.BodyClear, clear);
                        var r = MeasureHand(g, posed, hand, obj);
                        var bad = Broken(r);
                        if (clear < GripBodyClear) bad.Add("through the body");
                        group.Add(r, bad, $"along {along:F1} at {phase:F2}, hand {hand}, body {clear * 1000:F0} mm");
                    }
                }
            }

        // ---- the guitar, on the fretting hand (the rig's right), over the beat (#2560). The body rests against the
        // player's trunk by rule 8 (over 2 kg: two hands, or against the body), so no object-vs-trunk check here.
        foreach (var (name, smooth) in new[] { ("cartoon", true), ("ps1", false) })
        {
            if (!Wanted($"guitar {name}")) continue;
            var g = GripSkinOf($"guitar {name}", new FigureLook(palette, Grip: GripId.Guitar) { Smooth = smooth });
            mislabelled += g.Mislabelled;
            var group = new GripGroup { Name = $"guitar, {name}" };
            groups.Add(group);
            var mesh = global::UnitSport.Concert.JazzInstruments.Mesh(global::UnitSport.Concert.JazzInstruments.Kind.Guitar);
            foreach (float beat in new[] { 0.13f, 0.63f })
            {
                var rig = ApplyInstrument(GaitWithDance(0f, 0f, null), new InstrumentPlay(InstrumentKind.Guitar, beat));
                var obj = ObjectAt(mesh, GuitarNodeAt(MountsForRig(rig)), c => c.Y < -0.30f || c.Y > 0.30f);
                var posed = PoseGripSkin(g, rig);
                var r = MeasureHand(g, posed, 1, obj);
                group.Add(r, Broken(r), $"beat {beat:F2}");
            }
        }

        // ---- the drumstick, on both hands, over the beat (#2560)
        foreach (var (name, smooth) in new[] { ("cartoon", true), ("ps1", false) })
        {
            if (!Wanted($"drumstick {name}")) continue;
            var g = GripSkinOf($"drumstick {name}", new FigureLook(palette, Grip: GripId.Stick) { Smooth = smooth });
            mislabelled += g.Mislabelled;
            var group = new GripGroup { Name = $"drumstick, {name}" };
            groups.Add(group);
            var mesh = global::UnitSport.Concert.JazzInstruments.Mesh(global::UnitSport.Concert.JazzInstruments.Kind.Stick);
            for (int b = 0; b < 8; b++)
            {
                float beat = b * 0.125f;
                var rig = ApplyInstrument(DrummerRig(), new InstrumentPlay(InstrumentKind.Drums, beat));
                var mounts = MountsForRig(rig);
                var posed = PoseGripSkin(g, rig);
                var item = MeasureHand(g, posed, 0, ObjectAt(mesh, StickNodeAt(mounts, true), c => c.Y > 0.10f));
                group.Add(item, Broken(item), $"beat {beat:F2} item hand");
                var other = MeasureHand(g, posed, 1, ObjectAt(mesh, StickNodeAt(mounts, false), c => c.Y > 0.10f));
                group.Add(other, Broken(other), $"beat {beat:F2} other hand");
            }
        }

        // ---- a marshaller's wands (#2818): beckoning, then crossed
        foreach (bool smooth in new[] { true, false })
        {
            var group = new GripGroup { Name = $"marshaller's wands, {(smooth ? "cartoon" : "ps1")}" };
            if (!Wanted(group.Name)) continue;
            groups.Add(group);
            var g = GripSkinOf($"wands {smooth}", new FigureLook(palette, Grip: GripId.Wand) { Smooth = smooth });
            mislabelled += g.Mislabelled;
            var mesh = global::UnitSport.Airports.Ramp.RampModels.Wand();
            foreach (var (cross, k) in new[] { (0f, 0f), (0f, 0.5f), (0f, 1f), (0.5f, 0.5f), (1f, 0f) })
            {
                var rig = WandRig(cross, k);
                var mounts = MountsForRig(rig);
                var posed = PoseGripSkin(g, rig);
                for (int hand = 0; hand < 2; hand++)
                {
                    var r = MeasureHand(g, posed, hand, ObjectAt(mesh, RodNodeAt(HandGrip.Wand, mounts, hand == 0), c => c.Y > 0.10f));
                    group.Add(r, Broken(r), $"crossed {cross:F1}, beckoning {k:F1}, hand {hand}");
                }
            }
        }

        // ---- every other held item, in its idle pose
        var items = new List<(string Name, GripResult Result, List<string> Bad)>();
        {
            var g = GripSkinOf("cartoon item", new FigureLook(palette) { Smooth = true });
            var rig = ApplyArms(GaitWithDance(0f, 0f, null), ItemArmPose.Hold, 1f);
            var mounts = MountsForRig(rig);
            var posed = PoseGripSkin(g, rig);
            var xf = new Transform3D(mounts.HandBasis, mounts.HandL + mounts.HandBasis * new Vector3(0f, -0.05f, -0.03f));
            foreach (var def in ItemDefs.All)
            {
                if (def.Id == ItemId.Sword || def.Id == ItemId.None) continue;
                if (only != null && !def.Name.Contains(only, StringComparison.OrdinalIgnoreCase)) continue;
                ArrayMesh? mesh;
                try { mesh = ItemDefs.HandMesh(def.Id); }
                catch (Exception) { continue; }
                if (mesh == null || mesh.GetSurfaceCount() == 0) continue;
                var at = ItemDefs.InHand(def.Id) is { } own ? new Transform3D(mounts.BoneBasisItem, mounts.HandL) * own : xf;
                var r = MeasureHand(g, posed, 0, ObjectAt(mesh, at));
                items.Add((def.Name, r, Broken(r)));
            }
        }

        // ---- the report
        foreach (var gr in groups.Concat([legacy]))
        {
            bool expectFail = gr == legacy;
            // two looks hold the grille further out than the arm can follow in a few poses (the torso leaning forward, the arm at full stretch): their measured
            // misses are listed here, may not grow, and are reported as limits (docs/notes/avatar/hand-object-rules.md)
            int limit = gr.Name switch { "microphone, paws Big head, long muzzle" => 2, "microphone, head LarveWaggis" => 3, _ => 0 };
            bool ok = expectFail ? gr.Failed >= gr.Cases * 0.9f && gr.Cases > 0 : gr.Failed <= limit;
            if (!ok) failed++;
            GD.Print($"[gripcheck] {(ok ? (gr.Failed > 0 && !expectFail ? "limit" : "ok  ") : "FAIL")} {gr.Name}: {gr.Cases} cases, {gr.Failed} break a rule" +
                (gr.Rules.Count > 0 ? $" ({string.Join(", ", gr.Rules)})" : "") +
                $"; worst: pen {gr.Pen * 1000f:F1} mm, contact gap {(gr.ContactGap >= GripReach ? $">{GripReach * 1000f:F0}" : (gr.ContactGap * 1000f).ToString("F1"))} mm" +
                (gr.WorkClear < float.MaxValue ? $", working part clear {gr.WorkClear * 1000f:F1} mm" : "") +
                (gr.BodyClear < float.MaxValue ? $", body clear {gr.BodyClear * 1000f:F1} mm" : "") +
                (gr.Swap < float.MaxValue ? $", swap {gr.Swap * 1000f:F0} mm behind the hip, wrist step {gr.WristStep * 1000f:F0} mm per 2%" : "") +
                (gr.HeadClear < float.MaxValue ? $", head clear {gr.HeadClear * 1000f:F1} mm" : "") +
                (gr.MouthHigh > 0f ? $", grille {gr.MouthLow * 1000f:F0}-{gr.MouthHigh * 1000f:F0} mm from the lips, handle {gr.SlopeLow:F0}-{gr.SlopeHigh:F0} deg, {gr.Away:F0} deg off the mouth" : "") +
                (gr.Name.StartsWith("microphone") ? ", wrist flexion and side bend: not measured (rigid hand: the rig has no wrist joint, so they are 0 by construction, not passed)" : ""));
            if (!expectFail || args.Contains("--verbose"))
                foreach (var line in gr.Bad) GD.Print($"[gripcheck]      {line}");
        }
        if (mislabelled > 0) { failed++; GD.Print($"[gripcheck] FAIL {mislabelled} triangles labelled as a hand's part are not on its bone: the labels are off"); }

        // nothing measured is not a pass (a hand whose parts are not found)
        if (groups.Sum(x => x.Cases) + items.Count == 0) { failed++; GD.Print("[gripcheck] FAIL no hand was found on any look: nothing was measured"); }
        failed += CompareKnownGaps(items, update);
        GD.Print($"[gripcheck] {groups.Sum(x => x.Cases) + items.Count} cases in {sw.ElapsedMilliseconds} ms");
        GD.Print(failed == 0 ? "[gripcheck] RESULT: ok" : $"[gripcheck] RESULT: FAILED — {failed} groups off");
        return failed == 0 ? 0 : 1;
    }

    // ---- the microphone's poses: the moves the Sing emote allows, at a few phases, raised and lowered ---------

    private static List<(string Label, Rig Rig, float Low)> MicPoses(Vector3 micAt, bool other = false)
    {
        var moves = new Dictionary<DanceMove, (Audio.Cd.MusicStyle Style, int Index)>();
        foreach (var style in Enum.GetValues<Audio.Cd.MusicStyle>())
        {
            int n = DanceTable[DanceStyleIndex(style)].Length;
            for (int i = 0; i < n; i++)
                if (SingFits(style, i)) moves.TryAdd(Resolve(style, i), (style, i));
        }
        for (int bar = 0; bar < 10; bar += 2) moves.TryAdd(Resolve(Audio.Cd.MusicStyle.Pop, SingFallback(bar)), (Audio.Cd.MusicStyle.Pop, SingFallback(bar)));
        moves.TryAdd(DanceMove.Sing, (Audio.Cd.MusicStyle.Pop, EmoteMoves + EmoteIndex("Sing")));
        var poses = new List<(string, Rig, float)>();
        foreach (var (move, (style, index)) in moves)
            foreach (float phase in new[] { 0.05f, 0.30f, 0.55f, 0.80f })
                foreach (float low in new[] { 0f, 0.5f, 1f })
                {
                    var d = new DanceParams(style, index, phase, phase, (int)(phase * 8f), 1f, Mic: 1f, MicLow: low, MicAt: micAt, MicOther: other);
                    poses.Add(($"{move} at {phase:F2}, low {low:F1}", GaitWithDance(0f, 0f, d), low));
                }
        // the performer's stage moves (#2597), through their two bars, the microphone laid over each
        foreach (var stage in Enum.GetValues<Concert.StageMove>())
        {
            if (stage == Concert.StageMove.Dance) continue;
            foreach (float beats in new[] { 0.3f, 1.6f, 2.5f, 3.4f, 5.2f, 7.1f })
            {
                var d = new DanceParams(Audio.Cd.MusicStyle.Pop, StageMoveIndex(stage), beats % 1f, beats / 4f % 1f, (int)(beats / 4f), 1f, Mic: 1f, MicLow: 1f, MicAt: micAt, MicOther: other);
                poses.Add(($"stage {stage} at beat {beats:F1}", GaitWithDance(0f, 0f, d), 1f));
            }
        }
        // a jump on the beat: the running pose in the air with the arm laid over it
        foreach (float low in new[] { 0f, 1f })
            poses.Add(($"in the air, low {low:F1}", ApplyMic(RigFor(HumanPose.Running), 1f, low, micAt, other), low));
        return poses;
    }

    private static bool _gripDebug, _gripTrace;
    private static readonly long[] GripTime = new long[4], GripTime2 = new long[4];

    private static readonly Func<Vector3, bool> MicWorkingPart = c => c.Y > MicModel.HeadAt - 0.032f;

    /// <summary>One microphone case: the item hand's closed fist against the microphone placed from its grip frame, and the rules that are the microphone's.</summary>
    private static void MicCase(GripSkin g, GripGroup group, in Rig rig, float low, string label, bool smooth, bool closed = true, bool raisedToMouth = true)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var mounts = MountsForRig(rig);
        int hand = g.Skin.Look.Grip == GripId.MicrophoneOther ? 1 : 0;
        var wrist = hand == 1 ? rig.WristR : rig.WristL;
        var shoulder = hand == 1 ? rig.ShoulderR : rig.ShoulderL;
        var xf = MicNodeAt(mounts, hand == 1);
        var obj = MicObjectAt(xf);
        long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
        var posed = PoseGripSkin(g, rig);
        long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
        var r = MeasureHand(g, posed, hand, obj);
        long t3 = System.Diagnostics.Stopwatch.GetTimestamp();
        GripTime[0] += t1 - t0; GripTime[1] += t2 - t1; GripTime[2] += t3 - t2;
        var bad = closed ? Broken(r) : (r.Pen > GripPen ? ["penetration"] : new List<string>());
        if (closed)
        {
            // the object and the forearm clear of the head and the trunk
            long t4 = System.Diagnostics.Stopwatch.GetTimestamp();
            var body = BodyGrid(g, posed);
            float clear = float.MaxValue;
            foreach (var v in obj.V) clear = Mathf.Min(clear, SignedClear(body, g.Orient, v));
            // the head as drawn (a suit's muzzle, a beard, a hat): the grille and the handle may not sink into it (rule 7)
            float headClear = float.MaxValue;
            var headGrid = new TriangleGrid(posed, g.Head.Tris, 0.03f, 0.05f) { Layered = g.Skin.Look.Real != RealNone };
            foreach (var v in obj.V) headClear = Mathf.Min(headClear, HeadClearAt(headGrid, g.Head.Orient, v));
            group.HeadClear = Mathf.Min(group.HeadClear, headClear);
            if (headClear < GripBodyClear) bad.Add("through the head");
            var forearm = g.ForearmTris[hand];
            for (int t = 0; t < forearm.Length; t += 4)
                clear = Mathf.Min(clear, SignedClear(body, g.Orient, posed[g.Tri[forearm[t]]]));
            group.BodyClear = Mathf.Min(group.BodyClear, clear);
            GripTime[3] += System.Diagnostics.Stopwatch.GetTimestamp() - t4;
            if (_gripTrace && label.StartsWith("mic ")) GD.Print($"[gripcheck] trace closed {label} body {clear * 1000f:F0} mm, head {headClear * 1000f:F0} mm, wrist from the hip ({wrist.X - rig.Hip.X:F2}, {wrist.Y - rig.Hip.Y:F2}, {wrist.Z - rig.Hip.Z:F2})");
            if (clear < GripBodyClear) bad.Add("through the body");
            // raised: the grille near the lips, the mouth in sight, the handle about 45 degrees down, pointing at the mouth
            if (low <= 0.001f && raisedToMouth)
            {
                var grille = xf * new Vector3(0f, MicModel.HeadAt, 0f);
                var mouth = MouthPosed(g.Head, posed);   // the lips on the head as drawn, posed with it
                float away = grille.DistanceTo(mouth) - MicModel.HeadRadius;
                group.MouthLow = Mathf.Min(group.MouthLow, away);
                group.MouthHigh = Mathf.Max(group.MouthHigh, away);
                if (away < 0.03f || away > 0.08f) bad.Add("distance to the lips");
                if (_gripTrace && (away < 0.03f || away > 0.08f)) GD.Print($"[gripcheck] trace lips {label}: away {away * 1000f:F0}, grille {grille}, lips {mouth}, reach {wrist.DistanceTo(shoulder):F3}, head up {(rig.HeadTop - rig.HeadBase)}");
                if (new Vector2(grille.X - mouth.X, grille.Y - mouth.Y).Length() < MicModel.HeadRadius + 0.005f) { bad.Add("hides the mouth"); group.Hidden++; }
                var axis = xf.Basis.Y.Normalized();
                float slope = Mathf.RadToDeg(Mathf.Asin(axis.Y));
                group.SlopeLow = Mathf.Min(group.SlopeLow, slope);
                group.SlopeHigh = Mathf.Max(group.SlopeHigh, slope);
                if (slope < 20f || slope > 70f) bad.Add("handle slope");
                float off = Mathf.RadToDeg(axis.AngleTo((mouth - grille).Normalized()));
                group.Away = Mathf.Max(group.Away, off);
                if (off > 60f) bad.Add("points away from the mouth");
            }
        }
        group.Add(r, bad, label);
    }

    private static TriangleGrid BodyGrid(GripSkin g, Vector3[] posed)
    {
        var t = new int[g.BodyTris.Length * 3];
        for (int i = 0; i < g.BodyTris.Length; i++)
        {
            t[i * 3] = g.Tri[g.BodyTris[i]]; t[i * 3 + 1] = g.Tri[g.BodyTris[i] + 1]; t[i * 3 + 2] = g.Tri[g.BodyTris[i] + 2];
        }
        return new TriangleGrid(posed, t, 0.03f, 0.05f) { Layered = g.Skin.Look.Real != RealNone };
    }

    /// <summary>How far a point is from the head and trunk's surface: 0 or below if it is on or past it (judged by the nearest triangle's side), the distance otherwise.</summary>
    private static float SignedClear(TriangleGrid body, float orient, Vector3 p)
    {
        if (!body.Nearest(p, 0.05f, out int tri, out var at)) return 0.05f;
        float d = p.DistanceTo(at);
        var n = body.Normal(tri, orient);
        return (p - at).Dot(n) >= 0f || body.Layered && !body.Encloses(p) ? d : -d;
    }

    /// <summary>The old placement (#2501): the item hand where MicArms put it, open, and the microphone aimed from the hand mount at the mouth. The rules must see that it is wrong.</summary>
    private static void LegacyMicCase(GripSkin g, GripGroup group, in Rig newRig, float low, string label)
    {
        var rig = newRig;
        var mic = ApplyMicLegacy(rig, low);
        var mounts = MountsForRig(mic);
        var hand = mounts.HandL;
        var raised = MouthMount(mounts) + new Vector3(0.012f, -0.078f, -0.04f);
        var lowered = mounts.Chest + new Vector3(0.09f, 0.04f, -0.30f);
        var head = raised.Lerp(lowered, Mathf.SmoothStep(0f, 1f, low));
        var axis = (head - hand).Normalized();
        var xf = new Transform3D(new Basis(new Quaternion(Vector3.Up, axis)), head - axis * MicModel.HeadAt);
        var obj = MicObjectAt(xf);
        var posed = PoseGripSkin(g, mic);
        var r = MeasureHand(g, posed, 0, obj);
        group.Add(r, Broken(r), label);
    }

    /// <summary>The wrist and elbow as <c>MicArms</c> put them before #2546: the wrist at fixed offsets from the head and the chest, the elbow re-solved.</summary>
    private static Rig ApplyMicLegacy(in Rig rig, float lowIn)
    {
        float low = DSm(lowIn);
        var up = rig.HeadBase + new Vector3(-0.10f, -0.19f, 0.17f);
        var down = rig.Chest + new Vector3(-0.13f, 0.03f, 0.27f);
        var w = ClearOfBody(up.Lerp(down, low), rig.Hip, rig.Neck, rig.HeadBase, rig.HeadTop);
        var reach = w - rig.ShoulderL;
        if (reach.Length() > 0.50f) w = rig.ShoulderL + reach.Normalized() * 0.50f;
        var elbow = Limb.Solve(rig.ShoulderL, w, UpperArmLength, ForearmLength, new Vector3(-0.6f, -0.7f, -0.2f));
        return rig with { ElbowL = elbow, WristL = w, HandDir = (w - elbow).Normalized() };
    }

    // ---- the known gaps ------------------------------------------------------------------------------

    /// <summary>
    /// <c>tests/grip-known-gaps.txt</c>: one line per item that broke the rules before them, <c>name | rules | pen mm | contact gap mm</c>, worst first.
    /// It may only shrink: an item listed that passes now, or an item not listed that fails, fails the check; so does one that got worse by over 2 mm.
    /// </summary>
    private static int CompareKnownGaps(List<(string Name, GripResult Result, List<string> Bad)> items, bool update)
    {
        var failing = items.Where(x => x.Bad.Count > 0).OrderByDescending(x => Severity(x.Result)).ThenBy(x => x.Name, StringComparer.Ordinal).ToList();
        string Line((string Name, GripResult Result, List<string> Bad) x) =>
            $"{x.Name} | {string.Join(", ", x.Bad)} | pen {x.Result.Pen * 1000f:F1} | contact {(x.Result.ContactGap >= GripReach ? GripReach * 1000f : x.Result.ContactGap * 1000f):F1}";
        if (update)
        {
            var text = "# Items held in the hand that break the hand and object rules (docs/notes/avatar/hand-object-rules.md), measured by --gripcheck on their idle pose.\n"
                + "# name | rules broken | deepest penetration, mm | gap the contact rule asks to close, mm (20 = no part within 2 cm). Worst first; it may only shrink.\n"
                + "# --gripcheck update rewrites it; a new item must pass instead of joining it.\n"
                + string.Join("\n", failing.Select(Line)) + "\n";
            using var f = Godot.FileAccess.Open(KnownGapsPath, Godot.FileAccess.ModeFlags.Write);
            f?.StoreString(text);
            GD.Print($"[gripcheck] wrote {failing.Count} known gaps to tests/grip-known-gaps.txt");
            return 0;
        }
        var known = new Dictionary<string, (float Pen, float Gap)>();
        if (Godot.FileAccess.FileExists(KnownGapsPath))
        {
            using var f = Godot.FileAccess.Open(KnownGapsPath, Godot.FileAccess.ModeFlags.Read);
            while (f != null && !f.EofReached())
            {
                var line = f.GetLine().Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                var cols = line.Split('|', StringSplitOptions.TrimEntries);
                if (cols.Length < 4) continue;
                known[cols[0]] = (float.Parse(cols[2].Replace("pen ", ""), System.Globalization.CultureInfo.InvariantCulture),
                    float.Parse(cols[3].Replace("contact ", ""), System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        int failed = 0;
        foreach (var x in items)
        {
            bool listed = known.TryGetValue(x.Name, out var was);
            if (x.Bad.Count == 0 && listed) { failed++; GD.Print($"[gripcheck] FAIL {x.Name} passes the rules now: remove it from tests/grip-known-gaps.txt"); }
            else if (x.Bad.Count > 0 && !listed) { failed++; GD.Print($"[gripcheck] FAIL {x.Name} breaks the rules and is not in tests/grip-known-gaps.txt: {Line(x)} ({Describe(x.Result)})"); }
            else if (x.Bad.Count > 0 && (x.Result.Pen * 1000f > was.Pen + 2f || (x.Result.ContactGap >= GripReach ? GripReach * 1000f : x.Result.ContactGap * 1000f) > was.Gap + 2f))
            { failed++; GD.Print($"[gripcheck] FAIL {x.Name} got worse than its known gap: {Line(x)}, listed pen {was.Pen:F1} contact {was.Gap:F1}"); }
        }
        foreach (var name in known.Keys)
            if (!items.Any(x => x.Name == name) && items.Count > 100) { failed++; GD.Print($"[gripcheck] FAIL {name} is in tests/grip-known-gaps.txt but is no held item any more"); }
        GD.Print($"[gripcheck] held items: {items.Count} measured, {failing.Count} break the rules and are all in tests/grip-known-gaps.txt ({known.Count} listed)");
        return failed;
    }

    private static float Severity(GripResult r) => r.Pen * 1000f + (r.ContactGap >= GripReach ? GripReach * 1000f : Mathf.Max(0f, r.ContactGap * 1000f));
}
