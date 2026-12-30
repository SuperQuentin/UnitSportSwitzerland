using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Avatar;
using UnitSport.Core;

namespace UnitSport.World.Ropeways;

/// <summary>
/// A cabin seen from near (#2341): its shell with see-through panes, hanger, benches and two door leaves that slide. Shared
/// meshes, one per shape; what moves is the leaves' nodes. <see cref="CabinShape"/> says every size, so the model and the deck agree.
/// </summary>
public partial class CabinModel : Node3D
{
    // steel, floor and seat are colours vehicle_real.gdshaderinc knows as metal and cloth; what it does not know is lacquer
    private static readonly Color Paint = new(0.78f, 0.12f, 0.10f), Frame = new(0.17f, 0.18f, 0.2f), Roof = new(0.85f, 0.85f, 0.83f),
        Steel = new(0.72f, 0.72f, 0.74f), Floor = new(0.42f, 0.43f, 0.45f), Seat = new(0.2f, 0.22f, 0.3f), Lining = new(0.86f, 0.88f, 0.89f),
        Pole = new(0.95f, 0.72f, 0.1f), Pane = new(0.32f, 0.45f, 0.52f, 0.34f);
    /// <summary>Where the windows begin, over the floor, m.</summary>
    private const float Waist = 0.86f;

    private static readonly Dictionary<CabinShape, (ArrayMesh Shell, ArrayMesh Leaf)> Made = new();
    private static Material? _body, _glass, _clear;
    /// <summary>Of the realistic cars' glass, how far it is what one sees from the seat: a lift's panes are clear, a car's tinted.</summary>
    private const float Clear = 0.8f;
    private static readonly StringName FromSeat = "from_seat";

    private readonly MeshInstance3D[] _leaves = new MeshInstance3D[2];
    private CabinShape _shape;
    private float _open = -1;

    public static CabinModel Create(CabinShape shape)
    {
        if (!Made.TryGetValue(shape, out var made)) Made[shape] = made = (Shell(shape), Leaf(shape));
        _body ??= HumanMeshBuilder.VehicleMaterial();
        var c = new CabinModel { Name = "Cabin", _shape = shape };
        c.SetProcess(false);
        MeshInstance3D Part(Mesh mesh)
        {
            var n = new MeshInstance3D { Mesh = mesh };
            c.AddChild(n);
            MeshScratch.Paint(n, _body, Glass);
            return n;
        }
        Part(made.Shell);
        for (int i = 0; i < 2; i++)
        {
            c._leaves[i] = Part(made.Leaf);
            c._leaves[i].CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }
        c.Doors(0);
        return c;
    }

    /// <summary>The panes of the style in force. The plain glass in Realistic adds a mirror on top of its own colour, which on flat panes this big is milk.</summary>
    private static Material Glass
    {
        get
        {
            if (!Styles.StyleKit.HasPhotos) return _glass ??= CarRig.GlassMaterial();
            if (_clear != null) return _clear;
            var clear = new ShaderMaterial { Shader = CarRig.RealGlass.Value };
            clear.SetShaderParameter(FromSeat, Clear);
            return _clear = clear;
        }
    }

    /// <summary>The style changed: its panes are another material.</summary>
    internal void Restyle()
    {
        foreach (var n in GetChildren()) if (n is MeshInstance3D m) MeshScratch.Paint(m, _body!, Glass);
    }

    /// <summary>How far open, 0 to 1: the leaves come out of the wall, then slide apart along it.</summary>
    public void Doors(float open)
    {
        if (open == _open) return;
        _open = open;
        float out_ = Mathf.SmoothStep(0, 1, Mathf.Clamp(open / 0.25f, 0, 1)) * 0.075f;
        float along = Mathf.SmoothStep(0, 1, Mathf.Clamp((open - 0.15f) / 0.85f, 0, 1)) * (_shape.DoorHalf - 0.02f);
        for (int i = 0; i < 2; i++)
        {
            int ahead = i == 0 ? -1 : 1;
            _leaves[i].Position = new Vector3(_shape.DoorSide * (_shape.HalfWidth - CabinShape.Wall / 2 + out_), 0, ahead * (_shape.DoorHalf / 2 + along));
        }
    }

