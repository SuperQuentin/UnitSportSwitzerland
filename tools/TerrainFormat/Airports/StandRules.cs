namespace UnitSport.Terrain.Format.Airports;

/// <summary>
/// Stands, gates and jet bridges (#2580): which way a mapped stand faces, what it takes, whether it is at the terminal, stands along
/// a terminal that has none mapped, and the gates and their names. Pure; the numbers are ICAO Annex 14's (code letters, clearances).
/// </summary>
public static class StandRules
{
    /// <summary>The largest span of a code letter and the clearance kept beside it on a stand, m.</summary>
    public static (double Span, double Clearance) Of(AircraftCode code) => code switch
    {
        AircraftCode.A => (15, 3),
        AircraftCode.B => (24, 3),
        AircraftCode.C => (36, 4.5),
        AircraftCode.D => (52, 7.5),
        AircraftCode.E => (65, 7.5),
        _ => (80, 7.5),
    };

    public static AircraftCode CodeForSpan(double span)
    {
        foreach (var c in Enum.GetValues<AircraftCode>()) if (span < Of(c).Span + 0.01) return c;
        return AircraftCode.F;
    }

    /// <summary>The largest aircraft an airport's longest runway takes.</summary>
    public static AircraftCode LargestFor(double runwayLength) =>
        runwayLength >= 3000 ? AircraftCode.F : runwayLength >= 2500 ? AircraftCode.E : runwayLength >= 1500 ? AircraftCode.C : runwayLength >= 1000 ? AircraftCode.B : AircraftCode.A;

    /// <summary>A taxiway's width for a code letter, m.</summary>
    public static double TaxiwayWidth(AircraftCode code) => code switch
    {
        AircraftCode.A => 7.5, AircraftCode.B => 10.5, AircraftCode.C => 15, AircraftCode.D => 18, AircraftCode.E => 23, _ => 25,
    };

    /// <summary>Drawn positions are a few metres off: a stand 38 m from the next still takes a 36 m span.</summary>
    private const double Tolerance = 3;

    /// <summary>What fits a stand whose neighbour is <paramref name="room"/> metres to the side.</summary>
    public static AircraftCode SizeForRoom(double room, AircraftCode largest)
    {
        var best = AircraftCode.A;
        foreach (var c in Enum.GetValues<AircraftCode>())
            if (c <= largest && Of(c).Span + Of(c).Clearance <= room + Tolerance) best = c;
        return best;
    }

    /// <summary>
    /// A stand's lead-in line from the taxiway to the nose's stop. Its nose end is the one nearer a terminal when that is clear, else
    /// the one farther from the taxiways; a line between two taxiways (a drive-through stand) stops halfway, facing the
    /// way it is drawn. <c>Sure</c> says whether the rule had something to go by.
    /// </summary>
    public static (List<SitePoint> Line, bool Sure) NoseLast(IReadOnlyList<SitePoint> line, IReadOnlyList<SiteTerminal> terminals,
        IReadOnlyList<IReadOnlyList<SitePoint>> taxiways)
    {
        double Wall(SitePoint p) => terminals.Select(t => SiteGeometry.NearestOnRing(t.Outline.Outer, p).Distance).DefaultIfEmpty(double.MaxValue).Min();
        double Taxi(SitePoint p) => taxiways.Select(t => SiteGeometry.NearestOnLine(t, p).Distance).DefaultIfEmpty(double.MaxValue).Min();
        double wa = Wall(line[0]), wb = Wall(line[^1]);
        if (Math.Min(wa, wb) < 60 && Math.Abs(wa - wb) > 10) return (Toward(wa < wb), true);
        double ta = Taxi(line[0]), tb = Taxi(line[^1]);
        if (ta < double.MaxValue && Math.Abs(ta - tb) >= AirportPlanner.MinLeadIn) return (Toward(ta > tb), true);
        // drive-through: up to the middle
        double half = SiteGeometry.Length(line) / 2, walked = 0;
        var to = new List<SitePoint> { line[0] };
        for (int i = 1; i < line.Count; i++)
        {
            double d = line[i - 1].DistanceTo(line[i]);
            if (walked + d >= half)
            {
                to.Add(line[i - 1] + (line[i] - line[i - 1]) * (d < 1e-9 ? 0 : (half - walked) / d));
                break;
            }
            walked += d;
            to.Add(line[i]);
        }
        return (to, false);

        List<SitePoint> Toward(bool first) => first ? line.Reverse().ToList() : line.ToList();
    }

