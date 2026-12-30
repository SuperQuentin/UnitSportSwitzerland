using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Where a tile's street lights stand (#2252): a pure function of the tile's roads, buildings and doors, so every peer and
/// the server place the same poles (and collide with them). The passes, in order:
/// <list type="number">
/// <item><b>Old town lanes</b> (<see cref="SettlementClass.OldTown"/>, any street or footway between facades): along each
/// chain, every <see cref="CableSpacing"/>, a pendant on a cable from wall to wall where the walls stand at most
/// <see cref="CableMaxWidth"/> apart, else a wall arm on the nearer wall (sides alternating) where one stands within
/// <see cref="BracketReach"/>; wider old-town streets fall to the kerb pass (candelabra).</item>
/// <item><b>Kerbs</b>: one <see cref="KerbSlots"/> request whose spacing and pole follow the settlement class at each slot
/// (<see cref="SpacingFor"/>, <see cref="PieceFor"/>): staggered on wide streets, one side on narrow ones, none in open
/// country or a hamlet, clear of doors and driveways (<see cref="KerbSlots.BlockDoor"/>), stops, crossings and corners.</item>
/// <item><b>Gaps</b> (#2307): along every town street (<see cref="GapClasses"/>), a stretch no lamp's pool comes within
/// <see cref="GapReach"/> of the spacing of, where the sidewalk left no room for a pole (a centre's 1.2 m sidewalks), gets a
/// lamp on the nearer facade within <see cref="BracketReach"/>: an old town's wall arm, a newer street's LED arm.</item>
/// <item><b>Bridges</b> (#2340): a street's road bridge in a lit place (no chain of the kerb pass: its deck is not the ground)
/// gets lamps on its edge beams, staggered, at the deck's height: candelabra on an old town's or a centre's bridges
/// (<see cref="CandelabraSpacing"/>), else the street's own pole at its spacing. Their pools stay on the deck.</item>
/// <item><b>Junctions</b> (#2340): a town crossing or square at least <see cref="JunctionMinSize"/> across that no pool lights
/// gets a pendant on a cable between two facing walls through its middle (at most <see cref="JunctionCableMax"/>), else a lamp
/// on the nearest wall within <see cref="JunctionWallReach"/>. Before #2340 a centre's crossings, its widest paving, were dark.</item>
/// </list>
/// The bridges and junctions run before the gaps, so a street's end beside a lit bridge or crossing takes no second lamp.
/// Spacing from the usual ratio of about four times the light-point height (8 m: 28-32 m; 6 m: 26-30 m), lengthened in
/// villages, where Swiss lighting is sparse (one side, 35-40 m). Sources and what is assumed: <c>docs/notes/world/street-lights.md</c>.
/// </summary>
public static class StreetLightPlan
{
    /// <summary>Old town: a pendant or wall arm every this many metres along a lane.</summary>
    public const float CableSpacing = 17f;

    /// <summary>Walls at most this far apart carry a cable across; past it, wall arms.</summary>
    public const float CableMaxWidth = 15f, CableMinWidth = 3f;

    /// <summary>A wall arm hangs on a wall at most this far from the lane's middle.</summary>
    public const float BracketReach = 10f;

    /// <summary>A stretch is dark when no pool lies within this share of its spacing (between two lamps a spacing apart: half).</summary>
    public const float GapReach = 0.75f;

    /// <summary>A lamp on a bridge stands this far inside the deck's edge: the middle of BridgeBuilder's 0.5 m edge beam.</summary>
    public const float BridgeEdge = 0.25f;

    /// <summary>Candelabra on a bridge: one every this many metres, sides alternating (a town's bridges are lit more closely).</summary>
    public const float CandelabraSpacing = 14f;

    /// <summary>A junction at least this long on its longer side gets a lamp of its own where none lights it.</summary>
    public const float JunctionMinSize = 12f;

    /// <summary>A cable over a junction spans at most this far, wall to wall; past it, a wall lamp within <see cref="JunctionWallReach"/>.</summary>
    public const float JunctionCableMax = 30f, JunctionWallReach = 14f;

