using System;
using System.Collections.Generic;
using System.Linq;

namespace UnitSport.Terrain.Format.Airports;

/// <summary>
/// Two streets on top of each other before a terminal (#3192). A survey seen from above has the upper street's roof, its deck and what is
/// below as one closed solid, in which both streets run through walls. It is a covered forecourt where the map says it is a roof, or where
/// streets of an upper layer run through it over others: the solid goes, and a deck, a roof on posts and an open lower level are built.
/// </summary>
public static class Forecourts
{
    /// <summary>How near a terminal such a solid stands, and how far the map is read for it, metres.</summary>
    public const double Near = 60, Mapped = 120;
    /// <summary>The free height a lower street has under an upper one's surface at least, and the most a roof stands over the upper street: a storey, not a building.</summary>
    public const double Under = 3.5, Storey = 7.5, Head = 2.2;
    /// <summary>The share of a solid a mapped roof covers, the share of it one storey over the upper street, and the share of a mapped house that makes it one.</summary>
    public const double RoofShare = 0.6, StoreyShare = 0.8, HouseShare = 0.5;
    /// <summary>How far to its side a street's height counts, and how much upper street runs through a solid at least, metres.</summary>
    public const double Beside = 30, Through = 15;
    /// <summary>The highest solid a mapped roof is taken for.</summary>
    public const double Tallest = 18;
    private const double Step = 2;

    /// <param name="Faces">Its faces seen from above, three corners each, with their heights over the airport's plane.</param>
    /// <param name="House">The register or the survey knows it as a house of its own: a hotel, offices, a garage.</param>
    public sealed record Solid(uint Egid, SitePoint At, double Base, double Top, IReadOnlyList<(SitePoint P, double Up)> Faces, bool House);

    /// <param name="Layer">0 on the ground, 1 and more over it.</param>
    public sealed record Street(IReadOnlyList<SitePoint> Line, IReadOnlyList<double> Up, double Half, bool Upper);

    // ---- the map ---------------------------------------------------------------------------------

    /// <summary>The decks, roofs and houses mapped near the terminals.</summary>
    public static List<SiteCover> Covers(IReadOnlyList<AirportFeature> features, IReadOnlyList<SiteTerminal> terminals, IReadOnlyList<SiteKerb> kerbs)
    {
        var covers = new List<SiteCover>();
        // only a terminal with a street before it has a forecourt
        var with = terminals.Where(t => t.Outline.Outer.Count >= 3 && kerbs.Any(k => k.Terminal == t.Id)).ToList();
        foreach (var f in features.Where(f => f.IsArea).OrderBy(f => f.Source, StringComparer.Ordinal))
        {
            if (Kind(f) is not { } kind || terminals.Any(t => t.Source == f.Source)) continue;
            if (!with.Any(t => f.Points.Any(p => Off(t.Outline.Outer, p) < Mapped))) continue;
            covers.Add(new()
            {
                Source = f.Source, Ref = f.Tag("name"), Kind = kind, Area = SiteGeometry.Area(f.Points, f.Holes),
                Layer = int.TryParse(f.Tag("layer"), out int l) ? l : 0, Top = Metres(f.Tag("height")),
            });
        }
        SiteIds.Assign(covers, "cover");
        return covers;
    }

    private static SiteCoverKind? Kind(AirportFeature f)
    {
        string b = f.Tag("building");
        if (b is "roof" or "carport" || f.Is("man_made", "canopy")) return SiteCoverKind.Roof;
        if (f.Is("man_made", "bridge")) return SiteCoverKind.Deck;
        return b is "" or "no" ? null : SiteCoverKind.House;
    }

    private static double Metres(string s) =>
        double.TryParse(s.Replace("m", "").Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) && v > 0 ? v : double.NaN;

    private static double Off(IReadOnlyList<SitePoint> ring, SitePoint p) => SiteGeometry.InRing(ring, p) ? 0 : SiteGeometry.NearestOnRing(ring, p).Distance;

    // ---- the rule --------------------------------------------------------------------------------

