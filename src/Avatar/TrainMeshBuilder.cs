using Godot;
using UnitSport.Player;

namespace UnitSport.Avatar;

/// <summary>
/// Swiss rolling stock (#71), Cartoon first: a car body lofted through its cross-section in the livery's bands, the cab end as
/// its own hollow part with a windscreen and a desk, door leaves, bogies and the pantograph's arms as parts of their own, so
/// a <see cref="TrainCarRig"/> moves nodes and never rebuilds a mesh. Authored facing +Z (the vehicle's front), origin at the
/// rail head under the midpoint of its pivots; everything is built once per vehicle and cached.
/// </summary>
public static class TrainMeshBuilder
{
    private static readonly Color Steel = new(0.42f, 0.43f, 0.45f);
    private static readonly Color Frame = new(0.16f, 0.16f, 0.17f);
    private static readonly Color Rubber = new(0.08f, 0.08f, 0.09f);
    private static readonly Color Doorway = new(0.10f, 0.10f, 0.12f);
    private static readonly Color Desk = new(0.30f, 0.32f, 0.35f);
    private static readonly Color DeskTop = new(0.18f, 0.19f, 0.21f);
    private static readonly Color CabLining = new(0.78f, 0.78f, 0.74f);
    private static readonly Color CabFloor = new(0.25f, 0.25f, 0.27f);
    private static readonly Color Seat = new(0.15f, 0.2f, 0.32f);
    private static readonly Color Lever = new(0.12f, 0.12f, 0.13f);
    private static readonly Color Knob = new(0.85f, 0.1f, 0.1f);
    private static readonly Color ArmPaint = new(0.75f, 0.76f, 0.78f);
    private static readonly Color Insulator = new(0.6f, 0.45f, 0.25f);
    private static readonly Color Gravel = new(0.52f, 0.5f, 0.47f);
    private static readonly Color HeadLamp = new(1f, 0.97f, 0.85f);
    private static readonly Color TailLamp = new(0.95f, 0.08f, 0.06f);
    private static readonly Color Glass = new(0.22f, 0.3f, 0.38f, 0.6f);
    private static readonly Color DeadmanLamp = new(1f, 0.82f, 0.1f);
    private static readonly Color DoorsLamp = new(0.25f, 1f, 0.35f);
    private static readonly Color[] ContainerPaints =
        [new(0.15f, 0.35f, 0.65f), new(0.8f, 0.45f, 0.12f), new(0.2f, 0.5f, 0.3f), new(0.65f, 0.12f, 0.12f)];

    /// <summary>How long a cab end is (m) and how far back its windscreen leans at the top (m, at full rake).</summary>
    public const float CabLength = TrainInterior.CabLength, WindscreenLean = 1.25f;

    /// <summary>The pantograph's two arms (m): its head reaches 2 m above the hinge when stretched.</summary>
    public const float PantoArm = 1.05f;

    /// <summary>The contact wire's height over the rail head on a main line (m): <c>tools/catenary</c>'s 5.50.</summary>
    public const float WireHeight = 5.5f;

    /// <summary>A rail vehicle's parts, each built once (meshes facing -Z, as every node expects).</summary>
    public sealed class Parts
    {
        public required ArrayMesh Body { get; init; }
        public required ArrayMesh Far { get; init; }
        /// <summary>The cab ends: [0] the front, [1] the rear; null where there is none.</summary>
        public required ArrayMesh?[] Cabs { get; init; }
        public required ArrayMesh[] HeadLamps { get; init; }
        public required ArrayMesh[] TailLamps { get; init; }
        public required ArrayMesh Bogie { get; init; }
        /// <summary>The master controller's lever, its pivot at the origin (it tips about X).</summary>
        public required ArrayMesh Lever { get; init; }
        /// <summary>Where the lever's pivot is in each cab (authored), and the driver's eye.</summary>
        public required Vector3[] LeverAt { get; init; }
        public required Vector3[] EyeAt { get; init; }
        /// <summary>Each cab's instruments (#2135); null where there is no cab.</summary>
        public required CabDials?[] Dials { get; init; }
        /// <summary>The door leaves: a mesh per leaf, its closed centre, how far and which way along it slides open (m), its side (+1 left).</summary>
        public required (ArrayMesh Mesh, Vector3 Closed, float Slide, float Side)[] Leaves { get; init; }
        public required ArrayMesh PantoBase { get; init; }
        public required ArrayMesh PantoLower { get; init; }
        public required ArrayMesh PantoUpper { get; init; }
        public required ArrayMesh PantoHead { get; init; }
        /// <summary>Each pantograph's hinge (authored).</summary>
        public required Vector3[] PantoAt { get; init; }
        /// <summary>The body's and cabs' bounds in the meshes' own (node) space, for the collision box.</summary>
        public required Aabb Box { get; init; }
        /// <summary>A saloon's furniture (#2135: seats, poles, racks, lights), drawn nearer than the body; null where nobody walks about.</summary>
        public ArrayMesh? Saloon { get; init; }
        /// <summary>The door shutting each end's gangway (#2135: [0] the front, [1] the rear), shown where nothing walkable is coupled there.</summary>
        public ArrayMesh?[] Gangways { get; init; } = new ArrayMesh?[2];
        /// <summary>The driver's hip in each cab (authored), for the train's seat 0.</summary>
        public Vector3[] DriverHip { get; init; } = new Vector3[2];
    }

    /// <summary>
    /// A cab's instruments on its desk (#2135), node space: the dial faces, bezels, ticks and the lamps unlit in one backlit
    /// mesh; the speedometer's needle and its limit mark, the brake cylinders' and the main pipe's needles on their pivots;
    /// each lamp lit as a mesh of its own (in <see cref="CabLamp"/>'s bit order). <see cref="SpeedoKmh"/> is the speedometer's
    /// full scale, <see cref="PressureBar"/> the pressure gauges'.
    /// </summary>
    public sealed record CabDials(ArrayMesh Faces, CarNeedle Speed, CarNeedle Limit, CarNeedle Cylinder, CarNeedle Pipe,
        ArrayMesh[] Lamps, float SpeedoKmh)
    {
        public const float PressureBar = 6f;
    }

    private static readonly Dictionary<int, Parts> Cache = new();

    /// <summary>The parts of <see cref="RollingStock.Vehicles"/>[<paramref name="vehicle"/>], built the first time.</summary>
    public static Parts For(int vehicle)
    {
        if (!Cache.TryGetValue(vehicle, out var p)) Cache[vehicle] = p = Build(RollingStock.Vehicles[vehicle], RollingStock.CabTopKmh(vehicle), TrainInterior.Of(vehicle));
        return p;
    }

    /// <summary>Authored z of a point <paramref name="along"/> metres behind the vehicle's front.</summary>
    public static float Z(RailVehicleSpec v, float along) => (v.PivotFront + v.PivotRear) * 0.5f - along;

