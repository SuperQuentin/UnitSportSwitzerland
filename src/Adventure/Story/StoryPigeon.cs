using Godot;
using UnitSport.Birds;
using UnitSport.Core;

namespace UnitSport.Adventure.Story;

/// <summary>
/// A town pigeon on foot (#2659), the birds system's own mesh. Whoever moves its node makes it walk: the head goes with the steps
/// (the body tips, a transform), and it pecks when it stands.
/// </summary>
public partial class StoryPigeon : Node3D
{
    private static BirdSpecies? _species;
    private MeshInstance3D _body = null!;
    private Vector3 _was;
    private float _steps;

    public override void _Ready()
    {
        _species ??= Array.Find(BirdCatalog.All, s => s.Name == "Rock Dove") ?? BirdCatalog.All[0];
        AddChild(_body = new MeshInstance3D { Name = "Bird", Mesh = BirdMesh.Get(_species).Body, MaterialOverride = BirdMesh.Material });
        _was = GlobalPosition;
    }

    public override void _Process(double delta)
    {
        var at = GlobalPosition;
        float gone = new Vector2(at.X - _was.X, at.Z - _was.Z).Length();
        _was = at;
        bool walks = gone > 0.0005f && gone < 0.5f;   // farther in a frame: it was put there
        if (walks) _steps += gone / 0.09f;            // a step every nine centimetres
        float tip = walks ? 0.07f * Mathf.Sin(_steps * Mathf.Pi) : -0.45f * Mathf.Max(0, Mathf.Sin((float)GameClock.Now * 4.3f) - 0.4f);
        _body.Rotation = new Vector3(tip, 0, walks ? 0.05f * Mathf.Sin(_steps * Mathf.Pi / 2) : 0);
    }
}
