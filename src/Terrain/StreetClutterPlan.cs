using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Village;

namespace UnitSport.Terrain;

/// <summary>
/// Where a tile's sidewalk clutter stands (#2297): a pure function of the tile's roads, buildings and doors, so every peer and the
/// server place the same pieces (and collide with them). Its own <see cref="KerbSlots"/> over the tile, as the street lights'
/// (<see cref="StreetLightPlan"/>) is built, with the doors and the lights' feet blocked first: the lights keep their slots and
/// the clutter takes the rest (<see cref="StreetClutter.Place"/>). The lights' cached allocator is never taken from: it is shared.
/// </summary>
public static class StreetClutterPlan
{
    /// <summary>Off for a before/after comparison (<c>--noclutter</c>).</summary>
    public static bool Enabled = !Core.CmdArgs.Has("--noclutter");

    /// <summary><c>--clutterlog</c>: each tile's clutter by kind, and every piece's place and facing (aiming shots, checking density).</summary>
    private static readonly bool Log = Core.CmdArgs.Has("--clutterlog");

    /// <summary><c>--clutteronroad</c>: as before #3280, the pieces placed without asking the road as drawn (the check's before).</summary>
    public static bool OnRoadToo = Core.CmdArgs.Has("--clutteronroad");

    /// <summary>Stopwatch ticks spent planning so far, on the tile workers together (<c>--straycheck</c>'s cost per leaf).</summary>
    public static long Spent;

    /// <summary><c>--straytime</c>: each tile planned <see cref="Rounds"/> times without and with the road as drawn; the best times, summed.</summary>
    public static readonly bool Time = Core.CmdArgs.Has("--straytime");
    public const int Rounds = 8;
    public static long BestBefore, BestAfter;
    public static int TimedTiles;

