using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Airfield;
using UnitSport.Airports.Ramp;
using UnitSport.Terrain.Format.Airports;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests.Ramp;

/// <summary>Driving on the apron without right (#3264): who is meant, who is seen, and what the security car does about it.</summary>
public class SecurityTests(ITestOutputHelper log)
{
    [Fact]
    public void WhoBelongsThereIsLeftAloneExceptOnARunway()
    {
        Assert.Equal(DriveReason.None, SecurityRules.Reason(paved: false, runway: false, belongs: false, called: false));
        Assert.Equal(DriveReason.Apron, SecurityRules.Reason(true, false, false, false));
        Assert.Equal(DriveReason.Runway, SecurityRules.Reason(true, true, false, false));
        Assert.Equal(DriveReason.None, SecurityRules.Reason(true, false, true, false));
        Assert.Equal(DriveReason.Runway, SecurityRules.Reason(true, true, true, false));
        // the crash tender on its way to a wreck
        Assert.Equal(DriveReason.None, SecurityRules.Reason(true, true, true, true));
        Assert.Equal(DriveReason.Runway, SecurityRules.Reason(true, true, false, true));
        foreach (var l in Enum.GetValues<SecurityLine>()) Assert.NotEmpty(SecurityRules.Say(l));
    }

    /// <summary>A drive with somebody: what it did and said.</summary>
    private sealed class Outing
    {
        public readonly List<SecurityLine> Said = [];
        public readonly List<SecurityAct> Did = [];
        public double Seconds, Longest, Came = double.NaN;
        public float Jump, Fastest;
        public SecurityCar Car = null!;
        public Vector2 Them;
        public int Asked, None;
        public Vector2? Led;
    }

    /// <param name="heeds">Whether they drive behind the car once it leads, and leave the field where it stops.</param>
    private static Outing Drive(ServiceRoads roads, RampPose post, Vector2 at, bool known, bool heeds, Vector2? cameIn, DriveReason reason = DriveReason.Apron, bool bars = false)
    {
        var o = new Outing { Them = at };
        var due = new List<(double At, SecurityWay What, RampPose From)>();
        o.Car = new SecurityCar(post) { Says = o.Said.Add, Ask = (what, from) => due.Add((o.Seconds + 0.4, what, from)) };
        o.Car.Send(known);
        const double dt = 0.05;
        bool gone = false;
        for (; o.Seconds < 900 && o.Car.Out; o.Seconds += dt)
        {
            foreach (var d in due.Where(d => d.At <= o.Seconds).ToList())
            {
                due.Remove(d);
                o.Asked++;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var way = d.What switch { SecurityWay.ToThem => SecurityRules.Beside(roads, d.From, new RampPose(o.Them, 0)), SecurityWay.Out => SecurityRules.Out(roads, d.From, cameIn, post), _ => SecurityRules.Home(roads, d.From, post) };
                o.Longest = Math.Max(o.Longest, watch.Elapsed.TotalSeconds);
                if (way == null) o.None++;
                else if (d.What == SecurityWay.Out) o.Led = way.End.At;
                o.Car.Take(d.What, way);
            }
            if (o.Did.Count == 0 || o.Did[^1] != o.Car.Act) o.Did.Add(o.Car.Act);
            var had = o.Car.Pose;
            if (heeds && o.Car.Act == SecurityAct.Leads && o.Car.Pose.At.DistanceTo(o.Them) is var far and > 12) o.Them = o.Them.MoveToward(o.Car.Pose.At, MathF.Min(9, far - 12) * (float)dt);
            if (heeds && o.Said.Contains(SecurityLine.Out)) gone = true;
            // right before it, wherever it is
            bool held = bars && o.Car.Act == SecurityAct.Leads;
            if (held) o.Them = o.Car.Pose.Move(6).At;
            o.Car.Step(dt, new SecurityTarget(new RampPose(o.Them, 0), 0, gone ? DriveReason.None : reason), held);
            if (double.IsNaN(o.Came) && o.Car.Act == SecurityAct.Tells) o.Came = o.Seconds;
            o.Jump = MathF.Max(o.Jump, had.At.DistanceTo(o.Car.Pose.At));
            o.Fastest = MathF.Max(o.Fastest, o.Car.V);
        }
        return o;
    }

    private static List<Vector2> Places(ServiceRoads roads, int n)
    {
        var random = new Random(3);
        var g = roads.Site.Taxi;
        var l = new List<Vector2>();
        while (l.Count < n)
        {
            var e = g.Edges[random.Next(g.Edges.Count)];
            var p = (g.Nodes[e.A].At + g.Nodes[e.B].At) * 0.5;
            var at = new Vector2((float)p.X, (float)p.Y);
            if (roads.Paved(at)) l.Add(at);
        }
        return l;
    }

