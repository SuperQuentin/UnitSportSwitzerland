using UnitSport.ShootingRange;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The shooting ranges' layout and target faces (#2407, stage 2): ISSF ring sizes, scoring, lanes, frames.</summary>
public class RangeLayoutTests
{
    // ---- the faces: ISSF General Technical Rules 2017, 6.3.4.1, 6.3.4.2, 6.3.4.5 ----------------------------------------

    [Theory]
    [InlineData(TargetType.Rifle300, 0.100, 1.000, 0.600)]
    [InlineData(TargetType.Rifle50, 0.0104, 0.1544, 0.1124)]
    [InlineData(TargetType.Pistol, 0.050, 0.500, 0.200)]
    public void RingsAreTheRuleBooks(TargetType type, double ten, double one, double black)
    {
        var f = TargetFace.Of(type);
        Assert.Equal(10, f.RingRadii.Count);
        Assert.Equal(ten / 2, f.RingRadii[0], 9);
        Assert.Equal(one / 2, f.RingRadii[9], 9);
        Assert.Equal(black / 2, f.BlackRadius, 9);
        for (int i = 1; i < 10; i++) Assert.True(f.RingRadii[i] > f.RingRadii[i - 1]);
    }

    [Fact]
    public void SomeRingsOfTheRuleBook()
    {
        // 300 m: 9 ring 200 mm, 5 ring 600 mm; 50 m rifle: 9 ring 26.4, 5 ring 90.4; pistol: 8 ring 150, 5 ring 300
        Assert.Equal(0.100, TargetFace.Of(TargetType.Rifle300).RingRadii[1], 9);
        Assert.Equal(0.300, TargetFace.Of(TargetType.Rifle300).RingRadii[5], 9);
        Assert.Equal(0.0132, TargetFace.Of(TargetType.Rifle50).RingRadii[1], 9);
        Assert.Equal(0.0452, TargetFace.Of(TargetType.Rifle50).RingRadii[5], 9);
        Assert.Equal(0.075, TargetFace.Of(TargetType.Pistol).RingRadii[2], 9);
        Assert.Equal(0.150, TargetFace.Of(TargetType.Pistol).RingRadii[5], 9);
    }

    [Fact]
    public void ScoringOnTheRifle300()
    {
        var f = TargetFace.Of(TargetType.Rifle300);
        Assert.Equal(10, f.Score(0));
        Assert.Equal(10, f.Score(0.049));
        Assert.Equal(9, f.Score(0.051));
        Assert.Equal(1, f.Score(0.499));
        Assert.Equal(0, f.Score(0.501));
        // a hole touching a ring line scores the higher ring: the 8 mm gauge's centre at 54 mm, its edge at 50 mm
        Assert.Equal(10, f.Score(0.054, TargetFace.Calibre300));
        Assert.Equal(9, f.Score(0.0561, TargetFace.Calibre300));
        // a hole whose edge touches the outside of the 1 ring still counts a 1
        Assert.Equal(1, f.Score(0.503, TargetFace.Calibre300));
        Assert.Equal(0, f.Score(0.505, TargetFace.Calibre300));
        Assert.Equal(f.Score(0.3, 0.4, 0), f.Score(0.5));
    }

    [Fact]
    public void ScoringOnThePistolAndSmallBoreFaces()
    {
        var p = TargetFace.Of(TargetType.Pistol);
        Assert.Equal(10, p.Score(0.025));
        Assert.Equal(9, p.Score(0.0251));
        Assert.Equal(10, p.Score(0.0275, TargetFace.CalibreSmallBore));
        var r = TargetFace.Of(TargetType.Rifle50);
        Assert.Equal(10, r.Score(0.0052));
        Assert.Equal(9, r.Score(0.0053));
        Assert.Equal(1, r.Score(0.0772));
        Assert.Equal(0, r.Score(0.0773));
    }

    // ---- the layout --------------------------------------------------------------------------------------------------

    [Fact]
    public void FacesAndPitchesByDistance()
    {
        Assert.Equal(TargetType.Rifle300, RangeLayout.TypeFor(300));
        Assert.Equal(TargetType.Rifle300, RangeLayout.TypeFor(100));
        Assert.Equal(TargetType.Rifle300, RangeLayout.TypeFor(0));
        Assert.Equal(TargetType.Pistol, RangeLayout.TypeFor(50));
        Assert.Equal(TargetType.Pistol, RangeLayout.TypeFor(25));
        Assert.Equal(3.4, RangeLayout.PitchFor(300));
        Assert.Equal(1.6, RangeLayout.PitchFor(50));
        Assert.Equal(1.5, RangeLayout.PitchFor(25));
        Assert.Equal(0.75, RangeLayout.FaceHeightFor(50));
        Assert.Equal(1.4, RangeLayout.FaceHeightFor(25));
    }

