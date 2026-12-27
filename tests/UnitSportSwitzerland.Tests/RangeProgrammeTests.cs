using UnitSport.Items;
using UnitSport.ShootingRange;
using UnitSport.Terrain.Format;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests;

/// <summary>The Swiss shooting programmes (#2499): the cards' zones, the numbers of the four programmes, the state machine on its clock, what the server refuses, and how hard they are in play.</summary>
public class RangeProgrammeTests(ITestOutputHelper output)
{
    private static readonly TargetFace A5 = TargetFace.Of(TargetType.A5), B4 = TargetFace.Of(TargetType.B4), Rapid = TargetFace.Of(TargetType.RapidPistol);
    private static RangeProgramme P(ProgrammeId id) => RangeProgramme.Of(id)!;

    // ---- the cards ---------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0, 5)]
    [InlineData(0.1039, 5)]   // the 8 mm hole touches the line at 100 mm
    [InlineData(0.1041, 4)]
    [InlineData(0.2039, 4)]
    [InlineData(0.2041, 3)]
    [InlineData(0.3039, 3)]   // the black's edge
    [InlineData(0.3041, 2)]
    [InlineData(0.4039, 2)]
    [InlineData(0.4041, 1)]
    [InlineData(0.5039, 1)]
    [InlineData(0.5041, 0)]
    public void The_A5_has_five_rings_of_100_mm(double radius, int value)
    {
        Assert.Equal(value, A5.Score(radius, 0, TargetFace.Calibre300));
        Assert.Equal(value, A5.Score(0, -radius, TargetFace.Calibre300));
        Assert.Equal(value, A5.Score(radius * Math.Sqrt(0.5), radius * Math.Sqrt(0.5), TargetFace.Calibre300));
        Assert.Equal(0.3, A5.BlackRadius, 9);
    }

    [Theory]
    [InlineData(0, 0, 4)]
    [InlineData(0.1039, 0, 4)]
    [InlineData(0.1041, 0, 3)]
    [InlineData(0.2289, 0, 3)]    // the bust's side, touched
    [InlineData(0.2291, 0, 2)]
    [InlineData(0, -0.2039, 3)]   // its foot
    [InlineData(0, -0.2041, 2)]
    [InlineData(0, 0.3039, 3)]    // its crown
    [InlineData(0, 0.3041, 2)]
    [InlineData(0.15, 0.25, 2)]   // beside the head, over the shoulder
    [InlineData(0.1039, 0.28, 3)] // the head's side
    [InlineData(0.1041, 0.28, 2)]
    [InlineData(0.4039, 0, 2)]
    [InlineData(0.4041, 0, 1)]
    [InlineData(-0.5039, 0, 1)]
    [InlineData(-0.5041, 0, 0)]
    [InlineData(0.49, 0.49, 0)]   // on the camouflage, outside the hit field
    public void The_B4_scores_the_four_the_bust_and_two_rings(double right, double up, int value)
    {
        Assert.Equal(value, B4.Score(right, up, TargetFace.Calibre300));
        Assert.Equal(value, B4.Score(-right, up, TargetFace.Calibre300));
    }

    [Fact]
    public void The_bust_is_450_by_500_mm_and_lies_inside_the_two()
    {
        Assert.Equal(0.450, TargetFace.Bust.Max(p => p.X) - TargetFace.Bust.Min(p => p.X), 9);
        Assert.Equal(0.500, TargetFace.Bust.Max(p => p.Y) - TargetFace.Bust.Min(p => p.Y), 9);
        Assert.All(TargetFace.Bust, p => Assert.InRange(Math.Sqrt(p.X * p.X + p.Y * p.Y), 0.1, 0.4));
    }

    [Theory]
    [InlineData(0, 0, 10)]
    [InlineData(0.0547, 0, 10)]   // the gauge's half, 4.8 mm, over the 50 mm
    [InlineData(0.0549, 0, 9)]
    [InlineData(0.0547, 0.0249, 10)]   // beside the upright line
    [InlineData(0, 0.0797, 10)]   // 75 mm up: a 10 is 150 mm high
    [InlineData(0, 0.0799, 9)]
    [InlineData(0.1047, 0, 9)]
    [InlineData(0.1049, 0, 8)]
    [InlineData(0, 0.1547, 9)]
    [InlineData(0, 0.1549, 8)]
    [InlineData(0.1549, 0, 7)]
    [InlineData(0.2049, 0, 6)]
    [InlineData(0.2297, 0, 6)]    // the 6 is cut off at the black's edge
    [InlineData(0.2299, 0, 0)]
    [InlineData(0, 0.3797, 6)]    // 375 mm up
    [InlineData(0, 0.3799, 0)]    // black above the 6: nothing
    [InlineData(0.22, 0.37, 0)]   // the black's corner: nothing
    [InlineData(0, 0.39, 0)]      // the white rim
    public void The_rapid_fire_target_has_upright_zones_cut_by_the_black(double right, double up, int value)
    {
        double calibre = RangeBook.Calibre(25);
        Assert.Equal(value, Rapid.Score(right, up, calibre));
        Assert.Equal(value, Rapid.Score(-right, -up, calibre));
    }

