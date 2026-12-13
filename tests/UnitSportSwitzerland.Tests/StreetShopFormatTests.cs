using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The street shops' list (#2261): OSM tags to a front's kind, and the file read back as written.</summary>
public class StreetShopFormatTests
{
    [Theory]
    [InlineData("bakery", null, ShopFrontKind.Bakery)]
    [InlineData("supermarket", null, ShopFrontKind.Grocery)]
    [InlineData("hairdresser", null, ShopFrontKind.Hairdresser)]
    [InlineData("vacant", null, ShopFrontKind.Vacant)]
    [InlineData(null, "pharmacy", ShopFrontKind.Pharmacy)]
    [InlineData(null, "bank", ShopFrontKind.Bank)]
    [InlineData(null, "post_office", ShopFrontKind.Post)]
    [InlineData("optician", "pharmacy", ShopFrontKind.Pharmacy)]
    [InlineData("car", null, ShopFrontKind.None)]
    [InlineData(null, "restaurant", ShopFrontKind.None)]
    [InlineData(null, null, ShopFrontKind.None)]
    public void KindOfTags(string? shop, string? amenity, ShopFrontKind kind) =>
        Assert.Equal(kind, StreetShopFormat.KindOf(shop, amenity));

    [Fact]
    public void NoTagGivesTheVillageShop()
    {
        // the Dorfladen is a grocery as a village shows it, never read from a tag
        foreach (var tag in new[] { "supermarket", "convenience", "general", "village_shop" })
            Assert.NotEqual(ShopFrontKind.VillageShop, StreetShopFormat.KindOf(tag, null));
    }

    [Fact]
    public void RoundTripIsByteIdentical()
    {
        var rows = new List<StreetShopRecord>
        {
            new("n1", ShopFrontKind.Bakery, new GeoPoint(46.2012345, 6.1456789, 421.37), VenueFix.Inside),
            new("w22", ShopFrontKind.Pharmacy, new GeoPoint(46.5198765, 6.6334567, 495.02), VenueFix.Snapped),
            new("n333", ShopFrontKind.Vacant, new GeoPoint(46.2111111, 7.1444444, 1401.5), VenueFix.Raw),
        };
        var a = new MemoryStream();
        StreetShopFormat.Write(a, "osm=test", rows);
        a.Position = 0;
        var back = StreetShopFormat.Read(a);
        Assert.Equal(rows, back);
        var b = new MemoryStream();
        StreetShopFormat.Write(b, "osm=test", back);
        Assert.Equal(a.ToArray(), b.ToArray());
    }

    [Fact]
    public void KindsAreNeverRenumbered()
    {
        // stored as numbers in shops.tsv.gz
        Assert.Equal(1, (int)ShopFrontKind.Bakery);
        Assert.Equal(5, (int)ShopFrontKind.Pharmacy);
        Assert.Equal(11, (int)ShopFrontKind.Post);
        Assert.Equal(25, (int)ShopFrontKind.Vacant);
        Assert.Equal(29, (int)ShopFrontKind.VillageShop);
    }
}

/// <summary>The ground-floor shops' rules (#2261): the mixes, the words, the shares, the village shop.</summary>
public class StreetShopsRulesTests
{
    private static readonly ShopFrontKind[] Kinds = Enum.GetValues<ShopFrontKind>().Where(k => k != ShopFrontKind.None).ToArray();

    [Fact]
    public void EveryKindHasAWordInEachLanguage()
    {
        foreach (var k in Kinds)
            foreach (var l in Enum.GetValues<UnitSport.Interiors.StreetShops.Language>())
                Assert.False(string.IsNullOrWhiteSpace(UnitSport.Interiors.StreetShops.Word(k, l)), $"{k} {l}");
        Assert.Equal("Zu vermieten", UnitSport.Interiors.StreetShops.Word(ShopFrontKind.Vacant, UnitSport.Interiors.StreetShops.Language.German));
        Assert.Equal("À louer", UnitSport.Interiors.StreetShops.Word(ShopFrontKind.Vacant, UnitSport.Interiors.StreetShops.Language.French));
        Assert.Equal("Affittasi", UnitSport.Interiors.StreetShops.Word(ShopFrontKind.Vacant, UnitSport.Interiors.StreetShops.Language.Italian));
    }

