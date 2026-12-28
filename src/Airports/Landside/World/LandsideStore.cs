using System.Collections.Concurrent;
using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Landside;

/// <summary>A terminal's street side as this copy of the game worked it out, with the heights of the streets and car parks it is on.</summary>
public sealed record LandsideReady(TerminalPlace Place, LandsidePlan Plan, LandsideHeights Heights, List<SitePoint> StopPoles)
{
    /// <summary>A whole walk from a place to the door, points of the terminal's frame (x east, z south).</summary>
    public List<Vector2> Way(AccessWalk walk) => Plan.Walks.Whole(walk).ConvertAll(Place.In);
}

/// <summary>
/// The street sides of the terminals that stand (#2633), each planned once for every frame of this copy of the game, on a worker
/// and only when somebody asks. The server's bots and every client ask the same function of the same data: nothing is sent.
/// </summary>
public static class LandsideStore
{
    private static readonly ConcurrentDictionary<TerminalPlace, Task<LandsideReady?>> Plans = new();
    private static IChunkSource? _source;

    private static int _version;
    /// <summary>Goes up as a street side is planned: what <see cref="Clear"/> says may have changed. Any thread.</summary>
    public static int Version => Volatile.Read(ref _version);

    /// <summary>
    /// The ground of the known terminals where nothing is parked: their fronts, and their marked ways once planned. The same on
    /// every peer, as the terminals and the ways are. Any thread.
    /// </summary>
    public static List<(TerminalPlace Place, ClearGround Ground)> Clear()
    {
        var list = new List<(TerminalPlace, ClearGround)>();
        foreach (var p in AirportTerminals.Known)
        {
            var ways = Plans.TryGetValue(p, out var job) && job.IsCompletedSuccessfully && job.Result is { } ready ? ready.Plan.Walks.Walks.SelectMany(w => w.OnGround()).ToList() : [];
            list.Add((p, new ClearGround(p.Terminal.Outline.Outer, ways)));
        }
        return list;
    }

    /// <summary>The world's leaves, as its node comes; null as it goes.</summary>
    public static void Use(IChunkSource? source)
    {
        _source = source;
        Plans.Clear();
        Interlocked.Increment(ref _version);
    }

    /// <summary>
    /// The rest of a marked way to a terminal's door for a body that stands on or beside one, from the way's nearest point on
    /// (straight for the end of a long stretch it would cut across the car park beside the marking), points of the frame's world: null when
    /// none is within <paramref name="within"/> metres, or no terminal stands for this frame yet.
    /// </summary>
    public static (TerminalPlace Place, string From, List<Vector3> Way)? WayFrom(AirportTerminals? terminals, Vector3 world, float within)
    {
        if (terminals?.At(world, 1000) is not var (place, building) || Of(place, building.Shape.Plan) is not { } ready) return null;
        var stand = terminals.Transform(place);
        var local = stand.AffineInverse() * world;
        var at = new Vector2(local.X, local.Z);
        (float Far, AccessWalk Walk, int Leg, Vector2 On)? best = null;
        foreach (var w in ready.Plan.Walks.Walks)
        {
            var line = w.Line.ConvertAll(place.In);
            for (int i = 1; i < line.Count; i++)
            {
                var on = Geometry2D.GetClosestPointToSegment(at, line[i - 1], line[i]);
                float far = on.DistanceTo(at);
                // somebody under a bridge is not on the way over it
                if (far <= within && w.Over[i] >= 0)
                {
                    var foot = w.Line[i - 1] + (w.Line[i] - w.Line[i - 1]) * (on.DistanceTo(line[i - 1]) / Math.Max(0.01f, line[i].DistanceTo(line[i - 1])));
                    if (Math.Abs(ready.Plan.Decks[w.Over[i]].HeightAt(foot) - local.Y) > 2) continue;
                }
                if (far <= within && (best == null || far < best.Value.Far - 0.01f)) best = (far, w, i, on);
            }
        }
        if (best is not { } b) return null;
        var p = ready.Plan.Walks.Places[b.Walk.Place];
        return (place, p.Label.Length > 0 ? p.Label : p.Kind.ToString(), ready.Way(b.Walk).Skip(b.Leg).Prepend(b.On).Select(q => stand * new Vector3(q.X, 0, q.Y)).ToList());
    }

