using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Airfield;
using UnitSport.Airports.Fleet;
using UnitSport.Airports.Flights;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>Where a vehicle of the airport waits, in the airport's plane, and which part of the aprons it serves first.</summary>
public readonly record struct RampPlace(RampVehicle Vehicle, RampPose Pose, int Area)
{
    public RampBox Box => RampSlot.BoxAt(Vehicle, Pose);
}

/// <summary>
/// The vehicles an airport's turnarounds share (#2818): as many of each kind as its day's flights need at one time and a few spare, parked in rows
/// (<see cref="RampRows"/>), and which of them serves which flight. A pure function of the network and the day's flights, so every peer has the same.
/// </summary>
public sealed class RampPool
{
    /// <summary>An aircraft's stay as the flights say it: which kinds it needs, how many, and when.</summary>
    /// <param name="Key">The flight that brought it, or a lone departure.</param>
    /// <param name="Busy">For each kind how many, and from when to when they are gone from their places, seconds of the flights' clock.</param>
    public sealed record Call(string Key, SiteStand Stand, double From, double To, List<(RampVehicle Kind, int Count, List<(double From, double To)> Busy)> Busy);

    /// <summary>On its way there and back again, and a little late, s; a tug's push besides; jobs nearer to each other than the last are one.</summary>
    private const double Drive = 300, Pushes = 240, Together = 1500;
    /// <summary>A day begins at three, when hardly anybody flies; those who stay over night came so much sooner, s.</summary>
    private const double DayBegins = 3 * 3600, Evening = 6 * 3600;
    /// <summary>Turnarounds at one time that one part of the aprons has, about.</summary>
    private const double PerArea = 7;
    private const int AreasMost = 5;
    /// <summary>Further off than this none is sent for, m.</summary>
    private const float Reach = 800;

    public IReadOnlyList<RampPlace> Places => _places;
    private readonly List<RampPlace> _places = [];
    /// <summary>
    /// The places of the vehicles that nobody plans and anybody may drive (#3163), as the kinds whose room they take: the same every day, for they come before the rows.
    /// A van's is the baggage tractor's, which stands there without its carts.
    /// </summary>
    public IReadOnlyList<RampPlace> Spare => _spare;
    private readonly List<RampPlace> _spare = [];
    public static readonly RampVehicle[] SpareKinds = [RampVehicle.FireEngine, RampVehicle.Plough, RampVehicle.FollowMe, RampVehicle.CrewVan];
    /// <summary>Where the security car waits (#3264), beside those; null where there is no room for it.</summary>
    public RampPose? Security { get; private set; }
    /// <summary>What stands in rows, the planned ones and the spare ones.</summary>
    public IEnumerable<RampBox> Boxes => _boxes;
    private readonly Dictionary<string, (Call Of, List<int> Places)> _given = new(StringComparer.Ordinal);
    /// <summary>Of each kind how many the flights need at one time, all parts added up, with the spare ones.</summary>
    public readonly SortedDictionary<RampVehicle, int> Wanted = [];
    public int Calls => _given.Count;
    /// <summary>How many places for rows were looked at closely: what planning takes its time for.</summary>
    public int Tried { get; private set; }

    private readonly ServiceRoads _roads;
    private readonly List<RampBox> _boxes = [];

    private RampPool(ServiceRoads roads) => _roads = roads;

    /// <summary>The second the day of a moment begins.</summary>
    public static double DayOf(double now) => Math.Floor((now - DayBegins) / 86400) * 86400 + DayBegins;

