using UnitSport.Audio.Live;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>#2433: English-speaking venues play English stations; Switzerland's table stays as it was (#1244, #2403).</summary>
public class VenueStationsTests
{
    private static readonly StreetLanguage[] Swiss = [StreetLanguage.German, StreetLanguage.French, StreetLanguage.Italian];

    /// <summary>Switzerland's table before #2433, kind by kind: every language, a plain and a pizza cuisine.</summary>
    [Fact]
    public void Switzerland_keeps_its_stations()
    {
        foreach (var lang in Swiss)
        {
            Assert.Equal(12, VenueStations.For(VenueType.Bowling, "", lang));
            Assert.Equal(3, VenueStations.For(VenueType.Arcade, "", lang));
            Assert.Equal(8, VenueStations.For(VenueType.Cinema, "", lang));
            Assert.Equal(6, VenueStations.For(VenueType.Restaurant, "pizza", lang));
            Assert.Equal(6, VenueStations.For(VenueType.Restaurant, "Italian", lang));
            Assert.Equal(9, VenueStations.For(VenueType.Cafe, "", lang));
            Assert.Equal(11, VenueStations.For(VenueType.FastFood, "", lang));
            Assert.Equal(14, VenueStations.For(VenueType.Bar, "", lang));
            Assert.Equal(2, VenueStations.For(VenueType.Pub, "", lang));
            Assert.Equal(2, VenueStations.For(VenueType.Biergarten, "", lang));
            Assert.Equal(5, VenueStations.For(VenueType.Nightclub, "", lang));
            Assert.Equal(0, VenueStations.For(VenueType.None, "", lang));
        }
        Assert.Equal(1, VenueStations.For(VenueType.Restaurant, "", StreetLanguage.German));
        Assert.Equal(4, VenueStations.For(VenueType.Restaurant, "", StreetLanguage.French));
        Assert.Equal(6, VenueStations.For(VenueType.Restaurant, "", StreetLanguage.Italian));
    }

    [Fact]
    public void An_English_street_plays_English_stations_only()
    {
        int[] english = [14, 15, 16];
        foreach (var type in Enum.GetValues<VenueType>())
            foreach (var cuisine in new[] { "", "pizza" })
            {
                int swiss = VenueStations.For(type, cuisine, StreetLanguage.German);
                int here = VenueStations.For(type, cuisine, StreetLanguage.English);
                Assert.Equal(swiss == 0, here == 0);
                if (here != 0) Assert.Contains(here, english);
            }
        Assert.Equal("Radio Paradise Rock Mix", Stations.Name(VenueStations.For(VenueType.Pub, "", StreetLanguage.English)));
        Assert.Equal("Radio Paradise Mellow Mix", Stations.Name(VenueStations.For(VenueType.Cafe, "", StreetLanguage.English)));
        Assert.Equal("Radio Paradise", Stations.Name(VenueStations.For(VenueType.Restaurant, "", StreetLanguage.English)));
    }

    /// <summary>Ids are replicated: append-only, each the station at its place in the list.</summary>
    [Fact]
    public void Station_ids_follow_their_place_in_the_list()
    {
        for (int i = 0; i < Stations.All.Length; i++)
        {
            Assert.Equal(i + 1, Stations.All[i].Id);
            Assert.StartsWith("https://", Stations.All[i].Url);
        }
    }
}
