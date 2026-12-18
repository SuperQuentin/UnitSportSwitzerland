using System.Globalization;
using System.Text.Json;
using UnitSport.Terrain.Format;

namespace UnitSport.Map;

/// <summary>
/// NRCan's High Resolution DEM (HRDEM, CanElevation; Open Government Licence – Canada) for a latitude/longitude box
/// (#2195, Ontario P1): the STAC catalogue lists the items over the box, and each item's DTM and DSM COGs are read by
/// window (<see cref="CogWindow"/>), never whole. The mosaic (<c>hrdem-mosaic-1m</c>, 500 km tiles) is the default: it
/// already takes the newest project at every pixel. Every product is EPSG:3979 (NAD83(CSRS) / Canada Atlas Lambert),
/// 1 m, heights CGVD2013, nodata -32767.
///
/// <para>
/// Out: <c>&lt;out&gt;/&lt;collection&gt;/&lt;item&gt;-&lt;product&gt;.tif</c> (a tiled BigTIFF of the window, the source's
/// tiles as they are) and a <c>.json</c> beside it (where it came from, the window, the bytes, when). The tiles wait in
/// <c>&lt;out&gt;/.cache</c> until the TIFF is written, so a stopped fetch resumes where it was.
/// </para>
/// </summary>
public static class Hrdem
{
    public const string StacBase = "https://datacube.services.geo.ca/stac/api";
    public const string Mosaic = "hrdem-mosaic-1m";
    public const string Licence = "Contains information licensed under the Open Government Licence – Canada (NRCan, HRDEM).";

    public sealed record Part(Stac.Item Item, string Product, CogWindow.Window Window, string OutPath);

    /// <summary>
    /// The windows to fetch: every item of <paramref name="collection"/> over the box, each product asked for, the box
    /// pushed out by <paramref name="marginM"/> and projected into the COG's grid (its outline densified). Items whose
    /// window is all sparse tiles (no data there) are left out.
    /// </summary>
    public static async Task<List<Part>> PlanAsync(double south, double west, double north, double east, string outDir,
        IReadOnlyList<string> products, string collection = Mosaic, double marginM = 1500, CancellationToken ct = default)
    {
        var items = await Stac.ListAsync(collection, (west, south, east, north), cellDeg: 2, baseUrl: StacBase);
        var parts = new List<Part>();
        foreach (var item in items.OrderBy(i => i.Id, StringComparer.Ordinal))
            foreach (var product in products)
            {
                var asset = item.Assets.FirstOrDefault(a => a.Key == product);
                if (asset == null) continue;
                var cog = await CogWindow.OpenAsync(Stac.Http, asset.Href, ct);
                var crs = SourceCrs.FromEpsg(cog.Epsg ?? throw new InvalidDataException($"{asset.Href}: no EPSG code in its geokeys"));
                var (minX, minY, maxX, maxY) = BoxIn(crs, south, west, north, east, marginM);
                if (await cog.PlanAsync(Stac.Http, minX, minY, maxX, maxY, ct) is not { } w || w.Sparse == w.Tiles) continue;
                parts.Add(new Part(item, product, w, Path.Combine(outDir, collection, $"{item.Id}-{product}.tif")));
            }
        return parts;
    }

    /// <summary>A latitude/longitude box in a grid: its outline every ~100 m, projected, pushed out by the margin.</summary>
    public static (double MinX, double MinY, double MaxX, double MaxY) BoxIn(ISourceProjection crs, double south, double west, double north, double east, double marginM)
    {
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        const int Steps = 200;
        for (int s = 0; s <= Steps; s++)
        {
            double f = s / (double)Steps;
            foreach (var (lat, lon) in new[] { (south, west + f * (east - west)), (north, west + f * (east - west)), (south + f * (north - south), west), (south + f * (north - south), east) })
            {
                var (x, y) = crs.FromLatLon(lat, lon);
                (minX, minY, maxX, maxY) = (Math.Min(minX, x), Math.Min(minY, y), Math.Max(maxX, x), Math.Max(maxY, y));
            }
        }
        return (minX - marginM, minY - marginM, maxX + marginM, maxY + marginM);
    }

    /// <summary>Fetches every part (a TIFF already written at its size is skipped), writing each one's <c>.json</c>.</summary>
    public static async Task<(long Bytes, int Files)> FetchAsync(IReadOnlyList<Part> parts, string outDir, int parallel = 16,
        Action<string, long, long>? progress = null, CancellationToken ct = default)
    {
        long total = 0;
        int files = 0;
        foreach (var p in parts)
        {
            if (File.Exists(p.OutPath) && File.Exists(p.OutPath + ".json")) continue;
            string cache = Path.Combine(outDir, ".cache", $"{p.Item.Id}-{p.Product}");
            var (fetched, skipped) = await CogWindow.FetchAsync(Stac.Http, p.Window, cache, p.OutPath, parallel,
                progress: got => progress?.Invoke(p.Product, got, p.Window.Bytes), ct: ct);
            var cog = p.Window.Cog;
            var meta = new Dictionary<string, object?>
            {
                ["source"] = cog.Url,
                ["collection"] = p.Item.Id,
                ["item_datetime"] = p.Item.Datetime,
                ["product"] = p.Product,
                ["crs"] = $"EPSG:{cog.Epsg}",
                ["heights"] = "CGVD2013",
                ["tiles"] = new[] { p.Window.C0, p.Window.R0, p.Window.C1, p.Window.R1 },
                ["size_px"] = new[] { p.Window.Width, p.Window.Height },
                ["bytes"] = p.Window.Bytes,
                ["fetched"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                ["licence"] = Licence,
            };
            File.WriteAllText(p.OutPath + ".json", JsonSerializer.Serialize(meta, new JsonSerializerOptions { WriteIndented = true }));
            Directory.Delete(cache, recursive: true);
            total += fetched;
            files++;
        }
        return (total, files);
    }
}