    private static ArrayMesh Shell(CabinShape c)
    {
        var s = new MeshScratch();
        float w = c.HalfWidth, l = c.HalfLength, h = c.Height, t = CabinShape.Wall, side = c.DoorSide, mx = w - t / 2, mz = l - t / 2;
        float head = CabinShape.DoorHeight, sill = h - 0.14f;
        void Box(float x0, float x1, float y0, float y1, float z0, float z1, Color k) =>
            s.Box(new Vector3((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2), new Vector3(MathF.Abs(x1 - x0), y1 - y0, MathF.Abs(z1 - z0)), k);
        Box(-w + 0.01f, w - 0.01f, -0.12f, 0, -l + 0.01f, l - 0.01f, Floor);
        Box(-w - 0.03f, w + 0.03f, h, h + 0.1f, -l - 0.03f, l + 0.03f, Roof);
        // the corner posts, then each wall: painted below, a pane above, a band under the roof
        foreach (int x in stackalloc[] { -1, 1 })
            foreach (int z in stackalloc[] { -1, 1 }) Box(x * (w - 0.08f), x * w, 0, h, z * (l - 0.08f), z * l, Frame);
        foreach (int z in stackalloc[] { -1, 1 })
        {
            Box(-w + 0.08f, w - 0.08f, 0, Waist, z * (l - t), z * l, Paint);
            Box(-w + 0.08f, w - 0.08f, sill, h, z * (l - t), z * l, Paint);
            s.Pane([new(-w + 0.08f, Waist, z * mz), new(w - 0.08f, Waist, z * mz), new(w - 0.08f, sill, z * mz), new(-w + 0.08f, sill, z * mz)], Pane);
        }
        void Along(float x, float z0, float z1)
        {
            if (z1 - z0 < 0.03f) return;
            Box(x * (w - t), x * w, 0, Waist, z0, z1, Paint);
            Box(x * (w - t), x * w, sill, h, z0, z1, Paint);
            s.Pane([new(x * mx, Waist, z0), new(x * mx, Waist, z1), new(x * mx, sill, z1), new(x * mx, sill, z0)], Pane);
        }
        Along(-side, -l + 0.08f, l - 0.08f);
        Along(side, -l + 0.08f, -c.DoorHalf - 0.05f);
        Along(side, c.DoorHalf + 0.05f, l - 0.08f);
        foreach (int z in stackalloc[] { -1, 1 }) Box(side * (w - t), side * w, 0, h, z * c.DoorHalf, z * (c.DoorHalf + 0.05f), Frame);
        Box(side * (w - t), side * w, head, h, -c.DoorHalf, c.DoorHalf, Paint);
        // the sill over the gap, thin and just under the platform's level
        Box(side * (w - 0.02f), side * (w + CabinShape.Gap - 0.02f), -0.06f, -0.015f, -c.DoorHalf, c.DoorHalf, Steel);
        if (c.Bench > 0)
            foreach (int z in stackalloc[] { -1, 1 })
            {
                float back = z * (l - t), front = z * (l - t - c.Bench);
                Box(-w + t + 0.01f, w - t - 0.01f, CabinShape.BenchHeight - 0.07f, CabinShape.BenchHeight, back, front, Seat);
                Box(-w + t + 0.01f, w - t - 0.01f, CabinShape.BenchHeight + 0.08f, Waist - 0.02f, back, back - z * 0.05f, Seat);
                Box(-w + 0.2f, w - 0.2f, 0, CabinShape.BenchHeight - 0.07f, back, back - z * 0.08f, Lining);
                // the ski rack outside
                Box(-w * 0.6f, w * 0.6f, 0.35f, 0.42f, z * l, z * (l + 0.09f), Frame);
            }
        else
        {
            foreach (var p in c.Poles()) s.Tube(new Vector3(p.X, 0, p.Y), new Vector3(p.X, h, p.Y), 0.019f, Pole, 8);
            foreach (int x in stackalloc[] { -1, 1 }) s.Tube(new Vector3(x * 0.6f, h - 0.3f, -l + 0.1f), new Vector3(x * 0.6f, h - 0.3f, l - 0.1f), 0.017f, Pole, 6);
        }
        // the hanger, from the roof's frame up to the grip on the cable
        float roof = h + 0.1f, arm = c.Bench > 0 ? 0.045f : 0.09f, reach = MathF.Min(l * 0.6f, 1.2f);
        foreach (int z in stackalloc[] { -1, 1 }) s.Tube(new Vector3(0, roof - 0.02f, z * reach), new Vector3(0, roof + (c.Hang - roof) * 0.45f, 0), arm * 0.7f, Steel, 8);
        s.Tube(new Vector3(0, roof + (c.Hang - roof) * 0.4f, 0), new Vector3(0, c.Hang - 0.05f, 0), arm, Steel, 8);
        Box(-0.09f, 0.09f, c.Hang - 0.12f, c.Hang + 0.09f, -0.28f * (c.Bench > 0 ? 1 : 3), 0.28f * (c.Bench > 0 ? 1 : 3), Frame);
        return s.BuildMeshSpace();
    }

    /// <summary>One leaf, its middle at the origin's height and place along the wall.</summary>
    private static ArrayMesh Leaf(CabinShape c)
    {
        var s = new MeshScratch();
        float half = c.DoorHalf / 2 - 0.004f, low = 0.02f, top = CabinShape.DoorHeight - 0.01f;
        foreach (int z in stackalloc[] { -1, 1 }) s.Box(new Vector3(0, (low + top) / 2, z * (half - 0.025f)), new Vector3(0.04f, top - low, 0.05f), Frame);
        s.Box(new Vector3(0, (low + Waist) / 2, 0), new Vector3(0.038f, Waist - low, 2 * half - 0.1f), Paint);
        s.Box(new Vector3(0, top - 0.03f, 0), new Vector3(0.038f, 0.06f, 2 * half - 0.1f), Frame);
        s.Pane([new(0, Waist, -half + 0.05f), new(0, Waist, half - 0.05f), new(0, top - 0.06f, half - 0.05f), new(0, top - 0.06f, -half + 0.05f)], Pane);
        return s.BuildMeshSpace();
    }

    [Showcase("World")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseCabins()
    {
        static CabinModel Of(RopewayKind kind, int carrier, float open, int seats = 0)
        {
            var line = new RopewayLine(kind, [0, 0], [0, 900], [1000, 1300]);
            if (seats > 0) line.Apply(new Terrain.Format.RopewayInfo(0, 0, 0, 900, "cable_car", 0, seats, null, ""));
            var c = Create(CabinShape.Of(line, carrier));
            c.Doors(open);
            return c;
        }
        yield return ("Gondola cabin, doors open", () => Of(RopewayKind.Gondola, 0, 1));
        yield return ("Gondola cabin, doors shut", () => Of(RopewayKind.Gondola, 0, 0));
        yield return ("Cable car cabin, doors open", () => Of(RopewayKind.CableCar, 0, 1));
        yield return ("Cable car's second cabin, doors half open", () => Of(RopewayKind.CableCar, 1, 0.5f));
        yield return ("Small cable car cabin, doors open", () => Of(RopewayKind.CableCar, 0, 1, 12));
        yield return ("Small cable car cabin, doors shut", () => Of(RopewayKind.CableCar, 0, 0, 12));
    }
}
