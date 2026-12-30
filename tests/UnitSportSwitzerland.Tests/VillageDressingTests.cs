using Godot;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Village;
using Xunit;
using Settlement = UnitSport.Terrain.Village.Settlement;   // S1 has Terrain.Format.Settlement too (#2252)

namespace UnitSport.Tests;

/// <summary>
/// Village dressing (#2267, Street life S10): the settlement (a vote of S1's classes, #2285), the region, and the plan on a made-up village street: fences
/// along the street with a gate at each door, none where a house stands at the street, nothing in a town, the church's fountain and
/// linden, the same plan every time, and which pieces collide.
/// </summary>
public sealed class VillageDressingTests
{
    private static readonly TileId Tile = new(2550, 1160);

    /// <summary>A 10 x 8 m house with its middle at (x, z) and its door on the +Z side (toward a street south of it).</summary>
    private static (Building B, Plot Fp) House(int index, float x, float z, BuildingKind kind = BuildingKind.House, float w = 10, float d = 8, float h = 8)
    {
        float x0 = x - w / 2, x1 = x + w / 2, z0 = z - d / 2, z1 = z + d / 2;
        var b = new Building
        {
            Kind = kind, MinY = 0, MaxY = h,
            Triangles = [x0, h, z0, x1, h, z0, x1, h, z1, x0, h, z0, x1, h, z1, x0, h, z1],
        };
        // AxisV, the back, is away from the door: AxisU = (-1, 0) makes it -Z
        var fp = new Plot(new Vector2(x, z), new Vector2(-1, 0), w, d, new Vector3(x, 0, z1), new Vector3(0, 0, 1), 1.0f);
        return (b, fp);
    }

    /// <summary>A 6 m street running east-west along z.</summary>
    private static RoadTile Street(float z) => new()
    {
        Id = Tile,
        Segments = [new RoadSegment { Class = RoadClass.Minor, Surface = RoadSurface.Paved, Width = 6f, Points = [0, 0, z, 1000, 0, z] }],
    };

    private static VillagePlan.VillageInput Input(List<(Building B, Plot Fp)> houses, RoadTile roads, DressRegion region = DressRegion.Plateau) =>
        new(Tile, new BuildingTile { Id = Tile, Buildings = houses.Select(h => h.B).ToList() }, houses.Select(h => (Plot?)h.Fp).ToList(),
            roads, _ => 0f, "VD", region);

    /// <summary>Fourteen houses 20 m apart, their doors 8 m from a street's edge: a village.</summary>
    private static List<(Building B, Plot Fp)> Row(float doorToEdge = 8f)
    {
        var list = new List<(Building, Plot)>();
        float street = 500f, houseZ = street - 3f - doorToEdge - 4f;
        for (int i = 0; i < 14; i++) list.Add(House(i, 300 + i * 20, houseZ));
        return list;
    }

    private static readonly DressKind[] Fronts = [DressKind.Hedge, DressKind.PicketFence, DressKind.RailFence, DressKind.StoneWall, DressKind.WallFence];

    [Fact]
    public void ATractorIsParkedOnlyOnGentleGround()
    {
        // #2532: fourteen barns, their doors 14 m from the street, so the yard in front of each has room for a tractor
        var barns = new List<(Building, Plot)>();
        for (int i = 0; i < 14; i++) barns.Add(House(i, 300 + i * 30, 500f - 3f - 14f - 4f, BuildingKind.Agricultural, 14, 8, 9));
        var tile = new BuildingTile { Id = Tile, Buildings = barns.Select(h => h.Item1).ToList() };
        VillagePlan.VillageInput On(Func<Vector2, float> ground) =>
            new(Tile, tile, barns.Select(h => (Plot?)h.Item2).ToList(), Street(500), ground, "VD", DressRegion.Plateau) { FarmsOnly = true };
        int level = VillagePlan.Plan(On(_ => 0f)).Count(i => i.Kind == DressKind.Tractor);
        Assert.True(level > 0, "no tractor on level yards");
        // the same yards on a 30 % bank falling toward the street: none
        Assert.Equal(0, VillagePlan.Plan(On(p => p.Y * -0.3f)).Count(i => i.Kind == DressKind.Tractor));
        // a 10 % slope keeps them
        Assert.Equal(level, VillagePlan.Plan(On(p => p.Y * -0.1f)).Count(i => i.Kind == DressKind.Tractor));
    }

    [Fact]
    public void AVillageStreetGetsFencesWithAGateAtEachDoor()
    {
        var houses = Row();
        var items = VillagePlan.Plan(Input(houses, Street(500)));
        var gates = items.Where(i => i.Kind == DressKind.GatePosts).ToList();
        var all = items.Where(i => Fronts.Contains(i.Kind)).ToList();
        // a run stopping in the grass turns in to its house (#2570): those pieces stand between the house's front (z 489) and the line
        Assert.All(all, f => Assert.InRange(f.At.Y, 489f, 496.5f));
        var fences = all.Where(f => f.At.Y > 494.5f).ToList();
        Assert.NotEmpty(fences);
        // the fence line stands about 1.6 m off the carriageway's edge (z 497): between the house's front and the street
        // a gate at each fenced house's door, and no fence piece across it
        foreach (var g in gates)
        {
            Assert.Contains(houses, h => Math.Abs(h.Fp.DoorAt.X - g.At.X) < 0.01f);
            Assert.DoesNotContain(fences, f => Math.Abs(f.At.X - g.At.X) < VillagePlan.Gate * 0.5f + f.Length * 0.5f - 0.01f);
        }
        // regional variety: more than one kind of frontage on fourteen houses
        Assert.True(fences.Select(f => f.Kind).Distinct().Count() > 1);
    }

    [Fact]
    public void AHousesFrontFenceHasAGateForEveryDoorBehindIt()
    {
        // each house a second door 5 m beside its main one (#3267): the fence of the main door ran across it
        var houses = Row();
        var doors = houses.SelectMany((h, i) => new[] { 0f, 5f }.Select(x =>
            new EdgeDoor(i, new Vector2(h.Fp.DoorAt.X + x, h.Fp.DoorAt.Z), new Vector2(0, 1), 0, 1.0f, Vehicle: false, Main: x == 0, Linked: false))).ToList();
        var items = VillagePlan.Plan(Input(houses, Street(500)) with { Doors = doors, Edges = false });
        var fences = items.Where(i => Fronts.Contains(i.Kind)).ToList();
        Assert.NotEmpty(fences);
        foreach (var d in doors)
            Assert.DoesNotContain(fences, f => Math.Abs(f.At.X - d.At.X) < VillagePlan.Gate * 0.5f + f.Length * 0.5f - 0.01f);
        Assert.Contains(items, g => g.Kind == DressKind.GatePosts && doors.Any(d => !d.Main && Math.Abs(d.At.X - g.At.X) < 0.01f));
        // a door across the road opens none
        var far = doors.Select(d => d with { At = new Vector2(d.At.X + 2.5f, 511f), Out = new Vector2(0, -1) }).ToList();
        Assert.Equal(VillagePlan.Plan(Input(houses, Street(500)) with { Edges = false }).Count(i => i.Kind == DressKind.GatePosts),
            VillagePlan.Plan(Input(houses, Street(500)) with { Doors = far, Edges = false }).Count(i => i.Kind == DressKind.GatePosts));
    }

