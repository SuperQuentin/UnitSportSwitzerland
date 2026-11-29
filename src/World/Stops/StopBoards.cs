using UnitSport.Terrain.Format;

namespace UnitSport.World.Stops;

/// <summary>
/// The region's stops as their totems tell them (#2071): one <see cref="StopBoard"/> per platform of #2064's
/// <c>transit_lines.json</c> (its name, letter, operator, line badges, each line's departures there one way from the trips, a
/// display when busy), found by place (<see cref="At"/>): a totem RoadGen stood at a stop is within <see cref="Reach"/> of its
/// platform. Loaded once, on first use, from the chunk folder (none: every totem gets a plain board).
/// </summary>
public static class StopBoards
{
    /// <summary>
    /// A totem takes the board of the nearest platform within this (m): RoadGen stands it behind the kerb nearest the route point,
    /// slid up to 6 m, and a GTFS platform lies up to 32 m off the route (TPG 8, #2064): Palexpo's totem missed its board at 25 m.
    /// </summary>
    public const double Reach = 40;

    private static List<(EcefPos At, StopBoard Board)>? _boards;
    private static readonly object Gate = new();

    /// <summary>The board of the platform nearest <paramref name="at"/> within <see cref="Reach"/>, null when none is.</summary>
    public static StopBoard? At(EcefPos at)
    {
        var boards = Boards();
        StopBoard? best = null;
        double near = Reach * Reach;
        foreach (var (p, board) in boards)
        {
            double dx = p.X - at.X, dy = p.Y - at.Y, dz = p.Z - at.Z, d = dx * dx + dy * dy + dz * dz;
            if (d < near) (near, best) = (d, board);
        }
        return best;
    }

    /// <summary>A board for a totem no data reaches: its operator's plain column, no name, no lines.</summary>
    public static readonly StopBoard Plain = new("", "", "", [], [], Display: false);

    /// <summary>Drops what was loaded (a new world, another chunk folder).</summary>
    public static void Reset()
    {
        lock (Gate) _boards = null;
    }

    private static List<(EcefPos, StopBoard)> Boards()
    {
        lock (Gate)
        {
            if (_boards != null) return _boards;
            List<TransitLine> lines;
            try { lines = TransitLineFile.Load(Core.TerrainPaths.FindChunkDir()); }
            catch (Exception e) { Godot.GD.PushWarning($"[stops] transit_lines.json not read: {e.Message}"); lines = []; }
            _boards = Build(lines);
            if (_boards.Count > 0) Godot.GD.Print($"[stops] {_boards.Count} platforms' boards from {lines.Count} lines (#2071)");
            return _boards;
        }
    }

    /// <summary>Every platform's board from <paramref name="lines"/> (pure: the checks build theirs).</summary>
    public static List<(EcefPos At, StopBoard Board)> Build(IReadOnlyList<TransitLine> lines)
    {
        var byPlatform = new Dictionary<string, (EcefPos At, TransitStop Stop, TransitLine Line, List<StopLineTimes> Times)>();
        foreach (var line in lines)
            for (int pi = 0; pi < line.Patterns.Count; pi++)
            {
                var pattern = line.Patterns[pi];
                // the terminus has no departures: a pattern's last stop prints none
                for (int si = 0; si + 1 < pattern.Stops.Count; si++)
                {
                    var stop = pattern.Stops[si];
                    string key = stop.PlatformId.Length > 0 ? stop.PlatformId : $"{stop.Id}/{stop.Side}";
                    if (!byPlatform.TryGetValue(key, out var entry))
                        byPlatform[key] = entry = (stop.Pos, stop, line, new List<StopLineTimes>());
                    var badge = Badge(line);
                    // one row per destination: the trips' own headsigns (a short working goes elsewhere)
                    foreach (var group in line.Trips.Where(t => t.Pattern == pi && si < t.DepartS.Length)
                                 .GroupBy(t => t.Headsign.Length > 0 ? t.Headsign : pattern.Headsign))
                        entry.Times.Add(new StopLineTimes(badge, group.Key, group.Select(t => (double)(t.StartS + t.DepartS[si])).Order().ToArray()));
                }
            }
        var boards = new List<(EcefPos, StopBoard)>(byPlatform.Count);
        foreach (var (at, stop, line, times) in byPlatform.Values)
        {
            var badges = stop.Lines.Count > 0
                ? stop.Lines.Select(l => new LineBadge(l.Number, l.Colour, l.TextColour)).ToArray()
                : times.Select(t => t.Line).DistinctBy(b => b.Number).ToArray();
            // a line's two patterns through one platform to one destination: one row
            var rows = times.GroupBy(t => (t.Line.Number, t.Destination))
                .Select(g => new StopLineTimes(g.First().Line, g.Key.Destination, g.SelectMany(t => t.DepartS).Distinct().Order().ToArray()))
                .ToArray();
            boards.Add((at, new StopBoard(stop.Name, stop.Platform, line.Operator, badges, rows,
                Display: stop.DeparturesPerHour >= StopBoard.DisplayFrom, Period: line.PeriodS > 0 ? line.PeriodS : 3600)));
        }
        return boards;
    }

    private static LineBadge Badge(TransitLine line) => new(line.Number, line.Colour, line.TextColour);
}
