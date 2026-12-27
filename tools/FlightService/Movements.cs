using UnitSport.Airports.Flights;

namespace UnitSport.FlightService;

/// <summary>A landing or a take-off seen at a watched airport.</summary>
/// <param name="Runway">Touchdown or lift-off, Unix seconds.</param>
/// <param name="Blocks">When it stopped at its stand or left it; null when its taxi was not seen.</param>
/// <param name="FromGround">The aircraft was seen on the ground here; false: the time is worked out from its last height.</param>
/// <param name="Seen">The furthest it was followed on that flight.</param>
/// <param name="Far">Where the flight began or ended, as far as the day's path shows it: a point on the ground elsewhere.</param>
public sealed record Movement(string Airport, FlightDirection Direction, string Callsign, string Hex, string Type, double Runway, double? Blocks, bool FromGround, (double Lat, double Lon)? Far, (double Lat, double Lon)? Seen);

/// <summary>Finds landings and take-offs in position reports. Pure.</summary>
public static class Movements
{
    /// <summary>A silence this long parts two visits, seconds.</summary>
    private const double Silence = 900;
    /// <summary>
    /// An aircraft that goes out of sight on its way down, this low and this near, has landed; one that comes into sight climbing
    /// this low and this near took off. A field with no receiver by it (London, Ontario) sees no aircraft under 1,500 to 2,500 ft.
    /// </summary>
    private const double LostFeet = 3000, LostMetres = 20_000, FoundFeet = 3500, FoundMetres = 9000;
    /// <summary>Ground speed on an approach's last kilometres, m/s, and a climb's first minutes, ft a minute.</summary>
    private const double Approach = 70, Climb = 1800;

    /// <summary>One aircraft at one airport: all its days' reports, merged and in time order.</summary>
    public static List<Movement> Find(Watched at, IReadOnlyList<NearDay> days)
    {
        var fixes = days.SelectMany(d => d.Fixes).OrderBy(f => f.At).ToList();
        var calls = days.SelectMany(d => d.Calls).OrderBy(c => c.At).ToList();
        var path = days.SelectMany(d => d.Path).OrderBy(f => f.At).ToList();
        string hex = days[0].Hex, type = days.Select(d => d.Type).FirstOrDefault(t => t.Length > 0) ?? "";
        var found = new List<Movement>();

        void Add(FlightDirection way, double runway, double? blocks, bool seen) =>
            found.Add(new Movement(at.Icao, way, CallAt(calls, runway, way), hex, type, runway, blocks, seen, FarEnd(at, path, runway, way, out var furthest), furthest));

        for (int s = 0; s < fixes.Count;)
        {
            int e = s + 1;
            while (e < fixes.Count && fixes[e].At - fixes[e - 1].At < Silence) e++;
            Visit(at, fixes.GetRange(s, e - s), Add);
            s = e;
        }
        // down and up again at once is a circuit or a go-around, not two flights
        var l = found.OrderBy(m => m.Runway).ToList();
        for (int i = l.Count - 2; i >= 0; i--)
            if (l[i].Direction == FlightDirection.Arrival && l[i + 1].Direction == FlightDirection.Departure && l[i + 1].Runway - l[i].Runway < 480) l.RemoveRange(i, 2);
        return l;
    }

    private static void Visit(Watched at, List<Fix> v, Action<FlightDirection, double, double?, bool> add)
    {
        // a transponder left on "ground" for one report in the air, or the reverse, is noise
        var up = v.Select(f => f.Feet is not null || f.Knots > 180).ToArray();
        for (int i = 1; i + 1 < up.Length; i++) if (up[i - 1] == up[i + 1]) up[i] = up[i - 1];

        double Height(Fix f) => (f.Feet ?? at.ElevationFeet) - at.ElevationFeet;
        double Away(Fix f) => at.Distance(f.Lat, f.Lon);

        for (int i = 1; i < v.Count; i++)
        {
            if (up[i - 1] && !up[i] && at.Distance(v[i].Lat, v[i].Lon) < 6000)
            {
                int last = i;
                for (int k = i; k < v.Count && !up[k]; k++)
                {
                    if (k > i && v[k].At - v[k - 1].At > 420) break;   // stood still that long: it was there
                    if (v[k].Knots >= 2) last = k;
                }
                add(FlightDirection.Arrival, v[i].At, v[last].At - v[i].At > 75 ? v[last].At : null, true);
            }
            else if (!up[i - 1] && up[i] && at.Distance(v[i].Lat, v[i].Lon) < 8000)
            {
                int first = i - 1;
                for (int k = i - 1; k >= 0 && !up[k]; k--)
                {
                    if (k < i - 1 && v[k + 1].At - v[k].At > 420) break;
                    if (v[k].Knots >= 0.5) first = k;
                }
                add(FlightDirection.Departure, v[i].At, v[i].At - v[first].At > 75 ? v[first].At : null, true);
            }
        }
        // no report from the ground: seen low going down and then no more, or first seen low going up
        Fix start = v[0], end = v[^1];
        if (up[^1] && Height(end) < LostFeet && Away(end) < LostMetres)
        {
            var before = v.Where(f => end.At - f.At <= 240).ToList();
            if (before.Max(Height) > Height(end) + 300 && before[0].At < end.At - 20 && Away(before[0]) > Away(end) + 1000)
                add(FlightDirection.Arrival, end.At + Away(end) / Approach, null, false);
        }
        if (up[0] && Height(start) < FoundFeet && Away(start) < FoundMetres)
        {
            var after = v.Where(f => f.At - start.At <= 240).ToList();
            if (after.Max(Height) > Height(start) + 1000 && after.Min(Height) > Height(start) - 100)
                add(FlightDirection.Departure, start.At - Math.Max(0, Height(start)) / Climb * 60, null, false);
        }
    }

    private static string CallAt(List<(double At, string Callsign)> calls, double at, FlightDirection way)
    {
        // a crew may set the next flight's callsign as soon as it is parked, and the right one only while taxiing out
        double limit = way == FlightDirection.Departure ? at + 240 : at + 30;
        string best = "";
        foreach (var c in calls) { if (c.At > limit) break; best = c.Callsign; }
        return best;
    }

    private static (double, double)? FarEnd(Watched at, List<Fix> path, double runway, FlightDirection way, out (double Lat, double Lon)? furthest)
    {
        furthest = null;
        IEnumerable<Fix> walk = way == FlightDirection.Arrival ? path.Where(f => f.At < runway).Reverse() : path.Where(f => f.At > runway);
        double last = runway;
        bool left = false;
        Fix? end = null;
        foreach (var f in walk)
        {
            if (Math.Abs(f.At - last) > 2.5 * 3600) break;
            last = f.At;
            if (at.Distance(f.Lat, f.Lon) > 40_000) left = true;
            if (f.Feet is null) { if (left) return (f.Lat, f.Lon); if (at.Distance(f.Lat, f.Lon) < 8000 && Math.Abs(f.At - runway) > 1800) return null; }
            end = f;
            if (left && (furthest is not { } was || at.Distance(f.Lat, f.Lon) > at.Distance(was.Lat, was.Lon))) furthest = (f.Lat, f.Lon);
        }
        // lost low, near the end of its flight: near enough to name the airport
        return left && end is { Feet: < 9000 } g ? (g.Lat, g.Lon) : null;
    }
}