    private static void TimeBoth(RoadTile roads, BuildingTile? buildings, IReadOnlyList<DoorSpot>? doors, IReadOnlyList<TreeInstance>? trees, Func<float, float, bool>? on)
    {
        long before = long.MaxValue, after = long.MaxValue;
        for (int r = 0; r < Rounds; r++)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            Plan(roads, buildings, doors, trees, onRoadToo: true);
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            Plan(roads, buildings, doors, trees, on: on);
            before = Math.Min(before, t1 - t0);
            after = Math.Min(after, System.Diagnostics.Stopwatch.GetTimestamp() - t1);
        }
        System.Threading.Interlocked.Add(ref BestBefore, before);
        System.Threading.Interlocked.Add(ref BestAfter, after);
        System.Threading.Interlocked.Increment(ref TimedTiles);
    }

    private sealed record Cached(RoadTile Roads, int TreeCount, List<ClutterItem>? Items);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, Cached> Cache = new();

    /// <summary>
    /// <see cref="Plan"/>, kept per building tile (or road tile with none) and its road tile while they live: the visual and the
    /// collision builds of a tile, and every rebuild, ask for it.
    /// </summary>
    public static List<ClutterItem>? For(RoadTile? roads, BuildingTile? buildings, IReadOnlyList<DoorSpot>? doors,
        IReadOnlyList<TreeInstance>? trees, StreetLook look = StreetLook.Swiss, Func<float, float, bool>? on = null)
    {
        if (roads == null || !Enabled) return null;
        object key = (object?)buildings ?? roads;
        int treeCount = trees?.Count ?? -1;
        lock (Cache)
            if (Cache.TryGetValue(key, out var hit) && ReferenceEquals(hit.Roads, roads) && hit.TreeCount == treeCount) return hit.Items;
        if (Time) TimeBoth(roads, buildings, doors, trees, on);
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        var items = Plan(roads, buildings, doors, trees, look, on);
        System.Threading.Interlocked.Add(ref Spent, System.Diagnostics.Stopwatch.GetTimestamp() - began);
        lock (Cache) Cache.AddOrUpdate(key, new Cached(roads, treeCount, items));
        return items;
    }

    /// <summary>The tile's clutter; <paramref name="doors"/> every door before the warden's filter (the same on every peer). Null: none.</summary>
    /// <param name="look">The leaf's (<see cref="RulesProfile.Street"/>): what is placed and how it is drawn (<see cref="StreetClutter.Place"/>).</param>
    /// <param name="on">Whether a point lies on the leaf the roads are of; null: anywhere (a flat tile).</param>
    public static List<ClutterItem>? Plan(RoadTile? roads, BuildingTile? buildings, IReadOnlyList<DoorSpot>? doors,
        IReadOnlyList<TreeInstance>? trees = null, StreetLook look = StreetLook.Swiss, Func<float, float, bool>? on = null, bool onRoadToo = false)
    {
        if (roads == null || roads.Segments.Count == 0 || buildings == null || buildings.Buildings.Count == 0) return null;
        var map = SettlementMap.For(buildings, roads.Id);
        var grid = new FootprintGrid(buildings);
        var slots = KerbSlots.FromTile(roads, map, grid.Solids > 0 ? grid.Near : null);
        if (doors != null)
            foreach (var d in doors)
            {
                if (d.Width <= 0) continue;
                slots.BlockDoor(d.Position.X, d.Position.Z, d.Outward.X, d.Outward.Z, d.Width, d.Vehicle);
                // the clutter stands at the back edge (#2371): a glazed front and the goods out before it keep their strip, a
                // venue its terrace's
                if (VenueFront.Has(d))
                    slots.BlockFront(d.Position.X, d.Position.Z, d.Outward.X, d.Outward.Z,
                        d.Span + (d.Venue > 0 ? StreetClutter.TerraceExtra : 0f), d.Venue > 0 ? StreetClutter.TerraceDepth : StreetClutter.FrontDepth);
            }
        // the lights first: their poles keep the room they were given, and the street trees (#2289) their pits
        if (StreetLightPlan.For(roads, buildings, doors, trees) is { } lights)
        {
            foreach (var l in lights.Lights)
                slots.Block(l.Foot.X, l.Foot.Z, 0.7f);
            foreach (var t in lights.Trees)
                slots.Block(t.X, t.Z, StreetTreeLayout.PitSize * 0.72f);
        }
        var items = OnRoadToo || onRoadToo ? StreetClutter.Place(slots, map, roads, look: look)
            : StreetClutter.Place(slots, map, roads, new RoadSurfaces(roads), look, on);
        // the bike corrals in their bays (#2374): racks and bikes where RoadGen gave a kerbside bay to bicycles
        BikeCorrals.AddTo(items, roads);
        if (Log) LogTile(roads.Id, items);
        return items.Count > 0 ? items : null;
    }

    private static void LogTile(TileId id, List<ClutterItem> items)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(System.FormattableString.Invariant($"[clutter] tile {id.E}_{id.N}: {items.Count} pieces"));
        foreach (var g in items.GroupBy(i => i.Kind).OrderBy(g => g.Key))
            sb.Append(System.FormattableString.Invariant($"; {g.Key} {g.Count()}"));
        // every piece, one line each: what a shot is aimed from
        foreach (var it in items)
        {
            var (e, n) = id.Global(it.Foot.X, it.Foot.Z);
            sb.Append(System.FormattableString.Invariant($"\n[clutterat] {it.Kind} {e:0.0} {n:0.0} {it.Front.X:0.00} {it.Front.Z:0.00}"));
        }
        GD.Print(sb.ToString());
    }

    /// <summary>The clutter's mesh cells: <see cref="Cells"/>² of <see cref="CellM"/> m, by where each piece stands.</summary>
    public const int Cells = 8;
    public const float CellM = 125f;

    /// <summary>
    /// The tile's clutter as one prop mesh per cell (null where a cell has none) and the solid pieces' collision faces. Built once
    /// per tile on the worker; nothing is rebuilt per frame.
    /// </summary>
    public static (PierMeshBuilder.MeshData?[]? Cells, Vector3[] Faces) Build(IReadOnlyList<ClutterItem> items, bool mesh, bool collision)
    {
        var cells = new VillagePieces.Geo?[Cells * Cells];
        var faces = new VillagePieces.Geo { Mesh = false, Collision = collision };
        foreach (var it in items)
        {
            if (mesh)
            {
                int cx = Math.Clamp((int)(it.Foot.X / CellM), 0, Cells - 1), cz = Math.Clamp((int)(it.Foot.Z / CellM), 0, Cells - 1);
                StreetClutter.Emit(cells[cz * Cells + cx] ??= new VillagePieces.Geo { Collision = false }, it);
            }
            if (collision && StreetClutter.Solid(it)) StreetClutter.Emit(faces, it);
        }
        PierMeshBuilder.MeshData?[]? data = null;
        if (mesh)
        {
            data = new PierMeshBuilder.MeshData?[cells.Length];
            for (int c = 0; c < cells.Length; c++)
                if (cells[c] is { Indices.Count: > 0 } g)
                    data[c] = new PierMeshBuilder.MeshData(g.Vertices.ToArray(), g.Colors.ToArray(), g.Indices.ToArray());
        }
        return (data, faces.Faces.ToArray());
    }

    /// <summary>The collision faces of a tile's solid clutter (the server's and the leaves').</summary>
    public static Vector3[] CollisionFaces(IReadOnlyList<ClutterItem> items) => Build(items, mesh: false, collision: true).Faces;
}
