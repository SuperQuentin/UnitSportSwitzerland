using System.Globalization;
using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Vehicles;

namespace UnitSport.World;

/// <summary>
/// <c>--transitcheck server|a|b</c> (#2105 B1, <c>tools/transitnetcheck.sh</c>): the boarding contract over the network.
/// <list type="bullet">
/// <item><b>server</b>: once a player is in, places a walkable city bus beside it, registers it on a two-stop test line
/// (<see cref="TransitService"/>) and drives it there and back as a pilot would (<see cref="VehicleBody.PilotMove"/>): it stands at
/// each stop until <see cref="TransitService.Vehicle.MayLeave"/>, and logs whether it ever moved with its doors open.</item>
/// <item><b>a</b>: at stop 0 with the doors open steps aboard by a seat (<see cref="FootPlayer.StepAboardAt"/>), presses E there
/// (the seat asked of the service, sat on the deck), rides seated to stop 1, stands up and steps off; RESULT ok when it rode
/// 100 m+ seated, was carried with the bus, and never saw the doors open while it moved.</item>
/// <item><b>b</b>: watches A's copy while the bus drives: aboard (<c>DeckOn</c>), seated, within 0.3 m of the seat on B's own copy
/// of the bus; RESULT ok after 20 such samples and none off.</item>
/// </list>
/// </summary>
public partial class TransitCheck : Node
{
    public static string? Role => CmdArgs.Value("--transitcheck", notFlag: true);

    public const string BusName = "veh_transit_test";
    private const int Seat = 5;
    private const float Leg = 120f, Cruise = 8f, Accel = 1.2f, Brake = 1.5f, StopFor = 12f;

    private readonly string _role;
    private readonly Func<FootPlayer?> _local;
    private double _t;
    private bool _done;

    public TransitCheck(string role, Func<FootPlayer?> local)
    {
        Name = "TransitCheck";
        _role = role;
        _local = local;
    }

