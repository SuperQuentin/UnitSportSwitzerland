using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Junctions;
using UnitSport.Tools.RoadGen.Network;
using Xunit;
using Tag = UnitSport.Tools.RoadGen.Junctions.ControlPlanner.ArmTag;

namespace UnitSportSwitzerland.Tests;

/// <summary>#2231 (Ontario P5a): the junction control decided under a rules profile, on synthetic junctions.</summary>
public class ControlPlannerTests
{
    // arms east, north, west, south; every link starts at the junction
    private static readonly double[] Headings = [0, Math.PI / 2, Math.PI, -Math.PI / 2];

    private sealed record Setup(Junction J, RoadNetwork Net, Dictionary<int, PriorityPlanner.LinkInfo> Infos);

    private static Setup Cross(int arms, params (RoadClass Class, sbyte OneWay)[] links)
    {
        var net = new RoadNetwork();
        var j = new Junction { NodeId = 0, Centre = new Vec2(100, 200), Layer = 0 };
        var infos = new Dictionary<int, PriorityPlanner.LinkInfo>();
        for (int i = 0; i < arms; i++)
        {
            var u = Vec2.FromHeading(Headings[i]);
            net.Links.Add(new RoadLink { Id = i, Centreline = [j.Centre, j.Centre + u * 50], Profile = RoadProfile.Road, StartNode = 0, EndNode = i + 1 });
            double half = links[i].Class == RoadClass.Major ? 4 : 3;
            var mouth = j.Centre + u * 6;
            j.Arms.Add(new JunctionArm(i, Headings[i], half, 6, mouth + u.Perp * half, mouth - u.Perp * half, false));
            infos[i] = new PriorityPlanner.LinkInfo(links[i].Class, RoadSurface.Paved, RoadFlags.None,
                new RoadAttributes(OneWay: links[i].OneWay), (float)(2 * half));
        }
        return new Setup(j, net, infos);
    }

    private static PriorityPlanner.Plan Plan(PriorityPlanner.Kind kind, Setup s, params PriorityPlanner.Role[] roles)
    {
        var p = new PriorityPlanner.Plan { Kind = kind };
        for (int i = 0; i < s.J.Arms.Count; i++)
            p.Arms.Add(new PriorityPlanner.ArmPlan(i, LinkEnd.Start, roles.Length > i ? roles[i] : PriorityPlanner.Role.None,
                Approaches(s.Infos[i])));
        return p;
    }

    // a link starting at the junction approaches it unless it is one-way away from it
    private static bool Approaches(PriorityPlanner.LinkInfo i) => i.Attributes.OneWay <= 0;

    private static ControlPlanner.Decision? Decide(Setup s, PriorityPlanner.Plan p, RulesProfile rules, params Tag[] tags) =>
        ControlPlanner.Decide(s.J, s.Net, p, l => s.Infos[l.Id], rules, tags.Length == 0 ? new Tag[s.J.Arms.Count] : tags);

    private static readonly PriorityPlanner.Role M = PriorityPlanner.Role.Main, Y = PriorityPlanner.Role.Yield;

    private static Setup MainCross() => Cross(4, (RoadClass.Major, 0), (RoadClass.Minor, 0), (RoadClass.Major, 0), (RoadClass.Minor, 0));

    [Fact]
    public void Swiss_profile_decides_nothing_unmapped()
    {
        var s = MainCross();
        Assert.Null(Decide(s, Plan(PriorityPlanner.Kind.Main, s, M, Y, M, Y), RulesProfile.Switzerland));
        Assert.Null(Decide(s, Plan(PriorityPlanner.Kind.RightBeforeLeft, s), RulesProfile.Switzerland));
        Assert.Null(Decide(s, Plan(PriorityPlanner.Kind.Signal, s, M, Y, M, Y), RulesProfile.Switzerland));
    }

    [Fact]
    public void Ontario_infers_a_two_way_stop_on_the_minor_arms()
    {
        var s = MainCross();
        var d = Decide(s, Plan(PriorityPlanner.Kind.Main, s, M, Y, M, Y), RulesProfile.Ontario)!;
        Assert.Equal(JunctionControl.TwoWayStop, d.Kind);
        Assert.Equal(ControlSource.Inferred, d.Source);
        Assert.Equal([ArmControl.Free, ArmControl.Stop, ArmControl.Free, ArmControl.Stop], d.Arms.Select(a => a.Control));
        Assert.Equal(2, d.Rows.Count);
        // the bar lies past the main road's edge (4 m) by the profile's setback (OTM Book 11 s. 3.8)
        var north = d.Arms[1];
        Assert.Equal(4 + RulesProfile.Ontario.StopBarSetbackM, north.StopAt, 6);
        // the row spans the approach lane (the driver's right, west of the north arm's axis)
        var row = d.Rows.Single(r => r.LinkId == 1);
        Assert.True(row.From.X < 100 && row.To.X < 100);
        Assert.Equal(200 + north.StopAt, row.From.Y, 6);
    }