    /// <summary>A carriageway narrower than this is a lane (#2389): its lamps throw the smaller, tighter pool of a narrow street.</summary>
    public const float NarrowWidth = 7f;

    /// <summary>Whether a street this wide gets a narrow street's pool (<see cref="StreetLight.Narrow"/>).</summary>
    public static bool NarrowStreet(float width) => width < NarrowWidth;

    /// <summary>The classes whose dark stretches get a facade lamp: a town's, its walls at the street.</summary>
    public static bool GapClasses(SettlementClass c) => c is SettlementClass.OldTown or SettlementClass.CityCentre or SettlementClass.CityResidential;

    /// <summary>A carriageway this wide or wider gets lights on both sides, staggered.</summary>
    public const float StaggerFrom = StreetLamps.StaggerFrom;

    /// <summary>The spacing of kerb lights by settlement class (0: none).</summary>
    public static float SpacingFor(SettlementClass c) => StreetLamps.SpacingFor(c);

    /// <summary>The pole a kerb slot gets by its class and sidewalk.</summary>
    public static StreetLightPiece PieceFor(in KerbSlot slot) => slot.Class switch
    {
        SettlementClass.OldTown => StreetLightPiece.OldTownCandelabra,
        SettlementClass.CityCentre => slot.SidewalkWidth >= 3f ? StreetLightPiece.CityTwin : StreetLightPiece.CityLed,
        SettlementClass.CityResidential => StreetLightPiece.ResidentialLed,
        SettlementClass.Suburb => StreetLightPiece.SuburbPost,
        SettlementClass.MountainVillage => StreetLightPiece.MountainWood,
        _ => StreetLightPiece.VillageConcrete,
    };

    /// <summary>
    /// What the plan read and made (checks and the probe): the lights, and the street trees (#2289) planted on the same slots after
    /// them (<see cref="StreetTreeLayout"/>).
    /// </summary>
    public sealed record Result(List<StreetLight> Lights, SettlementMap Map, KerbSlots Slots, int Cables, int Brackets, int Poles,
        List<StreetTree> Trees);

    private sealed record Cached(RoadTile Roads, int TreeCount, Result? Result);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, Cached> Cache = new();

    /// <summary>
    /// <see cref="Plan"/>, kept per building tile (or road tile with none) and its road tile while they live: the visual and the
    /// collision builds of a tile, and every rebuild, ask for it (~170 ms on a dense centre). Door positions do not depend
    /// on the ground grid the door pass was given, so the first caller's doors stand for all. <paramref name="trees"/>: the tile's
    /// own tree list (<c>.trees</c>), which the street trees keep clear of and add pits to; every caller passes it.
    /// </summary>
    public static Result? For(RoadTile? roads, BuildingTile? buildings, IReadOnlyList<DoorSpot>? doors, IReadOnlyList<TreeInstance>? trees)
        => ForCached(roads, buildings, doors, trees);

    /// <summary>
    /// The lights a tile draws (#2470): the plan's Swiss families where the tile's street look is Swiss (its rules profile's
    /// column, <see cref="Swiss"/>), and every tile's placed Ontario cobra heads lit (<see cref="OntarioFurniture.Lights"/>). An
    /// Ontario leaf's furniture is its lighting: the Swiss plan keeps its street trees there, not its lamps.
    /// </summary>
    public static List<StreetLight> Lit(Result? plan, RoadTile? roads)
    {
        var lit = OntarioFurniture.Lights(roads);
        if (Swiss(roads) && plan is { Lights.Count: > 0 }) lit.InsertRange(0, plan.Lights);
        return lit;
    }

    /// <summary>Whether the Swiss families light <paramref name="roads"/>' tile: its profile's street look is Switzerland's (#2470).</summary>
    public static bool Swiss(RoadTile? roads) => roads == null || Swiss(roads.Profile);

    /// <summary>Whether the Swiss families light a tile of <paramref name="profile"/> (#2470).</summary>
    public static bool Swiss(RulesProfileId profile) => RulesProfile.Of(profile).Street == StreetLook.Swiss;

