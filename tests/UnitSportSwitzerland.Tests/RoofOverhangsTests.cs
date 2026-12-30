using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// Roof overhangs for Cartoon's High mesh detail (#1067): which roof edges get a strip, how far it
/// reaches and where the strips meet at the corners.
/// </summary>
public class RoofOverhangsTests
{
    private static readonly RoofOverhangs.Reach Reach = new(0.7f, 0.4f);

    private sealed class Solid
    {
        public readonly List<float> T = new();
        public void Tri(Vector3 a, Vector3 b, Vector3 c) => T.AddRange(new[] { a.X, a.Y, a.Z, b.X, b.Y, b.Z, c.X, c.Y, c.Z });
        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { Tri(a, b, c); Tri(a, c, d); }
        public Building Build(float top) => new() { Kind = BuildingKind.House, MinY = 0, MaxY = top, Triangles = T.ToArray() };
    }

    // a gabled box, ridge along x: walls to the eave, two gable ends, two roof faces
    private static Building Gabled(float x0, float x1, float z0, float z1, float eave, float ridge)
    {
        var s = new Solid();
        float zc = (z0 + z1) / 2;
        s.Quad(new(x0, 0, z1), new(x1, 0, z1), new(x1, eave, z1), new(x0, eave, z1));
        s.Quad(new(x1, 0, z0), new(x0, 0, z0), new(x0, eave, z0), new(x1, eave, z0));
        s.Quad(new(x0, 0, z0), new(x0, 0, z1), new(x0, eave, z1), new(x0, eave, z0));
        s.Tri(new(x0, eave, z0), new(x0, eave, z1), new(x0, ridge, zc));
        s.Quad(new(x1, 0, z1), new(x1, 0, z0), new(x1, eave, z0), new(x1, eave, z1));
        s.Tri(new(x1, eave, z1), new(x1, eave, z0), new(x1, ridge, zc));
        s.Quad(new(x0, eave, z1), new(x1, eave, z1), new(x1, ridge, zc), new(x0, ridge, zc));
        s.Quad(new(x1, eave, z0), new(x0, eave, z0), new(x0, ridge, zc), new(x1, ridge, zc));
        return s.Build(ridge);
    }

    private static BuildingTile Tile(params Building[] b) => new() { Id = new TileId(0, 0), Buildings = b.ToList() };

    private static List<RoofOverhangs.Strip> Plan(BuildingTile tile, int index) =>
        RoofOverhangs.Plan(tile.Buildings[index], index, Reach, new RoofCover(tile, _ => true));

    [Fact]
    public void A_gabled_house_gets_two_eaves_and_four_verges_but_nothing_along_the_ridge()
    {
        var strips = Plan(Tile(Gabled(0, 10, 0, 8, 6, 9)), 0);
        Assert.Equal(6, strips.Count);
        // the eaves run along x at the eave height; nothing at the ridge's height
        Assert.Equal(2, strips.Count(s => Mathf.IsEqualApprox(s.P.Y, 6f) && Mathf.IsEqualApprox(s.Q.Y, 6f)));
        Assert.DoesNotContain(strips, s => Mathf.IsEqualApprox(s.P.Y, 9f) && Mathf.IsEqualApprox(s.Q.Y, 9f));
    }

    [Fact]
    public void The_eave_and_the_verge_meet_at_one_corner_past_the_walls()
    {
        var strips = Plan(Tile(Gabled(0, 10, 0, 8, 6, 9)), 0);
        // the south-west corner (0, 6, 8): every strip ending there ends at the same point
        var corner = new Vector3(0, 6, 8);
        var ends = strips.SelectMany(s => new[] { (s.P, s.OuterP), (s.Q, s.OuterQ) })
            .Where(e => e.Item1.DistanceTo(corner) < 1e-3f).Select(e => e.Item2).ToList();
        Assert.Equal(2, ends.Count);
        Assert.True(ends[0].DistanceTo(ends[1]) < 1e-3f, $"{ends[0]} vs {ends[1]}");
        // west of the gable by the verge's reach (horizontal), south of and below the eave
        Assert.Equal(-Reach.Verge, ends[0].X, 3);
        Assert.True(ends[0].Z > 8.3f && ends[0].Y < 6f, ends[0].ToString());
        // 0.7 m down the slope: the slope is 3 m up over 4 m across
        Assert.Equal(8f + 0.7f * 0.8f, ends[0].Z, 3);
        Assert.Equal(6f - 0.7f * 0.6f, ends[0].Y, 3);
    }

