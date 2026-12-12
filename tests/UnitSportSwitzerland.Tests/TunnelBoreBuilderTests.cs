using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>A motorway tube after ASTRA (#2193, src/Terrain/TunnelBoreBuilder.cs linked in; docs/notes/tools/motorway-tunnels.md).</summary>
public class TunnelBoreBuilderTests
{
    private static RoadSegment Tube(float x, float length, sbyte oneWay = 1, float width = 8f) => new()
    {
        Class = RoadClass.Motorway,
        Flags = RoadFlags.Tunnel,
        Width = width,
        Points = [x, 400f, 0f, x, 400f, -length],
        Attributes = new RoadAttributes(OneWay: oneWay),
    };

    private static List<Vector3> Path(RoadSegment s) =>
        [new(s.Points[0], s.Points[1], s.Points[2]), new(s.Points[3], s.Points[4], s.Points[5])];

    private static TunnelBoreBuilder.TubeStats Build(RoadTile tile, RoadSegment seg, bool start, bool end) =>
        TunnelBoreBuilder.Append(seg, tile, Path(seg), RoadFormat.TunnelHeight(seg.Class), start, end,
            new List<Vector3>(), new List<Color>(), new List<Vector2>(), new List<Vector2>(), new List<int>());

    [Fact]
    public void The_ring_has_ASTRAs_kerbs_walkways_and_coating()
    {
        var side = new TunnelBoreBuilder.Side(4.0f, 5.0f, false);
        var ring = TunnelBoreBuilder.Ring(side, side, 6.0f);
        Assert.Equal(TunnelBoreBuilder.RingPoints, ring.Length);
        // 8.00 m between kerbs, 18 cm high (FHB 24 001-10201)
        Assert.Equal(-4.0f, ring[1].X, 3);
        Assert.Equal(0.18f, ring[1].Y, 3);
        // a 1.00 m walkway falling 2 % to the road
        Assert.Equal(-5.0f, ring[2].X, 3);
        Assert.Equal(0.20f, ring[2].Y, 3);
        // white to 4 m over the walkway (FHB 24 001-10303), the crown at the class's clear height
        Assert.Equal(4.20f, ring[4].Y, 3);
        Assert.Equal(new Vector2(0, 6.0f), ring[TunnelBoreBuilder.RingPoints / 2]);
        for (int k = 0; k < ring.Length; k++)
        {
            Assert.Equal(ring[k].Y, ring[ring.Length - 1 - k].Y, 4);
            Assert.Equal(-ring[k].X, ring[ring.Length - 1 - k].X, 4);
        }
    }

    [Fact]
    public void A_kilometre_of_tube_has_niches_every_150_m_and_exits_every_300_m()
    {
        var seg = Tube(500f, 1000f);
        var tile = new RoadTile { Id = new TileId(2500, 1118), Segments = [seg] };
        var stats = Build(tile, seg, start: false, end: false);
        Assert.Equal(7, stats.Niches);     // 50, 200, ... 950 (ASTRA 13010 §3.2.1)
        Assert.Equal(3, stats.Exits);      // 125, 425, 725 (SIA 197/2 via FHB 24 001-10706)
        Assert.Equal(3, stats.Gantries);   // 275, 575, 875 (ASTRA 85012)
        Assert.Equal(8, stats.Fans);       // pairs at 175, 425, 675, 925
        Assert.Equal(40, stats.GuideLights);   // every 25 m in the interior (ASTRA 13015)
        // signs every 25 m on both walls, none within 4 m of a niche or an exit
        Assert.InRange(stats.Signs, 70, 80);
    }

    [Fact]
    public void The_entrance_zone_is_lit_denser_than_the_interior()
    {
        var seg = Tube(500f, 300f);
        var tile = new RoadTile { Id = new TileId(2500, 1118), Segments = [seg] };
        var entered = Build(tile, seg, start: true, end: false);
        var inner = Build(tile, seg, start: false, end: false);
        Assert.True(entered.Lamps > inner.Lamps * 1.5, $"{entered.Lamps} vs {inner.Lamps}");
        Assert.True(entered.GuideLights > inner.GuideLights, $"{entered.GuideLights} vs {inner.GuideLights}");
        // no jet fan within 80 m of a portal (ASTRA 13001 annex IV.3), none in a piece under 400 m
        Assert.Equal(0, entered.Fans);
        Assert.Equal(1f, TunnelBoreBuilder.ZoneLight(-1f));
        Assert.True(TunnelBoreBuilder.ZoneLight(0f) > TunnelBoreBuilder.ZoneLight(100f));
        Assert.Equal(1f, TunnelBoreBuilder.ZoneLight(TunnelBoreBuilder.EntranceZone), 3);
    }

    [Fact]
    public void Two_tubes_closer_than_their_width_share_a_middle_wall()
    {
        var a = Tube(500f, 200f);
        var b = Tube(490f, 200f, oneWay: -1);   // the other carriageway 10 m to the left
        var tile = new RoadTile { Id = new TileId(2500, 1118), Segments = [a, b] };
        var sides = TunnelBoreBuilder.Sides(a, tile, Path(a));
        foreach (var (left, right) in sides)
        {
            Assert.True(left.Box && right.Box);
            Assert.Equal(4.75f, left.Wall, 3);   // halfway, less half the 0.5 m wall
            Assert.Equal(5.0f, right.Wall, 3);   // the far side keeps its walkway
        }
        // far apart: two bored tubes, each its own vault
        var c = Tube(470f, 200f);
        var apart = new RoadTile { Id = new TileId(2500, 1118), Segments = [a, c] };
        Assert.All(TunnelBoreBuilder.Sides(a, apart, Path(a)), s => Assert.False(s.Left.Box));
    }

    [Fact]
    public void Collision_walls_stand_where_the_walls_are_drawn()
    {
        var seg = Tube(500f, 100f);
        var tile = new RoadTile { Id = new TileId(2500, 1118), Segments = [seg] };
        var faces = TunnelBoreBuilder.CollisionFaces(seg, tile, Path(seg)).ToList();
        Assert.Equal(0, faces.Count % 3);
        float maxX = faces.Max(p => p.X), minX = faces.Min(p => p.X);
        Assert.Equal(505f, maxX, 3);
        Assert.Equal(495f, minX, 3);
        // the walkways are raised: something stands at the kerb's chamfer top
        Assert.Contains(faces, p => Mathf.Abs(p.Y - 400.18f) < 1e-3f && Mathf.Abs(p.X - 504.18f) < 1e-3f);
    }

    [Fact]
    public void A_wide_carriageway_stays_inside_the_bores_envelope()
    {
        var seg = Tube(500f, 100f, width: 12f);
        var tile = new RoadTile { Id = new TileId(2500, 1118), Segments = [seg] };
        var (left, right) = TunnelBoreBuilder.Sides(seg, tile, Path(seg))[0];
        Assert.True(right.Wall <= RoadTunnels.HalfWidth(seg), $"{right.Wall} > {RoadTunnels.HalfWidth(seg)}");
        Assert.Equal(left.Wall, right.Wall);
    }
}
