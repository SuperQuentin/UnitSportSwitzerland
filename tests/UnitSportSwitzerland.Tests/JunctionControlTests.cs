using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>#2231 (Ontario P5a): the junction control on segment ends (<c>JCTL</c>), its cuts and its timed bans.</summary>
public class JunctionControlTests
{
    private static readonly TileId Id = new(2600, 1200);

    private static readonly RoadEndControl Stop = new(JunctionControl.AllWayStop, ControlSource.Tagged, ArmControl.Stop, StopBack: 1.25f);

    private static readonly RoadEndControl Lights = new(JunctionControl.Signal, ControlSource.Tagged, ArmControl.Signal,
        ArmFlags.RightOnRed | ArmFlags.LeftOnRed, StopBack: 3.5f, SignalArm: 2,
        Bans: [new TimedBan(SignalMoves.Left, [new TimeWindow(TimeWindow.Weekdays, 7 * 60, 9 * 60), new TimeWindow(TimeWindow.Weekdays, 16 * 60, 18 * 60)])]);

    private static RoadTile Tile() => new()
    {
        Id = Id,
        Segments =
        [
            new RoadSegment { Class = RoadClass.Road, Width = 6, Points = [0, 400, 0, 80, 400, 0], Attributes = new RoadAttributes(Flags: RoadAttrFlags.YieldAtEnd, EndControl: Stop) },
            new RoadSegment { Class = RoadClass.Road, Width = 6, Points = [80, 400, 0, 160, 400, 0], Attributes = new RoadAttributes(StartControl: Lights) },
            new RoadSegment { Class = RoadClass.Road, Width = 6, Points = [160, 400, 0, 200, 400, 0] },
        ],
    };

    private static byte[] Encoded(RoadTile tile)
    {
        using var ms = new MemoryStream();
        RoadCodec.Encode(tile, ms);
        return ms.ToArray();
    }

    private static RoadTile Decoded(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        return RoadCodec.Decode(ms);
    }

    private static int Tag(byte[] bytes, string tag)
    {
        var t = System.Text.Encoding.ASCII.GetBytes(tag);
        for (int i = bytes.Length - 4; i >= 0; i--)
            if (bytes.AsSpan(i, 4).SequenceEqual(t)) return i;
        return -1;
    }

    /// <summary>A section's bytes: its tag, length and body.</summary>
    private static byte[] Section(byte[] bytes, string tag)
    {
        int at = Tag(bytes, tag);
        return bytes.AsSpan(at, 8 + (int)BitConverter.ToUInt32(bytes, at + 4)).ToArray();
    }

    [Fact]
    public void Controls_round_trip_on_their_segment_ends()
    {
        var back = Decoded(Encoded(Tile()));
        Assert.Equal(3, back.Segments.Count);
        Assert.Null(back.Segments[0].Attributes.StartControl);
        Assert.Equal(Stop, back.Segments[0].Attributes.EndControl);
        Assert.Equal(Lights, back.Segments[1].Attributes.StartControl);
        Assert.Null(back.Segments[1].Attributes.EndControl);
        Assert.Null(back.Segments[2].Attributes.StartControl);
        Assert.True(back.Segments[0].Attributes.Has(RoadAttrFlags.YieldAtEnd));
        // encoding again gives the same bytes
        Assert.Equal(Encoded(Tile()), Encoded(back));
    }

    [Fact]
    public void A_tile_without_controls_writes_no_section_and_the_same_bytes_as_before()
    {
        var plain = new RoadTile { Id = Id, Segments = [.. Tile().Segments.Select(s => new RoadSegment { Class = s.Class, Width = s.Width, Points = s.Points, Attributes = s.Attributes with { StartControl = null, EndControl = null } })] };
        var bytes = Encoded(plain);
        Assert.Equal(-1, Tag(bytes, "JCTL"));
        // the controls ride beside the attribute records: the ATR2 palette is the one the plain tile writes
        var with = Encoded(Tile());
        Assert.True(Tag(with, "JCTL") > 0);
        Assert.Equal(Section(bytes, "ATR2"), Section(with, "ATR2"));
    }

    [Fact]
    public void A_newer_section_version_is_skipped_and_the_rest_reads()
    {
        var bytes = Encoded(Tile());
        bytes[Tag(bytes, "JCTL") + 8] = RoadEndControl.SectionVersion + 1;
        var back = Decoded(bytes);
        Assert.Equal(3, back.Segments.Count);
        Assert.All(back.Segments, s => Assert.Null(s.Attributes.EndControl ?? s.Attributes.StartControl));
        Assert.True(back.Segments[0].Attributes.Has(RoadAttrFlags.YieldAtEnd));   // an old reader still yields there
    }

