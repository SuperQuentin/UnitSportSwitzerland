using System.Formats.Tar;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace UnitSport.FlightService;

/// <summary>An airport to watch: its code and its reference point.</summary>
public sealed record Watched(string Icao, double Lat, double Lon, double ElevationFeet, string Zone = "Europe/Zurich")
{
    /// <summary>Metres from the reference point (a flat-Earth distance: these are a few tens of km).</summary>
    public double Distance(double lat, double lon)
    {
        double dy = (lat - Lat) * 111_320, dx = (lon - Lon) * 111_320 * Math.Cos(Lat * Math.PI / 180);
        return Math.Sqrt(dx * dx + dy * dy);
    }
}

/// <summary>A position report near an airport; <see cref="Feet"/> is above sea level, null on the ground.</summary>
public readonly record struct Fix(double At, double Lat, double Lon, double? Feet, double Knots, double? Track);

/// <summary>One aircraft's day near one airport, as the extraction keeps it. <see cref="Path"/> is its whole day, a point every ten minutes.</summary>
public sealed record NearDay(string Icao, string Hex, string Type, List<Fix> Fixes, List<(double At, string Callsign)> Calls, List<Fix> Path);

/// <summary>
/// Reads a day of adsb.lol's open archive (a tar of gzipped readsb traces, one per aircraft) from a stream and keeps only what
/// came low and near the watched airports, so a day of 3 GB is never written to disk.
/// </summary>
public static class ArchiveExtract
{
    public const double NearMetres = 25_000, LowFeet = 8_000;
    private const double PathEvery = 600;