    /// <param name="roads">Its own: the rows are shut in it, and one asks at a time.</param>
    /// <param name="flights">From nine hours before the day to six after it, or more.</param>
    /// <param name="solid">What else stands on the apron: the jet bridges.</param>
    /// <param name="buses">The buses, none planned: they have fewer places to choose from, so theirs come first, and no row stands where one of them would not get through.</param>
    public static RampPool Of(ServiceRoads roads, IReadOnlyList<Flight> flights, double day, Func<SiteStand, RampStand> gives, IReadOnlyList<(SitePoint At, double Heading, float Half, float Across)>? solid = null, ApronBuses? buses = null)
    {
        var pool = new RampPool(roads);
        buses?.Clear();
        var ground = buses?.Ground();
        if (ground is { } g) roads.Block(g.Parked);
        var rows = new RampRows(roads, solid ?? [], ground?.Kept ?? [], buses);
        // by a fire station, else where most aircraft stand, else at the edge of the aprons
        if (roads.Site.Stands.Count > 0)
        {
            var left = SpareKinds.ToList();
            foreach (var by in AirfieldPlan.Of(roads.Site).FireStations.Select(f => ServiceRoads.Pose(f.At, 0).At).Concat(Middle(roads.Site)))
            {
                if (left.Count == 0) break;
                foreach (var p in rows.Lay([.. left], by)) { pool._spare.Add(p); left.Remove(p.Vehicle); }
            }
            pool._boxes.AddRange(pool._spare.Select(p => p.Box));
            foreach (var by in pool._spare.Select(p => p.Pose.At).Take(1).Concat(Middle(roads.Site)))
                if (rows.Lay([RampVehicle.SecurityCar], by) is { Count: > 0 } laid) { pool.Security = laid[0].Pose; pool._boxes.Add(laid[0].Box); break; }
        }
        var calls = CallsOf(roads.Site, flights, day, gives);
        if (calls.Count == 0) return pool;
        var areas = Areas(calls);
        var need = new List<(int Area, List<RampVehicle> Kinds, Vector2 Near)>();
        for (int a = 0; a < areas.Count; a++)
        {
            var mine = calls.Where(c => AreaOf(areas, c.Stand) == a).ToList();
            var kinds = new List<RampVehicle>();
            foreach (var (kind, n) in Need(mine))
            {
                int all = n >= 4 ? n + 1 : n;
                pool.Wanted[kind] = pool.Wanted.GetValueOrDefault(kind) + all;
                kinds.AddRange(Enumerable.Repeat(kind, all));
            }
            need.Add((a, kinds, areas[a]));
        }
        foreach (var (a, kinds, near) in need) foreach (var p in rows.Lay(kinds, near)) pool._places.Add(new RampPlace(p.Vehicle, p.Pose, a));
        pool.Tried = rows.Tried;
        pool._boxes.InsertRange(0, pool._places.Select(p => p.Box));   // (by their numbers, then the spare ones)
        pool.Give(calls, areas);
        return pool;
    }

    /// <summary>The stand in the middle of them all, and the one furthest from there.</summary>
    private static Vector2[] Middle(AirportSite site)
    {
        var all = site.Stands.Select(s => ServiceRoads.Pose(s.At, 0).At).ToList();
        var mean = all.Aggregate(Vector2.Zero, (a, b) => a + b) / all.Count;
        var by = all.OrderBy(a => (int)a.DistanceTo(mean)).ThenBy(a => a.X).ThenBy(a => a.Y).ToList();
        return [by[0], by[^1]];
    }

    // ---- what the day needs ---------------------------------------------------------------------------

    /// <summary>The day's stays, by when they begin.</summary>
    public static List<Call> CallsOf(AirportSite site, IReadOnlyList<Flight> flights, double day, Func<SiteStand, RampStand> gives)
    {
        var byId = new Dictionary<string, Flight>(StringComparer.Ordinal);
        foreach (var f in flights) byId.TryAdd(f.Id, f);
        var stands = site.Stands.Where(s => s.Use is ApronUse.Passenger or ApronUse.Cargo).GroupBy(s => s.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        // seen alike by whoever asks at any hour of the day
        bool Today(Flight f) => RampVisit.Seconds(f.Blocks) is var t && t >= day - Evening && t < day + 86400;
        Flight? Other(Flight f) => f.Turn is { } id && byId.TryGetValue(id, out var o) && !o.Cancelled ? o : null;
        var calls = new List<Call>();
        foreach (var f in byId.Values)
        {
            if (f.Cancelled || f.Stand is not { } id || !stands.TryGetValue(id, out var stand) || !Today(f)) continue;
            var other = Other(f);
            Flight? arrives, leaves;
            if (f.Arrives) (arrives, leaves) = (f, other is { } o && RampVisit.Seconds(o.Blocks) < day + 86400 + Evening ? o : null);
            else if (other == null || !Today(other)) (arrives, leaves) = (null, f);
            else continue;
            var type = AircraftTypes.For(f.Aircraft);
            var stand_ = gives(stand);
            if (RampVisit.Of(arrives, leaves, type, arrives == null ? RampVisit.Seconds(f.Blocks) - 3600 : null) is not { } visit) continue;
            var layout = RampLayout.Of(type, stand_);
            var fleet = RampYard.Fleet((AircraftCode)(int)type.Size, stand_);
            var busy = new List<(RampVehicle, int, List<(double, double)>)>();
            foreach (var g in RampTimes.Of(visit.Stay, layout).Where(j => double.IsFinite(j.To)).GroupBy(j => layout.For(j.Task)!.Vehicle).OrderBy(g => g.Key))
            {
                int have = fleet.Count(v => v == g.Key);
                if (have == 0) continue;
                var spans = new List<(double From, double To)>();
                foreach (var j in g.OrderBy(j => j.From).ThenBy(j => j.To))
                {
                    double from = visit.Zero + j.From - Drive, to = visit.Zero + j.To + Drive + (j.Task == RampTask.Push ? Pushes : 0);
                    if (spans.Count > 0 && from < spans[^1].To + Together) spans[^1] = (spans[^1].From, Math.Max(spans[^1].To, to));
                    else spans.Add((from, to));
                }
                busy.Add((g.Key, Math.Min(have, g.Select(j => j.Task).Distinct().Count()), spans));
            }
            if (busy.Count > 0) calls.Add(new Call(f.Id, stand, busy.Min(b => b.Item3[0].Item1), busy.Max(b => b.Item3[^1].Item2), busy));
        }
        calls.Sort((a, b) => a.From != b.From ? a.From.CompareTo(b.From) : string.CompareOrdinal(a.Key, b.Key));
        return calls;
    }

    private static bool Free(List<(double From, double To)> had, List<(double From, double To)> want)
    {
        foreach (var w in want) foreach (var h in had) if (w.From < h.To && w.To > h.From) return false;
        return true;
    }

    /// <summary>How many of each kind stays need at one time: each takes the first that is there.</summary>
    public static SortedDictionary<RampVehicle, int> Need(IEnumerable<Call> calls)
    {
        var cars = new SortedDictionary<RampVehicle, List<List<(double, double)>>>();
        foreach (var c in calls)
            foreach (var (kind, count, busy) in c.Busy)
            {
                if (!cars.TryGetValue(kind, out var all)) cars[kind] = all = [];
                for (int n = 0, i = 0; n < count; i++)
                {
                    if (i == all.Count) all.Add([]);
                    if (!Free(all[i], busy)) continue;
                    all[i].AddRange(busy);
                    n++;
                }
            }
        var need = new SortedDictionary<RampVehicle, int>();
        foreach (var (kind, all) in cars) need[kind] = all.Count;
        return need;
    }

    /// <summary>The most turnarounds going on at one time; of an aircraft that stays long only its first and last three quarters of an hour.</summary>
    public static int AtOnce(IEnumerable<Call> calls)
    {
        var turns = new List<(double At, int By)>();
        foreach (var c in calls)
        {
            void Add(double from, double to) { turns.Add((from, 1)); turns.Add((to, -1)); }
            if (c.To - c.From < 2 * 3600) Add(c.From, c.To);
            else { Add(c.From, c.From + 2700); Add(c.To - 2700, c.To); }
        }
        turns.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : a.By.CompareTo(b.By));
        int now = 0, most = 0;
        foreach (var (_, by) in turns) most = Math.Max(most, now += by);
        return most;
    }

