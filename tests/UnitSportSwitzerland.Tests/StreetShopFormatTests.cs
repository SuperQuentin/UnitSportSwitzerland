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
        Assert.Equal(30, (int)ShopFrontKind.Office);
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
            foreach (var l in Enum.GetValues<StreetLanguage>())
                Assert.False(string.IsNullOrWhiteSpace(UnitSport.Interiors.StreetShops.Word(k, l)), $"{k} {l}");
        Assert.Equal("Zu vermieten", UnitSport.Interiors.StreetShops.Word(ShopFrontKind.Vacant, StreetLanguage.German));
        Assert.Equal("À louer", UnitSport.Interiors.StreetShops.Word(ShopFrontKind.Vacant, StreetLanguage.French));
        Assert.Equal("Affittasi", UnitSport.Interiors.StreetShops.Word(ShopFrontKind.Vacant, StreetLanguage.Italian));
        Assert.Equal("For Lease", UnitSport.Interiors.StreetShops.Word(ShopFrontKind.Vacant, StreetLanguage.English));
        Assert.Equal("Variety", UnitSport.Interiors.StreetShops.Word(ShopFrontKind.Kiosk, StreetLanguage.English));
    }

    [Fact]
    public void LanguageRegions()
    {
        Assert.Equal(StreetLanguage.French, SpeechRule.Regions(2500300, 1117600));   // Geneva
        Assert.Equal(StreetLanguage.German, SpeechRule.Regions(2600000, 1200000));   // Bern
        Assert.Equal(StreetLanguage.Italian, SpeechRule.Regions(2717000, 1096000));  // Lugano
    }

    /// <summary>#2367: the language comes from the place's profile; London, west of Switzerland's French line, is English.</summary>
    [Fact]
    public void TheProfileSaysTheLanguage()
    {
        Assert.Equal(StreetLanguage.French, RulesProfile.Switzerland.Speech.At(2500300, 1117600));
        Assert.Equal(StreetLanguage.Italian, RulesProfile.Switzerland.Speech.At(2717000, 1096000));
        // London, ON in LV95 notation lands far west of E 2'570'000: the Swiss rule would read French
        Assert.Equal(StreetLanguage.French, SpeechRule.Regions(-4_000_000, 4_000_000));
        Assert.Equal(StreetLanguage.English, RulesProfile.Ontario.Speech.At(-4_000_000, 4_000_000));
        foreach (var p in RulesProfile.All) Assert.NotNull(p.Speech);
    }

    /// <summary>#2715: about a third of the unmapped units under a city's tall blocks are offices; low houses, old towns and villages have none.</summary>
    [Fact]
    public void OfficesAreUnderACitysTallBlocksOnly()
    {
        int Of(SettlementClass place, int storeys) =>
            Enumerable.Range(0, 2000).Count(i => UnitSport.Interiors.StreetShops.IsOffice(place, storeys, $"key{i}"));
        Assert.InRange(Of(SettlementClass.CityCentre, 7) / 2000f, 0.30f, 0.40f);
        Assert.Equal(0, Of(SettlementClass.CityCentre, 4));
        Assert.Equal(0, Of(SettlementClass.CityCentre, 0));
        foreach (var place in new[] { SettlementClass.OldTown, SettlementClass.Village, SettlementClass.MountainVillage }) Assert.Equal(0, Of(place, 7));
    }

    [Fact]
    public void DrawsFollowThePlacesMix()
    {
        foreach (var place in Enum.GetValues<SettlementClass>())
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
        Assert.Contains(UnitSport.Interiors.StreetShops.MixFor(SettlementClass.MountainVillage), m => m.Kind == ShopFrontKind.SportRental);
        Assert.Contains(UnitSport.Interiors.StreetShops.MixFor(SettlementClass.MountainVillage), m => m.Kind == ShopFrontKind.Souvenir);
        Assert.Contains(UnitSport.Interiors.StreetShops.MixFor(SettlementClass.Village), m => m.Kind == ShopFrontKind.Post);
        Assert.Contains(UnitSport.Interiors.StreetShops.MixFor(SettlementClass.OldTown), m => m.Kind == ShopFrontKind.Vacant);
    }

    [Fact]
    public void SharesAndTheVillageShop()
    {
        Assert.Equal(0f, UnitSport.Interiors.StreetShops.ShopShare(SettlementClass.OpenCountry, true));
        Assert.Equal(0f, UnitSport.Interiors.StreetShops.ShopShare(SettlementClass.Hamlet, true));
        Assert.True(UnitSport.Interiors.StreetShops.ShopShare(SettlementClass.OldTown, false)
                    > UnitSport.Interiors.StreetShops.ShopShare(SettlementClass.CityResidential, true));
        Assert.Equal(ShopFrontKind.VillageShop, UnitSport.Interiors.StreetShops.Localise(ShopFrontKind.Grocery, SettlementClass.Village));
        Assert.Equal(ShopFrontKind.Grocery, UnitSport.Interiors.StreetShops.Localise(ShopFrontKind.Grocery, SettlementClass.CityCentre));
        // what a front sells in play: a bakery is a grocery, a bank no shop
        Assert.Equal(UnitSport.Loot.ShopType.Grocery, UnitSport.Interiors.StreetShops.PlayShopOf(ShopFrontKind.Bakery));
        Assert.Equal(UnitSport.Loot.ShopType.None, UnitSport.Interiors.StreetShops.PlayShopOf(ShopFrontKind.Bank));
    }

    [Fact]
    public void Shops_of_a_trade_close_by_show_different_words()
    {
        var bakeries = new[] { 0f, 30f, 65f, 200f }.Select((x, i) => (new Godot.Vector2(x, 0), i, ShopFrontKind.Bakery)).ToList();
        Assert.Equal([0, 1, 0, 0], UnitSport.Interiors.StreetShops.SignVariants(bakeries));
        // one building's two windows are one shop; a post office is always called that
        Assert.Equal([0, 0], UnitSport.Interiors.StreetShops.SignVariants([(new(0, 0), 7, ShopFrontKind.Bakery), (new(9, 0), 7, ShopFrontKind.Bakery)]));
        Assert.Equal([0, 0], UnitSport.Interiors.StreetShops.SignVariants([(new(0, 0), 1, ShopFrontKind.Post), (new(9, 0), 2, ShopFrontKind.Post)]));
        foreach (var k in Enum.GetValues<ShopFrontKind>())
            foreach (var l in Enum.GetValues<StreetLanguage>())
                Assert.Equal(UnitSport.Interiors.StreetShops.Variants(k),
                    Enumerable.Range(0, UnitSport.Interiors.StreetShops.Variants(k)).Select(v => UnitSport.Interiors.StreetShops.Word(k, l, v)).Distinct().Count());
        // a long building's second window counts too: its far end stands beside the next bakery
        Assert.Equal([0, 0, 1], UnitSport.Interiors.StreetShops.SignVariants(
            [(new(0, 0), 1, ShopFrontKind.Bakery), (new(50, 0), 1, ShopFrontKind.Bakery), (new(70, 0), 2, ShopFrontKind.Bakery)]));
        // four offices in a row are four professions
        Assert.Equal([0, 1, 2, 3], UnitSport.Interiors.StreetShops.SignVariants(
            Enumerable.Range(0, 4).Select(i => (new Godot.Vector2(i * 10f, 0), i, ShopFrontKind.Office)).ToList()));
    }

    [Fact]
    public void Only_residential_side_streets_are_quiet()
    {
        Assert.True(UnitSport.Interiors.StreetShops.IsQuiet(SettlementClass.CityResidential, RoadClass.Minor));
        Assert.False(UnitSport.Interiors.StreetShops.IsQuiet(SettlementClass.CityResidential, RoadClass.Major));
        Assert.False(UnitSport.Interiors.StreetShops.IsQuiet(SettlementClass.OldTown, RoadClass.Minor));
        Assert.Equal(0.5f, UnitSport.Interiors.StreetShops.UnnamedShare(SettlementClass.CityCentre, RoadClass.Minor));
        Assert.Equal(1f, UnitSport.Interiors.StreetShops.UnnamedShare(SettlementClass.CityCentre, RoadClass.Road));
    }
}