    /// <summary>The heading of the last 15 m of a line.</summary>
    public static double HeadingAtEnd(IReadOnlyList<SitePoint> line)
    {
        double walked = 0;
        var from = line[^1];
        for (int i = line.Count - 2; i >= 0 && walked < 15; i--)
        {
            walked += line[i].DistanceTo(line[i + 1]);
            from = line[i];
        }
        return from.HeadingTo(line[^1]);
    }

    /// <summary>
    /// The room beside each stand: the sideways distance to the nearest other one facing the same way in its row. Positions that are
    /// the same stand for other aircraft (closer than 8 m sideways, or "14", "14L" and "14R") do not count.
    /// </summary>
    public static double Room(SiteStand stand, IReadOnlyList<SiteStand> all)
    {
        var ahead = SitePoint.Dir(stand.Heading);
        var right = SitePoint.Dir(stand.Heading + 90);
        double room = double.MaxValue;
        foreach (var o in all)
        {
            if (o == stand || SameStand(stand.Ref, o.Ref)) continue;
            double turn = SiteGeometry.AngleBetween(stand.Heading, o.Heading);
            if (turn > 45) continue;
            var d = o.At - stand.At;
            double side = Math.Abs(SiteGeometry.Dot(d, right)), along = Math.Abs(SiteGeometry.Dot(d, ahead));
            if (side < 8 || along > 35) continue;
            room = Math.Min(room, side);
        }
        return room;
    }

    /// <summary>
    /// Lines painted in threes (#2987): two for an airliner of code C each, side by side, and between them one that overlaps both.
    /// Beside those two it would add nothing for another C: it is there for one large aircraft instead of the two, and takes the largest
    /// that stays within the room of the three and clear of the stands beyond them (half of either span and the clearance).
    /// The sizes the rows gave come first; a stand is never made smaller, nor one whose size is tagged.
    /// </summary>
    public static void WidenMiddles(IReadOnlyList<SiteStand> stands, AircraftCode largest)
    {
        double own = Of(AircraftCode.C).Span + Of(AircraftCode.C).Clearance - Tolerance;
        foreach (var s in stands)
        {
            if (s.Provenance != Provenance.Mapped || !s.IsInferred(nameof(SiteStand.Size))) continue;
            var right = SitePoint.Dir(s.Heading + 90);
            var ahead = SitePoint.Dir(s.Heading);
            var row = new List<(double Side, SiteStand Stand)>();
            foreach (var o in stands)
            {
                if (o == s || SiteGeometry.AngleBetween(s.Heading, o.Heading) > 45) continue;
                var d = o.At - s.At;
                if (Math.Abs(SiteGeometry.Dot(d, ahead)) <= 35) row.Add((SiteGeometry.Dot(d, right), o));
            }
            var near = row.Where(o => Math.Abs(o.Side) < own && o.Stand.Size >= AircraftCode.C).ToList();
            // the pair: one to each side, with room for the two aircraft and not much more; within 8 m it is the same stand (Room)
            double wide = (from l in near where l.Side <= -8 from r in near where r.Side >= 8 && r.Side - l.Side >= own && r.Side - l.Side < own * 1.5 select r.Side - l.Side).DefaultIfEmpty(0).Min();
            if (wide <= 0) continue;
            foreach (var c in Enum.GetValues<AircraftCode>())
                if (c > s.Size && c <= largest && Of(c).Span <= wide + Of(AircraftCode.C).Span
                    && row.All(o => Math.Abs(o.Side) < own || (Of(c).Span + Of(o.Stand.Size).Span) / 2 + Of(c).Clearance <= Math.Abs(o.Side) + Tolerance)) s.Size = c;
        }
    }

    /// <summary>A usual length for a code letter's largest aircraft, m.</summary>
    private static double LengthOf(AircraftCode code) => code switch
    {
        AircraftCode.A => 12, AircraftCode.B => 25, AircraftCode.C => 40, AircraftCode.D => 55, AircraftCode.E => 70, _ => 75,
    };

