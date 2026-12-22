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

    public static int RunSites(IReadOnlyList<string> args)
    {
        string? pbf = null, temp = null, output = null; (double, double, double, double) box = default;
        for (int i = 0; i < args.Count; i++)
            switch (args[i])
            {
                case "--airport-sites": break;
                case "--osm-pbf": pbf = args[++i]; break;
                case "--temp": temp = args[++i]; break;
                case "--sites-out": output = args[++i]; break;
                case "--box": var v = args[++i].Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray(); box = (v[0], v[1], v[2], v[3]); break;
            }
        Directory.CreateDirectory(output!);
        foreach (var raw in AirportOsm.Load(pbf!, box, temp!, 8))
        {
            var site = Named(raw, double.NaN);
            AirportSiteBuilder.Build(site, AirportOsm.OnPlane(raw, site));
            Console.WriteLine(Summary(site));
            site.Save(output!);
        }
        return 0;
    }
}
