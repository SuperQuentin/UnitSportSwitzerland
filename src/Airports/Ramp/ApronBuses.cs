using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Fleet;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>People to bring to or from an aircraft on a stand without a bridge.</summary>
/// <param name="At">On blocks when they come, off blocks when they go, seconds.</param>
public sealed record BusVisit(string Flight, string Stand, AircraftType Type, int People, double At, bool Arrives);

/// <summary>A place at a terminal's wall where a bus stops: before a bus gate, or by rule before a wall that looks at the apron.</summary>
public sealed record BusKerb(RampPose Pose, string Terminal, List<string> Gates)
{
    /// <summary>The bus's side the wall is on: 1 its right, −1 its left.</summary>
    public int Side { get; init; } = 1;
}

/// <summary>
/// The buses for stands without a bridge (#2818). Which stands need them, where a bus stops at the aircraft and at the terminal, where the
/// buses wait, and which drives when: rules over the airport's network and the flights' times, the same on every peer.
/// </summary>
public sealed class ApronBuses
{
    /// <summary>People in a bus: it could take 110, airlines send it off with fewer.</summary>
    public const int Seats = 75;
    /// <summary>Nobody walks further over an apron from his gate, m.</summary>
    public const double Walk = 70;
    private const int Most = 16, KerbsMost = 14;
    /// <summary>One walks so far along a building to a bus that cannot stand before the door, m.</summary>
    private const float Round = 120;
    private const double Alight = 75, Doors = 12;

    private readonly ServiceRoads _roads;
    private readonly AirportSite _site;
    private readonly IReadOnlyList<BusDoor> _doors;
    /// <summary>The door of the gate a stand is boarded from, and the stop before each door.</summary>
    private readonly Dictionary<string, BusDoor> _doorOf = new(StringComparer.Ordinal);
    private readonly Dictionary<BusDoor, BusKerb> _kerbOf = [];
    public readonly List<BusKerb> Kerbs = [];
    /// <summary>Where the buses wait; as many as there are.</summary>
    public readonly List<RampPose> Park = [];
    private static readonly RampSize Bus = RampKit.Of(RampVehicle.Bus);
    private Dictionary<(string Stand, string Type), List<BusStop>> _stops = new();
    // the terminals people come out of: not those too small to be one (#3007)
    private readonly List<SiteTerminal> _terminals;
    private Dictionary<(RampPose, RampPose, string?), RampWay?> _ways = new();

    /// <summary>A place beside an aircraft, with the ways to it from the lane behind the aircraft and back there.</summary>
    public sealed record BusStop(RampPose Pose, List<RampWay> In, List<RampWay> Out)
    {
        /// <summary>The bus's side toward the aircraft's front stairs: 1 its right, −1 its left.</summary>
        public int Side { get; init; } = 1;
    }

    /// <param name="doors">The terminals' own doors to the buses (<see cref="BusDoors"/>); null: where bus gates are mapped.</param>
    public ApronBuses(ServiceRoads roads, IReadOnlyList<BusDoor>? doors = null)
    {
        (_roads, _site, _doors) = (roads, roads.Site, doors ?? []);
        foreach (var d in _doors) foreach (string s in d.Stands) _doorOf[s] = d;
        _terminals = Terminals(_site);
        if (!_site.Stands.Any(NeedsBus)) return;
        FindKerbs();
        FindPark();
    }

    /// <summary>Whether people are driven to a stand: a passengers' stand away from the terminals, further from every gate than one walks.</summary>
    public bool NeedsBus(SiteStand s) => NeedsBus(_site, _terminals, s);

    /// <summary>The stands of an airport that people are driven to.</summary>
    internal static List<SiteStand> Remote(AirportSite site) => Terminals(site) is var all ? [.. site.Stands.Where(s => NeedsBus(site, all, s))] : [];

    internal static List<SiteTerminal> Terminals(AirportSite site)
    {
        var small = Terminal.TerminalFit.Small(site);
        return [.. site.Terminals.Where(t => !small.Contains(t.Id))];
    }

    internal static bool NeedsBus(AirportSite site, List<SiteTerminal> terminals, SiteStand s)
    {
        if (s.Use != ApronUse.Passenger || s.Kind != StandKind.Remote || terminals.Count == 0) return false;
        if (site.JetBridges.Any(b => b.Stand == s.Id) || site.Gates.Any(g => g.Stand == s.Id)) return false;
        return !terminals.Any(t => t.Outline.Outer.Count > 2 && SiteGeometry.NearestOnRing(t.Outline.Outer, s.At).Distance < Walk);
    }

