using Godot;
using UnitSport.Core;

namespace UnitSport.Avatar;

public static partial class CarMeshBuilder
{
    /// <summary>The realistic bodies' cheaper levels (#310), on one car of each kind; the cars themselves are in the viewer as rides.</summary>
    [Showcase("Car levels", "Level")]
    private static IEnumerable<(string Name, Func<Node3D> Make)> Levels()
    {
        foreach (string label in new[] { "AE86 hatch", "CT9A Evo VII", "FD3S", "XP90 Yaris", "NB8C Roadster" })
            foreach (var detail in new[] { CarDetail.Medium, CarDetail.Low, CarDetail.Far })
                if (Player.CarCatalog.All.FirstOrDefault(c => c.Label == label) is { } spec)
                    yield return ($"{label}, {detail}", () => LevelNode(RealLevel(spec.Body, spec.Wheelbase, detail)!));
    }

    private static Node3D LevelNode(CarLevel level)
    {
        var node = new Node3D();
        var paint = HumanMeshBuilder.VehicleMaterial();
        var body = new MeshInstance3D { Mesh = level.Body };
        MeshScratch.Paint(body, paint, CarRig.GlassMaterial());
        node.AddChild(body);
        node.AddChild(new MeshInstance3D { Mesh = level.Head, MaterialOverride = CarRig.LitLamp(Colors.White) });
        node.AddChild(new MeshInstance3D { Mesh = level.Tail, MaterialOverride = CarRig.LitLamp(Colors.Red) });
        for (int i = 0; i < 4; i++)
            node.AddChild(new MeshInstance3D
            {
                Mesh = level.Wheel, MaterialOverride = paint,
                Position = new Vector3(i % 2 == 0 ? -level.HalfTrack : level.HalfTrack, level.WheelRadius, i < 2 ? -level.FrontAxleZ : -level.RearAxleZ),
            });
        return node;
    }
}
