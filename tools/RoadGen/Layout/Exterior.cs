namespace UnitSport.Tools.RoadGen.Layout;

using System.Globalization;
using System.Text;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Junctions;

/// <summary>What a bar across an arm is (#818 phase 4).</summary>
public enum BarKind : byte
{
    /// <summary>A zebra (SSV 6.17, yellow bars) across the carriageway, a refuge's span left out.</summary>
    Crosswalk,
    /// <summary>The riders' stop line at the lights (yellow, 0.30 m) across a bike lane.</summary>
    RidersLine,
    /// <summary>A bike box (SSV 6.26): the area in front of the cars' line across the arriving car lanes.</summary>
    BikeBox,
    /// <summary>The cars' stop line at the lights (SSV 6.10, 0.50 m) across a run of arriving car lanes.</summary>
    StopLine,
    /// <summary>A pocket's stop bar without lights (0.40 m).</summary>
    PocketBar,
    /// <summary>A give-way row (Wartelinie, SSV 6.13) across the arriving lanes of a yielding arm.</summary>
    GiveWay,
}

/// <summary>
/// One bar across an arm (#818 phase 4): from station <see cref="From"/> to <see cref="To"/> (metres out from the mouth: its
/// junction edge and its far edge), across <see cref="Left"/> to <see cref="Right"/> (right of a driver arriving), a span left out
/// (<see cref="Gap"/>: a refuge island the crosswalk passes).
/// </summary>
public sealed record ExteriorBar(BarKind Kind, double From, double To, double Left, double Right, (double Left, double Right)? Gap = null)
{
    public double Middle => (From + To) * 0.5;
}

/// <summary>A refuge island in the exit hatch at a crosswalk: stations and offsets as a bar's.</summary>
public sealed record Refuge(double From, double To, double Left, double Right);

/// <summary>
/// A kerbed piece of a lit arm's island (#1000): stations and offsets as a bar's, its ends rounded where they stand free (the
/// junction's tip, the far end on the gore), square where the crosswalk cuts it.
/// </summary>
public sealed record IslandPiece(double From, double To, double Left, double Right, bool RoundFrom, bool RoundTo);

/// <summary>
/// An arriving bus lane's stop line at the lights (#1107): the lane's strip id in the mouth, the line's middle (m out from the
/// mouth, the cars' <see cref="ArmExterior.CarStop"/> where cars arrive), its edges across the arm (right of a driver arriving)
/// and the moves its buses make. Its own bar, beside the cars' (never one bar across both). What the transit signal group, its
/// <c>LANE</c> record and its pole need (#1107 step C).
/// </summary>
public sealed record BusStopLine(int StripId, double Station, double Left, double Right, SignalMoves Moves)
{
    /// <summary>The lane's centre across the arm at its line (the bus's lateral place, its <c>JPTH</c> path's start offset).</summary>
    public double Centre => (Left + Right) * 0.5;
}

/// <summary>A traffic-light pole beside a bar: its station, which kerb (or the refuge), its flags.</summary>
public sealed record PoleSpot(double Station, bool RightKerb, bool OnRefuge, SignalPoleFlags Flags);

/// <summary>
/// A priority sign beside an arm (#121): its station, type and variant, on the arriving traffic's right (else its left) and facing
/// it (else the traffic leaving: a rural 3.03 stands after the junction).
/// </summary>
/// <param name="OnMainPole">A lit approach's priority sign (for when the lights are off): on its main signal pole, not a post of its
/// own (the old layout's rule, #350/#711; #1000).</param>
public sealed record SignSpot(double Station, PointPropType Type, byte Variant, bool RightKerb, bool FacesArriving, bool OnMainPole = false);

