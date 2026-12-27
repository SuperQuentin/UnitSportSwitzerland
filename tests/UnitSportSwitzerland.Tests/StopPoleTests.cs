using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Design;
using UnitSport.Tools.RoadGen.Rewrite;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// One sign per bus stop (#3047). A timetabled stop gets its totem from the transit lines (<c>EmitStops</c>), and the street look
/// puts a bus-stop pole at each OSM <c>highway=bus_stop</c> node no totem stands for. The street look checked only its own lines
/// frame for totems, which never holds one, so London's stops stood with both, 1,275 of them. Now a totem within 25 m on the
/// node's side of the street stands for it, whatever tile it is filed under and from either side of a block's edge. A totem
/// across the street is the other way's stop, and the node there keeps its pole.
/// </summary>
public sealed class StopPoleTests
{
    private static readonly (double E, double N) Origin = (2930000, 1330000);

    /// <summary>
    /// An Ontario street west to east along y 500 over two tiles (x 100 to 1900), houses 20 m back, and a timetabled stop at
    /// <paramref name="stopX"/>.
    /// </summary>
    private static RoadDesign Street(double stopX)
    {
        var buildings = new List<DesignBuilding>();
        for (int x = 120; x < 1880; x += 40)
        {
            buildings.Add(new DesignBuilding { Id = $"N{x}", Min = new(x, 520), Max = new(x + 14, 532), Height = 8 });
            buildings.Add(new DesignBuilding { Id = $"S{x}", Min = new(x, 468), Max = new(x + 14, 480), Height = 8 });
        }
        return new RoadDesign
        {
            Name = "stop-poles",
            Rules = "ontario",
            Area = new DesignArea { Origin = new(Origin.E, Origin.N), TilesE = 2, TilesN = 1 },
            Roads = [new DesignRoad { Id = "R", Points = [new(100, 500), new(1900, 500)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary" }],
            Buildings = buildings,
            BusStops = [new DesignBusStop { Id = "B", At = new(stopX, 500), Toward = new(stopX + 10, 500), Side = 1 }],
        };
    }

    /// <summary>The design built with OSM bus-stop nodes at <paramref name="nodes"/> (design metres): its totems and poles in design metres.</summary>
    private static (List<(double X, double Y)> Totems, List<(double X, double Y)> Poles) Build(RoadDesign design, int blockSize, params (double X, double Y)[] nodes)
    {
        var compiled = DesignCompiler.Compile(design);
        var streets = new TileRewriter.StreetData();
        foreach (var (x, y) in nodes) streets.Furniture.Add(("bus_stop", new Vec2(Origin.E + x, Origin.N + y)));
        var options = DesignBuild.StageOptions(compiled, new DesignBuildOptions(BlockSize: blockSize));
        var loop = new MemoryTileLoop(compiled.Region, options, _ => { }, streets: streets);
        loop.Run(_ => { });
        var totems = new List<(double, double)>();
        var poles = new List<(double, double)>();
        foreach (var (id, (tile, _)) in loop.Output)
            foreach (var p in tile.PointProps)
            {
                var at = (id.E * 1000.0 + p.X - Origin.E, id.N * 1000.0 + 1000 - p.Z - Origin.N);
                if (p.Type == PointPropType.BusStop) totems.Add(at);
                else if (p.Type == PointPropType.StreetFurniture && StreetPieces.Piece(p.Variant) == StreetPieces.BusStopPole) poles.Add(at);
            }
        return (totems, poles);
    }

    private static string Show(List<(double X, double Y)> at) => string.Join("; ", at.Select(a => $"{a.X:0.0},{a.Y:0.0}"));

    [Fact]
    public void A_totem_stands_for_the_mapped_stop_on_its_side_and_the_far_side_keeps_its_pole()
    {
        // the stop's own node 6 m along, 8 m out on each side of the street: one is the totem's stop, the other the far side's
        var (totems, poles) = Build(Street(500), 2, (506, 508), (506, 492));
        var totem = Assert.Single(totems);
        var pole = Assert.Single(poles);
        Assert.True(Math.Sign(pole.Y - 500) == -Math.Sign(totem.Y - 500), $"totem {Show(totems)}, poles {Show(poles)}");
    }

    [Fact]
    public void A_totem_filed_under_the_next_tile_stands_for_the_mapped_stop()
    {
        // the totem in the west tile (x 990), the stop's nodes in the east one (x 1008), one block over both
        var (totems, poles) = Build(Street(990), 2, (1008, 508), (1008, 492));
        var totem = Assert.Single(totems);
        Assert.True(totem.X < 1000, Show(totems));
        var pole = Assert.Single(poles);
        Assert.True(pole.X > 1000 && Math.Sign(pole.Y - 500) == -Math.Sign(totem.Y - 500), $"totem {Show(totems)}, poles {Show(poles)}");
    }

    [Fact]
    public void A_totem_across_a_block_edge_stands_for_the_mapped_stop()
    {
        // a block a tile: the west block writes the totem, the east block places the street look and must see it through its halo
        var (totems, poles) = Build(Street(990), 1, (1008, 508), (1008, 492));
        var totem = Assert.Single(totems);
        var pole = Assert.Single(poles);
        Assert.True(pole.X > 1000 && Math.Sign(pole.Y - 500) == -Math.Sign(totem.Y - 500), $"totem {Show(totems)}, poles {Show(poles)}");
    }

    [Fact]
    public void A_mapped_stop_on_the_carriageway_is_the_totem_s_whichever_side()
    {
        // a node on the road itself (a stop position) has no side of its own: the totem within 25 m stands for it
        var (totems, poles) = Build(Street(500), 2, (504, 500.5));
        Assert.Single(totems);
        Assert.True(poles.Count == 0, Show(poles));
    }

    [Fact]
    public void A_mapped_stop_no_line_serves_keeps_its_pole()
    {
        // 200 m from the timetabled stop: OSM's stop stays as OSM has it
        var (_, poles) = Build(Street(500), 2, (700, 508));
        var pole = Assert.Single(poles);
        Assert.InRange(pole.X, 690, 710);
    }
}