    private static Result? ForCached(RoadTile? roads, BuildingTile? buildings, IReadOnlyList<DoorSpot>? doors, IReadOnlyList<TreeInstance>? trees)
    {
        if (roads == null) return null;
        object key = (object?)buildings ?? roads;
        int treeCount = trees?.Count ?? -1;
        lock (Cache)
            if (Cache.TryGetValue(key, out var hit) && ReferenceEquals(hit.Roads, roads) && hit.TreeCount == treeCount) return hit.Result;
        var result = Plan(roads, buildings, doors, trees);
        lock (Cache) Cache.AddOrUpdate(key, new Cached(roads, treeCount, result));
        return result;
    }

    /// <summary>
    /// The tile's street lights. <paramref name="doors"/>: every door of its buildings as <c>ComputeDoors</c> gives them (before
    /// the warden's filter, which differs between peers), kept clear with their driveways. Null roads: none.
    /// </summary>
    public static Result? Plan(RoadTile? roads, BuildingTile? buildings, IReadOnlyList<DoorSpot>? doors, IReadOnlyList<TreeInstance>? trees = null)
    {
        if (roads == null || roads.Segments.Count == 0) return null;
        var map = SettlementMap.For(buildings, roads.Id);
        var grid = new FootprintGrid(buildings);
        // the kerb lamps spaced by the map with its holes filled; the old town's cables and arms by the tile's own classes
        var slots = KerbSlots.FromTile(roads, StreetLamps.Map(map), grid.Solids > 0 ? grid.Near : null);
        // the road as drawn (#3335): a transition's or a junction's lanes past the plain width; the shared index of the tile, built on first ask
        slots.Drawn = (x, z) => RoadSurfaces.Of(roads).OnRoad(x, z);
        if (doors != null)
            foreach (var d in doors)
                if (d.Width > 0) slots.BlockDoor(d.Position.X, d.Position.Z, d.Outward.X, d.Outward.Z, d.Width, d.Vehicle);
        var lights = new List<StreetLight>();
        int cables = 0, brackets = 0;
        if (grid.Solids > 0) OldTown(slots, map, grid, lights, ref cables, ref brackets);
        int before = lights.Count;
        Kerbs(roads, slots, lights);
        var lit = StreetLamps.Map(map);
        var pools = new PoolIndex(lights);
        Bridges(roads, lit, lights, pools);
        if (grid.Solids > 0)
        {
            Junctions(roads, slots, lit, grid, lights, pools, ref cables, ref brackets);
            Gaps(slots, lit, grid, lights, pools, ref brackets);
        }
        // the street trees (#2289) after the lamps, on the same slots: never on a lamp, a door, a stop, a crossing or a bay
        var streetTrees = StreetTrees.Enabled
            ? StreetTreeLayout.Plan(slots, trees, StreetTrees.InTile(roads.Id), grid.Solids > 0 ? (x, z) => grid.Near(x, z, 0.3f) : null, map, roads)
            : new List<StreetTree>();
        return new Result(lights, map, slots, cables, brackets, lights.Count - before, streetTrees);
    }

