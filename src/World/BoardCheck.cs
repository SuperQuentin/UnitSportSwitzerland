using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.World;

/// <summary>
/// <c>--boardcheck server|a|b</c> (#2105 B1b, <c>tools/boardnetcheck.sh</c>): boarding the server's timetabled buses over the
/// network, on <c>fixture:junction</c>'s bus line (<c>--busline fixture</c>, <c>--servertraffic</c>).
/// <list type="bullet">
/// <item><b>server</b>: every second, each registered traffic bus with riders: <c>boarded</c> with its id, riders, doors and the
/// sim's snap count; <c>MOVED WITH ITS DOORS OPEN</c> if one ever does.</item>
/// <item><b>a</b>: waits on the pavement at the line's second stop; once a bus stands there with its doors open (its transit record),
/// steps aboard by a seat, presses E (the seat asked of the service, sat on the deck), rides seated to the next stop, stands up and
/// steps off. RESULT ok when it rode 100 m+ seated and the doors were never open while the bus moved.</item>
/// <item><b>b</b>: waits beside A; while A's bus drives, A's copy on B: aboard, seated, and how far from the seat the record says is
/// taken, on B's own copy of the bus. RESULT ok after 40 samples, every one within <see cref="SeatTolerance"/>.</item>
/// </list>
/// </summary>
public partial class BoardCheck : Node
{
    public static string? Role => CmdArgs.Value("--boardcheck", notFlag: true);

    /// <summary>
    /// <c>--boardstops</c> (#2105 B2): A rides on past a stop nobody waits at (passed: its doors never open), then asks for the next
    /// one, stands in its door past the departure time (the doors held), and steps off onto the pavement; B sees the stop lamp lit
    /// and A on the pavement.
    /// </summary>
    public static bool Stops => CmdArgs.Has("--boardstops");

    /// <summary>B's bar: A's copy this near the seat on B's copy of the bus (m), over the whole drive (the plan's 5 cm; #2235).</summary>
    public const float SeatTolerance = 0.05f;
    private const int Stop = 1, Seat = 5;

    private readonly string _role;
    private readonly Func<FootPlayer?> _local;
    private double _t, _logAt;
    private bool _done;

    public BoardCheck(string role, Func<FootPlayer?> local)
    {
        Name = "BoardCheck";
        _role = role;
        _local = local;
    }

    private void Log(string s) => GD.Print($"[boardcheck {_role}] {s}");

    private void Finish(bool ok, string why)
    {
        if (_done) return;
        _done = true;
        Log($"RESULT: {(ok ? "ok" : "FAILED")} ({why})");
        if (_role != "server") GetTree().Quit(ok ? 0 : 1);
    }

    public override void _PhysicsProcess(double delta)
    {
        _t += delta;
        if (_done) return;
        if (_role == "server") ServerTick();
        else if (_role == "a") { ATick(); LogDisplay(); }
        else { BTick(); LogDisplay(); }
        if (_t > 900 && _role != "server") Finish(false, $"timed out at stage {_stage}");
    }

    // ---- the server ----

    private void ServerTick()
    {
        if (ServerTraffic.Instance is not { } traffic || TransitService.Instance is not { } service) return;
        bool log = _t >= _logAt;
        if (log) _logAt = _t + 1.0;
        foreach (var host in traffic.Hosts.Values)
        {
            if (host.Sim is not { } sim) continue;
            for (int i = 0; i < sim.BusCount; i++)
            {
                var bus = sim.BusAt(i);
                if (service.OfKey(TrafficDeckHost.KeyOf(bus.Car.Id)) is not { } v) continue;
                if (bus.Doors && bus.Car.Speed > 0.3f) Log(string.Create(CultureInfo.InvariantCulture, $"MOVED WITH ITS DOORS OPEN: bus {bus.Car.Id} at {bus.Car.Speed:F1} m/s"));
                if (log && v.Boarded)
                    Log(string.Create(CultureInfo.InvariantCulture,
                        $"boarded bus {bus.Car.Id}: {v.Riders.Count} aboard, {v.Seated.Count} seated, doors {v.Dwell.State} (leaves in {v.Dwell.DepartAt - Net.ClockSync.SimNow:F0} s, held on a step {service.HeldOnStep(v)}, may leave {v.Dwell.MayLeave}), next stop {v.NextStop}, {bus.Car.Speed:F1} m/s, snaps {sim.BusSnaps}"));
            }
        }
    }

    // ---- the stop: where A and B wait ----

