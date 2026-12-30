using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

// Where an estate block's stairwells have their doors (#3145): at its register entrances (Building.EntrancePoints), one side a
// wing, each with the form of entrance its wall has room for. The planner builds a stairwell behind every one of them.
public static partial class BuildingFootprint
{
    /// <summary>The most entrances one estate block gets, spread along it when the register has more: each is a stairwell in its plan.</summary>
    public const int EstateMaxDoors = EstateEntrance.MaxDoors;

    /// <summary>How far an estate's facade may stand out from its wing, m: the plan's wings are simplified, and balconies or a step
    /// put the wall 2 to 4 m in front of one. <see cref="InteriorGenerator"/> gives an estate's doors to their wings by the same reach.</summary>
    internal const float EstateWingReach = 4f;

    /// <summary>A door for an estate's stairwell: the wall run it stands on, and which front of the block it is on (0 the main one).</summary>
    private readonly record struct EstateDoor(Cand Run, DoorSpot Door, int Front);

    /// <summary>A door of the given size at a point of a wall run, or why none stands there.</summary>
    private delegate string? StandAt(Cand run, Vector2 xz, out DoorSpot spot);

    /// <summary>The wing whose edge a wall point stands on, -1 for none, 0 for a building in one piece. <paramref name="q"/> from the plan's middle, along <paramref name="u"/> and <paramref name="v"/>.
    /// <paramref name="reach"/>: how far the wall may stand from the wing's edge; past the usual 2 m, the nearest wing.</summary>
    private static int WingAt(List<RectPlan>? wings, Vector2 q, Vector2 n, Vector2 u, Vector2 v, float reach = 2f)
    {
        if (wings is not { Count: >= 2 }) return 0;
        float x = q.Dot(u), z = q.Dot(v), nx = n.Dot(u), nz = n.Dot(v);
        int best = -1;
        for (int i = 0; i < wings.Count; i++)
        {
            var r = wings[i];
            bool alongX = Math.Abs(nz) >= Math.Abs(nx);
            float edge = alongX ? (nz < 0 ? r.Z0 : r.Z1) : (nx < 0 ? r.X0 : r.X1);
            float across = alongX ? z : x, along = alongX ? x : z;
            float lo = alongX ? r.X0 : r.Z0, hi = alongX ? r.X1 : r.Z1;
            float off = Math.Abs(edge - across);
            if (off >= reach || along <= lo - 0.5f || along >= hi + 0.5f) continue;
            if (off < 2f) return i;
            (best, reach) = (i, off);
        }
        return best;
    }