/// <summary>
/// An arm's exterior (#818 phase 4, the user's generalization): one stack of bars laid outward from its mouth (the crosswalk, the
/// riders' stop, the cars' stop line or give-way row), the poles and signs at the kerb beside the bar they belong to.
/// </summary>
public sealed class ArmExterior
{
    public required ArmPlan Arm { get; init; }
    public List<ExteriorBar> Bars { get; } = new();
    public Refuge? Refuge { get; set; }
    /// <summary>A lit arm's island laid as kerbed pieces (split by its crosswalk, #1000); empty: the refuge whole.</summary>
    public List<IslandPiece> Islands { get; } = new();
    public List<PoleSpot> Poles { get; } = new();
    public List<SignSpot> Signs { get; } = new();
    /// <summary>A lit approach's heads over its lanes (#1037, <see cref="OverheadPlanner"/>); empty where its kerb heads do.</summary>
    public List<OverheadSpot> Overhead { get; } = new();
    /// <summary>Where the arriving cars stop: the middle of their stop line (or bar, or row), m out from the mouth; null where none arrive.</summary>
    public double? CarStop { get; set; }
    /// <summary>Where the arriving riders stop at the lights; null without a riders' line.</summary>
    public double? RiderStop { get; set; }
    /// <summary>The arriving bus lanes' stop lines at the lights (#1107), left to right; empty without.</summary>
    public List<BusStopLine> BusLines { get; } = new();
    /// <summary>Where the arriving buses stop: their line's middle (the cars' where both arrive); null without a bus line.</summary>
    public double? BusStop => BusLines.Count > 0 ? BusLines[0].Station : null;
    /// <summary>
    /// The island the crosswalk crosses where its walkers cross in two stages (#1030): its edges across the arm at the zebra, at
    /// least <see cref="ExteriorPlanner.TwoStageWidth"/> apart; null where they cross in one go.
    /// </summary>
    public (double Left, double Right)? StageIsland { get; set; }
    /// <summary>The crosswalk's stations, null without one.</summary>
    public (double From, double To)? Crosswalk => Bars.FirstOrDefault(b => b.Kind == BarKind.Crosswalk) is { } c ? (c.From, c.To) : null;
    /// <summary>
    /// Why the arm has its crosswalk or none (#3205, for <c>--debug-junction</c>): <c>osm</c> (a mapped crossing it claims),
    /// <c>default</c> (lights, sidewalk, no mapping), or the rule that left it out (<c>inside lights</c>, <c>mapped elsewhere</c>,
    /// <c>no sidewalk</c>, <c>no lights</c>); null where nobody asked.
    /// </summary>
    public string? CrosswalkWhy { get; set; }

    public string Describe()
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder("    exterior ");
        sb.Append(string.Join("; ", Bars.Select(b => string.Create(inv, $"{b.Kind} {b.From:F1}-{b.To:F1} m across {b.Left:F2}..{b.Right:F2}{(b.Gap is { } g ? $" (gap {g.Left:F2}..{g.Right:F2})" : "")}"))));
        if (Refuge is { } r) sb.Append(inv, $"; refuge {r.From:F1}-{r.To:F1} m across {r.Left:F2}..{r.Right:F2}");
        if (StageIsland is { } st) sb.Append(inv, $"; two-stage over {st.Left:F2}..{st.Right:F2}");
        foreach (var p in Poles) sb.Append(inv, $"; pole {(p.OnRefuge ? "refuge" : p.RightKerb ? "right" : "left")} at {p.Station:F1} m ({p.Flags})");
        foreach (var s in Signs) sb.Append(inv, $"; sign {s.Type} at {s.Station:F1} m");
        foreach (var b in BusLines) sb.Append(inv, $"; bus line {Section.MovesName(b.Moves)} at {b.Station:F1} m across {b.Left:F2}..{b.Right:F2}");
        if (Overhead.Count > 0) sb.Append("; overhead ").Append(string.Join(" ", Overhead.Select(o => string.Create(inv, $"{o.Moves}@{o.Offset:F2}"))));
        if (CrosswalkWhy is { } why) sb.Append("; crosswalk: ").Append(why);
        return sb.Append('\n').ToString();
    }
}

/// <summary>
/// Lays each arm's exterior (#818 phase 4 of <c>docs/plans/junction-layout.md</c>, the user's generalization): one stack of bars
/// outward from the mouth, each across the strips of its kind in the arm's section at its station (<see cref="SectionAt"/>). The
/// crosswalk right outside the mouth (or where OSM maps it further out), 3 m deep, a refuge where the exit hatch is wide enough;
/// at the lights one riders' line across the bike lanes, the cars' line 3 m behind it for an advanced line or 4 m for a bike box
/// (the box across the car lanes between), else 2 m behind the crosswalk; without lights a pocket's bar and, on a yielding arm, the
/// give-way row. The stop distance falls out of the stack; <see cref="JunctionRules"/> only says which bars exist. Pure.
/// </summary>
public static class ExteriorPlanner
{
    public const double CrosswalkFromMouth = 0.5, CrosswalkDepth = 3.0, StopBehindCrosswalk = 2.0, StopFromMouth = 0.5;
    /// <summary>
    /// A lit arm's poles stand this far out past its crosswalk, on its near side, and its riders' line starts
    /// <see cref="RiderLineBehindPole"/> behind them; with no crosswalk, <see cref="PoleAlong"/> out from the mouth, by the corner
    /// (m; the old layout's rules, #350/#711, restored by #1000).
    /// </summary>
    public const double PoleBehindCrosswalk = 0.4, RiderLineBehindPole = 0.5, PoleAlong = 0.4;
    /// <summary>A kerb pole's heads stand about this far out of the kerb, for <see cref="OverheadPlanner"/> (m; its first try, PoleClear).</summary>
    public const double KerbHeadOut = 0.5;
    public const double RidersBehindCrosswalk = 0.5, RidersLineWidth = 0.3, AdvancedLine = 3.0, BikeBoxDepth = 4.0;
    public const double PocketBarFromMouth = 0.1;
    /// <summary>A give-way row stands this far out past the mouth (or what lies before it) and keeps this far off the lane edges.</summary>
    public const double TeethSetback = 0.25, TeethMargin = 0.15;
    /// <summary>A 3.02 sign stands this far behind its row.</summary>
    public const double SignBehindTeeth = 2.0;
    /// <summary>A refuge: an island of at least 1.2 m with 0.25 m of hatch either side, running on 1 m past the crosswalk each way.</summary>
    public const double RefugeMargin = 0.25, RefugeMinWidth = 1.2, RefugeBeyond = 1.0;
    /// <summary>A left repeater's island at the lights (#682, #854): from this far out past the mouth to this far past the cars' line.</summary>
    public const double IslandFromMouth = 0.5, IslandPastStop = 2.0;

