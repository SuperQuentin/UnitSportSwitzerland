using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// A region's living-city files beside its leaves (#2229, Ontario P7a; <c>TerrainPreprocessor --cube-living</c>): its
/// venues (<see cref="Venues.Region"/>) and its mapped shops (<see cref="ShopPoints.Region"/>), loaded when the earth
/// world starts, before its first tile is read, by the server and every client from the same folder. A region without
/// them (every Swiss one today) changes nothing.
/// </summary>
public static class RegionLiving
{
    public const string VenuesFile = "venues.tsv.gz";

    /// <summary>
    /// Every region's venues, shops and counts under <paramref name="leafDir"/> (<see cref="RegionFolders.Dirs"/>: the leaf
    /// folder, then each <c>regions/&lt;name&gt;/</c>, #2236), appended, then set once.
    /// </summary>
    public static void Load(string leafDir)
    {
        var venues = new List<VenueRecord>();
        var shops = new List<ShopPoint>();
        var counts = new List<TrafficCount>();
        foreach (var dir in RegionFolders.Dirs(leafDir))
        {
            try
            {
                string v = System.IO.Path.Combine(dir, VenuesFile), s = System.IO.Path.Combine(dir, ShopPointFormat.FileName),
                    c = System.IO.Path.Combine(dir, TrafficCountFormat.FileName);
                if (System.IO.File.Exists(v))
                {
                    using var f = System.IO.File.OpenRead(v);
                    var rows = VenueFormat.Read(f);
                    venues.AddRange(rows);
                    GD.Print($"[living] {rows.Count(r => r.Geo != null)} venues from {v}");
                }
                if (System.IO.File.Exists(c))
                {
                    using var r = new System.IO.StreamReader(c);
                    var rows = TrafficCountFormat.Read(r);
                    counts.AddRange(rows);
                    GD.Print($"[living] {rows.Count} counted traffic stretches from {c}");
                }
                if (System.IO.File.Exists(s))
                {
                    using var f = System.IO.File.OpenRead(s);
                    var rows = ShopPointFormat.Read(f);
                    shops.AddRange(rows);
                    GD.Print($"[living] {rows.Count} mapped shops from {s}");
                }
            }
            catch (Exception e)
            {
                GD.PushWarning($"[living] {dir}: {e.Message}");
            }
        }
        if (venues.Count > 0) Venues.Region = venues;
        if (counts.Count > 0) World.TrafficCounts.Region = counts;
        if (shops.Count > 0) ShopPoints.Region = shops;
    }
}
