using System.Collections.Generic;
using Godot;

namespace UnitSport.Avatar;

public static partial class HumanMeshBuilder
{
    // ---- the head the microphone is held to (#2546, rules 4 and 7) -----------------------------------------------------
    //
    // A head is whatever the look draws on its head bone: the face, a suit's head and muzzle, a beard or mask, hair and a hat. The grille is held
    // to THAT surface, taken from the skin built from the same parameters that build the head, not from a per-species table: the default aim
    // (MicAtMouth, a human head's) is kept while the grille clears the drawn surface, and pushed out from it when a muzzle, a big head or a hat is
    // in the way. Worked out once per look and cached; a pose only reads the result (FigureSkin -> DanceParams.MicAt).

    /// <summary>The head's drawn surface at rest (mount space), and where the grille goes for it.</summary>
    internal sealed class HeadSurface
    {
        public TriangleGrid Grid = null!;
        /// <summary>+1 when the head's triangles are wound so that their geometric normal points out, -1 when the other way.</summary>
        public float Orient = 1f;
        /// <summary>The lips: where the drawn head's front is, at the height of the human mouth, on the middle line.</summary>
        public Vector3 Mouth;
        /// <summary>The head's triangles (vertex indices of the skin, three each), and the one the lips are on with where on it: the lips of a posed skin.</summary>
        public int[] Tris = [];
        public int MouthTri = -1;
        public Vector3 MouthBary;
        /// <summary>The human mouth at rest (<see cref="MouthMount"/>): the offsets below are from it, as <see cref="MicAtMouth"/> is.</summary>
        public Vector3 MouthHuman;
        /// <summary>The grille's centre from <see cref="MouthHuman"/>, in the figure's frame (<see cref="MicAtMouth"/> when the head does not reach it).</summary>
        public Vector3 MicAt = MicAtMouth;
        /// <summary>How far the grille's surface was from the drawn surface with the default aim (the aim was moved when this is under <see cref="MicHeadClear"/>).</summary>
        public float DefaultClear;
    }

    /// <summary>How far the grille's surface is kept from the head's drawn surface, m (a margin over the 2 mm the check allows).</summary>
    internal const float MicHeadClear = 0.020f;

    /// <summary>A probe's switch (<c>noaim</c> after <c>--gripcheck</c>): the human aim for every head, to show the check fails on it.</summary>
    internal static bool NoHeadAim = OS.GetCmdlineUserArgs().Contains("noaim");

    private static readonly Dictionary<FigureLook, HeadSurface> _headSurfaces = new();

    /// <summary>The drawn head of a skin, with the aim worked out for it.</summary>
    internal static HeadSurface HeadOf(FigureSkin skin)
    {
        var key = skin.Look with { Grip = GripId.None };
        lock (_headSurfaces)
        {
            if (_headSurfaces.TryGetValue(key, out var cached)) return cached;
            if (_headSurfaces.Count >= 128) _headSurfaces.Clear();
            return _headSurfaces[key] = MeasureHead(skin);
        }
    }

    /// <summary>The grille's centre from the human mouth for the head a skin draws (<see cref="MicAtMouth"/> for a skin that has none).</summary>
    public static Vector3 MicAtFor(FigureSkin? skin) => skin == null ? MicAtMouth : HeadOf(skin).MicAt;

