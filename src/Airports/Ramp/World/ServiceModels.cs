using System;
using Godot;
using UnitSport.Avatar;
using V2 = Godot.Vector2;
using V3 = Godot.Vector3;

namespace UnitSport.Airports.Ramp;

/// <summary>The airport's own vehicles (#2818, part 2): bus, fire engine, follow-me and bird control cars, de-icer, plough.</summary>
public static partial class RampModels
{
    private static readonly Color Fire = new(0.8f, 0.1f, 0.08f), Lime = new(0.78f, 0.88f, 0.16f), BlueLamp = new(0.15f, 0.4f, 1f), Water = new(0.84f, 0.93f, 0.98f), Fluid = new(0.96f, 0.62f, 0.3f);

    private static RampWheel[]? ServiceWheels(RampVehicle v) => v switch
    {
        RampVehicle.Bus => [new(0, 1.33f, 0.46f, 0.3f), new(7.0f, 1.33f, 0.46f, 0.3f, true)],
        RampVehicle.FireEngine => [new(-0.8f, 1.22f, 0.66f, 0.46f), new(0.8f, 1.22f, 0.66f, 0.46f), new(5.4f, 1.22f, 0.66f, 0.46f, true)],
        RampVehicle.FollowMe or RampVehicle.BirdCar or RampVehicle.SecurityCar => [new(0, 0.815f, 0.38f, 0.24f), new(3.0f, 0.815f, 0.38f, 0.24f, true)],
        RampVehicle.Deicer => [new(0, 1.0f, 0.46f, 0.42f), new(5.2f, 1.09f, 0.46f, 0.28f, true)],
        RampVehicle.Plough => [new(-0.65f, 1.0f, 0.5f, 0.44f), new(0.65f, 1.0f, 0.5f, 0.44f), new(4.6f, 1.1f, 0.5f, 0.3f, true)],
        _ => null,
    };

    /// <summary>Whether it is one of these, and then its body.</summary>
    private static bool ServiceBody(MeshScratch s, RampVehicle v, RampSize k)
    {
        switch (v)
        {
            case RampVehicle.Bus: Bus(s, k); return true;
            case RampVehicle.FireEngine: Engine(s, k); return true;
            case RampVehicle.FollowMe: Pickup(s, k, Yellow, Dark, true); return true;
            case RampVehicle.BirdCar: Pickup(s, k, White, Green, false); return true;
            case RampVehicle.SecurityCar: Pickup(s, k, White, Blue, false); return true;
            case RampVehicle.Deicer: Deicer(s, k); return true;
            case RampVehicle.Plough: Plough(s, k); return true;
            default: return false;
        }
    }

    /// <summary>The dark round of a wheel in a body's side.</summary>
    private static void Arches(MeshScratch s, RampVehicle v, float half, float radius)
    {
        foreach (var w in Wheels(v))
            foreach (int sg in stackalloc[] { -1, 1 })
                s.Tube(new V3(sg * (half - 0.4f), w.Radius + 0.02f, w.Z), new V3(sg * (half + 0.013f), w.Radius + 0.02f, w.Z), radius, Dark, 16);
    }

    private static void Bus(MeshScratch s, RampSize k)
    {
        // a low floor all along, as broad as a road does not allow, three doors a side, the driver at one end
        float r = -k.Rear, f = k.Front, h = k.Width / 2 - 0.05f;
        Slab(s, [new(r, 0.32f), new(f - 0.1f, 0.32f), new(f, 0.6f), new(f, 1.3f), new(f - 0.22f, 2.84f), new(f - 0.4f, 2.95f), new(r + 0.15f, 2.95f), new(r, 2.8f)], h, White);
        Arches(s, RampVehicle.Bus, h, 0.56f);
        // the band of windows, then the doors over it
        Slab(s, [new(r + 0.35f, 1.3f), new(f - 0.16f, 1.3f), new(f - 0.32f, 2.6f), new(r + 0.35f, 2.6f)], h + Proud, Glass);
        Sides(s, h + 0.004f, 0.036f, 0.98f, 1.18f, r + 0.1f, f - 0.1f, Blue);
        foreach (float z in BusDoorsAt)
        {
            Sides(s, h + 0.002f, 0.064f, 0.36f, 2.68f, z - 0.72f, z + 0.72f, Dark);
            foreach (int leaf in stackalloc[] { -1, 1 }) Sides(s, h + 0.004f, 0.092f, 0.5f, 2.56f, z + leaf * 0.35f - 0.29f, z + leaf * 0.35f + 0.29f, Glass);
        }
        s.Box(new V3(0, 2.0f, r - 0.004f), new V3(h * 1.6f, 1.0f, 0.05f), Glass);
        BusEnds(s, r, f, h);
    }