    /// <summary>Authored to node space (<see cref="MeshScratch.Build()"/> turns the meshes half round about Y).</summary>
    public static Vector3 Node(Vector3 authored) => new(-authored.X, authored.Y, -authored.Z);

    private static Parts Build(RailVehicleSpec v, float topKmh, SaloonLayout? saloon)
    {
        var body = new MeshScratch();
        var inside = saloon != null ? new MeshScratch() : null;
        float front = Z(v, 0f), rear = Z(v, v.Length);
        bool unitCar = v.Kind == RailVehicleKind.UnitCar;
        bool articulatedFront = unitCar && v.PivotFront <= 0.01f;
        bool articulatedRear = unitCar && v.PivotRear >= v.Length - 0.01f;
        // the body stands short of the length by its buffers (or half the gangway between articulated cars)
        float endGap = 0.45f, jointGap = 0.25f;
        float bodyFront = front - (articulatedFront ? jointGap : endGap);
        float bodyRear = rear + (articulatedRear ? jointGap : endGap);
        float cabFrom = v.CabFront ? bodyFront - CabLength : bodyFront;
        float cabTo = v.CabRear ? bodyRear + CabLength : bodyRear;

        switch (v.Kind)
        {
            case RailVehicleKind.OpenWagon: OpenWagon(body, v, bodyFront, bodyRear); break;
            case RailVehicleKind.ContainerFlat: ContainerFlat(body, v, bodyFront, bodyRear); break;
            case RailVehicleKind.TankWagon: TankWagon(body, v, bodyFront, bodyRear); break;
            // a saloon people walk about in (#2135): hollow, its seats and its deck from the same layout
            default:
                if (saloon != null) TrainSaloon.Build(body, inside!, saloon);
                else Shell(body, v, cabTo, cabFrom);
                break;
        }
        Underframe(body, v, bodyFront, bodyRear);
        Ends(body, v, front, rear, bodyFront, bodyRear, articulatedFront, articulatedRear, saloon);
        if (v.Kind == RailVehicleKind.Locomotive) Machinery(body, v, cabFrom, cabTo);
        foreach (var door in v.Doors) Doorways(body, v, door, hollow: saloon != null);
        // the pantographs' feet and the roof line between them (a loco's or a unit's roof gear)
        foreach (float at in v.Pantographs)
        {
            float z = Z(v, at);
            body.Box(new Vector3(0, v.Roof + 0.06f, z), new Vector3(1.5f, 0.12f, 1.9f), Frame);
            foreach (float x in new[] { -0.55f, 0.55f })
                body.Tube(new Vector3(x, v.Roof + 0.12f, z - 0.7f), new Vector3(x, v.Roof + 0.24f, z - 0.7f), 0.06f, Insulator, 6);
        }

        var cabs = new ArrayMesh?[2];
        var heads = new ArrayMesh[2];
        var tails = new ArrayMesh[2];
        var leverAt = new Vector3[2];
        var eyeAt = new Vector3[2];
        var dials = new CabDials?[2];
        var driverHip = new Vector3[2];
        for (int end = 0; end < 2; end++)
        {
            bool has = end == 0 ? v.CabFront : v.CabRear;
            float s = end == 0 ? 1f : -1f;
            float tip = end == 0 ? bodyFront : bodyRear;
            var h = new MeshScratch();
            var t = new MeshScratch();
            if (has)
            {
                var cab = new MeshScratch();
                (leverAt[end], eyeAt[end], dials[end], driverHip[end]) = Cab(cab, v, tip, s, topKmh);
                cabs[end] = cab.Build();
            }
            Lamps(h, t, v, tip, s, has);
            heads[end] = h.Build();
            tails[end] = t.Build();
        }

        var leaves = new List<(ArrayMesh, Vector3, float, float)>();
        foreach (var door in v.Doors) Leaves(leaves, v, door);

        var built = body.Build();
        var box = built.GetAabb();
        foreach (var c in cabs) if (c is not null) box = box.Merge(c.GetAabb());
        return new Parts
        {
            Body = built,
            Far = Far(v, bodyFront, bodyRear),
            Cabs = cabs,
            HeadLamps = heads,
            TailLamps = tails,
            Bogie = Bogie(v),
            Lever = LeverMesh(),
            LeverAt = leverAt,
            EyeAt = eyeAt,
            Dials = dials,
            Leaves = leaves.ToArray(),
            PantoBase = PantoBaseMesh(),
            PantoLower = ArmMesh(0.035f),
            PantoUpper = ArmMesh(0.025f),
            PantoHead = PantoHeadMesh(v.Gauge < 1.2f),
            PantoAt = v.Pantographs.Select(a => new Vector3(0, v.Roof + 0.28f, Z(v, a) + 0.6f)).ToArray(),
            Box = box,
            Saloon = inside?.Build(),
            Gangways = saloon == null ? new ArrayMesh?[2]
                : [saloon.GangwayEnd[0] ? TrainSaloon.Gangway(saloon, 0) : null, saloon.GangwayEnd[1] ? TrainSaloon.Gangway(saloon, 1) : null],
            DriverHip = driverHip,
        };
    }

    // ---- the body -----------------------------------------------------------------------------

    /// <summary>The heights of a body's bands over the rail head: skirt foot, belt line, window bottom and top, shoulder.</summary>
    private static (float Foot, float Belt, float WinLow, float WinHigh, float Shoulder) Bands(RailVehicleSpec v) => TrainInterior.Bands(v);

    /// <summary>The cross-section ring at <paramref name="z"/>, its points narrowed by <paramref name="squeeze"/> (a share of the width).</summary>
    private static Vector3[] Ring(RailVehicleSpec v, float z, float squeeze = 0f)
    {
        var (foot, belt, winLow, winHigh, shoulder) = Bands(v);
        float w = v.Width * 0.5f;
        var pts = new Vector2[]
        {
            new(-w + 0.06f, foot), new(w - 0.06f, foot), new(w, foot + 0.22f), new(w, belt), new(w, winLow), new(w, winHigh),
            new(w - 0.03f, shoulder), new(w * 0.62f, v.Roof), new(-w * 0.62f, v.Roof), new(-w + 0.03f, shoulder),
            new(-w, winHigh), new(-w, winLow), new(-w, belt), new(-w, foot + 0.22f),
        };
        var ring = new Vector3[pts.Length];
        for (int i = 0; i < pts.Length; i++)
        {
            var p = pts[i];
            ring[i] = new Vector3(p.X * (1f - squeeze), p.Y, z);
        }
        return ring;
    }

