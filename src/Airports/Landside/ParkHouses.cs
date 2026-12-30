using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Landside;

/// <summary>
/// Which car parks of several floors one can drive into, and how each is laid out (#3398): a ramp, the aisles that lead round it, the bays
/// those reach, a flight of stairs, a way in from the public street. One rule for every airport, from the map's outline and its number of
/// floors. Pure, and the same on every machine: it runs once, where the region is read (<see cref="SiteCarPark.House"/>).
/// </summary>
public static class ParkHouses
{
    /// <summary>The raster an outline is tried on, and what stays free along its edge for a parapet, metres.</summary>
    private const double Cell = 0.5, Edge = 0.6;
    private const double Bay = ParkingBay.StandardWidth, Deep = ParkingBay.StandardDepth;
    /// <summary>One row, an aisle, a row: the next of the same lies back to back with it.</summary>
    private const double Module = 2 * Deep + SiteParkHouse.Aisle;
    /// <summary>How far a street may lie from the wall, how wide and how steep the way in is.</summary>
    public const double Reach = 25, Drive = 6, Steepest = 0.08;
    /// <summary>A floor with fewer bays than this is no car park.</summary>
    public const int Fewest = 8;
    /// <summary>A solid of the survey that takes this share of the outline is the car park itself; a smaller one is a tower in it.</summary>
    public const double Itself = 0.2;

    /// <param name="Tall">Its highest point over its own foot, metres.</param>
    /// <param name="Inside">Most of it stands in the outline; else it only reaches into it, and is none of the car park's.</param>
    public sealed record Solid(uint Egid, SitePoint At, SiteArea Plan, double Tall, bool Inside = true);

    /// <summary>A car park of several floors over the ground: the others are open lots, garages below, or lie on a deck.</summary>
    public static bool Wanted(SiteCarPark p) => p is { Levels: > 1, Underground: false, Layer: 0 } && p.Area.Outer.Count >= 3;

    /// <summary>The house a car park gets, or why it gets none.</summary>
    /// <param name="roads">The airport's streets.</param>
    /// <param name="open">Which of them the public drives on.</param>
    /// <param name="ground">The ground over the airport's plane, NaN unknown.</param>
    /// <param name="solids">What the survey has in the outline.</param>
    /// <param name="near">Where people walk to from it: the stairs are on that side where no tower says otherwise.</param>
    /// <param name="built">Whether another building stands at a place outside: no way in goes through one, or comes from a street under one.</param>
    public static (SiteParkHouse? House, string Why) Of(SiteCarPark park, IReadOnlyList<AccessRoad> roads, Func<AccessRoad, bool> open, Func<SitePoint, double> ground,
        IReadOnlyList<Solid> solids, SitePoint near, Func<SitePoint, bool>? built = null)
    {
        if (!Wanted(park)) return (null, park.Underground ? "underground" : park.Layer != 0 ? "on a deck" : "one floor");
        double area = SiteGeometry.AreaOf(park.Area);
        var own = solids.Where(s => s.Inside && SiteGeometry.AreaOf(s.Plan) >= area * Itself).ToList();
        var towers = solids.Except(own).ToList();
        // as many decks as fit under the survey's roof: a map counts the floors below the ground too
        int floors = own.Count == 0 ? park.Levels : Math.Min(park.Levels, 1 + (int)Math.Floor((own.Max(s => s.Tall) + 0.3) / SiteParkHouse.Storey));
        if (floors < 2) return (null, "one floor over the ground");

        var streets = roads.Where(r => r is { Drivable: true, Restricted: false, Layer: 0, Bridge: false, Tunnel: false } && r.Class is not (RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp)
            && r.Line.Count > 1 && r.Line.Zip(r.Line.Skip(1)).Any(s => Off(park.Area.Outer, s.First, s.Second) < Reach + 5) && open(r)).ToList();
        if (streets.Count == 0) return (null, "no public street beside it");

        string why = $"no room for a ramp of {SiteParkHouse.RampLong:0} m and its aisles";
        SiteParkHouse? best = null;
        double most = 0;
        foreach (double axis in Axes(park.Area.Outer))
        {
            var plan = new Raster(park.Area, towers.ConvertAll(t => t.Plan), axis);
            foreach (var (house, floor) in plan.Best())
            {
                if (floor.Count < Fewest) { why = "no room for a row of bays beside the ramp"; continue; }
                // the way in may cost some bays, so what is left counts
                if (floor.Count <= most) continue;
                if (!Enter(house, floor, park.Area, streets, ground, towers, built)) { why = "no way in from a public street"; continue; }
                if (floor.Count - house.Kept.Count <= most) continue;
                (best, most) = (house, floor.Count - house.Kept.Count);
                Stairs(house, floor, park.Area, towers, near);
                house.Rows = Rows(house, floor);
                house.Columns = Columns(house, park.Area, plan);
            }
        }
        if (best == null) return (null, why);
        best.Floors = floors;
        best.Solids = own.ConvertAll(s => new SiteSolid(s.Egid, s.At));
        best.Towers = towers.ConvertAll(t => t.Plan);
        Gate(best, park.Area, ground);
        best.Foot = Math.Round(LandsideRules.Every([.. park.Area.Outer, park.Area.Outer[0]], 5).Select(ground).Where(double.IsFinite).Append(best.Base).Min() - 0.6, 2);
        return (best, "");
    }