    [Fact]
    public void OnABankFencesStepWithTheGroundAndAreLeftOutWhereItIsTooSteep()
    {
        // #3094: the same village street on ground rising along it (east), so each frontage runs up a slope
        var houses = Row();
        VillagePlan.VillageInput On(float grade) =>
            new(Tile, new BuildingTile { Id = Tile, Buildings = houses.Select(h => h.B).ToList() }, houses.Select(h => (Plot?)h.Fp).ToList(),
                Street(500), p => p.X * grade, "VD", DressRegion.Plateau);
        // the frontage line (z above 494.5) runs east-west: a piece's ends are its middle -+ half its length along x
        List<DressItem> Line(float grade) => VillagePlan.Plan(On(grade)).Where(i => Fronts.Contains(i.Kind) && i.At.Y > 494.5f).ToList();
        int level = Line(0f).Count;
        Assert.True(level > 0);
        // 30 %: every piece's ends are within its posts' sink of the ground it stands on, so pieces are shorter and there are more
        var slope = Line(0.3f);
        Assert.NotEmpty(slope);
        Assert.All(slope, f => Assert.True(f.Length * 0.5f * 0.3f <= VillagePlan.StepMax + 1e-4f, $"{f.Kind} {f.Length:F2} m long on 30 %"));
        Assert.All(slope, f => Assert.Equal(f.At.X * 0.3f, f.Y, 3));
        Assert.True(slope.Count > level);
        // 70 %, steeper than a fence can step: none along the street
        Assert.Empty(Line(0.7f));
        // 10 %: as on level ground, a 2.5 m piece's ends are 12.5 cm off
        Assert.Equal(level, Line(0.1f).Count);
        // a bank across the frontage (the ground falling toward the street, 70 %): 35 cm off half a metre out, none
        VillagePlan.VillageInput Across(float grade) =>
            new(Tile, new BuildingTile { Id = Tile, Buildings = houses.Select(h => h.B).ToList() }, houses.Select(h => (Plot?)h.Fp).ToList(),
                Street(500), p => -p.Y * grade, "VD", DressRegion.Plateau);
        Assert.Empty(VillagePlan.Plan(Across(0.7f)).Where(i => Fronts.Contains(i.Kind) && i.At.Y > 494.5f));
        Assert.Equal(level, VillagePlan.Plan(Across(0.2f)).Count(i => Fronts.Contains(i.Kind) && i.At.Y > 494.5f));
    }

    [Fact]
    public void AFrontageStopsHalfwayToTheNextHouse()
    {
        var houses = Row();
        var items = VillagePlan.Plan(Input(houses, Street(500)));
        foreach (var f in items.Where(i => Fronts.Contains(i.Kind)))
        {
            // the piece's house is the nearest one; its ends lie within that house's plot (10 m each way of its middle)
            var owner = houses.MinBy(h => Math.Abs(h.Fp.Center.X - f.At.X));
            if (owner == houses[0] || owner == houses[^1]) continue;   // the row's ends have no neighbour outside: 14 m
            Assert.InRange(f.At.X - f.Length / 2, owner.Fp.Center.X - 10.3f, owner.Fp.Center.X + 10.3f);
            Assert.InRange(f.At.X + f.Length / 2, owner.Fp.Center.X - 10.3f, owner.Fp.Center.X + 10.3f);
        }
    }

    [Fact]
    public void AFenceStandsOffTheLanesOfAStreetThatWidensAndOffAJunction()
    {
        // #3357: the same street, its piece in transition: 3.5 m more on the houses' side (the left, drawn east), the edge at z 493.5
        var plain = Street(500).Segments[0];
        var widening = new RoadSegment
        {
            Class = plain.Class, Surface = plain.Surface, Width = plain.Width, Points = plain.Points,
            Attributes = new RoadAttributes(Flags: RoadAttrFlags.InTransition),
        };
        RoadTransitionStrip Lane(int id, float w) => new() { Kind = StripKind.CarLane, Id = id, Widths = [w, w] };
        var wide = new RoadTile
        {
            Id = Tile, Segments = [widening],
            Transitions = [new RoadTransition { Segment = widening, Stations = [0, 1000], Centre = [0, 0], Anchor = 2, Strips = [Lane(1, 3.5f), Lane(2, 3f), Lane(3, 3f)] }],
        };
        var houses = Row(doorToEdge: 12f);
        var fences = VillagePlan.Plan(Input(houses, wide)).Where(i => Fronts.Contains(i.Kind)).ToList();
        Assert.NotEmpty(fences);
        Assert.All(fences, f => Assert.True(f.At.Y < 493.5f - 1f, $"{f.Kind} at {f.At}"));
        // a junction's surface before three of the houses (x 330-390, up to z 490): no piece on it
        var core = new RoadTile
        {
            Id = Tile, Segments = [plain],
            Junctions = [new RoadJunction { Class = RoadClass.Minor, Vertices = [330, 0, 490, 390, 0, 490, 390, 0, 510, 330, 0, 510], Indices = [0, 1, 2, 0, 2, 3] }],
        };
        var round = VillagePlan.Plan(Input(houses, core)).Where(i => Fronts.Contains(i.Kind)).ToList();
        Assert.NotEmpty(round);
        Assert.DoesNotContain(round, f => f.At.X > 330 && f.At.X < 390 && f.At.Y > 490);
    }

    [Fact]
    public void AHouseAtTheStreetHasNoFence()
    {
        var items = VillagePlan.Plan(Input(Row(doorToEdge: 1.5f), Street(500)));
        Assert.DoesNotContain(items, i => Fronts.Contains(i.Kind) || i.Kind == DressKind.GatePosts);
    }

    [Fact]
    public void ATownIsLeftAlone()
    {
        // houses among four-storey blocks of flats 26 m apart: S1 classes it a city centre, so the dressing lays nothing
        var list = new List<(Building, Plot)>();
        for (int i = 0; i < 16; i++)
            for (int j = 0; j < 16; j++)
            {
                bool flats = (i + j) % 4 != 0;
                list.Add(House(list.Count, 300 + i * 26, 300 + j * 26, flats ? BuildingKind.Apartment : BuildingKind.House, w: 20, d: 14, h: flats ? 16 : 8));
            }
        var input = Input(list, Street(500));
        Assert.Equal(Settlement.Town, VillageSense.Of(SettlementMap.For(input.Tile, Tile), new Vector2(500, 500)));
        Assert.Empty(VillagePlan.Plan(input));
    }