    [Fact]
    public void A_cut_piece_keeps_only_the_ends_it_keeps()
    {
        var a = new RoadAttributes(Flags: RoadAttrFlags.YieldAtStart | RoadAttrFlags.YieldAtEnd | RoadAttrFlags.Urban, StartControl: Lights, EndControl: Stop);
        var first = a.Cut(keepsStart: true, keepsEnd: false);
        Assert.Equal(Lights, first.StartControl);
        Assert.Null(first.EndControl);
        Assert.Equal(RoadAttrFlags.YieldAtStart | RoadAttrFlags.Urban, first.Flags);
        var middle = a.Cut(false, false);
        Assert.Null(middle.StartControl ?? middle.EndControl);
        Assert.Equal(RoadAttrFlags.Urban, middle.Flags);
        Assert.Equal(a, a.Cut(true, true));
    }

    [Theory]
    // 2027-07-12 is a Monday
    [InlineData("2027-07-12 07:00", true)]
    [InlineData("2027-07-12 08:59", true)]
    [InlineData("2027-07-12 09:00", false)]
    [InlineData("2027-07-12 06:59", false)]
    [InlineData("2027-07-12 17:30", true)]
    [InlineData("2027-07-17 08:00", false)]   // Saturday
    [InlineData("2027-07-16 08:00", true)]    // Friday
    public void A_timed_ban_holds_in_its_windows_by_local_time(string local, bool banned)
    {
        var at = DateTime.Parse(local, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(banned ? SignalMoves.Left : SignalMoves.None, Lights.BannedAt(at));
    }

    [Theory]
    [InlineData("2027-07-16 23:30", true)]    // Friday night
    [InlineData("2027-07-17 04:59", true)]    // Saturday morning, from Friday's window
    [InlineData("2027-07-17 05:00", false)]
    [InlineData("2027-07-12 03:00", false)]   // Monday morning: Sunday is not named
    [InlineData("2027-07-13 03:00", true)]    // Tuesday morning, from Monday's window
    public void A_window_past_midnight_runs_into_the_next_day(string local, bool inside)
    {
        var w = new TimeWindow(TimeWindow.Weekdays, 22 * 60, 5 * 60);
        Assert.Equal(inside, w.Contains(DateTime.Parse(local, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Controls_with_equal_bans_are_equal()
    {
        var a = Lights with { Bans = [new TimedBan(SignalMoves.Left, [new TimeWindow(TimeWindow.Weekdays, 420, 540), new TimeWindow(TimeWindow.Weekdays, 960, 1080)])] };
        Assert.Equal(Lights, a);
        Assert.Equal(Lights.GetHashCode(), a.GetHashCode());
        Assert.NotEqual(Lights, a with { Flags = ArmFlags.None });
    }
    [Theory]
    // London's conditions, as the region file writes them (";" as ","), and their windows
    [InlineData("Mo-Fr 07:00-9:00,15:00-18:00", "1F 420-540 1F 900-1080")]
    [InlineData("Mo-Fr 07:00-18:00", "1F 420-1080")]
    [InlineData("Mo,We 07:00-09:00", "05 420-540")]
    [InlineData("Mo-Fr 07:00-09:00, Sa 10:00-12:00", "1F 420-540 20 600-720")]
    [InlineData("Fr-Mo 22:00-02:00", "71 1320-120")]
    [InlineData("07:00-19:00", "7F 420-1140")]
    [InlineData("Su 00:00-24:00", "40 0-0")]
    public void Opening_hours_subset(string text, string expected)
    {
        var w = OpeningHours.Parse(text)!;
        Assert.Equal(expected, string.Join(" ", w.Select(x => $"{x.Days:X2} {x.From}-{x.To}")));
    }

    [Theory]
    [InlineData("PH off")]
    [InlineData("Mo-Fr sunrise-sunset")]
    [InlineData("Jan-Mar Mo 07:00-09:00")]
    [InlineData("Mo-Fr")]
    [InlineData("7-9")]
    [InlineData("")]
    public void Opening_hours_outside_the_subset_give_null(string text) => Assert.Null(OpeningHours.Parse(text));

    [Fact]
    public void A_whole_day_window_holds_all_day()
    {
        var w = OpeningHours.Parse("Su 00:00-24:00")![0];
        Assert.True(w.Contains(new DateTime(2027, 7, 18, 0, 0, 0)));   // a Sunday
        Assert.True(w.Contains(new DateTime(2027, 7, 18, 23, 59, 0)));
        Assert.False(w.Contains(new DateTime(2027, 7, 19, 12, 0, 0)));
    }
}