    /// <summary>
    /// The place in the wall nearest to the stairs where one walks in past nothing that stands, as far as an aisle: a bay in the way is kept
    /// free on the ground floor. Best where the ground outside lies as high; a slope makes up the rest, since a walker takes no step.
    /// </summary>
    private static void Gate(SiteParkHouse h, SiteArea area, Func<SitePoint, double> ground)
    {
        const double Wide = SiteParkHouse.GateWide / 2, Steep = 0.2, Longest = 8;
        var stairs = h.At(h.StairU + SiteParkHouse.StairWide / 2, h.StairV + SiteParkHouse.StairDeep / 2);
        var bays = h.Bays(0).Select(b => (b.At, In: h.In(b.At))).ToList();
        var ring = area.Outer;
        double Lies(SitePoint p) => ground(p) is var g && double.IsNaN(g) ? h.Base : g;
        double least = double.MaxValue;
        // (without one: out where the cars go)
        (h.Gate, h.GateOut) = (h.Door, (h.Door - h.Inside) * (1 / Math.Max(1e-6, h.Door.DistanceTo(h.Inside))));
        List<SitePoint> kept = [];
        for (int i = 0; i < ring.Count; i++)
        {
            var (a, d) = (ring[i], ring[(i + 1) % ring.Count] - ring[i]);
            if (d.Length < 3) continue;
            // (an outline goes round anticlockwise: out is on the right)
            var way = d * (1 / d.Length);
            var to = new SitePoint(way.Y, -way.X);
            for (double s = 1.5; s <= d.Length - 1.5; s += 0.5)
            {
                var p = a + way * s;
                if (p.DistanceTo(stairs) >= least || p.DistanceTo(h.Door) < Drive) continue;
                double cost = p.DistanceTo(stairs) + 10 * Math.Max(0, Math.Abs(Lies(p + to * 3) - h.Base) - 0.4);
                if (cost >= least || Strip(p, to, way) is not { } lost || cost + 2 * lost.Count >= least) continue;
                (h.Gate, h.GateOut, least, kept) = (p, to, cost + 2 * lost.Count, lost);
            }
        }
        if (least == double.MaxValue) return;
        h.Kept.AddRange(kept);
        double run = 1.5;
        while (run < Longest && Math.Abs(Lies(h.Gate + h.GateOut * run) - h.Base) > run * Steep) run += 0.5;
        // (the ground beside the wall is laid a little under the floor: its end lies in it)
        (h.GateLong, h.GateUp) = (run, Math.Round(Math.Clamp(Lies(h.Gate + h.GateOut * run), h.Base - run * Steep, h.Base + run * Steep) - 0.2, 2));

        // the bays in the way in from here; null where something stands in it
        List<SitePoint>? Strip(SitePoint p, SitePoint to, SitePoint way)
        {
            var lost = new List<SitePoint>();
            for (double t = 0.4; t < Edge + Deep + 1; t += 0.4)
                foreach (double b in new[] { -Wide, 0, Wide })
                {
                    var at = p - to * t + way * b;
                    var q = h.In(at);
                    if (!SiteGeometry.InRing(ring, at) || area.Holes.Any(o => SiteGeometry.InRing(o, at)) || h.Towers.Any(o => SiteGeometry.InRing(o.Outer, at) || SiteGeometry.NearestOnRing(o.Outer, at).Distance < 0.5)) return null;
                    if (Within(q, h.StairU, h.StairV, SiteParkHouse.StairWide, SiteParkHouse.StairDeep) || Within(q, h.RampU, h.RampV, SiteParkHouse.RampLong, SiteParkHouse.RampWide)) return null;
                    if (h.Columns.Exists(c => c.DistanceTo(at) < 0.7)) return null;
                    foreach (var bay in bays)
                        if (Math.Abs(bay.In.X - q.X) < Bay / 2 && Math.Abs(bay.In.Y - q.Y) < Deep / 2 && !lost.Contains(bay.At)) lost.Add(bay.At);
                }
            return lost.Count > 2 ? null : lost;
        }

        static bool Within(SitePoint q, double u, double v, double wide, double deep) => q.X > u && q.X < u + wide && q.Y > v && q.Y < v + deep;
    }

