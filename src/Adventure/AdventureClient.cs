using UnitSport.Core;

namespace UnitSport.Adventure;

/// <summary>
/// The Adventure layer (#1223) on the client, started from here and not from <see cref="ClientWorld"/> (#2812): the server
/// keeps this player's progress and quests, offline this client does. Then every area that lives on it, in the order they
/// need each other; a new one is a line here and a file beside its own code.
/// </summary>
internal static class AdventureClient
{
    public static void Start(ClientContext w)
    {
        if (Story.StoryCheck.Requested) Story.StoryCheck.Wipe();   // before the service loads it
        var adventure = AdventureService.Create(w.World, server: false, networked: w.Networked);
        adventure.GiveItems = w.Items.Give;
        adventure.Pack = w.Items.Inventory;
        adventure.NameOf = _ => GameSettings.Current.PlayerName;
        adventure.PositionOf = _ => w.Player() is { } me ? me.Global : null;
        // the Journal's Quests tab, the tracked quest on the HUD and the quest toasts
        w.Add(new Ui.QuestTracker(() => w.Player() is { } me ? new Ui.QuestTracker.FootPlayerView(me.Global, me.WorldVelocity.Length()) : null));
        w.Add(new Ui.QuestToasts());
        w.Add(AdventureCheck.Requested, () => new AdventureCheck(w.Items, w.Player));
        w.Add(AdventureNetProbe.Role != null, () => new AdventureNetProbe(w.Items));

        Places.PlacesClient.Start(w, adventure);
        Rewards.RewardsClient.Start(w, adventure);
        Occasions.Festivals.FestivalsClient.Start(w, adventure);
        Navigation.NavigationClient.Start(w, adventure);
        Together.TogetherClient.Start(w, adventure);
        Alcohol.AlcoholClient.Start(w, adventure);
        Errands.ErrandsClient.Start(w, adventure);
        Story.StoryClient.Start(w, adventure);
    }
}
