using System.Text.Json;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Land cover where there is no swissTLM3D (#2218, Ontario P3; docs/notes/tools/geo-cover.md), at every vertex of a work
/// frame's leaves (<see cref="FrameCoverSpace"/>):
/// <list type="number">
/// <item>the base from a land-cover raster read at each vertex (Ontario Land Cover v1, 15 m: <see cref="OlcClass"/>);
/// impervious ground is paved inside OSM's commercial, retail and industrial land use, open elsewhere (P2's roads pave the
/// streets);</item>
/// <item>OSM areas over it in <see cref="Layers"/>' order, coarse uses first and finer ones over them (a park, then the
/// wood in it, then its pitch);</item>
/// <item>the airfields' paving (<see cref="Airfield"/>, #2580): OSM draws a runway and a taxiway as lines, so no area above holds them;</item>
/// <item>water last: the Ontario Hydro Network's waterbodies and OSM's, and its streams as narrow channels laid in the
/// ground model's lowest line (an OHN line is "within 5 metres"; a creek drawn on its bank would hang water down the
/// slope). Water is never overwritten (<see cref="CoverExtractor.Stamped"/>).</item>
/// </list>
/// The water pass (<c>--cube-water</c>) then gives the Water class its level from the ground model and a bed.
/// </summary>
public sealed class GeoCover
{
    /// <summary>A stream's half width on the ground (m): 1–2 lattice cells of a level-14 leaf each side of its line.</summary>
    public const double StreamHalfWidthM = 2.0;

    /// <summary>How far either side of an OHN line its channel's lowest ground is looked for (m).</summary>
    public const double StreamSnapM = 8.0;

    public sealed class Stats
    {
        public long Stamped, Streams, StreamVertices, SnappedMetres;
    }

    private readonly GeoClassRaster? _olc;
    private readonly OsmAreas.Data _osm;
    private readonly List<List<(double Lat, double Lon)[]>> _waterPolys;
    private readonly List<(double Lat, double Lon)[]> _streams;
    private readonly GeoBuildings.AreaIndex _paved;
    private readonly IReadOnlyList<Paving> _airfields;

    /// <summary>A paved shape of an airfield: its outer ring then its holes, lat/lon.</summary>
    public sealed record Paving(List<(double Lat, double Lon)[]> Rings, CoverClass Class);

    public GeoCover(GeoClassRaster? olc, OsmAreas.Data osm, IEnumerable<string> ohnWater, IEnumerable<string> ohnCourses, GeoDem? dtm, Stats stats,
        IReadOnlyList<Paving>? airfields = null)
    {
        _airfields = airfields ?? [];
        _olc = olc;
        _osm = osm;
        _waterPolys = ohnWater.SelectMany(ReadPolygons).ToList();
        var lines = ohnCourses.SelectMany(f => ReadLines(f, p => p.GetValueOrDefault("WATERCOURSE_TYPE") is null or "Stream")).ToList();
        // the streams inside a waterbody are the river's own centreline: its polygon already draws it
        _streams = lines.Select(l => dtm == null ? l : Snap(l, dtm, stats)).ToList();
        // under an airfield's paving a stream runs in a culvert
        if (_airfields.Count > 0) _streams = _streams.SelectMany(l => Outside(l, _airfields)).ToList();
        stats.Streams = _streams.Count;
        _paved = new GeoBuildings.AreaIndex(osm.Areas.Where(a => a.Tag("landuse") is "commercial" or "retail" or "industrial"));
    }

    /// <summary>What an airport's network paves (<see cref="AirfieldPaving"/>), on the Earth.</summary>
    public static List<Paving> Airfield(AirportSite site) =>
        AirfieldPaving.Of(site).Select(s => new Paving(
            s.Rings.Select(r => r.Select(p => { var g = site.ToGeo(p); return (g.Lat, g.Lon); }).ToArray()).ToList(),
            s.Surface == SiteSurface.Gravel ? CoverClass.Gravel : CoverClass.PavedArea)).ToList();

    /// <summary>The runs of a line's points that lie on none of the paved shapes (a line of two points or more each).</summary>
    public static IEnumerable<(double Lat, double Lon)[]> Outside((double Lat, double Lon)[] line, IReadOnlyList<Paving> paved)
    {
        if (line.Length == 0) yield break;
        double s = line.Min(p => p.Lat), n = line.Max(p => p.Lat), w = line.Min(p => p.Lon), e = line.Max(p => p.Lon);
        var near = paved.Where(a => a.Rings[0].Max(p => p.Lat) >= s && a.Rings[0].Min(p => p.Lat) <= n
            && a.Rings[0].Max(p => p.Lon) >= w && a.Rings[0].Min(p => p.Lon) <= e).ToList();
        if (near.Count == 0) { yield return line; yield break; }
        var run = new List<(double Lat, double Lon)>();
        foreach (var p in line)
        {
            if (!near.Any(a => OsmAreas.Contains(a.Rings[0], p.Lat, p.Lon) && !a.Rings.Skip(1).Any(h => OsmAreas.Contains(h, p.Lat, p.Lon)))) { run.Add(p); continue; }
            if (run.Count > 1) yield return run.ToArray();
            run.Clear();
        }
        if (run.Count > 1) yield return run.ToArray();
    }

    /// <summary>Ontario Land Cover v1.0's codes (its legend, <c>olc-v1-legend.json</c>) onto the cover classes; impervious ground is decided by the caller.</summary>
    public static CoverClass OlcClass(int code) => code switch
    {
        14 => CoverClass.Sand,                                                   // dune
        16 or 35 => CoverClass.Shrub,                                            // shrubland, thicket swamp
        18 => CoverClass.OpenForest,                                             // sparse treed
        21 or 22 or 23 or 24 or 31 or 32 or 33 or 34 => CoverClass.Forest,      // forests and treed swamps
        25 => CoverClass.Woodland,                                               // hedge row
        36 or 37 or 38 => CoverClass.Wetland,                                    // bog, fen, marsh
        // prairie, savanna, alvar, meadow, barren, water (drawn from OHN, exactly), pervious built-up, crops, hay, transport
        _ => CoverClass.Open,
    };

    /// <summary>AAFC Annual Crop Inventory codes (<c>aci_crop_classifications.csv</c>) onto the game's crops; null for what is no crop.</summary>
    public static CropKind? AciCrop(int code) => code switch
    {
        110 or 192 => CropKind.Meadow,                         // grassland, sod
        122 => CropKind.Pasture,                               // pasture and forages
        131 => CropKind.Fallow,
        133 or 134 or 135 or 136 or 132 or 195 or 196 => CropKind.Barley, // barley, oats, other grains, cereals
        137 or 138 or 139 or 140 or 145 or 146 => CropKind.Wheat,         // rye, spelt, triticale, wheat
        147 or 142 => CropKind.Maize,                          // corn, sorghum
        153 or 155 or 154 or 150 or 159 => CropKind.Rapeseed, // canola, mustard, flax, oilseeds
        157 => CropKind.Sunflower,
        158 or 160 or 161 or 162 or 163 or 167 or 168 or 174 or 198 => CropKind.Legumes, // soybeans, pulses, beans
        177 => CropKind.Potato,
        178 => CropKind.SugarBeet,
        175 or 176 or 179 or 193 => CropKind.Vegetables,
        _ => null,
    };

    /// <summary>OLC's anthropogenic (impervious) code.</summary>
    public const int OlcImpervious = 52;

    /// <summary>The OSM layers, in stamping order: each a predicate on an area's tags and its class.</summary>
    public static readonly (string Name, Func<OsmAreas.Area, bool> Is, CoverClass Class)[] Layers =
    [
        ("institution", a => a.Tag("amenity") is "school" or "college" or "university" or "hospital" or "kindergarten"
            || a.Tag("landuse") is "education" or "institutional", CoverClass.Institution),
        ("cemetery", a => a.Tag("landuse") == "cemetery" || a.Tag("amenity") == "grave_yard", CoverClass.Cemetery),
        ("park", a => a.Tag("leisure") is "park" or "garden" or "nature_reserve" or "dog_park" || a.Tag("landuse") is "recreation_ground" or "village_green", CoverClass.Park),
        ("golf", a => a.Tag("leisure") == "golf_course", CoverClass.Golf),
        ("campsite", a => a.Tag("tourism") is "camp_site" or "caravan_site", CoverClass.Campsite),
        ("leisure", a => a.Tag("leisure") is "playground" or "water_park" or "amusement_arcade" || a.Tag("tourism") is "zoo" or "theme_park", CoverClass.Leisure),
        ("allotment", a => a.Tag("landuse") == "allotments", CoverClass.Allotment),
        ("orchard", a => a.Tag("landuse") == "orchard", CoverClass.Orchard),
        ("nursery", a => a.Tag("landuse") == "plant_nursery", CoverClass.Nursery),
        ("vineyard", a => a.Tag("landuse") == "vineyard", CoverClass.Vineyard),
        ("quarry", a => a.Tag("landuse") == "quarry", CoverClass.Quarry),
        ("landfill", a => a.Tag("landuse") == "landfill", CoverClass.Landfill),
        ("works", a => a.Tag("man_made") is "wastewater_plant" or "water_works" || a.Tag("power") is "plant" or "substation", CoverClass.Industrial),
        ("forest", a => a.Tag("landuse") == "forest" || a.Tag("natural") == "wood", CoverClass.Forest),
        ("scrub", a => a.Tag("natural") == "scrub", CoverClass.Shrub),
        ("wetland", a => a.Tag("natural") == "wetland", CoverClass.Wetland),
        ("sand", a => a.Tag("natural") is "beach" or "sand", CoverClass.Sand),
        ("pitch", a => a.Tag("leisure") is "pitch" or "track" or "stadium" or "sports_centre" && a.Tag("building") == null, CoverClass.SportsField),
        ("pool", a => a.Tag("leisure") == "swimming_pool" || a.Tag("amenity") == "swimming_pool", CoverClass.Pool),
        ("parking", a => a.Tag("amenity") == "parking" && a.Tag("parking") is null or "surface" && a.Tag("building") == null, CoverClass.ParkingPublic),
        ("water", a => a.Tag("natural") == "water" || a.Tag("waterway") == "riverbank" || a.Tag("landuse") is "reservoir" or "basin", CoverClass.Water),
    ];

    /// <summary>The frame's cover: the raster's base at every vertex, then the OSM layers, then the water.</summary>
    public void Rasterise(FramePlan plan, FrameCoverSpace space, Stats stats, int jobs)
    {
        if (_olc != null)
            Parallel.ForEach(plan.Core, new ParallelOptions { MaxDegreeOfParallelism = jobs }, leaf =>
            {
                var t = plan.Transform(leaf);
                var cells = space.Cover[leaf];
                int side = t.Cells + 1;
                for (int j = 0; j < side; j++)
                    for (int i = 0; i < side; i++)
                    {
                        var (x, y) = t.LatticeToPlane(i, j);
                        var (lat, lon) = plan.Frame.Plane.FromPlane(x, y);
                        int code = _olc.At(lat, lon);
                        var cls = code == OlcImpervious && _paved.Containing(lat, lon).Any() ? CoverClass.PavedArea : OlcClass(code);
                        cells[j * side + i] = (byte)cls;
                    }
            });

        // a frame's box in degrees, so the areas it cannot touch are skipped
        double s = double.MaxValue, w = double.MaxValue, n = double.MinValue, e = double.MinValue;
        foreach (var leaf in plan.Core)
        {
            var t = plan.Transform(leaf);
            foreach (var (ci, cj) in new[] { (0, 0), (t.Cells, 0), (0, t.Cells), (t.Cells, t.Cells) })
            {
                var (x, y) = t.LatticeToPlane(ci, cj);
                var (la, lo) = plan.Frame.Plane.FromPlane(x, y);
                (s, w, n, e) = (Math.Min(s, la), Math.Min(w, lo), Math.Max(n, la), Math.Max(e, lo));
            }
        }
        bool Touches((double Lat, double Lon)[] r)
        {
            double rs = double.MaxValue, rw = double.MaxValue, rn = double.MinValue, re = double.MinValue;
            foreach (var (la, lo) in r) (rs, rw, rn, re) = (Math.Min(rs, la), Math.Min(rw, lo), Math.Max(rn, la), Math.Max(re, lo));
            return rn >= s && rs <= n && re >= w && rw <= e;
        }
        List<(double X, double Y)> OnPlane((double Lat, double Lon)[] r) => r.Select(p => plan.Frame.Plane.ToPlane(p.Lat, p.Lon)).ToList();

        foreach (var (_, isLayer, cls) in Layers)
        {
            if (cls == CoverClass.Water)
                foreach (var a in _airfields)
                    if (Touches(a.Rings[0])) { space.StampPlane(a.Rings.Select(OnPlane).ToList(), a.Class); stats.Stamped++; }
            foreach (var a in _osm.Areas)
            {
                if (GeoBuildings.IsOsmBuilding(a) && cls != CoverClass.ParkingPublic) continue;
                if (!isLayer(a) || !Touches(a.Rings[0])) continue;
                space.StampPlane(a.Rings.Select(OnPlane).ToList(), cls);
                stats.Stamped++;
            }
        }
        foreach (var poly in _waterPolys)
        {
            if (!Touches(poly[0])) continue;
            space.StampPlane(poly.Select(OnPlane).ToList(), CoverClass.Water);
            stats.Stamped++;
        }
        foreach (var line in _streams)
        {
            if (!Touches(line)) continue;
            foreach (var band in Bands(line.Select(p => plan.Frame.Plane.ToPlane(p.Lat, p.Lon)).ToList(), StreamHalfWidthM))
                space.StampPlane([band], CoverClass.Water);
        }
    }

    /// <summary>A line's channel: one closed quad a segment, as wide as twice the half width, with a square cap at each vertex.</summary>
    public static IEnumerable<List<(double X, double Y)>> Bands(List<(double X, double Y)> line, double half)
    {
        for (int k = 0; k + 1 < line.Count; k++)
        {
            var (ax, ay) = line[k];
            var (bx, by) = line[k + 1];
            double dx = bx - ax, dy = by - ay, len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-6) continue;
            double ux = dx / len * half, uy = dy / len * half, nx = -uy, ny = ux;
            // extended by the half width at both ends, so consecutive pieces overlap at a bend
            ax -= ux; ay -= uy; bx += ux; by += uy;
            yield return [(ax + nx, ay + ny), (ax - nx, ay - ny), (bx - nx, by - ny), (bx + nx, by + ny), (ax + nx, ay + ny)];
        }
    }

    /// <summary>
    /// A stream's line moved into its channel: densified every 2 m, each point to the lowest ground model sample within
    /// <see cref="StreamSnapM"/> across the line (every 0.5 m), then smoothed over its neighbours so a pit does not kink it.
    /// </summary>
    public static (double Lat, double Lon)[] Snap((double Lat, double Lon)[] line, GeoDem dtm, Stats stats)
    {
        var cur = new GeoDem.Cursor();
        var g = line.Select(p => { var (a, b) = dtm.Crs.FromLatLon(p.Lat, p.Lon); return (X: a, Y: b); }).ToList();
        var dense = new List<(double X, double Y)>();
        for (int k = 0; k + 1 < g.Count; k++)
        {
            double len = Math.Sqrt((g[k + 1].X - g[k].X) * (g[k + 1].X - g[k].X) + (g[k + 1].Y - g[k].Y) * (g[k + 1].Y - g[k].Y));
            int steps = Math.Max(1, (int)Math.Ceiling(len / 2));
            for (int s = 0; s < steps; s++)
                dense.Add((g[k].X + (g[k + 1].X - g[k].X) * s / steps, g[k].Y + (g[k + 1].Y - g[k].Y) * s / steps));
        }
        if (g.Count > 0) dense.Add(g[^1]);
        if (dense.Count < 2) return line;
        var offsets = new double[dense.Count];
        for (int k = 0; k < dense.Count; k++)
        {
            var a = dense[Math.Max(0, k - 1)];
            var b = dense[Math.Min(dense.Count - 1, k + 1)];
            double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-9) continue;
            double nx = -dy / len, ny = dx / len, best = double.MaxValue, at = 0;
            for (double o = -StreamSnapM; o <= StreamSnapM + 1e-9; o += 0.5)
            {
                double h = dtm.Sample(dense[k].X + nx * o, dense[k].Y + ny * o, ref cur);
                // ties go to the smaller move
                if (!double.IsNaN(h) && (h < best - 1e-3 || (Math.Abs(h - best) <= 1e-3 && Math.Abs(o) < Math.Abs(at)))) { best = h; at = o; }
            }
            offsets[k] = at;
        }
        var result = new (double Lat, double Lon)[dense.Count];
        for (int k = 0; k < dense.Count; k++)
        {
            double sum = 0; int cnt = 0;
            for (int d = -3; d <= 3; d++) if (k + d >= 0 && k + d < dense.Count) { sum += offsets[k + d]; cnt++; }
            double o = sum / cnt;
            var a = dense[Math.Max(0, k - 1)];
            var b = dense[Math.Min(dense.Count - 1, k + 1)];
            double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Max(1e-9, Math.Sqrt(dx * dx + dy * dy));
            result[k] = dtm.Crs.ToLatLon(dense[k].X - dy / len * o, dense[k].Y + dx / len * o);
            stats.SnappedMetres += (long)Math.Round(Math.Abs(o));
        }
        stats.StreamVertices += dense.Count;
        return result;
    }

    // ---- GeoJSON (the OHN layers as LIO's MapServer gives them: WGS84 lon, lat) ----------------------------------

    /// <summary>The polygons of a GeoJSON file, each its outer ring then its holes, lat/lon.</summary>
    public static IEnumerable<List<(double Lat, double Lon)[]>> ReadPolygons(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        foreach (var f in doc.RootElement.GetProperty("features").EnumerateArray())
        {
            if (!f.TryGetProperty("geometry", out var geom) || geom.ValueKind != JsonValueKind.Object) continue;
            string type = geom.GetProperty("type").GetString() ?? "";
            var coords = geom.GetProperty("coordinates");
            if (type == "Polygon") yield return Rings(coords);
            else if (type == "MultiPolygon") foreach (var poly in coords.EnumerateArray()) yield return Rings(poly);
        }

        static List<(double, double)[]> Rings(JsonElement poly) =>
            poly.EnumerateArray().Select(r => r.EnumerateArray().Select(p => (p[1].GetDouble(), p[0].GetDouble())).ToArray()).ToList();
    }

    /// <summary>The lines of a GeoJSON file whose properties pass <paramref name="keep"/>, lat/lon.</summary>
    public static IEnumerable<(double Lat, double Lon)[]> ReadLines(string path, Func<Dictionary<string, string?>, bool> keep)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        foreach (var f in doc.RootElement.GetProperty("features").EnumerateArray())
        {
            if (!f.TryGetProperty("geometry", out var geom) || geom.ValueKind != JsonValueKind.Object) continue;
            var props = new Dictionary<string, string?>();
            if (f.TryGetProperty("properties", out var pr) && pr.ValueKind == JsonValueKind.Object)
                foreach (var p in pr.EnumerateObject()) props[p.Name] = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : p.Value.ToString();
            if (!keep(props)) continue;
            string type = geom.GetProperty("type").GetString() ?? "";
            var coords = geom.GetProperty("coordinates");
            if (type == "LineString") yield return Line(coords);
            else if (type == "MultiLineString") foreach (var l in coords.EnumerateArray()) yield return Line(l);
        }

        static (double, double)[] Line(JsonElement l) => l.EnumerateArray().Select(p => (p[1].GetDouble(), p[0].GetDouble())).ToArray();
    }
}