    private static double Off(IReadOnlyList<SitePoint> ring, SitePoint a, SitePoint b)
    {
        int n = Math.Max(1, (int)Math.Ceiling(a.DistanceTo(b) / 5));
        return Enumerable.Range(0, n + 1).Select(i => a + (b - a) * ((double)i / n)).Min(p => SiteGeometry.InRing(ring, p) ? 0 : SiteGeometry.NearestOnRing(ring, p).Distance);
    }

    /// <summary>The ways its long walls run, the longest first, each within a quarter turn and none twice; and square to them.</summary>
    private static List<double> Axes(IReadOnlyList<SitePoint> ring)
    {
        const double Alike = 6 * Math.PI / 180, Right = Math.PI / 2;
        // (a curved or a notched wall is many short edges: they count together)
        var walls = new List<(double Way, double Long)>();
        for (int i = 0; i < ring.Count; i++)
        {
            var d = ring[(i + 1) % ring.Count] - ring[i];
            if (d.Length < 1) continue;
            double way = (Math.Atan2(d.Y, d.X) % Right + Right) % Right;
            int k = walls.FindIndex(w => Math.Abs(Math.IEEERemainder(w.Way - way, Right)) < Alike);
            if (k < 0) walls.Add((way, d.Length)); else walls[k] = (walls[k].Way, walls[k].Long + d.Length);
        }
        return walls.OrderByDescending(w => w.Long).ThenBy(w => w.Way).Take(3).SelectMany(w => new[] { w.Way, w.Way + Right }).ToList();
    }

    private readonly record struct Slot(double U, double V, bool Up);

    /// <summary>An outline on a raster in one frame: what is free of the edge, the holes and the towers.</summary>
    private sealed class Raster
    {
        private readonly SitePoint _origin;
        private readonly double _axis;
        private readonly int _nu, _nv;
        /// <summary>Free cells before each one, over both ways.</summary>
        private readonly int[,] _sum;

        public Raster(SiteArea area, List<SiteArea> towers, double axis)
        {
            _axis = axis;
            var frame = new SiteParkHouse { Axis = axis };
            var ring = area.Outer.ConvertAll(frame.In);
            var (u0, v0) = (ring.Min(p => p.X), ring.Min(p => p.Y));
            _origin = frame.At(u0, v0);
            (_nu, _nv) = ((int)Math.Ceiling((ring.Max(p => p.X) - u0) / Cell), (int)Math.Ceiling((ring.Max(p => p.Y) - v0) / Cell));
            var own = ring.ConvertAll(p => new SitePoint(p.X - u0, p.Y - v0));
            var cut = area.Holes.Concat(towers.Select(t => t.Outer)).Select(h => h.Select(p => frame.In(p) is var q ? new SitePoint(q.X - u0, q.Y - v0) : default).ToList()).ToList();
            var free = new bool[_nu, _nv];
            Fill(free, own, true);
            Border(free, own, Edge);
            foreach (var h in cut) { Fill(free, h, false); Border(free, h, 0.4); }
            _sum = new int[_nu + 1, _nv + 1];
            for (int i = 0; i < _nu; i++)
                for (int j = 0; j < _nv; j++) _sum[i + 1, j + 1] = _sum[i, j + 1] + _sum[i + 1, j] - _sum[i, j] + (free[i, j] ? 1 : 0);
        }

