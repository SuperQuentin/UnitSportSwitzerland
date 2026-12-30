using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Village;

/// <summary>What a village's dressing is made of (#2267). Each kind is one piece of <see cref="VillagePieces"/>.</summary>
public enum DressKind : byte
{
    Hedge, PicketFence, RailFence, StoneWall, WallFence, GatePosts,
    VegetablePatch, FruitTree, LaundryLine, Woodpile, Bench, Flag,
    HayBales, Fountain, Linden,
    /// <summary>Not drawn: where a farm's tractor is parked, a dormant vehicle (<c>DormantSlots.ForFarm</c>).</summary>
    Tractor,
    /// <summary>A flag on a pole slanting out of a facade at the first floor (#2278): its flag in <see cref="DressItem.Variant"/>.</summary>
    FacadeFlag,
    /// <summary>A freestanding flagpole with a banner hanging from its arm (#2278): a bridge's parapet, a village square.</summary>
    Flagpole,
    /// <summary>
    /// A mountain village's stepped footpath (#2283): stone steps up one stretch of a steep path, along the piece's +X (uphill),
    /// <see cref="DressItem.Y"/> its foot; <see cref="DressItem.Variant"/> the rise in centimetres and the width in centimetres
    /// &lt;&lt; 12 (<see cref="VillagePlan.StepsVariant"/>). Not collided: the path's ramp under them is. A door's steps (#2570,
    /// <see cref="VillagePlan.StepsRamp"/>) have no path under them and collide as their ramp.
    /// </summary>
    Steps,
    /// <summary>
    /// A dry-stone wall at a steep lane's edge (#2283): a parapet over the drop on the downhill side, or the face of the slope
    /// on the uphill side. <see cref="DressItem.Y"/> its foot, <see cref="DressItem.Variant"/> its height in centimetres; +Z faces
    /// the lane.
    /// </summary>
    RetainingWall,
    /// <summary>
    /// A drive or a garden path (#2461): a strip of gravel or asphalt lying on the ground from a door out to the street, along its +X;
    /// <see cref="DressItem.Variant"/> its width, rise and surface (<see cref="VillagePlan.DriveVariant"/>). Not collided.
    /// </summary>
    Drive,
    /// <summary>A letterbox on its post beside a house's gate, its slot (+Z) to the street (#2461); its colour in the variant.</summary>
    Letterbox,
}

/// <summary>
/// One piece of dressing, tile-local: <see cref="At"/> its foot's middle on the plan (x east, z south), <see cref="Y"/> the ground
/// it stands on, <see cref="Yaw"/> about +Y turning the piece's +Z (its front: the street, the open side) to the tile's plan,
/// <see cref="Length"/> along its X for the pieces that run (fences, hedges, walls, woodpiles, bales: their count), a
/// <see cref="Variant"/> (a colour, a canton's flag as <see cref="VillagePlan.FlagCanton"/>, a tree's fruit), and the
/// <see cref="Building"/> it belongs to where that names it (a tractor's slot). A <see cref="DressKind.Tractor"/>'s yaw is a
/// vehicle's: 0 faces -Z.
/// </summary>
public readonly record struct DressItem(DressKind Kind, Vector2 At, float Y, float Yaw, float Length, int Variant = 0, int Building = -1);

/// <summary>
/// A building as the plan sees it: its plan box (middle, the long axis <see cref="AxisU"/>, width along it, depth across) and its main
/// door (tile-local, outward horizontal). The chunk build makes it from the building's footprint (<c>BuildingFootprint</c>).
/// </summary>
public sealed record Plot(Vector2 Center, Vector2 AxisU, float Width, float Depth, Vector3 DoorAt, Vector3 DoorOut, float DoorWidth)
{
    /// <summary>The back, away from the door's side.</summary>
    public Vector2 AxisV => new(-AxisU.Y, AxisU.X);

    /// <summary>
    /// A plot from any oriented box: turned so <see cref="AxisU"/> runs along the door's facade and <see cref="AxisV"/> points away
    /// from the door, as a building's footprint has it.
    /// </summary>
    public static Plot Of(Vector2 center, Vector2 axisU, float width, float depth, Vector3 doorAt, Vector3 doorOut, float doorWidth)
    {
        var o = new Vector2(doorOut.X, doorOut.Z);
        var v = new Vector2(-axisU.Y, axisU.X);
        if (Math.Abs(axisU.Dot(o)) > Math.Abs(v.Dot(o))) { axisU = v; (width, depth) = (depth, width); }
        if (new Vector2(-axisU.Y, axisU.X).Dot(o) > 0) axisU = -axisU;
        return new Plot(center, axisU, width, depth, doorAt, doorOut, doorWidth);
    }
}

/// <summary>
/// The village dressing's plan for one tile (#2267, Street life S10): a pure function of the tile's own buildings (their footprints
/// and GWR kinds), its roads, the drawn ground and the canton, so every peer, the server included, lays the same pieces.
///
/// <para>
/// A village house (<see cref="VillageSense"/>) gets a garden: a fence, hedge or wall along its street side, from its door to the
/// plot's ends (halfway to the next house, a road, another building, a turn of the street), with a gate where the door's path
/// crosses it; on the free ground beside and behind it a vegetable patch, fruit trees and a laundry line; against a side wall a
/// woodpile; by the door a bench; on the facade a Swiss or cantonal flag. A farm building gets hay bales beside it. A village
/// church gets the square in front of it: a trough fountain and a linden tree. Rules and numbers:
/// <c>docs/notes/terrain/village-dressing.md</c>.
/// </para>
/// </summary>
public static partial class VillagePlan
{
    /// <summary>The fence stands this far from the carriageway's edge (a verge or a narrow pavement); a door nearer than <see cref="FrontMin"/> to it has none.</summary>
    public const float FenceToRoad = 1.6f, FrontMin = 2.5f;

    /// <summary>A house's door further than this from a carriageway (along its way out) has no street frontage.</summary>
    public const float FrontReach = 25f;

    /// <summary>A plot's frontage runs at most this far each way from the door, and stops this near another building.</summary>
    public const float FrontHalfMax = 14f, BuildingClear = 1.2f;

    /// <summary>A gate's opening (a garden gate; a farm's or a garage's yard entrance is <see cref="YardGate"/>).</summary>
    public const float Gate = 1.2f, YardGate = 3.5f;

    /// <summary>A run of fence is cut into pieces of at most this length, a hedge or a wall 1.6 times it (each piece stands on its own ground).</summary>
    public const float PieceMax = 2.5f;

    /// <summary>
    /// On a slope (#3094): a piece stands level on the ground at its middle and its posts and solids reach
    /// <see cref="VillagePieces.Sink"/> below, so an end may be at most <see cref="StepMax"/> off that ground. A piece whose end is
    /// further off is cut in half, so the run steps with the ground as a real fence does, down to <see cref="StepPieceMin"/>; a
    /// piece on a bank steeper than <see cref="SteepMax"/> (rise over length) is left out: rails out of the slope, posts inside it.
    /// </summary>
    public const float StepMax = VillagePieces.Sink * 0.8f, StepPieceMin = 0.6f, SteepMax = 0.5f;

    /// <summary>How far in front of and behind a piece the ground is read: more than <see cref="StepMax"/> off there and it is left out (#3094).</summary>
    public const float AcrossM = 0.5f;

    /// <summary>Free ground for a garden piece: so far from any building and the carriageway, this level.</summary>
    public const float GardenClear = 1.0f, GardenRoadClear = 3f, GardenSlope = 0.7f;

    /// <summary>Shares (of the houses that could take them, per region where it matters).</summary>
    public const float PatchShare = 0.45f, TreeShare = 0.6f, LaundryShare = 0.2f, BenchShare = 0.3f, FlagShare = 0.12f;

    private const int SaltFront = 1, SaltPatch = 2, SaltTree = 3, SaltLaundry = 4, SaltWood = 5, SaltBench = 6, SaltFlag = 7, SaltBale = 8,
        SaltFlagKind = 9, SaltVariant = 10, SaltTractor = 11;

    /// <summary>A mountain village's footpath gets steps where a stretch of it climbs this steeply or more (rise over run).</summary>
    public const float StepsGrade = 0.15f;

    /// <summary>A lane's edge gets a dry-stone wall where the ground beside it falls or rises this much (metres).</summary>
    public const float WallDrop = 1.0f;

