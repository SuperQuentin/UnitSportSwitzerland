using System;
using System.Linq;
using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

// A housing-estate block's street level (#2675, S39): a concrete canopy over each of its entrances (not its shops), and a plinth along the foot
// of its walls, broken at the doors. Appended to the building's own mesh at High detail (no draw call of its own, no
// material of its own), built once with the tile or leaf, never per frame. Its balcony bands and loggias are a facade dress
// the shader draws (FacadeDress.EstateBand, EstateLoggia: building.gdshaderinc town_dress), no triangle of their own: as
// balcony pieces they cost 29 % more triangles on Onex, Le Lignon, Meyrin and Lausanne's tiles (--balconycheck --estates).
public static partial class BuildingMeshBuilder
{
    /// <summary>A canopy's reach past the door on each side, its depth out of the wall and its slab's thickness, metres.</summary>
    public const float CanopySide = 0.6f, CanopyDepth = 1.3f, CanopyThick = 0.16f;

    /// <summary>How far over the door's head a canopy's underside is, metres.</summary>
    public const float CanopyOverHead = 0.35f;

    /// <summary>A plinth's top over the ground floor, how far it stands out of the wall, and the gap it leaves round a door (its ends
    /// 2 cm inside the doorstep, whose sides stand 20 cm past the door: never in one plane), metres.</summary>
    public const float PlinthOverFloor = 0.55f, PlinthOut = 0.08f, PlinthDoorGap = 0.18f;

    /// <summary>
    /// Where the ground falls this far under the ground floor anywhere along the walls, metres, there is no plinth: a slope
    /// building's tall base is dressed as a wall of its own (#2777), and the two never stand on each other.
    /// </summary>
    public const float PlinthMaxDrop = 3f;

    /// <summary>No estate plinth: the "before" of <c>--estatedoors --plinthcost</c>.</summary>
    internal static bool PlinthOff { get; set; }

    /// <summary>The plinth's colour: a darker washed concrete than the render above (linear).</summary>
    private static readonly Color PlinthColor = new Color(0.55f, 0.54f, 0.51f).SrgbToLinear();

    /// <summary>The share of estate blocks whose balconies run as continuous bands; the rest are loggias (Onex, Meyrin, Les Avanchets).</summary>
    public const float EstateBandShare = 0.55f;

    /// <summary>
    /// An estate block's dress: bands or loggias, by its register building so that it is the same on every tile, leaf and peer
    /// (without one, its height and outline's size, which no frame changes).
    /// </summary>
    public static FacadeDress EstateDress(Building b)
    {
        uint key = b.Egid != 0 ? b.Egid : (uint)MathF.Round((b.MaxY - b.MinY) * 10f) * 2654435761u ^ (uint)b.TriangleCount * 40503u;
        key ^= key >> 16; key *= 0x7feb352du; key ^= key >> 15; key *= 0x846ca68bu; key ^= key >> 16;
        return (key & 0xffff) / 65536f < EstateBandShare ? FacadeDress.EstateBand : FacadeDress.EstateLoggia;
    }

    /// <summary>The canopies over the doors of building <paramref name="index"/> and the plinth along its walls' foot.</summary>
    private static void AppendEstate(BuildingTile tile, Building b, int index, DoorSpot[]? doors, List<WallRun> runs,
        HashSet<(float, float, float)>? semi, ChunkGrid? ground, float storey, float storeyCount, FacadeSink sink)
    {
        var slab = Balconies.Concrete;
        if (doors != null)
            foreach (var d in doors)
            {
                // a shop or a venue has its own front, awning and sign over its door: the slab would cut through them (#3160)
                if (d.Index != index || d.Unit || d.Span > 0 || d.Venue > 0) continue;
                var o = new Vector3(d.Outward.X, 0f, d.Outward.Z);
                if (o.LengthSquared() < 1e-6f) continue;
                AppendCanopy(d.Position, o.Normalized(), d.Width, d.Height, slab, sink);
                if (d.Entrance is { } shape) AppendEntrancePanel(b, d, o.Normalized(), shape, runs, storey, storeyCount, sink);
            }
        if (!PlinthOff) AppendPlinth(tile, b, index, doors, runs, semi, ground, sink);
    }