    [Fact]
    public void TheSettlementIsAVoteOfS1sClasses()
    {
        var at = new Vector2(500, 500);
        Assert.Equal(Settlement.Town, VillageSense.Of(SettlementMap.Uniform(Tile, SettlementClass.CityResidential), at));
        Assert.Equal(Settlement.Town, VillageSense.Of(SettlementMap.Uniform(Tile, SettlementClass.OldTown), at));
        // a suburb's villas have the gardens and fences: dressed as a village
        Assert.Equal(Settlement.Village, VillageSense.Of(SettlementMap.Uniform(Tile, SettlementClass.Suburb), at));
        Assert.Equal(Settlement.Village, VillageSense.Of(SettlementMap.Uniform(Tile, SettlementClass.MountainVillage), at));
        Assert.Equal(Settlement.Open, VillageSense.Of(SettlementMap.Uniform(Tile, SettlementClass.Hamlet), at));
        Assert.Equal(Settlement.Open, VillageSense.Of(SettlementMap.Uniform(Tile, SettlementClass.OpenCountry), at));

        // a village with a block of flats in it (two residential cells) stays a village round it
        var cells = new SettlementClass[SettlementMap.Side * SettlementMap.Side];
        Array.Fill(cells, SettlementClass.Village);
        cells[20 * SettlementMap.Side + 20] = cells[20 * SettlementMap.Side + 21] = SettlementClass.CityResidential;
        Assert.Equal(Settlement.Village, VillageSense.Of(SettlementMap.FromCells(Tile, cells), new Vector2(20 * 25 + 12, 20 * 25 + 12)));

        // a house in a hamlet-classed cell at a village's edge is still the village's: no flip house by house
        Array.Fill(cells, SettlementClass.OpenCountry);
        for (int r = 10; r < 30; r++)
            for (int c = 10; c < 20; c++) cells[r * SettlementMap.Side + c] = SettlementClass.Village;
        for (int r = 10; r < 30; r++) cells[r * SettlementMap.Side + 20] = SettlementClass.Hamlet;
        Assert.Equal(Settlement.Village, VillageSense.Of(SettlementMap.FromCells(Tile, cells), new Vector2(20 * 25 + 12, 15 * 25 + 12)));
    }

    [Fact]
    public void AVillageChurchGetsAFountainAndALinden()
    {
        // a longer village street (twenty houses), the church in its middle at x 500 north of the street, its door 16 m from the
        // street's edge: room for a square
        var houses = new List<(Building B, Plot Fp)>();
        for (int i = 0; i < 21; i++)
            if (i is < 9 or > 11) houses.Add(House(houses.Count, 300 + i * 20, 485));
        houses.Add(House(houses.Count, 500, 470, BuildingKind.Sacral, w: 12, d: 20));
        var items = VillagePlan.Plan(Input(houses, Street(500)));
        var fountain = Assert.Single(items, i => i.Kind == DressKind.Fountain);
        Assert.Single(items, i => i.Kind == DressKind.Linden);
        // in front of the door, clear of the carriageway (edge at z 497)
        Assert.InRange(fountain.At.Y, 485f, 494f);
        Assert.InRange(fountain.At.X, 490f, 510f);
    }

    [Fact]
    public void ThePlanIsTheSameEveryTime()
    {
        var a = VillagePlan.Plan(Input(Row(), Street(500)));
        var b = VillagePlan.Plan(Input(Row(), Street(500)));
        Assert.Equal(a, b);
        Assert.NotEmpty(a);
    }

    [Fact]
    public void ValaisHasNoPicketsOrRailingWalls()
    {
        for (float u = 0; u < 1; u += 0.01f)
        {
            Assert.NotEqual(DressKind.PicketFence, VillagePlan.FrontKind(DressRegion.Valais, u));
            Assert.NotEqual(DressKind.WallFence, VillagePlan.FrontKind(DressRegion.Valais, u));
            Assert.NotEqual(DressKind.WallFence, VillagePlan.FrontKind(DressRegion.Jura, u));
        }
        Assert.True(VillagePlan.WoodShare(DressRegion.Valais) > VillagePlan.WoodShare(DressRegion.Plateau));
    }

    [Fact]
    public void RegionsFollowTheCantons()
    {
        Assert.Equal(DressRegion.Valais, VillageSense.RegionOf("VS", new TileId(2583, 1113), 480));    // Riddes
        Assert.Equal(DressRegion.Plateau, VillageSense.RegionOf("VD", new TileId(2538, 1152), 500));   // Lausanne
        Assert.Equal(DressRegion.Jura, VillageSense.RegionOf("NE", new TileId(2553, 1216), 1000));     // La Chaux-de-Fonds
        Assert.Equal(DressRegion.Jura, VillageSense.RegionOf("VD", new TileId(2510, 1165), 1000));     // the Vallée de Joux (high)
        Assert.Equal(DressRegion.Plateau, VillageSense.RegionOf("VD", new TileId(2539, 1181), 435));   // Yverdon's plain (low)
        Assert.Equal(DressRegion.Plateau, VillageSense.RegionOf("FR", new TileId(2578, 1184), 600));   // Fribourg
        Assert.Equal(DressRegion.Plateau, VillageSense.RegionOf(null, new TileId(2500, 1100), 400));   // abroad
    }

    [Fact]
    public void SolidPiecesCollideAndGardenOnesDoNot()
    {
        int Faces(DressKind k, float len = 2.5f)
        {
            var g = new VillagePieces.Geo { Mesh = false };
            VillagePieces.Emit(g, new DressItem(k, new Vector2(10, 10), 0, 0, len), "VD");
            return g.Faces.Count;
        }
        foreach (var k in (DressKind[])[.. Fronts, DressKind.Woodpile, DressKind.Fountain, DressKind.HayBales, DressKind.GatePosts, DressKind.Bench])
            Assert.True(Faces(k, k == DressKind.HayBales ? 4 : 2.5f) > 0, $"{k} should collide");
        Assert.True(Faces(DressKind.Letterbox) > 0, "Letterbox should collide");
        foreach (var k in (DressKind[])[DressKind.VegetablePatch, DressKind.Flag, DressKind.Drive])
            Assert.Equal(0, Faces(k));
    }

    [Fact]
    public void EveryPieceDrawsSomething()
    {
        foreach (var k in Enum.GetValues<DressKind>().Where(k => k != DressKind.Tractor))
        {
            var g = new VillagePieces.Geo { Collision = false };
            VillagePieces.Emit(g, new DressItem(k, Vector2.Zero, 0, 0, k == DressKind.HayBales ? 4 : 2.5f), "VS");
            Assert.True(g.Indices.Count > 0, $"{k} draws nothing");
            Assert.All(g.Colors, c => Assert.Equal(0f, c.A));
        }
    }

    // ---- the plot edges along the streets (#2461) -----------------------------------------------------------------------------

    /// <summary>Fourteen houses 20 m apart along a street at z 500, their doors on the back, away from it: S10 gives them no frontage.</summary>
    private static List<(Building B, Plot Fp)> BackDoors(float z = 485f, BuildingKind kind = BuildingKind.House, float w = 10, float d = 8)
    {
        var list = new List<(Building B, Plot Fp)>();
        for (int i = 0; i < 14; i++)
        {
            var (b, fp) = House(i, 300 + i * 20, z, kind, w, d);
            list.Add((b, fp with { DoorAt = new Vector3(fp.Center.X, 0, z - d / 2), DoorOut = new Vector3(0, 0, -1), AxisU = new Vector2(1, 0) }));
        }
        return list;
    }

