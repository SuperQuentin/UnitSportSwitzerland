using Godot;

namespace UnitSport.Player;

/// <summary>A passenger seat in a rail vehicle's saloon (#2135): its station (m behind the vehicle's front), authored x (+ the vehicle's left), which way it faces, and whether it is by the window.</summary>
public readonly record struct SaloonSeat(float At, float X, bool FacingBack, bool Window);

/// <summary>A pole to steady on: its station and authored x.</summary>
public readonly record struct SaloonPole(float At, float X);

/// <summary>
/// The walkable inside of a passenger rail vehicle (#2135), in its own stations (metres behind its front) and authored x: the
/// numbers its hollow model (<c>Avatar/TrainSaloon</c>), its deck and its seats are all built from, so they never drift apart.
/// </summary>
public sealed record SaloonLayout
{
    public required RailVehicleSpec Spec { get; init; }
    /// <summary>Half the width outside, and inside the walls.</summary>
    public required float Half { get; init; }
    public required float Inner { get; init; }
    /// <summary>The body's ends (its buffers or the joint stand off them).</summary>
    public required float BodyFront { get; init; }
    public required float BodyRear { get; init; }
    /// <summary>The saloon: behind the front cab's bulkhead (or the body's front) to the rear cab's (or the body's rear).</summary>
    public required float From { get; init; }
    public required float To { get; init; }
    public required float Floor { get; init; }
    public required float Ceiling { get; init; }
    public required float WinLow { get; init; }
    public required float WinHigh { get; init; }
    /// <summary>The way through a gangway between two cars: its width and the height of its top over the rail head.</summary>
    public required float PassageWidth { get; init; }
    public required float PassageTop { get; init; }
    /// <summary>Whether each end (0 the vehicle's front, 1 its rear) can open into a neighbour: a passenger end with no cab.</summary>
    public required bool[] GangwayEnd { get; init; }
    /// <summary>Where the gangway's joint is at each end: the coupling plane or the shared bogie's pivot (the vehicle's own ends).</summary>
    public required float[] JointAt { get; init; }
    /// <summary>Half the aisle's width between the seats.</summary>
    public required float AisleHalf { get; init; }
    public required SaloonSeat[] Seats { get; init; }
    public required SaloonPole[] Poles { get; init; }

    /// <summary>The seat's hip over the rail head, its floor and its back's lean.</summary>
    public float HipY => Floor + 0.48f;
    public const float Recline = 0.2f;
}

/// <summary>
/// Walking aboard a driven train (#2135, <c>docs/notes/vehicles/driven-trains.md</c>): which rail vehicles have a saloon, its
/// layout, which joints of a consist are gangways, and the seats numbered across the whole train. Pure: tier 0
/// (<c>TrainInteriorTests</c>).
/// </summary>
public static class TrainInterior
{
    /// <summary>A cab end's length (m), the body's stand-off from its buffers and from an articulated joint, the walls' thickness.</summary>
    public const float CabLength = 2.3f, EndGap = 0.45f, JointGap = 0.25f, Wall = 0.08f;

    /// <summary>A bay of two facing rows (m), and how far a door's vestibule keeps seats away from its opening.</summary>
    public const float BayLength = 1.85f, Vestibule = 0.75f;

    /// <summary>The heights of a body's bands over the rail head: skirt foot, belt line, window bottom and top, shoulder.</summary>
    public static (float Foot, float Belt, float WinLow, float WinHigh, float Shoulder) Bands(RailVehicleSpec v)
    {
        float foot = v.Underframe;
        float winLow = v.Kind == RailVehicleKind.Locomotive ? v.Floor + 1.05f : v.Floor + 0.85f;
        float winHigh = Mathf.Min(v.Roof - 0.45f, winLow + (v.Kind == RailVehicleKind.Locomotive ? 0.75f : 1.05f));
        return (foot, winLow - 0.28f, winLow, winHigh, v.Roof - 0.22f);
    }

