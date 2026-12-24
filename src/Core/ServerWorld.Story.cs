using UnitSport.Adventure.Story;

namespace UnitSport.Core;

public partial class ServerWorld
{
    /// <summary>
    /// The story runtime (#2445): every adventuring peer's next point, its story missions and the co-op credit, kept here
    /// (<c>--story off</c> turns it off; on by default everywhere).
    /// </summary>
    private void AddStory(Adventure.AdventureService adventure)
    {
        var story = StoryService.Create(adventure, server: true, networked: true);
        if (_chat is { } chat) story.NameOf = chat.NameOfPeer;
        var parties = _parties;
        story.PartyOf = peer => parties?.Of(peer)?.Members;
        story.HourAt = World.WorldClock.LocalHourAt;
        story.RideOf = peer => _players?.GetNodeOrNull<Player.FootPlayer>(peer.ToString()) is { } body
            ? StoryRides.Of(body, host => _players.GetNodeOrNull<Player.FootPlayer>(host.ToString())) : null;
        story.OverGround = peer => _players?.GetNodeOrNull<Player.FootPlayer>(peer.ToString()) is { } body
            && Ground is { } ground && ground.TryGetHeight(body.GlobalPosition, out float h) ? body.GlobalPosition.Y - h : null;
        story.OnMap = InRegion;
    }
}