    // ---- places ---------------------------------------------------------------------------------------

    private bool Stands(in RampPose p, float gap = 0.4f) => Stands(_roads, p, gap);
    internal static bool Stands(ServiceRoads roads, in RampPose p, float gap = 0.4f) =>
        roads.Hits(new RampBox(p, Bus.Rear, Bus.Front, Bus.Width), Bus.Height, gap) == null
        && roads.Paved(p.Move(-Bus.Rear).At) && roads.Paved(p.At) && roads.Paved(p.Move(Bus.Front).At);

    /// <summary>A way up to a wall where the apron's edge is mapped short of it.</summary>
    internal static void Open(ServiceRoads roads, SitePoint wall, double facing)
    {
        if (Short(roads, wall, facing)) roads.Join(ServiceRoads.Pose(wall, facing), 9);
    }
    internal static bool Short(ServiceRoads roads, SitePoint wall, double facing) =>
        ServiceRoads.Pose(wall, facing) is var o && (!roads.Paved(o.Move(5).At) || !roads.Paved(o.Move(5, 8).At) || !roads.Paved(o.Move(5, -8).At));

    private void FindKerbs()
    {
        // behind the aircraft that need one: where a bus of theirs drives by
        var hubs = _site.Stands.Where(NeedsBus).SelectMany(Hubs).ToList();
        BusReach? reach = null;
        BusKerb? Try(SitePoint wall, double facing, string terminal, string? gate)
        {
            // near one that is there already: it is the same stop
            if (Kerbs.FirstOrDefault(k => k.Pose.Move(Middle).At.DistanceTo(ServiceRoads.Pose(wall, 0).At) < 15) is { } same)
            {
                if (gate != null) same.Gates.Add(gate);
                return same;
            }
            var could = new List<(RampPose At, int Side)>();
            foreach (float off in new[] { 3.2f, 4.5f, 6f, 8f, 11f })
                foreach (float along in new[] { 0f, 5f, -5f, 10f, -10f })
                    foreach (int way in new[] { 1, -1 })
                    {
                        var p = ServiceRoads.Pose(wall, facing).Move(off, along);
                        p = new RampPose(p.At, RampPose.Wrap(p.Heading + way * MathF.PI / 2)).Move(-Middle);
                        if (could.Count < 6 && Stands(p) && !Kerbs.Any(k => At(k.Pose).Touches(At(p), 1.5f))) could.Add((p, way));
                    }
            // the first that serves stands all over the airport, else some near it (#3082)
            reach ??= new BusReach(_roads, _site.Stands.Where(NeedsBus));
            int at = could.FindIndex(c => reach.Serves(c.At));
            if (at < 0) at = could.FindIndex(c => Joined(c.At, hubs));
            if (at < 0) return null;
            Kerbs.Add(new BusKerb(could[at].At, terminal, gate == null ? [] : [gate]) { Side = could[at].Side });
            return Kerbs[^1];
        }
        if (_doors.Count > 0)
        {
            // before the building's own doors
            BusWalls.Open(_roads);
            foreach (var d in _doors) Open(_roads, d.At, d.Facing);
            foreach (var d in _doors)
                if ((Kerbs.Count < KerbsMost ? Try(d.At, d.Facing, d.Terminal, d.Name) : null) is { } kerb) _kerbOf[d] = kerb;
            // a door walled in by the buildings round it: where bus gates of the same building are mapped, those of the same name first
            foreach (var d in _doors)
            {
                if (Kerbs.Exists(k => k.Pose.At.DistanceTo(ServiceRoads.Pose(d.At, 0).At) < Round)) continue;
                foreach (var g in _site.Gates.Where(g => g.Stand == null && g.Terminal == d.Terminal && g.At.DistanceTo(d.At) < Round)
                    .OrderBy(g => g.Ref == d.Name ? 0 : 1).ThenBy(g => (int)g.At.DistanceTo(d.At)).ThenBy(g => g.Id, StringComparer.Ordinal).Take(4))
                {
                    if (Kerbs.Count >= KerbsMost) break;
                    Open(_roads, g.At, g.Facing);
                    reach = null;
                    if (Try(g.At, g.Facing, d.Terminal, d.Name) is not { } kerb) continue;
                    _kerbOf[d] = kerb;
                    break;
                }
            }
            if (Kerbs.Count > 0) return;
        }
        foreach (var g in _site.Gates.Where(g => g.Stand == null).OrderBy(g => g.Id, StringComparer.Ordinal))
            if (Kerbs.Count < KerbsMost || Kerbs.Any(k => k.Terminal == g.Terminal)) Try(g.At, g.Facing, g.Terminal, g.Id);
        if (Kerbs.Count > 0) return;
        // no bus gate is mapped: before the walls of the terminals nearest to the stands that need one
        var need = _site.Stands.Where(NeedsBus).ToList();
        var walls = new List<(double Far, SitePoint At, double Facing, string Terminal)>();
        foreach (var t in _terminals)
        {
            var ring = t.Outline.Outer;
            for (int i = 0; i < ring.Count; i++)
            {
                var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
                double length = a.DistanceTo(b), out_ = SiteGeometry.OutwardHeading(ring, i);
                if (length < 16) continue;
                for (double d = 10; d < length - 6; d += 18)
                {
                    var p = a + (b - a) * (d / length);
                    walls.Add((Math.Round(need.Min(s => s.At.DistanceTo(p)), 1), p, out_, t.Id));
                }
            }
        }
        foreach (var w in walls.OrderBy(w => w.Far).ThenBy(w => w.At.X).ThenBy(w => w.At.Y))
            if (Kerbs.Count < 4) Try(w.At, w.Facing, w.Terminal, null);
    }

