using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// A singer's headset microphone (docs/notes/concert/tracked-performance.md): an earpiece, a thin boom along the left cheek and a small foam at the
/// corner of the mouth, both hands left free and the lips in sight. Laid over the head the look draws (<see cref="HumanMeshBuilder.HeadsetLine"/>: a
/// muzzle, a mask or a hat's band is gone round), built when the look changes and carried by the head bone, so nothing is rebuilt as it moves.
/// </summary>
public partial class HeadsetMic : Node3D
{
    internal const float BoomRadius = 0.0032f, FoamRadius = 0.0105f;
    private static readonly Color Boom = new(0.80f, 0.78f, 0.74f), Foam = new(0.10f, 0.10f, 0.12f), Ear = new(0.16f, 0.16f, 0.19f);

    private readonly MeshInstance3D _body = new() { Name = "Body" };
    private FigureSkin? _for;

    public HeadsetMic()
    {
        Name = "HeadsetMic";
        AddChild(_body);
    }

    /// <summary>On the head of <paramref name="figure"/> as it is posed now (a child of it).</summary>
    public void Wear(SkinnedFigure figure)
    {
        if (figure.Skin is not { } skin) return;
        if (_for != skin)
        {
            _for = skin;
            _body.Mesh = Build(skin);
            _body.MaterialOverride = HumanMeshBuilder.Material();
        }
        Transform = figure.HeadBone;
    }

    private static ArrayMesh Build(FigureSkin skin)
    {
        var line = HumanMeshBuilder.HeadsetLine(skin);
        var s = new MeshScratch();
        using (s.Smoothing(HumanMeshBuilder.SmoothFigures))
        {
            // the earpiece, standing on the cheek before the ear
            s.Tube(line[0] + new Vector3(0f, -0.012f, 0f), line[0] + new Vector3(0f, 0.020f, 0f), 0.0065f, 0.0065f, Ear, 8);
            for (int i = 0; i + 2 < line.Length; i++) s.Tube(line[i], line[i + 1], BoomRadius, Boom, 6);
            // the foam: a short capsule, the boom ending in it
            var tip = line[^1];
            var way = (tip - line[^2]).Normalized();
            s.Tube(line[^2], tip - way * FoamRadius * 0.9f, BoomRadius, Boom, 6);
            s.Tube(tip - way * FoamRadius, tip - way * FoamRadius * 0.5f, FoamRadius * 0.55f, FoamRadius, Foam, 10);
            s.Tube(tip - way * FoamRadius * 0.5f, tip + way * FoamRadius * 0.5f, FoamRadius, Foam, 10);
            s.Tube(tip + way * FoamRadius * 0.5f, tip + way * FoamRadius, FoamRadius, FoamRadius * 0.55f, Foam, 10);
        }
        return s.BuildMeshSpace();
    }

    [Core.Showcase("Items", "Headset microphone", Figure = true)]
    private static Node3D Showcase()
    {
        var figure = new SkinnedFigure { MaterialOverride = HumanMeshBuilder.FigureMaterial() };
        figure.Show(new FigureLook(HumanPalette.ForRider(1)));
        HumanMeshBuilder.PoseStride(figure, 0f, 0f);
        var mic = new HeadsetMic();
        figure.AddChild(mic);
        mic.Wear(figure);
        // facing the viewer's camera: all there is to see is on the face
        var turned = new Node3D();
        figure.RotationDegrees = new Vector3(0f, 180f, 0f);
        turned.AddChild(figure);
        return turned;
    }
}
