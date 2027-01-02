using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// The stolen memories coming home (#3150): gold sparks that leave one point from <c>from</c> on, turn about and go into another.
/// </summary>
public sealed partial class Memories : Node3D, IFilmPiece
{
    private const int Count = 90;
    private const float Flight = 1.3f;

    private readonly Vector3 _a, _b;
    private readonly double _from, _spread;
    private readonly MultiMesh _multi;

    public Func<Vector3, float>? Floor { set { } }

    public Memories(Vector3 a, Vector3 b, double from, double spread = 1.0)
    {
        (_a, _b, _from, _spread) = (a, b, from, spread);
        _multi = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, InstanceCount = Count, VisibleInstanceCount = 0,
            Mesh = new BoxMesh { Size = new Vector3(0.05f, 0.05f, 0.008f) },
        };
        AddChild(new MultiMeshInstance3D
        {
            Multimesh = _multi, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = new Aabb(Vector3.One * -20f, Vector3.One * 40f),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color("ffd98a"), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
        });
    }

    public void Show(double t)
    {
        int n = 0;
        for (int i = 0; i < Count; i++)
        {
            float u = (float)(t - _from - _spread * FilmMesh.Noise(i)) / Flight;
            if (u <= 0f || u >= 1f) continue;
            float e = u * u * (3f - 2f * u), wide = Mathf.Sin(u * Mathf.Pi) * (0.35f + 0.6f * FilmMesh.Noise(i + 300));
            float turn = FilmMesh.Noise(i + 600) * Mathf.Tau + u * 5f, size = 0.5f + FilmMesh.Noise(i + 900);
            var at = _a.Lerp(_b, e) + new Vector3(Mathf.Cos(turn), Mathf.Sin(turn), Mathf.Sin(turn * 0.7f)) * wide;
            _multi.SetInstanceTransform(n++, new Transform3D(Basis.FromEuler(new Vector3(turn, turn * 1.3f, 0f)).Scaled(Vector3.One * size), at));
        }
        _multi.VisibleInstanceCount = n;
    }
}
