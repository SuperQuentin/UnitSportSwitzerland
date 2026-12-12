using System.Globalization;
using System.Text.Json;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// A rules profile's territory (#2216): rings of latitude and longitude, inside by the even-odd rule (so a hole is a ring
/// inside another), read from a small JSON file the build keeps beside its data. Ontario's comes from OSM's
/// <c>admin_level=4</c> relation (<c>CubeProfileStage.BoundaryFromOsm</c>, <c>--rules-boundary-from-osm</c>); Switzerland's is the canton
/// rings of swissBOUNDARIES3D (<see cref="CantonRings"/>), read where they are.
/// <code>
/// { "profile": "ontario", "source": "...", "rings": [[lat, lon, lat, lon, ...], ...] }
/// </code>
/// </summary>
public sealed class RulesBoundary
{
    public RulesProfileId Profile { get; }
    public string Source { get; }

    /// <summary>Each ring's vertices as lat, lon pairs (degrees), closed or not.</summary>
    public IReadOnlyList<double[]> Rings => _rings;

    private readonly List<double[]> _rings;
    private readonly (double MinLat, double MinLon, double MaxLat, double MaxLon)[] _boxes;

    public RulesBoundary(RulesProfileId profile, string source, List<double[]> rings)
    {
        Profile = profile;
        Source = source;
        _rings = rings;
        _boxes = rings.Select(r =>
        {
            double a = double.MaxValue, b = double.MaxValue, c = double.MinValue, d = double.MinValue;
            for (int i = 0; i + 1 < r.Length; i += 2)
            {
                a = Math.Min(a, r[i]); c = Math.Max(c, r[i]);
                b = Math.Min(b, r[i + 1]); d = Math.Max(d, r[i + 1]);
            }
            return (a, b, c, d);
        }).ToArray();
    }

    /// <summary>The point is inside an odd number of rings. Rings are taken as drawn on a lat/lon plane (fine away from the antimeridian and the poles).</summary>
    public bool Contains(double lat, double lon)
    {
        bool inside = false;
        for (int k = 0; k < _rings.Count; k++)
        {
            var bx = _boxes[k];
            if (lat < bx.MinLat || lat > bx.MaxLat || lon < bx.MinLon || lon > bx.MaxLon) continue;
            if (InRing(_rings[k], lat, lon)) inside = !inside;
        }
        return inside;
    }

