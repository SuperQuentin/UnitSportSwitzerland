using Godot;

namespace UnitSport.Terrain.Village;

/// <summary>The plot edges' own pieces (#2461): drives and garden paths, letterboxes. The fences, hedges and walls are S10's.</summary>
public static partial class VillagePieces
{
    private static readonly Color Gravel = C(0.70f, 0.66f, 0.58f), GravelEdge = C(0.60f, 0.57f, 0.50f);
    private static readonly Color Asphalt = C(0.33f, 0.34f, 0.36f), AsphaltEdge = C(0.27f, 0.28f, 0.30f);
    private static readonly Color[] BoxPaint = [C(0.24f, 0.25f, 0.27f), C(0.80f, 0.80f, 0.78f), C(0.30f, 0.40f, 0.33f), C(0.55f, 0.20f, 0.17f)];

    /// <summary>
    /// A drive or a path: a slab of gravel or asphalt along +X, lying a few centimetres over the ground and climbing with it
    /// (its rise over its length), with its sides down into the ground so a dip under it does not show a gap. On a tile it is
    /// draped on the ground instead (<see cref="Draped"/>, #2570). Not collided: the ground under it is.
    /// </summary>
    private static void Drive(Geo g, float len, int variant)
    {
        float w = (variant & 4095) / 100f, rise = ((variant >> 12 & 4095) - 2048) / 100f;
        bool asphalt = (variant & 1 << 24) != 0;
        bool slabs = (variant & VillagePlan.DriveSlabs) != 0;
        var top = slabs ? Slab : asphalt ? Asphalt : Gravel;
        var edge = slabs ? SlabEdge : asphalt ? AsphaltEdge : GravelEdge;
        // a forecourt lies a little over the paths that start under its edge, so their join is one surface (#2570)
        float lift = (variant & VillagePlan.DriveOver) != 0 ? 0.07f : (variant & VillagePlan.DriveMid) != 0 ? 0.06f : 0.05f;
        float hx = len * 0.5f + 0.02f, hz = w * 0.5f;
        if (g.Ground != null && ((variant & VillagePlan.DriveOver) != 0 ? Pad(g, hx, hz, lift, top) : Draped(g, hx, hz, lift, top, edge, slabs)))
            return;
        Vector3 P(float x, float z, float dy = 0) => new(x, lift + rise * (x / (2f * hx)) + dy, z);
        g.Quad(P(-hx, -hz), P(hx, -hz), P(hx, hz), P(-hx, hz), top);
        g.Quad(P(-hx, hz, -Sink), P(hx, hz, -Sink), P(hx, hz), P(-hx, hz), edge);
        g.Quad(P(-hx, -hz, -Sink), P(hx, -hz, -Sink), P(hx, -hz), P(-hx, -hz), edge);
    }

    private static readonly Color Slab = C(0.66f, 0.65f, 0.62f), SlabWorn = C(0.61f, 0.60f, 0.57f), SlabEdge = C(0.50f, 0.49f, 0.47f);

    /// <summary>A draped slab's cells are at most this long each way (the ground's lattice is 1 m), metres.</summary>
    private const float DrapeCell = 1f;

