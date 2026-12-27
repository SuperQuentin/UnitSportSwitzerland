using System.Collections.Concurrent;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;

namespace UnitSport.World;

/// <summary>
/// Traffic on the earth world's leaves (#1636, G2 C6): under <c>--frame earth</c> the lane, rail, walk, ride and tram graphs
/// are built from the roads of the leaves round the view (each named as its stand-in tile, its records left in the leaf's
/// anchor frame: <see cref="TilePlace.OnAnchor"/>), rebuilt once the view is <see cref="RebuildAfter"/> from where they were
/// built, as the flat world's are from LV95 tiles as it enters a new kilometre. Their ends join across leaf edges by Earth
/// places (<see cref="TilePlace.EarthKey"/>), and the graphs turn with the frame's re-anchors like everything else in the
/// world (<see cref="OnOriginShifted"/>).
/// </summary>
public partial class Traffic
{
    /// <summary>
    /// The earth world's leaf roads (<c>EarthLeaves.RoadsOf</c>): set, the graphs come from leaves; null, from the LV95 tiles
    /// of the chunk source.
    /// </summary>
    public Func<CubeKey, RoadTile?>? LeafRoads { get; set; }

    /// <summary>
    /// (#2709) The earth world's leaf roads with their buildings (<c>EarthLeaves.StreetOf</c>): the walk graph's leaves are read
    /// through it, so the walkers' settlement classes and footprints come from the same read as the roads. Null: no classes.
    /// </summary>
    public Func<CubeKey, (RoadTile? Roads, BuildingTile? Buildings)>? LeafStreets { get; set; }

    /// <summary>
    /// The rules profile most of the near leaves' roads were built under (#2216, <see cref="RoadTile.Profile"/>): what the
    /// drivers round the view follow (P5 of #2183 reads its columns: right turn on red, the minor four-way's control). Each
    /// tile in the graphs keeps its own leaf's profile for rules that change at a border. Switzerland on LV95 tiles.
    /// </summary>
    public RulesProfile Rules { get; private set; } = RulesProfile.Switzerland;

    /// <summary>Where the graphs were last built around (the earth world's <see cref="_builtAround"/>).</summary>
    private GlobalPos? _builtLeaf;

    /// <summary>The <see cref="Airports.Terminal.TerminalGround.RoadsMoved"/> the graphs were built after.</summary>
    private int _roadsMoved;

    /// <summary>
    /// The view this far from where the graphs were built (m), they are built again: as often as the flat world's, which
    /// rebuilds on entering a new kilometre tile, and ~1.7 km inside the near square's edge, past the cars' 950 m.
    /// </summary>
    private const double RebuildAfter = 800;

    /// <summary>Half the side of the squares the graphs read (m), as the flat world's 5 × 5 and 7 × 7 km of tiles about the view.</summary>
    private const double NearHalf = 2500, WideHalf = 3500;

    /// <summary>How finely the squares are sampled for the leaves they touch (m): well under a leaf's ~610 m side.</summary>
    private const double LeafSampleStep = 150;

    /// <summary>Leaves' roads as stand-in tiles, kept across builds (a leaf is read once while the view stays near); those of the last build's square alone.</summary>
    private readonly ConcurrentDictionary<CubeKey, RoadTile> _leafTiles = new();

    private const int LeafTilesKept = 600;

    /// <summary>(#2709) The walk graph's leaves' classes and footprints, kept like <see cref="_leafTiles"/> (those of the last build's walk square).</summary>
    private readonly ConcurrentDictionary<CubeKey, LeafPlaces> _leafPlaces = new();

    /// <summary>Half the side of the square whose leaves give the walkers' classes (m): the walk graph's reach and a leaf's half diagonal.</summary>
    private const double WalkHalf = WalkReach + 450;

