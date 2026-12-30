using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Landside;

// Plain C# (Godot's managed vectors only, no engine): linked into the unit tests.

/// <summary>
/// A parking house (<see cref="ParkHouses"/>, #3398) as faces: its floors on columns, a parapet where one could fall, the ramp and the
/// stairs from each floor to the next. On the airport's plane: x east, y up, z south. Every face goes round clockwise seen from its front,
/// as a building's do. A floor is flat and cut into as few triangles as it has corners, so ten of them are cheap to draw from afar.
/// </summary>
public sealed class ParkHouseShape
{
    public const float Parapet = 1.05f, ParapetWide = 0.2f;
    /// <summary>A lamp under a deck: how long, wide and deep, and from one to the next along an aisle.</summary>
    private const float LampLong = 1.5f, LampWide = 0.16f, LampDeep = 0.07f, LampEvery = 7.5f;
    private const float Slab = (float)SiteParkHouse.Slab, Column = 0.4f, Tried = 0.25f, Gate = (float)ParkHouses.Drive / 2 + 0.4f;
    /// <summary>One flight of stairs: how wide, its steps, a step's depth. It goes up from the aisle.</summary>
    public const float FlightWide = 2f, Step = 0.28f;
    public const int Steps = 16;
    private const float FlightSide = 0.3f, FlightLong = Step * (Steps - 1);

    /// <summary>Everything, three corners a face: what lies in the open, then <see cref="Lit"/> corners under a deck, then <see cref="Lines"/> of the bays' lines there, then <see cref="Lamps"/> of its lamps.</summary>
    public List<Vector3> Faces { get; } = new();
    public int Lit => _under.Count;
    public int Lines => _lines.Count;
    public int Lamps => _lamps.Count;
    private readonly List<Vector3> _under = new(), _lines = new(), _lamps = new();

    /// <summary>What one walks up on the stairs, solid and not drawn: a slope over their steps' edges, since a walker takes slopes and no steps.</summary>
    public List<Vector3> Slopes { get; } = new();

    private readonly SiteParkHouse _h;

    /// <summary>What leads from a floor to the next: a hole in the floor above, open at its foot, where the next begins, and at its head, where one arrives.</summary>
    /// <param name="At">Its corner at the foot.</param>
    /// <param name="Along">The way it climbs, <paramref name="Side"/> across it; both unit vectors on the plan.</param>
    private readonly record struct Climb(Vector2 At, Vector2 Along, Vector2 Side, float Long, float Wide)
    {
        public Vector2 P(float along, float side) => At + Along * along + Side * side;
        public Region Hole => new([P(0, 0), P(Long, 0), P(Long, Wide), P(0, Wide)]);

        /// <summary>Whether a place on its edge is its foot, or its head.</summary>
        public (bool Foot, bool Head) End(Vector2 p)
        {
            var (a, s) = ((p - At).Dot(Along), (p - At).Dot(Side));
            bool within = s > -0.05f && s < Wide + 0.05f;
            return (within && MathF.Abs(a) < 0.05f, within && MathF.Abs(a - Long) < 0.05f);
        }
    }

