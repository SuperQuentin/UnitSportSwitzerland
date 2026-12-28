using UnitSport.Build;
using UnitSport.Items;
using Xunit;

namespace UnitSport.Tests;

/// <summary>Corner stairs (#3109): one piece over three cells and the two edges between them.</summary>
public class CornerStairsTests
{
    private static Piece Corner(bool left, int dir, int x = 0, int y = 0, int z = 0, bool grounded = false, BuildMaterial m = BuildMaterial.Wood) =>
        new(Slot.Volume(x, y, z), left ? PieceKind.CornerLeft : PieceKind.CornerRight, dir, m, grounded);

    private static Piece Floor(int x, int y, int z, bool grounded = false) => new(Slot.Floor(x, y, z), PieceKind.Floor, 0, BuildMaterial.Wood, grounded);

    private static Piece Wall(Slot edge) => new(edge, PieceKind.Wall, 0, BuildMaterial.Wood, true);

    private static (int X, int Z) Add((int X, int Z) a, (int X, int Z) b) => (a.X + b.X, a.Z + b.Z);

    public static TheoryData<bool, int> Ways()
    {
        var data = new TheoryData<bool, int>();
        foreach (bool left in new[] { true, false })
            for (int dir = 0; dir < 4; dir++) data.Add(left, dir);
        return data;
    }

    /// <summary>The platform's cell, the second flight's cell and the way it climbs, worked out here independently.</summary>
    private static ((int X, int Z) B, (int X, int Z) C, int Exit) Shape(bool left, int dir)
    {
        var ahead = new (int X, int Z)[] { (0, -1), (1, 0), (0, 1), (-1, 0) };
        int exit = (dir + (left ? 3 : 1)) % 4;
        var b = ahead[dir];
        return (b, Add(b, ahead[exit]), exit);
    }

    [Fact]
    public void Left_and_right_are_as_a_walker_sees_them()
    {
        // climbing toward -Z (north), left is -X and right is +X; climbing toward +Z it is the other way round
        Assert.Equal(3, BuildGrid.ExitDir(Corner(true, 0)));
        Assert.Equal(1, BuildGrid.ExitDir(Corner(false, 0)));
        Assert.Equal(1, BuildGrid.ExitDir(Corner(true, 2)));
        Assert.Equal(3, BuildGrid.ExitDir(Corner(false, 2)));
    }

    [Theory, MemberData(nameof(Ways))]
    public void It_takes_three_cells_and_the_two_edges_between_them(bool left, int dir)
    {
        var (b, c, exit) = Shape(left, dir);
        Span<Slot> slots = stackalloc Slot[BuildGrid.MaxSlots];
        Assert.Equal(5, BuildGrid.Slots(Corner(left, dir), slots));
        Assert.Equal(new[]
        {
            Slot.Volume(0, 0, 0), Slot.Volume(b.X, 0, b.Z), Slot.Volume(c.X, 0, c.Z),
            Slot.Edge(0, 0, 0, dir), Slot.Edge(b.X, 0, b.Z, exit),
        }, slots.ToArray());
        // every other piece takes its own place only
        Assert.Equal(1, BuildGrid.Slots(Floor(0, 0, 0), slots));
    }

    [Theory, MemberData(nameof(Ways))]
    public void Nothing_shares_its_places_either_way_round(bool left, int dir)
    {
        var (b, c, exit) = Shape(left, dir);
        var corner = Corner(left, dir, grounded: true);
        var others = new[]
        {
            new Piece(Slot.Volume(0, 0, 0), PieceKind.Stairs, 0, BuildMaterial.Wood, true),
            new Piece(Slot.Volume(b.X, 0, b.Z), PieceKind.Pillar, 0, BuildMaterial.Wood, true),
            new Piece(Slot.Volume(c.X, 0, c.Z), PieceKind.Roof, 0, BuildMaterial.Wood, true),
            Wall(Slot.Edge(0, 0, 0, dir)),
            Wall(Slot.Edge(b.X, 0, b.Z, exit)),
        };
        foreach (var other in others)
        {
            Assert.NotNull(BuildGrid.CannotPlace(new[] { corner }, other));   // new onto old
            Assert.NotNull(BuildGrid.CannotPlace(new[] { other }, corner));   // old onto new
        }
        // the fourth cell of the square, its own floor slots and its outer edges stay free
        var d = Shape(left, dir).Exit;
        var side = new (int X, int Z)[] { (0, -1), (1, 0), (0, 1), (-1, 0) }[d];
        foreach (var free in new[]
        {
            new Piece(Slot.Volume(side.X, 0, side.Z), PieceKind.Pillar, 0, BuildMaterial.Wood, true),
            Wall(Slot.Edge(0, 0, 0, d)),
            Wall(Slot.Edge(0, 0, 0, (dir + 2) % 4)),
            Floor(0, 0, 0, grounded: true),
        })
        {
            Assert.Null(BuildGrid.CannotPlace(new[] { corner }, free));
            Assert.Null(BuildGrid.CannotPlace(new[] { free }, corner));
        }
    }

