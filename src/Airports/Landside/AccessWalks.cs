using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Landside;

/// <summary>Where a way on foot to the terminal starts, and what a sign back calls it.</summary>
public enum AccessPlaceKind { CarPark, Bus, Tram, Station, TaxiRank }

/// <summary>A place people come from on foot. <paramref name="Label"/> is its number or name ("P3"), empty when it has none.</summary>
public sealed record AccessPlace(string Id, AccessPlaceKind Kind, string Label, SitePoint At, Provenance Provenance)
{
    /// <summary>A car park's outline: a parking house is left at its wall, however far that is from its middle.</summary>
    public IReadOnlyList<SitePoint>? Edge { get; init; }
    /// <summary>What a station is called, empty when nobody knows.</summary>
    public string Name { get; init; } = "";
    /// <summary>It is nearer to another terminal, which puts its board up: this one only leads there.</summary>
    public bool Shared { get; init; }
}

/// <summary>One walk: from a place to the terminal's street door, or to where it meets another walk, which goes on from there.</summary>
public sealed class AccessWalk
{
    public required int Place { get; init; }
    /// <summary>The way, from the place on. Every point is a turn, the start or the end.</summary>
    public required List<SitePoint> Line { get; init; }
    /// <summary>For each point the bridge the way comes to it over (<see cref="LandsideData.Decks"/>), -1 on the ground: it lies at that one's height.</summary>
    public required List<int> Over { get; init; }
    /// <summary>The stretches of it that lie on the ground, as lines: without its bridges.</summary>
    public IEnumerable<IReadOnlyList<SitePoint>> OnGround()
    {
        for (int i = 1, from = 0; i <= Line.Count; i++)
        {
            if (i < Line.Count && Over[i] < 0) continue;
            if (i - from > 1) yield return Line.GetRange(from, i - from);
            from = i;
        }
    }

    /// <summary>The walk this one runs into, and at which of its points; -1 for the door itself.</summary>
    public int Into { get; init; } = -1;
    public int IntoPoint { get; internal set; } = -1;
}

/// <summary>A finger of a post: it points the way it names. <paramref name="Place"/> -1 is the terminal, else a place to go back to.</summary>
public sealed record AccessFinger(int Place, double Heading, int Minutes);

/// <summary>A post beside a walk, where somebody could go wrong. Its fingers are read from both sides.</summary>
public sealed record AccessPost(SitePoint At, SitePoint On, List<AccessFinger> Fingers);

/// <summary>A stretch of a walk across a carriageway.</summary>
public sealed record AccessCrossing(SitePoint From, SitePoint To);

/// <summary>
/// The marked ways on foot from an airport's car parks and stops to its terminal's street doors (#2633): one tree over the
/// raster (<see cref="AccessGround"/>), so walks that meet go on as one, with a post wherever the way turns or parts, whose
/// fingers point to the terminal and back. A pure function of the ground and the places.
/// </summary>
public sealed class AccessWalks
{
    /// <summary>A traveller with a bag, metres a second.</summary>
    public const double Pace = 1.2;
    /// <summary>The next post is never further than this, and a post is read from it.</summary>
    public const double Reach = 60;
    /// <summary>A metre of a marked walk in the raster's money (<see cref="AccessGround.Straight"/>).</summary>
    private const double PerMetre = 130;
    /// <summary>A bend sharper than this is a turn a sign must show, degrees.</summary>
    private const double Turn = 30;
    /// <summary>Walks closer together than this at their meeting are one, metres.</summary>
    private const int Meet = 3;

    public IReadOnlyList<AccessPlace> Places { get; }
    public List<AccessWalk> Walks { get; } = [];
    public List<AccessPost> Posts { get; } = [];
    public List<AccessCrossing> Crossings { get; } = [];
    /// <summary>What could not be reached, in words.</summary>
    public List<string> Notes { get; } = [];
    private readonly AccessGround _ground;