    /// <summary>
    /// Whether a measured building stands over the body of the aircraft a stand is for (#3068), so nothing can stand there today,
    /// whatever is painted. The nose does not count (a finger or a canopy may reach over it), nor does a hangar: aircraft stand in those.
    /// </summary>
    public static bool UnderBuilding(SiteStand stand, SiteSurvey survey, IEnumerable<SiteBuilding> buildings)
    {
        if (survey.Roof == null || survey.Ground == null) return false;
        double length = LengthOf(stand.Size);
        var back = SitePoint.Dir(stand.Heading + 180);
        var hangars = buildings.Where(b => b.Role == BuildingRole.Hangar).ToList();
        int under = 0;
        for (double d = length * 0.25; d <= length * 0.95; d += 2)
        {
            var p = stand.At + back * d;
            // a roof lower than this is a kerb or a hut's edge; NaN (no roof, no ground) is no building
            if (survey.Roof(p) - survey.Ground(p) > 2 && !hangars.Any(h => SiteGeometry.Contains(h.Outline, p))) under++;
        }
        return under >= 2;   // one sample is the raster's edge
    }

    /// <summary>
    /// Fills <see cref="SiteStand.Excludes"/>: two stands whose aircraft would touch, body or wings, are never used together
    /// (positions painted over one another for different types).
    /// </summary>
    public static void FindOverlaps(IReadOnlyList<SiteStand> stands)
    {
        // body and wings, each a box along the heading; the wings a little short, as drawn positions are not exact
        static (SitePoint At, AirportPlanner.Size Size)[] Boxes(SiteStand s)
        {
            double length = LengthOf(s.Size), span = Of(s.Size).Span;
            var back = SitePoint.Dir(s.Heading + 180);
            return
            [
                (s.At, new(length * 0.12, length * 0.88, length * 0.1, 0)),
                (s.At + back * (length * 0.35), new(length * 0.1, length * 0.12, span - 2 * Tolerance, 0)),
            ];
        }
        for (int i = 0; i < stands.Count; i++)
            for (int j = 0; j < i; j++)
            {
                var (a, b) = (stands[i], stands[j]);
                if (a.At.DistanceTo(b.At) > 170) continue;
                if (!SameStand(a.Ref, b.Ref) && !Boxes(a).Any(p => Boxes(b).Any(q =>
                        AirportPlanner.Overlap(p.At.X, p.At.Y, a.Heading, p.Size, q.At.X, q.At.Y, b.Heading, q.Size)))) continue;
                (a.Excludes ??= new()).Add(b.Id);
                (b.Excludes ??= new()).Add(a.Id);
            }
        foreach (var s in stands) s.Excludes?.Sort(AirportPlanner.RefOrder.Instance);
    }

    /// <summary>"14", "14L", "14R": one stand, painted for several aircraft.</summary>
    public static bool SameStand(string a, string b)
    {
        static string Base(string r) { int n = r.Length; while (n > 0 && char.IsLetter(r[n - 1])) n--; return r[..n]; }
        string x = Base(a), y = Base(b);
        return x.Length > 0 && x == y && a != b;
    }

    /// <summary>How far a nose stop may be from a terminal's wall to be boarded from it, m, and how far off facing it.</summary>
    public const double ContactReach = 60, ContactTurn = 100;

    /// <summary>The terminal a stand stands at, null when it is a remote one.</summary>
    public static SiteTerminal? ContactOf(SitePoint stop, double heading, IReadOnlyList<SiteTerminal> terminals)
    {
        SiteTerminal? best = null;
        double reach = ContactReach;
        foreach (var t in terminals)
        {
            var (at, _, d) = SiteGeometry.NearestOnRing(t.Outline.Outer, stop);
            if (d >= reach || d > 1 && SiteGeometry.AngleBetween(heading, stop.HeadingTo(at)) > ContactTurn) continue;
            (best, reach) = (t, d);
        }
        return best;
    }

    /// <summary>From a wall to the nose wheel of an aircraft parked nose in, m.</summary>
    public const double NoseWheelOff = 15;