    private static List<DressItem> Edged(List<(Building B, Plot Fp)> houses, RoadTile roads, List<EdgeDoor>? doors = null,
        DressRegion region = DressRegion.Plateau) =>
        VillagePlan.Plan(Input(houses, roads, region) with { Doors = doors ?? [] });

    [Fact]
    public void HousesWithTheirDoorsOffTheStreetStillGetPlotEdges()
    {
        var houses = BackDoors();
        var items = Edged(houses, Street(500));
        // the returns to the houses (#2570) aside: they stand between the line and the houses' fronts (z 489)
        Assert.All(items.Where(i => Fronts.Contains(i.Kind)), f => Assert.InRange(f.At.Y, 489f, 495.6f));
        var fences = items.Where(i => Fronts.Contains(i.Kind) && i.At.Y > 495f).ToList();
        Assert.NotEmpty(fences);
        // on the street's north side, 1.6 m off its edge (z 497), facing it
        Assert.All(fences, f => Assert.InRange(f.At.Y, 495.2f, 495.6f));
        // most of the row's frontage is edged: the plots without one are the region's 10 % with none
        float edged = fences.Sum(f => f.Length);
        Assert.True(edged > 0.6f * 14 * 20, $"only {edged:F0} m edged");
        // each piece is its own plot's kind: the nearest house's
        Assert.Equal(fences.Count, fences.Select(f => (f.Kind, f.Variant, Owner: houses.MinBy(h => Math.Abs(h.Fp.Center.X - f.At.X)))).Count());
    }

    [Fact]
    public void AHouseSetBackStillOwnsItsEdgeWithHousesNearerAcrossTheStreet()
    {
        // the row set back 22 m from the street's middle; a row across it, whose middles are nearer the north side's fence line
        var houses = BackDoors(478f);
        for (int i = 0; i < 14; i++) houses.Add(House(14 + i, 300 + i * 20, 508f));
        // the line's pieces (not the returns to the houses, #2570)
        var north = Edged(houses, Street(500)).Where(i => Fronts.Contains(i.Kind) && i.At.Y is < 500 and > 495f).ToList();
        Assert.All(north, f => Assert.InRange(f.At.Y, 495.2f, 495.6f));
        float edged = north.Sum(f => f.Length);
        Assert.True(edged > 0.6f * 14 * 20, $"only {edged:F0} m edged on the north side");
    }

    [Fact]
    public void AStreetDrawnInShortPiecesGetsAWholeEdgeNotADashedOne()
    {
        // a bend's polyline is many short pieces: the same street at z 500 in 1.5 m pieces
        var points = new List<float>();
        for (float x = 0; x <= 1000; x += 1.5f) points.AddRange([x, 0, 500]);
        var roads = new RoadTile
        {
            Id = Tile,
            Segments = [new RoadSegment { Class = RoadClass.Minor, Surface = RoadSurface.Paved, Width = 6f, Points = points.ToArray() }],
        };
        var fences = Edged(BackDoors(), roads).Where(i => Fronts.Contains(i.Kind)).ToList();
        float edged = fences.Sum(f => f.Length);
        Assert.True(edged > 0.6f * 14 * 20, $"only {edged:F0} m edged");
    }

    [Fact]
    public void AnUnmatchedBuildingOfAHousesSizeGetsAnEdgeAHallDoesNot()
    {
        float House(List<(Building B, Plot Fp)> row) => Edged(row, Street(500)).Where(i => Fronts.Contains(i.Kind)).Sum(i => i.Length);
        Assert.True(House(BackDoors(kind: BuildingKind.Other)) > 0.6f * 14 * 20);
        Assert.Equal(0f, House(BackDoors(476f, BuildingKind.Other, w: 19, d: 24)));
    }

    [Fact]
    public void PlotEdgesLeaveAGateAndADriveAtEachDoor()
    {
        var houses = BackDoors();
        // a garage's door and a front door, both facing the street
        var doors = new List<EdgeDoor>
        {
            new(3, new Vector2(363, 489), new Vector2(0, 1), 0, 2.5f, Vehicle: true, Main: false, Linked: false),
            new(6, new Vector2(420, 489), new Vector2(0, 1), 0, 1.0f, Vehicle: false, Main: true, Linked: false),
        };
        var items = Edged(houses, Street(500), doors);
        var fences = items.Where(i => Fronts.Contains(i.Kind)).ToList();
        foreach (var (x, gap) in new[] { (363f, VillagePlan.YardGate), (420f, VillagePlan.Gate) })
            Assert.DoesNotContain(fences, f => Math.Abs(f.At.X - x) < gap * 0.5f + f.Length * 0.5f - 0.05f);
        // gate posts at both gaps, square to the street
        foreach (float x in (float[])[363f, 420f])
            Assert.Contains(items, g => g.Kind == DressKind.GatePosts && Math.Abs(g.At.X - x) < 0.01f);
        // the drive runs from the garage to the street's edge; the front door's path likewise, narrower
        var drives = items.Where(i => i.Kind == DressKind.Drive).ToList();
        Assert.Contains(drives, d => Math.Abs(d.At.X - 363) < 0.01f && (d.Variant & 4095) == (int)(VillagePlan.DriveWidth * 100));
        Assert.Contains(drives, d => Math.Abs(d.At.X - 420) < 0.01f && (d.Variant & 4095) == (int)(VillagePlan.PathWidth * 100));
        Assert.All(drives, d => Assert.InRange(d.At.Y, 489f, 497f));
        // a linked garage (#558) keeps its own link: no drive
        doors[0] = doors[0] with { Linked = true };
        Assert.DoesNotContain(Edged(houses, Street(500), doors), d => d.Kind == DressKind.Drive && Math.Abs(d.At.X - 363) < 0.01f);
    }

    [Fact]
    public void PlotEdgesDoNotDoubleS10sFrontage()
    {
        // houses facing the street: S10 lays their frontage; the edges add nothing over it
        var items = Edged(Row(), Street(500));
        // the line's pieces (the returns to the houses, #2570, run across it)
        var fences = items.Where(i => Fronts.Contains(i.Kind) && i.At.Y > 494.5f).OrderBy(f => f.At.X).ToList();
        for (int k = 1; k < fences.Count; k++)
        {
            float gap = (fences[k].At.X - fences[k].Length / 2) - (fences[k - 1].At.X + fences[k - 1].Length / 2);
            Assert.True(gap > -0.3f, $"pieces overlap at x {fences[k].At.X:F1}");
        }
    }

    [Fact]
    public void AStreetThroughFieldsGetsNoEdges()
    {
        // one house far off the street: no plot reaches it
        var far = new List<(Building B, Plot Fp)> { House(0, 500, 440) };
        Assert.DoesNotContain(Edged(far, Street(500)), i => Fronts.Contains(i.Kind));
    }

    // ---- every door reaches its street (#2570) ---------------------------------------------------------------------------------