    private static HeadSurface MeasureHead(FigureSkin skin)
    {
        var h = new HeadSurface { MouthHuman = MouthMount(MountsForRig(RestRig)) };
        h.Mouth = h.MouthHuman;
        var a = skin.Mesh.SurfaceGetArrays(0);
        var v = a[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var idx = a[(int)Mesh.ArrayType.Index].AsInt32Array();
        var bones = a[(int)Mesh.ArrayType.Bones].AsInt32Array();
        var weights = a[(int)Mesh.ArrayType.Weights].AsFloat32Array();
        var tris = new List<int>();
        for (int t = 0; t + 2 < idx.Length; t += 3)
            if (DominantBone(bones, weights, idx[t]) == BoneHead) { tris.Add(idx[t]); tris.Add(idx[t + 1]); tris.Add(idx[t + 2]); }
        if (tris.Count == 0)
        {
            h.Grid = new TriangleGrid(v, [], 0.02f);
            return h;
        }
        var t3 = tris.ToArray();
        // the winding: most of the head's triangles face away from its middle (at their own height)
        var middle = Vector3.Zero;
        foreach (int i in t3) middle += v[i];
        middle /= t3.Length;
        float agree = 0f;
        for (int t = 0; t < t3.Length; t += 3)
        {
            var geometric = (v[t3[t + 1]] - v[t3[t]]).Cross(v[t3[t + 2]] - v[t3[t]]);
            var away = (v[t3[t]] + v[t3[t + 1]] + v[t3[t + 2]]) / 3f - new Vector3(middle.X, v[t3[t]].Y, middle.Z);
            agree += Mathf.Sign(geometric.Dot(away));
        }
        h.Orient = agree >= 0f ? 1f : -1f;
        h.Grid = new TriangleGrid(v, t3, 0.02f) { Layered = skin.Look.Real != RealNone };
        h.Tris = t3;

        // the lips: the front-most point of the drawn head on the middle line at the height of the human mouth (a muzzle or a beard is in front of it)
        float front = float.MaxValue;
        for (int t = 0; t < t3.Length; t += 3)
            if (RayDownZ(v[t3[t]], v[t3[t + 1]], v[t3[t + 2]], h.MouthHuman.X, h.MouthHuman.Y, out float z, out var bary) && z < front) { front = z; h.MouthTri = t; h.MouthBary = bary; }
        if (front < float.MaxValue) h.Mouth = new Vector3(h.MouthHuman.X, h.MouthHuman.Y, front);

        // the grille's place: the default aim from the human mouth, moved out while the drawn head is in the way
        const float ball = MicModel.HeadRadius;
        // from the lips as drawn when a muzzle, a beard or a mask puts them in front of the human ones (by over a centimetre), else the human default
        var lips = h.Mouth - h.MouthHuman;
        if (lips.Length() < 0.012f) lips = Vector3.Zero;
        // (and held beside the lips rather than in front of them there: the handle comes up from below, so the further forward it ends, the more it points past the mouth)
        var target = h.MouthHuman + lips + MicAtMouth + (lips == Vector3.Zero ? Vector3.Zero : new Vector3(0f, 0f, 0.025f));
        h.DefaultClear = HeadClear(h, target) - ball;
        var p = target;
        for (int i = 0; i < 60; i++)
        {
            float c = HeadClear(h.Grid, h.Orient, p, out var outward) - ball;
            if (c >= MicHeadClear) break;
            // out from the nearest drawn point, leaning to the side (the figure's right: +X in mount space) so the mouth stays in sight
            var dir = (outward + new Vector3(0.6f, 0f, 0f)).Normalized();
            p += dir * Mathf.Max(MicHeadClear - c + 0.003f, 0.004f);
            if ((p - target).Length() > 0.20f) break;
        }
        h.MicAt = NoHeadAim ? MicAtMouth : p - h.MouthHuman;
        return h;
    }

    private static float HeadClear(HeadSurface h, Vector3 p) => HeadClear(h.Grid, h.Orient, p, out _);

    /// <summary>The signed distance from <paramref name="p"/> to the drawn head (negative inside it), and the way out from it.</summary>
    private static float HeadClear(TriangleGrid grid, float orient, Vector3 p, out Vector3 outward)
    {
        outward = Vector3.Right;
        if (!grid.Nearest(p, 0.30f, out int tri, out var at)) return 0.30f;
        float d = p.DistanceTo(at);
        var n = grid.Normal(tri, orient);
        bool outside = (p - at).Dot(n) >= 0f || grid.Layered && !grid.Encloses(p);
        outward = outside && d > 1e-5f ? (p - at) / d : n;
        return outside ? d : -d;
    }

    /// <summary>The clearance from a point to a posed head's grid (a probe builds it from the posed skin's head triangles).</summary>
    internal static float HeadClearAt(TriangleGrid grid, float orient, Vector3 p) => HeadClear(grid, orient, p, out _);

    /// <summary>The lips of a posed skin: the point on the head's front where the rest ones were.</summary>
    internal static Vector3 MouthPosed(HeadSurface h, Vector3[] posed) =>
        h.MouthTri < 0 ? h.Mouth : posed[h.Tris[h.MouthTri]] * h.MouthBary.X + posed[h.Tris[h.MouthTri + 1]] * h.MouthBary.Y + posed[h.Tris[h.MouthTri + 2]] * h.MouthBary.Z;

    /// <summary>
    /// A headset microphone's boom at rest (mount space), from the figure's left ear along the cheek to the corner of the mouth: each point where a line
    /// from outside to the middle of the head comes near its drawn surface, so it lies on whatever the look draws there. The last is the foam's middle.
    /// </summary>
    internal static Vector3[] HeadsetLine(FigureSkin skin)
    {
        var h = HeadOf(skin);
        var middle = h.MouthHuman + new Vector3(0f, 0f, 0.10f);
        const int n = 12;
        var axis = new Vector3[n];
        var outward = new Vector3[n];
        var reach = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (n - 1f), angle = Mathf.DegToRad(Mathf.Lerp(90f, 22f, t));
            float clear = i == n - 1 ? HeadsetMic.FoamRadius + 0.004f : 0.006f;
            axis[i] = middle + new Vector3(0f, Mathf.Lerp(0.032f, -0.016f, Mathf.SmoothStep(0f, 1f, t)), 0f);
            outward[i] = new Vector3(-Mathf.Sin(angle), 0f, -Mathf.Cos(angle));
            // in from outside, by the distance alone: under a hat's brim the nearest surface has its back to it
            float r = 0.6f;
            for (int k = 0; k < 80 && r > 0.05f; k++)
            {
                float over = h.Grid.Distance(axis[i] + outward[i] * r, 0.30f) - clear;
                if (over < 0.0005f) break;
                r -= over;
            }
            reach[i] = r;
        }
        // one easy curve over the corners of a face: only ever further out than the surface asks
        for (int pass = 0; pass < 40; pass++)
            for (int i = 1; i < n - 1; i++) reach[i] = Mathf.Max(reach[i], (reach[i - 1] + reach[i + 1]) * 0.5f);
        var line = new Vector3[n];
        for (int i = 0; i < n; i++) line[i] = axis[i] + outward[i] * reach[i];
        // a straight piece between two points may cut a corner (a suit's cheek): both ends out until it does not
        for (int pass = 0; pass < 12; pass++)
        {
            bool cut = false;
            for (int i = 0; i + 1 < n; i++)
                for (int k = 1; k < 4; k++)
                    if (h.Grid.Distance(line[i].Lerp(line[i + 1], k / 4f), 0.02f) < HeadsetMic.BoomRadius + 0.0015f)
                    {
                        line[i] += outward[i] * 0.003f;
                        line[i + 1] += outward[i + 1] * 0.003f;
                        cut = true;
                        break;
                    }
            if (!cut) break;
        }
        return line;
    }

