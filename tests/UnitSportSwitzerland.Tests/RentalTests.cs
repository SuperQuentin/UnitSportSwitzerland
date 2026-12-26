using UnitSport.Airports.Rental;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>A rental desk (#2935): it rents cars that stand in the car parks, to one player each, and every rental ends.</summary>
public class RentalTests
{
    private static readonly DateTime Noon = new(2027, 7, 15, 12, 0, 0, DateTimeKind.Utc);
    private static readonly HashSet<string> None = [];

    private static SiteArea Box(double x0, double y0, double x1, double y1) => SiteGeometry.Area([new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)], []);

    private static readonly SiteArea Terminal = Box(0, 0, 200, 60);
    private static readonly (string, SiteArea)[] Parks = [("P1", Box(0, -140, 100, -40)), ("P2", Box(120, -300, 200, -200))];

    private static RentalCar Car(string name, string label, double x, double y) => new(name, label, new SitePoint(x, y));

    private static RentalRecord Rented(string car = "a")
    {
        var r = new RentalRecord();
        RentalRules.Rent(r, new RentalOffer(car, "Golf", "P1", 100), "TSTA", 46.5, 8, Noon);
        return r;
    }

    [Fact]
    public void ItOffersWhatStandsInTheCarParksTheNearestFirst()
    {
        var offers = RentalRules.Offers([Car("far", "Golf", 150, -250), Car("near", "Golf", 50, -50), Car("street", "Golf", 50, -20)], Parks, Terminal, None);
        Assert.Equal([("near", "P1", 50), ("far", "P2", 250)], offers.Select(o => (o.Name, o.Park, o.Metres)));
    }

    [Fact]
    public void EveryModelComesOnceBeforeOneComesTwice()
    {
        var cars = Enumerable.Range(0, 20).Select(i => Car($"g{i:00}", "Golf", 50, -45 - i)).Append(Car("v", "Van", 50, -120)).ToList();
        var offers = RentalRules.Offers(cars, Parks, Terminal, None, most: 3);
        Assert.Equal(3, offers.Count);
        Assert.Contains(offers, o => o.Label == "Van");
        Assert.Contains(offers, o => o.Name == "g00");
    }

    [Fact]
    public void ARentedCarIsNotOfferedAndOnlyItsRenterDrivesIt()
    {
        var records = new Dictionary<string, RentalRecord> { ["me"] = Rented(), ["you"] = new() };
        Assert.Empty(RentalRules.Offers([Car("a", "Golf", 50, -50)], Parks, Terminal, new HashSet<string> { "a" }));
        Assert.True(RentalRules.MayDrive(records, "a", "me"));
        Assert.False(RentalRules.MayDrive(records, "a", "you"));
        Assert.True(RentalRules.MayDrive(records, "b", "you"));
        Assert.True(RentalRules.MayDrive(records, "", "you"));
    }

    [Fact]
    public void ARentalEndsAndTheCarIsAnybodysAgain()
    {
        var r = Rented();
        Assert.Equal(RentalAnswer.Ok, RentalRules.Over(r, false, Noon.AddHours(23)));
        Assert.Equal(RentalAnswer.Idle, RentalRules.Over(r, false, Noon.AddHours(25)));
        Assert.Equal(RentalAnswer.Wrecked, RentalRules.Over(r, true, Noon));
        // driven meanwhile: the day starts anew; the same bay is no news
        Assert.False(RentalRules.Seen(r, 46.5, 8.00001, Noon.AddHours(20)));
        Assert.True(RentalRules.Seen(r, 46.6, 8, Noon.AddHours(20)));
        Assert.Equal(RentalAnswer.Ok, RentalRules.Over(r, false, Noon.AddHours(25)));
        RentalRules.End(r);
        Assert.False(r.Rents);
        Assert.Equal(RentalAnswer.NoRental, RentalRules.Over(r, false, Noon));
        Assert.True(RentalRules.MayDrive(new Dictionary<string, RentalRecord> { ["me"] = r }, "a", "you"));
    }

    [Fact]
    public void TheKeySaysWhereItStands()
    {
        var r = Rented();
        Assert.Equal("Your Golf is right here.", RentalRules.Where(r, 46.50005, 8));
        Assert.Equal("Your Golf stands 110 m to the north in P1.", RentalRules.Where(r, 46.499, 8));
        Assert.Equal("Your Golf stands 7.7 km to the west in P1.", RentalRules.Where(r, 46.5, 8.1));
        Assert.Equal("Your Golf stands 110 m to the south in P1.", RentalRules.Where(r, 46.501, 8));
    }

    [Fact]
    public void ItsRecordSurvivesTheFile()
    {
        var r = Rented();
        Assert.Equal(r.ToJson(), RentalRecord.FromJson(r.ToJson())!.ToJson());
        Assert.Null(RentalRecord.FromJson("{"));
    }
}
