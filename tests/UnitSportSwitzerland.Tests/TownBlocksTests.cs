using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>#2385: town blocks filed as a shed, a garage, a works or a barn are read as buildings of unknown use.</summary>
public class TownBlocksTests
{
    [Fact]
    public void TownBlocksAreReadOnlyInTownsWhenTall()
    {
        // the audit's walls: Nyon's 23 m annex, Lausanne's 35 m garage, Pâquis' 28 m works
        Assert.True(TownBlocks.Reads(BuildingKind.Annex, 23.3f, SettlementClass.OldTown));
        Assert.True(TownBlocks.Reads(BuildingKind.Garage, 34.7f, SettlementClass.OldTown));
        Assert.True(TownBlocks.Reads(BuildingKind.Industrial, 28f, SettlementClass.CityResidential));
        Assert.True(TownBlocks.Reads(BuildingKind.Agricultural, 12f, SettlementClass.CityCentre));
        // a garage row or a shed keeps its kind, even in town
        Assert.False(TownBlocks.Reads(BuildingKind.Garage, 6.1f, SettlementClass.OldTown));
        Assert.False(TownBlocks.Reads(BuildingKind.Annex, 4f, SettlementClass.CityCentre));
        // outside towns nothing changes: a barn in a village, a works in a suburb
        Assert.False(TownBlocks.Reads(BuildingKind.Agricultural, 14f, SettlementClass.Village));
        Assert.False(TownBlocks.Reads(BuildingKind.Industrial, 20f, SettlementClass.Suburb));
        Assert.False(TownBlocks.Reads(BuildingKind.Garage, 20f, SettlementClass.MountainVillage));
        // the kinds that already have storeys are not touched
        Assert.False(TownBlocks.Reads(BuildingKind.Apartment, 20f, SettlementClass.OldTown));
        Assert.False(TownBlocks.Reads(BuildingKind.UnderConstruction, 20f, SettlementClass.OldTown));
    }

    [Fact]
    public void Village_barns_filed_as_garages_are_read_as_barns()
    {
        // #2531: Gy's 10 m barn and Coinsins' 6 m remise of 1850, both filed as 1242
        Assert.True(TownBlocks.ReadsBarn(BuildingKind.Garage, 10.1f, SettlementClass.Village));
        Assert.True(TownBlocks.ReadsBarn(BuildingKind.Garage, 5.98f, SettlementClass.Village, 1850));
        Assert.True(TownBlocks.ReadsBarn(BuildingKind.Garage, 4.6f, SettlementClass.Hamlet, 1730));
        Assert.True(TownBlocks.ReadsBarn(BuildingKind.Garage, 6f, SettlementClass.Hamlet));
        Assert.True(TownBlocks.ReadsBarn(BuildingKind.Garage, 7.5f, SettlementClass.OpenCountry));
        Assert.True(TownBlocks.ReadsBarn(BuildingKind.Garage, 8f, SettlementClass.MountainVillage));
        // a real garage, even a double one under a pitched roof, stays a garage
        Assert.False(TownBlocks.ReadsBarn(BuildingKind.Garage, 4.5f, SettlementClass.Village));
        Assert.False(TownBlocks.ReadsBarn(BuildingKind.Garage, 5.2f, SettlementClass.Village, 1966));
        Assert.False(TownBlocks.ReadsBarn(BuildingKind.Garage, 3.5f, SettlementClass.Village, 1850));
        // a suburb's or a town's tall garage is not a barn
        Assert.False(TownBlocks.ReadsBarn(BuildingKind.Garage, 9f, SettlementClass.Suburb));
        Assert.False(TownBlocks.ReadsBarn(BuildingKind.Garage, 9f, SettlementClass.OldTown));
        // only garages: a works or a shed keeps its kind
        Assert.False(TownBlocks.ReadsBarn(BuildingKind.Industrial, 9f, SettlementClass.Village));
        Assert.False(TownBlocks.ReadsBarn(BuildingKind.Annex, 9f, SettlementClass.Village));
    }

