using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// Rain in a <c>box</c> standing on the origin (#3150): streaks falling and small splashes on the ground. Between
/// <see cref="FrozenFrom"/> and <see cref="FrozenTo"/> everything hangs still, the streaks drawn in to drops.
/// </summary>
public sealed partial class Rain : Node3D, IFilmPiece
{
    private static readonly StringName TimeParam = "t", FrozenParam = "frozen";
    private readonly ShaderMaterial _drops, _splashes;

    public double FrozenFrom { get; init; } = double.PositiveInfinity;
    public double FrozenTo { get; init; } = double.PositiveInfinity;

    public Func<Vector3, float>? Floor { set { } }

    public Rain(Vector3 box, int count)
    {
        _drops = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_rain.gdshader") };
        _drops.SetShaderParameter("height", box.Y);
        _splashes = (ShaderMaterial)_drops.Duplicate();
        _splashes.SetShaderParameter("splash", true);
        Many(new QuadMesh { Size = Vector2.One }, count, _drops);
        Many(new QuadMesh { Size = Vector2.One, Orientation = PlaneMesh.OrientationEnum.Y }, count / 4, _splashes);

        void Many(Mesh mesh, int n, Material material)
        {
            var multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = mesh, InstanceCount = n };
            for (int i = 0; i < n; i++)
            {
                float N(int k) => FilmMesh.Noise(i * 5 + k + n);
                multi.SetInstanceTransform(i, new Transform3D(Basis.Identity, new Vector3((N(0) - 0.5f) * box.X, 0f, (N(1) - 0.5f) * box.Z)));
                multi.SetInstanceCustomData(i, new Color(N(2), N(3), N(4), 0f));
            }
            AddChild(new MultiMeshInstance3D
            {
                Multimesh = multi, MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                CustomAabb = new Aabb(new Vector3(-box.X / 2f - 1f, -1f, -box.Z / 2f - 1f), box + new Vector3(2f, 3f, 2f)),
            });
        }
    }

    public void Show(double t)
    {
        // the rain's own clock stands still while it hangs
        double own = t <= FrozenFrom ? t : t < FrozenTo ? FrozenFrom : t - (FrozenTo - FrozenFrom);
        float frozen = t >= FrozenFrom && t < FrozenTo ? 1f : 0f;
        Set(_drops, (float)own, frozen);
        Set(_splashes, (float)own, frozen);
    }

    private static void Set(ShaderMaterial m, float own, float frozen)
    {
        m.SetShaderParameter(TimeParam, own);
        m.SetShaderParameter(FrozenParam, frozen);
    }
}