    /// <summary>How a headset sits on a look: the least the boom's surface clears the drawn head, and how far the foam's middle is from the lips, m.</summary>
    internal static (float Clear, float ToLips) HeadsetFit(FigureSkin skin)
    {
        var h = HeadOf(skin);
        var line = HeadsetLine(skin);
        float least = h.Grid.Distance(line[^1], 0.30f) - HeadsetMic.FoamRadius;
        for (int i = 0; i + 1 < line.Length; i++)
            for (int k = 0; k <= 4; k++) least = Mathf.Min(least, h.Grid.Distance(line[i].Lerp(line[i + 1], k / 4f), 0.30f) - HeadsetMic.BoomRadius);
        return (least, line[^1].DistanceTo(h.Mouth));
    }

    private static int DominantBone(int[] bones, float[] weights, int vertex)
    {
        int best = bones[vertex * 4];
        float w = weights[vertex * 4];
        for (int k = 1; k < 4; k++)
            if (weights[vertex * 4 + k] > w) { w = weights[vertex * 4 + k]; best = bones[vertex * 4 + k]; }
        return best;
    }

    /// <summary>Where a ray along -Z through (x, y) meets triangle abc: its z.</summary>
    private static bool RayDownZ(Vector3 a, Vector3 b, Vector3 c, float x, float y, out float z, out Vector3 bary)
    {
        z = 0f; bary = default;
        // barycentric coordinates of (x, y) in the triangle's xy projection
        float d = (b.Y - c.Y) * (a.X - c.X) + (c.X - b.X) * (a.Y - c.Y);
        if (Mathf.Abs(d) < 1e-9f) return false;
        float l1 = ((b.Y - c.Y) * (x - c.X) + (c.X - b.X) * (y - c.Y)) / d;
        float l2 = ((c.Y - a.Y) * (x - c.X) + (a.X - c.X) * (y - c.Y)) / d;
        float l3 = 1f - l1 - l2;
        if (l1 < 0f || l2 < 0f || l3 < 0f) return false;
        z = l1 * a.Z + l2 * b.Z + l3 * c.Z;
        bary = new Vector3(l1, l2, l3);
        return true;
    }
}
