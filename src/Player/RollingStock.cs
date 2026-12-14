using Godot;

namespace UnitSport.Player;

/// <summary>What a rail vehicle is, for its model and its running gear (#71).</summary>
public enum RailVehicleKind : byte
{
    /// <summary>A car of a multiple unit (FLIRT, the metre-gauge unit): body and passengers, maybe a cab and motors.</summary>
    UnitCar,
    /// <summary>A locomotive: a cab at each end, machinery inside, no passengers.</summary>
    Locomotive,
    /// <summary>A passenger coach; with <see cref="RailVehicleSpec.CabFront"/> a control car (a push-pull set's far end).</summary>
    Coach,
    /// <summary>An open high-sided wagon (Eanos): its load seen from above.</summary>
    OpenWagon,
    /// <summary>A container flat (Sgns) with its boxes.</summary>
    ContainerFlat,
    /// <summary>A tank wagon (Zacns).</summary>
    TankWagon,
}

/// <summary>The colours a vehicle is painted in: operator colours only, never a name or a logo.</summary>
public readonly record struct RailLivery(Color Body, Color Band, Color Window, Color Roof, Color Skirt, Color Door, Color Front);

/// <summary>A pair of doors (one each side) <c>At</c> metres behind the vehicle's front, <c>Width</c> wide (both leaves together).</summary>
public readonly record struct RailDoor(float At, float Width);

/// <summary>
/// One rail vehicle's figures (#71). Lengths are over the buffers or couplers, measured from the vehicle's front (its
/// cab end, if it has one): <see cref="PivotFront"/> and <see cref="PivotRear"/> are its bogie centres, where it sits on the
/// track. An articulated car sits on a Jakobs bogie shared with its neighbour, at its very end (the pivot is 0 or the length).
/// </summary>
public sealed record RailVehicleSpec
{
    public required string Name { get; init; }
    public required RailVehicleKind Kind { get; init; }
    public required float Length { get; init; }
    public required float PivotFront { get; init; }
    public required float PivotRear { get; init; }
    public float Width { get; init; } = 2.9f;
    /// <summary>The roof's top over the rail head (m), without what stands on it.</summary>
    public float Roof { get; init; } = 3.9f;
    /// <summary>The floor at the doors over the rail head (m): a low-floor unit's 0.57, a coach's 1.24.</summary>
    public float Floor { get; init; } = 1.1f;
    /// <summary>The underframe's bottom over the rail head (m): the body's skirt starts there.</summary>
    public float Underframe { get; init; } = 0.95f;
    public float WheelRadius { get; init; } = 0.46f;
    /// <summary>Axles a bogie (2; a freight loco's or a wagon's too).</summary>
    public int BogieAxles { get; init; } = 2;
    /// <summary>The axle spacing in a bogie (m).</summary>
    public float BogieWheelbase { get; init; } = 2.6f;
    public float Gauge { get; init; } = 1.435f;
    public bool CabFront { get; init; }
    public bool CabRear { get; init; }
    /// <summary>Metres behind the front of each pantograph's foot on the roof.</summary>
    public float[] Pantographs { get; init; } = [];
    public RailDoor[] Doors { get; init; } = [];
    public required RailLivery Livery { get; init; }
    /// <summary>Tare mass (t), and the mass loaded as it runs in the consist (t): wagons are loaded.</summary>
    public float MassT { get; init; }
    /// <summary>The share of its axles that are powered (0 a coach or wagon, 1 a loco).</summary>
    public float Powered { get; init; }
    /// <summary>How the nose is shaped: 0 flat (a Re 420, a wagon), up to 1 raked (the Re 460, the FLIRT).</summary>
    public float NoseRake { get; init; }

    public float PivotSpan => PivotRear - PivotFront;
    public bool HasCab => CabFront || CabRear;
}

/// <summary>A vehicle as it runs in a consist: turned round (<c>Flipped</c>) its front faces the back of the train.</summary>
public readonly record struct ConsistSlot(int Vehicle, bool Flipped = false, bool Articulated = false);

