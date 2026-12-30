using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Network;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #3552: <see cref="StreetPlanner"/> keeps a street's sidewalk where a short stretch beside a wider short one
/// would be dropped only because the pieces were merged in order (London build 4: streets #3272 widened by their
/// bike lanes lost their first metres of sidewalk at a house close to the kerb).
/// </summary>
public class StreetSidewalkMergeTests
{
    private static readonly TileId Tile = new(2600, 1200);

    /// <summary>
    /// Tile-local (x east, z south); the street along z = 500, x 100..400. North: house A (x 99..105) with its wall 4.5 m off
    /// a 9.6 m carriageway's kerb, house B (x 105..111) 5.0 m off, then houses 12 m back; south: houses 12 m back all along.
    /// </summary>
    private static Facades Houses()
    {
        const double kerb = 500 - 4.8;
        var buildings = new List<Building>();
        void House(double x0, double z0, double x1, double z1)
        {
            var t = new List<float>();
            void Wall(double ax, double az, double bx, double bz)
            {
                t.AddRange([(float)ax, 400, (float)az, (float)bx, 400, (float)bz, (float)bx, 408, (float)bz]);
                t.AddRange([(float)ax, 400, (float)az, (float)bx, 408, (float)bz, (float)ax, 408, (float)az]);
            }
            Wall(x0, z0, x1, z0); Wall(x1, z0, x1, z1); Wall(x1, z1, x0, z1); Wall(x0, z1, x0, z0);
            buildings.Add(new Building { Kind = BuildingKind.House, MinY = 400, MaxY = 408, Triangles = t.ToArray() });
        }
        House(99, kerb - 4.5 - 10, 105, kerb - 4.5);
        House(105, kerb - 5.0 - 10, 111, kerb - 5.0);
        for (double x = 113; x < 400; x += 16) House(x, kerb - 12 - 10, x + 10, kerb - 12);
        for (double x = 100; x < 400; x += 16) House(x, 500 + 4.8 + 12, x + 10, 500 + 4.8 + 22);
        return new Facades(id => id == Tile ? new BuildingTile { Id = Tile, Buildings = buildings } : null);
    }

    private static List<RoadSegment> Plan(float width)
    {
        const int n = 76;
        var pts = new float[n * 3];
        for (int i = 0; i < n; i++) (pts[i * 3], pts[i * 3 + 1], pts[i * 3 + 2]) = (100 + 4f * i, 400f, 500f);
        var street = new RoadSegment { Class = RoadClass.Road, Surface = RoadSurface.Paved, Width = width, Points = pts };
        var facades = Houses();
        var obstacles = new StreetPlanner.Obstacles();
        obstacles.Add(street, Tile, width * 0.5, 0, street: true);
        // the Ontario profile's boulevard (#2242), as London's streets have it
        var planner = new StreetPlanner(facades, new UrbanField(facades), obstacles, new StreetPlanner.Stats()) { Boulevard = 2.0 };
        return planner.Plan(street, Tile, 0, out _);
    }

    private static RoadSide NorthAt(List<RoadSegment> pieces, double x) =>
        pieces.First(p => p.Points[0] <= x && p.Points[^3] >= x).Attributes.Left;

    [Fact]
    public void A_short_stretch_beside_a_wider_short_one_keeps_its_sidewalk()
    {
        // 9.6 m: 4.3 m free by house A (2.0 m sidewalk + boulevard, 4 stations), 4.8 m by house B (2.5 m + boulevard,
        // 3 stations), then the open 1.5 m behind the boulevard. B narrows to the open one first, then A takes it too.
        var pieces = Plan(9.6f);
        foreach (double x in new[] { 100.5, 103.0, 106.0, 110.0, 150.0 })
        {
            var side = NorthAt(pieces, x);
            Assert.True(side.SidewalkDm == 15 && side.VergeDm == 20,
                $"x {x}: a 1.5 m sidewalk behind a 2 m boulevard (got {side.SidewalkDm / 10.0} m behind {side.VergeDm / 10.0} m)");
        }
    }

    [Fact]
    public void The_same_street_narrower_keeps_it_too()
    {
        // 6.6 m (the street before its bike lanes): the houses stand 1.5 m further off the kerb, every station the open sidewalk
        var pieces = Plan(6.6f);
        foreach (double x in new[] { 100.5, 103.0, 106.0, 110.0, 150.0 })
        {
            var side = NorthAt(pieces, x);
            Assert.True(side.SidewalkDm > 0, $"x {x}: a sidewalk (got none)");
        }
    }
}
