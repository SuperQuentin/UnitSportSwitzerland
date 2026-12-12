namespace UnitSport.Terrain.Format;

/// <summary>
/// Road railings (#126), shared by the build-time planner (RoadGen <c>RailingPlanner</c>, which
/// decides where they stand) and the runtime (<c>RailingBuilder</c>, which draws them and gives
/// them collision).
///
/// <para>
/// Prop convention (<see cref="LinearPropType.Guardrail"/>, <see cref="LinearPropType.Fence"/>,
/// <see cref="LinearPropType.MedianDouble"/>): the points are the rail's road-side face line, each
/// with its foot height (the road it guards, or a wall's crown) and the rail's top above it. The
/// road is on the RIGHT of the point order, the posts on the left. <c>Param</c> is the post
/// spacing. A <see cref="LinearPropType.MedianDouble"/> is one carriageway's beam of the median's
/// double guardrail: the other carriageway writes the other beam, back to back with it.
/// </para>
///
/// <para>
/// The systems are ASTRA's own (ASTRA 11005 <i>Fahrzeugrückhaltesysteme</i>, 2024 V4.00, Tab. 1-15),
/// in <see cref="RoadLinearProp.Variant"/>: <see cref="VariantWBeam"/> (system 12, LS A 2.00 m: the
/// Profil A W-beam, 0.75 m, posts 2.00 m) beside the ordinary roads, <see cref="VariantBox"/>
/// (system 61, LS 150'180 2.00 m: one box profile 150/180 mm, 0.72 m, posts 2.00 m; "Hochleistungs-
/// strassen, Fahrbahnrand") beside motorways, expressways and ramps, <see cref="VariantDoubleBox"/>
/// (system 64, LS 2x150'180 2.00 m: two box profiles, 1.15 m) on their walls (11005 5.2.4: "auf
/// Brücken oder Stützmauern ... eine Systemhöhe von 1.15 m"), and in the median the
/// <see cref="LinearPropType.MedianDouble"/> pair as system 34 (DDLS A 1.33 m: two Profil A planks on
/// spacers either side of one post row, 0.75 m, posts 1.33 m; "Mittelstreifen"). A motorway's rail
/// face stands <see cref="HlsEdgeClearance"/> out from its paved edge (ASTRA 11001 <i>Normalprofile</i>
/// 2022 V4.00, 6.3.2: Regelabstand 0.80 m). Variant 0 is also what tiles from before #2197 hold
/// (the W-beam on 4 m posts, its <c>Param</c>): they draw as they did.
/// </para>
///
/// <para>
/// Ends: a run that stops where its road goes on ramps down to the ground (Absenkung) over
/// <see cref="TerminalLength"/>, swung <see cref="TerminalFlare"/> away from the road. The terminal is
/// in the points themselves (the top falls to <see cref="TerminalTop"/>, the face line bends out), so
/// tile cuts and old builds need nothing new. A run that meets another rail end, a bridge or a tunnel
/// mouth goes on at full height (11005 5.2.2: the transition to tunnel portals and walls is a
/// connection, like the one to a Leitmauer).
/// </para>
/// </summary>
public static class RoadRailing
{
    /// <summary>Guardrail top over its foot (the road): the W-beam's system height (ASTRA systems 12 and 34).</summary>
    public const float GuardrailTop = 0.75f;

    /// <summary>The box profile's system height (ASTRA system 61, LS 150'180).</summary>
    public const float BoxTop = 0.72f;

    /// <summary>The two-box system's height, on walls beside a motorway (ASTRA system 64; 11005 5.2.4).</summary>
    public const float DoubleBoxTop = 1.15f;

    /// <summary>The box profile's section: 150 mm deep by 180 mm high (ASTRA "Kastenprofil 150/180 mm").</summary>
    public const float BoxDepth = 0.15f, BoxHeight = 0.18f;

    /// <summary><see cref="RoadLinearProp.Variant"/> of a <see cref="LinearPropType.Guardrail"/>: which ASTRA system.</summary>
    public const byte VariantWBeam = 0, VariantBox = 1, VariantDoubleBox = 2;

    /// <summary>
    /// <see cref="RoadLinearProp.Variant"/> of a <see cref="LinearPropType.MedianDouble"/> beam: 0 the
    /// pre-#2197 beam with its own posts; <see cref="MedianPosts"/> the DDLS beam that draws the shared
    /// post row and the spacers across to its partner, <see cref="MedianPlank"/> the partner's plank alone.
    /// </summary>
    public const byte MedianPosts = 1, MedianPlank = 2;

    /// <summary>The W-beam band's height, from its top down.</summary>
    public const float BeamBand = 0.31f;

    /// <summary>Railing (fence) top over its foot.</summary>
    public const float FenceTop = 1.0f;

    /// <summary>
    /// Post spacing: ASTRA's 2.00 m (systems 12, 61, 64), the median DDLS's 1.33 m (system 34), a
    /// fence's. <see cref="GuardrailPostSpacing"/> is also the default of a prop with no <c>Param</c>.
    /// </summary>
    public const float GuardrailPostSpacing = 2f;
    public const float MedianPostSpacing = 1.33f;
    public const float FencePostSpacing = 2.5f;

    /// <summary>A guardrail's face stands this far out from the carriageway's edge (ASTRA 11001 6.3.2's minimum).</summary>
    public const double EdgeClearance = 0.5;

    /// <summary>Beside a motorway, expressway or ramp: the Regelabstand (ASTRA 11001 6.3.2).</summary>
    public const double HlsEdgeClearance = 0.8;