    /// <summary>Whether the street side of the terminal round here is still being worked out: a moment later there may be a way to follow.</summary>
    public static bool Planning(AirportTerminals? terminals, Vector3 world) => terminals?.At(world, 1000) is var (place, building)
        && Of(place, building.Shape.Plan) == null && Plans.TryGetValue(place, out var job) && !job.IsCompleted;

    /// <summary>The street side of a terminal that stands, null while it is planned or when it has none.</summary>
    public static LandsideReady? Of(TerminalPlace place, TerminalPlan plan)
    {
        if (_source is not { } source || plan.Doors.All(d => d.Kind != DoorKind.Entrance)) return null;
        var job = Plans.GetOrAdd(place, p =>
        {
            var made = MakeAsync(p, plan, source);
            made.ContinueWith(_ => Interlocked.Increment(ref _version), TaskScheduler.Default);
            return made;
        });
        return job.IsCompletedSuccessfully ? job.Result : null;
    }

    /// <summary>
    /// The leaves are read on the shared pool and only the planning has a thread of the terminals' own: there are two of those, and
    /// a job that held one while it waited for a leaf kept the leaf's own continuation from ever running.
    /// </summary>
    private static async Task<LandsideReady?> MakeAsync(TerminalPlace place, TerminalPlan plan, IChunkSource source)
    {
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var read = await Task.Run(() => LandsideReader.ReadAsync(place, source)).ConfigureAwait(false);
            long came = clock.ElapsedMilliseconds;
            return await TerminalBuilding.Aside(() => Make(place, plan, read, came)).ConfigureAwait(false);
        }
        catch (Exception e) { GD.PushError($"[landside] {place.Key}: {e}"); return null; }
    }

    /// <summary>A step outside each street door of the lowest floor that has one, on the site's plane.</summary>
    public static List<SitePoint> DoorsOf(TerminalPlace place, TerminalPlan plan)
    {
        var stand = TerminalPlace.Stand(plan);
        return plan.Doors.Where(d => d.Kind == DoorKind.Entrance && d.Level == plan.Doors.Where(o => o.Kind == DoorKind.Entrance).Min(o => o.Level)).Select(d =>
        {
            var at = d.At + d.Out * 1.6f;
            var f = stand * new Vector3(at.X, 0, at.Y);
            var g = GlobalPos.FromEcef(place.Frame.ToEcef(f.X, 0, f.Z)).Geodetic;
            var p = place.Site.FromGeo(g.LatDeg, g.LonDeg);
            return new SitePoint(Math.Round(p.X, 2), Math.Round(p.Y, 2));
        }).ToList();
    }

    private static LandsideReady Make(TerminalPlace place, TerminalPlan plan, (LandsideData Data, LandsideHeights Heights, List<SitePoint> StopPoles) read, long came)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var doors = DoorsOf(place, plan);
        var (data, heights, poles) = read;
        var made = LandsidePlan.Of(place.Site, place.Terminal, doors, data);
        GD.Print($"[landside] {place.Key}: {made.Walks.Walks.Count} of {made.Walks.Places.Count} walks, {made.Walks.Posts.Count} posts, {made.Walks.Crossings.Count} crossings, "
            + $"{made.Bays.Count} bays ({string.Join(", ", made.Bays.Select(b => b.Use))}), ways {made.Fingerprint():x16}, {data.Roads.Count} roads, read in {came} ms, planned in {clock.ElapsedMilliseconds} ms");
        foreach (string note in made.Walks.Notes) GD.Print($"[landside] {place.Key}: {note}");
        if (made.Walks.Notes.Count > 0 && data.Solids.Count > 0 && UnitSport.Core.CmdArgs.Has("--landside"))
        {
            // which of them the walls, fences and kerbs close
            data.Solids.Clear();
            GD.Print($"[landside] {place.Key}: with nothing solid but the buildings {LandsidePlan.Of(place.Site, place.Terminal, doors, data).Walks.Walks.Count} walks");
        }
        return new LandsideReady(place, made, heights, poles);
    }
}
