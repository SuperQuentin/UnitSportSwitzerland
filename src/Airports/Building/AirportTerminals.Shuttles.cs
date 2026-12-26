using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Player;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// Who rides a cabin to another building (#2977). There is one at each end, their doors shut and open together, so nothing goes
/// through the ground: half way along, with the doors shut and the dark behind the windows, whoever stands in one is put in the
/// same place of the other. Every copy of the game moves the bodies it has authority over: a client its player, a server its bots.
/// Where the other building is not there yet the doors open again at this end.
/// </summary>
public partial class AirportTerminals
{
    /// <summary>The part of a ride in which people change places: from half way, until the doors are about to open.</summary>
    private const float ChangeFrom = 0.5f, ChangeTo = 0.94f;
    private const double RideCheckSeconds = 0.1;

    private readonly List<Vector3> _across = [], _rideEyes = [];
    // by body, the ride it has changed places in: it is in the other cabin then, which is on the same one
    private readonly Dictionary<ulong, long> _changedIn = [];
    private double _rideWait;

    /// <summary>The bodies' eyes, and the cabins at the other end of a ride: that building's hall is there when they come.</summary>
    private void EyesAcross(List<Vector3> eyes)
    {
        _eyes(eyes);
        foreach (var a in _across) eyes.Add(a);
    }

    public override void _PhysicsProcess(double delta)
    {
        if ((_rideWait -= delta) > 0 || _standing.Count < 2) return;
        _rideWait = RideCheckSeconds;
        _across.Clear();
        _rideEyes.Clear();
        _eyes(_rideEyes);
        bool any = false;
        foreach (var (key, building) in _standing)
            foreach (var shuttle in building.Shuttles)
            {
                if (!Near(shuttle)) continue;
                any = true;
                if (Other(key, shuttle) is not var (there, far)) continue;
                foreach (var node in GetTree().GetNodesInGroup(FootPlayer.Group))
                {
                    if (node is not FootPlayer body || body.Origin != _origin || body.Indoors || !body.IsMultiplayerAuthority() || !shuttle.Holds(body.GlobalPosition)) continue;
                    if (_across.Count < 32) _across.Add(far.GlobalPosition);
                    long ride = shuttle.RideNumber;
                    if (shuttle.Ride is < ChangeFrom or > ChangeTo || _changedIn.TryGetValue(body.GetInstanceId(), out long last) && last == ride) continue;
                    if (!there.Ready(there.ToLocal(far.GlobalPosition), 9)) continue;
                    _changedIn[body.GetInstanceId()] = ride;
                    var map = far.GlobalTransform * shuttle.GlobalTransform.AffineInverse();
                    var x = map.Basis.X;
                    body.CrossDoor(null, map * body.GlobalPosition + Vector3.Up * 0.02f, Mathf.Atan2(-x.Z, x.X), map.Basis);
                    GD.Print($"[terminals] {body.Name} rides from {key} to {KeyOf(there)}");
                }
            }
        if (!any && _changedIn.Count > 0) _changedIn.Clear();
    }

    private bool Near(TerminalShuttle shuttle)
    {
        foreach (var e in _rideEyes) if (e.DistanceSquaredTo(shuttle.GlobalPosition) < 64) return true;
        return false;
    }

    private string KeyOf(TerminalBuilding building)
    {
        foreach (var (key, b) in _standing) if (b == building) return key;
        return "";
    }

    /// <summary>The cabin at the other end, null while its building does not stand.</summary>
    private (TerminalBuilding Building, TerminalShuttle Shuttle)? Other(string key, TerminalShuttle shuttle)
    {
        var here = _stood[key];
        foreach (var (k, p) in _stood)
        {
            if (p.Site != here.Site || p.Terminal.Id != shuttle.Way.To || !_standing.TryGetValue(k, out var building)) continue;
            foreach (var s in building.Shuttles) if (s.Way.To == here.Terminal.Id) return (building, s);
        }
        return null;
    }

    /// <summary>
    /// As <see cref="TripToGate"/>, to the doors of a cabin to one of the docks and back; or in a dock from its cabin to a gate and
    /// back before it. Null when there is none. For a worker thread.
    /// </summary>
    public static GateTrip? TripToCabin(TerminalPlan plan, Vector2 from, int pick)
    {
        var ways = plan.Stations.Where(s => s.Way.Stands.Count > 0).ToList();
        return ways.Count == 0 ? null : Trip(plan, plan.Doors.Where(d => d.Kind == DoorKind.Entrance), from, ways[pick % ways.Count].Way.Gates, ways[pick % ways.Count].Door);
    }

    public static GateTrip? TripFromCabin(TerminalPlan plan, int pick) => plan.Stations.Count == 0 || plan.Gates.Count == 0 ? null
        : Trip(plan, [plan.Doors[plan.Stations[0].Door]], plan.Doors[plan.Stations[0].Door].At, plan.Gates[pick % plan.Gates.Count].Ref, plan.Gates[pick % plan.Gates.Count].Door);
}