    // a target line of `length` m along an LV95 east line at (2600000, 1200000), the firing line `dist` m north (left of A to B)
    private static ShootingRangeRecord Row(double length, int dist, bool resolved = true, double h = 500, double dh = 0, bool north = true, string id = "x")
    {
        double s = north ? 1 : -1;
        var a = ShootingPoint.FromLv95(2600000, 1200000, h);
        var b = ShootingPoint.FromLv95(2600000 + length, 1200000, h);
        return new ShootingRangeRecord(id, a, b, resolved ? dist : 0, resolved ? (north ? ShootingSide.Left : ShootingSide.Right) : ShootingSide.None,
            resolved ? ShootingPoint.FromLv95(2600000, 1200000 + s * dist, h + dh) : null,
            resolved ? ShootingPoint.FromLv95(2600000 + length, 1200000 + s * dist, h + dh) : null, "f",
            resolved ? ShootingConfidence.Mapped : ShootingConfidence.Unresolved, "", "");
    }

    [Fact]
    public void LanesAreCentredAndNumberedFromTheShootersLeft()
    {
        var l = RangeLayout.Of(Row(17.4, 300), []);
        Assert.Equal(5, l.Lanes.Count);
        Assert.Equal(17.4, l.LengthM, 1);
        Assert.Equal(Enumerable.Range(1, 5), l.Lanes.Select(x => x.Number));
        Assert.Equal(0, l.Lanes.Sum(x => x.Target.X), 6);
        for (int i = 1; i < 5; i++) Assert.Equal(3.4, l.Lanes[i].Target.X - l.Lanes[i - 1].Target.X, 9);
        // the firing line is north of an east-going target line: the shooters look south, their right is west: lane 1 (their left) is east
        Assert.True(l.Lanes[0].Target.X < l.Lanes[4].Target.X);
        var east = l.FromEcef(l.ToEcef(new RangePoint(0, 0, 0)));
        Assert.Equal(0, east.X, 6);
        // lane 1 lies on the shooters' left: looking south, left is east
        var lane1 = l.FromEcef(l.ToEcef(l.Lanes[0].Target));
        Assert.Equal(l.Lanes[0].Target.X, lane1.X, 5);
        Assert.False(l.BothSides);
    }

    [Fact]
    public void AtLeastOneLaneAndTheShortLinesOfTheTwoClasses()
    {
        Assert.Single(RangeLayout.Of(Row(1.2, 300), []).Lanes);
        Assert.Equal(3, RangeLayout.Of(Row(4.5, 25), []).Lanes.Count);
        Assert.Equal(6, RangeLayout.Of(Row(9.0, 25), []).Lanes.Count);
        Assert.Equal(6, RangeLayout.Of(Row(9.8, 50), []).Lanes.Count);
    }

    [Fact]
    public void FiringPointsLieNearerThanTheLineByTheSetbackAndFollowTheHeights()
    {
        var l = RangeLayout.Of(Row(10.2, 300, dh: 6), []);
        foreach (var lane in l.Lanes)
        {
            Assert.NotNull(lane.Firing);
            Assert.Equal(300 - RangeLayout.SetbackM, lane.Firing!.Value.Z, 1);
            Assert.Equal(6, lane.Firing.Value.Y - lane.Target.Y, 1);
        }
        Assert.All(l.Lanes, x => Assert.Equal(1.2, x.FaceHeight));
    }

    [Fact]
    public void ShootersOnTheOtherSideFlipTheFrame()
    {
        var north = RangeLayout.Of(Row(10.2, 300), []);
        var south = RangeLayout.Of(Row(10.2, 300, north: false), []);
        // the same ground, the faces turned half round: the shooters' frame is the same either way
        Assert.Equal(north.Lanes.Count, south.Lanes.Count);
        Assert.Equal(300 - RangeLayout.SetbackM, south.Lanes[0].Firing!.Value.Z, 1);
        // lane 1 is on the shooters' left in both: east for the north shooters (looking south), west for the south ones
        var e = north.ToEcef(north.Lanes[0].Target); var e2 = south.ToEcef(south.Lanes[0].Target);
        Assert.True(e.DistanceTo(e2) > 5);
    }

