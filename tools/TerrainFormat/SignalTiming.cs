namespace UnitSport.Terrain.Format;

/// <summary>
/// The timing rules a signal plan is built under (#2231): a column of the <see cref="RulesProfile"/>. The intervals are built into
/// <c>SGNL</c>, so a reader never needs these; <see cref="Swiss"/> holds the values <see cref="SignalPlan"/> always used (sources in
/// <c>docs/notes/tools/traffic-signals.md</c>), <see cref="Ontario"/> those of the Ontario Traffic Manual Book 12 (July 2024; page
/// numbers printed in the book).
/// </summary>
public sealed record SignalTiming
{
    /// <summary>A car group's amber by its approach's limit (km/h).</summary>
    public required Func<float, float> CarAmber { get; init; }
    /// <summary>A turn arrow's amber, by its approach's limit.</summary>
    public required Func<float, float> ArrowAmber { get; init; }
    /// <summary>The red and amber together before a car group's green; 0 for none.</summary>
    public required float RedAmberCar { get; init; }
    public required float RedAmberBike { get; init; }
    public required float YellowBike { get; init; }
    /// <summary>The shortest car green.</summary>
    public required float MinGreen { get; init; }
    /// <summary>The interval after a car group's amber before a conflicting green (with a red-amber, that red-amber runs in it).</summary>
    public required Func<SignalPlan, int, float> AllRedAfterCar { get; init; }
    /// <summary>The same after a turn arrow's or a walkers' clearance.</summary>
    public required float AllRedAfterArrow { get; init; }
    /// <summary>The all-red the bikes' lead keeps (<see cref="SignalPlan.BikeLead"/>).</summary>
    public required float AllRed { get; init; }
    /// <summary>Walking speed (m/s) for the walkers' clearance and the turns that wait for them.</summary>
    public required float WalkSpeed { get; init; }
    /// <summary>The walkers' clearance (s) for a crossing (m).</summary>
    public required Func<float, float> PedestrianClearance { get; init; }
    /// <summary>The walkers' clearance shows a flashing hand (<see cref="SignalAspect.FlashingDontWalk"/>), not an amber or a red.</summary>
    public required bool FlashingDontWalk { get; init; }
    /// <summary>The walkers' green the timing gives first; a squeezed cycle may cut it to 5 s.</summary>
    public required float WalkMin { get; init; }
    public required float MinCycle { get; init; }
    public required float MaxCycle { get; init; }
    /// <summary>
    /// A left arrow is protected then permissive: after its amber it goes dark (<see cref="SignalAspect.Off"/>) while its approach's
    /// circular green holds, the left turning on it giving way.
    /// </summary>
    public required bool PermissiveLeft { get; init; }
    /// <summary>
    /// Turn arrows are the 4th section of the approach's two shared heads (#2246, the user, from the MTO Driver's Handbook "Traffic
    /// lights"; OTM Book 12 s. 3.6): an arrow group only where its turn gets a protected phase, and that phase always leads (a lagging
    /// one under a shared head is a yellow trap); everywhere else the turn goes on the circular green, giving way.
    /// <see cref="SignalPlan.Build"/> plans such a profile's phases with <c>OntarioScheme</c>.
    /// </summary>
    public required bool SharedArrows { get; init; }

    public static readonly SignalTiming Swiss = new()
    {
        CarAmber = SignalPlan.Yellow, ArrowAmber = SignalPlan.Yellow,
        RedAmberCar = SignalPlan.RedAmberCar, RedAmberBike = SignalPlan.RedAmberBike, YellowBike = SignalPlan.YellowBike,
        MinGreen = SignalPlan.MinGreen, AllRedAfterCar = (_, _) => SignalPlan.AllRed, AllRedAfterArrow = SignalPlan.AllRedAfterArrow,
        AllRed = SignalPlan.AllRed, WalkSpeed = SignalPlan.WalkSpeed,
        PedestrianClearance = m => Math.Clamp(m * (2f / 3f) / SignalPlan.WalkSpeed, 2f, 8f),
        FlashingDontWalk = false, WalkMin = 5f, MinCycle = SignalPlan.MinCycle, MaxCycle = SignalPlan.MaxCycle, PermissiveLeft = false,
        SharedArrows = false,
    };