    [Fact]
    public void ASideDoorGetsAPathToTheStreetThroughTheEdge()
    {
        var houses = BackDoors();
        // a side door on house 3's east wall (x 365), 1.5 m from its front corner, opening east; its street lies south, to its side
        var doors = new List<EdgeDoor> { new(3, new Vector2(365, 487.5f), new Vector2(1, 0), 0, 1.0f, Vehicle: false, Main: false, Linked: false) };
        var items = Edged(houses, Street(500), doors);
        var path = items.Where(i => i.Building == 3 && i.Kind is DressKind.Drive or DressKind.Steps).ToList();
        Assert.NotEmpty(path);
        Assert.All(path, p => Assert.Equal((int)(VillagePlan.PathWidth * 100), p.Variant & 4095));
        // it leaves the door square first (#2570 review: never sideways along the wall from beside the stoop): a landing east,
        // drawn over the turn
        var landing = path.Where(p => (p.Variant & VillagePlan.DriveOver) != 0).ToList();
        Assert.NotEmpty(landing);
        Assert.All(landing, p => Assert.InRange(p.At.Y, 487.4f, 487.6f));
        Assert.InRange(landing.Max(p => p.At.X + p.Length * 0.5f), 367.9f, 368.1f);
        // then south from its end (x 367.4) to the street's edge (z 497)
        var run = path.Except(landing).ToList();
        Assert.All(run, p => Assert.InRange(p.At.X, 367.3f, 367.5f));
        Assert.InRange(run.Sum(p => p.Length), 7.5f, 10f);
        // the plot edge leaves it a gate
        Assert.DoesNotContain(items, f => Fronts.Contains(f.Kind) && f.At.Y > 494 && Math.Abs(f.At.X - 367.4f) < f.Length * 0.5f + 0.3f);
    }

    [Fact]
    public void ADoorFacingItsStreetGoesStraightToIt()
    {
        var houses = BackDoors();
        // a back house's side door facing the street (south), 1 m off the wall line: the way runs straight out, not to the nearest edge
        var doors = new List<EdgeDoor> { new(3, new Vector2(363, 489), new Vector2(0, 1), 0, 1.0f, Vehicle: false, Main: false, Linked: false) };
        var path = Edged(houses, Street(500), doors).Where(i => i.Building == 3 && i.Kind is DressKind.Drive or DressKind.Steps).ToList();
        Assert.NotEmpty(path);
        Assert.All(path, p => Assert.Equal(363f, p.At.X, 2));
        Assert.DoesNotContain(path, p => (p.Variant & VillagePlan.DriveOver) != 0);
    }

    [Fact]
    public void APathLiesOnTheGroundAndAForecourtIsLevelWithAStoneKerb()
    {
        // ground falling 10 % across and curving along (#2570 review: no flat slab standing on its high side)
        float Ground(Vector2 p) => (p.X - 100f) * 0.1f + 0.05f * (p.Y - 100f) * (p.Y - 100f);
        var at = new Vector2(100, 100);
        // a path: every corner of its top a few centimetres over the ground under it
        var g = new VillagePieces.Geo { Collision = false, Ground = Ground };
        VillagePieces.Emit(g, new DressItem(DressKind.Drive, at, Ground(at), 0.3f, 4f, VillagePlan.DriveVariant(VillagePlan.PathWidth, 0f, false)), "VS");
        Assert.NotEmpty(g.Vertices);
        Assert.All(g.Vertices, v => Assert.InRange(v.Y - Ground(new Vector2(v.X, v.Z)), -0.25f, 0.06f));
        Assert.Contains(g.Vertices, v => MathF.Abs(v.Y - Ground(new Vector2(v.X, v.Z)) - 0.05f) < 0.01f);
        // a forecourt: one level top over the highest ground under it, its kerb reaching into the ground on its low side
        var f = new VillagePieces.Geo { Collision = false, Ground = Ground };
        VillagePieces.Emit(f, new DressItem(DressKind.Drive, at, Ground(at), 0.3f, VillagePlan.ForecourtWidth,
            VillagePlan.DriveVariant(VillagePlan.ForecourtDepth, 0f, true) | VillagePlan.DriveOver), "VS");
        float top = f.Vertices.Max(v => v.Y);
        Assert.All(f.Vertices.Where(v => v.Y > top - 1e-3f), v => Assert.True(v.Y >= Ground(new Vector2(v.X, v.Z)) + 0.069f));
        Assert.All(f.Vertices.Take(4), v => Assert.Equal(top, v.Y, 3));   // the top quad, level
        Assert.All(f.Vertices.Where(v => v.Y < top - 1e-3f), v => Assert.True(v.Y <= Ground(new Vector2(v.X, v.Z)) - 0.09f, $"a kerb's foot at {v} stands over the ground"));
    }

    [Fact]
    public void ADoorsStepsStayOverABankFallingAcrossThem()
    {
        var houses = BackDoors();
        var doors = new List<EdgeDoor> { new(3, new Vector2(363, 489), new Vector2(0, 1), 0, 1.0f, Vehicle: false, Main: false, Linked: false) };
        // the ground rises 35 % toward the street and falls 25 % across the flight
        float Ground(Vector2 p) => (p.Y - 489f) * 0.35f - (p.X - 363f) * 0.25f;
        var input = Input(houses, Street(500)) with { Doors = doors, Ground = Ground };
        var steps = VillagePlan.Plan(input).Where(i => i.Building == 3 && i.Kind == DressKind.Steps).ToList();
        Assert.NotEmpty(steps);
        // each flight's foot is the highest ground across its lower end (its west side), so its ramp is not under the bank
        foreach (var s in steps)
        {
            float low = s.At.Y - s.Length * 0.5f;
            Assert.True(s.Y >= Ground(new Vector2(363f - VillagePlan.PathWidth * 0.5f, low)) - 0.02f, $"flight at z {s.At.Y:F1} starts under the bank");
        }
        // drawn on that ground, every tread's top stands over the ground at its corners
        var g = new VillagePieces.Geo { Collision = false, Ground = Ground };
        VillagePieces.Emit(g, steps[0], "VS");
        Assert.NotEmpty(g.Vertices);
        // the highest vertex at each corner is a tread's
        foreach (var top in g.Vertices.GroupBy(v => (MathF.Round(v.X * 100), MathF.Round(v.Z * 100))).Select(c => c.MaxBy(v => v.Y)))
            Assert.True(top.Y >= Ground(new Vector2(top.X, top.Z)) + 0.02f, $"a tread at {top} is in the bank");
    }

    [Fact]
    public void AHousesMainDoorGetsAForecourtAndItsPathGoesOnFromIt()
    {
        var houses = BackDoors();
        var doors = new List<EdgeDoor> { new(6, new Vector2(420, 489), new Vector2(0, 1), 0, 1.0f, Vehicle: false, Main: true, Linked: false) };
        var ways = Edged(houses, Street(500), doors).Where(i => i.Building == 6 && i.Kind == DressKind.Drive).ToList();
        // the forecourt: 4 m along the facade, 2.2 m out from it, before the door
        var court = Assert.Single(ways, w => (w.Variant & 4095) == (int)MathF.Round(VillagePlan.ForecourtDepth * 100));
        Assert.Equal(VillagePlan.ForecourtWidth, court.Length, 3);
        Assert.Equal(420f, court.At.X, 2);
        Assert.InRange(court.At.Y, 489.9f, 490.3f);
        // drawn over the path, which starts under its outer edge and goes straight on to the street
        Assert.NotEqual(0, court.Variant & VillagePlan.DriveOver);
        var path = ways.Where(w => (w.Variant & 4095) == (int)(VillagePlan.PathWidth * 100)).ToList();
        Assert.NotEmpty(path);
        Assert.InRange(path.Min(p => p.At.Y - p.Length * 0.5f), 490.7f, 490.9f);
        Assert.All(path, p => Assert.Equal(420f, p.At.X, 2));
    }

