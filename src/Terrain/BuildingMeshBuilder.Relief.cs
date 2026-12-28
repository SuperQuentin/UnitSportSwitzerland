using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

// Facade relief on town blocks (#2459): a town block's era decides how its facade is dressed. The shader draws the
// string course, the window surrounds, lintels and quoins from the dress each wall triangle carries in CUSTOM0.w; the
// mesh carries a cornice along each flat roof's open edge (High detail, appended to the building's own mesh: no draw
// call of its own). Built once with the tile, never per frame.
public static partial class BuildingMeshBuilder
{
    /// <summary>Builds without the town dress (no cornices, plain walls): `--no-relief` for before/after shots,
    /// `--balconycheck --relief` measures its cost.</summary>
    public static bool ReliefOff { get; set; } = System.Environment.GetCommandLineArgs().Contains("--no-relief");

    /// <summary>A cornice's profile by dress (metres): the crown's height and reach, the bed moulding's under it.</summary>
    public readonly record struct CorniceProfile(float CrownH, float CrownOut, float BedH, float BedOut);

    public static CorniceProfile CorniceOf(FacadeDress relief) => relief switch
    {
        FacadeDress.Historic => new(0.30f, 0.42f, 0.22f, 0.16f),
        FacadeDress.Interwar => new(0.24f, 0.28f, 0f, 0f),
        FacadeDress.Modern or FacadeDress.EstateBand or FacadeDress.EstateLoggia => new(0.16f, 0.10f, 0f, 0f),
        _ => default,
    };

    /// <summary>Shortest flat-roof edge that takes a cornice, metres.</summary>
    private const float CorniceMinEdge = 1.0f;

    /// <summary>
    /// The cornice along each open edge of a building's flat roofs (one no other flat face shares, with no roof of its
    /// own or a neighbour's over the strip just past it: a party wall or a taller part takes none): the crown's front,
    /// soffit and top, and on a historic block the bed moulding under it, one sloping cove face. Each edge meets the next at
    /// a mitre (its offset lines' crossing), and an edge without a neighbour is closed at that end. Its tone is the
    /// wall's own, lighter (a moulding in the render, not a stone of another colour).
    /// </summary>
    private static void AppendCornices(Building b, int index, FacadeDress relief, Color wall, RoofCover cover, FacadeSink sink)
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
            if (len < 0.02f || Mathf.Abs(q.Y - p.Y) > 0.3f) continue;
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

        static (int, int) Plan(Vector3 p) => ((int)MathF.Round(p.X * 20f), (int)MathF.Round(p.Z * 20f));
        var starts = new Dictionary<(int, int), int>();
        var ends = new Dictionary<(int, int), int>();
        // the TIN cuts a straight roof edge into many: a run of edges in line (and level) is one cornice
        for (int i = 0; i < open.Count; i++) starts[Plan(open[i].P)] = i;
        bool InLine(int i, int j) => open[i].Out.Dot(open[j].Out) > 0.999f && Mathf.Abs(open[i].Q.Y - open[j].P.Y) < 0.05f;
        var merged = new List<(Vector3 P, Vector3 Q, Vector3 Out)>(open.Count);
        var follows = new bool[open.Count];
        for (int i = 0; i < open.Count; i++)
            if (starts.TryGetValue(Plan(open[i].Q), out int j) && j != i && InLine(i, j)) follows[j] = true;
        var taken = new bool[open.Count];
        for (int i = 0; i < open.Count; i++)
        {
            if (follows[i] || taken[i]) continue;
            taken[i] = true;
            var (p, q, o) = open[i];
            int at = i;
            while (starts.TryGetValue(Plan(open[at].Q), out int j) && !taken[j] && InLine(at, j))
            {
                taken[j] = true;
                q = open[j].Q;
                at = j;
            }
            merged.Add((p, q, o));
        }
        // a loop of edges all in line cannot close: what is left is a ring of runs
        for (int i = 0; i < open.Count; i++)
            if (!taken[i]) merged.Add(open[i]);
        // a short run left alone (a notch, a step in the facade) takes none
        open = merged.FindAll(e => new Vector2(e.Q.X - e.P.X, e.Q.Z - e.P.Z).Length() >= CorniceMinEdge);
        if (open.Count == 0) return;
        starts.Clear();
        for (int i = 0; i < open.Count; i++) starts[Plan(open[i].P)] = i;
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
                    crown * new Color(0.94f, 0.94f, 0.94f, 1f), capP, capQ, false, cove: true);
        }
    }

    /// <summary>
    /// One band of a cornice along edge p-q, from <paramref name="y0"/> to <paramref name="y1"/>, reaching
    /// <paramref name="reach"/> out along the mitres: its front, its soffit, its top if asked, and its ends if open.
    /// </summary>
    private static void CorniceBand(FacadeSink sink, Vector3 p, Vector3 q, Vector3 mp, Vector3 mq, float y0, float y1,
        float reach, Color col, bool capP, bool capQ, bool lid, bool cove = false)
    {
        Vector3 At(Vector3 a, float y) => new(a.X, y, a.Z);
        var pi0 = At(p, y0); var qi0 = At(q, y0); var pi1 = At(p, y1); var qi1 = At(q, y1);
        var po0 = At(p + mp * reach, y0); var qo0 = At(q + mq * reach, y0);
        var po1 = At(p + mp * reach, y1); var qo1 = At(q + mq * reach, y1);
        var along = new Vector3(q.X - p.X, 0f, q.Z - p.Z).Normalized();
        var o = new Vector3(along.Z, 0f, -along.X);
        if (o.Dot(mp) < 0f) o = -o;
        if (cove)
        {
            // a cove: one face sloping from the wall at its foot out to its reach at its top (its small open ends sit
            // under the crown's caps)
            Face(sink, pi0, qi0, qo1, po1, o + Vector3.Down, col, Plain);
            return;
        }
        Face(sink, po0, qo0, qo1, po1, o, col, Plain);                  // front
        Face(sink, pi0, qi0, qo0, po0, Vector3.Down, col, Plain);       // soffit
        if (lid) Face(sink, po1, qo1, qi1, pi1, Vector3.Up, col, Plain); // top
        if (capP) Face(sink, pi0, po0, po1, pi1, -along, col, Plain);
        if (capQ) Face(sink, qo0, qi0, qi1, qo1, along, col, Plain);
    }
}
