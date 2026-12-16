using UnitSport.Adventure.Story;

namespace UnitSport.Core;

public partial class ClientWorld
{
    /// <summary>
    /// The story runtime (#2445): the next point on the map, the compass and the tracker, the story steps this player plays
    /// (through <see cref="StoryHooks"/>); offline this client plays the server's part (its starts, areas and credit).
    /// </summary>
    private void AddStory(Adventure.AdventureService adventure, Items.ItemController items)
    {
        var story = StoryService.Create(adventure, server: false, networked: Launch.Networked);
        story.Toast = Toast;
        story.NameOf = _ => GameSettings.Current.PlayerName;
        story.HourAt = World.WorldClock.LocalHourAt;
        story.RideOf = _ => LocalPlayer is { } me ? StoryRides.Of(me, _ => null) : null;
        StoryMapOverlay.Register(story);
        if (StoryCheck.Requested) AddChild(new StoryCheck(items, () => LocalPlayer));
        if (StoryNetProbe.Role != null) AddChild(new StoryNetProbe(items));
    }
}
