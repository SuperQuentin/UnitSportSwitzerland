using System.Globalization;
using System.Net;
using System.Text.Json;
using UnitSport.Airports.Flights;

namespace UnitSport.FlightService;

/// <summary>A request that was refused or failed; <see cref="RetryAfter"/> is what the service asked for.</summary>
public sealed class FeedException(string message, TimeSpan? retryAfter = null) : Exception(message)
{
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

/// <summary>
/// adsb.lol's live API. Its documented limits (Dec 22 2026, https://www.adsb.lol/docs/open-data/api/): 500 requests a day per address
/// without a key, 1,000 with a free one, 429 with Retry-After beyond. The budget here keeps a fifth in hand.
/// </summary>
public sealed class LiveFeed(HttpClient http, string? key)
{
    public const int KeylessPerDay = 500, KeyedPerDay = 1000;
    public const double Margin = 0.8;

    /// <summary>
    /// Requests asked a day; time between two of them, whatever they are for. Never under 30 s: a keyed plan may allow more in a
    /// day, but nothing here needs it.
    /// </summary>
    public static TimeSpan Between(int perDay) => TimeSpan.FromSeconds(Math.Max(30, 86_400 / (Math.Clamp(perDay, 1, 100_000) * Margin)));

    /// <summary>One request: a circle, radius in nautical miles, and the airports it is for.</summary>
    public sealed record Ring(double Lat, double Lon, int Radius, IReadOnlyList<Watched> Airports);

    /// <summary>The fewest circles that hold every airport with 40 nautical miles about it; the service answers up to 250.</summary>
    public static List<Ring> Rings(IReadOnlyList<Watched> airports)
    {
        var rings = new List<Ring>();
        foreach (var a in airports)
        {
            int i = 0;
            for (; i < rings.Count; i++) if (Of([.. rings[i].Airports, a]) is { } more) { rings[i] = more; break; }
            if (i == rings.Count) rings.Add(Of([a])!);
        }
        return rings;
        static Ring? Of(List<Watched> l)
        {
            double lat = (l.Min(a => a.Lat) + l.Max(a => a.Lat)) / 2, lon = (l.Min(a => a.Lon) + l.Max(a => a.Lon)) / 2;
            int r = (int)Math.Ceiling(l.Max(a => a.Distance(lat, lon)) / 1852) + 40;
            return r <= 150 || l.Count == 1 ? new Ring(lat, lon, r, l) : null;
        }
    }

    /// <summary>Every aircraft in a circle now.</summary>
    public async Task<List<(string Hex, string Type, string Callsign, Fix Fix)>> Around(Ring a, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, string.Create(CultureInfo.InvariantCulture, $"https://api.adsb.lol/v2/point/{a.Lat:0.####}/{a.Lon:0.####}/{a.Radius}"));
        if (!string.IsNullOrEmpty(key)) req.Headers.TryAddWithoutValidation("x-api-key", key);
        using var r = await http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        if (r.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
        {
            var wait = r.Headers.RetryAfter?.Delta ?? (r.Headers.RetryAfter?.Date is { } d ? d - DateTimeOffset.UtcNow : TimeSpan.FromMinutes(10));
            throw new FeedException($"HTTP {(int)r.StatusCode}", wait < TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : wait > TimeSpan.FromDays(1) ? TimeSpan.FromDays(1) : wait);
        }
        if (!r.IsSuccessStatusCode) throw new FeedException($"HTTP {(int)r.StatusCode}");
        return Parse(await r.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));
    }

    /// <summary>The answer's aircraft with a position. Pure.</summary>
    public static List<(string Hex, string Type, string Callsign, Fix Fix)> Parse(byte[] json)
    {
        var l = new List<(string, string, string, Fix)>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            double now = doc.RootElement.GetProperty("now").GetDouble() / 1000;   // milliseconds
            foreach (var a in doc.RootElement.GetProperty("ac").EnumerateArray())
            {
                double? Num(string n) => a.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
                string Str(string n) => a.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
                if (Num("lat") is not { } lat || Num("lon") is not { } lon || !a.TryGetProperty("alt_baro", out var alt)) continue;
                double? feet = alt.ValueKind == JsonValueKind.Number ? alt.GetDouble() : null;
                if (feet is null && Str("alt_baro") != "ground") continue;
                l.Add((Str("hex"), Str("t"), Str("flight"), new Fix(now - (Num("seen_pos") ?? 0), lat, lon, feet, Num("gs") ?? 0, Num("track"))));
            }
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { throw new FeedException("the answer could not be read"); }
        return l;
    }
}
