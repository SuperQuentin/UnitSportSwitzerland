using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// The baked lines (#2064, <see cref="TransitLineFile"/>) as the traffic runs them: one <see cref="BusLine"/> per pattern, with its
/// line's <see cref="BusLine.Mode"/> (buses on the road graph, trams on the tram graph, #2070, trains on the rail graph, #76; boats
/// are the steamers' own).
/// </summary>
public static class BusLinesFromTransit
{
    /// <summary>The bus, tram and train lines in <paramref name="chunksDir"/>'s <c>transit_lines.json</c>; none without the file.</summary>
    public static List<BusLine> Load(string chunksDir)
    {
        try { return From(TransitLineFile.Load(chunksDir)); }
        catch (Exception x)
        {
            Godot.GD.PushWarning($"[buses] {TransitLineFile.FileName} not read: {x.Message}");
            return new();
        }
    }

    /// <summary>Every folder's lines (<see cref="Core.TerrainPaths.FindTransitDirs"/>), a line id read once (the first folder's wins).</summary>
    public static List<BusLine> Load(IReadOnlyList<string> dirs)
    {
        if (dirs.Count == 1) return Load(dirs[0]);
        var all = new List<BusLine>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dir in dirs)
        {
            var lines = Load(dir);
            var fresh = lines.Where(l => l.Id.Length == 0 || !ids.Contains(l.Id)).ToList();
            foreach (var l in fresh) all.Add(l);
            foreach (var l in fresh) ids.Add(l.Id);
        }
        return all;
    }

    public static List<BusLine> From(IEnumerable<TransitLine> lines)
    {
        var all = new List<BusLine>();
        foreach (var line in lines)
        {
            if (line.Mode is not (TransitMode.Bus or TransitMode.Tram or TransitMode.Train)) continue;
            for (int p = 0; p < line.Patterns.Count; p++)
            {
                var pattern = line.Patterns[p];
                if (pattern.Route.Count < 2 || pattern.Stops.Count < 2) continue;
                // the pattern's trips in departure order (#2064: the night service keeps every other one)
                var own = line.Trips.Where(t => t.Pattern == p && t.ArriveS.Length == pattern.Stops.Count && t.DepartS.Length == pattern.Stops.Count)
                    .OrderBy(t => t.StartS).ToList();
                var trips = own.Select(t => new BusTrip(t.ArriveS.Select(a => (double)(t.StartS + a)).ToArray(),
                    t.DepartS.Select(d => (double)(t.StartS + d)).ToArray())).ToList();
                if (trips.Count == 0) continue;
                try
                {
                    var timetable = new BusTimetable(pattern.Stops.Select(s => s.DistanceM).ToArray(), trips, line.PeriodS);
                    all.Add(new BusLine($"{line.Number} {pattern.Headsign}".Trim(), pattern.Route.Select(r => GlobalPos.FromEcef(r.Pos)).ToArray(),
                        timetable, pattern.Route.Select(r => r.DistanceM).ToArray())
                    {
                        Mode = line.Mode, Trolleybus = line.Trolleybus, Livery = Abroad(pattern.Route[0].Pos) ? 1 : 0, Id = line.Id, Number = line.Number, Colour = line.Colour, TextColour = line.TextColour,
                        Headsigns = own.Select(t => t.Headsign.Length > 0 ? t.Headsign : pattern.Headsign).ToArray(),
                        StopNames = pattern.Stops.Select(s => s.Name).ToArray(), StopSides = pattern.Stops.Select(s => s.Side).ToArray(),
                        StopStations = line.Mode == TransitMode.Train ? pattern.Stops.Select(s => s.Station).ToArray() : [],
                        StopTracks = line.Mode == TransitMode.Train ? pattern.Stops.Select(s => s.Platform).ToArray() : [],
                        StopPoints = line.Mode == TransitMode.Train ? pattern.Stops.Select(s => GlobalPos.FromEcef(s.Pos)).ToArray() : [],
                        BadSpans = pattern.Spans.Where(s => s.Match != TransitMatch.Matched).Select(s => (s.FromM, s.ToM, s.Match == TransitMatch.Bridged)).ToArray(),
                    });
                }
                catch (ArgumentException x) { Godot.GD.PushWarning($"[buses] line {line.Number} pattern {p} left out: {x.Message}"); }
            }
        }
        return all;
    }

    /// <summary>A place outside Switzerland's box (geocentric latitude, a fifth of a degree off the geodetic: plenty for a country), #2229.</summary>
    public static bool Abroad(EcefPos p)
    {
        double lon = Math.Atan2(p.Y, p.X) * 180 / Math.PI, lat = Math.Atan2(p.Z, Math.Sqrt(p.X * p.X + p.Y * p.Y)) * 180 / Math.PI;
        return lat is < 45.5 or > 48.1 || lon is < 5.7 or > 10.7;
    }
}