    [Fact]
    public void AForecourtsPathLeavesFromItsEndTowardTheStreet()
    {
        var houses = BackDoors();
        // house 3's main door on its east wall, opening east: its street lies south, past the forecourt's south end
        var doors = new List<EdgeDoor> { new(3, new Vector2(365, 487.5f), new Vector2(1, 0), 0, 1.0f, Vehicle: false, Main: true, Linked: false) };
        var ways = Edged(houses, Street(500), doors).Where(i => i.Building == 3 && i.Kind is DressKind.Drive or DressKind.Steps).ToList();
        var court = Assert.Single(ways, w => (w.Variant & VillagePlan.DriveOver) != 0);
        Assert.Equal(VillagePlan.ForecourtWidth, court.Length, 3);
        // the path leaves square from the forecourt's south end (under it), along its middle, straight to the street
        var path = ways.Where(w => w != court).ToList();
        Assert.NotEmpty(path);
        Assert.All(path, p => Assert.InRange(p.At.X, 366.0f, 366.3f));
        Assert.InRange(path.Min(p => p.At.Y - p.Length * 0.5f), 489.0f, 489.2f);
    }

    [Fact]
    public void AForecourtIsNotLaidOnABank()
    {
        var houses = BackDoors();
        var doors = new List<EdgeDoor> { new(6, new Vector2(420, 489), new Vector2(0, 1), 0, 1.0f, Vehicle: false, Main: true, Linked: false) };
        // the ground falls 25 % toward the street: 0.55 m across a forecourt
        var input = Input(houses, Street(500)) with { Doors = doors, Ground = p => -(p.Y - 489f) * 0.25f };
        var items = VillagePlan.Plan(input);
        Assert.DoesNotContain(items, w => w.Kind == DressKind.Drive && (w.Variant & 4095) == (int)MathF.Round(VillagePlan.ForecourtDepth * 100));
    }

    [Fact]
    public void AForecourtIsNotLaidOnANarrowLaneItsDoorStandsAt()
    {
        // #3305: a house whose door is in the lane (z 488 to 491): the forecourt's outer edge, z 491.2, is past the lane, its middle on it
        var doors = new List<EdgeDoor> { new(6, new Vector2(420, 489), new Vector2(0, 1), 0, 1.0f, Vehicle: false, Main: true, Linked: false) };
        List<DressItem> Drives(float lane) => Edged(BackDoors(), new RoadTile
        {
            Id = Tile, Segments = [new RoadSegment { Class = RoadClass.Lane, Surface = RoadSurface.Paved, Width = 3f, Points = [0, 0, lane, 1000, 0, lane] }],
        }, doors).Where(i => i.Building == 6 && i.Kind == DressKind.Drive).ToList();
        Assert.Empty(Drives(489.5f));
        // the same lane 4 m further out: the forecourt is back
        Assert.Contains(Drives(493.5f), w => (w.Variant & 4095) == (int)MathF.Round(VillagePlan.ForecourtDepth * 100));
    }

    [Fact]
    public void ADoorPathUpABankIsStepsThatCollideAsARamp()
    {
        var houses = BackDoors();
        var doors = new List<EdgeDoor> { new(3, new Vector2(365, 487.5f), new Vector2(1, 0), 0, 1.0f, Vehicle: false, Main: false, Linked: false) };
        // the ground rises 30 % toward the street
        var input = Input(houses, Street(500)) with { Doors = doors, Ground = p => (p.Y - 487f) * 0.3f };
        var steps = VillagePlan.Plan(input).Where(i => i.Building == 3 && i.Kind == DressKind.Steps).ToList();
        Assert.NotEmpty(steps);
        Assert.All(steps, s => Assert.NotEqual(0, s.Variant & VillagePlan.StepsRamp));
        var g = new VillagePieces.Geo { Mesh = false };
        VillagePieces.Emit(g, steps[0], "VS");
        Assert.True(g.Faces.Count > 0, "a door's steps should collide");
        // its ramp climbs from the foot to the top of the flight
        float rise = (steps[0].Variant & 4095) / 100f;
        Assert.Equal(steps[0].Y + rise, g.Faces.Max(f => f.Y), 2);
        // a footpath's steps (no ramp bit) still do not
        var alley = new VillagePieces.Geo { Mesh = false };
        VillagePieces.Emit(alley, steps[0] with { Variant = steps[0].Variant & ~VillagePlan.StepsRamp }, "VS");
        Assert.Empty(alley.Faces);
    }

    [Fact]
    public void APlotEdgeStoppingInTheGrassTurnsBackToItsHouse()
    {
        // a house (x 295-305, front z 489) and east of it a hall set back in its yard (x 312.5-337.5, front z 485), which gets no
        // edge: the house's edge stops between them, in the grass
        var row = new List<(Building B, Plot Fp)> { BackDoors()[0], House(1, 325, 475, BuildingKind.Other, w: 25, d: 20) };
        var fences = Edged(row, Street(500), region: DressRegion.Valais).Where(i => Fronts.Contains(i.Kind)).ToList();
        var line = fences.Where(f => f.At.Y > 495f).ToList();
        Assert.NotEmpty(line);
        float end = line.Max(f => f.At.X + f.Length * 0.5f);
        Assert.InRange(end, 308f, 322f);
        // it turns in, square to the street, to the house's front line, then along it to the house's corner (x 305)
        var back = fences.Where(f => f.At.Y < 494.5f).ToList();
        Assert.Contains(back, f => Math.Abs(f.At.X - end) < 0.3f && f.At.Y - f.Length * 0.5f < 489.6f);
        Assert.Contains(back, f => f.At.Y < 489.6f && f.At.X - f.Length * 0.5f < 305.6f);
        Assert.All(back, f => Assert.InRange(f.At.Y, 489f, 495.5f));
        // the far end, 25 m from the house, does not turn in: no fence along the house's front line west of it
        Assert.DoesNotContain(back, f => f.At.X < 295f);
    }

    [Fact]
    public void ABendingStreetsEdgeDoesNotTurnInAtEveryPiece()
    {
        // the row's street in 1.5 m pieces: each piece's run ends where the next begins, which is frontage going on, not grass
        var points = new List<float>();
        for (float x = 0; x <= 1000; x += 1.5f) points.AddRange([x, 0, 500]);
        var roads = new RoadTile { Id = Tile, Segments = [new RoadSegment { Class = RoadClass.Minor, Surface = RoadSurface.Paved, Width = 6f, Points = points.ToArray() }] };
        var whole = Edged(BackDoors(), Street(500)).Count(i => Fronts.Contains(i.Kind) && i.At.Y < 494.5f);
        var pieces = Edged(BackDoors(), roads).Count(i => Fronts.Contains(i.Kind) && i.At.Y < 494.5f);
        Assert.InRange(pieces, 0, whole + 4);
    }