    public static List<SiteForecourt> Of(IEnumerable<Solid> solids, IReadOnlyList<Street> streets, IReadOnlyList<SiteCover> covers, IReadOnlyList<SiteTerminal> terminals,
        IReadOnlyList<SiteCarPark> parks, IReadOnlyList<SiteKerb>? kerbs = null)
    {
        var found = solids.Select(s => Of(s, streets, covers, terminals, parks)).OfType<SiteForecourt>().ToList();
        // the decks of upper kerbs that no solid stands on
        foreach (var c in covers.Where(c => c.Kind == SiteCoverKind.Deck && !found.Any(f => f.Decks.Contains(c.Area))))
            if (Open(c, streets, covers, terminals, kerbs ?? []) is { } open) found.Add(open);
        SiteIds.Assign(found, "forecourt");
        return found;
    }

    /// <summary>A mapped deck that carries an upper kerb before a terminal, with no roof (#3240); null for any other bridge.</summary>
    /// <param name="kerbs">With their streets' heights (<see cref="Raise"/>).</param>
    public static SiteForecourt? Open(SiteCover deck, IReadOnlyList<Street> streets, IReadOnlyList<SiteCover> covers, IReadOnlyList<SiteTerminal> terminals, IReadOnlyList<SiteKerb> kerbs)
    {
        if (deck.Area.Outer.Count < 3) return null;
        bool On(SitePoint p) => SiteGeometry.Contains(deck.Area, p);
        bool Carries(SiteKerb k) => double.IsFinite(k.Up) && k.Line.Count > 1 && Share(LandsideRules.Every(k.Line, 4).ToList(), p => On(p) || Off(deck.Area.Outer, p) < AtKerb) > 0.5
            && terminals.Any(t => t.Id == k.Terminal && t.Outline.Outer.Count >= 3 && (deck.Area.Outer.Any(p => Off(t.Outline.Outer, p) < Near) || t.Outline.Outer.Any(p => Off(deck.Area.Outer, p) < Near)));
        if (!kerbs.Any(Carries)) return null;
        var near = streets.Where(s => s.Line.Count > 1).Select(s => (Street: s, On: Points(s).Where(q => On(q.At)).ToList(), Near: Points(s).Any(q => On(q.At) || Off(deck.Area.Outer, q.At) < Beside))).Where(s => s.Near).ToList();
        var over = near.Where(s => s.Street.Upper).SelectMany(s => s.On).ToList();
        // a bridge that passes under another street of the deck is of the lower level
        bool Under(List<(SitePoint At, double Up)> on) => Share(on, q => over.Any(o => o.Up - q.Up >= Forecourts.Under && o.At.DistanceTo(q.At) < Across)) > 0.5;
        var upper = near.Where(s => s.Street.Upper && s.On.Count > 0 && !Under(s.On)).Select(s => s.Street).ToList();
        if (upper.Count == 0) return null;
        var (x0, y0, x1, y1) = Box(deck.Area.Outer);
        var court = new SiteForecourt
        {
            Source = deck.Source, Open = true, At = Round(new SitePoint((x0 + x1) / 2, (y0 + y1) / 2)), Decks = [deck.Area],
            Upper = [.. upper.Select(Lane)], Lower = [.. near.Where(s => !s.Street.Upper || s.On.Count > 0 && Under(s.On)).Select(s => Lane(s.Street))],
        };
        Settle(court);
        // a house in it stands in the survey as it is: the deck goes round it
        foreach (var c in covers.Where(c => c.Kind == SiteCoverKind.House && (c.Area.Outer.Any(On) || deck.Area.Outer.Any(p => SiteGeometry.Contains(c.Area, p)))))
            court.Houses.Add(new() { Area = c.Area, Up = double.NaN });
        return court;
    }

    /// <summary>Where a street the map has on the ground lies on the deck, at its height, it is one of the deck's: a ramp that comes up to it, a link between two bridges.</summary>
    private static void Settle(SiteForecourt court)
    {
        var level = new Level(court.Upper);
        if (level.Empty) return;
        var (below, on) = (new List<SiteLane>(), new List<SiteLane>());
        foreach (var s in court.Lower)
        {
            var line = Points(s.Line, s.Up).ToList();
            var lies = line.Select(q => court.Decks.Any(d => SiteGeometry.Contains(d, q.At)) && Math.Abs(level.At(q.At) - q.Up) < AtDeck).ToList();
            if (!lies.Contains(true)) { below.Add(s); continue; }
            for (int from = 0, i = 1; i <= line.Count; i++)
            {
                if (i < line.Count && lies[i] == lies[from]) continue;
                // (the two parts share the point where the deck begins)
                var part = line.GetRange(from, Math.Min(i + 1, line.Count) - from);
                if (part.Count > 1)
                    (lies[from] ? on : below).Add(new() { Line = [.. part.Select(q => Round(q.At))], Up = [.. part.Select(q => Round(q.Up))], Was = [.. part.Select(q => Round(q.Up))], Half = s.Half });
                from = i;
            }
        }
        court.Lower = below;
        court.Upper.AddRange(on);
    }