        private void Fill(bool[,] free, List<SitePoint> ring, bool to)
        {
            var cross = new List<double>();
            for (int j = 0; j < _nv; j++)
            {
                double y = (j + 0.5) * Cell;
                cross.Clear();
                for (int i = 0; i < ring.Count; i++)
                {
                    var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
                    if (a.Y > y != b.Y > y) cross.Add(a.X + (b.X - a.X) * (y - a.Y) / (b.Y - a.Y));
                }
                cross.Sort();
                for (int k = 0; k + 1 < cross.Count; k += 2)
                    for (int i = Math.Max(0, (int)Math.Ceiling(cross[k] / Cell - 0.5)); i < _nu && (i + 0.5) * Cell < cross[k + 1]; i++) free[i, j] = to;
            }
        }

        private void Border(bool[,] free, List<SitePoint> ring, double near)
        {
            for (int e = 0; e < ring.Count; e++)
            {
                var (a, b) = (ring[e], ring[(e + 1) % ring.Count]);
                int I(double x) => (int)Math.Floor(x / Cell);
                for (int i = Math.Max(0, I(Math.Min(a.X, b.X) - near)); i <= Math.Min(_nu - 1, I(Math.Max(a.X, b.X) + near)); i++)
                    for (int j = Math.Max(0, I(Math.Min(a.Y, b.Y) - near)); j <= Math.Min(_nv - 1, I(Math.Max(a.Y, b.Y) + near)); j++)
                        if (free[i, j] && new SitePoint((i + 0.5) * Cell, (j + 0.5) * Cell) is var p && SiteGeometry.Project(p, a, b).At.DistanceTo(p) < near) free[i, j] = false;
            }
        }

        /// <summary>Whether a rectangle lies in it whole.</summary>
        public bool Free(double u0, double v0, double u1, double v1)
        {
            var (a, b, c, d) = ((int)Math.Floor(u0 / Cell + 1e-6), (int)Math.Floor(v0 / Cell + 1e-6), (int)Math.Ceiling(u1 / Cell - 1e-6), (int)Math.Ceiling(v1 / Cell - 1e-6));
            if (a < 0 || b < 0 || c > _nu || d > _nv || c <= a || d <= b) return false;
            return _sum[c, d] - _sum[a, d] - _sum[c, b] + _sum[a, b] == (c - a) * (d - b);
        }

        /// <summary>The layouts with the most bays, one for each place of the rows across it, the best first.</summary>
        public List<(SiteParkHouse House, List<Slot> Floor)> Best()
        {
            const double Step = 3;
            var all = new List<(double V, double U, double RampV, List<Slot> Floor)>();
            for (double from = 0; from < Module && from < _nv * Cell; from++)
            {
                (double, double, double, List<Slot> Floor)? own = null;
                for (double m = from; m + Deep + SiteParkHouse.Aisle + SiteParkHouse.RampWide <= _nv * Cell; m += Module)
                {
                    double aisle = m + Deep, ramp = aisle + SiteParkHouse.Aisle;
                    for (double u = SiteParkHouse.Across; u + SiteParkHouse.RampLong + SiteParkHouse.Across <= _nu * Cell; u += Step)
                    {
                        if (!Free(u - SiteParkHouse.Across, aisle, u + SiteParkHouse.RampLong + SiteParkHouse.Across, ramp + SiteParkHouse.RampWide)) continue;
                        var floor = Floor(from, u, aisle, ramp);
                        if (own == null || floor.Count > own.Value.Floor.Count) own = (from, u, ramp, floor);
                    }
                }
                if (own is { } o) all.Add(o);
            }
            return all.OrderByDescending(a => a.Floor.Count).ThenBy(a => a.V).Take(4)
                .Select(a => (new SiteParkHouse { Origin = _origin, Axis = _axis, RampU = a.U, RampV = a.RampV }, a.Floor)).ToList();
        }