    [Fact]
    public void AnUnresolvedRowHasNoFiringPointsAndTakesItsSiblingsSide()
    {
        var own = Row(10.2, 300, resolved: false, id: "u");
        var alone = RangeLayout.Of(own, []);
        Assert.True(alone.BothSides);
        Assert.All(alone.Lanes, x => Assert.Null(x.Firing));
        Assert.Null(alone.FiringLine);
        // a parallel resolved line 30 m away with its shooters south: the unresolved one faces south too
        var sibling = Row(10.2, 300, north: false, id: "s") with { TargetA = ShootingPoint.FromLv95(2600000, 1200030, 500), TargetB = ShootingPoint.FromLv95(2600010.2, 1200030, 500),
            FiringA = ShootingPoint.FromLv95(2600000, 1199730, 500), FiringB = ShootingPoint.FromLv95(2600010.2, 1199730, 500) };
        var with = RangeLayout.Of(own, [sibling]);
        Assert.False(with.BothSides);
        Assert.True(with.Inferred);
        Assert.All(with.Lanes, x => Assert.Null(x.Firing));
        var resolvedSouth = RangeLayout.Of(Row(10.2, 300, north: false), []);
        Assert.Equal(resolvedSouth.Lanes[0].Target.X, with.Lanes[0].Target.X, 6);
        // a sibling at a right angle says nothing
        var across = sibling with { TargetA = ShootingPoint.FromLv95(2600100, 1200000, 500), TargetB = ShootingPoint.FromLv95(2600100, 1200010, 500),
            FiringA = ShootingPoint.FromLv95(2600400, 1200000, 500), FiringB = ShootingPoint.FromLv95(2600400, 1200010, 500) };
        Assert.True(RangeLayout.Of(own, [across]).BothSides);
    }

    // a 17 m line (5 lanes of 3.4 m) at E 2600000..2600017 with a firing line over u0..u1 m of it, 300 m north
    private static ShootingRangeRecord Facade(double u0, double u1, string id = "f", string facility = "f", int dist = 300, double n0 = 1200000, double e0 = 2600000, double len = 17) =>
        new(id, ShootingPoint.FromLv95(e0, n0, 500), ShootingPoint.FromLv95(e0 + len, n0, 500), dist, ShootingSide.Left,
            ShootingPoint.FromLv95(e0 + u0, n0 + dist, 500), ShootingPoint.FromLv95(e0 + u1, n0 + dist, 500), facility, ShootingConfidence.Mapped, "", "");

    [Fact]
    public void AFacadeOverAllTheTargetsGivesEveryLaneItsOwnFiringPoint()
    {
        var l = RangeLayout.Of(Facade(0, 17), []);
        Assert.Equal(FiringRule.Own, l.Rule);
        Assert.All(l.Lanes, x => Assert.Equal(x.Target.X, x.Firing!.Value.X, 9));
        Assert.Equal(3.4, l.PadWidthM, 9);
        // the target line is up to half a pitch longer than the facade at either end: still every lane
        Assert.Equal(FiringRule.Own, RangeLayout.Of(Facade(1.5, 15.5), []).Rule);
        Assert.Equal(5, RangeLayout.Of(Facade(1.5, 15.5), []).Lanes.Count(x => x.Firing != null));
    }

    [Fact]
    public void ANarrowerFacadePacksTheShootersCloserThanTheTargets()
    {
        // 7 m of facade for 5 lanes: 1.4 m each, over the facade's own width
        var l = RangeLayout.Of(Facade(5, 12), []);
        Assert.Equal(FiringRule.Packed, l.Rule);
        Assert.Equal(1.4, l.FiringPitchM, 3);
        Assert.Equal(1.4, l.PadWidthM, 3);
        Assert.All(l.Lanes, x => Assert.NotNull(x.Firing));
        var xs = l.Lanes.Select(x => x.Firing!.Value.X).ToList();
        Assert.Equal(7.0, xs.Max() - xs.Min() + 1.4, 2);
        for (int i = 1; i < 5; i++) Assert.Equal(1.4, Math.Abs(xs[i] - xs[i - 1]), 2);
        // the targets stay where they were: the lines of fire are slightly angled
        Assert.Equal(3.4, l.Lanes[1].Target.X - l.Lanes[0].Target.X, 9);
    }

    [Fact]
    public void ATooNarrowFacadeKeepsOnlyTheLanesOppositeIt()
    {
        // 4 m for 5 lanes would be 0.8 m each: fewer lanes instead, the three whose targets lie within half a pitch of the facade
        var l = RangeLayout.Of(Facade(6.5, 10.5), []);
        Assert.Equal(FiringRule.Fewer, l.Rule);
        Assert.Equal([2, 3, 4], l.Lanes.Where(x => x.Firing != null).Select(x => x.Number));
        Assert.All(l.Lanes.Where(x => x.Firing != null), x => Assert.Equal(x.Target.X, x.Firing!.Value.X, 9));
        Assert.Equal(3.4, l.PadWidthM, 9);
        // a facade a metre wide still gives the nearest lane a place
        Assert.Single(RangeLayout.Of(Facade(8, 9), []).Lanes, x => x.Firing != null);
    }

