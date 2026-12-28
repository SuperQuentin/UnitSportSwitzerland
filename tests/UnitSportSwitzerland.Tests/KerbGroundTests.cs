using Godot;
using UnitSport.Airports.Landside;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Terrain.Leaves;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The ground and the roads between a terminal's street doors and its kerb (#2970), over London, Geneva and Zurich.</summary>
public class KerbGroundTests
{
    private static (TerminalPlace Place, TerminalPlan Plan, KerbGround Street) First(string icao) =>
        PlannedTerminals.Airport(icao).Terminals.Where(t => t.Plan != null && t.Place.Street != null).Select(t => (t.Place, t.Plan!, t.Place.Street!)).First();

    [Theory]
    [InlineData("LSGG")]
    [InlineData("LSZH")]
    [InlineData("CYXU")]
    public void GroundBeforeEveryStreetDoorIsNoHigherThanTheWayToTheKerb(string icao)
    {
        int doors = 0;
        foreach (var (p, made) in PlannedTerminals.Airport(icao).Terminals)
        {
            if (made is not { } plan || p.Street is not { } street) continue;
            var kerb = p.Site.Landside.Kerbs.Where(k => k.Terminal == p.Terminal.Id).MinBy(k => k.Layer)!;
            double at = kerb.Ground - (p.Floor - p.Site.Origin.H);
            var stand = TerminalPlace.Stand(plan);
            // (a door beside the kerb is up the 8 % its street climbs in 10 m)
            foreach (var d in plan.Doors.Where(d => d.Kind == DoorKind.Entrance))
            {
                doors++;
                var w = stand * new Vector3(d.At.X + d.Out.X, 0, d.At.Y + d.Out.Y);
                Assert.True(street.Most(new Vector2(w.X, w.Z)) <= Math.Max(plan.Levels[d.Level].Y, at) + 0.85, $"{p.Key}: the door at {d.At}: {street.Most(new Vector2(w.X, w.Z)):F2}, its floor {plan.Levels[d.Level].Y:F2}, the kerb {at:F2}");
            }
            // far from the street it has no say
            Assert.False(street.Governs(street.Max + new Vector2(5, 5)));
        }
        Assert.True(doors > 0);
    }

    /// <summary>A road over the street's ground comes down with it; the same road that meets a deck at its height stays, a wide junction on the deck too (#3240).</summary>
    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void ARoadOnTheFalseSlopeComesDownUnlessItMeetsADeck(bool stays, int? junction)
    {
        var (p, _, street) = First("LSZH");
        var mid = (street.Min + street.Max) / 2;
        var at = Enumerable.Range(-60, 121).SelectMany(i => Enumerable.Range(-60, 121).Select(j => mid + new Vector2(i, j)))
            .Where(q => street.Governs(q) && street.Governs(q + new Vector2(12, 0)) && !street.Over(new Vector3(q.X, 99, q.Y), 8) && !street.Over(new Vector3(q.X + 12, 99, q.Y), 8)).First();
        var leaf = CubeKey.FromEcef(p.Frame.ToEcef(at.X, 0, at.Y), 14);
        float[] Line(params Vector3[] points) => points.SelectMany(q => { var (x, y, z) = leaf.Anchor.ToLocal(p.Frame.ToEcef(q.X, q.Y, q.Z)); return new[] { (float)x, (float)y, (float)z }; }).ToArray();
        float up = 20;
        var a = new Vector3(at.X, up, at.Y);
        var b = a + new Vector3(12, 0, 0);
        var tile = new RoadTile { Segments = [new RoadSegment { Class = RoadClass.Minor, Width = 4, Points = Line(a, b) }] };
        // (its middle, and so every bridge's line, is 7 m on)
        if (junction is { } layer)
            tile.Junctions.Add(new RoadJunction { Layer = (sbyte)layer, Vertices = Line(b + new Vector3(0, 0, -2), b + new Vector3(14, 0, -7), b + new Vector3(14, 0, 7), b + new Vector3(0, 0, 2)), Indices = [0, 1, 2, 0, 2, 3] });
        else if (stays) tile.Segments.Add(new RoadSegment { Class = RoadClass.Minor, Width = 4, Flags = RoadFlags.Bridge, Points = Line(b, b + new Vector3(30, 0, 0)) });
        var low = KerbRoads.Lowered(leaf, tile, p.Frame, street, _ => null);
        if (stays) { Assert.Same(tile, low); return; }
        Assert.Equal(up, p.Frame.ToLocal(leaf.Anchor.ToEcef(tile.Segments[0].Points[0], tile.Segments[0].Points[1], tile.Segments[0].Points[2])).Y, 1); // the tile given is not touched
        var s = low.Segments[0].Points;
        var (_, y, _) = p.Frame.ToLocal(leaf.Anchor.ToEcef(s[0], s[1], s[2]));
        Assert.Equal(street.Most(at), y, 1);
    }