/// <summary>
/// A train as it runs (#71): its vehicles from the front, the gauge it needs, and the figures the driven train runs on
/// (power, starting force, top speed, brakes). <see cref="ConsistSlot.Articulated"/> joins a vehicle to the one ahead on a
/// shared bogie (no gap, no buffers between).
/// </summary>
public sealed record ConsistSpec
{
    public required string Name { get; init; }
    public required ConsistSlot[] Slots { get; init; }
    public bool MetreGauge { get; init; }
    /// <summary>Can climb a rack railway (its rack pinion); else it keeps to adhesion lines.</summary>
    public bool Rack { get; init; }
    public float PowerKw { get; init; }
    public float StartForceKn { get; init; }
    /// <summary>On the rack: the pinions' force (kN), and the speed limit there (km/h).</summary>
    public float RackForceKn { get; init; }
    public float RackKmh { get; init; }
    public float TopKmh { get; init; }
    /// <summary>Electric (regenerative) braking force at the wheel (kN), 0 none.</summary>
    public float ElectricBrakeKn { get; init; }
    /// <summary>Air brakes in the goods setting (G: slow to build up, a long train) rather than passenger (P).</summary>
    public bool GoodsBrake { get; init; }
    /// <summary>The service brake's full deceleration (m/s²), from the brake percentage.</summary>
    public float BrakeDecel { get; init; } = 1.0f;
}

/// <summary>Where one vehicle of a consist sits on the track: its pivot midpoint <c>Mid</c> metres behind the train's front.</summary>
public readonly record struct CarPlace(int Vehicle, float Mid, float Half, bool Flipped, bool BogieFront, bool BogieRear, float Front, float Length);

/// <summary>
/// Swiss rolling stock (#71): a few real trains with their published figures, for the driven train and the AI trains. Each
/// entry comments where its numbers come from and what is assumed. <b>Append-only</b>: a consist's index goes over the wire.
/// </summary>
public static class RollingStock
{
    // SBB colours: the red, a white, the anthracite window band, the grey roof
    private static readonly Color SbbRed = new(0.80f, 0.06f, 0.08f);
    private static readonly Color White = new(0.94f, 0.94f, 0.93f);
    private static readonly Color Anthracite = new(0.16f, 0.17f, 0.19f);
    private static readonly Color RoofGrey = new(0.48f, 0.49f, 0.50f);
    private static readonly Color Underframe = new(0.12f, 0.12f, 0.13f);
    private static readonly Color MgbRed = new(0.70f, 0.08f, 0.10f);
    private static readonly Color Silver = new(0.72f, 0.73f, 0.74f);

    private static readonly RailLivery SbbRegional = new(White, SbbRed, Anthracite, RoofGrey, Underframe, SbbRed, SbbRed);
    private static readonly RailLivery SbbLoco = new(SbbRed, SbbRed, Anthracite, RoofGrey, Underframe, SbbRed, SbbRed);
    private static readonly RailLivery SbbCoach = new(White, Anthracite, Anthracite, RoofGrey, Underframe, SbbRed, SbbRed);
    private static readonly RailLivery Mgb = new(MgbRed, Silver, Anthracite, RoofGrey, Underframe, Silver, MgbRed);
    private static readonly RailLivery Wagon = new(new Color(0.36f, 0.24f, 0.17f), new Color(0.30f, 0.20f, 0.14f), Anthracite, RoofGrey, Underframe, Underframe, Underframe);
    private static readonly RailLivery Flat = new(new Color(0.22f, 0.23f, 0.24f), new Color(0.85f, 0.45f, 0.10f), Anthracite, RoofGrey, Underframe, Underframe, Underframe);
    private static readonly RailLivery Tank = new(new Color(0.85f, 0.85f, 0.83f), new Color(0.95f, 0.62f, 0.10f), Anthracite, RoofGrey, Underframe, Underframe, Underframe);

