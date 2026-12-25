using UnitSport.Terrain.Format;
using Xunit;
using static UnitSport.Terrain.Format.HouseRowRule;

namespace UnitSport.Tests;

/// <summary>#2711 (S40): which solids are rows of houses, which houses stand in them, and where their stretches are cut.</summary>
public class HouseRowRuleTests
{
    private static readonly ushort Before1919 = EntranceYear.Of(null, 8011), P1919_45 = EntranceYear.Of(null, 8012),
        P1961_70 = EntranceYear.Of(null, 8014), P1991_95 = EntranceYear.Of(null, 8018);

    private static ushort Y(int year) => EntranceYear.Of(year, null);

    /// <summary>A flat-roofed box solid, x0..x1 by z0..z1, its walls from 400 to 400 + height.</summary>
    private static Building Box(BuildingKind kind, uint egid, float x0, float z0, float x1, float z1, float height, ushort year = 0)
    {
        float top = 400 + height;
        return new Building
        {
            Kind = kind, Egid = egid, YearBuilt = year, MinY = 400, MaxY = top,
            Triangles = [x0, top, z0, x1, top, z0, x0, top, z1, x1, top, z0, x1, top, z1, x0, top, z1],
        };
    }

    /// <summary>Doors along the solid's north facade (z 100.6), 20 m apart from x 110, one per (year, class).</summary>
    private static List<Entrance> Doors(params (ushort Year, ushort Class)[] houses)
    {
        var doors = new List<Entrance>();
        for (int i = 0; i < houses.Length; i++)
            doors.Add(new Entrance((uint)(900001 + i), 0, (2 * i + 2).ToString(), 110f + 20f * i, 100.6f, houses[i].Year, houses[i].Class));
        return doors;
    }

    private static readonly Building Row = Box(BuildingKind.Annex, 280016782, 100, 100, 180, 120, 14f);

    [Fact]
    public void An_old_row_and_houses_of_different_years_are_split()
    {
        // an old row: most houses before 1919, one rebuilt in 1932
        Assert.Equal(Verdict.OldRow, Read(Row, Doors((Before1919, 1110), (Before1919, 1110), (Y(1850), 1110), (Y(1932), 1122))));
        // Coppet's Grand-Rue 16-24: before 1919, 1910, 1930, 1961, 2015, houses and flats (middle year 1930)
        Assert.Equal(Verdict.MixedYears, Read(Row, Doors((Before1919, 1110), (Y(1910), 1110), (Y(1930), 1122), (Y(1961), 1110), (Y(2015), 1122))));
        // Ami-Argand: 1919-45, 2000, 2002, all flats: built at different times
        Assert.Equal(Verdict.MixedYears, Read(Row, Doors((P1919_45, 1122), (Y(2000), 1122), (Y(2002), 1122))));
        Assert.True(Splits(Verdict.OldRow) && Splits(Verdict.MixedYears) && Splits(Verdict.OldRecord));
    }

    [Fact]
    public void Blocks_of_flats_of_one_design_and_complexes_are_left_whole()
    {
        // Le Lignon: a period 1961-70 and a precise 1968 overlap, no spread
        Assert.Equal(Verdict.OneDesign, Read(Row, Doors((P1961_70, 1122), (Y(1968), 1122), (P1961_70, 1122), (Y(1966), 1122))));
        // Le Lignon's long block on the full v2 set: 64 stairwells, 51 in 1961-70 or 1971-80, the register's strays besides
        var lignon = new List<(ushort, ushort)>();
        for (int i = 0; i < 44; i++) lignon.Add((P1961_70, 1122));
        for (int i = 0; i < 7; i++) lignon.Add((EntranceYear.Of(null, 8015), 1122));
        for (int i = 0; i < 8; i++) lignon.Add((Before1919, 1122));
        for (int i = 0; i < 3; i++) lignon.Add((EntranceYear.Of(null, 8013), 1122));
        for (int i = 0; i < 2; i++) lignon.Add((EntranceYear.Of(null, 8019), 1122));
        Assert.Equal(Verdict.OneDesign, Read(Box(BuildingKind.Commercial, 280000777, 100, 100, 1400, 120, 74f), Doors([.. lignon])));
        // a shorter row's odd house is a real one: a 1966 block with an 1896 house at its end is split
        Assert.Equal(Verdict.MixedYears, Read(Row, Doors((Y(1966), 1122), (Y(1966), 1122), (Y(1966), 1122), (Y(1896), 1122))));
        // wide periods meet any window: an old street of "before 1919" and "1919-1945" houses is no slab of one design
        var street = new List<(ushort, ushort)>();
        for (int i = 0; i < 6; i++) street.Add((Before1919, 1122));
        for (int i = 0; i < 6; i++) street.Add((P1919_45, 1122));
        street.Add((Y(1903), 1122));
        street.Add((Y(1958), 1122));
        Assert.NotEqual(Verdict.OneDesign, Read(Box(BuildingKind.Apartment, 280000778, 100, 100, 400, 120, 14f), Doors([.. street])));
        // Chêne-Bourg, Rue de Genève: an estate built in phases, 1970 to 1980, all flats
        Assert.Equal(Verdict.OneDesign, Read(Row, Doors((Y(1970), 1122), (Y(1972), 1122), (Y(1978), 1122), (Y(1980), 1122))));
        // Chemin de Bédex: terraced houses of 1991-95; their 2010 shed is no street building and widens nothing
        Assert.Equal(Verdict.OneDesign, Read(Row, Doors((P1991_95, 1110), (P1991_95, 1110), (P1991_95, 1110), (Y(2010), 1274))));
        // a works holding other works' doors
        Assert.Equal(Verdict.Complex, Read(Row, Doors((Y(1960), 1251), (Y(1975), 1252), (Y(1990), 1251), (Y(1930), 1110))));
        // two other houses: a pair, not a row; and houses whose years are not known
        Assert.Equal(Verdict.Whole, Read(Row, Doors((Y(1800), 1110), (Y(1990), 1110))));
        Assert.Equal(Verdict.NoYears, Read(Row, Doors((0, 1110), (0, 1110), (Y(1900), 1110))));
        Assert.False(Splits(Verdict.OneDesign) || Splits(Verdict.Complex) || Splits(Verdict.Whole) || Splits(Verdict.NoYears));
    }

