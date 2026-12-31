using System.Diagnostics;
using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Traffic;
using UnitSport.Avatar;
using UnitSport.Avatar.Fleet;
using UnitSport.Core;
using UnitSport.Vehicles;

namespace UnitSport.Airports.People;

/// <summary>
/// The passengers and crew in the airports' aircraft (#3049), in a client's world: the cabins near the camera get their
/// <see cref="CabinPeople"/>, at the stand, on the way and at the next stand, for the body stays the same. Who sits there is
/// <see cref="CabinStay"/>'s, from the flights and the clock; nothing is sent. See <c>docs/notes/world/airport-cabin-people.md</c>.
/// </summary>
public partial class AirportCabins : Node
{
    /// <summary>A cabin has its people while the camera is this near its walls, and until it is so far, metres: in the bridge, not on the apron.</summary>
    private const float NearM = 12, FarM = 16;
    private const double LookSeconds = 0.5;
    /// <summary>A bridge that was told to go to the door has opened it about so long after, s.</summary>
    private const double BridgeTakes = 45;

    /// <summary>What this peer saw of an aircraft that stands still in the world.</summary>
    private sealed class Seen
    {
        public (string, string)? Came;
        public DateTime? Opened;
        public CabinPeople? People;
        public int Round;
    }

    private readonly Dictionary<string, Seen> _seen = [];
    private readonly List<string> _gone = [];
    private readonly List<CabinPassenger> _who = [];
    private double _next;
    private int _round;

    public static AirportCabins? Instance { get; private set; }
    /// <summary>Off for a measurement.</summary>
    public bool Shown { get; set; } = true;
    /// <summary>The main thread's step, ms.</summary>
    public double StepMs { get; private set; }

    public override void _EnterTree() { Name = "AirportCabins"; Instance = this; }
    public override void _ExitTree() { if (Instance == this) Instance = null; }

    /// <summary>The people of the cabin of a body, while they are shown.</summary>
    public CabinPeople? Of(string body) => _seen.TryGetValue(body, out var s) && s.People is { } p && IsInstanceValid(p) ? p : null;

    /// <summary>A cabin has its people: the camera is in it or near (<see cref="Terminal.HallLight"/> lights them).</summary>
    public bool Any => _seen.Values.Any(s => s.People is { } p && IsInstanceValid(p));

    /// <summary>Whether a place is inside a cabin that has its people.</summary>
    public bool Holds(Vector3 at) => _seen.Values.Any(s => s.People is { } p && IsInstanceValid(p) && p.IsInsideTree() && p.Holds(at));

    public override void _Process(double delta)
    {
        long from = Stopwatch.GetTimestamp();
        if (GameClock.Now >= _next && AirTraffic.Instance is { } traffic && GetViewport()?.GetCamera3D() is { } camera)
        {
            _next = GameClock.Now + LookSeconds;
            Look(traffic, camera.GlobalPosition);
        }
        foreach (var s in _seen.Values) if (s.People is { } p && IsInstanceValid(p)) p.Step();
        StepMs = Stopwatch.GetElapsedTime(from).TotalMilliseconds;
    }

    private void Look(AirTraffic traffic, Vector3 eye)
    {
        _round++;
        double clock = AirTraffic.Clock;
        foreach (var e in traffic.UnderWay)
            if (e.Plane is { } plane && IsInstanceValid(plane) && traffic.EnRouteOf(e.Body) == e)
                Look(plane, e.Dress.Type, new CabinCraft(e.Card.Callsign, e.Card.Type, true, false), null, eye);
        foreach (var f in traffic.Fields)
            foreach (var c in f.Craft.Values)
            {
                if (c.Body is not { } body || !IsInstanceValid(body) || !c.Dress.Type.Walkable || !c.Track.Any || traffic.EnRouteOf(body.Name) != null) continue;
                var look = c.Track.At(clock).Look;
                bool moves = (look & (TrafficLook.Engines | TrafficLook.Airborne)) != 0;
                var bridge = c.Bridge is { Out: true } b ? AirTraffic.At(b.At + BridgeTakes) : (DateTime?)null;
                Look(body, c.Dress.Type, new CabinCraft(c.Card.Callsign, c.Card.Type, moves, (look & (TrafficLook.DoorsOpen | TrafficLook.FrontDoor)) != 0, bridge), f.Code, eye);
            }
        foreach (var (name, s) in _seen)
            if (s.Round != _round) { Drop(s); _gone.Add(name); }
        foreach (string name in _gone) _seen.Remove(name);
        _gone.Clear();
    }