    /// <summary>Every vehicle, by index (append-only).</summary>
    public static readonly RailVehicleSpec[] Vehicles =
    [
        // 0, 1: SBB RABe 523 FLIRT (Stadler), 4 cars, 74.1 m, 2.88 m wide, 4.185 m high, floor 573 mm, 160 km/h. The car
        // lengths (21.55 end, 15.5 middle) and the motor bogie 3.0 m from the nose are assumed from the drawings' proportions.
        new()
        {
            Name = "RABe 523 end car", Kind = RailVehicleKind.UnitCar, Length = 21.55f, PivotFront = 3.0f, PivotRear = 21.55f,
            Width = 2.88f, Roof = 4.05f, Floor = 0.57f, Underframe = 0.45f, WheelRadius = 0.43f, CabFront = true,
            Doors = [new(15.6f, 1.3f)], Livery = SbbRegional, MassT = 34f, Powered = 0.5f, NoseRake = 0.8f,
        },
        new()
        {
            Name = "RABe 523 middle car", Kind = RailVehicleKind.UnitCar, Length = 15.5f, PivotFront = 0f, PivotRear = 15.5f,
            Width = 2.88f, Roof = 4.05f, Floor = 0.57f, Underframe = 0.45f, WheelRadius = 0.43f,
            Pantographs = [7.75f], Doors = [new(5.0f, 1.3f)], Livery = SbbRegional, MassT = 26f,
        },
        // 2: SBB Re 460 (SLM/ABB 1991-96): 18.5 m over buffers, 2.97 m wide, 84 t, 6,100 kW, 300 kN, 230 km/h (200 in
        // service), bogie pivots 11.0 m apart, wheels 1,100 mm. Two single-arm pantographs.
        new()
        {
            Name = "Re 460", Kind = RailVehicleKind.Locomotive, Length = 18.5f, PivotFront = 3.75f, PivotRear = 14.75f,
            Width = 2.97f, Roof = 3.95f, Floor = 1.35f, Underframe = 1.0f, WheelRadius = 0.55f, BogieWheelbase = 2.8f,
            CabFront = true, CabRear = true, Pantographs = [5.2f, 13.3f], Livery = SbbLoco, MassT = 84f, Powered = 1f, NoseRake = 1f,
        },
        // 3, 4: SBB EW IV coach and its Bt control car: 26.8 m over buffers, 2.825 m wide, pivots 19.0 m apart, 200 km/h,
        // ~46 t (2nd class B 43 t, assumed 46 with the Bt's cab). Plug doors at both ends, one leaf a side.
        new()
        {
            Name = "EW IV coach", Kind = RailVehicleKind.Coach, Length = 26.8f, PivotFront = 3.9f, PivotRear = 22.9f,
            Width = 2.825f, Roof = 4.0f, Floor = 1.24f, Underframe = 1.0f, Doors = [new(1.7f, 0.9f), new(25.1f, 0.9f)],
            Livery = SbbCoach, MassT = 45f,
        },
        new()
        {
            Name = "EW IV Bt control car", Kind = RailVehicleKind.Coach, Length = 26.8f, PivotFront = 3.9f, PivotRear = 22.9f,
            Width = 2.825f, Roof = 4.0f, Floor = 1.24f, Underframe = 1.0f, CabFront = true, Doors = [new(4.4f, 0.9f), new(25.1f, 0.9f)],
            Livery = SbbCoach with { Front = SbbRed }, MassT = 47f, NoseRake = 0.25f,
        },
        // 5: SBB Cargo Re 420 (Re 4/4 II, SLM/BBC 1964-85): 15.41 m, 80 t, 4,700 kW, 255 kN, 140 km/h, pivots 7.9 m apart,
        // wheels 1,260 mm. Two pantographs.
        new()
        {
            Name = "Re 420", Kind = RailVehicleKind.Locomotive, Length = 15.41f, PivotFront = 3.75f, PivotRear = 11.65f,
            Width = 2.97f, Roof = 3.85f, Floor = 1.35f, Underframe = 1.05f, WheelRadius = 0.63f, BogieWheelbase = 2.6f,
            CabFront = true, CabRear = true, Pantographs = [4.0f, 11.4f], Livery = SbbLoco, MassT = 80f, Powered = 1f,
        },
        // 6: Eanos open high-sided wagon: 15.74 m over buffers, pivots 10.86 m apart, 22 t tare; loaded with scrap or gravel,
        // assumed 60 t as it runs.
        new()
        {
            Name = "Eanos open wagon", Kind = RailVehicleKind.OpenWagon, Length = 15.74f, PivotFront = 2.44f, PivotRear = 13.3f,
            Width = 2.9f, Roof = 3.4f, Floor = 1.25f, Underframe = 0.95f, WheelRadius = 0.46f, BogieWheelbase = 1.8f,
            Livery = Wagon, MassT = 60f,
        },
        // 7: Sgns container flat: 19.74 m over buffers, pivots 14.2 m apart, 19 t tare, three 20 ft boxes (assumed 55 t loaded)
        new()
        {
            Name = "Sgns container flat", Kind = RailVehicleKind.ContainerFlat, Length = 19.74f, PivotFront = 2.77f, PivotRear = 16.97f,
            Width = 2.75f, Roof = 3.75f, Floor = 1.16f, Underframe = 0.95f, WheelRadius = 0.46f, BogieWheelbase = 1.8f,
            Livery = Flat, MassT = 55f,
        },
        // 8: Zacns tank wagon (mineral oil): 16.54 m over buffers, pivots 11.5 m apart (assumed), ~23 t tare, 65 t loaded
        new()
        {
            Name = "Zacns tank wagon", Kind = RailVehicleKind.TankWagon, Length = 16.54f, PivotFront = 2.52f, PivotRear = 14.02f,
            Width = 3.0f, Roof = 4.1f, Floor = 1.2f, Underframe = 0.95f, WheelRadius = 0.46f, BogieWheelbase = 1.8f,
            Livery = Tank, MassT = 65f,
        },
        // 9, 10: a metre-gauge low-floor unit in the MGB style (Stadler "Komet" ABeh 4/8, 2.65 m wide): 3 cars on 4 bogies,
        // ~54 m, 1,000 kW, rack-capable (Abt). Car lengths and the mass (~100 t) are assumed.
        new()
        {
            Name = "Metre-gauge end car", Kind = RailVehicleKind.UnitCar, Length = 19.0f, PivotFront = 2.8f, PivotRear = 19.0f,
            Width = 2.65f, Roof = 3.7f, Floor = 0.6f, Underframe = 0.45f, WheelRadius = 0.37f, BogieWheelbase = 2.2f,
            Gauge = 1.0f, CabFront = true, Doors = [new(13.5f, 1.2f)], Livery = Mgb, MassT = 36f, Powered = 0.5f, NoseRake = 0.6f,
        },
        new()
        {
            Name = "Metre-gauge middle car", Kind = RailVehicleKind.UnitCar, Length = 16.0f, PivotFront = 0f, PivotRear = 16.0f,
            Width = 2.65f, Roof = 3.7f, Floor = 0.6f, Underframe = 0.45f, WheelRadius = 0.37f, BogieWheelbase = 2.2f,
            Gauge = 1.0f, Pantographs = [8.0f], Doors = [new(4.5f, 1.2f), new(11.5f, 1.2f)], Livery = Mgb, MassT = 28f,
        },
        // 11: the FLIRT's other middle car, without a pantograph (the 4-car unit runs on one)
        new()
        {
            Name = "RABe 523 middle car (no pantograph)", Kind = RailVehicleKind.UnitCar, Length = 15.5f, PivotFront = 0f, PivotRear = 15.5f,
            Width = 2.88f, Roof = 4.05f, Floor = 0.57f, Underframe = 0.45f, WheelRadius = 0.43f,
            Doors = [new(10.5f, 1.3f)], Livery = SbbRegional, MassT = 26f,
        },
    ];