    /// <summary>A downhill wall's parapet over the lane, and the most an uphill wall stands, metres.</summary>
    public const float Parapet = 0.5f, WallMax = 2.5f;

    /// <summary>
    /// A mountain alley's wall keeps its centreline this far (metres) from every street's and footpath's edge, its own lane's
    /// included (it stands 0.3 m out); shorter clear runs than <see cref="WallMin"/> get none.
    /// </summary>
    public const float WallClear = 0.28f, WallMin = 1.5f;

    /// <summary>
    /// A <see cref="DressKind.RetainingWall"/> item's variant: its height (cm, low 12 bits) and its rise along its +X over its
    /// whole length (cm, signed, offset by 2048, the next 12 bits): it follows the lane's grade.
    /// </summary>
    public static int WallVariant(float height, float rise) =>
        Math.Clamp((int)MathF.Round(height * 100f), 0, 4095) | Math.Clamp((int)MathF.Round(rise * 100f) + 2048, 0, 4095) << 12;

    /// <summary>A <see cref="DressKind.Steps"/> item's variant: the rise and width, centimetres.</summary>
    public static int StepsVariant(float rise, float width) =>
        Math.Clamp((int)MathF.Round(rise * 100f), 0, 4095) | Math.Clamp((int)MathF.Round(width * 100f), 0, 1023) << 12;

    /// <summary>The share of farm buildings with a tractor parked in front of the door, and how far out (its middle) it stands.</summary>
    public const float TractorShare = 0.55f, TractorOut = 7f;

    /// <summary>
    /// A standing machine (the tractor) is parked only where the ground under it rises at most this (rise over run, #2532): it
    /// is not tilted to the ground, so on a bank it hangs over the slope with its downhill wheels in the air.
    /// </summary>
    public const float PropSlope = 0.15f;

    /// <summary>The tractor's footprint, half its length and half its width (m).</summary>
    public const float TractorHalfLength = 2.2f, TractorHalfWidth = 1.2f;

    /// <summary>A flag's <see cref="DressItem.Variant"/>: 0 the Swiss flag, 1 the canton's (<see cref="VillageInput.Canton"/>).</summary>
    public const int FlagSwiss = 0, FlagCanton = 1;

    /// <summary>What the plan reads: the tile, its plots (index-aligned with its buildings, null where none), roads, ground.</summary>
    public sealed record VillageInput(TileId Id, BuildingTile Tile, IReadOnlyList<Plot?> Plots, RoadTile? Roads,
        Func<Vector2, float> Ground, string? Canton, DressRegion Region)
    {
        /// <summary>The ground the tile owns: nothing is laid past it (an earth leaf's is smaller than its stand-in's square, #2676).</summary>
        public Leaves.TileArea Area { get; init; } = Leaves.TileArea.Square;

        /// <summary>The LV95 tile the place lies in: the communes' flags go by it, not by a stand-in's name (#2676).</summary>
        public TileId Place { get; init; } = Id;

        /// <summary>Plan the farms' tractors alone (the dormant fleet's provider): nothing drawn, no house looked at.</summary>
        public bool FarmsOnly { get; init; }

        /// <summary>Every building's main door with its place and use, for the town pass's facade flags (#2278).</summary>
        public IReadOnlyList<TownDoor> Fronts { get; init; } = [];

        /// <summary>The overhead layer (#2278): the town pass and the square's flagpole. Off for a before/after (<c>--nooverhead</c>).</summary>
        public bool Overhead { get; init; } = true;

        /// <summary>Every door of the tile's buildings, for the plot edges' gaps, drives and paths (#2461).</summary>
        public IReadOnlyList<EdgeDoor> Doors { get; init; } = [];

        /// <summary>The plot edges (#2461). Off for a before/after (<c>--noplotedges</c>).</summary>
        public bool Edges { get; init; } = true;

        /// <summary>Every door's way, forecourts, and plot edges closed to their house (#2570). Off for a before/after (<c>--nodoorways</c>).</summary>
        public bool DoorWays { get; init; } = true;

        /// <summary>Whether the ground at a place is paved (<see cref="IsPaved"/>): where an estate's path may end (#3145). Null: not known, streets and footpaths only.</summary>
        public Func<Vector2, bool>? Paved { get; init; }

        /// <summary>
        /// Every building's oriented box in plan (index-aligned, null where none): what keeps a building without a plot clear.
        /// Without it such a building is its triangles' axis-aligned bounds, which for a block set across the grid reach far
        /// past its walls (a 1657 m² block at Chéserex reached 20 m into its own street, #2461).
        /// </summary>
        public IReadOnlyList<(Vector2 Center, Vector2 AxisU, float Width, float Depth)?> Shapes { get; init; } = [];
    }

    /// <summary>
    /// The buildings the plan dresses: houses and farm buildings outside towns, churches in villages. The chunk build computes
    /// footprints for these alone (a footprint costs a door search); every other building is only a box to keep clear of.
    /// </summary>
    public static List<int> Candidates(BuildingTile tile, out SettlementMap map)
    {
        map = SettlementMap.For(tile, tile.Id);
        var list = new List<int>();
        for (int i = 0; i < tile.Buildings.Count; i++)
        {
            var kind = tile.Buildings[i].Kind;
            if (kind is not (BuildingKind.House or BuildingKind.Agricultural or BuildingKind.Sacral)) continue;
            var place = VillageSense.Of(map, Centre(tile.Buildings[i]));
            if (place == Settlement.Town || (kind == BuildingKind.Sacral && place != Settlement.Village)) continue;
            list.Add(i);
        }
        return list;
    }

    public static List<DressItem> Plan(VillageInput input)
    {
        var items = new List<DressItem>();
        var tile = input.Tile;
        var fps = input.Plots;
        if (tile.Buildings.Count == 0) return items;
        var candidates = Candidates(tile, out var map);
        var boxes = new BoxIndex(tile, fps, input.Shapes);
        var centres = boxes.Centres;
        var roads = new RoadReach(input.Roads);
        var ctx = new Ctx(input, boxes, roads, centres, items);

        foreach (int i in candidates)
        {
            if (fps[i] is not { } fp || fp.Width <= 0 || fp.Depth <= 0) continue;
            var place = VillageSense.Of(map, centres[i]);
            if (input.FarmsOnly && tile.Buildings[i].Kind != BuildingKind.Agricultural) continue;
            switch (tile.Buildings[i].Kind)
            {
                case BuildingKind.House: ctx.House(i, fp, place); break;
                case BuildingKind.Agricultural: ctx.Farm(i, fp); break;
                case BuildingKind.Sacral: ctx.Square(i, fp); break;
            }
        }
        // a mountain village's steep alleys (#2283): steps up its footpaths, dry-stone walls along its lanes
        if (input.Region == DressRegion.Mountain && !input.FarmsOnly && input.Roads != null) ctx.Alleys(map);
        // the plot edges along the streets (#2461), round what the houses and the lanes already have
        if (!input.FarmsOnly && input.Edges) ctx.Edges(map);
        // the slab paths to the estates' stairwells (#3145), where no plot edges were planned round them
        if (!input.FarmsOnly) ctx.EstateWays();
        if (!input.FarmsOnly && input.Overhead)
        {
            ctx.Town();
            ctx.Bridges(map);
        }
        return items;
    }

    /// <summary>A building's plan middle from its triangles (no footprint).</summary>
    internal static Vector2 Centre(Building b)
    {
        var t = b.Triangles;
        float x = 0, z = 0;
        int n = t.Length / 3;
        for (int i = 0; i < t.Length; i += 3) { x += t[i]; z += t[i + 2]; }
        return n == 0 ? Vector2.Zero : new Vector2(x / n, z / n);
    }

    /// <summary>A stable number for a building and a purpose, the same on every peer.</summary>
    public static ulong Hash(TileId id, int index, int salt)
    {
        var (te, tn) = id;
        ulong h = (ulong)(uint)te * 0x9E3779B97F4A7C15UL ^ (ulong)(uint)tn * 0xC2B2AE3D27D4EB4FUL ^ (ulong)index * 0x165667B19E3779F9UL ^ (ulong)salt * 0x27D4EB2F165667C5UL;
        h ^= h >> 33; h *= 0xFF51AFD7ED558CCDUL;
        h ^= h >> 33; h *= 0xC4CEB9FE1A85EC53UL;
        h ^= h >> 33;
        return h;
    }