    private const double AtDeck = 1.2;

    /// <summary>A street this far to the side is over or under another, metres.</summary>
    private const double Across = 12;

    /// <summary>What a solid is: a covered forecourt, or null for a house that stays one.</summary>
    /// <param name="parks">The car parks nothing marks the bays of.</param>
    public static SiteForecourt? Of(Solid solid, IReadOnlyList<Street> streets, IReadOnlyList<SiteCover> covers, IReadOnlyList<SiteTerminal> terminals, IReadOnlyList<SiteCarPark>? parks = null)
    {
        var plan = Samples(solid);
        if (plan.Count == 0) return null;
        var outlines = terminals.Where(t => t.Outline.Outer.Count >= 3).Select(t => t.Outline).ToList();
        // (a terminal's own solid goes with the terminal)
        if (Share(plan, s => outlines.Any(o => SiteGeometry.Contains(o, s.At))) > HouseShare) return null;
        bool In(SiteCoverKind kind, SitePoint p) => covers.Any(c => c.Kind == kind && SiteGeometry.Contains(c.Area, p));
        if (Share(plan, s => In(SiteCoverKind.House, s.At)) >= HouseShare) return null;
        var open = plan.Where(s => !In(SiteCoverKind.House, s.At)).ToList();

        var upper = streets.Where(s => s.Upper && s.Line.Count > 1).ToList();
        var lower = streets.Where(s => !s.Upper && s.Line.Count > 1).ToList();
        bool roof = Share(plan, s => In(SiteCoverKind.Roof, s.At)) >= RoofShare && solid.Top - solid.Base < Tallest;
        if (!plan.Any(s => outlines.Any(o => Off(o.Outer, s.At) < (roof ? Mapped : Near)))) return null;
        var over = Over(solid, open, upper, lower);
        if (!roof && (over == null || solid.House)) return null;

        double mid = open.Select(s => s.Up).Order().ElementAt(open.Count / 2);
        var court = new SiteForecourt
        {
            Source = solid.Egid == 0 ? null : $"egid/{solid.Egid}", Egid = solid.Egid, At = solid.At, Base = Round(solid.Base), Top = Round(solid.Top),
            Mapped = roof, Roof = Raised([.. solid.Faces.Chunk(3).Where(f => f.Length == 3 && f.Average(p => p.Up) > mid - Lid)], streets),
        };
        var box = Box(solid.Faces.Select(f => f.P));
        foreach (var c in covers)
        {
            bool touches = plan.Any(s => SiteGeometry.Contains(c.Area, s.At));
            if (c.Kind == SiteCoverKind.House && touches)
            {
                var on = plan.Where(s => SiteGeometry.Contains(c.Area, s.At)).Select(s => s.Up).Order().ToList();
                court.Houses.Add(new() { Area = c.Area, Up = Round(on[on.Count / 2]) });
            }
            else if (c.Kind == SiteCoverKind.Deck && over != null && touches) court.Decks.Add(c.Area);
        }
        if (over != null)
        {
            // no deck mapped: as far as the solid reaches
            if (court.Decks.Count == 0) court.Decks.Add(SiteGeometry.Area(Hull([.. solid.Faces.Select(f => f.P)])));
            bool OnDeck(SitePoint p) => court.Decks.Any(d => SiteGeometry.Contains(d, p) || SiteGeometry.NearestOnRing(d.Outer, p).Distance < Beside);
            court.Upper = [.. upper.Where(s => Points(s).Any(q => OnDeck(q.At))).Select(Lane)];
            court.Lower = [.. lower.Where(s => Points(s).Any(q => OnDeck(q.At))).Select(Lane)];
            Settle(court);
            // the canopies over the same deck beside it, under which the solid of the terminal itself reached
            foreach (var c in covers.Where(c => c.Kind == SiteCoverKind.Roof))
            {
                var ring = c.Area.Outer;
                if (plan.Any(s => SiteGeometry.Contains(c.Area, s.At)) || !ring.Any(p => court.Decks.Any(d => SiteGeometry.Contains(d, p)))) continue;
                court.Canopies.Add(new() { Area = c.Area, Up = Round(mid) });
            }
        }
        else court.Lower = [.. lower.Where(s => Points(s).Any(q => Within(box, q.At, 5))).Select(Lane)];
        foreach (var p in parks ?? [])
        {
            if (p.Levels > 1 || p.Underground || p.Area.Outer.Count < 3) continue;
            // a good part of it on or under this one: the rest of it lies before it
            var (x0, y0, x1, y1) = Box(p.Area.Outer);
            var places = new List<SitePoint>();
            for (double y = y0; y <= y1; y += Cell)
                for (double x = x0; x <= x1; x += Cell)
                    if (new SitePoint(x, y) is var q && SiteGeometry.Contains(p.Area, q)) places.Add(q);
            if (Share(places, q => court.Decks.Any(d => SiteGeometry.Contains(d, q)) || plan.Any(s => s.At.DistanceTo(q) < Cell)) >= ParkShare)
                court.Parks.Add(new() { Area = p.Area, Upper = p.Layer > 0 && court.Decks.Count > 0 });
        }
        return court;
    }