    [Fact]
    public void Ontario_untagged_minor_four_way_is_first_to_arrive()
    {
        var s = Cross(4, (RoadClass.Minor, 0), (RoadClass.Minor, 0), (RoadClass.Minor, 0), (RoadClass.Minor, 0));
        var d = Decide(s, Plan(PriorityPlanner.Kind.RightBeforeLeft, s), RulesProfile.Ontario)!;
        Assert.Equal(JunctionControl.FirstToArrive, d.Kind);
        Assert.Equal(ControlSource.Default, d.Source);
        Assert.All(d.Arms, a => Assert.Equal(ArmControl.Free, a.Control));
        Assert.Empty(d.Rows);
    }

    [Fact]
    public void Mapped_all_way_stops_every_approach()
    {
        var s = MainCross();
        var d = Decide(s, Plan(PriorityPlanner.Kind.Main, s, M, Y, M, Y), RulesProfile.Ontario, Tag.None, Tag.StopAll, Tag.None, Tag.None)!;
        Assert.Equal(JunctionControl.AllWayStop, d.Kind);
        Assert.Equal(ControlSource.Tagged, d.Source);
        Assert.All(d.Arms, a => Assert.Equal(ArmControl.Stop, a.Control));
        Assert.Equal(4, d.Rows.Count);
    }

    [Fact]
    public void A_stop_mapped_on_every_approach_is_all_way()
    {
        var s = Cross(3, (RoadClass.Minor, 0), (RoadClass.Minor, 0), (RoadClass.Minor, 0));
        var d = Decide(s, Plan(PriorityPlanner.Kind.Unresolved, s), RulesProfile.Ontario, Tag.Stop, Tag.Stop, Tag.Stop)!;
        Assert.Equal(JunctionControl.AllWayStop, d.Kind);
    }

    [Fact]
    public void Mapped_stops_hold_under_the_Swiss_profile_too()
    {
        // a mapped stop is a fact, whatever the profile; the Swiss regions carry no stop rows yet (#2217 writes them for OSM roads only)
        var s = MainCross();
        var d = Decide(s, Plan(PriorityPlanner.Kind.Main, s, M, Y, M, Y), RulesProfile.Switzerland, Tag.None, Tag.Stop, Tag.None, Tag.None)!;
        Assert.Equal(JunctionControl.TwoWayStop, d.Kind);
        // the untagged yielding arm keeps the profile's side-road control: give way under the Swiss rules
        Assert.Equal([ArmControl.Free, ArmControl.Stop, ArmControl.Free, ArmControl.Yield], d.Arms.Select(a => a.Control));
        Assert.Equal(RulesProfile.Switzerland.StopBarSetbackM + 4, d.Arms[1].StopAt, 6);
    }

    [Fact]
    public void Ontario_lights_allow_right_on_red_and_left_from_one_way_into_one_way()
    {
        // the east arm is one-way toward the junction (it starts there: OneWay -1), the south arm one-way away (+1): a driver
        // from the east, heading west, turns left into the south arm
        var s = Cross(4, (RoadClass.Major, -1), (RoadClass.Major, 0), (RoadClass.Major, 0), (RoadClass.Major, 1));
        var d = Decide(s, Plan(PriorityPlanner.Kind.Signal, s, M, Y, M, Y), RulesProfile.Ontario, Tag.None, Tag.NoTurnOnRed, Tag.None, Tag.None)!;
        Assert.Equal(JunctionControl.Signal, d.Kind);
        var east = d.Arms.Single(a => a.LinkId == 0);
        Assert.Equal(ArmFlags.RightOnRed | ArmFlags.LeftOnRed, east.Flags);
        Assert.Equal(ArmFlags.NoTurnOnRedSign, d.Arms.Single(a => a.LinkId == 1).Flags);
        Assert.Equal(ArmFlags.RightOnRed, d.Arms.Single(a => a.LinkId == 2).Flags);   // two-way west: no left on red
        Assert.False(d.Arms.Single(a => a.LinkId == 3).Approach);   // one-way away from the junction
        Assert.All(d.Arms, a => Assert.Equal(ArmControl.Signal, a.Control));
    }

    [Fact]
    public void Roundabouts_and_motorway_nodes_are_left_alone()
    {
        var s = MainCross();
        Assert.Null(Decide(s, Plan(PriorityPlanner.Kind.Roundabout, s), RulesProfile.Ontario, Tag.StopAll, Tag.None, Tag.None, Tag.None));
        Assert.Null(Decide(s, Plan(PriorityPlanner.Kind.HighSpeed, s), RulesProfile.Ontario));
    }
}