    /// <summary>A hash as a number in [0, 1).</summary>
    public static float Unit(ulong h) => (h >> 40) / (float)(1UL << 24);

    /// <summary>The yaw that turns a piece's +Z to <paramref name="dir"/> (a plan direction, x east, z south).</summary>
    public static float YawOf(Vector2 dir) => Mathf.Atan2(dir.X, dir.Y);

    /// <summary>A frontage's look by region: hedge, picket fence, rail fence, dry-stone wall, a low wall with railings, or none (-1).</summary>
    public static DressKind? FrontKind(DressRegion region, float u) => region switch
    {
        DressRegion.Jura => u < 0.45f ? DressKind.StoneWall : u < 0.70f ? DressKind.Hedge : u < 0.88f ? DressKind.PicketFence : null,
        DressRegion.Valais => u < 0.40f ? DressKind.StoneWall : u < 0.70f ? DressKind.RailFence : u < 0.85f ? DressKind.Hedge : null,
        // a mountain village (#2283): larch rail fences and dry-stone walls, hardly a hedge
        DressRegion.Mountain => u < 0.30f ? DressKind.StoneWall : u < 0.75f ? DressKind.RailFence : u < 0.80f ? DressKind.Hedge : null,
        _ => u < 0.38f ? DressKind.Hedge : u < 0.66f ? DressKind.PicketFence : u < 0.82f ? DressKind.WallFence : u < 0.90f ? DressKind.RailFence : null,
    };

    /// <summary>The share of houses with a woodpile against a wall, by region (Valais burns more wood, a mountain village most).</summary>
    public static float WoodShare(DressRegion region) => region switch
    {
        DressRegion.Mountain => 0.75f, DressRegion.Valais => 0.6f, DressRegion.Jura => 0.45f, _ => 0.3f,
    };

    /// <summary>A woodpile's variant bit for a mountain village's stack (#2283): along the whole wall, up under the eave.</summary>
    public const int WoodTall = 4;

    /// <summary>A front fence has its own main door's gate alone, as before #3267 (the door survey's before).</summary>
    internal static bool OwnGateOnly { get; set; }

    /// <summary><c>--fences-any-kind</c>: a frontage before any building it reaches, as before #3557 (the fence survey's before).</summary>
    internal static bool AnyFront { get; set; } = Array.IndexOf(System.Environment.GetCommandLineArgs(), "--fences-any-kind") >= 0;

    /// <summary>
    /// The frontage a building gets (#3557): a house (and a building the register did not match) its region's garden fence, hedge or
    /// wall; a block of flats a low hedge at most, where the region's choice is one; an estate's block, or any building with a shop
    /// front or a venue at its foot, none: a garden fence stood before Meyrin's shops.
    /// </summary>
    public static DressKind? FrontFor(BuildingKind kind, bool estate, bool shops, DressRegion region, float u)
    {
        var k = FrontKind(region, u);
        if (estate || shops) return null;
        return kind == BuildingKind.Apartment ? k == DressKind.Hedge ? DressKind.Hedge : null : k;
    }

    // ---- the plan's working state ----------------------------------------------------------------------------------------

    private sealed partial class Ctx(VillageInput input, BoxIndex boxes, RoadReach roads, Vector2[] centres, List<DressItem> items)
    {
        private float G(Vector2 p) => input.Ground(p);
        /// <summary>The streets with the footpaths, built once for the alleys' walls and the plot edges.</summary>
        private RoadReach StreetsAndPaths => _streetsAndPaths ??= new RoadReach(input.Roads, paths: true);
        private RoadReach? _streetsAndPaths;
        private ulong H(int i, int salt) => Hash(input.Id, i, salt);
        private float U(int i, int salt) => Unit(H(i, salt));

        /// <summary>Building <paramref name="i"/>'s frontage (<see cref="FrontFor"/>), or before #3557 its region's alone.</summary>
        private DressKind? FrontOf(int i)
        {
            if (AnyFront || i < 0 || i >= input.Tile.Buildings.Count) return FrontKind(input.Region, U(i, SaltFront));
            _shops ??= input.Doors.Where(d => d.Shop).Select(d => d.Building).ToHashSet();
            var b = input.Tile.Buildings[i];
            return FrontFor(b.Kind, b.Estate != EstateRule.Form.None, _shops.Contains(i), input.Region, U(i, SaltFront));
        }
        private HashSet<int>? _shops;

        /// <summary>A point free for a garden piece of radius <paramref name="r"/>: inside the tile, clear of buildings and the carriageway.</summary>
        private bool Free(Vector2 p, float r, int self = -1)
        {
            if (!input.Area.Contains(p, r)) return false;
            if (boxes.Near(p, r + GardenClear) >= 0) return false;
            return roads.Edge(p) > r + GardenRoadClear;
        }

        /// <summary>The ground's spread over a footprint's corners, for a level spot; NaN where it cannot say.</summary>
        private bool Level(Vector2 c, Vector2 u, Vector2 v, float hu, float hv, out float y)
        {
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (var p in (ReadOnlySpan<Vector2>)[c + u * hu + v * hv, c - u * hu + v * hv, c + u * hu - v * hv, c - u * hu - v * hv, c])
            {
                float g = G(p);
                if (float.IsNaN(g)) { y = 0; return false; }
                lo = Math.Min(lo, g); hi = Math.Max(hi, g);
            }
            y = lo;
            return hi - lo <= GardenSlope;
        }

        /// <summary>Whether the plan point is nearer building <paramref name="self"/>'s middle than any other house's: inside its plot.</summary>
        private bool InPlot(Vector2 p, int self)
        {
            return boxes.InPlot(p, self);
        }

        public void House(int i, Plot fp, Settlement place)
        {
            var doorAt = new Vector2(fp.DoorAt.X, fp.DoorAt.Z);
            var outward = new Vector2(fp.DoorOut.X, fp.DoorOut.Z);
            if (outward.LengthSquared() < 1e-4f) outward = -fp.AxisV;
            outward = outward.Normalized();
            var along = new Vector2(-outward.Y, outward.X);

            Front(i, doorAt, outward, along, gate: Gate);
            Garden(i, fp, outward, along, place);
            Walls(i, fp, outward, along, doorAt, fp.DoorWidth);
        }

        /// <summary>A building's street front: a fence line from the door's path to the plot's ends, a gate where the path crosses it.</summary>
        private void Front(int i, Vector2 doorAt, Vector2 outward, Vector2 along, float gate, DressKind? force = null)
        {
            if (roads.Empty) return;
            // the line: on the door's path toward the street, where the carriageway's edge is FenceToRoad away
            if (roads.Edge(doorAt) < FrontMin) return;
            // sphere-traced: the edge's distance is a true distance (capped), so stepping by what is left never steps over it
            float t = 0;
            while (t < FrontReach)
            {
                float left = roads.Edge(doorAt + outward * t) - FenceToRoad;
                if (left <= 0.05f) break;
                t += Math.Max(0.1f, left);
            }
            if (t >= FrontReach || t < 0.75f) return;
            var kind = force ?? FrontOf(i);
            if (kind is not { } k) return;
            var mid = doorAt + outward * t;
            // the street's own direction there, so a door turned off it still gets a fence along the street
            if (roads.Direction(mid) is { } dir)
            {
                var a = dir;
                if (a.Dot(along) < 0) a = -a;
                if (Math.Abs(a.Dot(along)) > 0.6f) { along = a; outward = new Vector2(along.Y, -along.X); if (outward.Dot(mid - doorAt) < 0) outward = -outward; }
            }
            int variant = (int)(H(i, SaltVariant) & 0xFF);
            // a wall's stone is the region's: grey rubble in the Valais, pale limestone elsewhere
            if (k == DressKind.StoneWall) variant = (variant & ~1) | (input.Region is DressRegion.Valais or DressRegion.Mountain ? 1 : 0);
            bool fenced = false;
            var others = OwnGateOnly ? [] : Crossings(mid, along, gate);
            foreach (int side in (ReadOnlySpan<int>)[-1, 1])
            {
                float from = gate * 0.5f, to = from;
                for (float s = from; s <= FrontHalfMax; s += 0.5f)
                {
                    var p = mid + along * (s * side);
                    if (!InPlot(p, i) || boxes.Near(p, BuildingClear) >= 0 || roads.Edge(p) < FenceToRoad - 0.6f) break;
                    if (!input.Area.Contains(p, 0.3f)) break;
                    to = s;
                }
                // a gate for every other door whose way crosses the run (#3267): a neighbour's, a second one of this house
                float at = from;
                foreach (var (s, half) in side > 0 ? others : others.Select(o => (S: -o.S, o.Half)).Reverse())
                {
                    if (s + half <= from || s - half >= to) continue;
                    bool before = s - half - at >= 1.0f, after = to - s - half >= 1.0f;
                    if (before) Run(k, mid, along * side, at, s - half, outward, variant);
                    fenced |= before && at == from;
                    at = Math.Max(at, s + half);
                    var post = mid + along * (s * side);
                    if ((before || after) && s - half > from && !float.IsNaN(G(post)))
                        items.Add(new DressItem(DressKind.GatePosts, post, G(post), YawOf(outward), half * 2f, (int)k | (variant & 0xFF) << 8));
                }
                if (to - at < 1.0f) continue;
                Run(k, mid, along * side, at, to, outward, variant);
                fenced |= at == from;
            }
            // posts only where a frontage stands beside them
            if (fenced && !float.IsNaN(G(mid))) items.Add(new DressItem(DressKind.GatePosts, mid, G(mid), YawOf(outward), gate, (int)k | (variant & 0xFF) << 8));
        }