    private void Log(string s) => GD.Print($"[transitcheck {_role}] {s}");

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
        if (_role == "server") ServerTick((float)delta);
        else if (_role == "a") ATick();
        else BTick();
        if (_t > 240 && _role != "server") Finish(false, $"timed out at stage {_stage}");
    }

    private static VehicleBody? Bus => VehicleManager.Instance?.GetNodeOrNull<VehicleBody>(BusName);

    // ---- the server: the bus and its pilot ----

    private TransitService.Vehicle? _transit;
    private Vector3 _start, _dir;
    private float _yaw, _s, _v, _target;
    private int _pilot;   // 0 placing, 1 standing at a stop, 2 driving
    private int _at;
    private double _placedAt = -1, _seenAt = -1;

    private void ServerTick(float dt)
    {
        var vm = VehicleManager.Instance;
        if (vm == null || TransitService.Instance is not { } service) return;
        if (_placedAt < 0)
        {
            // a player whose own state has come in (a proxy stands at the origin until then), settled a few seconds
            var first = GetTree().GetNodesInGroup(FootPlayer.Group).OfType<FootPlayer>().FirstOrDefault(p => !p.Npc && p.NetTime > 0);
            if (first == null) { _seenAt = -1; return; }
            if (_seenAt < 0) _seenAt = _t;
            if (_t - _seenAt < 4) return;
            var at = vm.Origin.ToWorld(first.Global) + new Vector3(0f, 0f, 14f);
            var ride = Rideable.Create((RideKind)98)!;
            var state = new VehicleState((RideKind)98, vm.Origin.ToGlobal(at), -Mathf.Pi / 2, Vector3.Zero, ride.MaxHealth,
                EngineOn: false, Wrecked: false, Throttle: 0f, SpawnedAt: 0, DoorsOpen: 0);
            vm.Place(state, BusName);
            _placedAt = _t;
            Log($"placed the test bus at {at}");
            return;
        }
        if (_transit == null)
        {
            if (Bus is not { } bus) return;
            _start = bus.GlobalPosition;
            _yaw = bus.Rotation.Y;
            _dir = -bus.GlobalTransform.Basis.Z with { Y = 0 };
            _dir = _dir.Normalized();
            var stops = new[]
            {
                new ServiceStop("Test A", vm.Origin.ToGlobal(_start)),
                new ServiceStop("Test B", vm.Origin.ToGlobal(_start + _dir * Leg)),
            };
            _transit = service.Register(TransitService.Parked(bus), new ServiceLine(TransitKind.Test, "Test line", stops));
            _transit.Arrived(0, Net.ClockSync.SimNow + StopFor);
            _pilot = 1;
            return;
        }
        if (Bus is not { } b) return;
        if (_pilot == 1)
        {
            if (_transit.MayLeave)
            {
                Log($"leaves stop {_at} with {_transit.Riders.Count} aboard, doors {b.DoorsOpen}");
                _at = 1 - _at;
                _transit.Departing(_at);
                _target = _at == 1 ? Leg : 0f;
                _pilot = 2;
            }
        }
        else
        {
            float left = Mathf.Abs(_target - _s);
            float stopDist = _v * _v / (2f * Brake);
            _v = left <= stopDist + 0.05f ? Mathf.Max(0f, _v - Brake * dt) : Mathf.Min(Cruise, _v + Accel * dt);
            _s = Mathf.MoveToward(_s, _target, _v * dt);
            if (b.DoorsOpen != 0 && _v > 0.3f) Log($"MOVED WITH ITS DOORS OPEN ({b.DoorsOpen}) at {_v:F1} m/s");
            if (Mathf.IsEqualApprox(_s, _target) || (_v <= 0.01f && left < 0.5f))
            {
                _s = _target;
                _v = 0f;
                _pilot = 1;
                _transit.Arrived(_at, Net.ClockSync.SimNow + StopFor);
                Log($"arrived at stop {_at} with {_transit.Riders.Count} aboard (boarded {_transit.Boarded})");
            }
        }
        b.PilotMove(_start + _dir * _s, _yaw, _dir * (_v * (_target >= _s ? 1f : -1f)));
        if (_t - _placedAt > 200) Finish(true, "the server ran its pilot");
    }

    // ---- a: rides it ----

    private int _stage;
    private float _rode;
    private Vector3 _was;
    private bool _openMoving;
    private double _stageAt;

    private void Stage(int s) { _stage = s; _stageAt = _t; Log($"stage {s}"); }

    private void ATick()
    {
        if (_local() is not { } me || Bus is not { } bus || TransitService.Instance?.RecordOf("v:" + BusName) is not { } rec) return;
        string key = "v:" + BusName;
        switch (_stage)
        {
            case 0:
                if (rec.Doors == TransitDwell.Phase.Open && rec.NextStop == 0 && FootPlayer.SeatStandSpot(bus, Seat) is { } spot)
                {
                    me.StepAboardAt(spot);
                    Stage(1);
                }
                break;
            case 1:
                if ((int)(_t * 0.5) != (int)((_t - 1.0 / 60) * 0.5))
                    Log(string.Create(CultureInfo.InvariantCulture,
                        $"waiting aboard: bus posed {bus.Posed}, {me.GlobalPosition.DistanceTo(bus.GlobalPosition):F1} m from it, at {me.GlobalPosition}, bus at {bus.GlobalPosition}, floor {me.IsOnFloor()}, deck '{me.DeckOn}'"));
                if (me.DeckOn == key) { me.TryInteract(); Stage(2); }
                else if (_t - _stageAt > 10) Finish(false, $"not aboard 10 s after stepping in (deck '{me.DeckOn}')");
                break;
            case 2:
                if (me.Sitting) { _was = bus.GlobalPosition; Stage(3); }
                else if (_t - _stageAt > 10) Finish(false, "the seat was not granted or not sat on");
                break;
            case 3:
                // seated while it drives to stop 1
                var now = bus.GlobalPosition;
                float step = (now - _was).Length();
                _rode += step;
                _was = now;
                if (bus.DoorsOpen != 0 && step > 0.01f) _openMoving = true;
                if (!me.Sitting || me.DeckOn != key) { Finish(false, $"stood up or fell off on the way (deck '{me.DeckOn}', sitting {me.Sitting})"); break; }
                if (rec.NextStop == 1 && rec.Doors == TransitDwell.Phase.Open && _rode > 50f)
                {
                    me.StandUpFromSeat();
                    Stage(4);
                }
                break;
            case 4:
                // out beside its doors
                if (_t - _stageAt > 1)
                {
                    me.DebugLaunch(bus.GlobalPosition + bus.GlobalTransform.Basis.X * 4f + Vector3.Up * 0.5f, Vector3.Zero);
                    Stage(5);
                }
                break;
            case 5:
                if (me.DeckOn == "")
                    Finish(_rode >= 100f && !_openMoving, string.Create(CultureInfo.InvariantCulture,
                        $"rode {_rode:F0} m seated, doors open while moving {_openMoving}, off at stop 1"));
                else if (_t - _stageAt > 10) Finish(false, $"still aboard after stepping off ('{me.DeckOn}')");
                break;
        }
    }

    // ---- b: watches A ride ----

    private int _good, _bad;
    private Vector3 _busWas;

    private void BTick()
    {
        if (_local() is not { } me || Bus is not { } bus) return;
        var a = GetTree().GetNodesInGroup(FootPlayer.Group).OfType<FootPlayer>().FirstOrDefault(p => p != me && !p.Npc);
        var rec = TransitService.Instance?.RecordOf("v:" + BusName);
        var now = bus.GlobalPosition;
        float speed = (now - _busWas).Length() * Engine.PhysicsTicksPerSecond;
        _busWas = now;
        if (a == null || rec is not { Doors: TransitDwell.Phase.Driving } || speed < 3f) { if (_good >= 20 && a?.DeckOn == "") Finish(_bad == 0, $"{_good} samples of A seated on B's copy while it drove, {_bad} off"); return; }
        if (a.DeckOn != "v:" + BusName) return;   // A stepped off or not on yet
        // the seat the record says is taken (E took the nearest one to where A stood)
        int taken = -1;
        for (int i = 1; i < bus.Ride.Seats.Length; i++) if (rec.Value.Taken(i)) { taken = i; break; }
        if (taken < 0 || FootPlayer.SeatBodySpot(bus, taken) is not { } seat) return;
        float off = a.GlobalPosition.DistanceTo(seat);
        if (off < 0.3f && a.PoseKind == FootPlayer.PoseSit) _good++;
        else if (_bad++ < 5) Log(string.Create(CultureInfo.InvariantCulture, $"A off its seat by {off:F2} m (pose {a.PoseKind}) at {speed:F1} m/s"));
    }
}