    public AccessWalks(AccessGround ground, IReadOnlyList<SitePoint> doors, IReadOnlyList<AccessPlace> places)
    {
        (_ground, Places) = (ground, places);
        var ways = ground.Toward(doors);
        // the longest first: the trunk, the others run into it
        var starts = new List<(int Place, int Cell, int Cost)>();
        for (int i = 0; i < places.Count; i++)
        {
            // (from an aisle, not out of a bay)
            int c = ground.Nearest(places[i].At, 40, n => ways.Reaches(n) && !ground.InBay(n));
            if (c < 0) c = ground.Nearest(places[i].At, 40, ways.Reaches);
            if (c < 0 && places[i].Edge is { Count: > 2 } edge)
                c = LandsideRules.Every([.. edge, edge[0]], 1).Select(p => ground.Nearest(p, 4, ways.Reaches)).Where(n => n >= 0).OrderBy(ways.CostFrom).ThenBy(n => n).FirstOrDefault(-1);
            if (c < 0) Notes.Add($"no way on foot from {places[i].Id}");
            else starts.Add((i, c, ways.CostFrom(c)));
        }
        var on = new Dictionary<int, (int Walk, int Raw)>();
        var raws = new List<List<int>>();
        foreach (var (place, cell, _) in starts.OrderByDescending(s => s.Cost).ThenBy(s => s.Place))
        {
            var raw = new List<int>();
            (int Walk, int Raw)? into = null;
            for (int c = cell; c >= 0; c = ways.Next(c))
            {
                raw.Add(c);
                if (raw.Count > Meet && (into = Near(c)) != null) break;
            }
            int id = Walks.Count;
            var steps = new List<int>(raw);
            if (into is { } j) steps.Add(raws[j.Walk][j.Raw]);
            var (line, over) = Pulled(steps);
            for (int k = 0; k < raw.Count; k++) on.TryAdd(raw[k], (id, k));
            raws.Add(raw);
            Walks.Add(new AccessWalk { Place = place, Line = line, Over = over, Into = into?.Walk ?? -1 });
        }
        // where a walk runs into another: a point of that one's line
        foreach (var w in Walks)
            if (w.Into >= 0) (w.Line[^1], w.IntoPoint) = PutOn(Walks[w.Into], w.Line[^1]);
        FindCrossings();
        PutPosts();
        foreach (var d in doors) FromDoor(d);

        (int, int)? Near(int c)
        {
            // (on a bridge only what is on it too)
            if (ground.IsDeck(c)) return on.TryGetValue(c, out var same) ? same : null;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (on.TryGetValue(c + dy * ground.W + dx, out var hit)) return hit;
            return null;
        }
    }

    /// <summary>A way from place to place as a line: its stretches on the ground pulled straight, those over a bridge as the bridge runs.</summary>
    private (List<SitePoint> Line, List<int> Over) Pulled(List<int> places)
    {
        var (line, over) = (new List<SitePoint>(), new List<int>());
        for (int i = 0; i < places.Count;)
        {
            bool deck = _ground.IsDeck(places[i]);
            int j = i;
            while (j + 1 < places.Count && _ground.IsDeck(places[j + 1]) == deck) j++;
            var run = places.GetRange(i, j - i + 1);
            var points = run.ConvertAll(_ground.At);
            if (points.Count > 1) points = deck ? StandRules.Simplify(points, 0.1) : Pulled(points);
            int on = deck ? _ground.DeckOf(run[0]) : -1;
            for (int k = 0; k < points.Count; k++)
            {
                // (the step onto a bridge or off it is the bridge's)
                over.Add(k > 0 || deck ? deck ? Deck(points[k]) : -1 : line.Count > 0 ? over[^1] : -1);
                line.Add(points[k]);
            }
            i = j + 1;

            int Deck(SitePoint p) => _ground.DeckOf(run.MinBy(c => _ground.At(c).DistanceTo(p))) is >= 0 and var d ? d : on;
        }
        return (line, over);
    }

