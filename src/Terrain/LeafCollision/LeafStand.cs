using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain.Construction;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Leaves;

/// <summary>
/// A leaf as its stand-in tile (<see cref="LeafStandIn"/>, #1510): the 1 m grid of its bare ground, its roads and
/// buildings in the tile's frame, its building sites and the doors of its buildings, all as the flat world's chunk
/// build makes them for a tile. Made once per leaf with its collision (<see cref="LeafCollision.Prepare"/>), on a
/// worker, on every peer alike (garage links, stoops and site offices collide), and read again to draw it.
/// </summary>
public sealed class LeafStand
{
    public required CubeKey Leaf { get; init; }

    /// <summary>The leaf's tile name (<see cref="LeafStandIn.Id"/>).</summary>
    public required TileId Id { get; init; }

    /// <summary>The bare ground (not blended to the roads, as a tile's grid), 1 m, quantised.</summary>
    public required ChunkGrid Grid { get; init; }

    /// <summary>
    /// The grid the buildings were planned on (floor lift, doors, shop units): the leaf's ground before the town paving's grade
    /// (#2673), the same as <see cref="Grid"/> where the grade moved nothing. What plans a building again by its tile name (an
    /// interior's entrances, a bot's doors) reads this one, so it finds the leaf's own doors.
    /// </summary>
    public ChunkGrid PlanGrid { get => _planGrid ?? Grid; init => _planGrid = value; }
    private readonly ChunkGrid? _planGrid;

    /// <summary>Each 2 m sample's nearest lattice vertex (−1 off the leaf): the water layer reads the leaf's water through it.</summary>
    public required int[] Nearest { get; init; }

    public RoadTile? Roads { get; init; }
    public BuildingTile? Buildings { get; init; }

    /// <summary>The building sites (#605) planned from the buildings and roads; empty without any.</summary>
    public List<ConstructionSite> Sites { get; init; } = new();

    /// <summary>
    /// The pits the sites dig (#619), in the tile's frame (<see cref="PitsInAnchor"/> in the leaf's): cut into the leaf's
    /// drawn mesh and its collision patches alike (#1653). Empty without any.
    /// </summary>
    public List<PitCut> Pits { get; init; } = new();

    /// <summary>The pits in the leaf's anchor frame, where its lattice is.</summary>
    public List<PitCut> PitsInAnchor()
    {
        var shift = new Vector2((float)LeafStandIn.Offset, (float)LeafStandIn.Offset);
        return Pits.Select(p => p with
        {
            Rect = p.Rect with { Center = p.Rect.Center - shift }, TopOuter = p.TopOuter - shift, TopInner = p.TopInner - shift,
        }).ToList();
    }

    /// <summary>The doors of the buildings (in the tile's frame), as <c>BuildingFootprint.ComputeDoors</c> gives a tile's; null without buildings.</summary>
    public DoorSpot[]? Doors { get; init; }

    /// <summary>
    /// Each solid's houses where it is a row of them (#2711, <see cref="HouseRows"/>), from the leaf's own address section
    /// (#2708) in the tile's frame; null without one, so a leaf built before that section draws its solids whole.
    /// </summary>
    public HouseRowRule.House[]?[]? Rows { get; init; }

    /// <summary>The street lights (#2252, <see cref="StreetLightPlan"/>) in the tile's frame; null with none.</summary>
    public List<StreetLight>? StreetLights { get; init; }

    /// <summary>The street trees (#2289, <see cref="StreetTreeLayout"/>) in the tile's frame, planned with the lights; null with none.</summary>
    public List<StreetTree>? StreetTrees { get; init; }

    /// <summary>What closes the leaf's tunnel and underpass mouths (#3343); null where it has none.</summary>
    public MouthWorks? Mouths { get; init; }
    /// <summary>The sidewalk clutter (#2297, <see cref="StreetClutterPlan"/>) in the tile's frame; null with none.</summary>
    public List<ClutterItem>? Clutter { get; init; }

    /// <summary>The village dressing and the vineyards (#2676), in the tile's frame, planned as a flat tile's; null with none.</summary>
    public TileDressing? Dressing { get; init; }

