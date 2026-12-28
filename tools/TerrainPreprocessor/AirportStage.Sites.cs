using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Tools.Preprocessor;

public static partial class AirportStage
{
    /// <summary>The codes and name of a mapped airport: its ICAO code (the civil one when it has two), else IATA, else a slug of its name.</summary>
    public static AirportSite Named(AirportOsm.Raw raw, double height)
    {
        string First(string key) => raw.Tags.GetValueOrDefault(key)?.Split(';')[0].Trim() ?? "";
        string name = raw.Tags.GetValueOrDefault("name") ?? "";
        string slug = new(name.Where(char.IsAsciiLetterOrDigit).ToArray());
        string code = First("icao") is { Length: > 0 } icao ? icao : First("iata") is { Length: > 0 } iata ? iata
            : slug.Length > 0 ? slug : string.Create(CultureInfo.InvariantCulture, $"{raw.Lat:F2}_{raw.Lon:F2}");
        return new AirportSite
        {
            Code = code, Iata = First("iata"), Name = name,
            Origin = new(Math.Round(raw.Lat, 6), Math.Round(raw.Lon, 6), double.IsNaN(height) ? 0 : Math.Round(height, 2)),
        };
    }

    /// <summary>What a site holds, one line, for the log.</summary>
    public static string Summary(AirportSite s)
    {
        int Inferred(IEnumerable<SiteRecord> l) => l.Count(r => r.Provenance == Provenance.Inferred);
        string Count(string what, IReadOnlyCollection<SiteRecord> l) => Inferred(l) is var i && i > 0 ? $"{l.Count} {what} ({i} inferred)" : $"{l.Count} {what}";
        var routes = new TaxiRoutes(s.Taxi);
        int cut = s.Stands.Count(st => s.Runways.Any(r => routes.ToRunway(st, r.Id) == null));
        return $"{s.Code} {s.Name}: " + string.Join(", ", s.Runways.Select(r => string.Create(CultureInfo.InvariantCulture,
                $"{r.Ref} {r.Length:F0}x{r.Width:F0}{(r.IsInferred(nameof(SiteRunway.Width)) ? "?" : "")}")))
            + $"; {s.Taxi.Nodes.Count} nodes, {s.Taxi.Edges.Count} edges, {s.Taxi.Nodes.Count(n => n.Kind is TaxiNodeKind.Hold or TaxiNodeKind.HoldIls)} holds"
            + $" ({s.Taxi.Nodes.Count(n => n.Kind == TaxiNodeKind.Hold && n.Provenance == Provenance.Inferred)} inferred), {s.Taxi.Edges.Count(e => e.Provenance == Provenance.Inferred)} edges inferred; "
            + string.Join(", ", Count("stands", s.Stands), $"{s.Stands.Count(x => x.Kind == StandKind.Contact)} contact", Count("gates", s.Gates), Count("bridges", s.JetBridges), $"{s.Aprons.Count} aprons",
                $"{s.Terminals.Count} terminals", $"{s.Buildings.Count} buildings", Count("kerbs", s.Landside.Kerbs), $"{s.Landside.CarParks.Count} car parks", $"{s.Landside.Stops.Count} stops")
            + (cut > 0 ? $"; {cut} STANDS CUT OFF" : "");
    }

