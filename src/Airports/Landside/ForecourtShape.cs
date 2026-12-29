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
/// A covered forecourt (<see cref="Forecourts"/>, #3192) as faces: the deck of the upper streets on its columns with a parapet where one
/// could fall, the roof of the survey's solid on posts, and the houses that stand in it. On the airport's plane: x east, y up, z south.
/// Every face goes round clockwise seen from its front, as a building's do.
/// </summary>
public sealed class ForecourtShape
{
    /// <summary>The deck's surface over its streets' own line (under their ribbons, which lie at <see cref="LaneDecks.Lift"/>), and its slab.</summary>
    public const float Over = 0.08f, Slab = 0.45f;
    public const float RoofSlab = 0.35f, Parapet = 1.05f, ParapetWide = 0.2f;
    private const float Cell = 6, Bay = 7.5f, Post = 0.35f, Column = 0.6f, Foot = 0.8f, Door = 2.5f, Free = 0.6f;
    /// <summary>Lower streets tell the lower level's height this far off, m; less than this between the two levels is an abutment.</summary>
    private const double Beside = 30, Room = 2.5;

    /// <summary>Roof, deck, posts, columns and parapets, three corners a face.</summary>
    public List<Vector3> Faces { get; } = new();
    /// <summary>Each house that stands in it, closed.</summary>
    public List<List<Vector3>> Houses { get; } = new();
    /// <summary>What the deck covers.</summary>
    public IReadOnlyList<Region> Deck { get; }
    /// <summary>The car parks' bays and lines, x east and y north, at their level's surface.</summary>
    public List<(ParkingPlanner.Lot Lot, bool Upper)> Lots { get; } = new();
    /// <summary>The parapets: where the middle of each piece is, and the way out over it.</summary>
    public List<(Vector2 At, Vector2 Out)> Parapets { get; } = new();
    /// <summary>Why a car park has no bays.</summary>
    public List<string> Unmarked { get; } = new();
    public int Posts { get; private set; }
    public int Columns { get; private set; }

    private readonly SiteForecourt _court;
    /// <summary>What stands on a level, by its middle.</summary>
    private readonly List<(Vector2 At, bool Upper)> _standing = new();
    private readonly Forecourts.Level _high, _low;

    /// <param name="terminals">The outlines of the terminals, which the deck ends at.</param>
    public ForecourtShape(SiteForecourt court, IReadOnlyList<SiteArea> terminals)
    {
        _court = court;
        (_high, _low) = (new(court.Upper), new(court.Lower));
        var walls = terminals.Where(t => t.Outer.Count >= 3).Select(t => new Region(Plan(t.Outer))).ToList();
        var houses = court.Houses.Select(h => new Region(Plan(h.Area.Outer))).ToList();
        var deck = _high.Empty ? [] : court.Decks.Select(d => new Region(Plan(d.Outer), d.Holes.Select(h => (IReadOnlyList<Vector2>)Plan(h)))).ToList();
        // a street along the deck's edge lies on it whole
        var strips = new List<Region>();
        if (deck.Count > 0)
            foreach (var s in court.Upper)
                foreach (var strip in Strips(s, p => deck.Any(d => d.Contains(p))))
                {
                    var left = new List<Region> { strip };
                    foreach (var d in deck.Concat(strips.ToList())) left = Without(left, d, keep: false);
                    strips.AddRange(left.Where(r => r.Area > 1));
                }
        deck.AddRange(strips);
        foreach (var cut in walls.Concat(houses)) deck = Without(deck, cut);
        Deck = [.. deck.Where(d => d.Area > 1)];

        foreach (var p in court.Parks)
        {
            var lot = ParkingPlanner.Plan([.. p.Area.Outer.Select(q => (q.X, q.Y))], [], new ParkGround(this, p.Upper, walls, houses),
                options: new() { MinBays = 2 }); // (the streets through it leave few)
            if (lot.Rejected == null) Lots.Add((lot, p.Upper));
            else Unmarked.Add(lot.Rejected);
        }
        var along = Along();
        LayDeck(walls, houses);
        LayRoof(houses);
        var roof = court.Roof.Select(p => Flat(p.At)).ToList();
        Stand(along, roof, p => RoofAt(p) is var up && !float.IsNaN(up) && !houses.Any(h => h.Contains(p)) ? up - RoofSlab : float.NaN, walls);
        foreach (var c in court.Canopies)
        {
            var parts = new List<Region> { new(Plan(c.Area.Outer), c.Area.Holes.Select(h => (IReadOnlyList<Vector2>)Plan(h))) };
            foreach (var w in walls) parts = Without(parts, w);
            foreach (var part in parts)
            {
                Sheet(part, _ => (float)c.Up, RoofSlab);
                Stand(along, [part.Min, part.Max], p => part.Contains(p) && part.EdgeDistance(p) > Post ? (float)c.Up - RoofSlab : float.NaN, walls);
            }
        }
        foreach (var (h, region) in court.Houses.Zip(houses)) if (double.IsFinite(h.Up)) Houses.Add(House(region, (float)court.Base, (float)h.Up));
        // columns and posts keep out of the aisles; the bays they stand in go (one on the line between two leaves both a car's width)
        foreach (var (lot, upper) in Lots) lot.Bays.RemoveAll(b => _standing.Any(c => c.Upper == upper && InBay(b, c.At, Column / 2, 0)));
    }

