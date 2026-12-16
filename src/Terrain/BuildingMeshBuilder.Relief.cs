using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

// Facade relief on town blocks (#2459): a town block's era decides how its facade is dressed. The shader draws the
// string course, the window surrounds, lintels and quoins from the dress each wall triangle carries in CUSTOM0.w; the
// mesh carries a cornice along each flat roof's open edge (High detail, appended to the building's own mesh: no draw
// call of its own). Built once with the tile, never per frame.
public static partial class BuildingMeshBuilder
{
    /// <summary>
    /// How a town block's facade is dressed (#2459), by its era. <see cref="Historic"/>: a 19th-century block (built
    /// before <see cref="HistoricBefore"/>, or an old town's of no known year), with moulded window surrounds, keystone
    /// lintels, a broad string course over the ground floor, quoins at its corners and a deep moulded cornice.
    /// <see cref="Interwar"/> (before <see cref="InterwarBefore"/>): flat surrounds, a plain string course, a plainer
    /// cornice. <see cref="Modern"/>: a thin slab edge at the roof, nothing on the walls. <see cref="None"/>: not a town
    /// block (a village, a chalet, a works, a church), whose walls keep their own look.
    /// </summary>
    public enum Relief { None = 0, Modern = 1, Interwar = 2, Historic = 3 }

    /// <summary>The years a town block's dress changes at (<see cref="Relief"/>).</summary>
    public const int HistoricBefore = 1920, InterwarBefore = 1960;

    /// <summary>
    /// A building's facade dress (<see cref="Relief"/>): a town block (<see cref="TownBlocks.Town"/>) of flats, shops,
    /// offices or a public building with storeys, by its year; anything else none.
    /// </summary>
    public static Relief ReliefOf(Building b, BuildingKind kind, SettlementClass place)
    {
        if (!TownBlocks.Town(place)) return Relief.None;
        if (kind is not (BuildingKind.Apartment or BuildingKind.Commercial or BuildingKind.Civic or BuildingKind.House))
            return Relief.None;
        int year = b.YearBuilt;
        if (year == 0) return place == SettlementClass.OldTown ? Relief.Historic : Relief.Interwar;
        return year < HistoricBefore ? Relief.Historic : year < InterwarBefore ? Relief.Interwar : Relief.Modern;
    }

    /// <summary>
    /// A wall triangle's CUSTOM0.w for the shader: 0 without a dress, else minus (the dress x 1000 plus the run's length
    /// in facade u, at most 999), so the shader finds the run's far corner for its quoins. A wall's w was always 0 and a
    /// roof's frame kind is positive, so every test of a roof's kind still reads a dressed wall as a wall.
    /// </summary>
    public static float ReliefFrame(Relief relief, float lengthU) =>
        relief == Relief.None ? 0f : -((int)relief * 1000f + Mathf.Clamp(lengthU, 0f, 999f));

    /// <summary>A cornice's profile by dress (metres): the crown's height and reach, the bed moulding's under it.</summary>
    public readonly record struct CorniceProfile(float CrownH, float CrownOut, float BedH, float BedOut);

    public static CorniceProfile CorniceOf(Relief relief) => relief switch
    {
        Relief.Historic => new(0.30f, 0.42f, 0.22f, 0.16f),
        Relief.Interwar => new(0.24f, 0.28f, 0f, 0f),
        Relief.Modern => new(0.16f, 0.10f, 0f, 0f),
        _ => default,
    };

    /// <summary>Shortest flat-roof edge that takes a cornice, metres.</summary>
    private const float CorniceMinEdge = 1.0f;