    [Fact]
    public void Verges_meet_at_the_ridge_of_the_gable()
    {
        var strips = Plan(Tile(Gabled(0, 10, 0, 8, 6, 9)), 0);
        var apex = new Vector3(0, 9, 4);
        var ends = strips.SelectMany(s => new[] { (s.P, s.OuterP), (s.Q, s.OuterQ) })
            .Where(e => e.Item1.DistanceTo(apex) < 1e-3f).Select(e => e.Item2).ToList();
        Assert.Equal(2, ends.Count);
        Assert.True(ends[0].DistanceTo(new Vector3(-Reach.Verge, 9, 4)) < 1e-3f, ends[0].ToString());
        Assert.True(ends[1].DistanceTo(new Vector3(-Reach.Verge, 9, 4)) < 1e-3f, ends[1].ToString());
    }

    [Fact]
    public void Terraced_houses_keep_no_verge_over_the_neighbours_roof()
    {
        var tile = Tile(Gabled(0, 10, 0, 8, 6, 9), Gabled(10, 20, 0, 8, 6, 9));
        var west = Plan(tile, 0);
        // the party wall at x = 10: no verge reaches past it, the far gable keeps its own
        Assert.DoesNotContain(west, s => s.OuterP.X > 10.01f || s.OuterQ.X > 10.01f);
        Assert.Contains(west, s => s.OuterP.X < -0.3f);
        Assert.Equal(4, west.Count);
    }

    [Fact]
    public void A_taller_house_keeps_its_verge_over_a_clearly_lower_neighbour()
    {
        // west: eave 6, ridge 9; east: eave 8, ridge 12, its west gable on the party wall at x = 10
        var tile = Tile(Gabled(0, 10, 0, 8, 6, 9), Gabled(10, 20, 0, 8, 8, 12));
        var east = Plan(tile, 1);
        // both its gables' verges (and its two eaves): the west ones reach over the lower roof
        Assert.Equal(6, east.Count);
        Assert.Contains(east, s => s.OuterP.X < 9.7f && s.OuterQ.X < 9.7f);
        // the lower house's verge would run into the taller one's wall: none past x = 10
        var west = Plan(tile, 0);
        Assert.DoesNotContain(west, s => s.OuterP.X > 10.01f || s.OuterQ.X > 10.01f);
    }

    [Fact]
    public void A_neighbour_only_a_little_lower_still_loses_the_verge()
    {
        // 40 cm lower: the soffit would hang less than the clearance over it
        var tile = Tile(Gabled(0, 10, 0, 8, 6, 9), Gabled(10, 20, 0, 8, 6.4f, 9.4f));
        var east = Plan(tile, 1);
        Assert.DoesNotContain(east, s => s.OuterP.X < 9.99f || s.OuterQ.X < 9.99f);
        Assert.Equal(4, east.Count);
    }

    [Fact]
    public void A_lean_to_has_no_overhang_along_the_wall_it_leans_on()
    {
        // a shed's roof climbing from 2.5 m at x = 0 to 4 m at x = 3, against a wall there
        var s = new Solid();
        s.Quad(new(0, 2.5f, 0), new(0, 2.5f, 4), new(3, 4, 4), new(3, 4, 0));
        var strips = Plan(Tile(s.Build(4)), 0);
        Assert.Equal(3, strips.Count);
        Assert.DoesNotContain(strips, st => Mathf.IsEqualApprox(st.P.X, 3f) && Mathf.IsEqualApprox(st.Q.X, 3f));
    }

    [Fact]
    public void A_flat_roof_gets_none()
    {
        var s = new Solid();
        s.Quad(new(0, 5, 0), new(10, 5, 0), new(10, 5, 8), new(0, 5, 8));
        Assert.Empty(Plan(Tile(s.Build(5)), 0));
    }