    private static void OldTown(KerbSlots slots, SettlementMap map, FootprintGrid grid, List<StreetLight> lights, ref int cables, ref int brackets)
    {
        foreach (var chain in slots.Chains)
        {
            if (chain.Class is RoadClass.Major && chain.Width >= 9f) continue;   // a through road: poles
            var pts = chain.Points;
            int n = chain.PointCount;
            if (n < 2) continue;
            var at = new float[n];
            for (int i = 1; i < n; i++)
                at[i] = at[i - 1] + new Vector2(pts[i * 3] - pts[i * 3 - 3], pts[i * 3 + 2] - pts[i * 3 - 1]).Length();
            float length = at[^1];
            if (length < 6f) continue;
            bool leftWall = false;
            for (float s = MathF.Min(CableSpacing * 0.5f, length * 0.5f); s <= length - 2f; )
            {
                var (c, dir, grade) = Along(pts, at, s);
                if (map.At(c.X, c.Z) != SettlementClass.OldTown || slots.NearJunction(c.X, c.Z, 1.5f)) { s += 4f; continue; }
                var across = new Vector3(-dir.Z, 0, dir.X);
                float right = grid.Facade(c.X, c.Z, across.X, across.Z, CableMaxWidth);
                float left = grid.Facade(c.X, c.Z, -across.X, -across.Z, CableMaxWidth);
                // the ray starts inside a building (an arcade, a passage): no lamp here
                if (right == 0 || left == 0) { s += 4f; continue; }
                bool placed = false;
                if (!float.IsNaN(right) && !float.IsNaN(left) && right + left <= CableMaxWidth && right + left >= CableMinWidth)
                {
                    // the cable's feet at the walls (a few cm out), the lamp over the lane's middle
                    var a = c - across * (left - 0.05f);
                    float span = right + left - 0.1f;
                    var mid = a + across * (span * 0.5f);
                    lights.Add(new StreetLight(StreetLightPiece.OldTownCable, a, across, span, mid with { Y = c.Y }, dir, grade, Narrow: true));
                    slots.Block(mid.X, mid.Z, span * 0.5f + 3f);
                    cables++;
                    placed = true;
                }
                else
                {
                    // a wall arm on the nearer wall within reach, alternating sides where both are near
                    bool useLeft = !float.IsNaN(left) && left <= BracketReach && (float.IsNaN(right) || right > BracketReach || leftWall);
                    bool useRight = !useLeft && !float.IsNaN(right) && right <= BracketReach;
                    if (useLeft || useRight)
                    {
                        float d = (useLeft ? left : right) - 0.05f;
                        var outward = useLeft ? across : -across;   // out of the wall, towards the lane
                        var wall = c - outward * d;
                        lights.Add(new StreetLight(StreetLightPiece.OldTownBracket, wall, outward, 0,
                            (wall + outward * StreetLights.Reach(StreetLightPiece.OldTownBracket)) with { Y = c.Y }, dir, grade, Narrow: true));
                        slots.Block(c.X, c.Z, 8f);
                        leftWall = !useLeft;
                        brackets++;
                        placed = true;
                    }
                }
                s += placed ? CableSpacing : 4f;
            }
        }
    }

    /// <summary>
    /// The dark stretches of the town streets after the kerb pass: walking each street chain, a station no pool comes within
    /// <see cref="GapReach"/> of the spacing of gets a lamp on the nearer facade within <see cref="BracketReach"/> (beyond the
    /// carriageway's edge), then the walk moves on a spacing. Lanes beside a lit boulevard (#2286) lie in its pools' reach.
    /// </summary>
    private static void Gaps(KerbSlots slots, SettlementMap lit, FootprintGrid grid, List<StreetLight> lights, PoolIndex pools, ref int brackets)
    {
        foreach (var chain in slots.Chains)
        {
            if (!KerbSlots.IsStreet(chain.Class)) continue;
            var pts = chain.Points;
            int n = chain.PointCount;
            if (n < 2) continue;
            var at = new float[n];
            for (int i = 1; i < n; i++)
                at[i] = at[i - 1] + new Vector2(pts[i * 3] - pts[i * 3 - 3], pts[i * 3 + 2] - pts[i * 3 - 1]).Length();
            float length = at[^1];
            if (length < 6f) continue;
            for (float s = MathF.Min(4f, length * 0.5f); s <= length - 2f; )
            {
                var (c, dir, grade) = Along(pts, at, s);
                var cls = lit.At(c.X, c.Z);
                float spacing = SpacingFor(cls);
                if (!GapClasses(cls) || spacing <= 0 || slots.NearJunction(c.X, c.Z, 1.5f) || pools.Near(c, spacing * GapReach)) { s += 4f; continue; }
                var across = new Vector3(-dir.Z, 0, dir.X);
                float right = grid.Facade(c.X, c.Z, across.X, across.Z, BracketReach);
                float left = grid.Facade(c.X, c.Z, -across.X, -across.Z, BracketReach);
                // the ray starts inside a building (an arcade, a passage): no lamp here; a wall must stand past the carriageway
                if (right == 0 || left == 0) { s += 4f; continue; }
                float edge = chain.Width * 0.5f;
                bool okL = !float.IsNaN(left) && left > edge, okR = !float.IsNaN(right) && right > edge;
                if (!okL && !okR) { s += 4f; continue; }
                bool useLeft = okL && (!okR || left <= right);
                var piece = cls == SettlementClass.OldTown ? StreetLightPiece.OldTownBracket : StreetLightPiece.CityWall;
                float d = (useLeft ? left : right) - 0.05f;
                var outward = useLeft ? across : -across;   // out of the wall, towards the street
                var wall = c - outward * d;
                var pool = StreetLights.PoolCentre(piece, wall, outward) with { Y = c.Y };
                lights.Add(new StreetLight(piece, wall, outward, 0, pool, dir, grade, Narrow: true));
                pools.Add(pool);
                slots.Block(wall.X, wall.Z, 4f);
                brackets++;
                s += spacing;
            }
        }
    }