    /// <summary>
    /// OTM Book 12 Table 4 (p. 71): amber at a level approach, perception-reaction 1.0 s, a = 11 km/h/s, posted 40-100 km/h; the
    /// 3.0 s recommended minimum below 40 (Table 5 note 4), linear between the rows, rounded to 0.1 s (s. 3.7, p. 70).
    /// </summary>
    public static float OntarioAmber(float kmh)
    {
        ReadOnlySpan<float> amber = [3.0f, 3.3f, 3.7f, 4.2f, 4.6f, 5.1f, 5.5f];
        if (kmh <= 40) return 3.0f;
        if (kmh >= 100) return 5.5f;
        float i = (kmh - 40) / 10;
        int k = (int)i;
        return MathF.Round(amber[k] + (amber[k + 1] - amber[k]) * (i - k), 1);
    }

    /// <summary>
    /// OTM Book 12 s. 3.7 (p. 70): r = 3.6 (W + l) / V, l = 6.0 m, V the posted limit, W from the near stop line to the far kerb or
    /// the far edge of the crosswalk; 1.0 s at least (Table 5 note 3), rounded to 0.1 s. W is taken as the widest crossing of the
    /// junction's arms (kerb to kerb) and 4 m for the near crosswalk and the 1 m before it (Book 11 s. 3.8).
    /// </summary>
    public static float OntarioAllRed(SignalPlan plan, int g)
    {
        float v = Math.Max(30f, plan.Arms[plan.Groups[g].Arm].SpeedKmh);
        float w = 0;
        foreach (var a in plan.Arms) w = Math.Max(w, a.CrossingM);
        if (w <= 0) w = 12f;
        return Math.Max(1.0f, MathF.Round(3.6f * (w + 4f + 6f) / v, 1));
    }

    public static readonly SignalTiming Ontario = new()
    {
        CarAmber = OntarioAmber,
        // Table 3 (p. 69): a protected/permissive arrow's amber 3.0 s preferred (2.0 minimum)
        ArrowAmber = _ => 3.0f,
        // Reg. 626 s. 1(3) (Book 12 s. 2.7, p. 17-18): one circular indication at a time, the red straight to the green
        RedAmberCar = 0f, RedAmberBike = 0f,
        // Table 3: the circular amber's 3.0 s minimum, for a bike head too
        YellowBike = 3.0f,
        // Table 3: circular green 7.0 s minimum below 80 km/h (10.0 preferred)
        MinGreen = 7.0f,
        AllRedAfterCar = OntarioAllRed,
        // s. 3.7 "Clearance for Left-Turn Signals" (p. 72): 1.0-1.5 s all-red after a protected/permissive arrow where needed;
        // the walkers' flashing hand is "generally calculated to include the amber and all-red" (p. 78)
        AllRedAfterArrow = 1.0f,
        AllRed = 1.0f,
        // s. 3.7 "Calculation of Pedestrian Timing" (p. 78-79): 1.0 m/s, curb to curb
        WalkSpeed = 1.0f,
        // Clearance = Wc / Ws, at least 5.0 s (p. 78-79)
        PedestrianClearance = m => Math.Max(5.0f, MathF.Round(m / 1.0f, 1)),
        FlashingDontWalk = true,
        // Table 3: Walk 7.0 s preferred, 5.0 s minimum
        WalkMin = 7.0f,
        // s. 3.7 "Determination of Cycle Length" (p. 79-80): 50-120 s the most efficient range
        MinCycle = 50f, MaxCycle = 120f,
        // s. 3.6 (p. 58-59, Figure 16 p. 62): the leading protected/permissive "advance green", its amber arrow, then permissive
        PermissiveLeft = true,
        // the user's rules (docs/plans/ontario-london.md, "Ontario signal heads and phases"): permissive at most junctions, a leading
        // dual left or a one-direction advance only at big ones
        SharedArrows = true,
    };
}
