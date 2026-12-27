using System.Globalization;
using UnitSport.Items;
using UnitSport.ShootingRange;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests;

/// <summary>A gun's serial number and the sights' zero at a range (#2498): signs, the 3-ring cap, time and absence, nothing during a series, the setting off, a damaged file, persistence, and how light "light" is.</summary>
public class RangeZeroTests(ITestOutputHelper output)
{
    private const long T0 = 1_800_000_000;
    private const string Gun = "K7QM-3XPD-R94T", Range = "{range}";

    private static RangeZero Corrected(Random? rng = null, double er = 5, double eu = -2)
    {
        var z = new RangeZero();
        z.Roll(rng ?? new Random(1), T0, Range);
        z.Set(er, eu);
        z.Click(-5, 2);   // the first correction: now it drifts
        return z;
    }

    // ---- serial numbers ----------------------------------------------------------------------------------------------------

    [Fact]
    public void A_hundred_thousand_serials_are_unique_and_well_formed()
    {
        var seen = new HashSet<string>();
        for (int i = 0; i < 100_000; i++)
        {
            string s = GunSerial.Mint();
            Assert.True(GunSerial.IsValid(s), s);
            Assert.True(seen.Add(s), "a duplicate: " + s);
        }
        Assert.Equal(14, GunSerial.Length);
        Assert.True(Math.Log2(Math.Pow(GunSerial.Alphabet.Length, GunSerial.Chars)) >= 60);
        Assert.DoesNotContain(seen.First(), "0O1I");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("K7QM3XPDR94T")]
    [InlineData("K7QM-3XPD-R94")]
    [InlineData("K7QM-3XPD-R94TT")]
    [InlineData("K7QM-3XPD-R94O")]   // an O
    [InlineData("K7Qm-3XPD-R94T")]   // lower case
    [InlineData("K7QM_3XPD_R94T")]
    [InlineData("K7QM-3XPD-R94é")]
    [InlineData("0000-0000-0000")]
    public void Anything_that_is_not_a_serial_is_refused(string? data) => Assert.False(GunSerial.IsValid(data));

    [Fact]
    public void A_lent_guns_number_is_fixed_per_lane_and_differs_between_lanes()
    {
        Assert.Equal(GunSerial.Fixed("a:1"), GunSerial.Fixed("a:1"));
        Assert.NotEqual(GunSerial.Fixed("a:1"), GunSerial.Fixed("a:2"));
        Assert.NotEqual(GunSerial.Fixed("a:1"), GunSerial.Fixed("b:1"));
        Assert.True(GunSerial.IsValid(GunSerial.Fixed("a:1")));
    }

    // ---- the zero: signs, a new gun ----------------------------------------------------------------------------------------

    [Fact]
    public void A_new_gun_is_six_to_nine_rings_off_in_any_direction_with_no_clicks()
    {
        var rng = new Random(7);
        double lo = 99, hi = 0;
        var quadrants = new HashSet<(bool, bool)>();
        for (int i = 0; i < 2000; i++)
        {
            var z = new RangeZero();
            z.Roll(rng, T0, Range);
            double r = Math.Sqrt(z.ErrRight * z.ErrRight + z.ErrUp * z.ErrUp);
            (lo, hi) = (Math.Min(lo, r), Math.Max(hi, r));
            quadrants.Add((z.ErrRight > 0, z.ErrUp > 0));
            Assert.Equal((0, 0), (z.ClicksRight, z.ClicksUp));
            Assert.True(z.Rolled && !z.Corrected);
        }
        Assert.InRange(lo, 6, 6.1);
        Assert.InRange(hi, 8.9, 9);
        Assert.Equal(4, quadrants.Count);
    }