    public ParkHouseShape(SiteParkHouse h, SiteArea area)
    {
        _h = h;
        var towers = h.Towers.ConvertAll(t => new Region(Plan(t.Outer)));
        var ground = new List<Region> { new(Plan(area.Outer), area.Holes.Select(o => (IReadOnlyList<Vector2>)Plan(o))) };
        foreach (var t in towers) ground = ForecourtShape.Without(ground, t);

        var (u, v) = (Way(h.U), Way(h.V));
        var ramp = new Climb(Flat(h.At(h.RampU, h.RampV)), u, v, (float)SiteParkHouse.RampLong, (float)SiteParkHouse.RampWide);
        // the stairs begin at the aisle and climb away from it
        var up = h.StairUp ? -1 : 1;
        var stair = new Climb(Flat(h.At(h.StairU + FlightSide, h.StairV + (h.StairUp ? SiteParkHouse.StairDeep : 0))), v * up, u, FlightLong, FlightWide);
        var climbs = new[] { ramp, stair };
        var deck = ground;
        foreach (var c in climbs) deck = ForecourtShape.Without(deck, c.Hole);

        Floor(ground, 0, (float)(h.Base - h.Foot));
        Rails(ground, 0, towers, []);
        for (int k = 1; k < h.Floors; k++)
        {
            Floor(deck, k, Slab);
            Rails(deck, k, towers, climbs);
        }
        for (int k = 0; k + 1 < h.Floors; k++)
        {
            Ramp(ramp, k);
            Stairs(stair, k);
        }
        if (h.GateLong > 0) Doorstep();
        foreach (var c in h.Columns)
        {
            var (p, a, b) = (Flat(c), u * (Column / 2), v * (Column / 2));
            Block([p - a - b, p + a - b, p + a + b, p - a + b], _ => Y(0) - 0.02f, _ => Y(h.Floors - 1) - Slab + 0.02f, lid: false, lit: _ => true);
        }
        for (int k = 0; k + 1 < h.Floors; k++) { HangLamps(area, k); DrawBays(k); }
        Faces.AddRange(_under);
        Faces.AddRange(_lines);
        Faces.AddRange(_lamps);
    }

    private float Y(int floor) => (float)_h.Up(floor);
    private static Vector2 Flat(SitePoint p) => new((float)p.X, (float)-p.Y);
    private static Vector2 Way(SitePoint d) => new((float)d.X, (float)-d.Y);
    private static List<Vector2> Plan(IEnumerable<SitePoint> ring) => [.. ring.Select(Flat)];

    private void Floor(List<Region> parts, int k, float thick)
    {
        float y = Y(k);
        foreach (var r in parts)
        {
            var t = r.Triangles();
            for (int i = 0; i + 2 < t.Count; i += 3)
            {
                Vector3 At(int j, float by) => new(t[i + j].X, y - by, t[i + j].Y);
                ForecourtShape.Face(k < _h.Floors - 1 ? _under : Faces, At(0, 0), At(1, 0), At(2, 0), Vector3.Up);
                if (k > 0) ForecourtShape.Face(_under, At(0, thick), At(1, thick), At(2, thick), Vector3.Down);
            }
            foreach (var (a, b) in r.Edges())
                ForecourtShape.Quad(Faces, new(a.X, y, a.Y), new(b.X, y, b.Y), new(b.X, y - thick, b.Y), new(a.X, y - thick, a.Y), new Vector3(b.Y - a.Y, 0, a.X - b.X));
        }
    }

    /// <summary>A parapet inside every edge of a floor, but where one drives or walks off it and before what stands there.</summary>
    private void Rails(List<Region> parts, int k, List<Region> towers, Climb[] climbs)
    {
        bool top = k == _h.Floors - 1;
        var (door, inside) = (Flat(_h.Door), Flat(_h.Inside));
        var drive = (door - inside).Normalized();
        bool Open(Vector2 p)
        {
            if (towers.Any(t => t.EdgeDistance(p) < 0.3f)) return true;
            if (k == 0) return MathF.Abs((p - door).Cross(drive)) < Gate && (p - inside).Dot(drive) > 0 && p.DistanceTo(door) < 3 * Gate || p.DistanceTo(Flat(_h.Gate)) < (float)SiteParkHouse.GateWide / 2;
            // where one arrives, and where the next begins, which on the top floor none does
            return climbs.Any(c => c.End(p) is var e && (e.Head || e.Foot && !top));
        }
        foreach (var (a, b) in parts.SelectMany(r => r.Edges()))
        {
            float len = a.DistanceTo(b);
            if (len < 0.05f) continue;
            var (dir, n) = ((b - a) / len, Math.Max(1, (int)MathF.Ceiling(len / Tried)));
            var into = new Vector2(-dir.Y, dir.X) * ParapetWide;
            for (int from = -1, i = 0; i <= n; i++)
            {
                bool stands = i < n && !Open(a + dir * (len * (i + 0.5f) / n));
                if (stands && from < 0) from = i;
                if (stands || from < 0) continue;
                var (p, q) = (a + dir * (len * from / n), a + dir * (len * i / n));
                Block([p, q, q + into, p + into], _ => Y(k) - 0.02f, _ => Y(k) + Parapet, lit: side => side == 2 && !top);
                from = -1;
            }
        }
    }

