using System.Numerics;
using UnitSport.Interiors;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// The furnishing rules of a custom interior (#2486): the placer on a rectangular bedroom, a small one, an L-shaped living room, a
/// kitchen, an office and a hall. Each main piece meets its rules where the room allows, the winner is a valid, walkable plan, and
/// the same room comes out the same.
/// </summary>
public class HarmonyTests
{
    private static HOpening Door(float x, float z, float nx, float nz, float w = 0.9f) => new(false, false, new(x, z), new(nx, nz), w, 0, 2.1f);
    private static HOpening Win(float x, float z, float nx, float nz, float w = 1.2f) => new(true, false, new(x, z), new(nx, nz), w, 0.9f, 2.0f);

    private static HRoom Room(HKind kind, float w, float d, params HOpening[] o) => new()
    {
        Kind = kind, X0 = 0, Z0 = 0, X1 = w, Z1 = d, Openings = o.ToList(), Poly = HGeo.RectPoly(new HRect(0, 0, w, d)),
    };

    /// <summary>Places a piece as the generator does: the best candidate that is valid and keeps the room walkable.</summary>
    private static HPiece? Put(HRoom r, List<HPiece> placed, HRole role, float w, float d, float h, HFamily fam, float[]? gaps = null, float lift = 0)
    {
        var blocked = r.Doors.Select(x => new HRect(MathF.Min(x.At.X, (x.At + x.In * 1.1f).X) - 0.7f, MathF.Min(x.At.Y, (x.At + x.In * 1.1f).Y) - 0.7f,
            MathF.Max(x.At.X, (x.At + x.In * 1.1f).X) + 0.7f, MathF.Max(x.At.Y, (x.At + x.In * 1.1f).Y) + 0.7f)).ToList();
        foreach (var c in HarmonyPlacer.Rank(r, placed, blocked, new HPiece(role, 0, 0, w, d, h, lift, 0), fam, gaps ?? [0f], 0.05f))
        {
            var all = placed.Append(c.Piece).ToList();
            if (!HarmonyWalk.Reaches(r, all)) continue;
            placed.Add(c.Piece);
            return c.Piece;
        }
        return null;
    }

    private static bool Met(HReport rep, string id) => rep.Results.Where(x => x.Id == id).All(x => x.Met) && rep.Results.Any(x => x.Id == id);

    [Fact]
    public void A_bedroom_bed_is_backed_by_a_wall_sees_the_door_and_is_out_of_its_line()
    {
        // 4 x 3.5, the door in the front wall near a corner, a window in the back wall
        var r = Room(HKind.Bedroom, 4f, 3.5f, Door(0.8f, 0, 0, 1), Win(2f, 3.5f, 0, -1));
        var placed = new List<HPiece>();
        var bed = Put(r, placed, HRole.Bed, 1.6f, 2.05f, 0.55f, HFamily.Wall);
        Assert.NotNull(bed);
        var rep = HarmonyRules.Score(r, placed);
        foreach (var id in new[] { "bed.head-wall", "bed.no-window", "bed.sees-door", "bed.not-in-door-line" })
            Assert.True(Met(rep, id), $"{id}: {rep.Line("bedroom")}");
        Assert.Empty(rep.BrokenMain);
    }

    [Fact]
    public void A_small_bedroom_takes_the_best_compromise_and_is_still_valid_and_walkable()
    {
        // 2.6 x 3 with the door in the middle of a long wall: a bed cannot meet every rule
        var r = Room(HKind.Bedroom, 2.6f, 3f, Door(1.3f, 0, 0, 1), Win(1.3f, 3f, 0, -1, 0.9f));
        var placed = new List<HPiece>();
        var bed = Put(r, placed, HRole.Bed, 0.9f, 2.0f, 0.5f, HFamily.Wall);
        Assert.NotNull(bed);
        Assert.True(HarmonyPlacer.Valid(r, [], [], bed!, 0.05f));
        Assert.True(HarmonyWalk.Reaches(r, placed));
        // its head is on a wall and not under the window, whatever else gives
        var rep = HarmonyRules.Score(r, placed);
        Assert.True(Met(rep, "bed.head-wall"), rep.Line("small"));
        Assert.True(Met(rep, "bed.no-window"), rep.Line("small"));
    }

