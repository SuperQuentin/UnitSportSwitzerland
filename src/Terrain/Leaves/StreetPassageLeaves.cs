using System.Numerics;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Leaves;

/// <summary>
/// The buildings of a leaf that a public street runs through are opened as the leaf is read (#3056, <see cref="StreetPassages"/>):
/// from the leaf's own streets, and a neighbour's where the building reaches over the edge. The mesh, the collision and the far view
/// all read these buildings, on the server and on every client. Any thread.
/// </summary>
public static class StreetPassageLeaves
{
    /// <param name="roads">A leaf's roads as the game has them.</param>
    public static void Open(CubeLeafContent leaf, Func<CubeKey, RoadTile?> roads)
    {
        if (leaf.Buildings is not { } tile) return;
        List<Building>? open = null;
        List<StreetPassages.Street>? own = null;
        var meetings = new List<StreetPassages.Meeting>();
        SettlementMap? map = null;
        // a tall annex in a town is read as a block of homes later (TownBlockRule): it stays closed with them
        bool Homes(Building b)
        {
            if (b.Egid == 0) return false;
            var (x, z, _) = SettlementMap.Footprint(b);
            (x, z) = (x + (float)LeafSettlement.Offset, z + (float)LeafSettlement.Offset);
            // the classes the leaf build sampled, as the game's own pass reads them (#2697)
            var place = tile.Settlement is { Length: LeafSettlement.Cells } cells
                ? cells[Math.Clamp((int)(z / SettlementMap.CellM), 0, SettlementMap.Side - 1) * SettlementMap.Side + Math.Clamp((int)(x / SettlementMap.CellM), 0, SettlementMap.Side - 1)]
                : (map ??= LeafSettlement.Own(tile.Buildings)).At(x, z);
            return TownBlockRule.Reads(b.Kind, b.MaxY - b.MinY, place);
        }
        for (int i = 0; i < tile.Buildings.Count; i++)
        {
            var b = tile.Buildings[i];
            if (!StreetPassages.MayOpen(b) || b.TriangleCount == 0) continue;
            if (own == null) Add(own = [], meetings, leaf.Key, leaf.Roads ?? roads(leaf.Key), leaf.Key.Anchor);
            var (streets, met) = (own, meetings);
            var beside = Beside(leaf.Key, b);
            if (beside.Count > 0)
            {
                (streets, met) = ([.. own], [.. meetings]);
                foreach (var key in beside) Add(streets, met, key, roads(key), leaf.Key.Anchor);
            }
            if (StreetPassages.Through(b, streets, met) is { Count: > 0 } through && !Homes(b)) (open ??= [.. tile.Buildings])[i] = StreetPassages.Open(b, through);
        }
        if (open != null)
            leaf.Buildings = new BuildingTile { Id = tile.Id, Buildings = open, Profile = tile.Profile, RegisterYears = tile.RegisterYears, Periods = tile.Periods, Settlement = tile.Settlement };
    }

    private static void Add(List<StreetPassages.Street> into, List<StreetPassages.Meeting> meetings, CubeKey key, RoadTile? tile, EnuFrame anchor)
    {
        if (tile == null) return;
        var from = key.Anchor;
        Vector3 At(float[] p, int i)
        {
            if (key.Anchor.Origin.Equals(anchor.Origin)) return new(p[i], p[i + 1], p[i + 2]);
            var (x, y, z) = anchor.ToLocal(from.ToEcef(p[i], p[i + 1], p[i + 2]));
            return new((float)x, (float)y, (float)z);
        }
        foreach (var s in tile.Segments)
            if (StreetPassages.Counts(s)) into.Add(new(Enumerable.Range(0, s.PointCount).Select(k => At(s.Points, k * 3)).ToList(), s.Width / 2));
        foreach (var j in tile.Junctions)
        {
            if (j.VertexCount == 0 || j.Layer != 0) continue;
            var ring = Enumerable.Range(0, j.VertexCount).Select(k => At(j.Vertices, k * 3)).Select(q => new Vector2(q.X, q.Z)).ToList();
            var middle = ring.Aggregate((a, b) => a + b) / ring.Count;
            meetings.Add(new(middle, ring.Max(q => Vector2.Distance(q, middle))));
        }
    }

    /// <summary>The other leaves a building reaches into: by the corners of its box.</summary>
    private static HashSet<CubeKey> Beside(CubeKey leaf, Building b)
    {
        var anchor = leaf.Anchor;
        var (min, max) = StreetPassages.Box(b);
        var keys = new HashSet<CubeKey>();
        foreach (var (x, z) in new[] { (min.X, min.Y), (max.X, min.Y), (max.X, max.Y), (min.X, max.Y) }) keys.Add(CubeKey.FromEcef(anchor.ToEcef(x, 0, z), leaf.Level));
        keys.Remove(leaf);
        return keys;
    }
}