    /// <summary>A vehicle people ride in: a unit's car or a coach (a loco and the wagons are not walked about in).</summary>
    public static bool Walkable(RailVehicleSpec v) => v.Kind is RailVehicleKind.UnitCar or RailVehicleKind.Coach;

    /// <summary>Whether a unit car's end sits on a shared (Jakobs) bogie.</summary>
    public static bool ArticulatedFront(RailVehicleSpec v) => v.Kind == RailVehicleKind.UnitCar && v.PivotFront <= 0.01f;
    public static bool ArticulatedRear(RailVehicleSpec v) => v.Kind == RailVehicleKind.UnitCar && v.PivotRear >= v.Length - 0.01f;

    private static readonly Dictionary<int, SaloonLayout?> _layouts = new();

    /// <summary>The saloon of <see cref="RollingStock.Vehicles"/>[<paramref name="vehicle"/>], or null where nobody walks about.</summary>
    public static SaloonLayout? Of(int vehicle)
    {
        if (_layouts.TryGetValue(vehicle, out var known)) return known;
        var v = RollingStock.Vehicles[vehicle];
        return _layouts[vehicle] = Walkable(v) ? Build(v) : null;
    }

    private static SaloonLayout Build(RailVehicleSpec v)
    {
        var (_, _, winLow, winHigh, shoulder) = Bands(v);
        bool artFront = ArticulatedFront(v), artRear = ArticulatedRear(v);
        float bodyFront = artFront ? JointGap : EndGap;
        float bodyRear = v.Length - (artRear ? JointGap : EndGap);
        float from = v.CabFront ? bodyFront + CabLength : bodyFront;
        float to = v.CabRear ? bodyRear - CabLength : bodyRear;
        float half = v.Width * 0.5f, inner = half - Wall;
        float ceiling = Mathf.Min(shoulder - 0.05f, v.Floor + 2.35f);
        bool unit = v.Kind == RailVehicleKind.UnitCar;
        float passage = unit ? (v.Gauge < 1.2f ? 1.1f : 1.3f) : 0.95f;
        float passageTop = Mathf.Min(ceiling - 0.1f, v.Floor + 2.0f);
        // two seats each side, the window one 0.25 m in from the lining, the aisle one 0.46 m further in
        const float window = 0.25f, aisle = 0.71f;
        float aisleHalf = inner - aisle - 0.23f;

        // the seats: bays of two facing rows between the doors' vestibules and the ends, a single row in what is left
        var free = new List<(float A, float B)> { (from + 0.1f, to - 0.1f) };
        foreach (var d in v.Doors)
        {
            float c0 = d.At - d.Width * 0.5f - Vestibule, c1 = d.At + d.Width * 0.5f + Vestibule;
            var next = new List<(float, float)>();
            foreach (var (a, b) in free)
            {
                if (c1 <= a || c0 >= b) { next.Add((a, b)); continue; }
                if (c0 > a) next.Add((a, c0));
                if (c1 < b) next.Add((c1, b));
            }
            free = next;
        }
        var seats = new List<SaloonSeat>();
        void Row(float at, bool back)
        {
            foreach (float side in new[] { 1f, -1f })
            {
                seats.Add(new SaloonSeat(at, side * (inner - window), back, Window: true));
                seats.Add(new SaloonSeat(at, side * (inner - aisle), back, Window: false));
            }
        }
        foreach (var (a0, b) in free.OrderBy(f => f.A))
        {
            float a = a0;
            while (a + BayLength <= b)
            {
                Row(a + 0.3f, back: true);
                Row(a + BayLength - 0.3f, back: false);
                a += BayLength;
            }
            if (b - a >= 0.85f) Row(a + 0.55f, back: false);
        }

        // a pole either side of the aisle at each end of every vestibule
        var poles = new List<SaloonPole>();
        foreach (var d in v.Doors)
            foreach (float e in new[] { -1f, 1f })
            {
                float at = d.At + e * (d.Width * 0.5f + Vestibule - 0.1f);
                if (at < from + 0.2f || at > to - 0.2f) continue;
                foreach (float side in new[] { 1f, -1f }) poles.Add(new SaloonPole(at, side * (aisleHalf - 0.04f)));
            }

        return new SaloonLayout
        {
            Spec = v, Half = half, Inner = inner, BodyFront = bodyFront, BodyRear = bodyRear, From = from, To = to,
            Floor = v.Floor, Ceiling = ceiling, WinLow = winLow, WinHigh = winHigh, PassageWidth = passage, PassageTop = passageTop,
            GangwayEnd = [!v.CabFront, !v.CabRear],
            JointAt = [0f, v.Length],
            AisleHalf = aisleHalf, Seats = seats.ToArray(), Poles = poles.ToArray(),
        };
    }