    [Fact]
    public void Lowland_farm_buildings_are_barns_outside_towns()
    {
        RegionalLooks.LowlandOff = false;
        Building Farm(BuildingKind kind, ushort year, float height) =>
            new() { Kind = kind, YearBuilt = year, MinY = 400f, MaxY = 400f + height, Triangles = [0, 0, 0, 1, 0, 0, 0, 0, 1] };
        Assert.True(RegionalLooks.LowlandBarn(SettlementClass.Village, Farm(BuildingKind.Agricultural, 0, 11f), pitched: true));
        Assert.True(RegionalLooks.LowlandBarn(SettlementClass.OpenCountry, Farm(BuildingKind.Agricultural, 1850, 12f), pitched: true));
        Assert.True(RegionalLooks.LowlandBarn(SettlementClass.Suburb, Farm(BuildingKind.Annex, 1960, 4f), pitched: true));
        // a new farm shed is a steel hall, a flat roof no barn, a town's barn a town block
        Assert.False(RegionalLooks.LowlandBarn(SettlementClass.Village, Farm(BuildingKind.Agricultural, 1995, 9f), pitched: true));
        Assert.False(RegionalLooks.LowlandBarn(SettlementClass.Village, Farm(BuildingKind.Agricultural, 0, 9f), pitched: false));
        Assert.False(RegionalLooks.LowlandBarn(SettlementClass.OldTown, Farm(BuildingKind.Agricultural, 0, 9f), pitched: true));
        // a house is not a farm building
        Assert.False(RegionalLooks.LowlandBarn(SettlementClass.Village, Farm(BuildingKind.House, 0, 9f), pitched: true));
    }

    [Fact]
    public void ApplyKeepsEverythingButTheKind()
    {
        TownBlocks.Off = false;
        var shed = new Building { Kind = BuildingKind.Annex, Egid = 7, YearBuilt = 1650, Floors = 0, MinY = 400f, MaxY = 403f, Triangles = [0, 0, 0, 1, 0, 0, 0, 0, 1] };
        var tile = new BuildingTile { Id = new TileId(2507, 1137), Buildings = [shed] };
        // a lone 3 m shed: not a town block wherever it stands
        Assert.Equal(0, TownBlocks.Apply(tile));
        Assert.Same(shed, tile.Buildings[0]);
    }

    [Fact]
    public void Only_a_cadastre_records_kind_is_read_again()
    {
        // #2672: a 20 m "garage" filling a whole town tile is a town block when the GWR matched it (an EGID), but a
        // generated house (an earth leaf's, EGID 0) or a tank the cadastre files without a record keeps its kind
        TownBlocks.Off = false;
        Building Block(uint egid) => new()
        {
            Kind = BuildingKind.Garage, Egid = egid, Floors = 0, MinY = 400f, MaxY = 420f,
            Triangles = [0, 420, 0, 1000, 420, 0, 0, 420, 1000, 1000, 420, 0, 1000, 420, 1000, 0, 420, 1000],
        };
        var generated = new BuildingTile { Id = new TileId(2500, 1117), Buildings = [Block(0)] };
        Assert.Equal(0, TownBlocks.Apply(generated));
        Assert.Equal(BuildingKind.Garage, generated.Buildings[0].Kind);
    }
    /// <summary>A box solid, x0..x1 by z0..z1 in plan, from 400 m up <paramref name="height"/>: its roof and floor triangles.</summary>
    private static Building Box(BuildingKind kind, uint egid, float x0, float z0, float x1, float z1, float height) => new()
    {
        Kind = kind, Egid = egid, Floors = 0, MinY = 400f, MaxY = 400f + height,
        Triangles =
        [
            x0, 400f + height, z0, x1, 400f + height, z0, x0, 400f + height, z1,
            x1, 400f + height, z0, x1, 400f + height, z1, x0, 400f + height, z1,
        ],
    };