        /// <summary>
        /// Where the doors' ways straight out to the street cross a fence's line (metres along it from <paramref name="mid"/>, in order), and
        /// half the opening each needs. The fence's own gate, about <paramref name="mid"/>, is not among them.
        /// </summary>
        private List<(float S, float Half)> Crossings(Vector2 mid, Vector2 along, float gate)
        {
            var found = new List<(float S, float Half)>();
            foreach (var d in input.Doors)
            {
                if (d.Width <= 0 || d.Out.LengthSquared() < 1e-4f || d.At.DistanceSquaredTo(mid) > 45f * 45f) continue;
                var o = d.Out.Normalized();
                float den = o.Cross(along);
                if (MathF.Abs(den) < 0.3f) continue;
                float s = (d.At - mid).Cross(o) / along.Cross(o), t = (mid - d.At).Cross(along) / den, half = (d.Vehicle ? YardGate : Gate) * 0.5f;
                if (t < 0 || MathF.Abs(s) > FrontHalfMax + half || MathF.Abs(s) < gate * 0.5f) continue;
                // only as far as its own street: a door across the road is not behind this fence
                if (Trace(d.At, o, FenceToRoad) is { } reach && t <= reach + 1f) found.Add((s, half));
            }
            found.Sort((a, b) => a.S.CompareTo(b.S));
            return found;
        }

        /// <summary>A straight run cut into pieces of at most <see cref="PieceMax"/>, each on its own ground.</summary>
        private void Run(DressKind k, Vector2 origin, Vector2 dir, float from, float to, Vector2 outward, int variant)
        {
            float len = to - from;
            // a hedge or a wall is one box a piece: long pieces; a fence's posts stand at its pieces' ends
            float most = k is DressKind.Hedge or DressKind.StoneWall or DressKind.WallFence ? PieceMax * 1.6f : PieceMax;
            int n = Math.Max(1, (int)Math.Ceiling(len / most));
            float piece = len / n;
            for (int p = 0; p < n; p++) Piece(k, origin, dir, from + piece * p, piece, outward, variant);
        }

        /// <summary>
        /// One piece of a run from <paramref name="start"/> along it, level on the ground at its middle: halved while an end is more
        /// than <see cref="StepMax"/> off that ground, left out on a bank steeper than <see cref="SteepMax"/>, or with the ground across it
        /// (<see cref="AcrossM"/> in front and behind) further off than that (#3094).
        /// </summary>
        private void Piece(DressKind k, Vector2 origin, Vector2 dir, float start, float len, Vector2 outward, int variant)
        {
            var c = origin + dir * (start + len * 0.5f);
            float y = G(c);
            if (float.IsNaN(y)) return;
            // across the run: on a bank's crest the ground falls away in front or behind, and no shorter piece helps
            foreach (float side in (ReadOnlySpan<float>)[AcrossM, -AcrossM])
                if (G(c + outward * side) is var q && !float.IsNaN(q) && Math.Abs(q - y) > StepMax) return;
            float a = G(origin + dir * start), b = G(origin + dir * (start + len));
            float off = Math.Max(float.IsNaN(a) ? 0 : Math.Abs(a - y), float.IsNaN(b) ? 0 : Math.Abs(b - y));
            if (off > StepMax)
            {
                if (!float.IsNaN(a) && !float.IsNaN(b) && Math.Abs(b - a) > SteepMax * len) return;
                if (len * 0.5f < StepPieceMin) return;
                Piece(k, origin, dir, start, len * 0.5f, outward, variant);
                Piece(k, origin, dir, start + len * 0.5f, len * 0.5f, outward, variant);
                return;
            }
            items.Add(new DressItem(k, c, y, YawOf(outward), len, variant));
        }

        /// <summary>Beside and behind the house: a vegetable patch, fruit trees, a laundry line, on free level ground.</summary>
        private void Garden(int i, Plot fp, Vector2 outward, Vector2 along, Settlement place)
        {
            var back = -outward;
            float hw = fp.Width * 0.5f, hd = fp.Depth * 0.5f;
            // the spots: each side, then behind; offsets from the house's middle
            var spots = new List<Vector2>(6)
            {
                fp.Center + along * (hw + 4.0f), fp.Center - along * (hw + 4.0f),
                fp.Center + back * (hd + 5.0f), fp.Center + back * (hd + 5.0f) + along * 4.5f, fp.Center + back * (hd + 5.0f) - along * 4.5f,
                fp.Center + back * (hd + 9.0f),
            };
            int used = 0;
            bool Take(Vector2 c, float r, out float y)
            {
                y = 0;
                if (!Free(c, r) || !InPlot(c, i)) return false;
                return Level(c, along, back, r, r, out y);
            }
            int start = (int)(H(i, SaltPatch) % (ulong)spots.Count);
            if (U(i, SaltPatch) < PatchShare)
                for (int s = 0; s < spots.Count; s++)
                {
                    int k = (start + s) % spots.Count;
                    if ((used & 1 << k) != 0) continue;
                    if (Take(spots[k], 2.6f, out float y))
                    {
                        items.Add(new DressItem(DressKind.VegetablePatch, spots[k], y, YawOf(back), 0, (int)(H(i, SaltVariant) & 3)));
                        used |= 1 << k;
                        break;
                    }
                }
            int trees = U(i, SaltTree) < TreeShare ? 1 + (int)(H(i, SaltTree) % 3) : 0;
            for (int s = 0, made = 0; s < spots.Count && made < trees; s++)
            {
                int k = (start + 3 + s) % spots.Count;
                if ((used & 1 << k) != 0) continue;
                // a tree a little off the spot's middle, so two trees do not line up with the patch
                var c = spots[k] + along * ((Unit(H(i, SaltTree + 16 * s)) - 0.5f) * 2f);
                if (Take(c, 1.8f, out float y))
                {
                    items.Add(new DressItem(DressKind.FruitTree, c, y, Unit(H(i, SaltTree + 32 * s)) * Mathf.Tau, 0, (int)(H(i, SaltTree + 48 * s) & 3)));
                    used |= 1 << k;
                    made++;
                }
            }
            if (U(i, SaltLaundry) < LaundryShare)
                for (int s = 0; s < spots.Count; s++)
                {
                    int k = (start + 1 + s) % spots.Count;
                    if ((used & 1 << k) != 0) continue;
                    if (Take(spots[k], 2.3f, out float y))
                    {
                        items.Add(new DressItem(DressKind.LaundryLine, spots[k], y, YawOf(back), 4f, (int)(H(i, SaltVariant) >> 8 & 7)));
                        break;
                    }
                }
        }