    /// <summary>
    /// The doors at an estate block's register entrances. Each wing is entered from one side only (its stairwells all face it), so
    /// the side with the most entrances is taken; two doors stand at least a stairwell and a flat apart. A door moves up to
    /// <see cref="EstateEntrance.MaxShift"/> along its wall where its panel then covers fewer windows. <paramref name="near"/>: the
    /// door the building would have without the register, which settles a tie. Refusals go to <see cref="ExtraTrace"/>.
    /// </summary>
    private static List<EstateDoor> EstateDoors(Building b, List<Cand> runs, Vector2 center, Vector2 u, float w, float d, Vector2 near, StandAt stand)
    {
        var v = new Vector2(-u.Y, u.X);
        var (storeyH, storeys) = InteriorGenerator.Storeys(b);
        float side = SideMax(b), wellW = GarageRule.WellWidth(GarageRule.LiftIn(storeys));
        var wings = PlanOutline.Wings(b, center, u, w, d);
        var grids = BuildingMeshBuilder.WindowGrids(b);
        static void No(Vector2 at, string why) => ExtraTrace?.Add((at, why));

        // each entrance on the wall nearest to it: which wing and which of its four sides, and where along that side
        var walls = runs.Select(c => new FacadeRuns.Run(c.Normal, c.Offset, c.S0, c.S1)).ToList();
        var points = new List<(Vector2 At, Cand Run, float S, int Wing, int Side, float Along)>();
        for (int k = 0; k + 1 < b.EntrancePoints.Length; k += 2)
        {
            var at = new Vector2(b.EntrancePoints[k], b.EntrancePoints[k + 1]);
            if (FacadeRuns.WallOf(walls, at, DoorBudget.ServiceWidth) is not { } wall) { No(at, NoWall); continue; }
            var (best, s) = (runs[wall.Run], wall.S);
            var n = best.Normal;
            float nx = n.Dot(u), nz = n.Dot(v);
            if (Math.Max(Math.Abs(nx), Math.Abs(nz)) <= 0.8f) { No(at, "a slanted wall"); continue; }
            var q = OnRun(best, s) - center;
            int wing = WingAt(wings, q, n, u, v, EstateWingReach);
            if (wing < 0) { No(at, "on no wing"); continue; }
            bool alongU = Math.Abs(nz) > Math.Abs(nx);
            points.Add((at, best, s, wing, alongU ? (nz < 0 ? 0 : 1) : nx < 0 ? 2 : 3, alongU ? q.Dot(u) : q.Dot(v)));
        }

        var placed = new List<EstateDoor>();
        var taken = new HashSet<int>();
        int front = 0;
        foreach (var group in points.GroupBy(p => (p.Wing, p.Side)).OrderByDescending(g => g.Count()).ThenBy(g => g.Min(p => p.At.DistanceSquaredTo(near))))
        {
            if (taken.Contains(group.Key.Wing)) { foreach (var p in group) No(p.At, "on another side than the stairwells"); continue; }
            var (lo, hi) = (-Math.Min(group.Key.Side < 2 ? w : d, side) / 2, Math.Min(group.Key.Side < 2 ? w : d, side) / 2);
            float deep = group.Key.Side < 2 ? d : w;
            if (wings is { Count: >= 2 })
            {
                var r = wings[group.Key.Wing];
                (lo, hi) = group.Key.Side < 2 ? (r.X0, r.X1) : (r.Z0, r.Z1);
                deep = group.Key.Side < 2 ? r.Z1 - r.Z0 : r.X1 - r.X0;
            }
            var wells = new EstateEntrance.Stairwells(lo, hi, wellW);
            if (!wells.Fits(deep, storeyH)) { foreach (var p in group) No(p.At, "a wing too small for a stairwell"); continue; }
            taken.Add(group.Key.Wing);
            var line = group.OrderBy(p => p.Along).ToList();
            (Cand Run, float S, float From, float To)? before = null;
            for (int i = 0; i < line.Count; i++)
            {
                var p = line[i];
                if (p.Along < lo - 0.5f || p.Along > hi + 0.5f) { No(p.At, "outside the plan"); continue; }
                if (!wells.Takes(p.Along)) { No(p.At, "a stairwell too close"); continue; }
                // the wall left to it: to the entrance before, and half way to the next one that will have a door
                float from = p.Run.S0 + 0.1f, to = p.Run.S1 - 0.1f;
                if (before is { } q && q.Run == p.Run)
                    if (q.S < p.S) from = Math.Max(from, q.To + 0.3f); else to = Math.Min(to, q.From - 0.3f);
                foreach (var next in line.Skip(i + 1))
                {
                    if (next.Run != p.Run || !wells.Apart(p.Along, next.Along)) continue;
                    if (next.S > p.S) to = Math.Min(to, (p.S + next.S) / 2); else from = Math.Max(from, (p.S + next.S) / 2);
                    break;
                }
                float dirS = new Vector2(-p.Run.Normal.Y, p.Run.Normal.X).Dot(group.Key.Side < 2 ? u : v);
                string why = "no wall behind";
                // where its panel covers the fewest windows, else where the register has it, else there with no panel
                foreach (float shift in (ReadOnlySpan<float>)[EstateEntrance.MaxShift, 0f, -1f])
                {
                    var form = shift < 0f ? null : FormAt(grids, p.Run, p.S, from, to, shift);
                    if (form == null && shift >= 0f) continue;
                    float s = form?.S ?? p.S, along = p.Along + (s - p.S) * dirS;
                    if (!wells.Takes(along)) { why = "a stairwell too close"; continue; }
                    if (stand(p.Run, OnRun(p.Run, s), out var spot) is { } cannot) { why = cannot; continue; }
                    spot = spot with { Run = p.Run.S1 - p.Run.S0 };
                    // the entrance's +X is the right seen from the street, against the run's own direction
                    if (form is { } f) spot = spot with { Entrance = f.Shape, PanelFrom = s - f.To, PanelTo = s - f.From };
                    placed.Add(new EstateDoor(p.Run, spot, front));
                    wells.Keep(along);
                    before = (p.Run, s, form?.From ?? s - 0.7f, form?.To ?? s + 0.7f);
                    why = "";
                    break;
                }
                if (why != "") No(p.At, why);
            }
            front++;
        }
        if (placed.Count > 0 && placed[0].Front > 0)
        {
            // none stands on the fullest side: the next one's is the main front
            int first = placed[0].Front;
            for (int i = 0; i < placed.Count; i++) placed[i] = placed[i] with { Front = placed[i].Front - first };
        }
        if (placed.Count <= EstateMaxDoors) return placed;
        ExtraTrace?.Add((null, "budget spent"));
        return EstateEntrance.Spread(placed.Count, EstateMaxDoors).Select(i => placed[i]).ToList();
    }