    [Fact]
    public void The_lanes_own_cards_are_scored_as_before()
    {
        foreach (var t in new[] { TargetType.Rifle300, TargetType.Rifle50, TargetType.Pistol })
        {
            var f = TargetFace.Of(t);
            Assert.Equal((10, f.CardHalf, f.CardHalf, f.BlackRadius), (f.Best, f.HalfWidth, f.HalfHeight, f.AimRadius));
            for (int i = 0; i < 10; i++)
            {
                Assert.Equal(10 - i, f.Score(f.RingRadii[i] - 1e-5, 0, 0));
                Assert.Equal(9 - i, f.Score(f.RingRadii[i] + 1e-5, 0, 0));
            }
        }
    }

    // ---- the numbers ------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_four_programmes_have_the_official_shots_times_and_maxima()
    {
        static string Text(RangeProgramme p) => string.Join(" | ", p.Stages.Select(s =>
            $"{s.Target}{(s.Rapid ? " rapid" : "")} {string.Join("+", s.Strings.Select(x => FormattableString.Invariant($"{x.Shots}/{x.Seconds}")))}{(s.Sighting > 0 ? $" sighting {s.Sighting}" : "")}"));
        Assert.Equal("A5 5/600 sighting 3 | B4 5/600 sighting 3 | B4 rapid 2/20+3/20 | B4 rapid 5/40", Text(P(ProgrammeId.Compulsory300)));
        Assert.Equal("B4 6/360 | B4 rapid 3/60+3/60 | B4 rapid 6/60", Text(P(ProgrammeId.Field300)));
        Assert.Equal("RapidPistol 5/0 | RapidPistol rapid 5/50 | RapidPistol rapid 5/40 | RapidPistol rapid 5/30", Text(P(ProgrammeId.Compulsory25)));
        Assert.Equal("RapidPistol 1/20+1/20+1/20 | RapidPistol rapid 5/50 | RapidPistol rapid 5/40 | RapidPistol rapid 5/30", Text(P(ProgrammeId.Field25)));
        Assert.Equal([(20, 85), (18, 72), (20, 200), (18, 180)], RangeProgramme.All.Select(p => (p.Shots, p.Most)));
        Assert.Equal([300, 300, 25, 25], RangeProgramme.All.Select(p => p.DistanceM));
        Assert.Equal(4, RangeProgramme.All.Select(p => p.Key).Distinct().Count());
        for (int i = 0; i < 4; i++) Assert.Equal(i + 1, (int)RangeProgramme.All[i].Id);
    }

    [Theory]
    [InlineData(ProgrammeId.Compulsory300, 41, 0, false)]
    [InlineData(ProgrammeId.Compulsory300, 42, 0, true)]
    [InlineData(ProgrammeId.Compulsory300, 42, 3, true)]
    [InlineData(ProgrammeId.Compulsory300, 42, 4, false)]
    [InlineData(ProgrammeId.Compulsory300, 65, 4, false)]
    [InlineData(ProgrammeId.Compulsory25, 119, 0, false)]
    [InlineData(ProgrammeId.Compulsory25, 120, 3, true)]
    [InlineData(ProgrammeId.Compulsory25, 120, 4, false)]
    [InlineData(ProgrammeId.Field300, 72, 0, null)]   // no pass mark
    [InlineData(ProgrammeId.Field300, 0, 18, null)]
    [InlineData(ProgrammeId.Field25, 180, 0, null)]
    public void Passed_by_points_and_zeros(ProgrammeId id, int points, int zeros, bool? passed) => Assert.Equal(passed, P(id).Passed(points, zeros));

    [Theory]
    [InlineData(ProgrammeId.Compulsory300, 65, 0, ProgrammeAward.None)]
    [InlineData(ProgrammeId.Compulsory300, 66, 0, ProgrammeAward.Card)]
    [InlineData(ProgrammeId.Compulsory300, 85, 15, ProgrammeAward.Card)]   // no wreath for a compulsory programme
    [InlineData(ProgrammeId.Field300, 53, 17, ProgrammeAward.None)]
    [InlineData(ProgrammeId.Field300, 54, 17, ProgrammeAward.None)]
    [InlineData(ProgrammeId.Field300, 55, 17, ProgrammeAward.Card)]
    [InlineData(ProgrammeId.Field300, 56, 17, ProgrammeAward.Card)]
    [InlineData(ProgrammeId.Field300, 57, 0, ProgrammeAward.Wreath)]
    [InlineData(ProgrammeId.Field300, 54, 18, ProgrammeAward.Wreath)]   // all 18 on the bust: 54 points at the least
    [InlineData(ProgrammeId.Compulsory25, 174, 0, ProgrammeAward.None)]
    [InlineData(ProgrammeId.Compulsory25, 175, 0, ProgrammeAward.Card)]
    [InlineData(ProgrammeId.Field25, 152, 0, ProgrammeAward.None)]
    [InlineData(ProgrammeId.Field25, 153, 0, ProgrammeAward.Card)]
    [InlineData(ProgrammeId.Field25, 158, 0, ProgrammeAward.Card)]
    [InlineData(ProgrammeId.Field25, 159, 0, ProgrammeAward.Wreath)]
    public void The_distinctions_start_at_their_limits(ProgrammeId id, int points, int figures, ProgrammeAward award) => Assert.Equal(award, P(id).Award(points, figures));