    /// <summary>
    /// The lines of a covered floor's bays, one side of each and one along the closed ends of all that lie side by side: the house's own faces, since a street's paint lies in the sun and the
    /// night, and is as grey as the floor in the lamps' light. The top floor's are street paint (<c>ParkHouseLeaves.Roads</c>).
    /// </summary>
    private void DrawBays(int k)
    {
        const double Wide = 0.1, Over = 0.012;
        float y = Y(k) + (float)Over;
        void Line(SitePoint a, SitePoint b, SitePoint across)
        {
            Vector3 P(SitePoint p, double s) { var q = Flat(p + across * (Wide / 2 * s)); return new(q.X, y, q.Y); }
            ForecourtShape.Quad(_lines, P(a, -1), P(b, -1), P(b, 1), P(a, 1), Vector3.Up);
        }
        (SitePoint From, SitePoint To, SitePoint Way)? end = null;
        foreach (var (at, heading) in _h.Bays(k))
        {
            var way = new SitePoint(Math.Cos(heading), Math.Sin(heading));
            var side = new SitePoint(-way.Y, way.X);
            var corner = at - side * (ParkingBay.StandardWidth / 2) - way * (ParkingBay.StandardDepth / 2);
            Line(corner, corner + way * ParkingBay.StandardDepth, side);
            var next = corner + side * ParkingBay.StandardWidth;
            // (a row runs along the house, its bays' sides that way or the other)
            if (end is { } e && e.Way.DistanceTo(way) < 0.01 && e.To.DistanceTo(corner) < 0.05) end = e with { To = next };
            else if (end is { } o && o.Way.DistanceTo(way) < 0.01 && o.From.DistanceTo(next) < 0.05) end = o with { From = corner };
            else
            {
                if (end is { } done) Line(done.From, done.To, done.Way);
                end = (corner, next, way);
            }
        }
        if (end is { } last) Line(last.From, last.To, last.Way);
    }

    /// <summary>A row of lamps along every aisle, under the deck over a floor: none where the ramp or the stairs go up through it.</summary>
    private void HangLamps(SiteArea area, int k)
    {
        var ring = area.Outer.ConvertAll(_h.In);
        double u0 = ring.Min(p => p.X) + 2, u1 = ring.Max(p => p.X) - 2;
        var rows = new List<double>();
        foreach (var row in _h.Rows)
        {
            double v = _h.In(row.From + new SitePoint(Math.Cos(row.Heading), Math.Sin(row.Heading)) * ((ParkingBay.StandardDepth + SiteParkHouse.Aisle) / 2)).Y;
            if (!rows.Exists(r => Math.Abs(r - v) < 1.5)) rows.Add(v);
        }
        bool Through(double u, double v, double atU, double atV, double wide, double deep) => u > atU - LampLong && u < atU + wide + LampLong && v > atV - 0.5 && v < atV + deep + 0.5;
        var (along, across) = (Way(_h.U) * (LampLong / 2), Way(_h.V) * (LampWide / 2));
        float top = Y(k + 1) - Slab + 0.01f, low = top - LampDeep;
        int n = Math.Max(1, (int)((u1 - u0) / LampEvery));
        foreach (double v in rows)
            for (int i = 0; i < n; i++)
            {
                double u = u0 + (u1 - u0) * (i + 0.5) / n;
                var at = _h.At(u, v);
                if (!SiteGeometry.InRing(area.Outer, at) || SiteGeometry.NearestOnRing(area.Outer, at).Distance < 1 || area.Holes.Exists(o => SiteGeometry.InRing(o, at))) continue;
                if (Through(u, v, _h.RampU, _h.RampV, SiteParkHouse.RampLong, SiteParkHouse.RampWide) || Through(u, v, _h.StairU, _h.StairV, SiteParkHouse.StairWide, SiteParkHouse.StairDeep)) continue;
                if (_h.Towers.Exists(t => SiteGeometry.InRing(t.Outer, at) || SiteGeometry.NearestOnRing(t.Outer, at).Distance < 1)) continue;
                var c = Flat(at);
                Vector3 P(int a, int s, float y) { var p = c + along * a + across * s; return new(p.X, y, p.Y); }
                ForecourtShape.Quad(_lamps, P(-1, -1, low), P(1, -1, low), P(1, 1, low), P(-1, 1, low), Vector3.Down);
                foreach (int s in new[] { -1, 1 }) ForecourtShape.Quad(_lamps, P(-1, s, low), P(1, s, low), P(1, s, top), P(-1, s, top), new Vector3(across.X, 0, across.Y) * s);
            }
    }