    /// <summary>
    /// A lit arm's island carrying the left repeater runs this far into the junction past the mouth, its pole half of it in,
    /// plus a tenth of the island's length on the arm (m; the old layout's islands, #682: the user, #1000, the pole in the
    /// island's middle stood beside the riders waiting in the left pocket, who could not see its head).
    /// </summary>
    public const double IslandInside = 3.0;

    /// <summary>A lit arm's island stops this far short of its crosswalk on either side (m; the old layout's, #682), and a piece
    /// shorter than <see cref="MinIslandPiece"/> is left out.</summary>
    public const double CrosswalkCut = 0.15, MinIslandPiece = 0.8;

    /// <summary>
    /// An island at least this wide across the walking direction (m) holds walkers waiting between the two halves of a lit
    /// crosswalk (#1030: VSS's usual waiting area, the user); a narrower one stays a refuge, crossed in one go.
    /// </summary>
    public const double TwoStageWidth = 2.0;

    /// <summary>
    /// An arm's crossing back in one go where its island wait cannot be kept without a longer cycle (#1030, the user: an island
    /// never makes the crossing worse): no half heads, the island's pole the repeater's alone (none without one), the zebra
    /// across the island as before.
    /// </summary>
    public static void OneStage(ArmExterior ex)
    {
        if (ex.StageIsland is null) return;
        ex.StageIsland = null;
        int z = ex.Bars.FindIndex(b => b.Kind == BarKind.Crosswalk);
        if (z >= 0) ex.Bars[z] = ex.Bars[z] with { Gap = null };
        const SignalPoleFlags Halves = SignalPoleFlags.ArrivingHalf | SignalPoleFlags.DepartingHalf;
        for (int i = ex.Poles.Count - 1; i >= 0; i--)
        {
            var p = ex.Poles[i];
            if (p.OnRefuge && (p.Flags & SignalPoleFlags.Second) == 0) ex.Poles.RemoveAt(i);
            else ex.Poles[i] = p with { Flags = p.OnRefuge ? SignalPoleFlags.Second : p.Flags & ~Halves };
        }
    }

    /// <summary>How far into the junction (a negative station, from <paramref name="from"/> toward <paramref name="to"/>) an island's tip
    /// may reach with every car's way through the core clear of it by half its width and <see cref="IslandCarClear"/>.</summary>
    private static double ClearTip(JunctionPlan jp, ArmPlan a, double from, double to)
    {
        if (jp.Core is not { } core || a.Axis is not { } axis) return to;
        double m0 = core.Mouths.First(m => m.Arm == a.Arm).Station;
        // (a bus's way too, #1107)
        var cars = core.Connectors.Where(c => c.Kind is ConnectorKind.Car or ConnectorKind.Bus).ToList();
        for (double s = from; s < to; s += 0.25)
        {
            // the part from s to the mouth, as points along its edges and middle
            bool clear = true;
            for (double t = s; t <= to + 1e-6 && clear; t += 0.5)
            {
                if (IslandEdges(a, t) is not var (left, right)) continue;
                foreach (double o in (ReadOnlySpan<double>)[left, (left + right) * 0.5, right])
                {
                    var p = axis.At(m0 + t, o);
                    if (cars.Any(c => Gap(c, p) < IslandCarClear)) { clear = false; break; }
                }
            }
            if (clear) return s;
        }
        return to;

        // how far a point stands outside a car's way: from its centre less half its width there, the width going from its start's
        // to its end's along it (a turn narrowing into its exit lane, #1000: J7's right turn counted 3 m wide at the mouth)
        static double Gap(Connector c, Geometry.Vec2 p)
        {
            var line = c.Centre;
            double total = 0;
            for (int i = 1; i < line.Count; i++) total += line[i].DistanceTo(line[i - 1]);
            double best = double.MaxValue, along = 0;
            for (int i = 1; i < line.Count; i++)
            {
                var ab = line[i] - line[i - 1];
                double len = Math.Sqrt(ab.Dot(ab)), t = len < 1e-9 ? 0 : Math.Clamp((p - line[i - 1]).Dot(ab) / (len * len), 0, 1);
                double f = total < 1e-9 ? 0 : (along + t * len) / total;
                double half = (c.Width + (c.ToWidth - c.Width) * f) * 0.5;
                best = Math.Min(best, (line[i - 1] + ab * t).DistanceTo(p) - half);
                along += len;
            }
            return best;
        }
    }

