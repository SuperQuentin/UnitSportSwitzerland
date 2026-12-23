using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Items;

namespace UnitSport.Concert;

/// <summary>
/// A Steadicam operator on the deck (#2597): a crew figure in black that walks, its vest, the sprung arm from it to the post, and on the
/// post the sled (battery and monitor) under the camera (the rig's own body, at the lens). Built once; a frame poses the figure's bones
/// (a walk, both hands on the post) and moves the arm and the post, which are their own nodes. Scenery: no collision, no input.
/// </summary>
public partial class SteadicamOperator : Node3D
{
    /// <summary>How far behind the lens and to its left the operator stands, m.</summary>
    private const float Back = CameraSight.OperatorBack, Aside = CameraSight.OperatorAside;
    /// <summary>The post from the camera down to the sled.</summary>
    private const float PostLength = 0.65f;
    /// <summary>The figure's eyes over its feet.</summary>
    private const float Eyes = 1.62f;

    private readonly SkinnedFigure _figure = new() { Name = "Operator" };
    private readonly Node3D _vest = new() { Name = "Vest" };
    private MeshInstance3D _upper = null!, _fore = null!, _post = null!, _sled = null!, _monitor = null!;
    private Vector3 _feet;
    private float _phase;
    private bool _placed;

    private static MeshInstance3D Box(Node parent, string name, Vector3 size, Material material)
    {
        var m = new MeshInstance3D
        {
            Name = name, Mesh = new BoxMesh { Size = size }, MaterialOverride = material, VisibilityRangeEnd = 300f,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        parent.AddChild(Styles.ZoomRanges.Track(m));
        return m;
    }

    public static SteadicamOperator Build(int number)
    {
        // unseen until the first step places it: not standing at the origin (in the other one) before anybody watches
        var op = new SteadicamOperator { Name = $"Steadicam{number}", Visible = false };
        // black long trousers, a bob (its cap lies clear of the head: zfight) in a natural colour (black to auburn): a crew member,
        // whatever its seeded figure wears
        var rider = HumanPalette.ForRider(number * 17 + 5);
        var black = new Color(0.09f, 0.09f, 0.11f);
        var palette = rider.With(rider.Appearance with { Hair = HairStyle.Bob, HairColour = number % 4 }) with
        {
            Jersey = new Color(0.06f, 0.06f, 0.07f), Shorts = black, Shoes = new Color(0.05f, 0.05f, 0.05f),
            Outfit = Outfit.Of([ItemId.Jeans]), BottomTint = black, Fursuit = null,
        };
        op._figure.MaterialOverride = HumanMeshBuilder.FigureMaterial();
        // both fists closed round a rod: the post
        op._figure.Show(new FigureLook(palette, Grip: GripId.Stick));
        HumanMeshBuilder.PoseStride(op._figure, 0f, 0f);
        op.AddChild(op._figure);
        var metal = Styles.StyleKit.Figure(new StandardMaterial3D { AlbedoColor = new Color(0.09f, 0.09f, 0.1f), Roughness = 0.5f });
        var pad = Styles.StyleKit.Figure(new StandardMaterial3D { AlbedoColor = new Color(0.16f, 0.16f, 0.18f), Roughness = 0.8f });
        var screen = Styles.StyleKit.Figure(new StandardMaterial3D { AlbedoColor = new Color(0.25f, 0.45f, 0.55f), Roughness = 0.3f });
        op.AddChild(op._vest);
        // the vest round the trunk: front and back plates and the straps over the shoulders
        Box(op._vest, "Front", new Vector3(0.36f, 0.34f, 0.04f), pad).Position = new Vector3(0, 1.17f, -0.16f);
        Box(op._vest, "Rear", new Vector3(0.36f, 0.34f, 0.04f), pad).Position = new Vector3(0, 1.17f, 0.16f);
        foreach (float x in new[] { -0.13f, 0.13f })
            Box(op._vest, "Strap", new Vector3(0.06f, 0.03f, 0.36f), pad).Position = new Vector3(x, 1.44f, 0f);
        op._upper = Box(op, "ArmUpper", new Vector3(0.05f, 0.05f, 1f), metal);
        op._fore = Box(op, "ArmFore", new Vector3(0.045f, 0.045f, 1f), metal);
        op._post = Box(op, "Post", new Vector3(0.03f, 0.03f, 1f), metal);
        op._sled = Box(op, "Sled", new Vector3(0.22f, 0.08f, 0.14f), metal);
        op._monitor = Box(op, "Monitor", new Vector3(0.18f, 0.11f, 0.025f), screen);
        return op;
    }

    /// <summary>The operator's two ankles, world, as last posed: for the checks.</summary>
    public (Vector3 L, Vector3 R) Ankles =>
        (_figure.GlobalTransform * _figure.BoneAt(HumanMeshBuilder.BoneFootL), _figure.GlobalTransform * _figure.BoneAt(HumanMeshBuilder.BoneFootR));

    /// <summary>
    /// One frame at a lens at <paramref name="lens"/>, facing <paramref name="yaw"/> (the camera's, or stepped round it: <see cref="OperatorStance"/>), on a deck at <paramref name="deck"/>: walks to
    /// keep its place behind it, forwards or backwards as it goes, the hands on the post.
    /// </summary>
    public void Step(Vector3 lens, float yaw, float deck, float dt)
    {
        var ahead = new Vector3(-MathF.Sin(yaw), 0f, -MathF.Cos(yaw));
        var right = new Vector3(MathF.Cos(yaw), 0f, -MathF.Sin(yaw));
        var feet = (lens - ahead * Back - right * Aside) with { Y = deck + 0.012f };
        var moved = _placed && dt > 0f ? (feet - _feet) / dt : Vector3.Zero;
        _feet = feet;
        _placed = Visible = true;
        float speed = MathF.Min(moved.Length(), 3f);
        float next = HumanMeshBuilder.AdvancePhase(_phase, speed, dt);
        // walking backwards, the steps run the other way
        _phase = moved.Dot(ahead) < 0f ? Mathf.PosMod(2f * _phase - next, 1f) : next;
        var turn = new Basis(Vector3.Up, yaw);
        _figure.Transform = new Transform3D(turn, feet);
        _vest.Transform = new Transform3D(turn, feet);

        // the post hangs under the camera, shorter the lower it is held
        var top = lens - Vector3.Up * 0.17f;
        float length = Math.Clamp(top.Y - (deck + 0.2f), 0.15f, PostLength);
        var bottom = top - Vector3.Up * length;
        _post.Transform = ConcertCameras.Span(bottom, top);
        _sled.Transform = new Transform3D(turn, bottom);
        _monitor.Transform = new Transform3D(turn * new Basis(Vector3.Right, -0.5f), bottom + Vector3.Up * 0.11f + ahead * 0.06f);
        var grip = top - Vector3.Up * MathF.Min(0.12f, length * 0.3f);
        var chest = feet + Vector3.Up * 1.08f - ahead * -0.17f + right * 0.17f;
        var elbow = (chest + grip) / 2f + right * 0.14f - Vector3.Up * 0.04f;
        _upper.Transform = ConcertCameras.Span(chest, elbow);
        _fore.Transform = ConcertCameras.Span(elbow, grip);

        // the wrists beside the post: the right at the gimbal, the left lower on it; from the eyes, in the figure's own frame
        var eye = feet + Vector3.Up * Eyes;
        var back = turn.Inverse();
        var high = back * (grip - right * 0.01f - ahead * 0.07f - eye);
        var low = back * (top - Vector3.Up * MathF.Min(0.4f, length * 0.75f) - right * 0.05f - ahead * 0.06f - eye);
        HumanMeshBuilder.PoseStride(_figure, speed, _phase, vr: new HumanMeshBuilder.VrArms(high, low));
    }

    [Showcase("Concert", "Steadicam")]
    private static IEnumerable<(string, Func<Node3D>)> Showcase()
    {
        foreach (var (name, height) in new[] { ("operator, standing", SteadicamPlan.Standing), ("operator, low", SteadicamPlan.Low) })
        {
            float h = height;
            yield return (name, () =>
            {
                var op = Build(1);
                var lens = new Vector3(0f, h, 0f);
                op.Step(lens, 0f, 0f, 0f);
                // the camera the rig draws at its lens
                Box(op, "Camera", new Vector3(0.24f, 0.26f, 0.4f), Styles.StyleKit.Figure(new StandardMaterial3D { AlbedoColor = new Color(0.09f, 0.09f, 0.1f) })).Position = lens;
                return op;
            });
        }
    }
}
