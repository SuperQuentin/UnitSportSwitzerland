using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Village;
using Xunit;

namespace UnitSport.Tests;

/// <summary>#2297: the sidewalk clutter's rules on S1's kerb slots (docs/notes/world/sidewalk-clutter.md).</summary>
public class StreetClutterTests
{
    private static readonly TileId Tile = new(2600, 1200);

    /// <summary>A straight street along x from 100 to 900 m at z = 500: <paramref name="width"/> m, 3 m sidewalks.</summary>
    private static RoadTile Street(float width = 8, RoadClass cls = RoadClass.Road, int sidewalkDm = 30, bool zebra = false)
    {
        var attrs = new RoadAttributes(Flags: RoadAttrFlags.Urban, WidthCm: (ushort)(width * 100), LanesForward: 1, LanesBackward: 1,
            Left: new RoadSide(SidewalkDm: (byte)sidewalkDm), Right: new RoadSide(SidewalkDm: (byte)sidewalkDm));
        var seg = new RoadSegment
        {
            Class = cls, Surface = RoadSurface.Paved, Width = width,
            Points = [100, 400, 500, 500, 400, 500, 900, 400, 500], Attributes = attrs,
        };
        var tile = new RoadTile { Id = Tile, Segments = [seg], Flags = RoadTileFlags.Network };
        if (zebra)
        {
            // eight yellow bars across the carriageway at x 498-502, each 0.5 m deep
            var v = new List<float>();
            float half = width * 0.5f;
            for (int k = 0; k < 8; k++)
            {
                float z0 = 500 - half + 0.3f + k * (width - 0.6f) / 8f, z1 = z0 + 0.5f;
                v.AddRange([498, 400, z0, 502, 400, z0, 502, 400, z1, 498, 400, z1]);
            }
            tile.Paint.Add(new RoadPaint { Shape = PaintShape.Triangles, Type = PaintType.YellowSolid, Vertices = v.ToArray() });
        }
        return tile;
    }

    private static List<ClutterItem> Place(RoadTile roads, SettlementClass c)
    {
        var map = SettlementMap.Uniform(Tile, c);
        return StreetClutter.Place(KerbSlots.FromTile(roads, map), map, roads);
    }

    // ---- the road as drawn (#3280) ----------------------------------------------------------------------------------------

    private static List<ClutterItem> PlaceOff(RoadTile roads, SettlementClass c, StreetLook look = StreetLook.Swiss)
    {
        var map = SettlementMap.Uniform(Tile, c);
        return StreetClutter.Place(KerbSlots.FromTile(roads, map), map, roads, new RoadSurfaces(roads), look);
    }

    [Fact]
    public void NothingStandsOnTheRoadOrAWhiteCrosswalk()
    {
        // the street's kerb shifted out 4 m on both sides of its second half: a pocket the plain width does not know
        var roads = Street(zebra: true);
        roads.Paint[0] = new RoadPaint { Shape = PaintShape.Triangles, Type = PaintType.WhiteSolid, Vertices = roads.Paint[0].Vertices };
        var s = roads.Segments[0];
        roads.Segments[0] = new RoadSegment
        {
            Class = s.Class, Surface = s.Surface, Width = s.Width, Points = s.Points,
            Attributes = s.Attributes with { Left = s.Attributes.Left with { ShiftEndCm = 400 }, Right = s.Attributes.Right with { ShiftEndCm = 400 } },
        };
        var on = new RoadSurfaces(roads);
        Assert.Equal(1, on.Crosswalks);
        Assert.True(on.OnRoad(890, 507) && on.OnRoad(500, 500) && !on.OnRoad(110, 507));
        Assert.True(on.OnCrosswalk(500, 500) && on.OnCrosswalk(503, 500, 1.5f) && !on.OnCrosswalk(506, 500, 1.5f));
        var items = PlaceOff(roads, SettlementClass.CityResidential);
        Assert.NotEmpty(items);
        Assert.All(items, i => Assert.True(StreetClutter.OffRoad(on, i), $"{i.Kind} at {i.Foot}"));
    }

    [Fact]
    public void OnAPlainStreetTheRoadTakesNothingAway() =>
        Assert.Equal(Place(Street(), SettlementClass.CityCentre), PlaceOff(Street(), SettlementClass.CityCentre));

    [Fact]
    public void NothingStandsAtItsLeafsEdge()
    {
        // the leaf ends at x 600: what road runs just past it only the next leaf knows
        var roads = Street();
        var map = SettlementMap.Uniform(Tile, SettlementClass.CityCentre);
        var items = StreetClutter.Place(KerbSlots.FromTile(roads, map), map, roads, new RoadSurfaces(roads), on: (x, _) => x <= 600);
        Assert.NotEmpty(items);
        Assert.All(items, i => Assert.True(i.Foot.X <= 600 - StreetClutter.EdgeClear + 0.01f, $"{i.Kind} at {i.Foot}"));
    }

