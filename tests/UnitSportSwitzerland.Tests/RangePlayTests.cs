using UnitSport.Items;
using UnitSport.ShootingRange;
using UnitSport.Terrain.Format;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests;

/// <summary>Playing at a shooting range (#2407, stage 3): the series, who holds a lane and what frees it, what the server takes from a client, the aim.</summary>
public class RangePlayTests(ITestOutputHelper output)
{
    // a made-up 300 m range of three lanes and a 25 m one of three, level, far apart
    private static RangeLayout Made(int distance, string id = "{made}", string blocked = "", double e = 2600000, double length = 10.2)
    {
        ShootingPoint P(double de, double dn) => ShootingPoint.FromLv95(e + de, 1200000 + dn, 500);
        var row = new ShootingRangeRecord(id, P(0, 0), P(length, 0), distance, ShootingSide.Right, P(0, distance), P(length, distance), id, ShootingConfidence.Mapped, "", "", Blocked: blocked);
        return RangeLayout.Of(row, [row]);
    }

    private static RangeBody At(RangeLayout l, int lane, double dx = 0, double dz = 0, double dy = 0)
    {
        var f = l.Lanes[lane - 1].Firing!.Value;
        return new RangeBody(true, l.ToEcef(new RangePoint(f.X + dx, f.Y + dy, f.Z + dz)), true, true);
    }

    private const ItemId Rifle = ItemId.HuntingRifle;
    private const float Interval = 1.4f;

    private static RangeBook Held(RangeLayout l, long who = 1, int lane = 1, double now = 0)
    {
        var b = new RangeBook();
        // with one's own hunting rifle: what these tests time and shoot is that gun (the lent one is the army's rifle from 100 m)
        Assert.Equal(RangeTake.Ok, b.Take(who, l, lane, own: true, Rifle, At(l, lane), now));
        return b;
    }

    // ---- the series -------------------------------------------------------------------------------------------------

    [Fact]
    public void Sighting_shots_are_free_and_a_series_is_ten_shots_of_at_most_a_hundred()
    {
        var s = new RangeSeries();
        for (int i = 0; i < 25; i++) Assert.True(s.Add(new RangeMark(0, 0, 10, true)));
        Assert.Equal(RangePhase.Sighting, s.Phase);
        Assert.Equal(RangeSeries.Shots, s.Marks.Count);   // only the last ten are kept
        Assert.True(s.Next());
        Assert.Empty(s.Marks);
        Assert.Equal(0, s.Total);
        for (int i = 0; i < 10; i++)
        {
            Assert.False(i > 0 && s.Next());   // a running series is shot to its end
            Assert.True(s.Add(new RangeMark(0, 0, 10, true)));
        }
        Assert.Equal((RangePhase.Done, 100), (s.Phase, s.Total));
        Assert.False(s.Add(new RangeMark(0, 0, 10, true)));
        Assert.Equal(100, s.Total);
        Assert.True(s.Next());
        Assert.Equal((RangePhase.Sighting, 0), (s.Phase, s.Marks.Count));
    }

    [Fact]
    public void The_server_scores_the_real_rings_with_the_calibre()
    {
        var l = Made(300);
        var b = Held(l);
        b.Next(1, 0);
        double t = 0;
        void Shot(float right, float up, int target, int rings)
        {
            Assert.Equal(RangeShot.Ok, b.Shoot(1, Rifle, Interval, right, up, target, t += 2));
            Assert.Equal(rings, b.Of(1)!.Series.Marks[^1].Rings);
        }
        Shot(0, 0, 1, 10);
        Shot(0.0539f, 0, 1, 10);   // the 8 mm hole touches the 10 ring's line
        Shot(0.0541f, 0, 1, 9);
        Shot(0, -0.5039f, 1, 1);
        Shot(0, -0.5041f, 1, 0);   // on the card, outside ring 1
        Shot(0, 0, 0, 0);          // nowhere
        Shot(0, 0, 2, 0);          // the neighbour's middle
        Assert.Equal(10 + 10 + 9 + 1, b.Of(1)!.Series.Total);
    }

