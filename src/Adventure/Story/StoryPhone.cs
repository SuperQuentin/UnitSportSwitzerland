using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Ui;

namespace UnitSport.Adventure.Story;

/// <summary>
/// The call after a mission (#2662), on the ringing the invites have: the same card and chime, the phone's buzz, F2 or the
/// phone in the hand to answer, Shift+F2 to decline, the ear in VR. Answered, the caller's line is spoken like a line said on
/// the way, taking nothing. Declined or left ringing, the Journal keeps it (<see cref="StoryChain.Journal"/>). It rings once,
/// at a free moment, and starts nothing.
/// </summary>
public sealed partial class StoryPhone : Node
{
    public const string Kind = "storycall";
    private const double RingSeconds = 25, LookEvery = 0.5;

    private StoryCall? _waiting;
    private double _next;

    public StoryPhone() => Name = "StoryPhone";

    /// <summary>Not heard: where the message is.</summary>
    public Action<string>? Toast { get; set; }

    /// <summary>The caller whose call was answered last (checks).</summary>
    public string Answered { get; private set; } = "";

    public override void _Ready()
    {
        StoryHooks.Call = Ring;
        SetProcess(false);
    }

    public override void _ExitTree()
    {
        if (StoryHooks.Call == Ring) StoryHooks.Call = null;
    }

    private void Ring(StoryCall call)
    {
        _waiting = call;
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        double now = GameClock.Now;
        if (now < _next) return;
        _next = now + LookEvery;
        // a mission's last cutscene, a talk or a round first
        if (Permissions.InMatch || StoryCutscenePlayer.Instance is { Active: true } || StoryDialogue.Instance is not { IsOpen: false }) return;
        if (InviteService.Client is not { } invites) return;
        var call = _waiting!;
        _waiting = null;
        SetProcess(false);
        string who = StoryRules.CastName(call.Cast, StoryService.Instance!.MyFlag);
        invites.OfferLocal(Kind, "Phone", $"{char.ToUpperInvariant(who[0])}{who[1..]} is calling", RingSeconds, answered =>
        {
            if (!IsInstanceValid(this)) return;
            // a round began or a friend's talk opened while it rang: answered, and not heard
            if (answered && StoryDialogue.Instance?.OnThePhone(call) == true) Answered = call.Cast;
            else Toast?.Invoke($"The Journal keeps what {who} wanted to say.");
        });
    }
}