    /// <summary>The height a roof keeps over a street under it at least, with its slab, m.</summary>
    private const double Roofed = 3.5;

    /// <summary>A roof's faces, each as much higher as the streets under it need: a survey draws a roof's low edge down to the ground.</summary>
    private static List<SiteHeight> Raised(List<(SitePoint P, double Up)[]> faces, IReadOnlyList<Street> streets)
    {
        static (long, long) Key(SitePoint p) => ((long)Math.Round(p.X * 10), (long)Math.Round(p.Y * 10));
        var lift = new Dictionary<(long, long), double>();
        var box = Box(faces.SelectMany(f => f).Select(f => f.P));
        var under = new List<(SitePoint At, double Up)>();
        foreach (var s in streets)
        {
            var line = Points(s).ToList();
            for (int i = 0; i < line.Count; i++)
            {
                if (!Within(box, line[i].At, s.Half)) continue;
                var d = line[Math.Min(i + 1, line.Count - 1)].At - line[Math.Max(i - 1, 0)].At;
                var side = d.Length < 1e-6 ? new SitePoint(0, 0) : new SitePoint(-d.Y, d.X) * (s.Half / d.Length);
                foreach (var p in new[] { line[i].At, line[i].At + side, line[i].At - side }) under.Add((p, line[i].Up));
            }
        }
        foreach (var f in faces)
        {
            double most = 0;
            foreach (var q in under) if (On(f[0], f[1], f[2], q.At) is var up && !double.IsNaN(up)) most = Math.Max(most, q.Up + Roofed - up);
            if (most > 0) foreach (var (p, _) in f) lift[Key(p)] = Math.Max(lift.GetValueOrDefault(Key(p)), most);
        }
        return [.. faces.SelectMany(f => f).Select(f => new SiteHeight { At = Round(f.P), Up = Round(f.Up + lift.GetValueOrDefault(Key(f.P))) })];
    }

    /// <summary>A face's height at a point of the plan; NaN beside it.</summary>
    private static double On((SitePoint P, double Up) a, (SitePoint P, double Up) b, (SitePoint P, double Up) c, SitePoint p)
    {
        double area = SiteGeometry.Cross(b.P - a.P, c.P - a.P);
        if (Math.Abs(area) < 1e-3) return double.NaN;
        double u = SiteGeometry.Cross(b.P - p, c.P - p) / area, v = SiteGeometry.Cross(c.P - p, a.P - p) / area, w = 1 - u - v;
        return u < -1e-9 || v < -1e-9 || w < -1e-9 ? double.NaN : a.Up * u + b.Up * v + c.Up * w;
    }

    private const double ParkShare = 0.25;
    /// <summary>A solid's faces this far under its roof are ledges and ramps, m.</summary>
    private const double Lid = 2.5;

