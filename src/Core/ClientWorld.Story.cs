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
        story.OverGround = _ => LocalPlayer is { } me && Ground is { } ground && ground.TryGetHeight(me.GlobalPosition, out float h) ? me.GlobalPosition.Y - h : null;
        story.OnMap = (e, n) => _earth != null
            ? ServerWorld.InRegion(_earth.Leaves, Terrain.Format.CubeKey.FromEcef(GlobalPos.FromLv95(e, n, 0).ToEcef(), Terrain.Leaves.LeafFrames.LeafLevel))
            : _chunks != null && _chunks.AvailableTiles.Contains(Terrain.Format.TileId.FromLv95(e, n));
        StoryMapOverlay.Register(story);
        // phasing (#2483): the story actors the server sent this player, as figures and props
        AddChild(new StoryActors(() => LocalPlayer, () => _worldOrigin,
            p => Ground is { } ground && ground.TryGetHeight(p, out float h) ? h : null));
        // the dialogue (#2564): the talks and choices of the attempt, and the host's for whoever helps it
        AddChild(new StoryDialogue(() => _onFoot ? LocalPlayer : null, StoryBody)
        {
            Toast = Toast,
        });
        // the cutscenes (#2622): the view, the controls and the HUD are its own while one plays, and given back by it
        AddChild(new StoryCutscenePlayer(new StoryCutscenePlayer.World
        {
            Me = () => LocalPlayer,
            Body = StoryBody,
            Origin = () => _worldOrigin,
            Ground = p => Ground is { } ground && ground.TryGetHeight(p, out float h) ? h : null,
            Loaded = at => _earth != null ? EarthIdle : _chunks!.SettledNear(at, 2) && _chunks.CompleteNear(at, 2),
            AddAnchor = n => Ground?.AddAnchor(n),
            RemoveAnchor = n => Ground?.RemoveAnchor(n),
            Home = () => _onFoot && LocalPlayer is { } me ? me.Camera : _spectator,
            Toast = Toast,
        }));
        // the call after a mission (#2662) rings on the invites' card, which offline has no other use
        if (GetNodeOrNull(Net.InviteService.NodeName) == null) AddChild(Net.InviteService.CreateClient());
        AddChild(new StoryPhone { Toast = Toast });
        AddChild(new StoryRopeLine(() => LocalPlayer, StoryBody) { Name = "StoryRope" });
        if (StoryCheck.Requested) AddChild(new StoryCheck(items, () => LocalPlayer, () => _earth != null ? EarthIdle : _chunks!.Settled, () => _earth != null ? EarthStatus : ""));
        if (StoryNetProbe.Role != null) AddChild(new StoryNetProbe(items));
    }

    /// <summary>A peer's body here, or null.</summary>
    private Player.FootPlayer? StoryBody(long peer) =>
        _players?.GetNodeOrNull<Player.FootPlayer>(peer.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
