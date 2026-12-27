using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Landside;

public enum RouteGoalKind { Airport, Terminal, CarPark }

/// <summary>
/// Where road signs lead (#2999): the airport's longest kerb, another terminal's own kerb, a passenger car park. The kerb of the first is what
/// "airport" means on a sign; the others are signed from where their way leaves that one's.
/// </summary>
/// <param name="Label">A car park's number ("P3"), as the posts on foot have it.</param>
/// <param name="Name">What it is called, empty when nobody knows.</param>
public sealed record RouteGoal(RouteGoalKind Kind, string Label, string Name)
{
    public SiteKerb? Kerb { get; init; }
    public IReadOnlyList<SitePoint>? Area { get; init; }

    /// <summary>A longer name is not read in passing.</summary>
    private const int Longest = 24;

    /// <summary>What a sign says beside its symbol: a car park's number, which the symbol's P goes before, and its name where that says more.</summary>
    public string Words => Kind != RouteGoalKind.CarPark ? Name
        : (Label[1..] + (Name.Length is > 0 and <= Longest && LandsidePlan.Label("", Name) == null ? " " + Name : "")).Trim();

    public override string ToString() => $"{Kind} {(Label.Length > 0 ? Label : Name)}";

    /// <summary>An airport's destinations but the airport itself: every other terminal with a kerb and a check-in of its own (a pier's are the terminal's it belongs to), every passenger car park.</summary>
    /// <param name="main">The kerb the airport's signs lead to.</param>
    public static List<RouteGoal> Of(AirportSite site, SiteKerb main)
    {
        var goals = new List<RouteGoal>();
        foreach (var t in Terminal.TerminalPlace.Arrivals(site).Where(t => t.Id != main.Terminal && !string.IsNullOrEmpty(t.Name)))
            if (site.Landside.Kerbs.Where(k => k.Terminal == t.Id && k.Line.Count > 1).OrderBy(k => Math.Abs(k.Layer)).ThenByDescending(k => SiteGeometry.Length(k.Line)).FirstOrDefault() is { } kerb)
                goals.Add(new RouteGoal(RouteGoalKind.Terminal, "", t.Name!) { Kerb = kerb });
        foreach (var p in LandsidePlan.CarParksOf(site)) goals.Add(new RouteGoal(RouteGoalKind.CarPark, p.Label, p.Park.Name) { Area = p.Park.Area.Outer });
        return goals;
    }
}