    [Fact]
    public void Only_the_service_weapons_are_allowed()
    {
        foreach (var v in Fass90.All)
        {
            Assert.Equal(!v.Precision, P(ProgrammeId.Compulsory300).Allows(v.Id));
            Assert.Equal(!v.Precision, P(ProgrammeId.Field300).Allows(v.Id));
            Assert.False(P(ProgrammeId.Field25).Allows(v.Id));
        }
        foreach (var gun in new[] { ItemId.HuntingRifle, ItemId.Shotgun, ItemId.None, ItemId.Pistol }) Assert.False(P(ProgrammeId.Field300).Allows(gun));
        foreach (var gun in new[] { ItemId.HuntingRifle, ItemId.Rifle, ItemId.None }) Assert.False(P(ProgrammeId.Compulsory25).Allows(gun));
        // what the range lends is always right
        foreach (var p in RangeProgramme.All) Assert.True(p.Allows(RangeBook.Lent(p.DistanceM)));
    }

    [Fact]
    public void Choosing_goes_round_the_programmes_of_the_distance_and_the_free_series()
    {
        Assert.Equal(ProgrammeId.Compulsory300, RangeProgramme.After(ProgrammeId.None, 300));
        Assert.Equal(ProgrammeId.Field300, RangeProgramme.After(ProgrammeId.Compulsory300, 300));
        Assert.Equal(ProgrammeId.None, RangeProgramme.After(ProgrammeId.Field300, 300));
        Assert.Equal(ProgrammeId.Compulsory25, RangeProgramme.After(ProgrammeId.None, 25));
        Assert.Equal(ProgrammeId.Field25, RangeProgramme.After(ProgrammeId.Compulsory25, 25));
        Assert.Equal(ProgrammeId.None, RangeProgramme.After(ProgrammeId.Field25, 25));
        foreach (int other in new[] { 50, 100, 200 }) Assert.Equal(ProgrammeId.None, RangeProgramme.After(ProgrammeId.None, other));
        Assert.Null(RangeProgramme.Of(ProgrammeId.None));
        Assert.Null(RangeProgramme.Of((ProgrammeId)5));
        Assert.Null(RangeProgramme.Of((ProgrammeId)255));
    }

    // ---- the state machine ----------------------------------------------------------------------------------------------------

    private static RangeMark Hit(int value) => new(0, 0, (byte)value, true);

    /// <summary>The go, then the clock to the moment of "Feuer"; that moment.</summary>
    private static double Fire(ProgrammeRun run, double now)
    {
        if (run.Phase is RangePhase.Sighting or RangePhase.Ready) Assert.True(run.Go(now));
        if (run.Phase == RangePhase.Command) now += RangeProgramme.CommandSeconds + (run.Programme.Pistol ? RangeProgramme.AttentionSeconds : 0);
        run.Advance(now);
        Assert.Equal(RangePhase.Fire, run.Phase);
        return now;
    }

    /// <summary>A whole programme, each shot worth what <paramref name="value"/> says.</summary>
    private static ProgrammeRun Whole(ProgrammeId id, Func<int, int> value)
    {
        var run = new ProgrammeRun(P(id), 0);
        double t = 0;
        int shot = 0;
        while (run.Phase != RangePhase.Done)
        {
            if (run.Phase == RangePhase.Ready && run.Round == run.Exercise.Strings.Length) Assert.True(run.Go(t));   // on to the next stage
            if (run.Phase != RangePhase.Fire) t = Fire(run, t);
            while (run.Phase == RangePhase.Fire) Assert.True(run.Add(Hit(value(shot++)), t += 1));
        }
        Assert.Equal(P(id).Shots, shot);
        return run;
    }

    [Fact]
    public void Perfect_shooting_makes_the_maximum_of_every_programme()
    {
        foreach (var p in RangeProgramme.All)
        {
            int[] best = p.Stages.SelectMany(s => Enumerable.Repeat(TargetFace.Of(s.Target).Best, s.Shots)).ToArray();
            var run = Whole(p.Id, i => best[i]);
            Assert.Equal((p.Most, 0), (run.Total, run.Zeros));
            Assert.Equal(p.Stages.Select(s => s.Most), run.Points);
            Assert.Equal(p.Stages.Where(s => s.Target == TargetType.B4).Sum(s => s.Shots), run.Figures);
            Assert.NotEqual(false, p.Passed(run.Total, run.Zeros));
            Assert.Equal(p.Wreath > 0 ? ProgrammeAward.Wreath : ProgrammeAward.Card, p.Award(run.Total, run.Figures));
        }
    }

    [Fact]
    public void Eighteen_threes_on_the_bust_earn_the_wreath_with_54_points()
    {
        var run = Whole(ProgrammeId.Field300, _ => 3);
        Assert.Equal((54, 18), (run.Total, run.Figures));
        Assert.Equal(ProgrammeAward.Wreath, run.Programme.Award(run.Total, run.Figures));
        run = Whole(ProgrammeId.Field300, i => i == 4 ? 2 : 3);
        Assert.Equal((53, 17), (run.Total, run.Figures));
        Assert.Equal(ProgrammeAward.None, run.Programme.Award(run.Total, run.Figures));
    }