    /// <summary>The pools placed so far, by 32 m cell: whether a point is lit, for the passes that fill what the kerbs left dark.</summary>
    private sealed class PoolIndex
    {
        private const float Cell = 32f;
        private readonly Dictionary<(int, int), List<Vector2>> _cells = new();

        public PoolIndex(List<StreetLight> lights)
        {
            foreach (var l in lights) Add(l.Pool);
        }

        public void Add(Vector3 p)
        {
            var key = ((int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Z / Cell));
            if (!_cells.TryGetValue(key, out var l)) _cells[key] = l = new List<Vector2>();
            l.Add(new Vector2(p.X, p.Z));
        }

        public bool Near(Vector3 c, float r)
        {
            int x0 = (int)MathF.Floor((c.X - r) / Cell), x1 = (int)MathF.Floor((c.X + r) / Cell);
            int z0 = (int)MathF.Floor((c.Z - r) / Cell), z1 = (int)MathF.Floor((c.Z + r) / Cell);
            var at = new Vector2(c.X, c.Z);
            for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                    if (_cells.TryGetValue((x, z), out var l))
                        foreach (var q in l)
                            if (q.DistanceSquaredTo(at) <= r * r) return true;
            return false;
        }
    }

    /// <summary>The lamp a bridge of a place carries: candelabra on a town's show bridges, else the street's own pole.</summary>
    public static StreetLightPiece BridgePiece(SettlementClass c) => c switch
    {
        SettlementClass.OldTown or SettlementClass.CityCentre => StreetLightPiece.OldTownCandelabra,
        SettlementClass.CityResidential => StreetLightPiece.ResidentialLed,
        SettlementClass.Suburb => StreetLightPiece.SuburbPost,
        SettlementClass.MountainVillage => StreetLightPiece.MountainWood,
        _ => StreetLightPiece.VillageConcrete,
    };

