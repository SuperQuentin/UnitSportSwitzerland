using Godot;

namespace UnitSport.Vehicles;

/// <summary>
/// A vehicle the server runs on a line (#2105, <c>World/TransitService</c>), moved by its pilot: like a tractor beam's hold
/// (<c>VehicleBody.Beam.cs</c>), its own physics held while the pilot steps it, its place published at the moving rate. The
/// pilot calls <see cref="PilotMove"/> every physics step it drives; when it stops calling, the hold lapses and the vehicle
/// rests where it is. For a pilot that has no ground or water to simulate on (the dedicated server) and drives a known path.
/// </summary>
public partial class VehicleBody
{
    private float _pilotLease;

    /// <summary>The pilot: puts the vehicle at <paramref name="position"/>, turned to <paramref name="yaw"/>, moving at <paramref name="velocity"/> (world).</summary>
    public void PilotMove(Vector3 position, float yaw, Vector3 velocity)
    {
        if (_pilotLease <= 0f && _sync != null) _sync.ReplicationInterval = 0.05f;
        _pilotLease = 0.25f;
        _asleep = false;
        GlobalPosition = position;
        Rotation = new Vector3(0f, yaw, 0f);
        Velocity = velocity;
        _place.Publish(GlobalPosition);
    }

    /// <summary>In <c>_PhysicsProcess</c>, after the beam: held by its pilot, nothing else moves it. False when it is not.</summary>
    private bool PilotHolding(float dt)
    {
        if (_pilotLease <= 0f) return false;
        _pilotLease -= dt;
        if (_pilotLease <= 0f && _sync != null) _sync.ReplicationInterval = 2f;
        return true;
    }
}
