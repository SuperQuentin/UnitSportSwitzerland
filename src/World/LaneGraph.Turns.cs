using Godot;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Terrain.Format;
using UnitSport.World.Rules;

namespace UnitSport.World;

/// <summary>How an arm into an unlit junction is controlled at runtime (#2228): free, a stop sign, or the all-way stop's.</summary>
public enum ArmRule : byte
{
    /// <summary>No sign: through traffic, or an arm of a first-to-arrive junction.</summary>
    Free,
    /// <summary>A stop sign: a full stop at the line, then the junction's rule (HTA s. 136(1)).</summary>
    Stop,
}

/// <summary>Which rule decides who goes at an unlit junction drivers take turns at (#2228).</summary>
public enum TurnRule : byte
{
    /// <summary>Two-way stop: the stop arms stop, take turns among themselves and give way to the through road (its yield bits).</summary>
    TwoWayStop,
    /// <summary>All-way stop: every arm stops; first to stop goes first, the right on a tie (HTA s. 135(3), 136).</summary>
    AllWayStop,
    /// <summary>Uncontrolled under a "first to arrive" profile: no stop; first to arrive goes first, the right on a tie (HTA s. 135(2)-(3)).</summary>
    FirstToArrive,
}

/// <summary>
/// An unlit junction whose drivers take turns (#2228, Ontario P5b): its rule, its paths' turn order (<see cref="JunctionTurns"/>,
/// shared by every car that comes, on the client's traffic and the server's alike) and where it lies. Built with the lane graph from
/// the tile's junction control (<c>JCTL</c>, P5a) or, where a tile has none, from its rules profile's minor four-way.
/// </summary>
public sealed class JunctionTurnSite
{
    public required TurnRule Rule { get; init; }
    public required JunctionTurns Turns { get; init; }
    public required Vector3 Centre { get; init; }
    /// <summary>Its car paths, by their <see cref="JunctionPathInfo.TurnIndex"/>.</summary>
    public required LaneEdge[] Paths { get; init; }
}

public sealed partial class LaneGraph
{
    /// <summary>Unlit junctions whose drivers take turns (#2228), for the checks and the debug view.</summary>
    public List<JunctionTurnSite> TurnSites { get; } = new();

    /// <summary>A path's first metres give its heading into the junction (m).</summary>
    private const float HeadingSpan = 4f;

    /// <summary>
    /// The turn-taking junctions among a tile's unlit car paths (#2228): grouped by their core, each given the rule its tile states or,
    /// with none stated, the profile's (<see cref="RulesProfile.MinorFourWay"/> "first to arrive" where no arm carries a yield bit:
    /// an uncontrolled junction; a priority junction's yield bits keep the give-way rule). Every path of one gets its site, its index
    /// there, its arm's rule and stop line.
    /// </summary>
    private void TurnSitesOf(RoadTile tile, List<(RoadJunctionPath Path, LaneEdge Edge)> unlit)
    {
        if (unlit.Count == 0) return;
        var rules = RulesOf(tile);
        foreach (var group in unlit.GroupBy(u => u.Path.Junction, ReferenceEqualityComparer.Instance))
        {
            var members = group.Where(m => m.Edge.Path is not null).ToList();
            if (members.Count < 2) continue;
            var arms = members.Select(m => m.Edge.KeyStart).Distinct().Count();
            if (arms < 3) continue;   // a bend or a merge, not a junction drivers take turns at
            if (Control(tile, (RoadJunction)group.Key!, members, rules) is not { } rule) continue;
            var paths = members.Select(m => m.Edge).ToArray();
            var ways = members.Select(m => new ConflictWay(m.Path.Points, -1, ConflictMover.Car, m.Path.Move, m.Path.Width * 0.5f)).ToArray();
            var crosses = new bool[paths.Length, paths.Length];
            for (int a = 0; a < paths.Length; a++)
                for (int b = a + 1; b < paths.Length; b++)
                {
                    // from one arm they follow one another; else they cross, merge or share the exit
                    bool meet = paths[a].KeyStart != paths[b].KeyStart
                        && (paths[a].KeyEnd == paths[b].KeyEnd
                            || ConflictPoints.Meet(ways[a], ConflictPoints.CarBody, ways[b], ConflictPoints.CarBody) is not null);
                    crosses[a, b] = crosses[b, a] = meet;
                }
            var centre = Vector3.Zero;
            foreach (var p in paths) centre += p.Points[p.Points.Length / 2];
            var site = new JunctionTurnSite
            {
                Rule = rule.Rule, Turns = new JunctionTurns((a, b) => crosses[a, b]), Centre = centre / paths.Length, Paths = paths,
            };
            for (int i = 0; i < paths.Length; i++)
            {
                var info = paths[i].Path!;
                info.TurnSite = site;
                info.TurnIndex = i;
                (info.Arm, info.StopBack) = rule.Arm(paths[i].KeyStart);
                var (from, _) = paths[i].Sample(0f);
                var (ahead, _) = paths[i].Sample(Mathf.Min(HeadingSpan, paths[i].Length));
                info.Heading = new Vector2(ahead.X - from.X, -(ahead.Z - from.Z));
            }
            TurnSites.Add(site);
        }
    }

    /// <summary>A junction's rule and, per arm (by its mouth's key), the arm's rule and stop line (m back from the mouth).</summary>
    private sealed record JunctionRule(TurnRule Rule, System.Func<long, (ArmRule, float)> Arm);

    /// <summary>
    /// The rule of one unlit junction: from the tile's junction control where it states one (P5a, <c>JCTL</c>), else the profile's for
    /// an uncontrolled junction. Null: the give-way rule of the yield bits (a Swiss priority junction), nothing to take turns at.
    /// </summary>
    private JunctionRule? Control(RoadTile tile, RoadJunction junction, List<(RoadJunctionPath Path, LaneEdge Edge)> members, RulesProfile rules)
    {
        // an arm whose road gives way where it meets the junction: a priority junction
        foreach (var (_, edge) in members)
            foreach (var (o, atStart) in Incident(edge.KeyStart))
                if (o.Path is null && (o.Yield & (atStart ? RoadAttrFlags.YieldAtStart : RoadAttrFlags.YieldAtEnd)) != 0) return null;
        if (rules.MinorFourWay == MinorFourWayControl.FirstToArrive) return new JunctionRule(TurnRule.FirstToArrive, _ => (ArmRule.Free, 0f));
        return null;
    }
}