    /// <summary>
    /// Which ends of each car of <paramref name="consist"/> open into a gangway to its neighbour, in the vehicle's own ends
    /// (front, rear: a turned car's front faces the train's rear). A joint is a gangway where both cars have a saloon and
    /// neither end there is a cab: a unit's articulated joints, an InterCity's coaches to each other; never into a loco,
    /// never between wagons.
    /// </summary>
    public static (bool Front, bool Rear)[] OpenEnds(ConsistSpec consist)
    {
        int n = consist.Slots.Length;
        var open = new (bool, bool)[n];
        for (int k = 0; k + 1 < n; k++)
        {
            var a = consist.Slots[k];
            var b = consist.Slots[k + 1];
            if (Of(a.Vehicle) is not { } la || Of(b.Vehicle) is not { } lb) continue;
            // the end of car k behind it as the train runs, and the end of car k + 1 ahead of it
            int endA = a.Flipped ? 0 : 1, endB = b.Flipped ? 1 : 0;
            if (!la.GangwayEnd[endA] || !lb.GangwayEnd[endB]) continue;
            open[k] = endA == 0 ? (true, open[k].Item2) : (open[k].Item1, true);
            open[k + 1] = endB == 0 ? (true, open[k + 1].Item2) : (open[k + 1].Item1, true);
        }
        return open;
    }

    /// <summary>The first passenger seat's index of each car of <paramref name="consist"/> (seat 0 is the driver's), and the count.</summary>
    public static (int[] First, int Count) SeatIndices(ConsistSpec consist)
    {
        var first = new int[consist.Slots.Length];
        int next = 1;
        for (int k = 0; k < first.Length; k++)
        {
            first[k] = next;
            next += Of(consist.Slots[k].Vehicle)?.Seats.Length ?? 0;
        }
        return (first, next);
    }

    /// <summary>
    /// Seat <paramref name="seat"/> of <paramref name="from"/> in the same train driven from its other end (<paramref name="to"/>,
    /// <see cref="RollingStock.Reversed"/>): the same seat of the same car, numbered from the other end. The driver's seat
    /// stays the driver's (the other cab's). -1 for none.
    /// </summary>
    public static int Turned(int seat, ConsistSpec from, ConsistSpec to)
    {
        if (seat == 0) return 0;
        int n = from.Slots.Length;
        if (to.Slots.Length != n || seat < 0) return -1;
        var (a, count) = SeatIndices(from);
        if (seat >= count) return -1;
        var (b, _) = SeatIndices(to);
        for (int k = n - 1; k >= 0; k--)
            if (seat >= a[k]) return b[n - 1 - k] + (seat - a[k]);
        return -1;
    }

    /// <summary>The car a passenger seat of <paramref name="consist"/> is in, or -1 (the driver's seat is car 0's).</summary>
    public static int CarOf(int seat, ConsistSpec consist)
    {
        if (seat == 0) return 0;
        var (first, count) = SeatIndices(consist);
        if (seat < 0 || seat >= count) return -1;
        for (int k = first.Length - 1; k >= 0; k--) if (seat >= first[k]) return k;
        return -1;
    }
}
