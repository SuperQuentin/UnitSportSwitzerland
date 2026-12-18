using UnitSport.World;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>Timetabled trains, runtime rules (#76 T2): the stop board, the consist by line, track numbers on a platform edge.</summary>
public class TrainTimetableTests
{
    [Fact]
    public void A_train_that_fits_stands_centred_on_the_platform() =>
        Assert.Equal(250f, TrainTimetable.BoardAt(100f, 320f, 80f), 3);   // (220 + 80) / 2 past the near end

    [Fact]
    public void A_long_train_stands_ten_metres_short_of_the_far_end()
    {
        Assert.Equal(310f, TrainTimetable.BoardAt(100f, 320f, 210f), 3);
        Assert.Equal(310f, TrainTimetable.BoardAt(100f, 320f, 400f), 3);   // overhanging the near end
    }

    [Fact]
    public void The_board_reads_the_platform_either_way_round() =>
        Assert.Equal(TrainTimetable.BoardAt(100f, 320f, 80f), TrainTimetable.BoardAt(320f, 100f, 80f));

    [Fact]
    public void A_short_platform_puts_the_head_a_quarter_short_of_its_end() =>
        Assert.Equal(12f, TrainTimetable.BoardAt(0f, 16f, 80f), 3);

    [Theory]
    [InlineData("R1", TrainTimetable.Regional)]
    [InlineData("S3", TrainTimetable.Regional)]
    [InlineData("RL2", TrainTimetable.Regional)]
    [InlineData("L1", TrainTimetable.Regional)]
    [InlineData("RE33", TrainTimetable.InterCity)]
    [InlineData("IR90", TrainTimetable.InterCity)]
    [InlineData("ic5", TrainTimetable.InterCity)]
    [InlineData("EC", TrainTimetable.InterCity)]
    public void A_line_runs_its_kind_of_train(string number, int consist) => Assert.Equal(consist, TrainTimetable.ConsistOf(number));

    [Theory]
    [InlineData("3;4", "4", true)]
    [InlineData("3/4", "3", true)]
    [InlineData("3AB", "3", true)]
    [InlineData("13", "3", false)]
    [InlineData("106", "1", false)]
    [InlineData("", "1", false)]
    [InlineData(null, "1", false)]
    [InlineData("C", "c", true)]
    public void A_platform_edge_holds_its_tracks(string? refs, string track, bool holds) => Assert.Equal(holds, TrainTimetable.HoldsTrack(refs, track));

    [Fact]
    public void A_train_dwells_at_least_half_a_minute()
    {
        Assert.False(BusPacing.MayLeave(100, 90, 20, TrainTimetable.MinDwell));
        Assert.True(BusPacing.MayLeave(100, 90, 30, TrainTimetable.MinDwell));
        Assert.False(BusPacing.MayLeave(100, 110, 60, TrainTimetable.MinDwell));
    }
}