    /// <summary>Where the water leaves the engine's roof, and the de-icer's basket.</summary>
    public static readonly V3 Monitor = new(0, 3.62f, 7.9f), BoomFoot = new(0, 2.86f, -1.6f);

    private static void Engine(MeshScratch s, RampSize k, bool cab = true)
    {
        float r = -k.Rear, f = k.Front, h = k.Width / 2 - 0.05f;
        Sides(s, 0.45f, 0.14f, 1.02f, 1.36f, r + 0.1f, 6.4f, Dark);
        foreach (var w in Wheels(RampVehicle.FireEngine)) s.Tube(new V3(-w.Out, w.Radius, w.Z), new V3(w.Out, w.Radius, w.Z), 0.1f, Dark, 6);
        // the tank and its pumps, over the wheels, its lockers down between them
        Slab(s, [new(r, 1.44f), new(5.7f, 1.44f), new(5.7f, 3.3f), new(r + 0.35f, 3.3f), new(r, 2.9f)], h, Fire);
        foreach (var (z0, z1) in new[] { (r + 0.02f, -1.62f), (1.62f, 4.55f) }) Sides(s, h - 0.35f, 0.7f, 0.62f, 1.45f, z0, z1, Fire);
        Sides(s, h + 0.004f, 0.036f, 1.52f, 1.74f, r + 0.05f, 5.65f, Lime);
        for (int i = 0; i < 5; i++) Sides(s, h + 0.004f, 0.036f, 1.95f, 3.05f, -2.25f + i * 1.55f, -0.95f + i * 1.55f, Alu);
        Sides(s, h - 0.05f, 0.14f, 0.74f, 1.3f, 1.85f, 4.35f, Alu);
        // the cab, more glass than wall, low over the front wheels
        if (cab) Slab(s, [new(6.22f, 1.44f), new(f - 0.05f, 1.44f), new(f - 0.05f, 1.75f), new(f - 0.5f, 3.35f), new(5.82f, 3.35f), new(5.82f, 1.44f)], h, Fire);
        Slab(s, [new(6.15f, 0.86f), new(f - 0.25f, 0.86f), new(f, 1.05f), new(f, 1.45f), new(6.15f, 1.45f)], h - 0.02f, Dark);
        if (cab) Slab(s, [new(6.0f, 1.86f), new(f - 0.2f, 1.86f), new(f - 0.55f, 3.12f), new(6.0f, 3.12f)], h + Proud, Glass);
        if (cab) Sides(s, h + 0.012f, 0.05f, 1.8f, 3.16f, 7.25f, 7.35f, Fire);
        var up = new V2(-0.45f, 1.6f).Normalized();
        if (cab) s.Box(new V3(0, 2.52f, f - 0.262f), new V3(h * 1.88f, 1.34f, 2 * Proud), Glass, new Basis(V3.Right, new V3(0, up.Y, up.X), new V3(0, -up.X, up.Y)).Orthonormalized());
        s.Box(new V3(0, 1.24f, f + 0.004f), new V3(1.5f, 0.24f, 0.04f), Lime);
        foreach (int sg in stackalloc[] { -1, 1 })
        {
            s.Box(new V3(sg * (h - 0.35f), 1.24f, f + 0.008f), new V3(0.42f, 0.2f, 0.05f), Lamp);
            s.Box(new V3(sg * (h - 0.25f), 1.62f, r - 0.006f), new V3(0.24f, 0.3f, 0.05f), Red);
            if (cab) s.Tube(new V3(sg * (h - 0.25f), 3.3f, f - 0.62f), new V3(sg * (h + 0.05f), 2.8f, f - 0.1f), 0.02f, Dark, 5);
            if (cab) s.Box(new V3(sg * (h + 0.04f), 2.55f, f - 0.08f), new V3(0.18f, 0.46f, 0.07f), Dark);
            // blue lamps at the four corners
            foreach (float z in stackalloc[] { 6.1f, -2.2f })
            {
                float y = z > 0 ? 3.35f : 3.3f;
                s.Tube(new V3(sg * (h - 0.3f), y - 0.03f, z), new V3(sg * (h - 0.3f), y + 0.05f, z), 0.13f, Dark, 10);
                s.Tube(new V3(sg * (h - 0.3f), y + 0.05f, z), new V3(sg * (h - 0.3f), y + 0.25f, z), 0.11f, 0.08f, BlueLamp, 10);
            }
        }
        // the roof's walkway and the monitor's foot
        Block(s, -0.5f, 0.5f, 3.29f, 3.34f, -1.6f, 5.4f, Deck);
        s.Tube(new V3(0, 3.33f, Monitor.Z), new V3(0, Monitor.Y - 0.06f, Monitor.Z), 0.13f, Steel, 10);
        s.Box(new V3(0, 2.2f, r - 0.004f), new V3(1.5f, 1.1f, 0.05f), Alu);
    }