    private void RebuildOnLeaves(Vector3 focus, Func<CubeKey, RoadTile?> roadsOf)
    {
        int epoch = _epoch;
        var at = _origin.ToGlobal(focus);
        var geo = at.Geodetic;
        var here = LeafFrames.LeafAt(geo.LatDeg, geo.LonDeg);
        uint wanted = ModesWanted();
        // a terminal's street brought its roads down (#2970): those leaves are read again
        var (moved, movedLeaves) = Airports.Terminal.TerminalGround.RoadsMoved;
        if (moved != _roadsMoved)
        {
            _roadsMoved = moved;
            bool held = false;
            foreach (var k in movedLeaves) held |= _leafTiles.TryRemove(k, out _);
            if (held) _builtLeaf = null;
        }
        if (_builtLeaf is { } b && b.HorizontalDistanceTo(at) < RebuildAfter && (wanted & ~_modesBuilt) == 0) return;
        _building = true;
        var origin = _origin.Frame;
        var streetOf = (wanted & Bit(MoverKind.Walker)) != 0 ? LeafStreets : null;
        Task.Run(() =>
        {
            List<RoadTile> tiles, near;
            Func<Vector3, SettlementClass?>? placeAt = null;
            Func<Vector3, bool>? solidAt = null;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                var (wideKeys, nearKeys) = LeavesAround(at);
                var walkKeys = streetOf != null ? LeavesWithin(at, WalkHalf) : null;
                tiles = new();
                near = new();
                foreach (var key in wideKeys)
                {
                    if (StandIn(key, roadsOf, walkKeys?.Contains(key) == true ? streetOf : null) is not { } t) continue;
                    tiles.Add(t);
                    if (nearKeys.Contains(key)) near.Add(t);
                }
                // (#2251) only the square's leaves kept: after a jump the old place's were held until 600 had been read (the
                // Swiss start's ~200 road tiles beside London's); the next build 800 m on shares most of the square
                var wideSet = new HashSet<CubeKey>(wideKeys);
                foreach (var key in _leafTiles.Keys)
                    if (!wideSet.Contains(key)) _leafTiles.TryRemove(key, out _);
                foreach (var key in _leafPlaces.Keys)
                    if (walkKeys?.Contains(key) != true) _leafPlaces.TryRemove(key, out _);
                if (walkKeys != null) (placeAt, solidAt) = PlacesOnLeaves(walkKeys, origin);
            }
            catch (Exception x)
            {
                GD.PushError($"[traffic] reading the leaves round {here} failed: {x}");
                tiles = near = new();
            }
            // whose rules the near roads are built under (#2216): each tile carries its leaf's profile for the graphs
            Rules = RulesProfile.Of(near.Count == 0 ? RulesProfileId.Switzerland
                : near.GroupBy(t => t.Profile).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key);
            GD.Print($"[traffic] leaves round {here}: {tiles.Count} with roads ({near.Count} near) read in "
                + $"{System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds:F0} ms; rules {Rules.Name}");
            BuildGraphs(tiles, near, origin, wanted, epoch, $"leaf {here} ({near.Count} leaves near, {tiles.Count} wide)", focus,
                () => _builtLeaf = at, placeAt, solidAt);
        });
    }

    /// <summary>
    /// The leaves touching the squares <see cref="WideHalf"/> and <see cref="NearHalf"/> about <paramref name="at"/>, east and north
    /// on the Earth there: every leaf under a sample of a <see cref="LeafSampleStep"/> grid (across cube faces too).
    /// </summary>
    public static (List<CubeKey> Wide, HashSet<CubeKey> Near) LeavesAround(GlobalPos at)
    {
        var wide = new List<CubeKey>();
        var seen = new HashSet<CubeKey>();
        var near = new HashSet<CubeKey>();
        int steps = (int)Math.Ceiling(WideHalf / LeafSampleStep);
        for (int j = -steps; j <= steps; j++)
            for (int i = -steps; i <= steps; i++)
            {
                double east = Math.Clamp(i * LeafSampleStep, -WideHalf, WideHalf), north = Math.Clamp(j * LeafSampleStep, -WideHalf, WideHalf);
                var g = at.Moved(east, north).Geodetic;
                var key = LeafFrames.LeafAt(g.LatDeg, g.LonDeg);
                if (seen.Add(key)) wide.Add(key);
                if (Math.Abs(east) <= NearHalf && Math.Abs(north) <= NearHalf) near.Add(key);
            }
        return (wide, near);
    }

    /// <summary>
    /// A leaf's roads as its stand-in tile, kept once read; null where it has none (asked again next build: a fill leaf may come).
    /// With <paramref name="streetOf"/> (a walk graph leaf, #2709) its buildings' classes and footprints too, from the same read
    /// (a leaf whose roads were kept from a build where it lay farther out is read again, once).
    /// </summary>
    private RoadTile? StandIn(CubeKey key, Func<CubeKey, RoadTile?> roadsOf, Func<CubeKey, (RoadTile? Roads, BuildingTile? Buildings)>? streetOf = null)
    {
        bool known = _leafTiles.TryGetValue(key, out var kept);
        if (streetOf != null && !_leafPlaces.ContainsKey(key))
        {
            RoadTile? street; BuildingTile? buildings; bool read = true;
            try { (street, buildings) = streetOf(key); }
            catch (Exception x) { GD.PushWarning($"[traffic] leaf {key}: its buildings not read ({x.Message}); its walkers keep their own stand-in"); (street, buildings, read) = (roadsOf(key), null, false); }
            // a streamed leaf that did not come yet has neither: asked again next build
            if (read && (street != null || buildings != null)) _leafPlaces[key] = LeafPlaces.Of(buildings is { } b ? LeafStandIn.Buildings(b, LeafStandIn.Id(key)) : null);
            if (known) return kept;
            return street is { Segments.Count: > 0 } ? Keep(key, street) : null;
        }
        if (known) return kept;
        if (roadsOf(key) is not { Segments.Count: > 0 } roads) return null;
        return Keep(key, roads);
    }

    private RoadTile Keep(CubeKey key, RoadTile roads)
    {
        var tile = TilePlace.OnAnchor(roads, key);
        if (_leafTiles.Count >= LeafTilesKept) _leafTiles.Clear();
        _leafTiles[key] = tile;
        return tile;
    }

    /// <summary>The leaves under a <see cref="LeafSampleStep"/> grid of the square <paramref name="half"/> about <paramref name="at"/>.</summary>
    private static HashSet<CubeKey> LeavesWithin(GlobalPos at, double half)
    {
        var keys = new HashSet<CubeKey>();
        int steps = (int)Math.Ceiling(half / LeafSampleStep);
        for (int j = -steps; j <= steps; j++)
            for (int i = -steps; i <= steps; i++)
            {
                var g = at.Moved(Math.Clamp(i * LeafSampleStep, -half, half), Math.Clamp(j * LeafSampleStep, -half, half)).Geodetic;
                keys.Add(LeafFrames.LeafAt(g.LatDeg, g.LonDeg));
            }
        return keys;
    }

    /// <summary>
    /// (#2709) On a worker: the walkers' class and footprint samplers of <paramref name="origin"/>'s frame over the walk square's
    /// leaves read so far (a snapshot: the graph built now keeps it). A point falls in the leaf that holds it on the Earth, as a
    /// road record does; null where that leaf was not read (the walkers' own stand-in). No leaf read at all: none.
    /// </summary>
    private (Func<Vector3, SettlementClass?>? PlaceAt, Func<Vector3, bool>? SolidAt) PlacesOnLeaves(HashSet<CubeKey> walkKeys, OriginFrame origin)
    {
        if (origin.Axes is not { } axes) return default;
        var places = new Dictionary<CubeKey, (LeafPlaces Place, EnuFrame Anchor)>();
        foreach (var key in walkKeys)
            if (_leafPlaces.TryGetValue(key, out var p)) places[key] = (p, key.Anchor);
        if (places.Count == 0) return default;
        int open = places.Values.Count(v => ReferenceEquals(v.Place, LeafPlaces.Open));
        GD.Print($"[traffic] walker classes: {places.Count} leaves of {walkKeys.Count} round the walks, {open} with no buildings (open country)");
        bool Local(Vector3 at, out LeafPlaces place, out double x, out double z)
        {
            var e = axes.ToEcef(at.X, at.Y, at.Z);
            var g = Ellipsoid.Wgs84.ToGeodetic(e);
            if (!places.TryGetValue(LeafFrames.LeafAt(g.LatDeg, g.LonDeg), out var p)) { place = null!; x = z = 0; return false; }
            (x, _, z) = p.Anchor.ToLocal(e);
            place = p.Place;
            return true;
        }
        return (at => Local(at, out var p, out var x, out var z) ? p.At(x, z) : null,
            at => Local(at, out var p, out var x, out var z) && p.Solid(x, z));
    }
}
