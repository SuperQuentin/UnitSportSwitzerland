using System;
using UnitSport.Adventure.Errands;
using UnitSport.Adventure.Rewards;

namespace UnitSport.Adventure.Story;

// Plain C#, no Godot: linked into the unit tests (docs/notes/adventure/story-runtime.md).

// ---- the story's events, raised by StoryService on the server (offline the client playing its part) ----------

/// <summary>A talk with a cast member ended (#2445): raised when the owner's dialogue (step 3; a stub until then) says it is done.</summary>
public sealed record Talked(long Peer, string Key, string Cast, string Scene) : AdventureEvent(Peer, Key);

/// <summary>A cutscene ended for every player of the attempt (each one watched or skipped it; step 4 plays it, a stub until then).</summary>
public sealed record CutsceneDone(long Peer, string Key, string Cutscene) : AdventureEvent(Peer, Key);

/// <summary>The host chose an option (#2445): the flag is set in the attempt before this is raised.</summary>
public sealed record Chose(long Peer, string Key, string Flag, string Option) : AdventureEvent(Peer, Key);

/// <summary>A player rode a vehicle of a kind (to a target, when the step names one), seen by the story's 2 Hz check.</summary>
public sealed record Rode(long Peer, string Key, string Kind, string? TargetId) : AdventureEvent(Peer, Key);

/// <summary>A player of the attempt took an old photo again (#2639): judged by the server from where the body stands.</summary>
public sealed record Rephotographed(long Peer, string Key, string Photo) : AdventureEvent(Peer, Key);

// ---- the story's steps: seams the later steps of #2393 fill ------------------------------------------------------

/// <summary>
/// Talk to a cast member (#2445): the written scene <see cref="Scene"/> (<see cref="StoryScenes"/>, #2564). The owner's client
/// plays it through <c>StoryHooks.Talk</c> (the dialogue, <c>StoryDialogue</c>) once it stands within <see cref="At"/> when
/// given, and tells the server, which follows it, checks its choices and raises <see cref="Talked"/> at its end. The host's
/// talk: a helper watches it.
/// </summary>
public sealed record TalkStep(string Cast, string Scene = "") : Step
{
    /// <summary>Where the talk happens: the server refuses it farther than this target's radius (and its slack). Null: anywhere.</summary>
    public TargetRef? At { get; init; }
    public override TargetRef? Target => At;
    public override string? Plan => StoryMission.Plan;
    public override bool Matches(AdventureEvent e) => e is Talked t && t.Cast == Cast && t.Scene == Scene;
    public override string Describe() => Describe(null);
    protected override string Describe(Func<string, string?>? flag) => $"Talk to {StoryRules.CastName(Cast, flag)}";
}

/// <summary>
/// Watch a cutscene (#2445). It starts together for everyone in the attempt (<c>StoryHooks.Cutscene</c>: the player of
/// step 4; a stub that ends at once until then); each player may skip on their own, and the mission goes on when the last
/// one is done or has skipped (<see cref="CutsceneDone"/>).
/// </summary>
public sealed record CutsceneStep(string Cutscene) : Step
{
    public override string? Plan => StoryMission.Plan;
    public override bool Matches(AdventureEvent e) => e is CutsceneDone c && c.Cutscene == Cutscene;
    public override string Describe() => "Watch";
}

/// <summary>
/// A choice (#2445): one of <see cref="Options"/> sets <see cref="Flag"/>, for the attempt first and the player's own flags
/// when the mission is counted (plan 3.4: the host's choice; a helper's own flag only if it counts the mission). The owner's
/// client asks through <c>StoryHooks.Choice</c>: the dialogue shows it as a question of one beat (<see cref="StoryScenes.Of"/>);
/// with no dialogue a stub picks <see cref="Default"/>. A choice inside a conversation is a scene's own question instead.
/// </summary>
public sealed record ChoiceStep(string Flag, string[] Options) : Step
{
    /// <summary>The option a stub (and a lapsed question) picks: the first one unless set.</summary>
    public string? Default { get; init; }
    /// <summary>The question, for the tracker and the dialogue.</summary>
    public string Prompt { get; init; } = "";
    /// <summary>Who asks it (a cast id, <see cref="StoryScene.You"/> for the newcomer's own thought); empty: a caption.</summary>
    public string Cast { get; init; } = "";
    /// <summary>What each option says on its button, in their order; one missing shows its value with a capital.</summary>
    public string[] Labels { get; init; } = [];
    public string Label(int i) => i < Labels.Length ? Labels[i] : Options[i].Length > 0 ? char.ToUpperInvariant(Options[i][0]) + Options[i][1..] : "";
    public string Picked => Default ?? Options[0];
    public override string? Plan => StoryMission.Plan;
    public override bool Matches(AdventureEvent e) => e is Chose c && c.Flag == Flag && Array.IndexOf(Options, c.Option) >= 0;
    public override string Describe() => Prompt.Length > 0 ? Prompt : "Decide";
}

