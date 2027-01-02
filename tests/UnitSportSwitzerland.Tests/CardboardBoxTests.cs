using System.Linq;
using UnitSport.Adventure.Navigation;
using UnitSport.Adventure.Places;
using UnitSport.Items;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The cardboard box's rules (#3294): who sees it move, once how often, what a bot notices, the parcel fare.</summary>
public class CardboardBoxTests
{
    [Theory]
    [InlineData(0f, 0f, -10f, true)]     // straight ahead
    [InlineData(5f, 0f, -5f, true)]      // 45 degrees
    [InlineData(10f, 0f, -3f, false)]    // 73 degrees, outside the cone
    [InlineData(0f, 0f, 5f, false)]      // behind
    [InlineData(0f, 0f, -16f, false)]    // too far
    [InlineData(0f, -1f, -2f, true)]     // at one's feet
    public void In_view(float x, float y, float z, bool seen) =>
        Assert.Equal(seen, CardboardBoxRules.InView(x, y, z, 0f, -1f));

    [Fact]
    public void One_alert_every_few_seconds()
    {
        Assert.True(CardboardBoxRules.MayAlert(-1000, 0));
        Assert.False(CardboardBoxRules.MayAlert(10, 12));
        Assert.True(CardboardBoxRules.MayAlert(10, 10 + CardboardBoxRules.AlertEvery));
    }

    [Fact]
    public void A_bot_notices_a_moving_box_or_one_beside_it()
    {
        Assert.True(CardboardBoxRules.BotNotices(true, 100f));
        Assert.True(CardboardBoxRules.BotNotices(false, 2f));
        Assert.False(CardboardBoxRules.BotNotices(false, 8f));
        Assert.False(CardboardBoxRules.Moving(0.05f));
        Assert.True(CardboardBoxRules.Moving(CardboardBoxRules.WalkSpeed));
    }

    [Fact]
    public void A_boxed_trip_from_station_to_station_is_parcel_post()
    {
        var cat = PoiCatalogue.Fixture();
        var from = cat.OfKind(PoiKind.RailStation)[0];
        var bus = cat.OfKind(PoiKind.BusStop)[0];
        var far = PoiCatalogue.FixtureData();
        far.Pois.Add(new PoiRecord { Hash = PoiId.Hash("box:far"), Kind = PoiKind.RailStation, Flags = PoiFlags.Named, Tier = 3, Canton = "VS", E = from.E + 20_000, N = from.N, Name = "Far Station" });
        var to = new PoiCatalogue(far).OfKind(PoiKind.RailStation).First(p => p.Name == "Far Station");
        var book = new TravelBook { Unlocked = { from.Id, to.Id, bus.Id } };
        Fare Of(Poi dest, bool boxed, long balance = 1000) => TravelNetwork.MayTravel(
            new TravelAsk(TravelMode.Network, false, true, false, false, false, false, book, dest, from, from.E, from.N, 1_000_000, balance, boxed),
            TravelRules.Default).Fare;

        var full = Of(to, false);
        var parcel = Of(to, true);
        Assert.Equal(CardboardBoxRules.ParcelFare(full.Chf), parcel.Chf);
        Assert.True(parcel.Chf < full.Chf);
        Assert.Equal("parcel post", parcel.Basis);
        // only by train
        Assert.Equal(Of(bus, false), Of(bus, true));
        Assert.Equal(0, CardboardBoxRules.ParcelFare(0));
        Assert.Equal(4, CardboardBoxRules.ParcelFare(7));
    }
}
