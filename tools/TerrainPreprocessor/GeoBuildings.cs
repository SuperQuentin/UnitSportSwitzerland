using System.Collections.Concurrent;
using System.Globalization;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Buildings where the survey has footprints but no solids (#2218, Ontario P3; docs/notes/tools/geo-buildings.md):
/// <list type="bullet">
/// <item><b>Footprints</b>: StatCan's Open Database of Buildings ∪ OSM <c>building=*</c>. OSM wins where both draw one
/// (an ODB footprint whose centre lies in an OSM building, or holding an OSM building's centre, is dropped), for its tags;
/// an OSM building takes the address of the ODB footprint it replaced.</item>
/// <item><b>Heights</b> from a surface model less the ground model (HRDEM DSM − DTM): inside the footprint shrunk by
/// <see cref="ShrinkM"/>, the eave is the 10th percentile and the ridge the 90th (P0's measure: towers read 2.9–3.1 m a
/// storey). A pitched roof where the two differ and the median sits between them; flat at the median otherwise. Then
/// clamped to the use's storey range (<see cref="Range"/>): trees over a small house read as a tall roof. A footprint
/// the 2017 survey shows as ground (median under 2 m) was built since: the use's default height.</item>
/// <item><b>Use</b> (<see cref="BuildingKind"/>, storeys): OSM's <c>building</c>, <c>amenity</c>, <c>shop</c> tags, the POIs
/// inside, the land use under it, its size, and whether the ODB gives it an address (a small footprint with none is a
/// garage or a shed). Only 4 % of London's OSM buildings carry a use.</item>
/// </list>
/// The result goes through <see cref="FranceBuildings.BuildFootprints{TTile}"/>, BD TOPO's eave-and-ridge rule.
/// </summary>
public sealed class GeoBuildings
{
    /// <summary>How far in from the walls the heights are read: the eaves' overhang and the walls' own pixels stay out.</summary>
    public const double ShrinkM = 1.0;

    /// <summary>Below this median DSM − DTM the footprint is ground in the survey: built since.</summary>
    public const double BareM = 2.0;

    /// <summary>A footprint under this (m²) is a shed.</summary>
    public const double ShedM2 = 20;

    /// <summary>An outbuilding with no address under this (m²) is a garage.</summary>
    public const double GarageM2 = 70;

    /// <summary>Over this (m²) a roof is taken flat whatever the surface model says (halls, malls, towers' podiums).</summary>
    public const double FlatOverM2 = 1500;

    public sealed class Stats
    {
        public int Osm, Odb, OdbDropped, Sheds, Bare, Clamped, Pitched, Flat, NoSamples;
        public readonly ConcurrentDictionary<BuildingKind, int> ByKind = new();
        public readonly ConcurrentDictionary<string, int> UseFrom = new();
        /// <summary>Years from OSM's start_date, years estimated from a house's lot pattern (#2226), and the eras they fell in.</summary>
        public int YearsTagged, YearsEstimated;
        public readonly ConcurrentDictionary<string, int> ByEra = new();
        /// <summary>Per footprint: the DSM − DTM median read, the wall and ridge built (for the report against the DSM).</summary>
        public readonly ConcurrentBag<(BuildingKind Kind, double Median, double Wall, double Ridge, double AreaM2)> Heights = new();
    }

    /// <summary>A storey range by use: the wall's bounds, the roof's greatest rise, the defaults for a footprint the survey misses.</summary>
    public readonly record struct Range(double MinWall, double MaxWall, double MaxRise, double DefaultWall, double DefaultRidge);

    public static Range RangeOf(BuildingKind kind) => kind switch
    {
        BuildingKind.House => new(2.6, 8.0, 5.5, 5.6, 8.8),
        BuildingKind.Apartment => new(5.5, 150, 4, 12, 12),
        BuildingKind.Commercial => new(3, 250, 6, 5, 5),
        BuildingKind.Civic => new(3.5, 80, 10, 8, 8),
        BuildingKind.Sacral => new(4, 30, 25, 8, 14),
        BuildingKind.Industrial => new(3.5, 30, 4, 7, 7),
        BuildingKind.Agricultural => new(2.5, 14, 8, 5, 9),
        BuildingKind.Garage => new(2.2, 3.8, 2.5, 2.7, 4.0),
        BuildingKind.Annex => new(1.8, 3.2, 1.6, 2.3, 3.0),
        BuildingKind.UnderConstruction => new(2, 200, 0, 6, 6),
        _ => new(2.2, 60, 6, 4, 5),
    };

    private sealed record Source((double Lat, double Lon)[] Ring, OsmAreas.Area? Osm, bool Address)
    {
        public Dictionary<string, string>? Tags => Osm?.Tags;
    }

    private readonly GeoDem _dsm, _dtm;
    private readonly OsmAreas.Data _osm;
    private readonly AreaIndex _landuse;
    private readonly AreaIndex _osmBuildings;
    private readonly Dictionary<(int, int), List<OsmAreas.Poi>> _pois = new();

    public GeoBuildings(GeoDem dsm, GeoDem dtm, OsmAreas.Data osm)
    {
        _dsm = dsm;
        _dtm = dtm;
        _osm = osm;
        _osmBuildings = new AreaIndex(osm.Areas.Where(IsOsmBuilding));
        _landuse = new AreaIndex(osm.Areas.Where(a => !IsOsmBuilding(a) && UseOfArea(a) != null));
        foreach (var p in osm.Pois)
        {
            var c = AreaIndex.Cell(p.Lat, p.Lon);
            if (!_pois.TryGetValue(c, out var l)) _pois[c] = l = new();
            l.Add(p);
        }
    }

    public static bool IsOsmBuilding(OsmAreas.Area a) => a.Tag("building") is { } b && b != "no";

    /// <summary>
    /// The footprints of the box from the ODB GeoPackage (table <c>odb</c>, WGS84) and the OSM buildings, with heights and
    /// use, in a stable order (OSM by id, then ODB by its file order).
    /// </summary>
    public List<FranceBuildings.Footprint> Footprints(string odbGpkg, (double S, double W, double N, double E) box, Stats stats, int jobs)
    {
        var sources = new List<Source>();
        foreach (var a in _osm.Areas.Where(IsOsmBuilding).OrderBy(a => a.Id).ThenBy(a => a.Relation))
        {
            var c = Centroid(a.Rings[0]);
            if (c.Lat < box.S || c.Lat > box.N || c.Lon < box.W || c.Lon > box.E) continue;
            sources.Add(new Source(a.Rings[0], a, a.Tag("addr:housenumber") != null));
        }
        stats.Osm = sources.Count;
        var addressed = new HashSet<OsmAreas.Area>(ReferenceEqualityComparer.Instance);

        using (var conn = GeoPackageReader.Open(odbGpkg))
        {
            string table = "odb";
            using var cmd = GeoPackageReader.BboxQuery(conn, table, ["address", "floors"], box.W, box.S, box.E, box.N);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r.IsDBNull(2)) continue;
                bool address = !r.IsDBNull(0) && r.GetString(0) is { } ad && ad != ".." && ad.Length > 0;
                foreach (var ring in GeoPackageReader.ParsePolygons((byte[])r.GetValue(2)))
                {
                    var pts = new (double Lat, double Lon)[ring.Count];
                    for (int k = 0; k < ring.Count; k++) pts[k] = (ring.Xyz[k * 3 + 1], ring.Xyz[k * 3]);
                    if (pts.Length < 4) continue;
                    var c = Centroid(pts);
                    if (c.Lat < box.S || c.Lat > box.N || c.Lon < box.W || c.Lon > box.E) continue;
                    // OSM wins: its footprint over the ODB's centre, or its centre inside the ODB's
                    var hit = _osmBuildings.Containing(c.Lat, c.Lon).FirstOrDefault();
                    hit ??= _osmBuildings.Near(pts).FirstOrDefault(o => OsmAreas.Contains(pts, Centroid(o.Rings[0]).Lat, Centroid(o.Rings[0]).Lon));
                    if (hit != null)
                    {
                        stats.OdbDropped++;
                        if (address) addressed.Add(hit);
                        continue;
                    }
                    sources.Add(new Source(pts, null, address));
                    stats.Odb++;
                }
            }
        }
        // the OSM buildings that replaced an addressed ODB footprint keep the address
        for (int i = 0; i < stats.Osm; i++)
            if (!sources[i].Address && addressed.Contains(sources[i].Osm!)) sources[i] = sources[i] with { Address = true };

        var result = new FranceBuildings.Footprint?[sources.Count];
        Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0, sources.Count, 256), new ParallelOptions { MaxDegreeOfParallelism = jobs }, range =>
        {
            var cDsm = new GeoDem.Cursor();
            var cDtm = new GeoDem.Cursor();
            for (int i = range.Item1; i < range.Item2; i++) result[i] = Make(sources[i], stats, ref cDsm, ref cDtm);
        });
        var built = result.OfType<FranceBuildings.Footprint>().ToList();
        // the year: a tagged start_date, else a house's lot pattern (GeoEras)
        var facts = built.Select(f =>
        {
            var ring = f.Ring as (double Lat, double Lon)[] ?? f.Ring.ToArray();
            var c = Centroid(ring);
            return (c.Lat, c.Lon, f.Kind, AreaM2(ring), (int)(f.Floors ?? 0), f.Year);
        }).ToList();
        var csv = Environment.GetEnvironmentVariable("GEO_ERAS_CSV") is { Length: > 0 } path ? new StreamWriter(path) : null;
        csv?.WriteLine("lat,lon,area,floors,houses,two_share,median_m2,outbuildings,year");
        var years = GeoEras.Years(facts, out stats.YearsTagged, out stats.YearsEstimated, csv == null ? null : (i, lot, y) =>
            csv.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{facts[i].Lat:F6},{facts[i].Lon:F6},{facts[i].Item4:F0},{facts[i].Item5},{lot.Houses},{lot.TwoStoreyShare:F2},{lot.MedianHouseM2:F0},{lot.Outbuildings},{y}")));
        csv?.Dispose();
        for (int i = 0; i < built.Count; i++)
        {
            if (years[i] != 0) stats.ByEra.AddOrUpdate(EraName(years[i]), 1, (_, n) => n + 1);
            built[i] = built[i] with { Year = years[i] };
        }
        return built;
    }

    /// <summary>The era a year falls in, for the stage's report.</summary>
    public static string EraName(ushort year) => year switch
    {
        < 1920 => "before 1920",
        < 1946 => "1920-45",
        < 1966 => "1946-65",
        < 1990 => "1966-89",
        _ => "1990 on",
    };

    private FranceBuildings.Footprint? Make(Source s, Stats stats, ref GeoDem.Cursor cDsm, ref GeoDem.Cursor cDtm)
    {
        double area = AreaM2(s.Ring);
        if (area < 4) return null;
        var samples = Samples(s.Ring, ref cDsm, ref cDtm);
        var (kind, from) = Classify(s, area, samples.Count > 0 ? Percentile(samples, 0.5) : double.NaN);
        stats.UseFrom.AddOrUpdate(from, 1, (_, n) => n + 1);
        var range = RangeOf(kind);

        double median = samples.Count > 0 ? Percentile(samples, 0.5) : double.NaN;
        double? levels = s.Tags?.GetValueOrDefault("building:levels") is { } lv
            && double.TryParse(lv, NumberStyles.Float, CultureInfo.InvariantCulture, out double l) && l is >= 1 and < 200 ? l : null;
        var (wall, ridge, how) = Heights(samples, area, range, s.Tags?.GetValueOrDefault("roof:shape"), levels);
        if (how == HeightFrom.NoSamples) Interlocked.Increment(ref stats.NoSamples);
        if (how == HeightFrom.Bare) Interlocked.Increment(ref stats.Bare);
        if (how == HeightFrom.Clamped) Interlocked.Increment(ref stats.Clamped);
        if (kind == BuildingKind.Annex) Interlocked.Increment(ref stats.Sheds);
        if (ridge > wall) Interlocked.Increment(ref stats.Pitched); else Interlocked.Increment(ref stats.Flat);
        stats.ByKind.AddOrUpdate(kind, 1, (_, n) => n + 1);
        stats.Heights.Add((kind, median, wall, ridge, area));
        byte floors = (byte)Math.Clamp((int)Math.Round((wall - 0.5) / 3.0), 1, 255);
        return new FranceBuildings.Footprint(s.Ring, wall, ridge, kind, floors, GeoEras.ParseStartDate(s.Tags?.GetValueOrDefault("start_date")));
    }

    public enum HeightFrom { Survey, Clamped, Bare, NoSamples }

    /// <summary>
    /// The eave-and-ridge rule on a footprint's sorted DSM − DTM samples: eave p10 and ridge p90 where the roof is pitched (an
    /// OSM <c>roof:shape</c> other than flat, or a rise of a metre or more with the median between them: a flat roof with
    /// plant on it has its median at its p10), flat at the median otherwise; clamped to the use's storeys, bounded by OSM's
    /// levels where given; the use's defaults where the survey shows ground or nothing.
    /// </summary>
    public static (double Wall, double Ridge, HeightFrom How) Heights(List<double> sorted, double areaM2, Range range, string? roofShape, double? levels)
    {
        double wall, ridge;
        var how = HeightFrom.Survey;
        if (sorted.Count == 0) { how = HeightFrom.NoSamples; (wall, ridge) = (range.DefaultWall, range.DefaultRidge); }
        else if (Percentile(sorted, 0.5) < BareM) { how = HeightFrom.Bare; (wall, ridge) = (range.DefaultWall, range.DefaultRidge); }
        else
        {
            double median = Percentile(sorted, 0.5), p10 = Percentile(sorted, 0.1), p90 = Percentile(sorted, 0.9), rise = p90 - p10;
            bool pitched = roofShape is { } rs ? rs != "flat"
                : rise >= 1.0 && areaM2 < FlatOverM2 && (median - p10) / rise is >= 0.15 and <= 0.85;
            (wall, ridge) = pitched ? (p10, p90) : (median, median);
            double w0 = wall, r0 = ridge;
            wall = Math.Clamp(wall, range.MinWall, range.MaxWall);
            ridge = Math.Clamp(ridge - w0 + wall, wall, wall + range.MaxRise);
            if (Math.Abs(w0 - wall) > 0.5 || Math.Abs(r0 - ridge) > 0.5) how = HeightFrom.Clamped;
        }
        // OSM's storeys, where given, bound the wall
        if (levels is { } lv)
        {
            double w = Math.Clamp(wall, lv * 2.6, lv * 3.6 + 1.5);
            ridge += w - wall;
            wall = w;
        }
        if (ridge - wall < FranceBuildings.MinPitch) ridge = wall;
        return (wall, ridge, how);
    }

    /// <summary>DSM − DTM at every metre inside the footprint shrunk by <see cref="ShrinkM"/> (all of it when that leaves under 3).</summary>
    private List<double> Samples((double Lat, double Lon)[] ring, ref GeoDem.Cursor cDsm, ref GeoDem.Cursor cDtm)
    {
        var grid = new (double X, double Y)[ring.Length];
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        for (int k = 0; k < ring.Length; k++)
        {
            grid[k] = _dsm.Crs.FromLatLon(ring[k].Lat, ring[k].Lon);
            (x0, y0, x1, y1) = (Math.Min(x0, grid[k].X), Math.Min(y0, grid[k].Y), Math.Max(x1, grid[k].X), Math.Max(y1, grid[k].Y));
        }
        var inner = new List<double>();
        var all = new List<double>();
        for (double y = Math.Floor(y0) + 0.5; y < y1; y++)
            for (double x = Math.Floor(x0) + 0.5; x < x1; x++)
            {
                if (!Inside(grid, x, y)) continue;
                double s = _dsm.Sample(x, y, ref cDsm), g = _dtm.Sample(x, y, ref cDtm);
                if (double.IsNaN(s) || double.IsNaN(g)) continue;
                all.Add(s - g);
                if (EdgeDistance(grid, x, y) >= ShrinkM) inner.Add(s - g);
            }
        var use = inner.Count >= 3 ? inner : all;
        use.Sort();
        return use;
    }

    /// <summary>The use and where it came from (for the report).</summary>
    private (BuildingKind Kind, string From) Classify(Source s, double area, double median)
    {
        if (s.Tags != null && FromTags(s.Tags) is { } tagged) return (tagged, "osm building tag");
        var c = Centroid(s.Ring);
        // the POIs inside
        BuildingKind? poi = null;
        foreach (var p in PoisNear(c.Lat, c.Lon, s.Ring))
            if (FromTags(p.Tags) is { } k && (poi == null || Rank(k) > Rank(poi.Value))) poi = k;
        if (poi is { } pk && area >= ShedM2) return (pk, "osm poi inside");

        if (area < ShedM2) return (BuildingKind.Annex, "size: shed");
        string? use = null;
        foreach (var a in _landuse.Containing(c.Lat, c.Lon))
        {
            var u = UseOfArea(a);
            if (u != null && (use == null || UsePriority(u) > UsePriority(use))) use = u;
        }
        bool tall = median >= 9;
        if (!s.Address && area < GarageM2 && use is null or "residential" or "farm") return (BuildingKind.Garage, "size: outbuilding, no address");
        switch (use)
        {
            case "commercial": return (BuildingKind.Commercial, "land use");
            case "industrial": return (BuildingKind.Industrial, "land use");
            case "farm": return (area < 300 && s.Address ? BuildingKind.House : BuildingKind.Agricultural, "land use");
            case "civic": return (area < 60 ? BuildingKind.Annex : BuildingKind.Civic, "land use");
            case "sacral": return (area < 60 ? BuildingKind.Annex : BuildingKind.Sacral, "land use");
            case "leisure": return (area < 60 ? BuildingKind.Annex : BuildingKind.Civic, "land use");
            case "residential":
                if (area < 350) return (tall ? BuildingKind.Apartment : BuildingKind.House, "land use + size");
                return (BuildingKind.Apartment, "land use + size");
        }
        // no land use: size and height alone
        if (area < 350) return (tall ? BuildingKind.Apartment : BuildingKind.House, "size");
        if (area < FlatOverM2) return (tall ? BuildingKind.Apartment : BuildingKind.Commercial, "size");
        return (tall ? BuildingKind.Commercial : BuildingKind.Industrial, "size");
    }

    /// <summary>A kind from OSM tags (a building's or a POI's), or null when they say nothing about use.</summary>
    public static BuildingKind? FromTags(Dictionary<string, string> t)
    {
        switch (t.GetValueOrDefault("building"))
        {
            case "house" or "detached" or "semidetached_house" or "bungalow" or "farm" or "cabin" or "static_caravan": return BuildingKind.House;
            case "apartments" or "terrace" or "dormitory": return BuildingKind.Apartment;
            case "commercial" or "retail" or "office" or "supermarket" or "hotel" or "kiosk" or "mall": return BuildingKind.Commercial;
            case "industrial" or "warehouse" or "manufacture" or "factory" or "storage_tank" or "service" or "transformer_tower": return BuildingKind.Industrial;
            case "church" or "chapel" or "cathedral" or "mosque" or "temple" or "synagogue" or "religious" or "shrine": return BuildingKind.Sacral;
            case "school" or "university" or "college" or "hospital" or "public" or "civic" or "government" or "fire_station" or "train_station"
                or "transportation" or "kindergarten" or "sports_hall" or "stadium" or "sports_centre" or "grandstand" or "library" or "museum": return BuildingKind.Civic;
            case "garage" or "garages" or "carport" or "parking": return BuildingKind.Garage;
            case "shed" or "hut" or "roof" or "gazebo" or "pavilion" or "bunker" or "toilets": return BuildingKind.Annex;
            case "barn" or "farm_auxiliary" or "greenhouse" or "silo" or "stable" or "cowshed" or "agricultural": return BuildingKind.Agricultural;
            case "construction": return BuildingKind.UnderConstruction;
        }
        switch (t.GetValueOrDefault("amenity"))
        {
            case "place_of_worship": return BuildingKind.Sacral;
            case "school" or "college" or "university" or "hospital" or "library" or "townhall" or "fire_station" or "police" or "community_centre"
                or "theatre" or "arts_centre" or "kindergarten" or "courthouse" or "clinic": return BuildingKind.Civic;
            case "restaurant" or "cafe" or "fast_food" or "bank" or "pharmacy" or "bar" or "pub" or "fuel" or "cinema" or "nightclub"
                or "car_wash" or "dentist" or "doctors" or "post_office" or "marketplace" or "ice_cream": return BuildingKind.Commercial;
        }
        if (t.ContainsKey("shop") || t.ContainsKey("office") || t.ContainsKey("craft") || t.GetValueOrDefault("tourism") is "hotel" or "motel" or "hostel")
            return BuildingKind.Commercial;
        if (t.GetValueOrDefault("building") == "residential") return BuildingKind.Apartment;
        return null;
    }

    private static int Rank(BuildingKind k) => k switch { BuildingKind.Sacral => 3, BuildingKind.Civic => 2, BuildingKind.Commercial => 1, _ => 0 };

    /// <summary>What a land-use area says about the buildings on it, or null.</summary>
    public static string? UseOfArea(OsmAreas.Area a)
    {
        switch (a.Tag("landuse"))
        {
            case "residential": return "residential";
            case "retail" or "commercial": return "commercial";
            case "industrial" or "railway" or "port": return "industrial";
            case "farmyard" or "farmland" or "meadow" or "orchard" or "animal_keeping" or "greenhouse_horticulture": return "farm";
            case "religious" or "cemetery": return "sacral";
            case "education" or "institutional" or "military" or "civic_admin": return "civic";
        }
        switch (a.Tag("amenity"))
        {
            case "school" or "college" or "university" or "hospital" or "kindergarten" or "prison" or "fire_station" or "police" or "townhall": return "civic";
            case "place_of_worship" or "grave_yard" or "monastery": return "sacral";
            case "parking": return "commercial";
        }
        if (a.Tag("leisure") is "park" or "sports_centre" or "stadium" or "golf_course" or "pitch" or "recreation_ground" or "marina") return "leisure";
        if (a.Tag("aeroway") is "aerodrome") return "industrial";
        return null;
    }

    /// <summary>The finer use wins where land uses overlap (a school inside a residential area).</summary>
    private static int UsePriority(string use) => use switch
    {
        "sacral" => 6, "civic" => 5, "leisure" => 4, "commercial" => 3, "industrial" => 2, "farm" => 1, _ => 0,
    };

    private IEnumerable<OsmAreas.Poi> PoisNear(double lat, double lon, (double Lat, double Lon)[] ring)
    {
        var (ci, cj) = AreaIndex.Cell(lat, lon);
        for (int di = -1; di <= 1; di++)
            for (int dj = -1; dj <= 1; dj++)
                if (_pois.TryGetValue((ci + di, cj + dj), out var list))
                    foreach (var p in list)
                        if (OsmAreas.Contains(ring, p.Lat, p.Lon)) yield return p;
    }

    // ---- small geometry ------------------------------------------------------------------------------------------

    public static (double Lat, double Lon) Centroid((double Lat, double Lon)[] ring)
    {
        // the vertex mean of the ring less its closing point
        int n = ring.Length > 1 && ring[0] == ring[^1] ? ring.Length - 1 : ring.Length;
        double la = 0, lo = 0;
        for (int i = 0; i < n; i++) { la += ring[i].Lat; lo += ring[i].Lon; }
        return (la / n, lo / n);
    }

    /// <summary>The ring's area in square metres (local equirectangular: well under a percent off at a building's size).</summary>
    public static double AreaM2((double Lat, double Lon)[] ring)
    {
        double lat0 = ring[0].Lat * Math.PI / 180, kx = 111_320 * Math.Cos(lat0), ky = 110_574;
        double sum = 0;
        for (int i = 0; i < ring.Length; i++)
        {
            var a = ring[i];
            var b = ring[(i + 1) % ring.Length];
            sum += (a.Lon * kx) * (b.Lat * ky) - (b.Lon * kx) * (a.Lat * ky);
        }
        return Math.Abs(sum) / 2;
    }

    private static bool Inside((double X, double Y)[] ring, double x, double y)
    {
        bool inside = false;
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
        {
            var a = ring[i];
            var b = ring[j];
            if (a.Y > y != b.Y > y && x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }

    private static double EdgeDistance((double X, double Y)[] ring, double x, double y)
    {
        double best = double.MaxValue;
        for (int i = 0; i + 1 < ring.Length; i++)
            best = Math.Min(best, Geometry2.PointSegment(x, y, ring[i].X, ring[i].Y, ring[i + 1].X, ring[i + 1].Y));
        return best;
    }

    public static double Percentile(List<double> sorted, double p) => sorted[Math.Clamp((int)Math.Round(p * (sorted.Count - 1)), 0, sorted.Count - 1)];

    /// <summary>Areas bucketed by their box on a 0.002° grid (~200 m), for "which areas hold this point".</summary>
    public sealed class AreaIndex
    {
        private const double CellDeg = 0.002;
        private readonly Dictionary<(int, int), List<(OsmAreas.Area Area, double S, double W, double N, double E)>> _cells = new();
        public readonly List<OsmAreas.Area> All;

        public static (int, int) Cell(double lat, double lon) => ((int)Math.Floor(lat / CellDeg), (int)Math.Floor(lon / CellDeg));

        public AreaIndex(IEnumerable<OsmAreas.Area> areas)
        {
            All = areas.ToList();
            foreach (var a in All)
            {
                var r = a.Rings[0];
                double s = r.Min(p => p.Lat), n = r.Max(p => p.Lat), w = r.Min(p => p.Lon), e = r.Max(p => p.Lon);
                var (i0, j0) = Cell(s, w);
                var (i1, j1) = Cell(n, e);
                // a huge area (a whole farm district) is bucketed by cells too, but capped: 400 × 400 cells is 80 km
                if ((long)(i1 - i0 + 1) * (j1 - j0 + 1) > 160_000) continue;
                for (int i = i0; i <= i1; i++)
                    for (int j = j0; j <= j1; j++)
                    {
                        if (!_cells.TryGetValue((i, j), out var l)) _cells[(i, j)] = l = new();
                        l.Add((a, s, w, n, e));
                    }
            }
        }

        public IEnumerable<OsmAreas.Area> Containing(double lat, double lon)
        {
            if (!_cells.TryGetValue(Cell(lat, lon), out var list)) yield break;
            foreach (var (a, s, w, n, e) in list)
                if (lat >= s && lat <= n && lon >= w && lon <= e && OsmAreas.Contains(a, lat, lon)) yield return a;
        }

        /// <summary>The areas whose boxes meet a ring's box.</summary>
        public IEnumerable<OsmAreas.Area> Near((double Lat, double Lon)[] ring)
        {
            double s = ring.Min(p => p.Lat), n = ring.Max(p => p.Lat), w = ring.Min(p => p.Lon), e = ring.Max(p => p.Lon);
            var (i0, j0) = Cell(s, w);
            var (i1, j1) = Cell(n, e);
            var seen = new HashSet<OsmAreas.Area>(ReferenceEqualityComparer.Instance);
            for (int i = i0; i <= i1; i++)
                for (int j = j0; j <= j1; j++)
                    if (_cells.TryGetValue((i, j), out var list))
                        foreach (var (a, as_, aw, an, ae) in list)
                            if (an >= s && as_ <= n && ae >= w && aw <= e && seen.Add(a)) yield return a;
        }
    }
}