    /// <summary>The monitor on its foot: about where it turns, +Z to its nozzle.</summary>
    public static ArrayMesh Nozzle() => Once("nozzle", s =>
    {
        s.Tube(new V3(-0.18f, 0, 0), new V3(0.18f, 0, 0), 0.09f, Dark, 8);
        s.Tube(new V3(0, 0, -0.25f), new V3(0, 0, 0.62f), 0.075f, 0.055f, Red, 10);
        s.Tube(new V3(0, 0, 0.6f), new V3(0, 0, 0.78f), 0.07f, 0.1f, Dark, 10);
    });

    /// <summary>
    /// A jet as it hangs in the air, from a nozzle at the origin out along +Z: a hard core that opens and breaks into drops. Its length and its height are
    /// one, its node stretches them to what is asked; thin when it is stretched, for its breadth is in metres.
    /// </summary>
    public static ArrayMesh Jet() => Once("water jet", s =>
    {
        const int n = 16;
        static V3 On(float t) => new(0, 4 * t * (1 - t), t);
        // round in the air once stretched: the pieces are flat boxes across the arc
        for (int i = 0; i < n; i++)
        {
            // further out it opens into strands, and they into drops
            float t = i / (float)n, wide = 0.07f + t * t * 0.9f, whole = t < 0.45f ? 1 : 1.25f - t;
            for (int lane = -2; lane <= 2; lane++)
            {
                if (t < 0.25f && lane != 0) continue;
                float from = t + (lane & 1) * 0.3f / n, to = from + whole / n;
                var (a, b) = (On(from), On(MathF.Min(1, to)));
                float half = t < 0.25f ? wide * 0.5f : 0.035f + 0.05f * t, thick = 0.006f + t * 0.006f;
                Slab(s, [new(a.Z, a.Y - thick), new(b.Z, b.Y - thick), new(b.Z, b.Y + thick), new(a.Z, a.Y + thick)], half, Water, lane * wide * 0.5f);
            }
        }
    });

    /// <summary>How far a de-icer's fluid goes from its nozzle, m.</summary>
    public const float SprayLength = 7;

    /// <summary>A de-icer's fluid, from the nozzle at the origin out along +Z, m: a cone of long drops, as thick from the front as from above.</summary>
    public static ArrayMesh Spray() => Once("fluid spray", s =>
    {
        s.Tube(new V3(0, 0, 0), new V3(0, 0, 1.1f), 0.035f, 0.07f, Fluid, 6);
        const int n = 70;
        for (int i = 0; i < n; i++)
        {
            float t = (i + 0.5f) / n, turn = i * 2.4f, z = 0.9f + t * (SprayLength - 0.9f), off = z * 0.13f * MathF.Sqrt((i * 0.618f) % 1);
            var at = new V3(MathF.Cos(turn) * off, MathF.Sin(turn) * off, z);
            // each along its own way from the nozzle
            var way = at.Normalized();
            var side = V3.Up.Cross(way).Normalized();
            float thick = 0.05f + 0.05f * t;
            s.Box(at, new V3(thick, thick, 0.75f - 0.4f * t), Fluid, new Basis(side, way.Cross(side), way) * new Basis(V3.Back, turn));
        }
    });