    [Fact]
    public void An_L_shaped_living_room_puts_the_sofa_on_a_solid_wall_with_something_to_look_at()
    {
        // the core is 6 x 3; the room goes on round the corner (the arm 3.5..6 wide, to z 5 is NOT in it: the L is 0..3.5 x 3..5)
        var r = Room(HKind.Living, 6f, 3f, Door(0.8f, 0, 0, 1), Win(5.99f, 1.5f, -1, 0));
        r.Poly = [new(0, 0), new(6, 0), new(6, 3), new(3.5f, 3), new(3.5f, 5), new(0, 5)];
        var placed = new List<HPiece>();
        var sofa = Put(r, placed, HRole.Sofa, 2.0f, 0.85f, 0.8f, HFamily.Wall);
        Assert.NotNull(sofa);
        var rep = HarmonyRules.Score(r, placed);
        Assert.True(Met(rep, "sofa.back-wall"), rep.Line("living"));
        Assert.True(Met(rep, "sofa.sees-door"), rep.Line("living"));
        Assert.True(Met(rep, "sofa.focus"), rep.Line("living"));
        // never in the arm's open side: the polygon decides what is a wall
        Assert.True(r.Contains(sofa!.Centre));
        Assert.True(HarmonyPlacer.Valid(r, [], [], sofa, 0.05f));
    }

    [Fact]
    public void A_kitchen_stove_keeps_its_distance_from_the_sink_and_the_fridge()
    {
        var r = Room(HKind.Kitchen, 4f, 3.2f, Door(0.8f, 0, 0, 1), Win(2.5f, 3.2f, 0, -1));
        var placed = new List<HPiece>();
        Assert.NotNull(Put(r, placed, HRole.Counter, 2.4f, 0.6f, 0.9f, HFamily.Wall));
        Assert.NotNull(Put(r, placed, HRole.Fridge, 0.6f, 0.65f, 1.8f, HFamily.Wall));
        Assert.NotNull(Put(r, placed, HRole.Sink, 0.6f, 0.45f, 0.85f, HFamily.Wall));
        var stove = Put(r, placed, HRole.Stove, 0.6f, 0.6f, 0.9f, HFamily.Wall);
        Assert.NotNull(stove);
        var rep = HarmonyRules.Score(r, placed);
        Assert.True(Met(rep, "kitchen.stove-gap"), rep.Line("kitchen"));
        Assert.True(Met(rep, "kitchen.stove-opposite"), rep.Line("kitchen"));
        Assert.True(Met(rep, "kitchen.stove-window"), rep.Line("kitchen"));
    }

    [Fact]
    public void An_office_desk_has_a_wall_behind_the_sitter_and_sees_the_door()
    {
        var r = Room(HKind.Office, 4f, 3.5f, Door(3.2f, 0, 0, 1), Win(1.5f, 3.5f, 0, -1));
        var placed = new List<HPiece>();
        var desk = Put(r, placed, HRole.Desk, 1.4f, 0.7f, 0.75f, HFamily.Wall | HFamily.Facing, [0f, 0.5f, 0.9f, 1.1f]);
        Assert.NotNull(desk);
        var rep = HarmonyRules.Score(r, placed);
        foreach (var id in new[] { "desk.back-wall", "desk.sees-door", "desk.not-in-door-line", "desk.far-view" })
            Assert.True(Met(rep, id), $"{id}: {rep.Line("office")}");
    }

    [Fact]
    public void A_hall_mirror_hangs_on_a_side_wall_never_facing_the_front_door()
    {
        // the front door in the middle of the front wall, the hall running in 5 m
        var r = Room(HKind.Hall, 2.4f, 5f, Door(1.2f, 0, 0, 1), Door(1.2f, 5f, 0, -1));
        var placed = new List<HPiece>();
        var mirror = Put(r, placed, HRole.Mirror, 0.7f, 0.04f, 1.0f, HFamily.Wall, [0f], 1.0f);
        Assert.NotNull(mirror);
        var rep = HarmonyRules.Score(r, placed);
        Assert.True(Met(rep, "mirror.side-wall"), rep.Line("hall"));
        Assert.True(Met(rep, "mirror.not-facing-door"), rep.Line("hall"));
    }

    [Fact]
    public void The_toilet_is_not_in_the_door_line()
    {
        var r = Room(HKind.Bathroom, 2.2f, 2.6f, Door(1.1f, 0, 0, 1));
        var placed = new List<HPiece>();
        var toilet = Put(r, placed, HRole.Toilet, 0.4f, 0.65f, 0.75f, HFamily.Wall);
        Assert.NotNull(toilet);
        var rep = HarmonyRules.Score(r, placed);
        Assert.True(Met(rep, "bath.toilet-axis"), rep.Line("bath"));
    }

    [Fact]
    public void A_window_keeps_everything_taller_than_its_sill_off_the_floor_before_it()
    {
        var r = Room(HKind.Living, 4f, 3.5f, Door(0.8f, 0, 0, 1), Win(2f, 3.5f, 0, -1, 1.6f));
        var tall = new HPiece(HRole.Other, 2f, 3.2f, 0.5f, 0.4f, 2.0f, 0, 0);
        Assert.False(HarmonyPlacer.Valid(r, [], [], tall, 0.05f));
        var low = tall with { H = 0.5f };
        Assert.True(HarmonyPlacer.Valid(r, [], [], low, 0.05f));
    }

