using System;
using Godot;
using UnitSport.Avatar;
using V2 = Godot.Vector2;
using V3 = Godot.Vector3;

namespace UnitSport.Airports.Ramp;

/// <summary>
/// The apron bus as one walks into it (#3010): a shell with windows and three double doors a side, a low floor, poles and rails, the driver behind a wall.
/// Authored as the other ramp vehicles: +Z ahead, +X its left, the origin under the rear axle's middle.
/// </summary>
public static partial class RampModels
{
    /// <summary>The middles of its doors along it, half a door's width, the floor, the ceiling, a door's head, m.</summary>
    public static readonly float[] BusDoorsAt = [-1.75f, 3.1f, 5.4f];
    public const float BusDoor = 0.72f, BusFloor = 0.36f, BusCeiling = 2.84f, BusHead = 2.58f, BusCab = 8.1f, BusHalf = 1.45f, BusWall = 0.07f;
    /// <summary>The boxes over its wheels: half their length, how far in they reach, their top.</summary>
    private const float ArchHalf = 0.62f, ArchIn = 0.8f, ArchTop = 1.06f;
    private static float BusBack => -RampKit.Of(RampVehicle.Bus).Rear;

    /// <summary>The stretches of its sides between the doors.</summary>
    private static (float From, float To)[] BusSides() =>
    [
        (BusBack, BusDoorsAt[0] - BusDoor), (BusDoorsAt[0] + BusDoor, BusDoorsAt[1] - BusDoor), (BusDoorsAt[1] + BusDoor, BusDoorsAt[2] - BusDoor), (BusDoorsAt[2] + BusDoor, BusCab),
    ];

    private static readonly Color BusInside = new(0.86f, 0.88f, 0.89f), BusPane = new(0.32f, 0.45f, 0.52f, 0.34f), Pole = new(0.95f, 0.72f, 0.1f);

    /// <summary>All of it but its wheels and its doors' leaves; its windows are the mesh's second surface.</summary>
    public static ArrayMesh BusShell() => Once("bus shell", s =>
    {
        var k = RampKit.Of(RampVehicle.Bus);
        float r = -k.Rear, f = k.Front, h = BusHalf, w = BusWall, mid = h - w / 2;
        Block(s, -h + 0.01f, h - 0.01f, 0.24f, BusFloor, r + 0.01f, BusCab, Deck);
        Block(s, -h, h, BusCeiling, 2.95f, r, BusCab, White);
        Arches(s, RampVehicle.Bus, h, 0.56f);
        foreach (int sg in stackalloc[] { -1, 1 })
        {
            foreach (var (a, b) in BusSides())
            {
                s.Box(new V3(sg * mid, 0.79f, (a + b) / 2), new V3(w, 1.0f, b - a), White);
                s.Box(new V3(sg * (h + 0.011f), 1.08f, (a + b) / 2), new V3(0.022f, 0.2f, b - a), Blue);   // (clear of the wheels' arches, and under the open leaves)
                // posts at both ends and so many between that no window is wider than a man's reach
                int n = Math.Max(1, (int)MathF.Round((b - a) / 1.7f));
                for (int i = 0; i <= n; i++) s.Box(new V3(sg * mid, (1.29f + BusHead) / 2, Mathf.Clamp(Mathf.Lerp(a, b, i / (float)n), a + 0.035f, b - 0.035f)), new V3(w * 0.9f, BusHead - 1.29f, 0.07f), Dark);
                s.Pane([new(sg * mid, 1.29f, a), new(sg * mid, 1.29f, b), new(sg * mid, BusHead, b), new(sg * mid, BusHead, a)], BusPane);
            }
            s.Box(new V3(sg * mid, (BusHead + BusCeiling) / 2, (r + BusCab) / 2), new V3(w, BusCeiling - BusHead, BusCab - r), White);
            foreach (float z in new[] { 0, 7.0f }) s.Box(new V3(sg * (ArchIn + h - w) / 2, (BusFloor + ArchTop) / 2, z), new V3(h - w - ArchIn, ArchTop - BusFloor, 2 * ArchHalf), BusInside);
            // a rail under the ceiling with its straps, and poles from the floor to it by every door
            s.Tube(new V3(sg * 0.62f, 2.12f, r + 0.25f), new V3(sg * 0.62f, 2.12f, BusCab - 0.1f), 0.017f, Pole, 6);
            for (float z = r + 0.55f; z < BusCab - 0.2f; z += 0.62f)
            {
                if (Array.Exists(BusPoles, p => MathF.Abs(p - z) < 0.09f)) continue;   // (a pole is held there)
                s.Box(new V3(sg * 0.62f, 2.02f, z), new V3(0.012f, 0.19f, 0.03f), Dark);
                s.Box(new V3(sg * 0.62f, 1.91f, z), new V3(0.02f, 0.03f, 0.12f), Dark);
            }
            foreach (float z in BusPoles) s.Tube(new V3(sg * 0.62f, BusFloor - 0.01f, z), new V3(sg * 0.62f, BusCeiling + 0.01f, z), 0.019f, Pole, 6);
            s.Box(new V3(sg * 0.95f, BusCeiling - 0.012f, (r + BusCab) / 2), new V3(0.16f, 0.03f, BusCab - r - 0.6f), Lamp);
        }
        // the back wall, its window over it
        Block(s, -h + w, h - w, 0.29f, 1.3f, r, r + w, White);
        Block(s, -h + w, h - w, 2.5f, BusCeiling, r, r + w, White);
        s.Pane([new(-h + w, 1.29f, r + w / 2), new(h - w, 1.29f, r + w / 2), new(h - w, 2.51f, r + w / 2), new(-h + w, 2.51f, r + w / 2)], BusPane);
        // the driver's cab, closed: nobody is seen in there
        Slab(s, [new(BusCab, 0.32f), new(f - 0.1f, 0.32f), new(f, 0.6f), new(f, 1.3f), new(f - 0.22f, 2.84f), new(f - 0.4f, 2.95f), new(BusCab, 2.95f)], h, White);
        Slab(s, [new(BusCab + 0.3f, 1.3f), new(f - 0.16f, 1.3f), new(f - 0.32f, 2.6f), new(BusCab + 0.3f, 2.6f)], h + Proud, Glass);
        Sides(s, h + 0.011f, 0.022f, 0.98f, 1.18f, BusCab, f - 0.1f, Blue);
        s.Box(new V3(0, 1.95f, BusCab - 0.01f), new V3(2.1f, 1.1f, 0.03f), Dark);
        s.Box(new V3(0, 0.75f, BusCab - 0.01f), new V3(2.7f, 0.06f, 0.03f), Blue);
        BusEnds(s, r, f, h);
    });

