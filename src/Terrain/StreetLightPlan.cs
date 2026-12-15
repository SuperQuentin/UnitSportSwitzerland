using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Where a tile's street lights stand (#2252): a pure function of the tile's roads, buildings and doors, so every peer and
/// the server place the same poles (and collide with them). Two passes:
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
/// </list>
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
        if (doors != null)
            foreach (var d in doors)
                if (d.Width > 0) slots.BlockDoor(d.Position.X, d.Position.Z, d.Outward.X, d.Outward.Z, d.Width, d.Vehicle);
        var lights = new List<StreetLight>();
        int cables = 0, brackets = 0;
        if (grid.Solids > 0) OldTown(slots, map, grid, lights, ref cables, ref brackets);
        int before = lights.Count;
        Kerbs(slots, lights);
        if (grid.Solids > 0) Gaps(slots, StreetLamps.Map(map), grid, lights, ref brackets);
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
                    lights.Add(new StreetLight(StreetLightPiece.OldTownCable, a, across, span, mid with { Y = c.Y }, dir, grade));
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
                            (wall + outward * StreetLights.Reach(StreetLightPiece.OldTownBracket)) with { Y = c.Y }, dir, grade));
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
    private static void Gaps(KerbSlots slots, SettlementMap lit, FootprintGrid grid, List<StreetLight> lights, ref int brackets)
    {
        // the pools so far by 32 m cell, and those this pass adds
        const float cell = 32f;
        var pools = new Dictionary<(int, int), List<Vector2>>();
        void Add(Vector3 p)
        {
            var key = ((int)MathF.Floor(p.X / cell), (int)MathF.Floor(p.Z / cell));
            if (!pools.TryGetValue(key, out var l)) pools[key] = l = new List<Vector2>();
            l.Add(new Vector2(p.X, p.Z));
        }
        bool Near(Vector3 c, float r)
        {
            int x0 = (int)MathF.Floor((c.X - r) / cell), x1 = (int)MathF.Floor((c.X + r) / cell);
            int z0 = (int)MathF.Floor((c.Z - r) / cell), z1 = (int)MathF.Floor((c.Z + r) / cell);
            var at = new Vector2(c.X, c.Z);
            for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                    if (pools.TryGetValue((x, z), out var l))
                        foreach (var q in l)
                            if (q.DistanceSquaredTo(at) <= r * r) return true;
            return false;
        }
        foreach (var l in lights) Add(l.Pool);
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
                if (!GapClasses(cls) || spacing <= 0 || slots.NearJunction(c.X, c.Z, 1.5f) || Near(c, spacing * GapReach)) { s += 4f; continue; }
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
                lights.Add(new StreetLight(piece, wall, outward, 0, pool, dir, grade));
                Add(pool);
                slots.Block(wall.X, wall.Z, 4f);
                brackets++;
                s += spacing;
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

    private static void Kerbs(KerbSlots slots, List<StreetLight> lights)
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
                lights.Add(new StreetLight(piece, foot, front, 0, pool, along, slot.Grade));
            }
        }
    }
}