    [Theory, MemberData(nameof(Ways))]
    public void Two_of_them_cannot_overlap(bool left, int dir)
    {
        var (_, c, _) = Shape(left, dir);
        var first = Corner(left, dir, grounded: true);
        // another whose anchor is the first's last cell, and one whose entry is that cell from any side
        for (int d = 0; d < 4; d++)
            Assert.NotNull(BuildGrid.CannotPlace(new[] { first }, Corner(!left, d, c.X, 0, c.Z, grounded: true)));
        Assert.Null(BuildGrid.CannotPlace(new[] { first }, Corner(left, dir, 0, 1, 0, grounded: true)));   // a storey up
    }

    [Theory, MemberData(nameof(Ways))]
    public void It_rests_on_a_floor_and_carries_one_at_its_exit(bool left, int dir)
    {
        var (b, c, exit) = Shape(left, dir);
        var step = new (int X, int Z)[] { (0, -1), (1, 0), (0, 1), (-1, 0) }[exit];
        var landing = Floor(c.X + step.X, 1, c.Z + step.Z);
        // a floor in the entry cell, or in the platform's cell, holds it
        foreach (var under in new[] { Floor(0, 0, 0, grounded: true), Floor(b.X, 0, b.Z, grounded: true) })
        {
            var support = BuildGrid.Support(new[] { under, Corner(left, dir), landing });
            Assert.Equal(0, support[Slot.Volume(0, 0, 0)]);
            Assert.Equal(0, support[landing.Slot]);
        }
        // and taking it away takes the landing with it
        var all = new List<Piece> { Corner(left, dir, grounded: true), landing };
        Assert.Empty(BuildGrid.Fallen(all));
        Assert.Equal(landing.Slot, TakeBackLogic.Falling(all, Slot.Volume(0, 0, 0)).Single().Slot);
    }

    [Theory, MemberData(nameof(Ways))]
    public void A_pillar_or_a_wall_holds_it(bool left, int dir)
    {
        var (b, _, _) = Shape(left, dir);
        var pillar = new Piece(Slot.Volume(b.X, -1, b.Z), PieceKind.Pillar, 0, BuildMaterial.Stone, true);
        var wall = new Piece(Slot.Edge(0, -1, 0, (dir + 2) % 4), PieceKind.Wall, 0, BuildMaterial.Stone, true);
        foreach (var under in new[] { pillar, wall })
            Assert.Equal(0, BuildGrid.Support(new[] { under, Corner(left, dir) })[Slot.Volume(0, 0, 0)]);
        Assert.NotNull(BuildGrid.CannotPlace(Array.Empty<Piece>(), Corner(left, dir)));
    }

    [Fact]
    public void It_costs_twice_the_stairs_in_all_but_sandbags()
    {
        foreach (var m in new[] { BuildMaterial.Wood, BuildMaterial.Stone, BuildMaterial.Metal })
            foreach (var k in new[] { PieceKind.CornerLeft, PieceKind.CornerRight })
            {
                Assert.True(BuildGrid.Allowed(k, m));
                Assert.Equal(BuildGrid.Cost(PieceKind.Stairs, m).Select(c => (c.Id, c.Count * 2)), BuildGrid.Cost(k, m));
                Assert.Equal(1.5f * BuildGrid.MaxHp(PieceKind.Stairs, m), BuildGrid.MaxHp(k, m));
            }
        Assert.False(BuildGrid.Allowed(PieceKind.CornerLeft, BuildMaterial.Sandbag));
    }

    [Fact]
    public void Saved_and_sent_numbers_are_appended()
    {
        // saves name the kind, the wire sends the number: the old ones keep theirs
        Assert.Equal(7, (int)PieceKind.Pillar);
        Assert.Equal(8, (int)PieceKind.CornerLeft);
        Assert.Equal(9, (int)PieceKind.CornerRight);
        Assert.True(Enum.TryParse<PieceKind>("CornerLeft", out var k) && k == PieceKind.CornerLeft);
    }

    [Theory, MemberData(nameof(Ways))]
    public void A_floor_is_not_offered_where_it_would_be_taken_and_one_is_at_the_exit(bool left, int dir)
    {
        var (_, c, _) = Shape(left, dir);
        var grid = new[] { Corner(left, dir, grounded: true) };
        // looking down through the air above the second flight's cell: a floor at the next storey there is held
        var eye = new System.Numerics.Vector3((c.X + 0.5f) * BuildGrid.Cell, 5f, (c.Z + 0.5f) * BuildGrid.Cell);
        var pick = BuildPick.Back(grid, new Sight(eye, new(0, -1, 0), 2.7f), PieceKind.Floor, BuildMaterial.Wood, 0);
        Assert.NotNull(pick);
    }
}