    /// <summary>The livery's colour per band of <see cref="Ring"/>.</summary>
    private static Color[] RingColours(RailVehicleSpec v)
    {
        var l = v.Livery;
        bool loco = v.Kind == RailVehicleKind.Locomotive;
        var window = loco ? l.Body : l.Window;
        return [l.Skirt, l.Skirt, l.Body, l.Band, window, l.Body, l.Roof, l.Roof, l.Roof, l.Body, window, l.Band, l.Body, l.Skirt];
    }

    /// <summary>A passenger car's or a loco's shell between its cab ends (or its ends): one loft, the livery in bands.</summary>
    private static void Shell(MeshScratch m, RailVehicleSpec v, float from, float to)
    {
        // rings at both ends and one in the middle (the loft needs only two; the third keeps faces from spanning 26 m)
        float mid = (from + to) * 0.5f;
        m.Loft([Ring(v, from), Ring(v, mid), Ring(v, to)], RingColours(v), v.Livery.Body);
        // a unit's or coach's front colour wraps round the first metre behind a cab
        var (foot, _, winLow, _, _) = Bands(v);
        float w = v.Width * 0.5f;
        if (v.HasCab && v.Livery.Front != v.Livery.Body)
            foreach (var (end, s, has) in new[] { (to, 1f, v.CabFront), (from, -1f, v.CabRear) })
                if (has)
                    foreach (float x in new[] { -1f, 1f })
                        m.Box(new Vector3(x * (w + 0.006f), (foot + 0.22f + winLow) * 0.5f, end - s * 0.6f),
                            new Vector3(0.012f, winLow - foot - 0.22f, 1.2f), v.Livery.Front);
    }

    /// <summary>The underframe between the bogies: equipment boxes (a unit's traction gear, a coach's tanks).</summary>
    private static void Underframe(MeshScratch m, RailVehicleSpec v, float bodyFront, float bodyRear)
    {
        float zf = Z(v, v.PivotFront) - 1.9f, zr = Z(v, v.PivotRear) + 1.9f;
        if (v.PivotFront <= 0.01f) zf = Z(v, 0f) - 1.6f;
        if (v.PivotRear >= v.Length - 0.01f) zr = Z(v, v.Length) + 1.6f;
        float low = Mathf.Max(v.WheelRadius * 0.6f, v.Underframe - 0.55f);
        if (zf - zr > 1f)
            m.Box(new Vector3(0, (low + v.Underframe) * 0.5f, (zf + zr) * 0.5f), new Vector3(v.Width * 0.72f, v.Underframe - low, zf - zr), Frame);
    }

    /// <summary>Buffers and hook, or a coupler, at each end; the gangway bellows between articulated cars (drawn by the car ahead).</summary>
    private static void Ends(MeshScratch m, RailVehicleSpec v, float front, float rear, float bodyFront, float bodyRear,
        bool artFront, bool artRear, SaloonLayout? saloon)
    {
        float y = v.Gauge < 1.2f ? 0.72f : 1.06f;
        foreach (var (tip, body, s, art) in new[] { (front, bodyFront, 1f, artFront), (rear, bodyRear, -1f, artRear) })
        {
            if (art)
            {
                // each car draws its half of the gangway bellows, from the joint back to its own body; hollow where it is
                // walked through (#2135)
                if (saloon != null)
                {
                    TrainSaloon.Bellows(m, saloon, s > 0 ? 0 : 1, 0.27f, v.Width * 0.82f, v.Roof - 0.35f);
                    continue;
                }
                m.Box(new Vector3(0, (v.Floor + v.Roof - 0.35f) * 0.5f, tip - s * 0.135f), new Vector3(v.Width * 0.82f, v.Roof - 0.35f - v.Floor, 0.27f), Rubber);
                continue;
            }
            m.Box(new Vector3(0, y, body + s * 0.05f), new Vector3(v.Width * 0.9f, 0.42f, 0.12f), Frame);   // the headstock
            if (v.Kind == RailVehicleKind.UnitCar)
            {
                // an automatic coupler
                m.Box(new Vector3(0, y - 0.1f, (tip + body) * 0.5f), new Vector3(0.3f, 0.22f, Mathf.Abs(tip - body)), Steel);
                continue;
            }
            foreach (float x in new[] { -0.875f, 0.875f })
            {
                m.Tube(new Vector3(x, y, body), new Vector3(x, y, tip - s * 0.06f), 0.11f, Frame, 8);
                m.Tube(new Vector3(x, y, tip - s * 0.06f), new Vector3(x, y, tip), 0.22f, Steel, 10);
            }
            m.Box(new Vector3(0, y, (tip + body) * 0.5f), new Vector3(0.16f, 0.12f, Mathf.Abs(tip - body)), Frame);   // the hook
            // a coach's gangway door at a plain end
            if (v.Kind == RailVehicleKind.Coach && !(s > 0 ? v.CabFront : v.CabRear) && saloon != null)
                TrainSaloon.Bellows(m, saloon, s > 0 ? 0 : 1, Mathf.Abs(tip - body) - 0.03f, 1.3f, v.Floor + 2.3f);
            else if (v.Kind == RailVehicleKind.Coach && !(s > 0 ? v.CabFront : v.CabRear))
                m.Box(new Vector3(0, v.Floor + 1.05f, body + s * 0.1f), new Vector3(1.1f, 2.1f, 0.22f), Rubber);
        }
    }

    /// <summary>A loco's sides: small windows and louvres along its machine room, and the roof gear.</summary>
    private static void Machinery(MeshScratch m, RailVehicleSpec v, float from, float to)
    {
        var (_, _, winLow, winHigh, _) = Bands(v);
        float w = v.Width * 0.5f;
        float lo = Mathf.Min(from, to), hi = Mathf.Max(from, to);
        int n = Mathf.Max(2, (int)((hi - lo) / 2.6f));
        for (int i = 0; i < n; i++)
        {
            float z = Mathf.Lerp(lo + 1f, hi - 1f, (i + 0.5f) / n);
            foreach (float x in new[] { -1f, 1f })
            {
                bool window = i % 2 == 0;
                m.Box(new Vector3(x * (w + 0.006f), window ? (winLow + winHigh) * 0.5f : winLow - 0.15f, z),
                    new Vector3(0.012f, window ? winHigh - winLow - 0.1f : 0.5f, window ? 0.9f : 1.4f), window ? v.Livery.Window : Frame);
            }
        }
        // the main switch and the roof line between the pantographs
        if (v.Pantographs.Length > 1)
        {
            float z0 = Z(v, v.Pantographs[0]), z1 = Z(v, v.Pantographs[^1]);
            m.Tube(new Vector3(0.3f, v.Roof + 0.32f, z0), new Vector3(0.3f, v.Roof + 0.32f, z1), 0.03f, Steel, 6);
            m.Box(new Vector3(0, v.Roof + 0.1f, (z0 + z1) * 0.5f), new Vector3(0.9f, 0.2f, 1.6f), Frame);
        }
    }

