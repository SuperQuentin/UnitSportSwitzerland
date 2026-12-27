using Godot;
using UnitSport.Terrain.Village;

namespace UnitSport.Terrain.Vineyard;

/// <summary>The realistic styles' terrace walls and path steps (#2885): the same lines as <see cref="Wall"/> and <see cref="Steps"/>,
/// the stones a material instead of a mesh of their own.</summary>
public static partial class VineyardPieces
{
    /// <summary>The coping goes this far out over the face, m, and is this thick.</summary>
    private const float CopingOut = 0.04f, CopingThick = 0.15f, CopingDeep = 0.35f;

    /// <summary>A terrace wall: laid stone up to a cast coping, weeds and earth behind it to the upper terrace, the ends closed.</summary>
    public static void RealWall(RealGeo r, TerraceWall w, bool valais)
    {
        var stone = valais ? RealGeo.Schist : RealGeo.Lavaux;
        const float under = CopingThick - CapLift;   // the coping's foot, below the wall's top
        float s0 = 0;
        for (int i = 0; i + 1 < w.Count; i++)
        {
            Vector2 f0 = w.Front[i], f1 = w.Front[i + 1], k0 = w.Back[i], k1 = w.Back[i + 1];
            float t0 = w.Top[i], t1 = w.Top[i + 1], b0 = w.Foot[i] - Sink, b1 = w.Foot[i + 1] - Sink, s1 = s0 + f0.DistanceTo(f1);
            Vector2 o0 = (f0 - k0).Normalized(), o1 = (f1 - k1).Normalized();
            static Vector3 P(Vector2 p, float y) => new(p.X, y, p.Y);
            Vector3 n0 = P(o0, 0), n1 = P(o1, 0);
            // courses hang from the top, which is what the eye follows
            r.Run(P(f0, b0), P(f1, b1), P(f1, t1 - under), P(f0, t0 - under), n0, n1, stone, RealGeo.Kind.Laid, s0, s1,
                (b0 - t0, b1 - t1, -under, -under), (-Sink, -Sink, t1 - b1 - Sink, t0 - b0 - Sink));
            Vector2 j0 = f0 + o0 * CopingOut, j1 = f1 + o1 * CopingOut;
            Vector2 c0 = f0 - o0 * Math.Min(CopingDeep, f0.DistanceTo(k0) * 0.6f), c1 = f1 - o1 * Math.Min(CopingDeep, f1.DistanceTo(k1) * 0.6f);
            r.Run(P(j0, t0 - under), P(j1, t1 - under), P(j1, t1 + CapLift), P(j0, t0 + CapLift), n0, n1, RealGeo.Coping, RealGeo.Kind.Slab, s0, s1,
                (0, 0, CopingThick, CopingThick), (2, 2, 2, 2));
            float deep0 = CopingThick + j0.DistanceTo(c0), deep1 = CopingThick + j1.DistanceTo(c1);
            r.Run(P(j0, t0 + CapLift), P(j1, t1 + CapLift), P(c1, t1 + CapLift), P(c0, t0 + CapLift), Vector3.Up, Vector3.Up, RealGeo.Coping,
                RealGeo.Kind.Slab, s0, s1, (CopingThick, CopingThick, deep1, deep0), (2, 2, 2, 2));
            r.Run(P(c0, t0 + CapLift), P(c1, t1 + CapLift), P(k1, t1 + CapLift), P(k0, t0 + CapLift), Vector3.Up, Vector3.Up, RealGeo.Coping,
                RealGeo.Kind.Earth, s0, s1, (deep0, deep1, deep1 + c1.DistanceTo(k1), deep0 + c0.DistanceTo(k0)), (2, 2, 2, 2));
            s0 = s1;
        }
        foreach (int i in (ReadOnlySpan<int>)[0, w.Count - 1])
        {
            var f = w.Front[i];
            var k = w.Back[i];
            var foot = new Transform3D(Basis.Identity, new Vector3(0, w.Foot[i], 0));
            float top = w.Top[i] + CapLift - w.Foot[i];
            r.Tri(foot, new Vector3(f.X, -Sink, f.Y), new Vector3(f.X, top, f.Y), new Vector3(k.X, top, k.Y), stone, RealGeo.Kind.Laid);
        }
    }

    /// <summary>Concrete steps up a steep path's stretch.</summary>
    public static void RealSteps(RealGeo r, VineSteps s)
    {
        int n = Math.Clamp((int)MathF.Round(s.Length / 0.32f), 1, 64);
        float run = s.Length / n, step = s.Rise / n, w = s.Width * 0.5f;
        // the flight's own frame: x up the path, z across it
        var x = new Vector3(s.Up.X, 0, s.Up.Y);
        var t = new Transform3D(new Basis(x, Vector3.Up, x.Cross(Vector3.Up)), new Vector3(s.At.X, s.Y, s.At.Y));
        for (int k = 0; k < n; k++)
        {
            float xa = -s.Length * 0.5f + k * run, xb = xa + run, top = (k + 1) * step, low = k * step - 0.06f;
            r.Quad(t, new Vector3(xa, top, -w), new Vector3(xa, top, w), new Vector3(xb, top, w), new Vector3(xb, top, -w), RealGeo.Cement, RealGeo.Kind.Slab);
            r.Quad(t, new Vector3(xa, low, w), new Vector3(xa, low, -w), new Vector3(xa, top, -w), new Vector3(xa, top, w), RealGeo.Cement, RealGeo.Kind.Slab);
            foreach (float z in (ReadOnlySpan<float>)[-w, w])
                r.Quad(t, new Vector3(xa, low, z), new Vector3(xb, top - 0.06f, z), new Vector3(xb, top, z), new Vector3(xa, top, z), RealGeo.Cement, RealGeo.Kind.Slab);
        }
    }
}