    private static readonly float[] BusPoles = [-2.6f, -0.9f, 1.1f, 2.3f, 4.25f, 6.2f, 7.6f];

    /// <summary>What both bodies have: screen, bumpers, cooling, lamps, mirrors, beacon.</summary>
    private static void BusEnds(MeshScratch s, float r, float f, float h)
    {
        var up = new V2(-0.22f, 1.54f).Normalized();
        s.Box(new V3(0, 2.07f, f - 0.11f), new V3(h * 1.84f, 1.3f, 2 * Proud), Glass, new Basis(V3.Right, new V3(0, up.Y, up.X), new V3(0, -up.X, up.Y)).Orthonormalized());
        s.Box(new V3(0, 2.8f, f - 0.19f), new V3(1.5f, 0.17f, 0.07f), Dark);
        Block(s, -h - 0.02f, h + 0.02f, 0.3f, 0.52f, f - 0.35f, f + 0.02f, Dark);
        Block(s, -h - 0.02f, h + 0.02f, 0.3f, 0.52f, r - 0.02f, r - 0.001f, Dark);
        // the cooling on the roof, 3.1 m over the ground
        Block(s, -0.9f, 0.9f, 2.94f, 3.08f, 1.0f, 3.6f, Alu);
        for (int i = 0; i < 5; i++) s.Box(new V3(0, 3.085f, 1.35f + i * 0.45f), new V3(1.5f, 0.04f, 0.2f), Dark);
        foreach (int sg in stackalloc[] { -1, 1 })
        {
            s.Box(new V3(sg * (h - 0.3f), 0.82f, f + 0.005f), new V3(0.36f, 0.18f, 0.05f), Lamp);
            s.Box(new V3(sg * (h - 0.2f), 0.85f, r - 0.005f), new V3(0.2f, 0.4f, 0.05f), Red);
            s.Tube(new V3(sg * (h - 0.1f), 2.7f, f - 0.24f), new V3(sg * (h + 0.05f), 2.6f, f + 0.18f), 0.02f, Dark, 5);
            s.Box(new V3(sg * (h + 0.04f), 2.36f, f + 0.18f), new V3(0.2f, 0.44f, 0.06f), Dark);
        }
        Beacon(s, 0, 2.95f, -0.6f);
    }