    /// <summary>A window's opening in its column of the grid and with its folded shutters, as shares of the column, and its head as a
    /// share of the storey: building.gdshaderinc's (wlo, whi, leaf_w). Blocks of more than five storeys have no shutters.</summary>
    private const float GlassLo = 0.30f, GlassHi = 0.70f, ShutterLo = 0.10f, ShutterHi = 0.90f, WindowHead = 0.76f;

    /// <summary>
    /// The plain panel round an estate's entrance (#3145), 2 cm out of the wall: behind the bells, the letterboxes and the side
    /// glass, up to the canopy. The window grid knows no doors, so the panel runs on past every window it touches, shutters
    /// and all: none is cut in half. Always drawn, or a window would vanish as one walks up. 14 triangles at most.
    /// </summary>
    private static void AppendEntrancePanel(Building b, DoorSpot d, Vector3 out_, EstateEntrance.Shape shape, List<WallRun> runs,
        float storey, float storeyCount, FacadeSink sink)
    {
        var along = new Vector3(out_.Z, 0f, -out_.X);
        var (from, to) = EstateEntrance.Reach(shape);
        float jamb = d.Width / 2f + EstateEntrance.Jamb, lintel = d.Height + EstateEntrance.Jamb;
        float head = lintel + EstateEntrance.TransomHeight + 0.03f;   // 2 cm under the top of the glass's frame
        if (RunAt(b, d.Position, out_, runs) is { } run)
        {
            // the panel's ends in the run's grid (u stretched to whole columns), each moved out past the window it stands in
            float sign = run.Tangent.Dot(along) >= 0f ? 1f : -1f;
            float u0 = d.Position.X * run.Tangent.X + d.Position.Z * run.Tangent.Z - run.Start;
            bool shutters = storeyCount < 5.5f && storey < 3.6f;
            float lo = shutters ? ShutterLo : GlassLo, hi = shutters ? ShutterHi : GlassHi;
            float Past(float x, float way)
            {
                float c = (u0 + sign * x) * run.Scale / WindowSpacing, col = Mathf.Floor(c), f = c - col;
                if (f <= lo - 0.02f || f >= hi + 0.02f) return x;
                float edge = sign * way > 0f ? hi : lo, u = (col + edge) * WindowSpacing / run.Scale + sign * way * 0.08f;
                return sign * (Mathf.Clamp(u, 0f, run.Length) - u0);
            }
            from = Mathf.Min(from, Past(from, -1f));
            to = Mathf.Max(to, Past(to, 1f));
            float row = Mathf.Floor((d.Position.Y + d.Height / 2f - b.FloorY) / storey);
            head = Mathf.Max(head, b.FloorY + (row + WindowHead) * storey + 0.12f - d.Position.Y);
        }
        Vector3 P(float a, float y, float o) => d.Position + along * a + Vector3.Up * y + out_ * o;
        const float back = -0.05f, front = EstateEntrance.PanelOut;
        var color = EstateEntrance.PanelLinear; color.A = 1f;
        var side = color * 0.88f; side.A = 1f;
        void Front(float a0, float a1, float y0) => Face(sink, P(a0, y0, front), P(a1, y0, front), P(a1, head, front), P(a0, head, front), out_, color, Plain);
        if (from < -jamb) Front(from, -jamb, 0f);
        if (to > jamb) Front(jamb, to, 0f);
        Front(-jamb, jamb, lintel);
        Face(sink, P(from, head, back), P(to, head, back), P(to, head, front), P(from, head, front), Vector3.Up, side, Plain);
        Face(sink, P(from, 0f, back), P(from, 0f, front), P(from, head, front), P(from, head, back), -along, side, Plain);
        Face(sink, P(to, 0f, back), P(to, 0f, front), P(to, head, front), P(to, head, back), along, side, Plain);
    }

    /// <summary>The wall run with a window grid that <paramref name="at"/> stands on, facing <paramref name="out_"/>; null when none does.</summary>
    private static WallRun? RunAt(Building b, Vector3 at, Vector3 out_, List<WallRun> runs)
    {
        for (int t = 0; t < b.TriangleCount; t++)
        {
            var run = runs[t];
            if (run.Scale <= 0f || Mathf.Abs(run.Tangent.Dot(out_)) > 0.1f) continue;
            float u = at.X * run.Tangent.X + at.Z * run.Tangent.Z - run.Start;
            if (u < 0f || u > run.Length || Mathf.Abs((b.Tri(t).Item1 - at).Dot(out_)) > 0.6f) continue;
            return run;
        }
        return null;
    }