    [Fact]
    public void Without_classes_only_an_old_record_is_split()
    {
        // address files before #2724: every year and class unknown; the solid's own record decides
        var unknown = Doors((0, 0), (0, 0), (0, 0), (0, 0));
        Assert.Equal(Verdict.OldRecord, Read(Box(BuildingKind.Annex, 1, 100, 100, 180, 120, 14f, 1850), unknown));
        Assert.Equal(Verdict.Whole, Read(Box(BuildingKind.Industrial, 1, 100, 100, 180, 120, 14f, 1850), unknown));
        Assert.Equal(Verdict.Whole, Read(Box(BuildingKind.Apartment, 1, 100, 100, 180, 120, 14f, 1970), unknown));
        Assert.Equal(Verdict.Whole, Read(Box(BuildingKind.Annex, 1, 100, 100, 180, 120, 14f, 0), unknown));
    }

    [Fact]
    public void A_rows_houses_are_its_street_buildings_doors_by_egid()
    {
        var tile = new BuildingTile { Id = new TileId(2504, 1130), Buildings = [Row, Box(BuildingKind.House, 7, 300, 300, 320, 320, 9f)] };
        var doors = Doors((Before1919, 1110), (Y(1910), 1110), (Y(1930), 1122), (Y(1961), 1110));
        doors.Add(new Entrance(900002, 0, "4a", 135f, 100.6f, Y(1910), 1110));   // the second house's second door
        doors.Add(new Entrance(900009, 0, "6.1", 150f, 100.6f, Y(1990), 1242));  // a sub-numbered garage: no house
        doors.Add(new Entrance(900010, 0, "1", 310f, 299.4f, Y(1950), 1110));     // the house over the road's own
        var rows = Rows(tile, doors);
        Assert.Null(rows[1]);
        var row = Assert.IsType<House[]>(rows[0]);
        Assert.Equal([900001u, 900002u, 900003u, 900004u], row.Select(h => h.Egid));
        Assert.Equal(2, row[1].Doors.Length);
        Assert.Equal(Y(1930), row[2].Year);
        // no addresses, or a block of flats of one design: no row
        Assert.All(Rows(tile, null), Assert.Null);
        Assert.All(Rows(tile, Doors((P1961_70, 1122), (Y(1968), 1122), (P1961_70, 1122))), Assert.Null);
    }

    [Fact]
    public void A_wall_run_is_cut_halfway_between_doors_on_a_gap_between_windows()
    {
        // an 80 m run of 25 columns of 3.2 m, four houses' doors at 10, 30, 50 and 70 m
        var cut = Stretches(80f, [(10f, 0), (30f, 1), (50f, 2), (70f, 3)], 3.2f);
        Assert.Equal([0, 1, 2, 3], cut.Select(s => s.House));
        Assert.Equal(0f, cut[0].U0);
        Assert.Equal(80f, cut[^1].U1);
        for (int k = 1; k < cut.Count; k++)
        {
            Assert.Equal(cut[k - 1].U1, cut[k].U0);
            float columns = cut[k].U0 / 3.2f;
            Assert.True(MathF.Abs(columns - MathF.Round(columns)) < 1e-4f, $"cut at {cut[k].U0} is not between windows");
            Assert.True(MathF.Abs(cut[k].U0 - 20f * k) <= 1.6f + 1e-4f, $"cut at {cut[k].U0} is not halfway");
        }
    }