    // the roof faces a rounding step splits (#3484): a gabled house whose west roof corners stand `dy` off the plane
    private static Building Uneven(float dy)
    {
        var s = new Solid();
        s.Quad(new(500, 6, 508), new(510, 6, 508), new(510, 9, 504), new(500, 9 + dy, 504));
        s.Quad(new(510, 6, 500), new(500, 6, 500), new(500, 9 + dy, 504), new(510, 9, 504));
        return s.Build(9);
    }

    [Fact]
    public void A_flat_face_split_by_the_rounding_keeps_its_corners()
    {
        // some height within 2 cm of the plane puts the face's two triangles either side of a rounding step
        var split = Enumerable.Range(1, 40).Select(i => Uneven(i * 0.0005f)).First(b =>
        {
            var keys = Enumerable.Range(0, 2).Select(t => { var (a, c, d) = b.Tri(t); RoofOverhangs.PitchedRoof(a, c, d, out _, out _, out var key); return key; }).ToArray();
            return keys[0] != keys[1];
        });
        var whole = Plan(Tile(Uneven(0)), 0);
        var strips = Plan(Tile(split), 0);
        Assert.Equal(6, whole.Count);
        Assert.Equal(whole.Count, strips.Count);
        var ends = whole.SelectMany(s => new[] { s.OuterP, s.OuterQ }).ToList();
        Assert.All(strips.SelectMany(s => new[] { s.OuterP, s.OuterQ }), e => Assert.True(ends.Min(w => w.DistanceTo(e)) < 0.05f, $"{e} is no corner of the unsplit roof"));
        // one face, one plane: its tile courses measure from one eave
        Assert.Equal(2, strips.Select(s => s.Plane).Distinct().Count());
    }

    [Fact]
    public void Two_faces_a_few_degrees_apart_stay_two()
    {
        // a roof with a kink: 37 degrees below, 30 above
        var s = new Solid();
        s.Quad(new(0, 6, 8), new(10, 6, 8), new(10, 7.5f, 6), new(0, 7.5f, 6));
        s.Quad(new(0, 7.5f, 6), new(10, 7.5f, 6), new(10, 8.65f, 4), new(0, 8.65f, 4));
        var planes = new RoofPlanes();
        planes.Read(s.Build(9));
        Assert.True(planes.Of(0, out var low));
        Assert.True(planes.Of(1, out var low2));
        Assert.True(planes.Of(2, out var high));
        Assert.Equal(low, low2);
        Assert.NotEqual(low.Key, high.Key);
    }

    [Fact]
    public void A_sharp_corners_point_is_drawn_in_along_its_own_line()
    {
        // two roof faces meeting on a hip 20 degrees from their eaves: carried on, each eave would run 1.9 m past the corner
        var s = new Solid();
        var p = new Vector3(0, 6, 0);
        var top = new Vector3(10, 7.8f, 0);
        s.Tri(p, new(10, 6, 3.2f), top);
        s.Tri(p, top, new(10, 6, -3.2f));
        var strips = Plan(Tile(s.Build(8)), 0);
        var tips = strips.SelectMany(x => new[] { (V: x.P, O: x.OuterP, Dir: x.P - x.Q), (V: x.Q, O: x.OuterQ, Dir: x.Q - x.P) }).Where(e => e.V.DistanceTo(p) < 1e-3f).ToList();
        Assert.Equal(2, tips.Count);
        Assert.All(tips, e =>
        {
            float past = (e.O - e.V).Dot(e.Dir.Normalized());
            Assert.InRange(past, 0.5f, Reach.Eave + RoofOverhangs.MitreLimit + 1e-3f);
        });
        // both faces' eaves still end at one point, on the hip carried on
        Assert.True(tips[0].O.DistanceTo(tips[1].O) < 1e-3f, $"{tips[0].O} and {tips[1].O}");
        var along = (p - top).Normalized();
        Assert.True((tips[0].O - p).Cross(along).Length() < 1e-3f, "the point left the hip's line");
    }
}