    /// <summary>A flat concrete canopy over a door at <paramref name="at"/> (its sill, on the wall) facing <paramref name="out_"/>: 10 triangles.</summary>
    private static void AppendCanopy(Vector3 at, Vector3 out_, float width, float height, Color color, FacadeSink sink)
    {
        color.A = 1f;
        var along = new Vector3(out_.Z, 0f, -out_.X);
        float hw = Mathf.Max(width, 0.9f) / 2f + CanopySide;
        float y0 = at.Y + Mathf.Max(height, 2.0f) + CanopyOverHead, y1 = y0 + CanopyThick;
        // a hair out of the wall, so its back edge never fights the wall's own faces
        var w0 = new Vector3(at.X, 0f, at.Z) + out_ * 0.02f;
        Vector3 P(float a, float o, float y) => w0 + along * a + out_ * o + new Vector3(0f, y, 0f);
        var side = color * 0.88f; side.A = 1f;
        var under = color * 0.72f; under.A = 1f;
        Face(sink, P(-hw, 0f, y1), P(hw, 0f, y1), P(hw, CanopyDepth, y1), P(-hw, CanopyDepth, y1), Vector3.Up, color, Plain);
        Face(sink, P(-hw, CanopyDepth, y0), P(hw, CanopyDepth, y0), P(hw, CanopyDepth, y1), P(-hw, CanopyDepth, y1), out_, side, Plain);
        Face(sink, P(-hw, 0f, y0), P(-hw, CanopyDepth, y0), P(-hw, CanopyDepth, y1), P(-hw, 0f, y1), -along, side, Plain);
        Face(sink, P(hw, 0f, y0), P(hw, CanopyDepth, y0), P(hw, CanopyDepth, y1), P(hw, 0f, y1), along, side, Plain);
        Face(sink, P(-hw, 0f, y0), P(hw, 0f, y0), P(hw, CanopyDepth, y0), P(-hw, CanopyDepth, y0), Vector3.Down, under, Plain);
    }