    /// <summary>The slab one walks up from the ground outside to the gap in the wall.</summary>
    private void Doorstep()
    {
        var (gate, to) = (Flat(_h.Gate), Way(_h.GateOut));
        var half = new Vector2(-to.Y, to.X) * ((float)SiteParkHouse.GateWide / 2 + 0.2f);
        var end = gate + to * (float)_h.GateLong;
        float far = (float)_h.GateUp;
        Block([gate - half, end - half, end + half, gate + half], _ => MathF.Min(Y(0), far) - 0.4f, p => p.DistanceTo(gate) < p.DistanceTo(end) ? Y(0) : far);
    }

    private void Ramp(Climb c, int k)
    {
        const float Rail = 0.9f, Wide = 0.2f;
        // (the last one goes up into the open)
        var on = k + 2 < _h.Floors ? _under : Faces;
        float[] at = [0, 1.5f, 3, (float)SiteParkHouse.RampLong - 3, (float)SiteParkHouse.RampLong - 1.5f, (float)SiteParkHouse.RampLong];
        float Up(float a) => Y(k) + (float)SiteParkHouse.Rise(a);
        // (on the ground nobody walks under it)
        float Under(float a) => k == 0 ? Y(0) - 0.02f : Up(a) - Slab;
        Vector3 P(float a, float s, float y) { var p = c.P(a, s); return new(p.X, y, p.Y); }
        for (int i = 0; i + 1 < at.Length; i++)
        {
            var (a, b) = (at[i], at[i + 1]);
            ForecourtShape.Quad(on, P(a, 0, Up(a)), P(b, 0, Up(b)), P(b, c.Wide, Up(b)), P(a, c.Wide, Up(a)), Vector3.Up);
            if (k > 0) ForecourtShape.Quad(_under, P(a, 0, Under(a)), P(b, 0, Under(b)), P(b, c.Wide, Under(b)), P(a, c.Wide, Under(a)), Vector3.Down);
            foreach (var (outer, inner) in new[] { (0f, Wide), (c.Wide, c.Wide - Wide) })
            {
                var side = c.Side * (outer - inner);
                var way = new Vector3(side.X, 0, side.Y);
                ForecourtShape.Quad(_under, P(a, outer, Under(a)), P(b, outer, Under(b)), P(b, outer, Up(b) + Rail), P(a, outer, Up(a) + Rail), way);
                ForecourtShape.Quad(on, P(a, inner, Up(a)), P(b, inner, Up(b)), P(b, inner, Up(b) + Rail), P(a, inner, Up(a) + Rail), -way);
                ForecourtShape.Quad(on, P(a, inner, Up(a) + Rail), P(b, inner, Up(b) + Rail), P(b, outer, Up(b) + Rail), P(a, outer, Up(a) + Rail), Vector3.Up);
            }
        }
        // the two parapets' ends, and the slab's at its head
        foreach (var (a, way) in new[] { (0f, -1), (c.Long, 1) })
            foreach (float s in new[] { 0f, c.Wide - Wide })
                ForecourtShape.Quad(on, P(a, s, Up(a)), P(a, s + Wide, Up(a)), P(a, s + Wide, Up(a) + Rail), P(a, s, Up(a) + Rail), new Vector3(c.Along.X, 0, c.Along.Y) * way);
        ForecourtShape.Quad(_under, P(c.Long, 0, Under(c.Long)), P(c.Long, c.Wide, Under(c.Long)), P(c.Long, c.Wide, Up(c.Long)), P(c.Long, 0, Up(c.Long)), new Vector3(c.Along.X, 0, c.Along.Y));
    }