    /// <summary>Where the line's stop <see cref="Stop"/> is (world) and the way its buses go there.</summary>
    private static (Vector3 At, Vector3 Dir)? StopPlace(FootPlayer me)
    {
        // the fixture's line, as the first bus would load it
        BusProbe.UseFixtureLineIfAsked();
        if (Traffic.BusLines.Count == 0 || me.Origin is not { } origin) return null;
        var line = Traffic.BusLines[0];
        double along = line.Timetable.StopAt[Stop];
        for (int k = 1; k < line.Route.Length; k++)
        {
            if (line.RouteAt[k] < along) continue;
            var a = origin.ToWorld(line.Route[k - 1]);
            var b = origin.ToWorld(line.Route[k]);
            float u = (float)((along - line.RouteAt[k - 1]) / System.Math.Max(1e-6, line.RouteAt[k] - line.RouteAt[k - 1]));
            var dir = (b - a) with { Y = 0 };
            return (a.Lerp(b, u), dir.Normalized());
        }
        return null;
    }

    private bool _placed;

    /// <summary>On the pavement right of the stop (the doors' side), <paramref name="back"/> m behind it.</summary>
    private bool WaitAtStop(FootPlayer me, float back)
    {
        if (_placed)
        {
            // the body is handed over only once on foot (ClientWorld.EnterFootMode steps a joining body in under the fly camera);
            // should anything still move it away, it is said in the log and placed again
            if (_t - _placedAt < 1 || me.Aboard || me.GlobalPosition.DistanceTo(_spot) < 20f) return true;
            if (_t - _placedAt > 3) { Log($"moved away from the stop to {me.GlobalPosition}: placed again"); Place(me); }
            return true;
        }
        if (me.NetTime <= 0 || SpawnPoint.Live.Count > 0 || StopPlace(me) is not var (at, dir)) return false;
        var right = new Vector3(-dir.Z, 0f, dir.X);
        _spot = at + right * 5f - dir * back + Vector3.Up * 0.3f;
        Place(me);
        _placed = true;
        Log($"waiting at the stop, {at}");
        return true;
    }

    private Vector3 _spot;
    private double _placedAt;

    private void Place(FootPlayer me)
    {
        me.DebugLaunch(_spot, Vector3.Zero);
        _placedAt = _t;
    }

    private static TrafficView? View => TrafficNet.Instance?.View;

    // ---- a: rides ----

    private int _stage;
    private double _stageAt;
    private string _key = "";
    private float _rode;
    private Vector3 _was;
    private bool _openMoving;
    // --boardstops: the stops whose doors opened, the one passed, the request, the door held
    private readonly HashSet<int> _opened = new();
    private int _lastNext = -1, _passed = -1;
    private bool _asked, _held;

    private void Stage(int s) { _stage = s; _stageAt = _t; Log($"stage {s}"); }

