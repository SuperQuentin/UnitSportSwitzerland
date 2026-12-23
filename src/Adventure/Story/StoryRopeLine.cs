using Godot;
using UnitSport.Adventure.Together;
using UnitSport.Player;

namespace UnitSport.Adventure.Story;

/// <summary>
/// The guide's rope as this client draws it (#2662): from the harness of the attempt's host to the cast member's, while the
/// step has it (<see cref="StoryService.Rope"/>). The players' own rope model (<see cref="RopeNode"/>), moved each frame.
/// </summary>
public sealed partial class StoryRopeLine(Func<FootPlayer?> me, Func<long, FootPlayer?> body) : Node3D
{
    private RopeNode? _rope;

    public StoryRopeLine() : this(() => null, _ => null) { }

    /// <summary>The rope is on the screen now (checks).</summary>
    public bool Drawn => _rope is { Visible: true };

    public override void _Process(double delta)
    {
        if (StoryService.Instance?.Rope is not { } r || Ends(r.Host, r.Cast) is not ({ Visible: true } host, { Visible: true } guide))
        {
            if (_rope is { Visible: true }) _rope.Visible = false;
            return;
        }
        if (_rope == null) AddChild(_rope = new RopeNode { Name = "Rope" });
        if (r.Host == 0) StoryService.Instance!.GuideAway = host.GlobalPosition.DistanceTo(guide.GlobalPosition);
        var up = Vector3.Up * TogetherService.HarnessHeight;
        _rope.Place(host.GlobalPosition + up, guide.GlobalPosition + up, LinkBook.RopeLength);
    }

    /// <summary>The host's body and the guide's; in a cutscene the figures that stand for them there, the host the first of the players.</summary>
    private (Node3D?, Node3D?) Ends(long host, string cast) =>
        StoryCutscenePlayer.Instance is { Now: StoryCutscenePlayer.Phase.Playing } film
            ? (film.On(StoryCutscene.You), film.On(cast))
            : (host == 0 ? me() : body(host), StoryActors.Instance?.Undirected(cast));
}