    /// <summary>A dark recess on each side where a door's leaves slide away from.</summary>
    private static void Doorways(MeshScratch m, RailVehicleSpec v, RailDoor door, bool hollow)
    {
        var (_, _, _, winHigh, _) = Bands(v);
        float top = Mathf.Min(winHigh + 0.05f, v.Floor + 2.05f);
        float w = v.Width * 0.5f;
        // a hollow saloon's doorway is a hole in its wall (#2135): nothing in it
        if (!hollow)
            foreach (float x in new[] { -1f, 1f })
                m.Box(new Vector3(x * (w + 0.004f), (v.Floor + top) * 0.5f, Z(v, door.At)), new Vector3(0.008f, top - v.Floor, door.Width), Doorway);
        // the step under a high-floor coach's door
        if (v.Floor > 0.9f)
            foreach (float x in new[] { -1f, 1f })
            {
                m.Box(new Vector3(x * (w - 0.05f), v.Floor - 0.45f, Z(v, door.At)), new Vector3(0.3f, 0.06f, door.Width), Frame);
                if (hollow) m.Box(new Vector3(x * (w - 0.12f), v.Floor - 0.85f, Z(v, door.At)), new Vector3(0.3f, 0.06f, door.Width), Frame);
            }
    }

    private static void Leaves(List<(ArrayMesh, Vector3, float, float)> into, RailVehicleSpec v, RailDoor door)
    {
        var (_, _, winLow, winHigh, _) = Bands(v);
        float top = Mathf.Min(winHigh + 0.05f, v.Floor + 2.05f);
        bool pair = door.Width >= 1.1f;
        float leaf = pair ? door.Width * 0.5f : door.Width;
        float h = top - v.Floor;
        var m = new MeshScratch();
        m.Box(Vector3.Zero, new Vector3(0.04f, h - 0.02f, leaf - 0.02f), v.Livery.Door);
        // its window, and a dark rubber edge round it
        float wy = (winLow + Mathf.Min(winHigh, top - 0.2f)) * 0.5f - (v.Floor + top) * 0.5f;
        float wh = Mathf.Min(winHigh, top - 0.2f) - winLow;
        foreach (float x in new[] { -1f, 1f })
            m.Box(new Vector3(x * 0.022f, wy, 0), new Vector3(0.006f, wh, leaf - 0.16f), v.Livery.Window);
        var mesh = m.Build();
        float w = v.Width * 0.5f;
        float zc = Z(v, door.At);
        foreach (float side in new[] { -1f, 1f })
        {
            if (pair)
            {
                into.Add((mesh, new Vector3(side * (w + 0.03f), (v.Floor + top) * 0.5f, zc + leaf * 0.5f), leaf, side));
                into.Add((mesh, new Vector3(side * (w + 0.03f), (v.Floor + top) * 0.5f, zc - leaf * 0.5f), -leaf, side));
            }
            else
                // a single leaf slides toward the nearer end of the vehicle
                into.Add((mesh, new Vector3(side * (w + 0.03f), (v.Floor + top) * 0.5f, zc), door.At < v.Length * 0.5f ? leaf : -leaf, side));
        }
    }

    // ---- wagons -------------------------------------------------------------------------------

    private static void Deck(MeshScratch m, RailVehicleSpec v, float bodyFront, float bodyRear, Color colour)
    {
        float len = bodyFront - bodyRear, mid = (bodyFront + bodyRear) * 0.5f;
        m.Box(new Vector3(0, (v.Underframe + v.Floor) * 0.5f, mid), new Vector3(v.Width - 0.1f, v.Floor - v.Underframe, len), colour);
        // the solebars' ribs
        int n = (int)(len / 2f);
        foreach (float x in new[] { -1f, 1f })
            for (int i = 0; i <= n; i++)
                m.Box(new Vector3(x * (v.Width * 0.5f - 0.03f), (v.Underframe + v.Floor) * 0.5f, Mathf.Lerp(bodyRear + 0.3f, bodyFront - 0.3f, i / (float)n)),
                    new Vector3(0.08f, v.Floor - v.Underframe + 0.02f, 0.12f), v.Livery.Band);
    }

    private static void OpenWagon(MeshScratch m, RailVehicleSpec v, float bodyFront, float bodyRear)
    {
        Deck(m, v, bodyFront, bodyRear, v.Livery.Body);
        float len = bodyFront - bodyRear, mid = (bodyFront + bodyRear) * 0.5f, w = v.Width * 0.5f;
        float h = v.Roof - v.Floor;
        foreach (float x in new[] { -1f, 1f })
        {
            m.Box(new Vector3(x * (w - 0.04f), v.Floor + h * 0.5f, mid), new Vector3(0.08f, h, len), v.Livery.Body);
            int n = (int)(len / 1.4f);
            for (int i = 0; i <= n; i++)   // the side stanchions
                m.Box(new Vector3(x * (w + 0.01f), v.Floor + h * 0.5f, Mathf.Lerp(bodyRear + 0.1f, bodyFront - 0.1f, i / (float)n)),
                    new Vector3(0.06f, h, 0.14f), v.Livery.Band);
        }
        foreach (float z in new[] { bodyFront - 0.04f, bodyRear + 0.04f })
            m.Box(new Vector3(0, v.Floor + h * 0.5f, z), new Vector3(v.Width - 0.16f, h, 0.08f), v.Livery.Body);
        // the load, heaped
        m.Box(new Vector3(0, v.Roof - 0.55f, mid), new Vector3(v.Width - 0.2f, 0.9f, len - 0.25f), Gravel);
        m.Box(new Vector3(0, v.Roof - 0.05f, mid), new Vector3(v.Width - 0.9f, 0.3f, len - 2.5f), Gravel);
    }

    private static void ContainerFlat(MeshScratch m, RailVehicleSpec v, float bodyFront, float bodyRear)
    {
        Deck(m, v, bodyFront, bodyRear, v.Livery.Body);
        // three 20 ft boxes (6.06 x 2.44 x 2.59 m), spaced along the deck
        float mid = (bodyFront + bodyRear) * 0.5f;
        for (int i = -1; i <= 1; i++)
        {
            var paint = ContainerPaints[(i + 1 + v.Name.Length) % ContainerPaints.Length];
            float z = mid + i * 6.2f;
            m.Box(new Vector3(0, v.Floor + 1.295f + 0.02f, z), new Vector3(2.44f, 2.59f, 6.06f), paint);
            // corrugation: a few ribs proud of each side
            foreach (float x in new[] { -1.225f, 1.225f })
                for (int k = 0; k < 8; k++)
                    m.Box(new Vector3(x, v.Floor + 1.315f, z - 2.6f + k * 0.74f), new Vector3(0.02f, 2.4f, 0.12f), paint.Darkened(0.15f));
        }
    }