    /// <summary>Even-odd crossing test on one ring of lat, lon pairs.</summary>
    public static bool InRing(double[] ring, double lat, double lon)
    {
        bool c = false;
        int n = ring.Length / 2;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            double yi = ring[i * 2], xi = ring[i * 2 + 1], yj = ring[j * 2], xj = ring[j * 2 + 1];
            if ((yi > lat) != (yj > lat) && lon < (xj - xi) * (lat - yi) / (yj - yi) + xi) c = !c;
        }
        return c;
    }

    public void Save(string path)
    {
        using var fs = File.Create(path);
        using var w = new Utf8JsonWriter(fs);
        w.WriteStartObject();
        w.WriteString("profile", RulesProfile.Of(Profile).Name);
        w.WriteString("source", Source);
        w.WriteStartArray("rings");
        foreach (var r in _rings)
        {
            w.WriteStartArray();
            // 1e-7 degrees (1 cm): OSM's own precision
            foreach (double v in r) w.WriteRawValue(Math.Round(v, 7).ToString("0.#######", CultureInfo.InvariantCulture));
            w.WriteEndArray();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    public static RulesBoundary Load(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = doc.RootElement;
        string name = root.GetProperty("profile").GetString() ?? "";
        if (!RulesProfile.TryParse(name, out var id)) throw new InvalidDataException($"{path}: unknown profile '{name}'");
        var rings = new List<double[]>();
        foreach (var r in root.GetProperty("rings").EnumerateArray())
            rings.Add(r.EnumerateArray().Select(v => v.GetDouble()).ToArray());
        return new RulesBoundary(id, root.TryGetProperty("source", out var s) ? s.GetString() ?? "" : "", rings);
    }

}

/// <summary>
/// Which profile each leaf has (#2216): the build's decision, from the leaf's centre. Switzerland's canton rings first
/// (when given), then each boundary in the order given; a leaf in none keeps Switzerland, the profile every leaf had
/// before (and the one a missing profile means), and is counted as unclaimed.
/// </summary>
public sealed class LeafProfiles
{
    private readonly IReadOnlyList<RulesBoundary> _boundaries;
    private readonly Func<double, double, bool>? _inSwitzerland;

    public LeafProfiles(IReadOnlyList<RulesBoundary> boundaries, Func<double, double, bool>? inSwitzerland = null)
    {
        _boundaries = boundaries;
        _inSwitzerland = inSwitzerland;
    }

    /// <summary>How a leaf's profile was decided.</summary>
    public enum Why : byte { Switzerland, Boundary, Unclaimed }

    public (RulesProfileId Profile, Why Why) Decide(double lat, double lon)
    {
        if (_inSwitzerland?.Invoke(lat, lon) == true) return (RulesProfileId.Switzerland, Why.Switzerland);
        foreach (var b in _boundaries)
            if (b.Contains(lat, lon)) return (b.Profile, Why.Boundary);
        return (RulesProfileId.Switzerland, Why.Unclaimed);
    }

    public (RulesProfileId Profile, Why Why) Decide(CubeKey leaf)
    {
        var c = leaf.Centre;
        return Decide(c.LatDeg, c.LonDeg);
    }

    /// <summary>What a stamping pass did.</summary>
    public sealed record Stats(int Leaves, int Changed, int Bundles, IReadOnlyDictionary<RulesProfileId, int> PerProfile, int InSwitzerland, int Unclaimed);

    /// <summary>
    /// Every leaf of a region (<c>*.cubl</c> in <paramref name="dir"/>) given its profile in its head; a bundle is rewritten
    /// only when one of its leaves changes, every section kept bit for bit.
    /// </summary>
    public Stats Stamp(string dir, int jobs)
    {
        var per = new Dictionary<RulesProfileId, int>();
        int leaves = 0, changed = 0, bundles = 0, swiss = 0, unclaimed = 0;
        var gate = new object();
        Parallel.ForEach(Directory.EnumerateFiles(dir, "*.cubl").OrderBy(p => p, StringComparer.Ordinal).ToList(),
            new ParallelOptions { MaxDegreeOfParallelism = jobs }, path =>
        {
            var entries = CubeBundle.ReadAllEntries(path);
            var outList = new List<(CubeKey, byte[])>(entries.Count);
            int c = 0, s = 0, u = 0;
            var counts = new Dictionary<RulesProfileId, int>();
            foreach (var (key, bytes) in entries)
            {
                var (profile, why) = Decide(key);
                counts[profile] = counts.GetValueOrDefault(profile) + 1;
                if (why == Why.Switzerland) s++;
                if (why == Why.Unclaimed) u++;
                if (CubeLeafCodec.ReadProfile(bytes) != profile)
                {
                    outList.Add((key, CubeLeafCodec.WithProfile(bytes, profile)));
                    c++;
                }
                else outList.Add((key, bytes));
            }
            if (c > 0)
            {
                CubeKey bundle;
                using (var fs = File.OpenRead(path)) bundle = CubeBundle.ReadBundleKey(fs, CubeBundle.LeafMagic);
                CubeBundle.Write(path, bundle, outList, CubeBundle.LeafMagic);
            }
            lock (gate)
            {
                leaves += entries.Count;
                changed += c;
                swiss += s;
                unclaimed += u;
                if (c > 0) bundles++;
                foreach (var (p, n) in counts) per[p] = per.GetValueOrDefault(p) + n;
            }
        });
        return new Stats(leaves, changed, bundles, per, swiss, unclaimed);
    }
}