    /// <summary>
    /// The land cover as drawn and walked on, on the leaf's lattice: a village's town paving as yards and verges (#2388,
    /// <see cref="VillageGround.OnLeaf"/>). The leaf's own cover where that changes nothing.
    /// </summary>
    public byte[]? Cover { get; init; }

    /// <summary>
    /// What collides with the buildings besides their shells, in the tile's frame: the site offices' walls, garage links
    /// and stoops (the faces C2 left to C1), in the buildings' body an open doorway lets a walker through (#1704).
    /// </summary>
    public Vector3[] ExtraFaces { get; init; } = [];

    /// <summary>
    /// The building sites' shells, in the tile's frame (slabs, flights, lifts, walkways and footbridges, both windings): with
    /// the ground, never let through at a door (a raised door's walkway stays underfoot, #1704), as the flat world's.
    /// </summary>
    public Vector3[] SiteFaces { get; init; } = [];

    /// <summary>The sites' graded ground (<see cref="SitePads.Apply"/>, #1731): the collision's and the stand-in grid's, and the drawn mesh's.</summary>
    public List<SitePad> Pads { get; init; } = new();

    /// <summary>The leaf's vertices as walked on (anchor frame): the bare lattice, the roads blended at clearance 0, its sites graded.</summary>
    public float[] Walked { get; init; } = [];

    /// <summary>Whether a point of a leaf's stand-in square is on the leaf itself.</summary>
    public static Func<float, float, bool> OnLeaf(CubeKey key)
    {
        var t = LeafFrames.Swiss.TransformOf(key);
        return (x, z) =>
        {
            var (i, j) = t.LocalToLatticeGuess(x - LeafStandIn.Offset, z - LeafStandIn.Offset);
            return i >= 0 && j >= 0 && i <= t.Cells && j <= t.Cells;
        };
    }

    /// <summary>
    /// The leaf's stand-in from its content and its vertices (anchor frame; the collision's, blended to the roads). The
    /// sites' areas are graded into <paramref name="vertices"/> first (<see cref="Pads"/>), so the grid and all that is
    /// planned on it stand on the graded ground.
    /// </summary>
    /// <param name="drawn">Whether it will be drawn too: a server's leaves plan no vine rows (they do not collide).</param>
    /// <summary>Stopwatch ticks spent on the plan's own grid (<c>planBare</c>, #2673), for the grade's cost line.</summary>
    public static long PlanTicks;

