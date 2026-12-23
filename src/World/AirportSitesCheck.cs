using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.World;

/// <summary>
/// <c>--airportsitescheck CODE</c> (#2580, <c>tools/airportsitesnetcheck.sh</c>): a client with no airport of its own is given its
/// server's networks. The debug view is switched on before they come, as a reader that loaded once: it must have them too, and
/// (<c>--airportsitesstands</c>, spawned near it) the airport's terminal must stand here as on the server. With <c>--airportsitesown</c> this copy has a file of its own that
/// differs: the server's wins. With <c>--airportsitesnew</c> other networks follow: another shape, the same again, no terminal.
/// </summary>
public partial class AirportSitesCheck : Node
{
    public static bool Requested => CmdArgs.Has("--airportsitescheck");

    private int _failures;

    private void Expect(bool ok, string what)
    {
        GD.Print($"[airportsitescheck] {(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) _failures++;
    }

    // on both clocks: a starved machine passes a minute with little game time
    private async Task<bool> Until(Func<bool> condition, double seconds)
    {
        ulong end = Time.GetTicksMsec() + (ulong)(seconds * 1000);
        double gameEnd = GameClock.Now + seconds;
        while (!condition())
        {
            if (Time.GetTicksMsec() > end && GameClock.Now > gameEnd) return false;
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }
        return true;
    }

    public override async void _Ready()
    {
        string code = CmdArgs.Value("--airportsitescheck") ?? "";
        // what this copy has by itself: its region folders
        var own = TerrainPaths.FindRegionDirs().SelectMany(AirportSites.Read).Select(s => s.Code).ToList();
        bool mine = CmdArgs.Has("--airportsitesown");
        Expect(own.Contains(code) == mine, $"{code} is {(mine ? "" : "not ")}on this copy's disk ({own.Count} networks are)");
        AirportDebug? view = null;
        Expect(await Until(() => (view = GetTree().Root.FindChild("AirportDebug", recursive: true, owned: false) as AirportDebug) != null, 60), "the debug view is there");
        if (view != null) view.On = true;
        Expect(await Until(() => AirportSites.Served.Any(s => s.Code == code), 120), $"the server's networks came: {string.Join(", ", AirportSites.Served.Select(s => s.Code))}");
        var all = await AirportSites.LoadAsync(null);
        var site = all.FirstOrDefault(s => s.Code == code);
        Expect(site is { Stands.Count: > 0, Taxi.Nodes.Count: > 0 }, $"a reader that asks now gets {code}: {site?.Stands.Count} stands, {site?.Taxi.Nodes.Count} taxi nodes, {site?.Terminals.Count} terminals");
        Expect(await Until(() => view!.Known.Any(s => s.Code == code), 30), $"a reader that was there before has it too ({view?.Known.Count} networks)");
        if (site != null && CmdArgs.Has("--airportsitesstands")) await Terminals(site);
        GD.Print(_failures == 0 ? "[airportsitescheck] RESULT: ok" : $"[airportsitescheck] RESULT: FAILED ({_failures})");
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }

    /// <summary>The site's terminal as it stands here, null when none does or it is another network's.</summary>
    private static TerminalBuilding? Stands(AirportSite site)
    {
        foreach (var p in AirportTerminals.Known)
            if (p.Site == site && AirportTerminals.Instance is { } here && here.Standing.TryGetValue(p.Key, out var b) && TerminalGround.Has(p)) return b;
        return null;
    }

    private async Task Terminals(AirportSite site)
    {
        TerminalBuilding? first = null;
        Expect(await Until(() => (first = Stands(site)) != null, 120), $"the terminal of the server's {site.Code} stands");
        if (first == null || !CmdArgs.Has("--airportsitesnew")) return;
        ulong plan = first.Shape.Plan.Fingerprint();

        var other = AirportSite.FromJson(site.ToJson());
        var ring = other.Terminals[0].Outline.Outer;
        double east = ring.Max(p => p.X);
        for (int i = 0; i < ring.Count; i++) if (ring[i].X == east) ring[i] = new SitePoint(east + 20, ring[i].Y);
        AirportSites.Use([other]);
        TerminalBuilding? second = null;
        Expect(await Until(() => (second = Stands(other)) != null, 120), "another network's takes its place");
        if (second == null) return;
        Expect(second.Shape.Plan.Fingerprint() != plan, "with a plan of its own");
        Expect(await Until(() => !IsInstanceValid(first), 10), "the old one is gone");
        Expect(AirportTerminals.Instance!.Standing.Count == 1 && TerminalGround.Places.Count == 1, "one terminal stands, on ground laid once");

        // the same again, and after it one far away: once that is known, the same has been looked at
        var far = AirportSite.FromJson(site.ToJson());
        (far.Code, far.Origin) = ("FAR", far.Origin with { Lat = far.Origin.Lat + 1 });
        AirportSites.Use([AirportSite.FromJson(other.ToJson()), far]);
        Expect(await Until(() => AirportTerminals.Known.Any(p => p.Site.Code == "FAR"), 30), "a far airport is known");
        Expect(Stands(other) == second, "the same network again changes nothing");

        var none = AirportSite.FromJson(site.ToJson());
        none.Terminals.Clear();
        AirportSites.Use([none]);
        Expect(await Until(() => AirportTerminals.Instance!.Standing.Count == 0 && TerminalGround.Places.Count == 0, 30), "a network without a terminal takes it away, and its ground");
    }
}
