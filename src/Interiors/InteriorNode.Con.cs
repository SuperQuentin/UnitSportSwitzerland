using Godot;
using UnitSport.Occasions.Festivals.Furcon;

namespace UnitSport.Interiors;

/// <summary>
/// What moves or comes and goes in the convention's rooms (#2342): the lounges' standing fans, whose blades are a node that turns (the cage is
/// in the merged mesh, the blades are never rebuilt), and the Halloween edition's pumpkins and cobwebs in the lounges and the dining hall,
/// shown while the programme says Halloween runs. Meshes built once and shared; the spin is one rotation a frame, nothing allocated.
/// </summary>
public partial class InteriorNode
{
    private static ArrayMesh? _fanBlades, _pumpkin, _cobweb;

    /// <summary>One fan's blades: the node the engine turns.</summary>
    private sealed partial class FanSpin : MeshInstance3D
    {
        private const float Turn = 14f;   // rad/s, a brisk fan

        public override void _Process(double delta) => Rotate(Vector3.Back, Turn * (float)delta);
    }

    private static void AddCon(InteriorNode node, Material material)
    {
        var layout = node.Layout;
        if (!InteriorGenerator.IsCon(layout.Type)) return;
        foreach (var fan in ConPlaces.Fans(layout))
        {
            var basis = new Basis(Vector3.Up, fan.Turns * Mathf.Pi / 2);
            // the hub on the pole, a hair out in front of the cage's centre (its front is +Z, like every piece's)
            var at = new Vector3(fan.X, layout.FloorY(fan.Floor) + fan.Lift, fan.Z) + basis * new Vector3(0, InteriorMeshBuilder.ConFanHubHeight, 0.07f);
            node.AddChild(new FanSpin
            {
                Name = "FanBlades",
                Mesh = _fanBlades ??= FurconModels.FanBlades(),
                MaterialOverride = material,
                Transform = new Transform3D(basis, at),
            });
        }
        FurconHost.AddTo(node, layout);   // the barman and the DJ (#2342)
        FurconStage.AddTo(node, layout, material);   // the ballroom's booth, light rig, spotlight, stand and speaker (#2342, phase 4)
        FurconDenDress.AddTo(node, layout);   // the dealers' stalls and the player tables' goods (#2342, phase 5)
        AddHalloween(node, material);
    }

    private static void AddHalloween(InteriorNode node, Material material)
    {
        var layout = node.Layout;
        var decor = new Node3D { Name = "HalloweenDecor", Visible = FurconService.Instance?.State.Halloween == true };
        for (int f = 0; f < layout.Floors.Count; f++)
            foreach (var room in layout.Floors[f].Rooms)
            {
                if (room.Type is not (RoomType.FurLounge or RoomType.ConDining)) continue;
                float y = layout.FloorY(f);
                // the ceiling corners hold webs (a built scratch is turned half way round, so the web is turned back to spread into the room), the tables a pumpkin each (every table of a lounge, every other one of the hall)
                float top = y + layout.StoreyHeight - 0.02f;
                foreach (var (cx, cz, tx, tz) in new[] { (room.X0 + 0.06f, room.Z0 + 0.06f, 0f, 0f), (room.X1 - 0.06f, room.Z1 - 0.06f, Mathf.Pi, 0f) })
                    decor.AddChild(new MeshInstance3D
                    {
                        Name = "Cobweb", Mesh = _cobweb ??= FurconModels.Cobweb(), MaterialOverride = material,
                        Transform = new Transform3D(new Basis(Vector3.Up, tx + Mathf.Pi), new Vector3(cx, top, cz)),
                    });
                int n = 0;
                foreach (var p in layout.Furniture)
                {
                    if (p.Floor != f || !room.Holds(p.X, p.Z) || p.Type is not (FurnitureType.CoffeeTable or FurnitureType.TableSet or FurnitureType.Table)) continue;
                    if (room.Type == RoomType.ConDining && n++ % 2 == 1) continue;
                    decor.AddChild(new MeshInstance3D
                    {
                        Name = "Pumpkin", Mesh = _pumpkin ??= FurconModels.Pumpkin(), MaterialOverride = material,
                        Position = new Vector3(p.X, y + p.Lift + p.H, p.Z),
                    });
                }
            }
        if (decor.GetChildCount() == 0) { decor.Free(); return; }
        node.AddChild(decor);
        Action show = () => decor.Visible = FurconService.Instance?.State.Halloween == true;
        if (FurconService.Instance is { } svc)
        {
            svc.Changed += show;
            decor.TreeExiting += () => { if (FurconService.Instance is { } s2) s2.Changed -= show; };
        }
    }
}
