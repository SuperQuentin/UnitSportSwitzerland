using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;
using Xunit;

namespace UnitSport.Tests;

/// <summary>A solid read twice from two overlapping sheets goes; buildings that only look alike stay.</summary>
public class SolidTwinsTests
{
    /// <summary>A closed box, its corner at (x, z), w x d metres and h high: 12 triangles.</summary>
    private static Building Box(uint egid, float x, float z, float w, float d, float h, ushort year = 0, byte floors = 0,
        BuildingKind kind = BuildingKind.House)
    {
        float[] c = [x, z, x + w, z, x + w, z + d, x, z + d];
        var t = new List<float>();
        void Tri(float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz) =>
            t.AddRange([ax, ay, az, bx, by, bz, cx, cy, cz]);
        Tri(c[0], 0, c[1], c[2], 0, c[3], c[4], 0, c[5]); Tri(c[0], 0, c[1], c[4], 0, c[5], c[6], 0, c[7]);
        Tri(c[0], h, c[1], c[4], h, c[5], c[2], h, c[3]); Tri(c[0], h, c[1], c[6], h, c[7], c[4], h, c[5]);
        for (int i = 0; i < 4; i++)
        {
            int j = (i + 1) % 4;
            float ax = c[i * 2], az = c[i * 2 + 1], bx = c[j * 2], bz = c[j * 2 + 1];
            Tri(ax, 0, az, bx, 0, bz, bx, h, bz); Tri(ax, 0, az, bx, h, bz, ax, h, az);
        }
        return new Building { Egid = egid, Kind = kind, YearBuilt = year, Floors = floors, MinY = 0, MaxY = h, Triangles = [.. t] };
    }

    [Fact]
    public void The_same_solid_read_again_goes_even_a_centimetre_off()
    {
        var list = new List<Building> { Box(7, 10, 10, 12, 9, 8), Box(8, 40, 10, 6, 6, 5), Box(7, 10.01f, 10.02f, 12, 9, 8.04f) };
        Assert.Equal(1, SolidTwins.Drop(list));
        Assert.Equal([7u, 8u], list.Select(b => b.Egid));
    }

    [Fact]
    public void Two_buildings_of_one_egid_both_stay()
    {
        // one address, two blocks: the same plan and height side by side, 15 m apart
        var list = new List<Building> { Box(7, 10, 10, 12, 9, 8), Box(7, 25, 10, 12, 9, 8) };
        Assert.Equal(0, SolidTwins.Drop(list));
        // the same place, but a storey higher: an annexe drawn over the house, not the house again
        list = [Box(7, 10, 10, 12, 9, 8), Box(7, 10, 10, 12, 9, 11)];
        Assert.Equal(0, SolidTwins.Drop(list));
        Assert.Equal(2, list.Count);
    }

    [Fact]
    public void Solids_without_an_egid_are_left_alone()
    {
        var list = new List<Building> { Box(0, 10, 10, 12, 9, 8), Box(0, 10, 10, 12, 9, 8) };
        Assert.Equal(0, SolidTwins.Drop(list));
        Assert.Equal(2, list.Count);
    }

    [Fact]
    public void Of_two_twins_the_fuller_record_stays_in_the_first_ones_place()
    {
        var list = new List<Building>
        {
            Box(7, 10, 10, 12, 9, 8, kind: BuildingKind.Other),
            Box(8, 40, 10, 6, 6, 5),
            Box(7, 10, 10, 12, 9, 8, year: 1962, floors: 3, kind: BuildingKind.Apartment),
        };
        Assert.Equal(1, SolidTwins.Drop(list));
        Assert.Equal(2, list.Count);
        Assert.Equal((ushort)1962, list[0].YearBuilt);
        Assert.Equal(BuildingKind.Apartment, list[0].Kind);
        Assert.Equal(8u, list[1].Egid);
        // a tie keeps the first
        list = [Box(7, 10, 10, 12, 9, 8, year: 1900), Box(7, 10, 10, 12, 9, 8, floors: 2)];
        SolidTwins.Drop(list);
        Assert.Equal((ushort)1900, Assert.Single(list).YearBuilt);
    }

    [Fact]
    public void A_twin_cut_into_other_triangles_goes_and_the_finer_one_stays()
    {
        // the same house on two sheets, one copy with a roof triangle cut in two at its long edge's middle
        var coarse = Box(7, 10, 10, 12, 9, 8);
        var t = coarse.Triangles;
        float[] a = t[18..21], bv = t[21..24], c = t[24..27];
        float[] m = [(bv[0] + c[0]) / 2, (bv[1] + c[1]) / 2, (bv[2] + c[2]) / 2];
        var fine = new Building { Egid = 7, Kind = coarse.Kind, MinY = 0, MaxY = 8, Triangles = [.. t[..18], .. a, .. bv, .. m, .. a, .. m, .. c, .. t[27..]] };
        Assert.Equal(13, fine.TriangleCount);
        var list = new List<Building> { coarse, fine };
        Assert.Equal(1, SolidTwins.Drop(list));
        Assert.Equal(13, Assert.Single(list).TriangleCount);
    }
}
