using System.Globalization;
using System.Text.Json;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The airports of an OpenStreetMap extract with everything mapped on and round them (#2580), for
/// <see cref="AirportSiteBuilder"/>: found by their <c>aeroway=aerodrome</c> (a node, a way or a multipolygon) and their
/// runways, so no other source is needed anywhere on Earth. Three passes over the extract (which aerodromes and runways,
/// where they are, what is on them), kept in a JSON file in the stage's temp by the extract and the box.
/// </summary>
public static class AirportOsm
{
    /// <summary>An airport as mapped: latitude and longitude, degrees.</summary>
    public sealed class Raw
    {
        public Dictionary<string, string> Tags { get; set; } = new();
        public double Lat { get; set; }
        public double Lon { get; set; }
        public List<RawFeature> Features { get; set; } = new();
    }

    public sealed class RawFeature
    {
        public string Source { get; set; } = "";
        public Dictionary<string, string> Tags { get; set; } = new();
        public bool Closed { get; set; }
        /// <summary>lat, lon, lat, lon, ...; the outer ring or line first, then the holes.</summary>
        public List<double[]> Rings { get; set; } = new();
    }

    /// <summary>Bumped when what is kept changes, so an old cache is not read.</summary>
    private const int CacheVersion = 1;

    /// <summary>Kept round an airport's runways and boundary, m: its access road, station and car parks.</summary>
    private const double Around = 400;

    /// <summary>Tag keys an element is kept for (any one of them).</summary>
    private static readonly string[] Keys =
        ["aeroway", "building", "building:part", "highway", "amenity", "railway", "public_transport", "man_made", "shop", "indoor", "service", "emergency"];

    private static readonly HashSet<string> Kept =
    [
        .. Keys, "type", "ref", "local_ref", "name", "icao", "iata", "width", "surface", "length", "oneway", "level", "layer", "location", "tunnel", "bridge",
        "building:levels", "building:levels:underground", "building:min_level", "min_level", "height", "min_height", "roof:height", "parking_position", "holding_position:type",
        "aircraft:type", "aeroway:width", "wingspan", "maxwingspan", "parking", "capacity", "access", "fee", "tower:type", "area", "airmark",
        "gate", "conveying", "tourism", "office", "operator", "opening_hours", "bus", "station", "runway", "displaced", "threshold", "vending", "check_in", "security",
        "aerodrome:type", "aerodrome", "military", "landuse", "entrance", "door", "stairs", "taxiway", "designation",
    ];

    private static bool KeepTags(Dictionary<string, string> t) => Keys.Any(t.ContainsKey);

    /// <summary>
    /// The airports whose runways' middle lies in the box (S, W, N, E degrees): every aerodrome with a runway of at least
    /// <see cref="AirportSiteBuilder.MinRunway"/>.
    /// </summary>
    public static List<Raw> Load(string pbf, (double S, double W, double N, double E) box, string cacheDir, int jobs)
    {
        var info = new FileInfo(pbf);
        string cache = Path.Combine(cacheDir, string.Create(CultureInfo.InvariantCulture,
            $"osm_airports_v{CacheVersion}_{Path.GetFileNameWithoutExtension(info.Name)}_{info.Length}_{box.S:F3}_{box.W:F3}_{box.N:F3}_{box.E:F3}.json"));
        if (File.Exists(cache) && JsonSerializer.Deserialize<List<Raw>>(File.ReadAllText(cache)) is { } kept) return kept;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var raw = Read(pbf, box, jobs);
        Directory.CreateDirectory(cacheDir);
        string tmp = cache + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(raw));
        File.Move(tmp, cache, overwrite: true);
        Console.WriteLine($"  OSM: {raw.Count} airports, {raw.Sum(r => r.Features.Count)} elements read in {sw.Elapsed.TotalSeconds:F0} s, kept in {cache}");
        return raw;
    }

    private static List<Raw> Read(string pbf, (double S, double W, double N, double E) box, int jobs)
    {
        // 1. the aerodromes and runways, and the multipolygons of every kept kind (their member ways are untagged)
        var first = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            KeepNode = (_, _) => false,
            KeepWay = t => t.GetValueOrDefault("aeroway") is "aerodrome" or "runway", WayTags = Kept,
            KeepRelation = t => t.GetValueOrDefault("type") is "multipolygon" or "boundary" && KeepTags(t), RelationTags = Kept,
        });
        var aerodromeRels = first.Relations.Where(r => r.Tags.GetValueOrDefault("aeroway") == "aerodrome").ToList();
        var memberWays = first.Relations.SelectMany(r => r.Members).Where(m => m.Type == PbfReader.MemberType.Way).Select(m => m.Ref).ToHashSet();
        var aerodromeMembers = aerodromeRels.SelectMany(r => r.Members).Where(m => m.Type == PbfReader.MemberType.Way).Select(m => m.Ref).ToHashSet();
        var wanted = first.Ways.SelectMany(w => w.Refs).ToHashSet();

        // 2. where they are, and the aerodromes mapped as a node; the member ways of the aerodromes for the next pass
        var second = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            KeepNode = (_, _) => false, KeepNodeId = wanted.Contains,
            KeepWay = _ => false, WayTags = Kept, KeepWayId = aerodromeMembers.Contains,
            KeepTaggedNode = t => t.GetValueOrDefault("aeroway") == "aerodrome", TaggedNodesAnywhere = true, NodeTags = Kept,
        });
        (double Lat, double Lon)[] Line(IEnumerable<long> refs, IReadOnlyDictionary<long, (double Lat, double Lon)> nodes) =>
            refs.Where(nodes.ContainsKey).Select(r => nodes[r]).ToArray();
        var runways = first.Ways.Where(w => w.Tags["aeroway"] == "runway").Select(w => Line(w.Refs, second.Nodes)).Where(l => l.Length >= 2).ToList();

        // a runway's middle in the region decides; runways within 1.5 km of one another are one airport
        const double perDeg = 111_320;
        double Dist((double Lat, double Lon) a, (double Lat, double Lon) b)
        {
            double dy = (a.Lat - b.Lat) * perDeg, dx = (a.Lon - b.Lon) * perDeg * Math.Cos(a.Lat * Math.PI / 180);
            return Math.Sqrt(dx * dx + dy * dy);
        }
        var mine = runways.Where(l =>
        {
            var m = ((l[0].Lat + l[^1].Lat) / 2, (l[0].Lon + l[^1].Lon) / 2);
            return m.Item1 >= box.S && m.Item1 <= box.N && m.Item2 >= box.W && m.Item2 <= box.E;
        }).ToList();
        var groups = new List<List<(double Lat, double Lon)[]>>();
        foreach (var l in mine)
        {
            var near = groups.Where(g => g.Any(o => o.Any(p => l.Any(q => Dist(p, q) < 1500)))).ToList();
            var merged = near.SelectMany(g => g).Append(l).ToList();
            groups.RemoveAll(near.Contains);
            groups.Add(merged);
        }
        groups.RemoveAll(g => g.Max(l => Dist(l[0], l[^1])) < AirportSiteBuilder.MinRunway);
        var boxes = groups.Select(g =>
        {
            var all = g.SelectMany(l => l).ToList();
            double la = (Around + 1200) / perDeg, lo = la / Math.Cos(all[0].Lat * Math.PI / 180);
            return (S: all.Min(p => p.Lat) - la, W: all.Min(p => p.Lon) - lo, N: all.Max(p => p.Lat) + la, E: all.Max(p => p.Lon) + lo);
        }).ToList();
        if (boxes.Count == 0) return [];

        // 3. everything kept inside their boxes
        var third = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            KeepNode = (lat, lon) => boxes.Any(b => lat >= b.S && lat <= b.N && lon >= b.W && lon <= b.E),
            KeepWay = KeepTags, WayTags = Kept, KeepWayId = memberWays.Contains,
            KeepTaggedNode = KeepTags, NodeTags = Kept,
        });
        var byId = new Dictionary<long, PbfReader.Way>();
        foreach (var w in third.Ways) byId[w.Id] = w;

        // one element list over all the boxes, then each airport takes what is in its own
        var elements = new List<RawFeature>();
        static double[] Flat((double Lat, double Lon)[] l) => l.SelectMany(p => new[] { p.Lat, p.Lon }).ToArray();
        foreach (var n in third.TaggedNodes)
            elements.Add(new() { Source = $"node/{n.Id}", Tags = n.Tags, Rings = [[n.Lat, n.Lon]] });
        foreach (var w in third.Ways)
        {
            if (!KeepTags(w.Tags)) continue;
            var pts = Line(w.Refs, third.Nodes);
            if (pts.Length < 2) continue;
            bool closed = w.Refs[0] == w.Refs[^1] && pts.Length == w.Refs.Length && pts.Length >= 4;
            elements.Add(new() { Source = $"way/{w.Id}", Tags = w.Tags, Closed = closed, Rings = [Flat(closed ? pts[..^1] : pts)] });
        }
        foreach (var rel in first.Relations)
        {
            List<(double Lat, double Lon)[]> Rings(bool inner) => OsmFields.JoinRings(rel.Members
                    .Where(m => m.Type == PbfReader.MemberType.Way && m.Role == "inner" == inner && byId.ContainsKey(m.Ref)).Select(m => byId[m.Ref].Refs).ToList())
                .Where(r => r.All(third.Nodes.ContainsKey)).Select(r => Line(r, third.Nodes)[..^1]).Where(r => r.Length >= 3).ToList();
            if (!rel.Members.Any(m => m.Type == PbfReader.MemberType.Way && byId.TryGetValue(m.Ref, out var w) && w.Refs.Any(third.Nodes.ContainsKey))) continue;
            var holes = Rings(inner: true);
            foreach (var outer in Rings(inner: false))
                elements.Add(new()
                {
                    Source = $"relation/{rel.Id}", Tags = rel.Tags, Closed = true,
                    Rings = [Flat(outer), .. holes.Where(h => OsmAreas.Contains(outer, h[0].Lat, h[0].Lon)).Select(Flat)],
                });
        }
        elements.Sort((a, b) => string.CompareOrdinal(a.Source, b.Source));

        var result = new List<Raw>();
        for (int k = 0; k < groups.Count; k++)
        {
            var b = boxes[k];
            var inBox = elements.Where(f => f.Rings[0].Length >= 2 && Enumerable.Range(0, f.Rings[0].Length / 2)
                .Any(i => f.Rings[0][2 * i] >= b.S && f.Rings[0][2 * i] <= b.N && f.Rings[0][2 * i + 1] >= b.W && f.Rings[0][2 * i + 1] <= b.E)).ToList();
            var lines = groups[k];
            var mid = ((lines.Min(l => l.Min(p => p.Lat)) + lines.Max(l => l.Max(p => p.Lat))) / 2, (lines.Min(l => l.Min(p => p.Lon)) + lines.Max(l => l.Max(p => p.Lon))) / 2);
            // the aerodrome: the area that holds the longest runway's middle, else the nearest element with a code
            var longest = lines.OrderByDescending(l => Dist(l[0], l[^1])).First();
            var centre = (Lat: (longest[0].Lat + longest[^1].Lat) / 2, Lon: (longest[0].Lon + longest[^1].Lon) / 2);
            var fields = inBox.Where(f => f.Tags.GetValueOrDefault("aeroway") == "aerodrome").ToList();
            static (double Lat, double Lon)[] Pts(RawFeature f) => Enumerable.Range(0, f.Rings[0].Length / 2).Select(i => (f.Rings[0][2 * i], f.Rings[0][2 * i + 1])).ToArray();
            var field = fields.Where(f => f.Closed && OsmAreas.Contains(Pts(f), centre.Lat, centre.Lon)).OrderByDescending(f => f.Tags.ContainsKey("icao")).FirstOrDefault()
                ?? fields.OrderByDescending(f => f.Tags.ContainsKey("icao")).ThenBy(f => Dist(Pts(f)[0], centre)).FirstOrDefault();
            result.Add(new Raw { Tags = field?.Tags ?? new(), Lat = mid.Item1, Lon = mid.Item2, Features = inBox });
        }
        return result.OrderBy(r => r.Lat).ThenBy(r => r.Lon).ToList();
    }

    /// <summary>A mapped airport's elements on a site's plane.</summary>
    public static List<AirportFeature> OnPlane(Raw raw, AirportSite site)
    {
        var frame = site.Frame();
        List<SitePoint> Ring(double[] r)
        {
            var pts = new List<SitePoint>(r.Length / 2);
            for (int i = 0; i + 1 < r.Length; i += 2)
            {
                var (x, _, z) = frame.ToLocal(Ellipsoid.Wgs84.ToEcef(new Geodetic(r[i], r[i + 1], site.Origin.H)));
                pts.Add(new(x, -z));
            }
            return pts;
        }
        return raw.Features.Select(f => new AirportFeature
        {
            Source = f.Source, Tags = f.Tags, Closed = f.Closed, Points = Ring(f.Rings[0]), Holes = f.Rings.Skip(1).Select(Ring).ToList(),
        }).ToList();
    }
}
