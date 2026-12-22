using UnitSport.Interiors;
using UnitSport.Occasions.Festivals.Furcon;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// The convention's insides (#2342, phase 2): the suit's heat rises and falls by rule, the bar's free drinks (alcohol-free first, one per
/// 20 minutes, never a cocktail for a bot) and the meal windows. Pure rules; the rooms, seats and wire are <c>--furconinside</c> and the net tier's.
/// </summary>
public class FurconInsideTests
{
    private static SuitContext Ctx(bool suit = true, bool onSite = true, bool outdoors = false, bool day = false, bool dancing = false, bool lounge = false, bool fan = false) =>
        new(suit, onSite, outdoors, day, dancing, lounge, fan);

    private static float Run(float heat, SuitContext c, float seconds)
    {
        for (int i = 0; i < seconds; i++) heat = SuitHeatRules.Step(heat, c, 1f);
        return heat;
    }

    [Fact]
    public void The_sun_and_dancing_warm_a_suit_slowly()
    {
        float sun = Run(0f, Ctx(outdoors: true, day: true), 120);
        Assert.InRange(sun, 0.1f, 0.25f);                                   // two minutes of sun: not hot yet
        Assert.True(Run(0f, Ctx(outdoors: true, day: true), 720) >= 0.99f);  // twelve minutes: hot
        Assert.True(Run(0f, Ctx(dancing: true), 300) >= 0.99f);              // five minutes dancing: hot
        // dancing is faster than the sun, and the sun needs daylight
        Assert.True(Run(0f, Ctx(dancing: true), 60) > Run(0f, Ctx(outdoors: true, day: true), 60));
        Assert.True(Run(0.5f, Ctx(outdoors: true, day: false), 60) < 0.5f);
    }

    [Fact]
    public void A_lounge_cools_and_a_fan_cools_fastest()
    {
        float start = 1f;
        float seat = Run(start, Ctx(lounge: true), 60);
        float fan = Run(start, Ctx(lounge: true, fan: true), 60);
        Assert.True(seat < start && fan < seat);
        Assert.True(Run(start, Ctx(lounge: true, fan: true), 40) <= 0.01f, "40 s by a fan from hot to cool");
        Assert.True(SuitHeatRules.IsCool(SuitHeatRules.Tenths(Run(start, Ctx(lounge: true, fan: true), 35))));
        // standing about in the shade barely cools it
        Assert.InRange(Run(0.8f, Ctx(outdoors: true), 60), 0.7f, 0.8f);
    }

    [Fact]
    public void Without_a_suit_or_off_site_it_only_cools_and_stays_in_range()
    {
        Assert.Equal(0f, Run(0.6f, Ctx(suit: false, outdoors: true, day: true), 120));
        Assert.True(Run(0.6f, Ctx(onSite: false, outdoors: true, day: true), 10) < 0.6f);
        Assert.Equal(1f, SuitHeatRules.Step(0.999f, Ctx(dancing: true), 100f));
        Assert.Equal(0f, SuitHeatRules.Step(0.001f, Ctx(lounge: true, fan: true), 100f));
        // dancing wins over a seat in a lounge (a body is not both)
        Assert.True(SuitHeatRules.Step(0.5f, Ctx(dancing: true, lounge: true), 10f) > 0.5f);
    }

    [Theory]
    [InlineData(0f, 0, true)]
    [InlineData(0.24f, 2, true)]
    [InlineData(0.3f, 3, false)]
    [InlineData(0.5f, 5, false)]
    [InlineData(1f, 10, false)]
    public void The_wire_carries_tenths(float heat, int tenths, bool cool)
    {
        Assert.Equal(tenths, SuitHeatRules.Tenths(heat));
        Assert.Equal(cool, SuitHeatRules.IsCool(tenths));
    }

    [Fact]
    public void Daylight_is_eight_to_seven()
    {
        Assert.False(SuitHeatRules.IsDaytime(7.99));
        Assert.True(SuitHeatRules.IsDaytime(8));
        Assert.True(SuitHeatRules.IsDaytime(18.99));
        Assert.False(SuitHeatRules.IsDaytime(19));
    }

    [Fact]
    public void The_menu_lists_the_alcohol_free_drinks_first()
    {
        Assert.Equal(6, DrinkRules.Menu.Length);
        for (int i = 0; i < DrinkRules.Menu.Length; i++)
            Assert.Equal(i >= DrinkRules.FreeCount, DrinkRules.Menu[i].Alcoholic);
        Assert.Equal(3, DrinkRules.Menu.Count(d => !d.Alcoholic));
        Assert.Equal(DrinkRules.Menu.Length, DrinkRules.Menu.Select(d => d.Id).Distinct().Count());
        Assert.Equal("alcohol-free", DrinkRules.Strength(DrinkRules.Menu[0]));
        Assert.Equal("8% alcohol", DrinkRules.Strength(DrinkRules.Menu[3]));
    }