    [Fact]
    public void Clicking_right_moves_the_hits_right_and_clicking_up_moves_them_up_and_the_matching_clicks_centre_a_known_error()
    {
        var z = new RangeZero();
        z.Set(3, -2);
        Assert.Equal((3.0, -2.0), z.Offset(true));
        z.Click(1, 0);
        Assert.Equal((4.0, -2.0), z.Offset(true));   // right: the hits go right
        z.Click(0, 1);
        Assert.Equal((4.0, -1.0), z.Offset(true));   // up: the hits go up
        z.Click(-4, 1);
        Assert.Equal((0.0, 0.0), z.Offset(true));    // a gun that hits 3 right and 2 low is cured by 3 left and 2 up
    }

    [Fact]
    public void A_shot_lands_where_it_is_aimed_once_the_clicks_cancel_the_error()
    {
        // the shot's place is where the sight stood plus the stray plus the offset, in rings, which is how RangeSession adds it
        var z = new RangeZero();
        z.Set(-4, 5);
        static (double, double) Lands((double Right, double Up) sight, (double Right, double Up) stray, (double Right, double Up) off) => (sight.Right + stray.Right + off.Right, sight.Up + stray.Up + off.Up);
        Assert.Equal((-4.0, 5.0), Lands((0, 0), (0, 0), z.Offset(true)));
        z.Click(4, -5);
        Assert.Equal((0.0, 0.0), Lands((0, 0), (0, 0), z.Offset(true)));
        Assert.Equal((0.5, -0.5), Lands((0.5, -0.5), (0, 0), z.Offset(true)));   // the aim still moves the shot as before
    }

    [Fact]
    public void The_clicks_stop_at_fifteen_each_way()
    {
        var z = new RangeZero();
        z.Set(0, 0);
        for (int i = 0; i < 40; i++) z.Click(1, -1);
        Assert.Equal((RangeZero.MaxClicks, -RangeZero.MaxClicks), (z.ClicksRight, z.ClicksUp));
        Assert.False(z.Click(1, -1));
        Assert.True(z.Click(-1, 0));
        Assert.Equal(14, z.ClicksRight);
        Assert.Equal(15, RangeZero.MaxClicks);
    }

    [Fact]
    public void A_new_gun_stays_out_and_does_not_drift_until_the_first_click()
    {
        var rng = new Random(3);
        var z = new RangeZero();
        z.Roll(rng, T0, Range);
        var before = z.Error(true);
        Assert.False(z.Step(5000, false, rng));
        Assert.False(z.Arrive(T0 + 99999, "{other}", rng));
        Assert.Equal(before, z.Error(true));
        Assert.True(z.Click(1, 0));
        Assert.True(z.Corrected);
    }

    // ---- drift ------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Twenty_minutes_of_shooting_shift_the_sights_by_about_a_ring_in_the_sighting_shots()
    {
        var rng = new Random(11);
        var z = Corrected(rng);
        var was = z.Error(true);
        int shifts = 0;
        for (double t = 0; t < 19 * 60; t += 0.5) shifts += z.Step(0.5, false, rng) ? 1 : 0;
        Assert.Equal(0, shifts);
        Assert.Equal(was, z.Error(true));
        for (double t = 0; t < 2 * 60; t += 0.5) shifts += z.Step(0.5, false, rng) ? 1 : 0;
        Assert.Equal(1, shifts);
        var now = z.Error(true);
        double moved = Math.Sqrt(Math.Pow(now.Right - was.Right, 2) + Math.Pow(now.Up - was.Up, 2));
        Assert.InRange(moved, 0.79, 1.21);
    }

    [Fact]
    public void A_shift_that_falls_due_in_a_scored_series_waits_for_the_next_sighting_shots()
    {
        var rng = new Random(5);
        var z = Corrected(rng);
        var was = z.Error(true);
        for (double t = 0; t < 30 * 60; t += 1) Assert.False(z.Step(1, series: true, rng));   // 30 minutes in a series: nothing
        Assert.True(z.Due);
        Assert.Equal(was, z.Error(true));
        Assert.True(z.Step(0.016, series: false, rng));                                          // the next sighting shots
        Assert.False(z.Due);
        Assert.NotEqual(was, z.Error(true));
        Assert.False(z.Step(0.016, false, rng));                                                 // and only once
    }

