using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Fixture;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>An airport's network (#2580) read as its terminals' plans (#2579): the test world's, and what the ground loses to it.</summary>
[Collection(UnitSport.Tests.FixtureWorld.Collection)]
public class TerminalPlaceTests
{
    private static readonly CoursePlace Course = CoursePlace.Flat(2600000, 1200000);
    private static TerminalPlace Fixture => Assert.Single(TerminalPlace.Of(FixtureAirport.Site(Course)));

    [Fact]
    public void TheTestWorldsTerminalKeepsItsShapeSidesAndStands()
    {
        var p = Fixture;
        // a hall 200 m by 40 m with a front of 285 m by 27 m on the course, the middle of its box the plan's origin, z to the south
        Assert.InRange(p.Outline.Area, 15680, 15710);
        Assert.InRange(p.Outline.Min.X, -142.6f, -142.4f);
        Assert.InRange(p.Outline.Max.Y, 33.4f, 33.6f);
        Assert.Equal(TerminalRole.Main, p.Input.Role);
        // the kerb is on the street's side, every contact stand's door on the other
        var kerb = Assert.NotNull(p.Input.Kerb);
        var contact = p.Input.Stands.Where(s => s.Contact).ToList();
        Assert.Equal(6, contact.Count);
        Assert.All(contact, s => Assert.True(s.Door.DistanceTo(kerb) > 20, $"{s.Ref} is by the street"));
        // cargo is not boarded
        Assert.DoesNotContain(p.Input.Stands, s => s.Ref == "C1");
        Assert.Contains(p.Input.Stands, s => !s.Contact);
    }

    [Fact]
    public void ItsPlanHasEveryGateAndAWayToEach()
    {
        var plan = TerminalPlanner.Plan(Fixture.Input, out string why);
        Assert.True(plan != null, why);
        Assert.Empty(TerminalCheck.Problems(plan!));
        Assert.True(plan!.Gates.Count >= 6, $"{plan.Gates.Count} gates");
        // back where the airport is: the outline over the outline, each contact stand's gate at its stand, the entrances to the street
        var stand = TerminalPlace.Stand(plan);
        Vector2 Back(Vector2 p) { var q = stand * new Vector3(p.X, 0, p.Y); return new Vector2(q.X, q.Z); }
        Assert.All(plan.Outline.Edges(), e => Assert.InRange(Fixture.Outline.EdgeDistance(Back(e.Item1)), 0, 0.1f));
        Assert.All(plan.Gates.Where(g => g.Contact), g => Assert.InRange(
            Back(plan.Doors[g.Door].At).DistanceTo(Fixture.Input.Stands.First(s => s.Ref == g.Stand).Door), 0, g.Displaced + 0.1f));
        var kerb = Fixture.Input.Kerb!.Value;
        Assert.All(plan.Doors.Where(d => d.Kind == DoorKind.Entrance), d => Assert.True(Back(d.At).Y * kerb.Y > 0));
    }

    [Fact]
    public void TheBorderFollowsTheCountry()
    {
        Assert.Same(TerminalCountry.NorthAmerica, TerminalPlace.Country("CYXU"));
        Assert.Same(TerminalCountry.NorthAmerica, TerminalPlace.Country("KJFK"));
        Assert.Same(TerminalCountry.Schengen, TerminalPlace.Country("LSGG"));
        Assert.Same(TerminalCountry.Schengen, TerminalPlace.Country(""));
    }

    [Fact]
    public void TheGroundIsLevelUnderItAndTheOldBuildingGoes()
    {
        var p = Fixture;
        try
        {
            var keys = TerminalGround.Leaves(p, 14);
            TerminalGround.Add(p, TerminalPlanner.Plan(p.Input, out _)!);
            Assert.NotEmpty(keys);
            var key = CubeKey.FromEcef(p.Frame.Origin, 14);
            Assert.Contains(key, keys);
            const int bits = 5;
            int n = (1 << bits) + 1;
            // ground 2 m over the floor in the whole leaf, sloping
            var heights = Enumerable.Range(0, n * n).Select(k => (float)(p.Floor + 2 + k % n * 0.05)).ToArray();
            var (x, _, z) = key.Anchor.ToLocal(p.Frame.Origin);
            var (fx, fz) = ((float)x, (float)z);
            float[] Slab(float dx) => [fx + dx, 5, fz, fx + dx + 3, 5, fz, fx + dx, 5, fz + 3];
            var leaf = new CubeLeafContent
            {
                Key = key,
                Heights = new CubeTile { Key = key, Bits = bits, Heights = heights },
                Buildings = new BuildingTile { Id = default, Buildings = [new Building { Triangles = Slab(0) }, new Building { Triangles = Slab(120) }] },
            };
            TerminalGround.Dress(leaf);
            Assert.Empty(leaf.Buildings!.Buildings[0].Triangles);
            Assert.Equal(9, leaf.Buildings.Buildings[1].Triangles.Length);
            var v = CubeGeometry.Vertices(key, bits, leaf.Heights!.Heights);
            int under = 0, same = 0;
            for (int k = 0; k < n * n; k++)
            {
                var (qx, qy, qz) = p.Frame.ToLocal(key.Anchor.ToEcef(v[k * 3], v[k * 3 + 1], v[k * 3 + 2]));
                var at = new Vector2((float)qx, (float)qz);
                if (p.Outline.Contains(at)) { under++; Assert.InRange(qy, -TerminalGround.Under - 0.03, -TerminalGround.Under + 0.03); }
                // (on its street side the ground comes down to the way to the kerb, #2970)
                else if (p.Street is { } street && qy > street.Most(at) - 0.05) Assert.True(leaf.Heights.Heights[k] <= heights[k]);
                else if (p.Outline.EdgeDistance(at) > TerminalGround.Blend && p.Street?.Governs(at) != true) { same++; Assert.Equal(heights[k], leaf.Heights.Heights[k]); }
            }
            Assert.True(under > 0 && same > 0);
        }
        finally { TerminalGround.Clear(); }
    }

    [Fact]
    public void TheServersNetworkTakesTheOwnOnesPlace()
    {
        Assert.True(TerminalPlace.Replaces(served: true, 1, knownServed: false, 2));
        Assert.False(TerminalPlace.Replaces(served: false, 2, knownServed: true, 1));
        Assert.True(TerminalPlace.Replaces(true, 2, true, 1));
        Assert.False(TerminalPlace.Replaces(true, 1, true, 2));
    }

    [Fact]
    public void ANetworkSentIsTheNetworkItWas()
    {
        // what tells "the same again": the server's, written, sent and read, is this copy's own to the last character
        string own = FixtureAirport.Site(Course).ToJson();
        Assert.Equal(own, AirportSite.FromJson(own).ToJson());
        Assert.Equal(own, Assert.Single(AirportSitePack.FromBytes(AirportSitePack.ToBytes([FixtureAirport.Site(Course)]), _ => { })).ToJson());
    }

    [Fact]
    public async Task ACourseGivesItsNetworkAsAFileWould()
    {
        // a file rounds to the centimetre: a server planning from the course and a client from what it was sent must plan the same
        var source = FixtureChunkSource.Create("airport", 2583410, 1113185, earth: true)!;
        var own = Assert.Single(await source.LoadAirportSitesAsync());
        var sent = Assert.Single(AirportSitePack.FromBytes(AirportSitePack.ToBytes([own])));
        ulong Plan(AirportSite s) => TerminalPlanner.Plan(Assert.Single(TerminalPlace.Of(s)).Input, out _)!.Fingerprint();
        Assert.Equal(Plan(sent), Plan(own));
        Assert.Equal(sent.Stands.Select(s => s.At), own.Stands.Select(s => s.At));
    }

    [Fact]
    public void TheMadeUpAirportOfTheNetCheckHasATerminal()
    {
        var site = AirportSite.FromJson(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "airports", "airport_site_TSTA.json")));
        var p = Assert.Single(TerminalPlace.Of(site));
        var plan = TerminalPlanner.Plan(p.Input, out string why);
        Assert.True(plan != null, why);
        Assert.Equal(3, plan!.Gates.Count(g => g.Contact));
    }

    [Fact]
    public void GroundIsLaidOnceForATerminalOfTwoNetworks()
    {
        var (old, next) = (Fixture, Fixture);
        try
        {
            TerminalGround.Add(old, TerminalPlanner.Plan(old.Input, out _)!);
            TerminalGround.Add(next, TerminalPlanner.Plan(next.Input, out _)!);
            Assert.Same(next, Assert.Single(TerminalGround.Places));
            Assert.False(TerminalGround.Has(old));
            TerminalGround.Remove(next.Key);
            Assert.Empty(TerminalGround.Places);
        }
        finally { TerminalGround.Clear(); }
    }
}