    private void Stairs(Climb c, int k)
    {
        var on = k + 2 < _h.Floors ? _under : Faces;
        float rise = (float)SiteParkHouse.Storey / Steps;
        Vector3 P(float a, float s, float y) { var p = c.P(a, s); return new(p.X, y, p.Y); }
        var (along, side) = (new Vector3(c.Along.X, 0, c.Along.Y), new Vector3(c.Side.X, 0, c.Side.Y));
        float Under(float a) => k == 0 ? Y(0) - 0.02f : Y(k) + a / FlightLong * ((float)SiteParkHouse.Storey - rise) + rise - Slab;
        for (int i = 0; i < Steps; i++)
        {
            // (the last riser goes up to the floor itself)
            var (a, y) = (i * Step, Y(k) + i * rise);
            ForecourtShape.Quad(on, P(a, 0, y), P(a, c.Wide, y), P(a, c.Wide, y + rise), P(a, 0, y + rise), -along);
            if (i == Steps - 1) break;
            float b = a + Step;
            ForecourtShape.Quad(on, P(a, 0, y + rise), P(b, 0, y + rise), P(b, c.Wide, y + rise), P(a, c.Wide, y + rise), Vector3.Up);
            ForecourtShape.Quad(_under, P(a, 0, Under(a)), P(b, 0, Under(b)), P(b, 0, y + rise), P(a, 0, y + rise), -side);
            ForecourtShape.Quad(_under, P(a, c.Wide, Under(a)), P(b, c.Wide, Under(b)), P(b, c.Wide, y + rise), P(a, c.Wide, y + rise), side);
        }
        ForecourtShape.Quad(Slopes, P(-Step, 0, Y(k)), P(c.Long, 0, Y(k + 1)), P(c.Long, c.Wide, Y(k + 1)), P(-Step, c.Wide, Y(k)), Vector3.Up);
        if (k > 0) ForecourtShape.Quad(_under, P(0, 0, Under(0)), P(c.Long, 0, Under(c.Long)), P(c.Long, c.Wide, Under(c.Long)), P(0, c.Wide, Under(0)), Vector3.Down);
        else ForecourtShape.Quad(_under, P(c.Long, 0, Y(0)), P(c.Long, c.Wide, Y(0)), P(c.Long, c.Wide, Y(1) - Slab), P(c.Long, 0, Y(1) - Slab), along);
    }

    /// <summary>A block on a quad of the plan.</summary>
    private void Block(Vector2[] q, Func<Vector2, float> bottom, Func<Vector2, float> top, bool lid = true, Func<int, bool>? lit = null)
    {
        var mid = (q[0] + q[1] + q[2] + q[3]) / 4;
        Vector3 Low(int i) => new(q[i].X, bottom(q[i]), q[i].Y);
        Vector3 High(int i) => new(q[i].X, top(q[i]), q[i].Y);
        if (lid) ForecourtShape.Quad(Faces, High(0), High(1), High(2), High(3), Vector3.Up);
        for (int i = 0; i < 4; i++)
        {
            int j = (i + 1) % 4;
            var off = (q[i] + q[j]) / 2 - mid;
            ForecourtShape.Quad(lit?.Invoke(i) == true ? _under : Faces, Low(i), Low(j), High(j), High(i), new Vector3(off.X, 0, off.Y));
        }
    }
}
