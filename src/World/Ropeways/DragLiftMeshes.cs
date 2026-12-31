using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Styles;
using UnitSport.World.Coasters;

namespace UnitSport.World.Ropeways;

/// <summary>
/// What a drag lift pulls people with (#3383): a T-bar for two, a bar to one side for one, a rope tow's handle. Each is a stiff piece on
/// a rope that pays out of the cable. The piece's origin is where a T-bar's bar is, behind the riders' thighs, its Y up the stem; the
/// stem's place and size at the hand come from the rider's pose (<see cref="HumanMeshBuilder.DragStem"/>, <see cref="HandGrip.StemLow"/>).
/// </summary>
public static class DragLiftMeshes
{
    /// <summary>The rope between piece and cable, one metre down from the origin, stretched per carrier.</summary>
    public const float RopeRadius = 0.009f;
    /// <summary>A rope tow's rope over the snow at the rider's hand, m: the handle stands on it.</summary>
    private const float TowRope = 1f;

    private static readonly Color Steel = new(0.40f, 0.42f, 0.45f), Dark = new(0.13f, 0.13f, 0.14f), Yellow = new(0.95f, 0.75f, 0.12f);
    private static readonly Dictionary<(RopewayKind, int), ArrayMesh> Cache = new();
    private static ArrayMesh? _rope;

    public static ArrayMesh Rope()
    {
        if (_rope != null) return _rope;
        var m = new CoasterMesh();
        m.Tube(Vector3.Zero, Vector3.Down, RopeRadius, Dark, 6);
        ShowcaseTrace.Mark();
        return _rope = m.Build();
    }

    /// <summary>How far under the cable a T-bar's rope comes out of its spring box, m.</summary>
    public const float BoxLow = 0.95f;
    private static ArrayMesh? _box;

    /// <summary>What a T-bar hangs from, its origin at the cable: a bow round the pylons' wheels, and the spring box that winds the rope in.</summary>
    public static ArrayMesh Box()
    {
        if (_box != null) return _box;
        var m = new CoasterMesh();
        Vector3[] bow = [new(0, 0.03f, 0), new(0.13f, -0.02f, 0), new(0.21f, -0.18f, 0), new(0.20f, -0.36f, 0), new(0.10f, -0.50f, 0), new(0, -0.58f, 0)];
        for (int i = 1; i < bow.Length; i++) m.Tube(bow[i - 1], bow[i], 0.02f, Dark, 8, caps: true);
        m.Box(new Vector3(0, 0, 0), new Vector3(0.07f, 0.09f, 0.2f), Dark);
        m.Tube(new Vector3(-0.08f, -0.72f, 0), new Vector3(0.08f, -0.72f, 0), 0.15f, Steel, 14, caps: true);
        m.Tube(new Vector3(0, -0.82f, 0), new Vector3(0, -BoxLow, 0), 0.03f, Dark, 8, caps: true);
        ShowcaseTrace.Mark();
        return _box = m.Build();
    }

    /// <summary>Where on the stem the rope is tied, from the piece's origin, m.</summary>
    public static float RopeAt(RopewayKind kind) => kind == RopewayKind.RopeTow ? TowFoot : 1.05f;

    private const float TowFoot = (TowRope - HumanMeshBuilder.DragBarHeight) / 0.8660254f;