    [Fact]
    public void Coming_back_from_another_range_or_after_ten_minutes_shifts_one_to_two_rings_once()
    {
        for (int seed = 0; seed < 200; seed++)
        {
            var rng = new Random(seed);
            var z = Corrected(rng);
            var was = z.Error(true);
            z.Leave(T0 + 60);
            Assert.False(z.Arrive(T0 + 120, Range, rng));                 // a minute away, the same range
            Assert.Equal(was, z.Error(true));
            z.Leave(T0 + 200);
            Assert.True(z.Arrive(T0 + 200 + 600, Range, rng));            // ten minutes
            var one = z.Error(true);
            double d = Math.Sqrt(Math.Pow(one.Right - was.Right, 2) + Math.Pow(one.Up - was.Up, 2));
            Assert.InRange(d, 1 - 1e-9, 2 + 1e-9);
            Assert.False(z.Arrive(T0 + 200 + 601, Range, rng));           // arriving again at once: no second shift for one absence
            z.Leave(T0 + 900);
            Assert.True(z.Arrive(T0 + 910, "{another}", rng));            // another range, however soon
        }
    }

    [Fact]
    public void However_long_the_absence_it_is_never_more_than_three_rings_from_where_the_clicks_last_changed()
    {
        var rng = new Random(2);
        var z = Corrected(rng);
        var centre = z.Error(true);
        long t = T0;
        for (int i = 0; i < 200; i++)
        {
            z.Leave(t);
            t += 86400 * 30;
            z.Arrive(t, i % 2 == 0 ? "{x}" : Range, rng);
            for (int s = 0; s < 3; s++) z.Step(1199, false, rng);
            var e = z.Error(true);
            Assert.True(Math.Sqrt(Math.Pow(e.Right - centre.Right, 2) + Math.Pow(e.Up - centre.Up, 2)) <= RangeZero.CapRings + 1e-9, "past the cap at " + i);
        }
        // changing the clicks is where it was last centred: the reckoning starts there
        z.Click(1, 0);
        var c2 = z.Error(true);
        z.Leave(t);
        z.Arrive(t + 100000, "{x}", rng);
        var e2 = z.Error(true);
        Assert.True(Math.Sqrt(Math.Pow(e2.Right - c2.Right, 2) + Math.Pow(e2.Up - c2.Up, 2)) <= 2 + 1e-9);
    }

    [Fact]
    public void A_clock_set_back_is_no_absence_and_no_negative_time()
    {
        var rng = new Random(9);
        var z = Corrected(rng);
        var was = z.Error(true);
        z.Leave(T0 + 5000);
        Assert.False(z.Arrive(T0 - 100000, Range, rng));
        Assert.Equal(was, z.Error(true));
        Assert.True(z.LastSeen >= T0 + 5000);
        Assert.False(z.Step(-5, false, rng));
        Assert.False(z.Step(double.NaN, false, rng));
        Assert.Equal(0, z.Shooting);
    }

    [Fact]
    public void With_the_setting_off_the_gun_is_always_centred_and_never_shifts()
    {
        var rng = new Random(4);
        var book = new RangeZeroBook();
        var z = book.Of(Gun, 300, drift: false, rng, T0, Range, out bool isNew);
        Assert.False(isNew);
        Assert.False(z.Rolled);
        Assert.Equal((0.0, 0.0), z.Offset(false));
        Assert.False(z.Arrive(T0 + 99999, "{other}", rng, drift: false));
        // switched on later: the gun is new to the player then, and rolled once
        var again = book.Of(Gun, 300, drift: true, rng, T0 + 5, Range, out bool rolled);
        Assert.True(rolled);
        Assert.Same(z, again);
        Assert.InRange(Math.Sqrt(again.ErrRight * again.ErrRight + again.ErrUp * again.ErrUp), 6, 9);
        Assert.Equal((0, 0), (again.ClicksRight, again.ClicksUp));
    }

