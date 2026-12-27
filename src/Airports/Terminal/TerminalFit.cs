using Godot;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// The buildings a map calls terminals and nobody can fly from (#3007): too small for a hall with a check-in, a control and a lounge, as
/// the one for private flights at a large airport. They stay the ordinary buildings they are, and the aircraft before them stand
/// away from every terminal: their passengers come by bus, from a door that is there.
/// </summary>
public static class TerminalFit
{
    /// <summary>The terminals without room for a plan, by id. None where no terminal of the airport has any: a hut is its terminal then.</summary>
    public static HashSet<string> Small(AirportSite site)
    {
        var known = site.Terminals.Where(t => t.Outline.Outer.Count >= 3 && double.IsFinite(t.Base)).ToList();
        var small = known.Where(t => !Fits(site, t)).Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        if (small.Count == known.Count) small.Clear();
        return small;
    }

    /// <summary>
    /// The network as the game uses it: a stand at a building without room for a plan is a remote one, and what was worked out or
    /// mapped at that wall for it, gate and bridge, goes. To be called on every network that comes in; a second time changes nothing.
    /// </summary>
    public static AirportSite Settle(AirportSite site)
    {
        var small = Small(site);
        if (small.Count == 0) return site;
        var moved = site.Stands.Where(s => s.Terminal is { } t && small.Contains(t)).ToList();
        foreach (var s in moved) (s.Kind, s.Terminal) = (StandKind.Remote, null);
        var ids = moved.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        // (nothing is written where there is nothing to change: others may be reading it)
        if (site.Gates.Exists(g => small.Contains(g.Terminal))) site.Gates.RemoveAll(g => small.Contains(g.Terminal));
        if (site.JetBridges.Exists(b => ids.Contains(b.Stand))) site.JetBridges.RemoveAll(b => ids.Contains(b.Stand));
        return site;
    }

    private static bool Fits(AirportSite site, SiteTerminal t)
    {
        static Vector2 P(SitePoint p) => new((float)Math.Round(p.X, 3), (float)-Math.Round(p.Y, 3));
        var kerb = TerminalPlace.KerbOf(site, t);
        return TerminalPlanner.Fits(new TerminalInput
        {
            Key = t.Id, Role = kerb == null ? TerminalRole.Satellite : TerminalRole.Main, Outline = t.Outline.Outer.Select(P).ToList(),
            Holes = t.Outline.Holes.Where(h => h.Count >= 3).Select(h => (IReadOnlyList<Vector2>)h.Select(P).ToList()).ToList(),
            Kerb = kerb == null ? null : P(TerminalPlace.Along(kerb.Line)),
        });
    }
}