    private static bool InBay(ParkingPlanner.Bay b, Vector2 at, float ends, float sides)
    {
        var bay = new ParkingBay(0, 0, 0, 0, b.Kind, b.Flags);
        var (d, way) = (new SitePoint(at.X, -at.Y) - b.OnSite, new SitePoint(Math.Cos(b.HeadingRad), Math.Sin(b.HeadingRad)));
        return Math.Abs(SiteGeometry.Dot(d, way)) < bay.Depth / 2 + ends && Math.Abs(SiteGeometry.Cross(way, d)) < bay.Width / 2 + sides;
    }

    /// <summary>Whether somebody drives here between the bays.</summary>
    private bool Aisle(Vector2 at, bool upper) => Lots.Any(l => l.Upper == upper && l.Lot.Areas.Any(a => a.Kind == ParkingPlanner.AreaKind.Pad && ParkingPlanner.Inside(a.Ring, at.X, -at.Y)) && !l.Lot.Bays.Any(b => InBay(b, at, -0.2f, 0.05f)));

    /// <summary>What the bays are laid on: a level of the forecourt, clear of its streets and of what stands there.</summary>
    private sealed class ParkGround(ForecourtShape shape, bool upper, List<Region> walls, List<Region> houses) : IParkingGround
    {
        public double Ground(double e, double n)
        {
            var p = new SitePoint(e, n);
            return upper ? shape._high.At(p) + Over : shape._low.Empty || shape._low.Far(p) > Beside ? double.NaN : shape._low.At(p);
        }

        public bool Occupied(double e, double n)
        {
            var (p, q) = (new SitePoint(e, n), new Vector2((float)e, (float)-n));
            return upper && !shape.Deck.Any(d => d.Contains(q) && d.EdgeDistance(q) > ParapetWide + 0.1f) || walls.Any(w => w.Contains(q)) || houses.Any(h => h.Contains(q))
                || (upper ? shape._court.Upper : shape._court.Lower).Any(s => s.Near(p).Far < s.Half + 0.3);
        }
    }

    /// <summary>The stretches of a street whose middle is on the deck, as wide as the street and its kerb.</summary>
    private static IEnumerable<Region> Strips(SiteLane s, Func<Vector2, bool> on)
    {
        var run = new List<Vector2>();
        foreach (var p in Forecourts.Points(s.Line, s.Up).Select(q => Flat(q.At)).Append(new Vector2(float.NaN, 0)))
        {
            if (!float.IsNaN(p.X) && on(p)) { if (run.Count == 0 || run[^1].DistanceTo(p) > 0.5f) run.Add(p); continue; }
            if (run.Count > 1)
            {
                var (left, right) = (new List<Vector2>(), new List<Vector2>());
                for (int i = 0; i < run.Count; i++)
                {
                    var d = (run[Math.Min(i + 1, run.Count - 1)] - run[Math.Max(i - 1, 0)]).Normalized();
                    var side = new Vector2(-d.Y, d.X) * ((float)s.Half + ParapetWide + 0.1f);
                    left.Add(run[i] + side);
                    right.Add(run[i] - side);
                }
                right.Reverse();
                yield return new Region([.. left, .. right]);
            }
            run.Clear();
        }
    }

    private static Vector2 Flat(SitePoint p) => new((float)p.X, (float)-p.Y);
    private static SitePoint Site(Vector2 p) => new(p.X, -p.Y);
    private static List<Vector2> Plan(IEnumerable<SitePoint> ring) => [.. ring.Select(Flat)];

