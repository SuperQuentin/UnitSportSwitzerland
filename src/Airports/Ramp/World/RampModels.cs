using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using V2 = Godot.Vector2;
using V3 = Godot.Vector3;

namespace UnitSport.Airports.Ramp;

/// <summary>A wheel of a vehicle: ahead of the rear axle, out to either side, its size, and whether it steers.</summary>
public readonly record struct RampWheel(float Z, float Out, float Radius, float Width, bool Steers = false);

/// <summary>
/// The ramp's vehicles (#2818), to <see cref="RampKit"/>'s sizes, a part a mesh and each mesh once: what moves is a node of its own
/// (<see cref="RampRig"/>). Authored facing +Z, +X the left side, from the rear axle's middle on the ground.
/// </summary>
public static partial class RampModels
{
    internal static readonly Color Yellow = new(0.96f, 0.76f, 0.14f), White = new(0.93f, 0.94f, 0.95f), Dark = new(0.17f, 0.18f, 0.2f), Rubber = new(0.08f, 0.08f, 0.09f),
        Glass = new(0.16f, 0.22f, 0.28f), Steel = new(0.7f, 0.72f, 0.74f), Deck = new(0.4f, 0.42f, 0.44f), Blue = new(0.12f, 0.33f, 0.62f), Green = new(0.16f, 0.48f, 0.36f),
        Orange = new(1f, 0.5f, 0.06f), Red = new(0.8f, 0.14f, 0.12f), Lamp = new(1f, 0.97f, 0.85f), Teal = new(0.1f, 0.5f, 0.55f), Violet = new(0.42f, 0.3f, 0.55f), Alu = new(0.8f, 0.82f, 0.84f);
    /// <summary>What lies on something stands out of it so far, m: nearer than 8 mm two faces fight.</summary>
    private const float Proud = 0.014f;

    // ---- shapes ---------------------------------------------------------------------------------------

    /// <summary>A convex outline seen from the side, (z, y), drawn out to both sides.</summary>
    private static void Slab(MeshScratch s, ReadOnlySpan<V2> side, float half, Color colour, float x = 0)
    {
        var middle = V2.Zero;
        foreach (var p in side) middle += p / side.Length;
        Span<V3> face = stackalloc V3[side.Length];
        foreach (int sg in stackalloc[] { -1, 1 })
        {
            for (int i = 0; i < side.Length; i++) face[i] = new V3(x + sg * half, side[i].Y, side[i].X);
            s.Face(face, new V3(sg, 0, 0), colour);
        }
        Span<V3> edge = stackalloc V3[4];
        for (int i = 0; i < side.Length; i++)
        {
            var (a, b) = (side[i], side[(i + 1) % side.Length]);
            var out_ = (a + b) / 2 - middle;
            var n = new V2(b.Y - a.Y, a.X - b.X);
            if (n.Dot(out_) < 0) n = -n;
            (edge[0], edge[1], edge[2], edge[3]) = (new V3(x - half, a.Y, a.X), new V3(x + half, a.Y, a.X), new V3(x + half, b.Y, b.X), new V3(x - half, b.Y, b.X));
            s.Face(edge, new V3(0, n.Y, n.X), colour);
        }
    }

    /// <summary>A convex outline seen from behind, (x, y), drawn out along the vehicle.</summary>
    private static void Along(MeshScratch s, ReadOnlySpan<V2> end, float z0, float z1, Color colour)
    {
        var middle = V2.Zero;
        foreach (var p in end) middle += p / end.Length;
        Span<V3> face = stackalloc V3[end.Length];
        foreach (int sg in stackalloc[] { -1, 1 })
        {
            for (int i = 0; i < end.Length; i++) face[i] = new V3(end[i].X, end[i].Y, sg < 0 ? z0 : z1);
            s.Face(face, new V3(0, 0, sg), colour);
        }
        Span<V3> edge = stackalloc V3[4];
        for (int i = 0; i < end.Length; i++)
        {
            var (a, b) = (end[i], end[(i + 1) % end.Length]);
            var n = new V2(b.Y - a.Y, a.X - b.X);
            if (n.Dot((a + b) / 2 - middle) < 0) n = -n;
            (edge[0], edge[1], edge[2], edge[3]) = (new V3(a.X, a.Y, z0), new V3(a.X, a.Y, z1), new V3(b.X, b.Y, z1), new V3(b.X, b.Y, z0));
            s.Face(edge, new V3(n.X, n.Y, 0), colour);
        }
    }

