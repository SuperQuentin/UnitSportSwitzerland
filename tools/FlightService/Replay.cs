using System.Reflection;
using UnitSport.Airports.Flights;

namespace UnitSport.FlightService;

/// <summary>
/// The live board's own test on real days: an archive day shown to it one look every few minutes, as the live service sees it,
/// against the movements in the full tracks.
/// </summary>
public static class Replay
{
    public static void Run(IReadOnlyList<Watched> airports, StandingData data, int step, List<NearDay> days, Action<string> log)
    {
        var weeks = FlightLibrary.Recorded(Assembly.GetExecutingAssembly()).ToDictionary(p => p.Airport.Icao);
        Parallel.ForEach(airports, a =>
        {
            var here = days.Where(d => d.Icao == a.Icao).ToList();
            if (here.Count == 0 || !weeks.TryGetValue(a.Icao, out var week)) return;
            var truth = here.GroupBy(d => d.Hex).SelectMany(g => Movements.Find(a, g.ToList())).Where(m => data.AirlineOf(m.Callsign) is not null && AircraftKind.Known(m.Type)).ToList();
            var planes = here.GroupBy(d => d.Hex).Select(g => (g.Key, g.First().Type, Fixes: g.SelectMany(d => d.Fixes.Concat(d.Path)).DistinctBy(f => f.At).OrderBy(f => f.At).ToList(),
                Calls: g.SelectMany(d => d.Calls).OrderBy(c => c.At).ToList())).ToList();
            double from = Math.Floor(planes.Min(p => p.Fixes[0].At) / 86_400) * 86_400, to = planes.Max(p => p.Fixes[^1].At) + 1800;
            var board = new LiveBoard(a, week, data);
            FlightPack? pack = null;
            var next = new int[planes.Count];
            for (double t = from; t < to; t += step)
            {
                var seen = new List<(string, string, string, Fix)>();
                for (int k = 0; k < planes.Count; k++)
                {
                    var p = planes[k];
                    while (next[k] < p.Fixes.Count && p.Fixes[next[k]].At <= t) next[k]++;
                    int i = next[k] - 1;
                    if (i < 0 || t - p.Fixes[i].At > 60) continue;   // the service drops an aircraft it has not heard for a minute
                    seen.Add((p.Key, p.Type, p.Calls.LastOrDefault(c => c.At <= t).Callsign ?? "", p.Fixes[i]));
                }
                board.Add(seen, t);
                if ((int)((t - from) / step) % 60 == 0) pack = board.Pack(DateTime.UnixEpoch.AddSeconds(t));
            }
            double keep = to - 2 * 86_400;
            var late = truth.Where(m => m.Runway > keep).ToList();
            var got = board.Moves(to).Where(m => m.Runway > keep && data.AirlineOf(m.Callsign) is not null).ToList();
            var off = new List<double>();
            int hit = 0;
            var left = new List<Movement>(got);
            foreach (var m in late)
            {
                var g = left.Where(x => x.Hex == m.Hex && x.Direction == m.Direction && Math.Abs(x.Runway - m.Runway) < 1800).MinBy(x => Math.Abs(x.Runway - m.Runway));
                if (g is null) continue;
                hit++;
                left.Remove(g);
                off.Add(Math.Abs(g.Runway - m.Runway) / 60);
            }
            off.Sort();
            pack = board.Pack(DateTime.UnixEpoch.AddSeconds(to));
            var flown = pack.Rows.SelectMany(r => r.Days).Where(d => d is not null).ToList();
            var said = new List<string> { ($"{a.Icao}: {hit} of {late.Count} movements found, {left.Count} that were none; runway time off by {At(off, 0.5):0.0} min in the middle, {At(off, 0.9):0.0} at the 90th percent; "
                + $"last pack: {flown.Count} flights, {flown.Count(d => d!.Value.Cancelled)} cancelled, {flown.Count(d => d!.Value.Delay is null)} expected, {pack.Links.Count} turns; timetable learnt: {board.Week.Rows.Count} rows of {week.Rows.Count}") };
            foreach (var x in left.Take(6)) said.Add($"   extra {x.Direction} {x.Callsign} {x.Type} {DateTime.UnixEpoch.AddSeconds(x.Runway):dd HH:mm}");
            foreach (var x in late.Where(m => !got.Any(x => x.Hex == m.Hex && x.Direction == m.Direction && Math.Abs(x.Runway - m.Runway) < 1800)).Take(6)) said.Add($"   missed {x.Direction} {x.Callsign} {x.Type} {DateTime.UnixEpoch.AddSeconds(x.Runway):dd HH:mm}");
            lock (weeks) said.ForEach(log);
        });
    }

    private static double At(List<double> sorted, double q) => sorted.Count == 0 ? 0 : sorted[(int)((sorted.Count - 1) * q)];
}
