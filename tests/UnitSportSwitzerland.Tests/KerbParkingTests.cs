using UnitSport.Core;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
using UnitSport.Tools.RoadGen.Network;
using UnitSport.Tools.RoadGen.Rewrite;
using UnitSport.Vehicles;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Kerbside parking (#2258, Street life S4): the planner's rule (which street, which side, how deep, what sidewalk is left), the bay
/// cut, the <c>PARK</c> record's zone byte, the order contract (lot bays first), the fleet facing the traffic, and the whole stage on
/// designs: an explicit design's parking strips and a rule-made street lined by houses both get bays, in their strips, painted.
/// </summary>
public sealed class KerbParkingTests
{
    // ---- the rule, on measured rooms ----------------------------------------------------------------------------------------

    private static RoadSegment Street(RoadClass cls = RoadClass.Minor, sbyte oneWay = 0, RoadAttrFlags flags = RoadAttrFlags.None) => new()
    {
        Class = cls, Surface = RoadSurface.Paved, Width = 5f, Points = [0, 0, 0, 0, 0, -100],
        Attributes = new RoadAttributes { OneWay = oneWay, LanesForward = (byte)(oneWay < 0 ? 0 : 1), LanesBackward = (byte)(oneWay > 0 ? 0 : 1), Flags = flags },
    };

    /// <summary>A 100 m street measured every 2 m: <paramref name="left"/> and <paramref name="right"/> m free beside each kerb.</summary>
    /// <summary>... a facade at the room's end on a fronted side, none within reach on an open one; <paramref name="town"/> the town measure.</summary>
    private static KerbParkingPlanner.Room Room(double left, double right, double density = 0.42, int wallAt = -1, double wall = 0,
        bool leftFronted = true, bool rightFronted = true, double town = 1.0)
    {
        int n = 51;
        var along = Enumerable.Range(0, n).Select(i => i * 2.0).ToArray();
        KerbParkingPlanner.SideRoom Side(double free, bool fronted)
        {
            var f = Enumerable.Repeat(fronted ? free : double.PositiveInfinity, n).ToArray();
            if (wallAt >= 0) f[wallAt] = wall;
            return new(f, Enumerable.Repeat(double.PositiveInfinity, n).ToArray(), Enumerable.Repeat(double.PositiveInfinity, n).ToArray(),
                f.Select(x => x + 0.2).ToArray());
        }
        return new(along, Enumerable.Repeat(true, n).ToArray(), Side(left, leftFronted), Side(right, rightFronted), density, town);
    }

    [Fact]
    public void A_side_no_facade_fronts_gets_no_strip()
    {
        // a park or a wood along the right: all the room in the world, nothing to park for; the houses' side parks
        var c = KerbParkingPlanner.Plan(Street(), 6f, Room(4, 8, density: 0.6, rightFronted: false), null, null)!;
        Assert.Equal(KerbParkingPlanner.Layout.Parallel, c.Left);
        Assert.Equal(KerbParkingPlanner.Layout.None, c.Right);
        // open on both sides (a street through a park): none
        Assert.Null(KerbParkingPlanner.Plan(Street(), 6f, Room(8, 8, density: 0.6, leftFronted: false, rightFronted: false), null, null));
        // OSM mapped is trusted all the same
        Assert.NotNull(KerbParkingPlanner.Plan(Street(), 6f, Room(8, 8, leftFronted: false, rightFronted: false), "lane", null));
    }

    [Fact]
    public void A_village_parks_only_in_its_core_and_on_one_side()
    {
        double village = UrbanField.TownAt - 0.1;
        // an ordinary village street, as dense as a town's: none
        Assert.Null(KerbParkingPlanner.Plan(Street(), 6f, Room(4, 4, density: 0.6, town: village), null, null));
        Assert.NotNull(KerbParkingPlanner.Plan(Street(), 6f, Room(4, 4, density: 0.6), null, null));
        // its core: about one street in three, one side, even with room on both
        var core = Room(4, 4, density: KerbParkingPlanner.VillageCoreAt, town: village);
        int parked = 0;
        for (int k = 0; k < 300; k++)
        {
            var seg = Street();
            seg = new RoadSegment { Class = seg.Class, Surface = seg.Surface, Width = seg.Width, Points = [k * 3.1f, 0, 7, k * 3.1f, 0, -93], Attributes = seg.Attributes };
            if (KerbParkingPlanner.Plan(seg, 6f, core, null, null) is not { } c) continue;
            parked++;
            Assert.True(c.Left == KerbParkingPlanner.Layout.None ^ c.Right == KerbParkingPlanner.Layout.None);
            Assert.NotEqual(KerbParkingPlanner.Layout.Angled, c.Left == KerbParkingPlanner.Layout.None ? c.Right : c.Left);
        }
        Assert.InRange(parked, 300 / KerbParkingPlanner.VillageOneIn - 35, 300 / KerbParkingPlanner.VillageOneIn + 35);
    }

    [Fact]
    public void A_village_street_rolls_the_same_in_every_block_frame()
    {
        // #2514: the one-in-three pick hashed the street's tile-local first point, which moves with the frame a block keeps its
        // lines in (#1660): the same street parked in one block and not in the next. Hashed on the plane, the frame does not matter.
        var core = Room(4, 4, density: KerbParkingPlanner.VillageCoreAt, town: UrbanField.TownAt - 0.1);
        int differ = 0;
        for (int k = 0; k < 60; k++)
        {
            var seg = Street();
            var (e, n) = (2600000.0 + k * 37.3, 1200000.0 + k * 11.9);
            RoadSegment In(double west, double north) => new()
            {
                Class = seg.Class, Surface = seg.Surface, Width = seg.Width, Attributes = seg.Attributes,
                Points = [(float)(e - west), 0, (float)(north - n), (float)(e - west), 0, (float)(north - n + 100)],
            };
            var a = KerbParkingPlanner.Plan(In(2599000, 1201000), 6f, core, null, null, (e, n));
            var b = KerbParkingPlanner.Plan(In(2595000, 1205000), 6f, core, null, null, (e, n));
            if ((a is null) != (b is null)) differ++;
        }
        Assert.Equal(0, differ);
    }

    [Fact]
    public void Kerbside_fill_averages_its_zones_mean_and_comes_in_runs()
    {
        // along a 20 km line every 5 m: the mean holds; bays 5 m apart agree far more often than bays 500 m apart
        int n = 4000;
        var fill = Enumerable.Range(0, n).Select(i => DormantSlots.KerbFill(ParkingZone.Blue, 2_500_000 + i * 5.0, 1_117_003.0)).ToArray();
        Assert.InRange(fill.Average(), DormantSlots.KerbFill(ParkingZone.Blue) - 0.05, DormantSlots.KerbFill(ParkingZone.Blue) + 0.05);
        Assert.Contains(fill, f => f < 0.35);
        Assert.Contains(fill, f => f > 0.85);
        double Step(int k) => Enumerable.Range(0, n - k).Average(i => Math.Abs(fill[i] - fill[i + k]));
        Assert.True(Step(1) * 4 < Step(100), $"near {Step(1):F3} far {Step(100):F3}");
        Assert.True(DormantSlots.KerbFill(ParkingZone.White) < DormantSlots.KerbFill(ParkingZone.Blue));
    }

    [Fact]
    public void A_quiet_street_parks_on_its_roomier_side_and_keeps_a_sidewalk()
    {
        var c = KerbParkingPlanner.Plan(Street(), 5f, Room(3.0, 4.5), null, null);
        Assert.NotNull(c);
        Assert.Equal(KerbParkingPlanner.Layout.None, c!.Left);
        Assert.Equal(KerbParkingPlanner.Layout.Parallel, c.Right);
        // the lanes widened to 2.75 m each, the 0.25 m on each side taken from the room: right 4.5 - 0.25 - 2.0 = 2.25 -> 2.0 m walk
        Assert.Equal("walk:250|car:275:-|car:275:+|park:200|walk:200", c.Section.Text);
    }

    [Fact]
    public void A_dense_street_with_room_both_sides_parks_on_both()
    {
        var c = KerbParkingPlanner.Plan(Street(), 6f, Room(4, 4, density: 0.6), null, null)!;
        Assert.Equal(KerbParkingPlanner.Layout.Parallel, c.Left);
        Assert.Equal(KerbParkingPlanner.Layout.Parallel, c.Right);
        Assert.Equal("walk:200|park:200|car:300:-|car:300:+|park:200|walk:200", c.Section.Text);
    }

    [Fact]
    public void No_room_no_strip_and_a_house_corner_alone_does_not_stop_it()
    {
        Assert.Null(KerbParkingPlanner.Plan(Street(), 6f, Room(3.0, 3.0), null, null));   // 2 + 1.5 does not fit in 3
        // a house corner at the kerb (one station, its neighbours' too: 6 m of 84): under the tenth the rule lets go
        Assert.NotNull(KerbParkingPlanner.Plan(Street(), 6f, Room(1.0, 4.0, wallAt: 25, wall: 0.2), null, null));
        // a wall along a tenth of it is no street for a strip
        var walled = Room(1.0, 4.0);
        for (int i = 10; i < 16; i++) walled.Right.Free[i] = 1.0;
        Assert.Null(KerbParkingPlanner.Plan(Street(), 6f, walled, null, null));
    }

    [Fact]
    public void Main_roads_bike_lanes_and_short_streets_get_none()
    {
        Assert.False(KerbParkingPlanner.Candidate(Street(flags: RoadAttrFlags.OwnerCanton), null));
        Assert.False(KerbParkingPlanner.Candidate(Street(RoadClass.Major), null));
        Assert.False(KerbParkingPlanner.Candidate(Street(flags: RoadAttrFlags.Roundabout), null));
        var bike = Street();
        bike = new RoadSegment { Class = bike.Class, Surface = bike.Surface, Width = 5, Points = bike.Points,
            Attributes = bike.Attributes with { Right = new RoadSide(Bike: BikeKind.Lane, BikeDm: 15) } };
        Assert.False(KerbParkingPlanner.Candidate(bike, null));
        Assert.True(KerbParkingPlanner.Candidate(Street(), null));
        Assert.True(KerbParkingPlanner.Candidate(Street(oneWay: 1), null));
        var shortRoom = Room(5, 5);
        var cut = new KerbParkingPlanner.Room(shortRoom.Along[..12], shortRoom.Urban[..12], shortRoom.Left, shortRoom.Right, 0.5);
        Assert.Null(KerbParkingPlanner.Plan(Street(), 6f, cut, null, null));
    }

    [Fact]
    public void Osm_says_where_and_how()
    {
        // mapped no parking on the right, perpendicular on the left: as mapped, where it fits
        var c = KerbParkingPlanner.Plan(Street(), 6f, Room(8, 8), "perpendicular", "no")!;
        Assert.True(c.FromOsm);
        Assert.Equal(KerbParkingPlanner.Layout.Perpendicular, c.Left);
        Assert.Equal(KerbParkingPlanner.Layout.None, c.Right);
        Assert.Equal(KerbParkingPlanner.Layout.Angled, KerbParkingPlanner.FromOsm("diagonal"));
        Assert.Equal(KerbParkingPlanner.Layout.None, KerbParkingPlanner.FromOsm("no_stopping"));
        Assert.Null(KerbParkingPlanner.FromOsm(""));
        // mapped both sides "no": none, even with room
        Assert.Null(KerbParkingPlanner.Plan(Street(), 6f, Room(8, 8), "no", "no"));
    }

    [Fact]
    public void A_strip_reads_back_its_layout_by_depth()
    {
        Assert.Equal(KerbParkingPlanner.Layout.Parallel, KerbParkingPlanner.OfDepth(2.0));
        Assert.Equal(KerbParkingPlanner.Layout.Angled, KerbParkingPlanner.OfDepth(4.6));
        Assert.Equal(KerbParkingPlanner.Layout.Perpendicular, KerbParkingPlanner.OfDepth(5.0));
    }

    // ---- the cut ------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Bays_fill_the_free_stretches_centred_and_never_across_a_gap()
    {
        var free = TileRewriter.KerbFree(60, [(20, 30)]);
        Assert.Equal([(1.0, 20.0), (30.0, 59.0)], free);
        var run = TileRewriter.KerbRun(1, 20, ParkingBay.KerbLength);
        Assert.Equal(3, run.Count);   // 19 m: three 5.5 m bays, 1.0 m to spare each end
        Assert.Equal(10.5, run[1], 6);
        Assert.Empty(TileRewriter.KerbRun(0, 5, ParkingBay.KerbLength));
    }

    // ---- the record and the fleet -------------------------------------------------------------------------------------------

    [Fact]
    public void The_zone_rides_in_the_pad_byte_and_round_trips()
    {
        var bays = new List<ParkingBay>
        {
            new(1, 2, 3, 0.5f, ParkingBayKind.Car, ParkingBayFlags.None),
            new(4, 5, 6, 1.5f, ParkingBayKind.Car, ParkingBayFlags.Kerbside | ParkingBayFlags.Parallel, ParkingZone.Blue),
        };
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true)) ParkingBay.Write(w, bays);
        Assert.Equal(4 + 1 + 2 * 20, ms.Length);   // the record stays 20 B
        ms.Position = 0;
        var back = ParkingBay.Read(new BinaryReader(ms))!;
        Assert.Equal(bays, back);
        Assert.Equal(ParkingBay.KerbWidth, back[1].Width);
        Assert.Equal(ParkingBay.KerbLength, back[1].Depth);
        Assert.Equal(ParkingBay.StandardWidth, back[0].Width);
    }

    [Fact]
    public void Kerbside_bays_come_after_the_lots_and_their_cars_face_the_traffic()
    {
        var kerb = ParkingBayFlags.Kerbside | ParkingBayFlags.Parallel;
        var tile = new RoadTile
        {
            Id = new TileId(2600, 1200), Segments = [],
            Parking =
            [
                new(500, 0, 300, 0, ParkingBayKind.Car, kerb, ParkingZone.Blue),
                new(10, 0, 10, 0, ParkingBayKind.Car, ParkingBayFlags.None),
                new(400, 0, 200, 0, ParkingBayKind.Car, kerb, ParkingZone.White),
                new(12.5f, 0, 10, 0, ParkingBayKind.Car, ParkingBayFlags.Disabled),
            ],
        };
        TileRewriter.KerbBaysLast(tile);
        Assert.Equal([ParkingBayFlags.None, ParkingBayFlags.Disabled, kerb, kerb], tile.Parking.Select(b => b.Flags));
        Assert.Equal(200, tile.Parking[2].Z);   // the kerb's by place, north first

        // a street full of kerbside bays: every car faces the bay's heading, none turned round
        var bays = Enumerable.Range(0, 200).Select(i => new ParkingBay(5.5f * i, 0, 100, 1.2f, ParkingBayKind.Car, kerb, ParkingZone.Blue)).ToList();
        var slots = new List<VehicleSlot>();
        DormantSlots.ForParking(new TileId(2600, 1200), bays, [1, 2, 3], slots);
        Assert.InRange(slots.Count, 120, 180);   // the blue zone's three in four
        Assert.All(slots, s => Assert.Equal(1.2f, s.Yaw, 4));
    }

    // ---- the stage, on designs ----------------------------------------------------------------------------------------------

    private static string Example(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "project.godot"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, "tools/RoadGen/Design/examples", name));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void An_explicit_designs_parking_strips_are_cut_into_bays()
    {
        var build = DesignBuild.Run(DesignJson.Read(Example("explicit-sections.json")));
        var tile = Assert.Single(build.RoadTiles);
        var kerb = tile.Parking.Where(b => (b.Flags & ParkingBayFlags.Kerbside) != 0).ToList();
        Assert.NotEmpty(kerb);
        // B1 and B2 (y 300 m, drawn east): a 2 m strip left of two 3 m lanes, the carriageway centred: the bays 3 m north of the line,
        // facing west with their traffic (keep right: the left side's against the drawing)
        var street = kerb.Where(b => Math.Abs((1000 - b.Z) - 303) < 0.05).ToList();
        Assert.True(street.Count >= 40, $"{street.Count} bays along B1-B2 (of {kerb.Count})");
        Assert.All(street, b =>
        {
            Assert.Equal(ParkingBayFlags.Kerbside | ParkingBayFlags.Parallel, b.Flags);
            Assert.Equal(MathF.PI / 2, b.Heading, 3);   // nose west: 0 north, +90° about +Y faces -X
        });
        // never two bays closer than a bay's length, and none in the junction (x 500 m, its mouth's kerb extension)
        var xs = street.Select(b => b.X).OrderBy(x => x).ToList();
        for (int i = 1; i < xs.Count; i++) Assert.True(xs[i] - xs[i - 1] >= ParkingBay.KerbLength - 0.01f, $"bays {xs[i - 1]} and {xs[i]}");
        Assert.DoesNotContain(street, b => Math.Abs(b.X - 500) < 10);
        // their lines: an edge along each run and a divider at each bay's end
        Assert.Contains(tile.Paint, p => p.Width == TileRewriter.KerbLineWidth && p.Shape == PaintShape.Polyline);
        // the lots' contract: every kerbside bay after every lot bay
        int firstKerb = tile.Parking.FindIndex(b => (b.Flags & ParkingBayFlags.Kerbside) != 0);
        Assert.All(tile.Parking.Skip(firstKerb), b => Assert.True((b.Flags & ParkingBayFlags.Kerbside) != 0));
    }

    /// <summary>A residential street (4m Strasse, Gemeinde) between two through roads, lined with houses 9 m off its line.</summary>
    /// <summary>
    /// A residential street between W and E lined by houses <paramref name="houseOff"/> m back; <paramref name="town"/>: in a quarter
    /// of blocks filling the tile (a town), else alone in the fields (a village street).
    /// </summary>
    private static RoadDesign Residential(double houseOff = 9, bool town = true)
    {
        var buildings = new List<DesignBuilding>();
        if (town)
            for (int x = 10; x < 1000; x += 40)
                for (int y = 10; y < 1000; y += 40)
                    if (Math.Abs(y + 6 - 500) > 40 && Math.Abs(x + 6 - 100) > 25 && Math.Abs(x + 6 - 500) > 25)
                        buildings.Add(new DesignBuilding { Id = $"Q{x}_{y}", Min = new(x, y), Max = new(x + 12, y + 12), Height = 12 });
        for (int i = 0; i < 18; i++)
        {
            double x = 130 + i * 20;
            buildings.Add(new DesignBuilding { Id = $"N{i}", Min = new(x, 500 + houseOff), Max = new(x + 14, 500 + houseOff + 12), Height = 12 });
            buildings.Add(new DesignBuilding { Id = $"S{i}", Min = new(x, 500 - houseOff - 12), Max = new(x + 14, 500 - houseOff), Height = 12 });
        }
        return new RoadDesign
        {
            Name = "kerb",
            Area = new DesignArea { Origin = new(2930000, 1330000), TilesE = 1, TilesN = 1 },
            Roads =
            [
                new DesignRoad { Id = "R", Points = [new(100, 500), new(500, 500)], Class = "4m Strasse", Importance = "k_W", Owner = "Gemeinde", Highway = "residential" },
                new DesignRoad { Id = "W", Points = [new(100, 200), new(100, 800)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary" },
                new DesignRoad { Id = "E", Points = [new(500, 200), new(500, 800)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary" },
            ],
            Buildings = buildings,
        };
    }

    [Fact]
    public void A_residential_street_lined_with_houses_gets_strips_and_bays_by_rule()
    {
        var build = DesignBuild.Run(Residential());
        var tile = Assert.Single(build.RoadTiles);
        var strips = tile.Transitions.Where(t => t.Stations.Length == 2 && t.Strips.Any(s => s.Kind == StripKind.Parking)).ToList();
        Assert.NotEmpty(strips);
        Assert.All(strips, t => Assert.Contains(t.Strips, s => s.Kind == StripKind.Sidewalk));
        var kerb = tile.Parking.Where(b => (b.Flags & ParkingBayFlags.Kerbside) != 0).ToList();
        Assert.True(kerb.Count >= 20, $"{kerb.Count} bays");
        // every bay between the houses, on the street's own side of them
        Assert.All(kerb, b => Assert.InRange(1000 - b.Z, 500 - 9, 500 + 9));
        Assert.All(kerb, b => Assert.InRange(b.X, 100, 500));

        // the same street alone in the fields is a village's: no marked bays
        Assert.DoesNotContain(Assert.Single(DesignBuild.Run(Residential(town: false)).RoadTiles).Parking, b => (b.Flags & ParkingBayFlags.Kerbside) != 0);

        // without kerbside parking the same street is a plain rule street
        var plain = DesignBuild.Run(Residential(), new DesignBuildOptions(KerbParking: false));
        Assert.DoesNotContain(Assert.Single(plain.RoadTiles).Parking, b => (b.Flags & ParkingBayFlags.Kerbside) != 0);
    }

    /// <summary>
    /// The residential street of <see cref="Residential"/> drawn across the seam of two tiles (x 700 to 1300 m of a 2 x 1 design),
    /// in a town quarter over both: with a block a tile, each block writes the whole street and keeps its own tile's half (#1660).
    /// </summary>
    private static RoadDesign AcrossSeam()
    {
        var buildings = new List<DesignBuilding>();
        for (int x = 10; x < 2000; x += 40)
            for (int y = 10; y < 1000; y += 40)
                if (Math.Abs(y + 6 - 500) > 40 && Math.Abs(x + 6 - 700) > 25 && Math.Abs(x + 6 - 1300) > 25)
                    buildings.Add(new DesignBuilding { Id = $"Q{x}_{y}", Min = new(x, y), Max = new(x + 12, y + 12), Height = 12 });
        for (int i = 0; i < 28; i++)
        {
            double x = 730 + i * 20;
            buildings.Add(new DesignBuilding { Id = $"N{i}", Min = new(x, 509), Max = new(x + 14, 521), Height = 12 });
            buildings.Add(new DesignBuilding { Id = $"S{i}", Min = new(x, 479), Max = new(x + 14, 491), Height = 12 });
        }
        return new RoadDesign
        {
            Name = "kerb-seam",
            Area = new DesignArea { Origin = new(2930000, 1330000), TilesE = 2, TilesN = 1 },
            Roads =
            [
                new DesignRoad { Id = "R", Points = [new(700, 500), new(1300, 500)], Class = "4m Strasse", Importance = "k_W", Owner = "Gemeinde", Highway = "residential" },
                new DesignRoad { Id = "W", Points = [new(700, 200), new(700, 800)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary" },
                new DesignRoad { Id = "E", Points = [new(1300, 200), new(1300, 800)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary" },
            ],
            Buildings = buildings,
        };
    }

    [Fact]
    public void Every_bay_the_report_counts_lands_once_whatever_the_blocks()
    {
        // the D: rebuild for #2374 counted 11,043 kerbside bays and wrote 10,277 (#2510): a street across a block's edge is cut
        // into bays by each block that writes it, and each keeps only its own tiles' bays
        (List<(float E, float N, float Heading)> Bays, int Counted, int Corrals, int CorralsCounted) Of(int blockSize)
        {
            var build = DesignBuild.Run(AcrossSeam(), new DesignBuildOptions(BlockSize: blockSize));
            var bays = new List<(float, float, float)>();
            int corrals = 0;
            foreach (var t in build.RoadTiles)
                foreach (var b in t.Parking.Where(b => (b.Flags & ParkingBayFlags.Kerbside) != 0))
                {
                    // to the plane: x east, z south off the tile's north-west corner
                    bays.Add(((float)Math.Round(t.Id.E * 1000.0 + b.X, 2), (float)Math.Round(t.Id.N * 1000.0 + 1000 - b.Z, 2), b.Heading));
                    if (b.Kind == ParkingBayKind.Bicycle) corrals++;
                }
            var k = build.Stats.Network.Kerb;
            return (bays.OrderBy(b => b.Item1).ThenBy(b => b.Item2).ToList(), k.Bays, corrals, k.Corrals);
        }
        var whole = Of(2);
        var halves = Of(1);
        // the street's bays in both tiles, so the seam is crossed
        Assert.Contains(whole.Bays, b => b.E % 1000 < 500);
        Assert.Contains(whole.Bays, b => b.E % 1000 > 500);
        Assert.True(whole.Bays.Count >= 30, $"{whole.Bays.Count} bays");
        // the report counts what lands, each bay once
        Assert.Equal(whole.Bays.Count, whole.Counted);
        Assert.Equal(halves.Bays.Count, halves.Counted);
        Assert.Equal(whole.Corrals, whole.CorralsCounted);
        Assert.Equal(halves.Corrals, halves.CorralsCounted);
        // and the same bays land whether one block or two wrote the street
        Assert.Equal(whole.Bays.Count, halves.Bays.Count);
        for (int i = 0; i < whole.Bays.Count; i++)
        {
            Assert.InRange(Math.Abs(whole.Bays[i].E - halves.Bays[i].E) + Math.Abs(whole.Bays[i].N - halves.Bays[i].N), 0, 0.02);
            Assert.Equal(whole.Bays[i].Heading, halves.Bays[i].Heading, 3);
        }
    }

    /// <summary>
    /// <see cref="AcrossSeam"/>'s street split by a side street 30 m past the seam (x 1030), a zebra on its west arm 12 m from that
    /// junction and a bus stop on the street's south kerb 15 m short of the seam: the junction is the east tile's, the stop the west
    /// tile's, and each keeps the kerb clear on both sides of the seam (#2514).
    /// </summary>
    private static RoadDesign SeamWithCrossingAndStop()
    {
        var d = AcrossSeam();
        d.Name = "kerb-seam-stops";
        d.Buildings.RemoveAll(b => b.Max.E > 1030 - 8 && b.Min.E < 1030 + 8 && b.Min.N > 500);
        d.Roads.RemoveAll(r => r.Id == "R");
        d.Roads.AddRange(
        [
            new DesignRoad { Id = "RW", Points = [new(700, 500), new(1030, 500)], Class = "4m Strasse", Importance = "k_W", Owner = "Gemeinde", Highway = "residential" },
            new DesignRoad { Id = "RE", Points = [new(1030, 500), new(1300, 500)], Class = "4m Strasse", Importance = "k_W", Owner = "Gemeinde", Highway = "residential" },
            new DesignRoad { Id = "S", Points = [new(1030, 500), new(1030, 800)], Class = "4m Strasse", Importance = "k_W", Owner = "Gemeinde", Highway = "residential" },
        ]);
        d.Crossings = [new DesignCrossing { Id = "Z", Road = "RW", Along = 318 }];
        d.BusStops = [new DesignBusStop { Id = "B", At = new(985, 500), Toward = new(1000, 500), Side = 1 }];
        return d;
    }

    /// <summary>A design's kerbside bays in the plane (x east, y north off the area's origin), sorted, and what the report counted.</summary>
    private static (List<(float X, float Y, float Heading)> Bays, int Counted) KerbBaysOf(RoadDesign design, int blockSize)
    {
        var build = DesignBuild.Run(design, new DesignBuildOptions(BlockSize: blockSize));
        var bays = new List<(float, float, float)>();
        foreach (var t in build.RoadTiles)
            foreach (var b in t.Parking.Where(b => (b.Flags & ParkingBayFlags.Kerbside) != 0))
                bays.Add(((float)Math.Round(t.Id.E * 1000.0 + b.X - design.Area.Origin.E, 2), (float)Math.Round(t.Id.N * 1000.0 + 1000 - b.Z - design.Area.Origin.N, 2), b.Heading));
        return (bays.OrderBy(b => b.Item1).ThenBy(b => b.Item2).ToList(), build.Stats.Network.Kerb.Bays);
    }

    [Fact]
    public void A_crosswalk_or_stop_across_a_block_edge_cuts_the_same_bays_whatever_the_blocks()
    {
        // #2514: a block cut its strips clear of only the zebras and stops it wrote itself, so a stretch across a block's edge was cut
        // and centred two ways (the Lausanne patch: about 1,400 of 3,850 bays moved between blocks of 6 and 1 km)
        var design = SeamWithCrossingAndStop();
        var whole = KerbBaysOf(design, 2);
        var halves = KerbBaysOf(design, 1);
        // bays on the split street west and east of the seam
        Assert.Contains(whole.Bays, b => b.X < 960 && Math.Abs(b.Y - 500) < 9);
        Assert.Contains(whole.Bays, b => b.X > 1040 && Math.Abs(b.Y - 500) < 9);
        // none on the zebra or the 5 m before it, none within the stop's 15 m
        Assert.DoesNotContain(whole.Bays, b => Math.Abs(b.X - 1018) < 1.5 + TileRewriter.KerbZebraClear && Math.Abs(b.Y - 500) < 9);
        Assert.DoesNotContain(whole.Bays, b => Math.Abs(b.X - 985) < TileRewriter.KerbStopClear && b.Y < 500 && b.Y > 491);
        // the same bays, each counted once, with a block a tile
        Assert.Equal(whole.Bays.Count, whole.Counted);
        Assert.Equal(halves.Bays.Count, halves.Counted);
        Assert.Equal(whole.Bays.Count, halves.Bays.Count);
        for (int i = 0; i < whole.Bays.Count; i++)
        {
            Assert.InRange(Math.Abs(whole.Bays[i].X - halves.Bays[i].X) + Math.Abs(whole.Bays[i].Y - halves.Bays[i].Y), 0, 0.02);
            Assert.Equal(whole.Bays[i].Heading, halves.Bays[i].Heading, 3);
        }
    }

    [Fact]
    public void Houses_at_the_kerb_leave_no_room_for_a_strip()
    {
        var build = DesignBuild.Run(Residential(houseOff: 5));
        Assert.DoesNotContain(Assert.Single(build.RoadTiles).Parking, b => (b.Flags & ParkingBayFlags.Kerbside) != 0);
    }
}
