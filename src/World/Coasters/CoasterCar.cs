using Godot;
using UnitSport.Avatar;

namespace UnitSport.World.Coasters;

/// <summary>
/// A launched coaster's car (#2585), its origin on the heartline over the car's middle, -Z forward, the rails
/// <see cref="CoasterTrack.Heart"/> below: two rows of two seats, a low tub open above the riders' hips, a lap bar for each seat.
/// Seats count from the front row's left. One description places the seats, the bars and the riders.
/// </summary>
public static class CoasterCar
{
    public const int SeatsPerCar = 4;

    /// <summary>The floor under the riders' feet, m from the heartline; the platform is level with it.</summary>
    public const float Floor = CoasterStation.CarFloor;

    private const float SeatSide = 0.36f, RowAhead = 0.55f;

    /// <summary>How far a lap bar swings up, rad.</summary>
    public const float BarOpen = 1.35f;

    private static readonly Color Shell = new(0.05f, 0.075f, 0.13f), Silver = new(0.62f, 0.66f, 0.70f), Dark = new(0.05f, 0.05f, 0.06f),
        Cushion = new(0.10f, 0.11f, 0.13f), Blue = new(0.05f, 0.30f, 0.72f), Wheel = new(0.30f, 0.31f, 0.33f);

    /// <summary>The hip of whoever sits in <paramref name="seat"/> of a car, the car's frame.</summary>
    public static Vector3 Hip(int seat) => new(seat % 2 == 0 ? -SeatSide : SeatSide, Floor - HumanMeshBuilder.LapBarFloor, seat < 2 ? -RowAhead : RowAhead);

    /// <summary>The rider's eye, <paramref name="lift"/> above its own place: a screen's view is raised a little to see over the seat ahead.</summary>
    public static Vector3 Eye(int seat, float lift = 0f) => Hip(seat) + HumanMeshBuilder.LapBarEye + new Vector3(0, lift, 0);

    /// <summary>The axis a row's bars turn on, the car's frame: beside the hips, a little behind.</summary>
    public static Vector3 BarPivot(int row) => Hip(row * 2) with { X = 0 } + new Vector3(0, 0.02f, 0.16f);