    [Fact]
    public void NoRobidogAbroad()
    {
        Assert.True(Count(PlaceOff(Street(), SettlementClass.Suburb), ClutterKind.Robidog) > 0);
        var abroad = PlaceOff(Street(), SettlementClass.Suburb, StreetLook.Ontario);
        Assert.Equal(0, Count(abroad, ClutterKind.Robidog));
        Assert.True(Count(abroad, ClutterKind.CityBin) > 0);
    }

    [Fact]
    public void OntariosPostBoxIsARedOneThatCollides()
    {
        var swiss = PlaceOff(Street(), SettlementClass.CityCentre);
        var ontario = PlaceOff(Street(), SettlementClass.CityCentre, StreetLook.Ontario);
        Assert.All(swiss, i => Assert.Equal(StreetLook.Swiss, i.Look));
        Assert.All(ontario, i => Assert.Equal(StreetLook.Ontario, i.Look));
        Assert.True(Count(ontario, ClutterKind.PostBox) > 0);
        Assert.Equal(ontario, PlaceOff(Street(), SettlementClass.CityCentre, StreetLook.Ontario));

        static (VillagePieces.Geo Mesh, VillagePieces.Geo Faces) Draw(StreetLook look)
        {
            var item = new ClutterItem(ClutterKind.PostBox, Vector3.Zero, Vector3.Back, 7, look);
            var (mesh, faces) = (new VillagePieces.Geo { Collision = false }, new VillagePieces.Geo { Mesh = false });
            StreetClutter.Emit(mesh, item);
            StreetClutter.Emit(faces, item);
            Assert.Equal(StreetClutter.Solid(item), faces.Faces.Count > 0);
            return (mesh, faces);
        }
        static bool Yellow(Color c) => c.R > 0.5f && c.G > 0.5f && c.B < 0.1f;
        var yellow = Draw(StreetLook.Swiss);
        var red = Draw(StreetLook.Ontario);
        Assert.Contains(yellow.Mesh.Colors, Yellow);
        Assert.Empty(yellow.Faces.Faces);
        Assert.DoesNotContain(red.Mesh.Colors, Yellow);
        Assert.NotEmpty(red.Faces.Faces);
        // it stands on the ground, within the foot the plan keeps off the road
        Assert.All(red.Mesh.Vertices, v => Assert.True(MathF.Abs(v.X) <= 0.3f && MathF.Abs(v.Z) <= 0.31f && v.Y < 1.3f, $"{v}"));
    }

    [Fact]
    public void OntarioHasNoZebraBollardsPosterColumnsOrAdPillars()
    {
        // its ladders keep the zebra's paint type (#3336): the Swiss rule must not run at them
        foreach (var c in (ReadOnlySpan<SettlementClass>)[SettlementClass.CityCentre, SettlementClass.CityResidential, SettlementClass.Suburb])
        {
            var swiss = PlaceOff(Street(zebra: true), c);
            var ontario = PlaceOff(Street(zebra: true), c, StreetLook.Ontario);
            Assert.Equal(4, Count(swiss, ClutterKind.Bollard));
            Assert.True(Count(swiss, ClutterKind.AdPillar) > 0);
            Assert.All(ontario, i => Assert.DoesNotContain(i.Kind,
                (ClutterKind[])[ClutterKind.Bollard, ClutterKind.PosterColumn, ClutterKind.AdPillar, ClutterKind.Robidog]));
            // the freed room is not filled up: each kind keeps its own spacing
            foreach (var k in (ClutterKind[])[ClutterKind.Bench, ClutterKind.CityBin, ClutterKind.BikeRack, ClutterKind.Planter, ClutterKind.Cabinet, ClutterKind.PostBox])
                Assert.InRange(Count(ontario, k), Count(swiss, k) - 1, Count(swiss, k) + 2);
        }
    }