    private static void TankWagon(MeshScratch m, RailVehicleSpec v, float bodyFront, float bodyRear)
    {
        float mid = (bodyFront + bodyRear) * 0.5f;
        m.Box(new Vector3(0, (v.Underframe + v.Floor) * 0.5f, mid), new Vector3(v.Width - 0.5f, v.Floor - v.Underframe, bodyFront - bodyRear), Frame);
        float r = (v.Roof - v.Floor) * 0.5f - 0.1f, y = v.Floor + r + 0.05f;
        m.Tube(new Vector3(0, y, bodyRear + 0.3f), new Vector3(0, y, bodyFront - 0.3f), r, v.Livery.Body, 14);
        foreach (float z in new[] { bodyRear + 0.3f, bodyFront - 0.3f })   // the dished ends
            m.Tube(new Vector3(0, y, z), new Vector3(0, y, z + (z > mid ? 0.25f : -0.25f)), r, r * 0.6f, v.Livery.Body, 14);
        // the orange band of a hazardous load, the dome and the walkway
        m.Tube(new Vector3(0, y, mid - 0.4f), new Vector3(0, y, mid + 0.4f), r + 0.01f, v.Livery.Band, 14);
        m.Tube(new Vector3(0, y + r - 0.1f, mid), new Vector3(0, y + r + 0.25f, mid), 0.35f, v.Livery.Body, 10);
        m.Box(new Vector3(0, y + r + 0.27f, mid), new Vector3(1.0f, 0.04f, 1.0f), Frame);
    }

    // ---- the cab ------------------------------------------------------------------------------

    /// <summary>
    /// A cab end at <paramref name="tip"/> facing <paramref name="s"/> (+1 the front, -1 the rear): the nose below the
    /// windscreen, side walls with a window, the raked windscreen between its pillars, the roof, a lined inside with the
    /// desk with its instruments, the driver's seat and the controller lever's place. Returns the lever's pivot, the driver's
    /// eye and the instruments.
    /// </summary>
    private static (Vector3 Lever, Vector3 Eye, CabDials Dials, Vector3 Hip) Cab(MeshScratch m, RailVehicleSpec v, float tip, float s, float topKmh)
    {
        var (foot, _, winLow, _, shoulder) = Bands(v);
        float w = v.Width * 0.5f;
        float back = tip - s * CabLength;
        float rake = v.NoseRake;
        float noseLean = 0.3f * rake;                    // the nose leans back a little up to the windscreen
        float screenLow = tip - s * noseLean;            // the windscreen's foot
        float screenTop = tip - s * (noseLean + WindscreenLean * rake + 0.15f);
        float cabFloor = Mathf.Max(v.Floor, v.Kind == RailVehicleKind.UnitCar ? 1.15f : v.Floor);
        // the windscreen starts at the desk, about a metre over the cab floor (a low-floor unit's window band is lower)
        winLow = Mathf.Max(winLow, cabFloor + 0.95f);
        var l = v.Livery;
        var front = l.Front;

        // the nose: the body's lower ring, narrowing and leaning back toward its face
        // the nose is solid only ahead of the desk; behind it the cab is hollow down to its floor, walled at the sides
        float noseFrom = screenLow - s * 0.12f;   // the desk's front
        var lower = Ring(v, noseFrom);
        var tipRing = Ring(v, tip, squeeze: 0.06f * rake);
        // keep only the lower part of the ring (up to the windscreen's foot) for the nose
        Vector3[] Low(Vector3[] r, float z, float lean) => r.Where(p => p.Y <= winLow + 0.01f)
            .Select(p => new Vector3(p.X, p.Y, z - s * lean * Mathf.Clamp((p.Y - foot) / (winLow - foot), 0f, 1f))).ToArray();
        var a = Low(lower, noseFrom, 0f);
        var b = Low(tipRing, tip, noseLean);
        var colours = new Color[a.Length];
        for (int i = 0; i < colours.Length; i++) colours[i] = i < 2 ? l.Skirt : front;
        m.Loft([a, b], colours, front);

        // below the windows from the back wall to the nose: the sides, the skirt under them
        foreach (float x in new[] { -1f, 1f })
        {
            Slab(m, x * (w - 0.03f), 0.06f, [(back, foot + 0.22f), (noseFrom, foot + 0.22f), (noseFrom, winLow), (back, winLow)], front);
            Slab(m, x * (w - 0.09f), 0.06f, [(back, foot), (noseFrom, foot), (noseFrom, foot + 0.22f), (back, foot + 0.22f)], l.Skirt);
        }
        // the floor's underside closes the hollow below the cab floor
        m.Box(new Vector3(0, foot + 0.02f, (back + noseFrom) * 0.5f), new Vector3(2f * w - 0.15f, 0.04f, Mathf.Abs(noseFrom - back)), l.Skirt);

        // side walls from the windscreen's foot to the shoulder, a window in each; posts at the back and the windscreen
        float winFrom = back + s * 0.25f;
        float sillY = winLow + 0.05f, headY = shoulder - 0.12f;
        foreach (float x in new[] { -1f, 1f })
        {
            float xo = x * (w - 0.03f);
            Slab(m, xo, 0.06f, [(back, winLow), (screenLow, winLow), (screenLow - s * 0.08f, sillY), (back, sillY)], front);
            Slab(m, xo, 0.06f, [(back, headY), (Mathf.Lerp(screenLow, screenTop, (headY - winLow) / (shoulder - winLow)), headY),
                (screenTop, shoulder), (back, shoulder)], front);
            Slab(m, xo, 0.06f, [(back, sillY), (winFrom, sillY), (winFrom, headY), (back, headY)], front);
            // the side window, from that post to the A-pillar
            float zl = Mathf.Lerp(screenLow, screenTop, (sillY - winLow) / (shoulder - winLow)) - s * 0.1f;
            float zh = Mathf.Lerp(screenLow, screenTop, (headY - winLow) / (shoulder - winLow)) - s * 0.1f;
            m.Pane([new Vector3(xo, sillY, winFrom), new Vector3(xo, sillY, zl), new Vector3(xo, headY, zh), new Vector3(xo, headY, winFrom)], Glass);
            // the A-pillar, along the windscreen's edge
            var p0 = new Vector3(x * (w - 0.1f), winLow, screenLow);
            var p1 = new Vector3(x * (w - 0.1f), shoulder, screenTop);
            m.Tube(p0, p1, 0.07f, front, 6);
        }
        // the windscreen, and a strip below it
        m.Pane([new Vector3(-(w - 0.1f), winLow + 0.02f, screenLow), new Vector3(w - 0.1f, winLow + 0.02f, screenLow),
            new Vector3(w - 0.1f, shoulder - 0.02f, screenTop), new Vector3(-(w - 0.1f), shoulder - 0.02f, screenTop)], Glass);
        // the cab roof, from the back to the windscreen's top
        Slab(m, 0f, 2f * w - 0.06f, [(back, shoulder), (screenTop, shoulder), (screenTop + s * 0.05f, v.Roof - 0.06f), (back, v.Roof)], l.Roof, across: true);
        // the visor over the windscreen (a dark peak) and the wiper
        m.Box(new Vector3(0, shoulder - 0.06f, screenTop - s * 0.04f), new Vector3(2f * w - 0.25f, 0.08f, 0.1f), Frame);
        m.Tube(new Vector3(-0.3f, winLow + 0.06f, screenLow - s * 0.01f), new Vector3(-0.75f, winLow + 0.3f, Mathf.Lerp(screenLow, screenTop, 0.15f) - s * 0.02f), 0.01f, Frame, 4);

        // inside: the floor, the back wall with its door, the lining
        m.Box(new Vector3(0, cabFloor - 0.04f, (back + screenLow) * 0.5f), new Vector3(2f * w - 0.12f, 0.08f, Mathf.Abs(screenLow - back)), CabFloor);
        m.Box(new Vector3(0, (cabFloor + v.Roof - 0.1f) * 0.5f, back + s * 0.03f), new Vector3(2f * w - 0.1f, v.Roof - 0.1f - cabFloor, 0.06f), CabLining);
        m.Box(new Vector3(0.55f, cabFloor + 0.95f, back + s * 0.07f), new Vector3(0.7f, 1.9f, 0.02f), Desk);   // the door into the machine room or saloon
        // below the windscreen inside: the desk across the cab, its top sloping up to the glass
        float deskFront = screenLow - s * 0.12f, deskBack = screenLow - s * 0.85f;
        float deskTop = winLow - 0.05f;
        Slab(m, 0f, 2f * w - 0.2f, [(deskBack, cabFloor), (deskFront, cabFloor), (deskFront, deskTop), (deskBack, deskTop - 0.22f)], Desk, across: true);
        Slab(m, 0f, 1.5f, [(deskBack - s * 0.01f, deskTop - 0.23f), (deskFront, deskTop + 0.01f), (deskFront - s * 0.03f, deskTop + 0.02f),
            (deskBack - s * 0.02f, deskTop - 0.21f)], DeskTop, across: true);
        // the driver's seat, centred behind the desk
        float seatZ = deskBack - s * 0.55f;
        m.Box(new Vector3(0, cabFloor + 0.3f, seatZ), new Vector3(0.12f, 0.6f, 0.12f), Frame);
        m.Box(new Vector3(0, cabFloor + 0.62f, seatZ), new Vector3(0.5f, 0.1f, 0.5f), Seat);
        m.Box(new Vector3(0, cabFloor + 1.0f, seatZ - s * 0.27f), new Vector3(0.48f, 0.7f, 0.1f), Seat);

        var lever = new Vector3(0.42f, deskTop + 0.02f, Mathf.Lerp(deskBack, deskFront, 0.25f));
        var eye = new Vector3(0, cabFloor + 1.62f, seatZ + s * 0.05f);
        return (lever, eye, Instruments(m, eye, new Vector3(0, deskTop + 0.13f, deskFront - s * 0.18f), topKmh), new Vector3(0, cabFloor + 0.72f, seatZ));
    }

