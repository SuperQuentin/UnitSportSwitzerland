using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// The flashback (#3121): in a white void a grown hand holds a child's, and from <c>slipsAt</c> the small one slides out of
/// the grip and away. Centred on the origin, seen from +Z, about 1.2 m wide, with its own backdrop.
/// </summary>
public sealed partial class SlippingHands : Node3D, IFilmPiece
{
    private const float Scale3 = 2.8f, ChildScale = 0.72f, Slope = 0.19f;
    private static readonly Color Jacket = new("3a3846"), Pale = new("7fd3e2");

    private readonly double _slipsAt;
    private readonly FilmHand _grown = new(1, armTo: 0.04f), _child = new(1, 1.12f, armTo: 0.04f);
    private readonly Node3D _rig = new() { Scale = Vector3.One * Scale3 }, _childSide = new(), _grownSide = new();
    private readonly MeshInstance3D[] _lines = new MeshInstance3D[2];

    public Func<Vector3, float>? Floor { set { } }

    public SlippingHands(double slipsAt)
    {
        _slipsAt = slipsAt;
        var white = new StandardMaterial3D { AlbedoColor = new Color("f6f5f2"), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        AddChild(new MeshInstance3D { Mesh = new QuadMesh { Size = new Vector2(14f, 14f) }, MaterialOverride = white, Position = new Vector3(0f, 0f, -0.6f) });
        for (int i = 0; i < 2; i++) AddChild(_lines[i] = SpeedLines(i));
        AddChild(_rig);
        _rig.AddChild(_grownSide);
        _rig.AddChild(_childSide);

        // the grown one from the upper right, palm down, the back of the hand turned to us
        Place(_grown, _grownSide, Vector3.Left, new Vector3(0f, -1f, 0f), -0.15f, new Vector3(0.022f, 0.022f, -0.004f), 1f);
        _grown.AddChild(FilmHand.Sleeve(Jacket, 0.022f, 0.50f, 0.036f, 0.026f, rolled: false));
        // the child from the lower left, palm up
        Place(_child, _childSide, Vector3.Right, Vector3.Up, 0.55f, new Vector3(-0.022f, -0.024f, 0.018f), ChildScale);
        _child.AddChild(FilmHand.Sleeve(Pale, 0.012f, 0.60f, 0.036f, 0.027f, rolled: false));
    }

    // knuckles at 'knuckle', fingers toward 'along' on the common slope, the palm turned 'roll' from 'palm' away from or to us
    internal static void Place(FilmHand hand, Node3D parent, Vector3 along, Vector3 palm, float roll, Vector3 knuckle, float scale)
    {
        var z = -along;
        var y = palm * Mathf.Cos(roll) + Vector3.Back * (palm.Y > 0f ? 1f : -1f) * Mathf.Sin(roll);
        var basis = new Basis(Vector3.Back, Slope) * new Basis(y.Cross(z), y, z);
        var fingers = -basis.Z;
        hand.Transform = new Transform3D(basis.Scaled(Vector3.One * scale), knuckle - fingers * 0.091f * scale);
        parent.AddChild(hand);
    }

    public void Show(double t)
    {
        float since = (float)(t - _slipsAt);
        float k = Mathf.Clamp(since / 0.5f, 0f, 1f);
        float away = k * k * (1.6f - 0.6f * k) + Mathf.Max(since - 0.5f, 0f) * 0.35f;
        // the grip strains before it gives
        float strain = since < 0f ? Mathf.Clamp(1f + since / 0.6f, 0f, 1f) : 1f - k;
        var shake = new Vector3(Mathf.Sin((float)t * 47f), Mathf.Sin((float)t * 59f), 0f) * (0.0012f * strain);
        var along = new Vector3(Mathf.Cos(Slope), Mathf.Sin(Slope), 0f);
        _childSide.Position = -along * (away * 0.15f) + Vector3.Down * (away * 0.022f) + shake;
        _grownSide.Position = -shake * 0.6f - along * (0.012f * k);
        _child.Pose(Mathf.Lerp(0.50f, 0.10f, k * k), Mathf.Lerp(0.45f, 0.1f, k));
        _grown.Pose(Mathf.Lerp(0.56f, 0.30f, Mathf.Clamp((since - 0.2f) / 0.5f, 0f, 1f)), Mathf.Lerp(0.5f, 0.1f, k));
        // the drawn lines boil
        int beat = (int)Math.Floor(t * 10) & 1;
        _lines[0].Visible = beat == 0;
        _lines[1].Visible = beat == 1;
    }

    // thin ink wedges from outside toward the hands, along the arms' slope
    private static MeshInstance3D SpeedLines(int variant)
    {
        var verts = new List<Vector3>();
        for (int i = 0; i < 46; i++)
        {
            float H(int k) => Mathf.PosMod(Mathf.Sin(i * 91.17f + k * 47.3f + variant * 13.1f) * 43758.545f, 1f);
            float x = (i % 2 == 0 ? -1f : 1f) * (0.25f + H(0) * 0.55f), y = (H(1) - 0.5f) * 2.4f;
            if (Mathf.Abs(y) < 0.28f) y += 0.45f * (y < 0f ? -1f : 1f);
            var dir = new Vector3(Mathf.Sign(x) * Mathf.Cos(Slope), Mathf.Sign(x) * Mathf.Sin(Slope), 0f);
            var side = new Vector3(-dir.Y, dir.X, 0f) * (0.0016f + H(2) * 0.004f);
            var from = new Vector3(x, y, 0f);
            var to = from + dir * (0.25f + H(3) * 0.8f);
            verts.Add(from);
            verts.Add(to + side);
            verts.Add(to - side);
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return new MeshInstance3D
        {
            Mesh = mesh, Position = new Vector3(0f, 0f, -0.55f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = FilmHand.Ink, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            },
        };
    }
}
