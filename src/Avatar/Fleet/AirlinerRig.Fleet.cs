using Godot;
using UnitSport.Airports.Fleet;
using UnitSport.Avatar.Fleet;
using UnitSport.Player;

namespace UnitSport.Avatar;

/// <summary>
/// The rig of an airport's aircraft (#2637): any <see cref="AircraftType"/> in an airline's colours, moved by the same
/// <see cref="Show"/> as the ones a player flies. No cockpit: its flight deck is shut.
/// </summary>
public partial class AirlinerRig
{
    private Node3D? _gearBelly;
    private Vector3 _gearBellyDown;
    private float _bellyLift;
    /// <summary>Legs with no doors to close behind them are hidden once they are up.</summary>
    private bool _hideStowed;

    /// <summary>Main thread: the one made ahead, if there is one (<see cref="FleetModels"/>).</summary>
    public static AirlinerRig CreateFleet(AircraftType type, AirlineScheme scheme) => FleetModels.Take(type, scheme) ?? ForFleet(type, scheme);

    /// <summary>The same, made here and now, on any thread.</summary>
    internal static AirlinerRig ForFleet(AircraftType type, AirlineScheme scheme, bool plain = false)
    {
        var rig = new AirlinerRig { Name = type.Code, _spec = type.Propellers ? AirlinerCatalog.Freighter : AirlinerCatalog.A320, _hideStowed = true };
        var model = FleetMeshBuilder.Build(type, scheme, plain);
        model.Name = "Model";
        rig.AddChild(model);
        rig.Find(model, type.EngineCount);
        rig._fanSign = new float[type.EngineCount];
        // every engine of a type turns the same way, seen from behind clockwise; the other styles keep theirs, one against the other
        bool real = !plain && FleetMeshBuilder.Tier > 0;
        for (int i = 0; i < rig._fanSign.Length; i++) rig._fanSign[i] = type.Propellers ? 1f : real || i % 2 == 1 ? -1f : 1f;
        rig._gearLift = FleetMeshBuilder.GearLift(type);
        rig._gearLDown = rig._gearL?.Position ?? Vector3.Zero;
        rig._gearRDown = rig._gearR?.Position ?? Vector3.Zero;
        rig._stowL = A320MeshBuilder.GearStowAngle("GearMainL");
        rig._stowR = A320MeshBuilder.GearStowAngle("GearMainR");
        rig._stowNose = A320MeshBuilder.GearStowAngle("GearNose");
        rig._gearBelly = model.GetNodeOrNull<Node3D>("GearBelly");
        rig._gearBellyDown = rig._gearBelly?.Position ?? Vector3.Zero;
        rig._bellyLift = FleetMeshBuilder.BellyLift(type);
        if (type.Walkable)
        {
            var shape = FleetShape.Of(type);
            for (int i = 0; i < type.Doors.Length; i++)
                if (model.GetNodeOrNull<Node3D>($"Door{i}") is { } door) rig.SlideDoor(i, door, type.DoorWidth, shape.DoorOpen(i));
        }
        else if (type.OwnStairs && model.GetNodeOrNull<Node3D>("Door0") is { } stairs)
        {
            // out and down, to the aircraft's left (-X)
            float down = FleetMeshBuilder.StairsAngle(type);
            rig._doorRate[0] = 0.2f;
            rig._doorParts.Add((0, stairs, Vector3.Back, down, down));
        }
        return rig;
    }

    private void ShowFleetGear()
    {
        if (_gearBelly != null) _gearBelly.Position = _gearBellyDown + Vector3.Up * ((1f - _gear) * _bellyLift);
        if (!_hideStowed) return;
        bool down = _gear > 0.01f;
        if (_gearL != null) _gearL.Visible = down;
        if (_gearR != null) _gearR.Visible = down;
        if (_gearNose != null) _gearNose.Visible = down;
        if (_gearBelly != null) _gearBelly.Visible = down;
    }
}