    /// <summary>The post line lies this far behind the beam's face.</summary>
    public const float PostSetback = 0.12f;

    /// <summary>
    /// A side needs a railing where the ground this far out from the edge lies more than
    /// <see cref="MinDrop"/> below the road (a fill slope taller than a person, or a wall).
    /// </summary>
    public const double DropReach = 5.0;
    public const double MinDrop = 3.0;

    /// <summary>
    /// The same reach beside a motorway, expressway or ramp: its critical distance is wider (the
    /// 1.50 m Bankett of ASTRA 11001 4.1.5, then the fill slope; VSS 40 561's own figures are not public).
    /// </summary>
    public const double HlsDropReach = 8.0;

    /// <summary>
    /// The median's double guardrail goes where the other carriageway's paved edge lies at most this
    /// far from this one's: ASTRA 11001 4.1.4's medians are 3.00 m (3.50 m special, 2.50 m reduced)
    /// between the edge lines, and TLM's pairs, shifted apart by #117, leave 1.4 to 4.5 m (A1 at Nyon).
    /// </summary>
    public const double MaxMedian = 6.0;

    /// <summary>
    /// Half the gap between the two planks of a median's double guardrail: the DDLS's spacers put them
    /// 0.6 m apart (ASTRA 11001 4.2.2: the median systems are at most 0.70 m wide).
    /// </summary>
    public const double MedianHalfGap = 0.3;

    /// <summary>A terminal: the length over which a run's end ramps down, its top at the end, its swing away from the road.</summary>
    public const double TerminalLength = 12.0, MinorTerminalLength = 8.0;
    public const float TerminalTop = 0.12f;
    public const double TerminalFlare = 1.0, MinorTerminalFlare = 0.5;

    /// <summary>
    /// How far a tunnel portal's concrete collar stands out in front of the mouth plane (#2193,
    /// <c>TerrainMeshBuilder.AppendNationalPortal</c>'s CollarOut). A rail that reaches a bore stops at the
    /// collar's front and meets the portal there (ASTRA 11005 5.2.2), instead of running into the collar.
    /// </summary>
    public const double PortalCollar = 1.2;

    /// <summary>Whether a class is a Hochleistungsstrasse (motorway, expressway, their ramps): ASTRA's systems there.</summary>
    public static bool IsHls(RoadClass c) => c is RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp;

    /// <summary>Railing runs shorter than this are dropped (beside a motorway, the longer one: a run there is mostly terminals).</summary>
    public const double MinRunM = 12.0, HlsMinRunM = 20.0;

    /// <summary>How far a post runs on below its foot, into the slope beside the road.</summary>
    public const float PostSink = 0.8f;

    /// <summary>Classes that get guardrails above drops and on walls: every road class above a lane.</summary>
    public static bool GetsGuardrail(RoadClass c) => c <= RoadClass.Minor;

    /// <summary>Classes that get any railing at all (a fence on a wall's crown for the smaller ones).</summary>
    public static bool GetsRailing(RoadClass c) => c <= RoadClass.Lane;

    public static bool IsRailing(RoadLinearProp p) =>
        p.Type is LinearPropType.Guardrail or LinearPropType.Fence or LinearPropType.MedianDouble;

    /// <summary>
    /// The points with a terminal at their start: resampled over the first <paramref name="length"/>
    /// metres, the top falling to <see cref="TerminalTop"/> at the start and the line swung
    /// <paramref name="flare"/> out to the left of the point order times <paramref name="outward"/>
    /// (the road lies on the right: left is away from it), then the rest as they were.
    /// </summary>
    public static List<float[]> Terminal(List<float[]> pts, double length, double flare, int outward)
    {
        if (pts.Count < 2 || length <= 0.1) return pts;
        const int Pieces = 4;
        var result = new List<float[]>(pts.Count + Pieces);
        double travelled = 0;
        int seg = 0;
        for (int k = 0; k <= Pieces; k++)
        {
            double want = length * k / Pieces;
            // walk to the piece of the line that holds this distance
            while (seg < pts.Count - 2 && travelled + Len(pts[seg], pts[seg + 1]) < want)
            {
                travelled += Len(pts[seg], pts[seg + 1]);
                seg++;
            }
            var a = pts[seg];
            var b = pts[seg + 1];
            double len = Math.Max(1e-9, Len(a, b));
            double t = Math.Clamp((want - travelled) / len, 0, 1);
            double f = (double)k / Pieces;   // 0 at the end, 1 where the full rail begins
            double dx = (b[0] - a[0]) / len, dz = (b[2] - a[2]) / len;
            double lx = dz * outward, lz = -dx * outward;   // left of the points (X east, Z south)
            double swing = flare * (1 - f) * (1 - f);
            float top = a[3] + (b[3] - a[3]) * (float)t;
            result.Add([
                (float)(a[0] + (b[0] - a[0]) * t + lx * swing),
                a[1] + (b[1] - a[1]) * (float)t,
                (float)(a[2] + (b[2] - a[2]) * t + lz * swing),
                TerminalTop + (top - TerminalTop) * (float)f,
            ]);
        }
        // the points beyond the terminal, as they were
        double along = 0;
        for (int i = 1; i < pts.Count; i++)
        {
            along += Len(pts[i - 1], pts[i]);
            if (along > length + 0.05) result.Add(pts[i]);
        }
        return result;
    }

    private static double Len(float[] a, float[] b) => Math.Sqrt((b[0] - a[0]) * (b[0] - a[0]) + (b[2] - a[2]) * (b[2] - a[2]));
}