    // ---- parts of the aprons ----------------------------------------------------------------------------

    private static Vector2 At(SiteStand s) => ServiceRoads.Pose(s.At, 0).At;

    /// <summary>The middles of the parts: stands near each other, those with more flights counting more.</summary>
    private static List<Vector2> Areas(List<Call> calls)
    {
        var used = calls.GroupBy(c => c.Stand.Id, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => (At: At(g.First().Stand), Flights: g.Count())).ToList();
        int n = Math.Clamp((int)Math.Round(AtOnce(calls) / PerArea), 1, Math.Min(AreasMost, used.Count));
        var middles = new List<Vector2> { used.OrderByDescending(u => u.Flights).First().At };
        while (middles.Count < n) middles.Add(used.MaxBy(u => MathF.Round(middles.Min(m => m.DistanceTo(u.At)))).At);
        for (int round = 0; round < 12; round++)
            for (int i = 0; i < n; i++)
            {
                var (sum, count) = (Vector2.Zero, 0);
                foreach (var u in used) if (Nearest(middles, u.At) == i) { sum += u.At * u.Flights; count += u.Flights; }
                if (count > 0) middles[i] = sum / count;
            }
        return middles;
    }

    private static int Nearest(List<Vector2> middles, Vector2 at)
    {
        int best = 0;
        for (int i = 1; i < middles.Count; i++) if (middles[i].DistanceSquaredTo(at) < middles[best].DistanceSquaredTo(at)) best = i;
        return best;
    }

    private static int AreaOf(List<Vector2> middles, SiteStand s) => Nearest(middles, At(s));

    // ---- who serves whom --------------------------------------------------------------------------------

    /// <summary>To each stay the nearest that are free, of its own part first; who gets none makes do with what comes through a door.</summary>
    private void Give(List<Call> calls, List<Vector2> areas)
    {
        var had = new List<(double, double)>[_places.Count];
        for (int i = 0; i < had.Length; i++) had[i] = [];
        foreach (var c in calls)
        {
            var (at, area, mine) = (At(c.Stand), AreaOf(areas, c.Stand), new List<int>());
            foreach (var (kind, count, busy) in c.Busy)
                foreach (int i in Enumerable.Range(0, _places.Count).Where(i => _places[i].Vehicle == kind && _places[i].Pose.At.DistanceTo(at) < Reach && Free(had[i], busy))
                    .OrderBy(i => _places[i].Area == area ? 0 : 1).ThenBy(i => (int)_places[i].Pose.At.DistanceTo(at) / 8).ThenBy(i => i).Take(count))
                {
                    had[i].AddRange(busy);
                    mine.Add(i);
                }
            _given[c.Key] = (c, mine);
        }
    }