    [Fact]
    public void SwissClutterStandsWhereItStoodBefore3336()
    {
        // every kind's count, and every piece's place from x 400 to 600, taken from main before Ontario lost its kinds
        var items = PlaceOff(Street(zebra: true), SettlementClass.CityCentre);
        string counts = string.Join(", ", items.GroupBy(i => i.Kind).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}"));
        string places = string.Join("; ", items.Where(i => i.Foot.X is > 400 and < 600)
            .Select(i => System.FormattableString.Invariant($"{i.Kind} {i.Foot.X:0.0} {i.Foot.Z:0.0}")));
        Assert.Equal("Bench 26, CityBin 40, BikeRack 18, Bollard 4, Planter 14, PosterColumn 6, AdPillar 8, Cabinet 10, PostBox 6", counts);
        Assert.Equal("Bollard 497.5 495.7; Bollard 502.5 495.7; Bollard 502.5 504.4; Bollard 497.5 504.4; PosterColumn 490.0 506.3; PosterColumn 490.0 493.8; " +
            "BikeRack 482.5 504.9; BikeRack 567.5 504.9; BikeRack 482.5 495.1; BikeRack 567.5 495.1; Bench 430.0 506.6; Bench 492.5 506.6; " +
            "Bench 552.5 506.6; Bench 430.0 493.4; Bench 492.5 493.4; Bench 552.5 493.4; Planter 401.5 506.5; Planter 521.5 506.5; " +
            "Planter 401.5 493.6; Planter 521.5 493.6; Cabinet 525.0 506.7; Cabinet 525.0 493.3; PostBox 520.0 506.8; PostBox 520.0 493.3; " +
            "CityBin 403.0 506.7; CityBin 443.0 506.7; CityBin 483.0 506.7; CityBin 523.0 506.7; CityBin 563.0 506.7; CityBin 403.0 493.4; " +
            "CityBin 443.0 493.4; CityBin 483.0 493.4; CityBin 523.0 493.4; CityBin 563.0 493.4", places);
    }

    private static int Count(List<ClutterItem> items, ClutterKind k) => items.Count(i => i.Kind == k);

    [Fact]
    public void DensityFollowsTheClass()
    {
        int centre = Place(Street(), SettlementClass.CityCentre).Count;
        int residential = Place(Street(), SettlementClass.CityResidential).Count;
        int village = Place(Street(), SettlementClass.Village).Count;
        Assert.True(centre > residential && residential > village && village > 0, $"centre {centre}, residential {residential}, village {village}");
        Assert.Empty(Place(Street(), SettlementClass.OpenCountry));
        Assert.Empty(Place(Street(), SettlementClass.Hamlet));
    }

    [Fact]
    public void AMountainVillageGetsOnlyABenchAndABin()
    {
        var items = Place(Street(), SettlementClass.MountainVillage);
        Assert.NotEmpty(items);
        Assert.All(items, i => Assert.Contains(i.Kind, (ClutterKind[])[ClutterKind.Bench, ClutterKind.CityBin]));
    }

    [Fact]
    public void ACityCentreGetsEveryKindOfStreetClutter()
    {
        var items = Place(Street(), SettlementClass.CityCentre);
        foreach (var k in (ClutterKind[])[ClutterKind.Bench, ClutterKind.CityBin, ClutterKind.BikeRack, ClutterKind.Planter,
                     ClutterKind.PosterColumn, ClutterKind.AdPillar, ClutterKind.Cabinet, ClutterKind.PostBox])
            Assert.True(Count(items, k) > 0, $"no {k}");
        Assert.Equal(0, Count(items, ClutterKind.Robidog));   // a residential street's, not a centre's
    }

    [Fact]
    public void AnOldTownLaneGetsNothingButItsWideStreetsAndSquaresDo()
    {
        Assert.Empty(Place(Street(width: 4.5f, cls: RoadClass.Minor), SettlementClass.OldTown));
        Assert.NotEmpty(Place(Street(width: 9f), SettlementClass.OldTown));
        var square = Place(Street(width: 14f, cls: RoadClass.Square, sidewalkDm: 0), SettlementClass.OldTown);
        Assert.NotEmpty(square);
        Assert.All(square, i => Assert.Contains(i.Kind, (ClutterKind[])[ClutterKind.Bench, ClutterKind.CityBin, ClutterKind.Planter]));
    }

    [Fact]
    public void PiecesKeepClearOfEachOtherAndStandOnTheSidewalk()
    {
        var items = Place(Street(), SettlementClass.CityCentre);
        for (int a = 0; a < items.Count; a++)
        {
            // on the sidewalk: between the kerb (4 m) and the buildings' edge (7 m), facing the street
            Assert.InRange(MathF.Abs(items[a].Foot.Z - 500), 4.1f, 7f);
            Assert.True(items[a].Front.Z * (items[a].Foot.Z - 500) < 0, "faces away from the street");
            for (int b = a + 1; b < items.Count; b++)
            {
                float d = new Vector2(items[a].Foot.X - items[b].Foot.X, items[a].Foot.Z - items[b].Foot.Z).Length();
                Assert.True(d >= StreetClutter.Radius(items[a].Kind) + StreetClutter.Radius(items[b].Kind) - 0.6f - 1e-3f,
                    $"{items[a].Kind} and {items[b].Kind} {d:0.00} m apart");
            }
        }
    }

