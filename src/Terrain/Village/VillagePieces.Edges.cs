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
    /// (its rise over its length), with its sides down into the ground so a dip under it does not show a gap. Not collided: the
    /// ground under it is.
    /// </summary>
    private static void Drive(Geo g, float len, int variant)
    {
        float w = (variant & 4095) / 100f, rise = ((variant >> 12 & 4095) - 2048) / 100f;
        bool asphalt = (variant & 1 << 24) != 0;
        var top = asphalt ? Asphalt : Gravel;
        var edge = asphalt ? AsphaltEdge : GravelEdge;
        const float lift = 0.05f;
        float hx = len * 0.5f + 0.02f, hz = w * 0.5f;
        Vector3 P(float x, float z, float dy = 0) => new(x, lift + rise * (x / (2f * hx)) + dy, z);
        g.Quad(P(-hx, -hz), P(hx, -hz), P(hx, hz), P(-hx, hz), top);
        g.Quad(P(-hx, hz, -Sink), P(hx, hz, -Sink), P(hx, hz), P(-hx, hz), edge);
        g.Quad(P(-hx, -hz, -Sink), P(hx, -hz, -Sink), P(hx, -hz), P(-hx, -hz), edge);
    }

    /// <summary>A letterbox on a post, 1 m to its foot: a painted box with its slot to the street (+Z), its newspaper tube under it.</summary>
    private static void Letterbox(Geo g, int variant)
    {
        var col = BoxPaint[variant & 3];
        g.Box(new Vector3(0, (1.0f - Sink) * 0.5f, 0), new Vector3(0.07f, 1.0f + Sink, 0.07f), Railing);
        g.Box(new Vector3(0, 1.16f, 0), new Vector3(0.42f, 0.32f, 0.36f), col);
        g.Box(new Vector3(0, 1.38f, 0), new Vector3(0.44f, 0.04f, 0.38f), Shade(col, 0.85f));
        // the slot, a dark band on the street face, and the tube for papers
        g.Quad(new Vector3(-0.15f, 1.22f, 0.181f), new Vector3(0.15f, 1.22f, 0.181f), new Vector3(0.15f, 1.25f, 0.181f), new Vector3(-0.15f, 1.25f, 0.181f), Railing);
        g.Box(new Vector3(0, 0.94f, 0), new Vector3(0.36f, 0.09f, 0.10f), Shade(col, 0.9f));
        g.Solid(new Vector3(0, 0.6f, 0), new Vector3(0.12f, 1.2f, 0.12f));
    }
}