    [Fact]
    public void The_same_room_is_furnished_the_same_way_twice()
    {
        HPiece? Run()
        {
            var r = Room(HKind.Bedroom, 4f, 3.5f, Door(0.8f, 0, 0, 1), Win(2f, 3.5f, 0, -1));
            var placed = new List<HPiece>();
            Put(r, placed, HRole.Bed, 1.6f, 2.05f, 0.55f, HFamily.Wall);
            return Put(r, placed, HRole.Desk, 1.2f, 0.6f, 0.75f, HFamily.Wall | HFamily.Facing, [0f, 0.9f]);
        }
        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void A_piece_in_the_line_of_a_door_is_found_and_a_blocked_door_is_not_reachable()
    {
        var r = Room(HKind.Bedroom, 4f, 3.5f, Door(2f, 0, 0, 1));
        Assert.True(HarmonyRules.InLine(r, new HRect(1.6f, 1.2f, 2.4f, 2.0f)));
        Assert.False(HarmonyRules.InLine(r, new HRect(0.1f, 2.5f, 0.9f, 3.4f)));
        // a wall of furniture across the room cuts the second door off
        var two = Room(HKind.Hall, 4f, 3f, Door(1f, 0, 0, 1), Door(3f, 3f, 0, -1));
        Assert.True(HarmonyWalk.Reaches(two, []));
        Assert.False(HarmonyWalk.Reaches(two, [new HPiece(HRole.Other, 2f, 1.5f, 4f, 0.5f, 1.0f, 0, 0)]));
    }

    [Fact]
    public void Bagua_cells_are_laid_from_the_main_door()
    {
        var r = Room(HKind.Living, 6f, 4f, Door(3f, 0, 0, 1));
        // the door at the middle of the near wall, looking in (+Z): the person's right is -X in this frame
        Assert.Equal((1, 0), r.Bagua(new Vector2(3f, 0.3f)));
        Assert.Equal((1, 2), r.Bagua(new Vector2(3f, 3.8f)));
        var farLeft = r.Bagua(new Vector2(5.5f, 3.8f));
        var farRight = r.Bagua(new Vector2(0.5f, 3.8f));
        Assert.Equal((0, 2), farLeft);
        Assert.Equal((2, 2), farRight);
    }

    [Fact]
    public void The_walk_is_a_hard_rule_a_piece_in_front_of_a_door_shuts_it_and_the_rule_says_so()
    {
        var r = Room(HKind.Living, 4f, 4f, Door(2f, 0, 0, 1, 1.0f), Door(0, 2f, 1, 0, 1.0f));
        var open = new List<HPiece>();
        Assert.True(HarmonyWalk.Reaches(r, open));
        var wall = new HPiece(HRole.Other, 2f, 0.9f, 3.4f, 0.6f, 1.0f, 0, 0);   // a long shelf across the first door's inside
        var shut = new List<HPiece> { wall, new(HRole.Other, 0.9f, 2f, 0.6f, 3.4f, 1.0f, 0, 0) };
        Assert.False(HarmonyWalk.Reaches(r, shut));
        Assert.False(Met(HarmonyRules.Score(r, shut), "walk.reach"));
        // the placer never offers a spot that shuts the way: every candidate it ranks keeps the room walkable once the placed pieces stand
        var placed = new List<HPiece>();
        foreach (var role in new[] { HRole.Sofa, HRole.Armchair, HRole.Plant })
            Put(r, placed, role, 1.8f, 0.9f, 0.9f, HFamily.Wall | HFamily.Grid);
        Assert.True(HarmonyWalk.Reaches(r, placed));
    }

    [Fact]
    public void Wall_pieces_never_overlap_each_other_a_window_a_door_or_tall_furniture()
    {
        var r = Room(HKind.Living, 5f, 4f, Door(1f, 0, 0, 1), Win(3.5f, 4f, 0, -1, 1.2f));
        var painting = new HPiece(HRole.Painting, 2.5f, 0.07f, 1.0f, 0.06f, 0.6f, 1.2f, 2);   // on the back wall z = 0.. in the front wall
        var clock = painting with { Role = HRole.Clock, X = 2.7f, W = 0.4f, H = 0.4f };
        Assert.False(HarmonyRules.WallClear(r, new[] { painting, clock }, painting));
        var apart = clock with { X = 4.0f };
        Assert.True(HarmonyRules.WallClear(r, new[] { painting, apart }, painting));
        // over the window and over a door
        Assert.False(HarmonyRules.WallClear(r, new[] { painting with { X = 3.5f, Z = 3.93f, Turns = 0 } }, painting with { X = 3.5f, Z = 3.93f, Turns = 0 }));
        // behind a wardrobe
        var wardrobe = new HPiece(HRole.Other, 4.2f, 0.35f, 1.0f, 0.6f, 1.9f, 0, 0);
        var behind = painting with { X = 4.2f, Z = 0.07f, Lift = 1.2f };
        Assert.False(HarmonyRules.WallClear(r, new[] { wardrobe, behind }, behind));
    }
}
