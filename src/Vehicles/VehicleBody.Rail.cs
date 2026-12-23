using System.Globalization;
using Godot;
using UnitSport.Player;

namespace UnitSport.Vehicles;

/// <summary>
/// An airport's aircraft one can walk into (#2606): put there by the server's air traffic (<c>Airports/Traffic/AirTraffic</c>) when a
/// player is near, and moved by every peer for itself along the same track (<see cref="RailMove"/>), so its deck runs smoothly and
/// nothing of its motion is sent. It has no physics of its own, nobody takes it, and it takes no damage: air traffic goes on.
/// </summary>
public partial class VehicleBody
{
    /// <summary>What air traffic's bodies are called: this, the airport's code, the aircraft's number, the tail's colour (rrggbb).</summary>
    public const string RailPrefix = "veh_air_";

    /// <summary>One of air traffic's; known from its name, on every peer from the start.</summary>
    public bool OnRails => _onRails ??= Name.ToString().StartsWith(RailPrefix, System.StringComparison.Ordinal);
    private bool? _onRails;

    /// <summary>Whether it stands where the airport put it (stairs, a parked aircraft): worked out by air traffic, kept here.</summary>
    internal bool? Placed;

    /// <summary>What an aircraft on rails does with its parts: gear 0..1, flap setting, spoilers 0..1, spool 0..1.</summary>
    public readonly record struct RailParts(float Gear, int Flaps, float Spoilers, float Spool, bool Engines, bool Reverse, bool Airborne, Avatar.AirlinerLights Lights);

    private (Vector3, Basis, Vector3, RailParts) _railed;
    private float _railLook;

    /// <summary>Each frame, what is drawn of one on rails: its parts and lamps, its flight deck once somebody is near it, its engines while they run.</summary>
    private void RailDraw(float dt)
    {
        if (Ride is not Airliner jet || _visual is not Avatar.AirlinerRig rig) return;
        jet.DoorsOpen = DoorsOpen;
        rig.Show(jet.Look(jet.State), dt);
        if ((_railLook -= dt) <= 0f)
        {
            _railLook = 0.25f;
            if (GetViewport().GetCamera3D() is { } camera) rig.Attend(camera.GlobalPosition);
        }
        if (_engineSound == null)
        {
            if (Spool < 0.02f) return;
            AddChild(_engineSound = new Audio.EngineSynth(jet.Sound, spatial: true, seed: (int)(GetInstanceId() % 1000)) { Aside = true });
        }
        _engineSound.Set(Spool, Spool, Mathf.Clamp((Spool - 0.3f) / 0.7f, 0f, 1f), Spool * 0.7f);
    }

    /// <summary>The colour of the tail in the name of an aircraft on rails; null for any other.</summary>
    public static Color? RailTail(string name) =>
        name.StartsWith(RailPrefix, System.StringComparison.Ordinal) && name.LastIndexOf('_') is var at && name.Length == at + 7
        && int.TryParse(name.AsSpan(at + 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb)
            ? new Color((rgb >> 16 & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f) : null;

    /// <summary>Every peer, each physics step: it is at <paramref name="position"/> (the ground between its main wheels), turned to <paramref name="attitude"/>.</summary>
    public void RailMove(Vector3 position, Basis attitude, Vector3 velocity, in RailParts parts)
    {
        if (Ride is not Airliner jet) return;
        _place.HeldUntil = Engine.GetPhysicsFrames() + 30;
        // it stands: most of an airport's do, most of the time (#2645)
        var now = (position, attitude, velocity, parts);
        if (Posed && now == _railed) return;
        _railed = now;
        float yaw = attitude.GetEuler().Y;
        GlobalPosition = position;
        Rotation = new Vector3(0f, yaw, 0f);
        Velocity = velocity;
        Spool = parts.Spool;
        _flight.Yaw = yaw;
        _flight.Attitude = attitude;
        _flight.Spool = parts.Spool;
        _flight.Velocity = velocity;
        ref var s = ref jet.State;
        s.OnGround = !parts.Airborne;
        s.Attitude = attitude;
        s.Velocity = velocity;
        s.Yaw = yaw;
        s.Gear = parts.Gear;
        s.GearDown = parts.Gear > 0.5f;
        s.FlapLever = parts.Flaps;
        s.Flaps = parts.Flaps;
        s.Spoilers = parts.Spoilers;
        s.Spool = parts.Spool;
        s.Lit = parts.Engines ? jet.Spec.Engines : 0;
        s.Reverse = parts.Reverse ? 1f : 0f;
        s.Battery = true;
        jet.LightsHeld = parts.Lights;
        ApplyPose(jet);
        if (IsMultiplayerAuthority()) _place.Publish(position);
    }
}
