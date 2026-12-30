using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Styles;
using UnitSport.World.Coasters;

namespace UnitSport.World.Ropeways;

/// <summary>
/// What a chairlift moves at its boarding place (#3383), for the prop material: the safety bar, the boarding gates and their
/// arms, the loading carpet and its ribs, the boards on the ground at the loading and unloading lines. Built once per size and
/// shared; the gates, carpet and boards carry their <see cref="LiftSurface"/>. Whatever moves is a node or an instance of its own. Everything faces -Z, up the line.
/// </summary>
public static class LiftBoardingMeshes
{
    /// <summary>A rider's hip in its body's own frame on a chair: the body is 0.5 m under the bench's line (<c>FootPlayer.LiftPose</c>).</summary>
    public static readonly Vector3 HipInBody = new(0, 0.62f, 0.2f);
    /// <summary>The same from the chair's grip on the cable, <paramref name="hang"/> above its bench.</summary>
    public static Vector3 Hip(float hang, float across) => new(across, -hang - 0.5f + HipInBody.Y, HipInBody.Z);

    /// <summary>What the bar turns on, from a rider's hip: behind the shoulders, so far up that the handles pass in front of the face and over the head.</summary>
    private static readonly Vector3 Pivot = new(0, 0.62f, 0.24f);
    /// <summary>How far a bar that is up is turned back over the riders, radians.</summary>
    public const float BarUp = 1.6f;

    public const float GateHeight = 0.95f, RibPitch = 0.3f, CarpetHigh = 0.05f;

    private static readonly Color Steel = new(0.55f, 0.57f, 0.60f), Dark = new(0.11f, 0.11f, 0.12f), Rubber = new(0.16f, 0.17f, 0.19f);
    private static readonly Color Yellow = new(0.95f, 0.75f, 0.12f), Red = new(0.80f, 0.13f, 0.11f), Green = new(0.13f, 0.55f, 0.27f), White = new(0.80f, 0.80f, 0.78f);

    private static readonly Dictionary<(string, int, int), ArrayMesh> Cache = new();

    private static ArrayMesh Shared(string what, int seats, float length, Func<ArrayMesh> build)
    {
        var key = (what, seats, Mathf.RoundToInt(length * 100));
        if (!Cache.TryGetValue(key, out var mesh)) Cache[key] = mesh = build();
        return mesh;
    }

    private static float SeatX(int seat, int seats) => (seat - (seats - 1) * 0.5f) * LiftBoarding.SeatPitch;

    /// <summary>Where a chair's bar is, from the chair's own frame, <paramref name="down"/> 0 (over the riders) to 1.</summary>
    public static Transform3D BarFrame(float hang, float down) =>
        new(new Basis(Vector3.Right, (1 - down) * BarUp), Hip(hang, 0) + Pivot);

    /// <summary>
    /// The safety bar down, its origin on the axis it turns on: a tube across the riders' laps held by an arm at each end, two
    /// upright handles before each rider where their fists are (<see cref="HumanMeshBuilder.LapBarHandles"/>), and a footrest
    /// under each pair of feet.
    /// </summary>
    public static ArrayMesh Bar(int seats) => Shared("bar", seats, 0, () =>
    {
        var m = new CoasterMesh();
        var hip = -Pivot;
        var handles = HumanMeshBuilder.LapBarHandles();
        float half = seats * LiftBoarding.SeatPitch / 2 - 0.02f, along = HumanMeshBuilder.LapBarHandleLength / 2;
        var lap = hip + new Vector3(0, handles[0].Origin.Y - 0.12f, handles[0].Origin.Z - 0.05f);
        m.Tube(lap + Vector3.Left * half, lap + Vector3.Right * half, 0.022f, Steel, 8, caps: true);
        foreach (float s in new[] { -1f, 1f })
        {
            var side = new Vector3(s * half, 0, 0);
            m.Tube(side, lap + side, 0.024f, Steel, 8, caps: true);
        }
        const float tread = 0.022f;
        var rest = hip + HumanMeshBuilder.ChairliftRest + Vector3.Down * tread;
        for (int seat = 0; seat < seats; seat++)
        {
            float x = SeatX(seat, seats);
            foreach (var handle in handles)
            {
                var at = hip + handle.Origin + new Vector3(x, 0, 0);
                var up = handle.Basis.Z * along;
                if (up.Y < 0) up = -up;
                m.Tube(at - up, at + up, HandGrip.LapBar.HandleRadius, Dark, 10, caps: true);
                m.Tube(at - up, new Vector3(at.X, lap.Y, lap.Z), HandGrip.LapBar.HandleRadius * 0.8f, Steel, 8);
            }
            // between the rider's knees, down to the rest
            var foot = rest with { X = x };
            m.Tube(new Vector3(x, lap.Y, lap.Z), foot, 0.016f, Steel, 6);
            m.Tube(foot + Vector3.Left * 0.24f, foot + Vector3.Right * 0.24f, tread, Dark, 8, caps: true);
        }
        ShowcaseTrace.Mark();
        return m.Build();
    });