    private void Look(VehicleBody body, Fleet.AircraftType type, CabinCraft craft, string? airport, Vector3 eye)
    {
        string name = body.Name;
        if (!_seen.TryGetValue(name, out var s)) _seen[name] = s = new Seen();
        s.Round = _round;
        var now = AirportFlights.Now;
        if (craft.Moves) (s.Came, s.Opened) = ((craft.Callsign, craft.Type), null);
        else s.Opened ??= craft.Opened ?? (craft.Open && s.Came != null ? now : null);
        if (!body.IsNodeReady() || body.Visual is not { } visual) return;
        var cabin = FleetCabin.Of(type);
        var at = visual.GlobalTransform.AffineInverse() * eye;
        float far = new Vector3(MathF.Max(0, MathF.Abs(at.X) - cabin.Inner), at.Y < cabin.Floor ? cabin.Floor - at.Y : MathF.Max(0, at.Y - cabin.Ceiling),
            at.Z < -cabin.Front ? -cabin.Front - at.Z : MathF.Max(0, at.Z + cabin.Rear)).Length();
        bool there = s.People is { } old && IsInstanceValid(old) && old.GetParent() == visual;
        if (!Shown || far > (there ? FarM : NearM)) { Drop(s); return; }
        var book = airport != null ? AirportFlights.Book(airport) : null;
        var way = airport != null && !craft.Moves && CabinStay.Of(book, craft.Callsign, now)?.Stand is { } stand && Terminal.AirportTerminals.Instance is { } halls ? halls.WayTo(airport, stand) : GateWay.Bridged;
        bool crew = CabinStay.Who(craft with { Opened = s.Opened, Came = craft.Moves ? null : s.Came, Walk = way.Walk, Later = way.Later }, book, now, Passenger.PassengerPlaces.Cabin(type), _who,
            way.Way == ApronWay.Bus ? (f, n) => ByBus(airport!, f, n) : null);
        // (freight came: nobody is to get off)
        if (craft.Moves && _who.Count == 0) s.Came = null;
        if (!there)
        {
            Drop(s);
            if (_who.Count == 0 && !crew) return;
            s.People = new CabinPeople(cabin);
            visual.AddChild(s.People);
        }
        s.People!.Show(_who, crew, stands: craft is { Open: true, Moves: false }, at, body);
    }

    /// <summary>When those a cabin shows of a flight sit down or get up: with their buses as they are on this peer (#3102).</summary>
    private static DateTime[]? ByBus(string airport, Flight flight, int people)
    {
        if (Ramp.AirRamp.Instance is not { } ramp) return null;
        double now = AirTraffic.Clock;
        var l = BusSeats.Of(ramp.BusesOf(airport, flight.Id), people, t => ramp.Find(airport, t) is { } bus && now >= t.Run.Begins ? Math.Max(0, now - bus.Clock) : 0);
        return l == null ? null : Array.ConvertAll(l, AirTraffic.At);
    }

    private static void Drop(Seen s)
    {
        if (s.People is { } p && IsInstanceValid(p)) p.QueueFree();
        s.People = null;
    }
}

/// <summary>
/// The people of one cabin, a child of the aircraft as it is drawn, so they go with it. Still figures in batches, placed only when somebody
/// sits down or gets up; the few nearest the camera are figures that breathe and look about, one posed a frame. No collision: nobody is in
/// a player's way, and who sits where a player sits is not drawn.
/// </summary>
public partial class CabinPeople : Node3D
{
    private const int Figures = 6;
    private const float FigureM = 4.5f;

