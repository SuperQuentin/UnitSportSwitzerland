using UnitSport.Core;

namespace UnitSport.Adventure.Story;

/// <summary>
/// The story runtime (#2445): the next point on the map, the compass and the tracker, the story steps this player plays
/// (through <see cref="StoryHooks"/>); offline this client plays the server's part (its starts, areas and credit).
/// </summary>
internal static class StoryClient
{
    public static void Start(ClientContext w, AdventureService adventure)
    {
        var story = StoryService.Create(adventure, server: false, networked: w.Networked);
        story.Toast = w.Toast;
        story.NameOf = _ => GameSettings.Current.PlayerName;
        story.HourAt = World.WorldClock.LocalHourAt;
        story.RideOf = _ => w.Player() is { } me ? StoryRides.Of(me, _ => null) : null;
        story.OverGround = _ => w.Player() is { } me && w.GroundAt(me.GlobalPosition) is { } ground ? me.GlobalPosition.Y - ground : null;
        story.OnMap = w.InRegion;
        StoryMapOverlay.Register(story);
        // phasing (#2483): the story actors the server sent this player, as figures and props
        w.Add(new StoryActors(w.Player, () => w.Origin, w.GroundAt));
        // the dialogue (#2564): the talks and choices of the attempt, and the host's for whoever helps it
        w.Add(new StoryDialogue(w.ActivePlayer, w.BodyOf)
        {
            Toast = w.Toast,
        });
        // the cutscenes (#2622): the view, the controls and the HUD are its own while one plays, and given back by it
        w.Add(new StoryCutscenePlayer(new StoryCutscenePlayer.World
        {
            Me = w.Player,
            Body = w.BodyOf,
            Origin = () => w.Origin,
            Ground = w.GroundAt,
            Loaded = at => w.Earth != null ? w.EarthIdle() : w.Chunks.SettledNear(at, 2) && w.Chunks.CompleteNear(at, 2),
            Here = at => w.Earth != null ? w.Earth.Idle : w.Chunks.SettledNear(at, 2) && w.Chunks.CompleteNear(at, 2),
            Status = () => w.EarthStatus() ?? "",
            AddAnchor = n => w.Ground?.AddAnchor(n),
            RemoveAnchor = n => w.Ground?.RemoveAnchor(n),
            Home = () => w.ActivePlayer() is { } me ? me.Camera : w.Spectator,
            Toast = w.Toast,
        }));
        // the call after a mission (#2662) rings on the invites' card, which offline has no other use
        if (w.World.GetNodeOrNull(Net.InviteService.NodeName) == null) w.Add(Net.InviteService.CreateClient());
        w.Add(new StoryPhone { Toast = w.Toast });
        w.Add(new StoryRopeLine(w.Player, w.BodyOf) { Name = "StoryRope" });
        w.Add(StoryCheck.Requested, () => new StoryCheck(w.Items, w.Player, () => w.Earth != null ? w.EarthIdle() : w.Chunks.Settled, () => w.Earth != null ? w.EarthStatus() : ""));
        w.Add(StoryNetProbe.Role != null, () => new StoryNetProbe(w.Items));
    }
}