    /// <summary>Whether a point is on the deck, or this near it.</summary>
    public bool OnDeck(SitePoint p, float near = 0)
    {
        var q = Flat(p);
        return Deck.Any(d => d.Contains(q) || near > 0 && q.X > d.Min.X - near && q.Y > d.Min.Y - near && q.X < d.Max.X + near && q.Y < d.Max.Y + near && d.EdgeDistance(q) < near);
    }

    /// <summary>How far past the deck's edge a point lies, 0 on it; null further than <paramref name="most"/>.</summary>
    public double? Past(SitePoint p, float most)
    {
        if (OnDeck(p)) return 0;
        return OnDeck(p, most) ? Deck.Min(d => d.EdgeDistance(Flat(p))) : null;
    }

    /// <summary>The line the upper streets lie on at a point; the deck's surface is <see cref="Over"/> higher.</summary>
    public double High(SitePoint p) => _high.At(p);

    /// <summary>The lower level's ground at a point under the deck; NaN where no lower street is near, or the deck lies on the ground.</summary>
    public double Low(SitePoint p)
    {
        if (_low.Empty || _low.Far(p) > Beside) return double.NaN;
        double low = _low.At(p);
        return !_high.Empty && _high.At(p) - low < Room ? double.NaN : low;
    }

    /// <summary>A grid's height at a point without what is thinner than a disc of this radius: the highest of the discs over the point, each as low as its lowest.</summary>
    /// <param name="n">The radius in cells; the point lies two of them inside the grid.</param>
    public static float Opened(float[] heights, int side, int n, int k)
    {
        float best = float.NegativeInfinity;
        for (int j = -n; j <= n; j++)
            for (int i = -n; i <= n; i++)
            {
                if (i * i + j * j > n * n) continue;
                float least = float.PositiveInfinity;
                for (int b = -n; b <= n; b++)
                    for (int a = -n; a <= n; a++)
                        if (a * a + b * b <= n * n && heights[k + (j + b) * side + i + a] is var h && h < least) least = h;
                best = Math.Max(best, least);
            }
        return Math.Min(best, heights[k]);
    }

    // ---- the parts -------------------------------------------------------------------------------

    private float Top(Vector2 p) => (float)_high.At(Site(p)) + Over;

    private void LayDeck(List<Region> walls, List<Region> houses)
    {
        foreach (var d in Deck)
        {
            Sheet(d, Top, Slab);
            foreach (var (a, b) in d.Edges()) Rail(a, b, walls, houses);
            // its columns, where nothing drives below
            for (var (i, all) = (0, Grid(Along(), [d.Min, d.Max])); i < all.Count; i++)
            {
                if (Clear(all[i], Column / 2, q => d.Contains(q) && d.EdgeDistance(q) > Column && !double.IsNaN(Low(Site(q))) && !walls.Any(w => w.EdgeDistance(q) < Door) && !Aisle(q, false), _court.Lower) is not { } at) continue;
                Pillar(at, Column, (float)Low(Site(at)) - Foot, Top(at) - Slab);
                _standing.Add((at, false));
                Columns++;
            }
        }
    }

    /// <summary>A parapet is tried this finely, so that it ends right at a street's side, and built in pieces of so many.</summary>
    private const float Tried = 0.3f;
    private const int Piece = 5;

    /// <summary>A parapet inside an edge of the deck: not before a terminal or a house, nor where a street comes onto it.</summary>
    private void Rail(Vector2 a, Vector2 b, List<Region> walls, List<Region> houses)
    {
        float len = a.DistanceTo(b);
        if (len < 0.05f) return;
        var (dir, n) = ((b - a) / len, Math.Max(1, (int)MathF.Ceiling(len / Tried)));
        // the deck is on the left of its edges, seen with z up the page: its own side is the turned way
        var into = new Vector2(-dir.Y, dir.X) * ParapetWide;
        int from = -1;
        for (int i = 0; i <= n; i++)
        {
            var mid = a + dir * (len * (i + 0.5f) / n);
            bool stands = i < n && !walls.Any(w => w.EdgeDistance(mid) < Door || w.Contains(mid)) && !houses.Any(h => h.EdgeDistance(mid) < 0.5f)
                && !Deck.Any(o => o.Contains(mid - into * 2)) && !InStreet(mid) && !Crossed(mid, dir);
            if (stands && from < 0) from = i;
            if (stands || from < 0) continue;
            for (int k = from; k < i; k += Piece)
            {
                int to = Math.Min(k + Piece, i);
                var (p, q) = (a + dir * (len * k / n), a + dir * (len * to / n));
                Parapets.Add(((p + q) / 2, -into / ParapetWide));
                Wall([p, q, q + into, p + into], c => Top(c) - 0.02f, c => Top(c) + Parapet, k == from, to == i);
            }
            from = -1;
        }
    }