    [Fact]
    public void Doors_of_one_house_meet_and_a_house_with_no_column_joins_its_neighbour()
    {
        // house 1's two doors stand at its middle (20 m); house 2's door (21 m) stands between them and house 3's 0.5 m past
        // house 1's last: no cut keeps clear of their doors, so both join house 1's stretch
        var cut = Stretches(40f, [(5f, 0), (18f, 1), (22f, 1), (21f, 2), (22.5f, 3)], 4f);
        Assert.Equal([0, 1], cut.Select(s => s.House));
        Assert.Equal([new Stretch(0f, 12f, 0), new Stretch(12f, 40f, 1)], cut);
        // a house 4 m columns from its neighbour gets its own: the cut at the window gap between them
        Assert.Equal([new Stretch(0f, 12f, 0), new Stretch(12f, 28f, 1), new Stretch(28f, 40f, 2)],
            Stretches(40f, [(5f, 0), (18f, 1), (22f, 1), (34f, 2)], 4f));
        // the stretches are the same whatever order the doors come in
        Assert.Equal(cut, Stretches(40f, [(22.5f, 3), (21f, 2), (22f, 1), (5f, 0), (18f, 1)], 4f));
        // a run with no door is one stretch, of no house
        Assert.Equal([new Stretch(0f, 12f, -1)], Stretches(12f, [], 3f));
    }

    [Fact]
    public void A_door_is_on_a_run_within_a_few_metres_of_it()
    {
        Assert.Equal(30f, Along(100, 100, 180, 100, 130, 100.6f));
        Assert.Equal(0f, Along(100, 100, 180, 100, 98.5f, 101f));
        Assert.Null(Along(100, 100, 180, 100, 130, 106f));
        Assert.Null(Along(100, 100, 180, 100, 190, 100f));
    }

    [Fact]
    public void Neighbours_of_one_design_share_a_stretch()
    {
        // #2711, the full v2 set's random mixed rows: a 1960s block's stairwells and a 1990s block's are one facade each,
        // between other years; old houses of one period never join (their row splits), nor different classes
        HouseRowRule.House H(ushort year, ushort cls) => new(1, year, cls, []);
        var houses = new[]
        {
            H(Y(1960), 1122), H(P1961_70, 1122), H(Y(1996), 1122), H(P1991_95, 1122),
            H(Before1919, 1122), H(Before1919, 1122), H(Y(1997), 1230), H(Y(1997), 1122),
        };
        var cut = new List<HouseRowRule.Stretch>();
        for (int k = 0; k < houses.Length; k++) cut.Add(new HouseRowRule.Stretch(k * 10f, k * 10f + 10f, k));
        Assert.Equal(
            [new HouseRowRule.Stretch(0f, 20f, 0), new HouseRowRule.Stretch(20f, 40f, 2), new HouseRowRule.Stretch(40f, 50f, 4),
             new HouseRowRule.Stretch(50f, 60f, 5), new HouseRowRule.Stretch(60f, 70f, 6), new HouseRowRule.Stretch(70f, 80f, 7)],
            HouseRowRule.JoinDesigns(cut, houses));
        Assert.False(HouseRowRule.SameDesign(H(P1919_45, 1122), H(Y(1930), 1122)));   // a 27-year period says nothing
        Assert.False(HouseRowRule.SameDesign(H(EntranceYear.Unknown, 1122), H(Y(1965), 1122)));
    }

    [Fact]
    public void Every_door_of_a_split_row_stays_in_its_own_house()
    {
        // #2711: a cut never moves a door into its neighbour's stretch or through its opening, so each entrance keeps its
        // house and the interior behind it (the doors and their rooms are the solid's, never cut). Doors 2 m apart with
        // 3.2 m columns: the nearest window gap (9.6) would put house 0's door at 10 in house 1's colours
        var cut = Stretches(40f, [(10f, 0), (12f, 1), (30f, 2)], 3.2f);
        Assert.All(cut, s => Assert.True(s.U1 - s.U0 >= 3.2f - 1e-3f));
        var rnd = new Random(2711);
        for (int trial = 0; trial < 500; trial++)
        {
            float length = 20f + (float)rnd.NextDouble() * 100f, column = 2.5f + (float)rnd.NextDouble() * 2f;
            var doors = new List<(float U, int House)>();
            int houses = 2 + rnd.Next(8);
            for (int h = 0; h < houses; h++)
            {
                float u = (float)rnd.NextDouble() * length;
                doors.Add((u, h));
                if (rnd.Next(4) == 0) doors.Add((Math.Min(length, u + 1f + (float)rnd.NextDouble() * 4f), h));   // a second door
            }
            var stretches = Stretches(length, doors, column);
            foreach (var (u, house) in doors)
            {
                var s = stretches.First(x => u >= x.U0 && u <= x.U1);
                // its own house's stretch, or one its house joined (no room for a cut between them)
                if (s.House != house)
                    Assert.DoesNotContain(stretches, x => x.House == house);
                // never through a joint
                if (s.U0 > 0f) Assert.True(u - s.U0 >= DoorClear - 1e-3f, $"door at {u} by the cut at {s.U0}");
                if (s.U1 < length) Assert.True(s.U1 - u >= DoorClear - 1e-3f, $"door at {u} by the cut at {s.U1}");
            }
        }
    }
}