    /// <summary>
    /// A drive, a path or a forecourt laid on the drawn ground (#2570): a lattice of at most <see cref="DrapeCell"/> cells
    /// <paramref name="lift"/> over the ground at each of its points, so it follows a cross-fall and a dip instead of standing on
    /// it as a slab with a thick side, and a shallow kerb down into the ground along its sides and ends. False (nothing drawn)
    /// where the ground is not known under it.
    /// </summary>
    private static bool Draped(Geo g, float hx, float hz, float lift, Color top, Color edge, bool slabs = false)
    {
        int nx = Math.Clamp((int)MathF.Ceiling(2 * hx / DrapeCell), 1, 32), nz = Math.Clamp((int)MathF.Ceiling(2 * hz / DrapeCell), 1, 32);
        var y = new float[(nx + 1) * (nz + 1)];
        float X(int i) => -hx + 2 * hx * i / nx;
        float Z(int j) => -hz + 2 * hz * j / nz;
        for (int j = 0; j <= nz; j++)
            for (int i = 0; i <= nx; i++)
            {
                float h = g.GroundAt(X(i), Z(j));
                if (float.IsNaN(h)) return false;
                y[j * (nx + 1) + i] = h + lift;
            }
        Vector3 At(int i, int j) => new(X(i), y[j * (nx + 1) + i], Z(j));
        // an estate path's metre slabs (#3145): two shades in turn read as slabs, with no joint lying a hair over them to flicker
        if (slabs)
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++) g.Quad(At(i, j), At(i + 1, j), At(i + 1, j + 1), At(i, j + 1), ((i + j) & 1) == 0 ? top : SlabWorn);
        else g.Lattice(nx, nz, At, top);
        // the kerb: a few centimetres show over the ground, the rest is in it
        const float down = 0.2f;
        for (int i = 0; i < nx; i++)
            foreach (int j in (ReadOnlySpan<int>)[0, nz])
            {
                float a = y[j * (nx + 1) + i], b = y[j * (nx + 1) + i + 1];
                g.Quad(new Vector3(X(i), a - down, Z(j)), new Vector3(X(i + 1), b - down, Z(j)), new Vector3(X(i + 1), b, Z(j)), new Vector3(X(i), a, Z(j)), edge);
            }
        for (int j = 0; j < nz; j++)
            foreach (int i in (ReadOnlySpan<int>)[0, nx])
            {
                float a = y[j * (nx + 1) + i], b = y[(j + 1) * (nx + 1) + i];
                g.Quad(new Vector3(X(i), a - down, Z(j)), new Vector3(X(i), b - down, Z(j + 1)), new Vector3(X(i), b, Z(j + 1)), new Vector3(X(i), a, Z(j)), edge);
            }
        return true;
    }

    /// <summary>
    /// A forecourt on a tile (#2570 review): level, as one is built, <paramref name="lift"/> over the highest ground under it, with
    /// a stone retaining kerb down into the ground on every side, as tall as the ground falls away there (at most
    /// <see cref="VillagePlan.ForecourtFall"/> and the lift: the plan lays none on a steeper fall). False where the ground is not known.
    /// </summary>
    private static bool Pad(Geo g, float hx, float hz, float lift, Color top)
    {
        int nx = Math.Clamp((int)MathF.Ceiling(2 * hx / DrapeCell), 1, 32), nz = Math.Clamp((int)MathF.Ceiling(2 * hz / DrapeCell), 1, 32);
        float X(int i) => -hx + 2 * hx * i / nx;
        float Z(int j) => -hz + 2 * hz * j / nz;
        float hi = float.MinValue;
        for (int j = 0; j <= nz; j++)
            for (int i = 0; i <= nx; i++)
            {
                float h = g.GroundAt(X(i), Z(j));
                if (float.IsNaN(h)) return false;
                hi = MathF.Max(hi, h);
            }
        float y = hi + lift;
        g.Quad(new Vector3(-hx, y, -hz), new Vector3(hx, y, -hz), new Vector3(hx, y, hz), new Vector3(-hx, y, hz), top);
        const float foot = 0.1f;
        var kerb = Shade(StoneCap, 0.92f);
        // the long sides, then the ends: each segment from the ground under it (and a little into it) up to the top
        for (int i = 0; i < nx; i++)
            foreach (float z in (ReadOnlySpan<float>)[-hz, hz])
                g.Quad(new Vector3(X(i), g.GroundAt(X(i), z) - foot, z), new Vector3(X(i + 1), g.GroundAt(X(i + 1), z) - foot, z),
                    new Vector3(X(i + 1), y, z), new Vector3(X(i), y, z), kerb);
        for (int j = 0; j < nz; j++)
            foreach (float x in (ReadOnlySpan<float>)[-hx, hx])
                g.Quad(new Vector3(x, g.GroundAt(x, Z(j)) - foot, Z(j)), new Vector3(x, g.GroundAt(x, Z(j + 1)) - foot, Z(j + 1)),
                    new Vector3(x, y, Z(j + 1)), new Vector3(x, y, Z(j)), kerb);
        return true;
    }

    /// <summary>A letterbox on a post, 1 m to its foot: a painted box with its slot to the street (+Z), its newspaper tube under it.</summary>
    private static void Letterbox(Geo g, int variant)
    {
        var col = BoxPaint[variant & 3];
        g.Box(new Vector3(0, (1.0f - Sink) * 0.5f, 0), new Vector3(0.07f, 1.0f + Sink, 0.07f), Railing);
        g.Box(new Vector3(0, 1.16f, 0), new Vector3(0.42f, 0.32f, 0.36f), col);
        g.Box(new Vector3(0, 1.38f, 0), new Vector3(0.44f, 0.04f, 0.38f), Shade(col, 0.85f));
        // the slot, a dark band on the street face, and the tube for papers
        g.Quad(new Vector3(-0.15f, 1.22f, 0.19f), new Vector3(0.15f, 1.22f, 0.19f), new Vector3(0.15f, 1.25f, 0.19f), new Vector3(-0.15f, 1.25f, 0.19f), Railing);
        g.Box(new Vector3(0, 0.94f, 0), new Vector3(0.36f, 0.09f, 0.10f), Shade(col, 0.9f));
        g.Solid(new Vector3(0, 0.6f, 0), new Vector3(0.12f, 1.2f, 0.12f));
    }
}