    /// <summary>Whether a parapet here would stand in a street of the deck's own height: one that leaves it slowly, or goes on beside it on the ground.</summary>
    private bool InStreet(Vector2 at)
    {
        var p = Site(at);
        double high = _high.At(p);
        return _court.Upper.Concat(_court.Lower).Any(s => s.Near(p) is var (far, up, _) && far < s.Half + 0.15 && Math.Abs(up - high) < 1.5);
    }

    /// <summary>Whether a street leaves the deck here: it goes over the edge, not along it.</summary>
    private bool Crossed(Vector2 at, Vector2 dir)
    {
        foreach (var u in _court.Upper)
            for (int i = 1; i < u.Line.Count; i++)
            {
                var (a, b) = (Flat(u.Line[i - 1]), Flat(u.Line[i]));
                float len = a.DistanceTo(b);
                if (len < 0.01f) continue;
                var way = (b - a) / len;
                float sin = way.Cross(dir);
                if (MathF.Abs(sin) < 0.3f) continue;
                // where the two lines meet: along the street from its first point, along the edge from here
                float t = (at - a).Cross(dir) / sin, e = (at - a).Cross(way) / sin;
                if (t > -2 && t < len + 2 && MathF.Abs(e) < ((float)u.Half + 0.1f) / MathF.Abs(sin) + 0.75f) return true;
            }
        return false;
    }

    /// <summary>The solid's own faces from above, with an underside and an edge all round.</summary>
    private void LayRoof(List<Region> houses)
    {
        var edges = new Dictionary<((int, int), (int, int)), (Vector3 A, Vector3 B, Vector3 In, int Times)>();
        static (int, int) Key(Vector3 p) => ((int)MathF.Round(p.X * 20), (int)MathF.Round(p.Z * 20));
        var down = new Vector3(0, -RoofSlab, 0);
        for (int i = 0; i + 2 < _court.Roof.Count; i += 3)
        {
            var p = Enumerable.Range(i, 3).Select(k => new Vector3((float)_court.Roof[k].At.X, (float)_court.Roof[k].Up, (float)-_court.Roof[k].At.Y)).ToArray();
            var mid = (p[0] + p[1] + p[2]) / 3;
            if (houses.Any(h => h.Contains(new(mid.X, mid.Z)))) continue;
            Face(Faces, p[0], p[1], p[2], Vector3.Up);
            Face(Faces, p[0] + down, p[1] + down, p[2] + down, Vector3.Down);
            for (int k = 0; k < 3; k++)
            {
                var (a, b, ka, kb) = (p[k], p[(k + 1) % 3], Key(p[k]), Key(p[(k + 1) % 3]));
                var key = ka.CompareTo(kb) < 0 ? (ka, kb) : (kb, ka);
                edges[key] = edges.TryGetValue(key, out var e) ? e with { Times = e.Times + 1 } : (a, b, mid, 1);
            }
        }
        foreach (var (a, b, mid, times) in edges.Values)
        {
            if (times != 1 || a.DistanceTo(b) < 0.01f) continue;
            var side = new Vector3(b.Z - a.Z, 0, a.X - b.X);
            if (side.Dot(a - mid) < 0) side = -side;
            Quad(Faces, a, b, b + down, a + down, side);
        }
    }

    private float RoofAt(Vector2 p)
    {
        float best = float.NaN;
        for (int i = 0; i + 2 < _court.Roof.Count; i += 3)
        {
            var (a, b, c) = (Flat(_court.Roof[i].At), Flat(_court.Roof[i + 1].At), Flat(_court.Roof[i + 2].At));
            float area = (b - a).Cross(c - a);
            if (MathF.Abs(area) < 1e-3f) continue;
            float u = (b - p).Cross(c - p) / area, v = (c - p).Cross(a - p) / area, w = 1 - u - v;
            if (u < 0 || v < 0 || w < 0) continue;
            float up = (float)(_court.Roof[i].Up * u + _court.Roof[i + 1].Up * v + _court.Roof[i + 2].Up * w);
            if (float.IsNaN(best) || up > best) best = up;
        }
        return best;
    }