    /// <summary>An island inside the junction keeps this far clear of a car's way beyond half its width (m): beside its lane, never in it (#1000).</summary>
    public const double IslandCarClear = 0.1;

    /// <summary>
    /// A lit arm's island's edges at station <paramref name="s"/> (#1000): the exit's gore, <see cref="RefugeMargin"/> in from both
    /// edges, so the island tapers with it and stays beside the lanes all along (the user: sized to the gore's narrowest, it left
    /// half a lane between it and the guide by the mouth); inside the junction the gore's at the mouth; null where the gore is
    /// narrower than an island.
    /// </summary>
    public static (double Left, double Right)? IslandEdges(ArmPlan a, double s)
    {
        if (ExitHatch(a, Math.Max(0, s)) is not { } h) return null;
        double l = h.Left + RefugeMargin, r = h.Right - RefugeMargin;
        return r - l >= RefugeMinWidth ? (l, r) : null;
    }

    /// <summary>
    /// How far an island piece from <paramref name="from"/> toward <paramref name="to"/> runs within the gore (where it gets
    /// narrower than an island it stops), with its edges at its start; null where it is too narrow at once.
    /// </summary>
    private static (double Left, double Right, double To)? FitIsland(ArmPlan a, double from, double to)
    {
        if (IslandEdges(a, from) is not { } first) return null;
        double end = from;
        for (double s = Math.Max(0, from); ; s = Math.Min(to, s + 0.5))
        {
            if (IslandEdges(a, s) is null) break;
            end = s;
            if (s >= to) break;
        }
        if (from < 0 && end <= 0) end = Math.Min(to, 0);
        return end > from ? (first.Left, first.Right, end) : null;
    }

    /// <summary>A 3.03 main-road sign stands this far out from the mouth.</summary>
    public const double MainSignOut = 3.0;

    /// <summary>
    /// The arm's section at station <paramref name="s"/> out from its mouth, seen driving in: its transition's there (the far end
    /// of a shared one mirrored), its mouth section without one, its normal section past its transition.
    /// </summary>
    public static Section SectionAt(ArmPlan a, double s)
    {
        if (a.Transition is not { } t) return a.Mouth;
        if (t.Arm == a) return s >= t.Length ? a.Normal : t.At(Math.Max(0, s));
        return Mirrored(t.At(Math.Clamp(t.Length - s, 0, t.Length)));
    }

    /// <summary>The exit hatch's span at station <paramref name="s"/> (a hatch left of the centre line; a lead-in's lies right of it).</summary>
    private static (double Left, double Right)? ExitHatch(ArmPlan a, double s)
    {
        var sec = SectionAt(a, s);
        for (int k = 0; k < sec.Strips.Count; k++)
            if (sec.Strips[k].Kind == StripKind.Hatch && sec.Strips[k].Way == StripWay.None && sec.Strips[k].Width > 0.05)
            {
                var (l, r) = sec.Span(k);
                if (sec.CentreLine is { } c && r > c + 1e-3) continue;
                return (l, r);
            }
        return null;
    }

    /// <summary>A section seen from the other way: its strips reversed, their ways swapped, its offsets mirrored.</summary>
    public static Section Mirrored(Section s)
    {
        var strips = s.Strips.Reverse().Select(x => x with { Way = x.Way == StripWay.In ? StripWay.Out : x.Way == StripWay.Out ? StripWay.In : StripWay.None }).ToList();
        return new Section(strips, -s.CarriagewayRight) { KerbLeftCm = s.KerbRightCm, KerbRightCm = s.KerbLeftCm };
    }