    private static void Pickup(MeshScratch s, RampSize k, Color colour, Color band, bool leads, bool cab = true)
    {
        float r = -k.Rear, f = k.Front, h = k.Width / 2 - 0.05f;
        var v = leads ? RampVehicle.FollowMe : RampVehicle.BirdCar;
        if (cab) Slab(s, [new(r, 0.44f), new(f - 0.04f, 0.44f), new(f, 0.66f), new(f - 0.08f, 1.0f), new(2.75f, 1.1f), new(r, 1.1f)], h, colour);
        else
        {
            // the bonnet and the bed: between them one sits
            Slab(s, [new(CarCab.Face, 0.44f), new(f - 0.04f, 0.44f), new(f, 0.66f), new(f - 0.08f, 1.0f), new(CarCab.Face, 1.09f)], h, colour);
            Slab(s, [new(r, 0.44f), new(CarCab.Back, 0.44f), new(CarCab.Back, 1.1f), new(r, 1.1f)], h, colour);
        }
        if (cab) Slab(s, [new(0.72f, 1.1f), new(2.85f, 1.1f), new(2.15f, 1.76f), new(0.82f, 1.76f)], h - 0.07f, colour);
        Arches(s, v, h, 0.47f);
        if (cab) Slab(s, [new(0.9f, 1.16f), new(2.62f, 1.16f), new(2.08f, 1.68f), new(0.94f, 1.68f)], h - 0.07f + Proud, Glass);
        if (cab) Sides(s, h - 0.06f, 0.05f, 1.12f, 1.72f, 1.62f, 1.7f, colour);
        var up = new V2(-0.7f, 0.66f).Normalized();
        if (cab) s.Box(new V3(0, 1.43f, 2.5f), new V3(h * 1.7f, 0.82f, 2 * Proud), Glass, new Basis(V3.Right, new V3(0, up.Y, up.X), new V3(0, -up.X, up.Y)).Orthonormalized());
        if (cab) s.Box(new V3(0, 1.44f, 0.755f), new V3(h * 1.6f, 0.44f, 0.05f), Glass);
        // the open bed
        Block(s, -h + 0.1f, h - 0.1f, 1.09f, 1.125f, r + 0.1f, 0.64f, Dark);
        Sides(s, h + 0.004f, 0.036f, 0.76f, 0.94f, r + 0.05f, f - 0.3f, band);
        Block(s, -h - 0.01f, h + 0.01f, 0.4f, 0.6f, f - 0.25f, f + 0.03f, Dark);
        Block(s, -h - 0.01f, h + 0.01f, 0.4f, 0.58f, r - 0.03f, r + 0.15f, Dark);
        s.Box(new V3(0, 0.78f, f - 0.01f), new V3(0.8f, 0.16f, 0.06f), Dark);
        foreach (int sg in stackalloc[] { -1, 1 })
        {
            s.Box(new V3(sg * (h - 0.24f), 0.8f, f - 0.03f), new V3(0.4f, 0.21f, 0.08f), Dark);
            s.Box(new V3(sg * (h - 0.24f), 0.8f, f - 0.012f), new V3(0.34f, 0.15f, 0.08f), Lamp);
            s.Box(new V3(sg * (h - 0.1f), 0.86f, r - 0.006f), new V3(0.16f, 0.3f, 0.05f), Red);
            if (cab) s.Box(new V3(sg * (h + 0.08f), 1.24f, 2.4f), new V3(0.16f, 0.18f, 0.1f), Dark);
        }
        if (!leads && band == Blue)
        {
            // the security car: a blue lamp bar over its cab, and its word along the sides of the bed's cover
            s.Box(new V3(0, 1.8f, 1.9f), new V3(1.2f, 0.12f, 0.24f), Blue);
            s.Box(new V3(0, 1.3f, -0.3f), new V3(1.5f, 0.38f, 1.3f), White);
            s.Box(new V3(0, 1.3f, -0.3f), new V3(1.53f, 0.12f, 1.33f), Blue);
            return;
        }
        if (!leads)
        {
            // the loudspeakers that call a falcon or a gull in need, and the lamp bar
            s.Box(new V3(0, 1.8f, 1.9f), new V3(1.2f, 0.1f, 0.2f), Orange);
            foreach (int sg in stackalloc[] { -1, 1 })
            {
                s.Tube(new V3(sg * 0.42f, 1.93f, 1.1f), new V3(sg * 0.42f, 1.93f, 1.5f), 0.05f, 0.2f, Alu, 12);
                s.Tube(new V3(sg * 0.42f, 1.75f, 1.2f), new V3(sg * 0.42f, 1.92f, 1.2f), 0.03f, Dark, 6);
            }
            s.Box(new V3(0, 1.33f, -0.3f), new V3(1.3f, 0.42f, 1.1f), Green);
            return;
        }
        // the board over its bed, to be read from behind: FOLLOW ME, and the chequers under it
        foreach (int sg in stackalloc[] { -1, 1 }) s.Tube(new V3(sg * 0.7f, 1.1f, -0.2f), new V3(sg * 0.7f, 1.32f, -0.2f), 0.035f, Dark, 6);
        s.Box(new V3(0, 1.72f, -0.2f), new V3(1.76f, 0.8f, 0.16f), Dark);
        Word(s, "FOLLOW", 0.21f, 1.78f, -0.29f);
        Word(s, "ME", 0.21f, 1.42f, -0.29f);
        for (int i = 0; i < 8; i++) for (int j = 0; j < 2; j++) if ((i + j) % 2 == 0) s.Box(new V3(-0.595f + i * 0.17f, 0.7f + j * 0.2f, r - 0.012f), new V3(0.17f, 0.2f, 0.03f), Dark);
        Beacon(s, 0, 2.12f, -0.2f);
    }

