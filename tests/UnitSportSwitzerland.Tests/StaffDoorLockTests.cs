using UnitSport.Core;
using UnitSport.Interiors;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The lock rules of a shop's or a bank's staff door (#3301), the server's passes and its puzzles (#3567).</summary>
public class StaffDoorLockTests
{
    private const string Building = "2584_1114_15";

    private static bool Try(DoorLock kind, DoorOpener with, bool proven = true, bool staffSide = false, float distance = 1f) =>
        StaffDoorLock.Opens(kind, with, staffSide, distance, 1.4f, proven);

    [Fact]
    public void What_is_proven_opens_its_own_kind_of_lock_only()
    {
        Assert.True(Try(DoorLock.Key, DoorOpener.Key));
        Assert.True(Try(DoorLock.Key, DoorOpener.Dial));
        Assert.True(Try(DoorLock.Card, DoorOpener.Card));
        Assert.True(Try(DoorLock.Card, DoorOpener.Pads));
        Assert.False(Try(DoorLock.Card, DoorOpener.Key));
        Assert.False(Try(DoorLock.Card, DoorOpener.Dial));
        Assert.False(Try(DoorLock.Key, DoorOpener.Card));
        Assert.False(Try(DoorLock.Key, DoorOpener.Pads));
        Assert.False(Try(DoorLock.Key, DoorOpener.Hand));
        Assert.False(Try(DoorLock.Key, (DoorOpener)99));
        foreach (var with in Enum.GetValues<DoorOpener>())
        {
            Assert.False(Try(DoorLock.Key, with, proven: false));
            Assert.False(Try(DoorLock.Card, with, proven: false));
        }
    }

    [Fact]
    public void The_staff_side_opens_without_anything_and_reach_counts_on_both_sides()
    {
        Assert.True(Try(DoorLock.Key, DoorOpener.Hand, proven: false, staffSide: true));
        Assert.True(Try(DoorLock.Card, DoorOpener.Hand, proven: false, staffSide: true));
        Assert.False(Try(DoorLock.Card, DoorOpener.Hand, staffSide: true, distance: 2f));
        Assert.False(Try(DoorLock.Key, DoorOpener.Key, distance: 2f));
        Assert.False(Try(DoorLock.Key, DoorOpener.Key, distance: float.NaN));
    }

    // ---- passes -----------------------------------------------------------------------------------

    private static StaffPass Server(byte fill = 7) => new(Enumerable.Repeat(fill, StaffPass.SecretBytes).ToArray());

    [Fact]
    public void A_pass_proves_its_own_lock_building_and_unit_to_its_own_server()
    {
        var server = Server();
        string pass = server.Mint(DoorLock.Key, Building, 3);
        Assert.StartsWith(StaffPass.Head(DoorLock.Key, Building, 3), pass);
        Assert.True(pass.Length <= StaffPass.MaxLength);
        Assert.True(server.Proves(pass, DoorLock.Key, Building, 3));
        Assert.True(Server().Proves(pass, DoorLock.Key, Building, 3));
        Assert.False(server.Proves(pass, DoorLock.Card, Building, 3));
        Assert.False(server.Proves(pass, DoorLock.Key, "2584_1114_16", 3));
        Assert.False(server.Proves(pass, DoorLock.Key, Building, 4));
        Assert.False(Server(8).Proves(pass, DoorLock.Key, Building, 3));
    }

    [Fact]
    public void A_pass_changed_anywhere_is_refused()
    {
        var server = Server();
        string pass = server.Mint(DoorLock.Card, Building, 0);
        string mac = pass[StaffPass.Head(DoorLock.Card, Building, 0).Length..];
        // another lock's, building's or unit's words before this one's signature
        Assert.False(server.Proves(StaffPass.Head(DoorLock.Key, Building, 0) + mac, DoorLock.Key, Building, 0));
        Assert.False(server.Proves(StaffPass.Head(DoorLock.Card, "2584_1114_16", 0) + mac, DoorLock.Card, "2584_1114_16", 0));
        Assert.False(server.Proves(StaffPass.Head(DoorLock.Card, Building, 1) + mac, DoorLock.Card, Building, 1));
        for (int i = 0; i < pass.Length; i++)
            Assert.False(server.Proves(pass[..i] + (char)(pass[i] ^ 1) + pass[(i + 1)..], DoorLock.Card, Building, 0));
        Assert.False(server.Proves(pass[..^1], DoorLock.Card, Building, 0));
        Assert.False(server.Proves(pass + "0", DoorLock.Card, Building, 0));
    }

    [Fact]
    public void Old_codes_nothing_and_anything_too_long_are_refused()
    {
        var server = Server();
        string old = ((uint)(Fnv.Unit($"{Building}|staffcode|0") * uint.MaxValue)).ToString("x8");
        foreach (string? pass in new[] { old, null, "", StaffPass.Head(DoorLock.Key, Building, 0), new string('x', 10_000_000) })
            Assert.False(server.Proves(pass, DoorLock.Key, Building, 0));
    }

    [Fact]
    public void The_secret_outlives_a_restart_and_a_broken_file_is_replaced()
    {
        string dir = Directory.CreateTempSubdirectory("unitsport-staffpass").FullName;
        try
        {
            string path = Path.Combine(dir, "user", "staff_doors.key");
            var errors = new List<string>();
            string pass = StaffPass.LoadOrCreate(path, errors.Add).Mint(DoorLock.Key, Building, 0);
            Assert.True(StaffPass.LoadOrCreate(path, errors.Add).Proves(pass, DoorLock.Key, Building, 0));
            // another server has another secret
            Assert.False(StaffPass.LoadOrCreate(Path.Combine(dir, "other.key"), errors.Add).Proves(pass, DoorLock.Key, Building, 0));

            File.WriteAllText(path, "00ff");   // not 32 bytes: never used as a short secret
            var again = StaffPass.LoadOrCreate(path, errors.Add);
            Assert.False(again.Proves(pass, DoorLock.Key, Building, 0));
            Assert.True(StaffPass.LoadOrCreate(path, errors.Add).Proves(again.Mint(DoorLock.Key, Building, 0), DoorLock.Key, Building, 0));
            Assert.Empty(errors);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    // ---- puzzles ---------------------------------------------------------------------------------

    private const double AtLeast = 5;
    private const long Peer = 42;

    private static (StaffPuzzles Puzzles, int[] Numbers) Started(DoorLock kind = DoorLock.Card)
    {
        var puzzles = new StaffPuzzles();
        return (puzzles, puzzles.Start(Peer, Building, 2, kind, AtLeast, now: 100)!);
    }

    [Theory]
    [InlineData(DoorLock.Card, DoorOpener.Pads, StaffDoorLock.Pads, 4)]
    [InlineData(DoorLock.Key, DoorOpener.Dial, InnerDoorLock.Tumblers, 100)]
    public void The_right_answer_is_right_once(DoorLock kind, DoorOpener with, int length, int below)
    {
        var (puzzles, numbers) = Started(kind);
        Assert.Equal(length, numbers.Length);
        Assert.All(numbers, n => Assert.InRange(n, 0, below - 1));
        Assert.True(puzzles.Answer(Peer, Building, 2, with, numbers, 106));
        Assert.False(puzzles.Answer(Peer, Building, 2, with, numbers, 107));
    }

    [Fact]
    public void A_wrong_answer_uses_the_puzzle_up_and_the_next_one_waits_a_moment()
    {
        var (puzzles, numbers) = Started();
        var wrong = (int[])numbers.Clone();
        wrong[0] = (wrong[0] + 1) % 4;
        Assert.False(puzzles.Answer(Peer, Building, 2, DoorOpener.Pads, wrong, 106));
        Assert.False(puzzles.Answer(Peer, Building, 2, DoorOpener.Pads, numbers, 106.1));
        Assert.Null(puzzles.Start(Peer, Building, 2, DoorLock.Card, AtLeast, 106.5));
        var next = puzzles.Start(Peer, Building, 2, DoorLock.Card, AtLeast, 106.1 + StaffPuzzles.WrongSeconds)!;
        Assert.True(puzzles.Answer(Peer, Building, 2, DoorOpener.Pads, next, 120));
    }

    [Theory]
    [InlineData(104.9)]                                 // sooner than a person could
    [InlineData(100 + StaffPuzzles.LastsSeconds + 1)]   // expired
    public void An_answer_out_of_its_time_is_refused(double now)
    {
        var (puzzles, numbers) = Started();
        Assert.False(puzzles.Answer(Peer, Building, 2, DoorOpener.Pads, numbers, now));
    }

    [Fact]
    public void A_puzzle_is_for_its_own_player_door_and_opener()
    {
        var (puzzles, numbers) = Started();
        Assert.False(puzzles.Answer(Peer + 1, Building, 2, DoorOpener.Pads, numbers, 106));
        Assert.True(puzzles.Answer(Peer, Building, 2, DoorOpener.Pads, numbers, 106));   // another's try took nothing away
        (puzzles, numbers) = Started();
        Assert.False(puzzles.Answer(Peer, Building, 3, DoorOpener.Pads, numbers, 106));
        (puzzles, numbers) = Started();
        Assert.False(puzzles.Answer(Peer, "2584_1114_16", 2, DoorOpener.Pads, numbers, 106));
        (puzzles, numbers) = Started();
        Assert.False(puzzles.Answer(Peer, Building, 2, DoorOpener.Dial, numbers, 106));
        (puzzles, numbers) = Started();
        Assert.False(puzzles.Answer(Peer, Building, 2, DoorOpener.Pads, [.. numbers, 0], 106));
        Assert.False(new StaffPuzzles().Answer(Peer, Building, 2, DoorOpener.Pads, [], 106));
    }

    [Fact]
    public void A_new_puzzle_replaces_the_old_and_a_player_who_leaves_has_none()
    {
        var puzzles = new StaffPuzzles();
        var dial = puzzles.Start(Peer, Building, 2, DoorLock.Key, AtLeast, 100)!;
        var pads = puzzles.Start(Peer, Building, 4, DoorLock.Card, AtLeast, 101)!;
        Assert.False(puzzles.Answer(Peer, Building, 2, DoorOpener.Dial, dial, 110));
        Assert.False(puzzles.Answer(Peer, Building, 4, DoorOpener.Pads, pads, 110));
        puzzles.Forget(Peer);
        var left = puzzles.Start(Peer, Building, 2, DoorLock.Key, AtLeast, 110)!;   // and no wait left over
        puzzles.Forget(Peer);
        Assert.False(puzzles.Answer(Peer, Building, 2, DoorOpener.Dial, left, 120));
        Assert.Null(new StaffPuzzles().Start(Peer, Building, 2, DoorLock.None, AtLeast, 100));
    }
}
