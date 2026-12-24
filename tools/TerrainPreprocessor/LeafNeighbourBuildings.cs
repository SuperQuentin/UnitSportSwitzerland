using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The buildings round a leaf, in its anchor frame (#2696): its own <see cref="LeafKind.Buildings"/> and its 8 neighbours',
/// each vertex taken through ECEF from the neighbour's anchor (<see cref="CubeKey.Anchor"/>) into the leaf's. A leaf owns a
/// building by its centre, and one spans a few hundred metres (<c>RegionBuildings</c> reads the same ring), so a step
/// that keeps something off the buildings of a leaf (the canopy trees, <c>GeoTrees</c>) needs the walls that reach in
/// from next door: London's downtown block at Dundas and Clarence is held by the leaf next to the one under its 9-storey tower, and the
/// tower's surface-model peak passed as a 38 m crown.
/// </summary>
public static class LeafNeighbourBuildings
{
    /// <param name="read">A leaf's buildings section, decoded; null where it has none (or is not built).</param>
    /// <returns>Null when neither the leaf nor a neighbour holds a building.</returns>
    public static BuildingTile? Around(CubeKey key, Func<CubeKey, BuildingTile?> read)
    {
        var list = new List<Building>();
        if (read(key) is { } own) list.AddRange(own.Buildings);
        var to = key.Anchor;
        foreach (var k in key.Neighbours())
        {
            if (read(k) is not { } tile) continue;
            var from = k.Anchor;
            foreach (var b in tile.Buildings)
            {
                var t = b.Triangles;
                var m = new float[t.Length];
                float y0 = float.MaxValue, y1 = float.MinValue;
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    var (x, y, z) = to.ToLocal(from.ToEcef(t[i], t[i + 1], t[i + 2]));
                    (m[i], m[i + 1], m[i + 2]) = ((float)x, (float)y, (float)z);
                    y0 = Math.Min(y0, m[i + 1]);
                    y1 = Math.Max(y1, m[i + 1]);
                }
                // the base and top as the moved mesh has them: the leaves' up directions differ by a hair, so a
                // neighbour's heights are its own anchor's (the callers read the plan, Covers, not the heights)
                list.Add(new Building
                {
                    Kind = b.Kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors,
                    MinY = t.Length == 0 ? b.MinY : y0, MaxY = t.Length == 0 ? b.MaxY : y1, Triangles = m,
                });
            }
        }
        return list.Count == 0 ? null : new BuildingTile { Buildings = list };
    }
}