    /// <summary>
    /// Every airport of the extract whose longest runway's middle stands on the built ground, as <c>airport_site_&lt;code&gt;.json</c>
    /// in <paramref name="folder"/>; the files of airports no longer there are removed. Without a ground every airport of the box,
    /// its heights unknown. <paramref name="paved"/>: the surveyed movement area by latitude and longitude, null where a site has none.
    /// </summary>
    public static int WriteSites(string pbf, (double S, double W, double N, double E) box, string temp, string folder, SiteGround? ground,
        int jobs, Func<AirportSite, Func<double, double, bool>?>? paved = null)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Directory.CreateDirectory(folder);
        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int cut = 0;
        foreach (var raw in AirportOsm.Load(pbf, box, temp, jobs))
        {
            var site = Named(raw, ground?.HeightAt(raw.Lat, raw.Lon) ?? double.NaN);
            var features = AirportOsm.OnPlane(raw, site);
            if (ground != null)
            {
                var runway = features.Where(f => f.Is("aeroway", "runway") && f.IsLine).OrderByDescending(f => SiteGeometry.Length(f.Points)).FirstOrDefault();
                if (runway == null) continue;
                var middle = site.ToGeo((runway.Points[0] + runway.Points[^1]) * 0.5);
                double h = ground.HeightAt(middle.Lat, middle.Lon);
                if (double.IsNaN(h)) continue;   // off the build
                if (double.IsNaN(ground.HeightAt(raw.Lat, raw.Lon))) site.Origin = site.Origin with { H = Math.Round(h, 2) };
            }
            var survey = ground?.Survey(site, features.Where(f => f.Is("aeroway", "terminal") || f.Tag("building").Length > 0).SelectMany(f => f.Points), paved?.Invoke(site));
            AirportSiteBuilder.Build(site, features, survey);
            if (site.Runways.Count == 0) continue;
            string line = Summary(site);
            if (ground != null && site.Runways.Any(r => double.IsNaN(r.A.Ground) || double.IsNaN(r.B.Ground))) line += "; A RUNWAY LEAVES THE BUILT GROUND";
            Console.WriteLine($"  {line}");
            if (line.Contains("CUT OFF", StringComparison.Ordinal)) cut++;
            if (!written.Add(AirportSite.FileNameFor(site.Code))) { Console.Error.WriteLine($"  two airports called {site.Code}: the second is left out"); continue; }
            site.Save(folder);
            if (ground is SiteGround.Leaves && AirsideYards.Finish(folder, site) is var yards and > 0)
                Console.WriteLine($"    {yards} buildings under construction beside its stands and taxiways stored as finished (#3033)");
        }
        foreach (var old in AirportSite.FilesIn(folder))
            if (!written.Contains(Path.GetFileName(old))) File.Delete(old);
        Console.WriteLine($"Airport networks: {written.Count} in {folder}{(cut > 0 ? $", {cut} with stands cut off" : "")}, {sw.Elapsed.TotalSeconds:F1} s");
        return 0;
    }

    /// <summary>
    /// <c>--airport-sites</c>: the networks alone, from OpenStreetMap, over a cube region's leaves or (<c>--sites-out</c>, <c>--box</c>) over nothing.
    /// <code>
    /// --airport-sites --cube-out REGION --osm-pbf PBF [--cube-temp DIR] [--jobs N]
    /// --airport-sites --sites-out DIR --box S,W,N,E --osm-pbf PBF [--cube-temp DIR] [--jobs N]
    /// </code>
    /// </summary>
    public static int RunSites(IReadOnlyList<string> args)
    {
        string? region = null, pbf = null, temp = null, output = null;
        (double S, double W, double N, double E)? box = null;
        int jobs = Math.Max(1, Environment.ProcessorCount / 2);
        for (int i = 0; i < args.Count; i++)
            switch (args[i])
            {
                case "--airport-sites": break;
                case "--cube-out" when i + 1 < args.Count: region = args[++i]; break;
                case "--osm-pbf" when i + 1 < args.Count: pbf = args[++i]; break;
                case "--cube-temp" when i + 1 < args.Count: temp = args[++i]; break;
                case "--sites-out" when i + 1 < args.Count: output = args[++i]; break;
                case "--jobs" when i + 1 < args.Count: jobs = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--box" when i + 1 < args.Count:
                    var v = args[++i].Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                    if (v.Length != 4) { Console.Error.WriteLine("--box S,W,N,E (degrees)"); return 2; }
                    box = (v[0], v[1], v[2], v[3]);
                    break;
                default: Console.Error.WriteLine($"--airport-sites: unknown option {args[i]}"); return 2;
            }
        if (pbf == null || (region == null && (output == null || box == null)))
        {
            Console.Error.WriteLine("--airport-sites needs --osm-pbf PBF and --cube-out REGION (a region with leaves), or --sites-out DIR and --box S,W,N,E");
            return 2;
        }
        if (!File.Exists(pbf)) { Console.Error.WriteLine($"OSM extract not found: {pbf}"); return 1; }
        SiteGround? ground = null;
        if (region != null)
        {
            if (!File.Exists(Path.Combine(region, CubeManifest.FileName))) { Console.Error.WriteLine($"--airport-sites: no {CubeManifest.FileName} in {region}"); return 2; }
            var heights = new RegionHeights(region);
            ground = new SiteGround.Leaves(heights);
            box ??= CubeRoadStage.LatLonBox(heights.Leaves, 1000);
        }
        return WriteSites(pbf, box!.Value, temp ?? (region ?? output!).TrimEnd('/', '\\') + "_temp", output ?? region!, ground, jobs);
    }
}