    [Fact]
    public void A_shot_at_the_neighbours_target_gives_the_neighbour_nothing()
    {
        var l = Made(300);
        var b = Held(l);
        Assert.Equal(RangeTake.Ok, b.Take(2, l, 2, false, ItemId.None, At(l, 2), 0));
        Assert.Equal(RangeShot.Ok, b.Shoot(1, Rifle, Interval, 0, 0, 2, 1));
        Assert.Equal((byte)0, b.Of(1)!.Series.Marks[0].Rings);
        Assert.False(b.Of(1)!.Series.Marks[0].OnCard);
        Assert.Empty(b.Of(2)!.Series.Marks);
    }

    // ---- who holds a lane --------------------------------------------------------------------------------------------

    [Fact]
    public void One_player_a_lane_and_one_lane_a_player()
    {
        var l = Made(300);
        var b = Held(l);
        Assert.Equal(RangeTake.Taken, b.Take(2, l, 1, false, ItemId.None, At(l, 1), 0));
        Assert.Equal(RangeTake.OtherLane, b.Take(1, l, 2, false, ItemId.None, At(l, 2), 0));
        Assert.Equal(RangeTake.Ok, b.Take(2, l, 2, false, ItemId.None, At(l, 2), 0));
        Assert.Equal(2, b.Holds.Count);
        b.Release(1);
        Assert.Equal(RangeTake.Ok, b.Take(3, l, 1, false, ItemId.None, At(l, 1), 0));
    }

    [Fact]
    public void Two_ranges_firing_from_one_spot_hold_one_shooter()
    {
        // the same firing points under another row's id
        var b = Held(Made(300));
        var twin = Made(300, "{twin}");
        Assert.Equal(RangeTake.Taken, b.Take(2, twin, 1, false, ItemId.None, At(twin, 1), 0));
        Assert.Equal(RangeTake.Ok, b.Take(2, twin, 2, false, ItemId.None, At(twin, 2), 0));
    }

    [Fact]
    public void A_lane_that_is_not_there_is_closed_or_is_far_is_refused()
    {
        var l = Made(300, blocked: "2");
        var b = new RangeBook();
        Assert.Equal(RangeTake.NoLane, b.Take(1, null, 1, false, ItemId.None, At(l, 1), 0));
        foreach (int lane in new[] { int.MinValue, -1, 0, 4, int.MaxValue, 2 })
            Assert.Equal(RangeTake.NoLane, b.Take(1, l, lane, false, ItemId.None, At(l, 1), 0));
        Assert.Equal(RangeTake.TooFar, b.Take(1, l, 1, false, ItemId.None, At(l, 1, dx: -4.1), 0));
        Assert.Equal(RangeTake.TooFar, b.Take(1, l, 1, false, ItemId.None, At(l, 1, dy: 30), 0));
        Assert.Equal(RangeTake.Busy, b.Take(1, l, 1, false, ItemId.None, At(l, 1) with { OnFoot = false }, 0));
        Assert.Equal(RangeTake.Busy, b.Take(1, l, 1, false, ItemId.None, At(l, 1) with { Up = false }, 0));
        Assert.Equal(RangeTake.Busy, b.Take(1, l, 1, false, ItemId.None, default, 0));
        Assert.Empty(b.Holds);
    }

    [Fact]
    public void Every_way_a_lane_is_let_go()
    {
        var l = Made(300);
        var b = Held(l, now: 100);
        var h = b.Of(1)!;
        Assert.Equal(RangeRelease.None, RangeBook.Check(h, At(l, 1), 101));
        Assert.Equal(RangeRelease.Gone, RangeBook.Check(h, default, 101));                               // disconnected
        Assert.Equal(RangeRelease.Down, RangeBook.Check(h, At(l, 1) with { Up = false }, 101));            // killed, downed
        Assert.Equal(RangeRelease.Vehicle, RangeBook.Check(h, At(l, 1) with { OnFoot = false }, 101));
        Assert.Equal(RangeRelease.Away, RangeBook.Check(h, At(l, 1, dz: 3.1), 101));                       // walked off
        Assert.Equal(RangeRelease.Away, RangeBook.Check(h, At(l, 1, dz: 50000), 101));                     // teleported
        Assert.Equal(RangeRelease.Away, RangeBook.Check(h, new RangeBody(true, new EcefPos(double.NaN, 0, 0), true, true), 101));
        Assert.Equal(RangeRelease.Idle, RangeBook.Check(h, At(l, 1), 100 + RangeBook.IdleSeconds));
        // a shot keeps it
        Assert.Equal(RangeShot.Ok, b.Shoot(1, Rifle, Interval, 0, 0, 1, 250));
        Assert.Equal(RangeRelease.None, RangeBook.Check(h, At(l, 1), 100 + RangeBook.IdleSeconds));
        Assert.NotNull(b.Release(1));
        Assert.Null(b.Release(1));
        Assert.Null(b.At(h.Key));
        Assert.Empty(b.Holds);
    }