        /// <summary>The bays whose aisle one comes to from the ramp.</summary>
        private List<Slot> Floor(double from, double u, double aisle, double ramp)
        {
            // the aisles across, before the ramp's foot and past its head, as far as they go on
            var across = new List<(double U0, double U1, double V0, double V1)>();
            foreach (double at in new[] { u - SiteParkHouse.Across, u + SiteParkHouse.RampLong })
            {
                var (low, high) = (aisle, ramp + SiteParkHouse.RampWide);
                while (Free(at, low - 1, at + SiteParkHouse.Across, low)) low--;
                while (Free(at, high, at + SiteParkHouse.Across, high + 1)) high++;
                across.Add((at, at + SiteParkHouse.Across, low, high));
            }
            var floor = new List<Slot>();
            for (double m = from - Module; m < _nv * Cell; m += Module)
            {
                var (lane, top) = (m + Deep, m + Deep + SiteParkHouse.Aisle);
                double done = double.NegativeInfinity;
                foreach (var c in across.Where(c => c.V0 <= lane + 0.01 && c.V1 >= top - 0.01))
                {
                    if (c.U0 < done) continue;
                    var (a, b) = (c.U0, c.U1);
                    while (Free(a - 1, lane, a, top)) a--;
                    while (Free(b, lane, b + 1, top)) b++;
                    done = b;
                    foreach (var (row, up) in new[] { (m, true), (top, false) })
                        for (double s = a; s + Bay <= b + 0.01; s += Bay)
                        {
                            double end = s + Bay;
                            if (!Free(s, row, end, row + Deep)) continue;
                            if (across.Any(x => x.U0 < end && x.U1 > s && x.V0 < row + Deep && x.V1 > row)) continue;
                            if (end > u && s < u + SiteParkHouse.RampLong && row + Deep > ramp && row < ramp + SiteParkHouse.RampWide) continue;
                            floor.Add(new(s, row, up));
                        }
                }
            }
            return floor;
        }
    }