    /// <summary>On the lane behind a stand's aircraft, one way and the other.</summary>
    internal static IEnumerable<RampPose> Hubs(SiteStand s)
    {
        var p = ServiceRoads.Pose(s.At, s.Heading).Move(-RampYard.Largest(s.Size).Length - 14);
        yield return new RampPose(p.At, RampPose.Wrap(p.Heading + MathF.PI / 2)).Move(-Middle);
        yield return new RampPose(p.At, RampPose.Wrap(p.Heading - MathF.PI / 2)).Move(-Middle);
    }

    /// <summary>Whether a bus gets to a place from the nearest of some, and from there to one of them.</summary>
    private bool Joined(RampPose p, List<RampPose> hubs)
    {
        var near = hubs.OrderBy(h => (int)h.At.DistanceTo(p.At)).Take(4).ToList();
        return near.Any(h => Way(h, p) != null) && near.Any(h => Way(p, h) != null);
    }

    /// <summary>From the rear axle to the bus's middle.</summary>
    private static readonly float Middle = (Bus.Front - Bus.Rear) / 2;
    private static RampBox At(in RampPose p) => new(p, Bus.Rear, Bus.Front, Bus.Width);

    /// <summary>
    /// The buses in their park, and what else has to stay free for them: before and behind those, where they stop at the terminal, and at each stand
    /// the shortest way from the lane behind it to its first stop and back.
    /// </summary>
    public (List<RampBox> Parked, List<RampBox> Kept) Ground()
    {
        var kept = Park.Select(p => new RampBox(p, Bus.Rear + 18, Bus.Front + 14, Bus.Width + 1)).ToList();
        kept.AddRange(Kerbs.Select(k => new RampBox(k.Pose, Bus.Rear + 16, Bus.Front + 16, Bus.Width + 5)));
        if (Kerbs.Count > 0) FindStops(_site.Stands.Where(NeedsBus).Select(s => (s.Id, RampYard.Largest(s.Size))));
        if (Kerbs.Count > 0)
            foreach (var s in _site.Stands.Where(NeedsBus))
                if (Stops(s, RampYard.Largest(s.Size)).FirstOrDefault() is { } stop)
                    foreach (var ways in new[] { stop.In, stop.Out })
                        if (ways.MinBy(w => w.Length) is { } way)
                            for (float d = 0; d <= way.Length; d += 5) kept.Add(new RampBox(way.At(d), Bus.Rear + 1, Bus.Front + 1, Bus.Width + 1.5f));
        return ([.. Park.Select(p => At(p))], kept);
    }