    /// <summary>
    /// The instrument board at the front of the desk, under the windscreen's foot and square to the driver's
    /// <paramref name="eye"/> (#2135), its middle at <paramref name="face"/>: the speedometer there (its scale a little past
    /// <paramref name="topKmh"/>, red from it up), the main pipe's gauge on the driver's left, the brake cylinders' on the right,
    /// two lamps either side of the speedometer (left: emergency over doors; right: deadman over protection). The board into
    /// <paramref name="m"/> (the cab), the instruments from <see cref="CockpitKit.Panel"/>. Low enough that the view over it
    /// still meets the track, high enough that the cab HUD's two lines stay under it.
    /// </summary>
    private static CabDials Instruments(MeshScratch m, Vector3 eye, Vector3 face, float topKmh)
    {
        var panel = new CockpitKit.Panel(face, eye, Frame);
        const float speedR = 0.085f, gaugeR = 0.062f, gaugeOff = 0.25f;
        // the board stands on the desk: down past the dials into its top
        m.Box(face - panel.Basis.Z * 0.03f - panel.Up * 0.06f, new Vector3(0.76f, 0.33f, 0.05f), DeskTop, panel.Basis);

        float full = RollingStock.SpeedoKmh(topKmh);
        float step = full > 100f ? 10f : 5f;
        panel.DialFace(face, speedR, full, step, step * 2f, 0.22f * speedR, 0.12f * speedR, topKmh - 0.5f, tickWidth: 0.005f, sides: 32);
        var pipeAt = face + panel.Left * gaugeOff;
        var cylinderAt = face - panel.Left * gaugeOff;
        // the main pipe red below 3.5 bar (past a full service: emergency)
        panel.DialFace(pipeAt, gaugeR, CabDials.PressureBar, 0.5f, 1f, 0.22f * gaugeR, 0.12f * gaugeR, float.MaxValue,
            CabReading.PipeReleasedBar - CabReading.PipeServiceDrop, tickWidth: 0.0045f, sides: 24);
        panel.DialFace(cylinderAt, gaugeR, CabDials.PressureBar, 0.5f, 1f, 0.22f * gaugeR, 0.12f * gaugeR, float.MaxValue,
            tickWidth: 0.0045f, sides: 24);

        // a lamp row's first lamp is on the driver's right
        var lampSize = new Vector2(0.034f, 0.026f);
        var top = panel.Lamps([DeadmanLamp, CockpitKit.RedBand], -0.024f, 0.5f, 0.27f, lampSize);
        var bottom = panel.Lamps([CockpitKit.RedBand, DoorsLamp], 0.024f, 0.5f, 0.27f, lampSize);
        return new CabDials(panel.Inst.Build(),
            panel.Needle(face, speedR, 0.007f, 0.02f), panel.Marker(face, speedR, 0.02f),
            panel.Needle(cylinderAt, gaugeR, 0.006f, 0.016f), panel.Needle(pipeAt, gaugeR, 0.006f, 0.016f),
            [top[0], bottom[0], bottom[1], top[1]], full);
    }

