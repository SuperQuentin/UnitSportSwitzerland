using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>#2252: the settlement class and the kerb slot allocator (docs/notes/world/kerb-slots.md).</summary>
public class KerbSlotsTests
{
    private static readonly TileId Tile = new(2600, 1200);

    private static Settlement.Sample S(float local, float wide, int count, float storeys, float old = 0, float work = 0,
        float house = 0, float farm = 0, float alt = 450) => new(local, wide, count, storeys, old, work, house, farm, alt);

    [Fact]
    public void ClassesFollowDensityAgeUseAndAltitude()
    {
        Assert.Equal(SettlementClass.OpenCountry, Settlement.Classify(S(0, 0, 0, 0)));
        Assert.Equal(SettlementClass.Hamlet, Settlement.Classify(S(0.05f, 0.02f, 8, 2)));
        Assert.Equal(SettlementClass.Village, Settlement.Classify(S(0.15f, 0.08f, 30, 2, farm: 0.2f)));
        Assert.Equal(SettlementClass.MountainVillage, Settlement.Classify(S(0.15f, 0.08f, 30, 2, farm: 0.2f, alt: 1300)));
        Assert.Equal(SettlementClass.Suburb, Settlement.Classify(S(0.15f, 0.1f, 80, 2, house: 0.8f)));
        Assert.Equal(SettlementClass.CityResidential, Settlement.Classify(S(0.25f, 0.2f, 120, 4.5f, house: 0.2f)));
        Assert.Equal(SettlementClass.CityCentre, Settlement.Classify(S(0.4f, 0.3f, 150, 5, work: 0.5f)));
        Assert.Equal(SettlementClass.OldTown, Settlement.Classify(S(0.45f, 0.3f, 150, 4, old: 0.6f)));
    }

    [Fact]
    public void AnEmptyTileIsOpenCountry()
    {
        var map = SettlementMap.Of(null, Tile);
        Assert.Equal(SettlementClass.OpenCountry, map.At(500, 500));
        Assert.Equal(SettlementClass.Village, SettlementMap.Uniform(Tile, SettlementClass.Village).At(10, 990));
    }

    /// <summary>A straight 8 m street with 2 m sidewalks along x, from 100 to 900 m at z = 500.</summary>
    private static RoadTile Street(float from = 100, float to = 900)
    {
        var attrs = new RoadAttributes(Flags: RoadAttrFlags.Urban, WidthCm: 800, LanesForward: 1, LanesBackward: 1,
            Left: new RoadSide(SidewalkDm: 20), Right: new RoadSide(SidewalkDm: 20));
        var seg = new RoadSegment
        {
            Class = RoadClass.Road, Surface = RoadSurface.Paved, Width = 8,
            Points = [from, 400, 500, (from + to) / 2, 400, 500, to, 400, 500], Attributes = attrs,
        };
        return new RoadTile { Id = Tile, Segments = [seg], Flags = RoadTileFlags.Network };
    }

    /// <summary>
    /// A split dual carriageway (#2440): two one-way 7 m carriageways along x at z = 496 and 504 (1 m between their edges),
    /// a 2 m sidewalk on each outer side and none on the inner ones.
    /// </summary>
    private static RoadTile DualCarriageway()
    {
        // each with its sidewalk on its right: the south one driving east (x up, its right +z), the north one west
        RoadSegment Half(float z, bool west)
        {
            var attrs = new RoadAttributes(Flags: RoadAttrFlags.Urban, WidthCm: 700, LanesForward: 2, OneWay: 1,
                Left: new RoadSide(), Right: new RoadSide(SidewalkDm: 20));
            return new RoadSegment
            {
                Class = RoadClass.Road, Surface = RoadSurface.Paved, Width = 7, Attributes = attrs,
                Points = west ? [900, 400, z, 500, 400, z, 100, 400, z] : [100, 400, z, 500, 400, z, 900, 400, z],
            };
        }
        return new RoadTile { Id = Tile, Segments = [Half(504, false), Half(496, true)], Flags = RoadTileFlags.Network };
    }

    [Fact]
    public void NothingBesideOneCarriagewayStandsInTheNext()
    {
        var slots = KerbSlots.FromTile(DualCarriageway(), SettlementMap.Uniform(Tile, SettlementClass.CityCentre));
        var got = new List<KerbSlot>();
        foreach (var kind in new[] { SlotKind.Bin, SlotKind.Lamp, SlotKind.Bench })
            got.AddRange(slots.Take(new SlotRequest(kind, 20) { Radius = 0.4f }));
        got.AddRange(slots.Take(new SlotRequest(SlotKind.Other, 25) { FromBack = 0.4f, Radius = 0.4f }));
        Assert.NotEmpty(got);
        // both carriageways span z 492.5..499.5 and 500.5..507.5: nothing's circle reaches into either
        foreach (var s in got)
            Assert.False(MathF.Abs(s.Z - 496) < 3.5f + 0.4f || MathF.Abs(s.Z - 504) < 3.5f + 0.4f, $"a slot at z {s.Z:0.00}");
        // the outer sidewalks still get theirs
        Assert.Contains(got, s => s.Z > 508);
        Assert.Contains(got, s => s.Z < 492);
    }

