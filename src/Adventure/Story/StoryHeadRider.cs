using Godot;
using UnitSport.Avatar;

namespace UnitSport.Adventure.Story;

/// <summary>
/// A rigid part riding a <see cref="SkinnedFigure"/>'s head (#2483: Corinne's police cap): a child of the figure that copies
/// the head's frame (<see cref="SkinnedFigure.HeadPose"/>) each time the figure is posed, so a nod or a turn of the head (a
/// talk's gestures, step 3) carries it. Its part keeps where it was put on the standing head. No mesh is built per pose:
/// only this node's transform moves, and only when the figure's pose count changed.
/// </summary>
public partial class StoryHeadRider : Node3D
{
    private readonly SkinnedFigure? _figure;
    private readonly Transform3D _offset = Transform3D.Identity;
    private int _poses = -1;

    public StoryHeadRider() { }

    /// <summary>
    /// Rides <paramref name="part"/> on <paramref name="figure"/>'s head. The figure must be posed standing now, and the part
    /// placed in the figure's own space as it sits on that standing head.
    /// </summary>
    public StoryHeadRider(SkinnedFigure figure, Node3D part)
    {
        _figure = figure;
        Name = part.Name + "Rider";
        if (figure.HasHead)
        {
            _offset = figure.HeadPose.AffineInverse() * part.Transform;
            part.Transform = Transform3D.Identity;
            Transform = figure.HeadPose * _offset;
            _poses = figure.Poses;
        }
        AddChild(part);
    }

    public override void _Process(double delta)
    {
        if (_figure == null || _figure.Poses == _poses || !_figure.HasHead) return;
        _poses = _figure.Poses;
        Transform = _figure.HeadPose * _offset;
    }
}