    [Fact]
    public void Sighting_shots_are_three_at_most_score_nothing_and_have_no_time()
    {
        var run = new ProgrammeRun(P(ProgrammeId.Compulsory300), 0);
        Assert.Equal((RangePhase.Sighting, TargetType.A5), (run.Phase, run.Face.Type));
        for (int i = 0; i < 3; i++) Assert.True(run.Add(Hit(5), 1000 * i));
        Assert.False(run.Open);
        Assert.False(run.Add(Hit(5), 4000));
        Assert.Equal((0, 0, 3), (run.Total, run.Zeros, run.Marks.Count));
        double t = Fire(run, 5000);
        Assert.Empty(run.Marks);   // they make way for the five that count
        Assert.Equal(t, run.Since);
        // and the second stage has its own three, on its own card
        for (int i = 0; i < 5; i++) run.Add(Hit(5), t + i);
        Assert.Equal(RangePhase.Ready, run.Phase);
        Assert.Equal(TargetType.A5, run.Face.Type);   // the first stage's result stands until the go
        Assert.True(run.Go(t + 10));
        Assert.Equal((RangePhase.Sighting, TargetType.B4, 1, 25), (run.Phase, run.Face.Type, run.Stage, run.Total));
        // none taken: straight on
        Assert.True(run.Go(t + 11));
        Assert.Equal(RangePhase.Command, run.Phase);
        // the Feldschiessen has none at all: the go that starts it is the first command
        Assert.Equal(RangePhase.Command, new ProgrammeRun(P(ProgrammeId.Field300), 0).Phase);
    }

    [Fact]
    public void The_commands_follow_the_clock_whenever_somebody_looks()
    {
        var rifle = new ProgrammeRun(P(ProgrammeId.Field300), 100);
        Assert.False(rifle.Advance(102.9));
        Assert.False(rifle.Add(Hit(4), 102.9));   // before "Feuer"
        Assert.False(rifle.Go(102.9));            // and no hurrying it
        Assert.True(rifle.Advance(103.2));
        Assert.Equal((RangePhase.Fire, 103.0), (rifle.Phase, rifle.Since));   // from when it was due, not from when it was seen
        var pistol = new ProgrammeRun(P(ProgrammeId.Field25), 100);
        pistol.Advance(103);
        Assert.Equal((RangePhase.Attention, 103.0), (pistol.Phase, pistol.Since));
        Assert.False(pistol.Add(Hit(10), 109.9));
        pistol.Advance(110);
        Assert.Equal((RangePhase.Fire, 110.0), (pistol.Phase, pistol.Since));
        // one look, long after: called, shot out and closed, all zeros
        var late = new ProgrammeRun(P(ProgrammeId.Field300), 0);
        Assert.True(late.Advance(5000));
        Assert.Equal((RangePhase.Ready, 6, 6), (late.Phase, late.Zeros, late.Marks.Count));
    }

    /// <summary>The compulsory programme at the "Feuer" of its first rapid string (two shots in 20 s), 40 points so far.</summary>
    private static ProgrammeRun AtTheRapidFire(out double fire)
    {
        var run = new ProgrammeRun(P(ProgrammeId.Compulsory300), 0);
        for (int stage = 0; stage < 2; stage++)
        {
            double t = Fire(run, 1000 * stage);
            for (int i = 0; i < 5; i++) run.Add(Hit(4), t + i);
            run.Go(t + 10);
        }
        Assert.Equal((2, RangePhase.Command, 40), (run.Stage, run.Phase, run.Total));
        fire = run.Since + RangeProgramme.CommandSeconds;
        run.Advance(fire);
        return run;
    }

    [Fact]
    public void A_shot_in_the_last_moment_counts_one_after_it_is_a_zero_and_so_is_one_never_fired()
    {
        // the second at the limit itself, on its way for nearly the whole grace
        var run = AtTheRapidFire(out double at);
        Assert.True(run.Add(Hit(4), at + 5));
        Assert.True(run.Add(Hit(3), at + 20 + RangeProgramme.NetworkGrace - 0.001));
        Assert.Equal((47, 0, RangePhase.Ready), (run.Total, run.Zeros, run.Phase));
        // a hair later: the string is closed, the missing one is a zero and the shot changes nothing
        run = AtTheRapidFire(out at);
        Assert.True(run.Add(Hit(4), at + 5));
        Assert.False(run.Add(Hit(3), at + 20 + RangeProgramme.NetworkGrace + 0.001));
        Assert.Equal((44, 1, 2, RangePhase.Ready), (run.Total, run.Zeros, run.Marks.Count, run.Phase));
        Assert.False(run.Marks[1].OnCard);
        Assert.False(run.Add(Hit(4), at + 30));   // between the strings
        Assert.Equal(44, run.Total);
        // nothing fired at all in the next: three zeros more, four in all, never passed
        Assert.True(run.Go(at + 40));
        Assert.True(run.Advance(at + 40 + RangeProgramme.CommandSeconds + 20 + RangeProgramme.NetworkGrace + 0.01));
        Assert.Equal((44, 4, 5), (run.Total, run.Zeros, run.Marks.Count));
        Assert.Equal(false, run.Programme.Passed(44, run.Zeros));
    }

