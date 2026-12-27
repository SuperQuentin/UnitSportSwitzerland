using UnitSport.ShootingRange;
using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The shooting ranges (#2407): the file's format, the matcher on small hand-made footprints, and the embedded list.</summary>
public class ShootingRangeTests
{
    // ---- the format -------------------------------------------------------------------------------------------------

    private static List<ShootingRangeRecord> Sample() =>
    [
        new("{A}", ShootingPoint.FromLv95(2600000, 1200000, 500.25), ShootingPoint.FromLv95(2600010, 1200000, 500.5), 50, ShootingSide.Left,
            ShootingPoint.FromLv95(2600000, 1200050, 504), ShootingPoint.FromLv95(2600010, 1200050, 504), "{A}", ShootingConfidence.Mapped, "Schützenverein\tTest", "Test 300/50m", FiringLift: 0.6, TargetLift: 1.25, Blocked: "2,5"),
        new("{B}", ShootingPoint.FromLv95(2700000, 1100000, 900), ShootingPoint.FromLv95(2700004, 1100003, 900.5), 0, ShootingSide.None,
            null, null, "{B}", ShootingConfidence.Unresolved, "", ""),
    ];

    private static byte[] Written(IEnumerable<ShootingRangeRecord> rows)
    {
        var ms = new MemoryStream();
        ShootingRangeFormat.Write(ms, "test", rows);
        return ms.ToArray();
    }

    [Fact]
    public void RoundTripIsByteIdentical()
    {
        var rows = Sample();
        var bytes = Written(rows);
        Assert.Equal(bytes, Written(rows));
        var back = ShootingRangeFormat.Read(new MemoryStream(bytes));
        Assert.Equal(2, back.Count);
        Assert.Equal(rows[0] with { Name = "Schützenverein Test" }, back[0]);   // a tab in a name is a space
        Assert.Equal(rows[1], back[1]);
        Assert.Null(back[1].FiringA);
        Assert.Equal(bytes, Written(back));
        Assert.Equal([2, 5], back[0].BlockedLanes);
        Assert.Empty(back[1].BlockedLanes);
    }

    [Fact]
    public void ARowWhosePartsDisagreeIsRefused()
    {
        // a distance with no firing line, or a firing line with no confidence: never written
        Assert.Throws<InvalidDataException>(() => Written([Sample()[1] with { DistanceM = 50 }]));
        Assert.Throws<InvalidDataException>(() => Written([Sample()[0] with { Confidence = ShootingConfidence.Unresolved }]));
        Assert.Throws<InvalidDataException>(() => Written([Sample()[0] with { FiringB = null }]));
        // a lift beyond the cap, a lift or blocked lanes on a row with no firing line, a blocked list that is not lane numbers
        Assert.Throws<InvalidDataException>(() => Written([Sample()[0] with { FiringLift = 1.6 }]));
        Assert.Throws<InvalidDataException>(() => Written([Sample()[1] with { TargetLift = 0.5 }]));
        Assert.Throws<InvalidDataException>(() => Written([Sample()[1] with { Blocked = "1" }]));
        Assert.Throws<InvalidDataException>(() => Written([Sample()[0] with { Blocked = "2;5" }]));
    }

    [Fact]
    public void ConfidenceNumbersAreFixed()
    {
        // stored as numbers in shooting_ranges.tsv.gz
        Assert.Equal(0, (int)ShootingConfidence.Unresolved);
        Assert.Equal(1, (int)ShootingConfidence.Corroborated);
        Assert.Equal(2, (int)ShootingConfidence.Mapped);
        Assert.Equal(1, (int)ShootingSide.Left);
        Assert.Equal(2, (int)ShootingSide.Right);
    }

    [Fact]
    public void ANonShootingFileIsRefused() =>
        Assert.Throws<InvalidDataException>(() => ShootingRangeFormat.Read(new MemoryStream(new byte[] { 1, 2, 3 })));

    [Theory]
    [InlineData("Frauenfeld Schollenholz 300/50/25m", new[] { 300, 50, 25 })]
    [InlineData("Zuchwil Feldacker 300/150/100/60/50/25m", new[] { 300, 150, 100, 60, 50, 25 })]
    [InlineData("Biel 25m", new[] { 25 })]
    [InlineData("Hinterkappelen Bergfeld", new int[0])]
    [InlineData("Lichtensteig Tellsburg 300", new int[0])]
    public void SiteNamesListTheirDistances(string name, int[] expected) =>
        Assert.Equal(expected, ShootingRangeMatcher.ListedDistances(name).ToArray());

    // ---- the matcher ------------------------------------------------------------------------------------------------

    /// <summary>A 10 m target line from (0,0) to (10,0): east along E, the left side is north.</summary>
    private static readonly RangeLine Targets = new("t", 0, 0, 500, 10, 0, 500);

    private static RangeBuilding Box(string id, double e0, double n0, double e1, double n1, bool clockwise = false, double turnDegrees = 0, string kind = "Gebaeude")
    {
        double[] e = [e0, e1, e1, e0], n = [n0, n0, n1, n1];
        double ce = (e0 + e1) / 2, cn = (n0 + n1) / 2, c = Math.Cos(turnDegrees * Math.PI / 180), s = Math.Sin(turnDegrees * Math.PI / 180);
        var re = e.Select((x, i) => ce + (x - ce) * c - (n[i] - cn) * s).ToArray();
        var rn = e.Select((x, i) => cn + (x - ce) * s + (n[i] - cn) * c).ToArray();
        if (clockwise) { Array.Reverse(re); Array.Reverse(rn); }
        return new RangeBuilding(id, kind, false, "", re, rn, new double[4]);
    }

    [Fact]
    public void AParallelFrontEdgeAtFiftyMetresMatches()
    {
        var house = Box("house", -2, 50, 12, 58);
        var c = ShootingRangeMatcher.Candidates(Targets, [house]);
        var best = ShootingRangeMatcher.Best(c, 50);
        Assert.NotNull(best);
        Assert.Equal(1, best!.Side);
        Assert.Equal(50, best.Distance, 6);
        Assert.Equal(10, best.Overlap, 6);
        var (a, b) = ShootingRangeMatcher.FiringEnds(Targets, best, 50);
        Assert.Equal((0.0, 50.0), (Math.Round(a.E, 6), Math.Round(a.N, 6)));
        Assert.Equal((10.0, 50.0), (Math.Round(b.E, 6), Math.Round(b.N, 6)));
        Assert.Null(ShootingRangeMatcher.Best(c, 25));
        Assert.Null(ShootingRangeMatcher.Best(c, 300));
    }

    [Fact]
    public void TheWindingOfTheFootprintDoesNotMatter()
    {
        var best = ShootingRangeMatcher.Best(ShootingRangeMatcher.Candidates(Targets, [Box("cw", -2, 50, 12, 58, clockwise: true)]), 50);
        Assert.NotNull(best);
        Assert.Equal(1, best!.Side);
    }

    [Fact]
    public void ABuildingOnTheRightGivesTheRightSide()
    {
        var best = ShootingRangeMatcher.Best(ShootingRangeMatcher.Candidates(Targets, [Box("south", -2, -302, 12, -295)]), 300);
        Assert.NotNull(best);
        Assert.Equal(-1, best!.Side);
        Assert.Equal(295, best.Distance, 6);   // the near edge: inside 300 +- 12
    }

    [Theory]
    [InlineData(10)]
    [InlineData(14)]
    public void ABuildingTurnedWithinTheLimitStillMatches(double degrees)
    {
        var best = ShootingRangeMatcher.Best(ShootingRangeMatcher.Candidates(Targets, [Box("turned", -2, 50, 12, 58, turnDegrees: degrees)]), 50);
        Assert.NotNull(best);
        Assert.True(best!.AngleDeg <= ShootingRangeMatcher.MaxAngleDeg);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(30)]
    [InlineData(45)]
    [InlineData(60)]
    public void ARotatedBuildingIsRejected(double degrees) =>
        Assert.Null(ShootingRangeMatcher.Best(ShootingRangeMatcher.Candidates(Targets, [Box("turned", -2, 50, 12, 58, turnDegrees: degrees)]), 50));

    [Fact]
    public void ABuildingThatDoesNotFaceTheLineIsRejected()
    {
        // beside the line (no overlap along it) and beyond its end
        Assert.Null(ShootingRangeMatcher.Best(ShootingRangeMatcher.Candidates(Targets, [Box("beside", 30, 50, 44, 58)]), 50));
        // only a corner of its edge over the line's span: less than a real overlap
        Assert.Null(ShootingRangeMatcher.Best(ShootingRangeMatcher.Candidates(Targets, [Box("corner", 9.5, 50, 24, 58)]), 50));
    }

    [Fact]
    public void ABuildingNearerThanTheTargetsOwnShedsIsNotAFiringHouse() =>
        Assert.Empty(ShootingRangeMatcher.Candidates(Targets, [Box("butt", -1, 3, 11, 4)]));

    [Fact]
    public void AnotherBuildingInTheLineOfFireBlocks()
    {
        var house = Box("house", -2, 50, 12, 58);
        var shed = Box("shed", 3, 20, 7, 25);
        Assert.NotNull(ShootingRangeMatcher.Best(ShootingRangeMatcher.Candidates(Targets, [house]), 50));
        Assert.Null(ShootingRangeMatcher.Best(ShootingRangeMatcher.Candidates(Targets, [house, shed]), 50));
        // beside the corridor it does not
        var aside = Box("aside", 30, 20, 40, 25);
        Assert.NotNull(ShootingRangeMatcher.Best(ShootingRangeMatcher.Candidates(Targets, [house, aside]), 50));
    }

    [Fact]
    public void ARoofTouchingTheHouseDoesNotBlockIt()
    {
        // an open roof in front of the house, touching it: the house is still the firing house, its roof edge a candidate too
        var house = Box("house", -2, 50, 12, 58);
        var roof = Box("roof", -2, 47, 12, 50, kind: "Flugdach");
        var c = ShootingRangeMatcher.Candidates(Targets, [house, roof]);
        Assert.Contains(c, x => x.Building.Id == "house");
        Assert.Contains(c, x => x.Building.Id == "roof");
    }

    [Fact]
    public void WithNothingAroundThereIsNoMatch()
    {
        Assert.Empty(ShootingRangeMatcher.Candidates(Targets, []));
        Assert.Null(ShootingRangeMatcher.Best([], 300));
        // a tank or a chimney is no firing house
        Assert.Empty(ShootingRangeMatcher.Candidates(Targets, [Box("tank", -2, 50, 12, 58, kind: "Lagertank")]));
    }

    [Fact]
    public void TheFrontEdgeMustFaceTheTargets()
    {
        // a house whose long edge toward the line is its back: only its far edge lies at 50 m from the line, facing away
        var behind = Box("behind", -2, 80, 12, 88);
        var c = ShootingRangeMatcher.Candidates(Targets, [behind]);
        Assert.All(c, x => Assert.InRange(x.Distance, 79.9, 80.1));   // the near edge, never the far one at 88
    }

    // ---- the facade (the firing line spans the whole front, not one edge of it) ------------------------------------------

    private static RangeBuilding Polygon(string id, bool range, params (double E, double N)[] corners) =>
        new(id, "Gebaeude", range, "", corners.Select(c => c.E).ToArray(), corners.Select(c => c.N).ToArray(), new double[corners.Length]);

    private static (double U0, double U1) Spanned(RangeLine line, int distance, params RangeBuilding[] near)
    {
        var best = ShootingRangeMatcher.Best(ShootingRangeMatcher.Candidates(line, near), distance);
        Assert.NotNull(best);
        return ShootingRangeMatcher.Facade(line, best!, near);
    }

    [Fact]
    public void ASteppedFacadeGivesOneFiringLineOverTheWholeFront()
    {
        // a 20 m line; the front steps 1.2 and 1.5 m back and forth: four edges of 6 m, none longer than a third of the front
        var line = new RangeLine("t", 0, 0, 500, 20, 0, 500);
        var house = Polygon("stepped", false, (-2, 50), (4, 50), (4, 51.2), (10, 51.2), (10, 50), (16, 50), (16, 51.5), (22, 51.5), (22, 58), (-2, 58));
        var best = ShootingRangeMatcher.Best(ShootingRangeMatcher.Candidates(line, [house]), 50)!;
        Assert.InRange(best.Overlap, 3.9, 6.1);   // one edge: what the stage used to store
        var (u0, u1) = Spanned(line, 50, house);
        Assert.Equal(0, u0, 6);
        Assert.Equal(20, u1, 6);
        var (a, b) = ShootingRangeMatcher.FiringEnds(line, best with { U0 = u0, U1 = u1 }, 50);
        Assert.Equal((0.0, 50.0, 20.0, 50.0), (Math.Round(a.E, 6), Math.Round(a.N, 6), Math.Round(b.E, 6), Math.Round(b.N, 6)));
    }

    [Fact]
    public void AFacadeSplitIntoCollinearPiecesGivesOneFiringLine()
    {
        var line = new RangeLine("t", 0, 0, 500, 20, 0, 500);
        var house = Polygon("split", false, (-2, 50), (3, 50), (6, 50), (11, 50), (14, 50), (22, 50), (22, 58), (-2, 58));
        var best = ShootingRangeMatcher.Best(ShootingRangeMatcher.Candidates(line, [house]), 50)!;
        Assert.True(best.Overlap < 8.1, "the picked piece alone is short");
        var (u0, u1) = Spanned(line, 50, house);
        Assert.Equal((0.0, 20.0), (Math.Round(u0, 6), Math.Round(u1, 6)));
    }

    [Fact]
    public void TheFacadeStopsAtWhatIsNotTheFront()
    {
        var line = new RangeLine("t", 0, 0, 500, 40, 0, 500);
        // the front house 0..14; a wing set 8 m back (a rear part, not the front) and a house 10 m further along the front: neither joins
        var house = Polygon("front", false, (0, 50), (14, 50), (14, 58), (0, 58));
        var wing = Polygon("wing", false, (14, 58), (24, 58), (24, 62), (14, 62));
        var apart = Polygon("apart", false, (24, 50), (34, 50), (34, 58), (24, 58));
        var (u0, u1) = Spanned(line, 50, house, wing, apart);
        Assert.Equal((0.0, 14.0), (Math.Round(u0, 6), Math.Round(u1, 6)));
        // two adjoining shooting buildings of one site (a gap under 2 m) make one front; ordinary neighbours do not
        var west = Polygon("west", true, (0, 50), (14, 50), (14, 58), (0, 58));
        var east = Polygon("east", true, (15, 50), (30, 50), (30, 58), (15, 58));
        var plain = Polygon("plain", false, (15, 50), (25, 50), (25, 58), (15, 58));
        var joined = Spanned(line, 50, west, east);
        Assert.Equal((0.0, 30.0), (Math.Round(joined.U0, 6), Math.Round(joined.U1, 6)));
        var alone = Spanned(line, 50, west, plain);
        Assert.Equal((0.0, 14.0), (Math.Round(alone.U0, 6), Math.Round(alone.U1, 6)));
    }

    // ---- the embedded list -----------------------------------------------------------------------------------------

    [Fact]
    public void TheEmbeddedListHasEveryTargetLine()
    {
        var rows = ShootingRanges.List;
        Assert.InRange(rows.Count, 2800, 3000);   // swissTLM3D 2026: 2,883 Scheibenstand lines
        Assert.Equal(rows.Count, rows.Select(r => r.Id).Distinct().Count());
        Assert.True(rows.Zip(rows.Skip(1)).All(p => (p.First.TargetA.E, p.First.TargetA.N).CompareTo((p.Second.TargetA.E, p.Second.TargetA.N)) <= 0), "sorted by E, N");
        double resolved = rows.Count(r => r.FiringA != null) / (double)rows.Count;
        Assert.InRange(resolved, 0.5, 0.95);
        Assert.Contains(rows, r => r.DistanceM == 300);
        Assert.Contains(rows, r => r.DistanceM == 50);
        Assert.Contains(rows, r => r.DistanceM == 25);
    }

    [Fact]
    public void EveryRowLiesInSwitzerlandAndAgreesWithItself()
    {
        foreach (var r in ShootingRanges.List)
        {
            foreach (var p in new[] { r.TargetA, r.TargetB, r.FiringA, r.FiringB }.Where(p => p != null).Select(p => p!.Value))
            {
                Assert.InRange(p.E, 2480000, 2840000);
                Assert.InRange(p.N, 1070000, 1300000);
                Assert.InRange(p.H, 190, 3700);
                Assert.InRange(p.Geo.Lat, 45.7, 47.9);
                Assert.InRange(p.Geo.Lon, 5.9, 10.6);
            }
            Assert.Equal(r.FiringA == null, r.DistanceM == 0);
            Assert.Equal(r.FiringA == null, r.Side == ShootingSide.None);
            Assert.Equal(r.FiringA == null, r.Confidence == ShootingConfidence.Unresolved);
            Assert.True(Enum.IsDefined(r.Confidence));
            Assert.NotEmpty(r.Facility);
            Assert.InRange(Plan(r.TargetA, r.TargetB), 0.5, 400);
            if (r.FiringA is not { } fa || r.FiringB is not { } fb) continue;
            // the firing line is parallel to the targets and the stated distance from them
            double len = Plan(r.TargetA, r.TargetB);
            double dE = (r.TargetB.E - r.TargetA.E) / len, dN = (r.TargetB.N - r.TargetA.N) / len;
            double side = -dN * (fa.E - r.TargetA.E) + dE * (fa.N - r.TargetA.N);
            double sideB = -dN * (fb.E - r.TargetA.E) + dE * (fb.N - r.TargetA.N);
            Assert.InRange(Math.Abs(side), r.DistanceM - 0.05, r.DistanceM + 0.05);
            Assert.InRange(Math.Abs(sideB), r.DistanceM - 0.05, r.DistanceM + 0.05);
            Assert.Equal(r.Side == ShootingSide.Left ? 1 : -1, Math.Sign(side));
        }
    }

    [Fact]
    public void TheGeoColumnsAreTheSamePlaces()
    {
        // every 40th row's ends back to LV95 within a centimetre
        foreach (var r in ShootingRanges.List.Where((_, i) => i % 40 == 0))
            foreach (var p in new[] { r.TargetA, r.TargetB })
            {
                var (e, n, h) = p.Geo.ToLv95();
                Assert.InRange(Math.Abs(e - p.E), 0, 0.011);
                Assert.InRange(Math.Abs(n - p.N), 0, 0.011);
                Assert.InRange(Math.Abs(h - p.H), 0, 0.011);
            }
    }

    [Fact]
    public void NearFindsTheRowsAroundAnEarthPosition()
    {
        var rows = ShootingRanges.List;
        var some = rows.Where((_, i) => i % 97 == 0).ToList();
        Assert.NotEmpty(some);
        foreach (var r in some)
        {
            var mid = r.TargetA.Geo.ToEcef();
            var here = ShootingRanges.Near(mid, 5);
            Assert.Contains(r, here);
            // a hundred metres off, within 300 m: the same as scanning every row
            var p = new EcefPos(mid.X + 60, mid.Y + 80, mid.Z);
            var near = ShootingRanges.Near(p, 300);
            var brute = rows.Where(x => Math.Min(ShootingRanges.Distance(p, x.TargetA, x.TargetB),
                x.FiringA is { } a && x.FiringB is { } b ? ShootingRanges.Distance(p, a, b) : double.MaxValue) <= 300).ToList();
            Assert.Equal(brute.Select(x => x.Id).Order().ToList(), near.Select(x => x.Id).Order().ToList());
        }
    }

    [Fact]
    public void NearIsNearestFirstAndBounded()
    {
        var r = ShootingRanges.List.First(x => x.FiringA != null);
        var p = r.TargetA.Geo.ToEcef();
        var near = ShootingRanges.Near(p, ShootingRanges.MaxRadius);
        var d = near.Select(x => Math.Min(ShootingRanges.Distance(p, x.TargetA, x.TargetB),
            x.FiringA is { } a && x.FiringB is { } b ? ShootingRanges.Distance(p, a, b) : double.MaxValue)).ToList();
        Assert.Equal(d.Order().ToList(), d);
        Assert.Throws<ArgumentOutOfRangeException>(() => ShootingRanges.Near(p, ShootingRanges.MaxRadius + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ShootingRanges.Near(p, -1));
        // the middle of the Pacific
        Assert.Empty(ShootingRanges.Near(Ellipsoid.Wgs84.ToEcef(new Geodetic(0, -150, 0)), 100));
    }

    [Fact]
    public void FacilitiesGroupTheirLines()
    {
        var rows = ShootingRanges.List;
        var some = rows.First(r => ShootingRanges.Facility(r.Facility).Count > 1);
        Assert.Contains(some, ShootingRanges.Facility(some.Facility));
        Assert.Equal(rows.Count, rows.Select(r => r.Facility).Distinct().Sum(f => ShootingRanges.Facility(f).Count));
        Assert.Empty(ShootingRanges.Facility("no such facility"));
    }

    private static double Plan(ShootingPoint a, ShootingPoint b) => Math.Sqrt((a.E - b.E) * (a.E - b.E) + (a.N - b.N) * (a.N - b.N));
}