    private void ATick()
    {
        if (_local() is not { } me || !WaitAtStop(me, 0f) || TransitService.Instance is not { } service) return;
        switch (_stage)
        {
            case 0:
                // a bus at the stop, its doors open by the service's record, its deck drawn here
                foreach (var h in DeckHosts.All)
                {
                    if (h is not IDeckHost { DeckReady: true } host || h.GlobalPosition.DistanceTo(me.GlobalPosition) > 25f) continue;
                    if (service.RecordOf(host.DeckKey) is not { Doors: TransitDwell.Phase.Open } rec || rec.NextStop != Stop) continue;
                    if (FootPlayer.SeatStandSpot(h, Seat) is not { } spot) continue;
                    _key = host.DeckKey;
                    me.StepAboardAt(spot);
                    Log($"stepping aboard {_key} by seat {Seat}");
                    Stage(1);
                    break;
                }
                break;
            case 1:
                if (me.DeckOn == _key) { me.TryInteract(); Stage(2); }
                else if (_t - _stageAt > 10) Finish(false, $"not aboard 10 s after stepping in (deck '{me.DeckOn}')");
                break;
            case 2:
                if (me.Sitting && DeckHosts.Of(_key) is { } ridden) { _was = ridden.GlobalPosition; Stage(3); }
                else if (_t - _stageAt > 10) Finish(false, "the seat was not granted or not sat on");
                break;
            case 3:
            {
                if (DeckHosts.Of(_key) is not { } bus) { Finish(false, "the bus went from under A"); break; }
                var rec = service.RecordOf(_key);
                var now = bus.GlobalPosition;
                float step = (now - _was).Length();
                _rode += step;
                _was = now;
                if (((IDeckHost)bus).DeckDoors != 0 && step > 0.02f) _openMoving = true;
                if (!me.Sitting || me.DeckOn != _key) { Finish(false, $"stood up or fell off on the way (deck '{me.DeckOn}', sitting {me.Sitting})"); break; }
                if (Stops && rec is { } seen)
                {
                    if (seen.Doors != TransitDwell.Phase.Driving) _opened.Add(seen.NextStop);
                    // the next stop moved on past one whose doors never opened: passed (nobody waits there, nobody asked)
                    if (_lastNext >= 0 && seen.NextStop > _lastNext && _lastNext != Stop && !_opened.Contains(_lastNext) && _passed < 0)
                    {
                        _passed = _lastNext;
                        Log($"passed stop {_passed}: its doors never opened");
                    }
                    _lastNext = seen.NextStop;
                    if (_passed >= 0 && !_asked && seen.Doors == TransitDwell.Phase.Driving)
                    {
                        _asked = me.TryRequestStop();
                        Log($"asked for stop {seen.NextStop}: {_asked}");
                    }
                    if (seen.Doors == TransitDwell.Phase.Open && seen.NextStop != Stop && seen.NextStop > _passed && _passed >= 0)
                    {
                        if (!_asked) { Finish(false, $"stopped at {seen.NextStop} without being asked"); break; }
                        Log(string.Create(CultureInfo.InvariantCulture, $"at the asked stop {seen.NextStop} after {_rode:F0} m: into the door"));
                        me.StandUpFromSeat();
                        Stage(6);
                    }
                    break;
                }
                if (rec is { Doors: TransitDwell.Phase.Open } r && r.NextStop != Stop && _rode > 100f)
                {
                    Log(string.Create(CultureInfo.InvariantCulture, $"at stop {r.NextStop} after {_rode:F0} m: standing up"));
                    me.StandUpFromSeat();
                    Stage(4);
                }
                break;
            }
            case 4:
                if (_t - _stageAt > 1 && DeckHosts.Of(_key) is { } at)
                {
                    me.DebugLaunch(at.GlobalPosition + at.GlobalTransform.Basis.X * 5f + Vector3.Up * 0.5f, Vector3.Zero);
                    Stage(5);
                }
                break;
            case 5:
                if (me.DeckOn == "")
                {
                    bool stopsOk = !Stops || _passed >= 0 && _asked && _held;
                    Finish(_rode >= 100f && !_openMoving && stopsOk, string.Create(CultureInfo.InvariantCulture,
                        $"rode {_rode:F0} m seated, doors open while moving {_openMoving}, off at the next stop{(Stops ? $"; passed stop {_passed}, asked {_asked}, held the door {_held}" : "")}"));
                }
                else if (_t - _stageAt > 10) Finish(false, $"still aboard after stepping off ('{me.DeckOn}')");
                break;
            case 6:
                // --boardstops: in the middle doorway (on its step's inner edge) until 3 s past the departure time
                if (_t - _stageAt < 1 || DeckHosts.Of(_key) is not { } door || DoorwaySpot(door) is not { } doorway) break;
                me.StepAboardAt(doorway);
                Stage(7);
                break;
            case 7:
            {
                if (service.RecordOf(_key) is not { } held) break;
                if (held.Doors is TransitDwell.Phase.Closing or TransitDwell.Phase.Ready or TransitDwell.Phase.Driving && _t - _stageAt > 2)
                {
                    Finish(false, $"the doors shut on A in the doorway ({held.Doors})");
                    break;
                }
                if (Net.ClockSync.SimNow > held.DepartAt + 3 && held.Doors == TransitDwell.Phase.Open)
                {
                    _held = true;
                    Log(string.Create(CultureInfo.InvariantCulture, $"the doors held open {Net.ClockSync.SimNow - held.DepartAt:F1} s past the departure: stepping off"));
                    Stage(4);
                }
                break;
            }
        }
    }

    /// <summary>Just inside the front door of a bus (world): the door step's inner edge, where a rider holds the door.</summary>
    private static Vector3? DoorwaySpot(Node3D bus)
    {
        if (bus is not IDeckHost { DeckRide: { } ride } host) return null;
        // the first section's last door: the middle one (the front door has the driver's platform beside it)
        foreach (var deck in ride.Decks)
        {
            if (host.DeckFrame(deck.Section) is not { } frame) continue;
            Avatar.DeckBox? step = null;
            foreach (var box in deck.Boxes)
                if (box.Part == Avatar.DeckPart.DoorStep) step = box;
            if (step is not { } last) continue;
            // 0.15 m inside the wall's outer face: in the doorway, aboard, and within the step's reach (grown 0.3 m)
            var local = last.Centre with { X = last.Centre.X - Mathf.Sign(last.Centre.X) * 0.55f, Y = last.Centre.Y + 0.4f };
            return frame.GlobalTransform.Orthonormalized() * local;
        }
        return null;
    }

    // ---- a and b: what the bus's display shows at the stop (#2105 B3) ----