    [Fact]
    public void A_rapid_string_hides_its_hits_until_it_is_over_and_a_single_shot_is_shown_at_once()
    {
        var run = new ProgrammeRun(P(ProgrammeId.Field300), 0);
        double t = Fire(run, 0);
        run.Add(Hit(4), t + 1);
        Assert.Equal((1, 4), (run.Marks.Count, run.Total));
        for (int i = 0; i < 5; i++) run.Add(Hit(4), t + 2 + i);
        run.Go(t + 20);
        t = Fire(run, t + 20);
        run.Add(Hit(3), t + 1);
        run.Add(Hit(2), t + 2);
        Assert.Equal((0, 24, 2), (run.Marks.Count, run.Total, run.Fired));   // how many, not where or what
        run.Add(Hit(1), t + 3);
        Assert.Equal((3, 30, RangePhase.Ready), (run.Marks.Count, run.Total, run.Phase));
        // the stage's second string adds to what is shown
        t = Fire(run, t + 10);
        Assert.Equal(3, run.Marks.Count);
        for (int i = 0; i < 3; i++) run.Add(Hit(4), t + i);
        Assert.Equal((6, 42), (run.Marks.Count, run.Total));
    }

    [Fact]
    public void Single_shots_with_no_limit_take_as_long_as_they_take()
    {
        var run = new ProgrammeRun(P(ProgrammeId.Compulsory25), 0);
        Assert.Equal(RangePhase.Fire, run.Phase);   // nothing is called
        Assert.False(run.Clocked);
        for (int i = 0; i < 5; i++) Assert.True(run.Add(Hit(9), 10000 * i));
        Assert.Equal((45, 0, RangePhase.Ready), (run.Total, run.Zeros, run.Phase));
    }

    [Fact]
    public void From_the_first_command_to_the_end_all_of_it_counts_as_scored()
    {
        Assert.False(RangeSeries.Scores(RangePhase.Sighting));
        Assert.False(RangeSeries.Scores(RangePhase.Done));
        foreach (var phase in new[] { RangePhase.Series, RangePhase.Ready, RangePhase.Command, RangePhase.Attention, RangePhase.Fire }) Assert.True(RangeSeries.Scores(phase));
    }

    // ---- the calls ------------------------------------------------------------------------------------------------------------

    private static string Calls(double limit)
    {
        var said = new List<string>();
        for (double t = 0; t <= limit; t += 0.25)
        {
            var (seconds, count) = RangeCalls.Time(limit, t);
            string text = count ? $"({seconds})" : $"{seconds}";
            if (seconds > 0 && (said.Count == 0 || said[^1] != text)) said.Add(text);
        }
        return string.Join(" ", said);
    }

    [Fact]
    public void The_time_is_called_as_the_ordinance_says()
    {
        Assert.Equal("10 (5) (4) (3) (2) (1)", Calls(20));
        Assert.Equal("10 20 (5) (4) (3) (2) (1)", Calls(30));
        Assert.Equal("10 20 30 40 (5) (4) (3) (2) (1)", Calls(50));
        Assert.Equal("10 20 30 40 50 (5) (4) (3) (2) (1)", Calls(60));
        Assert.Equal("60 120 180 240 300 310 320 330 340 350 (5) (4) (3) (2) (1)", Calls(360));
        Assert.StartsWith("60 120 180 240 300 310 320", Calls(600));
        Assert.Equal("", Calls(0));
    }

    [Fact]
    public void The_commands_are_the_regions_with_the_english_beside()
    {
        Assert.Equal(("Anschlagen", "Take aim"), RangeCalls.Command(RangePhase.Command, false, StreetLanguage.German));
        Assert.Equal(("Epaulez", "Take aim"), RangeCalls.Command(RangePhase.Command, false, StreetLanguage.French));
        Assert.Equal(("Per sparare pronti", "Take aim"), RangeCalls.Command(RangePhase.Command, false, StreetLanguage.Italian));
        Assert.Equal(("Sind Sie bereit?", "Are you ready?"), RangeCalls.Command(RangePhase.Command, true, StreetLanguage.German));
        Assert.Equal(("Feu", "Fire"), RangeCalls.Command(RangePhase.Fire, true, StreetLanguage.French));
        Assert.Equal(("Alt", "Stop"), RangeCalls.Command(RangePhase.Ready, true, StreetLanguage.Italian));
        Assert.Equal(("", ""), RangeCalls.Command(RangePhase.Ready, false, StreetLanguage.German));   // the ordinance has none
        Assert.Equal(("Fire", ""), RangeCalls.Command(RangePhase.Fire, false, StreetLanguage.English));
    }

    // ---- the server's rules -----------------------------------------------------------------------------------------------------

    private static RangeLayout Made(int distance)
    {
        ShootingPoint At(double de, double dn) => ShootingPoint.FromLv95(2600000 + de, 1200000 + dn, 500);
        var row = new ShootingRangeRecord("{made}", At(0, 0), At(10.2, 0), distance, ShootingSide.Right, At(0, distance), At(10.2, distance), "{made}", ShootingConfidence.Mapped, "", "");
        return RangeLayout.Of(row, [row]);
    }

    private static RangeBody Body(RangeLayout l) => new(true, l.ToEcef(l.Lanes[0].Firing!.Value), true, true);