    private readonly FleetCabin _cabin;
    private readonly List<(int Look, int Pose, Transform3D At, float Dist)> _all = [];
    private readonly List<CabinPassenger> _who = [];
    private readonly HashSet<int> _blocked = [], _nowBlocked = [];
    private readonly CrowdBatch?[] _batches = new CrowdBatch?[CrowdLooks.Count * CrowdLooks.CabinPoses];
    private readonly SkinnedFigure?[] _figures = new SkinnedFigure?[Figures];
    /// <summary>Who each figure is, of <see cref="_all"/>; -1 nobody.</summary>
    private readonly int[] _is = new int[Figures], _near = new int[Figures];
    private readonly Vector3[] _joints = new Vector3[TerminalPoser.Joints];
    private readonly Aabb _bounds;
    private Material? _look;
    private bool _crew, _stands, _placed;
    private int _turn, _detail = -1;

    public CabinPeople(FleetCabin cabin)
    {
        _cabin = cabin;
        Name = "CabinPeople";
        _bounds = new Aabb(new Vector3(-cabin.Inner, cabin.Floor - 0.5f, -cabin.Front), new Vector3(cabin.Inner * 2, 3, cabin.Front - cabin.Rear));
        Array.Fill(_is, -1);
    }

    /// <summary>For the checks: passengers and crew shown, those of them with bones, the seats they have.</summary>
    public int Passengers { get; private set; }
    public int Crew { get; private set; }
    public int Moving { get; private set; }
    public IEnumerable<int> Seats => _who.Where(p => !_blocked.Contains(p.Seat)).Select(p => p.Seat);
    /// <summary>The passengers' seats where a player is: nobody is drawn there.</summary>
    public IReadOnlySet<int> Hidden => _blocked;
    internal bool Holds(Vector3 world) => _bounds.HasPoint(GlobalTransform.AffineInverse() * world);
    /// <summary>Everybody is drawn: no pose waits to be made.</summary>
    public bool Settled => _placed;

    /// <param name="eye">The camera, in the cabin's frame.</param>
    /// <param name="craft">The aircraft whose cabin this is.</param>
    internal void Show(List<CabinPassenger> who, bool crew, bool stands, Vector3 eye, VehicleBody craft)
    {
        _nowBlocked.Clear();
        string deck = World.TransitService.KeyOf(craft);
        foreach (var body in Interiors.InteriorNode.BeamBodies)
        {
            // where they are on its deck, which every peer has of everybody aboard: in the world the aircraft and who is in it can be a frame
            // apart, at take-off more than a row of seats (#3498)
            if (body is not Player.FootPlayer aboard || !IsInstanceValid(body) || aboard.DeckOn != deck) continue;
            var at = aboard.DeckPos;
            foreach (var p in who)
                if (_cabin.Seats[p.Seat].Hip is var hip && MathF.Abs(hip.X - at.X) < 0.22f && MathF.Abs(hip.Z - at.Z) < 0.4f) _nowBlocked.Add(p.Seat);
        }
        bool same = crew == _crew && stands == _stands && who.Count == _who.Count && _nowBlocked.SetEquals(_blocked);
        for (int i = 0; same && i < who.Count; i++) same = who[i] == _who[i];
        if (CrowdLooks.Restyled(ref _detail))
        {
            for (int i = 0; i < _batches.Length; i++) { _batches[i]?.Free(); _batches[i] = null; }
            same = false;
        }
        if (!same)
        {
            _who.Clear();
            _who.AddRange(who);
            _blocked.Clear();
            _blocked.UnionWith(_nowBlocked);
            (_crew, _stands) = (crew, stands);
            Seat();
            _placed = false;
        }
        Nearest(eye);
    }

    private void Seat()
    {
        _all.Clear();
        Array.Fill(_is, -1);
        int cap = TerminalPeople.Cap;
        Passengers = Crew = 0;
        foreach (var p in _who)
        {
            if (_blocked.Contains(p.Seat) || Passengers >= cap) continue;
            var seat = _cabin.Seats[p.Seat];
            _all.Add((p.Look, (int)p.Hold, new Transform3D(Basis.Identity.Scaled(Vector3.One * CrowdLooks.Person(p.Look).Scale), new Vector3(seat.Hip.X, _cabin.Floor, seat.Hip.Z)), 0));
            Passengers++;
        }
        if (!_crew) return;
        var places = _cabin.Crew;
        for (int i = 0; i < places.Length; i++)
        {
            // the first two are one person's: on their feet by the open door, else in their seat
            if (i < 2 && places[i].Stands != _stands || i == 3 && _cabin.Rows * _cabin.SeatX.Length < 100) continue;
            int look = CrowdLooks.Crew(i == 2 ? 1 : 0);   // (the two side by side at the back differ)
            _all.Add((look, places[i].Stands ? CrowdLooks.CrewStands : CrowdLooks.CrewSits, new Transform3D(new Basis(Vector3.Up, places[i].Yaw).Scaled(Vector3.One * CrowdLooks.Person(look).Scale), places[i].At), 0));
            Crew++;
        }
    }