    /// <summary>
    /// A street's road bridges (#2340): on each deck piece (a bridge segment of a street class above the ground), lamps on the
    /// edge beams at its middle's spacing, sides alternating, standing at the deck's height. The pool is kept on the deck: pulled
    /// in from the edge so it does not hang over the river or the street below.
    /// </summary>
    private static void Bridges(RoadTile roads, SettlementMap lit, List<StreetLight> lights, PoolIndex pools)
    {
        // the decks of each layer as drawn (#3335), built only for a layer that has a lamp: one deck's lamp on the inside of a bend, or
        // beside a parallel deck, would stand on the next one
        Dictionary<int, RoadSurfaces>? decks = null;
        foreach (var seg in roads.Segments)
        {
            if ((seg.Flags & RoadFlags.Bridge) == 0 || seg.Attributes.Layer <= 0 || !KerbSlots.IsStreet(seg.Class) || seg.PointCount < 2) continue;
            var pts = seg.Points;
            int n = seg.PointCount;
            var at = new float[n];
            for (int i = 1; i < n; i++)
                at[i] = at[i - 1] + new Vector2(pts[i * 3] - pts[i * 3 - 3], pts[i * 3 + 2] - pts[i * 3 - 1]).Length();
            float length = at[^1];
            if (length < 6f) continue;
            var (mid, _, _) = Along(pts, at, length * 0.5f);
            var cls = lit.At(mid.X, mid.Z);
            float spacing = SpacingFor(cls);
            if (spacing <= 0) continue;
            var piece = BridgePiece(cls);
            if (piece == StreetLightPiece.OldTownCandelabra) spacing = MathF.Min(spacing, CandelabraSpacing);
            float half = seg.Width * 0.5f + BridgeEdge;
            float r = StreetLights.PoolRadius(piece);
            float side = 1f;
            for (float s = MathF.Min(spacing * 0.5f, length * 0.5f); s <= length - 1f; s += spacing)
            {
                var (c, dir, grade) = Along(pts, at, s);
                c.Y += RoadMeshBuilder.BridgeLift;   // the deck is drawn above the bridge's line: the lamp and its pool on it
                var across = new Vector3(-dir.Z, 0, dir.X);
                var foot = c + across * (side * half);
                int layer = seg.Attributes.Layer;
                decks ??= new();
                if (!KerbSlots.ByWidth && (decks.TryGetValue(layer, out var deck) ? deck : decks[layer] = RoadSurfaces.DecksOf(roads, layer)).OnRoad(foot.X, foot.Z))
                {
                    side = -side;
                    continue;
                }
                var front = across * -side;   // from the edge towards the carriageway
                // the pool's middle at most so far out that its edge stays on the deck
                var pool = c + across * (side * MathF.Max(0f, half - r * 0.8f));
                lights.Add(new StreetLight(piece, foot, front, 0, pool, dir, grade, NarrowStreet(seg.Width), Deck: true));
                pools.Add(pool);
                side = -side;
            }
        }
    }

    /// <summary>
    /// A town's crossings and squares that the kerbs left dark (#2340): for each junction of a street on the ground at least
    /// <see cref="JunctionMinSize"/> across in a <see cref="GapClasses"/> place with no pool within <see cref="GapReach"/> of the
    /// spacing of its middle, a pendant on a cable between the two walls that face each other most closely through the middle
    /// (as Swiss towns hang them over a crossing), else a lamp on the nearest wall within <see cref="JunctionWallReach"/>.
    /// </summary>
    private static void Junctions(RoadTile roads, KerbSlots slots, SettlementMap lit, FootprintGrid grid, List<StreetLight> lights,
        PoolIndex pools, ref int cables, ref int brackets)
    {
        foreach (var j in roads.Junctions)
        {
            if (j.Layer != 0 || !KerbSlots.IsStreet(j.Class) || j.VertexCount < 3) continue;
            var v = j.Vertices;
            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            var c = Vector3.Zero;
            for (int i = 0; i < j.VertexCount; i++)
            {
                minX = MathF.Min(minX, v[i * 3]); maxX = MathF.Max(maxX, v[i * 3]);
                minZ = MathF.Min(minZ, v[i * 3 + 2]); maxZ = MathF.Max(maxZ, v[i * 3 + 2]);
                c += new Vector3(v[i * 3], v[i * 3 + 1], v[i * 3 + 2]);
            }
            c /= j.VertexCount;
            if (MathF.Max(maxX - minX, maxZ - minZ) < JunctionMinSize) continue;
            var cls = lit.At(c.X, c.Z);
            float spacing = SpacingFor(cls);
            if (!GapClasses(cls) || spacing <= 0 || pools.Near(c, spacing * GapReach)) continue;
            // the walls round the middle, in eight directions; a middle inside a building (a passage) gets nothing
            Span<float> wall = stackalloc float[8];
            bool inside = false;
            for (int k = 0; k < 8; k++)
            {
                float a = k * MathF.PI / 4f;
                wall[k] = grid.Facade(c.X, c.Z, MathF.Cos(a), MathF.Sin(a), JunctionCableMax);
                if (wall[k] == 0) inside = true;
            }
            if (inside) continue;
            // the narrowest pair facing each other through the middle carries a cable
            int bestK = -1;
            float bestSpan = float.MaxValue;
            for (int k = 0; k < 4; k++)
            {
                float a = wall[k], b = wall[k + 4];
                if (float.IsNaN(a) || float.IsNaN(b)) continue;
                float span = a + b;
                if (span >= CableMinWidth && span <= JunctionCableMax && span < bestSpan) { bestSpan = span; bestK = k; }
            }
            if (bestK >= 0)
            {
                float a = bestK * MathF.PI / 4f;
                var dir = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
                var foot = c - dir * (wall[bestK + 4] - 0.05f);
                float span = bestSpan - 0.1f;
                var mid = foot + dir * (span * 0.5f);
                var along = new Vector3(-dir.Z, 0, dir.X);
                lights.Add(new StreetLight(StreetLightPiece.OldTownCable, foot, dir, span, mid with { Y = c.Y }, along, 0f));
                pools.Add(mid);
                cables++;
                continue;
            }
            // else the nearest wall within reach: an old town's arm, a newer street's LED arm, its head towards the middle
            int near = -1;
            for (int k = 0; k < 8; k++)
                if (!float.IsNaN(wall[k]) && wall[k] <= JunctionWallReach && (near < 0 || wall[k] < wall[near])) near = k;
            if (near < 0) continue;
            {
                float a = near * MathF.PI / 4f;
                var toWall = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
                var piece = cls == SettlementClass.OldTown ? StreetLightPiece.OldTownBracket : StreetLightPiece.CityWall;
                var foot = c + toWall * (wall[near] - 0.05f);
                var outward = -toWall;
                var pool = StreetLights.PoolCentre(piece, foot, outward) with { Y = c.Y };
                lights.Add(new StreetLight(piece, foot, outward, 0, pool, new Vector3(-outward.Z, 0, outward.X), 0f));   // a crossing's: the wide pool
                pools.Add(pool);
                slots.Block(foot.X, foot.Z, 4f);
                brackets++;
            }
        }
    }

