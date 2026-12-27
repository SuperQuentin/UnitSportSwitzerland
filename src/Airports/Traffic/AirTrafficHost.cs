using Godot;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Fleet;
using UnitSport.Airports.Flights;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Vehicles;
using UnitSport.World;

namespace UnitSport.Airports.Traffic;

/// <summary>The deciding peer's part of air traffic: the airports' controllers on a worker, what the others are sent, the aircraft one can walk into.</summary>
public partial class AirTraffic
{
    /// <summary>A sample of each moving aircraft every this many seconds of the flights' clock.</summary>
    private const double Every = 0.5;
    /// <summary>How far ahead of the clock the controller works, s: time for a slow step and for the way to the clients.</summary>
    private const double Ahead = 1.6;
    /// <summary>One that stands is said again this often, s: a lost packet is made good.</summary>
    private const double Again = 3;
    /// <summary>A clock this far ahead of the controller has the traffic laid out anew, s: one that jumped, or a machine that stood still.</summary>
    private const double Jump = 60;
    /// <summary>With a player aboard one of the aircraft it works through that much instead, s, so that the aircraft is not taken from under them.</summary>
    private const double JumpAboard = 900;
    /// <summary>Of a time worked through only the end is told, s: what is over is neither drawn nor heard.</summary>
    private const double Told = 10;
    /// <summary>A body is put where a player is within this of a slow aircraft, and taken away past this, m; only below this speed, m/s.</summary>
    private const float BodyIn = 150f, BodyOut = 260f, BodySpeed = 15f;
    private const int MostBodies = 10;

    /// <summary>One airport's controller, and what the last task made of it.</summary>
    internal sealed class Host
    {
        public required SiteFacilities Site { get; init; }
        public AirportTraffic? Traffic;
        /// <summary>Its jet bridges, planned on the worker as the airport first wakes; what was said of each aircraft and its bridge.</summary>
        public SiteBridges? Bridges;
        public readonly CraftCards Told = new();
        /// <summary>The game's wind today, the one gliders and windsocks have.</summary>
        public (double From, double Speed) Wind;
        /// <summary>Snow on its runways and whether it is day there (#3006, <see cref="Ramp.AirfieldSky"/>), and when that was looked at.</summary>
        public (long Snow, bool Day) Sky;
        public double SkyAt = double.NegativeInfinity;
        public int BookVersion = -1;
        public Task<Work>? Running;
        public bool Awake;
        /// <summary>The end of what was worked out; the kinds of stands by aircraft are the controller's own.</summary>
        public double Until = double.NegativeInfinity;
        public readonly Dictionary<ushort, AircraftSample> Last = [];
        public readonly DueEvents Said = new();
        /// <summary>
        /// The names of the airlines spoken of so far, by their ICAO code (#2937). Looked up in the step, which has the timetable: asked
        /// for on the main thread, the first one had the whole timetable made there, a frame of 13 ms.
        /// </summary>
        public readonly Dictionary<string, string> Airlines = new(StringComparer.Ordinal);
        /// <summary>The callsigns' codes looked up already: the step's own.</summary>
        public readonly HashSet<string> Named = new(StringComparer.Ordinal);
        /// <summary>Gone from the controller, and when its last sample is over.</summary>
        public readonly List<(ushort Number, double At)> Leaving = [];
        /// <summary>Flown out of the airport's hands with somebody aboard.</summary>
        public readonly Dictionary<ushort, AircraftSample> Beyond = [];
        public readonly HashSet<long> Peers = [];
        /// <summary>What players who fly have asked since the last task (#2642).</summary>
        public readonly List<(Visitor Who, VisitorAsk What)> Asks = [];
        /// <summary>The vehicles standing about, in the site's plane, and the one to look at first next time.</summary>
        public readonly Dictionary<ulong, (Vector3 At, int Origin, int Ground, Obstacle? O)> Ways = [];
        public int WayFrom;
        /// <summary>What the next step is made of, one piece a frame (<see cref="Launch"/>).</summary>
        public Func<FlightPlanBook>? Book;
        public List<Obstacle>? Way;
        /// <summary>The players and bots there, taken with <see cref="Way"/> at this moment of the clock: in the way only outside a jet bridge.</summary>
        public List<(EcefPos At, Obstacle Self)> Walkers = [];
        public double Seen;
        public double StepMs, WorstMs, Seconds;
    }