    /// <summary>A way the buses need, and where it goes now.</summary>
    private sealed class Needed
    {
        public required Func<RampWay?> Find;
        public required RampWay Way;
    }
    private List<Needed>? _needed;

    /// <summary>
    /// The ways that must stay: at every stand to and from the stops at the terminal (a bus takes the next one where it would meet another), and between those and the park. What is not there without anything parked is not missed.
    /// </summary>
    private List<Needed> FindNeeded()
    {
        var all = new List<Needed>();
        void Add(Func<RampWay?> find) { if (find() is { } way) all.Add(new Needed { Find = find, Way = way }); }
        if (Park.Count == 0) return all;
        foreach (var k in Kerbs) { Add(() => Way(Park[0], k.Pose)); Add(() => Way(k.Pose, Park[0])); }
        // to the stop the buses use first from every stand; to the others, where all of them turn alike, from some
        int n = 0;
        foreach (var s in _site.Stands.Where(NeedsBus))
            if (Stops(s, RampYard.Largest(s.Size)).FirstOrDefault() is { } stop)
                foreach (var k in KerbsFor(s, null).Take(n++ % 4 == 0 ? 5 : 1)) { Add(() => To(k.Pose, stop, s.Id)); Add(() => From(stop, k.Pose, s.Id)); }
        return all;
    }

    /// <summary>The ways and stops as they were before each that was let stand.</summary>
    private readonly Stack<(Dictionary<(RampPose, RampPose, string?), RampWay?> Ways, Dictionary<(string, string), List<BusStop>> Stops)> _before = new();

    /// <summary>All that was let stand is gone again.</summary>
    public void Clear()
    {
        while (_before.Count > 0) Back();
        _needed = null;
    }

    private void Back()
    {
        _roads.Undo();
        (_ways, _stops) = _before.Pop();
    }

    /// <summary>
    /// Lets something stand on the apron from now on if every bus still gets where it must, found by driving anew the ways that pass near it: how much room
    /// a turn needs no strip kept free can say. False: it does not stand there. After it the buses can be planned: they go round all that was let.
    /// </summary>
    public bool Lets(IReadOnlyList<RampBox> boxes)
    {
        // so near to what stands there the ground costs more or is shut: a way further off stays the cheapest, and as it is
        const float near = 16;
        _needed ??= FindNeeded();
        var wide = boxes.Select(b => new RampBox(b.At, b.Along, b.Half + near, b.Across + near)).ToList();
        var asked = new List<Needed>();
        // ways that go by it over the same pieces of ground fare alike: one of them is asked for
        var had = new HashSet<(int, int, int)>();
        foreach (var n in _needed)
        {
            bool other = false;
            foreach (var p in By(n.Way, wide)) other |= had.Add(((int)MathF.Floor(p.At.X / 12), (int)MathF.Floor(p.At.Y / 12), (int)MathF.Round(RampPose.Wrap(p.Heading) * 1.5f)));
            if (other) asked.Add(n);
        }
        _before.Push((_ways, _stops));
        // where there was no way there is none now
        _ways = _ways.Where(w => w.Value == null || !By(w.Value, wide).Any()).ToDictionary();
        _stops = _stops.Where(s => !s.Value.Exists(o => o.In.Concat(o.Out).Any(w => By(w, wide).Any()))).ToDictionary();
        _roads.Try(boxes);
        var ways = new List<RampWay>();
        foreach (var n in asked)
        {
            if (n.Find() is { } way) { ways.Add(way); continue; }
            Back();
            return false;
        }
        for (int i = 0; i < ways.Count; i++) asked[i].Way = ways[i];
        return true;
    }

    /// <summary>What is parked on the aprons, whether they get by or not: they drive round it.</summary>
    public void Around(IReadOnlyList<RampBox> rows)
    {
        _roads.Block(rows);
        _ways.Clear();
        _stops.Clear();
    }

    /// <summary>Every sixth metre of a way, and what those lie in.</summary>
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<RampWay, Trace> _traces = new();
    private sealed record Trace(RampPose[] At, Rect2 In);

