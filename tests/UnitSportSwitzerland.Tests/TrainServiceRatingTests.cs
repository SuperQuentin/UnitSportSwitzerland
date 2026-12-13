using UnitSport.World;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>#76 T3: the rules a driven timetabled trip is rated by.</summary>
public class TrainServiceRatingTests
{
    [Theory]
    [InlineData(0, 0, ServiceGrade.Good)]
    [InlineData(-30, 60, ServiceGrade.Good)]
    [InlineData(-31, 0, ServiceGrade.Fair)]
    [InlineData(0, 61, ServiceGrade.Fair)]
    [InlineData(0, 120, ServiceGrade.Fair)]
    [InlineData(0, 121, ServiceGrade.Poor)]
    [InlineData(-61, 0, ServiceGrade.Poor)]
    [InlineData(double.NaN, 10, ServiceGrade.Good)]
    public void Punctuality_is_the_worse_of_arrival_and_departure(double arrive, double depart, ServiceGrade want) =>
        Assert.Equal(want, TrainServiceRating.Punctual(arrive, depart));

    [Theory]
    [InlineData(0f, ServiceGrade.Good)]
    [InlineData(-2f, ServiceGrade.Good)]
    [InlineData(2.1f, ServiceGrade.Fair)]
    [InlineData(-5f, ServiceGrade.Fair)]
    [InlineData(5.1f, ServiceGrade.Poor)]
    [InlineData(float.NaN, ServiceGrade.Missed)]
    public void Accuracy_by_the_heads_distance_from_the_board(float off, ServiceGrade want) =>
        Assert.Equal(want, TrainServiceRating.Accurate(off));

    [Fact]
    public void An_overrun_is_a_stop_missed_whatever_the_distance()
    {
        var s = new RatedStop("Pully", 0, 0, 1f, Overrun: true, 0.8f);
        Assert.Equal(ServiceGrade.Missed, s.Accuracy);
    }

    [Theory]
    [InlineData(0.9f, ServiceGrade.Good)]
    [InlineData(1.2f, ServiceGrade.Good)]
    [InlineData(1.8f, ServiceGrade.Fair)]
    [InlineData(1.81f, ServiceGrade.Poor)]
    public void Smooth_braking_by_the_peak_deceleration(float peak, ServiceGrade want) =>
        Assert.Equal(want, TrainServiceRating.Smooth(peak));

    [Fact]
    public void A_perfect_stop_scores_100_and_a_late_overrun_rough_one_13()
    {
        Assert.Equal(100, TrainServiceRating.Score(new RatedStop("A", 0, 0, 0.5f, false, 1f)));
        // poor punctuality 20 * 0.5 + missed 0 + poor braking 20 / 6 = 13.3
        Assert.Equal(13, TrainServiceRating.Score(new RatedStop("B", 300, 0, 0f, true, 3f)));
    }

    [Fact]
    public void Score_weights_punctuality_half_accuracy_a_third_smoothness_a_sixth()
    {
        // late (fair 60 * 0.5 = 30) + good stop (100 / 3 = 33.3) + poor braking (20 / 6 = 3.3) = 66.7
        Assert.Equal(67, TrainServiceRating.Score(new RatedStop("A", 90, 0, 1f, false, 2.5f)));
    }

    [Fact]
    public void The_sheets_score_is_the_mean_of_its_stops()
    {
        var sheet = new ServiceSheet { Line = "R2", Destination = "Bex", Completed = true };
        sheet.Stops.Add(new RatedStop("Lausanne", double.NaN, 0, 0.3f, false, 1f));
        sheet.Stops.Add(new RatedStop("Pully", 90, 0, 1f, false, 2.5f));
        Assert.Equal(84, sheet.Score);   // (100 + 67) / 2 = 83.5
        Assert.StartsWith("R2 Bex: 84 / 100", sheet.Text());
        Assert.Contains("Pully: arr. +1:30", sheet.Text());
    }

    [Theory]
    [InlineData(0, "on time")]
    [InlineData(4.9, "on time")]
    [InlineData(45, "+0:45")]
    [InlineData(-20, "-0:20")]
    [InlineData(125, "+2:05")]
    public void Lateness_is_written_minutes_and_seconds(double late, string want) =>
        Assert.Equal(want, TrainServiceRating.Lateness(late));
}