    /// <summary>The places of those that serve a stay, by the flight that brought it or by the one it leaves as; null: it is not in the day's plan.</summary>
    public IReadOnlyList<int>? For(string? arrives, string? leaves) =>
        arrives != null && _given.TryGetValue(arrives, out var a) ? a.Places : leaves != null && _given.TryGetValue(leaves, out var b) ? b.Places : null;

    /// <summary>Whether another day's plan has the same vehicles in the same places.</summary>
    public bool Same(RampPool o) => _places.SequenceEqual(o._places) && _spare.SequenceEqual(o._spare);

    // ---- from the rows to a stand ------------------------------------------------------------------------

    private readonly Dictionary<(string Stand, int Place), RampSlot?> _slots = new();

    /// <summary>
    /// What serves a stand, with their ways from the rows and back: each vehicle of the places given that finds one, and through the stand's door
    /// what else its aircraft needs. Any thread; one waits for the other.
    /// </summary>
    /// <returns>And of each its number among <see cref="Places"/>; −1: it is not of the pool.</returns>
    public (List<RampSlot> Slots, List<int> Places) SlotsFor(RampYard yard, AircraftType type, RampStand gives, string? arrives, string? leaves)
    {
        var slots = new List<RampSlot>();
        var places = new List<int>();
        var lacks = RampYard.Fleet((AircraftCode)(int)type.Size, gives);
        (Call Of, List<int> Places) given = default;
        if (arrives != null && _given.TryGetValue(arrives, out given) || leaves != null && _given.TryGetValue(leaves, out given))
        {
            // what it has no work for is not missing
            foreach (var kind in lacks.Distinct().ToList())
            {
                int needs = given.Of.Busy.Where(b => b.Kind == kind).Select(b => b.Count).FirstOrDefault();
                while (lacks.Count(v => v == kind) > needs) lacks.Remove(kind);
            }
            foreach (int i in given.Places)
            {
                if (!lacks.Contains(_places[i].Vehicle) || SlotOf(yard, i) is not { } slot) continue;
                lacks.Remove(slot.Vehicle);
                slots.Add(slot);
                places.Add(i);
            }
        }
        if (lacks.Count > 0 && yard.Gate is { } gate)
            foreach (var v in lacks) { slots.Add(RampSlot.Behind(v, gate)); places.Add(-1); }
        return (slots, places);
    }

    /// <summary>For the checks: which vehicles found no way to which stand, and why.</summary>
    public List<string> Lost { get; } = [];

    private RampSlot? SlotOf(RampYard yard, int place)
    {
        lock (_roads)
        {
            var key = (yard.Stand.Id, place);
            if (_slots.TryGetValue(key, out var had)) return had;
            return _slots[key] = Find();
        }

        RampSlot? Find()
        {
            var stop = ServiceRoads.Pose(yard.Stand.At, yard.Stand.Heading);
            var p = _places[place];
            if (DoorFor(yard) is not { } door) return No("no door");
            if (Way(place, p.Pose, Out(stop, door.Exit), true) is not { } go || Way(place, Out(stop, door.Entry), p.Pose, false) is not { } come) return No(_roads.Why);
            RampSlot? No(string why) { Lost.Add($"{yard.Stand.Id}: {p.Vehicle} {(int)p.Pose.At.DistanceTo(stop.At)} m off: {why}"); return null; }
            return new RampSlot(p.Vehicle, Into(stop, p.Pose), [.. go.Arcs], [.. come.Arcs], door.Exit, door.Entry);
        }
    }

    /// <summary>
    /// A stand's door: one that a vehicle from the nearest places gets to. Whichever asks first, on whichever peer, finds the same: the vehicles are solid, and
    /// their ways have to be the same for all.
    /// </summary>
    private RampDoor? DoorFor(RampYard yard)
    {
        var stop = ServiceRoads.Pose(yard.Stand.At, yard.Stand.Heading);
        var near = _places.Select((p, i) => (p.Pose.At, Far: (int)p.Pose.At.DistanceTo(stop.At), i)).OrderBy(p => p.Far).ThenBy(p => p.i).Take(12).Select(p => p.At).ToList();
        return yard.DoorBy((exit, entry) => near.Exists(n => _roads.Line(n, Out(stop, exit).At) != null && _roads.Line(Out(stop, entry).At, n) != null));
    }

