namespace UnitSport.Tools.RoadGen.Design.Osm;

using System.Globalization;

/// <summary>A road's TLM values: <c>objektart</c>, <c>verkehrsbedeutung</c>, <c>eigentuemer</c>.</summary>
public readonly record struct TlmClass(string Class, string Importance, string Owner);

/// <summary>
/// OSM <c>highway</c> to swissTLM3D's road classes (#2090), as <c>TerrainPreprocessor/FranceRoads.cs</c> translates BD TOPO: the
/// class sizes the cross section and ranks priority, the importance and the owner say who has way at a junction. The rules stay
/// Swiss wherever the place is. The table and why: docs/notes/tools/osm-design-import.md.
/// </summary>
public static class OsmClasses
{
    /// <summary>
    /// Why a way is no road of the design, or null when it is one (<paramref name="paths"/>: footways, paths, cycleways and tracks are;
    /// <paramref name="busways"/>: <c>highway=busway</c> is, a bus-only road, #2317: the leaves' OSM road source takes them, the design
    /// import has no bus-only road and skips them).
    /// </summary>
    public static string? SkipReason(OsmWay w, bool paths, bool busways = false)
    {
        string? h = w.Tag("highway");
        if (h is null) return "no highway";
        if (w.Tag("area") == "yes") return "an area (a square drawn as a polygon)";
        if (h is "footway" && w.Tag("footway") is "sidewalk" or "crossing") return $"footway={w.Tag("footway")} (the road's own sidewalks and crossings stand for it)";
        if (h is "cycleway" && w.Tag("cycleway") is "crossing") return "cycleway=crossing";
        if (h == "service" && w.Tag("service") is "driveway" or "parking_aisle" or "drive-through" or "emergency_access")
            return $"service={w.Tag("service")}";
        if (h is "proposed" or "construction" or "abandoned" or "razed" or "disused" or "platform" or "corridor" or "elevator"
            or "raceway" or "bus_stop" or "rest_area" or "services" or "bus_guideway" or "escape" || h == "busway" && !busways)
            return $"highway={h}";
        if (IsPath(h)) return paths ? null : $"highway={h} (paths are imported only when asked for)";
        if (h == "pedestrian") return paths ? null : "highway=pedestrian (no cars; imported with the paths)";
        if (w.Tag("tunnel") is { } t && t is not ("no" or "building_passage" or "avalanche_protector"))
            return "a tunnel (the flat design has no levels)";
        return Of(w) is null ? $"highway={h}" : null;
    }

    public static bool IsPath(string highway) => highway is "footway" or "path" or "cycleway" or "bridleway" or "steps" or "track";

    /// <summary>The way's TLM values, null for a highway value the table has no row for. Motorway links get <c>Ausfahrt</c> here; the importer sets <c>Einfahrt</c> by which end meets the motorway.</summary>
    public static TlmClass? Of(OsmWay w)
    {
        string h = w.Tag("highway") ?? "";
        bool motorroad = w.Tag("motorroad") == "yes";
        int lanes = Lanes(w);
        double? width = Width(w);
        string Sized(string byDefault, int widerFrom, string wider)
        {
            if (width is { } m) return m >= 9.5 ? "10m Strasse" : m >= 7.5 ? "8m Strasse" : m >= 5.5 ? "6m Strasse" : m >= 3.5 ? "4m Strasse" : "3m Strasse";
            return lanes >= widerFrom ? wider : byDefault;
        }
        return h switch
        {
            "motorway" => new("Autobahn", "Hochleistungsstrasse", "Bund"),
            "motorway_link" => new("Ausfahrt", "Hochleistungsstrasse", "Bund"),
            "trunk" when motorroad => new("Autostrasse", "Hochleistungsstrasse", "Bund"),
            "trunk_link" when motorroad => new("Ausfahrt", "Hochleistungsstrasse", "Bund"),
            "trunk" => new(Sized("10m Strasse", 99, "10m Strasse"), "Durchgangsstrasse", "Kanton"),
            "trunk_link" or "primary_link" => new(Sized("6m Strasse", 2, "8m Strasse"), "Durchgangsstrasse", "Kanton"),
            "primary" => new(Sized("8m Strasse", 4, "10m Strasse"), "Durchgangsstrasse", "Kanton"),
            "secondary" => new(Sized("6m Strasse", 3, "8m Strasse"), "Verbindungsstrasse", "Kanton"),
            "secondary_link" => new(Sized("6m Strasse", 99, "6m Strasse"), "Verbindungsstrasse", "Kanton"),
            "tertiary" => new(Sized("6m Strasse", 3, "8m Strasse"), "Verbindungsstrasse", "Gemeinde"),
            "tertiary_link" => new(Sized("4m Strasse", 2, "6m Strasse"), "Verbindungsstrasse", "Gemeinde"),
            "unclassified" or "residential" or "road" => new(Sized("4m Strasse", 2, "6m Strasse"), "k_W", "Gemeinde"),
            "living_street" => new(Sized("4m Strasse", 99, "4m Strasse"), "k_W", "Gemeinde"),
            "service" => new(Sized("3m Strasse", 2, "4m Strasse"), "k_W", "Privat"),
            // a bus-only road (#2317: Ottawa's and Mississauga's Transitways, York's rapidways): a lane each way, sized as a street
            "busway" => new(Sized("6m Strasse", 3, "8m Strasse"), "Verbindungsstrasse", "Gemeinde"),
            "track" or "cycleway" or "pedestrian" => new("2m Weg", "k_W", "Gemeinde"),
            "footway" or "path" or "bridleway" or "steps" => new("1m Weg", "k_W", "Gemeinde"),
            _ => null,
        };
    }

    /// <summary>OSM <c>lanes</c> (0 when unmapped or not a number).</summary>
    public static int Lanes(OsmWay w) => Int(w.Tag("lanes")) ?? 0;

    public static int? Int(string? s) => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : null;

    /// <summary>OSM <c>width</c> in metres (<c>6</c>, <c>6.5</c>, <c>6 m</c>); null when unmapped or in other units.</summary>
    public static double? Width(OsmWay w) => Metres(w.Tag("width"));

    public static double? Metres(string? s)
    {
        if (s is null) return null;
        s = s.Trim();
        if (s.EndsWith('m') && !s.EndsWith("mm", StringComparison.Ordinal)) s = s[..^1].TrimEnd();
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > 0 && double.IsFinite(v) ? v : null;
    }
}