    public static LeafStand Make(CubeLeafContent leaf, float[] bare, int side, Action<float[]>? blend = null, bool drawn = true,
        float[]? planBare = null, Func<float, float, bool>? underRoad = null)
    {
        var id = LeafStandIn.Id(leaf.Key);
        var nearest = new int[WaterTile.Size * WaterTile.Size];
        var roads = leaf.Roads is { Segments.Count: > 0 } r ? LeafStandIn.Roads(r, id) : null;
        var buildings = leaf.Buildings is { Buildings.Count: > 0 } b ? LeafStandIn.Buildings(b, id) : null;
        // town blocks filed as sheds, garages or works read as buildings (#2385), as a tile's are where it loads (#2672): before
        // the sites, the doors and the facades read the kinds, on every peer alike. Its blocks of houses (#2672) by the leaf's
        // own address section (#2837): part of the leaf, so the server and every client have the same answer at once. A leaf
        // without one keeps what the leaf build read (never a wait for the LV95 files here: the ground stands on this)
        var addresses = buildings != null && leaf.Addresses is { } section ? AddressesOnLeaf.OfSection(leaf.Key, section) : null;
        if (buildings != null) TownBlocks.Apply(buildings, addresses);
        // a terminal or a hangar by its apron stays a hall (#3036), by the leaf's cover on the stand-in's grid
        if (buildings != null && leaf.Cover is { } leafCover && TownWorks.WantsCover(buildings))
            TownWorks.NoteCover(buildings, LeafStandIn.Cover(leafCover, LeafFrames.Swiss.TransformOf(leaf.Key), side));
        // its rows of houses (#2711), before the doors: a shop front stops at the house next door (#2715)
        if (buildings != null && addresses != null) buildings.Houses = HouseRows.For(buildings, addresses);
        var planned = buildings != null && SitePlans.HasSite(buildings) ? SitePlans.For(buildings, roads) : new List<ConstructionSite>();
        // the roads blended first, then the sites graded over it: a site's area keeps off the carriageway, and a road's blend
        // reaching into it (a raised road beside a yard) left a step a machine could not climb
        var vertices = (float[])bare.Clone();
        blend?.Invoke(vertices);
        var pads = PadsOf(planned, vertices);
        SitePads.Apply(vertices, pads);
        bool planned0 = planBare != null && buildings != null;
        var grid = LeafStandIn.Grid(id, vertices, side, nearest, out var rastered, keep: planned0);
        // each ground floor lifted to the street walk in front of it (#2271), as the flat chain lifts a tile's (#3031): before
        // the doors, sites, rows and the mesh read the floors, on every peer alike; under it the plinth and cellar vents (#2423)
        // the town paving's grade (#2673) never changes a building's plan: the floors and the doors are read off the ground as
        // the leaf had it (planBare), so a forecourt graded a few metres out moves no door, unit or floor. The facade's foot keeps
        // its height (PavingGrade.FootM), so a sill still meets the ground it stands on
        var planGrid = grid;
        if (planBare != null && buildings != null)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var plan = (float[])planBare.Clone();
            blend?.Invoke(plan);
            SitePads.Apply(plan, pads);
            // the same grid as one built from the plan's vertices: only where the grade moved a point (#3169)
            var moved = new bool[side * side];
            bool any = false;
            for (int k = 0; k < moved.Length; k++)
            {
                float p = plan[k * 3 + 1], w = vertices[k * 3 + 1];
                if (p != w && !(float.IsNaN(p) && float.IsNaN(w))) moved[k] = any = true;
            }
            if (any) planGrid = LeafStandIn.Patched(id, rastered!, plan, side, moved);
            Interlocked.Add(ref PlanTicks, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
        }
        if (buildings != null) FloorLift.Apply(buildings, planGrid, roads);

        var sites = new List<ConstructionSite>();
        DoorSpot[]? doors = null;
        List<StreetLight>? lights = null;
        List<StreetTree>? streetTrees = null;
        List<ClutterItem>? clutter = null;
        var extra = new List<Vector3>();
        var siteFaces = new List<Vector3>();
        var pits = new List<PitCut>();
        if (buildings != null)
        {
            if (planned.Count > 0)
            {
                sites = planned;
                if (SiteShellBuilder.Build(buildings, sites, grid, mesh: false, collision: true) is { } shells)
                {
                    // slabs, flights, lifts and footbridges go both ways round (#1653): the flat world's road cells
                    // that hold them collide with back faces too, a patch with front faces only
                    siteFaces.AddRange(BothWindings(shells.Faces));
                    // the site offices' walls are a building's (#822)
                    extra.AddRange(shells.OfficeFaces);
                    pits = shells.Pits;
                }
            }
            // a door its plan has no doorway for is not there (#1766)
            var rawDoors = BuildingFootprint.ComputeDoors(buildings, roads, planGrid, sites);
            doors = DoorWarden.Openable(buildings, rawDoors);
            // the street lights (#2252), from the doors before the warden's filter: their poles collide like a building
            // and the street trees (#2289) on the same slots, their trunks in pits colliding too
            var ownTrees = leaf.Trees is { Count: > 0 } lt ? LeafStandIn.Trees(lt) : null;
            if (StreetLightPlan.For(roads, buildings, rawDoors, ownTrees) is { } plan)
            {
                // the Swiss families only on a Swiss leaf (#2470; the leaf's profile: a stand-in road tile's copy has none); an
                // Ontario leaf's lights are its furniture's, added below
                if (StreetLightPlan.Swiss(leaf.Profile) && plan.Lights.Count > 0)
                {
                    lights = plan.Lights;
                    extra.AddRange(Terrain.StreetLights.CollisionFaces(lights));
                }
                if (plan.Trees.Count > 0)
                {
                    streetTrees = plan.Trees;
                    extra.AddRange(Terrain.StreetLights.TrunkFaces(streetTrees));
                }
            }
            // the sidewalk clutter (#2297): its solid pieces collide like the poles
            if (StreetClutterPlan.For(roads, buildings, rawDoors, ownTrees, RulesProfile.Of(leaf.Profile).Street, OnLeaf(leaf.Key)) is { } placed)
            {
                clutter = placed;
                extra.AddRange(StreetClutterPlan.CollisionFaces(placed));
            }
            // a garage door's access road is drivable ground (#558), a stoop's steps are climbed (#1417)
            extra.AddRange(BuildingMeshBuilder.LinkFaces(doors));
            extra.AddRange(BuildingMeshBuilder.StoopFaces(doors));
            extra.AddRange(BuildingMeshBuilder.PorchFaces(buildings, doors));
        }
        // the village dressing (#2267) and the vineyards (#2530), as the flat world's chunk build plans them (#2676): their solid
        // pieces with the ground, both ways round like the sites' (a door's steps are a ramp, a patch collides front faces only)
        var vineCover = Vineyard.VineyardBuilder.HasVineyard(leaf.Cover)
            ? LeafStandIn.Cover(leaf.Cover!, LeafFrames.Swiss.TransformOf(leaf.Key), side) : null;
        var ground = ChunkManager.GroundByClass ? VillageGround.OnLeaf(leaf.Cover, buildings, leaf.Key, id, bare, side, vertices,
            doors?.Select(d => new DoorFoot(new Vector2(d.Position.X, d.Position.Z), new Vector2(d.Outward.X, d.Outward.Z))).ToArray(), underRoad) : leaf.Cover;
        var dressing = TileDressing.Plan(id, grid, buildings, roads, doors, vineCover, drawn,
            ground != null && Village.VillagePlan.HasEstate(buildings) ? LeafStandIn.Cover(ground, LeafFrames.Swiss.TransformOf(leaf.Key), side) : null);
        if (dressing != null) siteFaces.AddRange(BothWindings(dressing.Faces()));
        // the placed Ontario cobra heads lit, with or without buildings (#2470): lenses and pools, their poles the furniture's
        if (OntarioFurniture.Lights(roads) is { Count: > 0 } cobras) lights = [.. lights ?? [], .. cobras];
        // the tunnel and underpass mouths' faces, and the walls and railings along the edges over their trenches (#3343): with the
        // ground, both ways round
        var mouths = roads != null ? MouthWorks.Plan(roads, grid) : null;
        // and along every street in a settlement that drops beside its edge, the same wall and railing (#3527)
        if (roads != null && buildings != null) mouths = MouthWorks.With(mouths, MouthWorks.PlanStreets(roads, grid, StreetWalls(buildings, id, doors, sites, lights, streetTrees, clutter), mouths));
        if (mouths != null) siteFaces.AddRange(BothWindings(mouths.Collision(grid).ToArray()));
        return new LeafStand
        {
            Leaf = leaf.Key, Id = id, Grid = grid, PlanGrid = planGrid, Nearest = nearest, Roads = roads, Buildings = buildings,
            Sites = sites, Pits = pits, Doors = doors,
            Rows = buildings?.Houses,
            StreetLights = lights, StreetTrees = streetTrees, Clutter = clutter, Dressing = dressing, Mouths = mouths,
            Cover = ground,
            ExtraFaces = extra.ToArray(), SiteFaces = siteFaces.ToArray(), Pads = pads, Walked = vertices,
        };
    }