/// <summary>
/// Ride a vehicle of a kind (#2445): <see cref="Kind"/> a category (<c>train</c>, <c>cablecar</c>, <c>car</c>, <c>plane</c>,
/// <c>heli</c>, <c>boat</c>, <c>bike</c>, <c>ski</c>, <c>air</c>, <c>machine</c>, <c>shuttle</c>, <c>ufo</c>, <c>pigeon</c>)
/// or a ride's own name (<c>A320</c>), aboard as driver or passenger (<see cref="StoryRules.RideMatches"/>), into
/// <see cref="At"/> when given. Advances on <see cref="Rode"/>, which the story's 2 Hz check raises.
/// </summary>
public sealed record RideStep(string Kind) : Step
{
    public TargetRef? At { get; init; }
    public override TargetRef? Target => At;
    public override string? Plan => StoryMission.Plan;
    public override bool Matches(AdventureEvent e) => e is Rode r && StoryRules.RideMatches(Kind, r.Kind) && (At == null || r.TargetId == At.Id);
    public override string Describe() => At is AreaTarget a ? $"Take the {StoryRules.RideName(Kind)} to {a.Name}" : $"Take the {StoryRules.RideName(Kind)}";
}

/// <summary>
/// Bring a story NPC (<see cref="Cast"/>) to an area (#2445): the escorted one walks or rides with the player. Advances on
/// <see cref="Escorted"/> with the entity <c>cast:&lt;id&gt;</c>, raised by the story's 2 Hz check once a player of the
/// attempt is there and the NPC is with them (<c>StoryService.EscortNear</c>, the cast's own position once step 2 places it;
/// until then the NPC is taken to follow).
/// </summary>
public sealed record EscortNpcStep(string Cast, AreaTarget At) : Step
{
    public string Entity => StoryRules.CastEntity(Cast);
    public override TargetRef? Target => At;
    public override string? Plan => StoryMission.Plan;
    public override bool Matches(AdventureEvent e) => e is Escorted s && s.EntityId == Entity && s.TargetId == At.Id;
    public override string Describe() => Describe(null);
    protected override string Describe(Func<string, string?>? flag) => $"Bring {StoryRules.CastName(Cast, flag)} to {At.Name}";
}

/// <summary>
/// Take an old photo again (#2639, step 5 of #2393): stand where it was taken and frame it the same, with the phone's camera
/// (its ghost shows within <see cref="Rephoto.GhostRange"/>). The server judges the shot (<c>StoryService.ServeRephoto</c>)
/// and raises <see cref="Rephotographed"/>; any player of the attempt may take it. The target is where to search
/// (<see cref="OldPhoto.Hunt"/>), as wide as the ghost reaches: the last steps are the ghost's to show.
/// </summary>
public sealed record RephotoStep(OldPhoto Photo) : Step
{
    private readonly AreaTarget _search = new("photo " + Photo.Id, Photo.StandE + Photo.Hunt.East, Photo.StandN + Photo.Hunt.North, Rephoto.GhostRange);
    public override TargetRef? Target => _search;
    public override string? Plan => StoryMission.Plan;
    public override bool Matches(AdventureEvent e) => e is Rephotographed r && r.Photo == Photo.Id;
    public override string Describe() => $"Take the {Photo.Year} photo again: {Photo.Title}";
}