    [Fact]
    public void A_block_of_houses_under_a_minor_record_is_read_as_a_building_outside_towns()
    {
        // #2672: Coppet's Grand-Rue, twelve houses' doors on one 26 m solid the GWR files as an annex, in a village
        TownBlocks.Off = false;
        Assert.True(TownBlockRule.ReadsHouses(BuildingKind.Annex, 26.5f, 12));
        Assert.True(TownBlockRule.ReadsHouses(BuildingKind.Agricultural, 12f, 2));
        // one door (a farmhouse's in its barn's solid), a low row, a building with storeys: as they are
        Assert.False(TownBlockRule.ReadsHouses(BuildingKind.Annex, 26.5f, 1));
        Assert.False(TownBlockRule.ReadsHouses(BuildingKind.Garage, 6f, 4));
        Assert.False(TownBlockRule.ReadsHouses(BuildingKind.House, 12f, 4));

        var row = Box(BuildingKind.Annex, 280016782, 100, 100, 180, 120, 14f);
        var barn = Box(BuildingKind.Agricultural, 190000001, 300, 300, 330, 320, 12f);
        var tile = new BuildingTile { Id = new TileId(2504, 1130), Buildings = [row, barn] };
        var doors = new AddressTile
        {
            Streets = ["Grand-Rue"],
            Entrances =
            [
                new(808001, 0, "2", 110f, 100.6f),   // on the facade line, inside the solid
                new(808002, 0, "4", 130f, 99.2f),    // 0.8 m out in front: still this solid's
                new(808002, 0, "4a", 131f, 99.2f),   // the same house's second door counts once
                new(280016782, 0, "6", 150f, 100.5f),// the record's own door is not another building's
                new(808003, 0, "6.1", 160f, 100.5f), // a sub-number: the house's garage, not a house
                new(808004, 0, "6.2", 170f, 100.5f),
                new(190000002, 0, "1", 315f, 296f),  // 4 m off the barn: a neighbour's, not the barn's
            ],
        };
        Assert.Equal([2, 0], TownBlockRule.OtherEntrances(tile, doors.Entrances));
        Assert.Equal(1, TownBlocks.Apply(tile, doors));
        Assert.Equal(BuildingKind.Other, tile.Buildings[0].Kind);
        Assert.Equal(BuildingKind.Agricultural, tile.Buildings[1].Kind);
        // everything but the kind kept, and a second pass changes nothing (the leaves carry the kind, the game reads them again)
        Assert.Equal(row.Egid, tile.Buildings[0].Egid);
        Assert.Same(row.Triangles, tile.Buildings[0].Triangles);
        Assert.Equal(0, TownBlocks.Apply(tile, doors));
        // without entrances (a leaf with no address section) no block of houses is found
        var bare = new BuildingTile { Id = tile.Id, Buildings = [row, barn] };
        Assert.Equal(0, TownBlocks.Apply(bare));
    }

