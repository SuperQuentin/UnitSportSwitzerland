using Godot;
using UnitSport.Airports.People;
using UnitSport.Airports.Terminal;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The stairwells at the jet bridges' heads (#3327), over the planned terminals of the three fixture airports: who lands gets down, nobody gets up, every gate is still
/// reached from the street, and nobody is shut in, whatever the two doors do.
/// </summary>
public class TerminalHeadTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static Vector2 In(TerminalDoor d) => d.At - d.Out * 1.1f;

    private static IEnumerable<(string Name, TerminalPlan Plan, List<TerminalGate> Heads)> Plans(string icao)
    {
        foreach (var (p, made) in PlannedTerminals.Airport(icao).Terminals)
            if (made is { } plan) yield return ($"{p.Key} {p.Terminal.Name}", plan, [.. plan.Gates.Where(g => g.Door >= 0 && plan.LandingOf(g) != null).DistinctBy(g => g.Door)]);
    }

    [Theory]
    [InlineData("LSGG", 8)]
    [InlineData("LSZH", 33)]   // (of 42: the dock of the B and D gates has a bridge or two over each stretch, and so no corridor)
    [InlineData("CYXU", 0)]
    public void StairwellsStandWhereBothFloorsHaveTheRoom(string icao, int least)
    {
        int heads = 0, contact = 0;
        foreach (var (name, plan, its) in Plans(icao))
        {
            Assert.Empty(TerminalCheck.Problems(plan));
            int all = plan.Gates.Where(g => g.Contact && plan.Doors[g.Door].Kind == DoorKind.Gate).DistinctBy(g => g.Door).Count();
            if (all == 0) continue;
            (heads, contact) = (heads + its.Count, contact + all);
            output.WriteLine($"{name}: {its.Count} of {all}, {plan.Links.Count(l => l.Kind == LinkKind.Stairs && plan.Zones[l.UpperZone].Kind == ZoneKind.Stairwell && plan.Zones[l.LowerZone].Kind == ZoneKind.BusGate)} down to the buses' hall; {string.Join("; ", plan.Notes.Where(n => n.StartsWith("no stairwell", StringComparison.Ordinal)))}");
        }
        output.WriteLine($"{icao}: {heads} of {contact}");
        Assert.True(heads >= least, $"{heads} of {contact}");
    }

    /// <summary>One board in a stairwell, over its stairs, which says both the bags and the way out: it is read through the glass from the landing.</summary>
    [Theory]
    [InlineData("LSGG")]
    [InlineData("LSZH")]
    public void OneBoardHangsInEachStairwell(string icao)
    {
        foreach (var (name, plan, heads) in Plans(icao))
        {
            if (heads.Count == 0) continue;
            var ways = new UnitSport.Airports.Info.WayPlan(plan);
            foreach (var g in heads)
            {
                int well = plan.Doors.Find(d => d.From == plan.LandingOf(g)!.Id && d.To >= 0 && d.To != d.From)!.To;
                var sign = Assert.Single(ways.Signs, s => ways.Walk.ZoneOf(s.Level, s.At) == well);
                Assert.True(sign.Link >= 0 && !sign.Up && plan.Links[sign.Link].Kind == LinkKind.Stairs, $"{name} gate {g.Ref}");
            }
        }
    }

    /// <summary>The landing has the bridge's door, one from the lounge and one to its stairs; from it one gets down to the way of who lands by the stairs and by the lift.</summary>
    [Theory]
    [InlineData("LSGG")]
    [InlineData("LSZH")]
    public void EachLandingHasItsDoorsItsStairsAndItsLift(string icao)
    {
        foreach (var (name, plan, heads) in Plans(icao))
            foreach (var g in heads)
            {
                string gate = $"{name} gate {g.Ref}";
                var landing = plan.LandingOf(g)!;
                // (an opening onto its walkway, where the bridge is at the end of one, is no door)
                var doors = plan.Doors.Where(d => (d.From == landing.Id || d.To == landing.Id) && d.Kind != DoorKind.Opening).ToList();
                Assert.Equal(3, doors.Count);
                Assert.Equal(landing.Walkway != null ? 1 : 0, plan.Doors.Count(d => d.From == landing.Id && d.To == landing.Id));
                var bridge = plan.Doors[g.Door];
                Assert.True(landing.Holds(bridge.At - bridge.Out * 0.5f), gate);
                Assert.Single(doors, d => d.Kind == DoorKind.Gate && d.To == TerminalDoor.Outside);
                var into = Assert.Single(doors, d => d.To == landing.Id);
                var down = Assert.Single(doors, d => d.From == landing.Id && d.To >= 0);
                Assert.True(into is { Kind: DoorKind.Landing, OneWay: true } && down is { Kind: DoorKind.Landing, OneWay: true }, gate);
                Assert.True(plan.Zones[into.From].IsHall, gate);
                var well = plan.Zones[down.To];
                Assert.Equal(ZoneKind.Stairwell, well.Kind);
                var links = plan.Links.Where(l => l.UpperZone == well.Id).ToList();
                Assert.Equal(2, links.Count);
                var stairs = Assert.Single(links, l => l is { Kind: LinkKind.Stairs, Turned: not 0 });
                Assert.Single(links, l => l.Kind == LinkKind.Lift);
                // (in a dock the buses' hall is the way out too)
                Assert.All(links, l => Assert.True(plan.Zones[l.LowerZone].Kind == ZoneKind.WayOut || plan.Role == TerminalRole.Satellite && plan.Zones[l.LowerZone].Kind == ZoneKind.BusGate, gate));
                // no steeper than people walk: the rise of a flight over its length, and both ends on the same side
                float slope = stairs.Rise / 2 / (stairs.Run - TerminalNorms.TurnedPlatform - TerminalNorms.TurnedFlat);
                Assert.InRange(slope, 0.4f, 0.65f);
                Assert.True(plan.Zones[stairs.LowerZone].Holds(stairs.Lower) && well.Room!.Value.Holds(well.Frame.In(stairs.Upper)), gate);
                // the reader and the desk are before the landing, not in it
                Assert.All(plan.Anchors.Where(a => a.Zone == g.Zone), a => Assert.False(landing.Room!.Value.Holds(landing.Frame.In(a.At)), $"{gate}: {a.Kind} on the landing"));
            }
    }

    /// <summary>
    /// With every door open that ever opens, which is the most anybody gets: no way up to a gate or an aircraft. And by the stairs' door alone, which always lets out
    /// (<see cref="LandingDoors.FromLanding"/>): a way out from every spot. So both hold in every state of the doors.
    /// </summary>
    [Theory]
    [InlineData("LSGG")]
    [InlineData("LSZH")]
    public void NobodyGetsUpToALandingAndEverybodyGetsOut(string icao)
    {
        foreach (var (name, plan, heads) in Plans(icao))
        {
            if (heads.Count == 0) continue;
            var landings = plan.Zones.Where(z => z.Kind == ZoneKind.Landing).ToList();
            foreach (bool lifts in new[] { false, true })
            {
                var walk = new TerminalWalk(plan, lifts: lifts);
                // from the corridor and from every stairwell's head: to no gate, no landing, no aircraft
                foreach (var z in plan.Zones.Where(z => z.Kind == ZoneKind.WayOut))
                {
                    var l = plan.Links.Find(l => l.LowerZone == z.Id);
                    if (l == null) continue;
                    // (a dock's corridor ends in the hall of its cabin, from where one goes on to another flight: up to there; elsewhere up to the street, from where one may come back)
                    var up = walk.From(z.Level, l.Lower, shut: plan.Role == TerminalRole.Satellite ? o => o.Kind is not (ZoneKind.WayOut or ZoneKind.Stairwell or ZoneKind.Landing) : o => o.Access == Access.Landside);
                    Assert.DoesNotContain(landings, o => up.Reaches(o.Id));
                    Assert.All(plan.Zones.Where(o => o.Level == landings[0].Level && o.Access is Access.Airside or Access.International && o.Kind != ZoneKind.Stairwell && o.Level != z.Level),
                        o => Assert.False(up.Reaches(o.Id), $"{name}: from the way out up to {o.Kind} {o.Id}"));
                }
                foreach (var g in heads)
                {
                    var landing = plan.LandingOf(g)!;
                    var well = plan.Zones[plan.Doors.Find(d => d.From == landing.Id && d.Kind == DoorKind.Landing)!.To];
                    var stairs = plan.Links.Find(l => l.UpperZone == well.Id && l.Kind == LinkKind.Stairs)!;
                    int corridor = stairs.LowerZone;
                    var head = walk.From(well.Level, stairs.Upper, shut: plan.Role == TerminalRole.Satellite ? o => o.Level == well.Level && o.IsHall : o => o.Access == Access.Landside);
                    Assert.DoesNotContain(landings, o => head.Reaches(o.Id));
                    var door = plan.Doors[g.Door];
                    var off = walk.From(door.Level, In(door));
                    Assert.True(off.Reaches(corridor), $"{name} gate {g.Ref}: no way out from its door");
                    // out: from the landing's every free spot and the stairwell's down to the corridor
                    foreach (var room in new[] { landing, well })
                    {
                        var r = room.Room!.Value;
                        int spots = 0;
                        for (float x = r.X0 + 0.6f; x < r.X1 - 0.5f; x += 1)
                            for (float y = r.Z0 + 0.6f; y < r.Z1 - 0.5f; y += 1)
                            {
                                var at = room.Frame.Out(new Vector2(x, y));
                                // (the shaft's back, behind the lift, is no place anybody gets to)
                                if (!walk.Open(room.Level, at) || !float.IsFinite(off.To(room.Level, at))) continue;
                                spots++;
                                Assert.True(walk.From(room.Level, at).Reaches(corridor), $"{name} gate {g.Ref}: shut in at {at} of the {room.Kind}");
                                if (spots > 6) break;
                            }
                        Assert.True(spots > 0, $"{name} gate {g.Ref}: no floor in the {room.Kind}");
                    }
                }
            }
        }
    }

    /// <summary>Who comes from abroad gets to the belts through the passports alone, and who does not, past none; neither through the hall where the others wait.</summary>
    [Fact]
    public void OnlyWhoComesFromAbroadPassesThePassports()
    {
        int home = 0, abroad = 0;
        foreach (var (name, plan, heads) in Plans("LSGG").Where(p => p.Plan.Role != TerminalRole.Satellite))
        {
            var walk = new TerminalWalk(plan, lifts: false);
            foreach (var g in heads)
            {
                var well = plan.Zones[plan.Doors.Find(d => d.From == plan.LandingOf(g)!.Id && d.Kind == DoorKind.Landing)!.To];
                var foot = plan.Links.Find(l => l.UpperZone == well.Id && l.Kind == LinkKind.Stairs)!;
                bool Belts(Func<TerminalZone, bool> shut) => walk.From(foot.LowerLevel, foot.Lower, shut: shut) is var f && plan.Zones.Any(z => z.Kind == ZoneKind.Reclaim && z.IsHall && f.Reaches(z.Id));
                bool far = plan.Zones[foot.LowerZone].Access == Access.International;
                if (far) abroad++; else home++;
                Assert.True(Belts(z => z.Kind is ZoneKind.Pier or ZoneKind.Circulation && z.Access is Access.Airside or Access.International), $"{name} gate {g.Ref}: not to the belts");
                Assert.Equal(!far, Belts(z => z.Kind == ZoneKind.PassportIn));
            }
        }
        Assert.True(home >= 2 && abroad >= 5, $"{home} from inside the zone, {abroad} from abroad");
    }

    /// <summary>Every such gate is reached from the lounge over its own landing alone, and nobody on the way to another gate crosses a landing.</summary>
    [Theory]
    [InlineData("LSGG")]
    [InlineData("LSZH")]
    public void OnlyWhoBoardsThereCrossesALanding(string icao)
    {
        foreach (var (name, plan, heads) in Plans(icao))
        {
            if (heads.Count == 0) continue;
            var walk = new TerminalWalk(plan, lifts: false);
            var street = plan.Doors.Where(d => d.Kind == DoorKind.Entrance || d.Ref == "link").ToList();
            var from = street.Select(e => walk.From(e.Level, In(e))).ToList();
            foreach (var g in plan.Gates.Where(g => g.Door >= 0).DistinctBy(g => g.Door))
            {
                var d = plan.Doors[g.Door];
                var way = from.Select(f => f.Path(d.Level, In(d))).Where(w => w.Count > 1).MinBy(w => w.Count);
                Assert.True(way != null, $"{name}: no way to gate {g.Ref}");
                var crossed = way.Select(p => plan.ZoneAt(p.Level, p.At, patches: false)).Where(z => z >= 0 && plan.Zones[z].Kind is ZoneKind.Landing or ZoneKind.Stairwell).Distinct().ToList();
                Assert.All(crossed, z => Assert.Equal(plan.LandingOf(g)?.Id, z));
                Assert.Equal(plan.LandingOf(g) != null, crossed.Count == 1);
            }
        }
    }

    /// <summary>Up one flight, across the platform, up the other: no jump, no level lost, back to the side it began on.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void TurnedStairsClimbWithoutAGap(int turned)
    {
        const float rise = 4.6f;
        var l = new TerminalLink(LinkKind.Stairs, 0, 1, 0, 1, Turn.None, TerminalNorms.TurnedWidth, TerminalNorms.TurnedRun(rise), rise, true) { Turned = turned };
        var c = l.Climb();
        Assert.Equal(0, c[0].Y);
        Assert.Equal(rise, c[^1].Y);
        for (int i = 1; i < c.Length; i++)
        {
            var d = c[i] - c[i - 1];
            Assert.True(d.Y >= 0 && d.Y <= 0.65f * new Vector2(d.X, d.Z).Length() + 1e-3f, $"{c[i - 1]} to {c[i]}");
            Assert.True(Math.Abs(c[i].X) < l.Width / 2 && c[i].Z >= 0 && c[i].Z < l.Run);
        }
        Assert.True(l.Lower.DistanceTo(new Vector2(c[0].X, c[0].Z)) < 0.7f && l.Upper.DistanceTo(new Vector2(c[^1].X, c[^1].Z)) < 0.7f);
        Assert.True(l.Lower.X * turned > 0 && l.Upper.X * turned < 0);
    }
}
