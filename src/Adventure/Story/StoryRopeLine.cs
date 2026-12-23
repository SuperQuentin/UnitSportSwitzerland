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
        if (StoryService.Instance?.Rope is not { } r || StoryActors.Instance?.Undirected(r.Cast) is not { Visible: true } guide
            || (r.Host == 0 ? me() : body(r.Host)) is not { Visible: true } host)
        {
            if (_rope is { Visible: true }) _rope.Visible = false;
            return;
        }
        if (_rope == null) AddChild(_rope = new RopeNode { Name = "Rope" });
        if (r.Host == 0) StoryService.Instance!.GuideAway = host.GlobalPosition.DistanceTo(guide.GlobalPosition);
        var up = Vector3.Up * TogetherService.HarnessHeight;
        _rope.Place(host.GlobalPosition + up, guide.GlobalPosition + up, LinkBook.RopeLength);
    }
}