    /// <summary>A bubble's radius round the riders' hips, how far down before them and behind their heads it reaches when shut, and how far it turns back to open, m and radians.</summary>
    private const float BubbleRound = 1.13f, BubbleFront = -0.21f, BubbleBack = 1.75f;
    public const float BubbleOpen = 1.75f;

    /// <summary>Where a chair's bubble is, from the chair's own frame, <paramref name="shut"/> 0 (behind the backrests) to 1.</summary>
    public static Transform3D BubbleFrame(float hang, float shut) => new(new Basis(Vector3.Right, (1 - shut) * BubbleOpen), Hip(hang, 0));

    /// <summary>
    /// The bubble over a chair's riders, shut, its origin on the axis it turns on, at their hips: a sheet bent round them from their knees to
    /// behind their heads, under the cross-beam and inside the hoop, so that it swings back past both. Two surfaces: its frame, and the
    /// clear sheet with the edge of each side.
    /// </summary>
    public static ArrayMesh Bubble(int seats) => Shared("bubble", seats, 0, () =>
    {
        const int steps = 14;
        float half = seats * LiftBoarding.SeatPitch / 2 + 0.005f;
        static Vector3 On(float x, float radius, float t)
        {
            float a = Mathf.Lerp(BubbleFront, BubbleBack, t);
            return new Vector3(x, radius * Mathf.Sin(a), -radius * Mathf.Cos(a));
        }
        var frame = new CoasterMesh();
        foreach (float s in new[] { -half, half })
        {
            for (int i = 0; i < steps; i++) frame.Tube(On(s, BubbleRound, i / (float)steps), On(s, BubbleRound, (i + 1) / (float)steps), 0.012f, Dark, 6);
            frame.Tube(new Vector3(s, 0, 0), On(s, BubbleRound, 0.42f), 0.012f, Dark, 6, caps: true);
        }
        foreach (float t in new[] { 0f, 1f }) frame.Tube(On(-half, BubbleRound, t), On(half, BubbleRound, t), 0.012f, Dark, 6, caps: true);
        var mesh = frame.Build();

        var (at, normals, triangles) = (new List<Vector3>(), new List<Vector3>(), new List<int>());
        void Strip(Func<float, Vector3> a, Func<float, Vector3> b, Func<float, Vector3> normal)
        {
            int first = at.Count;
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps;
                at.Add(a(t)); at.Add(b(t));
                normals.Add(normal(t)); normals.Add(normal(t));
                if (i < steps) triangles.AddRange([first + 2 * i, first + 2 * i + 1, first + 2 * i + 3, first + 2 * i, first + 2 * i + 3, first + 2 * i + 2]);
            }
        }
        Strip(t => On(-half, BubbleRound, t), t => On(half, BubbleRound, t), t => On(0, 1, t));
        foreach (float s in new[] { -1f, 1f }) Strip(t => On(s * half, BubbleRound - 0.34f, t), t => On(s * half, BubbleRound, t), _ => new Vector3(s, 0, 0));
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = at.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = triangles.ToArray();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(1, BubbleGlass.Value);
        return mesh;
    });

    /// <summary>A bubble's tinted sheet, seen from both sides.</summary>
    private static readonly Lazy<StandardMaterial3D> BubbleGlass = new(() => StyleKit.Glass(new StandardMaterial3D
    {
        AlbedoColor = new Color(0.10f, 0.34f, 0.58f, 0.36f), Roughness = 0.08f, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    }));

    /// <summary>The gates' posts, one each side of every lane, on a rail in the snow. The origin is on the ground in the middle of the gate line.</summary>
    public static ArrayMesh GatePosts(int seats) => Shared("posts", seats, 0, () =>
    {
        var m = new LiftParts();
        float half = seats * LiftBoarding.SeatPitch / 2;
        for (int i = 0; i <= seats; i++)
        {
            float x = -half + i * LiftBoarding.SeatPitch;
            m.Box(new Vector3(x, GateHeight / 2, 0), new Vector3(0.07f, GateHeight, 0.09f), LiftSurface.Galvanised, Steel);
            m.Box(new Vector3(x, GateHeight + 0.03f, 0), new Vector3(0.09f, 0.06f, 0.11f), LiftSurface.Painted, i == 0 || i == seats ? Red : Yellow);
        }
        // the lanes that lead up to it, at the outer posts only
        foreach (float s in new[] { -1f, 1f })
        {
            m.Bar(new Vector3(s * half, GateHeight - 0.08f, 0), new Vector3(s * half, GateHeight - 0.08f, 1.2f), 0.02f, LiftSurface.Galvanised, Steel);
            m.Box(new Vector3(s * half, GateHeight / 2 - 0.05f, 1.2f), new Vector3(0.06f, GateHeight - 0.1f, 0.06f), LiftSurface.Galvanised, Steel);
        }
        return LiftMesh.Build(m.All)!;
    });

    /// <summary>One lane's arm shut, its origin at the post it turns on, reaching to the right across the lane.</summary>
    public static ArrayMesh GateArm() => Shared("arm", 0, 0, () =>
    {
        var m = new LiftParts();
        const float reach = LiftBoarding.SeatPitch - 0.16f;
        m.Bar(new Vector3(0.04f, 0, 0), new Vector3(0.04f + reach, 0, 0), 0.018f, LiftSurface.Painted, Red);
        m.Box(new Vector3(0.06f + reach * 0.55f, -0.10f, 0), new Vector3(reach * 0.7f, 0.18f, 0.02f), LiftSurface.Printed, White);
        return LiftMesh.Build(m.All)!;
    });

    /// <summary>Where a lane's arm is, in the gate's frame, <paramref name="open"/> 0 to 1: it swings away from the riders.</summary>
    public static Transform3D ArmFrame(int lane, int seats, float open) =>
        new(new Basis(Vector3.Up, open * 1.45f), new Vector3(SeatX(lane, seats) - LiftBoarding.SeatPitch / 2, GateHeight - 0.15f, 0));

    /// <summary>The carpet's bed, its origin on the ground at the end the riders step on, <paramref name="length"/> long.</summary>
    public static ArrayMesh Carpet(int seats, float length) => Shared("carpet", seats, length, () =>
    {
        var m = new LiftParts();
        float w = CarpetWide(seats);
        // the belt runs along the carpet, whichever way it is longer
        m.All.Add(new LiftPart(LiftShape.Box, new Transform3D(Basis.Identity, new Vector3(0, CarpetHigh / 2 - 0.1f, -length / 2)),
            new Vector3(w, CarpetHigh + 0.2f, length), LiftSurface.Belt, Rubber, false) { Along = 2 });
        foreach (float s in new[] { -1f, 1f })
            m.Box(new Vector3(s * (w / 2 + 0.06f), CarpetHigh / 2 - 0.08f, -length / 2), new Vector3(0.12f, CarpetHigh + 0.2f, length + 0.3f), LiftSurface.Galvanised, Steel);
        m.Box(new Vector3(0, CarpetHigh / 2 - 0.09f, 0.08f), new Vector3(w, CarpetHigh + 0.2f, 0.16f), LiftSurface.Painted, Yellow);
        m.Box(new Vector3(0, CarpetHigh / 2 - 0.09f, -length - 0.08f), new Vector3(w, CarpetHigh + 0.2f, 0.16f), LiftSurface.Painted, Yellow);
        return LiftMesh.Build(m.All)!;
    });

    /// <summary>The belt's ribs, which go round a pitch at a time on their own node.</summary>
    public static ArrayMesh Ribs(int seats, float length) => Shared("ribs", seats, length, () =>
    {
        var m = new LiftParts();
        float w = CarpetWide(seats) - 0.06f;
        for (int i = 0; i < RibCount(length); i++)
            m.All.Add(new LiftPart(LiftShape.Box, new Transform3D(Basis.Identity, new Vector3(0, CarpetHigh + 0.004f, -i * RibPitch - 0.03f)),
                new Vector3(w, 0.014f, 0.05f), LiftSurface.Belt, new Color(0.30f, 0.32f, 0.35f), false) { Along = 2 });
        return LiftMesh.Build(m.All)!;
    });

    private static float CarpetWide(int seats) => seats * LiftBoarding.SeatPitch + 0.2f;
    private static int RibCount(float length) => Math.Max(1, (int)(length / RibPitch) - 1);

    /// <summary>
    /// The board across the snow at the loading line (red, a white mark where each rider stands) or the unloading line (green).
    /// </summary>
    public static ArrayMesh Line(int places, bool top) => Shared(top ? "unload" : "load", places, 0, () =>
    {
        const float pitch = LiftBoarding.SeatPitch;
        var m = new LiftParts();
        m.Box(new Vector3(0, -0.07f, 0), new Vector3(places * pitch + 0.3f, 0.2f, 0.22f), LiftSurface.Printed, top ? Green : Red);
        for (int i = 0; i < places && !top; i++)
            m.Box(new Vector3((i - (places - 1) * 0.5f) * pitch, -0.05f, 0), new Vector3(0.30f, 0.18f, 0.12f), LiftSurface.Printed, White);
        return LiftMesh.Build(m.All)!;
    });

    /// <summary>A rider's skis or board under the feet of who stands on the snow, <paramref name="slope"/> its rise ahead.</summary>
    public static void PlaceOnSnow(Node3D skis, bool board, float slope)
    {
        var turn = new Basis(Vector3.Right, Mathf.Atan(slope));
        skis.Transform = new Transform3D(turn, turn * new Vector3(0, 0, board ? 0 : -0.02f));
    }

    [Showcase("World", "Ropeways")]
    private static IEnumerable<(string Name, Func<Node3D> Make)> Showcase()
    {
        static MeshInstance3D Prop(Mesh mesh, Transform3D? at = null) =>
            new() { Mesh = mesh, MaterialOverride = StyleKit.Material(MaterialRole.Prop), Transform = at ?? Transform3D.Identity };
        static Node3D Group(params Node3D[] parts)
        {
            var root = new Node3D();
            foreach (var p in parts) root.AddChild(p);
            return root;
        }
        static Node3D Chair(int seats, float down, float? bubble = null, bool heated = false)
        {
            const float hang = ChairMeshBuilder.Hang;
            var root = Group(Prop(ChairMeshBuilder.Mesh(seats, heated)),
                Prop(Bar(seats), BarFrame(hang, down)));
            if (bubble is { } shut)
            {
                var hood = new MeshInstance3D { Mesh = Bubble(seats), Transform = BubbleFrame(hang, shut) };
                hood.SetSurfaceOverrideMaterial(0, StyleKit.Material(MaterialRole.Prop));
                root.AddChild(hood);
            }
            for (int seat = 0; seat < seats; seat += 2)
            {
                var rider = new SkinnedFigure { MaterialOverride = HumanMeshBuilder.FigureMaterial(), Position = Hip(hang, SeatX(seat, seats)) };
                // on skis, on foot, on a board
                var feet = (seat / 2 % 3) switch { 0 => DragStance.Skis, 1 => DragStance.Walk, _ => DragStance.Board };
                rider.Show(new FigureLook(HumanPalette.ForRider(seat + 1), Helmet: feet != DragStance.Walk, Grip: down > 0.98f ? GripId.LapBar : GripId.None));
                HumanMeshBuilder.PoseChairlift(rider, down, feet);
                if (feet != DragStance.Walk)
                {
                    var skis = SnowRig.Gear(SkiPalette.ForRider(seat + 1), feet == DragStance.Board);
                    skis.Transform = HumanMeshBuilder.ChairliftGear(down, feet == DragStance.Board);
                    rider.AddChild(skis);
                }
                root.AddChild(rider);
            }
            root.Position = new Vector3(0, 3.4f, 0);
            return Group(root);
        }
        yield return ("Chair, bar down", () => Chair(4, 1));
        yield return ("Chair, bar half way", () => Chair(4, 0.5f));
        yield return ("Chair, bar up", () => Chair(4, 0));
        yield return ("Chair for one", () => Chair(1, 1));
        yield return ("Chair for three", () => Chair(3, 1));
        yield return ("Chair for eight", () => Chair(8, 1));
        yield return ("Chair, bubble shut", () => Chair(6, 1, 1));
        yield return ("Chair, bubble half way", () => Chair(6, 1, 0.5f));
        yield return ("Chair, bubble open, heated seats", () => Chair(6, 0, 0, heated: true));
        foreach (bool shut in new[] { true, false })
            yield return (shut ? "Gates, shut" : "Gates, open", () =>
            {
                var root = Group(Prop(GatePosts(4)));
                for (int lane = 0; lane < 4; lane++) root.AddChild(Prop(GateArm(), ArmFrame(lane, 4, shut ? 0 : 1)));
                return root;
            });
        yield return ("Loading carpet", () => Group(Prop(Carpet(4, 2.6f)), Prop(Ribs(4, 2.6f)), Prop(Line(4, false), new Transform3D(Basis.Identity, new Vector3(0, 0, -2.95f)))));
    }
}