    /// <summary>
    /// The plinth: along each wall triangle's foot (an edge at the solid's base), from the base to <see cref="PlinthOverFloor"/>
    /// over the ground floor, a little out of the wall, broken round the building's doors and their glazed fronts, and left out
    /// over a semi-basement's windows. Two walls' pieces meet in a mitre at an outer corner. On a slope it goes down into
    /// the ground, and past <see cref="PlinthMaxDrop"/> there is none. Up to 8 triangles a piece.
    /// </summary>
    private static void AppendPlinth(BuildingTile tile, Building b, int index, DoorSpot[]? doors, List<WallRun> runs,
        HashSet<(float, float, float)>? semi, ChunkGrid? ground, FacadeSink sink)
    {
        float baseY = b.MinY, topY = b.FloorY + PlinthOverFloor;
        if (topY <= baseY + 0.2f) return;
        Span<(float A0, float A1)> keep = stackalloc (float, float)[8];
        var feet = new List<(int T, Vector3 A, Vector3 C, Vector3 Out)>();
        for (int t = 0; t < b.TriangleCount; t++)
        {
            var (p0, p1, p2) = b.Tri(t);
            // a solid's triangles are wound clockwise from outside, as Godot's: the right-hand cross points in (#3127)
            var n = (p2 - p0).Cross(p1 - p0);
            if (n.LengthSquared() < 1e-8f) continue;
            n = n.Normalized();
            if (MathF.Abs(n.Y) > 0.2f) continue;   // a roof or a floor, not a wall
            var out_ = new Vector3(n.X, 0f, n.Z).Normalized();
            // the triangle's foot: its edge whose both ends stand at the base
            if (Foot(p0, p1)) feet.Add((t, p0, p1, out_));
            else if (Foot(p1, p2)) feet.Add((t, p1, p2, out_));
            else if (Foot(p2, p0)) feet.Add((t, p2, p0, out_));
        }
        // each wall's lowest ground, a hand out from the plinth, and how far the building's falls under its floor a metre out
        var foot = new float[feet.Count];
        for (int i = 0; i < feet.Count; i++)
        {
            foot[i] = baseY;
            if (ground == null) continue;
            var (_, a, c, o) = feet[i];
            int steps = Math.Max(1, (int)MathF.Ceiling(new Vector2(c.X - a.X, c.Z - a.Z).Length() / 4f));
            for (int s = 0; s <= steps; s++)
            {
                var p = a.Lerp(c, s / (float)steps);
                if (b.FloorY - Ground(p + o) >= PlinthMaxDrop) return;
                foot[i] = Mathf.Min(foot[i], Ground(p + o * (PlinthOut + 0.1f)) - 0.1f);
            }
        }
        for (int i = 0; i < feet.Count; i++)
        {
            var (t, a, c, out_) = feet[i];
            float y0 = foot[i];
            if (semi != null && semi.Contains((runs[t].Tangent.X, runs[t].Tangent.Z, runs[t].Start))) continue;
            var dir = new Vector3(c.X - a.X, 0f, c.Z - a.Z);
            float len = dir.Length();
            if (len < 0.5f) continue;
            dir /= len;
            // the pieces left between the doors on this wall
            int k = 0;
            keep[k++] = (0f, len);
            if (doors != null)
                foreach (var d in doors)
                {
                    if (d.Index != index || d.Outward.Dot(out_) < 0.8f) continue;
                    var rel = new Vector3(d.Position.X - a.X, 0f, d.Position.Z - a.Z);
                    if (MathF.Abs(rel.Dot(out_)) > 1f) continue;
                    float u = rel.Dot(dir), half = Mathf.Max(Mathf.Max(d.Width, d.Span), 0.9f) / 2f + PlinthDoorGap;
                    for (int j = 0; j < k && k < keep.Length; j++)
                    {
                        var (s0, s1) = keep[j];
                        if (u + half <= s0 || u - half >= s1) continue;
                        keep[j] = (s0, Mathf.Max(s0, u - half));
                        keep[k++] = (Mathf.Min(s1, u + half), s1);
                    }
                }
            var w0 = new Vector3(a.X, 0f, a.Z);
            Vector3 P(float s, float o, float y) => w0 + dir * s + out_ * o + new Vector3(0f, y, 0f);
            var side = PlinthColor * 0.88f; side.A = 1f;
            float m0 = Mitre(t, a, out_, -dir), m1 = Mitre(t, c, out_, dir);
            for (int j = 0; j < k; j++)
            {
                var (s0, s1) = keep[j];
                if (s1 - s0 < 0.3f) continue;
                // the front's ends: past the wall's at an outer corner
                float e0 = s0 <= 0f ? -m0 : s0, e1 = s1 >= len ? len + m1 : s1;
                Face(sink, P(e0, PlinthOut, y0), P(e1, PlinthOut, y0), P(e1, PlinthOut, topY), P(e0, PlinthOut, topY), out_, PlinthColor, Plain);
                Face(sink, P(s0, 0f, topY), P(s1, 0f, topY), P(e1, PlinthOut, topY), P(e0, PlinthOut, topY), Vector3.Up, side, Plain);
                if (e0 >= s0) Face(sink, P(s0, 0f, y0), P(s0, PlinthOut, y0), P(s0, PlinthOut, topY), P(s0, 0f, topY), -dir, side, Plain);
                if (e1 <= s1) Face(sink, P(s1, 0f, y0), P(s1, PlinthOut, y0), P(s1, PlinthOut, topY), P(s1, 0f, topY), dir, side, Plain);
            }
        }

        // How far the front runs on past the wall's end (away along `on`) to meet the next wall's at an outer corner; 0 elsewhere.
        float Mitre(int self, Vector3 end, Vector3 out_, Vector3 on)
        {
            foreach (var (t, a, c, o) in feet)
            {
                float cos = o.Dot(out_), sin = o.Dot(on);
                if (t == self || sin < 0.1f || cos < -0.5f || !(At(a) || At(c))) continue;
                if (semi != null && semi.Contains((runs[t].Tangent.X, runs[t].Tangent.Z, runs[t].Start))) continue;
                return PlinthOut * (1f - cos) / sin;
            }
            return 0f;
            bool At(Vector3 p) => MathF.Abs(p.X - end.X) < 0.02f && MathF.Abs(p.Z - end.Z) < 0.02f;
        }

        float Ground(Vector3 p)
        {
            var (e, n) = tile.Id.Global(p.X, p.Z);
            return (float)ground!.SampleMeshHeight(e, n);
        }

        bool Foot(Vector3 p, Vector3 q) => p.Y <= baseY + 0.3f && q.Y <= baseY + 0.3f;
    }
}