    /// <summary>
    /// Stands side by side along the walls of a terminal that face the apron, where none is mapped: as many of the airport's usual size as
    /// fit each wall, in the order one meets them walking round it. <paramref name="apron"/> says where an aircraft may stand.
    /// </summary>
    public static List<(SitePoint At, double Heading)> AlongTerminal(SiteTerminal terminal, AircraftCode size, Func<SitePoint, bool> apron, IReadOnlyList<SiteStand> mapped)
    {
        var (span, clearance) = Of(size);
        double pitch = span + clearance;
        double depth = size <= AircraftCode.B ? 25 : size == AircraftCode.C ? 45 : 75;
        var ring = Walls(terminal.Outline.Outer, 4);
        var found = new List<(SitePoint At, double Heading)>();
        for (int i = 0; i < ring.Count; i++)
        {
            var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
            double length = a.DistanceTo(b);
            int n = (int)((length + clearance) / pitch);
            // a short terminal still has a stand in front of it
            if (n == 0 && length >= 15) n = 1;
            double outward = SiteGeometry.OutwardHeading(ring, i);
            var dir = (b - a) * (1 / Math.Max(length, 1e-9));
            var off = SitePoint.Dir(outward);
            for (int k = 0; k < n; k++)
            {
                var wall = a + dir * (length / 2 + (k - (n - 1) / 2.0) * pitch);
                var stop = wall + off * NoseWheelOff;
                var side = dir * (span / 2);
                var body = new[] { stop, stop + off * (depth / 2) + side, stop + off * (depth / 2) - side, stop + off * depth };
                if (!body.All(apron)) continue;
                if (body.Any(p => SiteGeometry.InRing(ring, p))) continue;
                double keep = pitch - 1;
                if (found.Any(f => f.At.DistanceTo(stop) < keep || (f.At + SitePoint.Dir(f.Heading + 180) * (depth / 2)).DistanceTo(stop + off * (depth / 2)) < keep)) continue;
                if (mapped.Any(m => m.At.DistanceTo(stop) < pitch)) continue;
                found.Add((stop, SiteGeometry.Normalize(outward + 180)));
            }
        }
        return found;
    }

    /// <summary>An outline with its small steps and bays smoothed out (Douglas-Peucker), so a wall is one edge.</summary>
    public static List<SitePoint> Walls(IReadOnlyList<SitePoint> ring, double tolerance)
    {
        // cut at the two points farthest apart from the first, then each half
        int far = 0;
        for (int i = 1; i < ring.Count; i++) if (ring[i].DistanceTo(ring[0]) > ring[far].DistanceTo(ring[0])) far = i;
        var half1 = Simplify(ring.Take(far + 1).ToList(), tolerance);
        var half2 = Simplify(ring.Skip(far).Append(ring[0]).ToList(), tolerance);
        var walls = half1.Take(half1.Count - 1).Concat(half2.Take(half2.Count - 1)).ToList();
        return walls.Count >= 3 ? walls : ring.ToList();
    }

    /// <summary>A line without the points that lie on it to within a tolerance.</summary>
    public static List<SitePoint> Simplify(List<SitePoint> line, double tolerance)
    {
        if (line.Count < 3) return line;
        int worst = 0;
        double max = tolerance;
        for (int i = 1; i < line.Count - 1; i++)
        {
            double d = SiteGeometry.Project(line[i], line[0], line[^1]).At.DistanceTo(line[i]);
            if (d > max) (max, worst) = (d, i);
        }
        if (worst == 0) return [line[0], line[^1]];
        var left = Simplify(line.Take(worst + 1).ToList(), tolerance);
        return left.Take(left.Count - 1).Concat(Simplify(line.Skip(worst).ToList(), tolerance)).ToList();
    }

    // ---- gates ----------------------------------------------------------------------------------

    /// <summary>The digits of a ref ("A58" and "58" are gate and stand 58); empty when it has none.</summary>
    public static string NumberOf(string reference)
    {
        int i = 0;
        while (i < reference.Length && !char.IsDigit(reference[i])) i++;
        int j = i;
        while (j < reference.Length && char.IsDigit(reference[j])) j++;
        return reference[i..j].TrimStart('0');
    }

    /// <summary>How far a mapped gate may be from the stand it boards, m; less when nothing in the names links them.</summary>
    private const double SameNumberReach = 120, NearReach = 70;

