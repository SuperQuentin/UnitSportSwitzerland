using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Road bridges as Swiss structures (#2194, <c>docs/notes/tools/bridge-structures.md</c>): the edge beams twin
/// decks share out (ASTRA 12004 Teil 4), real ends, piers by span across a tile cut, median piers turned with
/// the motorway, no pier on a road below, the clearance an overpass leaves (ASTRA 11001).
/// </summary>
public class BridgeBuilderTests
{
    private const float Lift = 0.15f;

    private static RoadSegment Line(RoadClass cls, float width, bool bridge, params Vector3[] pts)
    {
        var p = new float[pts.Length * 3];
        for (int i = 0; i < pts.Length; i++) { p[i * 3] = pts[i].X; p[i * 3 + 1] = pts[i].Y; p[i * 3 + 2] = pts[i].Z; }
        return new RoadSegment { Class = cls, Width = width, Flags = bridge ? RoadFlags.Bridge : RoadFlags.None, Points = p };
    }

    /// <summary>A straight line, a point every 5 m.</summary>
    private static Vector3[] Straight(Vector3 a, Vector3 b)
    {
        int n = Math.Max(1, (int)(a.DistanceTo(b) / 5f));
        return [.. Enumerable.Range(0, n + 1).Select(i => a.Lerp(b, i / (float)n))];
    }

    private static RoadTile Tile(params RoadSegment[] segs) => new() { Id = new TileId(2500, 1120), Segments = [.. segs] };

    [Theory]
    // TLM's shifted pair leaves 1.4 m between the paved edges: 0.60 m beams, 0.20 m between them
    [InlineData(1.4f, 0.60f)]
    // a wide median: the full 0.70 m
    [InlineData(6.0f, 0.70f)]
    // hardly any room: never under 0.25 m (Tab. 4.3: 500 + 250 mm)
    [InlineData(0.3f, 0.25f)]
    public void TwinDecksShareTheRoomBetweenThem(float pavedGap, float innerBeam)
    {
        float off = 10.5f * 0.5f + pavedGap * 0.5f;
        var a = Line(RoadClass.Motorway, 10.5f, true, Straight(new(400, 20, 500 - off), new(550, 20, 500 - off)));
        var b = Line(RoadClass.Motorway, 10.5f, true, Straight(new(550, 20, 500 + off), new(400, 20, 500 + off)));
        var decks = BridgeBuilder.Decks(Tile(a, b), Lift);
        // a runs east: its right (Side) is +z, toward b; b runs west: its right is -z, toward a
        var da = decks.Single(d => d.Seg == a);
        var db = decks.Single(d => d.Seg == b);
        int mid = da.Line.Length / 2;
        Assert.Equal(innerBeam, da.BeamRight[mid], 2);
        Assert.Equal(innerBeam, db.BeamRight[db.Line.Length / 2], 2);
        Assert.Equal(BridgeBuilder.EdgeBeamMotorway, da.BeamLeft[mid], 3);
        if (pavedGap > 2 * BridgeBuilder.EdgeBeamMin + BridgeBuilder.TwinGap)
            Assert.True(pavedGap - 2 * innerBeam >= BridgeBuilder.TwinGap - 0.01f);
    }

    [Fact]
    public void ARoadDeckGetsTheNarrowerBeam()
    {
        var road = Line(RoadClass.Road, 6f, true, Straight(new(400, 10, 500), new(440, 10, 500)));
        var deck = BridgeBuilder.Decks(Tile(road), Lift).Single();
        Assert.Equal(BridgeBuilder.EdgeBeamRoad, deck.BeamLeft[3], 3);
        // footbridges and railways keep the plain slab
        Assert.Equal(BridgeBuilder.Kind.Plain, BridgeBuilder.KindOf(Line(RoadClass.Path, 2f, true, new(0, 0, 0), new(1, 0, 0))));
        Assert.Equal(BridgeBuilder.Kind.Plain, BridgeBuilder.KindOf(Line(RoadClass.Railway, 4f, true, new(0, 0, 0), new(1, 0, 0))));
    }

    [Fact]
    public void ATileCutOrAFeatureJoinIsNoRealEnd()
    {
        var cut = Line(RoadClass.Motorway, 10.5f, true, Straight(new(900, 20, 500), new(1000, 20, 500)));
        var first = Line(RoadClass.Motorway, 10.5f, true, Straight(new(400, 20, 300), new(450, 20, 300)));
        var second = Line(RoadClass.Motorway, 10.5f, true, Straight(new(450, 20, 300), new(520, 20, 300)));
        var tile = Tile(cut, first, second);
        Assert.True(BridgeBuilder.IsTrueEnd(tile, cut, 0));
        Assert.False(BridgeBuilder.IsTrueEnd(tile, cut, cut.PointCount - 1));
        Assert.True(BridgeBuilder.IsTrueEnd(tile, first, 0));
        Assert.False(BridgeBuilder.IsTrueEnd(tile, first, first.PointCount - 1));
        Assert.False(BridgeBuilder.IsTrueEnd(tile, second, 0));
    }

    [Fact]
    public void PiersKeepTheirRhythmAcrossATileCut()
    {
        // a viaduct 30 m over a flat valley floor, cut by the tile edge at x = 1000
        BridgeBuilder.GroundAt valley = (_, _) => 0f;
        var west = Line(RoadClass.Motorway, 10.5f, true, Straight(new(820, 30, 500), new(1000, 30, 500)));
        var east = Line(RoadClass.Motorway, 10.5f, true, Straight(new(0, 30, 500), new(170, 30, 500)));
        var w = BridgeBuilder.Piers(Tile(west), Lift, valley).Select(p => p.Top.X).OrderBy(x => x).ToList();
        var e = BridgeBuilder.Piers(new RoadTile { Id = new TileId(2501, 1120), Segments = [east] }, Lift, valley)
            .Select(p => p.Top.X + 1000f).OrderBy(x => x).ToList();
        var all = w.Concat(e).ToList();
        Assert.True(all.Count >= 6, $"{all.Count} piers");
        var spans = all.Zip(all.Skip(1), (a, b) => b - a).ToList();
        // the two pieces count from the same cut: one span across it, no double pier on the edge
        float across = e[0] - w[^1];
        Assert.InRange(across, spans.Min() - 0.5f, spans.Max() + 0.5f);
        Assert.All(spans, s => Assert.InRange(s, 30f, 40f));
    }

    [Fact]
    public void AnOverpassStandsAPierInTheMedianTurnedWithTheMotorway()
    {
        // the motorway at 30 degrees to the overpass's normal, a 3.3 m paved median (Nyon's), the deck 5.5 m over it
        var dir = new Vector3(Mathf.Sin(Mathf.DegToRad(30)), 0, Mathf.Cos(Mathf.DegToRad(30)));
        var normal = new Vector3(dir.Z, 0, -dir.X);
        var c = new Vector3(500, 0, 500);
        float off = 10.5f * 0.5f + 3.3f * 0.5f;
        var right = Line(RoadClass.Motorway, 10.5f, false, Straight(c + normal * off - dir * 80, c + normal * off + dir * 80));
        var left = Line(RoadClass.Motorway, 10.5f, false, Straight(c - normal * off + dir * 80, c - normal * off - dir * 80));
        var deck = Line(RoadClass.Major, 12f, true, Straight(new(460, 5.5f, 500), new(540, 5.5f, 500)));
        var tile = Tile(deck, right, left);
        var piers = BridgeBuilder.Piers(tile, Lift, (_, _) => 0f);
        var median = piers.Where(p => p.Top.DistanceTo(c with { Y = p.Top.Y }) < 1.5f).ToList();
        Assert.Single(median);
        // turned with the carriageways, not with the skewed deck
        Assert.True(Math.Abs(median[0].Axis.Dot(dir)) > 0.99f, $"axis {median[0].Axis}");
        // and no pier on either carriageway
        foreach (var p in piers)
            foreach (var road in new[] { right, left })
            {
                var a = new Vector3(road.Points[0], 0, road.Points[2]);
                var b = new Vector3(road.Points[^3], 0, road.Points[^1]);
                var q = p.Top with { Y = 0 };
                float t = Math.Clamp((q - a).Dot(b - a) / (b - a).LengthSquared(), 0, 1);
                Assert.True(q.DistanceTo(a + (b - a) * t) > road.Width * 0.5f, $"pier at {p.Top} on a carriageway");
            }
    }

    [Fact]
    public void AnOverpassKeepsTheClearanceUnderIt()
    {
        // 5.4 m from the motorway's surface to the deck's: the deck may only be 0.8 m deep (4.60 m, ASTRA 11001 §4.1.6)
        var road = Line(RoadClass.Motorway, 10.5f, false, Straight(new(500, 0, 400), new(500, 0, 600)));
        var deck = Line(RoadClass.Road, 7f, true, Straight(new(470, 5.25f, 500), new(530, 5.25f, 500)));
        float depth = BridgeBuilder.DepthOf(Tile(deck, road), deck, Lift, (_, _) => 0f);
        Assert.True(5.4f - depth >= BridgeBuilder.Clearance - 0.01f, $"depth {depth}");
        // with nothing under it the same deck is its full depth
        float free = BridgeBuilder.DepthOf(Tile(deck), deck, Lift, (_, _) => 0f);
        Assert.True(free > depth);
    }

    /// <summary>A deck lies a little over its road: its free ends slope into the ground, or nobody on foot gets onto a footbridge (#2999).</summary>
    [Fact]
    public void A_decks_free_ends_slope_down_and_one_that_goes_on_does_not()
    {
        Vector3 a = new(0, 5, 0), b = new(20, 5, 0), c = new(40, 5, 0), half = new(0, 0, 1.1f);
        List<Vector3> Slopes(Vector3 from, Vector3 to, params Vector3[] ends)
        {
            var faces = new List<Vector3>();
            BridgeBuilder.EndSlopes([from, to], [from - half, to - half], [from + half, to + half], ends, faces);
            return faces;
        }
        var one = Slopes(a, b, a, b);
        Assert.Equal(12, one.Count);
        Assert.Equal(-BridgeBuilder.ApronLength, one.Min(v => v.X), 3);
        Assert.Equal(20 + BridgeBuilder.ApronLength, one.Max(v => v.X), 3);
        Assert.All(one, v => Assert.Equal(v.X is < -0.1f or > 20.1f ? 5 - BridgeBuilder.ApronDrop : 5, v.Y, 3));
        // only at the end where the next deck does not go on
        Assert.All(Slopes(a, b, a, b, b, c), v => Assert.True(v.X <= 0));
    }
}
