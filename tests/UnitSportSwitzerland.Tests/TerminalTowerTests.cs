using Godot;
using UnitSport.Airports.Airfield;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>Control towers that stand in a terminal (#2965): on the ground by themselves, the floor round them, their lift in reach.</summary>
public class TerminalTowerTests
{
    private static IEnumerable<SiteBuilding> Towers(AirportSite site) => site.Buildings.Where(b => b.Role == BuildingRole.Tower && b.Outline.Outer.Count >= 3);

    [Theory]
    [InlineData("LSZH", 2)]   // at the wall of a dock; in the corner between two
    [InlineData("CYXU", 1)]   // in the middle of a hall
    [InlineData("LSGG", 0)]   // beside the terminal
    public void A_tower_stands_clear_of_its_terminal_and_its_lift_is_walked_up_to(string icao, int inside)
    {
        var (site, terminals) = PlannedTerminals.Airport(icao);
        var regions = terminals.Select(t => t.Place).ToList();
        int met = 0;
        foreach (var tower in Towers(site))
        {
            var homes = terminals.Where(t => TerminalTowers.In(t.Place.Terminal, tower)).ToList();
            if (homes.Count == 0) continue;
            met++;
            var walls = TerminalTowers.Walls(tower, TerminalTowers.Of(tower));
            foreach (var (place, plan) in homes)
            {
                Assert.All(walls, w => Assert.False(place.Outline.Contains(place.In(w))));
                Assert.InRange(walls.Min(w => place.Outline.EdgeDistance(place.In(w))), 0.3, 1);
                Assert.True(place.Outline.Area < place.Whole.Area && place.Outline.Area > TerminalTowers.Least * place.Whole.Area);
                // nothing but the lift looks at it
                var shape = new TerminalShape(plan!);
                Assert.Contains(shape.Walls, w => w.Wall.Other == TerminalWall.Outside && plan!.AtTower(w.Middle, w.Wall.Out));
                Assert.All(shape.Walls.Where(w => w.Wall.Other == TerminalWall.Outside && plan!.AtTower(w.Middle, w.Wall.Out)), w => Assert.Empty(w.Cuts));
            }
            var door = TerminalTowers.Door(site, tower);
            var before = door.At + SitePoint.Dir(door.Outward);
            if (door.Into == null)
            {
                Assert.All(regions, p => Assert.False(p.Outline.Contains(p.In(before)) || p.Outline.EdgeDistance(p.In(before)) < 0.6f));
                Assert.DoesNotContain(site.Buildings, b => b.Outline.Outer.Count >= 3 && SiteGeometry.Contains(b.Outline, before));
                continue;
            }
            var (home, hall) = homes.Single(h => h.Place.Terminal == door.Into);
            Assert.DoesNotContain("no floor before the tower's lift", hall!.Notes);
            var spot = hall.Frame.In(home.In(before));
            var street = hall.Doors.First(d => d.Kind == DoorKind.Entrance || d.Ref == "link");
            var walk = new TerminalWalk(hall).From(street.Level, street.At - street.Out * 0.9f);
            Assert.True(float.IsFinite(walk.To(0, spot)), $"{icao}: nobody can walk to {tower.Name}'s lift");
            Assert.InRange(spot.DistanceTo(hall.Frame.In(home.In(door.At))), 0.9f, 1.1f);
        }
        Assert.Equal(inside, met);
    }

    [Fact]
    public void A_shaft_on_a_building_that_gives_way_starts_at_the_ground()
    {
        var site = PlannedTerminals.Airport("CYXU").Site;
        var tower = Assert.Single(AirfieldPlan.Of(site).Towers);
        Assert.True(tower.Shaft > 0);
        Assert.Equal(0, tower.Foot);
        Assert.True(tower.CabFloor > site.Terminals[0].Height);
    }

    // ---- the data's own solid ----

    private static void Box(List<float> t, float x0, float z0, float x1, float z1, float y0, float y1, bool floor = false)
    {
        Vector3[] c = [new(x0, 0, z0), new(x1, 0, z0), new(x1, 0, z1), new(x0, 0, z1)];
        void Tri(params Vector3[] v) { foreach (var p in v) t.AddRange([p.X, p.Y, p.Z]); }
        for (int i = 0; i < 4; i++)
        {
            var (a, b) = (c[i], c[(i + 1) % 4]);
            Vector3 lo = Vector3.Up * y0, hi = Vector3.Up * y1;
            Tri(a + lo, a + hi, b + hi);
            Tri(a + lo, b + hi, b + lo);
        }
        foreach (float y in floor ? new[] { y0, y1 } : [y1]) { var h = Vector3.Up * y; Tri(c[0] + h, c[2] + h, c[1] + h); Tri(c[0] + h, c[3] + h, c[2] + h); }
    }

    [Fact]
    public void A_towers_own_walls_stay_and_go_down_to_the_ground()
    {
        // a hall 100 x 40 and 15 m high; on its roof, at a wall, a shaft of 8 x 8 up to 40 m and a wider head
        var t = new List<float>();
        Box(t, 0, 0, 100, 40, 0, 15);
        Box(t, 40, 1, 48, 9, 15, 34);
        Box(t, 38, -1, 50, 11, 34, 44, floor: true);
        var building = new Building { Triangles = [.. t], MinY = 0, MaxY = 44 };
        Region Rect(float x0, float z0, float x1, float z1) => new([new(x0, z0), new(x1, z0), new(x1, z1), new(x0, z1)]);
        var hall = Rect(0, 0, 100, 40);
        static Vector2 At(float x, float z) => new(x, z);
        Assert.Empty(TerminalGround.Without(building, hall, [], At)!.Triangles);
        var shaft = TerminalGround.Without(building, hall, [Rect(38, -1, 50, 11)], At)!;
        Assert.True(shaft.Shaft && !building.Shaft);   // no front door beside the lift's
        var left = shaft.Triangles;
        var p = Enumerable.Range(0, left.Length / 3).Select(i => new Vector3(left[i * 3], left[i * 3 + 1], left[i * 3 + 2])).ToList();
        Assert.All(p, q => Assert.True(q.X is >= 38 and <= 50 && q.Z is >= -1 and <= 11));
        // the shaft's four walls, 34 m high from the ground; the head hangs over as it did
        float below = 0;
        for (int i = 0; i < p.Count; i += 3)
            if (Math.Max(p[i].Y, Math.Max(p[i + 1].Y, p[i + 2].Y)) < 34.1f) below += (p[i + 1] - p[i]).Cross(p[i + 2] - p[i]).Length() / 2;
        Assert.Equal(4 * 8 * 34 + 12 * 12 + 8 * 8, below, 1f);   // (and the head's floor and the shaft's top at 34 m)
        Assert.DoesNotContain(p, q => q.Y < 33 && (q.X < 39.9f || q.X > 48.1f));
    }

    [Fact]
    public void A_region_cut_by_another_keeps_its_floor_whole()
    {
        Region Rect(float x0, float z0, float x1, float z1) => new([new(x0, z0), new(x1, z0), new(x1, z1), new(x0, z1)]);
        var floor = new Region([new(0, 0), new(60, 0), new(60, 20), new(0, 20)], [[new(5, 5), new(5, 9), new(9, 9), new(9, 5)]]);
        // a notch in a wall, a hole, one over the courtyard, one that splits it, one clear of it
        (Region Cut, int Parts, int Holes, float Area)[] all =
        [
            (Rect(30, -3, 40, 4), 1, 1, floor.Area - 40), (Rect(30, 6, 40, 12), 1, 2, floor.Area - 60), (Rect(7, 7, 12, 12), 1, 1, floor.Area - 21),
            (Rect(30, -3, 40, 24), 2, 1, floor.Area - 200), (Rect(80, 0, 90, 5), 1, 1, floor.Area),
        ];
        foreach (var (cut, parts, holes, area) in all)
        {
            var left = floor.Minus(cut)!;
            Assert.Equal(parts, left.Count);
            Assert.Equal(holes, left.Sum(r => r.Holes.Count));
            Assert.Equal(area, left.Sum(r => r.Area), 0.05f);
            Assert.All(left, r => Assert.True(r.Triangles().Count >= 3));
        }
        Assert.Null(floor.Minus(Rect(0, 0, 10, 4)));   // edge on edge: the caller moves it
    }

    /// <summary>
    /// The mark that gives a shaft no front door is not in the tile: a copy of a building that leaves it out gives the door back,
    /// as the drawn tile's did at Zurich. Its dwellings (#3305) are in the tile, and a copy made before the town-block rule runs
    /// would lose a home its windows.
    /// </summary>
    [Fact, Trait("Reads", "Repo")]
    public void Every_copy_of_a_building_keeps_its_shaft_and_its_dwellings()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "UnitSportSwitzerland.csproj"))) root = Path.GetDirectoryName(root)!;
        int copies = 0;
        foreach (string folder in (string[])[Path.Combine(root, "src", "Terrain"), Path.Combine(root, "src", "Airports"), Path.Combine(root, "src", "World"), Path.Combine(root, "tools", "TerrainFormat")])
            foreach (string file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), @"new Building\s*\{[^}]*Egid = b\.Egid[^}]*\}"))
                {
                    copies++;
                    Assert.True(m.Value.Contains("Shaft = "), $"{Path.GetRelativePath(root, file)}: {m.Value}");
                    Assert.True(m.Value.Contains("Dwellings = b.Dwellings"), $"{Path.GetRelativePath(root, file)}: {m.Value}");
                }
        Assert.True(copies >= 7, $"{copies} copies found");
    }
}
