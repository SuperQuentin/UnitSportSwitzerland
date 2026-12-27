using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>#2771: the streets' official names on the road pieces (<c>SNAM</c>), and the name plates that follow them.</summary>
public class StreetNameTests
{
    private const string Biel = "Salzhausstrasse / Rue de la Gabelle", Long = "Chemin Général Charles-Jules-Guiguer-de-Prangins";

    private static RoadSegment Seg(Vector2 a, Vector2 b, string? name, RoadClass c = RoadClass.Road) => new()
    {
        Class = c, Width = 6, Points = [a.X, 0, a.Y, b.X, 0, b.Y], Attributes = new RoadAttributes(WidthCm: 600, Name: name),
    };

    /// <summary>A crossing at the origin with streets east, south and west, and its cap.</summary>
    private static RoadTile Crossing(string? east, string? south, string? west, RoadTileFlags flags) => new()
    {
        Id = new TileId(2600, 1200), Flags = flags,
        Segments = [Seg(new(0, 0), new(60, 0), east), Seg(new(0, 0), new(0, 60), south), Seg(new(0, 0), new(-60, 0), west)],
        Junctions = { new RoadJunction { Class = RoadClass.Road, Layer = 0, Vertices = [-3, 0, -3, 3, 0, -3, 3, 0, 3, -3, 0, 3], Indices = [0, 1, 2, 0, 2, 3] } },
    };

    private static byte[] Encoded(RoadTile t) { using var ms = new MemoryStream(); RoadCodec.Encode(t, ms); return ms.ToArray(); }
    private static RoadTile Decoded(byte[] b) { using var ms = new MemoryStream(b); return RoadCodec.Decode(ms); }

    private static int At(byte[] bytes, string tag)
    {
        var t = System.Text.Encoding.ASCII.GetBytes(tag);
        for (int i = bytes.Length - 4; i >= 0; i--) if (bytes.AsSpan(i, 4).SequenceEqual(t)) return i;
        return -1;
    }

    [Fact]
    public void Names_come_back_on_their_pieces_in_a_file_and_in_a_leaf()
    {
        var tile = Crossing(Biel, null, Long, RoadTileFlags.StreetNames);
        foreach (var back in new[] { Decoded(Encoded(tile)), LeafRoads.Decode(LeafRoads.Encode(tile)) })
        {
            Assert.Equal([Biel, null, Long], back.Segments.Select(s => s.Attributes.Name));
            Assert.True((back.Flags & RoadTileFlags.StreetNames) != 0);
        }
        Assert.Equal(Encoded(tile), Encoded(Decoded(Encoded(tile))));
    }

    [Fact]
    public void A_tile_without_names_is_written_as_before()
    {
        Assert.Equal(-1, At(Encoded(Crossing(null, null, null, RoadTileFlags.None)), "SNAM"));
        // three streets differing only in their names share one attribute record
        byte[] with = Encoded(Crossing("A", "B", "C", RoadTileFlags.None)), without = Encoded(Crossing(null, null, null, RoadTileFlags.None));
        Assert.Equal(8 + 1 + 1 + 3 * 2 + 3, with.Length - without.Length);
    }

    [Fact]
    public void A_newer_names_section_reads_as_names_never_looked_up()
    {
        var bytes = Encoded(Crossing("A", "B", "A", RoadTileFlags.StreetNames));
        bytes[At(bytes, "SNAM") + 8] = 99;
        var back = Decoded(bytes);
        Assert.All(back.Segments, s => Assert.Null(s.Attributes.Name));
        Assert.True((back.Flags & RoadTileFlags.StreetNames) == 0);
    }

    [Fact]
    public void A_game_that_does_not_know_the_section_reads_the_rest()
    {
        var bytes = Encoded(Crossing("A", "B", "A", RoadTileFlags.StreetNames));
        "XXXX"u8.CopyTo(bytes.AsSpan(At(bytes, "SNAM")));
        var back = Decoded(bytes);
        Assert.Equal(3, back.Segments.Count);
        Assert.All(back.Segments, s => Assert.Equal(600, s.Attributes.WidthCm));
    }

    [Fact]
    public void A_piece_cut_from_a_street_keeps_its_name() => Assert.Equal(Biel, new RoadAttributes(Name: Biel).Cut(false, false).Name);

    [Fact]
    public void The_names_file_is_read_by_uuid()
    {
        var names = StreetNameFile.Parse(["# (c)", "uuid\tname", "{A}\tRue de l'Île", "{B}\t" + Biel, "{C}\t"]);
        Assert.Equal(2, names.Count);
        Assert.Equal(Biel, names["{B}"]);
        Assert.Null(StreetNameFile.TryLoad("no/such/street_names.tsv"));
    }

    // ---- the plates ----------------------------------------------------------------------------------------------

    /// <summary>Addresses that would name the east arm Rue de Lyon and the south arm Avenue Wendt.</summary>
    private static readonly AddressTile Addresses = new()
    {
        Streets = ["Rue de Lyon", "Avenue Wendt"],
        Entrances = [new Entrance(7, 0, "1", 20, 6), new Entrance(8, 0, "3", 40, 6), new Entrance(9, 1, "2", 6, 20), new Entrance(10, 1, "4", 6, 45)],
    };

    private static List<string> Plates(RoadTile roads, AddressTile? addresses) =>
        StreetSignPlan.Names(roads, [StreetSignPlanTests.Box(6, 6, 30, 30, 15, 7)], addresses).Select(p => p.Text).Order().ToList();

    [Fact]
    public void Official_names_win_and_need_no_addresses()
    {
        var roads = Crossing("Hauptstrasse", "Dorfgasse", "Hauptstrasse", RoadTileFlags.StreetNames);
        Assert.Equal(["Dorfgasse", "Hauptstrasse"], Plates(roads, Addresses));
        Assert.Equal(["Dorfgasse", "Hauptstrasse"], Plates(roads, null));
    }

    [Fact]
    public void The_addresses_are_never_mixed_in_where_the_tile_has_official_names()
    {
        // one street named: nothing to tell apart, and the guess does not fill in the other
        Assert.Empty(Plates(Crossing("Hauptstrasse", null, null, RoadTileFlags.StreetNames), Addresses));
        Assert.Empty(Plates(Crossing(null, null, null, RoadTileFlags.StreetNames), Addresses));
    }

    [Fact]
    public void A_tile_from_before_the_names_keeps_the_guess() =>
        Assert.Equal(["Avenue Wendt", "Rue de Lyon"], Plates(Crossing(null, null, null, RoadTileFlags.None), Addresses));

    [Fact]
    public void Two_languages_and_long_names_go_on_two_lines()
    {
        Assert.Equal(["Salzhausstrasse", "Rue de la Gabelle"], StreetSignPlan.NameLines(Biel));
        Assert.Equal(["Chemin Général Charles-", "Jules-Guiguer-de-Prangins"], StreetSignPlan.NameLines(Long));
        Assert.Equal(["Senda Camona da Cavardiras"[..12], "da Cavardiras"], StreetSignPlan.NameLines("Senda Camona da Cavardiras"));
        Assert.Equal(["Route de la Pisciculture"], StreetSignPlan.NameLines("Route de la Pisciculture"));
        Assert.Equal(["Crösa/Caraccio"], StreetSignPlan.NameLines("Crösa/Caraccio"));
        Assert.Equal(StreetSignPlan.NameHeight + StreetSignPlan.NameLineStep, StreetSignPlan.NameHeightOf(Biel));
        Assert.True(StreetSignPlan.NameWidth(Long) <= 1.5f);
    }
}