    /// <summary>Each site's pad (<see cref="SitePad"/>): its area in the anchor frame, at the mean height of the ground in it; none where it holds no vertex.</summary>
    public static List<SitePad> PadsOf(IReadOnlyList<ConstructionSite> sites, float[] vertices)
    {
        var pads = new List<SitePad>(sites.Count);
        var shift = new Vector2((float)LeafStandIn.Offset, (float)LeafStandIn.Offset);
        foreach (var site in sites)
        {
            var a = site.Area;
            var rect = new SiteRect(a.Center - shift, a.AxisU, a.Width, a.Depth);
            double sum = 0;
            int count = 0;
            for (int k = 0; k + 2 < vertices.Length; k += 3)
            {
                float y = vertices[k + 1];
                if (float.IsNaN(y) || !rect.Contains(new Vector2(vertices[k], vertices[k + 2]))) continue;
                sum += y;
                count++;
            }
            if (count > 0) pads.Add(new SitePad(rect.Center, rect.AxisU, rect.Width, rect.Depth, (float)(sum / count)));
        }
        return pads;
    }

    /// <summary>Every triangle twice, once each way round: a one-sided body collides with it from both sides.</summary>
    public static Vector3[] BothWindings(Vector3[] faces)
    {
        var both = new Vector3[faces.Length * 2];
        for (int k = 0; k + 2 < faces.Length; k += 3)
        {
            both[2 * k] = faces[k]; both[2 * k + 1] = faces[k + 1]; both[2 * k + 2] = faces[k + 2];
            both[2 * k + 3] = faces[k]; both[2 * k + 4] = faces[k + 2]; both[2 * k + 5] = faces[k + 1];
        }
        return both;
    }