    private readonly Dictionary<string, double> _openSince = new();
    private readonly HashSet<string> _displayLogged = new();

    /// <summary>
    /// Once per bus: what its next-stops display shows 3 s after its doors opened at the stop, both peers near it; the script
    /// compares A's line with B's (the same stops, minutes within one).
    /// </summary>
    private void LogDisplay()
    {
        if (TransitService.Instance is not { } service) return;
        foreach (var h in DeckHosts.All)
        {
            if (h is not TrafficDeckHost { Display: { } display } host || _displayLogged.Contains(host.DeckKey)) continue;
            if (service.RecordOf(host.DeckKey) is not { Doors: TransitDwell.Phase.Open } rec || rec.NextStop != Stop) continue;
            if (!_openSince.TryGetValue(host.DeckKey, out double since)) { _openSince[host.DeckKey] = _t; continue; }
            if (_t - since < 3 || display.Shown is not { } v) continue;
            _displayLogged.Add(host.DeckKey);
            var next = string.Join(", ", v.Next.Select(n => $"{n.Name} {n.Minutes}'"));
            Log($"display {host.DeckKey} at stop {rec.NextStop}: line {v.Line.Number} to {v.Destination}; {next}; terminus {v.Last.Name} {v.Last.Minutes}' (+{v.Last.Connections.Length} lines), delay {rec.DelaySeconds} s");
        }
    }

    // ---- b: watches A ride ----

    private readonly List<float> _offs = new();
    private Vector3 _busWas;
    private bool _sawAboard;

    private void BTick()
    {
        if (_local() is not { } me || !WaitAtStop(me, 8f)) return;
        var a = GetTree().GetNodesInGroup(FootPlayer.Group).OfType<FootPlayer>().FirstOrDefault(p => p != me && !p.Npc);
        if (a == null) return;
        if (!a.DeckOn.StartsWith(DeckHosts.Prefix))
        {
            if (_sawAboard && _offs.Count > 0 && (!Stops || OnPavement(a))) Judge();
            return;
        }
        _sawAboard = true;
        _rideKey = a.DeckOn;
        if (DeckHosts.Of(a.DeckOn) is not { } bus || TransitService.Instance?.RecordOf(a.DeckOn) is not { } rec) return;
        if (rec.StopRequested && !_sawLamp)
        {
            _sawLamp = true;
            Log($"saw the stop lamp lit for stop {rec.NextStop}");
        }
        var now = bus.GlobalPosition;
        float speed = (now - _busWas).Length() * Engine.PhysicsTicksPerSecond;
        _busWas = now;
        if (rec.Doors != TransitDwell.Phase.Driving || speed < 3f || a.PoseKind != FootPlayer.PoseSit) return;
        int taken = -1;
        var seats = ((IDeckHost)bus).DeckRide!.Seats;
        for (int i = 1; i < seats.Length; i++) if (rec.Taken(i)) { taken = i; break; }
        if (taken < 0 || FootPlayer.SeatBodySpot(bus, taken) is not { } seat) return;
        float off = a.GlobalPosition.DistanceTo(seat);
        _offs.Add(off);
        if (_offs.Count % 20 == 1 || off > SeatTolerance)
            Log(string.Create(CultureInfo.InvariantCulture, $"A {off:F3} m from seat {taken} at {speed:F1} m/s"));
    }

    private string _rideKey = "";
    private bool _sawLamp;

    /// <summary>--boardstops: A off its bus, standing on the ground beside it (not in it, not under it), on B's copy.</summary>
    private bool OnPavement(FootPlayer a)
    {
        if (DeckHosts.Of(_rideKey) is not { } bus) return true;
        var d = a.GlobalPosition - bus.GlobalPosition;
        float side = Mathf.Abs(d.Dot(bus.GlobalTransform.Basis.X.Normalized()));
        bool beside = side > 1.4f && Mathf.Abs(d.Y) < 1.5f;
        if (beside) Log(string.Create(CultureInfo.InvariantCulture, $"A off the bus on the pavement, {side:F1} m beside it"));
        return beside;
    }

    private void Judge()
    {
        var sorted = _offs.OrderBy(x => x).ToList();
        float p95 = sorted[(int)(0.95f * (sorted.Count - 1))], worst = sorted[^1];
        Finish(sorted.Count >= 40 && worst <= SeatTolerance && (!Stops || _sawLamp), string.Create(CultureInfo.InvariantCulture,
            $"{sorted.Count} samples of A seated on B's copy while the bus drove: 95 % within {p95:F3} m, the worst {worst:F3} m{(Stops ? $"; the lamp seen {_sawLamp}" : "")}"));
    }
}