    /// <summary>The runs of side-by-side strips <paramref name="pick"/> takes, each as its left and right offsets.</summary>
    public static List<(double Left, double Right)> Runs(Section s, Func<Strip, bool> pick)
    {
        var runs = new List<(double, double)>();
        (double L, double R)? cur = null;
        for (int k = 0; k < s.Strips.Count; k++)
        {
            if (!s.Strips[k].InCarriageway) continue;
            var (from, to) = s.Span(k);
            if (pick(s.Strips[k])) cur = cur is { } c ? (c.L, to) : (from, to);
            else if (cur is { } c) { runs.Add(c); cur = null; }
        }
        if (cur is { } last) runs.Add(last);
        return runs;
    }

    private static bool CarIn(Strip x) => x.IsCarLane && x.Way == StripWay.In;
    private static bool BusIn(Strip x) => x.IsBusLane && x.Way == StripWay.In;

    /// <summary>
    /// Each arriving bus lane's stop line (#1107) from <paramref name="front"/>, as deep as the cars': a bar of its own across
    /// the lane (the cars' bars stop at its yellow line), recorded for its signal group, lane and pole.
    /// </summary>
    private static void BusLinesAt(ArmExterior ex, ArmPlan a, double front, double width)
    {
        var sec = SectionAt(a, front + width * 0.5);
        for (int k = 0; k < sec.Strips.Count; k++)
        {
            if (!BusIn(sec.Strips[k])) continue;
            var (l, r) = sec.Span(k);
            ex.Bars.Add(new ExteriorBar(BarKind.StopLine, front, front + width, l, r));
            ex.BusLines.Add(new BusStopLine(sec.Strips[k].Id, front + width * 0.5, l, r, sec.Strips[k].Moves));
        }
    }

    /// <summary>
    /// The bike boxes in front of an approach's cars (the user, Oct 17, #1192: "a bike box is only present in front of the lane the
    /// bike lane accesses"): one per bike lane stopping at a box, over that lane and the car lane beside it that it leads into (the
    /// one making its riders' move, else the one beside it; a lone lane serving every move, #1184, its kerbside neighbour: riders
    /// turning left wait there and cross when it turns green), two merged only where they touch.
    /// </summary>
    private static List<(double Left, double Right)> BikeBoxes(Section sec)
    {
        var boxes = new List<(double Left, double Right)>();
        for (int k = 0; k < sec.Strips.Count; k++)
        {
            var x = sec.Strips[k];
            if (!BikeIn(x) || x.Stop != BikeStop.Box) continue;
            var (bl, br) = sec.Span(k);
            var move = (x.Moves & SignalMoves.Through) != 0 ? SignalMoves.Through : (x.Moves & SignalMoves.Left) != 0 ? SignalMoves.Left : SignalMoves.Right;
            // the car lanes beside it (the nearest either way, past a line or a hatch)
            int Beside(int step)
            {
                for (int j = k + step; j >= 0 && j < sec.Strips.Count; j += step)
                    if (CarIn(sec.Strips[j])) return j;
                    else if (sec.Strips[j].Kind == StripKind.BikeLane || sec.Strips[j].IsCarLane) return -1;
                return -1;
            }
            int left = Beside(-1), right = Beside(1);
            bool Makes(int j) => j >= 0 && (sec.Strips[j].Moves == SignalMoves.None || (sec.Strips[j].Moves & move) != 0);
            // a lone lane serving every move (#1184) leads into its kerbside neighbour, whatever that lane makes
            bool all = (x.Moves & SignalMoves.Left) != 0 && x.Moves != SignalMoves.Left;
            int lane = all ? (left >= 0 ? left : right) : Makes(left) ? left : Makes(right) ? right : left >= 0 ? left : right;
            var box = (L: bl, R: br);
            if (lane >= 0 && sec.Span(lane) is var (cl, cr)) box = (Math.Min(bl, cl), Math.Max(br, cr));
            boxes.Add(box);
        }
        boxes.Sort((p, q) => p.Left.CompareTo(q.Left));
        var merged = new List<(double Left, double Right)>();
        foreach (var b in boxes)
            if (merged.Count > 0 && b.Left <= merged[^1].Right + 0.1) merged[^1] = (merged[^1].Left, Math.Max(merged[^1].Right, b.Right));
            else merged.Add(b);
        return merged;
    }
    private static bool BikeIn(Strip x) => x.Kind == StripKind.BikeLane && x.Way == StripWay.In;