    internal sealed class Work
    {
        public bool Fresh;
        public double Until, Ms;
        /// <summary>The time worked through at once because a player was aboard, s.</summary>
        public double Caught;
        public List<AircraftCard> New = [];
        /// <summary>The new ones, made here with their first samples: an airport that wakes up has dozens (#2645).</summary>
        public Dictionary<ushort, Craft> Made = [];
        public List<ushort> Gone = [];
        public List<(ushort Number, AircraftSample S)> Samples = [];
        public List<TrafficEvent> Said = [];
        public List<AirlineInfo> Airlines = [];
        /// <summary>The ways of those that are led to their stand or saluted (#3006).</summary>
        public List<Ramp.TaxiCall> Ways = [];
        /// <summary>The runways lent to the ploughs and the bird control (#3006).</summary>
        public List<RunwayWork> Lent = [];
    }

    private readonly CancellationTokenSource _stop = new();
    private readonly HashSet<long> _told = [];
    /// <summary>The scenery's stands that flights have now.</summary>
    private readonly HashSet<string> _given = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AirportStand> _moved = new(StringComparer.Ordinal);

    // ---- the airports -----------------------------------------------------------------------------------

    /// <summary>
    /// Reads the airports there are and works out their stands off the main thread, one after the other: seconds for a large one. Then
    /// everybody is told.
    /// </summary>
    private async void Load()
    {
        var token = _stop.Token;
        try
        {
            var sites = await AirportSites.LoadAsync(_ground.Content, token);
            var parked = await AirportStands.LoadAsync(_ground.Content) ?? new AirportIndex();
            var known = AirportFlights.Airports.ToDictionary(a => a.Icao, StringComparer.Ordinal);
            foreach (var site in sites)
            {
                if (token.IsCancellationRequested) return;
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                var scenery = parked.Airports.Where(a => a.Code == site.Code).SelectMany(a => a.Stands).ToList();
                var stay = Scenery(scenery);
                var (made, bridges, aside) = await Terminal.TerminalBuilding.Aside(() =>
                {
                    var b = SiteBridges.Of(site);
                    var p = new ParkedAircraft(site, stay, b.ByStand.Keys.ToHashSet(StringComparer.Ordinal));
                    return (SiteFacilities.Of(site, known.GetValueOrDefault(site.Code), p, b), b, p);
                });
                if (!IsInsideTree() || made == null || _fields.Count >= 255) continue;
                foreach (var s in scenery) if (!stay.Contains(s) || aside.Away.Contains(s)) _given.Add(s.Id);
                foreach (var s in aside.Moved.Values) { _moved[s.Id] = s; GD.Print($"[airtraffic] {site.Code}: the parked {s.Id} ({s.Use}) stands on {(s.Ref.Length > 0 ? s.Ref : "a stand without a name")}, clear of the jet bridges"); }
                foreach (var s in aside.Away) GD.Print($"[airtraffic] {site.Code}: the parked {s.Id} ({s.Use}) stays away: in a jet bridge's way, and it fits nowhere else");
                var f = Add(new AirportWire(made.Airport, made.Zone, made.Facilities, site.Origin.Lat, site.Origin.Lon, Finite(site.Origin.H), Levels(made.Map, site)));
                f.Host = new Host { Site = made, Bridges = bridges };
                GD.Print(FormattableString.Invariant($"[airtraffic] {site.Code}: {made.Usable.Count} of {site.Stands.Count} stands, {made.Map.Runways.Count} runways, {System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms"));
            }
        }
        catch (OperationCanceledException) { return; }
        catch (Exception e) { GD.PushError($"[airtraffic] {e}"); }
        if (!IsInsideTree()) return;
        Warm();
        _ready = true;
        if (_server && Online) foreach (long peer in _told) RpcId(peer, MethodName.AirportsAre, Airports());
    }

    private static double Finite(double h) => double.IsFinite(h) ? h : 0;

    /// <summary>What stays parked for anyone to take where there are flights: the big, the military and the space ones, and one airliner.</summary>
    private static List<AirportStand> Scenery(List<AirportStand> all) =>
        [.. all.Where(s => AirportStands.KindOf(s.Use) != RideKind.A320), .. all.Where(s => AirportStands.KindOf(s.Use) == RideKind.A320).Take(1)];

    /// <summary>Whether the scenery's aircraft may stand there now: not before it is known where flights go.</summary>
    public bool Leaves(AirportStand stand) => _ready && !_given.Contains(stand.Id);

    /// <summary>The scenery's aircraft that stand elsewhere because of a jet bridge (<see cref="ParkedAircraft"/>), by their id; null until it is known.</summary>
    public IReadOnlyDictionary<string, AirportStand>? Moved => _ready ? _moved : null;