    private static void Block(MeshScratch s, float x0, float x1, float y0, float y1, float z0, float z1, Color c) =>
        s.Box(new V3((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2), new V3(MathF.Abs(x1 - x0), y1 - y0, z1 - z0), c);

    private static void Sides(MeshScratch s, float x, float thick, float y0, float y1, float z0, float z1, Color c)
    {
        foreach (int sg in stackalloc[] { -1, 1 }) s.Box(new V3(sg * x, (y0 + y1) / 2, (z0 + z1) / 2), new V3(thick, y1 - y0, z1 - z0), c);
    }

    private static void Rail(MeshScratch s, V3 a, V3 b, float high, int posts, Color c)
    {
        var up = V3.Up * high;
        s.Tube(a + up, b + up, 0.024f, c, 6);
        s.Tube(a + up * 0.5f, b + up * 0.5f, 0.016f, c, 5);
        for (int i = 0; i <= posts; i++) { var p = a.Lerp(b, i / (float)posts); s.Tube(p, p + up, 0.02f, c, 5); }
    }

    private static void Beacon(MeshScratch s, float x, float y, float z)
    {
        s.Tube(new V3(x, y - 0.02f, z), new V3(x, y + 0.05f, z), 0.08f, Dark, 8);
        s.Tube(new V3(x, y + 0.05f, z), new V3(x, y + 0.17f, z), 0.065f, 0.05f, Orange, 8);
    }

    /// <summary>A driver's cab over its front axle: a leaning screen, side windows, doors, bumper, lamps, mirrors, beacon.</summary>
    private static void Cab(MeshScratch s, float back, float front, float half, float low, float high, Color colour, Color band)
    {
        float belt = low + (high - low) * 0.5f, lean = 0.24f, face = front - 0.08f;
        Slab(s, [new(back, low), new(face, low), new(face, belt), new(face - lean, high), new(back, high)], half, colour);
        // the screen, proud of the leaning front
        var up = new V2(-lean, high - belt).Normalized();
        var n = new V3(0, -up.X, up.Y);
        var mid = new V3(0, (belt + high) / 2 + 0.01f, face - lean / 2);
        s.Box(mid, new V3(half * 1.8f, new V2(lean, high - belt).Length() - 0.16f, 2 * Proud), Glass, new Basis(V3.Right, new V3(0, up.Y, up.X), n).Orthonormalized());
        Slab(s, [new(back + 0.28f, belt + 0.05f), new(face - 0.14f, belt + 0.05f), new(face - lean - 0.06f, high - 0.12f), new(back + 0.28f, high - 0.12f)], half + Proud, Glass);
        Sides(s, half + 0.003f, 0.026f, low + 0.12f, belt - 0.12f, back + 0.2f, face - 0.02f, band);
        Block(s, -half - 0.032f, half + 0.032f, low - 0.28f, low + 0.1f, face - 0.3f, front, Dark);
        foreach (int sg in stackalloc[] { -1, 1 })
        {
            s.Box(new V3(sg * (half - 0.24f), low + 0.24f, face + 0.01f), new V3(0.3f, 0.14f, 0.05f), Lamp);
            s.Tube(new V3(sg * half, belt + 0.12f, face - 0.12f), new V3(sg * (half + 0.17f), belt + 0.2f, face - 0.02f), 0.014f, Dark, 5);
            s.Box(new V3(sg * (half + 0.18f), belt + 0.3f, face - 0.02f), new V3(0.16f, 0.32f, 0.05f), Dark);
            s.Box(new V3(sg * (half + 0.03f), belt - 0.05f, back + 0.36f), new V3(0.04f, 0.03f, 0.14f), Dark);
        }
        s.Box(new V3(0, low + 0.3f, face + 0.004f), new V3(half * 0.9f, 0.16f, 0.036f), Dark);
        Beacon(s, half * 0.5f, high, back + 0.3f);
    }

    /// <summary>A lorry's frame with its lamps, tank and mudguards.</summary>
    private static void Frame(MeshScratch s, float rear, float front, float half, float top, IEnumerable<RampWheel> wheels)
    {
        Sides(s, 0.4f, 0.12f, top - 0.24f, top, rear + 0.05f, front, Dark);
        Block(s, -half + 0.05f, half - 0.05f, top - 0.34f, top - 0.16f, rear, rear + 0.1f, Dark);
        foreach (int sg in stackalloc[] { -1, 1 }) s.Box(new V3(sg * (half - 0.25f), top - 0.24f, rear - 0.01f), new V3(0.26f, 0.1f, 0.05f), Red);
        s.Tube(new V3(half - 0.35f, top - 0.32f, rear + 3.1f), new V3(half - 0.35f, top - 0.32f, rear + 4.0f), 0.22f, Steel, 10);
        foreach (var w in wheels) s.Tube(new V3(-w.Out, w.Radius, w.Z), new V3(w.Out, w.Radius, w.Z), 0.07f, Dark, 6);
    }

    // ---- wheels ---------------------------------------------------------------------------------------

    public static RampWheel[] Wheels(RampVehicle v) => ServiceWheels(v) ?? v switch
    {
        RampVehicle.Tug => [new(0, 0.98f, 0.52f, 0.36f), new(3.9f, 0.98f, 0.52f, 0.36f, true)],
        RampVehicle.Gpu => [new(0, 0.86f, 0.38f, 0.28f), new(3.2f, 0.86f, 0.38f, 0.24f, true)],
        RampVehicle.BeltLoader => [new(0, 0.86f, 0.33f, 0.22f), new(3.3f, 0.86f, 0.33f, 0.22f, true)],
        RampVehicle.ContainerLoader => [new(0, 1.6f, 0.38f, 0.32f), new(4.6f, 1.6f, 0.38f, 0.32f, true)],
        RampVehicle.BagTrain or RampVehicle.ContainerTrain => [new(0, 0.63f, 0.36f, 0.24f), new(1.62f, 0.63f, 0.3f, 0.2f, true)],
        RampVehicle.Catering => [new(0, 1.0f, 0.44f, 0.42f), new(4.7f, 1.11f, 0.44f, 0.28f, true)],
        RampVehicle.Dispenser => [new(0, 1.0f, 0.4f, 0.4f), new(4.4f, 1.09f, 0.4f, 0.28f, true)],
        RampVehicle.Refueller => [new(-0.65f, 0.98f, 0.48f, 0.44f), new(0.55f, 0.98f, 0.48f, 0.44f), new(5.4f, 1.09f, 0.48f, 0.28f, true)],
        RampVehicle.CrewVan => [new(0, 0.865f, 0.34f, 0.22f), new(3.3f, 0.865f, 0.34f, 0.22f, true)],
        _ => [new(0, 0.86f, 0.4f, 0.36f), new(4.0f, 0.95f, 0.4f, 0.26f, true)],
    };

    /// <summary>For the checks: the meshes built so far.</summary>
    public static int Built { get; private set; }

    private static readonly Dictionary<(float Radius, float Width, float Apart), ArrayMesh> WheelsMade = new();

    /// <summary>A wheel on its hub, turning about X; or both of an axle that does not steer, each so far out from its middle.</summary>
    public static ArrayMesh Wheel(float radius, float width, float apart = 0)
    {
        lock (Made) { if (WheelsMade.TryGetValue((radius, width, apart), out var had)) return had; }
        var s = new MeshScratch();
        float w = width / 2;
        foreach (float x in Middles(apart))
        {
            var o = new V3(x, 0, 0);
            Tyre(s, o, radius, w, 10);
            s.Tube(o + new V3(-w - 0.035f, 0, 0), o + new V3(w + 0.035f, 0, 0), radius * 0.22f, Dark, 6);
            // so that one sees it turn
            for (int i = 0; i < 5; i++) { var at = new V2(MathF.Cos(i * MathF.Tau / 5), MathF.Sin(i * MathF.Tau / 5)) * radius * 0.41f; s.Tube(o + new V3(-w - 0.03f, at.X, at.Y), o + new V3(w + 0.03f, at.X, at.Y), radius * 0.07f, Dark, 5); }
        }
        Built++;
        var m = s.Build();
        lock (Made) return WheelsMade[(radius, width, apart)] = m;
    }

    private static float[] Middles(float apart) => apart > 0 ? [-apart, apart] : [0];
    private static void Tyre(MeshScratch s, V3 o, float radius, float w, int rim)
    {
        s.Tube(o + new V3(-w, 0, 0), o + new V3(w, 0, 0), radius, Rubber, 14);
        s.Tube(o + new V3(-w - 0.015f, 0, 0), o + new V3(w + 0.015f, 0, 0), radius * 0.6f, White, rim);
    }

    private static readonly Dictionary<ArrayMesh, ArrayMesh> PlainWheels = new();

    /// <summary>A wheel as it is seen from afar; every other mesh as it is.</summary>
    public static Mesh Plain(Mesh mesh)
    {
        (float, float, float)? its = null;
        lock (Made)
        {
            foreach (var (size, wheel) in WheelsMade) if (wheel == mesh) { its = size; break; }
            if (its != null && PlainWheels.TryGetValue((ArrayMesh)mesh, out var made)) return made;
        }
        if (its is var (radius, width, apart))
        {
            var s = new MeshScratch();
            foreach (float x in Middles(apart)) Tyre(s, new V3(x, 0, 0), radius, width / 2, 6);
            Built++;
            var plain = s.Build();
            lock (Made) return PlainWheels[(ArrayMesh)mesh] = plain;
        }
        return mesh;
    }

    // ---- seats ----------------------------------------------------------------------------------------

    /// <summary>
    /// How somebody sits at a wheel, from the ground under the middle of his seat: the hip over the cushion, the wheel where his arms reach it
    /// (its hub 0.4 m before the shoulders), the feet on the floor. The wheel is built from the same numbers.
    /// </summary>
    private static DriverSeat Seat(float cushion, float floor)
    {
        const float recline = 0.1f;
        var hip = new V3(0, cushion + 0.09f, -0.09f);
        var shoulders = hip + new V3(0, MathF.Cos(recline), -MathF.Sin(recline)) * HumanMeshBuilder.DriverTorso;
        var wheel = shoulders + new V3(0, -0.2f, 0.4f);
        float ball = floor + 0.06f, down = hip.Y - ball - 0.07f, ahead = hip.Z + MathF.Sqrt(0.78f * 0.78f - down * down) + 0.09f;
        return new DriverSeat(hip, recline, wheel, new V3(0, 0.9f, -0.436f), 0.17f, new V3(-0.1f, ball, ahead), new V3(-0.02f, ball, ahead), new V3(0.12f, ball, ahead - 0.03f)) { MaxGrip = 0.6f };
    }
    /// <summary>A tractor's driver (and, without the wheel, his mate), and the belt loader's.</summary>
    public static readonly DriverSeat TractorSeat = Seat(0.91f, 0.5f), BeltSeat = Seat(1.15f, 0.84f);

    /// <summary>The wheel of a seat at a place, its column down to the floor.</summary>
    private static void SteeringWheel(MeshScratch s, DriverSeat seat, V3 at, float floor)
    {
        var (hub, axis) = (at + seat.WheelCentre, seat.WheelAxis);
        s.Tube(hub - axis * ((hub.Y - floor) / axis.Y), hub - axis * 0.012f, 0.022f, Dark, 6);
        // the rim, in twelve pieces, and its spokes
        var up = (V3.Up - axis * axis.Dot(V3.Up)).Normalized();
        var side = axis.Cross(up);
        V3 Rim(int i) => hub + (up * MathF.Cos(i * MathF.Tau / 12) + side * MathF.Sin(i * MathF.Tau / 12)) * seat.WheelRadius;
        for (int i = 0; i < 12; i++) s.Tube(Rim(i), Rim(i + 1), 0.013f, Dark, 6);
        for (int i = 0; i < 3; i++) s.Tube(hub, Rim(i * 4), 0.012f, Dark, 5);
    }

    // ---- bodies ---------------------------------------------------------------------------------------

    private static readonly Dictionary<string, ArrayMesh> Made = new();
    private static ArrayMesh Once(string name, Action<MeshScratch> draw)
    {
        lock (Made) { if (Made.TryGetValue(name, out var had)) return had; }
        var s = new MeshScratch();
        draw(s);
        Built++;
        var m = s.Build();
        lock (Made) return Made[name] = m;
    }

    private static readonly object Warming = new();
    private static bool _warm;

    /// <summary>Everything a ramp needs is made, off the main thread, so that nothing is when it is first seen: about a second's work.</summary>
    public static void Warm()
    {
        lock (Warming)
        {
            if (_warm) return;
            foreach (var v in Enum.GetValues<RampVehicle>()) RampFleet.Mesh(v);
            for (int i = 0; i < 3; i++) Bag(i);
            BusShell();
            foreach (int side in new[] { -1, 1 }) foreach (int ahead in new[] { -1, 1 }) BusLeaves(side, ahead);
            Wand(); Muffs(); Trolley(); Towbar(); TowHead(); Cone();
            foreach (var t in Fleet.AircraftTypes.All) { Chocks(t.WheelRadius * 0.7f, 0.55f); Chocks(t.WheelRadius, 0.9f); }
            _warm = true;
        }
    }

    /// <summary>All of a vehicle that does not move on it.</summary>
    public static ArrayMesh Body(RampVehicle v) => Once($"body {(v == RampVehicle.ContainerTrain ? RampVehicle.BagTrain : v)}", s =>
    {
        var k = RampKit.Of(v);
        switch (v)
        {
            case RampVehicle.Tug: Tug(s, k); break;
            case RampVehicle.Gpu: Gpu(s, k); break;
            case RampVehicle.BeltLoader: BeltLoader(s, k); break;
            case RampVehicle.ContainerLoader: ContainerLoader(s, k); break;
            case RampVehicle.BagTrain or RampVehicle.ContainerTrain: Tractor(s, k); break;
            case RampVehicle.Catering: Catering(s, k); break;
            case RampVehicle.Dispenser: Dispenser(s, k); break;
            case RampVehicle.Refueller: Refueller(s, k); break;
            case RampVehicle.Water: Service(s, k, Blue, false); break;
            case RampVehicle.Lavatory: Service(s, k, Violet, true); break;
            default: if (!ServiceBody(s, v, k)) Van(s, k); break;
        }
    });

    private static void Tug(MeshScratch s, RampSize k)
    {
        float h = k.Width / 2, r = -k.Rear, f = k.Front;
        // a heavy low block with a glazed cab over its front left corner
        Slab(s, [new(r + 0.1f, 0.34f), new(f - 0.25f, 0.34f), new(f, 0.62f), new(f, 0.95f), new(f - 0.3f, 1.12f), new(r + 0.2f, 1.12f), new(r, 0.95f), new(r, 0.5f)], h - 0.34f, Yellow);
        foreach (int sg in stackalloc[] { -1, 1 })
        {
            // the skirts leave the wheels free
            foreach (var (z0, z1) in new[] { (r, -0.6f), (0.6f, 3.3f), (4.5f, f) })
                s.Box(new V3(sg * (h - 0.17f), 0.73f, (z0 + z1) / 2), new V3(0.34f, 0.72f, z1 - z0), Yellow);
            s.Box(new V3(sg * (h - 0.17f), 1.115f, (r + f) / 2), new V3(0.34f, 0.05f, f - r), Dark);
            s.Box(new V3(sg * (h - 0.4f), 0.72f, f + 0.012f), new V3(0.3f, 0.14f, 0.05f), Lamp);
            s.Box(new V3(sg * (h - 0.4f), 0.72f, r - 0.012f), new V3(0.3f, 0.12f, 0.05f), Red);
            for (int i = 0; i < 5; i++) s.Box(new V3(sg * (h + 0.006f), 0.73f, 1.05f + i * 0.45f), new V3(0.03f, 0.3f, 0.2f), i % 2 == 0 ? Dark : White);
        }
        Slab(s, [new(3.2f, 1.13f), new(5.5f, 1.13f), new(5.3f, 1.66f), new(3.35f, 1.66f)], 0.52f, White, 0.56f);
        Slab(s, [new(3.42f, 1.24f), new(5.36f, 1.24f), new(5.22f, 1.58f), new(3.5f, 1.58f)], 0.52f + Proud, Glass, 0.56f);
        s.Box(new V3(0.56f, 1.41f, 5.4f + 0.016f), new V3(0.86f, 0.36f, 0.03f), Glass, new Basis(V3.Right, 0.36f));
        s.Box(new V3(0.56f, 1.41f, 3.275f - 0.016f), new V3(0.86f, 0.36f, 0.03f), Glass, new Basis(V3.Right, -0.27f));
        s.Box(new V3(0.56f, 1.69f, 4.33f), new V3(1.14f, 0.07f, 2.05f), Yellow);
        Beacon(s, 0.56f, 1.72f, 3.7f);
        // engine covers and the couplings at both ends
        s.Box(new V3(-0.45f, 1.16f, 1.2f), new V3(0.9f, 0.1f, 1.7f), Dark);
        for (int i = 0; i < 6; i++) s.Box(new V3(-0.45f, 1.225f, 0.55f + i * 0.26f), new V3(0.78f, 0.05f, 0.09f), Deck);
        s.Tube(new V3(-0.95f, 1.1f, 2.3f), new V3(-0.95f, 1.62f, 2.3f), 0.05f, Steel, 8);
        foreach (float z in new[] { r - 0.09f, f + 0.09f }) { s.Box(new V3(0, 0.55f, z), new V3(0.34f, 0.1f, 0.2f), Dark); s.Box(new V3(0, 0.4f, z), new V3(0.34f, 0.08f, 0.2f), Dark); }
    }

    private static void Gpu(MeshScratch s, RampSize k)
    {
        float h = k.Width / 2, r = -k.Rear, f = k.Front;
        Frame(s, r, f - 0.4f, h, 0.72f, Wheels(RampVehicle.Gpu));
        Cab(s, 2.35f, f, h - 0.04f, 0.62f, 2.2f, White, Yellow);
        // the set under its hood: louvres, a panel, the exhaust
        Block(s, -h + 0.06f, h - 0.06f, 0.78f, 2.1f, r + 0.05f, 2.2f, Yellow);
        Block(s, -h + 0.12f, h - 0.12f, 2.09f, 2.18f, r + 0.15f, 2.1f, Dark);
        foreach (int sg in stackalloc[] { -1, 1 })
            for (int i = 0; i < 7; i++) s.Box(new V3(sg * (h - 0.05f), 1.05f + i * 0.12f, 1.4f), new V3(0.05f, 0.06f, 1.1f), Dark);
        s.Box(new V3(0, 1.5f, r + 0.045f), new V3(1.1f, 0.6f, 0.05f), Dark);
        for (int i = 0; i < 4; i++) s.Box(new V3(-0.36f + i * 0.24f, 1.6f, r + 0.02f), new V3(0.12f, 0.12f, 0.04f), i == 0 ? Red : Steel);
        s.Tube(new V3(-0.6f, 2.15f, 0.2f), new V3(-0.6f, 2.4f, 0.2f), 0.06f, Steel, 8);
        Sides(s, h - 0.05f, 0.05f, 0.95f, 1.6f, r + 0.4f, 0.4f, White);
    }

    /// <summary>The belt's hinge at the loader's foot, and its length ahead of it.</summary>
    public static readonly V3 BeltFoot = new(0, 0.72f, -2.1f);
    public const float BeltLength = 7.8f;

    private static void BeltLoader(MeshScratch s, RampSize k)
    {
        float h = k.Width / 2;
        // two low sides with the belt's bed between them, the driver on the left ahead
        Sides(s, h - 0.24f, 0.46f, 0.7f, 0.84f, -1.7f, 4.5f, Yellow);
        Sides(s, 0.5f, 0.1f, 0.34f, 0.62f, -1.9f, 4.4f, Dark);
        Sides(s, h - 0.24f, 0.46f, 0.4f, 0.7f, 0.5f, 2.8f, Yellow);
        Block(s, -h + 0.02f, h - 0.02f, 0.34f, 0.66f, 4.2f, 4.5f, Dark);
        Block(s, -h + 0.02f, h - 0.02f, 0.34f, 0.6f, -1.95f, -1.75f, Dark);
        foreach (int sg in stackalloc[] { -1, 1 })
        {
            s.Box(new V3(sg * (h - 0.2f), 0.5f, 4.51f), new V3(0.22f, 0.12f, 0.05f), Lamp);
            s.Box(new V3(sg * (h - 0.2f), 0.5f, -1.96f), new V3(0.22f, 0.1f, 0.05f), Red);
            s.Tube(new V3(sg * 0.42f, 0.55f, 1.9f), new V3(sg * 0.42f, 0.6f, 2.5f), 0.045f, Steel, 6);
        }
        // seat, wheel and lever
        s.Box(new V3(h - 0.24f, 0.99f, 1.6f), new V3(0.42f, 0.32f, 0.44f), Dark);
        s.Box(new V3(h - 0.24f, 1.34f, 1.36f), new V3(0.4f, 0.42f, 0.08f), Dark);
        s.Box(new V3(h - 0.24f, 0.98f, 2.55f), new V3(0.44f, 0.3f, 0.2f), Yellow);
        SteeringWheel(s, BeltSeat, new V3(h - 0.24f, 0, 1.6f), 0.84f);
        Beacon(s, -h + 0.2f, 0.86f, -1.5f);
    }

    /// <summary>The belt from its hinge: the bed, the belt over rollers, a rail on one side.</summary>
    public static ArrayMesh Belt() => Once("belt", s =>
    {
        Block(s, -0.38f, 0.38f, -0.16f, -0.02f, -0.3f, BeltLength - 0.3f, Yellow);
        Block(s, -0.3f, 0.3f, -0.03f, 0.036f, -0.31f, BeltLength - 0.31f, Rubber);
        Sides(s, 0.369f, 0.05f, -0.04f, 0.08f, -0.315f, BeltLength - 0.285f, Steel);
        s.Tube(new V3(-0.27f, -0.075f, -0.32f), new V3(0.27f, -0.075f, -0.32f), 0.072f, Dark, 10);
        s.Tube(new V3(-0.27f, -0.075f, BeltLength - 0.32f), new V3(0.27f, -0.075f, BeltLength - 0.32f), 0.072f, Dark, 10);
        s.Box(new V3(0, -0.07f, BeltLength - 0.16f), new V3(0.76f, 0.14f, 0.1f), Rubber);
        Rail(s, new V3(-0.42f, -0.05f, 2.2f), new V3(-0.42f, -0.05f, BeltLength - 1.3f), 0.75f, 4, Steel);
    });

    // the container loader: how far its deck and its bridge are ahead, and how low the deck comes (a dolly's height)
    public const float DeckLow = 0.52f, DeckBack = -2.0f, DeckFront = 2.7f, BridgeBack = 2.95f, BridgeFront = 6.35f, DeckHalf = 1.36f;

    private static void ContainerLoader(MeshScratch s, RampSize k)
    {
        float h = k.Width / 2;
        Sides(s, h - 0.14f, 0.28f, 0.42f, 0.78f, -1.9f, 6.0f, Yellow);
        Sides(s, h - 0.14f, 0.24f, 0.8f, 0.9f, 0.7f, 3.9f, Dark);
        Block(s, -h + 0.28f, h - 0.28f, 0.2f, 0.4f, 5.6f, 5.95f, Dark);
        Block(s, -h + 0.28f, h - 0.28f, 0.16f, 0.36f, 2.72f, 2.92f, Dark);
        foreach (int sg in stackalloc[] { -1, 1 })
        {
            // the bridge's posts
            s.Box(new V3(sg * (h - 0.14f), 1.55f, 5.4f), new V3(0.2f, 1.6f, 0.24f), Yellow);
            s.Box(new V3(sg * (h - 0.14f), 0.6f, 6.01f), new V3(0.22f, 0.14f, 0.05f), Lamp);
            s.Box(new V3(sg * (h - 0.14f), 0.6f, -1.91f), new V3(0.22f, 0.12f, 0.05f), Red);
            for (int i = 0; i < 6; i++) s.Box(new V3(sg * (h + 0.006f), 0.6f, -1.6f + i * 0.4f), new V3(0.03f, 0.2f, 0.2f), i % 2 == 0 ? Dark : White);
        }
        Beacon(s, -h + 0.14f, 2.37f, 5.4f);
    }

    /// <summary>The loader's deck from its own surface down: rollers in a frame.</summary>
    public static ArrayMesh LoaderDeck() => Once("deck", s =>
    {
        Sides(s, DeckHalf - 0.08f, 0.16f, -0.24f, 0.05f, DeckBack, DeckFront, Yellow);
        Block(s, -DeckHalf + 0.16f, DeckHalf - 0.16f, -0.2f, -0.08f, DeckBack + 0.02f, DeckFront - 0.02f, Dark);
        for (float z = DeckBack + 0.16f; z < DeckFront; z += 0.3f) s.Tube(new V3(-DeckHalf + 0.16f, -0.055f, z), new V3(DeckHalf - 0.16f, -0.055f, z), 0.055f, Steel, 8);
    });

    /// <summary>The bridge that stays at the hold's sill, with the man's stand beside it.</summary>
    public static ArrayMesh LoaderBridge() => Once("bridge", s =>
    {
        Sides(s, DeckHalf - 0.08f, 0.16f, -0.24f, 0.05f, BridgeBack, BridgeFront, Yellow);
        Block(s, -DeckHalf + 0.16f, DeckHalf - 0.16f, -0.2f, -0.08f, BridgeBack + 0.02f, BridgeFront - 0.02f, Dark);
        for (float z = BridgeBack + 0.16f; z < BridgeFront; z += 0.3f) s.Tube(new V3(-DeckHalf + 0.16f, -0.055f, z), new V3(DeckHalf - 0.16f, -0.055f, z), 0.055f, Steel, 8);
        Block(s, DeckHalf + 0.02f, DeckHalf + 0.44f, -0.12f, -0.04f, 3.1f, 4.9f, Deck);
        Rail(s, new V3(DeckHalf + 0.42f, -0.05f, 3.1f), new V3(DeckHalf + 0.42f, -0.05f, 4.9f), 1.05f, 3, Steel);
        s.Box(new V3(DeckHalf + 0.23f, 0.85f, 4.75f), new V3(0.34f, 0.24f, 0.2f), Dark);
        s.Tube(new V3(DeckHalf + 0.23f, -0.05f, 4.78f), new V3(DeckHalf + 0.23f, 0.75f, 4.78f), 0.04f, Steel, 6);
        Rail(s, new V3(-DeckHalf - 0.02f, -0.05f, 3.1f), new V3(-DeckHalf - 0.02f, -0.05f, 5.9f), 1.05f, 3, Steel);
    });

    /// <summary>Crossed arms a metre high from nought, stretched by their node to what they lift.</summary>
    public static ArrayMesh Scissor(float out_, float length) => Once(FormattableString.Invariant($"scissor {out_} {length}"), s =>
    {
        foreach (int sg in stackalloc[] { -1, 1 })
            for (int way = -1; way <= 1; way += 2)
            {
                float x = sg * (out_ - (way > 0 ? 0 : 0.11f)), z = way * length / 2;
                Slab(s, [new(-z - 0.09f, 0), new(-z + 0.09f, 0), new(z + 0.09f, 1), new(z - 0.09f, 1)], 0.04f, Steel, x);
            }
        s.Tube(new V3(-out_, 0.5f, 0), new V3(out_, 0.5f, 0), 0.04f, Dark, 6);
    });

    private static void Tractor(MeshScratch s, RampSize k, bool seats = true)
    {
        float h = k.Width / 2, r = -k.Rear, f = k.Front, deck = seats ? 0.84f : 0.8f;   // (a game's seats stand on it themselves)
        Slab(s, [new(1.25f, 0.3f), new(f, 0.36f), new(f, 0.86f), new(f - 0.12f, 1.0f), new(1.25f, 1.06f)], h - 0.02f, White);
        Block(s, -h + 0.02f, h - 0.02f, 0.3f, 0.5f, 0.53f, 1.24f, Dark);
        Slab(s, [new(r, 0.45f), new(0.52f, 0.45f), new(0.52f, deck), new(r + 0.05f, deck)], h - 0.3f, White);
        Sides(s, h - 0.15f, 0.3f, 0.78f, 0.86f, r, 0.55f, Dark);
        s.Box(new V3(0, 0.68f, f + 0.006f), new V3(h * 1.1f, 0.22f, 0.04f), Dark);
        foreach (int sg in stackalloc[] { -1, 1 })
        {
            s.Box(new V3(sg * (h - 0.17f), 0.72f, f + 0.014f), new V3(0.18f, 0.14f, 0.05f), Lamp);
            s.Box(new V3(sg * (h - 0.16f), 0.68f, r - 0.012f), new V3(0.14f, 0.1f, 0.05f), Red);
            s.Tube(new V3(sg * (h - 0.06f), 0.86f, 0.0f), new V3(sg * (h - 0.06f), 1.87f, 0.06f), 0.028f, Dark, 6);
            s.Tube(new V3(sg * (h - 0.06f), 1.02f, 1.3f), new V3(sg * (h - 0.06f), 1.87f, 1.12f), 0.028f, Dark, 6);
        }
        s.Box(new V3(0, 1.9f, 0.6f), new V3(k.Width - 0.02f, 0.07f, 1.35f), White);
        // two seats, the wheel, the hitch
        if (seats) foreach (int sg in stackalloc[] { -1, 1 })
        {
            s.Box(new V3(sg * 0.36f, 0.86f, 0.34f), new V3(0.44f, 0.1f, 0.44f), Dark);
            s.Box(new V3(sg * 0.36f, 1.12f, 0.09f), new V3(0.42f, 0.46f, 0.08f), Dark);
        }
        if (seats) s.Box(new V3(0, 1.09f, 1.3f), new V3(h * 1.8f, 0.09f, 0.14f), Dark);
        if (seats) SteeringWheel(s, TractorSeat, new V3(0.36f, 0, 0.34f), 0.5f);
        s.Box(new V3(0, 0.5f, r - 0.06f), new V3(0.18f, 0.08f, 0.14f), Dark);
        Beacon(s, -0.4f, 1.93f, 0.2f);
    }

    /// <summary>Where a cart's deck is over the ground.</summary>
    public const float CartDeck = 0.48f;
    public static readonly RampWheel[] CartWheels = [new(0.78f, 0.5f, 0.2f, 0.12f), new(-0.78f, 0.5f, 0.2f, 0.12f)];

    /// <summary>A bag cart under its roof (or a container's dolly), about its own middle; the bar ahead.</summary>
    public static ArrayMesh Cart(bool container) => Once(container ? "dolly" : "cart", s =>
    {
        var k = RampKit.Of(container ? RampVehicle.ContainerTrain : RampVehicle.BagTrain);
        float l = k.CartLength / 2, h = k.CartWidth / 2, bar = k.Pitch - k.CartLength;
        Sides(s, 0.32f, 0.08f, 0.31f, 0.41f, -l + 0.07f, l - 0.07f, Dark);
        foreach (var w in CartWheels) s.Tube(new V3(-w.Out, w.Radius, w.Z), new V3(w.Out, w.Radius, w.Z), 0.035f, Dark, 6);
        s.Tube(new V3(0, 0.35f, l - 0.1f), new V3(0, 0.46f, l + bar - 0.06f), 0.035f, Yellow, 6);
        if (container)
        {
            Sides(s, h - 0.05f, 0.1f, 0.38f, 0.52f, -l, l, Yellow);
            foreach (float z in new[] { -l + 0.05f, l - 0.05f }) Block(s, -h + 0.1f, h - 0.1f, 0.38f, 0.46f, z - 0.05f, z + 0.05f, Yellow);
            for (float z = -l + 0.22f; z < l - 0.1f; z += 0.27f) s.Tube(new V3(-h + 0.1f, 0.44f, z), new V3(h - 0.1f, 0.44f, z), 0.04f, Steel, 8);
            return;
        }
        Block(s, -h, h, 0.4f, CartDeck, -l, l, Deck);
        foreach (float z in new[] { -l + 0.03f, l - 0.03f })
        {
            Block(s, -h + 0.02f, h - 0.02f, CartDeck - 0.02f, 1.0f, z - 0.02f, z + 0.02f, Steel);
            foreach (int sg in stackalloc[] { -1, 1 }) s.Tube(new V3(sg * (h - 0.04f), CartDeck, z), new V3(sg * (h - 0.04f), 1.76f, z), 0.028f, Steel, 6);
        }
        Slab(s, [new(-l - 0.03f, 1.76f), new(l + 0.03f, 1.76f), new(l - 0.05f, 1.86f), new(-l + 0.05f, 1.86f)], h, Blue);
        // the curtain, tied back on the far side
        s.Box(new V3(-h + 0.03f, 1.38f, 0), new V3(0.03f, 0.74f, 2 * l - 0.12f), Blue);
    });

    /// <summary>What lies on a cart: a pile of bags; an LD3 (2.01 m along the cart at its shoulder, 1.53 m across, 1.63 m high, one lower edge cut off).</summary>
    public static ArrayMesh Load(bool container) => Once(container ? "ld3" : "bags", s =>
    {
        if (container)
        {
            Slab(s, [new(-0.78f, 0), new(0.4f, 0), new(1.0f, 0.6f), new(1.0f, 1.63f), new(-0.78f, 1.63f)], 0.765f, Alu);
            // its curtain and its ribs
            foreach (int sg in stackalloc[] { -1, 1 })
            {
                s.Box(new V3(sg * 0.768f, 0.86f, -0.1f), new V3(0.03f, 1.3f, 1.1f), sg > 0 ? Blue : Steel);
                s.Box(new V3(sg * 0.774f, 1.35f, -0.1f), new V3(0.045f, 0.2f, 0.6f), White);
            }
            foreach (float z in new[] { -0.79f, 1.01f }) for (int i = -1; i <= 1; i++) s.Box(new V3(i * 0.5f, 1.1f, z), new V3(0.05f, 0.9f, 0.03f), Steel);
            return;
        }
        Color[] colours = [new(0.14f, 0.16f, 0.2f), new(0.5f, 0.12f, 0.14f), new(0.13f, 0.28f, 0.46f), new(0.32f, 0.34f, 0.36f), new(0.12f, 0.36f, 0.3f), new(0.6f, 0.42f, 0.16f)];
        int n = 0;
        for (int layer = 0; layer < 3; layer++)
            for (int i = 0; i < 5 - layer; i++)
                for (int side = -1; side <= 1; side += 2)
                {
                    float high = 0.24f + n * 7 % 3 * 0.02f, wide = 0.42f - n % 2 * 0.03f;
                    s.Box(new V3(side * 0.31f, 0.14f + layer * 0.29f, -0.98f + layer * 0.24f + i * 0.47f), new V3(0.54f - n % 3 * 0.02f, high, wide), colours[(n * 5 + layer) % colours.Length], new Basis(V3.Up, (n * 13 % 7 - 3) * 0.025f));
                    n++;
                }
    });

    /// <summary>A bag as it rides up the belt, on its side.</summary>
    public static ArrayMesh Bag(int look) => Once($"bag {look}", s =>
    {
        Color c = look switch { 0 => new(0.5f, 0.12f, 0.14f), 1 => new(0.13f, 0.28f, 0.46f), _ => new(0.16f, 0.18f, 0.22f) };
        s.Box(new V3(0, 0.13f, 0), new V3(0.46f, 0.26f, 0.68f), c);
        s.Box(new V3(0, 0.13f, 0.35f), new V3(0.2f, 0.04f, 0.05f), Dark);
        foreach (int sg in stackalloc[] { -1, 1 }) s.Box(new V3(sg * 0.14f, 0.13f, 0), new V3(0.03f, 0.285f, 0.7f), Dark);
    });

    // the high-lift lorry: its box behind the cab, whose floor rises to the galley's door
    public const float BoxBack = -2.36f, BoxFront = 4.1f, BoxLow = 1.2f, BoxHigh = 2.45f, PlateLow = 2.47f;

    private static void Catering(MeshScratch s, RampSize k)
    {
        float h = k.Width / 2;
        Frame(s, -k.Rear, k.Front - 0.5f, h, 0.95f, Wheels(RampVehicle.Catering));
        Cab(s, 4.35f, k.Front, h - 0.05f, 0.72f, 2.25f, White, Green);
        foreach (int sg in stackalloc[] { -1, 1 })
            foreach (float z in new[] { 1.1f, 3.5f }) s.Box(new V3(sg * (h - 0.16f), 0.55f, z), new V3(0.2f, 0.62f, 0.26f), Yellow);
    }

    /// <summary>The box from its floor up; its front door is where the plate comes out.</summary>
    public static ArrayMesh CateringBox() => Once("galley box", s =>
    {
        float h = 2.55f / 2;
        Block(s, -h, h, -0.1f, BoxHigh, BoxBack, BoxFront, White);
        Sides(s, h + 0.003f, 0.03f, 0.35f, 0.75f, BoxBack + 0.05f, BoxFront - 0.05f, Green);
        Block(s, -h + 0.05f, h - 0.05f, -0.24f, -0.09f, BoxBack + 0.1f, BoxFront - 0.1f, Dark);
        // the shutters at both ends
        for (int i = 0; i < 8; i++)
        {
            s.Box(new V3(0, 0.2f + i * 0.25f, BoxFront + 0.004f), new V3(1.5f, 0.21f, 0.04f), i % 2 == 0 ? Alu : Steel);
            s.Box(new V3(0, 0.2f + i * 0.25f, BoxBack - 0.004f), new V3(1.9f, 0.21f, 0.04f), i % 2 == 0 ? Alu : Steel);
        }
        Block(s, -0.95f, 0.95f, BoxHigh - 0.16f, BoxHigh - 0.06f, BoxFront, BoxFront + 0.12f, Dark);
    });

    /// <summary>The plate over the cab with its rails, from the box's front at the floor's height.</summary>
    public static ArrayMesh CateringPlate() => Once("galley plate", s =>
    {
        const float to = 2.62f;
        Block(s, -0.95f, 0.95f, -0.1f, 0f, 0.03f, to, Steel);
        Block(s, -0.85f, 0.85f, -0.02f, 0.014f, 0.05f, to - 0.05f, Deck);
        s.Box(new V3(0, -0.04f, to + 0.06f), new V3(1.7f, 0.1f, 0.12f), Rubber);
        // the shutter behind it is up as long as the plate is out
        Block(s, -0.62f, 0.62f, 0.03f, 2.02f, 0.03f, 0.05f, Rubber);
        Rail(s, new V3(0.92f, 0, 0.1f), new V3(0.92f, 0, to - 0.06f), 1.05f, 3, Yellow);
        Rail(s, new V3(-0.92f, 0, 0.1f), new V3(-0.92f, 0, to - 0.06f), 1.05f, 3, Yellow);
    });

    private static void Dispenser(MeshScratch s, RampSize k)
    {
        float h = k.Width / 2, r = -k.Rear;
        Frame(s, r, k.Front - 0.5f, h, 0.85f, Wheels(RampVehicle.Dispenser));
        Cab(s, 4.0f, k.Front, h - 0.05f, 0.66f, 2.05f, White, Green);
        Block(s, -h + 0.04f, h - 0.04f, 0.86f, 0.98f, r + 0.05f, 3.85f, Deck);
        // the filter, the meter, two reels, the platform folded at the tail
        s.Tube(new V3(-0.55f, 0.98f, 3.0f), new V3(-0.55f, 2.1f, 3.0f), 0.42f, White, 12);
        s.Tube(new V3(-0.55f, 2.1f, 3.0f), new V3(-0.55f, 2.2f, 3.0f), 0.3f, Steel, 10);
        Block(s, 0.1f, h - 0.1f, 0.98f, 1.75f, 2.4f, 3.6f, White);
        s.Box(new V3(h - 0.09f, 1.42f, 3.0f), new V3(0.05f, 0.4f, 0.8f), Dark);
        foreach (float z in new[] { 0.5f, 1.65f })
        {
            s.Tube(new V3(-0.75f, 1.52f, z), new V3(0.75f, 1.52f, z), 0.42f, Rubber, 14);
            foreach (float x in new[] { -0.8f, 0.8f }) s.Tube(new V3(x - 0.03f, 1.52f, z), new V3(x + 0.03f, 1.52f, z), 0.52f, Red, 14);
        }
        Block(s, -0.95f, 0.95f, 1.0f, 1.12f, r + 0.1f, -0.3f, Steel);
        Rail(s, new V3(0.92f, 1.1f, r + 0.15f), new V3(0.92f, 1.1f, -0.35f), 1.0f, 2, Yellow);
        Rail(s, new V3(-0.92f, 1.1f, r + 0.15f), new V3(-0.92f, 1.1f, -0.35f), 1.0f, 2, Yellow);
        s.Tube(new V3(-0.55f, 1.2f, 2.6f), new V3(-0.3f, 1.2f, 2.1f), 0.07f, Steel, 8);
    }

    private static void Refueller(MeshScratch s, RampSize k)
    {
        float h = k.Width / 2, r = -k.Rear;
        Frame(s, r, k.Front - 0.5f, h, 1.05f, Wheels(RampVehicle.Refueller));
        Cab(s, 4.75f, k.Front, h - 0.05f, 0.82f, 2.6f, White, Green);
        // an oval tank with its bands, the ladder, the pump behind the cab
        Span<V2> oval = stackalloc V2[14], ring = stackalloc V2[14];
        for (int i = 0; i < 14; i++)
        {
            var (c, a) = (MathF.Cos(i * MathF.Tau / 14), MathF.Sin(i * MathF.Tau / 14));
            oval[i] = new V2(c * (h - 0.04f), 2.08f + a * 0.94f);
            ring[i] = new V2(c * (h - 0.005f), 2.08f + a * 0.975f);
        }
        Along(s, oval, r + 0.15f, 3.7f, White);
        foreach (float z in new[] { -1.6f, 0.2f, 2.0f, 3.4f }) Along(s, ring, z, z + 0.14f, Green);
        Block(s, -0.35f, 0.35f, 2.96f, 3.1f, r + 0.6f, 3.2f, Deck);
        Block(s, -h + 0.1f, h - 0.1f, 1.06f, 2.0f, 3.8f, 4.62f, Alu);
        for (int i = 0; i < 5; i++) s.Box(new V3(0, 1.22f + i * 0.17f, 3.72f + 0.92f), new V3(h * 1.6f, 0.1f, 0.05f), Dark);
        foreach (int sg in stackalloc[] { -1, 1 }) s.Tube(new V3(0.4f + sg * 0.2f, 0.9f, r + 0.02f), new V3(0.4f + sg * 0.2f, 3.0f, r + 0.02f), 0.022f, Steel, 5);
        for (int i = 0; i < 7; i++) s.Tube(new V3(0.2f, 1.05f + i * 0.3f, r + 0.02f), new V3(0.6f, 1.05f + i * 0.3f, r + 0.02f), 0.018f, Steel, 5);
        s.Box(new V3(-0.4f, 1.6f, r + 0.13f), new V3(0.5f, 0.36f, 0.06f), Orange);
    }

    private static void Service(MeshScratch s, RampSize k, Color band, bool waste)
    {
        float h = k.Width / 2, r = -k.Rear;
        Frame(s, r, k.Front - 0.5f, h, 0.82f, Wheels(RampVehicle.Water));
        Cab(s, 3.3f, k.Front, h - 0.05f, 0.66f, 2.32f, White, band);
        // a square tank with round edges; the man's step at the tail
        Along(s, [new(-h + 0.3f, 0.86f), new(h - 0.3f, 0.86f), new(h - 0.06f, 1.1f), new(h - 0.06f, 2.0f), new(h - 0.3f, 2.24f), new(-h + 0.3f, 2.24f), new(-h + 0.06f, 2.0f), new(-h + 0.06f, 1.1f)], -0.5f, 3.1f, White);
        Sides(s, h - 0.056f, 0.036f, 1.35f, 1.65f, -0.4f, 3.0f, band);
        Block(s, -h + 0.03f, h - 0.03f, 0.615f, 0.7f, r - 0.012f, -0.55f, Deck);
        Rail(s, new V3(h - 0.1f, 0.7f, r + 0.06f), new V3(h - 0.1f, 0.7f, -0.6f), 1.05f, 2, Yellow);
        Rail(s, new V3(-h + 0.1f, 0.7f, r + 0.06f), new V3(-h + 0.1f, 0.7f, -0.6f), 1.05f, 2, Yellow);
        s.Box(new V3(-0.3f, 1.2f, -0.6f), new V3(0.7f, 0.6f, 0.22f), Dark);
        for (int i = 0; i < 3; i++) s.Tube(new V3(-0.5f + i * 0.2f, 1.36f, -0.72f), new V3(-0.5f + i * 0.2f, 1.36f, -0.7f), 0.06f, i == 0 ? Red : Steel, 8);
        s.Tube(new V3(0.45f, 0.9f, -0.62f), new V3(0.45f, 1.7f, -0.62f), waste ? 0.09f : 0.045f, waste ? Dark : Blue, 8);
        s.Tube(new V3(0, 2.23f, 1.3f), new V3(0, 2.34f, 1.3f), 0.25f, Steel, 10);
    }

    private static void Van(MeshScratch s, RampSize k)
    {
        float h = k.Width / 2, r = -k.Rear, f = k.Front, w = h - 0.05f;
        Slab(s, [new(r, 0.42f), new(f - 0.05f, 0.42f), new(f, 0.7f), new(f - 0.12f, 1.12f), new(r, 1.12f)], w, White);
        Slab(s, [new(r, 1.12f), new(f - 0.12f, 1.12f), new(f - 0.72f, 1.32f), new(f - 1.45f, 2.3f), new(r + 0.08f, 2.36f)], w, White);
        var up = new V2(-0.73f, 0.98f).Normalized();
        s.Box(new V3(0, 1.81f, f - 1.085f), new V3(w * 1.76f, 1.0f, 2 * Proud), Glass, new Basis(V3.Right, new V3(0, up.Y, up.X), new V3(0, -up.X, up.Y)).Orthonormalized());
        Slab(s, [new(f - 2.0f, 1.4f), new(f - 0.9f, 1.4f), new(f - 1.5f, 2.12f), new(f - 2.0f, 2.12f)], w + Proud, Glass);
        Slab(s, [new(0.7f, 1.4f), new(f - 2.12f, 1.4f), new(f - 2.12f, 2.12f), new(0.7f, 2.12f)], w + Proud, Glass);
        Sides(s, w + 0.004f, 0.036f, 0.86f, 1.04f, r + 0.1f, f - 0.4f, Teal);
        s.Box(new V3(0, 1.75f, r + 0.02f), new V3(w * 1.6f, 0.62f, 0.1f), Glass);
        s.Box(new V3(0, 0.98f, r - 0.004f), new V3(0.03f, 0.9f, 0.04f), Dark);
        Block(s, -w - 0.01f, w + 0.01f, 0.36f, 0.58f, f - 0.2f, f + 0.03f, Dark);
        Block(s, -w - 0.01f, w + 0.01f, 0.36f, 0.56f, r - 0.03f, r + 0.15f, Dark);
        foreach (int sg in stackalloc[] { -1, 1 })
        {
            s.Box(new V3(sg * (w - 0.22f), 0.86f, f - 0.03f), new V3(0.32f, 0.16f, 0.1f), Lamp);
            s.Box(new V3(sg * (w - 0.07f), 1.3f, r - 0.006f), new V3(0.12f, 0.5f, 0.05f), Red);
            s.Box(new V3(sg * (w + 0.13f), 1.5f, f - 0.95f), new V3(0.18f, 0.22f, 0.08f), Dark);
            // the arches
            foreach (var wheel in Wheels(RampVehicle.CrewVan)) s.Tube(new V3(sg * (w - 0.24f), wheel.Radius + 0.02f, wheel.Z), new V3(sg * (w + 0.011f), wheel.Radius + 0.02f, wheel.Z), 0.43f, Dark, 14);
        }
        Beacon(s, 0, 2.33f, 1.4f);
    }

    // ---- what somebody has in his hands or on his head ---------------------------------------------------

    /// <summary>A marshaller's wand: the origin where <see cref="HandGrip.Wand"/>'s fingers are, +Y to its lit end.</summary>
    public static ArrayMesh Wand() => Once("wand", s =>
    {
        s.Tube(new V3(0, -0.075f, 0), new V3(0, 0.1f, 0), HandGrip.Wand.HandleRadius, Dark, 12);
        s.Tube(new V3(0, 0.095f, 0), new V3(0, 0.12f, 0), 0.027f, Dark, 12);
        s.Tube(new V3(0, 0.12f, 0), new V3(0, 0.4f, 0), 0.023f, 0.019f, Orange, 12);
        s.Tube(new V3(0, 0.4f, 0), new V3(0, 0.415f, 0), 0.019f, 0.008f, Orange, 12);
    });

    /// <summary>Ear defenders, from the head's base up: two cups and the band over it.</summary>
    public static ArrayMesh Muffs() => Once("muffs", s =>
    {
        foreach (int sg in stackalloc[] { -1, 1 })
        {
            s.Tube(new V3(sg * 0.07f, 0.105f, 0.0f), new V3(sg * 0.118f, 0.105f, 0.0f), 0.042f, Dark, 12);
            s.Tube(new V3(sg * 0.112f, 0.105f, 0.0f), new V3(sg * 0.128f, 0.105f, 0.0f), 0.03f, Yellow, 10);
        }
        const int n = 10;
        V3 On(int i) { float a = i * MathF.PI / n; return new V3(MathF.Cos(a) * 0.12f, 0.125f + MathF.Sin(a) * 0.105f, 0); }
        for (int i = 0; i < n; i++) s.Tube(On(i), On(i + 1), 0.009f, Dark, 5);
    });

    /// <summary>
    /// A galley trolley (an airline's full size one: 0.3 x 0.81 m, 1.03 high) with the two uprights of <see cref="LuggageModel"/>'s cart,
    /// where <see cref="HumanMeshBuilder.PoseLuggage"/> closes the hands.
    /// </summary>
    public static ArrayMesh Trolley() => Once("trolley", s =>
    {
        const float x = HumanMeshBuilder.CartHandX;
        s.Box(new V3(0, 0.56f, 0.56f), new V3(0.3f, 0.9f, 0.8f), Alu);
        s.Box(new V3(0, 1.02f, 0.56f), new V3(0.33f, 0.04f, 0.83f), Dark);
        s.Box(new V3(0, 0.62f, 0.152f), new V3(0.24f, 0.66f, 0.03f), Blue);
        foreach (int sg in stackalloc[] { -1, 1 })
        {
            s.Tube(new V3(sg * x, 0.97f, 0), new V3(sg * x, 1.24f, 0), HandGrip.Cart.HandleRadius, Steel, 12);
            s.Tube(new V3(sg * x, 0.98f, 0), new V3(sg * 0.13f, 0.98f, 0.2f), HandGrip.Cart.HandleRadius, Steel, 8);
            foreach (float z in new[] { 0.24f, 0.88f }) s.Tube(new V3(sg * 0.11f - 0.014f, 0.055f, z), new V3(sg * 0.11f + 0.014f, 0.055f, z), 0.055f, Rubber, 10);
        }
        s.Tube(new V3(-x - 0.02f, 1.24f, 0), new V3(x + 0.02f, 1.24f, 0), 0.016f, Dark, 8);
    });

    // ---- what is put down ------------------------------------------------------------------------------

    /// <summary>The bar between the tug and the nose wheel, a metre long, stretched by its node; the tug's end at nought.</summary>
    public static ArrayMesh Towbar() => Once("towbar", s => s.Tube(new V3(0, 0.48f, 0), new V3(0, 0.4f, 1), 0.07f, Yellow, 8));

    /// <summary>The bar's head round the nose wheel, with its two small wheels.</summary>
    public static ArrayMesh TowHead() => Once("tow head", s =>
    {
        s.Box(new V3(0, 0.4f, -0.35f), new V3(0.62f, 0.1f, 0.12f), Red);
        foreach (int sg in stackalloc[] { -1, 1 })
        {
            s.Box(new V3(sg * 0.27f, 0.4f, -0.16f), new V3(0.08f, 0.1f, 0.4f), Red);
            s.Tube(new V3(sg * 0.24f - 0.04f, 0.16f, -1.1f), new V3(sg * 0.24f + 0.04f, 0.16f, -1.1f), 0.16f, Rubber, 10);
        }
        s.Tube(new V3(-0.24f, 0.16f, -1.1f), new V3(0.24f, 0.16f, -1.1f), 0.025f, Dark, 5);
        s.Tube(new V3(0, 0.16f, -1.1f), new V3(0, 0.44f, -1.1f), 0.03f, Dark, 5);
    });

    /// <summary>A pair of wedges with their rope, before and behind a wheel of a radius.</summary>
    public static ArrayMesh Chocks(float radius, float width) => Once(FormattableString.Invariant($"chocks {radius} {width}"), s =>
    {
        // where a wedge 0.2 m high meets the tyre
        float high = MathF.Min(0.2f, radius * 0.45f), at = MathF.Sqrt(radius * radius - (radius - high) * (radius - high)) + 0.01f;
        foreach (int sg in stackalloc[] { -1, 1 })
            Slab(s, sg > 0 ? [new(at - 0.03f, 0.004f), new(at + 0.24f, 0.004f), new(at + 0.06f, high), new(at, high)] : [new(-at - 0.24f, 0.004f), new(-at + 0.03f, 0.004f), new(-at, high), new(-at - 0.06f, high)], width / 2, Yellow);
        s.Tube(new V3(width / 2 + 0.05f, 0.05f, -at - 0.1f), new V3(width / 2 + 0.05f, 0.05f, at + 0.1f), 0.014f, Orange, 5);
        foreach (int sg in stackalloc[] { -1, 1 }) s.Tube(new V3(width / 2 - 0.02f, 0.05f, sg * (at + 0.1f)), new V3(width / 2 + 0.06f, 0.05f, sg * (at + 0.1f)), 0.014f, Orange, 5);
    });

    /// <summary>The cone at a wing's tip or before an engine, 0.75 m.</summary>
    public static ArrayMesh Cone() => Once("cone", s =>
    {
        s.Box(new V3(0, 0.025f, 0), new V3(0.42f, 0.042f, 0.42f), Dark);
        s.Tube(new V3(0, 0.046f, 0), new V3(0, 0.75f, 0), 0.16f, 0.03f, Orange, 12);
        s.Tube(new V3(0, 0.32f, 0), new V3(0, 0.48f, 0), 0.124f, 0.095f, White, 12);
    });

    /// <summary>A hose or a cable from a place on a vehicle to one on the aircraft, over the ground between: made when the vehicle gets its stop.</summary>
    public static ArrayMesh Hose(V3 from, V3 to, float radius, Color colour)
    {
        var s = new MeshScratch();
        const int n = 14;
        float low = radius + 0.01f;
        V3 At(float t)
        {
            // down from one end, along the ground, up to the other
            var p = from.Lerp(to, t);
            float fall = MathF.Pow(1 - t, 6) * from.Y + MathF.Pow(t, 6) * to.Y;
            return p with { Y = MathF.Max(low, fall) };
        }
        for (int i = 0; i < n; i++) s.Tube(At(i / (float)n), At((i + 1f) / n), radius, colour, 6);
        s.Tube(to - V3.Up * 0.12f, to + V3.Up * 0.03f, radius * 1.7f, Steel, 8);
        Built++;
        return s.Build();
    }
}