    /// <summary>The line with its needless points gone: pulled straight as far as that costs no more than the raster's way.</summary>
    private List<SitePoint> Pulled(List<SitePoint> raw)
    {
        var cost = new double[raw.Count];
        for (int i = 1; i < raw.Count; i++) cost[i] = cost[i - 1] + _ground.Straight(raw[i - 1], raw[i]).Cost;
        var line = new List<SitePoint> { raw[0] };
        for (int i = 0; i < raw.Count - 1;)
        {
            int best = i + 1;
            for (int j = i + 2; j < raw.Count; j++)
            {
                if (j - i > 250) break;
                var (c, clear) = _ground.Straight(raw[i], raw[j]);
                if (clear && c <= (cost[j] - cost[i]) * 1.02 + 60) best = j;
            }
            i = best;
            line.Add(raw[i]);
        }
        // a step to the side shorter than a body is long is no turn
        for (int i = line.Count - 2; i > 0; i--)
            if (line[i].DistanceTo(line[i + 1]) < 2.5 && _ground.Straight(line[i - 1], line[i + 1]) is (var over, true)
                && (!Bays(line[i - 1], line[i + 1]) || over <= _ground.Straight(line[i - 1], line[i]).Cost + _ground.Straight(line[i], line[i + 1]).Cost + 60)) line.RemoveAt(i);
        return line;

        bool Bays(SitePoint a, SitePoint b) => LandsideRules.Every([a, b], 0.5).Any(p => _ground.InBay(_ground.Cell(p)));
    }

    /// <summary>How the walks lie to a car park's bays: metres in one, and of those the metres not from its one end to the other.</summary>
    public (double In, double Askew) OverBays(IReadOnlyList<AccessBay> bays)
    {
        double all = 0, askew = 0;
        foreach (var w in Walks)
            foreach (var part in w.OnGround())
                for (int i = 1; i < part.Count; i++)
                {
                    var way = part[i] - part[i - 1];
                    int n = Math.Max(1, (int)Math.Ceiling(way.Length * 4));
                    double step = way.Length / n;
                    for (int k = 0; k < n; k++)
                    {
                        var p = part[i - 1] + way * ((k + 0.5) / n);
                        foreach (var b in bays)
                        {
                            double len = b.Tail.DistanceTo(b.Nose);
                            if (Math.Abs(p.X - b.Tail.X) > len + b.Half || Math.Abs(p.Y - b.Tail.Y) > len + b.Half) continue;
                            var d = (b.Nose - b.Tail) * (1 / len);
                            double along = SiteGeometry.Dot(p - b.Tail, d), across = SiteGeometry.Dot(p - b.Tail, new SitePoint(d.Y, -d.X));
                            if (along < 0 || along > len || Math.Abs(across) > b.Half) continue;
                            all += step;
                            if (Math.Abs(SiteGeometry.Dot(way * (1 / way.Length), d)) < 0.94) askew += step;   // (20 degrees)
                            break;
                        }
                    }
                }
        return (all, askew);
    }

    /// <summary>The nearest point of a walk's line, made one of its points; the indices of walks that already run into it stay right.</summary>
    private (SitePoint At, int Index) PutOn(AccessWalk w, SitePoint p)
    {
        int leg = 0;
        double far = double.MaxValue;
        var at = w.Line[0];
        for (int i = 1; i < w.Line.Count; i++)
        {
            var q = SiteGeometry.Project(p, w.Line[i - 1], w.Line[i]).At;
            if (q.DistanceTo(p) < far) (far, leg, at) = (q.DistanceTo(p), i, q);
        }
        for (int i = leg - 1; i <= leg; i++)
            if (w.Line[i].DistanceTo(at) < 4) return (w.Line[i], i);
        w.Line.Insert(leg, at);
        w.Over.Insert(leg, w.Over[leg]);
        int id = Walks.IndexOf(w);
        foreach (var o in Walks) if (o.Into == id && o.IntoPoint >= leg) o.IntoPoint++;
        return (at, leg);
    }