    [Fact]
    public void A_corrected_gun_with_the_setting_off_is_centred_and_on_again_it_is_as_before()
    {
        var rng = new Random(9);
        var z = new RangeZero();
        z.Roll(rng, T0, Range);
        var (er, eu) = (z.ErrRight, z.ErrUp);
        Assert.True(z.Click(-4, 3));
        var before = z.Offset(true);
        Assert.Equal((0.0, 0.0), z.Offset(false));      // off: nothing of the error or the clicks reaches a shot
        Assert.Equal((0.0, 0.0), z.Error(false));
        Assert.Equal((-4, 3), (z.ClicksRight, z.ClicksUp));   // and nothing of them is lost
        Assert.Equal((er, eu), (z.ErrRight, z.ErrUp));
        Assert.Equal(before, z.Offset(true));
    }

    // ---- the book and its file --------------------------------------------------------------------------------------------

    [Fact]
    public void A_gun_keeps_one_zero_per_distance_and_is_rolled_only_once()
    {
        var rng = new Random(6);
        var book = new RangeZeroBook();
        var a = book.Of(Gun, 300, true, rng, T0, Range, out bool n1);
        var again = book.Of(Gun, 300, true, rng, T0 + 10, Range, out bool n2);
        var other = book.Of(Gun, 50, true, rng, T0, Range, out bool n3);
        var third = book.Of("AAAA-BBBB-CCCC", 300, true, rng, T0, Range, out bool n4);
        Assert.True(n1 && n3 && n4 && !n2);
        Assert.Same(a, again);
        Assert.NotSame(a, other);
        Assert.NotSame(a, third);
        Assert.Equal(3, book.Count);
        Assert.Equal(2, book.Guns);
    }