    /// <summary>Whether upper streets run through a solid over a lower one, and its roof is one storey over them.</summary>
    private static object? Over(Solid solid, List<(SitePoint At, double Up)> open, List<Street> upper, List<Street> lower)
    {
        var box = Box(solid.Faces.Select(f => f.P));
        List<(SitePoint At, double Up)> Inside(List<Street> of) =>
            [.. of.SelectMany(Points).Where(q => Within(box, q.At, 0) && open.Any(s => s.At.DistanceTo(q.At) < Cell))];
        var (high, low) = (Inside(upper), Inside(lower));
        if (high.Count * Step < Through || low.Count == 0) return null;
        // one crosses under the other, or lies beside it on the lower level
        if (!low.Any(l => high.Any(h => h.Up - l.Up >= Under && h.At.DistanceTo(l.At) < Beside))) return null;
        double storey = Share(open, s => high.MinBy(h => h.At.DistanceTo(s.At)) is var h && s.Up - h.Up is > Head and < Storey);
        return storey >= StoreyShare ? high : null;
    }

    private const double Cell = 3;

    /// <summary>A solid's plan every few metres with its roof's height there.</summary>
    private static List<(SitePoint At, double Up)> Samples(Solid solid)
    {
        var at = new Dictionary<(int, int), double>();
        for (int i = 0; i + 2 < solid.Faces.Count; i += 3)
        {
            var (a, b, c) = (solid.Faces[i], solid.Faces[i + 1], solid.Faces[i + 2]);
            var (x0, y0, x1, y1) = Box([a.P, b.P, c.P]);
            for (int y = (int)Math.Ceiling(y0 / Cell); y <= y1 / Cell; y++)
                for (int x = (int)Math.Ceiling(x0 / Cell); x <= x1 / Cell; x++)
                {
                    var p = new SitePoint(x * Cell, y * Cell);
                    double up = On(a, b, c, p);
                    if (double.IsNaN(up)) continue;
                    if (!at.TryGetValue((x, y), out double had) || up > had) at[(x, y)] = up;
                }
        }
        return [.. at.OrderBy(e => e.Key).Select(e => (new SitePoint(e.Key.Item1 * Cell, e.Key.Item2 * Cell), e.Value))];
    }

    private static double Share<T>(List<T> of, Func<T, bool> where) => of.Count == 0 ? 0 : (double)of.Count(where) / of.Count;

    /// <summary>A street's middle every two metres.</summary>
    public static IEnumerable<(SitePoint At, double Up)> Points(Street s) => Points(s.Line, s.Up);

    public static IEnumerable<(SitePoint At, double Up)> Points(IReadOnlyList<SitePoint> line, IReadOnlyList<double> up)
    {
        for (int i = 1; i < line.Count; i++)
        {
            int n = Math.Max(1, (int)Math.Ceiling(line[i - 1].DistanceTo(line[i]) / Step));
            for (int k = i == 1 ? 0 : 1; k <= n; k++) yield return (line[i - 1] + (line[i] - line[i - 1]) * ((double)k / n), up[i - 1] + (up[i] - up[i - 1]) * k / n);
        }
    }

    private static SiteLane Lane(Street s) => new() { Line = [.. s.Line.Select(Round)], Up = [.. s.Up.Select(Round)], Was = [.. s.Up.Select(Round)], Half = s.Half };

    private static (double X0, double Y0, double X1, double Y1) Box(IEnumerable<SitePoint> points)
    {
        var (x0, y0, x1, y1) = (double.MaxValue, double.MaxValue, double.MinValue, double.MinValue);
        foreach (var p in points) (x0, y0, x1, y1) = (Math.Min(x0, p.X), Math.Min(y0, p.Y), Math.Max(x1, p.X), Math.Max(y1, p.Y));
        return (x0, y0, x1, y1);
    }

    private static bool Within((double X0, double Y0, double X1, double Y1) b, SitePoint p, double by) => p.X > b.X0 - by && p.X < b.X1 + by && p.Y > b.Y0 - by && p.Y < b.Y1 + by;

    /// <summary>The convex hull, anticlockwise.</summary>
    public static List<SitePoint> Hull(List<SitePoint> points)
    {
        var p = points.Distinct().OrderBy(q => q.X).ThenBy(q => q.Y).ToList();
        if (p.Count < 3) return p;
        var hull = new List<SitePoint>();
        foreach (var pass in new[] { p, p.AsEnumerable().Reverse().ToList() })
        {
            int from = hull.Count;
            foreach (var q in pass)
            {
                while (hull.Count >= from + 2 && SiteGeometry.Cross(hull[^1] - hull[^2], q - hull[^1]) <= 0) hull.RemoveAt(hull.Count - 1);
                hull.Add(q);
            }
            hull.RemoveAt(hull.Count - 1);
        }
        return hull;
    }