    public static async Task<(int Files, int Kept)> Run(Stream tar, string outFile, IReadOnlyList<Watched> airports, int workers, CancellationToken ct)
    {
        var queue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(workers * 8) { SingleWriter = true });
        int files = 0, kept = 0;
        await using var file = File.Create(outFile);
        await using var gz = new GZipStream(file, CompressionLevel.Optimal);
        var gate = new object();
        var pool = Enumerable.Range(0, workers).Select(_ => Task.Run(async () =>
        {
            await foreach (var raw in queue.Reader.ReadAllAsync(ct))
                foreach (var day in Read(raw, airports))
                {
                    byte[] line = Encoding.UTF8.GetBytes(Write(day) + "\n");
                    lock (gate) { gz.Write(line); kept++; }
                }
        }, ct)).ToArray();
        await using (var reader = new TarReader(tar))
            while (await reader.GetNextEntryAsync(false, ct) is { } entry)
            {
                if (entry.DataStream is not { } data || !entry.Name.Contains("trace_full_", StringComparison.Ordinal) || entry.Length > 64 << 20) continue;
                var raw = new byte[entry.Length];
                await data.ReadExactlyAsync(raw, ct);
                files++;
                await queue.Writer.WriteAsync(raw, ct);
            }
        queue.Writer.Complete();
        await Task.WhenAll(pool);
        return (files, kept);
    }

    /// <summary>One trace file: a <see cref="NearDay"/> for each airport it came near. A file that cannot be read gives none.</summary>
    public static List<NearDay> Read(byte[] raw, IReadOnlyList<Watched> airports)
    {
        var found = new List<NearDay>();
        try
        {
            using var unzipped = new MemoryStream();
            if (raw is [0x1f, 0x8b, ..]) { using var g = new GZipStream(new MemoryStream(raw), CompressionMode.Decompress); g.CopyTo(unzipped); }
            else unzipped.Write(raw);
            using var doc = JsonDocument.Parse(unzipped.GetBuffer().AsMemory(0, (int)unzipped.Length));
            var root = doc.RootElement;
            if (!root.TryGetProperty("trace", out var trace)) return found;
            double t0 = root.GetProperty("timestamp").GetDouble();
            var near = new List<Fix>?[airports.Count];
            foreach (var p in trace.EnumerateArray())
            {
                double lat = p[1].GetDouble(), lon = p[2].GetDouble();
                for (int i = 0; i < airports.Count; i++)
                {
                    var a = airports[i];
                    if (Math.Abs(lat - a.Lat) > 0.3 || Math.Abs(lon - a.Lon) > 0.4 || a.Distance(lat, lon) > NearMetres) continue;
                    if (Feet(p[3], out double? feet) && !(feet > a.ElevationFeet + LowFeet)) (near[i] ??= []).Add(ToFix(p, t0, feet));
                }
            }
            if (near.All(n => n is null)) return found;
            var calls = new List<(double, string)>();
            var path = new List<Fix>();
            double lastPath = double.NegativeInfinity;
            foreach (var p in trace.EnumerateArray())
            {
                double at = t0 + p[0].GetDouble();
                if (p[8].ValueKind == JsonValueKind.Object && p[8].TryGetProperty("flight", out var f) && f.GetString()?.Trim() is { Length: > 0 } call
                    && (calls.Count == 0 || calls[^1].Item2 != call)) calls.Add((at, call));
                if (at - lastPath >= PathEvery && Feet(p[3], out double? feet)) { path.Add(ToFix(p, t0, feet)); lastPath = at; }
            }
            string hex = root.GetProperty("icao").GetString() ?? "", type = root.TryGetProperty("t", out var ty) ? ty.GetString() ?? "" : "";
            for (int i = 0; i < airports.Count; i++)
                if (near[i] is { } fixes) found.Add(new NearDay(airports[i].Icao, hex, type, fixes, calls, path));
        }
        catch (Exception e) when (e is JsonException or InvalidDataException or InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException or FormatException) { found.Clear(); }
        return found;
    }

    /// <summary>False when the altitude is unknown; null feet on the ground.</summary>
    private static bool Feet(JsonElement e, out double? feet)
    {
        feet = null;
        if (e.ValueKind == JsonValueKind.Number) { feet = e.GetDouble(); return true; }
        return e.ValueKind == JsonValueKind.String;
    }

    private static Fix ToFix(JsonElement p, double t0, double? feet) =>
        new(t0 + p[0].GetDouble(), p[1].GetDouble(), p[2].GetDouble(), feet, p[4].ValueKind == JsonValueKind.Number ? p[4].GetDouble() : 0,
            p[5].ValueKind == JsonValueKind.Number ? p[5].GetDouble() : null);

    private static string N(double v, string f) => v.ToString(f, CultureInfo.InvariantCulture);

    private static string Fixes(IEnumerable<Fix> l) =>
        string.Join(' ', l.Select(f => $"{N(f.At, "0")},{N(f.Lat, "0.#####")},{N(f.Lon, "0.#####")},{(f.Feet is { } h ? N(h, "0") : "g")},{N(f.Knots, "0")},{(f.Track is { } k ? N(k, "0") : "")}"));

    /// <summary>Tab-separated: airport, hex, type, callsigns, fixes, path.</summary>
    public static string Write(NearDay d) =>
        string.Join('\t', d.Icao, d.Hex, d.Type, string.Join(' ', d.Calls.Select(c => $"{N(c.At, "0")},{c.Callsign.Replace(' ', '_')}")), Fixes(d.Fixes), Fixes(d.Path));

    public static NearDay Parse(string line)
    {
        var c = line.Split('\t');
        static List<Fix> Fx(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x =>
        {
            var v = x.Split(',');
            return new Fix(D(v[0]), D(v[1]), D(v[2]), v[3] == "g" ? null : D(v[3]), D(v[4]), v[5].Length == 0 ? null : D(v[5]));
        }).ToList();
        var calls = c[3].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => (D(x[..x.IndexOf(',')]), x[(x.IndexOf(',') + 1)..])).ToList();
        return new NearDay(c[0], c[1], c[2], Fx(c[4]), calls, Fx(c[5]));
    }

    private static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    public static IEnumerable<NearDay> ReadFile(string path)
    {
        using var r = new StreamReader(new GZipStream(File.OpenRead(path), CompressionMode.Decompress), Encoding.UTF8);
        while (r.ReadLine() is { } line) if (line.Length > 0) yield return Parse(line);
    }
}