    /// <summary>The runway ends' heights, ellipsoidal; one the site does not know is left out.</summary>
    private static double[] Levels(AirfieldMap map, AirportSite site)
    {
        var l = new List<double>();
        foreach (var e in map.Runways.SelectMany(r => new[] { r.A, r.B }))
            if (double.IsFinite(e.Ground) && double.IsFinite(site.Origin.H)) l.AddRange([e.At.X, e.At.Y, site.Origin.H + e.Ground]);
        return [.. l];
    }

    // ---- each step --------------------------------------------------------------------------------------

    private readonly List<GlobalPos> _eyes = [];
    private double _lookIn;
    private bool _landing;

    /// <summary>Worked out further ahead than any speed of the clock asks for: the clock went back, and it starts anew. Going slower again is no reason to.</summary>
    private const double Farthest = Ahead * 20 + 5;

    private void Decide(double now, double delta)
    {
        _lookIn -= delta;
        bool look = _lookIn <= 0;
        if (look)
        {
            _lookIn = 0.25;
            _eyes.Clear();
            foreach (var p in _players())
                if (IsInstanceValid(p) && !p.Npc && p.Global.Body == BodyId.Earth) _eyes.Add(p.Global);
            if (Eye?.Invoke() is { } eye && eye.Body == BodyId.Earth) _eyes.Add(eye);
            // whoever plays here is not in the world yet: nobody to walk into an aircraft, and one made while the world
            // loads took 16 to 28 ms, afterwards 2 (#2937)
            _landing = false;
            if (!_server) foreach (var p in _players()) if (IsInstanceValid(p) && !p.Npc && !p.Bot && !p.Placed && p.IsMultiplayerAuthority()) _landing = true;
            _aboard.Clear();
            foreach (var p in _players()) if (IsInstanceValid(p) && p.Aboard) _aboard.Add(p.DeckOn);
        }
        foreach (var f in _fields)
        {
            if (f.Host is not { } h) continue;
            long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (look) Watch(f, h);
            Took("whom to tell", t2);
            // on game time (a check under --fixed-fps) the frames outrun the worker: they wait for it
            if (GameClock.Fixed && h.Running is { IsCompleted: false } late && now > h.Until - 0.5) Task.WaitAny(late);
            if (h.Running is { IsCompleted: true } done)
            {
                h.Running = null;
                if (done.IsCompletedSuccessfully)
                {
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    Take(f, h, done.Result);
                    Took("a step's news", t0);
                    // it woke up: the rest of its work from the next frame on
                    if (done.Result.Fresh) continue;
                }
                else if (done.Exception is { } e) GD.PushError($"[airtraffic] {f.Code}: {e.GetBaseException()}");
            }
            if (!h.Awake) { if (h.Running == null && h.Traffic != null) Sleep(f, h); continue; }
            double ahead = Ahead * Math.Max(1, Math.Min(SimClock.Scale, 20));
            if (h.Running == null && now + ahead > h.Until + Every * 0.5 || h.Until > now + Farthest)
            {
                long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
                Launch(f, h, now + ahead);
                Took("what is in the way", t1);
            }
            t2 = System.Diagnostics.Stopwatch.GetTimestamp();
            h.Said.Tell(f.Code, At(now), Said);
            Took("what is said", t2);
            t2 = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int i = h.Leaving.Count - 1; i >= 0; i--)
            {
                var (n, at) = h.Leaving[i];
                if (now < at || Beyond(f, h, n, now)) continue;
                h.Leaving.RemoveAt(i);
                if (f.Craft.TryGetValue(n, out var left)) Unbody(left);
                Drop(f, n);
                foreach (long peer in h.Peers) RpcId(peer, MethodName.Gone, (int)f.Index, (int)f.Epoch, new[] { (int)n });
            }
            Took("those that left", t2);
            t2 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (look) Bodies(f, h, now);
            Took("the bodies", t2);
        }
    }

    /// <summary>Whether anybody is near it, and which clients are to be told of it.</summary>
    private void Watch(Field f, Host h)
    {
        double near = double.PositiveInfinity;
        foreach (var e in _eyes) near = Math.Min(near, e.HorizontalDistanceTo(f.At));
        // whoever is aboard one of its aircraft is still with it, however far that has flown
        bool carries = false;
        foreach (var c in f.Craft.Values) carries |= Carries(c);
        h.Awake = carries || near < (h.Awake ? Rest : Wake);
        if (!_server || !Online) return;
        foreach (var p in _players())
        {
            if (!IsInstanceValid(p) || p.Npc || p.GetMultiplayerAuthority() is var peer && (peer == 1 || !_told.Contains(peer))) continue;
            double d = p.Global.Body == BodyId.Earth ? p.Global.HorizontalDistanceTo(f.At) : double.PositiveInfinity;
            if (h.Peers.Contains(peer)) { if (d > Rest && !(p.Aboard && f.Craft.Values.Any(c => c.Body is { } b && IsInstanceValid(b) && p.DeckOn == "v:" + b.Name))) { h.Peers.Remove(peer); RpcId(peer, MethodName.Here, (int)f.Index, (int)f.Epoch, true, ""); } }
            else if (d < Wake && h.Traffic != null && h.Running == null) { h.Peers.Add(peer); All(f, h, peer); }
        }
        if (h.Peers.Count > 0) h.Peers.RemoveWhere(p => !Multiplayer.GetPeers().Contains((int)p));
        if (_told.Count > 0) _told.RemoveWhere(p => !Multiplayer.GetPeers().Contains((int)p));
    }

    private bool Carries(Craft c) => c.Body is { } b && IsInstanceValid(b) && _aboard.Contains("v:" + b.Name);

    private void Sleep(Field f, Host h)
    {
        foreach (var c in f.Craft.Values) Unbody(c);
        Clear(f);
        h.Last.Clear();
        h.Leaving.Clear();
        h.Beyond.Clear();
        h.Said.Clear();
        h.Until = double.NegativeInfinity;
        h.Traffic = null;
        (h.Book, h.Way, h.Walkers) = (null, null, []);
    }

    private void Launch(Field f, Host h, double to)
    {
        if (h.Running != null) return;
        var origin = _ground.Origin;
        int version = AirportFlights.Version;
        // one piece a frame: the flights, what is in the way, the step itself
        if (h.BookVersion != version || h.Traffic == null && h.Book == null)
        {
            h.Book = AirportFlights.Maker(f.Code);
            if (h.Book != null) h.BookVersion = version;
            return;
        }
        if (h.Way == null)
        {
            (h.Walkers, h.Seen) = ([], Clock);
            h.Way = origin == null ? [] : Obstacles(f, h, origin, h.Walkers);
            return;
        }
        var (book, obstacles, walkers) = (h.Book, h.Way, h.Walkers);
        (h.Book, h.Way, h.Walkers) = (null, null, []);
        var eyes = _eyes.Select(e => { var (x, _, z) = f.Frame.ToLocal(e.Ecef); return (X: x, Y: -z); }).ToArray();
        var wind = AirLiftField.WindNow;
        h.Wind = (wind.FromBearingDeg, wind.Speed);
        if (Math.Abs(h.Seen - h.SkyAt) > 10) (h.Sky, h.SkyAt) = ((Ramp.AirfieldSky.At(f, h.Seen).Snow(), Ramp.AirfieldSky.Daylight(f)), h.Seen);
        bool aboard = false;
        foreach (var c in f.Craft.Values) aboard |= Carries(c);
        bool fresh = StartsAnew(h.Traffic != null, h.Until, to, aboard);
        var pilots = Pilots?.Invoke(f) ?? [];
        var asks = h.Asks.Count == 0 ? [] : h.Asks.ToArray();
        h.Asks.Clear();
        double seen = h.Seen;
        h.Running = Task.Run(() => Run(h, book, to, fresh, obstacles, walkers, seen, eyes, pilots, asks));
    }

    /// <summary>Whether the traffic is laid out anew for a step to <paramref name="to"/>, rather than carried on from <paramref name="until"/>.</summary>
    internal static bool StartsAnew(bool any, double until, double to, bool aboard) => !any || to < until - 5 || to > until + (aboard ? JumpAboard : Jump);

    /// <summary>The players near an airport who fly and have talked to it (<c>AirRadio</c>).</summary>
    public Func<Field, IReadOnlyList<Visitor>>? Pilots { get; set; }

    /// <summary>The deciding peer: a player who flies asks the controller; the answer comes among what is <see cref="Said"/>.</summary>
    public void Ask(Field f, in Visitor who, VisitorAsk what) => f.Host?.Asks.Add((who, what));

    /// <summary>A player's aircraft as the controller sees it.</summary>
    public Visitor? See(Field f, FootPlayer p, int number, string callsign)
    {
        if (p.Global.Body != BodyId.Earth || _ground.Origin is not { } origin) return null;
        var at = p.Global;
        var (x, _, z) = f.Frame.ToLocal(at.Ecef);
        var world = origin.ToWorld(at);
        double over = _ground.TryGetHeight(world, out float g) ? world.Y - g : Ellipsoid.Wgs84.ToGeodetic(at.Ecef).H - Level(f.Wire, x, -z);
        return new Visitor(number, callsign, x, -z, Math.Max(0, over), p.GlobalVelocity.Length());
    }

    /// <summary>On a worker, one at a time for an airport: the controller up to <paramref name="to"/>, and what changed.</summary>
    private static Work Run(Host h, Func<FlightPlanBook>? book, double to, bool fresh, List<Obstacle> obstacles, List<(EcefPos At, Obstacle Self)> walkers, double seen,
        (double X, double Y)[] eyes, IReadOnlyList<Visitor> pilots, (Visitor Who, VisitorAsk What)[] asks)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var work = new Work { Fresh = fresh };
        var bridges = h.Bridges ??= SiteBridges.Of(h.Site.Map.Site);
        if (h.Traffic == null) h.Traffic = new AirportTraffic(h.Site.Map, new BookSource(book!())) { Usable = h.Site.Usable, Standing = h.Site.Standing, Wind = _ => h.Wind, BridgeTime = bridges.Seconds, Posts = bridges.Posts };
        else if (book != null) h.Traffic.Flights = new BookSource(book());
        var traffic = h.Traffic;
        (traffic.SnowDue, traffic.Daylight, traffic.Hasty) = (h.Sky.Snow, h.Sky.Day, Ramp.AirfieldSky.Often);
        traffic.Watched = (x, y) => Array.Exists(eyes, e => (e.X - x) * (e.X - x) + (e.Y - y) * (e.Y - y) < 1500 * 1500);
        // on whole samples of the clock, so that every aircraft's come at the same moments
        double end = Math.Floor(to / Every) * Every, t = fresh ? end - 3 * Every : h.Until;
        double told = !fresh && end - h.Until > Jump ? end - Told : double.NegativeInfinity;
        if (told > 0) work.Caught = end - h.Until;
        if (fresh)
        {
            h.Last.Clear();
            h.Told.Clear();
            traffic.Reset(At(t));
        }
        traffic.Visitors(pilots);
        foreach (var (who, what) in asks) traffic.Ask(who, what);
        traffic.Walk(bridges, walkers, obstacles, seen);
        for (; ; t += Every)
        {
            if (t > h.Until || fresh)
            {
                traffic.Step(At(t), obstacles);
                if (t < told) continue;
                foreach (var a in traffic.Aircraft)
                {
                    ushort n = (ushort)a.Number;
                    var s = AircraftWire.Rounded(AircraftSample.Of(a, At(t), t));
                    bool known = h.Last.TryGetValue(n, out var last);
                    // one that stood there before anybody looked says since when: the ramp goes by it (#2818)
                    if (!known && a.Phase == TrafficPhase.Parked) s = s with { T = Math.Min(t, Math.Round(AirportTraffic.Seconds(a.Since))) };
                    if (h.Told.Say(a, work.New) is { } card && !known) work.Made[n] = Of(card);
                    if (known && s.SameAs(last) && t - last.T < Again) continue;
                    h.Last[n] = s;
                    work.Samples.Add((n, s));
                    if (work.Made.TryGetValue(n, out var made)) made.Track.Add(s);
                }
            }
            if (t + Every > end + 1e-6) break;
        }
        foreach (ushort n in h.Last.Keys.ToList())
            if (!traffic.Aircraft.Any(a => a.Number == n)) { h.Last.Remove(n); h.Told.Forget(n); work.Gone.Add(n); }
        foreach (var e in traffic.Drain()) if (told < 0 || e.At >= At(told)) work.Said.Add(e);
        foreach (var e in work.Said)
            if (e.Flight.Length > 0 && e.Callsign.Length >= 3 && h.Named.Add(e.Callsign[..3]) && traffic.Flights.Find(e.Flight, e.At) is { } flight) work.Airlines.Add(flight.Airline);
        foreach (var e in work.Said)
            if (e.Kind is TrafficEventKind.Inbound or TrafficEventKind.ClearedToLand or TrafficEventKind.StandChanged or TrafficEventKind.Rerouted
                && traffic.Aircraft.FirstOrDefault(a => a.Number == e.Aircraft) is { } comes && Ramp.TaxiCall.For(comes, t) is { } way) work.Ways.Add(way);
        work.Lent = traffic.DrainWorks();
        work.Until = t;
        work.Ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        return work;
    }

    private void Take(Field f, Host h, Work w)
    {
        foreach (var a in w.Airlines) h.Airlines[a.Icao] = a.Name;
        if (!h.Awake) return;
        h.StepMs = w.Fresh ? 0 : h.StepMs + (w.Ms - h.StepMs) * 0.05;
        if (!w.Fresh) h.WorstMs = Math.Max(h.WorstMs, w.Ms);
        else GD.Print(FormattableString.Invariant($"[airtraffic] {f.Code}: {w.New.Count} aircraft at {At(w.Until):HH:mm:ss} UTC, {w.Ms:0} ms"));
        if (w.Caught > 0) GD.Print(FormattableString.Invariant($"[airtraffic] {f.Code}: {w.Caught:0} s worked through with a player aboard, {w.Ms:0} ms"));
        if (w.Fresh)
        {
            foreach (var c in f.Craft.Values) Unbody(c);
            Clear(f);
            h.Leaving.Clear();
            h.Beyond.Clear();
            h.Said.Clear();
            f.Epoch++;
            f.Woke = Engine.GetProcessFrames();
        }
        h.Until = w.Until;
        foreach (ushort n in w.Made.Keys) Drop(f, n);
        CraftCards.Take(f.Craft, w.New, Of, w.Made);
        foreach (var (n, s) in w.Samples) if (!w.Made.ContainsKey(n) && f.Craft.TryGetValue(n, out var c)) c.Track.Add(s);
        foreach (var n in w.Gone) if (f.Craft.TryGetValue(n, out var c)) h.Leaving.Add((n, c.Track.Last.T));
        foreach (var e in w.Said) h.Said.Add(e);
        foreach (var way in w.Ways) Leads?.Invoke(f.Code, way);
        foreach (var lent in w.Lent) if (lent.Until > Clock) Lends?.Invoke(f.Code, lent);
        if (h.Peers.Count == 0) return;
        if (w.Fresh) { foreach (long peer in h.Peers) All(f, h, peer); return; }
        if (w.New.Count > 0)
        {
            string cards = AircraftWire.WriteCards(w.New);
            foreach (long peer in h.Peers) RpcId(peer, MethodName.Here, (int)f.Index, (int)f.Epoch, false, cards);
        }
        // where one came to rest is told surely: every peer's ramp goes by that moment (#2818)
        var rests = w.Samples.Where(x => f.Craft.TryGetValue(x.Number, out var c) && c.Track.Rest == x.S).ToList();
        if (rests.Count > 0) { Send(f, h.Peers, rests, MethodName.Stand); w.Samples.RemoveAll(rests.Contains); }
        Send(f, h.Peers, w.Samples, MethodName.Move);
    }

    private void Send(Field f, IEnumerable<long> peers, List<(ushort, AircraftSample)> samples, StringName how)
    {
        for (int from = 0, count; from < samples.Count; from += count)
        {
            count = AircraftWire.Together(samples, from);
            var packet = AircraftWire.Write(f.Index, f.Epoch, samples, from, count);
            foreach (long peer in peers) { RpcId(peer, how, packet); BytesOut += packet.Length; }
        }
    }

    /// <summary>What was sent so far, bytes without the RPC's own.</summary>
    public long BytesOut { get; private set; }

    /// <summary>Everything at the airport, to one who has just come near it.</summary>
    private void All(Field f, Host h, long peer)
    {
        RpcId(peer, MethodName.Here, (int)f.Index, (int)f.Epoch, true, AircraftWire.WriteCards(f.Craft.Values.Select(c => c.Card with { Bridge = c.Bridge })));
        var l = new List<(ushort, AircraftSample)>();
        double now = Clock;
        foreach (var (n, c) in f.Craft)
            if (c.Track.Any)
            {
                // since when it stands, or from where it is being pushed
                if (c.Track.Rest is { } rest && rest.T < now && now < c.Track.Left + 240) l.Add((n, rest));
                l.Add((n, AircraftWire.Rounded(c.Track.At(now))));
                l.AddRange(c.Track.After(now).Select(s => (n, s)));
            }
        l.Sort((a, b) => a.Item2.T.CompareTo(b.Item2.T));
        Send(f, [peer], l, MethodName.Stand);
    }

    // ---- what is in the way -----------------------------------------------------------------------------

    /// <summary>
    /// The players and vehicles on the ground there, in the site's plane: an aircraft stops for them. The players go to
    /// <paramref name="walkers"/>: one in a jet bridge, on foot or on something, is in nobody's way.
    /// </summary>
    private List<Obstacle> Obstacles(Field f, Host h, WorldOrigin origin, List<(EcefPos At, Obstacle Self)> walkers)
    {
        var l = new List<Obstacle>();
        int next = -1;
        var middle = origin.ToWorld(f.At);
        bool Far(Vector3 at) => at.X - middle.X is var dx && at.Z - middle.Z is var dz && dx * dx + dz * dz > 4000f * 4000f;
        Obstacle? Of(Vector3 at, float radius, bool tall)
        {
            if (Far(at) || _ground.TryGetHeight(at, out float g) && at.Y - g > 9f) return null;
            var (x, _, z) = f.Frame.ToLocal(origin.ToGlobal(at).Ecef);
            return new Obstacle(x, -z, radius, tall);
        }
        static float Radius((Vector3 Centre, Vector3 Size) box) => Mathf.Max(box.Size.X, box.Size.Z) * 0.5f;
        foreach (var p in _players())
        {
            if (!IsInstanceValid(p) || p.Global.Body != BodyId.Earth || p.Aboard) continue;
            var ride = FootPlayer.RideOfHost(p);
            if (Of(origin.ToWorld(p.Global), ride != null ? Mathf.Max(1f, Radius(ride.ParkedBox)) : 0.6f, ride is { IsVehicle: true }) is not { } self) continue;
            walkers.Add((p.Global.Ecef, self));
        }
        if (VehicleManager.Instance is { } vehicles)
        {
            // most of them stand: each is looked at again when it, or this world's origin, has moved, and for a millisecond at most at
            // once; the others are where they were until the next step (#2645)
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var all = vehicles.GetChildren();
            int count = all.Count;
            for (int i = 0; i < count; i++)
            {
                if (all[(i + h.WayFrom) % count] is not VehicleBody { OnRails: false, InHold: false } v || v.IsQueuedForDeletion()) continue;
                var at = v.GlobalPosition;
                if (Far(at) || Ours(v)) continue;
                ulong id = v.GetInstanceId();
                bool had = h.Ways.TryGetValue(id, out var way);
                if (!had || way.At != at || way.Origin != origin.Epoch || way.Ground != _ground.Version)
                {
                    if (System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds < 1) h.Ways[id] = way = (at, origin.Epoch, _ground.Version, Of(at, Radius(v.Ride.ParkedBox), true));
                    else if (next < 0) next = (i + h.WayFrom) % count;
                }
                if (way.O is { } o) l.Add(o);
            }
            h.WayFrom = Math.Max(next, 0);
            if (h.Ways.Count > count * 2 + 50) h.Ways.Clear();
        }
        return l;
    }

    private static bool Ours(VehicleBody v) => v.Placed ??= v.Name.ToString() is var n && (n.StartsWith(StairsPrefix, StringComparison.Ordinal) || n.StartsWith(AirportStands.Prefix, StringComparison.Ordinal));

    // ---- the aircraft one can walk into -----------------------------------------------------------------

    private readonly HashSet<string> _aboard = new(StringComparer.Ordinal);
    private int _bodies;

    private void Bodies(Field f, Host h, double now)
    {
        if (VehicleManager.Instance is not { } vehicles || _ground.Origin is not { } origin) return;
        _bodies = 0;
        foreach (var c in f.Craft.Values) if (c.Body != null) _bodies++;
        // one new thing at a time, the nearest aircraft first: a body or its stairs take milliseconds
        Craft? next = null;
        float nearest = float.PositiveInfinity;
        bool busy = false;
        foreach (var c in f.Craft.Values)
        {
            if (Airliner.KindOf(c.Dress.Type) is null || !c.Track.Any) continue;
            var s = c.Track.At(now);
            bool aboard = Carries(c);
            float near = float.PositiveInfinity;
            var there = f.Frame.ToEcef(s.X, 0, -s.Y);
            var at = GlobalPos.FromEcef(there);
            foreach (var e in _eyes) near = Mathf.Min(near, (float)e.HorizontalDistanceTo(at));
            bool slow = s.Speed < BodySpeed && (s.Look & TrafficLook.Airborne) == 0;
            bool want = aboard || slow && near < (c.Body != null ? BodyOut : BodyIn);
            if (!want) { if (c.Body != null) Unbody(c); continue; }
            byte doors = Doors(s.Look);
            if (c.Body == null)
            {
                if (near < nearest) (next, nearest) = (c, near);
                continue;
            }
            var body = c.Body;
            if (!IsInstanceValid(body) || !body.IsNodeReady()) continue;
            if (body.DoorsOpen != doors) body.DoorsOpen = doors;
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            // (a bridge serves the front door: no stairs there)
            busy |= Stairs(vehicles, body, c.Bridge != null ? (byte)(doors & ~1) : doors, !busy);
            Took("stairs", t1);
        }
        if (_warming || _landing || busy || next == null || _bodies >= MostBodies || Airliner.KindOf(next.Dress.Type) is not { } its || Airliner.For(its) is not { } ride) return;
        if (!Headless && !Avatar.Fleet.FleetModels.Ready(next.Dress.Type, next.Dress.Scheme)) return;
        _bodies++;
        var there0 = next.Track.At(now);
        var (pos, _) = Place(f, next, there0, origin, 1f);
        var place = origin.ToGlobal(pos);
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        vehicles.Place(new VehicleState(its, place, TrueNorth.OffsetYaw(place, -there0.Heading), Vector3.Zero, ride.MaxHealth, EngineOn: false, Wrecked: false, Throttle: 0f,
            SpawnedAt: VehicleState.Now, Flags: ride.PackFlags() & ~(15 << 13) | Doors(there0.Look) << 13), BodyName(f, next));
        Took("a body", t0);
    }

    /// <summary>Stairs at the open doors, taken away before they shut: until ramp vehicles bring them. One at a time, if it <paramref name="may"/>; whether one was put.</summary>
    /// <remarks>Where they stand is worked out at one look, and they are put there at the next: each takes milliseconds (#2645).</remarks>
    private static bool Stairs(VehicleManager vehicles, VehicleBody body, byte doors, bool may)
    {
        bool put = false;
        string name = StairsPrefix + body.Name.ToString()[VehicleBody.RailPrefix.Length..];
        foreach (int door in AirstairsDock.A320Doors)
        {
            var there = vehicles.GetNodeOrNull<VehicleBody>($"{name}_{door}");
            bool open = (doors >> door & 1) != 0;
            if (open && there == null && body.Posed)
            {
                if (!may || put) continue;
                string its = $"{name}_{door}";
                if (_docked is { } d && d.Name == its) { _docked = null; put = vehicles.Place(d.At, its) != null; }
                else if (AirstairsDock.DockedTo(body.Capture() with { Name = name }, door) is { } at) (_docked, put) = ((its, at), true);
            }
            else if (!open && there != null && !there.IsQueuedForDeletion()) there.QueueFree();
        }
        return put;
    }

    private static (string Name, VehicleState At)? _docked;

    private static void Unbody(Craft c)
    {
        if (c.Body is not { } body) return;
        c.Body = null;
        if (!IsInstanceValid(body)) return;
        if (body.GetParent() is VehicleManager vehicles) Stairs(vehicles, body, 0, false);
        body.QueueFree();
    }

    /// <summary>
    /// Out of the airport's hands, and with somebody aboard: it flies on straight, up to a height no mountain here reaches, until nobody
    /// is. False when it may go.
    /// </summary>
    private bool Beyond(Field f, Host h, ushort number, double now)
    {
        if (!f.Craft.TryGetValue(number, out var c) || !Carries(c)) { h.Beyond.Remove(number); return false; }
        if (!h.Beyond.TryGetValue(number, out var s)) s = c.Track.Last;
        var more = new List<(ushort, AircraftSample)>();
        while (s.T < now + Ahead)
        {
            float climb = s.H < 5500f ? 9f : 0f;
            float speed = Mathf.Min(s.Speed + 0.4f, 200f), dt = (float)Every;
            float vx = Mathf.Sin(s.Heading) * speed, vy = Mathf.Cos(s.Heading) * speed, vz = s.Vz + Mathf.Clamp(climb - s.Vz, -0.6f, 0.6f);
            s = s with
            {
                T = s.T + dt, X = s.X + (s.Vx + vx) / 2 * dt, Y = s.Y + (s.Vy + vy) / 2 * dt, H = s.H + (s.Vz + vz) / 2 * dt, Vx = vx, Vy = vy, Vz = vz,
                Pitch = Mathf.MoveToward(s.Pitch, climb > 0 ? 0.08f : 0.03f, 0.01f), Bank = Mathf.MoveToward(s.Bank, 0f, 0.02f), Flaps = 0,
                Look = (s.Look | TrafficLook.Airborne) & ~TrafficLook.GearDown,
            };
            c.Track.Add(s);
            more.Add((number, s));
        }
        h.Beyond[number] = s;
        if (more.Count > 0) Send(f, h.Peers, more, MethodName.Move);
        return true;
    }

    /// <summary>The wind its runway in use was last chosen by (from, m/s).</summary>
    public (double From, double Speed) WindAt(Field f) => f.Host?.Wind ?? default;

    /// <summary>For the checks: an airport's controller's cost, ms for a step and the worst one.</summary>
    public (double Step, double Worst) StepMs(Field f) => f.Host is { } h ? (h.StepMs, h.WorstMs) : (0, 0);
}
