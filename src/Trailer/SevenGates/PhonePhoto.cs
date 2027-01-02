using System;
using Godot;
using UnitSport.Avatar.Face;

namespace UnitSport.Trailer;

/// <summary>
/// Kai's cracked phone held to the camera (#3121): the screen (+Z) shows Mila's contact, the two of them laughing.
/// 0.08 x 0.165 m, origin at its centre.
/// </summary>
public sealed partial class PhonePhoto : Node3D, IFilmPiece
{
    private const float Front = 0.0046f;

    private readonly StandardMaterial3D _screen = new() { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };

    /// <summary>When the screen turns on (seconds of the shot).</summary>
    public double LightsAt { get; init; }

    public Func<Vector3, float>? Floor { set { } }

    public PhonePhoto()
    {
        AddChild(FilmHand.Part(FilmHand.Loft(
        [
            (new Vector3(0f, 0f, -0.0045f), 0.0385f, 0.081f), (new Vector3(0f, 0f, -0.003f), 0.040f, 0.0825f),
            (new Vector3(0f, 0f, 0.003f), 0.040f, 0.0825f), (new Vector3(0f, 0f, 0.0045f), 0.0390f, 0.0815f),
        ], 64, 12f), new Color("26262e"), 0.0009f));

        var view = BuildPhoto();
        AddChild(view);
        _screen.AlbedoTexture = view.GetTexture();
        AddChild(new MeshInstance3D { Mesh = new QuadMesh { Size = new Vector2(0.0736f, 0.1564f) }, MaterialOverride = _screen, Position = new Vector3(0f, 0f, Front) });
        AddChild(Cracks());
    }

    public void Show(double t)
    {
        float on = Mathf.Clamp((float)(t - LightsAt) / 0.18f, 0f, 1f);
        _screen.AlbedoColor = new Color("08080c").Lerp(Colors.White, on);
        // off, the photo is not there at all
        _screen.AlbedoTexture = on > 0f ? _photo : null;
    }

    private Texture2D _photo = null!;

    private SubViewport BuildPhoto()
    {
        var view = new SubViewport { Size = new Vector2I(512, 1088), OwnWorld3D = true, Msaa3D = Viewport.Msaa.Msaa4X, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        view.AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color("bfe9f2"),
                AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color("ffffff"), AmbientLightEnergy = 0.7f,
            },
        });
        // the sun behind the camera, which looks toward +Z at figures facing -Z
        view.AddChild(new DirectionalLight3D { Rotation = new Vector3(Mathf.DegToRad(-30f), Mathf.DegToRad(200f), 0f), LightEnergy = 0.9f });

        // heads at the same height: the little one is lifted into the frame
        FilmFigure Laughing(string who, float x, float heading, float lift, float roll)
        {
            // taken before he paid anything: no white in his hair
            var figure = new FilmFigure(who, 0) { Beats = [new Beat(0, Vector2.Zero, heading, Move.Stand, FaceExpression.Laughing, 0f, lift)] };
            var tilt = new Node3D { Position = new Vector3(x, 1.4f, 0f), Rotation = new Vector3(0f, 0f, roll) };
            var back = new Node3D { Position = new Vector3(0f, -1.4f, 0f) };
            view.AddChild(tilt);
            tilt.AddChild(back);
            back.AddChild(figure);
            figure.Show(0);
            return figure;
        }
        Laughing("Kai", 0.17f, 10f, -0.04f, 0.10f);
        Laughing("Mila", -0.17f, -12f, 0.34f, -0.14f).Position = new Vector3(0f, 0f, -0.06f);
        view.AddChild(new Camera3D { Position = new Vector3(0f, 1.48f, -2.3f), Rotation = new Vector3(0f, Mathf.Pi, 0f), Fov = 36f, Current = true });
        _photo = view.GetTexture();

        var font = ResourceLoader.Load<FontFile>("res://assets/fonts/SairaCondensed-ExtraBold.ttf");
        var card = new ColorRect { Color = new Color("16090b"), Position = new Vector2(0f, 838f), Size = new Vector2(512f, 250f) };
        view.AddChild(card);
        var name = new Label { Text = "Mila", HorizontalAlignment = HorizontalAlignment.Center, Position = new Vector2(0f, 6f), Size = new Vector2(512f, 180f) };
        name.AddThemeFontOverride("font", font);
        name.AddThemeFontSizeOverride("font_size", 140);
        name.AddThemeColorOverride("font_color", Colors.White);
        card.AddChild(name);
        card.AddChild(new ColorRect { Color = new Color("7fd3e2"), Position = new Vector2(196f, 190f), Size = new Vector2(120f, 10f) });
        return view;
    }

    // white lines across the glass from a blow near the top corner
    private static Node3D Cracks()
    {
        var glass = new Node3D();
        var white = new StandardMaterial3D
        {
            AlbedoColor = new Color("f4fbff"), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        Vector2[][] lines =
        [
            [new(0.022f, 0.050f), new(0.010f, 0.036f), new(0.012f, 0.026f), new(-0.006f, 0.006f), new(-0.010f, -0.020f), new(-0.028f, -0.044f), new(-0.0368f, -0.060f)],
            [new(0.022f, 0.050f), new(0.004f, 0.054f), new(-0.010f, 0.064f), new(-0.026f, 0.066f), new(-0.0368f, 0.072f)],
            [new(0.022f, 0.050f), new(0.030f, 0.064f), new(0.028f, 0.078f)],
            [new(0.022f, 0.050f), new(0.029f, 0.030f), new(0.027f, 0.008f), new(0.0368f, -0.016f)],
            [new(0.012f, 0.026f), new(0.018f, 0.014f), new(0.016f, 0.002f)],
        ];
        foreach (var line in lines)
        {
            var verts = new Vector3[(line.Length - 1) * 6];
            for (int i = 0; i + 1 < line.Length; i++)
            {
                var side = (line[i + 1] - line[i]).Normalized().Orthogonal();
                // thinning away from the blow
                Vector2 a = side * (0.00055f * (1f - (float)i / line.Length)), b = side * (0.00055f * (1f - (i + 1f) / line.Length));
                Vector3 P(Vector2 v) => new(v.X, v.Y, Front + 0.0004f);
                Vector3 p0 = P(line[i] + a), p1 = P(line[i] - a), p2 = P(line[i + 1] - b), p3 = P(line[i + 1] + b);
                new[] { p0, p1, p2, p0, p2, p3 }.CopyTo(verts, i * 6);
            }
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = verts;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            glass.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = white, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
        return glass;
    }
}