    [Fact]
    public void The_barman_says_when_the_next_drink_is()
    {
        Assert.Contains("evening", DrinkRules.Greeting(open: false, 0, suit: true));
        Assert.Contains("in 20 min", DrinkRules.Greeting(open: true, 1199.5, suit: true));
        Assert.Contains("in 1 min", DrinkRules.WaitLine(0.2));
        Assert.StartsWith("Free", DrinkRules.WaitLine(0));
        Assert.Contains("berry fizz", DrinkRules.Served(1));
    }

    [Fact]
    public void A_drink_is_free_one_per_twenty_minutes_at_the_open_bar()
    {
        double never = double.NegativeInfinity;
        Assert.Null(DrinkRules.Refusal(0, false, true, true, 5000, never));
        Assert.Null(DrinkRules.Refusal(4, false, true, true, 5000, never));   // a cocktail for a player
        Assert.NotNull(DrinkRules.Refusal(0, false, false, true, 5000, never));   // closed
        Assert.NotNull(DrinkRules.Refusal(0, false, true, false, 5000, never));   // away from the counter
        Assert.NotNull(DrinkRules.Refusal(9, false, true, true, 5000, never));    // no such drink
        Assert.NotNull(DrinkRules.Refusal(-1, false, true, true, 5000, never));
        Assert.NotNull(DrinkRules.Refusal(0, false, true, true, 5000 + 1199, 5000));   // 1199 s later: too soon
        Assert.Null(DrinkRules.Refusal(0, false, true, true, 5000 + 1200, 5000));      // 20 minutes: again
        // a bot takes only the alcohol-free ones
        Assert.Null(DrinkRules.Refusal(2, true, true, true, 5000, never));
        Assert.NotNull(DrinkRules.Refusal(3, true, true, true, 5000, never));
    }

    [Fact]
    public void Meal_windows_are_the_dining_rooms_items()
    {
        var day2 = FurconProgramme.Day(2, false);
        var lunch = FurconProgramme.Now(2, 12.5, false);
        Assert.Equal(FurconActivity.Lunch, MealRules.Window(lunch)?.Activity);
        Assert.Null(MealRules.Window(FurconProgramme.Now(2, 11, false)));   // the walk and the lounge are no meal
        Assert.Equal(FurconActivity.Fondue, MealRules.Window(FurconProgramme.Now(2, 19, false))?.Activity);
        Assert.Equal(FurconActivity.Raclette, MealRules.Window(FurconProgramme.Now(4, 19, false))?.Activity);
        Assert.NotEmpty(day2);
        // pumpkin soup at dinner while Halloween runs, not at lunch or the fondue
        var dinner = FurconProgramme.Now(3, 19, true);
        var item = MealRules.Window(dinner)!;
        Assert.Equal(FurconActivity.Dinner, item.Activity);
        Assert.True(MealRules.Soup(item, true));
        Assert.False(MealRules.Soup(item, false));
        Assert.Equal("dinner with pumpkin soup", MealRules.Dish(item, true));
        Assert.False(MealRules.Soup(MealRules.Window(FurconProgramme.Now(2, 19, true))!, true));
        Assert.True(MealRules.IsPotEvening(MealRules.Window(FurconProgramme.Now(2, 19, true))!));
    }

    [Fact]
    public void The_hotels_spots_for_the_stage_and_the_dealers_are_places()
    {
        Assert.Contains(FurconPlace.Stage, FurconPlace.All);
        Assert.Equal(FurconPlace.Stalls, FurconPlace.StallIds.Length);
        Assert.Equal(DenGoods.Stalls.Length, FurconPlace.Stalls);
        Assert.Equal((LodgeDen.Dealers, LodgeDen.Tables), (FurconPlace.Stalls, FurconPlace.Tables));   // what the hall's plan makes room for
        Assert.Equal(FurconPlace.Tables, FurconPlace.TableIds.Length);
        Assert.Equal(FurconPlace.All.Length, FurconPlace.All.Distinct().Count());
        foreach (string id in FurconPlace.StallIds.Concat(FurconPlace.TableIds)) Assert.True(FurconPlace.Indoor(id), id);
        Assert.Equal("dealers' stall 3", FurconPlace.Title(FurconPlace.Stall(2)));
    }
}
