using System.Diagnostics;
using System.Globalization;
using System.Text;
using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Vehicles;
using UnitSport.World;

namespace UnitSport.Airports.Traffic;

/// <summary>
/// The airports' aircraft in the running game (#2606).
/// <list type="bullet">
/// <item><c>--airtrafficcheck hour [--minutes 60] [--checkspeed 8]</c>, offline: the flights of an airport near the player, for so long on
/// their clock. ok when aircraft landed and left at their flights' times, none was ever in another, none jumped or left the ground it
/// rolls on, and none was given up or stood for ever; what it cost is written too.</item>
/// <item><c>--airtrafficcheck server|a|b [--seconds 200]</c> (<c>tools/airtrafficcheck.sh</c>): every peer writes where it has each
/// aircraft at the same moments of the flights' clock (<c>at t number x y z ...</c>, ECEF), and the script compares them. <b>a</b> also
/// steps aboard one that is about to leave and stays aboard; <b>b</b> comes later and sees it all from further away.</item>
/// </list>
/// </summary>
public partial class AirTrafficCheck : Node
{
    public static string? Role => CmdArgs.Value("--airtrafficcheck", notFlag: true);

    private readonly string _role;
    private readonly Func<FootPlayer?> _local;
    private double _started = double.NaN, _nextWrite = double.NaN, _nextLook, _wait;
    private bool _done;

    public AirTrafficCheck(string role, Func<FootPlayer?> local)
    {
        Name = "AirTrafficCheck";
        (_role, _local) = (role, local);
        ProcessPhysicsPriority = 10;
    }

    private void Log(FormattableString s) => GD.Print($"[airtrafficcheck {_role}] {FormattableString.Invariant(s)}");

    private void Finish(bool ok, FormattableString why)
    {
        if (_done) return;
        _done = true;
        Log($"RESULT: {(ok ? "ok" : "FAILED")} ({FormattableString.Invariant(why)})");
        if (_role != "server") GetTree().Quit(ok ? 0 : 1);
    }