    /// <summary>
    /// The gates: mapped ones moved to the wall by their stand (same number first, else the nearest free contact stand; none is a bus
    /// gate); then one for every contact stand left without, named as its stand, or numbered walking round the terminal from its kerb.
    /// </summary>
    public static List<SiteGate> Gates(IEnumerable<AirportFeature> features, IReadOnlyList<SiteTerminal> terminals, IReadOnlyList<SiteStand> stands,
        IReadOnlyList<SiteKerb> kerbs)
    {
        var gates = new List<SiteGate>();
        if (terminals.Count == 0) return gates;
        var free = stands.Where(s => s.Kind == StandKind.Contact).ToList();
        var mapped = new List<(AirportFeature F, SiteTerminal T, SitePoint At)>();
        foreach (var f in features.Where(f => f.Is("aeroway", "gate")))
        {
            var p = f.IsNode ? f.Points[0] : SiteGeometry.Centroid(f.Points);
            var t = terminals.OrderBy(t => SiteGeometry.Contains(t.Outline, p) ? 0 : SiteGeometry.NearestOnRing(t.Outline.Outer, p).Distance).First();
            if (!SiteGeometry.Contains(t.Outline, p) && SiteGeometry.NearestOnRing(t.Outline.Outer, p).Distance > 60) continue;
            mapped.Add((f, t, p));
        }
        mapped = mapped.OrderBy(m => m.F.Tag("ref"), AirportPlanner.RefOrder.Instance).ThenBy(m => m.F.Source, StringComparer.Ordinal).ToList();
        var stand = new SiteStand?[mapped.Count];
        for (int pass = 0; pass < 3; pass++)
            foreach (var (s, i, _) in free.SelectMany(s => mapped.Select((m, i) => (S: s, I: i, D: s.At.DistanceTo(m.At))))
                         .Where(x => pass switch
                         {
                             0 => x.S.Ref.Length > 0 && x.S.Ref == mapped[x.I].F.Tag("ref") && x.D < SameNumberReach && InSight(x.S, mapped[x.I].T, terminals),
                             1 => NumberOf(x.S.Ref).Length > 0 && NumberOf(x.S.Ref) == NumberOf(mapped[x.I].F.Tag("ref")) && x.D < SameNumberReach && InSight(x.S, mapped[x.I].T, terminals),
                             _ => x.D < NearReach && InSight(x.S, mapped[x.I].T, terminals),
                         })
                         .OrderBy(x => x.D).ThenBy(x => x.S.Id, StringComparer.Ordinal).ToList())
                if (stand[i] == null && free.Contains(s)) { stand[i] = s; free.Remove(s); }
        for (int i = 0; i < mapped.Count; i++)
        {
            var (f, t, p) = mapped[i];
            var gate = new SiteGate
            {
                Ref = f.Tag("ref"), Provenance = Provenance.Mapped, Source = f.Source, Terminal = t.Id, Stand = stand[i]?.Id,
                Level = Levels(f.Tag("level")).FirstOrDefault(),
            };
            OnWall(gate, t, stand[i]?.At ?? p);
            if (stand[i] != null) gate.MarkInferred(nameof(SiteGate.Stand));
            gates.Add(gate);
        }

        // contact stands without a gate; alternates of a served stand share its gate
        var served = stands.Where(s => gates.Any(g => g.Stand == s.Id)).ToList();
        free.RemoveAll(s => served.Any(o => SameStand(s.Ref, o.Ref)));
        foreach (var t in terminals)
        {
            var mine = free.Where(s => s.Terminal == t.Id).ToList();
            if (mine.Count == 0) continue;
            double start = kerbs.FirstOrDefault(k => k.Terminal == t.Id) is { } kerb ? Around(t, kerb.Line[kerb.Line.Count / 2]) : 0;
            double total = SiteGeometry.Length(t.Outline.Outer) + t.Outline.Outer[^1].DistanceTo(t.Outline.Outer[0]);
            int next = 1;
            // clockwise: the outline is anticlockwise
            foreach (var s in mine.OrderBy(s => (start - Around(t, s.At) + 2 * total) % total).ThenBy(s => s.Id, StringComparer.Ordinal))
            {
                if (gates.Any(g => g.Stand != null && g.Provenance == Provenance.Inferred && stands.First(x => x.Id == g.Stand) is var o && SameStand(s.Ref, o.Ref))) continue;
                string name = s.Ref;
                if (name.Length == 0)
                {
                    while (gates.Any(g => NumberOf(g.Ref) == next.ToString(System.Globalization.CultureInfo.InvariantCulture))) next++;
                    name = (next++).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }
                var gate = new SiteGate { Ref = name, Provenance = Provenance.Inferred, Terminal = t.Id, Stand = s.Id, Level = 0 };
                OnWall(gate, t, s.At);
                gates.Add(gate);
            }
        }
        // passenger stands away from the terminal are boarded by bus: a bus gate for every four, where no mapped gate is one
        var remote = stands.Where(s => s is { Kind: StandKind.Remote, Use: ApronUse.Passenger }).ToList();
        if (remote.Count > 0 && gates.Count > 0 && gates.All(g => g.Stand != null))
        {
            var home = terminals.First(t => t.Id == gates[0].Terminal);
            var near = remote.OrderBy(s => SiteGeometry.NearestOnRing(home.Outline.Outer, s.At).Distance).ThenBy(s => s.Id, StringComparer.Ordinal).First();
            int count = Math.Clamp((remote.Count + 3) / 4, 1, 8);
            for (int k = 0; k < count; k++)
            {
                var gate = new SiteGate { Ref = $"B{k + 1}", Provenance = Provenance.Inferred, Terminal = home.Id };
                OnWall(gate, home, near.At);
                gate.At += SitePoint.Dir(gate.Facing + 90) * ((k - (count - 1) / 2.0) * 4);
                gates.Add(gate);
            }
        }
        SiteIds.Assign(gates, "gate");
        return gates;
    }

