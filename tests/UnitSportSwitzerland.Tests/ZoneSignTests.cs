using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;
using UnitSport.Tools.RoadGen.Import;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The zone signs (#2523): OSM's zone tags, the road record's zone and limits, and where the signs stand.</summary>
public class ZoneSignTests
{
    [Theory]
    [InlineData("living_street", null, null, null, "20", "20")]
    [InlineData("pedestrian", null, null, null, "", "ped")]
    [InlineData("residential", "CH:30", null, null, "30", "30")]
    [InlineData("tertiary", "CH:30", null, null, "30", "30")]
    [InlineData("residential", null, "CH:zone30", null, "30", "30")]
    [InlineData("residential", "CH:20", null, null, "20", "20")]
    [InlineData("tertiary", null, null, "CH:urban", "50", "50")]
    [InlineData("tertiary", null, "CH:urban", null, "50", "50")]
    // a town street's plain 30 is a zone; a main road's, or one signed alone, is a posted limit
    [InlineData("residential", null, null, null, "30", "30")]
    [InlineData("unclassified", null, null, null, "30", "30")]
    [InlineData("tertiary", null, null, null, "30", "")]
    [InlineData("residential", null, "sign", null, "30", "")]
    [InlineData("residential", null, null, null, "50", "")]
    [InlineData("secondary", null, null, "CH:rural", "80", "")]
    public void OSM_zone_tags_name_the_zone(string highway, string? zoneMaxspeed, string? sourceMaxspeed, string? zoneTraffic, string maxspeed, string zone)
    {
        var t = new Dictionary<string, string> { ["highway"] = highway };
        if (maxspeed != "") t["maxspeed"] = maxspeed;
        if (zoneMaxspeed != null) t["zone:maxspeed"] = zoneMaxspeed;
        if (sourceMaxspeed != null) t["source:maxspeed"] = sourceMaxspeed;
        if (zoneTraffic != null) t["zone:traffic"] = zoneTraffic;
        Assert.Equal(zone, OsmSpeed.Zone(t));
        Assert.Equal(zone switch { "20" => RoadZone.Encounter, "ped" => RoadZone.Pedestrian, "30" => RoadZone.Zone30, "50" => RoadZone.Urban50, _ => RoadZone.None },
            OsmOverlayReader.ZoneOf(zone));
    }

    [Fact]
    public void The_zone_and_limits_survive_the_codec_and_an_older_record_has_none()
    {
        var a = new RoadAttributes(RoadAttrFlags.Urban, OneWay: 1, WidthCm: 600, Zone: RoadZone.Zone30, SpeedForward: 30, SpeedBackward: 30);
        var tile = new RoadTile { Id = new TileId(2500, 1118), Segments = [new RoadSegment { Class = RoadClass.Minor, Width = 6, Points = [0, 0, 0, 10, 0, 0], Attributes = a }] };
        using (var ms = new MemoryStream())
        {
            RoadCodec.Encode(tile, ms);
            ms.Position = 0;
            Assert.Equal(a, RoadCodec.Decode(ms).Segments[0].Attributes);
        }
        // a record from before #2523 (32 bytes, the #120 shifts last): read as no zone, no limits, the rest as it was
        using var rec = new MemoryStream();
        using (var w = new BinaryWriter(rec, System.Text.Encoding.UTF8, leaveOpen: true)) RoadCodec.WriteAttributes(w, a);
        Assert.Equal(RoadAttributes.RecordSize, rec.Length);
        rec.SetLength(RoadAttributes.ShiftRecordSize);
        rec.Position = 0;
        var old = RoadCodec.ReadAttributes(new BinaryReader(rec), RoadAttributes.ShiftRecordSize);
        Assert.Equal(a with { Zone = RoadZone.None, SpeedForward = 0, SpeedBackward = 0 }, old);
    }

    [Fact]
    public void A_side_street_into_a_zone_gets_its_entry_going_in_and_its_end_coming_out()
    {
        var roads = Junction(
            Seg(new(-40, 0), new(0, 0), RoadZone.None, 50),
            Seg(new(0, 0), new(40, 0), RoadZone.None, 50),
            Seg(new(0, 0), new(0, 40), RoadZone.Zone30, 30));   // the side street south, in the zone
        var signs = StreetSignPlan.Zones(roads);
        var entry = Assert.Single(signs, s => s.Kind == StreetSignKind.Zone30);
        var end = Assert.Single(signs, s => s.Kind == StreetSignKind.Zone30End);
        Assert.Equal(2, signs.Count);
        // the entry faces the drivers turning in (going south, +z): it faces north; on their right (west, -x)
        Assert.True(entry.Facing.Z < -0.9f && entry.Foot.X < 0 && entry.Foot.Z > 3);
        // the end faces those coming out (going north): it faces south; on their right (east, +x)
        Assert.True(end.Facing.Z > 0.9f && end.Foot.X > 0 && end.Foot.Z > 3);
    }

    [Fact]
    public void No_sign_stands_where_the_zone_does_not_change_or_a_tile_has_no_zones()
    {
        var same = Junction(
            Seg(new(-40, 0), new(0, 0), RoadZone.Zone30, 30), Seg(new(0, 0), new(40, 0), RoadZone.Zone30, 30), Seg(new(0, 0), new(0, 40), RoadZone.Zone30, 30));
        Assert.Empty(StreetSignPlan.Zones(same));
        var old = Junction(Seg(new(-40, 0), new(0, 0), RoadZone.None, 0), Seg(new(0, 0), new(40, 0), RoadZone.None, 0), Seg(new(0, 0), new(0, 40), RoadZone.None, 0));
        Assert.Empty(StreetSignPlan.Zones(old));
    }

    [Fact]
    public void A_street_OSM_says_nothing_of_neither_calls_for_a_sign_nor_ends_a_zone()
    {
        // a Zone 30 street with an untagged lane off it (no zone, no limit): no entry from the lane, no end into it
        var roads = Junction(
            Seg(new(-40, 0), new(0, 0), RoadZone.Zone30, 30),
            Seg(new(0, 0), new(40, 0), RoadZone.Zone30, 30),
            Seg(new(0, 0), new(0, 40), RoadZone.None, 0));
        Assert.Empty(StreetSignPlan.Zones(roads));
        // and where the zone meets a known 50 road with the lane beside it, the end still stands for the 50 road's way out
        var gate = Junction(
            Seg(new(-40, 0), new(0, 0), RoadZone.Zone30, 30),
            Seg(new(0, 0), new(40, 0), RoadZone.None, 50),
            Seg(new(0, 0), new(0, 40), RoadZone.None, 0));
        var signs = StreetSignPlan.Zones(gate);
        Assert.Single(signs, s => s.Kind == StreetSignKind.Zone30);
        Assert.Single(signs, s => s.Kind == StreetSignKind.Zone30End);
    }

    [Fact]
    public void A_one_way_street_into_a_zone_gets_only_the_entry()
    {
        var roads = Junction(
            Seg(new(-40, 0), new(0, 0), RoadZone.None, 50),
            Seg(new(0, 0), new(40, 0), RoadZone.None, 50),
            Seg(new(0, 0), new(0, 40), RoadZone.Encounter, 20, oneWay: +1));   // traffic leaves the junction south only
        var signs = StreetSignPlan.Zones(roads);
        Assert.Single(signs);
        Assert.Equal(StreetSignKind.Encounter, signs[0].Kind);
    }

    [Fact]
    public void A_zone_starting_where_two_pieces_meet_is_signed_there()
    {
        // no junction: a street whose second piece lies in a Zone 30
        var roads = new RoadTile { Segments = [Seg(new(-40, 0), new(0, 0), RoadZone.None, 50), Seg(new(0, 0), new(40, 0), RoadZone.Zone30, 30)] };
        var signs = StreetSignPlan.Zones(roads);
        Assert.Contains(signs, s => s.Kind == StreetSignKind.Zone30 && s.Facing.X < -0.9f);
        Assert.Contains(signs, s => s.Kind == StreetSignKind.Zone30End && s.Facing.X > 0.9f);
    }

    [Fact]
    public void Going_from_one_zone_into_another_shows_only_the_new_zones_sign()
    {
        var roads = new RoadTile { Segments = [Seg(new(-40, 0), new(0, 0), RoadZone.Zone30, 30), Seg(new(0, 0), new(40, 0), RoadZone.Encounter, 20)] };
        var signs = StreetSignPlan.Zones(roads);
        // eastbound into the Begegnungszone: its sign, no "end of zone 30"; westbound into the Zone 30: its sign, no end of the 20
        Assert.Contains(signs, s => s.Kind == StreetSignKind.Encounter);
        Assert.Contains(signs, s => s.Kind == StreetSignKind.Zone30);
        Assert.DoesNotContain(signs, s => s.Kind is StreetSignKind.Zone30End or StreetSignKind.EncounterEnd);
    }

    [Fact]
    public void The_built_up_areas_50_is_posted_only_coming_from_a_road_out_of_town()
    {
        var entering = new RoadTile { Segments = [Seg(new(-40, 0), new(0, 0), RoadZone.None, 80), Seg(new(0, 0), new(40, 0), RoadZone.Urban50, 50)] };
        var signs = StreetSignPlan.Zones(entering);
        Assert.Contains(signs, s => s.Kind == StreetSignKind.Urban50 && s.Facing.X < -0.9f);
        Assert.Contains(signs, s => s.Kind == StreetSignKind.Urban50End && s.Facing.X > 0.9f);
        // from a street of unknown limit: nothing (an untagged street is not known to be out of town)
        var unknown = new RoadTile { Segments = [Seg(new(-40, 0), new(0, 0), RoadZone.None, 0), Seg(new(0, 0), new(40, 0), RoadZone.Urban50, 50)] };
        Assert.Empty(StreetSignPlan.Zones(unknown));
    }

    // ---- helpers -------------------------------------------------------------------------------------------------

    private static RoadSegment Seg(Vector2 a, Vector2 b, RoadZone zone, byte kmh, sbyte oneWay = 0) => new()
    {
        Class = RoadClass.Minor, Width = 6f, Points = [a.X, 0, a.Y, b.X, 0, b.Y],
        Attributes = new RoadAttributes(Flags: RoadAttrFlags.Urban, OneWay: oneWay, Zone: zone, SpeedForward: kmh, SpeedBackward: kmh),
    };

    private static RoadTile Junction(params RoadSegment[] segs) => new()
    {
        Segments = segs.ToList(),
        Junctions = [new RoadJunction { Vertices = [-3, 0, -3, 3, 0, -3, 3, 0, 3, -3, 0, 3], Indices = [0, 1, 2, 0, 2, 3] }],
    };
}
