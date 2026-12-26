using System.Reflection;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Traffic;
using UnitSport.Terrain.Format.Airports;
using Xunit;
using Xunit.Abstractions;

namespace UnitSportSwitzerland.Tests.Traffic;

/// <summary>Stands painted in threes, two narrow-bodies or one wide-body between them (#2987).</summary>
public class WideStandTests(ITestOutputHelper output)
{
    /// <summary>A row facing north, each stand this far to the right of the first, all of size C as a terminal's are.</summary>
    private static List<SiteStand> Row(params double[] at) =>
        [.. at.Select((x, i) => { var s = new SiteStand { Id = $"{i + 1}", Ref = $"{i + 1}", Provenance = Provenance.Mapped, At = new SitePoint(x, 0), Size = AircraftCode.C }; s.MarkInferred(nameof(SiteStand.Size)); return s; })];

    private static string Sizes(List<SiteStand> row, AircraftCode largest = AircraftCode.F)
    {
        StandRules.WidenMiddles(row, largest);
        return string.Concat(row.Select(s => s.Size));
    }

    [Theory]
    [InlineData("CCECC", "-43 0 29 43 87")]       // two, the one between them, and the next: 58 m beyond is a size E beside a C
    [InlineData("CCECCEC", "-43 0 14 43 87 101 130")]
    [InlineData("CCDCC", "-40 0 14 40 80")]       // less room beyond: a smaller one
    [InlineData("CCCC", "0 43 86 129")]            // a plain row
    [InlineData("CCC", "0 31 66")]                  // three that overlap in a chain, no pair of narrow-bodies
    [InlineData("CCC", "0 4 43")]                   // the same stand for another type
    public void The_middle_of_three_takes_what_its_room_allows(string sizes, string at) =>
        Assert.Equal(sizes, Sizes(Row([.. at.Split(' ').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture))])));

    [Fact]
    public void Never_larger_than_the_runway_takes_nor_against_a_tag()
    {
        Assert.Equal("CCCCC", Sizes(Row(-43, 0, 29, 43, 87), AircraftCode.C));
        var row = Row(-43, 0, 29, 43, 87);
        row[2].InferredFields = null;
        Assert.Equal("CCCCC", Sizes(row));
    }

    /// <summary>Zurich's recorded week on its own stands: its wide-bodies find one, and the narrow-bodies still do.</summary>
    [Fact]
    public void Zurichs_wide_bodies_find_a_stand()
    {
        var pack = FlightLibrary.Recorded(Assembly.GetExecutingAssembly()).First(p => p.Airport.Icao == "LSZH");
        var site = AirportTrafficTests.Site("LSZH");
        StandRules.WidenMiddles(site.Stands, AircraftCode.F);
        foreach (var s in site.Stands) s.Excludes = null;
        StandRules.FindOverlaps(site.Stands);
        var plan = new PackPlan(pack, SiteFacilities.Of(site, pack.Airport)!.Facilities);
        var no = plan.AllStays.Where(s => plan.PlacedAt(s.In.Is ? s.In : s.Out).Stand == null).ToList();
        output.WriteLine($"{no.Count} of {plan.AllStays.Count} stays without a stand");
        Assert.DoesNotContain(no, s => s.Job.Size <= StandSize.C);
        Assert.InRange(no.Count, 0, plan.AllStays.Count / 20);   // 184 of 2135 before
    }
}