    /// <summary>
    /// The block's doors with a doorway behind each (#3145): the planner's own answer, as for its shop units (<see cref="InteriorGenerator.StreetUnits"/>).
    /// A door it has no room for would never open, so it goes, and the plan is asked again without it; the garage's stays, and the main door.
    /// </summary>
    private static List<DoorSpot> Opening(Footprint fp, Building b, List<DoorSpot> extras, bool dining)
    {
        var flats = InteriorGenerator.ApartmentTypeFor(fp, b.Kind, InteriorGenerator.Storeys(b).Count, IsBank(fp));
        if (flats == BuildingType.None) return extras;
        for (int pass = 0; pass < 4 && extras.Any(d => !d.Vehicle); pass++)
        {
            if (InteriorGenerator.Doorways(fp with { Extra = extras }, b, flats, dining) is not { } open) break;
            var kept = extras.Where(d => d.Vehicle || open.Contains(d.KeyIn(fp.Key.Tile).ToString())).ToList();
            if (kept.Count == extras.Count) break;
            foreach (var d in extras.Except(kept)) ExtraTrace?.Add((Flat(d), "no stairwell in the plan"));
            extras = kept.Select((d, i) => d with { Slot = i + 1 }).ToList();   // slots without gaps: the shops' own doors follow them
        }
        return extras;
    }

    /// <summary>Why an entrance got no door (<see cref="ExtraTrace"/>): <see cref="FacadeRuns.WallOf"/> found it no wall.</summary>
    internal const string NoWall = "no wall within 4 m";

    /// <summary>The main door stands at the building's register entrance on a leaf (#3267); <c>--no-register-doors</c> aims it at the street alone, for a comparison.</summary>
    public static bool RegisterMains = !CmdArgs.Has("--no-register-doors");

    /// <summary>
    /// A building's doors, its main one at its register entrance (#3267). A block with shops is planned from its main door's wall, one stairwell and
    /// its shops along it: an entrance on a short end or at the back took a whole street's shops with it (18 and 24 fronts to none). Shops belong to
    /// the street, so where the entrance would leave a block under half its fronts, or a main door with no room behind it, the street's door stays.
    /// </summary>
    private static Footprint? Compute(BuildingTile tile, int index, (RoadPoints Streets, RoadPoints Paths) roads, ChunkGrid? grid)
    {
        var fp = Compute(tile, index, roads, grid, RegisterMains);
        if (fp is not { AtEntrance: true }) return fp;
        var b = tile.Buildings[index];
        bool dining = BuildingTypes.For(tile).DiningOf(index).Count > 0;
        var flats = InteriorGenerator.ApartmentTypeFor(fp, b.Kind, InteriorGenerator.Storeys(b).Count, IsBank(fp) && !dining);
        if (flats == BuildingType.None) return fp;
        var street = Compute(tile, index, roads, grid, false);
        if (street == null) return fp;
        static int Fronts(Footprint f) => f.Doors.Count(d => d.Unit && ShopDress.Has(d));
        bool shut = InteriorGenerator.Doorways(fp, b, flats, dining) is { } open && !open.Contains(fp.Door.KeyIn(fp.Key.Tile).ToString());
        return shut || Fronts(street) > 2 * Fronts(fp) ? street with { KeptStreetDoor = true } : fp;
    }

    /// <summary>How far a main door may move along its wall from the register's point to where it can stand, m, and the step it is tried at.</summary>
    private const float MainShift = 4f, MainShiftStep = 0.5f;

    /// <summary>
    /// The main door at one of the building's register entrances (<see cref="Building.EntrancePoints"/>, #3267), on the wall
    /// <see cref="FacadeRuns.WallOf"/> gives; of several, the one whose wall looks best at the street the door would aim at
    /// (<paramref name="road"/>), then the one nearest that door (<paramref name="today"/>). It is centred on the nearest window of its wall
    /// (<see cref="DoorWindows.Places"/>, <paramref name="grids"/>), else at the nearest place that takes it. Null where none can stand: today's door stays.
    /// </summary>
    private static (FacadeRuns.Run Run, DoorSpot Door)? MainAtEntrance(Building b, List<FacadeRuns.Run> runs, float width, Vector2 today, Vector2? road,
        List<StreetSignPlan.FacadeGrid> grids, Func<FacadeRuns.Run, Vector2, DoorSpot?> at)
    {
        var walls = new List<(FacadeRuns.Run Run, float S, float Score, float Off)>();
        for (int k = 0; k + 1 < b.EntrancePoints.Length; k += 2)
        {
            var point = new Vector2(b.EntrancePoints[k], b.EntrancePoints[k + 1]);
            if (FacadeRuns.WallOf(runs, point, width) is not { } wall) { ExtraTrace?.Add((point, NoWall)); continue; }
            var run = runs[wall.Run];
            var xz = On(run, wall.S);
            float score = road is { } r && r.DistanceTo(xz) is > 1e-3f and var far ? run.Normal.Dot((r - xz) / far) * 1.5f - far * 0.01f : 0f;
            walls.Add((run, wall.S, score, xz.DistanceTo(today)));
        }
        foreach (var w in walls.OrderByDescending(w => w.Score).ThenBy(w => w.Off))
        {
            float margin = width / 2 + 0.35f;
            foreach (float s in DoorWindows.Places(BuildingMeshBuilder.ColumnsOn(grids, w.Run.Normal, w.Run.Offset, w.Run.S0, w.Run.S1), w.S, width, MainShift))
                if (s >= w.Run.S0 + margin - 1e-3f && s <= w.Run.S1 - margin + 1e-3f && at(w.Run, On(w.Run, s)) is { } door) return (w.Run, door);
            for (int k = 0; k <= 2 * (int)(MainShift / MainShiftStep); k++)
            {
                float s = w.S + (k % 2 == 0 ? -1 : 1) * ((k + 1) / 2) * MainShiftStep;
                if (s < w.Run.S0 + margin - 1e-3f || s > w.Run.S1 - margin + 1e-3f) continue;
                if (at(w.Run, On(w.Run, s)) is { } any) return (w.Run, any);
            }
        }
        return null;

        static Vector2 On(FacadeRuns.Run r, float s) => r.Normal * r.Offset + new Vector2(-r.Normal.Y, r.Normal.X) * s;
    }

