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

    public static void Load(string leafDir)
    {
        string venues = System.IO.Path.Combine(leafDir, VenuesFile), shops = System.IO.Path.Combine(leafDir, ShopPointFormat.FileName);
        try
        {
            if (System.IO.File.Exists(venues))
            {
                using var f = System.IO.File.OpenRead(venues);
                var rows = VenueFormat.Read(f);
                Venues.Region = rows;
                GD.Print($"[living] {rows.Count(r => r.Geo != null)} venues from {venues}");
            }
            string counts = System.IO.Path.Combine(leafDir, TrafficCountFormat.FileName);
            if (System.IO.File.Exists(counts))
            {
                using var r = new System.IO.StreamReader(counts);
                var rows = TrafficCountFormat.Read(r);
                World.TrafficCounts.Region = rows;
                GD.Print($"[living] {rows.Count} counted traffic stretches from {counts}");
            }
            if (System.IO.File.Exists(shops))
            {
                using var f = System.IO.File.OpenRead(shops);
                var rows = ShopPointFormat.Read(f);
                ShopPoints.Region = rows;
                GD.Print($"[living] {rows.Count} mapped shops from {shops}");
            }
        }
        catch (Exception e)
        {
            GD.PushWarning($"[living] {leafDir}: {e.Message}");
        }
    }
}
