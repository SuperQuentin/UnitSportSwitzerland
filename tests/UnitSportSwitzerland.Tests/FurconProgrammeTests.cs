using UnitSport.Core;
using UnitSport.Occasions.Festivals;
using UnitSport.Occasions.Festivals.Furcon;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// The furry convention's shell (#2342, <c>docs/notes/occasions/festival-furcon.md</c>): its dates, its def, the programme table and the
/// pure now / next the server, the Journal, the HUD and the bots share, the Halloween editions, and the site's places.
/// </summary>
public class FurconProgrammeTests
{
    [Fact]
    public void The_table_is_sound()
    {
        Assert.Empty(FurconProgramme.Problems());
        foreach (string activity in FurconActivity.All)
            Assert.Contains(FurconProgramme.Items, i => i.Activity == activity);
        for (int day = 1; day <= FurconProgramme.Days; day++)
        {
            Assert.NotEmpty(FurconProgramme.Day(day, false));
            Assert.NotEmpty(FurconProgramme.Day(day, true));
        }
        Assert.Empty(FurconProgramme.Day(0, false));
        Assert.Empty(FurconProgramme.Day(6, true));
    }

    [Theory]
    // the fourth Wednesday of October and four days on: 2026 runs over Halloween's last four days, 2027 over all five
    [InlineData(2026, "2026-10-28", "2026-11-01")]
    [InlineData(2027, "2027-10-27", "2027-10-31")]
    [InlineData(2028, "2028-10-25", "2028-10-29")]
    public void The_dates_are_the_fourth_Wednesday_of_October_to_the_Sunday(int year, string from, string to)
    {
        var span = FestivalCalendar.SpanOf(FestivalCatalog.FurconSchedule[0].From, FestivalCatalog.FurconSchedule[0].To, year);
        Assert.NotNull(span);
        Assert.Equal(DateOnly.Parse(from), span!.Value.Start);
        Assert.Equal(DateOnly.Parse(to), span.Value.End);
        Assert.Equal(DayOfWeek.Wednesday, span.Value.Start.DayOfWeek);
        Assert.Equal(FurconProgramme.Days, span.Value.Length);
        // Halloween (09-01 .. 10-31) always covers at least the first three days: the editions have a stage
        Assert.True(span.Value.Start.AddDays(2) <= new DateOnly(year, 10, 31));
    }

    [Fact]
    public void The_def_is_sound_and_never_moves_to_another_town()
    {
        var def = FestivalCatalog.Get(FestivalCatalog.FurconId);
        Assert.NotNull(def);
        Assert.Empty(def!.Problems());
        Assert.Equal(FurconBrand.Name, def.Title);
        Assert.Equal(FurconProgramme.Days, def.Length);
        Assert.False(def.Relocates);
        Assert.Equal(ClosingShow.None, def.Show);
        // the site row is the hotel's point (the plan's LV95 notation 2658804.5 / 1176024.4)
        var site = def.Sites[0];
        Assert.InRange(site.E, 2658803.5, 2658805.5);
        Assert.InRange(site.N, 1176023.4, 1176025.4);
        Assert.Equal(FurconPlaces.RadiusM, site.RadiusM);
        // a region without Reuti does not hold it; one with it does
        Assert.Null(FestivalSites.Resolve(def, (_, _) => false, [new TownRef("Bulle", 2571000, 1163000, 5000)]));
        var held = FestivalSites.Resolve(def, (e, n) => Math.Abs(e - site.E) < 1000 && Math.Abs(n - site.N) < 1000, []);
        Assert.NotNull(held);
        Assert.False(held!.Relocated);
        // a day for each of the five, the games stamping the activities open from their day
        Assert.Equal([1, 2, 3, 4, 5], def.Days.Select(d => d.From));
        Assert.True(def.IsOpen(FestivalCatalog.FurconWalkGame, 2) && !def.IsOpen(FestivalCatalog.FurconWalkGame, 1));
        Assert.True(def.IsOpen(FestivalCatalog.FurconContestGame, 4) && !def.IsOpen(FestivalCatalog.FurconContestGame, 3));
    }