    /// <summary>A drive of the vehicle of a place, clear of all the others that are parked; not one that takes longer than it has.</summary>
    private RampWay? Way(int place, RampPose from, RampPose to, bool leaves) =>
        RampRows.Way(_roads, RampKit.Of(_places[place].Vehicle), from, to, leaves, box =>
        {
            for (int i = 0; i < _boxes.Count; i++) if (i != place && _boxes[i].Touches(box, 0.15f)) return false;
            return true;
        }) is { } way && way.Seconds < Drive - 40 ? way : null;

    /// <summary>A pose of a frame in the airport's plane, and back.</summary>
    public static RampPose Out(in RampPose frame, in RampPose p) => new(frame.Move(p.At.Y, p.At.X).At, RampPose.Wrap(frame.Heading + p.Heading));
    public static RampPose Into(in RampPose frame, in RampPose p)
    {
        var d = p.At - frame.At;
        return new RampPose(new Vector2(d.Dot(frame.Right), d.Dot(frame.Ahead)), RampPose.Wrap(p.Heading - frame.Heading));
    }
}

/// <summary>
/// Rows of parked vehicles on an apron (#2818): kind beside kind, all looking the same way with their fronts in line, driven into from behind and out of
/// ahead. By a building's wall where there is room before one, never on a taxi lane or its strip, a stand, the line that leads to one, or before a gate.
/// </summary>
public sealed class RampRows
{
    /// <summary>Between two of a kind, between kinds; before a row and behind it to drive; m.</summary>
    private const float Beside = 0.8f, Kinds = 1.6f, Aisle = 11;
    /// <summary>As wide as one row gets, and narrower where that finds no room; so far off one looks; m.</summary>
    private static readonly float[] Widths = [36, 24, 15, 7];
    private const float Far = 520;

    /// <summary>A drive out of a row or into one: straight until it is clear of its neighbours, or where there is no room for that, as far as it must.</summary>
    /// <param name="clear">Whether a place on the way is free of what is parked.</param>
    public static RampWay? Way(ServiceRoads roads, RampSize s, RampPose from, RampPose to, bool leaves, Func<RampBox, bool> clear)
    {
        foreach (float straight in new[] { s.Front + s.Rear, (s.Front + s.Rear) * 0.6f })
        {
            if (roads.Way(s, from, to, leaves ? straight : 3, leaves ? 3 : straight, also: clear) is not { } way) continue;
            bool good = true;
            for (float d = 0; good && d < way.Length; d += 0.4f) good = clear(new RampBox(way.At(d), s.Rear, s.Front, s.WidthMost));
            if (good) return way;
        }
        return null;
    }

    private readonly ServiceRoads _roads;
    private readonly ApronBuses? _buses;
    /// <summary>Where nothing is parked, and where nobody drives to a row either.</summary>
    private readonly BoxGrid _kept = new();
    private readonly List<RampBox> _closed = [];
    private readonly List<(RampBox Row, RampBox Aisles)> _rows = [];
    private readonly List<(RampBox Box, RampPose Front, float Wide)> _lines = [];
    /// <summary>Where none got out and in: a narrower row does not either.</summary>
    private readonly List<RampPose> _failed = [];
    /// <summary>Places looked at whether one gets out and in again: what takes the time.</summary>
    public int Tried { get; private set; }
    private readonly List<(Vector2 A, Vector2 B)> _walls = [];
    private readonly List<RampPose> _hubs = [];

    /// <summary>Half of what an aircraft of a letter needs free beside the middle of a taxi lane: half its span and a margin (ICAO's taxilane to object), m.</summary>
    public static float HalfStrip(AircraftCode c) => Strips[Math.Clamp((int)c, 0, Strips.Length - 1)];
    private static readonly float[] Strips = [12, 16.5f, 22.5f, 33.5f, 40, 47.5f];

    /// <summary>What keeps its ground: the strips of taxi lanes and lead-in lines, stands' areas, the ground before gates.</summary>
    public static List<RampBox> Kept(AirportSite site)
    {
        var kept = new List<RampBox>();
        foreach (var e in site.Taxi.Edges)
        {
            if (e.Kind == TaxiEdgeKind.Runway) continue;
            float half = HalfStrip(e.Code);
            if (e.Kind == TaxiEdgeKind.LeadIn && site.Stands.Find(s => s.Node == e.A || s.Node == e.B) is { } stand)
                half = (float)AircraftTypes.All.Where(t => t.Size == RampYard.Largest(stand.Size).Size).Max(t => t.Span) / 2 + 2;
            var line = new List<SitePoint> { site.Taxi.Nodes[e.A].At };
            line.AddRange(e.Via);
            line.Add(site.Taxi.Nodes[e.B].At);
            for (int i = 0; i + 1 < line.Count; i++)
            {
                var (a, b) = (ServiceRoads.Pose(line[i], 0).At, ServiceRoads.Pose(line[i + 1], 0).At);
                if (a.DistanceTo(b) > 0.05f) kept.Add(new RampBox((a + b) / 2, (b - a).Normalized(), a.DistanceTo(b) / 2 + 2, half));
            }
        }
        foreach (var s in site.Stands) kept.Add(RampYard.RoomOf(s));
        return kept;
    }