    private void Nearest(Vector3 eye)
    {
        Array.Fill(_near, -1);
        for (int i = 0; i < _all.Count; i++)
        {
            float d = (_all[i].At.Origin + new Vector3(0, 1, 0)).DistanceSquaredTo(eye);
            _all[i] = _all[i] with { Dist = d };
            if (d > FigureM * FigureM) continue;
            for (int k = 0; k < Figures; k++)
            {
                if (_near[k] >= 0 && _all[_near[k]].Dist <= d) continue;
                for (int m = Figures - 1; m > k; m--) _near[m] = _near[m - 1];
                _near[k] = i;
                break;
            }
        }
        bool changed = false;
        for (int k = 0; k < Figures; k++)
            if (_is[k] >= 0 && Array.IndexOf(_near, _is[k]) < 0) { _is[k] = -1; changed = true; }
        foreach (int i in _near)
        {
            if (i < 0 || Array.IndexOf(_is, i) >= 0) continue;
            _is[Array.IndexOf(_is, -1)] = i;
            changed = true;
        }
        if (changed) _placed = false;
    }

    /// <summary>Each frame: a pose that is missing is made, one figure moves, and the copies are placed when something changed.</summary>
    internal void Step()
    {
        _look ??= HumanMeshBuilder.FigureMaterial();
        if (!_placed) Place();
        for (int n = 0; n < Figures; n++)
        {
            int k = _turn = (_turn + 1) % Figures;
            if (_is[k] < 0 || _figures[k] is not { } f) continue;
            var (look, pose, _, _) = _all[_is[k]];
            f.Show(CrowdLooks.Skin(look, GripId.None));
            CrowdLooks.PoseCabin(f, pose, (look * 53 + _is[k] * 17) % 997, GameClock.Now, _joints);
            f.Visible = true;
            break;
        }
    }

    private void Place()
    {
        // every pose made first, one a frame: until then those that are made are drawn
        bool all = true;
        foreach (var (look, pose, _, _) in _all)
            if (CrowdLooks.CabinStill(look, pose) == null) { CrowdLooks.BakeCabin(look, pose); all = false; break; }
        for (int k = 0; k < Figures; k++)
        {
            if (_is[k] < 0) { if (_figures[k] is { } idle) idle.Visible = false; continue; }
            if (_figures[k] is not { } f)
            {
                _figures[k] = f = new SkinnedFigure { Name = $"Seated{k}", MaterialOverride = _look, Layers = 1u | Terminal.HallLight.Layer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
                AddChild(f);
            }
            if (f.Transform != _all[_is[k]].At) (f.Transform, f.Visible) = (_all[_is[k]].At, false);
        }
        foreach (var b in _batches) b?.Begin();
        Moving = 0;
        for (int i = 0; i < _all.Count; i++)
        {
            // (a figure takes over once it is posed: until then its still is there too)
            if (Array.IndexOf(_is, i) is >= 0 and var k)
            {
                Moving++;
                if (_figures[k]!.Visible) continue;
                all = false;
            }
            var (look, pose, at, _) = _all[i];
            if (CrowdLooks.CabinStill(look, pose) is not { } mesh) continue;
            ref var batch = ref _batches[look * CrowdLooks.CabinPoses + pose];
            if (batch == null) { batch = new CrowdBatch(this, $"Seated{look}Pose{pose}", mesh, _look!, _bounds, tinted: false, 16); batch.Begin(); }
            batch.Add(at);
        }
        foreach (var b in _batches) b?.End();
        _placed = all;
    }
}