    /// <summary>How far before its wall a door's foot is looked at by <see cref="OpensOnto"/>, m.</summary>
    internal const float DoorFoot = 0.6f;

    /// <summary>What a door may not open onto, at its foot (tile-local, <see cref="DoorFoot"/> before the wall): a carriageway or
    /// another building; null where neither is.</summary>
    internal static string? OpensOnto(BuildingTile tile, BuildingTypeMap map, int index, RoadTile? roads, Vector2 foot)
    {
        if (VenueTerraces.Carriageway(roads, new Vector3(foot.X, 0, foot.Y)) < 0f) return "in a carriageway";
        for (int k = 0; k < tile.Buildings.Count; k++)
            if (k != index && map.Boxes[k] is { } box && box.DistanceTo(foot) <= 0.01f && tile.Buildings[k].Covers(foot.X, foot.Y)) return "against a building";
        return null;
    }

    private static Vector2 OnRun(Cand c, float s) => c.Normal * c.Offset + new Vector2(-c.Normal.Y, c.Normal.X) * s;

    /// <summary>The form <see cref="EstateEntrance.Choose"/> gives an entrance at <paramref name="s"/> along a wall run with the stretch
    /// from <paramref name="from"/> to <paramref name="to"/> left to it: its door's place and its panel's ends along the run.</summary>
    private static (EstateEntrance.Shape Shape, float S, float From, float To)? FormAt(List<StreetSignPlan.FacadeGrid> grids, Cand run, float s, float from, float to, float shift)
    {
        var t = new Vector2(-run.Normal.Y, run.Normal.X);
        var at = OnRun(run, s);
        // the window grid on this wall; a wall with none has no windows to keep clear of
        StreetSignPlan.FacadeGrid? grid = null;
        float off = 0.6f;
        foreach (var g in grids)
        {
            var outward = new Vector2(g.Tangent.Y, -g.Tangent.X);
            float u = at.Dot(g.Tangent) - g.Start, away = Math.Abs(at.Dot(outward) - g.Offset);
            if (Math.Abs(outward.Dot(run.Normal)) < 0.99f || u < 0f || u > g.Length || away >= off) continue;
            (grid, off) = (g, away);
        }
        float start = grid?.Start ?? run.S0, dir = grid is { } gr && gr.Tangent.Dot(t) < 0f ? -1f : 1f;
        float U(float x) => x * dir - start;
        float S(float x) => (x + start) * dir;
        var wall = grid is { } r ? new EstateEntrance.Wall(r.Length, r.Scale, EstateEntrance.MayHaveShutters(r.Count, r.Storey))
            : new EstateEntrance.Wall(run.S1 - run.S0, 1f, false);
        int boxes = EstateEntrance.BoxesFor(grid?.Count ?? EstateRule.MinStoreys);
        var (a, b) = (U(from), U(to));
        var free = (Math.Max(0.1f, Math.Min(a, b)), Math.Min(wall.Length - 0.1f, Math.Max(a, b)));
        // the entrance's +X runs against the run's direction
        if (EstateEntrance.Choose(wall, free, U(s), -dir, DoorBudget.ServiceWidth, DoorBudget.ServiceHeight, boxes, shift) is not { } p) return null;
        float s0 = S(p.From), s1 = S(p.To);
        return (p.Shape, S(p.At), Math.Min(s0, s1), Math.Max(s0, s1));
    }
}