    /// <summary>A shallow dip before the doors is filled and paved with its road; a road that goes on down stays, and so does the ground there.</summary>
    [Theory]
    [InlineData(1.5f, true)]
    [InlineData(6f, false)]
    public void AShallowDipIsFilledAndAWayDownStays(float dip, bool filled)
    {
        var (p, _, street) = First("LSZH");
        var mid = (street.Min + street.Max) / 2;
        var at = Enumerable.Range(-60, 121).SelectMany(i => Enumerable.Range(-60, 121).Select(j => mid + new Vector2(i, j))).First(q => street.Paved(q) && street.Paved(q + new Vector2(4, 0)));
        float line = street.Least(at);
        Assert.Equal(line, street.Most(at), 3);
        Assert.Equal(filled ? line : line - dip, street.Settled(at, line - dip), 3);
        Assert.Equal(line, street.Settled(at, line + dip), 3);
        // no step where filling ends
        for (float d = 0; d < 6; d += 0.1f) Assert.InRange(Math.Abs(street.Settled(at, line - d) - street.Settled(at, line - d - 0.1f)), 0, 0.31f);
        var leaf = CubeKey.FromEcef(p.Frame.ToEcef(at.X, 0, at.Y), 14);
        float[] Line(params Vector3[] points) => points.SelectMany(q => { var (x, y, z) = leaf.Anchor.ToLocal(p.Frame.ToEcef(q.X, q.Y, q.Z)); return new[] { (float)x, (float)y, (float)z }; }).ToArray();
        var a = new Vector3(at.X, line - dip, at.Y);
        var tile = new RoadTile { Segments = [new RoadSegment { Class = RoadClass.Minor, Width = 4, Points = Line(a, a + new Vector3(4, 0, 0)) }] };
        var laid = KerbRoads.Lowered(leaf, tile, p.Frame, street, _ => null);
        if (!filled) { Assert.Same(tile, laid); return; }
        var s = laid.Segments[0].Points;
        Assert.Equal(line, p.Frame.ToLocal(leaf.Anchor.ToEcef(s[0], s[1], s[2])).Y, 1);
    }

    /// <summary>A junction a lowered lane crosses is no tent over it (#3056), but for the mouth of a road that stays up.</summary>
    [Fact]
    public void AJunctionComesDownWithTheLaneAcrossIt()
    {
        RoadTile Tile(float lane) => new()
        {
            Segments =
            [
                new RoadSegment { Class = RoadClass.Minor, Width = 2, Points = [-20, lane, 0, -5, lane, 0] },
                new RoadSegment { Class = RoadClass.Lane, Width = 3, Points = [0, 5, 6, 0, 5, 20] },
                new RoadSegment { Class = RoadClass.Square, Width = 6, Points = [0, 5, -6, 0, 5, -20] },
            ],
            // its middle, its rim at the lane on both sides, at the square, at the other road
            Junctions = [new RoadJunction { Vertices = [0, 5, 0, -5, lane, -1, 5, lane, 1, -3, 5, -6, 3, 5, -6, 0, 5, 6], Indices = [0, 1, 2] }],
        };
        var after = Tile(0.5f);
        KerbRoads.WholeCaps(Tile(5), after);
        Assert.Equal([0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 5f], after.Junctions[0].Vertices.Where((_, i) => i % 3 == 1));
        var same = Tile(5);
        KerbRoads.WholeCaps(Tile(5), same);
        Assert.All(same.Junctions[0].Vertices.Where((_, i) => i % 3 == 1), y => Assert.Equal(5, y));
    }

    /// <summary>A car comes to a bridge along the street that meets it from the side, over the pieces it is cut into (#3084).</summary>
    [Fact]
    public void ACarComesToABridgeAlongItsStreet()
    {
        var deck = new SitePoint[] { new(0, 0), new(0, 20) };
        AccessRoad street = new([new(5, 0), new(1, 0)], RoadClass.Square, 6), on = new([new(5, 0), new(40, 0)], RoadClass.Square, 6);
        AccessRoad bridge = new(deck, RoadClass.Lane, 3, Bridge: true), path = new([new(0, 0), new(0, -30)], RoadClass.Path, 1), other = new([new(5, 0), new(5, 30)], RoadClass.Lane, 3);
        var way = AccessRoad.Onto([bridge, path, other, street, on], deck)!;
        Assert.Equal(deck[0], way[^1]);
        Assert.True(way[0].DistanceTo(new(10, 0)) < 0.01, $"it starts at {way[0]}");
        Assert.All(way, q => Assert.Equal(0, q.Y, 3));
        Assert.Null(AccessRoad.Onto([bridge, path], deck));
        // the street goes on as a deck over a lane (#3112): still along it, not beside it
        way = AccessRoad.Onto([bridge, path, other, street, on with { Bridge = true }], deck)!;
        Assert.True(way[0].DistanceTo(new(10, 0)) < 0.01, $"it starts at {way[0]}");
    }

    /// <summary>No road lifts the ground under a floor; it may still cut it.</summary>
    [Fact]
    public void ARoadNeverLiftsTheGroundUnderAFloor()
    {
        const int n = ChunkFormat.GridSize * ChunkFormat.GridSize;
        var bands = new LeafRoadBlend.Bands(Enumerable.Repeat(5f, n).ToArray(), Enumerable.Repeat(6f, n).ToArray(), new float[n]);
        float[] v = [0, 1, 0, 3, 1, 0, 6, 9, 0];
        LeafRoadBlend.Apply(v, bands, 0, [true, false, true]);
        Assert.Equal([1f, 5f, 6f], new[] { v[1], v[4], v[7] });
    }
}