    [Fact]
    public void ATownDoorGetsAWayOnlyOnABank()
    {
        // ATownIsLeftAlone's blocks of flats; a house among them (x 326, front z 489) with a side door 7 m from the street
        var list = new List<(Building, Plot)>();
        for (int i = 0; i < 16; i++)
            for (int j = 0; j < 16; j++)
            {
                bool flats = (i + j) % 4 != 0;
                list.Add(House(list.Count, 300 + i * 26, 300 + j * 26, flats ? BuildingKind.Apartment : BuildingKind.House, w: 20, d: 14, h: flats ? 16 : 8));
            }
        int house = 1 * 16 + 7;
        var doors = new List<EdgeDoor> { new(house, new Vector2(326, 489), new Vector2(0, 1), 0, 1.0f, Vehicle: false, Main: false, Linked: false) };
        var input = Input(list, Street(500)) with { Doors = doors };
        Assert.Equal(Settlement.Town, VillageSense.Of(SettlementMap.For(input.Tile, Tile), new Vector2(326, 489)));
        // paved to its walls on level ground: nothing
        Assert.DoesNotContain(VillagePlan.Plan(input), i => i.Building == house);
        // on a bank steeper than S28's (grass there): its way, and no forecourt
        var bank = VillagePlan.Plan(input with { Ground = p => (p.Y - 489f) * 0.3f }).Where(i => i.Building == house).ToList();
        Assert.NotEmpty(bank);
        Assert.Contains(bank, i => i.Kind == DressKind.Steps);
        Assert.DoesNotContain(bank, i => i.Kind == DressKind.Drive && (i.Variant & 4095) == (int)MathF.Round(VillagePlan.ForecourtDepth * 100));
    }

    // ---- the overhead layer (#2278) ----------------------------------------------------------------------------------------

    /// <summary>Sixty main doors along a street at z 490, facing it, of one use and place, their buildings <paramref name="top"/> m high.</summary>
    private static List<TownDoor> Doors(TownUse use, TownPlace place, float top) =>
        Enumerable.Range(0, 60).Select(i => new TownDoor(i, new Vector2(200 + i * 10, 490), new Vector2(0, 1), 0, top, place, use)).ToList();

    private static VillagePlan.VillageInput TownInput(List<TownDoor> fronts, RoadTile roads)
    {
        // the buildings are there (their doors name them) but no village plot: only the town pass runs
        var houses = Enumerable.Range(0, 60).Select(i => House(i, 200 + i * 10, 485, w: 8, d: 8)).ToList();
        return new VillagePlan.VillageInput(Tile, new BuildingTile { Id = Tile, Buildings = houses.Select(h => h.B).ToList() },
            houses.Select(_ => (Plot?)null).ToList(), roads, _ => 0f, "BE", DressRegion.Plateau) { Fronts = fronts };
    }

    [Fact]
    public void CivicBuildingsInAnOldTownFlyTheSwissCantonalAndCommunalFlags()
    {
        var items = VillagePlan.Plan(TownInput(Doors(TownUse.Civic, TownPlace.OldTown, 15f), Street(500)));
        var flags = items.Where(i => i.Kind == DressKind.FacadeFlag).GroupBy(i => i.Building).ToList();
        // about four in five fly them, each the three flags side by side over its door
        Assert.InRange(flags.Count, 36, 58);
        foreach (var g in flags)
        {
            Assert.Equal([VillagePlan.FlagSwiss, VillagePlan.FlagCanton, VillagePlan.FlagCommune], g.Select(f => f.Variant & 0xFF).Order().ToArray());
            Assert.All(g, f => Assert.Equal(0f, f.Y));
            var xs = g.Select(f => f.At.X).Order().ToArray();
            Assert.Equal(VillagePlan.FacadeFlagGap, xs[1] - xs[0], 3);
        }
        // a commune's flag is the same on every door of a tile
        Assert.Single(items.Where(i => (i.Variant & 0xFF) == VillagePlan.FlagCommune).Select(i => i.Variant).Distinct());
    }

    [Fact]
    public void LowBuildingsAndOpenCountryFlyNoFacadeFlag()
    {
        Assert.DoesNotContain(VillagePlan.Plan(TownInput(Doors(TownUse.Civic, TownPlace.OldTown, 5f), Street(500))), i => i.Kind == DressKind.FacadeFlag);
        Assert.DoesNotContain(VillagePlan.Plan(TownInput(Doors(TownUse.Civic, TownPlace.Other, 15f), Street(500))), i => i.Kind == DressKind.FacadeFlag);
        // a quarter's flats fly none; an old town's houses a share of them, one each
        Assert.DoesNotContain(VillagePlan.Plan(TownInput(Doors(TownUse.Flats, TownPlace.Quarter, 15f), Street(500))), i => i.Kind == DressKind.FacadeFlag);
        var old = VillagePlan.Plan(TownInput(Doors(TownUse.Flats, TownPlace.OldTown, 15f), Street(500))).Where(i => i.Kind == DressKind.FacadeFlag).ToList();
        Assert.InRange(old.Count, 8, 30);
        Assert.Equal(old.Count, old.Select(i => i.Building).Distinct().Count());
    }

    /// <summary>A 200 m bridge (a 7 m minor road) across the tile at z 500, its deck 20 m up.</summary>
    private static RoadTile Bridge() => new()
    {
        Id = Tile,
        Segments = [new RoadSegment { Class = RoadClass.Minor, Surface = RoadSurface.Paved, Width = 7f, Flags = RoadFlags.Bridge, Points = [400, 20, 500, 600, 20, 500] }],
    };

    [Fact]
    public void ATownsBridgeGetsFlagpolesStaggeredOnItsParapets()
    {
        // a town by count round the bridge
        var list = new List<(Building B, Plot Fp)>();
        for (int i = 0; i < 30; i++)
            for (int j = 0; j < 30; j++)
                list.Add(House(list.Count, 300 + i * 14, 300 + j * 14, w: 8, d: 6));
        var input = new VillagePlan.VillageInput(Tile, new BuildingTile { Id = Tile, Buildings = list.Select(h => h.B).ToList() },
            list.Select(_ => (Plot?)null).ToList(), Bridge(), _ => 0f, "GE", DressRegion.Plateau);
        var poles = VillagePlan.Plan(input).Where(i => i.Kind == DressKind.Flagpole).OrderBy(i => i.At.X).ToList();
        Assert.InRange(poles.Count, 14, 17);
        // on the deck, past the carriageway's edge, one side then the other, every half gap
        Assert.All(poles, p => Assert.Equal(20f, p.Y));
        Assert.All(poles, p => Assert.InRange(Math.Abs(p.At.Y - 500), 3.5f + 0.3f, 3.5f + 0.4f));
        for (int k = 1; k < poles.Count; k++)
        {
            Assert.NotEqual(Math.Sign(poles[k].At.Y - 500), Math.Sign(poles[k - 1].At.Y - 500));
            Assert.Equal(VillagePlan.BridgePoleGap / 2, poles[k].At.X - poles[k - 1].At.X, 3);
        }
    }