    /// <summary>The places of a way that lie in some boxes.</summary>
    private IEnumerable<RampPose> By(RampWay way, List<RampBox> boxes)
    {
        var t = _traces.GetValue(way, static w =>
        {
            var at = new RampPose[(int)(w.Length / 6) + 1];
            var rect = new Rect2(w.Start.At, Vector2.Zero);
            for (int i = 0; i < at.Length; i++) rect = rect.Expand((at[i] = w.At(i * 6)).At);
            return new Trace(at, rect);
        });
        if (!boxes.Exists(b => t.In.Grow(b.Reach).HasPoint(b.At))) yield break;
        foreach (var p in t.At) foreach (var b in boxes) if (b.Has(p.At)) { yield return p; break; }
    }

    /// <summary>A row on a quiet piece of apron near the kerbs.</summary>
    private void FindPark()
    {
        if (Kerbs.Count == 0) return;
        var need = _site.Stands.Count(NeedsBus);
        int want = Math.Clamp(need, 3, Most);
        var middle = Vector2.Zero;
        foreach (var k in Kerbs) middle += k.Pose.At / Kerbs.Count;
        var taken = Kerbs.Select(k => new RampBox(k.Pose, Bus.Rear + 8, Bus.Front + 8, Bus.Width + 4)).ToList();
        // between the stops, else by one of them: where the buses have the shortest ways to the stands and back. Asked for the stop alone, it was
        // a place they did not get out of, or one a dock away on the only lane round it (#3082)
        FindStops(_site.Stands.Where(NeedsBus).Select(s => (s.Id, RampYard.Largest(s.Size))));
        var stops = _site.Stands.Where(NeedsBus).Select(s => (s.Id, Stop: Stops(s, RampYard.Largest(s.Size)).FirstOrDefault())).Where(s => s.Stop != null)
            .Where(s => Kerbs.Exists(k => To(k.Pose, s.Stop!, s.Id) != null)).ToList();
        const float none = 5000;
        float best = float.MaxValue;
        foreach (var (near, work) in Kerbs.Select(k => (k.Pose.At, k.Pose)).Prepend((middle, Kerbs[0].Pose)))
        {
            // one of the last stop's is as good as this one's
            if (Park.Count > 0 && Park.Exists(p => p.At.DistanceTo(near) < 60)) continue;
            var rows = ServicePark.Rows(_roads, Bus, near, Kerbs.Select(k => k.Pose.Heading).Distinct().Take(3), want, taken, work);
            if (rows.Count == 0) continue;
            float far = stops.Sum(s => (To(rows[0], s.Stop!, s.Id)?.Length ?? none) + (From(s.Stop!, rows[0], s.Id)?.Length ?? none)) * (rows.Count >= want / 2 ? 1 : 2);
            if (far >= best) continue;
            best = far;
            Park.Clear();
            Park.AddRange(rows);
        }
    }