    public const int Flirt = 0, InterCity = 1, MetreGauge = 2, Freight = 3;

    /// <summary>Every consist, by index (append-only: it goes over the wire).</summary>
    public static readonly ConsistSpec[] Consists =
    [
        new()
        {
            Name = "SBB regional (RABe 523 FLIRT)",
            Slots = [new(0), new(1, Articulated: true), new(11, Articulated: true), new(0, Flipped: true, Articulated: true)],
            PowerKw = 2600f, StartForceKn = 200f, TopKmh = 160f, ElectricBrakeKn = 160f, BrakeDecel = 1.1f,
        },
        new()
        {
            Name = "SBB InterCity (Re 460 and EW IV)",
            Slots = [new(2), new(3), new(3), new(3), new(3), new(4, Flipped: true)],
            PowerKw = 6100f, StartForceKn = 300f, TopKmh = 200f, ElectricBrakeKn = 150f, BrakeDecel = 1.0f,
        },
        new()
        {
            Name = "Metre gauge (MGB style)", MetreGauge = true, Rack = true,
            Slots = [new(9), new(10, Articulated: true), new(9, Flipped: true, Articulated: true)],
            PowerKw = 1000f, StartForceKn = 180f, RackForceKn = 240f, RackKmh = 35f, TopKmh = 65f, ElectricBrakeKn = 120f, BrakeDecel = 1.0f,
        },
        new()
        {
            Name = "SBB Cargo freight (Re 420 and wagons)", GoodsBrake = true,
            Slots = [new(5), new(6), new(6), new(7), new(7), new(8), new(8)],
            PowerKw = 4700f, StartForceKn = 255f, TopKmh = 100f, ElectricBrakeKn = 120f, BrakeDecel = 0.6f,
        },
    ];