    public RampRows(ServiceRoads roads, IReadOnlyList<(SitePoint At, double Heading, float Half, float Across)> solid, IReadOnlyList<RampBox> kept, ApronBuses? buses = null)
    {
        (_roads, _buses) = (roads, buses);
        foreach (var k in kept) _kept.Add(k);
        var site = roads.Site;
        foreach (var k in Kept(site)) _kept.Add(k);
        foreach (var g in site.Gates) _kept.Add(new RampBox(ServiceRoads.Pose(g.At, g.Facing), 1, 26, 16));
        foreach (var (at, heading, half, across) in solid)
        {
            var box = new RampBox(ServiceRoads.Pose(at, heading), half, half, across * 2);
            _kept.Add(box);
            _closed.Add(box);
        }
        foreach (var m in Airfield.AirfieldLights.MastsOf(site))
        {
            var box = new RampBox(ServiceRoads.Pose(m.At, m.Heading), 0.9f, 0.9f, 1.8f);
            _kept.Add(box);
            _closed.Add(box);
        }
        foreach (var outline in site.Terminals.Select(t => t.Outline).Concat(site.Buildings.Select(b => b.Outline)))
            for (int i = 0; i < outline.Outer.Count; i++)
            {
                var (a, b) = (ServiceRoads.Pose(outline.Outer[i], 0).At, ServiceRoads.Pose(outline.Outer[(i + 1) % outline.Outer.Count], 0).At);
                if (a.DistanceTo(b) >= 12) _walls.Add((a, b));
            }
        // behind the aircraft of every stand that flights use: there a vehicle must get to from its row
        foreach (var s in site.Stands.Where(s => s.Use is ApronUse.Passenger or ApronUse.Cargo).OrderBy(s => s.Id, StringComparer.Ordinal))
        {
            var p = ServiceRoads.Pose(s.At, s.Heading).Move(-RampYard.Largest(s.Size).Length - 14);
            _hubs.Add(new RampPose(p.At, RampPose.Wrap(p.Heading + MathF.PI / 2)));
        }
    }

    /// <summary>Boxes by the squares they may touch: a search asks for those near a place a hundred thousand times.</summary>
    private sealed class BoxGrid
    {
        private const float Square = 32, Gap = 1;
        private readonly Dictionary<(int, int), List<RampBox>> _in = new();
        private static readonly List<RampBox> None = [];

        public void Add(RampBox b)
        {
            for (int y = (int)MathF.Floor((b.At.Y - b.Reach - Gap) / Square); y <= (int)MathF.Floor((b.At.Y + b.Reach + Gap) / Square); y++)
                for (int x = (int)MathF.Floor((b.At.X - b.Reach - Gap) / Square); x <= (int)MathF.Floor((b.At.X + b.Reach + Gap) / Square); x++)
                {
                    // along a long lane only the squares it touches
                    if (!b.Touches(new RampBox(new Vector2((x + 0.5f) * Square, (y + 0.5f) * Square), Vector2.Down, Square / 2, Square / 2), Gap)) continue;
                    if (!_in.TryGetValue((x, y), out var l)) _in[(x, y)] = l = [];
                    l.Add(b);
                }
        }

        /// <summary>All that may touch a box, some more than once.</summary>
        public IEnumerable<RampBox> Near(RampBox b)
        {
            for (int y = (int)MathF.Floor((b.At.Y - b.Reach) / Square); y <= (int)MathF.Floor((b.At.Y + b.Reach) / Square); y++)
                for (int x = (int)MathF.Floor((b.At.X - b.Reach) / Square); x <= (int)MathF.Floor((b.At.X + b.Reach) / Square); x++)
                    foreach (var k in _in.GetValueOrDefault((x, y), None)) yield return k;
        }
    }

    private static float WallOff(Vector2 p, Vector2 a, Vector2 b)
    {
        var d = b - a;
        return p.DistanceTo(a + d * Math.Clamp((p - a).Dot(d) / d.LengthSquared(), 0, 1));
    }