    private static float Gap(KerbSlot a, KerbSlot b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    [Fact]
    public void SlotsKeepTheirSpacingAndStayOnTheKerb()
    {
        var slots = KerbSlots.FromTile(Street(), SettlementMap.Uniform(Tile, SettlementClass.CityResidential));
        Assert.Equal(2, slots.Lines.Count);
        var got = slots.Take(new SlotRequest(SlotKind.Lamp, 30));
        Assert.NotEmpty(got);
        foreach (var side in got.GroupBy(s => s.RightOfSegment))
        {
            var row = side.OrderBy(s => s.X).ToList();
            Assert.InRange(row.Count, 20, 27);   // 800 m at 30 m, both ends kept clear
            for (int i = 1; i < row.Count; i++) Assert.True(row[i].X - row[i - 1].X >= 29.9f, $"gap {row[i].X - row[i - 1].X}");
            // on the sidewalk, 0.5 m in from the kerb: 4 m + 0.5 m from the axis
            foreach (var s in row) Assert.InRange(MathF.Abs(s.Z - 500), 4.3f, 4.7f);
        }
        // every slot clear of every other, also across requests
        var more = slots.Take(new SlotRequest(SlotKind.Bench, 12) { Radius = 0.8f });
        foreach (var a in got)
            foreach (var b in more) Assert.True(Gap(a, b) >= 1.2f - 1e-3f);
    }

    [Fact]
    public void StreetLampsLightA2mSidewalkStreetAndAVillageRoad()
    {
        // the game's own request (#2252: a stricter walkway left every 2 m sidewalk unlit, Geneva's residential streets)
        foreach (var (cls, spacing) in new[] { (SettlementClass.CityResidential, 30f), (SettlementClass.Village, 38f) })
        {
            var slots = KerbSlots.FromTile(Street(), SettlementMap.Uniform(Tile, cls));
            var got = new List<KerbSlot>();
            foreach (bool wide in new[] { true, false }) got.AddRange(slots.Take(StreetLamps.Request(wide, slots)));
            // an 8 m street: one side, a lamp every spacing along its 800 m, on the sidewalk
            Assert.Single(got.Select(s => s.RightOfSegment).Distinct());
            Assert.InRange(got.Count, (int)(700 / spacing), (int)(800 / spacing) + 1);
            Assert.All(got, s => Assert.True(s.OnSidewalk));
        }
    }

    private static RoadSegment Seg(RoadClass cls, float width, float z, byte sidewalkDm)
    {
        var attrs = new RoadAttributes(Flags: RoadAttrFlags.Urban, WidthCm: (ushort)(width * 100), LanesForward: 1, LanesBackward: 1,
            Left: new RoadSide(SidewalkDm: sidewalkDm), Right: new RoadSide(SidewalkDm: sidewalkDm));
        return new RoadSegment
        {
            Class = cls, Surface = RoadSurface.Paved, Width = width,
            Points = [100, 400, z, 500, 400, z, 900, 400, z], Attributes = attrs,
        };
    }

    [Fact]
    public void ALaneBesideALitBoulevardGetsNoSecondRow()
    {
        // #2286: a 10 m boulevard lit on both kerbs, a 3 m lane 11 m off its axis (a quay's lane), another 45 m off
        // (a promenade of its own), and the same near lane beside an 8 m street lit on one side only
        List<KerbSlot> Lamps(params RoadSegment[] segs)
        {
            var slots = KerbSlots.FromTile(new RoadTile { Id = Tile, Segments = [.. segs], Flags = RoadTileFlags.Network },
                SettlementMap.Uniform(Tile, SettlementClass.CityCentre));
            var got = new List<KerbSlot>();
            foreach (bool wide in new[] { true, false }) got.AddRange(slots.Take(StreetLamps.Request(wide, slots)));
            return got;
        }
        var lamps = Lamps(Seg(RoadClass.Major, 10, 500, 30), Seg(RoadClass.Lane, 3, 511, 0), Seg(RoadClass.Lane, 3, 545, 0));
        Assert.InRange(lamps.Count(s => MathF.Abs(s.Z - 500) < 8), 40, 60);    // the boulevard: both kerbs, every 28 m
        Assert.DoesNotContain(lamps, s => s.Z > 509 && s.Z < 520);             // the near lane: in the boulevard's light
        Assert.InRange(lamps.Count(s => s.Z > 540), 20, 30);                   // the far lane: its own row
        var beside8 = Lamps(Seg(RoadClass.Road, 8, 500, 20), Seg(RoadClass.Lane, 3, 511, 0));
        Assert.InRange(beside8.Count(s => s.Z > 509), 20, 30);                 // a one-sided street does not light it
    }

    [Fact]
    public void LampsFillTheHolesOfALitArea()
    {
        // a city quarter with a hamlet cell and an open 2x2 lawn inside it, and open country beyond column 20
        var cells = new SettlementClass[SettlementMap.Side * SettlementMap.Side];
        for (int r = 0; r < SettlementMap.Side; r++)
            for (int c = 0; c < SettlementMap.Side; c++)
                cells[r * SettlementMap.Side + c] = c < 20 ? SettlementClass.CityResidential : SettlementClass.OpenCountry;
        cells[5 * SettlementMap.Side + 5] = SettlementClass.Hamlet;
        foreach (var (r, c) in new[] { (10, 10), (10, 11), (11, 10), (11, 11) }) cells[r * SettlementMap.Side + c] = SettlementClass.OpenCountry;
        var lit = StreetLamps.Map(SettlementMap.FromCells(Tile, cells));
        Assert.Equal(SettlementClass.CityResidential, lit.Cell(5, 5));
        Assert.Equal(SettlementClass.CityResidential, lit.Cell(10, 10));
        Assert.Equal(SettlementClass.CityResidential, lit.Cell(11, 11));
        // the town's edge stays where it is: past it, open country keeps its dark roads
        Assert.Equal(SettlementClass.OpenCountry, lit.Cell(15, 21));
        Assert.Equal(SettlementClass.OpenCountry, lit.Cell(15, 30));
    }

    [Fact]
    public void DoorsAndDrivewaysAreKeptClear()
    {
        var slots = KerbSlots.FromTile(Street(), SettlementMap.Uniform(Tile, SettlementClass.CityResidential));
        // a garage door on the south facade at x = 300, its driveway down to the kerb
        slots.BlockDoor(300, 510, 0, -1, 3, vehicle: true);
        var got = slots.Take(new SlotRequest(SlotKind.Lamp, 10));
        Assert.DoesNotContain(got, s => s.Z > 500 && MathF.Abs(s.X - 300) < 2.5f);
    }

    [Fact]
    public void SlotsStandAtTheEndsOfKerbsideBays()
    {
        var roads = Street();
        // a strip of parallel bays along the south kerb (z = 504), 6 m each, centres 1.2 m out from it
        for (float x = 200; x <= 500; x += 6)
            roads.Parking.Add(new ParkingBay(x, 400, 502.8f, MathF.PI / 2, default, default));
        var slots = KerbSlots.FromTile(roads, SettlementMap.Uniform(Tile, SettlementClass.CityResidential));
        var got = slots.Take(new SlotRequest(SlotKind.Lamp, 30));
        var beside = got.Where(s => s.Z > 500 && s.X > 197 && s.X < 503).ToList();
        Assert.NotEmpty(beside);
        foreach (var s in beside)
        {
            float u = ((s.X - 200) % 6 + 6) % 6;
            float fromMiddle = 3 - MathF.Abs(u - 3);   // 0 beside a bay's middle, 3 at its end
            Assert.True(fromMiddle >= 1.9f, $"lamp at x {s.X} beside a bay's middle");
        }
    }

    [Fact]
    public void NoSpacingMeansNoSlots()
    {
        var slots = KerbSlots.FromTile(Street(), SettlementMap.Uniform(Tile, SettlementClass.OpenCountry));
        var got = slots.Take(new SlotRequest(SlotKind.Lamp, 0)
        {
            SpacingFor = c => c is SettlementClass.OpenCountry or SettlementClass.Hamlet ? 0 : 30,
        });
        Assert.Empty(got);
    }

    [Fact]
    public void StaggeredAndOneSided()
    {
        var map = SettlementMap.Uniform(Tile, SettlementClass.Village);
        var one = KerbSlots.FromTile(Street(), map).Take(new SlotRequest(SlotKind.Lamp, 38) { Sides = SlotSides.One });
        Assert.Single(one.Select(s => s.RightOfSegment).Distinct());
        var stag = KerbSlots.FromTile(Street(), map).Take(new SlotRequest(SlotKind.Lamp, 30) { Sides = SlotSides.Staggered });
        var right = stag.Where(s => s.RightOfSegment).Select(s => s.X).OrderBy(x => x).ToList();
        var left = stag.Where(s => !s.RightOfSegment).Select(s => s.X).OrderBy(x => x).ToList();
        Assert.NotEmpty(right);
        Assert.NotEmpty(left);
        // the left side sits between the right side's slots
        Assert.True(MathF.Abs(left[0] - right[0]) > 8f);
    }

    [Fact]
    public void TheAllocationIsDeterministic()
    {
        var map = SettlementMap.Uniform(Tile, SettlementClass.CityCentre);
        var a = KerbSlots.FromTile(Street(), map).Take(new SlotRequest(SlotKind.Lamp, 28) { Sides = SlotSides.Staggered });
        var b = KerbSlots.FromTile(Street(), map).Take(new SlotRequest(SlotKind.Lamp, 28) { Sides = SlotSides.Staggered });
        Assert.Equal(a, b);
    }
}