    /// <summary>Player 1 on lane 1 of a made row, with a gun of their own or the lent one.</summary>
    private static RangeBook Held(int distance, ItemId own = ItemId.None)
    {
        var l = Made(distance);
        var b = new RangeBook();
        Assert.Equal(RangeTake.Ok, b.Take(1, l, 1, own != ItemId.None, own, Body(l), 0));
        return b;
    }

    [Fact]
    public void A_programme_starts_only_at_its_distance_with_its_gun_and_not_in_the_middle_of_something()
    {
        var b = Held(300);
        Assert.Equal(RangeStart.NoLane, b.Start(2, ProgrammeId.Field300, ItemId.Rifle, 0));
        foreach (var id in new[] { ProgrammeId.None, ProgrammeId.Field25, ProgrammeId.Compulsory25, (ProgrammeId)77 }) Assert.Equal(RangeStart.NotHere, b.Start(1, id, ItemId.Rifle, 0));
        Assert.Equal(RangeStart.WrongGun, b.Start(1, ProgrammeId.Field300, ItemId.HuntingRifle, 0));   // not what is held on the lane
        Assert.True(b.Next(1, 0));
        Assert.Equal(RangeStart.Busy, b.Start(1, ProgrammeId.Field300, ItemId.Rifle, 0));   // a free series is shot to its end
        foreach (var gun in new[] { ItemId.HuntingRifle, ItemId.Fass90PrecisionBlue })
            Assert.Equal(RangeStart.WrongGun, Held(300, gun).Start(1, ProgrammeId.Compulsory300, gun, 0));
        foreach (var gun in Fass90.All.Where(v => !v.Precision).Select(v => v.Id))
            Assert.Equal(RangeStart.Ok, Held(300, gun).Start(1, ProgrammeId.Compulsory300, gun, 0));
        Assert.Equal(RangeStart.NotHere, Held(100).Start(1, ProgrammeId.Compulsory300, ItemId.Rifle, 0));
        b = Held(25);
        Assert.Equal(RangeStart.Ok, b.Start(1, ProgrammeId.Field25, ItemId.Pistol, 0));
        Assert.Equal(RangeStart.Busy, b.Start(1, ProgrammeId.Field25, ItemId.Pistol, 1));
        Assert.False(b.Next(1, 1));   // the command is running
    }

    [Fact]
    public void The_server_takes_a_programmes_shots_on_its_card_within_its_time_alone()
    {
        var b = Held(300);
        Assert.Equal(RangeStart.Ok, b.Start(1, ProgrammeId.Field300, ItemId.Rifle, 0));
        RangeShot Shot(double now, float right = 0, int target = 1) => b.Shoot(1, ItemId.Rifle, 0.16f, right, 0, target, now);
        Assert.Equal(RangeShot.NotNow, Shot(1));                // before "Feuer"
        Assert.Equal(RangeShot.BadNumbers, Shot(4, float.NaN));
        Assert.Equal(RangeShot.BadNumbers, Shot(4, 0.7f));      // off the card
        Assert.Equal(RangeShot.Ok, Shot(5));
        Assert.Equal(RangeShot.Ok, Shot(6, 0.22f));             // the bust: 3 here
        Assert.Equal(RangeShot.Ok, Shot(7, 0, target: 2));      // the neighbour's card
        Assert.Equal([4, 3, 0], b.Of(1)!.Marks.Select(m => (int)m.Rings));
        Assert.Equal((7, 1), (b.Of(1)!.Total, b.Of(1)!.Run!.Zeros));
        Assert.Equal(RangeShot.NotNow, Shot(3 + 360 + 0.6));    // late: the three missing are zeros
        Assert.Equal((7, 4, RangePhase.Ready), (b.Of(1)!.Total, b.Of(1)!.Run!.Zeros, b.Of(1)!.Phase));
        Assert.Equal(RangeShot.NotNow, Shot(400));              // between two strings
        Assert.Empty(b.Of(1)!.Series.Marks);
    }

    [Fact]
    public void Another_gun_or_leaving_ends_a_programme_with_no_result()
    {
        // told to the server as a change of gun
        var l = Made(300);
        var own = Fass90.All.First(v => !v.Precision && v.Id != ItemId.Rifle).Id;
        var b = Held(300, own);
        Assert.Equal(RangeStart.Ok, b.Start(1, ProgrammeId.Field300, own, 0));
        Assert.Equal(RangeTake.Ok, b.Take(1, l, 1, own: false, own, Body(l), 4));   // out of rounds: the lent one is a Fass 90 too
        Assert.NotNull(b.Of(1)!.Run);
        Assert.Equal(RangeTake.Ok, b.Take(1, l, 1, own: true, ItemId.HuntingRifle, Body(l), 5));
        Assert.Null(b.Of(1)!.Run);
        Assert.Equal((RangePhase.Sighting, 0), (b.Of(1)!.Phase, b.Of(1)!.Total));
        // or only seen in the hand when a shot is told
        b = Held(300);
        b.Start(1, ProgrammeId.Field300, ItemId.Rifle, 0);
        Assert.Equal(RangeShot.Ok, b.Shoot(1, ItemId.Rifle, 0.16f, 0, 0, 1, 5));
        Assert.Equal(RangeShot.WrongGun, b.Shoot(1, ItemId.HuntingRifle, 1.4f, 0, 0, 1, 6));
        Assert.Null(b.Of(1)!.Run);
        // leaving takes it all away
        b = Held(300);
        b.Start(1, ProgrammeId.Field300, ItemId.Rifle, 0);
        b.Release(1);
        Assert.Null(b.Of(1));
        Assert.Equal(RangeTake.Ok, b.Take(1, l, 1, own: false, ItemId.None, Body(l), 9));
        Assert.Null(b.Of(1)!.Run);
    }

