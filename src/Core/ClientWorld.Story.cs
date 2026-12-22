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
        // phasing (#2483): the story actors the server sent this player, as figures and props
        AddChild(new StoryActors(() => LocalPlayer, () => _worldOrigin,
            p => Ground is { } ground && ground.TryGetHeight(p, out float h) ? h : null));
        // the dialogue (#2564): the talks and choices of the attempt, and the host's for whoever helps it
        AddChild(new StoryDialogue(() => _onFoot ? LocalPlayer : null, peer => _players?.GetNodeOrNull<Player.FootPlayer>(peer.ToString(System.Globalization.CultureInfo.InvariantCulture)))
        {
            Toast = Toast,
        });
        if (StoryCheck.Requested) AddChild(new StoryCheck(items, () => LocalPlayer));
        if (StoryNetProbe.Role != null) AddChild(new StoryNetProbe(items));
    }
}
