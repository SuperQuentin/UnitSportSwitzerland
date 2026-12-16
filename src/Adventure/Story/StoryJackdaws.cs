using Godot;
using UnitSport.Birds;
using UnitSport.Core;

namespace UnitSport.Adventure.Story;

/// <summary>
/// Five jackdaws pecking at Anna's feet (#2483): the birds system's Western Jackdaw meshes, each a node that pecks (a tilt) and
/// now and then hops a little way with a wing flap, all on the clock (a transform per bird, never a mesh). Drawn only for the
/// player who sees Anna (a child of her node), not in the shared bird simulation.
/// </summary>
public partial class StoryJackdaws : Node3D
{
    private const int Count = 5;
    private readonly Node3D[] _birds = new Node3D[Count];
    private readonly Node3D[] _wings = new Node3D[Count * 2];
    private readonly Vector3[] _home = new Vector3[Count];
    private readonly float[] _phase = new float[Count];
    private readonly float[] _sign = new float[Count * 2];

    private static BirdSpecies? _species;

    public override void _Ready()
    {
        _species ??= Array.Find(BirdCatalog.All, s => s.Name == "Western Jackdaw") ?? BirdCatalog.All[0];
        var parts = BirdMesh.Get(_species);
        for (int i = 0; i < Count; i++)
        {
            float a = 0.9f + i * 0.95f;
            float r = 0.9f + (i * 37 % 5) * 0.18f;
            _home[i] = new Vector3(Mathf.Sin(a) * r, 0, -Mathf.Cos(a) * r - 0.4f);
            _phase[i] = i * 1.37f;
            var bird = new MeshInstance3D { Name = $"Jackdaw{i}", Mesh = parts.Body, MaterialOverride = BirdMesh.Material, Position = _home[i] };
            for (int w = 0; w < 2; w++)
            {
                var mesh = w == 0 ? parts.WingA : parts.WingB;
                // which side a wing ends up on: ask the mesh (as BirdLife does)
                _sign[2 * i + w] = mesh.GetAabb().GetCenter().X >= 0 ? 1f : -1f;
                var wing = new MeshInstance3D { Mesh = mesh, MaterialOverride = BirdMesh.Material, Position = parts.Shoulder, Visible = false };
                bird.AddChild(wing);
                _wings[2 * i + w] = wing;
            }
            AddChild(bird);
            _birds[i] = bird;
        }
        Animate(0);
    }

    public override void _Process(double delta)
    {
        // only near a camera: past 60 m they stand still
        if (GetViewport()?.GetCamera3D() is { } cam && cam.GlobalPosition.DistanceSquaredTo(GlobalPosition) > 60 * 60) return;
        Animate((float)GameClock.Now);
    }

    private void Animate(float t)
    {
        for (int i = 0; i < Count; i++)
        {
            float p = t * 0.7f + _phase[i];
            // a hop every ~6 s: a short arc to the side and back, the wings open
            float cycle = p % 6f;
            float hop = cycle < 0.5f ? Mathf.Sin(cycle / 0.5f * Mathf.Pi) : 0f;
            float side = Mathf.Sin(p * 0.37f) * 0.25f;
            var b = _birds[i];
            b.Position = _home[i] + new Vector3(side, hop * 0.18f, 0);
            // pecking between hops: the body tips forward
            float peck = cycle > 1f ? Mathf.Max(0, Mathf.Sin(p * 5.1f)) * 0.5f : 0f;
            b.Rotation = new Vector3(-peck, i * 1.3f + Mathf.Sin(p * 0.21f) * 0.8f, 0);
            // the wings show only in a hop (a perched bird's are folded into its body, as BirdLife draws it)
            bool open = hop > 0;
            for (int w = 0; w < 2; w++)
            {
                var wing = _wings[2 * i + w];
                if (wing.Visible != open) wing.Visible = open;
                if (open) wing.Rotation = new Vector3(0, 0, _sign[2 * i + w] * 0.9f * hop);
            }
        }
    }
}