        /// <summary>Against the walls: a woodpile on a side wall, a bench by the door, a flag on the facade.</summary>
        private void Walls(int i, Plot fp, Vector2 outward, Vector2 along, Vector2 doorAt, float doorWidth)
        {
            float hw = fp.Width * 0.5f, hd = fp.Depth * 0.5f;
            if (U(i, SaltWood) < WoodShare(input.Region))
            {
                // a side wall: along the depth, its long side against the wall, its front out from it; in a mountain
                // village the winter's wood runs the wall's whole length, stacked up under the eave (#2283)
                float side = (H(i, SaltWood) & 1) == 0 ? 1 : -1;
                bool tall = input.Region == DressRegion.Mountain;
                float len = tall ? Math.Clamp(fp.Depth - 0.8f, 1.5f, 7f) : Math.Clamp(fp.Depth - 1.5f, 1.5f, 4f);
                var c = fp.Center + fp.AxisU * (side * (hw + (tall ? 0.35f : 0.3f)));
                var o = fp.AxisU * side;
                if (boxes.Near(c + o * 0.5f, 0.3f, i) < 0 && roads.Edge(c) > 1.5f && !float.IsNaN(G(c)))
                    items.Add(new DressItem(DressKind.Woodpile, c, G(c), YawOf(o), len, (int)(H(i, SaltVariant) >> 16 & 3) | (tall ? WoodTall : 0)));
            }
            if (U(i, SaltBench) < BenchShare)
            {
                float side = (H(i, SaltBench) & 1) == 0 ? 1 : -1;
                var c = doorAt + along * side * (doorWidth * 0.5f + 1.1f) + outward * 0.35f;
                if (boxes.Near(c, 0.2f, i) < 0 && roads.Edge(c) > 1.2f && !float.IsNaN(G(c)))
                    items.Add(new DressItem(DressKind.Bench, c, G(c), YawOf(outward), 1.6f));
            }
            if (U(i, SaltFlag) < FlagShare)
            {
                float side = (H(i, SaltFlag) & 1) == 0 ? 1 : -1;
                var c = doorAt + along * side * (doorWidth * 0.5f + 0.6f);
                int variant = input.Canton != null && U(i, SaltFlagKind) < 0.4f ? FlagCanton : FlagSwiss;
                if (!float.IsNaN(G(c))) items.Add(new DressItem(DressKind.Flag, c, G(c), YawOf(outward), 0, variant));
            }
        }

        /// <summary>
        /// A mountain village's steep alleys (#2283): on every stretch of footpath inside the village that climbs
        /// <see cref="StepsGrade"/> or more, stone steps; beside every lane, track or path stretch where the ground falls away
        /// <see cref="WallDrop"/> or more, a parapet wall, and where it rises as much, a retaining wall. Stretches are the road
        /// tile's own (draped, so short on a slope); bridges and tunnels have none.
        /// </summary>
        public void Alleys(SettlementMap map)
        {
            // every street and footpath: a wall stands clear of all of them, not only of its own stretch (a lane's wall ran
            // across a footpath branching off it, and past a bend across the lane's next stretch)
            var ways = StreetsAndPaths;
            foreach (var s in input.Roads!.Segments)
            {
                if ((s.Flags & (RoadFlags.Tunnel | RoadFlags.Bridge)) != 0) continue;
                bool path = s.Class == RoadClass.Path;
                if (!path && s.Class is not (RoadClass.Lane or RoadClass.Minor or RoadClass.Track)) continue;
                float half = Math.Max(s.Width, 1f) * 0.5f;
                for (int k = 0; k + 1 < s.PointCount; k++)
                {
                    var a = new Vector3(s.Points[k * 3], s.Points[k * 3 + 1], s.Points[k * 3 + 2]);
                    var b = new Vector3(s.Points[k * 3 + 3], s.Points[k * 3 + 4], s.Points[k * 3 + 5]);
                    var flat = new Vector2(b.X - a.X, b.Z - a.Z);
                    float len = flat.Length();
                    if (len < 1f) continue;
                    var dir = flat / len;
                    var mid = new Vector2((a.X + b.X) * 0.5f, (a.Z + b.Z) * 0.5f);
                    if (!input.Area.Contains(mid, 1f)) continue;
                    if (VillageSense.Of(map, mid) != Settlement.Village) continue;
                    float y = (a.Y + b.Y) * 0.5f;
                    if (path && Math.Abs(b.Y - a.Y) >= StepsGrade * len)
                    {
                        // uphill along +X: the piece's yaw turns +Z to the uphill direction's left
                        var up = b.Y >= a.Y ? dir : -dir;
                        items.Add(new DressItem(DressKind.Steps, mid, Math.Min(a.Y, b.Y), YawOf(new Vector2(-up.Y, up.X)), len,
                            StepsVariant(Math.Abs(b.Y - a.Y), Math.Max(s.Width, 1f))));
                    }
                    if (len < 2f) continue;
                    var n = new Vector2(-dir.Y, dir.X);
                    foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
                    {
                        var o = n * side;
                        var foot = mid + o * (half + 0.3f);
                        if (boxes.Near(foot, 0.5f) >= 0) continue;
                        float g = G(foot), below = G(mid + o * (half + 2.2f)), above = G(mid + o * (half + 1.6f));
                        if (float.IsNaN(g) || float.IsNaN(below)) continue;
                        // a drop: a parapet from the low ground to over the lane; a bank: its face from the lane up (its foot at the
                        // lane's level, the drawn cut's slope behind it)
                        float h, foot0;
                        if (y - below >= WallDrop) { foot0 = g; h = y + Parapet - g; }
                        else if (above - y >= WallDrop) { foot0 = Math.Min(g, y); h = Math.Min(above, y + WallMax) - foot0; }
                        else continue;
                        if (h < 0.4f) continue;
                        // the wall's +X in plan (its +Z faces the lane, -o), and its rise along it: it climbs with the lane
                        var x = new Vector2(-o.Y, o.X);
                        float rise = x.Dot(dir) * (b.Y - a.Y);
                        // clipped to the stretch of it clear of every other way: the longest clear run round the middle
                        if (!ClearRun(ways, foot, x, len, out float lo, out float hi)) continue;
                        float l = hi - lo, c = (lo + hi) * 0.5f;
                        items.Add(new DressItem(DressKind.RetainingWall, foot + x * c, foot0 + rise * c / len, YawOf(-o), l,
                            WallVariant(Math.Min(h, 4f), rise * l / len)));
                    }
                }
            }
        }

        /// <summary>
        /// Whether the ground under a box (centre <paramref name="c"/>, half extents <paramref name="hu"/> along
        /// <paramref name="u"/> and <paramref name="hv"/> along <paramref name="v"/>) rises at most <see cref="PropSlope"/> across it.
        /// </summary>
        private bool Gentle(Vector2 c, Vector2 u, Vector2 v, float hu, float hv)
        {
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (var p in (ReadOnlySpan<Vector2>)[c + u * hu + v * hv, c - u * hu + v * hv, c + u * hu - v * hv, c - u * hu - v * hv, c])
            {
                float g = G(p);
                if (float.IsNaN(g)) return false;
                lo = Math.Min(lo, g); hi = Math.Max(hi, g);
            }
            return hi - lo <= PropSlope * 2f * MathF.Sqrt(hu * hu + hv * hv);
        }

        /// <summary>
        /// The longest run of a wall's centreline (from <paramref name="foot"/> along <paramref name="x"/>, <paramref name="len"/>
        /// long, as offsets from its middle) whose samples every 0.5 m or less lie <see cref="WallClear"/> or more from every way's
        /// edge; false when it is shorter than <see cref="WallMin"/>.
        /// </summary>
        private static bool ClearRun(RoadReach ways, Vector2 foot, Vector2 x, float len, out float lo, out float hi)
        {
            lo = hi = 0f;
            int n = Math.Max(1, (int)MathF.Ceiling(len / 0.5f));
            float d = len / n, start = -len * 0.5f;
            int runFrom = -1;
            for (int i = 0; i <= n + 1; i++)
            {
                bool clear = i <= n && ways.Edge(foot + x * (start + i * d), carriageway: true) >= WallClear;
                if (clear && runFrom < 0) runFrom = i;
                if (clear || runFrom < 0) continue;
                // the run ended at sample i - 1
                float a = start + runFrom * d, b = start + (i - 1) * d;
                if (b - a > hi - lo) { lo = a; hi = b; }
                runFrom = -1;
            }
            return hi - lo >= WallMin;
        }