    /// <summary>Rows for some vehicles about a place; those there is no room for are left out.</summary>
    public List<RampPlace> Lay(List<RampVehicle> kinds, Vector2 near)
    {
        var all = new List<RampPlace>();
        // as they stand beside each other: what lifts and pushes, the lorries, the vans; the trains, longer than all, by themselves
        static int Order(RampVehicle v) => v switch
        {
            RampVehicle.Tug => 0, RampVehicle.Gpu => 1, RampVehicle.BeltLoader => 2, RampVehicle.ContainerLoader => 3, RampVehicle.Refueller => 4, RampVehicle.Dispenser => 5,
            RampVehicle.Catering => 6, RampVehicle.Water => 7, RampVehicle.Lavatory => 8, RampVehicle.CrewVan => 9, RampVehicle.FollowMe or RampVehicle.SecurityCar => 10, RampVehicle.FireEngine => 11, RampVehicle.Plough => 12, RampVehicle.BagTrain => 20, _ => 21
        };
        var spots = Spots(near);
        foreach (var part in new[] { kinds.Where(k => Order(k) < 20), kinds.Where(k => Order(k) >= 20) })
        {
            var left = new Queue<RampVehicle>(part.OrderBy(Order));
            while (left.Count > 0)
            {
                var row = new List<(RampVehicle V, float X)>();
                float wide = 0;
                RampPose? at = null;
                foreach (float widest in Widths)
                {
                    int had = row.Count;
                    (row, wide) = Row(left, widest);
                    if (row.Count == had) continue;
                    if ((at = Place(row, wide, near, spots)) != null) break;
                }
                if (at is not { } first)
                {
                    // nor for the others of its kind
                    var none = left.Dequeue();
                    while (left.TryPeek(out var next) && next == none) left.Dequeue();
                    continue;
                }
                foreach (var (v, x) in row)
                {
                    left.Dequeue();
                    all.Add(new RampPlace(v, At(first, v, x, wide), 0));
                }
            }
        }
        return all;
    }

    /// <summary>The first of those left, side by side, and how wide they are.</summary>
    private static (List<(RampVehicle V, float X)> Row, float Wide) Row(IEnumerable<RampVehicle> left, float widest)
    {
        var row = new List<(RampVehicle V, float X)>();
        float wide = 0;
        foreach (var v in left)
        {
            float w = RampKit.Of(v).WidthMost, gap = row.Count == 0 ? 0 : row[^1].V == v ? Beside : Kinds;
            if (row.Count > 0 && wide + gap + w > widest) break;
            row.Add((v, wide + gap + w / 2));
            wide += gap + w;
        }
        return (row, wide);
    }

    /// <summary>A vehicle's place in a row whose front's middle is <paramref name="row"/>.</summary>
    private static RampPose At(in RampPose row, RampVehicle v, float x, float wide) => row.Move(-RampKit.Of(v).Front, x - wide / 2);

    private const float Grid = 6, ByWall = 120;
    /// <summary>Where a row may be, the best first: near, by a wall, as the wall runs or the stands do.</summary>
    private List<(int Worth, RampPose At)> Spots(Vector2 near)
    {
        var spots = new List<(int Worth, RampPose At)>();
        var stands = _roads.Site.Stands.Select(s => ServiceRoads.Pose(s.At, s.Heading)).OrderBy(s => (int)s.At.DistanceTo(near)).ThenBy(s => s.At.X).ThenBy(s => s.At.Y).Take(12).ToList();
        int n = (int)(Far / Grid);
        for (int y = -n; y <= n; y++)
            for (int x = -n; x <= n; x++)
            {
                // the same squares for every part of the aprons
                var at = new Vector2(MathF.Round(near.X / Grid) + x, MathF.Round(near.Y / Grid) + y) * Grid;
                float far = at.DistanceTo(near);
                if (far > Far || !_roads.Quiet(at)) continue;
                bool shut = false;
                foreach (var k in _kept.Near(new RampBox(at, Vector2.Down, 0, 0))) if (k.Has(at)) { shut = true; break; }
                if (shut) continue;
                float wall = ByWall, heading = 0;
                foreach (var (a, b) in _walls)
                    if (WallOff(at, a, b) is var off && off < wall - 0.01f) { wall = off; var d = b - a; heading = Terminal.PlanMath.Atan2(d.X, d.Y); }
                bool by = wall < ByWall;
                if (!by) heading = stands.Count > 0 ? stands.MinBy(s => (int)s.At.DistanceTo(at)).Heading : 0;
                for (int turn = 0; turn < 4; turn++)
                    spots.Add(((int)(far + (by ? wall / 2 : 90) + (turn % 2 == 0 ? 0 : 6)), new RampPose(at, RampPose.Wrap(heading + turn * MathF.PI / 2))));
            }
        spots.Sort((a, b) => a.Worth != b.Worth ? a.Worth.CompareTo(b.Worth) : a.At.At.X != b.At.At.X ? a.At.At.X.CompareTo(b.At.At.X) : a.At.At.Y != b.At.At.Y ? a.At.At.Y.CompareTo(b.At.At.Y) : a.At.Heading.CompareTo(b.At.Heading));
        return spots;
    }