    /// <summary>The chain's point, way and grade at plan station <paramref name="s"/>.</summary>
    private static (Vector3 At, Vector3 Dir, float Grade) Along(float[] pts, float[] at, float s)
    {
        int i = Array.BinarySearch(at, s);
        if (i < 0) i = ~i - 1;
        i = Math.Clamp(i, 0, at.Length - 2);
        float len = at[i + 1] - at[i];
        float t = len > 1e-4f ? Math.Clamp((s - at[i]) / len, 0, 1) : 0;
        var a = new Vector3(pts[i * 3], pts[i * 3 + 1], pts[i * 3 + 2]);
        var b = new Vector3(pts[i * 3 + 3], pts[i * 3 + 4], pts[i * 3 + 5]);
        var flat = new Vector3(b.X - a.X, 0, b.Z - a.Z);
        float fl = flat.Length();
        return (a.Lerp(b, t), fl > 1e-4f ? flat / fl : Vector3.Right, fl > 1e-4f ? (b.Y - a.Y) / fl : 0f);
    }

    private static void Kerbs(RoadTile roads, KerbSlots slots, List<StreetLight> lights)
    {
        // wide streets on both sides, staggered; the narrower ones on one side
        foreach (bool wide in (ReadOnlySpan<bool>)[true, false])
        {
            var req = StreetLamps.Request(wide, slots);
            foreach (var slot in slots.Take(req))
            {
                var piece = PieceFor(slot);
                var front = new Vector3(-slot.OutX, 0, -slot.OutZ);   // the head over the road
                var foot = new Vector3(slot.X, slot.Y, slot.Z);
                var along = new Vector3(slot.AlongX, 0, slot.AlongZ);
                var pool = StreetLights.PoolCentre(piece, foot, front);
                // a lane or a footway (#2389): the pool of a narrow street
                var road = slot.Segment >= 0 && slot.Segment < roads.Segments.Count ? roads.Segments[slot.Segment] : null;
                bool narrow = road == null || !KerbSlots.IsStreet(road.Class) || NarrowStreet(road.Width);
                lights.Add(new StreetLight(piece, foot, front, 0, pool, along, slot.Grade, narrow));
            }
        }
    }
}