    [Fact]
    public void LanguageRegions()
    {
        Assert.Equal(UnitSport.Interiors.StreetShops.Language.French, UnitSport.Interiors.StreetShops.LanguageOf(2500300, 1117600));   // Geneva
        Assert.Equal(UnitSport.Interiors.StreetShops.Language.German, UnitSport.Interiors.StreetShops.LanguageOf(2600000, 1200000));   // Bern
        Assert.Equal(UnitSport.Interiors.StreetShops.Language.Italian, UnitSport.Interiors.StreetShops.LanguageOf(2717000, 1096000));  // Lugano
    }

    [Fact]
    public void DrawsFollowThePlacesMix()
    {
        foreach (var place in Enum.GetValues<UnitSport.Interiors.StreetShops.Place>())
        {
            var mix = UnitSport.Interiors.StreetShops.MixFor(place);
            Assert.All(mix, m => Assert.True(m.Weight > 0));
            var seen = new HashSet<ShopFrontKind>();
            for (int i = 0; i < 2000; i++)
            {
                var k = UnitSport.Interiors.StreetShops.Draw(place, $"key{i}");
                Assert.Contains(mix, m => m.Kind == k);
                seen.Add(k);
            }
            // every kind of the mix comes up
            Assert.Equal(mix.Count, seen.Count);
        }
        // a mountain village rents skis and sells souvenirs; an old town has boutiques and an empty unit now and then
        Assert.Contains(UnitSport.Interiors.StreetShops.MixFor(UnitSport.Interiors.StreetShops.Place.MountainVillage), m => m.Kind == ShopFrontKind.SportRental);
        Assert.Contains(UnitSport.Interiors.StreetShops.MixFor(UnitSport.Interiors.StreetShops.Place.MountainVillage), m => m.Kind == ShopFrontKind.Souvenir);
        Assert.Contains(UnitSport.Interiors.StreetShops.MixFor(UnitSport.Interiors.StreetShops.Place.Village), m => m.Kind == ShopFrontKind.Post);
        Assert.Contains(UnitSport.Interiors.StreetShops.MixFor(UnitSport.Interiors.StreetShops.Place.OldTown), m => m.Kind == ShopFrontKind.Vacant);
    }

    [Fact]
    public void SharesAndTheVillageShop()
    {
        Assert.Equal(0f, UnitSport.Interiors.StreetShops.ShopShare(UnitSport.Interiors.StreetShops.Place.OpenCountry, true));
        Assert.Equal(0f, UnitSport.Interiors.StreetShops.ShopShare(UnitSport.Interiors.StreetShops.Place.Hamlet, true));
        Assert.True(UnitSport.Interiors.StreetShops.ShopShare(UnitSport.Interiors.StreetShops.Place.OldTown, false)
                    > UnitSport.Interiors.StreetShops.ShopShare(UnitSport.Interiors.StreetShops.Place.CityResidential, true));
        Assert.Equal(ShopFrontKind.VillageShop, UnitSport.Interiors.StreetShops.Localise(ShopFrontKind.Grocery, UnitSport.Interiors.StreetShops.Place.Village));
        Assert.Equal(ShopFrontKind.Grocery, UnitSport.Interiors.StreetShops.Localise(ShopFrontKind.Grocery, UnitSport.Interiors.StreetShops.Place.CityCentre));
        // what a front sells in play: a bakery is a grocery, a bank no shop
        Assert.Equal(UnitSport.Loot.ShopType.Grocery, UnitSport.Interiors.StreetShops.PlayShopOf(ShopFrontKind.Bakery));
        Assert.Equal(UnitSport.Loot.ShopType.None, UnitSport.Interiors.StreetShops.PlayShopOf(ShopFrontKind.Bank));
    }
}
