using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format;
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

    /// <summary>A road over the street's ground comes down with it; the same road that meets a deck at its height stays.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARoadOnTheFalseSlopeComesDownUnlessItMeetsADeck(bool deck)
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
        if (deck) tile.Segments.Add(new RoadSegment { Class = RoadClass.Minor, Width = 4, Flags = RoadFlags.Bridge, Points = Line(b, b + new Vector3(30, 0, 0)) });
        var low = KerbRoads.Lowered(leaf, tile, p.Frame, street, _ => null);
        if (deck) { Assert.Same(tile, low); return; }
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