    [Fact]
    public void A_minor_record_with_a_residential_door_on_it_is_read_as_a_home()
    {
        // #3305: homes that stood as plain boxes in villages: an annex, a small works or a garage holding a house's door
        TownBlocks.Off = false;
        Building Solid(BuildingKind kind, uint egid, float x, float height = 9f) => Box(kind, egid, x, 100, x + 12, 110, height);
        Entrance Door(uint egid, float x, ushort cls, float z = 100.6f, string number = "2") => new(egid, 0, number, x + 6, z, EntranceYear.Unknown, cls);
        BuildingKind Read(BuildingKind kind, float height, params Entrance[] doors)
        {
            var tile = new BuildingTile { Id = new TileId(2504, 1130), Buildings = [Solid(kind, 280000001, 100, height)] };
            TownBlocks.Apply(tile, new AddressTile { Streets = [""], Entrances = doors });
            return tile.Buildings[0].Kind;
        }
        Assert.Equal(BuildingKind.Other, Read(BuildingKind.Annex, 9f, Door(901, 100, 1110)));
        Assert.Equal(BuildingKind.Other, Read(BuildingKind.Industrial, 9f, Door(901, 100, 1122)));
        // a low one, a shop's or a works' door, a class the file does not know, a house's garage (a sub-number)
        Assert.Equal(BuildingKind.Annex, Read(BuildingKind.Annex, 6f, Door(901, 100, 1110)));
        Assert.Equal(BuildingKind.Annex, Read(BuildingKind.Annex, 9f, Door(901, 100, 1230)));
        Assert.Equal(BuildingKind.Annex, Read(BuildingKind.Annex, 9f, Door(901, 100, 1251)));
        Assert.Equal(BuildingKind.Annex, Read(BuildingKind.Annex, 9f, Door(901, 100, EntranceClass.Unknown)));
        Assert.Equal(BuildingKind.Annex, Read(BuildingKind.Annex, 9f, Door(901, 100, 1110, number: "2.1")));
        // the neighbour's door, 0.8 m in front of the wall: near enough to be its solid's (#2672), not to make it a home
        Assert.Equal(BuildingKind.Annex, Read(BuildingKind.Annex, 9f, Door(901, 100, 1110, z: 99.2f)));
        // barns stay barns: a farmhouse's door is often on one, and a tall "garage" outside a town is one
        Assert.Equal(BuildingKind.Agricultural, Read(BuildingKind.Agricultural, 9f, Door(901, 100, 1110)));
        Assert.False(TownBlockRule.ReadsHome(BuildingKind.House, 9f, 120f, 1));
        Assert.True(TownBlockRule.ReadsHome(BuildingKind.Garage, 9f, 120f, 1));
        Assert.False(TownBlockRule.ReadsHome(BuildingKind.Garage, 9f, 120f, 0));
        // a works hall with a caretaker's door stays a works; an annex as big, a block of 18 flats among them, is a home
        Assert.False(TownBlockRule.ReadsHome(BuildingKind.Industrial, 18f, 7356f, 1));
        Assert.True(TownBlockRule.ReadsHome(BuildingKind.Industrial, 12f, 1000f, 2));
        Assert.True(TownBlockRule.ReadsHome(BuildingKind.Annex, 16f, 1104f, 1));
    }

    [Fact]
    public void The_dwellings_under_its_roof_decide_where_the_leaf_knows_them()
    {
        // #3305, step 2: 12 x 10 m solids of 9 m in a village
        TownBlocks.Off = false;
        BuildingKind Read(BuildingKind kind, int dwellings, bool door, bool known = true, float height = 9f, float width = 12f)
        {
            var b = Box(kind, 280000001, 100, 100, 100 + width, 110, height);
            var tile = new BuildingTile
            {
                Id = new TileId(2504, 1130), RegisterDwellings = known,
                Buildings = [new Building { Kind = b.Kind, Egid = b.Egid, MinY = b.MinY, MaxY = b.MaxY, Triangles = b.Triangles, Dwellings = (ushort)dwellings }],
            };
            Entrance[] doors = door ? [new(901, 0, "2", 106, 100.6f, EntranceYear.Unknown, 1110)] : [];
            TownBlocks.Apply(tile, new AddressTile { Streets = [""], Entrances = doors });
            // read again, as the game reads a leaf the build has read: nothing more changes
            var once = tile.Buildings[0].Kind;
            Assert.Equal(0, TownBlocks.Apply(tile, new AddressTile { Streets = [""], Entrances = doors }));
            Assert.Equal(dwellings, tile.Buildings[0].Dwellings);
            return once;
        }
        // several dwellings: a home without any door, a converted barn and the block filed under its garage too
        foreach (var kind in (BuildingKind[])[BuildingKind.Annex, BuildingKind.Industrial, BuildingKind.Agricultural, BuildingKind.Garage])
            Assert.Equal(BuildingKind.Other, Read(kind, 2, door: false));
        // but not a low one, nor a barn with a farmhouse at its end (60 x 10 m), nor a hall
        Assert.Equal(BuildingKind.Annex, Read(BuildingKind.Annex, 2, door: false, height: 6f));
        Assert.Equal(BuildingKind.Agricultural, Read(BuildingKind.Agricultural, 2, door: false, width: 60f));
        Assert.Equal(BuildingKind.Industrial, Read(BuildingKind.Industrial, 2, door: false, width: 130f));
        // one dwelling: the door decides, and never a barn's
        Assert.Equal(BuildingKind.Annex, Read(BuildingKind.Annex, 1, door: false));
        Assert.Equal(BuildingKind.Other, Read(BuildingKind.Annex, 1, door: true));
        Assert.Equal(BuildingKind.Agricultural, Read(BuildingKind.Agricultural, 1, door: true));
        // none: the door is a neighbour's, or of a house that is gone or planned
        Assert.Equal(BuildingKind.Annex, Read(BuildingKind.Annex, 0, door: true));
        // a leaf from before the count: the door alone, as in step 1
        Assert.Equal(BuildingKind.Other, Read(BuildingKind.Annex, 0, door: true, known: false));
        Assert.Equal(BuildingKind.Annex, Read(BuildingKind.Annex, 2, door: false, known: false));
    }