    /// <summary>A word of strokes on a face looking back, its middle over the vehicle's.</summary>
    private static void Word(MeshScratch s, string word, float pitch, float low, float z)
    {
        const float w = 0.14f, high = 0.28f, thick = 0.036f;
        for (int n = 0; n < word.Length; n++)
        {
            // from behind the left is +X
            float x0 = ((word.Length - 1) / 2f - n) * (pitch + 0.03f) + w / 2;
            void Stroke(float xa, float ya, float xb, float yb)
            {
                var (a, b) = (new V2(x0 - xa * w, low + ya * high), new V2(x0 - xb * w, low + yb * high));
                var d = b - a;
                s.Box(new V3((a.X + b.X) / 2, (a.Y + b.Y) / 2, z), new V3(d.Length() + thick, thick, 0.03f), Yellow, new Basis(V3.Back, MathF.Atan2(d.Y, d.X)));
            }
            switch (word[n])
            {
                case 'F': Stroke(0, 0, 0, 1); Stroke(0.25f, 1, 1, 1); Stroke(0.25f, 0.5f, 0.8f, 0.5f); break;
                case 'O': Stroke(0, 0, 0, 1); Stroke(1, 0, 1, 1); Stroke(0.3f, 0, 0.7f, 0); Stroke(0.3f, 1, 0.7f, 1); break;
                case 'L': Stroke(0, 0, 0, 1); Stroke(0.25f, 0, 1, 0); break;
                case 'W': Stroke(0, 0, 0, 1); Stroke(1, 0, 1, 1); Stroke(0.5f, 0.05f, 0.5f, 0.6f); Stroke(0.28f, 0, 0.36f, 0); Stroke(0.64f, 0, 0.72f, 0); break;
                case 'M': Stroke(0, 0, 0, 1); Stroke(1, 0, 1, 1); Stroke(0.5f, 0.4f, 0.5f, 0.95f); Stroke(0.28f, 1, 0.36f, 1); Stroke(0.64f, 1, 0.72f, 1); break;
                case 'E': Stroke(0, 0, 0, 1); Stroke(0.25f, 1, 1, 1); Stroke(0.25f, 0.5f, 0.8f, 0.5f); Stroke(0.25f, 0, 1, 0); break;
            }
        }
    }

    /// <summary>The boom from its foot to the basket's hinge, folded over the cab, m.</summary>
    public const float BoomLength = 6.9f;

    private static void Deicer(MeshScratch s, RampSize k)
    {
        float h = k.Width / 2, r = -k.Rear;
        Frame(s, r, k.Front - 0.5f, h, 0.95f, Wheels(RampVehicle.Deicer));
        Cab(s, 4.5f, k.Front, h - 0.05f, 0.72f, 2.4f, White, Orange);
        // the warm tank, the heater behind it, the boom's foot
        Along(s, [new(-h + 0.35f, 1.0f), new(h - 0.35f, 1.0f), new(h - 0.06f, 1.25f), new(h - 0.06f, 2.05f), new(h - 0.35f, 2.35f), new(-h + 0.35f, 2.35f), new(-h + 0.06f, 2.05f), new(-h + 0.06f, 1.25f)], -0.9f, 4.2f, White);
        Sides(s, h - 0.056f, 0.036f, 1.45f, 1.8f, -0.8f, 4.1f, Orange);
        Block(s, -h + 0.05f, h - 0.05f, 0.96f, 2.1f, r + 0.05f, -0.95f, Alu);
        for (int i = 0; i < 6; i++) s.Box(new V3(0, 1.15f + i * 0.14f, r + 0.045f), new V3(1.6f, 0.07f, 0.05f), Dark);
        s.Tube(new V3(0, 2.09f, BoomFoot.Z), new V3(0, 2.5f, BoomFoot.Z), 0.42f, Dark, 12);
        Sides(s, 0.27f, 0.08f, 2.45f, 3.05f, BoomFoot.Z - 0.2f, BoomFoot.Z + 0.2f, Orange);
        s.Tube(new V3(0.8f, 2.09f, -2.1f), new V3(0.8f, 2.55f, -2.1f), 0.08f, Steel, 8);
        // what the boom lies on
        s.Tube(new V3(0, 2.34f, 3.8f), new V3(0, 2.68f, 3.8f), 0.05f, Steel, 6);
    }