    /// <summary>Posts under a roof, on the deck where there is one, else on the ground.</summary>
    /// <param name="under">The roof's underside at a point, NaN outside it.</param>
    private void Stand(Vector2 along, IReadOnlyList<Vector2> over, Func<Vector2, float> under, List<Region> walls)
    {
        if (over.Count == 0) return;
        bool Under(Vector2 q) => new[] { q, q + new Vector2(Post, Post), q - new Vector2(Post, Post), q + new Vector2(Post, -Post), q + new Vector2(-Post, Post) }.All(c => !float.IsNaN(under(c)))
            && !walls.Any(w => w.Contains(q) || w.EdgeDistance(q) < Door);
        foreach (var g in Grid(along, over))
        {
            if (!Under(g) && !Under(g + along * 2) && !Under(g - along * 2)) continue;
            bool deck = Deck.Any(d => d.Contains(g));
            if (Clear(g, Post / 2, q => Under(q) && Deck.Any(d => d.Contains(q)) == deck && !Aisle(q, deck), deck ? _court.Upper : _court.Lower) is not { } at) continue;
            float foot = deck ? Top(at) - 0.02f : (_low.Empty || _low.Far(Site(at)) > Beside ? (float)_court.Base : (float)_low.At(Site(at))) - Foot;
            if (under(at) - foot < 2) continue;
            Pillar(at, Post, foot, under(at));
            _standing.Add((at, deck));
            Posts++;
        }
    }

    // ---- where things stand ----------------------------------------------------------------------

    /// <summary>The way the solid's longest edge runs, the deck's where there is none.</summary>
    private Vector2 Along()
    {
        var (best, far) = (new Vector2(1, 0), 0f);
        if (_court.Roof.Count == 0)
            foreach (var (a, b) in Deck.SelectMany(d => d.Edges())) if (a.DistanceSquaredTo(b) > far) (best, far) = (b - a, a.DistanceSquaredTo(b));
        for (int i = 0; i < _court.Roof.Count; i++)
        {
            var d = Flat(_court.Roof[i - i % 3 + (i + 1) % 3].At) - Flat(_court.Roof[i].At);
            if (d.LengthSquared() > far) (best, far) = (d, d.LengthSquared());
        }
        return best.Normalized();
    }

    private static List<Vector2> Grid(Vector2 along, IReadOnlyList<Vector2> over)
    {
        var (lo, hi) = (new Vector2(over.Min(p => p.X), over.Min(p => p.Y)), new Vector2(over.Max(p => p.X), over.Max(p => p.Y)));
        var (mid, across, n) = ((lo + hi) / 2, new Vector2(-along.Y, along.X), (int)MathF.Ceiling(lo.DistanceTo(hi) / 2 / Bay));
        var at = new List<Vector2>();
        for (int j = -n; j <= n; j++)
            for (int i = -n; i <= n; i++)
                if (mid + along * (i * Bay) + across * (j * Bay) is var p && p.X > lo.X && p.X < hi.X && p.Y > lo.Y && p.Y < hi.Y) at.Add(p);
        return at;
    }

    /// <summary>The place itself, or the nearest beside it, that is allowed and in no street; null where there is none.</summary>
    private static Vector2? Clear(Vector2 at, float half, Func<Vector2, bool> may, List<SiteLane> streets)
    {
        for (int ring = 0; ring <= 3; ring++)
            for (int k = 0; k < (ring == 0 ? 1 : 8); k++)
            {
                var (x, y) = k switch { 0 => (1, 0), 1 => (-1, 0), 2 => (0, 1), 3 => (0, -1), 4 => (1, 1), 5 => (-1, -1), 6 => (1, -1), _ => (-1, 1) };
                var p = at + new Vector2(x, y) * ring;
                if (may(p) && streets.All(s => s.Near(Site(p)).Far > s.Half + half * 1.5f + Free)) return p;
            }
        return null;
    }

    /// <param name="keep">What cannot be cut stays whole; else it goes.</param>
    internal static List<Region> Without(List<Region> of, Region cut, bool keep = true)
    {
        var left = new List<Region>();
        foreach (var r in of)
        {
            List<Region>? parts = null;
            // (two that share an edge or a corner: the cut a few millimetres off)
            for (int i = 0; parts == null && i < 6; i++) { var by = new Vector2(0.0031f * i, 0.0047f * i * (i % 2 == 0 ? 1 : -1)); parts = r.Minus(i == 0 ? cut : cut.Map(p => p + by)); }
            left.AddRange(parts ?? (keep ? [r] : []));
        }
        return left;
    }

