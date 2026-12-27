using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// A manga impact frame (#3121) from <c>from</c> to <c>to</c>: speed lines on black over the whole picture.
/// A full-screen quad in the world, since the director hides canvas layers.
/// </summary>
public sealed partial class ImpactLines : Node3D, IFilmPiece
{
    private const double DrawingsPerSecond = 16, FlashSeconds = 0.09;
    private static readonly StringName FrameParam = "frame", InvertedParam = "inverted", FocusParam = "focus", BackdropParam = "backdrop";

    private readonly double _from, _to;
    private readonly MeshInstance3D _quad;
    private readonly ShaderMaterial _material;

    /// <summary>Opens on a negative flash (white plate, black lines).</summary>
    public bool Invert { get; init; }

    /// <summary>Where the lines meet, in screen fractions from the top left.</summary>
    public Vector2 Focus { get; init; } = new(0.5f, 0.5f);

    /// <summary>False draws the lines over the picture, without the black plate.</summary>
    public bool Backdrop { get; init; } = true;

    public Func<Vector3, float>? Floor { set { } }

    public ImpactLines(double from, double to)
    {
        _from = from;
        _to = to;
        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_impact.gdshader"), RenderPriority = 127 };
        _quad = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(2f, 2f) }, MaterialOverride = _material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            // it is drawn in screen space: never culled, wherever the node stands
            CustomAabb = new Aabb(Vector3.One * -100_000f, Vector3.One * 200_000f),
            SortingOffset = 100_000f,
        };
        AddChild(_quad);
    }

    public void Show(double t)
    {
        _quad.Visible = t >= _from && t < _to;
        if (!_quad.Visible) return;
        _material.SetShaderParameter(FrameParam, (float)Math.Floor((t - _from) * DrawingsPerSecond));
        _material.SetShaderParameter(InvertedParam, Invert && t - _from < FlashSeconds ? 1f : 0f);
        _material.SetShaderParameter(FocusParam, Focus);
        _material.SetShaderParameter(BackdropParam, Backdrop ? 1f : 0f);
    }
}
