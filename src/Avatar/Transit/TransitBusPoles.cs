using Godot;

namespace UnitSport.Avatar.Transit;

/// <summary>
/// A trolleybus's two poles (#2071), as <see cref="TransitVehicle.SetPoles"/> turns them: each a pivot at its base on the traction
/// kit, the pole <see cref="TransitPoles.Length"/> m along the pivot's -Z to the shoe at its tip. The pivot sits in a mount mirrored
/// along Z (scale z = -1), so the pole's -Z runs back from the base, as a real pole trails, while <c>SetPoles</c>'s pitch about X,
/// yaw about Y and its base in the section's frame stay as they are: the tip lands at the wire's height and lateral offset. At rest
/// (no rotation) the pole lies level, back over the roof, in the hooks of <see cref="TransitBusMeshes.Extras"/>.
/// </summary>
public static class TransitBusPoles
{
    /// <summary>The bases: metres behind the front (about a metre behind the front axle), either side of the axis, the pivot's height.</summary>
    public const float BaseAt = 3.6f, BaseX = 0.3f, BaseY = 3.65f;
    /// <summary>The hooks, metres back from the base; the pole's radius at its base.</summary>
    public const float HookAt = 5.4f, Radius = 0.035f;
    /// <summary>The poles drawn this far (m): past the far model's switch too, they read against the sky.</summary>
    public const float DrawRange = 400f;

    private static readonly Color PoleColour = new(0.1f, 0.1f, 0.11f);
    private static readonly Color ShoeColour = new(0.45f, 0.46f, 0.48f);

    private static ArrayMesh? _mesh;

    /// <summary>A pole along -Z from its pivot, tapering, a rope ring and the shoe at the tip. One mesh for every pole.</summary>
    public static ArrayMesh Mesh => _mesh ??= Build(TransitPoles.Length);

    private static ArrayMesh Build(float l)
    {
        // authored along +Z: Build turns it half a turn, to the pivot's -Z
        var m = new MeshScratch();
        m.Tube(Vector3.Zero, new Vector3(0f, 0f, l - 0.12f), Radius, 0.022f, PoleColour, 6);
        // the shoe: its groove's top at the tip, where the wire runs through it
        m.Box(new Vector3(0f, -0.03f, l - 0.06f), new Vector3(0.07f, 0.07f, 0.28f), ShoeColour);
        m.Box(new Vector3(0f, 0.005f, l - 0.06f), new Vector3(0.02f, 0.01f, 0.3f), PoleColour);
        // the spring housing at the foot
        m.Box(new Vector3(0f, 0f, 0.15f), new Vector3(0.14f, 0.12f, 0.4f), ShoeColour);
        return m.Build();
    }

    /// <summary>The two poles on <paramref name="section"/> (the front one, <paramref name="half"/> its half length), left first.</summary>
    public static void Mount(TransitVehicle v, Node3D section, float half)
    {
        var body = HumanMeshBuilder.VehicleMaterial();
        foreach (float side in new[] { -1f, 1f })
        {
            var @base = new Vector3(side * BaseX, BaseY, -half + BaseAt);
            var mount = new Node3D { Name = side < 0 ? "PoleMountLeft" : "PoleMountRight", Position = @base, Scale = new Vector3(1f, 1f, -1f) };
            var pivot = new Node3D { Name = "Pivot" };
            pivot.AddChild(Styles.ZoomRanges.Track(new MeshInstance3D { Name = "Pole", Mesh = Mesh, MaterialOverride = body, VisibilityRangeEnd = DrawRange }));
            mount.AddChild(pivot);
            section.AddChild(mount);
            v.AddPole(pivot, @base);
        }
    }
}