    [Fact]
    public void ABenchStandsAlongAStraightSidewalkWithAMetreClearOfItsEnds()
    {
        var items = Place(Street(), SettlementClass.CityCentre);
        var benches = items.Where(i => i.Kind == ClutterKind.Bench).ToList();
        Assert.NotEmpty(benches);
        foreach (var bench in benches)
        {
            // not across the line's end: the straight stretch reaches past it on both sides
            Assert.InRange(bench.Foot.X, 100 + StreetClutter.BenchStraight, 900 - StreetClutter.BenchStraight);
            // its seat runs along the kerb (x), 1.8 m long; nothing but a zebra's bollard within a metre of it
            foreach (var other in items)
            {
                if (other == bench || other.Kind == ClutterKind.Bollard) continue;
                float along = MathF.Max(MathF.Abs(other.Foot.X - bench.Foot.X) - 0.9f, 0), across = other.Foot.Z - bench.Foot.Z;
                float d = MathF.Sqrt(along * along + across * across);
                Assert.True(d >= 1f - 1e-3f, $"{other.Kind} {d:0.00} m from a bench");
            }
        }
    }

    [Fact]
    public void ABenchKeepsAMetreFromAPropAlreadyThere()
    {
        // a pay machine every 9 m on both sidewalks, on the benches' line: a bench fits between two, its arms a metre clear (#2314)
        var tile = Street();
        var props = new List<RoadPointProp>();
        for (float x = 150; x < 860; x += 9)
            foreach (float z in (ReadOnlySpan<float>)[495f, 505f])
                props.Add(new RoadPointProp(PointPropType.TicketKiosk, 0, 0, x, 0, z, 0, 1.4f));
        tile.PointProps.AddRange(props);
        var benches = Place(tile, SettlementClass.CityCentre).Where(i => i.Kind == ClutterKind.Bench).ToList();
        Assert.NotEmpty(benches);
        foreach (var bench in benches)
            foreach (var p in props)
            {
                float along = MathF.Max(MathF.Abs(p.X - bench.Foot.X) - 0.9f, 0), across = p.Z - bench.Foot.Z;
                float d = MathF.Sqrt(along * along + across * across);
                Assert.True(d >= 1.2f, $"a pay machine's middle {d:0.00} m from a bench's arm");
            }
    }

    [Fact]
    public void EveryPieceButTheBollardsAndRacksStandsNearerTheBackEdgeThanTheKerb()
    {
        // kerbs at z 496 and 504, the sidewalks' far edges at 493 and 507 (#2371): benches, bins, columns against the back
        foreach (var c in (ReadOnlySpan<SettlementClass>)[SettlementClass.CityCentre, SettlementClass.CityResidential, SettlementClass.Village])
        {
            var all = Place(Street(zebra: true), c);
            // bike racks stay in the kerb's strip, as the zebras' bollards do
            foreach (var r in all.Where(i => i.Kind == ClutterKind.BikeRack))
                Assert.True(MathF.Abs(r.Foot.Z - 500) - 4f < 7f - MathF.Abs(r.Foot.Z - 500), $"{c}: a bike rack at the back edge");
            var items = all.Where(i => i.Kind is not (ClutterKind.Bollard or ClutterKind.BikeRack)).ToList();
            Assert.NotEmpty(items);
            foreach (var it in items)
            {
                float across = MathF.Abs(it.Foot.Z - 500), toKerb = across - 4f, toBack = 7f - across;
                Assert.True(toBack < toKerb, $"{c}: a {it.Kind} {toBack:0.00} m from the back edge, {toKerb:0.00} m from the kerb");
                Assert.True(toBack >= 0.2f, $"{c}: a {it.Kind} past the back edge ({toBack:0.00} m)");
                // still facing the street
                Assert.True(it.Front.Z * (it.Foot.Z - 500) < 0, $"{c}: a {it.Kind} facing away from the street");
            }
            Assert.Contains(items, i => i.Kind == ClutterKind.Bench);
        }
    }

    [Fact]
    public void OnAVillageRoadWithoutASidewalkAPieceStandsOnTheVergesOuterSide()
    {
        var items = Place(Street(sidewalkDm: 0), SettlementClass.Village);
        Assert.NotEmpty(items);
        foreach (var it in items)
        {
            float out_ = MathF.Abs(it.Foot.Z - 500) - 4f;
            Assert.True(out_ >= 1.0f, $"a {it.Kind} {out_:0.00} m off the carriageway");
        }
    }