    /// <summary>
    /// Where each vehicle of <paramref name="consist"/> sits: its pivot midpoint behind the train's front, half its pivot span,
    /// whether it is turned round, and which of its pivots draws a bogie (a shared Jakobs bogie is drawn by the car ahead). The
    /// front and rear are as the train runs.
    /// </summary>
    public static CarPlace[] Layout(ConsistSpec consist)
    {
        var places = new CarPlace[consist.Slots.Length];
        float front = 0f;
        for (int i = 0; i < places.Length; i++)
        {
            var slot = consist.Slots[i];
            var v = Vehicles[slot.Vehicle];
            // as the train runs: a turned vehicle's rear pivot is now its front one
            float pf = slot.Flipped ? v.Length - v.PivotRear : v.PivotFront;
            float pr = slot.Flipped ? v.Length - v.PivotFront : v.PivotRear;
            bool sharedFront = slot.Articulated && i > 0;
            places[i] = new CarPlace(slot.Vehicle, front + (pf + pr) * 0.5f, (pr - pf) * 0.5f, slot.Flipped,
                BogieFront: !sharedFront, BogieRear: true, Front: front, Length: v.Length);
            front += v.Length;
        }
        return places;
    }

    /// <summary>
    /// The same train driven from its other end (#2135): the slots in the other order, each vehicle turned round, a shared
    /// (Jakobs) joint still shared by the same two cars. Its figures (power, brakes, mass) are the train's. Pure: tier 0.
    /// </summary>
    public static ConsistSpec Reversed(ConsistSpec consist)
    {
        var old = consist.Slots;
        int n = old.Length;
        var slots = new ConsistSlot[n];
        for (int j = 0; j < n; j++)
        {
            var s = old[n - 1 - j];
            // the joint ahead of new car j is the one behind it before: shared if the car behind it shared it
            slots[j] = new ConsistSlot(s.Vehicle, !s.Flipped, j > 0 && old[n - j].Articulated);
        }
        return consist with { Slots = slots };
    }

    private static ConsistSpec[]? _reversed;

    /// <summary>Consist <paramref name="consist"/> as it runs: from its first slot's end, or <paramref name="reversed"/> from its last's.</summary>
    public static ConsistSpec Spec(int consist, bool reversed)
    {
        int i = Math.Clamp(consist, 0, Consists.Length - 1);
        if (!reversed) return Consists[i];
        _reversed ??= Consists.Select(Reversed).ToArray();
        return _reversed[i];
    }

    /// <summary>Whether the train's leading end (as it runs) has a cab to drive it from.</summary>
    public static bool CabAtFront(ConsistSpec consist) =>
        consist.Slots[0] is var s && (s.Flipped ? Vehicles[s.Vehicle].CabRear : Vehicles[s.Vehicle].CabFront);

    /// <summary>Whether its far end has one too (a unit's other cab, a push-pull set's control car; never a goods train's last wagon).</summary>
    public static bool CabAtRear(ConsistSpec consist) =>
        consist.Slots[^1] is var s && (s.Flipped ? Vehicles[s.Vehicle].CabFront : Vehicles[s.Vehicle].CabRear);
    /// <summary>The top speed of the consists <see cref="Vehicles"/>[<paramref name="vehicle"/>] runs in (km/h; 120 in none), for its cab's speedometer (#2135).</summary>
    public static float CabTopKmh(int vehicle)
    {
        float top = 0f;
        foreach (var c in Consists)
            foreach (var s in c.Slots)
                if (s.Vehicle == vehicle) top = Mathf.Max(top, c.TopKmh);
        return top > 0f ? top : 120f;
    }

    /// <summary>A cab speedometer's full scale (km/h): a little past the top speed, the next 20 km/h over 110 % of it.</summary>
    public static float SpeedoKmh(float topKmh) => Mathf.Ceil(topKmh * 1.1f / 20f - 0.01f) * 20f;

    /// <summary>The train's whole length (m), front to rear.</summary>
    public static float Length(ConsistSpec consist)
    {
        float sum = 0f;
        foreach (var s in consist.Slots) sum += Vehicles[s.Vehicle].Length;
        return sum;
    }

    /// <summary>The train's mass as it runs (t).</summary>
    public static float MassT(ConsistSpec consist)
    {
        float sum = 0f;
        foreach (var s in consist.Slots) sum += Vehicles[s.Vehicle].MassT;
        return sum;
    }

    /// <summary>
    /// A consist for an AI train on a track: the metre-gauge unit on metre gauge and racks, else the regional unit (half),
    /// the InterCity (a quarter) or a goods train, drawn from <paramref name="roll"/> in [0, 1).
    /// </summary>
    public static int ForTrack(bool metreGauge, bool rack, double roll) =>
        metreGauge || rack ? MetreGauge : roll < 0.5 ? Flirt : roll < 0.75 ? InterCity : Freight;
}