    [Fact]
    public void Now_puts_the_latest_begun_first_and_next_is_the_next_to_begin()
    {
        // Thursday 10:45: the walk, over the two all-day lounges; lunch next
        var now = FurconProgramme.Now(2, 10.75, false);
        Assert.Equal(FurconActivity.Walk, now[0].Activity);
        Assert.Contains(now, i => i.Activity == FurconActivity.LoungeHotel);
        Assert.Contains(now, i => i.Activity == FurconActivity.LoungeHostel);
        Assert.Equal(FurconActivity.Lunch, FurconProgramme.Next(2, 10.75, false)?.Activity);
        // an item ends at its To: 12:00 is lunch, the walk is over
        Assert.DoesNotContain(FurconProgramme.Now(2, 12, false), i => i.Activity == FurconActivity.Walk);
        Assert.Equal(FurconActivity.Lunch, FurconProgramme.Now(2, 12, false)[0].Activity);
        // before breakfast nothing runs, breakfast is next
        Assert.Empty(FurconProgramme.Now(2, 6.5, false));
        Assert.Equal(FurconActivity.Breakfast, FurconProgramme.Next(2, 6.5, false)?.Activity);
    }

    [Fact]
    public void A_party_runs_on_past_midnight_into_the_next_day()
    {
        // Thursday's dance party 21:00 to 02:00: at 01:00 on Friday it still runs; at 02:00 it is over
        Assert.Equal(FurconActivity.Party, FurconProgramme.Now(3, 1.0, false).Single().Activity);
        Assert.Empty(FurconProgramme.Now(3, 2.0, false));
        // Saturday's end party runs to 03:00 on Sunday
        Assert.Equal(FurconActivity.EndParty, FurconProgramme.Now(5, 2.5, true).Single().Activity);
    }

    [Fact]
    public void Next_crosses_into_tomorrow_and_ends_after_the_farewell()
    {
        var next = FurconProgramme.Next(1, 23.9, false);
        Assert.Equal(2, next?.Day);
        Assert.Equal(FurconActivity.Breakfast, next?.Activity);
        Assert.Null(FurconProgramme.Next(5, 11.5, false));
        Assert.Null(FurconProgramme.Next(6, 0, false));
        // the day before the convention: its first item
        Assert.Equal((1, 12.0), (FurconProgramme.Next(0, 12, false)!.Day, FurconProgramme.Next(0, 12, false)!.From));
    }

    [Fact]
    public void The_Halloween_editions_replace_their_plain_rows_only_while_Halloween_runs()
    {
        var plain = FurconProgramme.Now(3, 22, false);
        var spooky = FurconProgramme.Now(3, 22, true);
        Assert.Contains(plain, i => i.Title == "Night walk with torches");
        Assert.DoesNotContain(plain, i => i.Edition != null);
        Assert.Contains(spooky, i => i.Title == "Spooky lantern walk");
        Assert.DoesNotContain(spooky, i => i.Title == "Night walk with torches");
        // in either edition no activity runs twice at once
        for (int day = 1; day <= FurconProgramme.Days; day++)
            foreach (bool h in new[] { false, true })
                foreach (var item in FurconProgramme.Day(day, h))
                    Assert.Single(FurconProgramme.Day(day, h), o => o.Activity == item.Activity && o.From == item.From);
        // the costume ball on the Saturday, the pumpkin soup at dinner
        Assert.Contains(FurconProgramme.Day(4, true), i => i.Title.Contains("Costume ball"));
        Assert.Contains(FurconProgramme.Day(1, true), i => i.Title.Contains("pumpkin soup"));
        Assert.DoesNotContain(FurconProgramme.Day(4, false), i => i.Title.Contains("Costume ball"));
    }

    [Fact]
    public void Keys_and_clock_text_are_stable()
    {
        var walk = FurconProgramme.Items.First(i => i.Activity == FurconActivity.Walk);
        Assert.Equal("2:walk:10.5", walk.Key);
        Assert.Same(walk, FurconProgramme.ByKey(walk.Key));
        Assert.Equal("10:30-12:00", walk.Hours);
        Assert.Equal("02:00", ProgrammeItem.Clock(26));
        Assert.Equal("21:45", ProgrammeItem.Clock(21.75));
    }