    /// <summary>Whether a stand could board at a terminal: no other terminal between the aircraft and its wall.</summary>
    private static bool InSight(SiteStand stand, SiteTerminal t, IReadOnlyList<SiteTerminal> terminals)
    {
        var wall = SiteGeometry.NearestOnRing(t.Outline.Outer, stand.At).At;
        double d = wall.DistanceTo(stand.At);
        if (d < 2) return true;
        var end = stand.At + (wall - stand.At) * ((d - 1) / d);   // terminals drawn wall to wall
        return !terminals.Any(o => o != t && SiteGeometry.Crosses(o.Outline, stand.At, end));
    }

    private static void OnWall(SiteGate gate, SiteTerminal t, SitePoint toward)
    {
        var (at, edge, _) = SiteGeometry.NearestOnRing(t.Outline.Outer, toward);
        gate.At = at;
        gate.Facing = SiteGeometry.OutwardHeading(t.Outline.Outer, edge);
    }

    /// <summary>How far round the outline the wall nearest a point is, m.</summary>
    private static double Around(SiteTerminal t, SitePoint p)
    {
        var ring = t.Outline.Outer;
        var (at, edge, _) = SiteGeometry.NearestOnRing(ring, p);
        double sum = 0;
        for (int i = 0; i < edge; i++) sum += ring[i].DistanceTo(ring[i + 1]);
        return sum + ring[edge].DistanceTo(at);
    }