    /// <summary>A point of the tile's frame in the leaf's anchor frame.</summary>
    public static Vector3 ToAnchor(Vector3 p) => new(p.X - (float)LeafStandIn.Offset, p.Y, p.Z - (float)LeafStandIn.Offset);

    /// <summary>The tile's frame in the leaf's anchor frame: a shift.</summary>
    public static Transform3D TileInAnchor => new(Basis.Identity, new Vector3(-(float)LeafStandIn.Offset, 0, -(float)LeafStandIn.Offset));

    /// <summary>
    /// What a street's wall needs to know of a leaf (#3527): a point is in a village or a town by the settlement vote, and the strip out
    /// from an edge point is taken by a door (3 m), its drive or stoop, a building, a site (3 m round its area), or a lamp, tree or
    /// piece of clutter on the wall's line (the wall ends there).
    /// </summary>
    internal static MouthWorks.StreetContext StreetWalls(BuildingTile buildings, TileId id, DoorSpot[]? doors, List<ConstructionSite>? sites,
        List<StreetLight>? lights, List<StreetTree>? trees, List<ClutterItem>? clutter)
    {
        var map = SettlementMap.For(buildings, id);
        var footprints = new FootprintGrid(buildings);
        var doorsAt = doors?.Select(d => new Vector2(d.Position.X, d.Position.Z)).ToArray() ?? [];
        var ways = BuildingMeshBuilder.LinkFaces(doors).Concat(BuildingMeshBuilder.StoopFaces(doors)).ToArray();
        var objects = new List<Vector2>();
        if (lights != null) objects.AddRange(lights.Select(l => new Vector2(l.Foot.X, l.Foot.Z)));
        if (trees != null) objects.AddRange(trees.Select(t => new Vector2(t.X, t.Z)));
        if (clutter != null) objects.AddRange(clutter.Select(c => new Vector2(c.Foot.X, c.Foot.Z)));
        bool InWay(Vector2 p)
        {
            for (int t = 0; t + 2 < ways.Length; t += 3)
            {
                Vector2 a = new(ways[t].X, ways[t].Z), b = new(ways[t + 1].X, ways[t + 1].Z), c = new(ways[t + 2].X, ways[t + 2].Z);
                float d1 = (b - a).Cross(p - a), d2 = (c - b).Cross(p - b), d3 = (a - c).Cross(p - c);
                if (!((d1 < 0 || d2 < 0 || d3 < 0) && (d1 > 0 || d2 > 0 || d3 > 0))) return true;
            }
            return false;
        }
        bool BySite(Vector2 p)
        {
            if (sites == null) return false;
            foreach (var s in sites)
            {
                var r = s.Area;
                var rel = p - r.Center;
                if (Math.Abs(rel.Dot(r.AxisU)) < r.Width / 2 + 3f && Math.Abs(rel.Dot(r.AxisV)) < r.Depth / 2 + 3f) return true;
            }
            return false;
        }
        return new MouthWorks.StreetContext(
            p => map.At(p.X, p.Y) >= SettlementClass.Village,
            (p, o) =>
            {
                foreach (var d in doorsAt) if (d.DistanceSquaredTo(p) < 9f) return true;
                if (footprints.Inside(p.X + o.X * 0.3f, p.Y + o.Y * 0.3f) || footprints.Inside(p.X + o.X, p.Y + o.Y)) return true;
                if (InWay(p + o * 0.3f) || InWay(p - o * 0.3f)) return true;
                var line = p + o * 0.12f;
                foreach (var q in objects) if (q.DistanceSquaredTo(line) < 0.36f) return true;
                return BySite(p);
            });
    }
}
