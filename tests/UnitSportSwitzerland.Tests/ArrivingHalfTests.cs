using UnitSport.Tools.RoadGen.Design;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #3412: a divided road's arriving half that ends outside its junction's core. Step 1 only finds and names it: the half that
/// pairs with the core's departing arm, never a node that is a junction of its own, never a slip road.
/// </summary>
public sealed class ArrivingHalfTests
{
    /// <summary>
    /// A lit crossroads at (500, 500) whose south arm is a divided road. The departing half leaves the junction's node southward
    /// a little west of the axis; the arriving half comes north 8 m east of it and ends at (508, 488), 14 m from the centre: a
    /// dead end, or (<paramref name="side"/>) the start of a side street eastward. <paramref name="arrivingClass"/> is the
    /// arriving piece's TLM class.
    /// </summary>
    private static RoadDesign Divided(bool side = false, string arrivingClass = "6m Strasse") => new()
    {
        Name = "arriving-half",
        Area = new DesignArea { Origin = new(2930000, 1330000), TilesE = 1, TilesN = 1 },
        Roads =
        [
            Road("W", [new(100, 500), new(500, 500)], "10m Strasse", "primary"),
            Road("E", [new(500, 500), new(900, 500)], "10m Strasse", "primary"),
            Road("N", [new(500, 500), new(500, 900)], "6m Strasse", "tertiary"),
            Road("Sout", [new(500, 500), new(496, 480), new(496, 100)], "6m Strasse", "tertiary", oneWay: "yes", divided: true),
            Road("Sin", [new(508, 100), new(508, 488)], arrivingClass, "tertiary", oneWay: "yes", divided: true),
            .. (side ? new[] { Road("Side", [new(508, 488), new(800, 488)], "4m Strasse", "residential") } : Array.Empty<DesignRoad>()),
        ],
        Signals = [new DesignSignal { Id = "L", At = new(500, 500) }],
    };

    private static DesignRoad Road(string id, DesignPoint[] points, string cls, string highway, string? oneWay = null, bool divided = false) => new()
    {
        Id = id, Points = [.. points], Class = cls, Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = highway,
        Sidewalk = "both", OneWay = oneWay, Divided = divided,
    };

    /// <summary>The arriving half ending 14 m out pairs with the departing arm beside it, and is named as a dead end.</summary>
    [Fact]
    public void An_arriving_half_ending_outside_the_core_pairs_with_its_departing_arm()
    {
        var halves = DesignBuild.Run(Divided()).Stats.Network.Merge.Halves;
        Assert.Equal(1, halves.Pairs);
        Assert.Equal(1, halves.PairsLit);
        Assert.Equal(1, halves.ByKind.GetValueOrDefault("dead end"));
    }

    /// <summary>A side street at the half's end makes that node a junction of its own: it stays one, no pair.</summary>
    [Fact]
    public void A_half_ending_where_a_side_street_begins_is_no_pair()
    {
        Assert.Equal(0, DesignBuild.Run(Divided(side: true)).Stats.Network.Merge.Halves.Pairs);
    }

    /// <summary>A slip road (Verbindung) arriving beside the arm is no half of it.</summary>
    [Fact]
    public void A_slip_road_is_no_half()
    {
        Assert.Equal(0, DesignBuild.Run(Divided(arrivingClass: "Verbindung")).Stats.Network.Merge.Halves.Pairs);
    }
}
