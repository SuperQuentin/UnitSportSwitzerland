using Godot;
using UnitSport.Avatar;

namespace UnitSport.Interiors;

/// <summary>
/// Staff at a venue's counters (#1232): the clerk behind a bowling centre's shoe counter, the bartender
/// behind its bar. Each is a <see cref="SkinnedFigure"/> shown once from a look picked by the counter's
/// place in the plan (so every peer sees the same person), standing in the aisle between the back wall
/// and the counter, facing the customers. Nothing per frame: they stand, as the plan built them.
/// No collision: the counter in front of them already keeps everyone out.
/// </summary>
public partial class InteriorNode
{
    /// <summary>Where a piece's staff stand, in its own frame (front +Z): the aisle behind the counter.</summary>
    internal static float? StaffAt(FurniturePlan p) => p.Type switch
    {
        FurnitureType.ShoeCounter or FurnitureType.BarCounter or FurnitureType.BoxOffice or FurnitureType.ConcessionStand
            or FurnitureType.PrizeCounter
            => -p.D / 2 + 0.45f + (p.D - 0.45f - 0.8f) / 2,
        // #1242: behind a fast food's or a kebab's counter, a café's pastry case, at the DJ's decks
        FurnitureType.OrderCounter or FurnitureType.KebabCounter => -p.D / 2 + 0.6f + (p.D - 0.6f - 0.8f) / 2,
        FurnitureType.PastryCase => -p.D / 2 + 0.5f + (p.D - 0.5f - 0.8f) / 2,
        FurnitureType.DjBooth => -p.D / 2 + 0.37f,
        _ => null,
    };

    /// <summary>A DJ booth's platter on the side <paramref name="side"/> (±1, in the booth's own frame): the middle of its top, near enough to lay a hand on from <see cref="StaffAt"/>.</summary>
    internal static Vector3 PlatterAt(FurniturePlan booth, float side) => new(side * 0.52f, 1.15f, booth.D / 2 - 0.44f);

    /// <summary>Half a platter's width, m.</summary>
    internal const float PlatterHalf = 0.17f;

    private static void AddStaff(InteriorNode node)
    {
        var layout = node.Layout;
        Material? material = null;
        foreach (var p in layout.Furniture)
        {
            if (StaffAt(p) is not { } z) continue;
            // the convention's bar and DJ booth have a host you talk to (#2342, AddCon)
            if (InteriorGenerator.IsCon(layout.Type) && Occasions.Festivals.Furcon.FurconHost.Hosts(p.Type)) continue;
            material ??= HumanMeshBuilder.FigureMaterial();
            var basis = new Basis(Vector3.Up, p.Turns * Mathf.Pi / 2);
            node.AddChild(StaffFigure($"Staff_{p.Type}", StaffSeed(p), material,
                new Transform3D(basis, new Vector3(p.X, layout.FloorY(p.Floor) + p.Lift, p.Z) + basis * new Vector3(0, 0, z))));
        }
    }

    /// <summary>Who stands at a piece: by its place in the plan, the same person on every peer.</summary>
    internal static int StaffSeed(FurniturePlan p) => (int)(Occasions.OccasionHash.Unit((int)(p.X * 100), (int)(p.Z * 100), 17, (uint)p.Type) * 997);

    /// <summary>A person standing still at <paramref name="at"/>, facing its +Z (a figure is authored looking down -Z: turned round).</summary>
    internal static SkinnedFigure StaffFigure(string name, int seed, Material material, Transform3D at)
    {
        var figure = new SkinnedFigure { Name = name, MaterialOverride = material, Transform = at * new Transform3D(new Basis(Vector3.Up, Mathf.Pi), Vector3.Zero) };
        figure.Show(new FigureLook(HumanPalette.ForRider(seed)));
        HumanMeshBuilder.PosePosed(figure, HumanPose.Standing);
        return figure;
    }
}