    public static ArrayMesh Piece(RopewayKind kind, int places)
    {
        if (Cache.TryGetValue((kind, places), out var mesh)) return mesh;
        var m = new CoasterMesh();
        float held = HandGrip.StemLow.HandleRadius;
        if (kind == RopewayKind.RopeTow)
        {
            m.Tube(new Vector3(0, TowFoot, 0), new Vector3(0, TowFoot + 0.42f, 0), held, Dark, 10, caps: true);
            m.Tube(new Vector3(0, TowFoot - 0.03f, 0), new Vector3(0, TowFoot + 0.05f, 0), 0.026f, Yellow, 10, caps: true);
        }
        else
        {
            // the bar: rounded ends, a thicker middle where the stem goes in
            float left = places == 1 ? -0.04f : -0.52f, right = places == 1 ? 0.58f : 0.52f;
            m.Tube(new Vector3(left, 0, 0), new Vector3(right, 0, 0), 0.024f, Yellow, 10, caps: true);
            foreach (float x in places == 1 ? new[] { right } : [left, right])
                m.Tube(new Vector3(x - 0.02f, 0, 0), new Vector3(x + 0.02f, 0, 0), 0.032f, Yellow, 10, caps: true);
            m.Tube(new Vector3(0, -0.03f, 0), new Vector3(0, 0.16f, 0), 0.027f, Yellow, 10, caps: true);
            m.Tube(new Vector3(0, 0.16f, 0), new Vector3(0, 1f, 0), held, Steel, 10, caps: true);
            m.Tube(new Vector3(0, 0.97f, 0), new Vector3(0, 1.06f, 0), 0.022f, Dark, 10, caps: true);
        }
        ShowcaseTrace.Mark();
        return Cache[(kind, places)] = m.Build();
    }

    /// <summary>The rope from the cable to a piece's stem.</summary>
    public static Transform3D RopeFrame(Vector3 cable, Vector3 stem)
    {
        var up = cable - stem;
        float length = Mathf.Max(0.02f, up.Length());
        var y = up / length;
        var x = y.Cross(Mathf.Abs(y.Z) < 0.9f ? Vector3.Back : Vector3.Right).Normalized();
        return new Transform3D(new Basis(x, y * length, x.Cross(y)), cable);
    }

    [Showcase("World", "Ropeways")]
    private static IEnumerable<(string Name, Func<Node3D> Make)> Showcase()
    {
        static Node3D Riders(RopewayKind kind, int places, DragStance stance)
        {
            var root = new Node3D();
            var prop = StyleKit.Material(MaterialRole.Prop);
            var piece = HumanMeshBuilder.DragStem(0);
            root.AddChild(new MeshInstance3D { Mesh = Piece(kind, places), MaterialOverride = prop, Transform = piece });
            var tied = piece * new Vector3(0, RopeAt(kind), 0);
            if (kind == RopewayKind.TBar)
            {
                var hung = new Transform3D(piece.Basis, tied + piece.Basis.Y * (1.2f + BoxLow));
                root.AddChild(new MeshInstance3D { Mesh = Box(), MaterialOverride = prop, Transform = hung });
                root.AddChild(new MeshInstance3D { Mesh = Rope(), MaterialOverride = prop, Transform = RopeFrame(hung * new Vector3(0, -BoxLow, 0), tied) });
            }
            else root.AddChild(new MeshInstance3D { Mesh = Rope(), MaterialOverride = prop, Transform = RopeFrame(tied + Vector3.Forward * 2, tied + Vector3.Back * 2) });
            for (int seat = 0; seat < places; seat++)
            {
                float across = places == 1 ? 0.35f : (seat - 0.5f) * LiftBoarding.SeatPitch;
                var rider = new SkinnedFigure { MaterialOverride = HumanMeshBuilder.FigureMaterial(), Position = new Vector3(across, 0, 0) };
                rider.Show(new FigureLook(HumanPalette.ForRider(seat + 1), Helmet: stance != DragStance.Walk, Grip: HumanMeshBuilder.DragGrip(-across)));
                HumanMeshBuilder.PoseDragLift(rider, stance, -across, 1, 0.1f, 1.6f, 0);
                if (stance != DragStance.Walk)
                {
                    var skis = SnowRig.Gear(SkiPalette.ForRider(seat + 1), stance == DragStance.Board);
                    LiftBoardingMeshes.PlaceOnSnow(skis, stance == DragStance.Board, 0);
                    rider.AddChild(skis);
                }
                root.AddChild(rider);
            }
            return root;
        }
        yield return ("Drag lift, T-bar on skis", () => Riders(RopewayKind.TBar, 2, DragStance.Skis));
        yield return ("Drag lift, T-bar on foot", () => Riders(RopewayKind.TBar, 2, DragStance.Walk));
        yield return ("Drag lift, bar for one, snowboard", () => Riders(RopewayKind.TBar, 1, DragStance.Board));
        yield return ("Drag lift, rope tow on skis", () => Riders(RopewayKind.RopeTow, 1, DragStance.Skis));
    }
}