    /// <summary>The whole way from a walk's start to the door, through every walk it runs into.</summary>
    public List<SitePoint> Whole(AccessWalk w) => WholeOver(w).Line;

    /// <summary>The same with the bridge each point is come to over, -1 on the ground.</summary>
    public (List<SitePoint> Line, List<int> Over) WholeOver(AccessWalk w)
    {
        var (line, over) = (new List<SitePoint>(w.Line), new List<int>(w.Over));
        while (w.Into >= 0)
        {
            int from = w.IntoPoint;
            w = Walks[w.Into];
            line.AddRange(w.Line.Skip(from + 1));
            over.AddRange(w.Over.Skip(from + 1));
        }
        return (line, over);
    }

    public AccessWalk? Of(int place) => Walks.FirstOrDefault(w => w.Place == place);

    private void FindCrossings()
    {
        foreach (var w in Walks)
            for (int i = 1; i < w.Line.Count; i++)
            {
                if (w.Over[i] >= 0) continue;
                var (a, b) = (w.Line[i - 1], w.Line[i]);
                int n = Math.Max(1, (int)Math.Ceiling(a.DistanceTo(b) * 4));
                SitePoint? from = null, last = null;
                for (int k = 0; k <= n; k++)
                {
                    var p = a + (b - a) * ((double)k / n);
                    bool road = _ground.At(p) == AccessSurface.Carriageway;
                    if (road) { from ??= p; last = p; }
                    if ((!road || k == n) && from is { } f && last is { } l)
                    {
                        if (f.DistanceTo(l) >= 2) Crossings.Add(new AccessCrossing(f, l));
                        from = last = null;
                    }
                }
            }
    }

    // ---- posts ----------------------------------------------------------------------------------

    private void PutPosts()
    {
        // at the start, at every turn and meeting, and on a long straight; from the door's end, so the door has one
        var ends = new List<(int Walk, double Along)>();
        for (int k = 0; k < Walks.Count; k++)
        {
            var (line, over) = (Walks[k].Line, Walks[k].Over);
            double along = 0, last = 0;
            ends.Add((k, 0));
            for (int i = 1; i < line.Count; i++)
            {
                double leg = line[i].DistanceTo(line[i - 1]);
                // a bridge has one way only and no ground beside it: a post where it begins and where it ends
                bool on = over[i] >= 0, off = i < line.Count - 1 && over[i + 1] >= 0;
                if (on || off)
                {
                    along += leg;
                    if (on && off) continue;
                    last = along;
                    ends.Add((k, along));
                    continue;
                }
                // straight on, but too long to see the next post
                for (; along + leg - last > Reach; ends.Add((k, last)))
                    last += Reach * 0.8;
                along += leg;
                bool end = i == line.Count - 1;
                bool turns = !end && SiteGeometry.AngleBetween(line[i - 1].HeadingTo(line[i]), line[i].HeadingTo(line[i + 1])) > Turn;
                bool meets = Walks.Any(o => o.Into == k && o.IntoPoint == i);
                if (!turns && !meets && !(end && Walks[k].Into < 0)) continue;
                last = along;
                ends.Add((k, along));
            }
        }
        foreach (var (k, along) in ends)
        {
            var (at, _) = Along(Walks[k].Line, along);
            if (Posts.Any(p => p.On.DistanceTo(at) < 5)) continue;
            var fingers = Fingers(k, along);
            if (fingers.Count > 0 && Stand(k, along, at) is { } foot) Posts.Add(new AccessPost(foot, at, fingers));
        }
    }

    /// <summary>What a post at a point of a walk says: the terminal ahead, and every place whose way comes through here.</summary>
    private List<AccessFinger> Fingers(int walk, double along)
    {
        var list = new List<AccessFinger>();
        double rest = LengthToDoor(walk, along);
        if (rest > 6) list.Add(new(-1, Heading(Whole(Walks[walk]), along, 1), Minutes(rest)));
        foreach (var (o, w) in Walks.Select((w, o) => (o, w)))
        {
            if (Through(o, walk, along) is not { } done || done < 6) continue;
            list.Add(new(w.Place, Heading(Whole(w), done, -1), Minutes(done)));
        }
        return [.. list.Where(f => f.Place < 0), .. Back(list.Where(f => f.Place >= 0))];
    }