    // ---- what the server takes from a client ------------------------------------------------------------------------

    [Fact]
    public void A_shot_that_cannot_be_is_refused_and_changes_nothing()
    {
        var l = Made(300);
        var b = Held(l);
        Assert.Equal(RangeShot.NoLane, b.Shoot(2, Rifle, Interval, 0, 0, 1, 1));
        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 0.7f, -0.7f, 1e30f })
        {
            Assert.Equal(RangeShot.BadNumbers, b.Shoot(1, Rifle, Interval, bad, 0, 1, 1));
            Assert.Equal(RangeShot.BadNumbers, b.Shoot(1, Rifle, Interval, 0, bad, 1, 1));
        }
        foreach (int target in new[] { -1, 4, int.MaxValue, int.MinValue })
            Assert.Equal(RangeShot.BadTarget, b.Shoot(1, Rifle, Interval, 0, 0, target, 1));
        foreach (var gun in new[] { ItemId.None, ItemId.Pistol, ItemId.Shotgun, ItemId.Rifle })   // not the gun the lane was taken with
            Assert.Equal(RangeShot.WrongGun, b.Shoot(1, gun, Interval, 0, 0, 1, 1));
        Assert.Empty(b.Of(1)!.Series.Marks);
    }

    [Fact]
    public void Shots_faster_than_the_gun_are_refused()
    {
        var b = Held(Made(300));
        int taken = 0;
        for (int i = 0; i < 100; i++) if (b.Shoot(1, Rifle, Interval, 0, 0, 1, 10 + i * 0.01) == RangeShot.Ok) taken++;
        Assert.InRange(taken, 1, 4);   // a burst of three for a bunched network, then the gun's own rate
        Assert.Equal(RangeShot.Ok, b.Shoot(1, Rifle, Interval, 0, 0, 1, 20));
    }

    [Fact]
    public void A_finished_series_takes_no_shot()
    {
        var b = Held(Made(300));
        Assert.True(b.Next(1, 0));
        for (int i = 0; i < 10; i++)
        {
            Assert.False(b.Next(1, 0) && i > 0);
            if (i == 0) Assert.Equal(RangePhase.Series, b.Of(1)!.Series.Phase);
            Assert.Equal(RangeShot.Ok, b.Shoot(1, Rifle, Interval, 0, 0, 1, 2 + i * 2));
        }
        Assert.Equal(RangeShot.SeriesOver, b.Shoot(1, Rifle, Interval, 0, 0, 1, 60));
        Assert.Equal(100, b.Of(1)!.Series.Total);
        Assert.False(b.Next(2, 0));
    }

    // ---- the gun ----------------------------------------------------------------------------------------------------

    [Fact]
    public void The_lent_gun_fits_its_distance_and_an_own_one_must()
    {
        foreach (int d in new[] { 25, 30, 40, 50, 100, 300 }) Assert.True(RangeBook.Fits(RangeBook.Lent(d), d));
        Assert.Equal(ItemId.Pistol, RangeBook.Lent(25));
        Assert.Equal(ItemId.HuntingRifle, RangeBook.Lent(50));
        foreach (int far in new[] { 100, 200, 300 }) Assert.Equal(ItemId.Rifle, RangeBook.Lent(far));   // the olive Fass 90 (#2489)
        var l = Made(300);
        var b = new RangeBook();
        Assert.Equal(RangeTake.WrongGun, b.Take(1, l, 1, own: true, ItemId.Pistol, At(l, 1), 0));
        Assert.Equal(RangeTake.WrongGun, b.Take(1, l, 1, own: true, ItemId.None, At(l, 1), 0));
        Assert.Equal(RangeTake.Ok, b.Take(1, l, 1, own: true, ItemId.Rifle, At(l, 1), 0));
        Assert.Equal((false, ItemId.Rifle), (b.Of(1)!.Borrowed, b.Of(1)!.Gun));
        // out of rounds: the range lends one, the shooting goes on
        b.Shoot(1, ItemId.Rifle, 0.16f, 0, 0, 1, 1);
        Assert.Equal(RangeTake.Ok, b.Take(1, l, 1, own: false, ItemId.Rifle, At(l, 1), 2));
        Assert.Equal((true, ItemId.Rifle, 1), (b.Of(1)!.Borrowed, b.Of(1)!.Gun, b.Of(1)!.Series.Marks.Count));   // lent at 300 m: the olive Fass 90
    }

    [Fact]
    public void A_lent_gun_lives_in_the_hold_alone_and_goes_with_it()
    {
        var l = Made(300);
        // a disconnect, a death, a walk off: the server lets the hold go whatever the reason, and nothing of it is left for the same player coming back
        var b = new RangeBook();
        Assert.Equal(RangeTake.Ok, b.Take(1, l, 1, own: false, ItemId.None, At(l, 1), 0));
        Assert.True(b.Of(1)!.Borrowed);
        b.Shoot(1, RangeBook.Lent(300), 0.16f, 0, 0, 1, 1);
        Assert.NotNull(b.Release(1));
        Assert.Null(b.Of(1));
        Assert.Equal(RangeShot.NoLane, b.Shoot(1, Rifle, Interval, 0, 0, 1, 5));
        Assert.Equal(RangeTake.WrongGun, b.Take(1, l, 1, own: true, ItemId.None, At(l, 1), 5));
        Assert.Equal(RangeTake.Ok, b.Take(1, l, 1, own: false, ItemId.None, At(l, 1), 5));
        Assert.Empty(b.Of(1)!.Series.Marks);
    }

    [Fact]
    public void The_lent_gun_never_touches_an_inventory()
    {
        // what is not in the inventory cannot be dropped, stored, traded, transferred, saved or displaced (a full pack included): of everything that can change an
        // inventory, the range's code calls one thing, a round taken for the player's OWN gun; it only reads the stack in hand (its serial number, #2498)
        foreach (var file in new[] { "RangeSession", "RangeService", "RangeBook", "RangeHud", "RangeAim" })
        {
            string code = Source($"ShootingRange/{file}.cs");
            var calls = System.Text.RegularExpressions.Regex.Matches(code, @"(?:pack|[Ii]nventory)[!?]?\.(\w+)").Select(m => m.Groups[1].Value).Distinct().Order();
            Assert.Equal(file == "RangeSession" ? ["Contains", "Held", "HeldId", "Size", "TakeOne"] : [], calls);
        }
        string session = Source("ShootingRange/RangeSession.cs");
        Assert.Contains("if (!state.Borrowed && !SpendOwn(weapon)) return false;", session);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(session, "TakeOne"));
        // its shots hurt nobody: no hit is sent for one, and the server refuses a forged one
        Assert.Contains("ShootsBorrowed(sender) == true) return;", Source("Items/ItemEvents.cs"));
    }

    // ---- the aim ----------------------------------------------------------------------------------------------------

    /// <summary>
    /// A shooter as a person is: sees where the sight stands a fifth of a second late, pulls it back slowly and unevenly, and lets the shot go a moment after
    /// deciding to. The careful one holds the breath, waits for the sight to settle near the middle; the careless one fires whenever the gun is ready.
    /// </summary>
    private static int Series(int seed, bool careful)
    {
        const double Dt = 1 / 60.0;
        var rng = new Random(seed);
        var aim = new RangeAim(seed);
        var face = TargetFace.Of(TargetType.Rifle300);
        double ring = RangeAim.Ring(face), x = rng.NextDouble() * 4 - 2, y = rng.NextDouble() * 4 - 2;
        var late = new Queue<(double X, double Y)>();
        int total = 0;
        for (int shot = 0; shot < 10; shot++)
        {
            double t = 0, letGo = double.MaxValue;
            for (; ; t += Dt)
            {
                var s = aim.Step(Dt, careful && t > 1.4);
                double sx = x + s.Right, sy = y + s.Up;
                late.Enqueue((sx, sy));
                var seen = late.Count > 12 ? late.Dequeue() : late.Peek();
                double pull = careful ? 1.6 : 1.0;
                x -= (seen.X * pull + (rng.NextDouble() - 0.5) * 6) * Dt;
                y -= (seen.Y * pull + (rng.NextDouble() - 0.5) * 6) * Dt;
                if (letGo == double.MaxValue && t > (careful ? 2.4 : 1.4) && (!careful || Math.Sqrt(seen.X * seen.X + seen.Y * seen.Y) < 0.9 || t > 7)) letGo = t + 0.15;
                if (t < letGo) continue;
                var stray = RangeAim.StrayOf(rng);
                total += face.Score((sx + stray.Right) * ring, (sy + stray.Up) * ring, TargetFace.Calibre300);
                aim.Fired();
                break;
            }
        }
        return total;
    }

    [Fact]
    public void A_careful_shooter_makes_85_to_95_and_a_careless_one_clearly_less()
    {
        var careful = Enumerable.Range(0, 500).Select(i => Series(i, true)).Order().ToArray();
        var careless = Enumerable.Range(0, 500).Select(i => Series(i, false)).Order().ToArray();
        foreach (var (name, s) in new[] { ("careful", careful), ("careless", careless) })
            output.WriteLine(FormattableString.Invariant($"{name}: mean {s.Average():F1}, 5 % {s[25]}, median {s[250]}, 95 % {s[475]}, range {s[0]}..{s[^1]}"));
        Assert.InRange(careful.Average(), 87, 94);
        Assert.InRange(careful[25], 83, 100);
        Assert.InRange(careless.Average(), 50, 80);
        Assert.True(careless[475] < careful[25], "the best careless series is worse than a poor careful one");
    }

    [Fact]
    public void Holding_the_breath_steadies_the_sight_until_it_runs_out()
    {
        static double Size(RangeAim a, bool hold, double seconds)
        {
            double max = 0;
            for (double t = 0; t < seconds; t += 1 / 60.0) { var (x, y) = a.Step(1 / 60.0, hold); max = Math.Max(max, Math.Sqrt(x * x + y * y)); }
            return max;
        }
        var a = new RangeAim(5);
        Size(a, false, 3);
        double loose = Size(a, false, 12);
        Size(a, true, 1.5);
        double steady = Size(a, true, 4);
        Assert.True(steady < loose * 0.6, $"{steady:F2} against {loose:F2}");
        Size(a, true, 3);   // spent
        Assert.False(a.Held);
        Assert.True(Size(a, true, 12) > steady * 1.5, "a spent breath steadies nothing however long the key is held");
        Size(a, false, RangeAim.RecoverSeconds);
        a.Step(0.02, true);
        Assert.True(a.Held);
    }

    // ---- nothing else changes ---------------------------------------------------------------------------------------

    private static string Source(string path, [System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", path));

    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string here = "") => Path.GetDirectoryName(here)!;

    [Fact]
    public void Combat_keeps_its_spread()
    {
        var weapons = Source("Items/Weapons.cs");
        Assert.Contains("new(ItemId.Shotgun, ItemId.Shells, Damage: 9f, Pellets: 9, SpreadDeg: 3.5f", weapons);
        Assert.Contains("new(ItemId.Pistol, ItemId.Ammo9mm, Damage: 24f, Pellets: 1, SpreadDeg: 0.7f", weapons);
        Assert.Contains("new(ItemId.Rifle, ItemId.Ammo75, Damage: 22f, Pellets: 1, SpreadDeg: 0.3f", weapons);
        Assert.Contains("new(ItemId.HuntingRifle, ItemId.Ammo75, Damage: 70f, Pellets: 1, SpreadDeg: 0.03f", weapons);
        // the shot anywhere but at a held lane still takes the weapon's own spread and bloom
        Assert.Contains("PlayerHits.Shoot(player, eye, aim, weapon, Bloom(weapon));", Source("Items/ItemController.cs"));
        // and the range's tight aim is used in one place, behind the held lane
        string src = Path.GetFullPath(Path.Combine(Here(), "..", "..", "src"));
        var tight = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => File.ReadAllText(f) is var s && (s.Contains("spreadDeg: 0f") || s.Contains("new RangeAim("))).Select(Path.GetFileName);
        Assert.Equal(["RangeSession.cs"], tight);
        Assert.Contains("if (State is not { Phase: not RangePhase.Done } state || _body is not { AtRange: true } p", Source("ShootingRange/RangeSession.cs"));
    }
}