    [Fact]
    public void ADividedBridgeGetsPolesOnlyOnItsOuterParapets()
    {
        var list = new List<(Building B, Plot Fp)>();
        for (int i = 0; i < 30; i++)
            for (int j = 0; j < 30; j++)
                list.Add(House(list.Count, 300 + i * 14, 300 + j * 14, w: 8, d: 6));
        // two 7 m carriageways 8 m apart (centre to centre): the gap between them is 1 m
        var roads = new RoadTile
        {
            Id = Tile,
            Segments =
            [
                new RoadSegment { Class = RoadClass.Road, Surface = RoadSurface.Paved, Width = 7f, Flags = RoadFlags.Bridge, Points = [400, 20, 496, 600, 20, 496] },
                new RoadSegment { Class = RoadClass.Road, Surface = RoadSurface.Paved, Width = 7f, Flags = RoadFlags.Bridge, Points = [600, 20, 504, 400, 20, 504] },
            ],
        };
        var input = new VillagePlan.VillageInput(Tile, new BuildingTile { Id = Tile, Buildings = list.Select(h => h.B).ToList() },
            list.Select(_ => (Plot?)null).ToList(), roads, _ => 0f, "GE", DressRegion.Plateau);
        var poles = VillagePlan.Plan(input).Where(i => i.Kind == DressKind.Flagpole).ToList();
        Assert.NotEmpty(poles);
        // outside both decks, never between them, and never two within the clearance
        Assert.All(poles, p => Assert.True(p.At.Y < 496 - 3.5f || p.At.Y > 504 + 3.5f, $"pole at {p.At}"));
        foreach (var a in poles)
            Assert.DoesNotContain(poles, b => !ReferenceEquals(a, b) && a.At != b.At ? a.At.DistanceTo(b.At) < VillagePlan.BridgePoleClear - 0.01f : false);
    }

    [Fact]
    public void ABridgeInOpenCountryGetsNoFlagpole()
    {
        var few = new List<(Building B, Plot Fp)> { House(0, 100, 100), House(1, 900, 900) };
        var input = new VillagePlan.VillageInput(Tile, new BuildingTile { Id = Tile, Buildings = few.Select(h => h.B).ToList() },
            few.Select(_ => (Plot?)null).ToList(), Bridge(), _ => 0f, "VD", DressRegion.Plateau);
        Assert.DoesNotContain(VillagePlan.Plan(input), i => i.Kind == DressKind.Flagpole);
    }

    [Fact]
    public void ACommunesFlagIsTwoHeraldicColours()
    {
        int flag = VillagePlan.CommuneFlag(Tile);
        Assert.Equal(VillagePlan.FlagCommune, flag & 0xFF);
        var colours = Enumerable.Range(0, 36).Select(c => VillagePieces.FlagCell(flag, "VD", c % 6, c / 6)).Distinct().ToList();
        Assert.Equal(2, colours.Count);
        // the tiles of one 3 km cell share it
        Assert.Equal(flag, VillagePlan.CommuneFlag(new TileId(Tile.E / 3 * 3 + 2, Tile.N / 3 * 3)));
    }

    /// <summary>A slab of an estate (#3145), 60 x 12 m with its front at z 306, one stairwell door in its middle, far from any street.</summary>
    private static VillagePlan.VillageInput Estate(Func<Vector2, bool>? paved, params (Building B, Plot Fp)[] others)
    {
        var slab = House(0, 500, 300, BuildingKind.Apartment, w: 60, d: 12, h: 24);
        slab.B.Estate = EstateRule.Form.Slab;
        return Input([slab, .. others], Street(900)) with
        {
            Paved = paved, Doors = [new(0, new Vector2(500, 306), new Vector2(0, 1), 0, 1.0f, Vehicle: false, Main: true, Linked: false)],
        };
    }

    private static List<DressItem> Slabs(VillagePlan.VillageInput input) =>
        VillagePlan.Plan(input).Where(i => i.Kind == DressKind.Drive && (i.Variant & VillagePlan.DriveSlabs) != 0).ToList();

    [Fact]
    public void AnEstatesEntranceGetsASlabPathToTheCarPark()
    {
        var path = Slabs(Estate(p => p.Y > 314f));
        Assert.NotEmpty(path);
        Assert.All(path, p => Assert.Equal((int)(VillagePlan.EstatePathWidth * 100), p.Variant & 4095));
        Assert.All(path, p => Assert.Equal(500f, p.At.X, 2));
        Assert.InRange(path.Min(p => p.At.Y - p.Length * 0.5f), 306.2f, 306.3f);   // from under the step
        Assert.InRange(path.Max(p => p.At.Y + p.Length * 0.5f), 314.2f, 315.2f);
        // with no plot edges planned round it, the same path
        Assert.Equal(path, Slabs(Estate(p => p.Y > 314f) with { Edges = false }));
    }

    [Fact]
    public void AnEstatesPathIsLaidOnlyToPavingWithinReach()
    {
        Assert.Empty(Slabs(Estate(null)));                      // lawn all round
        Assert.Empty(Slabs(Estate(p => p.Y > 324f)));           // a car park 18 m off
        Assert.Empty(Slabs(Estate(_ => true)));                 // on paving already
        Assert.Empty(Slabs(Estate(p => p.Y is > 312f and < 312.6f)));   // a sliver of paving
        // the fringe of a patch beside the way is not where it ends
        Assert.True(Slabs(Estate(p => p.X is > 499f and < 500.2f && p.Y is > 308f and < 311f || p.Y > 314f)).Max(p => p.At.Y + p.Length * 0.5f) > 314f);
        // paving with a sidewalk just behind it: on to the sidewalk
        Assert.InRange(Slabs(Estate(p => p.Y > 312.5f) with { Roads = Street(319) }).Max(p => p.At.Y + p.Length * 0.5f), 313.6f, 316.3f);
        // a house's own door keeps its gravel ways
        var input = Estate(p => p.Y > 314f);
        input.Tile.Buildings[0].Estate = EstateRule.Form.None;
        Assert.Empty(Slabs(input));
    }

    [Fact]
    public void AnEstatesPathTurnsToPavingAtItsSideAndGoesRoundAShed()
    {
        // paving to the east only: out from the door, then to it
        var side = Slabs(Estate(p => p.X > 507f && p.Y > 307f));
        Assert.True(side.Count >= 2);
        Assert.Contains(side, p => Math.Abs(p.At.X - 500f) < 0.01f);
        Assert.InRange(side.Max(p => p.At.X), 504f, 508f);
        // a shed right in the way: no piece within the path's half width of it
        var shed = House(1, 500, 312, w: 3, d: 3, h: 3);
        var round = Slabs(Estate(p => p.Y > 316f, shed));
        Assert.All(round, p => Assert.False(Math.Abs(p.At.X - 500f) < 2.4f && Math.Abs(p.At.Y - 312f) < 1.5f, $"a piece at {p.At} is in the shed"));
    }
}