    [Fact]
    public void A_lane_is_not_idle_while_the_clock_runs_and_is_while_it_waits_for_the_shooter()
    {
        var l = Made(300);
        var b = Held(300);
        b.Start(1, ProgrammeId.Compulsory300, ItemId.Rifle, 0);
        Assert.Equal(RangeRelease.Idle, RangeBook.Check(b.Of(1)!, Body(l), RangeBook.IdleSeconds));   // sighting: waiting for the shooter
        b.Next(1, 100);
        var changed = new List<LaneHold>();
        b.Advance(103, 103, changed);
        Assert.Single(changed);
        Assert.Equal(RangeRelease.None, RangeBook.Check(b.Of(1)!, Body(l), 690));   // ten minutes, not a shot
        b.Advance(704, 704, changed);
        Assert.Equal(2, changed.Count);
        Assert.Equal((RangePhase.Ready, 5), (b.Of(1)!.Phase, b.Of(1)!.Run!.Zeros));
        Assert.Equal(RangeRelease.None, RangeBook.Check(b.Of(1)!, Body(l), 704 + RangeBook.IdleSeconds - 1));
        Assert.Equal(RangeRelease.Idle, RangeBook.Check(b.Of(1)!, Body(l), 704 + RangeBook.IdleSeconds));
    }

    [Fact]
    public void After_the_result_the_go_gives_back_the_free_series_and_a_programme_may_be_shot_again()
    {
        var b = Held(25);
        double t = 1;
        void Shot(ProgrammeId id)
        {
            Assert.Equal(RangeStart.Ok, b.Start(1, id, ItemId.Pistol, t));
            while (b.Of(1)!.Phase != RangePhase.Done)
            {
                if (b.Of(1)!.Phase == RangePhase.Ready) Assert.True(b.Next(1, t));
                t += 11;
                while (b.Shoot(1, ItemId.Pistol, 0.28f, 0, 0, 1, t) == RangeShot.Ok) t += 1;
            }
        }
        Shot(ProgrammeId.Compulsory25);
        Assert.Equal(200, b.Of(1)!.Total);
        Assert.Equal(RangeShot.SeriesOver, b.Shoot(1, ItemId.Pistol, 0.28f, 0, 0, 1, t += 5));
        Shot(ProgrammeId.Field25);   // straight after it
        Assert.Equal(180, b.Of(1)!.Total);
        Assert.True(b.Next(1, t));
        Assert.Null(b.Of(1)!.Run);
        Assert.Equal((RangePhase.Sighting, 0), (b.Of(1)!.Phase, b.Of(1)!.Total));
        Assert.Equal(RangeShot.Ok, b.Shoot(1, ItemId.Pistol, 0.28f, 0, 0, 1, t + 5));
    }

    // ---- how hard they are ----------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The shooter of <c>RangePlayTests.Series</c> (careful and careless, the same numbers) shooting a programme: the same eyes, hand and breath, on the programme's card and clock. The
    /// careful one, against the clock, gives each shot of a string its share of what is left; the gun is centred. The sway stays the lane's own (its ring, whatever the card).
    /// </summary>
    private static (ProgrammeRun Run, double Slowest) Shoot(ProgrammeId id, int seed, bool careful)
    {
        const double Dt = 1 / 60.0;
        var p = P(id);
        var rng = new Random(seed);
        var aim = new RangeAim(seed, RangeAim.For(p.DistanceM));
        double ring = RangeAim.Ring(TargetFace.Of(RangeLayout.TypeFor(p.DistanceM))), calibre = RangeBook.Calibre(p.DistanceM), interval = p.Pistol ? 0.28 : 0.16;
        double x = rng.NextDouble() * 4 - 2, y = rng.NextDouble() * 4 - 2, now = 0, slowest = 0;
        var late = new Queue<(double X, double Y)>();
        var run = new ProgrammeRun(p, now);
        while (run.Phase != RangePhase.Done)
        {
            if (run.Phase is RangePhase.Sighting or RangePhase.Ready)
            {
                for (int i = 0; i < 5 / Dt; i++) aim.Step(Dt, false);   // a breather
                run.Go(now += 5);
                continue;
            }
            if (run.Phase != RangePhase.Fire)
            {
                aim.Step(Dt, false);
                run.Advance(now += Dt);
                continue;
            }
            var s = run.Exercise.Strings[run.Round];
            double began = run.Since, shotAt = now, letGo = double.MaxValue;
            // what is left for this shot, with a second in hand
            double share = s.Timed ? Math.Max(interval + 0.1, (began + s.Seconds - 1 - now) / (s.Shots - run.Fired)) : double.MaxValue;
            // hurried, the breath is held earlier and the shot let go by the end of its share
            double wait = careful ? Math.Min(2.4, share * 0.5) : 1.4, hold = Math.Min(1.4, wait * 0.5), patience = Math.Min(7, share - 0.3);
            while (run.Phase == RangePhase.Fire)
            {
                double t = now - shotAt;
                var o = aim.Step(Dt, careful && t > hold);
                double sx = x + o.Right, sy = y + o.Up;
                late.Enqueue((sx, sy));
                var seen = late.Count > 12 ? late.Dequeue() : late.Peek();
                double pull = careful ? 1.6 : 1.0;
                x -= (seen.X * pull + (rng.NextDouble() - 0.5) * 6) * Dt;
                y -= (seen.Y * pull + (rng.NextDouble() - 0.5) * 6) * Dt;
                if (letGo == double.MaxValue && t > Math.Max(wait, interval) && (!careful || Math.Sqrt(seen.X * seen.X + seen.Y * seen.Y) < 0.9 || t > patience)) letGo = t + 0.15;
                now += Dt;
                if (t < letGo)
                {
                    run.Advance(now);
                    continue;
                }
                var stray = aim.StrayShot(rng);
                double hx = (sx + stray.Right) * ring, hy = (sy + stray.Up) * ring;
                bool on = Math.Abs(hx) <= run.Face.HalfWidth && Math.Abs(hy) <= run.Face.HalfHeight;
                run.Add(new RangeMark((float)hx, (float)hy, (byte)(on ? run.Face.Score(hx, hy, calibre) : 0), on), now);
                aim.Fired();
                if (s.Timed) slowest = Math.Max(slowest, (now - began) / s.Seconds);
                break;
            }
        }
        return (run, slowest);
    }

