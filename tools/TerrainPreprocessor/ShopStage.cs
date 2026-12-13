using System.Diagnostics;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Street shops (#2261, street life S7): every OSM <c>shop=*</c> with a front's look (<see cref="StreetShopFormat.KindOf"/>) and
/// every pharmacy, bank and post office, written to <c>shops.tsv.gz</c>, which the game embeds (<c>src/Interiors/StreetShops.cs</c>).
/// Points and closed outlines as <see cref="VenueStage"/> reads them, snapped onto their solid the same way
/// (<see cref="VenueStage.Snap"/>): a shop is very often mapped on the pavement in front of its door.
/// </summary>
public static class ShopStage
{
    private static readonly HashSet<string> Keys = new() { "shop", "amenity", "disused" };

    private static ShopFrontKind KindOf(Dictionary<string, string> t) =>
        t.ContainsKey("disused") ? ShopFrontKind.None : StreetShopFormat.KindOf(t.GetValueOrDefault("shop"), t.GetValueOrDefault("amenity"));

    public static int Run(string? chunkDir, string pbf, string outFile, int jobs)
    {
        var sw = Stopwatch.StartNew();
        static bool IsShop(Dictionary<string, string> t) => KindOf(t) != ShopFrontKind.None;
        var first = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            KeepNode = (_, _) => false, KeepWay = IsShop, WayTags = Keys,
            KeepTaggedNode = IsShop, NodeTags = Keys, TaggedNodesAnywhere = true,
        });
        var refs = first.Ways.SelectMany(w => w.Refs).ToHashSet();
        var nodes = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            KeepNode = (_, _) => false, KeepNodeId = refs.Contains, KeepWay = _ => false, WayTags = Keys,
        }).Nodes;
        Console.WriteLine($"shops: {first.TaggedNodes.Count} points, {first.Ways.Count} outlines read ({sw.Elapsed.TotalSeconds:F0} s)");

        var geo = GeoInput.Over(chunkDir);
        var raw = new List<(string Osm, ShopFrontKind Kind, double E, double N)>();
        foreach (var n in first.TaggedNodes)
        {
            var (e, nn) = geo.ToLv95(n.Lat, n.Lon);
            raw.Add(($"n{n.Id}", KindOf(n.Tags), e, nn));
        }
        int open = 0;
        foreach (var w in first.Ways)
        {
            var ring = new List<(double E, double N)>();
            foreach (var r in w.Refs)
                if (nodes.TryGetValue(r, out var ll)) ring.Add(geo.ToLv95(ll.Lat, ll.Lon));
            if (ring.Count < 3) continue;
            if (w.Refs[0] != w.Refs[^1]) { open++; continue; }
            var (e, n) = VenueStage.PointIn(ring);
            raw.Add(($"w{w.Id}", KindOf(w.Tags), e, n));
        }
        raw.RemoveAll(r => r.E < 2480000 || r.E > 2840000 || r.N < 1070000 || r.N > 1300000);

        var tiles = new Dictionary<TileId, BuildingTile?>();
        BuildingTile? Tile(TileId id)
        {
            if (chunkDir == null) return null;
            lock (tiles)
                if (tiles.TryGetValue(id, out var t)) return t;
            var path = Path.Combine(chunkDir, BuildingFormat.FileName(id));
            BuildingTile? read = null;
            if (File.Exists(path)) { using var fs = File.OpenRead(path); read = BuildingCodec.Decode(fs); }
            lock (tiles) return tiles[id] = read;
        }
        var rows = new StreetShopRecord[raw.Count];
        Parallel.For(0, raw.Count, new ParallelOptions { MaxDegreeOfParallelism = jobs }, i =>
        {
            var (fix, e, n) = VenueStage.Snap(raw[i].E, raw[i].N, Tile, out float? baseY);
            // on the Earth: at the base of its solid, else on the ground (the Plateau's height off the built tiles)
            double h = baseY is { } y ? y : geo.Ground(e, n) is var g && double.IsFinite(g) ? g : SwissGeodesy.GroundH - 50;
            rows[i] = new StreetShopRecord(raw[i].Osm, raw[i].Kind, GeoPoint.FromLv95(e, n, h), fix);
        });

        var list = rows.OrderBy(r => Math.Round(r.Geo.Lat, 7)).ThenBy(r => Math.Round(r.Geo.Lon, 7)).ThenBy(r => r.Osm, StringComparer.Ordinal).ToList();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile))!);
        using (var fs = File.Create(outFile))
            StreetShopFormat.Write(fs, $"osm={Path.GetFileName(pbf)} tiles={(chunkDir == null ? "none" : tiles.Values.Count(t => t != null).ToString())}", list);

        Console.WriteLine($"shops: {list.Count} shops ({open} unclosed outlines skipped) -> {outFile} ({sw.Elapsed.TotalSeconds:F0} s)");
        Console.WriteLine("shops by kind: " + string.Join(", ", list.GroupBy(r => r.Kind).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}")));
        Console.WriteLine("shops by fix: " + string.Join(", ", list.GroupBy(r => r.Fix).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}")));
        return 0;
    }
}