    [Fact]
    public void AnotherRangeOfTheFacilityKeepsItsLineOfFireClear()
    {
        // a 300 m range's lanes run north over x 0..17; a 50 m range of the facility stands in them, its pads on the 300 m lines of fire
        var far = Facade(0, 17, "far", "fac");
        var near = Facade(0, 9.6, "near", "fac", dist: 50, n0: 1200200, len: 9.6);
        var withFar = RangeLayout.Of(near, [far, near]);
        Assert.False(withFar.HasFiring);
        Assert.All(withFar.Lanes, x => Assert.Null(x.Firing));
        Assert.True(RangeLayout.Of(far, [far, near]).HasFiring && RangeLayout.Of(far, [far, near]).Lanes.All(x => x.Firing != null), "the longer range keeps all its lanes");
        // firing from the 300 m range's own pad (one facade, two ranges): the lanes share that pad and build none
        var onPad = Facade(0, 9.6, "onpad", "fac", dist: 50, n0: 1200250, len: 9.6);
        var shared = RangeLayout.Of(onPad, [far, onPad]);
        Assert.True(shared.HasFiring && !shared.HasPads);
        Assert.All(shared.Lanes, x => Assert.True(x.Shared && x.Firing != null));
        Assert.True(RangeLayout.Of(far, [far, onPad]).HasPads);
        // beside it, 30 m east, nothing is in anyone's way
        var beside = Facade(0, 9.6, "beside", "fac", dist: 50, n0: 1200250, e0: 2600030, len: 9.6);
        Assert.Equal(6, RangeLayout.Of(beside, [far, beside]).Lanes.Count(x => x.Firing != null));
        // a flagpole spot inside the 300 m lanes is not free for the 50 m range, one beside them is
        var nearLayout = RangeLayout.Of(beside, [far, beside]);
        Assert.True(nearLayout.FreeOfOthers(0, 0));
        // equal distances: the lower id keeps its lanes
        var a = Facade(0, 17, "a", "tie"); var b = Facade(0, 17, "b", "tie", n0: 1200100);
        Assert.True(RangeLayout.Of(a, [a, b]).HasFiring);
        Assert.False(RangeLayout.Of(b, [a, b]).HasFiring);
    }

    [Fact]
    public void LiftsAndClosedLanesComeFromTheRow()
    {
        var l = RangeLayout.Of(Facade(0, 17) with { FiringLift = 0.9, TargetLift = 0.4, Blocked = "2,5" }, []);
        Assert.Equal(0.9, l.FiringLiftM);
        Assert.Equal(0.4, l.TargetLiftM);
        Assert.Equal([2, 5], l.Lanes.Where(x => !x.Shootable).Select(x => x.Number));
        Assert.All(RangeLayout.Of(Facade(0, 17), []).Lanes, x => Assert.True(x.Shootable));
    }

    [Fact]
    public void TheTablesLiftsAndClosedLanesAgreeWithTheLayout()
    {
        int lifted = 0, closed = 0;
        foreach (var r in ShootingRanges.List)
        {
            if (r.FiringA == null) { Assert.True(r.FiringLift == 0 && r.TargetLift == 0 && r.Blocked.Length == 0); continue; }
            var l = RangeLayout.Of(r);
            Assert.InRange(r.FiringLift, 0, ShootingRangeFormat.MaxLiftM);
            Assert.InRange(r.TargetLift, 0, ShootingRangeFormat.MaxLiftM);
            // a closed lane exists and has a firing point: the pass numbered lanes with this very layout
            foreach (int n in r.BlockedLanes)
            {
                Assert.InRange(n, 1, l.Lanes.Count);
                Assert.NotNull(l.Lanes[n - 1].Firing);
                closed++;
            }
            if (r.FiringLift > 0 || r.TargetLift > 0) lifted++;
        }
        Assert.True(lifted > 100 && closed > 100, $"the table carries its lifts ({lifted} rows lifted, {closed} lanes closed)");
    }

    [Fact]
    public void EveryRealRowLaysOutAndAgreesWithItsSide()
    {
        var rows = ShootingRanges.List;
        Assert.InRange(rows.Count, 2800, 3000);
        int bad = 0;
        foreach (var r in rows)
        {
            var l = RangeLayout.Of(r);
            Assert.NotEmpty(l.Lanes);
            Assert.InRange(l.LengthM, 0, 200);
            Assert.Equal(r.FiringA is not null, l.FiringLine is not null);
            if (r.FiringA is null) { Assert.All(l.Lanes, x => Assert.Null(x.Firing)); continue; }
            Assert.False(l.BothSides);
            // the nominal distance is the firing line's Z
            if (Math.Abs(l.FiringLine!.Value.A.Z - r.DistanceM) > 1.5) bad++;
            // the side of the file is the shooters' side: the firing line is on the left of A to B exactly when X runs from A to B
            bool aToB = l.TargetA.X < l.TargetB.X;
            if (aToB != (r.Side == ShootingSide.Right)) bad++;
        }
        Assert.True(bad <= rows.Count / 100, $"{bad} rows disagree with their distance or side");
    }
}