    /// <summary>OSM's <c>level</c>: "1", "0;1", "-1-2" (a range).</summary>
    public static List<double> Levels(string tag)
    {
        var list = new List<double>();
        foreach (string part in tag.Split(';', ',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            int dash = part.IndexOf('-', 1);
            if (Parse(part) is { } one) list.Add(one);
            else if (dash > 0 && Parse(part[..dash]) is { } a && Parse(part[(dash + 1)..]) is { } b)
                for (double v = a; v <= b && list.Count < 30; v++) list.Add(v);
        }
        return list.Distinct().Order().ToList();

        static double? Parse(string s) =>
            double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : null;
    }

    // ---- jet bridges ----------------------------------------------------------------------------

    /// <summary>How far a mapped bridge's cab may be from the line its stand's aircraft stands on, m.</summary>
    private const double CabReach = 45;

    /// <summary>The bridges somebody drew, each from the wall to its cab.</summary>
    private static IEnumerable<(AirportFeature Feature, List<SitePoint> Line)> MappedBridges(IEnumerable<AirportFeature> features, IReadOnlyList<SiteTerminal> terminals)
    {
        if (terminals.Count == 0) yield break;
        double Wall(SitePoint p) => terminals.Min(t => SiteGeometry.Contains(t.Outline, p) ? 0 : SiteGeometry.NearestOnRing(t.Outline.Outer, p).Distance);
        foreach (var f in features.Where(f => f.Is("aeroway", "jet_bridge") && f.Points.Count >= 2 && !f.Closed).OrderBy(f => f.Source, StringComparer.Ordinal))
            yield return (f, Wall(f.Points[0]) <= Wall(f.Points[^1]) ? f.Points.ToList() : f.Points.AsEnumerable().Reverse().ToList());
    }

    /// <summary>
    /// A cab from this far to the left of a stand's line is at the aircraft's door, m: nearer it is drawn across the nose, farther it waits.
    /// At the door it says where the nose wheel stops, if that is this much short of the painted line's end (a few metres are the drawing's, and the bridge goes them).
    /// </summary>
    private const double CabFrom = 1, CabTo = 10, StopFrom = 6, StopTo = 25;

    /// <summary>
    /// Where a mapped bridge shows how the aircraft of its stand stands (#3346). The front door is on the left, level with the nose wheel to a
    /// metre or two. So a line painted on toward the wall ends at a cab that is at the door; and a line between two taxiways, whose nose end nothing
    /// tells (<see cref="NoseLast"/>), is rolled along with the cab to the left and stopped at beside it, though the bridge waits.
    /// </summary>
    /// <param name="drawn">A stand's whole line as it is mapped.</param>
    /// <returns>The terminal each stand with a bridge is boarded from.</returns>
    public static Dictionary<SiteStand, SiteTerminal> StopAtBridges(IEnumerable<AirportFeature> features, IReadOnlyList<SiteTerminal> terminals, Dictionary<SiteStand, List<SitePoint>> leadIns,
        IReadOnlyDictionary<SiteStand, IReadOnlyList<SitePoint>> drawn)
    {
        var cabs = new Dictionary<SiteStand, List<(SitePoint Cab, double Facing, SiteTerminal At)>>();
        foreach (var (f, line) in MappedBridges(features, terminals))
        {
            string number = NumberOf(f.Tag("ref"));
            var stand = drawn.Select(d => (Stand: d.Key, Off: SiteGeometry.NearestOnLine(d.Value, line[^1]).Distance)).Where(s => s.Off < CabReach)
                .OrderBy(s => number.Length > 0 && NumberOf(s.Stand.Ref) == number ? 0 : 1).ThenBy(s => s.Off).ThenBy(s => s.Stand.Source, StringComparer.Ordinal).Select(s => s.Stand).FirstOrDefault();
            if (stand == null) continue;
            var home = terminals.MinBy(t => SiteGeometry.Contains(t.Outline, line[0]) ? 0 : SiteGeometry.NearestOnRing(t.Outline.Outer, line[0]).Distance)!;
            if (!cabs.TryGetValue(stand, out var its)) cabs[stand] = its = [];
            its.Add((line[^1], line[^2].HeadingTo(line[^1]), home));
        }
        foreach (var (s, its) in cabs)
        {
            var (cab, facing, _) = its.MinBy(c => SiteGeometry.NearestOnLine(drawn[s], c.Cab).Distance);
            var way = leadIns[s];
            if (s.IsInferred(nameof(SiteStand.Heading)))
            {
                way = drawn[s].ToList();
                double Turned(List<SitePoint> l)
                {
                    var to = UpTo(l, cab);
                    if (to.Count < 2) return 360;
                    // at the door the cab faces the aircraft's side; one that waits is only on that side
                    double ahead = HeadingAtEnd(to);
                    return SiteGeometry.AngleBetween(ahead + 90, to[^1].DistanceTo(cab) < CabTo ? facing : cab.HeadingTo(to[^1]));
                }
                var back = way.AsEnumerable().Reverse().ToList();
                if (Turned(back) < Turned(way)) way = back;
                if (Turned(way) > 60) continue;
                way = UpTo(way, cab);
            }
            else
            {
                var to = UpTo(way, cab);
                var d = cab - to[^1];
                double left = -SiteGeometry.Dot(d, SitePoint.Dir(s.Heading + 90)), off = to[^1].DistanceTo(way[^1]);
                if (to.Count < 2 || left is < CabFrom or > CabTo || off is < StopFrom or > StopTo) continue;
                way = to;
            }
            if (SiteGeometry.Length(way) < AirportPlanner.MinLeadIn) continue;
            leadIns[s] = way;
            s.At = way[^1];
            s.Heading = HeadingAtEnd(way);
        }
        return cabs.ToDictionary(c => c.Key, c => c.Value[0].At);

        // a line up to where it passes a point
        static List<SitePoint> UpTo(List<SitePoint> line, SitePoint p)
        {
            int best = 0;
            var at = line[0];
            double near = double.MaxValue;
            for (int i = 1; i < line.Count; i++)
                if (SiteGeometry.Project(p, line[i - 1], line[i]).At is var q && q.DistanceTo(p) is var d && d < near) (near, best, at) = (d, i, q);
            var to = line.Take(best).ToList();
            if (to.Count == 0 || to[^1].DistanceTo(at) > 0.01) to.Add(at);
            return to;
        }
    }

    /// <summary>A big airport's terminal boards its contact stands by bridge even where nobody drew them: from this many stands of code C up.</summary>
    public const int BridgesFrom = 8;

    public static List<SiteJetBridge> JetBridges(IEnumerable<AirportFeature> features, IReadOnlyList<SiteTerminal> terminals, IReadOnlyList<SiteStand> stands,
        IReadOnlyList<SiteGate> gates)
    {
        var bridges = new List<SiteJetBridge>();
        foreach (var (f, line) in MappedBridges(features, terminals))
        {
            // the aircraft stands behind its nose wheel: its door is within the first 20 m of the body
            double Off(SiteStand s) => SiteGeometry.Project(line[^1], s.At, s.At + SitePoint.Dir(s.Heading + 180) * 20).At.DistanceTo(line[^1]);
            string number = NumberOf(f.Tag("ref"));
            var stand = stands.Where(s => (s.Kind == StandKind.Contact || s.Size >= AircraftCode.B) && Off(s) < CabReach)
                .OrderBy(s => number.Length > 0 && NumberOf(s.Ref) == number ? 0 : 1).ThenBy(Off).ThenBy(s => s.Id, StringComparer.Ordinal).FirstOrDefault();
            if (stand == null) continue;
            var b = new SiteJetBridge { Ref = f.Tag("ref"), Source = f.Source, Root = line[0], Line = line, Stand = stand.Id, Gate = GateOf(stand) };
            b.MarkInferred(nameof(SiteJetBridge.Stand));
            bridges.Add(b);
        }
        if (bridges.Count == 0)
        {
            var big = stands.Where(s => s is { Kind: StandKind.Contact, Size: >= AircraftCode.C }).ToList();
            if (big.Count >= BridgesFrom)
                foreach (var s in big)
                    if (gates.FirstOrDefault(g => g.Stand == s.Id) is { } g)
                        bridges.Add(new() { Ref = g.Ref, Provenance = Provenance.Inferred, Root = g.At, Stand = s.Id, Gate = g.Id });
        }
        SiteIds.Assign(bridges, "bridge");
        return bridges;

        string? GateOf(SiteStand s) => (gates.FirstOrDefault(g => g.Stand == s.Id)
            ?? gates.FirstOrDefault(g => g.Stand != null && stands.First(x => x.Id == g.Stand) is var o && SameStand(o.Ref, s.Ref)))?.Id;
    }
}

/// <summary>Stable unique ids: the ref, else the source, else a number in the list's order.</summary>
internal static class SiteIds
{
    public static void Assign<T>(IReadOnlyList<T> records, string kind) where T : SiteRecord
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < records.Count; i++)
        {
            var r = records[i];
            string id = r.Ref.Length > 0 ? r.Ref : r.Source ?? $"{kind}-{i + 1}";
            for (int k = 2; !used.Add(id); k++) id = $"{(r.Ref.Length > 0 ? r.Ref : r.Source ?? kind)}#{k}";
            r.Id = id;
        }
    }
}