    /// <summary>The leaves of one side that go the same way, shut, where they hang.</summary>
    /// <param name="side">1 its left (+X), −1 its right.</param>
    /// <param name="ahead">1 those that slide ahead, −1 those that slide back.</param>
    public static ArrayMesh BusLeaves(int side, int ahead) => Once(FormattableString.Invariant($"bus leaves {side} {ahead}"), s =>
    {
        const float half = BusDoor / 2 - 0.006f, low = BusFloor + 0.02f, top = BusHead - 0.01f, bar = 0.05f;
        float x = side * (BusHalf - BusWall / 2);
        foreach (float door in BusDoorsAt)
        {
            float z = door + ahead * BusDoor / 2;
            foreach (int e in stackalloc[] { -1, 1 }) s.Box(new V3(x, (low + top) / 2, z + e * (half - bar / 2)), new V3(0.045f, top - low, bar), Dark);
            foreach (float y in stackalloc[] { low + bar, 1.15f, top - bar / 2 }) s.Box(new V3(x, y, z), new V3(0.043f, y < 1 ? 2 * bar : bar, 2 * half - bar), Dark);
            // a grip by the edge where the two meet
            // (an open leaf hangs 5 cm off the wall: so near that the grip is not in it)
            s.Tube(new V3(x - side * 0.033f, 1.0f, z - ahead * (half - 0.09f)), new V3(x - side * 0.033f, 1.5f, z - ahead * (half - 0.09f)), 0.013f, Pole, 5);
            s.Pane([new(x, low, z - half), new(x, low, z + half), new(x, top, z + half), new(x, top, z - half)], BusPane);
        }
    });

    /// <summary>What is solid of it to who walks at it and in it. Door 0: all of its right side, 1: all of its left.</summary>
    public static VehicleDeck BusDeck()
    {
        var d = new DeckBuilder(0);
        float r = BusBack, f = RampKit.Of(RampVehicle.Bus).Front, h = BusHalf, w = 0.1f, mid = h - w / 2;
        void Solid(float x0, float x1, float y0, float y1, float z0, float z1, DeckPart part = DeckPart.Solid, int door = -1) =>
            d.Box(new V3((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2), new V3(MathF.Abs(x1 - x0), y1 - y0, z1 - z0), part, door);
        Solid(-h, h, 0.12f, BusFloor, r, BusCab);
        Solid(-h, h, BusCeiling, 3.05f, r, BusCab);
        Solid(-h, h, 0.12f, 2.95f, r, r + w);
        Solid(-h, h, 0.12f, 2.95f, BusCab, f);
        foreach (int sg in new[] { -1, 1 })
        {
            int door = sg < 0 ? 0 : 1;
            foreach (var (a, b) in BusSides()) Solid(sg * mid - w / 2, sg * mid + w / 2, 0.12f, BusCeiling, a, b);
            foreach (float z in new[] { 0, 7.0f }) Solid(sg * ArchIn, sg * h, BusFloor, ArchTop, z - ArchHalf, z + ArchHalf);
            foreach (float z in BusDoorsAt)
            {
                Solid(sg * mid - w / 2, sg * mid + w / 2, BusHead, BusCeiling, z - BusDoor, z + BusDoor);
                Solid(sg * mid - w / 2, sg * mid + w / 2, BusFloor, BusHead, z - BusDoor, z + BusDoor, DeckPart.DoorShut, door);
                // it kneels: one step in, a slope to who walks
                d.RampAcross(-z, sg * (h + 0.95f), -0.04f, sg * (h - 0.05f), BusFloor, 2 * BusDoor, DeckPart.DoorStep, door);
            }
            foreach (float z in BusPoles) d.Hold(sg * 0.62f, -z);
        }
        return d.Build(0, new Aabb(new V3(-h, BusFloor - 0.1f, r), new V3(2 * h, BusCeiling - BusFloor + 0.1f, BusCab - r)));
    }

    /// <summary>Where people stand in it, authored: the aisle and the ways to the doors stay free.</summary>
    public static readonly V3[] BusSpots = Spots();
    private static V3[] Spots()
    {
        var all = new System.Collections.Generic.List<V3>();
        for (float z = BusBack + 0.5f; z < BusCab - 0.3f; z += 0.56f)
        {
            if (Array.Exists(BusDoorsAt, d => MathF.Abs(z - d) < BusDoor + 0.05f)) continue;
            bool arch = MathF.Abs(z) < ArchHalf + 0.25f || MathF.Abs(z - 7) < ArchHalf + 0.25f;
            foreach (float x in stackalloc[] { -1.08f, -0.55f, 0.55f, 1.08f })
                if (!arch || MathF.Abs(x) < 0.6f) all.Add(new V3(x + 0.07f * MathF.Sin(z * 9 + x * 5), BusFloor, z + 0.08f * MathF.Sin(x * 31 + z * 4)));
        }
        // they come in at any door: not from one end to the other
        var order = new V3[all.Count];
        int step = 7;
        while (all.Count % step == 0) step += 2;
        for (int i = 0; i < order.Length; i++) order[i] = all[i * step % all.Count];
        return order;
    }
}
