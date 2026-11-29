namespace UnitSport.Tools.RoadGen.Diagnostics;

using System.Globalization;
using UnitSport.Terrain.Format;

/// <summary>
/// <c>RoadGen --signal-check --chunks DIR [--at E,N]</c> (#349): every signal plan of a built
/// region, validated (<see cref="SignalPlan.Validate"/>), with counts by shape and cycle, the
/// plans that look wrong (a single phase, a cycle off the targets), and the full plan of the
/// junction nearest a point; the lane records (#353, <c>LANE</c>) checked, and those near the point listed.
/// Exit 2 when a plan or a lane record is invalid.
/// </summary>
public static class SignalCheck
{
    public static int Run(string chunkDir, string? at, Action<string> log, bool list = false) =>
        Run(Directory.EnumerateFiles(chunkDir, "roads_*.road").Order(StringComparer.Ordinal).Select(path =>
        {
            using var stream = File.OpenRead(path);
            return RoadCodec.Decode(stream);
        }), (tile, x, z) => (tile.Id.MinE + x, tile.Id.MaxN - z), at, log, list);

    /// <summary>
    /// The check over any tiles (#1647: a cube region's leaves too), <paramref name="lv95"/> a record's tile-local x, z as LV95
    /// (where it is printed and what <paramref name="at"/> is measured against).
    /// </summary>
    public static int Run(IEnumerable<RoadTile> roadTiles, Func<RoadTile, double, double, (double E, double N)> lv95, string? at, Action<string> log, bool list = false)
    {
        var c = CultureInfo.InvariantCulture;
        int tiles = 0, junctions = 0, invalid = 0, overMax = 0;
        // (#711, the user's review) every approach has its main pole, and one with a left pocket its second head (a pole or an island's)
        int approaches = 0, noMain = 0, noHead = 0, innerHead = 0, pocketArms = 0, noSecond = 0;
        var poleMisses = new List<string>();
        var shapes = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var cycles = new SortedDictionary<int, int>();
        (double Distance, string Text)? nearest = null;
        var lanes = new LaneTally();
        var paths = new PathTally();
        // two-stage crossings (#1030): arms, junctions, and the islands' first walkers waiting over a third of the cycle (reported:
        // the plan stretches to 120 s at most, past that it stays two-stage)
        int stageArms = 0, stageJunctions = 0;
        var longWaits = new List<string>();
        var stageWaits = new List<string>();
        // the flashers' plates and the permissive lefts (#1109): plates by kind, ball heads flashing their yellow, arrow heads with a
        // flasher on their left
        var plates = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int ballLefts = 0, arrowLefts = 0, singleLefts = 0, singleRights = 0;
        var sites = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var leftAt = new List<string>();
        var nearLanes = new List<(double Distance, string Text)>();   // lane records within 60 m of --at
        double atE = 0, atN = 0;
        if (at is not null)
        {
            var en = at.Split(',');
            atE = double.Parse(en[0], c);
            atN = double.Parse(en[1], c);
        }

        foreach (var tile in roadTiles)
        {
            CheckLanes(tile, lanes, log, list, lv95);
            CheckPaths(tile, paths, log, list, lv95);
            if (at is not null)
                foreach (var a in tile.Approaches)
                {
                    var (e, n) = lv95(tile, a.X, a.Z);
                    double d = Math.Sqrt((e - atE) * (e - atE) + (n - atN) * (n - atN));
                    if (d < 60) nearLanes.Add((d, Describe(a, e, n)));
                }
            if (tile.Signals.Count == 0) continue;
            tiles++;
            foreach (var s in tile.Signals)
            {
                junctions++;
                var p = s.Plan;
                var (e, n) = lv95(tile, s.X, s.Z);
                string where = string.Create(c, $"LV95 {e:F0},{n:F0}");
                string shape = string.Create(c, $"{p.Arms.Count} arms, {p.Arms.Count(a => a.In)} in, {p.Arms.Count(a => a.LeftPocket)} left pockets");
                shapes[shape] = shapes.GetValueOrDefault(shape) + 1;
                int cycle = (int)MathF.Round(p.Cycle);
                cycles[cycle] = cycles.GetValueOrDefault(cycle) + 1;
                var errors = p.Validate();
                if (errors.Count > 0)
                {
                    invalid++;
                    log($"  INVALID {where}: {string.Join("; ", errors.Take(3))}");
                }
                if (p.Cycle < 30) log($"  odd: {where} cycle {p.Cycle:F1} s ({shape})");
                // 120 s is the legal maximum (the user)
                // (a warning, #1161: past 120 s only with every green at its minimum, kept until #1120's planner has fewer phases)
                if (p.Overflows) { overMax++; log(string.Create(c, $"  WARNING over 120 s (until #1120): {where} cycle {p.Cycle:F1} s, {Phases(p)} green sets ({shape}{(p.ConflictTimed ? ", conflict-timed" : "")}{(p.Groups.Any(g => g.IsTram) ? ", trams" : "")}{(p.Groups.Any(g => g.Bus) ? ", buses" : "")})")); }
                for (int a = 0; a < p.Arms.Count; a++)
                {
                    if (!p.Arms[a].In) continue;
                    approaches++;
                    bool main = s.Poles.Any(q => q.Arm == a && (q.Flags & SignalPoleFlags.Main) != 0);
                    bool second = s.Poles.Any(q => q.Arm == a && (q.Flags & SignalPoleFlags.Second) != 0);
                    if (!main) noMain++;
                    // (#1709) where no spot on the right is clear the main head stands on the left (its second head's pole): accepted
                    // and an approach whose line stands inside its junction's core has no ground beside it for a pole: named, a core's
                    // fault (a merged core spanning both kerbs), not a head's
                    bool inner = !main && !second && !float.IsNaN(s.Stops[a * 3])
                        && tile.Junctions.Any(j => DistanceToCap(j, s.Stops[a * 3], s.Stops[a * 3 + 2]) == 0);
                    if (inner) innerHead++;
                    else if (!main && !second) noHead++;
                    if (p.Arms[a].LeftPocket) { pocketArms++; if (!second) noSecond++; }
                    if (!main || p.Arms[a].LeftPocket && !second)
                        poleMisses.Add(string.Create(c, $"    {where} arm {a} heading {p.Arms[a].Heading * 180 / Math.PI:F0} deg: {(main ? "" : second ? "main head on the left only" : inner ? "no main head, its line inside the core" : "no main head")}{(!main && p.Arms[a].LeftPocket && !second ? ", " : "")}{(p.Arms[a].LeftPocket && !second ? "no second head" : "")}"));
                }
                int stages = p.Groups.Count(g => g.Kind == SignalGroupKind.Pedestrian && g.Half == CrossingHalf.Arriving);
                // (and the crossings over a tram reservation in three stages, #1176: their islands' waits)
                if (stages > 0 || p.Groups.Any(g => g.Half == CrossingHalf.Middle))
                {
                    stageArms += stages;
                    stageJunctions++;
                    // (a plan read from a tile has no half lengths: its walkers' lines give them, else half the road)
                    float Walk(int g) => s.ConflictLines.Where(l => l.Group == g && l.Mover == ConflictMover.Walker).Select(Length).DefaultIfEmpty(p.Arms[p.Groups[g].Arm].CrossingM * 0.5f).Max() / SignalPlan.WalkSpeed;
                    bool lines = s.ConflictLines.Any(l => l.Mover == ConflictMover.Walker);
                    foreach (var w in p.IslandWaits(Walk).Where(w => w.Wait > p.Cycle * SignalPlan.IslandWaitShare + 0.1f))
                        longWaits.Add(string.Create(c, $"    {where} arm {p.Groups[w.Group].Arm} {p.Groups[w.Group].Half}: {w.Wait:F1} s on the island, cycle {p.Cycle:F1} s{(lines ? "" : " (not timed from conflict times: halves guessed as half the road)")}"));
                    // each crossing over a tram reservation's longest island wait, either way (#1176)
                    var waits = p.IslandWaits(Walk);
                    for (int g = 0; g < p.Groups.Count; g++)
                        if (p.Groups[g].Half == CrossingHalf.Middle)
                            stageWaits.Add(string.Create(c, $"    {where} arm {p.Groups[g].Arm}: longest island wait {waits.Where(w => w.Group == g || w.Other == g).Select(w => w.Wait).DefaultIfEmpty(0f).Max():F1} s (a third of the {p.Cycle:F1} s cycle: {p.Cycle * SignalPlan.IslandWaitShare:F1} s)"));
                }
                var conflicts = p.Conflicts();
                for (int g = 0; g < p.Groups.Count; g++)
                {
                    // one lamp per turn, as SignalBuilder places them (#1109, #1117): the right turn's beside the head where it crosses
                    // walkers or riders; the left turn's where it does, or a combined arrow shows it giving way to oncoming traffic, on a
                    // pole by the left crosswalk, else on the head's left; an uncombined arrow none (its own yellow flashes, below)
                    if (p.Groups[g].Kind == SignalGroupKind.Car && !(p.Groups[g].Moves is SignalMoves.Left or SignalMoves.Right && ArrowShown(p, g)))
                    {
                        int f = p.Groups.FindIndex(x => x.Kind == SignalGroupKind.Flasher && x.Qualifies == g);
                        var (pole, site) = s.LeftFlasherPole(g);
                        bool right = f >= 0 && p.Warns(f, SignalMoves.Right, conflicts);
                        bool left = (p.Groups[g].Moves & SignalMoves.Left) != 0 && (f >= 0 && p.Warns(f, SignalMoves.Left, conflicts)
                            || ArrowShown(p, g) && p.LeftGivesWayTo(g, conflicts).Count > 0);
                        string leftPole = pole < 0 || site == FlasherSite.MainPole ? "main pole, the head's left"
                            : site switch { FlasherSite.SecondPole => "left pole", FlasherSite.FarSidePole => "far-side pole", _ => "near-side pole" };
                        foreach (var (turns, onPole, has) in new[] { (SignalMoves.Right, "main pole", right), (SignalMoves.Left, leftPole, left) })
                        {
                            if (!has) continue;
                            var (plate, arrow) = p.TurnPlate(g, turns, conflicts);
                            string key = plate == SignalPlate.Arrow ? $"arrow {arrow}" : plate.ToString().ToLowerInvariant();
                            plates[key] = plates.GetValueOrDefault(key) + 1;
                            sites[onPole] = sites.GetValueOrDefault(onPole) + 1;
                            if (list && (plate == SignalPlate.Arrow || onPole != "main pole")) leftAt.Add(string.Create(c, $"    {where} arm {p.Groups[g].Arm}: {turns} lamp of {p.Groups[g].Moves} on the {onPole}, plate {key}"));
                        }
                    }
                    if (p.Groups[g].Kind != SignalGroupKind.Car) continue;
                    // (as SignalBuilder shows it: an uncombined arrow, the turn alone, flashes its yellow in place of its green)
                    if (p.Groups[g].Moves == SignalMoves.Right && ArrowShown(p, g) && p.TurnFlash(g, SignalMoves.Right, conflicts) is not null)
                    {
                        singleRights++;
                        if (list) leftAt.Add(string.Create(c, $"    {where} arm {p.Groups[g].Arm} Right: right arrow alone, its yellow flashes for its green"));
                    }
                    if (p.LeftGivesWayTo(g, conflicts).Count == 0) continue;
                    // (a ball flashes its yellow, a combined arrow with the left gets a flasher on its left)
                    bool arrowHead = ArrowShown(p, g), single = arrowHead && p.Groups[g].Moves == SignalMoves.Left;
                    if (single) singleLefts++; else if (arrowHead) arrowLefts++; else ballLefts++;
                    if (list || leftAt.Count < 6) leftAt.Add(string.Create(c, $"    {where} arm {p.Groups[g].Arm} {p.Groups[g].Moves}: {(single ? "left arrow alone, its yellow flashes for its green" : arrowHead ? "combined arrow head, its left turn's lamp" : "ball, its yellow flashes")}"));
                }
                if (list) log(string.Create(c, $"  {where}: {shape}, {p.Arms.Count(a => a.RightPocket)} right pockets, cycle {p.Cycle:F0} s, {p.Groups.Count} groups{(stages > 0 ? $", {stages} two-stage crossings" : "")}{(p.ConflictTimed ? ", conflict-timed" : "")}{(s.Overheads.Count > 0 ? ", overhead: " + string.Join(" ", s.Overheads.Select(o => $"arm {o.Arm} {o.Kind} x{o.Heads.Count}")) : "")}"));
                if (at is not null)
                {
                    double d = Math.Sqrt((e - atE) * (e - atE) + (n - atN) * (n - atN));
                    if (nearest is null || d < nearest.Value.Distance)
                    {
                        string arms = string.Join("\n", p.Arms.Select((a, i) => string.Create(c,
                            $"    arm {i}: heading {a.Heading * 180 / Math.PI:F0} deg, in {a.In}, out {a.Out}, left pocket {a.LeftPocket}, right pocket {a.RightPocket}, peds {a.Pedestrians}, {a.SpeedKmh:F0} km/h, crossing {a.CrossingM:F1} m, rank {a.Rank}")));
                        var poleTile = tile;
                        string poles = string.Join("\n", s.Poles.Select(q => string.Create(c,
                            $"    pole arm {q.Arm} {q.Flags}: LV95 {lv95(poleTile, q.X, q.Z).E:F1},{lv95(poleTile, q.X, q.Z).N:F1} y {q.Y:F2}, cars face {q.CarHeading * 180 / Math.PI:F0} deg, pedestrians {q.PedHeading * 180 / Math.PI:F0} deg")));
                        nearest = (d, $"  nearest to {at}: {where} ({d:F0} m away), {shape}\n{arms}\n{poles}\n{p.Describe()}");
                    }
                }
            }
        }

        log(string.Create(c, $"signal check: {junctions} signalised junctions on {tiles} tiles, invalid {invalid}"));
        log("  shapes: " + string.Join(", ", shapes.Select(kv => $"{kv.Key} x{kv.Value}")));
        log("  cycles s: " + string.Join(", ", cycles.Select(kv => $"{kv.Key} x{kv.Value}")));
        log(string.Create(c, $"  two-stage crossings (#1030): {stageArms} at {stageJunctions} junctions; island waits over a third of the cycle {longWaits.Count}"));
        foreach (var wait in longWaits.Take(list ? int.MaxValue : 10)) log(wait);
        log(string.Create(c, $"  crossings over a tram reservation in three stages (#1176): {stageWaits.Count}"));
        foreach (var wait in stageWaits.Take(list ? int.MaxValue : 10)) log(wait);
        log(string.Create(c, $"  flasher plates (#1109): {(plates.Count == 0 ? "none" : string.Join(", ", plates.Select(kv => $"{kv.Key} x{kv.Value}")))}; permissive lefts: {ballLefts} balls flashing their yellow, {arrowLefts} combined arrow heads with a left-turn lamp, {singleLefts} left arrows alone flashing their yellow for their green; right arrows alone flashing theirs: {singleRights} (pole heads; overhead lane heads not counted)"));
        log("  flasher lamps by pole (#1109, a left turn's by the left crosswalk): " + (sites.Count == 0 ? "none" : string.Join(", ", sites.Select(kv => $"{kv.Key} x{kv.Value}"))));
        foreach (var l in leftAt) log(l);
        if (nearest is { } near) log(near.Text);
        log(string.Create(c, $"  lane records (#353): {lanes.Approaches} approaches ({lanes.Signalised} signalised, every signalised approach has one: {lanes.Missing == 0}), {lanes.Lanes} lanes, banned turns on {lanes.Banned}, bad {lanes.Bad}{(lanes.Why.Count > 0 ? " (" + string.Join(", ", lanes.Why.Select(kv => $"{kv.Key} x{kv.Value}")) + ")" : "")}"));
        foreach (var (_, text) in nearLanes.OrderBy(x => x.Distance).Take(8)) log(text);
        log(string.Create(c, $"  poles (#350, #711): {approaches} approaches, {noMain} without a main pole on their right ({noMain - noHead - innerHead} with it on their left, accepted: no clear spot on the right, #1709; {innerHead} with none, their line inside their junction's core, accepted: the core's fault; {noHead} with no main head); {pocketArms} with a left pocket, {noSecond} without its second head"));
        foreach (var miss in poleMisses.Take(list ? int.MaxValue : 30)) log(miss);
        log(string.Create(c, $"  junction paths (#818, JPTH): {paths.Paths} on {paths.Cores} cores; ends off their lane {paths.OffLane}, points off the core {paths.OffCore}"));
        log(string.Create(c, $"  cycles over 120 s with every green at its minimum (#1161, a warning until #1120): {overMax}"));
        bool ok = invalid == 0 && lanes.Bad == 0 && lanes.Missing == 0 && noHead == 0 && noSecond == 0 && paths.OffLane == 0 && paths.OffCore == 0;
        log(ok ? "[signalcheck] RESULT: ok"
            : $"[signalcheck] RESULT: FAILED {invalid} invalid plans, {lanes.Bad} bad lane records, {lanes.Missing} signalised approaches without one, {noHead} approaches without a main head, {noSecond} without a second head, {paths.OffLane + paths.OffCore} bad junction paths");
        return ok ? 0 : 2;
    }

    /// <summary>Whether a car group's head shows an arrow, not a ball (as <c>SignalBuilder.ArrowMoves</c>, #759).</summary>
    private static bool ArrowShown(SignalPlan p, int group)
    {
        var g = p.Groups[group];
        var all = SignalMoves.None;
        foreach (var o in p.Groups)
            if (o.Arm == g.Arm && o.Kind is SignalGroupKind.Car or SignalGroupKind.LeftArrow or SignalGroupKind.RightArrow) all |= o.Moves;
        return !((g.Moves & all) == all || g.Moves == (SignalMoves.Left | SignalMoves.Right));
    }

    /// <summary>A conflict line's length (m), its points tile-local x, y, z.</summary>
    private static float Length(RoadConflictLine l)
    {
        float sum = 0;
        for (int i = 3; i + 2 < l.Points.Length; i += 3)
            sum += MathF.Sqrt(MathF.Pow(l.Points[i] - l.Points[i - 3], 2) + MathF.Pow(l.Points[i + 2] - l.Points[i - 1], 2));
        return sum;
    }

    private sealed class LaneTally
    {
        public int Approaches, Signalised, Lanes, Banned, Bad, Missing;
        /// <summary>The bad records by what is wrong (#1709), lane numbers left out.</summary>
        public readonly SortedDictionary<string, int> Why = new(StringComparer.Ordinal);
    }

    /// <summary>
    /// A stored plan's phases (#1161: its phases are not stored): the runs of one set of green vehicle groups (cars, riders, trams)
    /// round the cycle, all-red gaps left out, sampled every 0.1 s.
    /// </summary>
    internal static int Phases(SignalPlan p)
    {
        var sets = new List<string>();
        for (float t = 0.05f; t < p.Cycle; t += 0.1f)
        {
            string set = string.Join(",", Enumerable.Range(0, p.Groups.Count).Where(g => p.Groups[g].Kind is not (SignalGroupKind.Pedestrian or SignalGroupKind.Flasher)
                && p.State(g, t - p.Offset) == SignalAspect.Green));
            if (set.Length > 0 && (sets.Count == 0 || sets[^1] != set)) sets.Add(set);
        }
        if (sets.Count > 1 && sets[0] == sets[^1]) sets.RemoveAt(sets.Count - 1);
        return sets.Count;
    }

    private sealed class PathTally { public int Paths, Cores, OffLane, OffCore; }

    /// <summary>A path's end this far from its lane's centre at the mouth (m), or a point this far off its core, is wrong.</summary>
    private const float PathEndTolerance = 0.3f, PathCoreTolerance = 0.5f;

    /// <summary>
    /// The junction paths of a tile (#818 phase 5, <c>JPTH</c>): each starts and ends on its lane where its road meets the mouth
    /// (the end's point and offset; on a road of the tile ending there, the offset on a lane: a lane strip of a transition piece,
    /// within the carriageway of a plain segment), and every point lies on its core's cap.
    /// </summary>
    private static void CheckPaths(RoadTile tile, PathTally t, Action<string> log, bool list, Func<RoadTile, double, double, (double E, double N)> lv95)
    {
        var c = CultureInfo.InvariantCulture;
        t.Cores += tile.JunctionPaths.Select(p => p.Junction).Distinct().Count();
        foreach (var p in tile.JunctionPaths)
        {
            // riders from path to path (#971) run round the core from path to path: no lane at their ends, not on the cap
            if (p.Kind == JunctionPathKind.Path) continue;
            t.Paths++;
            int n = p.PointCount;
            string? bad = null;
            foreach (var (end, at) in new[] { (p.From, 0), (p.To, n - 1) })
            {
                int a0 = at == 0 ? 0 : n - 1, a1 = at == 0 ? 1 : n - 2;
                // the road ending there in this tile, and the arm's way toward the junction along it (else along the path's first
                // step inward, which a turn curving from the mouth tilts)
                // (only a road arriving from outside: one whose way toward its end agrees with the path's, not a piece under the core)
                float px = p.Points[a1 * 3] - p.Points[a0 * 3], pz = p.Points[a1 * 3 + 2] - p.Points[a0 * 3 + 2];
                RoadSegment? road = null;
                int k = -1;
                float dx = px, dz = pz;
                foreach (var seg in tile.Segments)
                {
                    var v = seg.Points;
                    if (seg.PointCount < 2) continue;
                    foreach (int j in new[] { seg.PointCount - 1, 0 })
                    {
                        if (MathF.Abs(v[j * 3] - end.X) >= 1f || MathF.Abs(v[j * 3 + 2] - end.Z) >= 1f) continue;
                        int j2 = j == 0 ? 1 : j - 1;
                        float ux = v[j * 3] - v[j2 * 3], uz = v[j * 3 + 2] - v[j2 * 3 + 2];   // from inside the road out to its end
                        if (ux * px + uz * pz <= 0) continue;
                        (road, k, dx, dz) = (seg, j, ux, uz);
                        break;
                    }
                    if (road is not null) break;
                }
                // a tram path's end lies on its track's line, its offset across the track's own way (#1161: a reservation's double
                // line, not on a car lane, its way the path's own where the road beside it widens)
                if (p.Kind == JunctionPathKind.Tram) (road, dx, dz) = (null, px, pz);
                float len = MathF.Sqrt(dx * dx + dz * dz);
                if (len < 1e-6f) continue;
                (dx, dz) = (dx / len, dz / len);
                // right of a driver heading (dx, dz) toward the junction (tile-local x east, z south): (-dz, dx)
                float ex = end.X - dz * end.Offset, ez = end.Z + dx * end.Offset;
                float gap = MathF.Sqrt((p.Points[a0 * 3] - ex) * (p.Points[a0 * 3] - ex) + (p.Points[a0 * 3 + 2] - ez) * (p.Points[a0 * 3 + 2] - ez));
                bool onLane = true;
                if (road is not null)
                {
                    // the offset across the road's drawing: drawn toward the junction (its last point there) keeps its sign
                    float o = k == road.PointCount - 1 ? end.Offset : -end.Offset;
                    if (tile.Transitions.FirstOrDefault(x => ReferenceEquals(x.Segment, road)) is { } tr)
                    {
                        double s = k == 0 ? 0 : tr.Stations[^1];
                        onLane = Enumerable.Range(0, tr.Strips.Count).Any(i => tr.Strips[i].Kind is StripKind.CarLane or StripKind.BikeLane or StripKind.BusLane
                            && tr.SpanAt(i, s) is var span && o > span.From - 0.05f && o < span.To + 0.05f);
                    }
                    else onLane = MathF.Abs(o) <= road.Width * 0.5f + 0.05f;
                }
                if (gap > PathEndTolerance || !onLane)
                {
                    t.OffLane++;
                    bad ??= string.Create(c, $"end {(at == 0 ? "from" : "to")} {gap:F2} m from its lane{(onLane ? "" : ", not on a lane")} (offset {end.Offset:F2}{(road is null ? ", road in another tile" : "")})");
                }
            }
            for (int i = 0; i < n; i++)
                if (DistanceToCap(p.Junction, p.Points[i * 3], p.Points[i * 3 + 2]) > PathCoreTolerance)
                {
                    t.OffCore++;
                    bad ??= "a point off its core";
                    break;
                }
            if (bad is not null && (list || t.OffLane + t.OffCore <= 20))
                log(string.Create(c, $"  junction path at LV95 {lv95(tile, p.Points[0], p.Points[2]).E:F1},{lv95(tile, p.Points[0], p.Points[2]).N:F1} ({p.Move}, {p.Kind}): {bad}"));
        }
    }

    /// <summary>How far a tile-local point lies from a cap's triangles (0 on it).</summary>
    private static float DistanceToCap(RoadJunction cap, float x, float z)
    {
        var v = cap.Vertices;
        float best = float.MaxValue;
        for (int t = 0; t + 2 < cap.Indices.Length; t += 3)
        {
            int a = cap.Indices[t] * 3, b = cap.Indices[t + 1] * 3, cc = cap.Indices[t + 2] * 3;
            float d = (v[b + 2] - v[cc + 2]) * (v[a] - v[cc]) + (v[cc] - v[b]) * (v[a + 2] - v[cc + 2]);
            if (MathF.Abs(d) > 1e-9f)
            {
                float wa = ((v[b + 2] - v[cc + 2]) * (x - v[cc]) + (v[cc] - v[b]) * (z - v[cc + 2])) / d;
                float wb = ((v[cc + 2] - v[a + 2]) * (x - v[cc]) + (v[a] - v[cc]) * (z - v[cc + 2])) / d;
                if (wa >= -1e-4f && wb >= -1e-4f && 1 - wa - wb >= -1e-4f) return 0;
            }
            foreach (var (i, j) in new[] { (a, b), (b, cc), (cc, a) })
            {
                float ex = v[j] - v[i], ez = v[j + 2] - v[i + 2], l2 = ex * ex + ez * ez;
                float u = l2 < 1e-12f ? 0 : Math.Clamp(((x - v[i]) * ex + (z - v[i + 2]) * ez) / l2, 0, 1);
                float dx = v[i] + ex * u - x, dz = v[i + 2] + ez * u - z;
                best = MathF.Min(best, MathF.Sqrt(dx * dx + dz * dz));
            }
        }
        return best;
    }

    /// <summary>
    /// The lane records (#353) of a tile: a signalised one points at an approach of a junction of
    /// the tile and stands at its stop line; lanes left to right, a car lane among them, every lane
    /// full before the line and opening no later than it is full, a movement each; a pocket in the
    /// plan has its lane. And every signalised approach has exactly one record.
    /// </summary>
    private static void CheckLanes(RoadTile tile, LaneTally t, Action<string> log, bool list, Func<RoadTile, double, double, (double E, double N)> lv95)
    {
        var seen = new HashSet<(int, int)>();
        foreach (var a in tile.Approaches)
        {
            t.Approaches++;
            t.Lanes += a.Lanes.Count;
            if (a.Banned != 0) t.Banned++;
            if (list && a.Lanes.Count(l => l.Kind == ApproachLaneKind.Car) > 1)
                log(string.Create(CultureInfo.InvariantCulture, $"  pockets LV95 {lv95(tile, a.X, a.Z).E:F0},{lv95(tile, a.X, a.Z).N:F0} {(a.Signal >= 0 ? "lights" : "no lights")}: {string.Join(" | ", a.Lanes.Where(l => l.Kind == ApproachLaneKind.Car).Select(l => l.Moves))}, banned {a.Banned}"));
            var why = new List<string>();
            if (a.Signal >= 0)
            {
                t.Signalised++;
                if (a.Signal >= tile.Signals.Count || a.SignalArm >= tile.Signals[a.Signal].Plan.Arms.Count) why.Add("no such signal arm");
                else
                {
                    var s = tile.Signals[a.Signal];
                    var arm = s.Plan.Arms[a.SignalArm];
                    if (!arm.In) why.Add("arm has no approach");
                    if (s.Stops[a.SignalArm * 3] != a.X || s.Stops[a.SignalArm * 3 + 2] != a.Z) why.Add("not at the stop line");
                    if (!seen.Add((a.Signal, a.SignalArm))) why.Add("second record");
                    if (arm.LeftPocket && !a.Lanes.Any(l => l.Kind == ApproachLaneKind.Car && l.Moves == SignalMoves.Left)) why.Add("left pocket without its lane");
                    if (arm.RightPocket && !a.Lanes.Any(l => l.Kind == ApproachLaneKind.Car && l.Moves == SignalMoves.Right)) why.Add("right pocket without its lane");
                    // (#1709) the lanes against the plan: an arrow group's lane turns that way alone, and every car lane's moves have a
                    // group of the arm that lets them go (its banned turns aside)
                    var groups = s.Plan.Groups.Where(g => g.Arm == a.SignalArm).ToList();
                    if (groups.Any(g => g.Kind == SignalGroupKind.LeftArrow) && !a.Lanes.Any(l => l.Kind == ApproachLaneKind.Car && l.Moves == SignalMoves.Left))
                        why.Add("left arrow without its lane");
                    if (groups.Any(g => g.Kind == SignalGroupKind.RightArrow) && !a.Lanes.Any(l => l.Kind == ApproachLaneKind.Car && l.Moves == SignalMoves.Right))
                        why.Add("right arrow without its lane");
                    var served = SignalMoves.None;
                    foreach (var g in groups)
                        if (g.Kind is SignalGroupKind.Car or SignalGroupKind.LeftArrow or SignalGroupKind.RightArrow) served |= g.Moves;
                    for (int i = 0; i < a.Lanes.Count; i++)
                        if (a.Lanes[i].Kind == ApproachLaneKind.Car && (a.Lanes[i].Moves & ~a.Banned & ~served) is var unserved && unserved != 0)
                            why.Add($"lane {i} {unserved} in no group");
                    // (#1107) a bus lane's moves each on a bus transit group of the arm
                    var buses = SignalMoves.None;
                    foreach (var g in groups) if (g is { Kind: SignalGroupKind.Transit, Bus: true }) buses |= g.Moves;
                    for (int i = 0; i < a.Lanes.Count; i++)
                        if (a.Lanes[i].Kind == ApproachLaneKind.Bus && (a.Lanes[i].Moves & ~buses) is var noBus && noBus != 0)
                            why.Add($"bus lane {i} {noBus} in no bus group");
                }
            }
            if (!a.Lanes.Any(l => l.Kind == ApproachLaneKind.Car)) why.Add("no car lane");
            for (int i = 0; i < a.Lanes.Count; i++)
            {
                var l = a.Lanes[i];
                if (i > 0 && l.Offset <= a.Lanes[i - 1].Offset) why.Add($"lane {i} not right of lane {i - 1}");
                if (l.FullFrom < 0 || l.TaperFrom < l.FullFrom || float.IsNaN(l.Offset)) why.Add($"lane {i} distances");
                if (l.Moves == 0) why.Add($"lane {i} no movement");
            }
            if (why.Count == 0) continue;
            t.Bad++;
            foreach (var w in why.Select(w => System.Text.RegularExpressions.Regex.Replace(w, @"lane \d+", "lane")).Distinct())
                t.Why[w] = t.Why.GetValueOrDefault(w) + 1;
            if (list || t.Bad <= 10)
                log(string.Create(CultureInfo.InvariantCulture, $"  BAD lane record LV95 {lv95(tile, a.X, a.Z).E:F0},{lv95(tile, a.X, a.Z).N:F0}: {string.Join("; ", why)}"));
        }
        for (int k = 0; k < tile.Signals.Count; k++)
            for (int i = 0; i < tile.Signals[k].Plan.Arms.Count; i++)
                if (tile.Signals[k].Plan.Arms[i].In && !float.IsNaN(tile.Signals[k].Stops[i * 3]) && !seen.Contains((k, i))) t.Missing++;
    }

    private static string Describe(RoadApproach a, double e, double n)
    {
        var c = CultureInfo.InvariantCulture;
        string lanes = string.Join("\n", a.Lanes.Select(l => string.Create(c,
            $"      {l.Kind} {l.Moves}: offset {l.Offset:+0.00;-0.00} m, full from {l.FullFrom:F1} m, opens {l.TaperFrom:F1} m before the line{(l.StopBehind != 0 ? $", stops {l.StopBehind:+0.0;-0.0} m behind it" : "")}")));
        return string.Create(c, $"    approach LV95 {e:F1},{n:F1} heading {a.Heading * 180 / Math.PI:F0} deg, {(a.Signal >= 0 ? $"signal {a.Signal} arm {a.SignalArm}" : "no lights")}, banned {a.Banned}, lane centre {a.LaneCentre:F2} m\n{lanes}");
    }
}