        public void Farm(int i, Plot fp)
        {
            // a mountain village's granaries (#2283) stand bare: no tractor, bales or woodpile round a Mazot
            if (input.Region == DressRegion.Mountain && fp.Width * fp.Depth <= RegionalLooks.GranaryArea) return;
            var outward = new Vector2(fp.DoorOut.X, fp.DoorOut.Z);
            if (outward.LengthSquared() < 1e-4f) outward = -fp.AxisV;
            outward = outward.Normalized();
            var along = new Vector2(-outward.Y, outward.X);
            float hw = fp.Width * 0.5f, hd = fp.Depth * 0.5f;
            // the tractor, parked facing the barn's door in the yard in front of it
            var doorAt = new Vector2(fp.DoorAt.X, fp.DoorAt.Z);
            if (U(i, SaltTractor) < TractorShare)
            {
                var spot = doorAt + outward * TractorOut;
                if (input.Area.Contains(spot, 3f)
                    && boxes.Near(spot, 2.6f) < 0 && roads.Edge(spot) > 2.5f && !float.IsNaN(G(spot))
                    && Gentle(spot, outward, along, TractorHalfLength, TractorHalfWidth))
                    items.Add(new DressItem(DressKind.Tractor, spot, G(spot), YawOf(outward), 0, (int)(H(i, SaltTractor) >> 8 & 0xFF), i));
            }
            if (input.FarmsOnly) return;
            // a farm's frontage: a wider yard gate where its door's way meets the street, the rest as the region fences fields
            if (fp.Width < 40f) Front(i, doorAt, outward, along, YardGate,
                input.Region == DressRegion.Plateau ? DressKind.RailFence : null);
            // hay bales beside the barn: a row along a side wall, 2 m out
            float side = (H(i, SaltBale) & 1) == 0 ? 1 : -1;
            int n = 3 + (int)(H(i, SaltBale) >> 4) % 4;
            float len = n * 1.3f;
            var c = fp.Center + fp.AxisU * (side * (hw + 2.2f)) + fp.AxisV * ((Unit(H(i, SaltBale + 16)) - 0.5f) * Math.Max(0, fp.Depth - len));
            var u = fp.AxisV;
            if (Free(c, 1.0f) && Level(c, u, fp.AxisU, len * 0.5f, 0.7f, out float y))
                items.Add(new DressItem(DressKind.HayBales, c, y, YawOf(fp.AxisU * side), n, (int)(H(i, SaltVariant) & 1)));
            // and a woodpile against the house end, as a farmhouse has
            if (U(i, SaltWood) < WoodShare(input.Region) + 0.2f)
            {
                var w = fp.Center - fp.AxisU * (side * (hw + 0.3f));
                if (boxes.Near(w - fp.AxisU * side * 0.5f, 0.3f, i) < 0 && roads.Edge(w) > 1.5f && !float.IsNaN(G(w)))
                    items.Add(new DressItem(DressKind.Woodpile, w, G(w), YawOf(-fp.AxisU * side), Math.Clamp(fp.Depth - 2f, 2f, 5f), 1));
            }
            if (U(i, SaltFlag) < FlagShare * 2 && !float.IsNaN(G(fp.Center)))
            {
                var d = new Vector2(fp.DoorAt.X, fp.DoorAt.Z) + along * (fp.DoorWidth * 0.5f + 0.8f);
                items.Add(new DressItem(DressKind.Flag, d, G(d), YawOf(outward), 0, FlagSwiss));
            }
        }

        /// <summary>A village church's square: a trough fountain out in front of its door and a linden tree beside it.</summary>
        public void Square(int i, Plot fp)
        {
            var doorAt = new Vector2(fp.DoorAt.X, fp.DoorAt.Z);
            var outward = new Vector2(fp.DoorOut.X, fp.DoorOut.Z);
            if (outward.LengthSquared() < 1e-4f) return;
            outward = outward.Normalized();
            var along = new Vector2(-outward.Y, outward.X);
            for (float t = 6f; t <= 14f; t += 2f)
            {
                foreach (float s in (ReadOnlySpan<float>)[0f, 5f, -5f])
                {
                    var c = doorAt + outward * t + along * s;
                    if (!FreeSquare(c, 2.2f) || !Level(c, along, outward, 1.8f, 0.8f, out float y)) continue;
                    items.Add(new DressItem(DressKind.Fountain, c, y, YawOf(along), 0));
                    // the linden: beside the fountain, away from the church
                    float lindenSide = 0;
                    foreach (float ls in (ReadOnlySpan<float>)[7f, -7f])
                    {
                        var l = c + along * ls + outward * 2f;
                        if (FreeSquare(l, 1.5f) && !float.IsNaN(G(l)))
                        {
                            items.Add(new DressItem(DressKind.Linden, l, G(l), Unit(H(i, SaltTree)) * Mathf.Tau, 0));
                            lindenSide = ls;
                            break;
                        }
                    }
                    // a flagpole on the other side, the Swiss flag (#2278)
                    if (input.Overhead && U(i, SaltSquarePole) < SquarePoleShare)
                    {
                        var f = c - along * (lindenSide >= 0 ? 4.5f : -4.5f);
                        if (FreeSquare(f, 0.6f) && !float.IsNaN(G(f)))
                            items.Add(new DressItem(DressKind.Flagpole, f, G(f), YawOf(outward), 0, FlagSwiss));
                    }
                    return;
                }
            }
        }

        /// <summary>A spot on a square: clear of buildings and 1.5 m off the carriageway (a square is paved up to the road).</summary>
        private bool FreeSquare(Vector2 p, float r) =>
            input.Area.Contains(p, r) && boxes.Near(p, r + 0.5f) < 0 && roads.Edge(p, carriageway: true) > r + 1.5f;
    }

    // ---- what is near a point ----------------------------------------------------------------------------------------------

    /// <summary>
    /// Every building's box on a 20 m lattice: a footprint's turned box where there is one, else the triangles' bounds. Which
    /// building's box a point is near, and the buildings round a point.
    /// </summary>
    private sealed class BoxIndex
    {
        private const float Cell = 20f;
        private const int N = (int)(ChunkFormat.TileSizeM / Cell);
        private readonly List<int>?[] _cells = new List<int>?[N * N];
        private readonly Vector2[] _u;
        private readonly float[] _hw, _hd;
        private readonly bool[] _plot;
        public readonly Vector2[] Centres;

        public BoxIndex(BuildingTile tile, IReadOnlyList<Plot?> fps, IReadOnlyList<(Vector2 Center, Vector2 AxisU, float Width, float Depth)?>? shapes = null)
        {
            int count = tile.Buildings.Count;
            Centres = new Vector2[count]; _u = new Vector2[count]; _hw = new float[count]; _hd = new float[count]; _plot = new bool[count];
            for (int i = 0; i < count; i++)
            {
                if (i < fps.Count && fps[i] is { Width: > 0 } fp)
                {
                    Centres[i] = fp.Center; _u[i] = fp.AxisU; _hw[i] = fp.Width * 0.5f; _hd[i] = fp.Depth * 0.5f;
                }
                else if (shapes != null && i < shapes.Count && shapes[i] is { Width: > 0 } sh)
                {
                    Centres[i] = sh.Center; _u[i] = sh.AxisU; _hw[i] = sh.Width * 0.5f; _hd[i] = sh.Depth * 0.5f;
                }
                else
                {
                    var t = tile.Buildings[i].Triangles;
                    if (t.Length < 3) { _hw[i] = -1; continue; }
                    float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
                    for (int k = 0; k < t.Length; k += 3)
                    {
                        x0 = Math.Min(x0, t[k]); x1 = Math.Max(x1, t[k]);
                        z0 = Math.Min(z0, t[k + 2]); z1 = Math.Max(z1, t[k + 2]);
                    }
                    Centres[i] = new Vector2((x0 + x1) * 0.5f, (z0 + z1) * 0.5f); _u[i] = Vector2.Right;
                    _hw[i] = (x1 - x0) * 0.5f; _hd[i] = (z1 - z0) * 0.5f;
                }
                _plot[i] = tile.Buildings[i].Kind is not (BuildingKind.Annex or BuildingKind.Garage);
                float r = MathF.Sqrt(_hw[i] * _hw[i] + _hd[i] * _hd[i]);
                var c = Centres[i];
                int cx0 = Math.Clamp((int)((c.X - r) / Cell), 0, N - 1), cx1 = Math.Clamp((int)((c.X + r) / Cell), 0, N - 1);
                int cz0 = Math.Clamp((int)((c.Y - r) / Cell), 0, N - 1), cz1 = Math.Clamp((int)((c.Y + r) / Cell), 0, N - 1);
                for (int z = cz0; z <= cz1; z++)
                    for (int x = cx0; x <= cx1; x++)
                        (_cells[z * N + x] ??= new List<int>()).Add(i);
            }
        }