    [Fact]
    public void AGlazedFrontKeepsItsStripFreeOfBackEdgePieces()
    {
        // a 12 m shop front at x 500 on the far side of the north sidewalk (z 493, facing the street, +z)
        var map = SettlementMap.Uniform(Tile, SettlementClass.CityCentre);
        var slots = KerbSlots.FromTile(Street(), map);
        slots.BlockFront(500, 493, 0, 1, 12, StreetClutter.FrontDepth);
        var got = slots.Take(new SlotRequest(SlotKind.Other, 2f) { Radius = 0.3f, FromBack = 0.35f, Walkway = 1.2f, Slide = 0 });
        Assert.Contains(got, s => s.Z < 500);
        foreach (var s in got)
            Assert.False(s.Z < 500 && MathF.Abs(s.X - 500) < 6.5f, $"a piece before the shop front at x {s.X:0.0}");
    }

    [Fact]
    public void AStraightRequestSkipsACorner()
    {
        // an L: along x to 500, then along z; a 2.4 m straight check finds no slot within 2.4 m of the bend
        var attrs = new RoadAttributes(Flags: RoadAttrFlags.Urban, WidthCm: 800, LanesForward: 1, LanesBackward: 1,
            Left: new RoadSide(SidewalkDm: 30), Right: new RoadSide(SidewalkDm: 30));
        var seg = new RoadSegment
        {
            Class = RoadClass.Road, Surface = RoadSurface.Paved, Width = 8,
            Points = [100, 400, 500, 500, 400, 500, 500, 400, 900], Attributes = attrs,
        };
        var tile = new RoadTile { Id = Tile, Segments = [seg], Flags = RoadTileFlags.Network };
        var map = SettlementMap.Uniform(Tile, SettlementClass.CityCentre);
        var slots = KerbSlots.FromTile(tile, map).Take(new SlotRequest(SlotKind.Other, 1.5f) { Radius = 0.3f, Straight = 2.4f, Slide = 0 });
        Assert.NotEmpty(slots);
        foreach (var s in slots)
            Assert.False(MathF.Abs(s.X - 500) < 4f && MathF.Abs(s.Z - 500) < 4f, $"a slot at the bend ({s.X:0.0}, {s.Z:0.0}) out {s.OutX:0.00},{s.OutZ:0.00} kerb {s.KerbX:0.0},{s.KerbZ:0.0} walk {s.SidewalkWidth}");
    }

    [Fact]
    public void AZebraGetsABollardEitherSideOfItsRampAtBothEnds()
    {
        var items = Place(Street(zebra: true), SettlementClass.CityCentre);
        var bollards = items.Where(i => i.Kind == ClutterKind.Bollard).ToList();
        Assert.Equal(4, bollards.Count);
        foreach (var b in bollards)
        {
            Assert.InRange(MathF.Abs(b.Foot.Z - 500), 4.1f, 4.8f);   // just in from the kerb
            Assert.InRange(MathF.Abs(b.Foot.X - 500), 2.3f, 3.0f);   // past the bars' 2 m half width
        }
        // nothing else on the ramp
        Assert.DoesNotContain(items, i => i.Kind != ClutterKind.Bollard && MathF.Abs(i.Foot.X - 500) < 3f);
        Assert.DoesNotContain(Place(Street(zebra: true), SettlementClass.Village), i => i.Kind == ClutterKind.Bollard);
    }

    [Fact]
    public void ThePlanIsDeterministic()
    {
        var a = Place(Street(zebra: true), SettlementClass.CityCentre);
        var b = Place(Street(zebra: true), SettlementClass.CityCentre);
        Assert.Equal(a, b);
    }

    [Fact]
    public void EveryPieceDrawsAndOnlyTheSolidOnesCollide()
    {
        foreach (ClutterKind k in Enum.GetValues<ClutterKind>())
        {
            var mesh = new VillagePieces.Geo { Collision = false };
            StreetClutter.Emit(mesh, new ClutterItem(k, new Vector3(10, 2, 10), Vector3.Back, 7));
            Assert.True(mesh.Indices.Count > 0, $"{k} draws nothing");
            var faces = new VillagePieces.Geo { Mesh = false };
            StreetClutter.Emit(faces, new ClutterItem(k, new Vector3(10, 2, 10), Vector3.Back, 7));
            Assert.Equal(StreetClutter.Solid(k), faces.Faces.Count > 0);
            // every vertex near the foot, none floating far off
            Assert.All(mesh.Vertices, v => Assert.True((v - new Vector3(10, 2, 10)).Length() < 3.2f, $"{k} vertex {v}"));
        }
    }
}
