using System.Collections.Concurrent;
using Godot;
using UnitSport.Airports.Fleet;
using UnitSport.Airports.Ramp;
using UnitSport.Vehicles;

namespace UnitSport.Avatar.Fleet;

/// <summary>
/// The airport's stairs at an aircraft one cannot walk into (#3154): the same airstairs as at the others, at its first and its last door
/// (<see cref="RampLayout.StairsDoors"/>), and those doors open with the dark cabin behind them. Two meshes an aircraft, built once and shared,
/// in the aircraft's own frame.
/// </summary>
public sealed partial class FleetMeshBuilder
{
    private static readonly ConcurrentDictionary<string, ArrayMesh> StairsOf = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<(string, string, int), ArrayMesh> Doorways = new();
    /// <summary>The stairs are drawn to here, m, their doors' leaves to a part of it.</summary>
    private const float StairsSeen = 700f, DoorwaySeen = 250f;

    /// <summary>Where the stairs of a door stand in the aircraft's frame, and how high their platform is.</summary>
    public static (Transform3D At, float Height) StairsPose(AircraftType t, int door)
    {
        var (origin, yaw, high) = AirstairsDock.Pose(FleetShape.Of(t).Sill(door), new Vector3(-t.Doors[door].Side, 0, 0), 0);
        return (new Transform3D(new Basis(Vector3.Up, yaw), origin), high);
    }

    /// <summary>The meshes of <see cref="Boarding"/>, made if they are not yet. On any thread.</summary>
    public static (ArrayMesh Stairs, ArrayMesh Doorways) BoardingMeshes(AircraftType t, AirlineScheme scheme) =>
        (StairsOf.GetOrAdd(t.Code, static (_, t) => Whole(t), t),
            Doorways.GetOrAdd((t.Code, scheme.Code, Tier), static (key, of) => new FleetMeshBuilder(of.t, of.scheme, key.Item3).OpenDoors(), (t, scheme)));

    /// <summary>Stairs and open doors, ready to hang on the aircraft. Main thread (the zoom's list of ranges); the meshes come from <see cref="FleetModels.StairsReady"/>.</summary>
    public static Node3D Boarding(AircraftType t, AirlineScheme scheme)
    {
        var root = new Node3D { Name = "Boarding" };
        var (whole, open) = BoardingMeshes(t, scheme);
        var stairs = new MeshInstance3D { Name = "Stairs", Mesh = whole, VisibilityRangeEnd = StairsSeen };
        var doors = new MeshInstance3D { Name = "Doorways", Mesh = open, VisibilityRangeEnd = DoorwaySeen };
        foreach (var m in new[] { stairs, doors })
        {
            MeshScratch.Paint(m, HumanMeshBuilder.VehicleMaterial(), _glass ??= CarRig.GlassMaterial());
            root.AddChild(Styles.ZoomRanges.Track(m));
        }
        return root;
    }

    private static ArrayMesh Whole(AircraftType t)
    {
        SurfaceTool body = new(), glass = new();
        foreach (int door in RampLayout.StairsDoors(t))
        {
            var (at, high) = StairsPose(t, door);
            AirstairsMeshBuilder.AddWhole(body, glass, at, high);
        }
        var mesh = body.Commit();
        glass.Commit(mesh);
        mesh.SurfaceSetName(1, MeshScratch.GlassSurface);
        return mesh;
    }

    private ArrayMesh OpenDoors()
    {
        var m = new MeshScratch();
        foreach (int i in RampLayout.StairsDoors(_t))
        {
            var (z, sg) = _k.Door(i);
            float half = _t.DoorWidth / 2;
            // the dark of the cabin over the shut door and its little window, then the leaf, swung out and forward past the platform's rail
            Plate(m, z - half + 0.05f, z + half - 0.05f, sg, -0.03f, 0.035f, _ => Dark);
            float ahead = z + AirstairsLayout.PlatformHalfWidth + 0.12f;
            Plate(m, ahead, ahead + _t.DoorWidth, sg, 0.07f, 0.15f, RowColour);
        }
        return m.Build();
    }

    /// <summary>A plate as high as a door that follows the skin, so far out of it.</summary>
    private void Plate(MeshScratch m, float z0, float z1, int sg, float from, float to, Func<int, Color> colour)
    {
        int first = _k.DoorFrom, n = _k.DoorTo - first + 2;
        Vector3 At(float z, int level, float o)
        {
            var p = Outer(z, _k.H[first + level], sg);
            var outward = new Vector3(p.X, p.Y - _k.Section(z).Cy, 0f).Normalized();
            // a finger over the door's joint above and below, whose edges would lie in its own
            float past = level == 0 ? -0.015f : level == n - 1 ? 0.015f : 0f;
            return p + outward * o + new Vector3(-outward.Y * sg, outward.X * sg, 0f) * past;
        }
        Vector3[] Ring(float z)
        {
            var r = new Vector3[n * 2];
            for (int j = 0; j < n; j++) (r[j], r[n * 2 - 1 - j]) = (At(z, j, to), At(z, j, from));
            return r;
        }
        var edges = new Color[n * 2];
        for (int j = 0; j < edges.Length; j++) edges[j] = j < n - 1 ? colour(first + j) : colour(first) == Dark ? Dark : Grey;
        m.Loft(_k.Between(z0, z1).ConvertAll(Ring), edges, edges[^1], band: true);
    }
}