    /// <summary>
    /// A flat slab: the convex outline <paramref name="zy"/> (z, y pairs) in the plane at <paramref name="x"/>, as thick as
    /// <paramref name="thick"/> across; with <paramref name="across"/> the outline is extruded across the vehicle (centred).
    /// </summary>
    private static void Slab(MeshScratch m, float x, float thick, (float Z, float Y)[] zy, Color colour, bool across = false)
    {
        var a = new Vector3[zy.Length];
        var b = new Vector3[zy.Length];
        float x0 = across ? -thick * 0.5f : x - thick * 0.5f, x1 = across ? thick * 0.5f : x + thick * 0.5f;
        for (int i = 0; i < zy.Length; i++)
        {
            a[i] = new Vector3(x0, zy[i].Y, zy[i].Z);
            b[i] = new Vector3(x1, zy[i].Y, zy[i].Z);
        }
        var colours = new Color[zy.Length];
        Array.Fill(colours, colour);
        m.Loft([a, b], colours, colour);
    }

    /// <summary>The head and tail lamps of an end: three white (the Swiss A), two red; an end with no cab gets tail lamps only.</summary>
    private static void Lamps(MeshScratch head, MeshScratch tail, RailVehicleSpec v, float tip, float s, bool cab)
    {
        var (foot, _, winLow, _, shoulder) = Bands(v);
        float w = v.Width * 0.5f;
        float y = Mathf.Max(foot + 0.35f, winLow - 0.4f);
        float lean = cab ? 0.3f * v.NoseRake * Mathf.Clamp((y - foot) / (winLow - foot), 0f, 1f) : 0f;
        float z = tip - s * lean + s * 0.02f;
        if (v.Kind is RailVehicleKind.OpenWagon or RailVehicleKind.ContainerFlat or RailVehicleKind.TankWagon)
        {
            y = v.Floor - 0.1f;
            z = tip + s * 0.02f;
        }
        foreach (float x in new[] { -1f, 1f })
        {
            if (cab) head.Box(new Vector3(x * (w - 0.42f), y, z), new Vector3(0.26f, 0.16f, 0.05f), HeadLamp);
            tail.Box(new Vector3(x * (w - 0.42f), y, z), new Vector3(0.2f, 0.14f, 0.06f), TailLamp);
        }
        if (cab)
        {
            float lean2 = 0.3f * v.NoseRake + WindscreenLean * v.NoseRake + 0.15f;
            head.Box(new Vector3(0, shoulder + 0.08f, tip - s * lean2 + s * 0.06f), new Vector3(0.26f, 0.14f, 0.05f), HeadLamp);
        }
    }

    // ---- running gear and roof ----------------------------------------------------------------

    /// <summary>A bogie at its pivot (origin, rail head): two side frames, the wheelsets on the rails, axle boxes and springs.</summary>
    private static ArrayMesh Bogie(RailVehicleSpec v)
    {
        var m = new MeshScratch();
        float g = v.Gauge * 0.5f, r = v.WheelRadius, wb = v.BogieWheelbase;
        bool powered = v.Powered > 0f;
        float frameX = g + 0.22f;
        foreach (float x in new[] { -frameX, frameX })
        {
            m.Box(new Vector3(x, r + 0.05f, 0), new Vector3(0.18f, 0.32f, wb + 0.9f), Frame);
            m.Box(new Vector3(x, r + 0.3f, 0), new Vector3(0.24f, 0.22f, 1.0f), Frame);   // the secondary spring's seat
            m.Tube(new Vector3(x, r + 0.4f, 0), new Vector3(x, Mathf.Min(v.Underframe, r + 0.75f), 0), 0.14f, Rubber, 8);   // the air spring
            for (int k = 0; k < v.BogieAxles; k++)
            {
                float z = (k - (v.BogieAxles - 1) * 0.5f) * wb / Mathf.Max(1, v.BogieAxles - 1);
                m.Box(new Vector3(x, r, z), new Vector3(0.26f, 0.26f, 0.32f), Steel);   // the axle box
                m.Tube(new Vector3(x, r + 0.13f, z), new Vector3(x, r + 0.3f, z), 0.07f, Steel, 6);   // its spring
            }
        }
        m.Box(new Vector3(0, r + 0.1f, 0), new Vector3(2f * frameX, 0.26f, 0.5f), Frame);   // the transom
        for (int k = 0; k < v.BogieAxles; k++)
        {
            float z = (k - (v.BogieAxles - 1) * 0.5f) * wb / Mathf.Max(1, v.BogieAxles - 1);
            m.Tube(new Vector3(-g - 0.05f, r, z), new Vector3(g + 0.05f, r, z), 0.08f, Steel, 6);   // the axle
            foreach (float x in new[] { -1f, 1f })
            {
                // the wheel on its rail: tread inside the rail head, a flange
                m.Tube(new Vector3(x * (g - 0.04f), r, z), new Vector3(x * (g + 0.09f), r, z), r, Steel, 14);
                m.Tube(new Vector3(x * (g - 0.06f), r, z), new Vector3(x * (g - 0.04f), r, z), r + 0.03f, Steel, 14);
            }
            if (powered)   // the traction motor hung on the axle
                m.Box(new Vector3(0, r + 0.05f, z + (z > 0 ? -0.5f : 0.5f)), new Vector3(1.0f, 0.5f, 0.55f), Frame);
        }
        return m.Build();
    }

    private static ArrayMesh LeverMesh()
    {
        var m = new MeshScratch();
        m.Box(new Vector3(0, 0.01f, 0), new Vector3(0.1f, 0.02f, 0.26f), Frame);   // its gate
        m.Tube(Vector3.Zero, new Vector3(0, 0.2f, 0), 0.015f, Lever, 6);
        m.Box(new Vector3(0, 0.22f, 0), new Vector3(0.14f, 0.05f, 0.05f), Knob);
        return m.Build();
    }

    private static ArrayMesh PantoBaseMesh()
    {
        var m = new MeshScratch();
        m.Box(new Vector3(0, -0.06f, -0.4f), new Vector3(1.1f, 0.08f, 1.3f), Steel);
        m.Tube(new Vector3(-0.45f, 0, 0), new Vector3(0.45f, 0, 0), 0.05f, Steel, 8);   // the hinge shaft
        return m.Build();
    }

    /// <summary>One arm along +Y from its root, <see cref="PantoArm"/> long (a node turns it).</summary>
    private static ArrayMesh ArmMesh(float radius)
    {
        var m = new MeshScratch();
        foreach (float x in new[] { -0.32f, 0.32f })
            m.Tube(new Vector3(x, 0, 0), new Vector3(x * 0.3f, PantoArm, 0), radius, ArmPaint, 6);
        return m.Build();
    }