    /// <summary>
    /// The cornice along each open edge of a building's flat roofs (one no other flat face shares, with no roof of its
    /// own or a neighbour's over the strip just past it: a party wall or a taller part takes none): the crown's front,
    /// soffit and top, and on a historic block the bed moulding's front and soffit under it. Each edge meets the next at
    /// a mitre (its offset lines' crossing), and an edge without a neighbour is closed at that end. Its tone is the
    /// wall's own, lighter (a moulding in the render, not a stone of another colour).
    /// </summary>
    private static void AppendCornices(Building b, int index, Relief relief, Color wall, RoofCover cover, FacadeSink sink)
    {
        var profile = CorniceOf(relief);
        if (profile.CrownH <= 0f) return;
        static (int, int, int) Key(Vector3 p) => ((int)MathF.Round(p.X * 20f), (int)MathF.Round(p.Y * 20f), (int)MathF.Round(p.Z * 20f));

        var edges = new Dictionary<((int, int, int), (int, int, int)), (int Count, Vector3 P, Vector3 Q, Vector3 R)>();
        for (int t = 0; t < b.TriangleCount; t++)
        {
            var (a, d, e) = b.Tri(t);
            if (!FlatRoof(a, d, e, b.MinY)) continue;
            for (int k = 0; k < 3; k++)
            {
                var p = k == 0 ? a : k == 1 ? d : e;
                var q = k == 0 ? d : k == 1 ? e : a;
                var r = k == 0 ? e : k == 1 ? a : d;
                var kp = Key(p);
                var kq = Key(q);
                var key = kp.CompareTo(kq) < 0 ? (kp, kq) : (kq, kp);
                edges[key] = edges.TryGetValue(key, out var seen) ? (seen.Count + 1, seen.P, seen.Q, seen.R) : (1, p, q, r);
            }
        }
        if (edges.Count == 0) return;

        // the open edges, each turned so the roof is on its left (out = along turned right): then every edge of a loop
        // runs the same way round and one's end is the next one's start
        var open = new List<(Vector3 P, Vector3 Q, Vector3 Out)>();
        var none = (int.MinValue, int.MinValue, int.MinValue, int.MinValue);
        foreach (var (count, p0, q0, r) in edges.Values)
        {
            if (count != 1) continue;
            var (p, q) = (p0, q0);
            var along = new Vector3(q.X - p.X, 0f, q.Z - p.Z);
            float len = along.Length();
            if (len < CorniceMinEdge || Mathf.Abs(q.Y - p.Y) > 0.3f) continue;
            along /= len;
            var o = new Vector3(along.Z, 0f, -along.X);
            if (o.Dot(r - p) > 0f)
            {
                (p, q) = (q, p);
                o = -o;
            }
            float y = Mathf.Max(p.Y, q.Y);
            // a neighbour's roof or a taller part of its own just past the edge, at or over the cornice: a party wall
            var mid = (p + q) * 0.5f + o * (profile.CrownOut + 0.15f);
            if (cover.HeightAt(mid.X, mid.Z, index, none) > y - profile.CrownH - profile.BedH - 0.3f) continue;
            open.Add((p, q, o));
        }
        if (open.Count == 0) return;

        var starts = new Dictionary<(int, int), int>();
        static (int, int) Plan(Vector3 p) => ((int)MathF.Round(p.X * 20f), (int)MathF.Round(p.Z * 20f));
        for (int i = 0; i < open.Count; i++) starts[Plan(open[i].P)] = i;
        var ends = new Dictionary<(int, int), int>();
        for (int i = 0; i < open.Count; i++) ends[Plan(open[i].Q)] = i;

        var crown = new Color(Mathf.Min(wall.R * 1.15f + 0.06f, 1f), Mathf.Min(wall.G * 1.15f + 0.06f, 1f),
            Mathf.Min(wall.B * 1.15f + 0.06f, 1f), 1f);
        foreach (var (p, q, o) in open)
        {
            // the mitre at each end: the offset lines of this edge and its neighbour cross there; no neighbour, no mitre
            Vector3 MitreAt((int, int) at, bool start)
            {
                if (!(start ? ends : starts).TryGetValue(at, out int j)) return o;
                var o2 = open[j].Out;
                float dot = o.Dot(o2);
                if (dot < -0.5f) return o; // a hairpin: leave it square
                return (o + o2) / (1f + dot);
            }
            var mp = MitreAt(Plan(p), true);
            var mq = MitreAt(Plan(q), false);
            bool capP = !ends.ContainsKey(Plan(p)), capQ = !starts.ContainsKey(Plan(q));
            float top = Mathf.Max(p.Y, q.Y);
            // the crown: its top flush with the roof, so it reads as the roof's edge carried out
            CorniceBand(sink, p, q, mp, mq, top - profile.CrownH, top, profile.CrownOut, crown, capP, capQ, true);
            if (profile.BedH > 0f)
                CorniceBand(sink, p, q, mp, mq, top - profile.CrownH - profile.BedH, top - profile.CrownH, profile.BedOut,
                    crown * new Color(0.94f, 0.94f, 0.94f, 1f), capP, capQ, false);
        }
    }

    /// <summary>
    /// One band of a cornice along edge p-q, from <paramref name="y0"/> to <paramref name="y1"/>, reaching
    /// <paramref name="reach"/> out along the mitres: its front, its soffit, its top if asked, and its ends if open.
    /// </summary>
    private static void CorniceBand(FacadeSink sink, Vector3 p, Vector3 q, Vector3 mp, Vector3 mq, float y0, float y1,
        float reach, Color col, bool capP, bool capQ, bool lid)
    {
        Vector3 At(Vector3 a, float y) => new(a.X, y, a.Z);
        var pi0 = At(p, y0); var qi0 = At(q, y0); var pi1 = At(p, y1); var qi1 = At(q, y1);
        var po0 = At(p + mp * reach, y0); var qo0 = At(q + mq * reach, y0);
        var po1 = At(p + mp * reach, y1); var qo1 = At(q + mq * reach, y1);
        CorniceQuad(sink, po0, qo0, qo1, po1, col);                     // front
        CorniceQuad(sink, pi0, qi0, qo0, po0, col);                     // soffit
        if (lid) CorniceQuad(sink, po1, qo1, qi1, pi1, col);            // top
        if (capP) CorniceQuad(sink, pi0, po0, po1, pi1, col);
        if (capQ) CorniceQuad(sink, qo0, qi0, qi1, qo1, col);
    }

    // a quad both ways round (the material culls back faces, and both ways no winding can be wrong), no facade
    private static void CorniceQuad(FacadeSink sink, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col)
    {
        Span<Vector3> tri = stackalloc Vector3[] { a, b, c, a, c, d, a, c, b, a, d, c };
        foreach (var p in tri)
        {
            sink.V.Add(p);
            sink.C.Add(col);
            sink.Uv.Add(new Vector2(0f, -1f));
            sink.Uv2.Add(Vector2.Zero);
            sink.Frames.Add(0f); sink.Frames.Add(0f); sink.Frames.Add(0f); sink.Frames.Add(0f);
        }
    }
}