    [Fact]
    public void Every_place_has_a_title_and_a_default_spot_round_the_site()
    {
        var site = GlobalPos.FromLv95(2658804.5, 1176024.4, 1061);
        var spots = FurconPlaces.Defaults(site);
        foreach (string place in FurconPlace.All)
        {
            Assert.True(spots.ContainsKey(place), place);
            Assert.False(FurconPlace.Title(place).Contains('-'), place);   // a title, not the id
        }
        // the rooms stand at their building's point until the interiors place them
        Assert.True(spots[FurconPlace.Ballroom].At.HorizontalDistanceTo(site) < 0.01);
        Assert.InRange(spots[FurconPlace.HostelCommon].At.HorizontalDistanceTo(site), 89, 92);
        // a meal is announced in both houses, and the canteen is the hostel's, not a second dining hall of the hotel
        var lunch = FurconProgramme.Items.First(i => i.Activity == FurconActivity.Lunch);
        Assert.Equal("dining room and hostel canteen", lunch.Where);
        Assert.Equal("ballroom", FurconProgramme.Items.First(i => i.Activity == FurconActivity.Party).Where);
        Assert.Contains(FurconPlace.HostelCanteen, FurconPlace.InHostel);
        Assert.Empty(FurconPlace.InHotel.Intersect(FurconPlace.InHostel));
        Assert.Contains(FurconPlace.HostelCanteen, MeetRules.Places);
        Assert.True(FurconPlace.Indoor(FurconPlace.Dining) && !FurconPlace.Indoor(FurconPlace.Pool));
        // the station square between the hotel and the cable car, the village shop (its OSM way) 266 m east-south-east
        Assert.InRange(FurconPlaces.SquareOf(site).HorizontalDistanceTo(site), 49, 52);
        Assert.InRange(spots[FurconPlace.Village].At.HorizontalDistanceTo(site), 255, 275);
        // the hostel's point from its own lat/lon row agrees with the offset (within a metre)
        var (he, hn) = FurconPlaces.HostelLv95;
        Assert.True(FurconPlaces.HostelOf(site).HorizontalDistanceTo(GlobalPos.FromLv95(he, hn, 1061)) < 1.0);
    }

    [Fact]
    public void The_square_the_scenarios_start_on_is_clear_of_the_stations_shell()
    {
        // the cable car's station is a shell on the real tiles (a playtest started inside it): the real scenarios stand on the
        // square, in the open, tens of metres from it and between it and the hotel; checked on the real tiles at 2658854,1176029
        var site = GlobalPos.FromLv95(2658804.5, 1176024.4, 1061);
        var square = FurconPlaces.SquareOf(site);
        var station = FurconPlaces.StationOf(site);
        Assert.InRange(square.HorizontalDistanceTo(station), 35, 60);
        Assert.True(square.HorizontalDistanceTo(site) < station.HorizontalDistanceTo(site));
        // and inside the flag ring (10 m), so the arch and the flags are all round the start
        foreach (var flag in FurconPlaces.FlagsOf(site)) Assert.True(flag.HorizontalDistanceTo(square) > 9);
    }

    [Fact]
    public void The_flags_ring_the_square_and_leave_the_way_through_open()
    {
        var site = GlobalPos.FromLv95(2658804.5, 1176024.4, 1061);
        var square = FurconPlaces.SquareOf(site);
        var flags = FurconPlaces.FlagsOf(site).ToList();
        Assert.Equal(FurconPlaces.Flags, flags.Count);
        foreach (var f in flags)
        {
            Assert.InRange(f.HorizontalDistanceTo(square), FurconPlaces.FlagRingM - 0.1, FurconPlaces.FlagRingM + 0.1);
            var (_, north, _) = square.OffsetTo(f);
            Assert.True(Math.Abs(north) > 3, "no flag stands in the way through, east or west of the middle");
        }
        var (arch, _) = FurconPlaces.ArchOf(site);
        Assert.InRange(arch.HorizontalDistanceTo(square), 7.9, 8.1);
    }
}