    /// <summary>The shortest straight way from a street to an aisle, square to the house or along it; the bays it goes over are kept free on the ground floor.</summary>
    private static bool Enter(SiteParkHouse h, List<Slot> floor, SiteArea area, List<AccessRoad> streets, Func<SitePoint, double> ground, List<Solid> standing, Func<SitePoint, bool>? built)
    {
        var lines = streets.ConvertAll(r => (r.Width, Line: r.Line.Select(h.In).ToList()));
        double level = Middle(area, ground);
        double least = double.MaxValue;
        // from the middle of the aisle along the ramp, and of the two across at its ends
        double lane = h.RampV - SiteParkHouse.Aisle / 2;
        var from = new List<(SitePoint At, SitePoint Way)>();
        foreach (var x in new[] { -1, 1 })
        {
            from.Add((new(h.RampU + SiteParkHouse.RampLong / 2, lane), new(x, 0)));
            foreach (double u in new[] { h.RampU - SiteParkHouse.Across / 2, h.RampU + SiteParkHouse.RampLong + SiteParkHouse.Across / 2 }) from.Add((new(u, lane), new(0, x)));
            for (double u = h.RampU - SiteParkHouse.Across / 2; u <= h.RampU + SiteParkHouse.RampLong + SiteParkHouse.Across / 2; u += Bay) if (x < 0) from.Add((new(u, lane), new(0, -1)));
        }
        foreach (var s in floor.Where(s => s.Up)) if (((int)(s.U / Bay)) % 2 == 0) from.Add((new(s.U + Bay / 2, s.V + Deep + SiteParkHouse.Aisle / 2), new(0, -1)));
        foreach (var s in floor.Where(s => !s.Up)) if (((int)(s.U / Bay)) % 2 == 0) from.Add((new(s.U + Bay / 2, s.V - SiteParkHouse.Aisle / 2), new(0, 1)));
        // (and along each row's aisle, out at its ends)
        foreach (var row in floor.Where(s => s.Up).GroupBy(s => s.V))
            foreach (var (s, x) in new[] { (row.MinBy(s => s.U), -1), (row.MaxBy(s => s.U), 1) }) from.Add((new(s.U + Bay / 2, s.V + Deep + SiteParkHouse.Aisle / 2), new(x, 0)));

        var ring = area.Outer.ConvertAll(h.In);
        var towers = standing.ConvertAll(s => s.Plan.Outer.ConvertAll(h.In));
        foreach (var (at, way) in from.Distinct())
        {
            // out of the house: the wall it goes through last, then the first street past it
            double wall = 0;
            for (int i = 0; i < ring.Count; i++) if (SiteGeometry.Intersect(at, at + way * 400, ring[i], ring[(i + 1) % ring.Count]) is { } hit) wall = Math.Max(wall, hit.T * 400);
            if (wall <= 0) continue;
            var side = new SitePoint(-way.Y, way.X);
            var (street, half) = (double.MaxValue, 0.0);
            foreach (var (width, line) in lines)
                for (int i = 1; i < line.Count; i++)
                    if (SiteGeometry.Intersect(at + way * wall, at + way * (wall + Reach + 6), line[i - 1], line[i]) is { } hit && wall + hit.T * (Reach + 6) is var t && t < street)
                        // not one it would only run along
                        if (Math.Abs(SiteGeometry.Cross(way, (line[i] - line[i - 1]) * (1 / Math.Max(1e-6, line[i].DistanceTo(line[i - 1]))))) > 0.5) (street, half) = (t, width / 2);
            if (street - half > wall + Reach || street == double.MaxValue) continue;
            // nothing stands in it, and inside it meets no ramp
            bool blocked = false;
            for (double t = 0; t < street - half && !blocked; t += 1)
                foreach (double b in new[] { -Drive / 2, 0, Drive / 2 })
                {
                    var p = at + way * t + side * b;
                    blocked |= towers.Any(w => SiteGeometry.InRing(w, p) || SiteGeometry.NearestOnRing(w, p).Distance < 0.3)
                        || p.X > h.RampU && p.X < h.RampU + SiteParkHouse.RampLong && p.Y > h.RampV && p.Y < h.RampV + SiteParkHouse.RampWide;
                }
            for (double t = wall + 1; built != null && t < street + 1 && !blocked; t += 1)
                foreach (double b in new[] { -Drive / 2, 0, Drive / 2 }) blocked |= at + way * t + side * b is var p && built(h.At(p.X, p.Y));
            if (blocked) continue;
            // (its corners at the wall are both the wall's: a way out along a slanting one is none)
            if (new[] { -Drive / 2, Drive / 2 }.Any(b => !SiteGeometry.InRing(ring, at + way * Math.Max(0, wall - 6) + side * b) || SiteGeometry.InRing(ring, at + way * (wall + 5) + side * b))) continue;
            var lost = floor.Where(s => Over(s, at, way, side, wall)).ToList();
            var (mouth, door) = (h.At((at + way * street).X, (at + way * street).Y), h.At((at + way * wall).X, (at + way * wall).Y));
            double up = ground(mouth), run = Math.Max(1, street - half - wall);
            if (double.IsNaN(up)) up = level;
            double off = Math.Max(0, Math.Abs(up - level) - run * Steepest);
            double cost = street - wall + lost.Count * 2 + off * 15;
            if (cost >= least) continue;
            least = cost;
            (h.Street, h.Door, h.Inside, h.StreetUp) = (mouth, door, h.At(at.X, at.Y), Math.Round(up, 2));
            h.Base = Math.Round(Math.Clamp(level, up - run * Steepest, up + run * Steepest), 2);
            h.Kept = lost.ConvertAll(s => h.At(s.U + Bay / 2, s.V + Deep / 2));
        }
        return least < double.MaxValue;
    }

    private static bool Over(Slot s, SitePoint at, SitePoint way, SitePoint side, double wall)
    {
        var d = new SitePoint(s.U + Bay / 2, s.V + Deep / 2) - at;
        var (along, off) = (SiteGeometry.Dot(d, way), Math.Abs(SiteGeometry.Dot(d, side)));
        double half = Math.Abs(side.X) > 0.5 ? Bay / 2 : Deep / 2;
        return along > 0 && along < wall + 3 && off < half + Drive / 2 - 0.05;
    }