    /// <summary>An offline tool run starts in the free camera: on foot, as the key does it, asked again until there is a body.</summary>
    internal static void OnFoot(FootPlayer? me, double clock, ref double pressed)
    {
        if (me != null || clock < pressed + 3) return;
        pressed = clock;
        Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = true });
        Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = false });
    }

    private double _pressed;

    private static double Arg(string name, double or) => CmdArgs.Double(name) ?? or;

    public override void _PhysicsProcess(double delta)
    {
        if (_done || AirTraffic.Instance is not { } air) return;
        _wait += delta / Math.Max(1, Engine.TimeScale);
        if (_role == "hour") OnFoot(_local(), _wait, ref _pressed);
        var field = air.Fields.FirstOrDefault(f => f.Craft.Count > 0 || _role == "hour" && f.Epoch > 0);
        if (field == null || _role != "server" && _local() is not { Placed: true })
        {
            if (_wait > 400 && _role != "server") Finish(false, $"no air traffic after {_wait:0} s: {air.Fields.Count} airports, player {_local() != null}");
            return;
        }
        double now = AirTraffic.Clock;
        if (double.IsNaN(_started))
        {
            _started = now;
            Log($"{field.Code} at {AirTraffic.At(now):yyyy-MM-dd HH:mm:ss} UTC: {field.Craft.Count} aircraft");
            if (_role == "hour") Begin(air, field);
            if (_done) return;
        }
        if (_role == "hour") Hour(air, field, now);
        else Peer(air, field, now);
    }

    // ---- an hour of flights ----------------------------------------------------------------------------

    private readonly Dictionary<TrafficEventKind, int> _said = [];
    private readonly List<double> _lateIn = [], _lateOut = [];
    private readonly HashSet<string> _in = [], _out = [];
    private readonly HashSet<(ushort, ushort)> _overlaps = [];
    private readonly Dictionary<ushort, AircraftSample> _was = [];
    private readonly Dictionary<ushort, double> _still = [];
    private readonly HashSet<string> _bodies = [], _stairs = [], _bare = [];
    /// <summary>Since when a rear door is open with no stairs docked at it.</summary>
    private readonly Dictionary<string, double> _open = [];
    private readonly HashSet<int> _held = [];
    private int _jumps, _off, _checks, _bodyOff, _shown;
    private double _windSince = double.PositiveInfinity;
    private int _windOff;
    private double _physics, _worstPhysics, _longest, _minutes;
    private long _frames;
    private double _frameMs;

    private void Begin(AirTraffic air, AirTraffic.Field field)
    {
        _minutes = Arg("--minutes", 60);
        // a small airport has hours without a flight, and without --date they follow the real clock, nights too: said at once, not as "0 came, 0 left" (#3148)
        DateTime from = AirTraffic.At(_started), to = from.AddMinutes(_minutes);
        if (AirportFlights.Book(field.Code)?.Between(from, to).Exists(x => x.Blocks >= from && x.Blocks < to && x is { Stand: not null, Cancelled: false }) != true)
        {
            string clock = Core.Calendar.Pinned == null ? "the real clock: give --date and --time, as HOUR=1 tools/airtrafficcheck.sh does" : "the given date and time";
            Finish(false, $"no flights to check at {field.Code} from {from:yyyy-MM-dd HH:mm} to {to:HH:mm} UTC, by {clock}");
            return;
        }
        if (CmdArgs.Double("--checkspeed") is { } speed) SimClock.Schedule(speed, ClockSync.ServerNow);
        air.Said += (code, e) =>
        {
            if (code != field.Code) return;
            _said[e.Kind] = _said.GetValueOrDefault(e.Kind) + 1;
            if (e.Kind is TrafficEventKind.OnBlocks or TrafficEventKind.Pushback or TrafficEventKind.Airborne or TrafficEventKind.Touchdown or TrafficEventKind.Diverts or TrafficEventKind.Blocked
                or TrafficEventKind.Unblocked or TrafficEventKind.WayClosed or TrafficEventKind.WayFree or TrafficEventKind.Rerouted or TrafficEventKind.GoesPast or TrafficEventKind.StandsAside or TrafficEventKind.TakenOver)
                Log($"{e} #{e.Aircraft}");
            // held by whoever stands in its way, the player of this check for one: as long as they do (#2916)
            if (e.Kind == TrafficEventKind.Blocked) _held.Add(e.Aircraft);
            if (e.Kind is TrafficEventKind.Unblocked or TrafficEventKind.TakenOver) _held.Remove(e.Aircraft);
            if (e.Flight.Length == 0 || AirportFlights.Book(code)?.Find(e.Flight, e.At) is not { } flight) return;
            if (e.Kind == TrafficEventKind.OnBlocks) { _in.Add(e.Flight); _lateIn.Add((e.At - flight.Blocks).TotalMinutes); }
            if (e.Kind == TrafficEventKind.Pushback) { _out.Add(e.Flight); _lateOut.Add((e.At - flight.Blocks).TotalMinutes); }
        };
    }

    private void Hour(AirTraffic air, AirTraffic.Field f, double now)
    {
        _frames++;
        _physics += air.Ms.Physics;
        _worstPhysics = Math.Max(_worstPhysics, air.Ms.Physics);
        if (now < _nextLook) return;
        double dt = _nextLook > 0 ? now - (_nextLook - 1) : 1;
        _nextLook = now + 1;
        var on = new List<(ushort N, AirTraffic.Craft C, Footprint F)>();
        foreach (var (n, c) in f.Craft)
        {
            if (!c.Track.Any) continue;
            var s = c.Track.At(now);
            _checks++;
            if (_was.TryGetValue(n, out var w))
            {
                double gone = Math.Sqrt((s.X - w.X) * (s.X - w.X) + (s.Y - w.Y) * (s.Y - w.Y) + (s.H - w.H) * (s.H - w.H));
                if (gone > Math.Max(s.Speed, w.Speed) * (s.T - w.T) * 1.3 + 1.5 && _jumps++ < 5) Log($"JUMP #{n} {c.Card.Callsign} {gone:0.0} m in {s.T - w.T:0.00} s at {s.Speed:0.0} m/s");
                bool moving = (s.Look & TrafficLook.Engines) != 0 && gone < 0.05;
                _still[n] = moving ? _still.GetValueOrDefault(n) + (s.T - w.T) : 0;
                if (!_held.Contains(n)) _longest = Math.Max(_longest, _still[n]);
            }
            _was[n] = s;
            if (s.H < 15) on.Add((n, c, new Footprint(c.Frame, s.X, s.Y, s.Heading)));
            // on the ground it is on the ground, and a body is where the track is
            if (c.Body is { } b && IsInstanceValid(b) && b.Posed)
            {
                _bodies.Add(b.Name);
                if (_role == "hour" && b.GlobalPosition.DistanceTo(c.Position) > 0.02 && _bodyOff++ < 5) Log($"BODY OFF {b.Name}: {b.GlobalPosition} not {c.Position}");
                if (s.H == 0 && air.GroundUnder(c.Position) is { } g && Math.Abs(g - c.Position.Y) > 0.1 && _off++ < 5) Log($"OFF THE GROUND #{n}: {c.Position.Y - g:0.00} m");
                string name = b.Name;
                var stairs = VehicleManager.Instance?.GetNodeOrNull<VehicleBody>($"{AirTraffic.StairsPrefix}{name[VehicleBody.RailPrefix.Length..]}_2");
                if (stairs is { StairsDockedAt: not null }) _stairs.Add(name);
                // an open door is no door without its stairs: half a minute of the clock to bring them
                if ((b.DoorsOpen & 4) == 0 || stairs is { StairsDockedAt: not null }) _open.Remove(name);
                else if (!_open.TryGetValue(name, out double since)) _open[name] = now;
                else if (now - since > 30 && _bare.Add(name)) Log($"NO STAIRS at {name}: {(stairs == null ? "none there" : $"{b.GlobalPosition.DistanceTo(stairs.GlobalPosition):0.0} m from its middle, not docked")}");
            }
        }
        for (int i = 0; i < on.Count; i++)
            for (int j = i + 1; j < on.Count; j++)
                if (on[i].F.Touches(on[j].F) && _overlaps.Add((on[i].N, on[j].N)) && _shown++ < 8)
                    Log($"OVERLAP {AirTraffic.At(now):HH:mm:ss} #{on[i].N} {on[i].C.Card.Callsign} and #{on[j].N} {on[j].C.Card.Callsign}");
        // the runway in use goes by the air's own wind (#2643); a new day's takes a turn of the worker (offline the wind never changes)
        var wind = AirLiftField.WindNow;
        bool blows = air.WindAt(f) == (wind.FromBearingDeg, wind.Speed);
        if (blows) _windSince = now;
        else if (now - _windSince > 60 && _windOff++ < 3) Log($"WIND {air.WindAt(f)}, the air's {wind} on day {AirLiftField.DayNow}");
        if (now < _started + _minutes * 60) return;
        Verdict(air, f, now);
    }

    private void Verdict(AirTraffic air, AirTraffic.Field f, double now)
    {
        // every flight whose time was in the hour, less the quarter of an hour it may be late at the end
        DateTime from = AirTraffic.At(_started).AddMinutes(1), to = AirTraffic.At(now).AddMinutes(-15);
        var due = AirportFlights.Book(f.Code)?.Between(from, to).Where(x => x.Blocks > from && x.Blocks < to && x is { Stand: not null, Cancelled: false }).ToList() ?? [];
        var never = due.Where(x => !(x.Direction == FlightDirection.Arrival ? _in : _out).Contains(x.Id)).ToList();
        foreach (var x in never.Take(8)) Log($"NEVER {x.Direction} {x.Callsign} {x.Blocks:HH:mm} stand {x.Stand}");
        var (step, worst) = air.StepMs(f);
        Log($"{string.Join(", ", _said.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value}"))}");
        Log($"on blocks late, min: {Late(_lateIn)}; pushed back late, min: {Late(_lateOut)}; {due.Count} flights due, {never.Count} never came or left");
        Log($"{_checks} places looked at: {_overlaps.Count} overlaps, {_jumps} jumps, {_off} off the ground, {_bodyOff} bodies off their track; {_bodies.Count} bodies, {_stairs.Count} with stairs, {_bare.Count} with an open door and none; longest stop with engines running {_longest:0} s");
        Log($"wind: {(_windOff == 0 ? "the runway's the same as the air's" : "the runway's NOT the air's")}");
        Log($"cost: main thread {_physics / Math.Max(1, _frames):0.000} ms a physics frame (worst mean {_worstPhysics:0.00}); worker {step:0.00} ms for {0.5 * Math.Max(1, SimClock.Scale):0.0} s, worst {worst:0.0} ms; {Engine.GetFramesPerSecond()} fps");
        bool flew = _said.GetValueOrDefault(TrafficEventKind.OnBlocks) > 0 && _said.GetValueOrDefault(TrafficEventKind.Pushback) > 0 && _said.GetValueOrDefault(TrafficEventKind.Airborne) > 0;
        bool ok = flew && _overlaps.Count == 0 && _jumps == 0 && _off == 0 && _bodyOff == 0 && never.Count == 0 && _longest < 900 && _bodies.Count > 0 && _bare.Count == 0 && _windOff == 0;
        Finish(ok, $"{_minutes:0} minutes at {f.Code}: {_said.GetValueOrDefault(TrafficEventKind.OnBlocks)} came, {_said.GetValueOrDefault(TrafficEventKind.Airborne)} left");
    }

    private static string Late(List<double> l)
    {
        if (l.Count == 0) return "none";
        l.Sort();
        return FormattableString.Invariant($"median {l[l.Count / 2]:0.0}, 95 % {l[(int)(l.Count * 0.95)]:0.0}, most {l[^1]:0.0}");
    }

    // ---- the peers against each other ------------------------------------------------------------------

    private readonly StringBuilder _lines = new();
    private int _written;
    private int _stage;
    private double _stageAt;
    private string _deck = "";
    private Vector3 _from;
    private float _carried;

    private void Peer(AirTraffic air, AirTraffic.Field f, double now)
    {
        if (double.IsNaN(_nextWrite)) _nextWrite = Math.Ceiling(now) + 1;
        if (now >= _nextWrite && VehicleManager.Instance?.Origin is { } origin)
        {
            _nextWrite = Math.Floor(now) + 1;
            foreach (var (n, c) in f.Craft)
            {
                if (!c.Track.Any) continue;
                // where it is on this peer in this frame, and how it goes: the script brings both to one moment
                var s = c.Track.At(now);
                var at = air.PlaceNow(f, c, now);
                var e = origin.ToGlobal(at).Ecef;
                var v = origin.Frame.EcefDirection(at, origin.Frame.WorldOfEnu(at, new Vector3(s.Vx, s.Vz, -s.Vy)));
                _lines.Append(string.Create(CultureInfo.InvariantCulture, $"[airtrafficcheck {_role}] at {now:F3} {n} {e.X:F3} {e.Y:F3} {e.Z:F3} {v.X:F3} {v.Y:F3} {v.Z:F3} {s.Heading:F4} {(int)s.Look} {(c.Body != null ? 1 : 0)}\n"));
            }
            if (Ramp.AirRamp.Instance is { } ramp) foreach (string l in ramp.Lines()) _lines.Append(CultureInfo.InvariantCulture, $"[airtrafficcheck {_role}] ramp {now:F3} {l}\n");
            if (Ramp.AirRamp.Instance is { } services) foreach (string l in services.ServiceLines()) _lines.Append(CultureInfo.InvariantCulture, $"[airtrafficcheck {_role}] airside {now:F3} {l}\n");
            if (_lines.Length > 0) { _lines.Length--; GD.Print(_lines.ToString()); _lines.Clear(); _written++; }
        }
        if (_role == "server") Calls(f, now);
        if (_role == "a") Ride(air, f, now);
        if (_role == "b") Watch(f, now);
        if (_role != "server" && now > _started + Arg("--seconds", 200))
            Finish(_written > 60 && (_role != "a" || _stage == 3) && (_role != "b" || _seenAboard > 20 && _seenOff == 0),
                $"{_written} moments written, {air.BytesIn / 1024.0 / Math.Max(1, now - _started):0.00} KiB/s received{(_role == "a" ? $", aboard stage {_stage}, carried {_carried:0} m" : $", A seen aboard {_seenAboard} times, {_seenOff} out of place")}");
    }

    private int _called;

    /// <summary>The server: a taxiway closed, and a car that burns on it, once both clients are there (#3006); each works the drives out by itself.</summary>
    private void Calls(AirTraffic.Field f, double now)
    {
        if (_called > 1 || now < _started + (_called == 0 ? Arg("--callsat", 420) : Arg("--callsat", 420) + 200) || Ramp.AirCalls.Instance is not { } calls || calls.Taxiway(f.Code) is not { } at) return;
        if (_called++ == 0) calls.Raise(f.Code, Ramp.AirCallKind.Blocked, at);
        else Log($"a car burns: {calls.Wreck(f.Code, at)}");
    }

    /// <summary>A: into an aircraft whose doors are open, and off with it.</summary>
    private void Ride(AirTraffic air, AirTraffic.Field f, double now)
    {
        if (_local() is not { } me) return;
        switch (_stage)
        {
            case 0:
                // the next to leave of those with their doors open: over to it, and in once it is one to walk into
                if (_ride == null)
                {
                    var next = f.Craft.Values.Where(c => c.Track.Any && c.Dress.Type.Walkable && (c.Track.At(now).Look & TrafficLook.DoorsOpen) != 0)
                        .Select(c => (C: c, D: Leaves(f, c, now))).Where(x => x.D is { } d && d.Blocks > AirTraffic.At(now).AddMinutes(4.5)).OrderBy(x => x.D!.Blocks).FirstOrDefault();
                    if (next.C == null || VehicleManager.Instance?.Origin is not { } origin) break;
                    _ride = next.C;
                    var s = _ride.Track.At(now);
                    var at = air.PlaceNow(f, _ride, now);
                    // to its left, behind the wing, where the stairs come
                    var left = origin.Frame.WorldOfEnu(at, new Vector3(-Mathf.Cos(s.Heading), 0f, -Mathf.Sin(s.Heading)));
                    me.PlaceAt(at + left * 32f + Vector3.Up, 0f);
                    Log($"goes to {_ride.Card.Callsign}, which leaves as {next.D!.Callsign} at {next.D.Blocks:HH:mm}");
                }
                if (_ride.Body is { DoorsOpen: not 0, Posed: true } b && FootPlayer.SeatStandSpot(b, 40) is { } spot)
                {
                    me.StepAboardAt(spot);
                    _deck = "v:" + b.Name;
                    (_stage, _stageAt) = (1, now);
                    Log($"steps aboard {b.Name}");
                }
                break;
            case 1:
                if (me.DeckOn == _deck) { (_stage, _from) = (2, me.GlobalPosition); Log($"aboard"); }
                else if (now - _stageAt > 15) Finish(false, $"not aboard 15 s after stepping in (deck '{me.DeckOn}')");
                break;
            case 2:
            case 3:
                _carried = Math.Max(_carried, me.GlobalPosition.DistanceTo(_from));
                if (me.DeckOn != _deck) Finish(false, $"fell off after {_carried:0} m (deck '{me.DeckOn}')");
                if (_carried > 60) _stage = 3;
                break;
        }
    }

    private AirTraffic.Craft? _ride;

    /// <summary>The flight an aircraft on its stand leaves as: its own, or the one after the flight it came as.</summary>
    internal static Flight? Leaves(AirTraffic.Field f, AirTraffic.Craft c, double now)
    {
        if (AirportFlights.Book(f.Code) is not { } book) return null;
        var at = AirTraffic.At(now);
        var its = book.Between(at.AddHours(-12), at.AddHours(3)).Where(x => x.Callsign == c.Card.Callsign).MinBy(x => Math.Abs((x.Blocks - at).TotalMinutes));
        return its is { Direction: FlightDirection.Arrival, Turn: { } turn } ? book.Find(turn, at) : its;
    }

    private int _seenAboard, _seenOff;
    private double _seenFrom = double.NaN;
    private bool _seenIn;
    private double _heldTo;

    /// <summary>B: A's copy stands in the cabin of B's own copy of the aircraft, wherever that is.</summary>
    private void Watch(AirTraffic.Field f, double now)
    {
        foreach (var node in GetTree().GetNodesInGroup(FootPlayer.Group))
        {
            if (node is not FootPlayer { Npc: false, Aboard: true } p || p == _local() || !p.DeckOn.StartsWith("v:" + VehicleBody.RailPrefix, StringComparison.Ordinal)) continue;
            if (VehicleManager.Instance?.GetNodeOrNull<VehicleBody>(p.DeckOn[2..]) is not { Posed: true } b) continue;
            // held up on a full PC, a moving aircraft waits at its last sample, then jumps to where it should be, and who is aboard is drawn
            // there a moment later: those seconds are left out, as airtrafficcheck.py leaves them out
            foreach (var c in f.Craft.Values)
                if (c.Body == b && c.Track.Any && c.Track.Last is { Speed: > 0 } last && last.T < now) _heldTo = now + 3;
            if (now < _heldTo) continue;
            var inside = b.GlobalTransform.AffineInverse() * p.GlobalPosition;
            _seenAboard++;
            // the cabin: 27 rows, 1.9 m either side, its floor 3.4 m up; the body's pitch is not in its own transform
            bool off = Math.Abs(inside.X) > 2.2 || inside.Y is < 1f or > 8f || Math.Abs(inside.Z) > 19;
            // as it boards, that it is aboard may come before where: a second at most, drawn where it was and never at the origin
            if (double.IsNaN(_seenFrom)) _seenFrom = now;
            _seenIn |= !off;
            if (off && (_seenIn || now > _seenFrom + 1 || inside.Length() < 0.5f) && _seenOff++ < 5) Log($"A out of place in {b.Name}: {inside}");
        }
    }
}