    /// <summary>The stops of many aircraft side by side, each worker on roads of its own: what is found does not
    /// hang on who finds it, nor on what was asked before, so it is the same with one worker as with four.</summary>
    private void FindStops(IEnumerable<(string Stand, AircraftType Type)> all)
    {
        var open = all.DistinctBy(a => (a.Stand, a.Type.Code)).Where(a => !_stops.ContainsKey((a.Stand, a.Type.Code)) && _site.Stands.Exists(s => s.Id == a.Stand)).ToList();
        int workers = Math.Clamp(System.Environment.ProcessorCount / 4, 1, 4);
        if (open.Count == 0) return;
        var found = new List<BusStop>[open.Count];
        int next = -1;
        System.Threading.Tasks.Parallel.For(0, workers, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = workers }, _ =>
        {
            ApronBuses? own = null;
            while (System.Threading.Interlocked.Increment(ref next) is var i && i < open.Count)
                found[i] = (own ??= new ApronBuses(_roads.Copy(), _terminals, Kerbs, Park)).Stops(_site.Stands.First(s => s.Id == open[i].Stand), open[i].Type);
        });
        for (int i = 0; i < open.Count; i++) _stops[(open[i].Stand, open[i].Type.Code)] = found[i];
    }

    private ApronBuses(ServiceRoads roads, List<SiteTerminal> terminals, List<BusKerb> kerbs, List<RampPose> park)
    {
        (_roads, _site, _doors, _terminals) = (roads, roads.Site, [], terminals);
        Kerbs.AddRange(kerbs);
        Park.AddRange(park);
    }

    /// <summary>Where buses stop beside an aircraft: two, clear of its stairs and of all that works round it.</summary>
    public List<BusStop> Stops(SiteStand stand, AircraftType type)
    {
        if (_stops.TryGetValue((stand.Id, type.Code), out var had)) return had;
        var layout = RampLayout.Of(type, new RampStand(false, false));
        var body = RampBody.Of(type);
        var kept = KeptOf(layout, body);
        // the aircraft's frame, from its main wheels, laid on the airport's
        var plane = ServiceRoads.Pose(stand.At, stand.Heading).Move(-type.Wheelbase);
        RampPose Out(in RampPose p) => new(plane.Move(p.At.Y, p.At.X).At, RampPose.Wrap(plane.Heading + p.Heading));
        var stops = new List<(RampPose Mine, BusStop It)>();
        var door = type.Doors.Where(d => d.Side > 0).Select(d => body.Shape.Z(d.FromNose)).DefaultIfEmpty(body.Shape.NoseZ - 5).Max();
        float stairs = type.OwnStairs ? 4 : 9.6f, side = body.Shape.HalfW + stairs;
        var likely = new List<RampPose>();
        foreach (float gap in new[] { 1.5f, 3f, 5f, 8f, 12f, 17f })
            foreach (float off in new[] { 0f, 4f, 8f, 12f, 16f, -4f, 20f })
                foreach (float turn in new[] { 0f, MathF.PI, MathF.PI / 2, -MathF.PI / 2 })
                {
                    bool across = MathF.Abs(MathF.Abs(turn) - MathF.PI / 2) < 0.1f;
                    float half = across ? Bus.Length / 2 : Bus.Width / 2;
                    likely.Add(new RampPose(new Vector2(-side - gap - half, door + off), turn).Move(-Middle));
                }
        var hubs = Hubs(stand).ToList();
        int tries = 0;
        foreach (var p in likely)
        {
            if (stops.Count == 2) break;
            var box = At(p);
            if (!Clear(box, kept) || stops.Any(o => At(o.Mine).Touches(box, 1.2f))) continue;
            // the second not in the way of the first
            if (stops.Any(o => new RampBox(o.Mine, Bus.Rear, Bus.Front + 12, Bus.Width).Touches(box, 0.3f) || new RampBox(p, Bus.Rear, Bus.Front + 12, Bus.Width).Touches(At(o.Mine), 0.3f))) continue;
            var there = Out(p);
            if (_roads.Hits(At(there), Bus.Height, 0.4f, stand.Id) != null || !_roads.Paved(there.At) || !_roads.Paved(there.Move(Bus.Front).At)) continue;
            if (++tries > 30) break;
            List<RampWay> Ways(bool come) => [.. hubs.Select(h => come ? Near(h, there) : Near(there, h)).OfType<RampWay>()];
            if (Ways(false) is not { Count: > 0 } away || Ways(true) is not { Count: > 0 } here) continue;
            stops.Add((p, new BusStop(there, here, away) { Side = (new Vector2(-side, door) - p.Move(Middle).At).Dot(p.Right) >= 0 ? 1 : -1 }));
        }
        return _stops[(stand.Id, type.Code)] = [.. stops.Select(s => s.It)];

        bool Also(RampBox box)
        {
            var d = box.At - plane.At;
            if (d.LengthSquared() > 90 * 90) return true;
            return Clear(new RampBox(new Vector2(d.Dot(plane.Right), d.Dot(plane.Ahead)), new Vector2(box.Along.Dot(plane.Right), box.Along.Dot(plane.Ahead)), box.Half, box.Across), kept);
        }
        RampWay? Near(RampPose a, RampPose b) => _roads.Way(Bus, a, b, 3, 3, but: stand.Id, also: Also);
    }

    /// <summary>What a bus keeps clear of round an aircraft, grown by how far.</summary>
    private static readonly Dictionary<string, RampBox[]> Kept = new(StringComparer.Ordinal);
    private static RampBox[] KeptOf(RampLayout layout, RampBody body)
    {
        lock (Kept)
        {
            if (Kept.TryGetValue(layout.Type.Code, out var had)) return had;
            static RampBox Grown(in RampBox b, float by) => new(b.At, b.Along, b.Half + by, b.Across + by);
            var all = body.Boxes.Where(b => b.Low < Bus.Height + 0.3f).Select(b => Grown(b.Box, 0.8f)).Concat(layout.People.Select(p => Grown(p, 0.4f))).Concat(layout.Stops.SelectMany(s => s.Boxes()).Select(b => Grown(b, 0.6f)));
            return Kept[layout.Type.Code] = [.. all];
        }
    }

    private static bool Clear(in RampBox box, RampBox[] kept)
    {
        foreach (var k in kept) if (k.Touches(box, 0)) return false;
        return true;
    }

    /// <param name="but">The stand it is driven for: those that cannot be used together with it are empty.</param>
    private RampWay? Way(in RampPose a, in RampPose b, string? but = null)
    {
        if (_ways.TryGetValue((a, b, but), out var w)) return w;
        return _ways[(a, b, but)] = _roads.Way(Bus, a, b, 6, 8, but: but) ?? _roads.Way(Bus, a, b, 2, 3, but: but);
    }

    /// <summary>From anywhere to a stop, over the lane behind its aircraft; and away from it.</summary>
    private RampWay? To(RampPose from, BusStop stop, string stand) =>
        stop.In.Select(i => (Far: Way(from, i.Start, stand), Near: i)).Where(w => w.Far != null).OrderBy(w => w.Far!.Length + w.Near.Length).FirstOrDefault() is { Far: { } far } best ? Joined(far, best.Near) : null;
    private RampWay? From(BusStop stop, RampPose to, string stand) =>
        stop.Out.Select(o => (Near: o, Far: Way(o.End, to, stand))).Where(w => w.Far != null).OrderBy(w => w.Far!.Length + w.Near.Length).FirstOrDefault() is { Far: { } far } best ? Joined(best.Near, far) : null;
    private readonly Dictionary<(RampWay, RampWay), RampWay> _joined = new();
    private RampWay Joined(RampWay a, RampWay b) =>
        _joined.TryGetValue((a, b), out var w) ? w : _joined[(a, b)] = new RampWay(a.Start, RampRouter.Joined([.. a.Arcs, .. b.Arcs]), Bus.Speed);

    // ---- who drives when ------------------------------------------------------------------------------

    /// <summary>Visits that no bus reaches, with the reason.</summary>
    public readonly List<string> Left = [];
    /// <summary>The planned runs with their people and doors, in the plan's order.</summary>
    public readonly List<BusTrip> Trips = [];

    /// <summary>The kerbs a stand's buses use, the nearest first: of its flight's gate when that is a bus gate.</summary>
    /// <param name="far">Those further from its door than one walks along a building; null: all.</param>
    private IEnumerable<BusKerb> KerbsFor(SiteStand s, string? gate, bool? far = null)
    {
        // before the door its passengers come out of, or the next one along the wall
        if (_doorOf.TryGetValue(s.Id, out var door))
        {
            var (wall, mine) = (ServiceRoads.Pose(door.At, 0).At, _kerbOf.GetValueOrDefault(door));
            return Kerbs.OrderBy(k => k == mine ? 0 : 1).ThenBy(k => (int)k.Pose.Move(Middle).At.DistanceTo(wall)).Take(5)
                .Where(k => far == null || (k != mine && k.Pose.Move(Middle).At.DistanceTo(wall) > Round) == far);
        }
        var at = ServiceRoads.Pose(s.At, 0).At;
        if (far == true) return [];
        return Kerbs.OrderBy(k => gate != null && k.Gates.Contains(gate) ? 0 : 1).ThenBy(k => (int)k.Pose.At.DistanceTo(at)).Take(5);
    }

    /// <summary>All buses of a day, planned in the order of the flights: who comes later waits for those before.</summary>
    /// <param name="gate">The gate a flight has, if known.</param>
    public ServicePlan Plan(IEnumerable<BusVisit> visits, Func<string, string?>? gate = null)
    {
        var plan = new ServicePlan();
        Left.Clear();
        Trips.Clear();
        visits = [.. visits];
        FindStops(visits.Select(v => (v.Stand, v.Type)));
        var free = new double[Park.Count];
        Array.Fill(free, double.NegativeInfinity);
        foreach (var v in visits.OrderBy(v => v.At).ThenBy(v => v.Flight, StringComparer.Ordinal))
        {
            if (_site.Stands.FirstOrDefault(s => s.Id == v.Stand) is not { } stand || v.People <= 0) continue;
            int n = Math.Max(1, (v.People + Seats - 1) / Seats), each = (v.People + n - 1) / n;
            double rate = v.Arrives ? 20 : 12, load = v.People / (double)n / rate * 60;
            var stops = Stops(stand, v.Type);
            if (stops.Count == 0) { Left.Add($"{v.Flight}: no room for a bus at {v.Stand}"); continue; }
            int sent = 0;
            // at the doors one bus after the other; for a departure the last one is there twelve minutes before off blocks, its people inside with time to sit
            double first = v.Arrives ? v.At + 170 : v.At - 420 - n * load;
            var busy = new double[stops.Count];
            Array.Fill(busy, double.NegativeInfinity);
            double door = first;
            for (int i = 0; i < n; i++)
            {
                ServiceRun? run = null;
                var sides = (0, 0);
                // at the other stop, or a little later, when it meets somebody; only then at a stop far from the door
                for (int k = 0; k < stops.Count * 6 && run == null; k++)
                {
                    int spot = (i + k) % stops.Count;
                    run = Trip(plan, free, v, stand, stops[spot], Math.Max(door, busy[spot] + 25) + k / stops.Count % 3 * 25, load, KerbsFor(stand, gate?.Invoke(v.Flight), k >= stops.Count * 3), out sides);
                    if (run != null && !plan.Fits(run)) run = null;
                    if (run != null) busy[spot] = run.Legs[v.Arrives ? 1 : 2].From;
                }
                if (run == null) continue;
                sent++;
                door += load;
                plan.Runs.Add(run);
                Trips.Add(new BusTrip(run, v, Math.Min(each, v.People - each * i), sides.Item1, sides.Item2));
                free[run.Number] = run.Ends + 20;
            }
            if (sent < n) Left.Add($"{v.Flight}: {sent} of {n} buses to {v.Stand} ({_roads.Why})");
        }
        return plan;
    }

    /// <summary>Out of the park, to the people, with them to where they go, and back.</summary>
    /// <param name="door">When it is to be at the aircraft with its doors open.</param>
    private ServiceRun? Trip(ServicePlan plan, double[] free, BusVisit v, SiteStand stand, BusStop stop, double door, double load, IEnumerable<BusKerb> kerbs, out (int, int) sides)
    {
        sides = default;
        foreach (var kerb in kerbs)
        {
            // a bus that is back by then, the lowest number first
            int lost = 0;
            for (int bus = 0; bus < Park.Count; bus++)
            {
                // the way there and the way home of each place in the park; the next kerb where there is none
                var (out_, drive, home) = v.Arrives ? (To(Park[bus], stop, stand.Id), From(stop, kerb.Pose, stand.Id), Way(kerb.Pose, Park[bus])) : (Way(Park[bus], kerb.Pose), To(kerb.Pose, stop, stand.Id), From(stop, Park[bus], stand.Id));
                if (drive == null) break;
                if (out_ == null || home == null) { if (++lost > 3) break; continue; }
                // fills at the first place, empties at the second
                double fill = v.Arrives ? load + Doors : Math.Max(load * 0.6, 60);
                double at = v.Arrives ? door - 20 - out_.Seconds : door - drive.Seconds - fill - out_.Seconds - 20;
                if (free[bus] > at) continue;
                double empty = v.Arrives ? Alight : load + Doors;
                double t0 = plan.Free(RampVehicle.Bus, out_, at, fill, 12);
                if (double.IsNaN(t0)) continue;
                double t1 = plan.Free(RampVehicle.Bus, drive, t0 + out_.Seconds + fill, empty, 60);
                if (double.IsNaN(t1)) continue;
                double t2 = plan.Free(RampVehicle.Bus, home, t1 + drive.Seconds + empty, 0, 60);
                if (double.IsNaN(t2)) continue;
                var run = new ServiceRun { Vehicle = RampVehicle.Bus, Number = bus, For = v.Flight };
                run.Legs.Add(new(t0, out_, ServiceAct.Wait, ServiceAct.Board));
                run.Legs.Add(new(t1, drive, ServiceAct.Wait, ServiceAct.Alight));
                run.Legs.Add(new(t2, home, ServiceAct.Wait, ServiceAct.Wait));
                sides = v.Arrives ? (stop.Side, kerb.Side) : (kerb.Side, stop.Side);
                return run;
            }
        }
        return null;
    }
}