    private static double Middle(SiteArea area, Func<SitePoint, double> ground)
    {
        var up = LandsideRules.Every([.. area.Outer, area.Outer[0]], 5).Append(SiteGeometry.Centroid(area.Outer)).Select(ground).Where(double.IsFinite).Order().ToList();
        return up.Count == 0 ? 0 : up[up.Count / 2];
    }

    /// <summary>Two bays side by side give way to the stairs: beside a tower the survey has, else on the side people walk to, by the wall.</summary>
    private static void Stairs(SiteParkHouse h, List<Slot> floor, SiteArea area, List<Solid> towers, SitePoint near)
    {
        double Cost(Slot s)
        {
            var at = h.At(s.U + Bay, s.V + Deep / 2);
            return SiteGeometry.NearestOnRing(area.Outer, at).Distance * 2
                + (towers.Count > 0 ? towers.Min(t => SiteGeometry.NearestOnRing(t.Plan.Outer, at).Distance) : 0) * 3 + at.DistanceTo(near) * 0.5;
        }
        var pairs = floor.Where(s => floor.Any(o => o.V == s.V && Math.Abs(o.U - s.U - Bay) < 0.01)).ToList();
        // (not in the way in)
        var clear = pairs.Where(s => !h.Kept.Any(k => h.In(k) is var q && Math.Abs(q.Y - s.V - Deep / 2) < 1 && q.X > s.U - Bay && q.X < s.U + 3 * Bay)).ToList();
        if (clear.Count == 0) return;
        var best = clear.OrderBy(Cost).ThenBy(s => s.U).ThenBy(s => s.V).First();
        (h.StairU, h.StairV, h.StairUp) = (best.U, best.V, best.Up);
        floor.RemoveAll(s => s.V == best.V && s.U > best.U - 0.01 && s.U < best.U + Bay + 0.01);
    }

    private static List<SiteParkRow> Rows(SiteParkHouse h, List<Slot> floor)
    {
        var rows = new List<SiteParkRow>();
        (double U, double V) next = (double.NaN, 0);
        foreach (var s in floor.OrderBy(s => s.V).ThenBy(s => s.U))
        {
            if (rows.Count > 0 && s.V == next.V && Math.Abs(s.U - next.U) < 0.01) rows[^1].Count++;
            // a car stands with its nose to the aisle
            else rows.Add(new() { From = h.At(s.U + Bay / 2, s.V + Deep / 2), Count = 1, Heading = h.Axis + (s.Up ? 1 : -1) * Math.PI / 2 });
            next = (s.U + Bay, s.V);
        }
        return rows;
    }

    /// <summary>Between two bays at their closed ends, every third, and along the ramp: never in an aisle.</summary>
    private static List<SitePoint> Columns(SiteParkHouse h, SiteArea area, Raster plan)
    {
        var at = new List<SitePoint>();
        void Put(double u, double v)
        {
            if (!plan.Free(u - 0.3, v - 0.3, u + 0.3, v + 0.3)) return;
            if (u > h.RampU - 0.5 && u < h.RampU + SiteParkHouse.RampLong + 0.5 && v > h.RampV - 0.3 && v < h.RampV + SiteParkHouse.RampWide + 0.3) return;
            if (u > h.StairU - 0.3 && u < h.StairU + SiteParkHouse.StairWide + 0.3 && v > h.StairV - 0.3 && v < h.StairV + SiteParkHouse.StairDeep + 0.3) return;
            var p = h.At(u, v);
            if (at.All(o => o.DistanceTo(p) > 3)) at.Add(p);
        }
        foreach (var row in h.Rows)
        {
            var from = h.In(row.From);
            double back = from.Y + (Math.Sin(row.Heading - h.Axis) > 0 ? -1 : 1) * (Deep / 2 - 0.35);
            for (int i = 0; i <= row.Count; i += 3) Put(from.X + (i - 0.5) * Bay, back);
        }
        // none in the way in
        var (a, b) = (h.Inside, h.Door);
        at.RemoveAll(p => SiteGeometry.Project(p, a, b).At.DistanceTo(p) < Drive / 2 + 0.4);
        return at;
    }
}