    // ---- faces -----------------------------------------------------------------------------------

    /// <summary>A slab under a surface, its underside and its edges.</summary>
    private void Sheet(Region r, Func<Vector2, float> top, float thick)
    {
        Vector3 At(Vector2 p, float by) => new(p.X, top(p) - by, p.Y);
        for (float z = r.Min.Y; z < r.Max.Y; z += Cell)
            for (float x = r.Min.X; x < r.Max.X; x += Cell)
                foreach (var part in r.ClipRect(new Rect(x, z, x + Cell, z + Cell)))
                {
                    var t = part.Triangles();
                    for (int i = 0; i + 2 < t.Count; i += 3)
                    {
                        Face(Faces, At(t[i], 0), At(t[i + 1], 0), At(t[i + 2], 0), Vector3.Up);
                        Face(Faces, At(t[i], thick), At(t[i + 1], thick), At(t[i + 2], thick), Vector3.Down);
                    }
                }
        foreach (var (a, b) in r.Edges())
        {
            int n = Math.Max(1, (int)MathF.Ceiling(a.DistanceTo(b) / Cell));
            for (int k = 0; k < n; k++)
            {
                var (p, q) = (a.Lerp(b, (float)k / n), a.Lerp(b, (float)(k + 1) / n));
                Quad(Faces, At(p, 0), At(q, 0), At(q, thick), At(p, thick), new Vector3(b.Y - a.Y, 0, a.X - b.X));
            }
        }
    }

    private static List<Vector3> House(Region r, float bottom, float top)
    {
        var faces = new List<Vector3>();
        var t = r.Triangles();
        for (int i = 0; i + 2 < t.Count; i += 3)
        {
            Face(faces, new(t[i].X, top, t[i].Y), new(t[i + 1].X, top, t[i + 1].Y), new(t[i + 2].X, top, t[i + 2].Y), Vector3.Up);
            Face(faces, new(t[i].X, bottom, t[i].Y), new(t[i + 1].X, bottom, t[i + 1].Y), new(t[i + 2].X, bottom, t[i + 2].Y), Vector3.Down);
        }
        foreach (var (a, b) in r.Edges())
            Quad(faces, new(a.X, bottom, a.Y), new(b.X, bottom, b.Y), new(b.X, top, b.Y), new(a.X, top, a.Y), new Vector3(b.Y - a.Y, 0, a.X - b.X));
        return faces;
    }

    private void Pillar(Vector2 at, float wide, float bottom, float top)
    {
        float h = wide / 2;
        Wall([at + new Vector2(-h, -h), at + new Vector2(h, -h), at + new Vector2(h, h), at + new Vector2(-h, h)], _ => bottom, _ => top, true, true, lid: false);
    }

    /// <summary>A block on a quad of the plan; its short ends only where nothing goes on.</summary>
    private void Wall(Vector2[] q, Func<Vector2, float> bottom, Func<Vector2, float> top, bool first, bool last, bool lid = true)
    {
        var mid = (q[0] + q[1] + q[2] + q[3]) / 4;
        Vector3 Low(int i) => new(q[i].X, bottom(q[i]), q[i].Y);
        Vector3 High(int i) => new(q[i].X, top(q[i]), q[i].Y);
        if (lid) Quad(Faces, High(0), High(1), High(2), High(3), Vector3.Up);
        for (int i = 0; i < 4; i++)
        {
            if (i == 1 && !last || i == 3 && !first) continue;
            int j = (i + 1) % 4;
            var off = (q[i] + q[j]) / 2 - mid;
            Quad(Faces, Low(i), Low(j), High(j), High(i), new Vector3(off.X, 0, off.Y));
        }
    }

    internal static void Quad(List<Vector3> into, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 front)
    {
        Face(into, a, b, c, front);
        Face(into, a, c, d, front);
    }

    internal static void Face(List<Vector3> into, Vector3 a, Vector3 b, Vector3 c, Vector3 front)
    {
        var n = (b - a).Cross(c - a);
        if (n.LengthSquared() < 1e-9f) return;
        if (n.Dot(front) > 0) (b, c) = (c, b);
        into.Add(a);
        into.Add(b);
        into.Add(c);
    }
}
