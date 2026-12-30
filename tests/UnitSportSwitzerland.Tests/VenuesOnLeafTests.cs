using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #3236: a Swiss venue (LV95 only in the list) is held by the solid standing on its point on the Earth's leaves as on the
/// flat tile, and its place in the leaf's frame is that same point.
/// </summary>
[Collection(FixtureWorld.Collection)] // reads Venues.List, which a fun course replaces while it stands
public class VenuesOnLeafTests
{
    /// <summary>A 6 m square solid round a point of a tile's frame.</summary>
    private static BuildingTile Box(TileId id, double x, double z)
    {
        float x0 = (float)x - 3, x1 = (float)x + 3, z0 = (float)z - 3, z1 = (float)z + 3, top = 410;
        return new BuildingTile
        {
            Id = id, Profile = RulesProfileId.Switzerland,
            Buildings = [new Building { Kind = BuildingKind.Commercial, Egid = 1, MinY = 400, MaxY = top, Triangles = [x0, top, z0, x1, top, z0, x0, top, z1, x1, top, z0, x1, top, z1, x0, top, z1] }],
        };
    }

    [Fact]
    public void Swiss_venues_stand_in_the_same_solid_on_a_leaf()
    {
        var rows = Venues.List;
        int swiss = 0;
        for (int v = 0; v < rows.Count; v += 97)
        {
            var row = rows[v];
            if (row.Geo != null) continue;
            swiss++;
            var flat = Venues.TileOf(row, leaves: false);
            var leaf = Venues.TileOf(row, leaves: true);
            Assert.False(LeafStandIn.IsStandIn(flat));
            Assert.True(LeafStandIn.IsStandIn(leaf));
            var (fx, fz) = Venues.LocalIn(row, flat);
            Assert.Equal(flat.Local(row.E, row.N), (fx, fz));
            // the point through the Earth, worked out here on its own
            var (lx, _, lz) = GlobalPos.FromEcef(SwissGeodesy.ToEcef(row.E, row.N, 0)).InTile(leaf);
            var (x, z) = Venues.LocalIn(row, leaf);
            Assert.Equal(lx, x, 2);
            Assert.Equal(lz, z, 2);
            Assert.Contains((v, 0), Venues.Contained(Box(flat, fx, fz)));
            Assert.Contains((v, 0), Venues.Contained(Box(leaf, lx, lz)));
            // 40 m off it holds neither this one nor, by a wrong frame, any far one
            Assert.DoesNotContain((v, 0), Venues.Contained(Box(leaf, lx + 40, lz)));
        }
        Assert.True(swiss > 100, $"{swiss} Swiss rows tried");
    }

    /// <summary>A region's rows (#2229: London, Ontario) are held where their latitude and longitude lie, and no Swiss row comes near them.</summary>
    [Fact]
    public void A_region_s_venues_stay_on_their_own_leaves()
    {
        VenueRecord Row(string osm, double lat, double lon) => new(osm, VenueType.Restaurant, 0, 0, VenueFix.Inside, VenueFlags.None, 0, "", osm) { Geo = new GeoPoint(lat, lon, 210) };
        VenueRecord[] region = [Row("n1", 42.9999044, -81.1942139), Row("n2", 42.9916057, -81.2516508), Row("n3", 43.0097214, -81.2413114)];
        int first = Venues.List.Count;
        try
        {
            Venues.Region = region;
            Assert.Equal(first + region.Length, Venues.List.Count);
            for (int k = 0; k < region.Length; k++)
            {
                var g = region[k].Geo!.Value;
                var leaf = LeafStandIn.Id(LeafFrames.LeafAt(g.Lat, g.Lon));
                Assert.Equal(leaf, Venues.TileOf(region[k], leaves: true));
                Assert.Equal(leaf, Venues.TileOf(region[k], leaves: false));
                var (x, _, z) = GlobalPos.FromEcef(g.ToEcef()).InTile(leaf);
                Assert.Equal([(first + k, 0)], Venues.Contained(Box(leaf, x, z)));
                Assert.Empty(Venues.Contained(Box(leaf, x + 40, z)));
            }
        }
        finally { Venues.Region = null; }
    }
}
