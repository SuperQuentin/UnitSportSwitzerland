using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Interiors;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// A cabin to another building of the airport (#2977): its doors and the lamps of the tunnel, where
/// <see cref="TerminalMotion.Shuttle(double, TerminalPassage)"/> has them now. The cabin itself is a fitting of its hall and stays there.
/// </summary>
public partial class TerminalShuttle : Node3D
{
    private readonly (AnimatableBody3D Body, CollisionShape3D Shape, int Side, int Outer)[] _leaves = new (AnimatableBody3D, CollisionShape3D, int, int)[4];
    private readonly Node3D?[] _lamps = new Node3D?[2];
    private float _drawn = -1, _gone = -1;
    private TerminalMachineVoice? _voice;
    /// <summary>How long before its doors shut it says so, seconds.</summary>
    private const double Warns = 2.5;

    /// <summary>Where it goes, and its number among the plan's stations.</summary>
    public TerminalPassage Way { get; private set; } = null!;
    /// <summary>The plan's door it stands behind.</summary>
    public int Door { get; private set; }
    /// <summary>How far its doors are open, 0..1, and how much of the ride is over: 0 while it stands.</summary>
    public float Open { get; private set; }
    public float Ride { get; private set; }
    /// <summary>Which ride it is on or waits for, counted by the clock: the same at both ends.</summary>
    public long RideNumber { get; private set; }

    /// <summary>Whether a body whose feet are at a point of this world is inside, past its doors.</summary>
    public bool Holds(Vector3 feet)
    {
        var p = ToLocal(feet);
        const float half = TerminalNorms.Station / 2;
        return Math.Abs(p.X) < half - 0.3f && p.Z > -half + 0.3f && p.Z < half - 0.35f && p.Y is > -0.5f and < 2.2f;
    }

    /// <summary>Whether its doors stand open and will for some seconds yet.</summary>
    public bool OpenFor(double seconds) => Open >= 1 && TerminalMotion.Shuttle(AirportFlights.Now.TimeOfDay.TotalSeconds + seconds, Way).Open >= 1
        && TerminalMotion.ShuttleRide(AirportFlights.Now.TimeOfDay.TotalSeconds + seconds, Way) == RideNumber;

    public static TerminalShuttle Create(TerminalShape shape, TerminalStation station, bool solidOnly, Material? look)
    {
        var door = shape.Plan.Doors[station.Door];
        var node = new TerminalShuttle { Name = $"Shuttle{station.Door}", Way = station.Way, Door = station.Door };
        // the frame of its anchor: the doorway toward +z, half a station from its middle
        var middle = door.At + door.Out * (TerminalNorms.Station / 2);
        node.Transform = new Transform3D(new Basis(Vector3.Up, Turn.Facing(-door.Out)), new Vector3(middle.X, shape.Y(door.Level), middle.Y));
        var (leaf, glass, lamp) = InteriorMeshBuilder.ShuttleParts(TerminalNorms.Station);
        for (int i = 0; i < 4; i++)
        {
            int side = i < 2 ? 1 : -1;
            var body = new AnimatableBody3D { Name = $"Leaf{i}", SyncToPhysics = false };
            var solid = new CollisionShape3D { Shape = new ConcavePolygonShape3D { Data = side > 0 ? leaf.Collision : leaf.Collision.Select(v => v * new Vector3(-1, 1, 1)).ToArray(), BackfaceCollision = true } };
            body.AddChild(solid);
            if (!solidOnly)
            {
                var turned = new Vector3(side, 1, 1);
                body.AddChild(new MeshInstance3D { Mesh = InteriorNode.BuildMesh(leaf, look!), MaterialOverride = look, Scale = turned });
                body.AddChild(new MeshInstance3D { Name = "Glass", Mesh = InteriorNode.BuildMesh(glass, InteriorMeshBuilder.TerminalGlass()), Scale = turned });
            }
            node.AddChild(body);
            node._leaves[i] = (body, solid, side, i % 2);
        }
        for (int i = 0; i < 2 && !solidOnly; i++)
            node.AddChild(node._lamps[i] = new MeshInstance3D { Name = $"Lamp{i}", Mesh = InteriorNode.BuildMesh(lamp, look!), MaterialOverride = look });
        if (!solidOnly) node.AddChild(node._voice = TerminalMachineVoice.Create(true, new Vector3(0, 2, 0)));
        return node;
    }

    public override void _PhysicsProcess(double delta)
    {
        // (the flights' clock: the people in the terminals go by it)
        double now = AirportFlights.Now.TimeOfDay.TotalSeconds;
        (Open, Ride, float gone) = TerminalMotion.Shuttle(now, Way);
        RideNumber = TerminalMotion.ShuttleRide(now, Way);
        _voice?.Now(Open, 4 * Ride * (1 - Ride), Open >= 1 && TerminalMotion.Shuttle(now + Warns, Way).Open < 1);
        if (Open != _drawn)
        {
            _drawn = Open;
            bool off = Open > 0.02f;
            foreach (var (body, shape, side, outer) in _leaves)
            {
                const float leaf = InteriorMeshBuilder.ShuttleDoor / 2;
                // the inner leaf goes twice as far, both end in the wall beside the doorway
                float x = outer == 1 ? leaf + Open * leaf : Open * 2 * leaf;
                body.Position = new Vector3(side * Math.Min(x, 2 * leaf + 0.03f), 0, outer == 1 ? InteriorMeshBuilder.ShuttleLeafZ2 : InteriorMeshBuilder.ShuttleLeafZ);
                if (shape.Disabled != off) shape.SetDeferred(CollisionShape3D.PropertyName.Disabled, off);
            }
        }
        if (gone == _gone) return;
        _gone = gone;
        const float room = 2 * InteriorMeshBuilder.ShuttleWindow;
        for (int i = 0; i < 2; i++)
            if (_lamps[i] is { } lamp) lamp.Position = new Vector3(0, 0, (gone + i * room / 2) % room - room / 2);
    }
}