    [Theory, InlineData("LSGG"), InlineData("LSZH"), InlineData("CYXU"), InlineData("LSXX")]
    public void ItComesLeadsOutAndGoesHome(string icao)
    {
        var (roads, post) = RampPoolTests.Security(icao);
        var plan = AirfieldPlan.Of(roads.Site);
        int came = 0, led = 0, fetched = 0;
        const int all = 8;
        foreach (var at in Places(roads, all))
        {
            var o = Drive(roads, post, at, known: false, heeds: true, cameIn: null);
            log.WriteLine($"{icao} {at}: there after {o.Came:0} s, home after {o.Seconds:0}, {string.Join(" ", o.Did)}; {string.Join(" ", o.Said)}; {o.Asked} ways, {o.None} not found, the longest search {o.Longest:0.0} s; {o.Fastest:0.0} m/s; led to {(o.Led is { } l ? $"{l.X:0},{l.Y:0}" : "-")}; seen {SecurityRules.Seen(roads.Site, plan, at, false)}");
            Assert.False(o.Car.Out);
            Assert.True(o.Car.Pose.At.DistanceTo(post.At) < 1, "it is not home");
            // nobody sees it jump, but where it was shut in and is fetched
            if (o.None > 0) fetched++;
            else Assert.True(o.Jump < 23 * 0.05f + 0.1f, $"a jump of {o.Jump:0.0} m");
            if (double.IsNaN(o.Came)) continue;
            came++;
            Assert.Equal(SecurityLine.Apron, o.Said[0]);
            if (o.Said.Contains(SecurityLine.Out)) led++;
            Assert.True(o.Said.Count(l => l == SecurityLine.Out) <= 1);
        }
        Assert.True(came >= all - 2, $"it came to {came} of {all}");
        Assert.True(fetched <= 1, $"it could not drive all its ways {fetched} times of {all}");
        Assert.True(led >= came - 2, $"it led {led} of {came} out");
    }

    [Fact]
    public void WhoDoesNotFollowIsLeftAloneAndIsRemembered()
    {
        var (roads, post) = RampPoolTests.Security("LSXX");
        var at = Places(roads, 1)[0];
        var first = Drive(roads, post, at, known: false, heeds: false, cameIn: null);
        var again = Drive(roads, post, at, known: true, heeds: false, cameIn: null);
        log.WriteLine($"{first.Seconds:0} s: {string.Join(" ", first.Said)}\n{again.Seconds:0} s: {string.Join(" ", again.Said)}");
        Assert.True(first.Car.GaveUp && again.Car.GaveUp);
        Assert.Equal((SecurityLine.Apron, SecurityLine.GiveUp), (first.Said[0], first.Said[^1]));
        Assert.Equal((SecurityLine.Again, SecurityLine.GiveUpAgain), (again.Said[0], again.Said[^1]));
        // it stays longer with those it knows
        Assert.True(again.Said.Count(l => l == SecurityLine.Wait) > first.Said.Count(l => l == SecurityLine.Wait));
        Assert.True(again.Seconds > first.Seconds + 30);
    }

    [Fact]
    public void WhoStandsRightBeforeItIsLeftAloneToo()
    {
        var (roads, post) = RampPoolTests.Security("LSXX");
        var o = Drive(roads, post, Places(roads, 1)[0], known: false, heeds: false, cameIn: null, bars: true);
        Assert.True(o.Car.GaveUp && !o.Car.Out, string.Join(" ", o.Said));
        Assert.Contains(SecurityLine.Wait, o.Said);
        Assert.Equal(SecurityLine.GiveUp, o.Said[^1]);
    }

    [Theory, InlineData("LSGG"), InlineData("LSXX")]
    public void TheWayOutIsWhereTheyCameIn(string icao)
    {
        var (roads, post) = RampPoolTests.Security(icao);
        int near = 0;
        foreach (var at in Places(roads, 5))
        {
            // off the pavement beside another place
            var came = Places(roads, 9)[^1] + new Vector2(0, 60);
            var way = SecurityRules.Out(roads, post, came, post);
            if (way == null) continue;
            Assert.Null(SecurityRules.RunwayAt(roads.Site, way.End.At));
            if (way.End.At.DistanceTo(came) < 90) near++;
        }
        Assert.True(near >= 4, $"{near} of 5");
    }

    [Fact]
    public void StaffSeesLessAtNightAndNothingFarFromEverybody()
    {
        var site = RampPoolTests.Security("LSXX").Roads.Site;
        var plan = AirfieldPlan.Of(site);
        var stand = new Vector2((float)site.Stands[0].At.X, (float)site.Stands[0].At.Y);
        Assert.True(SecurityRules.Seen(site, plan, stand, night: false) && SecurityRules.Seen(site, plan, stand, night: true));
        Assert.False(SecurityRules.Seen(site, plan, stand + new Vector2(9000, 0), night: false));
    }
}