    /// <summary>The first place, the best before, that has room, that one gets out of and in to, and that lets the buses through.</summary>
    private RampPose? Place(List<(RampVehicle V, float X)> row, float wide, Vector2 near, List<(int Worth, RampPose At)> spots)
    {
        float deep = row.Max(r => RampKit.Of(r.V) is var s ? s.Front + s.Tail : 0), high = row.Max(r => RampKit.Of(r.V).Height);
        int tried = 0;
        // in one line with a row that is there, or in a second one behind or before it
        var more = new List<(int Worth, RampPose Front)>();
        foreach (var (line, front, their) in _lines)
            foreach (var next in new[] { front.Move(0, (their + wide) / 2 + 2.1f), front.Move(0, -(their + wide) / 2 - 2.1f), front.Move(deep + Aisle + 1), front.Move(-line.Half * 2 - Aisle - 1) })
                more.Add(((int)next.At.DistanceTo(near) - 150, next));
        foreach (var front in more.OrderBy(m => m.Worth).Select(m => m.Front).Concat(spots.Select(s => s.At.Move(deep / 2))))
        {
            if (tried > 25) break;
            var body = new RampBox(front, deep, 0, wide);
            var aisles = new RampBox(front, deep + Aisle, Aisle, wide + 2);
            if (_failed.Any(f => f.At.DistanceSquaredTo(front.At) < 60 && f.Heading == front.Heading)) continue;
            if (!Good(body, aisles, front, deep, wide, high) || _roads.Cuts(body)) continue;
            tried++;
            Tried++;
            if (!Joined(row, front, wide) || _buses?.Lets([.. row.Select(r => RampSlot.BoxAt(r.V, At(front, r.V, r.X, wide)))]) == false) { _failed.Add(front); continue; }
            _rows.Add((body, aisles));
            _lines.Add((body, front, wide));
            // whoever drives by goes round it
            _roads.Keep([body]);
            return front;
        }
        return null;
    }

    private bool Good(in RampBox body, in RampBox aisles, in RampPose front, float deep, float wide, float high)
    {
        foreach (var (row, their) in _rows) if (row.Touches(aisles, 0.5f) || their.Touches(body, 0.5f)) return false;
        for (float y = 0; y <= deep + 0.1f; y += deep / MathF.Ceiling(deep / 3))
            for (float x = -wide / 2; x <= wide / 2 + 0.1f; x += MathF.Max(1, wide / 6))
                if (!_roads.Quiet(front.Move(-y, x).At)) return false;
        foreach (var k in _kept.Near(body)) if (k.Touches(body, 0.5f)) return false;
        foreach (var k in _closed) if (k.Touches(aisles, 0.5f)) return false;
        for (float x = -wide / 2; x <= wide / 2 + 0.1f; x += MathF.Max(1, wide / 6))
            for (float y = 3; y <= Aisle; y += 4)
                if (!_roads.Paved(front.Move(y, x).At) || !_roads.Paved(front.Move(-deep - y, x).At)) return false;
        if (_roads.Hits(body, high, 1.5f) != null || _roads.Hits(aisles, high, 0.4f) != null) return false;
        foreach (var (y, x) in new[] { (0f, -0.5f), (0f, 0f), (0f, 0.5f), (0.5f, -0.5f), (0.5f, 0.5f), (1f, -0.5f), (1f, 0f), (1f, 0.5f) })
            if (!Mapped(_roads.Site, front.Move(-y * deep, x * wide).At)) return false;
        return true;
    }

    /// <summary>Whether an apron is mapped here: beside a stand one also drives where the map has grass, but nothing is parked there.</summary>
    public static bool Mapped(AirportSite site, Vector2 at)
    {
        var p = new SitePoint(at.X, at.Y);
        foreach (var a in site.Aprons) if (SiteGeometry.Contains(a.Area, p)) return true;
        return false;
    }

    /// <summary>Whether those at its ends get out and in again.</summary>
    private bool Joined(List<(RampVehicle V, float X)> row, RampPose front, float wide)
    {
        var boxes = row.Select(r => RampSlot.BoxAt(r.V, At(front, r.V, r.X, wide))).ToList();
        var near = _hubs.OrderBy(h => (int)h.At.DistanceTo(front.At)).Take(3).ToList();
        foreach (int i in row.Count == 1 ? new[] { 0 } : [0, row.Count - 1])
        {
            var size = RampKit.Of(row[i].V);
            var p = At(front, row[i].V, row[i].X, wide);
            bool Clear(RampBox b)
            {
                for (int k = 0; k < boxes.Count; k++) if (k != i && boxes[k].Touches(b, 0.15f)) return false;
                foreach (var r in _rows) if (r.Row.Touches(b, 0.15f)) return false;
                return true;
            }
            if (!near.Any(h => Way(_roads, size, p, h, true, Clear) != null) || !near.Any(h => Way(_roads, size, h, p, false, Clear) != null)) return false;
        }
        return true;
    }
}