    /// <summary>The collector head: the bow across the track with its carbon strips, horns at both ends.</summary>
    private static ArrayMesh PantoHeadMesh(bool narrow)
    {
        var m = new MeshScratch();
        float half = narrow ? 0.8f : 0.97f;   // the Swiss 1,450 mm bow, with its horns (standard gauge 1,950 mm overall)
        foreach (float z in new[] { -0.15f, 0.15f })
            m.Box(new Vector3(0, 0.04f, z), new Vector3(half * 1.5f, 0.05f, 0.06f), Frame);
        foreach (float x in new[] { -1f, 1f })
            m.Tube(new Vector3(x * half * 0.75f, 0.04f, 0), new Vector3(x * half, -0.12f, 0), 0.02f, ArmPaint, 4);
        m.Box(new Vector3(0, -0.03f, 0), new Vector3(0.3f, 0.06f, 0.36f), ArmPaint);
        return m.Build();
    }

    /// <summary>
    /// The pantograph's joints for a head <paramref name="height"/> metres above its hinge: the lower arm's angle back from
    /// upright and the knee, with two arms of <see cref="PantoArm"/>; the head stays over the hinge. Pure.
    /// </summary>
    public static (float LowerTilt, Vector2 Knee) PantoJoints(float height)
    {
        float d = Mathf.Clamp(height, 0.08f, 2f * PantoArm - 0.01f);
        // equal arms: the knee sits halfway up, out to the side by the rest of the arm
        float tilt = Mathf.Acos(Mathf.Clamp(d / (2f * PantoArm), -1f, 1f));
        var knee = new Vector2(-PantoArm * Mathf.Sin(tilt), PantoArm * Mathf.Cos(tilt));   // (z back, y up)
        return (tilt, knee);
    }

    /// <summary>The cheap far model: the body, its window band and roof as three boxes, in the livery.</summary>
    private static ArrayMesh Far(RailVehicleSpec v, float bodyFront, float bodyRear)
    {
        var m = new MeshScratch();
        float len = bodyFront - bodyRear, mid = (bodyFront + bodyRear) * 0.5f;
        var (foot, _, winLow, winHigh, _) = Bands(v);
        switch (v.Kind)
        {
            case RailVehicleKind.ContainerFlat:
                m.Box(new Vector3(0, (v.Underframe + v.Floor) * 0.5f, mid), new Vector3(v.Width, v.Floor - v.Underframe, len), v.Livery.Body);
                m.Box(new Vector3(0, v.Floor + 1.3f, mid), new Vector3(2.44f, 2.59f, len - 1f), ContainerPaints[v.Name.Length % ContainerPaints.Length]);
                break;
            case RailVehicleKind.OpenWagon:
            case RailVehicleKind.TankWagon:
                m.Box(new Vector3(0, (foot + v.Roof) * 0.5f, mid), new Vector3(v.Width, v.Roof - foot, len), v.Livery.Body);
                break;
            default:
                m.Box(new Vector3(0, (foot + v.Roof) * 0.5f, mid), new Vector3(v.Width, v.Roof - foot, len), v.Livery.Body);
                if (v.Kind != RailVehicleKind.Locomotive)
                    m.Box(new Vector3(0, (winLow + winHigh) * 0.5f, mid), new Vector3(v.Width + 0.02f, winHigh - winLow, len - 0.6f), v.Livery.Window);
                m.Box(new Vector3(0, v.Roof - 0.05f, mid), new Vector3(v.Width + 0.01f, 0.12f, len - 0.4f), v.Livery.Roof);
                break;
        }
        m.Box(new Vector3(0, v.WheelRadius, mid), new Vector3(v.Gauge + 0.3f, v.WheelRadius * 1.6f, len * 0.8f), Frame);
        return m.Build();
    }

    // ---- the model viewer ---------------------------------------------------------------------

    /// <summary>Every vehicle alone (pantographs raised, doors shut) and every consist on a straight track (#71).</summary>
    [Core.Showcase("Trains")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseTrains()
    {
        for (int i = 0; i < RollingStock.Vehicles.Length; i++)
        {
            int k = i;
            yield return (RollingStock.Vehicles[k].Name, () =>
            {
                var v = RollingStock.Vehicles[k];
                var rig = TrainCarRig.Create(k, flipped: false, bogieFront: true, bogieRear: true);
                rig.SetPantographs(v.Pantographs.Length > 0 ? WireHeight : 0f);
                rig.SetLamps(TrainCarRig.Lamp.Head, TrainCarRig.Lamp.Tail);
                return rig;
            });
        }
        for (int i = 0; i < RollingStock.Consists.Length; i++)
        {
            int k = i;
            yield return (RollingStock.Consists[k].Name, () => Straight(RollingStock.Consists[k]));
        }
        yield return ("Re 460 with its doors open and pantograph down", () =>
        {
            var rig = TrainCarRig.Create(2, false, true, true);
            rig.SetLamps(TrainCarRig.Lamp.Tail, TrainCarRig.Lamp.Head);
            return rig;
        });
        yield return ("RABe 523 end car, doors open", () =>
        {
            var rig = TrainCarRig.Create(0, false, true, true);
            rig.SetDoors(1f);
            rig.SetLamps(TrainCarRig.Lamp.Head, TrainCarRig.Lamp.Off);
            return rig;
        });
        // the cab's instruments alone (#2135): running under a limit, braking with the protection warning; and standing with
        // the doors open after an emergency stop the deadman made
        yield return ("RABe 523 cab dials, 118 km/h under 110, braking", () => TrainCarRig.DialsAlone(0,
            new CabReading(118f, 110f, CabReading.CylinderBarOf(0.45f), CabReading.PipeBarOf(0.45f, false), CabLamp.Protection)));
        yield return ("Re 460 cab dials, standing in emergency, doors open", () => TrainCarRig.DialsAlone(2,
            new CabReading(0f, 80f, CabReading.CylinderBarOf(1f), CabReading.PipeBarOf(1f, true),
                CabLamp.Deadman | CabLamp.Doors | CabLamp.Emergency)));
    }

    /// <summary>A whole consist on a straight track, its head at the origin running -Z (node space).</summary>
    public static Node3D Straight(ConsistSpec consist)
    {
        var root = new Node3D { Name = "Consist" };
        var places = RollingStock.Layout(consist);
        var open = TrainInterior.OpenEnds(consist);
        float length = RollingStock.Length(consist);
        for (int i = 0; i < places.Length; i++)
        {
            var p = places[i];
            var rig = TrainCarRig.Create(p.Vehicle, p.Flipped, p.BogieFront, p.BogieRear);
            rig.SetGangways(open[i].Front, open[i].Rear);
            rig.Position = new Vector3(0, 0, p.Mid - length * 0.5f);
            rig.SetPantographs(RollingStock.Vehicles[p.Vehicle].Pantographs.Length > 0 ? WireHeight : 0f);
            rig.SetLamps(i == 0 ? TrainCarRig.Lamp.Head : TrainCarRig.Lamp.Off, i == places.Length - 1 ? TrainCarRig.Lamp.Tail : TrainCarRig.Lamp.Off);
            root.AddChild(rig);
        }
        return root;
    }
}