    /// <param name="crosswalkAt">The crosswalk's junction edge, m out from the mouth (null for none): right outside it, or where OSM maps it.</param>
    /// <param name="yields">The arm gives way (no lights): its give-way row.</param>
    /// <param name="signs">The priority plan's signs for this arm (#121): a 3.02 goes behind the row, a 3.03 <see cref="MainSignOut"/> m out.</param>
    public static ArmExterior Plan(JunctionPlan jp, ArmPlan a, double? crosswalkAt, bool yields,
        IReadOnlyList<(PointPropType Type, byte Variant, bool FacesArriving)>? signs = null)
    {
        var ex = new ArmExterior { Arm = a };
        double s = 0;
        if (crosswalkAt is { } at)
        {
            double from = Math.Max(CrosswalkFromMouth, at), to = from + CrosswalkDepth;
            var sec = SectionAt(a, (from + to) * 0.5);
            (double, double)? gap = null;
            // a refuge where the exit hatch leaves room for an island with hatch either side (#711)
            for (int k = 0; k < sec.Strips.Count; k++)
                if (sec.Strips[k].Kind == StripKind.Hatch && sec.Strips[k].Way == StripWay.None && sec.Strips[k].Width >= RefugeMinWidth + 2 * RefugeMargin)
                {
                    var (l, r) = sec.Span(k);
                    // the exit hatch, left of the centre line (a lead-in's lies right of it, with nothing to cross to)
                    if (sec.CentreLine is { } c && r > c + 1e-3) continue;
                    ex.Refuge = new Refuge(from - RefugeBeyond, to + RefugeBeyond, l + RefugeMargin, r - RefugeMargin);
                    gap = (l + RefugeMargin, r - RefugeMargin);
                    break;
                }
            ex.Bars.Add(new ExteriorBar(BarKind.Crosswalk, from, to, sec.CarriagewayLeft, sec.CarriagewayRight, gap));
            s = to;
        }
        // a main-road sign past whatever the stack holds by the mouth: urban before the junction for the arriving traffic, rural
        // after it for the leaving traffic (on its right: the arriving traffic's left)
        foreach (var sign in signs ?? [])
            if (sign.Type == PointPropType.MainRoadSign)
                ex.Signs.Add(new SignSpot(Math.Max(MainSignOut, s + 1), sign.Type, sign.Variant, RightKerb: sign.FacesArriving, sign.FacesArriving));
        var here = SectionAt(a, s + 1);
        bool arrives = here.CarLanes(StripWay.In).Any();
        // a street to another lit node closer than 30 m is inside the lights (#348): no line, the traffic on it is in the junction
        if (jp.Lights && a.InsideLights) return ex;
        // a one-way street out with a contraflow bus lane in (#1107): the buses' line alone, where the cars' would stand (its
        // signal and pole are the transit group's, step C)
        if (!arrives && jp.Lights && here.Strips.Any(BusIn))
            BusLinesAt(ex, a, s + (crosswalkAt is not null ? StopBehindCrosswalk : StopFromMouth), JunctionRules.StopLineWidth);
        if (!arrives) return ex;
        if (jp.Lights)
        {
            var bikes = Runs(here, BikeIn);
            double carFront;
            if (bikes.Count > 0)
            {
                // (beside a crosswalk the riders wait a little behind the pole, the old layout's #711)
                double riders = s + (crosswalkAt is not null ? PoleBehindCrosswalk + RiderLineBehindPole : StopFromMouth);
                foreach (var (l, r) in bikes) ex.Bars.Add(new ExteriorBar(BarKind.RidersLine, riders, riders + RidersLineWidth, l, r));
                ex.RiderStop = riders + RidersLineWidth * 0.5;
                var stops = SectionAt(a, riders).Strips.Where(BikeIn).Select(x => x.Stop).ToList();
                double behind = stops.Contains(BikeStop.Box) ? BikeBoxDepth : stops.Contains(BikeStop.Advanced) ? AdvancedLine : 0;
                carFront = riders + Math.Max(RidersLineWidth, behind);
                if (stops.Contains(BikeStop.Box))
                    foreach (var (l, r) in BikeBoxes(SectionAt(a, riders + 2)))
                    {
                        // the riders' line across the box's whole front (the user, Oct 17: a box without its stop line)
                        ex.Bars.Add(new ExteriorBar(BarKind.RidersLine, riders, riders + RidersLineWidth, l, r));
                        ex.Bars.Add(new ExteriorBar(BarKind.BikeBox, riders + RidersLineWidth, carFront, l, r));
                    }
            }
            else carFront = s + (crosswalkAt is not null ? StopBehindCrosswalk : StopFromMouth);
            double width = JunctionRules.StopLineWidth;
            foreach (var (l, r) in Runs(SectionAt(a, carFront + width * 0.5), CarIn))
                ex.Bars.Add(new ExteriorBar(BarKind.StopLine, carFront, carFront + width, l, r));
            ex.CarStop = carFront + width * 0.5;
            // the buses stop level with the cars, each lane its own bar (#1107)
            BusLinesAt(ex, a, carFront, width);
            // without a crosswalk's refuge, an island over the exit hatch's wide end where it is wide enough all along, from the
            // mouth to past the cars' line: the left repeater's (ExitIslands, #682; the old layout's, #854)
            if (ex.Refuge is null && JunctionRules.Lights.Has(JunctionRule.ExitIslands) && ExitHatch(a, IslandFromMouth) is { } near
                && ExitHatch(a, carFront + width + IslandPastStop) is { } far)
            {
                double l = Math.Max(near.Left, far.Left) + RefugeMargin, r = Math.Min(near.Right, far.Right) - RefugeMargin;
                if (r - l >= RefugeMinWidth) ex.Refuge = new Refuge(IslandFromMouth, carFront + width + IslandPastStop, l, r);
            }
            // the poles: the main one at the right kerb, the second at the left one or on the refuge; beside a crosswalk on its near
            // side, past every line, else by the corner (the old layout's rules, #350/#711; #1000: at the cars' line they stood behind
            // the riders' line and box)
            double poleAt = crosswalkAt is not null ? s + PoleBehindCrosswalk : PoleAlong;
            // the approach's priority signs for when the lights are off on its main pole (the old layout's, #350/#711): its main-road
            // sign, and a give-way sign where it would yield
            for (int i = 0; i < ex.Signs.Count; i++)
                if (ex.Signs[i].FacesArriving) ex.Signs[i] = ex.Signs[i] with { Station = poleAt, RightKerb = true, OnMainPole = true };
            foreach (var sign in signs ?? [])
                if (sign.FacesArriving && sign.Type == PointPropType.YieldSign)
                    ex.Signs.Add(new SignSpot(poleAt, sign.Type, sign.Variant, RightKerb: true, FacesArriving: true, OnMainPole: true));
            bool second = a.HasLeft || a.HasRight || here.CarLanes(StripWay.In).Count() > 1;
            // pedestrian heads only where the arm has a crosswalk (#711; where OSM maps its crossings on other arms, none here)
            var walk = crosswalkAt is not null ? SignalPoleFlags.Pedestrian : 0;
            ex.Poles.Add(new PoleSpot(poleAt, RightKerb: true, OnRefuge: false, SignalPoleFlags.Main | walk));
            // the left repeater's island (the old layout's, #682; #1000): carried 3 m into the junction, split by the crosswalk (which
            // runs level through it), behind it on to the gore past the cars' line, one island tapering with the gore
            // (IslandEdges: its pieces line up, the user) and rounded where it stands free; its pole ahead of every line: behind the crosswalk where there is one (seen
            // from the lines, the user), else on the part inside the junction
            double islandPole = 0;
            var zebra = ex.Bars.FirstOrDefault(b => b.Kind == BarKind.Crosswalk);
            if (ex.Refuge is { } island)
            {
                double gore = Math.Max(island.To, carFront + width + IslandPastStop);
                var pieces = zebra is not null
                    ? new[] { (From: -IslandInside, To: zebra.From - CrosswalkCut, RoundFrom: true, RoundTo: false), (zebra.To + CrosswalkCut, gore, false, true) }
                    : [(-IslandInside, gore, true, true)];
                foreach (var (from, to, roundFrom, roundTo) in pieces)
                    if (FitIsland(a, from, to) is var (l, r, end))
                    {
                        // inside the junction no further than every car's way keeps clear of it (#1000: a left turn clipped the tip)
                        double start = from < 0 ? ClearTip(jp, a, from, Math.Min(end, 0)) : from;
                        if (end - start >= MinIslandPiece) ex.Islands.Add(new IslandPiece(start, end, l, r, roundFrom, roundTo || end < to - 1e-6));
                    }
                if (zebra is not null) ex.Bars[ex.Bars.IndexOf(zebra)] = zebra with { Gap = null };
                ex.Refuge = ex.Islands.Count == 0 ? null : island with { From = ex.Islands[0].From, To = ex.Islands[^1].To };
                islandPole = zebra is not null ? zebra.To + PoleBehindCrosswalk : -IslandInside * 0.5 + gore * 0.1;
                // (where the gore left no room for the piece it stands on: on the nearest piece there is)
                if (ex.Islands.Count > 0 && !ex.Islands.Any(x => x.From + 0.3 <= islandPole && islandPole <= x.To - 0.3))
                {
                    var on = ex.Islands.MinBy(x => Math.Min(Math.Abs(x.From - islandPole), Math.Abs(x.To - islandPole)))!;
                    islandPole = Math.Clamp(islandPole, on.From + 0.3, Math.Max(on.From + 0.3, on.To - 0.3));
                }
            }
            // walkers waiting on an island spanning the zebra, wide enough at it, cross in two stages (#1030): each kerb's head shows
            // its own half (the right kerb the arriving lanes'), the island two back to back, on the repeater's pole or one of its own
            if (zebra is not null && ex.Refuge is { } stage && stage.From <= zebra.From && stage.To >= zebra.To
                && (ex.Islands.Count > 0 ? IslandEdges(a, (zebra.From + zebra.To) * 0.5) ?? (stage.Left, stage.Right) : (stage.Left, stage.Right)) is var (sl, sr)
                && sr - sl >= TwoStageWidth - 1e-6)
            {
                ex.StageIsland = (sl, sr);
                // no bars over the island: the walkers wait there, it is no crossing (the user)
                int z = ex.Bars.FindIndex(b => b.Kind == BarKind.Crosswalk);
                ex.Bars[z] = ex.Bars[z] with { Gap = (sl, sr) };
                ex.Poles[^1] = ex.Poles[^1] with { Flags = ex.Poles[^1].Flags | SignalPoleFlags.ArrivingHalf };
                ex.Poles.Add(new PoleSpot(poleAt, RightKerb: false, OnRefuge: false, walk | SignalPoleFlags.DepartingHalf));
                ex.Poles.Add(new PoleSpot(islandPole, RightKerb: false, OnRefuge: true,
                    (second ? SignalPoleFlags.Second : 0) | walk | SignalPoleFlags.ArrivingHalf | SignalPoleFlags.DepartingHalf));
                return ex;
            }
            // the left kerb's pole for the walkers' head; the repeater on the island where there is one (#1000: the island's pole had
            // taken the left kerb's, its walkers' head with it)
            if (ex.Refuge is not null)
            {
                if (walk != 0) ex.Poles.Add(new PoleSpot(poleAt, RightKerb: false, OnRefuge: false, walk));
                if (second) ex.Poles.Add(new PoleSpot(islandPole, RightKerb: false, OnRefuge: true, SignalPoleFlags.Second));
            }
            else ex.Poles.Add(new PoleSpot(poleAt, RightKerb: false, OnRefuge: false, (second ? SignalPoleFlags.Second : 0) | walk));
            // heads over the lanes where a lane's own kerb head stands too far from it (#1037): the right kerb's and the left's (or
            // the refuge's) a pole's clearance out of the kerb
            var line = SectionAt(a, carFront + width * 0.5);
            double? left = ex.Refuge is { } rf ? (rf.Left + rf.Right) * 0.5 : second ? line.CarriagewayLeft - KerbHeadOut : null;
            bool sideRoad = signs?.Any(x => x.FacesArriving && x.Type == PointPropType.YieldSign) == true;
            ex.Overhead.AddRange(OverheadPlanner.Heads(line, a.Normal.CarLanes(StripWay.In).Count(), line.CarriagewayRight + KerbHeadOut, left,
                ex.Refuge is not null, sideRoad));
            return ex;
        }
        // without lights: a pocket's own bar, and on a yielding arm the give-way row across the arriving lanes
        double barAt = s + (crosswalkAt is not null ? RidersBehindCrosswalk : PocketBarFromMouth);
        var pockets = Runs(SectionAt(a, barAt), x => CarIn(x) && PocketRules.Of(x.Id) is not null);
        foreach (var (l, r) in pockets)
            ex.Bars.Add(new ExteriorBar(BarKind.PocketBar, barAt, barAt + JunctionRules.StopBarWidth, l, r));
        if (pockets.Count > 0) ex.CarStop = barAt + JunctionRules.StopBarWidth * 0.5;
        if (yields)
        {
            double rowAt = s + TeethSetback;
            var row = SectionAt(a, rowAt);
            var lanes = Runs(row, x => x.Way == StripWay.In && (x.IsCarLane || x.IsBusLane || x.Kind == StripKind.BikeLane));
            if (lanes.Count > 0)
            {
                double l = lanes.Min(x => x.Left) + TeethMargin, r = lanes.Max(x => x.Right) - TeethMargin;
                if (r - l >= RoadSigns.ToothBase)
                {
                    ex.Bars.Add(new ExteriorBar(BarKind.GiveWay, rowAt, rowAt + RoadSigns.ToothHeight, l, r));
                    ex.CarStop ??= rowAt + RoadSigns.ToothHeight * 0.5;
                    foreach (var sign in signs ?? [])
                        if (sign.Type == PointPropType.YieldSign)
                            ex.Signs.Add(new SignSpot(rowAt + RoadSigns.ToothHeight + SignBehindTeeth, sign.Type, sign.Variant, RightKerb: true, FacesArriving: true));
                }
            }
        }
        return ex;
    }
}
