using System.Globalization;
using System.Text;
using System.Text.Json;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

public readonly record struct NpcHectare(int E, int N, int Pop, int Age0, int Age20, int Age65, int LongStay, int NewStay,
    int Households, int Single, int Jobs, int Farming, int Industry, int Hospitality, int Education);

/// <summary>A municipality with its own published values, in the order of the hectare columns (pop, age0_19 ... jobs_education).</summary>
public sealed record NpcMunicipality(int Bfs, string Name, string Canton, long[] Values)
{
    public long Population => Values[0];
    public long Jobs => Values[8];
}

/// <summary>One published figure of figures.tsv before it is given to an area: <see cref="Level"/> is quarter, district, municipality, canton or country.</summary>
public sealed record NpcFigureRow(string Level, string Code, string Key, double Value, int Year, string Source);

/// <summary>A BFS quarter: polygons of rings in LV95 (x, y pairs), even-odd within a polygon.</summary>
public sealed class NpcQuarter
{
    public int Number, Bfs;
    public string Name = "";
    public readonly List<List<double[]>> Polygons = new();
    public double MinE = double.MaxValue, MinN = double.MaxValue, MaxE = double.MinValue, MaxN = double.MinValue;

    public void Measure()
    {
        foreach (var rings in Polygons)
            foreach (var ring in rings)
                for (int i = 0; i + 1 < ring.Length; i += 2)
                {
                    MinE = Math.Min(MinE, ring[i]); MaxE = Math.Max(MaxE, ring[i]);
                    MinN = Math.Min(MinN, ring[i + 1]); MaxN = Math.Max(MaxN, ring[i + 1]);
                }
    }

    public bool Contains(double e, double n)
    {
        if (e < MinE || e > MaxE || n < MinN || n > MaxN) return false;
        foreach (var rings in Polygons)
        {
            bool inside = false;
            foreach (var ring in rings)
                for (int i = 0, j = ring.Length / 2 - 1; i < ring.Length / 2; j = i++)
                {
                    double xi = ring[2 * i], yi = ring[2 * i + 1], xj = ring[2 * j], yj = ring[2 * j + 1];
                    if (yi > n != yj > n && e < (xj - xi) * (n - yi) / (yj - yi) + xi) inside = !inside;
                }
            if (inside) return true;
        }
        return false;
    }

    /// <summary>Squared distance in metres from a point to the nearest edge.</summary>
    public double EdgeDistanceSquared(double e, double n)
    {
        double best = double.MaxValue;
        foreach (var rings in Polygons)
            foreach (var ring in rings)
                for (int i = 0, j = ring.Length / 2 - 1; i < ring.Length / 2; j = i++)
                {
                    double ax = ring[2 * j], ay = ring[2 * j + 1], bx = ring[2 * i], by = ring[2 * i + 1];
                    double ux = bx - ax, uy = by - ay, len = ux * ux + uy * uy;
                    double t = len == 0 ? 0 : Math.Clamp(((e - ax) * ux + (n - ay) * uy) / len, 0, 1);
                    double px = ax + t * ux - e, py = ay + t * uy - n;
                    best = Math.Min(best, px * px + py * py);
                }
        return best;
    }
}

/// <summary>The folder <c>tools/npc_area_sources.py</c> writes (the contract of #2346), read as plain TSV.</summary>
public sealed class NpcAreaInputs
{
    public List<NpcSource> Sources = new();
    public List<NpcHectare> Hectares = new();
    public Dictionary<int, NpcMunicipality> Municipalities = new();
    public List<NpcFigureRow> Figures = new();
    public List<NpcQuarter> Quarters = new();
    public Dictionary<int, string> QuarterDistrict = new();

    public static NpcAreaInputs Read(string dir)
    {
        var r = new NpcAreaInputs();
        foreach (var c in Rows(Path.Combine(dir, "sources.tsv"), "id", 5))
            r.Sources.Add(new NpcSource(c[0], c[1], I(c[2]), c[3], c[4]));
        foreach (var c in Rows(Path.Combine(dir, "hectares.tsv"), "e", 15))
        {
            var v = new int[15];
            for (int i = 0; i < 15; i++) v[i] = I(c[i]);
            r.Hectares.Add(new NpcHectare(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10], v[11], v[12], v[13], v[14]));
        }
        foreach (var c in Rows(Path.Combine(dir, "municipalities.tsv"), "bfs", 16))
            r.Municipalities[I(c[0])] = new NpcMunicipality(I(c[0]), c[1], c[2], c.Skip(3).Take(13).Select(v => long.Parse(v, CultureInfo.InvariantCulture)).ToArray());
        foreach (var c in Rows(Path.Combine(dir, "figures.tsv"), "level", 6))
            r.Figures.Add(new NpcFigureRow(c[0], c[1], c[2], D(c[3]), I(c[4]), c[5]));
        foreach (var c in Rows(Path.Combine(dir, "quarter_district.tsv"), "gmdeqnr", 2))
            r.QuarterDistrict[I(c[0])] = c[1];
        r.Quarters = ReadQuarters(Path.Combine(dir, "quarters.geojson"));
        return r;
    }

    private static int I(string s) => int.Parse(s, CultureInfo.InvariantCulture);
    private static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    private static IEnumerable<string[]> Rows(string path, string header, int columns)
    {
        bool first = true;
        foreach (string line in File.ReadLines(path, Encoding.UTF8))
        {
            if (line.Length == 0) continue;
            var c = line.Split('\t');
            if (first && c[0] == header) { first = false; continue; }
            first = false;
            if (c.Length < columns) throw new InvalidDataException($"{Path.GetFileName(path)}: {c.Length} columns in \"{line}\"");
            yield return c;
        }
    }

    private static List<NpcQuarter> ReadQuarters(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        var quarters = new List<NpcQuarter>();
        foreach (var feature in doc.RootElement.GetProperty("features").EnumerateArray())
        {
            var p = feature.GetProperty("properties");
            var q = new NpcQuarter { Number = p.GetProperty("GMDEQNR").GetInt32(), Bfs = p.GetProperty("GMDE").GetInt32(), Name = p.GetProperty("NAME").GetString() ?? "" };
            var g = feature.GetProperty("geometry");
            var coords = g.GetProperty("coordinates");
            string type = g.GetProperty("type").GetString() ?? "";
            if (type == "Polygon") q.Polygons.Add(Rings(coords));
            else if (type == "MultiPolygon") foreach (var poly in coords.EnumerateArray()) q.Polygons.Add(Rings(poly));
            else throw new InvalidDataException($"quarters.geojson: geometry {type}");
            q.Measure();
            quarters.Add(q);
        }
        quarters.Sort((a, b) => a.Number.CompareTo(b.Number));
        return quarters;
    }

    private static List<double[]> Rings(JsonElement rings)
    {
        var list = new List<double[]>();
        foreach (var ring in rings.EnumerateArray())
        {
            var xy = new List<double>();
            foreach (var pt in ring.EnumerateArray()) { xy.Add(pt[0].GetDouble()); xy.Add(pt[1].GetDouble()); }
            list.Add(xy.ToArray());
        }
        return list;
    }
}