    /// <summary>The simulated results of one shooter model in one programme: mean, passed, card or better and wreath (per cent).</summary>
    private readonly record struct Sim(double Mean, double Passed, double Card, double Wreath);

    [Fact]
    public void How_hard_the_programmes_are_in_play()
    {
        const int N = 300;
        var sims = new Dictionary<(ProgrammeId, bool), Sim>();
        foreach (var p in RangeProgramme.All)
            foreach (bool careful in new[] { true, false })
            {
                var all = Enumerable.Range(0, N).Select(i => Shoot(p.Id, i, careful)).ToArray();
                var runs = all.Select(a => a.Run).ToArray();
                double Share(Func<ProgrammeRun, bool> f) => 100.0 * runs.Count(f) / N;
                var totals = runs.Select(r => r.Total).Order().ToArray();
                string pass = p.Pass == 0 ? "no pass mark" : FormattableString.Invariant($"passed {Share(r => p.Passed(r.Total, r.Zeros) == true):F0} %");
                output.WriteLine(FormattableString.Invariant(
                    $"SIM {p.Key}, {(careful ? "careful" : "careless")}: mean {totals.Average():F1} of {p.Most} (5 % {totals[N / 20]}, 95 % {totals[N - N / 20]}), {pass}, card or better {Share(r => p.Award(r.Total, r.Figures) != ProgrammeAward.None):F0} %, wreath {Share(r => p.Award(r.Total, r.Figures) == ProgrammeAward.Wreath):F0} %, zeros {runs.Average(r => r.Zeros):F2}, longest string used {100 * all.Max(a => a.Slowest):F0} % of its time"));
                // no string is out of reach of the gun and the sway: every shot leaves in time, the careful shooter's waits for the sights to settle included
                Assert.True(all.Max(a => a.Slowest) <= 1, $"{p.Key}: a string was not finished in its time");
                sims[(p.Id, careful)] = new(totals.Average(), Share(r => p.Passed(r.Total, r.Zeros) == true), Share(r => p.Award(r.Total, r.Figures) != ProgrammeAward.None),
                    Share(r => p.Award(r.Total, r.Figures) == ProgrammeAward.Wreath));
            }
        // the rifle, lying on a mat, is as it was before the pistol was made harder (fixed seeds: these are exact)
        Assert.Equal(81.0, Math.Round(sims[(ProgrammeId.Compulsory300, true)].Mean, 1));
        Assert.Equal(64.6, Math.Round(sims[(ProgrammeId.Compulsory300, false)].Mean, 1));
        Assert.Equal(39, Math.Round(sims[(ProgrammeId.Compulsory300, false)].Card));
        Assert.Equal(68.2, Math.Round(sims[(ProgrammeId.Field300, true)].Mean, 1));
        Assert.Equal(54.9, Math.Round(sims[(ProgrammeId.Field300, false)].Mean, 1));
        Assert.Equal((55, 30), (Math.Round(sims[(ProgrammeId.Field300, false)].Card), Math.Round(sims[(ProgrammeId.Field300, false)].Wreath)));
        // the pistol, standing: a careful shooter mostly earns the card or the wreath, a careless one passes and rarely earns either
        var c25 = sims[(ProgrammeId.Compulsory25, true)];
        Assert.InRange(c25.Mean, 175, 186);
        Assert.InRange(c25.Card, 55, 85);
        var c25Loose = sims[(ProgrammeId.Compulsory25, false)];
        Assert.InRange(c25Loose.Mean, 145, 165);
        Assert.InRange(c25Loose.Passed, 90, 100);
        Assert.InRange(c25Loose.Card, 0, 15);
        Assert.InRange(sims[(ProgrammeId.Field25, true)].Wreath, 50, 80);
        Assert.InRange(sims[(ProgrammeId.Field25, false)].Wreath, 0, 15);
    }
}
