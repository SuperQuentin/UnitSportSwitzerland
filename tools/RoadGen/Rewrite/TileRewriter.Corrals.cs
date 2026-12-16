namespace UnitSport.Tools.RoadGen.Rewrite;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;

/// <summary>
/// Bike corrals (#2374, Street life): a kerbside bay (#2258) given to bicycles, where people come by bike. A corral takes the bay
/// at a run's end (the one beside a crosswalk, a stop or the strip's end, where a car would block the view anyway), only near
/// something people ride to (a shop, an office, a restaurant or a school: a commercial or civic building by its GWR class; a bus
/// or tram stop; a railway station), as often as the place's settlement class (S1, #2252) says: city centres most, suburbs few,
/// villages none. Marked to SSV Art. 79 al. 4a/5: a yellow outline and the "Fahrrad" symbol (5.31). Rules: the
/// <c>kerbside-parking</c> note's corral section.
/// </summary>
public static partial class TileRewriter
{
    /// <summary>A corral needs a commercial or civic building's middle, or a stop's sign, this near its bay (m).</summary>
    public const double CorralDrawReach = 40.0;

    /// <summary>... or a railway station this near (m): the station square and the streets round it.</summary>
    public const double CorralStationReach = 150.0;

    /// <summary>A run of fewer bays than this keeps its cars: a corral never takes a lone bay.</summary>
    public const int CorralRunLeast = 3;

    /// <summary>How likely a run's end bay becomes a corral where something draws riders, by the place's settlement class.</summary>
    public static double CorralChance(SettlementClass c) => c switch
    {
        SettlementClass.OldTown or SettlementClass.CityCentre => 0.5,
        SettlementClass.CityResidential => 0.2,
        SettlementClass.Suburb => 0.06,
        _ => 0,
    };

    /// <summary>A corral's yellow outline stands this far inside the bay's own lines (m), so the two never overlap.</summary>
    public const double CorralInset = 0.15;

    /// <summary>
    /// What a corral is decided from, on the stage's plane: each tile's settlement map and the middles of the buildings that draw
    /// riders (read once a tile), and the railway stations. The buildings' tiles are <paramref name="units"/>' (the real ones, as
    /// <see cref="Footprints"/> reads them), whatever tiling the stage runs on. Not thread-safe (its tile cache): one stage at a time.
    /// </summary>
    public sealed class CorralSites(Func<TileId, BuildingTile?> buildings, IUnits units, IReadOnlyList<Vec2> stations)
    {
        private readonly Dictionary<TileId, (SettlementMap Map, List<Vec2> Draws)> _tiles = new();

        private (SettlementMap Map, List<Vec2> Draws) Of(TileId id)
        {
            if (_tiles.TryGetValue(id, out var hit)) return hit;
            var tile = buildings(id);
            var draws = new List<Vec2>();
            if (tile != null)
                foreach (var b in tile.Buildings)
                {
                    if (b.Kind is not (BuildingKind.Commercial or BuildingKind.Civic)) continue;
                    var (x, z, area) = SettlementMap.Footprint(b);
                    if (area > 0) draws.Add(new Vec2(units.West(id) + x, units.North(id) - z));
                }
            return _tiles[id] = (SettlementMap.For(tile, id), draws);
        }

        /// <summary>The settlement class at a plane point.</summary>
        public SettlementClass ClassAt(Vec2 p)
        {
            var id = units.TileAt(p.X, p.Y);
            return Of(id).Map.At((float)(p.X - units.West(id)), (float)(units.North(id) - p.Y));
        }

        /// <summary>Whether something people ride to is near a plane point: a drawing building, one of <paramref name="stops"/>, a station.</summary>
        public bool Draws(Vec2 p, IReadOnlyList<Vec2> stops)
        {
            double r2 = CorralDrawReach * CorralDrawReach;
            foreach (var s in stops)
                if (Sq(s.X - p.X) + Sq(s.Y - p.Y) <= r2) return true;
            foreach (var s in stations)
                if (Sq(s.X - p.X) + Sq(s.Y - p.Y) <= CorralStationReach * CorralStationReach) return true;
            // the tile and its neighbours (a building across the tile edge counts)
            foreach (var id in units.Around(units.TileAt(p.X, p.Y), 1))
                {
                    foreach (var d in Of(id).Draws)
                        if (Sq(d.X - p.X) + Sq(d.Y - p.Y) <= r2) return true;
                }
            return false;
        }

        private static double Sq(double v) => v * v;
    }

    /// <summary>
    /// Whether the bay at <paramref name="index"/> of a run of <paramref name="count"/> becomes a corral: an end bay of a long enough
    /// run, near a draw, by the class's chance hashed from the bay's place.
    /// </summary>
    public static bool IsCorral(CorralSites? sites, Vec2 bay, int index, int count, IReadOnlyList<Vec2> stops)
    {
        if (sites is null || count < CorralRunLeast || index != 0 && index != count - 1) return false;
        double chance = CorralChance(sites.ClassAt(bay));
        if (chance <= 0 || KerbHash(bay, index != 0) / (double)uint.MaxValue >= chance) return false;
        return sites.Draws(bay, stops);
    }
}
