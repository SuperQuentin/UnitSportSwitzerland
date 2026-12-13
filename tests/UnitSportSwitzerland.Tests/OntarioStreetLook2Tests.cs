using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Meshing;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Ontario's street look in London (#2242, P6a-2 of #2183): the tile's street names and the blades naming them, the placed
/// furniture's pieces, the OTM's 0.6 m ladder bars, one-way crossovers, and boulevards in the street section.
/// </summary>
public class OntarioStreetLook2Tests
{
    [Fact]
    public void Street_names_round_trip_and_blades_point_into_them()
    {
        var tile = new RoadTile { Id = new TileId(2500, 1123), Segments = new() };
        tile.Names.AddRange(["Richmond St", "King St", "Rue de l'Église"]);
        var flags = OtmSigns.Named(PropFlags.Solid, 2);
        Assert.True((flags & PropFlags.Solid) != 0);
        Assert.Equal(2, OtmSigns.NameIndex(flags));
        Assert.Null(OtmSigns.NameIndex(PropFlags.Solid));
        var blade = new RoadPointProp(PointPropType.OtmSign, (byte)OtmSignKind.StreetName, flags, 1, 2, 3, 0f, 3f);
        tile.PointProps.Add(blade);
        using var ms = new MemoryStream();
        RoadCodec.Encode(tile, ms);
        ms.Position = 0;
        var back = RoadCodec.Decode(ms);
        Assert.Equal(tile.Names, back.Names);
        Assert.Equal("Rue de l'Église", OtmSigns.NameOf(back, Assert.Single(back.PointProps)));
    }

    [Fact]
    public void A_tile_without_names_writes_no_name_section()
    {
        var tile = new RoadTile { Id = new TileId(2500, 1123), Segments = new() };
        using var a = new MemoryStream();
        RoadCodec.Encode(tile, a);
        Assert.DoesNotContain("STNM"u8.ToArray(), Windows(a.ToArray(), 4));
        a.Position = 0;
        Assert.Empty(RoadCodec.Decode(a).Names);
    }

    private static IEnumerable<byte[]> Windows(byte[] b, int n)
    {
        for (int i = 0; i + n <= b.Length; i++) yield return b[i..(i + n)];
    }

    [Fact]
    public void Furniture_pieces_carry_their_wire_bit()
    {
        byte v = (byte)(StreetPieces.WoodPoleLight | StreetPieces.Wired);
        Assert.Equal(StreetPieces.WoodPoleLight, StreetPieces.Piece(v));
        Assert.True(StreetPieces.IsWoodPole(v));
        Assert.True(StreetPieces.IsWired(v));
        Assert.False(StreetPieces.IsWoodPole(StreetPieces.Hydrant));
        Assert.False(StreetPieces.IsWired(StreetPieces.WoodPole));
    }

    [Fact]
    public void Ladder_bars_follow_the_marking_rules()
    {
        // SSV Art. 77: 0.5 / 0.5 m; OTM Book 15 s. 6.2.4.5 Fig. 12: 0.6 / 0.6 m
        Assert.Equal((0.5f, 0.5f), (MarkingRules.Swiss.CrossingBar, MarkingRules.Swiss.CrossingGap));
        Assert.Equal((0.6f, 0.6f), (MarkingRules.Ontario.CrossingBar, MarkingRules.Ontario.CrossingGap));
    }

    [Fact]
    public void A_one_way_crossover_gets_one_full_width_yield_line_and_two_signs()
    {
        // a 10 m one-way road running east (+x: the prop's road direction at heading 0)
        var pxo = new RoadPointProp(PointPropType.Pxo, PxoVariant.TypeD | PxoVariant.OneWayAlong, PropFlags.None, 100, 5, 200, 0f, 10f);
        Assert.True(PxoVariant.IsOneWay(pxo.Variant));
        Assert.True(PxoVariant.Carries(pxo.Variant, 1));
        Assert.False(PxoVariant.Carries(pxo.Variant, -1));
        var t = Assert.Single(PxoMarkings.YieldLines(pxo));
        // west of the crossing (the drivers arrive from there), across both halves of the road
        Assert.True(t.Vertices[0] < 100);
        Assert.True(Math.Sign(t.Vertices[2] - 200) != Math.Sign(t.Vertices[^1] - 200));
        Assert.Equal(2, PxoMarkings.Signs(pxo).Count);
        // two-way: both, as before
        Assert.Equal(2, PxoMarkings.YieldLines(pxo with { Variant = PxoVariant.TypeD }).Count);
    }

    [Fact]
    public void Overhead_signs_only_for_level_1_and_type_B()
    {
        Assert.True(PxoVariant.HasOverhead(PxoVariant.TypeA | PxoVariant.Beacons));
        Assert.True(PxoVariant.HasOverhead(PxoVariant.TypeB | PxoVariant.Beacons));
        Assert.False(PxoVariant.HasOverhead(PxoVariant.TypeC | PxoVariant.Beacons));
        Assert.False(PxoVariant.HasOverhead(PxoVariant.TypeD));
        Assert.Equal((0.60f, 0.75f), OtmSigns.Plate((byte)OtmSignKind.PxoNoPassing));
    }

    [Fact]
    public void A_boulevard_is_grass_at_the_sidewalk_height_before_the_sidewalk()
    {
        var side = new RoadSide(SidewalkDm: 15, KerbCm: 12, VergeDm: 20);
        var p = RoadStreetSection.For(side)!;
        Assert.Equal(3.5f, p.Width, 3);
        Assert.Contains(StreetSurface.Verge, p.Surface);
        Assert.Equal(StreetSurface.Sidewalk, p.Surface[^1]);
        // no sidewalk or no kerb: no boulevard drawn (as before)
        Assert.DoesNotContain(StreetSurface.Verge, RoadStreetSection.For(side with { KerbCm = 0 })!.Surface);
    }
}
