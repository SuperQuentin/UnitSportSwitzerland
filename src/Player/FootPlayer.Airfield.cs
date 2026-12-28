using Godot;
using UnitSport.Airports.Ramp;
using UnitSport.Core;

namespace UnitSport.Player;

/// <summary>A fire engine's water (#3163), at the wheel: held it sprays, and it comes down where one looks. The plough's blade is a press (<c>HandleTruckInput</c>).</summary>
public partial class FootPlayer
{
    /// <summary>
    /// What works a fire engine's monitor in place of the keys and the view, when set: on, how far round from ahead (+ the left), rad, and how far out, m.
    /// A bot's, a check's; <see cref="RideControls"/> for the hands on the rest.
    /// </summary>
    public System.Func<(bool On, float Yaw, float Far)>? WaterControls { get; set; }

    private void WorkWater(Truck truck)
    {
        if (truck.Spec.Body != TruckBody.Monitor) return;
        bool atWheel = SeatIndex == 0 && EngineOn;
        if (WaterControls?.Invoke() is { } asked)
        {
            truck.Tipped = atWheel && asked.On;
            if (asked.On) truck.Aim = WaterAim.Pack(asked.Yaw, asked.Far);
            return;
        }
        truck.Tipped = atWheel && !Npc && RideControls == null && (PlayerInput.HeldButton(PlayerInput.Destination) || PlayerInput.HeldButton(PlayerInput.CarDoor));
        if (!truck.Tipped || GetViewport()?.GetCamera3D() is not { } eye) return;
        // where the look meets the ground the vehicle stands on; over the horizon, as far as it goes
        var (from, way) = (eye.GlobalPosition, -eye.GlobalBasis.Z);
        float over = from.Y - GlobalPosition.Y;
        var at = way.Y < -0.01f && over > 0f && over / -way.Y < 150f ? from + way * (over / -way.Y) : from + (way with { Y = 0 }).Normalized() * 150f;
        var off = ToLocal(at) - RampModels.MonitorAt(truck.Train.Bodies[0].CgAt);
        truck.Aim = WaterAim.Pack(Mathf.Atan2(-off.X, -off.Z), new Vector2(off.X, off.Z).Length());
    }

    /// <summary>Where the water of a fire engine somebody drives comes down, in the world, from its pose: the same on the server and on every screen; null while it does not spray.</summary>
    public Vector3? WaterFalls
    {
        get
        {
            if (Ride != HeavyCatalog.FireEngine || !Truck.TippedInPose(Anim)) return null;
            var (yaw, far) = WaterAim.Of(Truck.BedInPose(Anim));
            var spec = HeavyCatalog.For(Ride)!;
            var foot = RampModels.MonitorAt(Avatar.HeavyMesh.Cg(spec.Sections[0], 0.5f));
            return ToGlobal((foot with { Y = 0 }) + new Vector3(-Mathf.Sin(yaw), 0, -Mathf.Cos(yaw)) * far);
        }
    }
}
