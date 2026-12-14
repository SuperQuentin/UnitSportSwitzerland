using Godot;
using UnitSport.Avatar;
using UnitSport.Player;
using UnitSport.World.Rail;

namespace UnitSport.Vehicles;

/// <summary>
/// A parked train (#2135), rail-locked: no physics of its own (it never rolls, is never shoved or beamed), its body standing
/// as the first car's frame. Every peer poses its cars (<see cref="TrainVisual"/>, solid sections) on the track from the
/// state's legs and the head's place, resolved in its own rail network (<see cref="TrackPath.FromIds"/>,
/// <see cref="TrackPath.PlaceAt"/>); where that track is not loaded there, the cars stand in a line behind the first. Posed
/// again only when the network is rebuilt or the body moves (an origin shift), never per frame. Got into at either cab
/// (<see cref="TrainCabs"/>, <c>VehicleReach</c>).
/// </summary>
public partial class VehicleBody
{
    private TrackPath? _trainPath;
    private ITrackNetwork? _trainNet;
    private int _trainGen = -1;
    private bool _trainOnTrack, _trainPosed;
    private float _trainRetry;
    private Vector3 _trainPosedAt;

    /// <summary>
    /// Where a parked train's cab doors are (world space): the leading cab's and the far end's (null where that end has none).
    /// Null for anything else, or before the cars are posed.
    /// </summary>
    public (Vector3 Lead, Vector3? Far)? TrainCabs { get; private set; }

    /// <summary>Its cars on the track, not in the line behind the first (the checks).</summary>
    public bool TrainOnTrack => _trainOnTrack;

    /// <summary>Exactly where it was parked (no hand's breadth to fall from: it never falls) and asleep for good.</summary>
    private void BeginTrain(VehicleState s)
    {
        if (Ride is not Train) return;
        _asleep = true;
        Position = Origin.ToWorld(s.Position);
    }

    /// <summary>
    /// Its cars where the track says (on change only): the legs resolved again after a rebuild, the head put back on them;
    /// unresolved, the line behind the first and a new try every 2 s (a tile streaming in).
    /// </summary>
    private void StandTrain(float dt)
    {
        if (_visual is not TrainVisual vis) return;
        var net = FootPlayer.RailNetwork;
        int gen = FootPlayer.RailGeneration(net);
        if (!ReferenceEquals(net, _trainNet) || gen != _trainGen)
        {
            (_trainNet, _trainGen) = (net, gen);
            _trainPath = null;
            _trainRetry = 0f;
            _trainOnTrack = false;
            _trainPosed = false;
        }
        bool moved = GlobalPosition.DistanceSquaredTo(_trainPosedAt) > 1e-6f;
        if (_trainOnTrack && !moved) return;
        if (_trainPath == null && (_trainRetry -= dt) <= 0f)
        {
            _trainRetry = 2f;
            if (_initial.Track is { Length: > 0 } ids && TrackPath.FromIds(net, ids) is { } path)
            {
                path.PlaceAt(_initial.TrackArc);
                _trainPath = path;
                moved = true;
            }
        }
        if (_trainPath != null)
        {
            vis.Pose(_trainPath);
            _trainOnTrack = true;
        }
        else if (!_trainPosed || moved)
            vis.PoseStraight(new Transform3D(GlobalTransform.Basis, GlobalPosition));
        else return;
        _trainPosed = true;
        _trainPosedAt = GlobalPosition;
        if (vis.CabDoor(far: false) is { } lead) TrainCabs = (lead, vis.CabDoor(far: true));
    }

    /// <summary>Drawn, it is solid in its cars' own boxes on the track: the body's boxes (the line behind the first car) are off.</summary>
    private void TrainBoxesOff()
    {
        if (Ride is not Train || _visual is not TrainVisual) return;
        foreach (var node in GetChildren())
            if (node is CollisionShape3D shape) shape.Disabled = true;
    }

    /// <summary>Claimed: its cars out of the world at once too, as the body is (<see cref="Retire"/>).</summary>
    private void RetireTrain()
    {
        if (_visual is not TrainVisual vis) return;
        foreach (var car in vis.Cars)
        {
            car.CollisionLayer = 0;
            car.CollisionMask = 0;
        }
        TrainCabs = null;
    }
}