        /// <summary>A building whose box comes within <paramref name="margin"/> of the point (not <paramref name="skip"/>), or -1.</summary>
        public int Near(Vector2 p, float margin, int skip = -1)
        {
            int cx = (int)MathF.Floor(p.X / Cell), cz = (int)MathF.Floor(p.Y / Cell);
            int reach = (int)Math.Ceiling(margin / Cell);
            for (int z = cz - reach; z <= cz + reach; z++)
                for (int x = cx - reach; x <= cx + reach; x++)
                {
                    if (x < 0 || z < 0 || x >= N || z >= N || _cells[z * N + x] is not { } list) continue;
                    foreach (int i in list)
                    {
                        if (i == skip) continue;
                        var d = p - Centres[i];
                        var u = _u[i];
                        var v = new Vector2(-u.Y, u.X);
                        if (Math.Abs(d.Dot(u)) - _hw[i] < margin && Math.Abs(d.Dot(v)) - _hd[i] < margin) return i;
                    }
                }
            return -1;
        }

        /// <summary>
        /// The main building nearest the point by its middle within <paramref name="reach"/>, among those whose middle lies
        /// <paramref name="outward"/> of it (one side of a street), or -1.
        /// </summary>
        public int OwnerOnSide(Vector2 p, Vector2 outward, float reach)
        {
            int best = -1;
            float bestD = reach * reach;
            int x0 = Math.Clamp((int)((p.X - reach) / Cell), 0, N - 1), x1 = Math.Clamp((int)((p.X + reach) / Cell), 0, N - 1);
            int z0 = Math.Clamp((int)((p.Y - reach) / Cell), 0, N - 1), z1 = Math.Clamp((int)((p.Y + reach) / Cell), 0, N - 1);
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                    if (_cells[z * N + x] is { } list)
                        foreach (int j in list)
                        {
                            if (!_plot[j] || _hw[j] < 0 || (Centres[j] - p).Dot(outward) <= 0) continue;
                            float d = p.DistanceSquaredTo(Centres[j]);
                            if (d < bestD || (d == bestD && j < best)) { bestD = d; best = j; }
                        }
            return best;
        }

        /// <summary>Every building whose box comes within <paramref name="margin"/> of the point, into <paramref name="into"/> (once each).</summary>
        public void NearAll(Vector2 p, float margin, List<int> into)
        {
            int cx = (int)MathF.Floor(p.X / Cell), cz = (int)MathF.Floor(p.Y / Cell);
            int reach = (int)Math.Ceiling(margin / Cell);
            for (int z = cz - reach; z <= cz + reach; z++)
                for (int x = cx - reach; x <= cx + reach; x++)
                {
                    if (x < 0 || z < 0 || x >= N || z >= N || _cells[z * N + x] is not { } list) continue;
                    foreach (int i in list)
                    {
                        if (_hw[i] < 0 || into.Contains(i)) continue;
                        var d = p - Centres[i];
                        var u = _u[i];
                        var v = new Vector2(-u.Y, u.X);
                        if (Math.Abs(d.Dot(u)) - _hw[i] < margin && Math.Abs(d.Dot(v)) - _hd[i] < margin) into.Add(i);
                    }
                }
        }

        /// <summary>A building's plan area (its box's), square metres; 0 for one with no box.</summary>
        public float Area(int i) => _hw[i] < 0 ? 0 : 4f * _hw[i] * _hd[i];

        /// <summary>Whether a building <paramref name="accept"/> takes has its box within <paramref name="margin"/> of the point.</summary>
        public bool AnyWithin(Vector2 p, float margin, Func<int, bool> accept)
        {
            int x0 = Math.Clamp((int)((p.X - margin) / Cell), 0, N - 1), x1 = Math.Clamp((int)((p.X + margin) / Cell), 0, N - 1);
            int z0 = Math.Clamp((int)((p.Y - margin) / Cell), 0, N - 1), z1 = Math.Clamp((int)((p.Y + margin) / Cell), 0, N - 1);
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                    if (_cells[z * N + x] is { } list)
                        foreach (int j in list)
                            if (_hw[j] >= 0 && accept(j) && Distance(j, p) <= margin) return true;
            return false;
        }

        /// <summary>How far building <paramref name="i"/>'s box reaches from its middle along the plan direction <paramref name="dir"/> (a unit vector).</summary>
        public float Extent(int i, Vector2 dir)
        {
            var u = _u[i];
            return Math.Abs(u.Dot(dir)) * _hw[i] + Math.Abs(new Vector2(-u.Y, u.X).Dot(dir)) * _hd[i];
        }

        /// <summary>The plan distance from the point to building <paramref name="i"/>'s box (0 inside it).</summary>
        public float Distance(int i, Vector2 p)
        {
            var d = p - Centres[i];
            var u = _u[i];
            var v = new Vector2(-u.Y, u.X);
            float du = Math.Max(0, Math.Abs(d.Dot(u)) - _hw[i]), dv = Math.Max(0, Math.Abs(d.Dot(v)) - _hd[i]);
            return MathF.Sqrt(du * du + dv * dv);
        }

        /// <summary>
        /// Whether the point is nearer building <paramref name="self"/>'s middle than any other main building's within 40 m (a
        /// garage or a shed has no plot of its own): the plot boundary halfway between houses.
        /// </summary>
        public bool InPlot(Vector2 p, int self)
        {
            float mine = p.DistanceSquaredTo(Centres[self]);
            int x0 = Math.Clamp((int)((p.X - 40f) / Cell), 0, N - 1), x1 = Math.Clamp((int)((p.X + 40f) / Cell), 0, N - 1);
            int z0 = Math.Clamp((int)((p.Y - 40f) / Cell), 0, N - 1), z1 = Math.Clamp((int)((p.Y + 40f) / Cell), 0, N - 1);
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                    if (_cells[z * N + x] is { } list)
                        foreach (int j in list)
                            if (j != self && _plot[j] && p.DistanceSquaredTo(Centres[j]) < mine) return false;
            return true;
        }
    }

    /// <summary>The carriageways' pieces on a 20 m lattice: the distance from a point to the nearest edge, and the street's direction there.</summary>
    private sealed class RoadReach
    {
        // a piece is listed in the cells within this of it: every question the plan asks is answered nearer than this
        private const float Cell = 20f, Reach = 10f;
        private const int N = (int)(ChunkFormat.TileSizeM / Cell) + 2;   // one cell of margin each way
        private readonly List<Piece>?[] _cells = new List<Piece>?[N * N];
        private List<Core>?[]? _cores;   // the junctions' surfaces (#3357): the arms end at their edge

        /// <summary>A triangle of a junction's surface with its box.</summary>
        private readonly record struct Core(Vector2 A, Vector2 B, Vector2 C, Vector2 Lo, Vector2 Hi);

        /// <summary>A piece of street: how far its carriageway reaches left and right of the line at each end, and what lies beside it.</summary>
        private readonly record struct Piece(Vector2 A, Vector2 B, float L0, float R0, float L1, float R1, float SideL, float SideR)
        {
            private readonly Vector2 _lo = A.Min(B), _hi = A.Max(B);
            private readonly float _half = Math.Max(Math.Max(L0, L1), Math.Max(R0, R1)), _side = Math.Max(SideL, SideR);

            /// <summary>As wide at one end as at the other.</summary>
            public bool Even => L0 == L1 && R0 == R1;

            /// <summary>No point of the edge is nearer than this: what is already beaten needs no closer look.</summary>
            public float AtLeast(Vector2 p) => ToBox(p, _lo, _hi) - _half - _side - 0.001f;

            /// <summary>The nearest point of the line, the distance to it and the reach on that side: the carriageway's, and what lies beside.</summary>
            public (Vector2 On, float D, float Half, float Side) At(Vector2 p)
            {
                var ab = B - A;
                float t = ab.LengthSquared() < 1e-6f ? 0 : Mathf.Clamp((p - A).Dot(ab) / ab.LengthSquared(), 0, 1);
                var on = A + ab * t;
                bool right = ab.Cross(p - A) > 0;   // x east, z south
                return (on, on.DistanceTo(p), right ? R0 + (R1 - R0) * t : L0 + (L1 - L0) * t, right ? SideR : SideL);
            }
        }

        /// <summary>A transition's piece is cut into runs this long (m), each as wide as its strips at both ends.</summary>
        private const float TransitionStep = 4f;
        public bool Empty { get; private set; }

