using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;
using UnitSport.Tools.RoadGen.Import;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Street ground from OSM's <c>surface</c> (#2282): the overlay's column, the road record's paving byte, and
/// <see cref="StreetGround"/> letting it win over the stand-in rules while a tile without it draws as before.
/// </summary>
public sealed class OsmSurfaceTests
{
    private static readonly TileId Tile = new(2500, 1117);

    private static RoadSegment Street(RoadPaving paving, float width = 4f, RoadClass cls = RoadClass.Minor,
        RoadZone zone = RoadZone.None, RoadFlags flags = RoadFlags.None, float x0 = 400, float x1 = 440, float z = 500) => new()
    {
        Class = cls, Surface = RoadSurface.Paved, Width = width, Flags = flags, Points = [x0, 0, z, x1, 0, z],
        Attributes = new RoadAttributes(Flags: RoadAttrFlags.Urban, Zone: zone, Paving: paving),
    };

    [Theory]
    [InlineData("sett", "sett")]
    [InlineData("cobblestone", "sett")]
    [InlineData("unhewn_cobblestone", "sett")]
    [InlineData("paving_stones", "paving")]
    [InlineData("paving_stones:30", "paving")]
    [InlineData("concrete:plates", "paving")]
    [InlineData("asphalt", "asphalt")]
    [InlineData("asphalt;sett", "asphalt")]
    [InlineData("concrete", "")]
    [InlineData("gravel", "")]
    [InlineData("", "")]
    public void The_overlay_folds_osm_surfaces_into_three_grounds(string surface, string column)
    {
        var tags = new Dictionary<string, string> { ["highway"] = "residential" };
        if (surface.Length > 0) tags["surface"] = surface;
        Assert.Equal(column, OsmSurface.Of(tags));
        Assert.Equal(column switch { "sett" => RoadPaving.Setts, "paving" => RoadPaving.Paving, "asphalt" => RoadPaving.Asphalt, _ => RoadPaving.Unknown },
            OsmOverlayReader.PavingOf(column));
    }

    [Fact]
    public void The_paving_rides_the_zone_records_spare_byte_and_an_older_record_has_none()
    {
        var a = new RoadAttributes(RoadAttrFlags.Urban, Zone: RoadZone.Zone30, SpeedForward: 30, Paving: RoadPaving.Setts);
        var tile = new RoadTile { Id = new TileId(2500, 1118), Segments = [new RoadSegment { Class = RoadClass.Minor, Width = 4, Points = [0, 0, 0, 10, 0, 0], Attributes = a }] };
        using (var ms = new MemoryStream())
        {
            RoadCodec.Encode(tile, ms);
            ms.Position = 0;
            Assert.Equal(a, RoadCodec.Decode(ms).Segments[0].Attributes);
        }
        // the record keeps its 36 bytes; one from before #2282 has 0 there
        using var rec = new MemoryStream();
        using (var w = new BinaryWriter(rec, System.Text.Encoding.UTF8, leaveOpen: true)) RoadCodec.WriteAttributes(w, a with { Paving = RoadPaving.Unknown });
        Assert.Equal(RoadAttributes.RecordSize, rec.Length);
        rec.Position = 0;
        Assert.Equal(RoadPaving.Unknown, RoadCodec.ReadAttributes(new BinaryReader(rec), RoadAttributes.RecordSize).Paving);
    }

    [Fact]
    public void Osm_wins_over_the_old_town_and_says_nothing_on_an_older_tile()
    {
        var old = StreetGround.OldTownCells(SettlementMap.Uniform(Tile, SettlementClass.OldTown));
        var none = StreetGround.OldTownCells(null);
        // asphalt even in an old town; setts and paving where OSM says so, old town or not, wide or narrow
        Assert.Equal(StreetGround.Ground.Asphalt, StreetGround.Of(Street(RoadPaving.Asphalt), old));
        Assert.Equal(StreetGround.Ground.Setts, StreetGround.Of(Street(RoadPaving.Setts, width: 9f), none));
        Assert.Equal(StreetGround.Ground.Paving, StreetGround.Of(Street(RoadPaving.Paving), none));
        Assert.True(StreetGround.PavedSidewalk(Street(RoadPaving.Setts), none));
        // an older tile (Unknown): the stand-in, as before
        Assert.Equal(StreetGround.Ground.Setts, StreetGround.Of(Street(RoadPaving.Unknown), old));
        Assert.Equal(StreetGround.Ground.Asphalt, StreetGround.Of(Street(RoadPaving.Unknown), none));
        Assert.Equal(StreetGround.Ground.Paving, StreetGround.Of(Street(RoadPaving.Unknown, cls: RoadClass.Square), none));
        // a bridge's deck and a motorway keep their own
        Assert.Equal(StreetGround.Ground.Asphalt, StreetGround.Of(Street(RoadPaving.Setts, flags: RoadFlags.Bridge), none));
        Assert.Null(StreetGround.Osm(Street(RoadPaving.Setts, cls: RoadClass.Motorway)));
    }

    [Fact]
    public void A_pedestrian_zone_with_no_surface_is_paved_and_an_old_towns_keeps_its_setts()
    {
        var old = StreetGround.OldTownCells(SettlementMap.Uniform(Tile, SettlementClass.OldTown));
        var none = StreetGround.OldTownCells(null);
        Assert.Equal(StreetGround.Ground.Paving, StreetGround.Of(Street(RoadPaving.Unknown, width: 8f, zone: RoadZone.Pedestrian), none));
        Assert.Equal(StreetGround.Ground.Setts, StreetGround.Of(Street(RoadPaving.Unknown, zone: RoadZone.Pedestrian), old));
        Assert.Equal(StreetGround.Ground.Asphalt, StreetGround.Of(Street(RoadPaving.Asphalt, zone: RoadZone.Pedestrian), old));
    }

    [Fact]
    public void A_junctions_cap_takes_its_dominant_arms_osm_ground()
    {
        var cap = new RoadJunction { Class = RoadClass.Minor, Vertices = [438, 0, 498, 444, 0, 498, 444, 0, 504, 438, 0, 504], Indices = [0, 1, 2, 0, 2, 3] };
        var old = StreetGround.OldTownCells(SettlementMap.Uniform(Tile, SettlementClass.OldTown));
        // a wider road's arm says asphalt: not the junction's class, so not its ground
        var arms = new List<RoadSegment> { Street(RoadPaving.Asphalt, cls: RoadClass.Road, x0: 444, x1: 480), Street(RoadPaving.Paving, x0: 400, x1: 439) };
        var arm = StreetGround.ArmGround(cap, arms);
        Assert.Equal(StreetGround.Ground.Paving, arm);
        Assert.Equal(StreetGround.Ground.Paving, StreetGround.Of(cap, old, arm));
        // an older tile's arms say nothing: the old town's setts, as before
        Assert.Null(StreetGround.ArmGround(cap, [Street(RoadPaving.Unknown, x0: 400, x1: 439)]));
        Assert.Equal(StreetGround.Ground.Setts, StreetGround.Of(cap, old));
    }
}
