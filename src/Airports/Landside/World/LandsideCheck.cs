using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Terrain.Leaves;
using UnitSport.World;

namespace UnitSport.Airports.Landside;

/// <summary>
/// <c>--landsideplans DIR[,DIR]</c> (#2999), headless, no world: over a region folder's own leaves, the road signs of every airport and
/// the marked ways of every terminal, planned as the game plans them. Every signed way must arrive by the signs alone, every car park and
/// stop must have its way on foot.
/// </summary>
public static class LandsideCheck
{
    public static bool Requested => CmdArgs.Value("--landsideplans") != null;

    public static int Run()
    {
        bool ok = true;
        foreach (string dir in CmdArgs.Value("--landsideplans")!.Split(','))
            foreach (var site in AirportSites.Read(dir)) ok &= CmdArgs.Value("--landsidefixture") is { } fixtures ? RoadFixture.Write(dir, site, fixtures, s => GD.Print(s)) : Check(dir, site, s => GD.Print(s));
        GD.Print($"[landsideplans] RESULT: {(ok ? "ok" : "FAILED")}");
        return ok ? 0 : 1;
    }

    /// <summary>What was planned, for whoever draws it.</summary>
    public static Action<TerminalPlace, LandsidePlan, LandsideData>? Planned { get; set; }

    public static bool Check(string dir, AirportSite site, Action<string> say)
    {
        var known = TerminalPlace.Of(site).Select(p => (Place: p, Plan: TerminalPlanner.Plan(p.Input, out _))).Where(p => p.Plan != null).ToList();
        bool ok = true;
        try
        {
            foreach (var (p, plan) in known) TerminalGround.Add(p, plan!);
            var leaves = EarthLeaves.Region(LeafStore.Open(dir));
            var stands = new Dictionary<CubeKey, LeafStand?>();
            LeafStand? Stand(CubeKey key)
            {
                lock (stands)
                {
                    if (!stands.TryGetValue(key, out var s))
                        stands[key] = s = leaves.Get(key) is { Heights: not null } c ? LeafCollision.Prepare(c, k => leaves.Get(k)?.Roads).Stand : null;
                    return s;
                }
            }
            var source = new StandInChunkSource(null!, Stand, leaves.Get);
            var walks = new List<AccessWalks>();
            foreach (var (p, plan) in known)
            {
                if (plan!.Doors.All(d => d.Kind != DoorKind.Entrance)) continue;
                // (away from the main thread: it goes on where it was called, and would wait for this very wait)
                var (data, _, _) = Task.Run(() => LandsideReader.ReadAsync(p, source)).GetAwaiter().GetResult();
                var made = LandsidePlan.Of(site, p.Terminal, LandsideStore.DoorsOf(p, plan), data);
                bool all = made.Walks.Notes.Count == 0;
                ok &= all;
                say($"[landsideplans] {(all ? "ok  " : "FAIL")} {p.Key} {p.Terminal.Name}: {made.Walks.Walks.Count} of {made.Walks.Places.Count} ways on foot, {made.Walks.Posts.Count} posts, {made.Bays.Count} bays, {made.Fingerprint():x16}");
                var reach = new StreetReach(site, data.Roads);
                foreach (var s in LandsidePlan.PlacesOf(site, p.Terminal).Where(s => s.Kind != AccessPlaceKind.CarPark && !reach.Leads(s.Kind, s.At)))
                    say($"[landsideplans]        airside, no way from the street: {s.Kind} \"{site.Landside.Stops.First(o => o.Id == s.Id).Name}\" {s.Id}");
                foreach (var w in made.Walks.Walks)
                    say($"[landsideplans]        {made.Walks.Places[w.Place].Kind} {made.Walks.Places[w.Place].Label}{made.Walks.Places[w.Place].Name} {made.Walks.Places[w.Place].Id}: {SiteGeometry.Length(made.Walks.Whole(w)):F0} m");
                if (data.CarBays.Count > 0 && made.Walks.OverBays(data.CarBays) is var (inBays, askew))
                {
                    // through a row from end to end, never along one (a metre or two where a way turns)
                    bool clear = askew <= 3 * made.Walks.Walks.Count;
                    ok &= clear;
                    say($"[landsideplans] {(clear ? "ok  " : "FAIL")}   {data.CarBays.Count} bays in its car parks, {inBays:F0} m of the ways lead through one, {askew:F0} m of them askew");
                }
                walks.Add(made.Walks);
                foreach (string n in made.Walks.Notes) say($"[landsideplans]      ! {n}");
                Planned?.Invoke(p, made, data);
            }
            // (terminals that lead to one station: their posts there are one)
            var posts = SharedPosts.Of(walks);
            say($"[landsideplans]        {posts.Count} posts in all, {walks.Sum(w => w.Posts.Count) - posts.Count} of the terminals' own became another's, up to {posts.Max(p => p.Fingers.Count)} fingers on one");
            var signs = AirportRoadSigns.Plan(site, leaves.RoadsOf, s => say($"[landsideplans] {s}"), leaves.HeightsOf);
            ok &= signs == null || Enumerable.Range(0, signs.Routes.Count).All(i => signs.DriveBySigns(i) == 0);
            for (int g = 1; g < (signs?.Goals.Count ?? 0); g++)
            {
                var ways = signs!.Partings.Where(p => p.Goal == g).ToList();
                int led = ways.Count(p => signs.DriveBySigns(p.Route, g) == 0);
                ok &= led > 0 && led == ways.Count;
                say($"[landsideplans] {(led > 0 && led == ways.Count ? "ok  " : "FAIL")} {site.Code} by road to {signs.Goals[g]} \"{signs.Goals[g].Words}\": {led} of {signs.Routes.Count} ways in lead there, {signs.Signs.Count(s => s.For.Contains(signs.Goals[g]))} signs");
            }
        }
        finally { TerminalGround.Clear(); }
        return ok;
    }
}