    [Fact]
    public void Each_entrance_names_the_solid_it_is_a_door_of()
    {
        // #2711: the door rule the blocks of houses, the house rows and the age gate share. Inside a solid or within reach of
        // it, the solid; no EGID, a sub-number (a garage) or out of reach, none
        var row = Box(BuildingKind.Annex, 280016782, 100, 100, 180, 120, 14f);
        var barn = Box(BuildingKind.Agricultural, 190000001, 300, 300, 330, 320, 12f);
        var tile = new BuildingTile { Id = new TileId(2504, 1130), Buildings = [row, barn] };
        Entrance[] doors =
        [
            new(808001, 0, "2", 110f, 100.6f),   // inside the solid, on its facade line
            new(808002, 0, "4", 130f, 99.2f),    // 0.8 m out in front
            new(280016782, 0, "6", 150f, 100.5f),// the record's own door: its solid's too
            new(808003, 0, "6.1", 160f, 100.5f), // a sub-number
            new(0, 0, "8", 170f, 100.5f),        // no EGID
            new(190000002, 0, "1", 315f, 296f),  // 4 m off the barn
            new(190000001, 0, "3", 315f, 310f),  // inside the barn
        ];
        Assert.Equal([0, 0, 0, -1, -1, -1, 1], TownBlockRule.DoorOwners(tile, doors));
        Assert.Empty(TownBlockRule.DoorOwners(tile, []));
    }

    [Fact]
    public void Only_street_buildings_doors_count_where_the_class_is_known()
    {
        // #2724: a works hall holding two other works' doors (Lancy, Morges) is not a block of houses; two houses' doors are, and
        // so are doors whose class the file does not know (files before version 2)
        var hall = Box(BuildingKind.Industrial, 280000001, 100, 100, 180, 120, 14f);
        var tile = new BuildingTile { Id = new TileId(2497, 1114), Buildings = [hall] };
        Entrance Door(uint egid, string number, float x, ushort cls) => new(egid, 0, number, x, 100.6f, EntranceYear.Unknown, cls);
        Assert.Equal([0], TownBlockRule.OtherEntrances(tile, [Door(901, "2", 110, 1251), Door(902, "4", 130, 1252)]));
        Assert.Equal([2], TownBlockRule.OtherEntrances(tile, [Door(901, "2", 110, 1122), Door(902, "4", 130, 1230)]));
        Assert.Equal([2], TownBlockRule.OtherEntrances(tile, [Door(901, "2", 110, EntranceClass.Unknown), Door(902, "4", 130, 0)]));
        Assert.Equal([1], TownBlockRule.OtherEntrances(tile, [Door(901, "2", 110, 1110), Door(902, "4", 130, 1263)]));
    }

