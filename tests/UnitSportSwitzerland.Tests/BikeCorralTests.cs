using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
using UnitSport.Tools.RoadGen.Meshing;
using UnitSport.Tools.RoadGen.Rewrite;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Bike corrals (#2374): the <c>PARK</c> record (a bicycle bay never filled, even by a reader from before it), RoadGen's rule on a
/// design (a run's end bay near shops in a town, none among flats alone or with corrals off, the yellow marking), and the racks the
/// game stands in the bay.
/// </summary>
public sealed class BikeCorralTests
{
    [Fact]
    public void A_bicycle_bay_round_trips_and_is_never_filled()
    {
        var bay = new ParkingBay(4, 5, 6, 1.5f, ParkingBayKind.Bicycle,
            ParkingBayFlags.Kerbside | ParkingBayFlags.Parallel | ParkingBayFlags.Blocked, ParkingZone.Blue);
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true)) ParkingBay.Write(w, [bay]);
        ms.Position = 0;
        var back = Assert.Single(ParkingBay.Read(new BinaryReader(ms))!);
        Assert.Equal(bay, back);
        Assert.False(back.Occupiable);
        // a reader from before the kind sees Blocked, which it already never fills
        Assert.False((back with { Kind = ParkingBayKind.Car }).Occupiable);
        // the kind alone keeps a car out too
        Assert.False(new ParkingBay(0, 0, 0, 0, ParkingBayKind.Bicycle, ParkingBayFlags.Kerbside).Occupiable);
    }

    [Fact]
    public void The_chance_follows_the_settlement_class()
    {
        Assert.True(TileRewriter.CorralChance(SettlementClass.CityCentre) > TileRewriter.CorralChance(SettlementClass.CityResidential));
        Assert.True(TileRewriter.CorralChance(SettlementClass.CityResidential) > TileRewriter.CorralChance(SettlementClass.Suburb));
        Assert.True(TileRewriter.CorralChance(SettlementClass.Suburb) > 0);
        foreach (var c in (SettlementClass[])[SettlementClass.Village, SettlementClass.MountainVillage, SettlementClass.Hamlet, SettlementClass.OpenCountry])
            Assert.Equal(0, TileRewriter.CorralChance(c));
        // never a lone bay, never a run's middle, never with nothing to decide from
        Assert.False(TileRewriter.IsCorral(null, new(0, 0), 0, 10, []));
    }

    /// <summary>
    /// A town quarter of blocks of flats round three streets (y 400, 500, 600) between two through roads, each lined on both sides
    /// 9 m back by buildings <paramref name="use"/> (shops: <c>commercial</c>) and <paramref name="storeys"/> high.
    /// </summary>
    private static RoadDesign Quarter(string? use, int storeys = 6)
    {
        double[] streets = [400, 500, 600];
        var buildings = new List<DesignBuilding>();
        for (int x = 10; x < 1000; x += 30)
            for (int y = 10; y < 1000; y += 30)
                if (streets.All(sy => Math.Abs(y + 9 - sy) > 31) && Math.Abs(x + 9 - 300) > 25 && Math.Abs(x + 9 - 700) > 25)
                    buildings.Add(new DesignBuilding { Id = $"Q{x}_{y}", Min = new(x, y), Max = new(x + 18, y + 18), Height = storeys * 3 });
        foreach (double sy in streets)
            for (int i = 0; i < 18; i++)
            {
                double x = 330 + i * 20;
                buildings.Add(new DesignBuilding { Id = $"N{sy}_{i}", Min = new(x, sy + 9), Max = new(x + 18, sy + 21), Height = storeys * 3, Use = use });
                buildings.Add(new DesignBuilding { Id = $"S{sy}_{i}", Min = new(x, sy - 21), Max = new(x + 18, sy - 9), Height = storeys * 3, Use = use });
            }
        var roads = streets.Select(sy => new DesignRoad
        {
            Id = $"R{sy}", Points = [new(300, sy), new(700, sy)], Class = "4m Strasse", Importance = "k_W", Owner = "Gemeinde", Highway = "residential",
        }).ToList();
        roads.Add(new DesignRoad { Id = "W", Points = [new(300, 200), new(300, 800)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary" });
        roads.Add(new DesignRoad { Id = "E", Points = [new(700, 200), new(700, 800)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary" });
        return new RoadDesign
        {
            Name = "corral",
            Area = new DesignArea { Origin = new(2930000, 1330000), TilesE = 1, TilesN = 1 },
            Roads = roads,
            Buildings = buildings,
        };
    }

    private static List<ParkingBay> Kerb(RoadTile tile) => tile.Parking.Where(b => (b.Flags & ParkingBayFlags.Kerbside) != 0).ToList();

    [Fact]
    public void A_shopping_streets_run_ends_become_corrals_marked_yellow()
    {
        var tile = Assert.Single(DesignBuild.Run(Quarter("commercial")).RoadTiles);
        var kerb = Kerb(tile);
        var corrals = kerb.Where(b => b.Kind == ParkingBayKind.Bicycle).ToList();
        Assert.NotEmpty(corrals);
        Assert.All(corrals, c => Assert.True((c.Flags & ParkingBayFlags.Blocked) != 0));
        // each at an end of its run: a neighbour bay a pitch away on one side at most
        foreach (var c in corrals)
        {
            float pitch = (c.Flags & ParkingBayFlags.Parallel) != 0 ? ParkingBay.KerbLength : ParkingBay.StandardWidth;
            int neighbours = kerb.Count(b => b != c && Math.Abs(b.Z - c.Z) < 0.2f && Math.Abs(Math.Abs(b.X - c.X) - pitch) < 0.05f);
            Assert.True(neighbours <= 1, $"a corral at {c.X:F1},{c.Z:F1} with {neighbours} neighbours: a run's middle");
        }
        // marked: the bike symbol and a yellow outline
        Assert.Equal(corrals.Count, tile.Paint.Count(p => p.Type == PaintType.BikeSymbol && p.Rgba == PaintEmitter.Yellow
            && corrals.Any(c => Math.Abs(p.Vertices[0] - c.X) < 3 && Math.Abs(p.Vertices[2] - c.Z) < 3)));
        Assert.True(tile.Paint.Count(p => p.Type == PaintType.YellowSolid && p.Vertices.Length == 15) >= corrals.Count);
        // the lots' contract still holds: kerbside bays last
        int firstKerb = tile.Parking.FindIndex(b => (b.Flags & ParkingBayFlags.Kerbside) != 0);
        Assert.All(tile.Parking.Skip(firstKerb), b => Assert.True((b.Flags & ParkingBayFlags.Kerbside) != 0));

        // off: the same bays, all cars'
        var off = Kerb(Assert.Single(DesignBuild.Run(Quarter("commercial"), new DesignBuildOptions(BikeCorrals: false)).RoadTiles));
        Assert.Equal(kerb.Count, off.Count);
        Assert.DoesNotContain(off, b => b.Kind == ParkingBayKind.Bicycle);
    }

    [Fact]
    public void A_corral_has_its_yellow_outline_and_no_line_of_the_zones_colour()
    {
        // #3243: the corral's bay took a blue line and a yellow one 15 cm inside it, side by side. Now the zone's lines stop at it.
        var tile = Assert.Single(DesignBuild.Run(Quarter("commercial")).RoadTiles);
        var corrals = Kerb(tile).Where(b => b.Kind == ParkingBayKind.Bicycle && (b.Flags & ParkingBayFlags.Parallel) != 0).ToList();
        Assert.NotEmpty(corrals);
        var zoneLines = tile.Paint.Where(p => p.Shape == PaintShape.Polyline && p.Type == PaintType.WhiteSolid
            && p.Width == TileRewriter.KerbLineWidth && p.Rgba is PaintEmitter.White or PaintEmitter.Blue).ToList();
        Assert.NotEmpty(zoneLines);
        const float halfLength = ParkingBay.KerbLength / 2, halfDepth = 1.5f;
        foreach (var c in corrals)
        {
            // the bay's frame: along the way a car in it would face, across toward the kerb or the lane
            float ax = -MathF.Sin(c.Heading), az = -MathF.Cos(c.Heading);
            (float Along, float Across) Local(float x, float z) => ((x - c.X) * ax + (z - c.Z) * az, (x - c.X) * az - (z - c.Z) * ax);
            foreach (var line in zoneLines)
            {
                var v = line.Vertices;
                int n = v.Length / 3;
                // a divider across a corral's end
                if (n == 2)
                {
                    var m = Local((v[0] + v[3]) / 2, (v[2] + v[5]) / 2);
                    Assert.False(MathF.Abs(MathF.Abs(m.Along) - halfLength) < 0.1f && MathF.Abs(m.Across) < halfDepth,
                        $"a divider of the zone's colour at the end of the corral at {c.X:F1},{c.Z:F1}");
                }
                // an edge line along it
                for (int i = 0; i + 1 < n; i++)
                    for (int k = 0; k <= 20; k++)
                    {
                        float t = k / 20f;
                        var q = Local(v[i * 3] + (v[i * 3 + 3] - v[i * 3]) * t, v[i * 3 + 2] + (v[i * 3 + 5] - v[i * 3 + 2]) * t);
                        Assert.False(MathF.Abs(q.Along) < halfLength - 0.1f && MathF.Abs(q.Across) < halfDepth,
                            $"a line of the zone's colour along the corral at {c.X:F1},{c.Z:F1} ({q.Along:F2}, {q.Across:F2})");
                    }
            }
            // its own outline: a closed yellow ring round it, its corners on the bay's ends
            Assert.Contains(tile.Paint, p => p.Type == PaintType.YellowSolid && p.Vertices.Length == 15
                && Enumerable.Range(0, 4).All(i => MathF.Abs(MathF.Abs(Local(p.Vertices[i * 3], p.Vertices[i * 3 + 2]).Along) - halfLength) < 0.05f));
        }
    }

    [Fact]
    public void Flats_alone_draw_no_corral()
    {
        var kerb = Kerb(Assert.Single(DesignBuild.Run(Quarter(use: null)).RoadTiles));
        Assert.NotEmpty(kerb);
        Assert.DoesNotContain(kerb, b => b.Kind == ParkingBayKind.Bicycle);
    }

    [Fact]
    public void A_corral_stands_two_racks_with_bikes_across_its_bay()
    {
        // a street along +X at z 100; a parallel bay 3.5 m north of its line (z 96.5), a car in it would face -X (heading +90°)
        var roads = new RoadTile
        {
            Id = new TileId(2600, 1200),
            Segments = [new RoadSegment { Class = RoadClass.Minor, Width = 6f, Points = [0, 0, 100, 200, 0, 100] }],
        };
        roads.Parking.Add(new ParkingBay(50, 0, 96.5f, MathF.PI / 2, ParkingBayKind.Bicycle,
            ParkingBayFlags.Kerbside | ParkingBayFlags.Parallel | ParkingBayFlags.Blocked, ParkingZone.White));
        roads.Parking.Add(new ParkingBay(60, 0, 96.5f, MathF.PI / 2, ParkingBayKind.Car, ParkingBayFlags.Kerbside | ParkingBayFlags.Parallel, ParkingZone.White));
        var items = new List<ClutterItem>();
        BikeCorrals.AddTo(items, roads);
        Assert.Equal(2, items.Count);
        Assert.All(items, it =>
        {
            Assert.Equal(ClutterKind.BikeRack, it.Kind);
            // along the bay, inside its 5.5 m, at its middle across
            Assert.InRange(it.Foot.X, 50 - 2.75f + 1.2f, 50 + 2.75f - 1.2f);
            Assert.Equal(96.5f, it.Foot.Z, 3);
            // the bikes' front wheels toward the street (south, +Z)
            Assert.True(it.Front.Z > 0.99f);
            Assert.InRange(it.Variant & 3, 1, 3);
        });
        // drawn and collided like S6's racks
        var g = new UnitSport.Terrain.Village.VillagePieces.Geo();
        foreach (var it in items) StreetClutter.Emit(g, it);
        Assert.NotEmpty(g.Vertices);
        Assert.NotEmpty(g.Faces);
    }
}