    private static double Round(double v) => Math.Round(v, 2);
    private static SitePoint Round(SitePoint p) => new(Math.Round(p.X, 2), Math.Round(p.Y, 2));

    /// <summary>The height of the upper kerbs' own streets, where the region has them over the ground (#3192): a door there is on the floor nearest to it.</summary>
    public static void Raise(IEnumerable<SiteKerb> kerbs, IReadOnlyList<Street> streets)
    {
        var upper = streets.Where(s => s.Upper && s.Line.Count > 1).SelectMany(Points).ToList();
        foreach (var k in kerbs)
        {
            if (k.Layer <= 0 || k.Line.Count < 2) continue;
            var on = LandsideRules.Every(k.Line, 4).Select(p => upper.Where(u => u.At.DistanceTo(p) < AtKerb).OrderBy(u => u.At.DistanceTo(p)).Select(u => (double?)u.Up).FirstOrDefault()).ToList();
            var up = on.OfType<double>().Order().ToList();
            // (most of it, or it is another street that passes)
            k.Up = up.Count * 2 > on.Count ? Round(up[up.Count / 2]) : double.NaN;
        }
    }

    private const double AtKerb = 5;

    // ---- heights ---------------------------------------------------------------------------------

    /// <summary>One smooth surface through streets that lie on one level: at a point, their heights by how near they are.</summary>
    public sealed class Level
    {
        private const double Wide = 5;
        private readonly (SitePoint At, double Up)[] _points;

        public Level(IEnumerable<SiteLane> streets) => _points = [.. streets.SelectMany(l => Points(l.Line, l.Up))];

        public bool Empty => _points.Length == 0;

        public double At(SitePoint p)
        {
            double near = double.MaxValue;
            foreach (var q in _points) near = Math.Min(near, q.At.DistanceTo(p));
            // (measured from the nearest one: far from all of them the weights would vanish)
            double sum = 0, all = 0;
            foreach (var q in _points)
            {
                double d = q.At.DistanceTo(p), w = Math.Exp((near * near - d * d) / (2 * Wide * Wide));
                sum += w * q.Up;
                all += w;
            }
            return sum / all;
        }

        public double Far(SitePoint p)
        {
            double near = double.MaxValue;
            foreach (var q in _points) near = Math.Min(near, q.At.DistanceTo(p));
            return near;
        }
    }
}

/// <summary>A covered forecourt in the place of a solid of the survey (<see cref="Forecourts"/>). Heights are over the airport's plane, m.</summary>
public sealed class SiteForecourt : SiteRecord
{
    /// <summary>The solid it takes the place of: its number, the middle of its box, its lowest and highest point.</summary>
    public uint Egid { get; set; }
    public SitePoint At { get; set; }
    public double Base { get; set; }
    public double Top { get; set; }
    /// <summary>The map has it as a roof; else its streets say so.</summary>
    public bool Mapped { get; set; }
    /// <summary>A mapped deck without a solid or a roof (#3240): nothing of the survey gives way to it.</summary>
    public bool Open { get; set; }
    /// <summary>The solid's own faces from above, three corners each: the roof.</summary>
    public List<SiteHeight> Roof { get; set; } = new();
    /// <summary>What the upper streets lie on; none under a roof alone.</summary>
    public List<SiteArea> Decks { get; set; } = new();
    /// <summary>Mapped roofs beside the solid over the same deck.</summary>
    public List<SiteLevelArea> Canopies { get; set; } = new();
    /// <summary>Real houses that stand in it, up to their own top; NaN: the survey has it, the deck only goes round it.</summary>
    public List<SiteLevelArea> Houses { get; set; } = new();
    /// <summary>Car parks whose bays nothing marks yet, on the deck or below.</summary>
    public List<SiteParkArea> Parks { get; set; } = new();
    public List<SiteLane> Upper { get; set; } = new();
    public List<SiteLane> Lower { get; set; } = new();
}

public sealed class SiteHeight
{
    public SitePoint At { get; set; }
    public double Up { get; set; }
}

public sealed class SiteParkArea
{
    public SiteArea Area { get; set; } = new();
    public bool Upper { get; set; }
}

public sealed class SiteLevelArea
{
    public SiteArea Area { get; set; } = new();
    public double Up { get; set; }
}