    /// <summary>The places a post has room for: the nearest of each kind before a second of any, so that nobody loses the station among car parks.</summary>
    private IEnumerable<AccessFinger> Back(IEnumerable<AccessFinger> all) => all.OrderBy(f => f.Minutes).ThenBy(f => f.Place)
        .GroupBy(f => Places[f.Place].Kind).SelectMany(g => g.Select((f, i) => (f, i))).OrderBy(x => x.i).ThenBy(x => x.f.Minutes).ThenBy(x => x.f.Place)
        .Take(5).Select(x => x.f).OrderBy(f => f.Minutes).ThenBy(f => f.Place);

    /// <summary>
    /// Whoever leaves by any street door (the terminal's signs lead out by the nearest one, #2608): each place a post there has room
    /// for is led to by the shortest way onto its marked walk, without crossing a road where nobody painted a crossing.
    /// </summary>
    private void FromDoor(SitePoint door)
    {
        var ways = _ground.Toward([door]);
        var links = new List<(int Place, List<SitePoint> Way, List<SitePoint> Walk, double Back)>();
        foreach (var w in Walks)
        {
            var (whole, over) = WholeOver(w);
            double length = SiteGeometry.Length(whole);
            var entries = new List<(double Cost, double Back, int Cell)>();
            for (double back = 0; back <= length; back += 2)
            {
                if (over[LegAt(whole, back)] >= 0) continue;
                int c = _ground.Cell(Along(whole, back).At);
                if (ways.Reaches(c) && _ground[c] is not (AccessSurface.Carriageway or AccessSurface.Zebra)) entries.Add((ways.CostFrom(c) + back * PerMetre, back, c));
            }
            entries.Sort((a, b) => a.Cost.CompareTo(b.Cost));
            foreach (var e in entries)
            {
                var raw = new List<SitePoint>();
                bool road = false;
                // (nor over a bridge: that is a marked walk's)
                for (int c = e.Cell; c >= 0 && !road; c = ways.Next(c)) { raw.Add(_ground.At(c)); road = _ground.IsDeck(c) || _ground[c] == AccessSurface.Carriageway; }
                if (road) continue;
                raw.Reverse();
                links.Add((w.Place, raw.Count > 1 ? Pulled(raw) : raw, whole, e.Back));
                break;
            }
        }
        // (a way's first heading and its minutes: what a post at the door itself would say)
        var there = links.Select(l => new AccessFinger(l.Place, 0, Minutes(SiteGeometry.Length(l.Way) + l.Back))).ToList();
        foreach (var f in Back(there).ToList())
        {
            var (place, way, walk, rest) = links.First(l => l.Place == f.Place);
            double length = SiteGeometry.Length(way);
            if (length + rest < 6) continue;
            double along = 0, last = 0;
            Post(0);
            for (int i = 1; i < way.Count; i++)
            {
                double leg = way[i].DistanceTo(way[i - 1]);
                while (along + leg - last > Reach) Post(last + Reach * 0.8);
                along += leg;
                if (i == way.Count - 1 || SiteGeometry.AngleBetween(way[i - 1].HeadingTo(way[i]), way[i].HeadingTo(way[i + 1])) > Turn) Post(along);
            }

            // the finger on the post that stands here already, or on a new one
            void Post(double s)
            {
                last = s;
                var at = way.Count > 1 ? Along(way, s).At : way[0];
                double left = length - s + rest;
                if (left < 6) return;
                // on along the way; from its end back along the walk
                double heading = length - s > 1 ? Heading(way, s, 1) : Heading(walk, rest, -1);
                if (Posts.Where(p => p.On.DistanceTo(at) < 5).MinBy(p => p.On.DistanceTo(at)) is { } had)
                {
                    if (had.Fingers.All(o => o.Place != place) && had.Fingers.Count < 6) had.Fingers.Add(new(place, heading, Minutes(left)));
                }
                else if (Beside(at, heading, way) is { } foot) Posts.Add(new AccessPost(foot, at, [new(place, heading, Minutes(left))]));
            }
        }
    }