    [Fact]
    public void The_zero_survives_a_save_and_a_load()
    {
        var rng = new Random(8);
        var book = new RangeZeroBook();
        var z = book.Of(Gun, 300, true, rng, T0, Range, out _);
        z.Click(3, -2);
        z.Step(100, false, rng);
        z.Leave(T0 + 77);
        var back = RangeZeroBook.FromJson(book.ToJson());
        Assert.True(back.TryGet(Gun, 300, out var b));
        Assert.Equal((z.ErrRight, z.ErrUp, z.ClicksRight, z.ClicksUp, z.Rolled, z.Corrected), (b.ErrRight, b.ErrUp, b.ClicksRight, b.ClicksUp, b.Rolled, b.Corrected));
        Assert.Equal((z.DriftRight, z.DriftUp, z.Shooting, z.Due, z.LastSeen, z.LastRange), (b.DriftRight, b.DriftUp, b.Shooting, b.Due, b.LastSeen, b.LastRange));
        // a gun already rolled is not rolled again after a restart
        var again = back.Of(Gun, 300, true, rng, T0 + 99, Range, out bool isNew);
        Assert.False(isNew);
        Assert.Equal(z.ErrRight, again.ErrRight);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json")]
    [InlineData("{\"a\":1}")]
    [InlineData("[1,2,3]")]
    [InlineData("[null]")]
    [InlineData("[{\"Gun\":\"nope\",\"Distance\":300}]")]
    [InlineData("[{\"Gun\":\"K7QM-3XPD-R94T\",\"Distance\":-5}]")]
    [InlineData("[{\"Gun\":\"K7QM-3XPD-R94T\",\"Distance\":300,\"ErrRight\":\"x\"}]")]
    [InlineData("[{\"Gun\":\"K7QM-3XPD-R94T\"")]
    public void A_missing_or_damaged_file_is_an_empty_book_and_never_throws(string? json) => Assert.Equal(0, RangeZeroBook.FromJson(json).Count);

    [Fact]
    public void What_a_file_says_is_clamped_to_the_limits()
    {
        string json = "[{\"Gun\":\"K7QM-3XPD-R94T\",\"Distance\":300,\"ErrRight\":1e300,\"ErrUp\":-77,\"ClicksRight\":999,\"ClicksUp\":-999,\"Rolled\":true,\"Corrected\":true," +
                      "\"DriftRight\":50,\"DriftUp\":50,\"Shooting\":-5,\"Due\":false,\"LastSeen\":-9,\"LastRange\":\"" + new string('x', 500) + "\"}]";
        var book = RangeZeroBook.FromJson(json);
        Assert.True(book.TryGet("K7QM-3XPD-R94T", 300, out var z));
        Assert.Equal(RangeZero.MaxError, z.ErrRight);
        Assert.Equal(-RangeZero.MaxError, z.ErrUp);
        Assert.Equal((RangeZero.MaxClicks, -RangeZero.MaxClicks), (z.ClicksRight, z.ClicksUp));
        Assert.True(Math.Sqrt(z.DriftRight * z.DriftRight + z.DriftUp * z.DriftUp) <= RangeZero.CapRings + 1e-9);
        Assert.Equal(0, z.Shooting);
        Assert.Equal(0, z.LastSeen);
        Assert.Equal("", z.LastRange);
        // a number that is no number is zero, not a poisoned shot
        var nan = RangeZeroBook.FromJson("[{\"Gun\":\"K7QM-3XPD-R94T\",\"Distance\":300,\"ErrRight\":\"NaN\"}]");
        Assert.Equal(0, nan.Count);
    }

    [Fact]
    public void One_bad_row_does_not_cost_the_good_ones()
    {
        var book = RangeZeroBook.FromJson("[{\"Gun\":\"nope\",\"Distance\":300},{\"Gun\":\"K7QM-3XPD-R94T\",\"Distance\":300,\"Rolled\":true,\"ErrRight\":2}]");
        Assert.Equal(1, book.Count);
    }

    [Fact]
    public void The_book_forgets_the_guns_it_has_not_seen_for_longest_beyond_three_hundred()
    {
        var rng = new Random(12);
        var book = new RangeZeroBook();
        var guns = Enumerable.Range(0, RangeZeroBook.MaxGuns + 20).Select(_ => GunSerial.Mint()).ToList();
        for (int i = 0; i < guns.Count; i++) book.Of(guns[i], 300, true, rng, T0 + i, Range, out _);
        Assert.Equal(RangeZeroBook.MaxGuns, book.Guns);
        Assert.False(book.TryGet(guns[0], 300, out _));
        Assert.True(book.TryGet(guns[^1], 300, out _));
    }

    // ---- how light "light" is ---------------------------------------------------------------------------------------------

    private readonly record struct Hit(double Right, double Up, int Score);

    private static int Series(int seed, double offRight, double offUp, int sightingRounds)
    {
        const double Dt = 1 / 60.0;
        var rng = new Random(seed);
        var aim = new RangeAim(seed);
        var face = TargetFace.Of(TargetType.Rifle300);
        double ring = RangeAim.Ring(face), x = rng.NextDouble() * 4 - 2, y = rng.NextDouble() * 4 - 2;
        var late = new Queue<(double X, double Y)>();
        (double R, double U) clicks = (0, 0);

        // a careful shooter (the model of the note), one shot: the hit in rings and its score
        Hit One()
        {
            double t = 0, letGo = double.MaxValue;
            for (; ; t += Dt)
            {
                var s = aim.Step(Dt, t > 1.4);
                double sx = x + s.Right, sy = y + s.Up;
                late.Enqueue((sx, sy));
                var seen = late.Count > 12 ? late.Dequeue() : late.Peek();
                x -= (seen.X * 1.6 + (rng.NextDouble() - 0.5) * 6) * Dt;
                y -= (seen.Y * 1.6 + (rng.NextDouble() - 0.5) * 6) * Dt;
                if (letGo == double.MaxValue && t > 2.4 && (Math.Sqrt(seen.X * seen.X + seen.Y * seen.Y) < 0.9 || t > 7)) letGo = t + 0.15;
                if (t < letGo) continue;
                var stray = RangeAim.StrayOf(rng);
                double hx = sx + stray.Right + offRight + clicks.R, hy = sy + stray.Up + offUp + clicks.U;
                aim.Fired();
                return new Hit(hx, hy, face.Score(hx * ring, hy * ring, TargetFace.Calibre300));
            }
        }

        for (int round = 0; round < sightingRounds; round++)
        {
            // five sighting shots, the middle of them read off the monitor, the clicks that cancel it
            double mr = 0, mu = 0;
            for (int i = 0; i < 5; i++)
            {
                var h = One();
                (mr, mu) = (mr + h.Right, mu + h.Up);
            }
            (mr, mu) = (mr / 5, mu / 5);
            if (Math.Abs(mr) < 0.5 && Math.Abs(mu) < 0.5) break;
            clicks = (clicks.R - Math.Round(mr), clicks.U - Math.Round(mu));
        }
        int total = 0;
        for (int shot = 0; shot < 10; shot++) total += One().Score;
        return total;
    }

    [Fact]
    public void A_careful_shooter_is_hardly_hurt_by_light_drift_once_the_group_is_read_and_clicked()
    {
        const int N = 300;
        double Mean(Func<int, int> f) => Enumerable.Range(0, N).Select(f).Average();
        var rng = new Random(1);
        (double, double) Out(Random r, double lo, double hi) { double d = lo + r.NextDouble() * (hi - lo), a = r.NextDouble() * Math.Tau; return (d * Math.Cos(a), d * Math.Sin(a)); }
        double centred = Mean(i => Series(i, 0, 0, 0));
        double one = Mean(i => { var (a, b) = Out(new Random(i), 1, 1); return Series(i, a, b, 2); });
        double three = Mean(i => { var (a, b) = Out(new Random(i), 3, 3); return Series(i, a, b, 2); });
        double oneStraight = Mean(i => { var (a, b) = Out(new Random(i), 1, 1); return Series(i, a, b, 0); });
        double threeStraight = Mean(i => { var (a, b) = Out(new Random(i), 3, 3); return Series(i, a, b, 0); });
        double fresh = Mean(i => { var (a, b) = Out(new Random(i), 6, 9); return Series(i, a, b, 3); });
        double freshStraight = Mean(i => { var (a, b) = Out(new Random(i), 6, 9); return Series(i, a, b, 0); });
        output.WriteLine(FormattableString.Invariant($"careful shooter, 300 m, series of 10 (max 100), {N} runs each: centred {centred:F1}"));
        output.WriteLine(FormattableString.Invariant($"  1 ring off: corrected {one:F1}, uncorrected {oneStraight:F1}"));
        output.WriteLine(FormattableString.Invariant($"  3 rings off: corrected {three:F1}, uncorrected {threeStraight:F1}"));
        output.WriteLine(FormattableString.Invariant($"  new gun 6-9 rings off: corrected after up to 3 rounds of 5 sighting shots {fresh:F1}, uncorrected {freshStraight:F1}"));
        Assert.InRange(centred, 87, 94);
        Assert.True(one > centred - 3, "a ring of drift, corrected, costs about nothing");
        Assert.True(oneStraight > centred - 8, "even uncorrected a ring costs little");
        Assert.True(three > centred - 5, "the cap's worst, corrected, is cheap");
        Assert.True(freshStraight < centred - 30, "a new gun uncorrected is a mess: that is what the sighting shots are for");
        Assert.True(fresh > centred - 8, "and the sighting shots cure it");
    }
}