    /// <summary>The boom about its foot's hinge, +Z to the basket.</summary>
    public static ArrayMesh Boom() => Once("boom", s =>
    {
        s.Tube(new V3(-0.3f, 0, 0), new V3(0.3f, 0, 0), 0.09f, Dark, 8);
        Slab(s, [new(-0.3f, -0.14f), new(4.4f, -0.14f), new(4.4f, 0.14f), new(-0.3f, 0.14f)], 0.14f, Orange);
        Slab(s, [new(4.3f, -0.1f), new(BoomLength, -0.1f), new(BoomLength, 0.1f), new(4.3f, 0.1f)], 0.1f, White);
    });

    /// <summary>The man's closed cabin at the boom's end, level whatever the boom does; its nozzle ahead.</summary>
    public static ArrayMesh Basket() => Once("basket", s =>
    {
        Block(s, -0.5f, 0.5f, -0.42f, 0.12f, 0.12f, 1.12f, Orange);
        Block(s, -0.46f, 0.46f, 0.11f, 0.9f, 0.16f, 1.08f, Glass);
        Block(s, -0.5f, 0.5f, 0.89f, 0.97f, 0.12f, 1.12f, White);
        s.Tube(new V3(0.3f, -0.1f, 1.1f), new V3(0.3f, -0.1f, 1.6f), 0.05f, Dark, 8);
        s.Tube(new V3(-0.3f, 0, 0), new V3(0.3f, 0, 0), 0.07f, Dark, 8);
    });

    /// <summary>Where the plough hangs, its middle over the ground, and how much it stands askew.</summary>
    public static readonly V3 Blade = new(0, 0, 7.1f), Brush = new(0, 0.46f, 2.55f);
    public const float Askew = 0.44f;

    private static void Plough(MeshScratch s, RampSize k, bool cab = true)
    {
        const float h = 1.27f;
        float r = -k.Rear;
        Frame(s, r, 5.7f, h, 1.05f, Wheels(RampVehicle.Plough));
        if (cab) Cab(s, 3.9f, 6.0f, h - 0.05f, 0.86f, 2.85f, Orange, White);
        // the hopper with its salt, the blower's engine behind the cab
        Along(s, [new(-0.6f, 1.06f), new(0.6f, 1.06f), new(h - 0.03f, 1.8f), new(h - 0.03f, 2.6f), new(-h + 0.03f, 2.6f), new(-h + 0.03f, 1.8f)], r + 0.3f, 2.3f, Orange);
        Block(s, -h + 0.12f, h - 0.12f, 2.59f, 2.66f, r + 0.4f, 2.2f, Dark);
        Block(s, -h + 0.08f, h - 0.08f, 1.06f, 2.4f, 2.55f, 3.75f, Alu);
        for (int i = 0; i < 5; i++) Sides(s, h - 0.078f, 0.04f, 1.3f + i * 0.2f, 1.4f + i * 0.2f, 2.7f, 3.6f, Dark);
        // the spreader at the tail
        s.Tube(new V3(0, 0.55f, r + 0.1f), new V3(0, 0.62f, r + 0.1f), 0.3f, Steel, 12);
        s.Tube(new V3(0, 0.62f, r + 0.1f), new V3(0, 1.2f, r + 0.35f), 0.12f, Dark, 8);
        for (int i = 0; i < 8; i++) s.Box(new V3(-1.05f + i * 0.3f, 1.42f, r + 0.29f), new V3(0.15f, 0.2f, 0.05f), i % 2 == 0 ? Red : White);
        // the arms that carry the blade
        foreach (int sg in stackalloc[] { -1, 1 }) s.Tube(new V3(sg * 0.45f, 0.75f, 5.6f), new V3(sg * 0.45f, 0.6f, 6.75f), 0.08f, Dark, 8);
        // lamps over the cab: the blade hides those in the bumper
        foreach (int sg in stackalloc[] { -1, 1 }) s.Box(new V3(sg * 0.75f, 2.98f, 5.35f), new V3(0.34f, 0.2f, 0.14f), Lamp);
        Block(s, -1.0f, 1.0f, 2.84f, 2.9f, 5.2f, 5.4f, Dark);
    }