    [Fact]
    public void The_leaf_build_writes_only_blocks_of_houses_in_the_leafs_own_frame()
    {
        // a leaf's anchor frame is centred: the solid at -40..40 m, its doors in the same frame
        var leaf = new List<Building>
        {
            Box(BuildingKind.Garage, 280000001, -40, -10, 40, 10, 15f),
            Box(BuildingKind.Garage, 280000002, 200, 200, 212, 208, 8f),   // a lone 8 m "garage": a barn, which the game reads
        };
        var doors = new List<Entrance> { new(1, 0, "", -20f, -9f), new(2, 0, "", 20f, -9f) };
        Assert.Equal(1, TownBlockRule.ApplyOnLeaf(leaf, doors));
        Assert.Equal(BuildingKind.Other, leaf[0].Kind);
        Assert.Equal(BuildingKind.Garage, leaf[1].Kind);
        Assert.Equal(-40f, leaf[0].Triangles[0]);   // the record keeps its own frame
        Assert.Equal(0, TownBlockRule.ApplyOnLeaf(leaf, doors));
    }

    [Fact]
    public void A_town_blocks_dress_follows_its_era()
    {
        // #2459: 19th-century blocks dressed in full, interwar plainer, post-war blocks only a roof edge
        Assert.Equal(FacadeDress.Historic, TownBlocks.DressOf(1890, BuildingKind.Apartment, SettlementClass.CityResidential));
        Assert.Equal(FacadeDress.Historic, TownBlocks.DressOf(1919, BuildingKind.Commercial, SettlementClass.CityCentre));
        Assert.Equal(FacadeDress.Interwar, TownBlocks.DressOf(1920, BuildingKind.Apartment, SettlementClass.CityCentre));
        Assert.Equal(FacadeDress.Interwar, TownBlocks.DressOf(1959, BuildingKind.Civic, SettlementClass.CityResidential));
        Assert.Equal(FacadeDress.Modern, TownBlocks.DressOf(1960, BuildingKind.Apartment, SettlementClass.CityResidential));
        // a block of unknown use (#2385) is dressed like its neighbours
        Assert.Equal(FacadeDress.Historic, TownBlocks.DressOf(1880, BuildingKind.Other, SettlementClass.OldTown));
        // no known year: an old town's block is historic, elsewhere in town interwar
        Assert.Equal(FacadeDress.Historic, TownBlocks.DressOf(0, BuildingKind.Apartment, SettlementClass.OldTown));
        Assert.Equal(FacadeDress.Interwar, TownBlocks.DressOf(0, BuildingKind.Apartment, SettlementClass.CityResidential));
        // villages, suburbs, works and churches keep their own look
        Assert.Equal(FacadeDress.None, TownBlocks.DressOf(1890, BuildingKind.Apartment, SettlementClass.Village));
        Assert.Equal(FacadeDress.None, TownBlocks.DressOf(1890, BuildingKind.Apartment, SettlementClass.Suburb));
        Assert.Equal(FacadeDress.None, TownBlocks.DressOf(1890, BuildingKind.Industrial, SettlementClass.OldTown));
        Assert.Equal(FacadeDress.None, TownBlocks.DressOf(1890, BuildingKind.Sacral, SettlementClass.OldTown));
    }

    [Fact]
    public void A_dressed_walls_frame_reads_as_a_wall_and_decodes()
    {
        Assert.Equal(0f, TownBlocks.DressFrame(FacadeDress.None, 12f));
        foreach (var dress in new[] { FacadeDress.Modern, FacadeDress.Interwar, FacadeDress.Historic })
            foreach (float len in new[] { 0f, 3.7f, 18.84f, 998.5f, 2400f })
            {
                float w = TownBlocks.DressFrame(dress, len);
                // every roof-kind test is w > 0.5 or w < 0.5: a dressed wall must stay below
                Assert.True(w < 0.5f);
                // the shader's decoding
                float rw = System.Math.Max(-w, 0f);
                float d = System.MathF.Floor(rw / 1000f + 1e-4f);
                Assert.Equal((int)dress, (int)d);
                Assert.Equal(System.Math.Min(len, 999f), rw - d * 1000f, 2);
            }
    }
}