    private static int Minutes(double metres) => Math.Max(1, (int)Math.Round(metres / Pace / 60));

    private double LengthToDoor(int walk, double along) => SiteGeometry.Length(Whole(Walks[walk])) - along;

    /// <summary>How far walk <paramref name="o"/> has come when it passes a point of another; null when it does not.</summary>
    private double? Through(int o, int walk, double along)
    {
        double done = 0;
        for (int from = 0; ; )
        {
            var w = Walks[o];
            double start = SiteGeometry.Length(w.Line.Take(from + 1).ToList());
            if (o == walk) return along >= start - 0.5 ? done + along - start : null;
            done += SiteGeometry.Length(w.Line) - start;
            if (w.Into < 0) return null;
            (o, from) = (w.Into, w.IntoPoint);
        }
    }

    /// <summary>The way to walk from a point of a line, some metres on (or back).</summary>
    private static double Heading(List<SitePoint> line, double along, int way)
    {
        var from = Along(line, along).At;
        double len = SiteGeometry.Length(line);
        return from.HeadingTo(Along(line, Math.Clamp(along + way * Math.Min(8, way > 0 ? len - along : along), 0, len)).At);
    }

    public static (SitePoint At, double Heading) Along(IReadOnlyList<SitePoint> line, double s)
    {
        for (int i = 1; i < line.Count; i++)
        {
            double d = line[i].DistanceTo(line[i - 1]);
            if (s <= d || i == line.Count - 1) return (line[i - 1] + (line[i] - line[i - 1]) * (d > 0 ? Math.Min(1, s / d) : 0), line[i - 1].HeadingTo(line[i]));
            s -= d;
        }
        return (line[0], 0);
    }

    /// <summary>The point of a line that somebody that far along it goes to.</summary>
    private static int LegAt(IReadOnlyList<SitePoint> line, double s)
    {
        for (int i = 1; i < line.Count; i++)
        {
            double d = line[i].DistanceTo(line[i - 1]);
            if (s <= d) return i;
            s -= d;
        }
        return line.Count - 1;
    }

    /// <summary>Beside the way, off every carriageway and every walk, where a post does not stand in anybody's way.</summary>
    private SitePoint? Stand(int walk, double along, SitePoint at) => Beside(at, Along(Walks[walk].Line, along).Heading, Walks[walk].Line);

    private SitePoint? Beside(SitePoint at, double heading, List<SitePoint> way)
    {
        // (in an aisle at its edge, where the bays begin, not where cars drive)
        bool aisle = _ground.At(at) == AccessSurface.Parking && Enumerable.Range(0, 8).Any(k => _ground.ByBays(_ground.Cell(at + SitePoint.Dir(k * 45) * 3)));
        for (int bays = aisle ? 0 : 1; bays < 2; bays++)
        foreach (double off in aisle ? new[] { 2.4, 1.8, 3.2, 4.2 } : [1.8, 2.4, 3.2, 4.2])
            foreach (double turn in new[] { 90.0, -90, 135, -135, 45, -45, 180, 0 })
            {
                var p = at + SitePoint.Dir(heading + turn) * off;
                if (_ground.At(p) is AccessSurface.Carriageway or AccessSurface.Zebra or AccessSurface.Blocked || bays == 0 && _ground.InBay(_ground.Cell(p))) continue;
                if (SiteGeometry.NearestOnLine(way, p).Distance > 1.4 && Walks.All(w => SiteGeometry.NearestOnLine(w.Line, p).Distance > 1.4)) return p;
            }
        return null;
    }
}