        /// <param name="paths">Footpaths too (a mountain alley's walls keep off them, #2283).</param>
        public RoadReach(RoadTile? roads, bool paths = false)
        {
            Empty = true;
            if (roads == null) return;
            bool byWidth = RoadSurfaces.WidthOnly;   // the check's before
            var transitions = SegmentSections.TransitionsOf(roads);
            for (int si = 0; si < roads.Segments.Count; si++)
            {
                var s = roads.Segments[si];
                if (!Street(s.Class, paths)) continue;
                if ((s.Flags & (RoadFlags.Tunnel | RoadFlags.Bridge)) != 0) continue;
                // the carriageway, and what lies beside it (pavement, verge, bike path): a frontage keeps clear of it all
                float half = s.Width * 0.5f, side = Math.Max(s.Attributes.Left.Reach, s.Attributes.Right.Reach);
                // a piece in transition is as wide as its strips (#3357): four lanes on a 3.3 m Width
                var tr = !byWidth && transitions[si] is { Strips.Count: > 0 } found ? found : null;
                float along = 0;
                for (int i = 0; i + 1 < s.PointCount; i++)
                {
                    var a = new Vector2(s.Points[i * 3], s.Points[i * 3 + 2]);
                    var b = new Vector2(s.Points[i * 3 + 3], s.Points[i * 3 + 5]);
                    if (tr == null) { Add(new Piece(a, b, half, half, half, half, side, side)); continue; }
                    float len = a.DistanceTo(b);
                    int runs = Math.Max(1, (int)MathF.Ceiling(len / TransitionStep));
                    Piece? open = null;   // runs of one unchanging width are one piece
                    for (int r = 0; r < runs; r++)
                    {
                        float f0 = r / (float)runs, f1 = (r + 1) / (float)runs;
                        var (l0, r0) = tr.CarriagewayAt(along + len * f0);
                        var (l1, r1) = tr.CarriagewayAt(along + len * f1);
                        double mid = along + len * (f0 + f1) / 2;
                        var run = new Piece(a.Lerp(b, f0), a.Lerp(b, f1), -l0, r0, -l1, r1, Bands(tr, false, mid), Bands(tr, true, mid));
                        if (open is { } o && o.Even && run.Even && o.L0 == run.L0 && o.R0 == run.R0 && o.SideL == run.SideL && o.SideR == run.SideR)
                            open = new Piece(o.A, run.B, o.L0, o.R0, o.L0, o.R0, o.SideL, o.SideR);
                        else
                        {
                            if (open is { } done) Add(done);
                            open = run;
                        }
                    }
                    if (open is { } last) Add(last);
                    along += len;
                }
            }
            foreach (var j in roads.Junctions)
            {
                if (byWidth || j.Layer != 0 || !Street(j.Class, paths)) continue;
                for (int k = 0; k + 2 < j.Indices.Length; k += 3)
                {
                    Vector2 V(int i) => new(j.Vertices[j.Indices[i] * 3], j.Vertices[j.Indices[i] * 3 + 2]);
                    var (a, b, c) = (V(k), V(k + 1), V(k + 2));
                    _cores ??= new List<Core>?[N * N];
                    var lo = a.Min(b).Min(c);
                    var hi = a.Max(b).Max(c);
                    foreach (int cell in CellsOf(lo, hi, Reach)) (_cores[cell] ??= new()).Add(new Core(a, b, c, lo, hi));
                }
            }
        }

        private static bool Street(RoadClass c, bool paths) => paths && c == RoadClass.Path || c is RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp
            or RoadClass.Major or RoadClass.Road or RoadClass.Minor or RoadClass.Lane or RoadClass.Track or RoadClass.Link or RoadClass.Railway;

        private static float Bands(RoadTransition t, bool right, double at)
        {
            float sum = 0;
            foreach (var (_, width) in t.BandsAt(right, at)) sum += width;
            return sum;
        }

        private void Add(in Piece p)
        {
            float r = Reach + Math.Max(Math.Max(p.L0, p.L1) + p.SideL, Math.Max(p.R0, p.R1) + p.SideR);
            foreach (int cell in CellsOf(p.A.Min(p.B), p.A.Max(p.B), r)) (_cells[cell] ??= new()).Add(p);
            Empty = false;
        }

        private static IEnumerable<int> CellsOf(Vector2 lo, Vector2 hi, float r)
        {
            int x0 = Cl((lo.X - r) / Cell), x1 = Cl((hi.X + r) / Cell), z0 = Cl((lo.Y - r) / Cell), z1 = Cl((hi.Y + r) / Cell);
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++) yield return z * N + x;
        }

        /// <summary>Plan distance to an axis-aligned box, 0 in it.</summary>
        private static float ToBox(Vector2 p, Vector2 lo, Vector2 hi)
        {
            float dx = Math.Max(0, Math.Max(lo.X - p.X, p.X - hi.X)), dz = Math.Max(0, Math.Max(lo.Y - p.Y, p.Y - hi.Y));
            return MathF.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>Plan distance to a triangle, 0 in it.</summary>
        private static float To(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float u = (b - a).Cross(p - a), v = (c - b).Cross(p - b), w = (a - c).Cross(p - c);
            if (u >= 0 && v >= 0 && w >= 0 || u <= 0 && v <= 0 && w <= 0) return 0;
            static float Seg(Vector2 p, Vector2 a, Vector2 b)
            {
                var ab = b - a;
                float t = ab.LengthSquared() < 1e-6f ? 0 : Mathf.Clamp((p - a).Dot(ab) / ab.LengthSquared(), 0, 1);
                return (a + ab * t).DistanceTo(p);
            }
            return Math.Min(Seg(p, a, b), Math.Min(Seg(p, b, c), Seg(p, c, a)));
        }

        private static int Cl(float c) => Math.Clamp((int)Math.Floor(c) + 1, 0, N - 1);

        /// <summary>
        /// Plan distance to the nearest street's outer edge, past its pavements and verges (<paramref name="carriageway"/>: to the
        /// carriageway's edge, for a square paved up to the road), capped at <see cref="Reach"/> (negative on it).
        /// </summary>
        public float Edge(Vector2 p, bool carriageway = false)
        {
            int cell = Cl(p.Y / Cell) * N + Cl(p.X / Cell);
            float best = Reach;
            if (_cells[cell] is { } list)
                foreach (var piece in list)
                {
                    if (piece.AtLeast(p) >= best) continue;
                    var (_, d, half, side) = piece.At(p);
                    best = Math.Min(best, d - half - (carriageway ? 0f : side));
                }
            // a junction's surface is road too: on it, a hand's breadth in
            if (best > -0.1f && _cores?[cell] is { } cores)
                foreach (var core in cores)
                {
                    if (ToBox(p, core.Lo, core.Hi) is > 0 and var box && box - 0.001f >= best) continue;
                    if (To(p, core.A, core.B, core.C) is var far && far <= 0) return -0.1f;
                    best = Math.Min(best, far);
                }
            return best;
        }

        /// <summary>
        /// The nearest point of a street's outer edge (past its pavements and verges; a footpath's own edge), or null with none
        /// within reach (<see cref="Reach"/> of its edge).
        /// </summary>
        public Vector2? Nearest(Vector2 p)
        {
            var list = _cells[Cl(p.Y / Cell) * N + Cl(p.X / Cell)];
            if (list == null) return null;
            float best = Reach;
            Vector2? at = null;
            foreach (var piece in list)
            {
                if (piece.AtLeast(p) >= best) continue;
                var (on, d, half, side) = piece.At(p);
                float edge = d - half - side;
                if (edge >= best || d < 1e-4f) continue;
                best = edge;
                at = on + (p - on) / d * (half + side);
            }
            return at;
        }

        /// <summary>The direction of the nearest carriageway piece (either way along it), or null with none within reach.</summary>
        public Vector2? Direction(Vector2 p)
        {
            var list = _cells[Cl(p.Y / Cell) * N + Cl(p.X / Cell)];
            if (list == null) return null;
            float best = float.MaxValue;
            Vector2? dir = null;
            foreach (var piece in list)
            {
                if (piece.AtLeast(p) >= best) continue;
                var ab = piece.B - piece.A;
                if (ab.LengthSquared() < 1e-6f) continue;
                var (_, on, half, _) = piece.At(p);
                float d = on - half;
                if (d < best) { best = d; dir = ab.Normalized(); }
            }
            return dir;
        }
    }
}
