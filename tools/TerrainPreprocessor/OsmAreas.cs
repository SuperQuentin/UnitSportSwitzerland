using System.Globalization;
using System.Text.Json;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// OpenStreetMap areas and points of interest in a latitude/longitude box, for the stages that build a region from OSM
/// where there is no national survey (#2218, Ontario P3): buildings, land use, leisure, natural cover, water and amenities,
/// as closed ways and multipolygon relations (an outer ring with its holes, one area per outer), plus the tagged POI nodes
/// a building's use is read from. Rings stay in latitude and longitude; each stage moves them onto its own plane.
///
/// <para>
/// Reading Ontario's extract takes two passes of ~90 s, so the result is kept in a JSON file beside the stage's temp
/// (<see cref="Load"/>, keyed by the extract's name, size and the box): the buildings, cover, trees and fields stages
/// all read it. OSM is ODbL (<c>osm-odbl-licence</c>).
/// </para>
/// </summary>
public static class OsmAreas
{
    /// <summary>An area: the outer ring first, its holes after, every ring closed (first point last), lat/lon degrees.</summary>
    public sealed record Area(long Id, bool Relation, Dictionary<string, string> Tags, List<(double Lat, double Lon)[]> Rings)
    {
        public string? Tag(string key) => Tags.GetValueOrDefault(key);
    }

    public sealed record Poi(long Id, double Lat, double Lon, Dictionary<string, string> Tags);

    public sealed record Data(List<Area> Areas, List<Poi> Pois);

    /// <summary>The keys an area is kept for (any one of them).</summary>
    /// <summary>Bumped when the kept keys change, so an old cache is not read.</summary>
    private const int CacheVersion = 4;   // 3 is #2227's (start_date); 4 adds the living city's tags (#2229) and keeps 3's

    public static readonly string[] AreaKeys =
        ["building", "landuse", "leisure", "natural", "amenity", "water", "waterway", "man_made", "shop", "tourism", "aeroway", "place"];

    /// <summary>The keys kept on an area or a POI.</summary>
    private static readonly HashSet<string> KeptTags =
    [
        .. AreaKeys, "type", "building:levels", "height", "roof:shape", "roof:levels", "office", "religion", "crop", "parking",
        "sport", "surface", "craft", "power", "healthcare", "layer", "location", "name", "wetland", "leaf_type", "addr:housenumber",
        "start_date",
        // the living city (#2229): what a venue's sign and room read (VenueStage), a chain's brand, a place's size
        "cuisine", "outdoor_seating", "billiards", "darts", "pinball", "table_soccer", "live_music", "karaoke", "lanes", "screen",
        "amusement_arcade", "disused", "brand", "brand:wikidata", "population",
    ];

    // place and leisure (#2229): place names and bowling alleys; GeoBuildings.FromTags reads neither, so no building's use changes
    private static readonly string[] PoiKeys = ["shop", "amenity", "office", "craft", "tourism", "healthcare", "place", "leisure"];

    private static bool KeepArea(Dictionary<string, string> t) =>
        AreaKeys.Any(t.ContainsKey) && t.GetValueOrDefault("area") != "no";

    /// <summary>How far past a region's box its stages read (degrees): one margin, so they share one cached read.</summary>
    public const double MarginDeg = 0.05;

    /// <summary>The areas and POIs in the box (S, W, N, E degrees) from the cache, or read from the extract and cached.</summary>
    public static Data Load(string pbf, (double S, double W, double N, double E) box, string cacheDir, int jobs)
    {
        var info = new FileInfo(pbf);
        string key = string.Create(CultureInfo.InvariantCulture,
            $"{Path.GetFileNameWithoutExtension(info.Name)}_{info.Length}_{box.S:F4}_{box.W:F4}_{box.N:F4}_{box.E:F4}");
        string cache = Path.Combine(cacheDir, $"osm_areas_v{CacheVersion}_{key}.json");
        if (File.Exists(cache))
        {
            var cached = JsonSerializer.Deserialize<Cached>(File.ReadAllText(cache));
            if (cached != null) return cached.ToData();
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var data = Read(pbf, box, jobs);
        Directory.CreateDirectory(cacheDir);
        string tmp = cache + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(Cached.From(data)));
        File.Move(tmp, cache, overwrite: true);
        Console.WriteLine($"  OSM: {data.Areas.Count:N0} areas, {data.Pois.Count:N0} POIs read from {info.Name} in {sw.Elapsed.TotalSeconds:F0} s, kept in {cache}");
        return data;
    }

