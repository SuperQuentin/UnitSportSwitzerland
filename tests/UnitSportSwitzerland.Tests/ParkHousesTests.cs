using Godot;
using UnitSport.Airports.Landside;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests;

/// <summary>Car parks of several floors one can drive into (#3398).</summary>
public class ParkHousesTests(ITestOutputHelper output)
{
    private static SiteCarPark Park(double wide, double deep, int levels = 4) => new()
    {
        Id = "p", Levels = levels, Capacity = 400, Area = SiteGeometry.Area([new(0, 0), new(wide, 0), new(wide, deep), new(0, deep)]),
    };

    private static AccessRoad Street(double y = -10) => new([new(-200, y), new(300, y)], RoadClass.Road, 6);

    private static (SiteParkHouse? House, string Why) Of(SiteCarPark park, IReadOnlyList<AccessRoad>? roads = null, Func<SitePoint, double>? ground = null, params ParkHouses.Solid[] solids) =>
        ParkHouses.Of(park, roads ?? [Street()], _ => true, ground ?? (_ => 0), solids, new(0, 500));

    private static ParkHouses.Solid Box(double x0, double y0, double x1, double y1, double tall) =>
        new(1, new((x0 + x1) / 2, (y0 + y1) / 2), SiteGeometry.Area([new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)]), tall);

    /// <summary>What every house has to be: nothing of it outside, nothing in a car's way, every bay reached.</summary>
    private static void Sound(SiteParkHouse h, SiteArea area)
    {
        var bays = h.Bays(1).ToList();
        Assert.True(bays.Count >= ParkHouses.Fewest);
        Assert.True(h.Floors >= 2);
        // the ramp, the aisles round it and every bay lie in the outline
        SitePoint[] ramp = [h.At(h.RampU - SiteParkHouse.Across, h.RampV), h.At(h.RampU + SiteParkHouse.RampLong + SiteParkHouse.Across, h.RampV + SiteParkHouse.RampWide)];
        Assert.All(ramp, p => Assert.True(SiteGeometry.InRing(area.Outer, p)));
        foreach (var (at, heading) in bays)
        {
            var (way, q) = (new SitePoint(Math.Cos(heading), Math.Sin(heading)), h.In(at));
            var side = new SitePoint(-way.Y, way.X);
            foreach (var p in new[] { at + way * 2.5 + side * 1.2, at + way * 2.5 - side * 1.2, at - way * 2.5 + side * 1.2, at - way * 2.5 - side * 1.2 })
                Assert.True(SiteGeometry.InRing(area.Outer, p) && SiteGeometry.NearestOnRing(area.Outer, p).Distance > 0.2, $"bay at {at}");
            // before it is an aisle: no other bay, no column, no ramp
            var front = at + way * 5.5;
            Assert.DoesNotContain(bays, b => b.At != at && Math.Abs(SiteGeometry.Dot(b.At - front, way)) < 2.5 && Math.Abs(SiteGeometry.Dot(b.At - front, side)) < 1.2);
            Assert.DoesNotContain(h.Columns, c => Math.Abs(SiteGeometry.Dot(c - front, way)) < 2.6 && Math.Abs(SiteGeometry.Dot(c - front, side)) < 1.2);
            Assert.False(q.X > h.RampU && q.X < h.RampU + SiteParkHouse.RampLong && q.Y > h.RampV - 2 && q.Y < h.RampV + SiteParkHouse.RampWide + 2, $"bay on the ramp at {at}");
        }
        // the way in: from a street into the house, over no bay and no column, no steeper than a car climbs
        Assert.False(SiteGeometry.InRing(area.Outer, h.Street));
        Assert.True(SiteGeometry.InRing(area.Outer, h.Inside));
        Assert.DoesNotContain(h.Bays(0), b => SiteGeometry.Project(b.At, h.Inside, h.Door).At.DistanceTo(b.At) < 3.4);
        Assert.DoesNotContain(h.Columns, c => SiteGeometry.Project(c, h.Inside, h.Door).At.DistanceTo(c) < 3.2);
        Assert.InRange(Math.Abs(h.Base - h.StreetUp), 0, h.Street.DistanceTo(h.Door) * 0.081 + 0.1);
        // the stairs are in no bay, no ramp and no aisle
        var stair = new SitePoint(h.StairU + SiteParkHouse.StairWide / 2, h.StairV + SiteParkHouse.StairDeep / 2);
        Assert.True(SiteGeometry.InRing(area.Outer, h.At(stair.X, stair.Y)));
        Assert.DoesNotContain(bays, b => h.In(b.At) is var q && Math.Abs(q.X - stair.X) < 3.7 && Math.Abs(q.Y - stair.Y) < 4.9);
        Assert.InRange(SiteGeometry.NearestOnRing(area.Outer, h.Gate).Distance, 0, 0.01);
        Assert.False(SiteGeometry.InRing(area.Outer, h.Gate + h.GateOut * 0.1));
        Driven(h, new ParkHouseShape(h, area).Faces);
    }

    /// <summary>A car drives in, and up from floor to floor, on something and against nothing; somebody walks up the stairs.</summary>
    private static void Driven(SiteParkHouse h, List<Vector3> faces)
    {
        var soup = faces.Chunk(3).ToList();
        double lane = h.RampV - SiteParkHouse.Aisle / 2, past = SiteParkHouse.Across / 2, foot = h.RampU - past, head = h.RampU + SiteParkHouse.RampLong + past, on = h.RampV + SiteParkHouse.RampWide / 2;
        Along(h.Inside, h.Door + (h.Inside - h.Door) * 0.02, _ => h.Up(0), 1);
        for (int k = 0; k + 1 < h.Floors; k++)
        {
            // right-hand traffic: up on one half of the ramp, down on the other
            foreach (double side in new[] { -1.6, 1.6 })
                Along(h.At(foot, on + side), h.At(head, on + side), p => h.Up(k) + SiteParkHouse.Rise(h.In(p).X - h.RampU), 1);
            Along(h.At(head, on), h.At(head, lane), _ => h.Up(k + 1), 1);
            Along(h.At(head, lane), h.At(foot, lane), _ => h.Up(k + 1), 1);
            Along(h.At(foot, lane), h.At(foot, on), _ => h.Up(k + 1), 1);
            double u = h.StairU + 1.3, v = h.StairV + (h.StairUp ? SiteParkHouse.StairDeep : 0), way = h.StairUp ? -1 : 1;
            for (double s = -0.7; s < 4.7; s += 0.14)
            {
                double up = h.Up(k) + Math.Clamp(Math.Ceiling(s / ParkHouseShape.Step + 1e-6), 0, ParkHouseShape.Steps) * SiteParkHouse.Storey / ParkHouseShape.Steps;
                Assert.InRange(Floor(h.At(u, v + way * s), up), up - 0.19, up + 0.02);
                Free(h.At(u, v + way * s), up + 0.1, 0.35, 1.9);
            }
        }

        void Along(SitePoint a, SitePoint b, Func<SitePoint, double> up, double half)
        {
            int n = (int)(a.DistanceTo(b) / 0.7) + 1;
            for (int i = 0; i <= n; i++)
            {
                var p = a + (b - a) * ((double)i / n);
                Assert.InRange(Floor(p, up(p)) - up(p), -0.12, 0.12);
                Free(p, up(p), half, 2.1);
            }
        }

        // on foot: from the ground outside through the gap in the wall, past what stands, to the aisle
        if (h.GateLong > 0)
        {
            Along(h.Gate + h.GateOut * (h.GateLong * 0.98), h.Gate + h.GateOut * 0.1, p => h.Base + (h.GateUp - h.Base) * p.DistanceTo(h.Gate) / h.GateLong, 0.35);
            Along(h.Gate - h.GateOut * 0.1, h.Gate - h.GateOut * 6, _ => h.Base, 0.35);
            Assert.DoesNotContain(h.Bays(0), b => SiteGeometry.Project(b.At, h.Gate, h.Gate - h.GateOut * 6).At.DistanceTo(b.At) < 1.5);
            Assert.InRange(Math.Abs(h.GateUp - h.Base) / h.GateLong, 0, 0.35);
        }

        // the highest face to stand on, not over a step above
        double Floor(SitePoint p, double up)
        {
            double best = double.NegativeInfinity;
            var q = new Vector2((float)p.X, (float)-p.Y);
            foreach (var f in soup)
            {
                var (a, b, c) = (new Vector2(f[0].X, f[0].Z), new Vector2(f[1].X, f[1].Z), new Vector2(f[2].X, f[2].Z));
                float area = (b - a).Cross(c - a);
                // (clockwise from its front: one that looks up)
                if (-(f[1] - f[0]).Cross(f[2] - f[0]).Y < 1e-4f || Math.Abs(area) < 1e-4f) continue;
                float x = (b - q).Cross(c - q) / area, y = (c - q).Cross(a - q) / area, z = 1 - x - y;
                if (x >= -1e-3f && y >= -1e-3f && z >= -1e-3f && f[0].Y * x + f[1].Y * y + f[2].Y * z is var h0 && h0 < up + 0.25 && h0 > best) best = h0;
            }
            return best;
        }

        // nothing stands this near, from a kerb's height to a roof's
        void Free(SitePoint p, double up, double half, double tall)
        {
            foreach (double y in new[] { up + 0.45, up + 1, up + tall })
                foreach (var f in soup)
                {
                    if (Math.Min(f[0].Y, Math.Min(f[1].Y, f[2].Y)) >= y || Math.Max(f[0].Y, Math.Max(f[1].Y, f[2].Y)) <= y) continue;
                    var cut = new List<SitePoint>();
                    for (int i = 0; i < 3; i++)
                        if (f[i] is var a && f[(i + 1) % 3] is var b && a.Y > y != b.Y > y && (float)((y - a.Y) / (b.Y - a.Y)) is var t) cut.Add(new(a.X + (b.X - a.X) * t, -(a.Z + (b.Z - a.Z) * t)));
                    if (cut.Count == 2) Assert.True(SiteGeometry.Project(p, cut[0], cut[1]).At.DistanceTo(p) > half, $"something at {p}, {y - up:0.0} m over the floor at {up - h.Base:0.0}: {f[0]} {f[1]} {f[2]}");
                }
        }
    }

    [Fact]
    public void A_ramp_climbs_a_storey_and_is_eased_at_both_ends()
    {
        Assert.Equal(0, SiteParkHouse.Rise(0), 6);
        Assert.Equal(SiteParkHouse.Storey, SiteParkHouse.Rise(SiteParkHouse.RampLong), 6);
        for (double u = 0; u < SiteParkHouse.RampLong; u += 0.25)
            Assert.InRange((SiteParkHouse.Rise(u + 0.25) - SiteParkHouse.Rise(u)) / 0.25, 0.05, 0.155);
    }

    [Fact]
    public void A_wide_outline_beside_a_street_is_built()
    {
        var park = Park(100, 50);
        var (house, why) = Of(park);
        Assert.True(house != null, why);
        Assert.Equal(4, house.Floors);
        Sound(house, park.Area);
        Assert.True(house.Bays(1).Count() > 100);
    }

    [Theory]
    // (18 m wide and 36 m long is the least)
    [InlineData(30, 20, "no room for a ramp")]
    [InlineData(120, 15, "no room for a ramp")]
    public void An_outline_too_small_for_a_ramp_stays_as_it_is(double wide, double deep, string why) => Assert.StartsWith(why, Of(Park(wide, deep)).Why);

    [Fact]
    public void Without_a_street_beside_it_there_is_no_way_in()
    {
        Assert.Null(Of(Park(100, 50), [Street(-60)]).House);
        // nor from a bridge over it, nor from one the public does not drive on
        Assert.Null(Of(Park(100, 50), [Street() with { Bridge = true, Layer = 1 }]).House);
        Assert.Null(ParkHouses.Of(Park(100, 50), [Street()], _ => false, _ => 0, [], new(0, 500)).House);
    }

    [Fact]
    public void Open_lots_and_garages_are_none()
    {
        Assert.Null(Of(Park(100, 50, levels: 1)).House);
        Assert.Null(Of(new SiteCarPark { Area = Park(100, 50).Area, Levels = 3, Underground = true }).House);
    }

    [Fact]
    public void As_many_decks_as_fit_under_the_surveys_roof()
    {
        var park = Park(100, 50, levels: 12);
        var (house, _) = Of(park, solids: [Box(1, 1, 99, 49, 15)]);
        Assert.NotNull(house);
        Assert.Equal(6, house.Floors);
        Assert.Single(house.Solids);
        Assert.Empty(house.Towers);
        Assert.Null(Of(park, solids: [Box(1, 1, 99, 49, 2)]).House);
    }

    [Fact]
    public void A_stair_tower_stays_and_the_stairs_are_beside_it()
    {
        var park = Park(100, 50);
        var (house, _) = Of(park, solids: [Box(94, 40, 100, 50, 14)]);
        Assert.NotNull(house);
        Sound(house, park.Area);
        Assert.Empty(house.Solids);
        Assert.Single(house.Towers);
        Assert.DoesNotContain(house.Bays(1), b => b.At.X > 92.5 && b.At.Y > 38);
        Assert.InRange(house.At(house.StairU + 2.5, house.StairV + 2.5).DistanceTo(new(97, 45)), 0, 25);
    }

    [Fact]
    public void The_ground_floor_lies_where_a_car_can_drive_in()
    {
        // the ground of the house lies 3 m over the street
        var (house, why) = Of(Park(100, 50), ground: p => p.Y < -3 ? 0 : 3);
        Assert.True(house != null, why);
        Assert.InRange(house.Base, 0.1, 1.5);
    }

    [Fact]
    public void Its_floors_are_few_triangles()
    {
        var park = Park(100, 50);
        var shape = new ParkHouseShape(Of(park).House!, park.Area);
        Assert.InRange(shape.Faces.Count / 3, 100, 3500);
        // nothing of it lies outside, but its walls' own thickness and the slab before the gate, which stays on the ground
        double slab = Of(park).House!.GateLong + 0.1;
        Assert.All(shape.Faces, f =>
        {
            double off = Math.Max(Math.Max(-f.X, f.X - 100), Math.Max(f.Z, -50 - f.Z));
            Assert.True(off < 0.1 || (off < slab && f.Y < 0.1), $"{f} lies {off:0.00} m outside");
        });
        Assert.InRange(shape.Faces.Max(f => f.Y), 3 * SiteParkHouse.Storey + 1, 3 * SiteParkHouse.Storey + 1.1);
    }

    [Fact]
    public void No_way_in_goes_through_another_building()
    {
        var park = Park(100, 50);
        SitePoint near = new(0, 500);
        var free = ParkHouses.Of(park, [Street()], _ => true, _ => 0, [], near).House!;
        // one that stands across that way: another is taken; across all of them: none
        var middle = (free.Door + free.Street) * 0.5;
        var other = ParkHouses.Of(park, [Street()], _ => true, _ => 0, [], near, p => p.DistanceTo(middle) < 5).House!;
        Assert.True(other.Door.DistanceTo(free.Door) > 5);
        var (none, why) = ParkHouses.Of(park, [Street()], _ => true, _ => 0, [], near, p => !SiteGeometry.InRing(park.Area.Outer, p));
        Assert.Null(none);
        Assert.Equal("no way in from a public street", why);
    }

    [Fact]
    public void Lamps_hang_over_the_aisles_of_every_covered_floor()
    {
        var park = Park(100, 50);
        var h = Of(park).House!;
        var shape = new ParkHouseShape(h, park.Area);
        Assert.True(shape.Lit > 0 && shape.Lamps > 0 && shape.Lit % 3 == 0 && shape.Lit + shape.Lines + shape.Lamps < shape.Faces.Count);
        var lamps = shape.Faces.Skip(shape.Faces.Count - shape.Lamps).ToList();
        for (int k = 0; k + 1 < h.Floors; k++)
        {
            var on = lamps.Where(p => p.Y > h.Up(k) && p.Y < h.Up(k + 1)).ToList();
            Assert.InRange(on.Count / 18, 10, 60);
            // high enough to drive under, and over no bay and not in the ramp's way
            Assert.All(on, p =>
            {
                Assert.True(p.Y - h.Up(k) > 2.3);
                var at = new SitePoint(p.X, -p.Z);
                Assert.DoesNotContain(h.Bays(k), b => b.At.DistanceTo(at) < 1.2);
                var q = h.In(at);
                Assert.False(q.X > h.RampU && q.X < h.RampU + SiteParkHouse.RampLong && q.Y > h.RampV && q.Y < h.RampV + SiteParkHouse.RampWide);
            });
        }
        Assert.DoesNotContain(lamps, p => p.Y > h.Up(h.Floors - 1));
        // and a line beside each bay there, on its floor, and one along the ends of each row (6 corners a line)
        var lines = shape.Faces.Skip(shape.Faces.Count - shape.Lamps - shape.Lines).Take(shape.Lines).ToList();
        int bays = Enumerable.Range(0, h.Floors - 1).Sum(k => h.Bays(k).Count());
        Assert.InRange(lines.Count / 6, bays + 1, bays * 1.2);
        Assert.All(lines, p => Assert.Contains(Enumerable.Range(0, h.Floors - 1), k => p.Y > h.Up(k) && p.Y < h.Up(k) + 0.03));
        // what is not marked as lit lies in the open: no underside of a deck
        Assert.DoesNotContain(Enumerable.Range(0, (shape.Faces.Count - shape.Lit - shape.Lines - shape.Lamps) / 3), i =>
            (shape.Faces[i * 3 + 1] - shape.Faces[i * 3]).Cross(shape.Faces[i * 3 + 2] - shape.Faces[i * 3]).Normalized().Y > 0.9f);
    }

    [Fact]
    public void A_house_is_the_same_read_back()
    {
        var site = PlannedTerminals.OwnSite("LSGG");
        site.Landside.CarParks[0].House = Of(Park(100, 50)).House;
        var back = AirportSite.FromJson(site.ToJson()).Landside.CarParks[0].House!;
        Assert.Equal(site.Landside.CarParks[0].House!.Bays(0), back.Bays(0));
        Assert.Equal(site.Landside.CarParks[0].House!.At(3, 4), back.At(3, 4));
        Assert.All(site.Landside.CarParks.Skip(1), p => Assert.Null(p.House));
    }

    /// <summary>Every car park of three airports that the map gives several floors: built, or the reason why not (the outlines and the roads, without the survey's solids and ground).</summary>
    [Theory]
    [InlineData("LSGG", "way/26163660", "way/577541171")]
    [InlineData("LSZH", "PA", "PB", "PC", "PF")]
    [InlineData("CYXU")]
    public void Every_house_of_three_airports_can_be_driven_into(string icao, params string[] built)
    {
        var site = PlannedTerminals.OwnSite(icao);
        var (near, _) = AirportRealSignsTests.Roads(icao);
        var reach = new StreetReach(site, near.Roads);
        var made = new List<string>();
        foreach (var park in site.Landside.CarParks.Where(p => p.Levels > 1 || p.Underground))
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var (house, why) = ParkHouses.Of(park, near.Roads, reach.Public, _ => double.NaN, [], SiteGeometry.Centroid(site.Terminals[0].Outline.Outer));
            output.WriteLine($"{icao} {park.Id} {park.Name}: {(house == null ? why : $"{house.Floors} floors of {house.Bays(1).Count()} bays, {house.Kept.Count} kept free, way in {house.Street.DistanceTo(house.Door):0} m from {house.Street}, {house.Columns.Count} columns")} ({clock.ElapsedMilliseconds} ms)");
            if (house == null) continue;
            made.Add(park.Id);
            Sound(house, park.Area);
        }
        Assert.Equal(built, made.Order(StringComparer.Ordinal));
    }
}