    /// <summary>A car's fixed part. The first of a train has the nose, the last a tail.</summary>
    public static ArrayMesh Body(float pitch, float heart, bool first, bool last)
    {
        var m = new CoasterMesh();
        float half = pitch / 2 - 0.05f, rail = -heart;
        // the tub: floor, sides cut low by the seats, the front and back walls
        m.Box(new Vector3(0, Floor - 0.05f, 0), new Vector3(1.8f, 0.1f, half * 2 - 0.04f), Dark);   // its ends inside the walls, never flush with them
        ReadOnlySpan<(float, float)> side = [(-half, -0.40f), (-0.95f, -0.30f), (-0.50f, -0.24f), (-0.12f, -0.40f), (0.12f, -0.42f), (0.35f, -0.28f), (0.75f, -0.22f), (half, -0.36f)];
        ReadOnlySpan<(float, float)> stripe = [(-half, -0.60f), (0f, -0.56f), (half, -0.60f)];
        foreach (float s in new[] { -1f, 1f })
        {
            m.Side(side, Floor - 0.14f, s * 0.90f, s * 0.97f, Shell);
            m.Side(stripe, Floor + 0.06f, s * 0.965f, s * 0.985f, Blue);
            m.Tube(new Vector3(s * 0.935f, -0.38f, -half), new Vector3(s * 0.935f, -0.24f, -0.5f), 0.022f, Silver, 5);
            m.Tube(new Vector3(s * 0.935f, -0.27f, 0.4f), new Vector3(s * 0.935f, -0.34f, half), 0.022f, Silver, 5);
        }
        m.Box(new Vector3(0, -0.60f, -half + 0.03f), new Vector3(1.8f, 0.36f, 0.06f), Shell);
        // the seats: cushion, a back leaning as the riders do, a headrest with its wings
        for (int i = 0; i < SeatsPerCar; i++)
        {
            var hip = Hip(i);
            var lean = new Basis(Vector3.Right, HumanMeshBuilder.LapBarRecline);
            // wide to the shoulders, then a narrow headrest: the row behind sees past it
            var back = hip + lean * new Vector3(0, 0.22f, 0.17f);
            var head = hip + lean * new Vector3(0, 0.68f, 0.17f);
            m.Box(hip + new Vector3(0, -0.20f, -0.14f), new Vector3(0.50f, 0.20f, 0.52f), Cushion);
            m.Box(hip + new Vector3(0, -0.36f, -0.05f), new Vector3(0.44f, 0.12f, 0.36f), Dark);
            m.Box(back, new Vector3(0.50f, 0.66f, 0.09f), Shell, lean);
            m.Box(back + lean * new Vector3(0, -0.02f, -0.05f), new Vector3(0.40f, 0.58f, 0.03f), Cushion, lean);
            m.Box(head, new Vector3(0.22f, 0.26f, 0.07f), Shell, lean);
            m.Box(head + lean * new Vector3(0, 0, -0.04f), new Vector3(0.18f, 0.20f, 0.03f), Cushion, lean);
            foreach (float s in new[] { -1f, 1f })
                m.Box(back + lean * new Vector3(s * 0.18f, 0.346f, 0f), new Vector3(0.14f, 0.03f, 0.10f), Blue, lean);
            m.Box(head + lean * new Vector3(0, 0.14f, 0f), new Vector3(0.22f, 0.02f, 0.08f), Blue, lean);
        }
        // the chassis and its wheels: on top of the rails, inside them, and under them
        m.Box(new Vector3(0, Floor - 0.19f, 0), new Vector3(0.62f, 0.18f, half * 1.8f), Dark);
        foreach (float z in new[] { -0.8f, 0.8f })
            foreach (float s in new[] { -1f, 1f })
            {
                float x = s * CoasterMeshBuilder.HalfGauge;
                m.Box(new Vector3(x * 1.42f, rail + 0.02f, z), new Vector3(0.05f, 0.42f, 0.34f), Dark);
                m.Box(new Vector3(x * 1.1f, rail + 0.25f, z), new Vector3(0.36f, 0.05f, 0.34f), Dark);
                float r = CoasterMeshBuilder.RailRadius;
                foreach (float dz in new[] { -0.13f, 0.13f })
                    m.Tube(new Vector3(x - 0.05f, rail + r + 0.11f, z + dz), new Vector3(x + 0.05f, rail + r + 0.11f, z + dz), 0.11f, Wheel, 10, caps: true);
                m.Tube(new Vector3(x - 0.04f, rail - r - 0.075f, z), new Vector3(x + 0.04f, rail - r - 0.075f, z), 0.075f, Wheel, 8, caps: true);
                m.Tube(new Vector3(x + s * (r + 0.075f), rail - 0.04f, z), new Vector3(x + s * (r + 0.075f), rail + 0.04f, z), 0.075f, Wheel, 8, caps: true);
            }
        if (!last) m.Tube(new Vector3(0, Floor - 0.18f, half - 0.1f), new Vector3(0, Floor - 0.18f, half + 0.25f), 0.05f, Silver, 6);
        if (first)
        {
            // a low pointed nose, the silver blade over it
            Vector3[] Ring(float z, float w, float low, float high) => [new(-w, low, z), new(w, low, z), new(w * 0.82f, high, z), new(-w * 0.82f, high, z)];
            m.Loft([Ring(-half, 0.97f, Floor - 0.14f, -0.40f), Ring(-half - 0.35f, 0.88f, Floor - 0.13f, -0.47f), Ring(-half - 0.70f, 0.60f, Floor - 0.10f, -0.58f), Ring(-half - 0.92f, 0.22f, Floor - 0.06f, -0.68f)], Shell);
            m.Loft([Ring(-half + 0.02f, 0.30f, -0.45f, -0.375f), Ring(-half - 0.35f, 0.26f, -0.50f, -0.445f), Ring(-half - 0.72f, 0.14f, -0.60f, -0.56f)], Silver);
        }
        if (last)
        {
            m.Box(new Vector3(0, -0.60f, half - 0.03f), new Vector3(1.8f, 0.42f, 0.06f), Shell);
            m.Box(new Vector3(0, -0.52f, half + 0.01f), new Vector3(1.2f, 0.05f, 0.02f), Blue);
        }
        return m.Build();
    }

    /// <summary>A row's two lap bars closed, their origin on the axis they turn on (<see cref="BarPivot"/>): the arms, the pad over the thighs, and the two handles where the riders' fists are.</summary>
    public static ArrayMesh Bars()
    {
        var m = new CoasterMesh();
        var pivot = BarPivot(0);
        for (int seat = 0; seat < 2; seat++)
        {
            var hip = Hip(seat) - pivot;
            var pad = hip + new Vector3(0, 0.205f, -0.25f);
            m.Box(pad, new Vector3(0.40f, 0.075f, 0.13f), Cushion);
            m.Box(pad + new Vector3(0, 0.045f, 0), new Vector3(0.34f, 0.02f, 0.09f), Blue);
            foreach (float s in new[] { -1f, 1f })
            {
                var axis = new Vector3(hip.X + s * 0.265f, 0, 0);
                var elbow = hip + new Vector3(s * 0.265f, 0.17f, -0.10f);
                m.Tube(axis, elbow, 0.022f, Silver, 6);
                m.Tube(elbow, pad + new Vector3(s * 0.19f, 0, 0), 0.022f, Silver, 6);
            }
            foreach (var handle in HumanMeshBuilder.LapBarHandles())
            {
                var at = hip + handle.Origin;
                var along = handle.Basis.Z * (HumanMeshBuilder.LapBarHandleLength / 2);
                if (along.Y < 0) along = -along;
                m.Tube(at - along, at + along, HandGrip.LapBar.HandleRadius, Dark, 10, caps: true);
                m.Tube(at + along, at + along * 1.12f, HandGrip.LapBar.HandleRadius * 1.35f, Silver, 8, caps: true);
                m.Tube(at - along, new Vector3(Mathf.Clamp(at.X, pad.X - 0.17f, pad.X + 0.17f), pad.Y, pad.Z), HandGrip.LapBar.HandleRadius, Silver, 8);
            }
        }
        return m.Build();
    }
}