    /// <summary>Two passes: the multipolygon relations (to learn their member ways), then the ways and nodes.</summary>
    public static Data Read(string pbf, (double S, double W, double N, double E) box, int jobs)
    {
        bool In(double lat, double lon) => lat >= box.S && lat <= box.N && lon >= box.W && lon <= box.E;
        var rels = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            KeepNode = (_, _) => false, KeepWay = _ => false, WayTags = new HashSet<string>(),
            KeepRelation = t => t.GetValueOrDefault("type") == "multipolygon" && KeepArea(t), RelationTags = KeptTags,
        }).Relations;
        var memberWays = new HashSet<long>();
        foreach (var r in rels)
            foreach (var m in r.Members) if (m.Type == PbfReader.MemberType.Way) memberWays.Add(m.Ref);

        var data = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            KeepNode = In, KeepWay = KeepArea, WayTags = KeptTags, KeepWayId = memberWays.Contains,
            KeepTaggedNode = t => PoiKeys.Any(t.ContainsKey), NodeTags = KeptTags,
        });
        var nodes = data.Nodes;
        var byId = new Dictionary<long, PbfReader.Way>(data.Ways.Count);
        foreach (var w in data.Ways) byId[w.Id] = w;

        (double, double)[]? Ring(long[] ids)
        {
            var ring = new (double, double)[ids.Length];
            for (int i = 0; i < ids.Length; i++)
            {
                if (!nodes.TryGetValue(ids[i], out var ll)) return null; // reaching out of the box: dropped whole
                ring[i] = (ll.Lat, ll.Lon);
            }
            return ring;
        }

        var areas = new List<Area>();
        foreach (var w in data.Ways)
        {
            if (!KeepArea(w.Tags) || w.Refs.Length < 4 || w.Refs[0] != w.Refs[^1]) continue;
            if (Ring(w.Refs) is { } ring) areas.Add(new Area(w.Id, false, w.Tags, [ring]));
        }
        foreach (var rel in rels)
        {
            var outers = new List<long[]>();
            var inners = new List<long[]>();
            foreach (var m in rel.Members)
                if (m.Type == PbfReader.MemberType.Way && byId.TryGetValue(m.Ref, out var way))
                    (m.Role == "inner" ? inners : outers).Add(way.Refs);
            var outerRings = OsmFields.JoinRings(outers).Select(Ring).OfType<(double, double)[]>().ToList();
            var innerRings = OsmFields.JoinRings(inners).Select(Ring).OfType<(double, double)[]>().ToList();
            foreach (var outer in outerRings)
            {
                var rings = new List<(double Lat, double Lon)[]> { outer };
                rings.AddRange(innerRings.Where(h => Contains(outer, h[0].Item1, h[0].Item2)));
                areas.Add(new Area(rel.Id, true, rel.Tags, rings));
            }
        }
        var pois = data.TaggedNodes.Select(n => new Poi(n.Id, n.Lat, n.Lon, n.Tags)).ToList();
        return new Data(areas, pois);
    }

    /// <summary>Even-odd point in a lat/lon ring.</summary>
    public static bool Contains((double Lat, double Lon)[] ring, double lat, double lon)
    {
        bool inside = false;
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
        {
            var a = ring[i];
            var b = ring[j];
            if (a.Lat > lat != b.Lat > lat && lon < (b.Lon - a.Lon) * (lat - a.Lat) / (b.Lat - a.Lat) + a.Lon) inside = !inside;
        }
        return inside;
    }

    /// <summary>In the outer ring and in none of its holes.</summary>
    public static bool Contains(Area a, double lat, double lon)
    {
        if (!Contains(a.Rings[0], lat, lon)) return false;
        for (int k = 1; k < a.Rings.Count; k++) if (Contains(a.Rings[k], lat, lon)) return false;
        return true;
    }

    /// <summary>The JSON cache's shape: rings as flat [lat, lon, lat, lon, ...] arrays.</summary>
    private sealed class Cached
    {
        public List<CachedArea> Areas { get; set; } = new();
        public List<CachedPoi> Pois { get; set; } = new();

        public static Cached From(Data d) => new()
        {
            Areas = d.Areas.Select(a => new CachedArea
            {
                Id = a.Id, Relation = a.Relation, Tags = a.Tags,
                Rings = a.Rings.Select(r => r.SelectMany(p => new[] { p.Lat, p.Lon }).ToArray()).ToList(),
            }).ToList(),
            Pois = d.Pois.Select(p => new CachedPoi { Id = p.Id, Lat = p.Lat, Lon = p.Lon, Tags = p.Tags }).ToList(),
        };

        public Data ToData() => new(
            Areas.Select(a => new Area(a.Id, a.Relation, a.Tags,
                a.Rings.Select(r => Enumerable.Range(0, r.Length / 2).Select(i => (r[2 * i], r[2 * i + 1])).ToArray()).ToList())).ToList(),
            Pois.Select(p => new Poi(p.Id, p.Lat, p.Lon, p.Tags)).ToList());
    }

    private sealed class CachedArea
    {
        public long Id { get; set; }
        public bool Relation { get; set; }
        public Dictionary<string, string> Tags { get; set; } = new();
        public List<double[]> Rings { get; set; } = new();
    }

    private sealed class CachedPoi
    {
        public long Id { get; set; }
        public double Lat { get; set; }
        public double Lon { get; set; }
        public Dictionary<string, string> Tags { get; set; } = new();
    }
}