    /// <summary>The blade across, its edge on the ground, hollow ahead.</summary>
    public static ArrayMesh PloughBlade() => Once("blade", s =>
    {
        const float half = 3.0f;
        Slab(s, [new(0.16f, 0.03f), new(0.24f, 0.03f), new(0.06f, 0.36f), new(-0.02f, 0.36f)], half, Dark);
        Slab(s, [new(-0.02f, 0.36f), new(0.06f, 0.36f), new(0.04f, 0.85f), new(-0.04f, 0.85f)], half, Yellow);
        Slab(s, [new(-0.04f, 0.84f), new(0.04f, 0.84f), new(0.24f, 1.2f), new(0.16f, 1.2f)], half, Yellow);
        for (int i = 0; i < 7; i++) s.Box(new V3(-2.7f + i * 0.9f, 0.6f, -0.09f), new V3(0.08f, 0.6f, 0.12f), Dark);
        foreach (int sg in stackalloc[] { -1, 1 })
        {
            s.Tube(new V3(sg * 2.85f, 1.18f, 0.18f), new V3(sg * 2.85f, 1.65f, 0.18f), 0.025f, Orange, 6);
            s.Box(new V3(sg * 2.85f, 1.7f, 0.18f), new V3(0.06f, 0.14f, 0.2f), Orange);
        }
        Block(s, -0.7f, 0.7f, 0.5f, 0.7f, -0.38f, -0.14f, Dark);
    });

    /// <summary>The smoke of one of the bird control's crackers in the air, about its middle.</summary>
    public static ArrayMesh Puff() => Once("cracker smoke", s =>
    {
        for (int i = 0; i < 14; i++)
        {
            float turn = i * 2.4f, up = 1 - (i + 0.5f) / 7, round = MathF.Sqrt(1 - up * up);
            float size = 0.55f - 0.02f * i;
            s.Box(new V3(MathF.Cos(turn) * round, up, MathF.Sin(turn) * round) * 0.55f, new V3(size, size * 0.8f, size), i % 3 == 0 ? White.Darkened(0.2f) : White, new Basis(new V3(0.5f, 0.7f, 0.5f).Normalized(), turn));
        }
    });

    /// <summary>The snow a blade throws to the side it is turned to, from its low edge at the origin out along +X, m: lumps that fall apart as they fly.</summary>
    public static ArrayMesh PloughSnow() => Once("thrown snow", s =>
    {
        for (int i = 0; i < 46; i++)
        {
            float t = (i + 0.5f) / 46, turn = i * 2.4f, wide = 0.25f + t * 0.8f;
            var at = new V3(t * 5.2f + MathF.Sin(turn) * 0.2f, 0.25f + 3.4f * t * (1 - t) + MathF.Cos(turn * 1.7f) * wide * 0.35f, MathF.Sin(turn * 1.3f) * wide - t * 1.6f);
            float size = 0.42f - 0.26f * t;
            s.Box(at, new V3(size, size * 0.8f, size), White, new Basis(new V3(0.5f, 0.7f, 0.5f).Normalized(), turn));
        }
    });

    /// <summary>The brush across behind the blade, about its axle.</summary>
    public static ArrayMesh PloughBrush() => Once("brush", s =>
    {
        s.Tube(new V3(-1.9f, 0, 0), new V3(1.9f, 0, 0), 0.34f, Dark, 12);
        // the bristles in rows, so that one sees it turn
        for (int i = 0; i < 6; i++)
        {
            var at = new V2(MathF.Cos(i * MathF.Tau / 6), MathF.Sin(i * MathF.Tau / 6)) * 0.33f;
            s.Tube(new V3(-1.88f, at.X, at.Y), new V3(1.88f, at.X, at.Y), 0.085f, i % 2 == 0 ? Orange : Blue, 6);
        }
    });
}
