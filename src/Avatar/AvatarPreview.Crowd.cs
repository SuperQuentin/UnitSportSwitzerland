using Godot;
using UnitSport.Core;

namespace UnitSport.Avatar;

/// <summary>
/// <c>--avatars seconds out.png --crowdbench [near,far]</c> (#309): street people walking at the camera, as the traffic draws them (skinned near,
/// a baked stride frame further off, <c>Traffic.WalkerFigures</c>), ten in the front row; the picture, and what a frame costs. Compare with
/// <c>--classicpeople</c> in one build. <c>--evening</c>: a low warm sun.
/// </summary>
public partial class AvatarPreview
{
    private readonly List<(SkinnedFigure Figure, Bearing Bearing, float Phase)> _crowdNear = new();
    private readonly List<(MeshInstance3D Node, StreetPerson Who, float Phase)> _crowdFar = new();
    private double _crowdSum, _crowdCpu, _crowdGpu;
    private int _crowdFrames;
    private const float CrowdSpeed = 1.3f;

    private void BuildCrowd()
    {
        var parts = (CmdArgs.Value("--crowdbench", notFlag: true) ?? "28,120").Split(',');
        int near = int.Parse(parts[0]), far = parts.Length > 1 ? int.Parse(parts[1]) : 0;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        // at the window's own size: a saved render scale would change both the picture and its cost
        GetViewport().Scaling3DScale = 1f;
        var evening = CmdArgs.Has("--evening");
        foreach (var child in GetChildren())
            if (child is DirectionalLight3D sun)
            {
                sun.Rotation = evening ? new Vector3(Mathf.DegToRad(-9), Mathf.DegToRad(-60), 0) : new Vector3(Mathf.DegToRad(-52), Mathf.DegToRad(-30), 0);
                sun.LightColor = evening ? new Color(1f, 0.72f, 0.46f) : new Color(1f, 0.97f, 0.92f);
                sun.LightEnergy = evening ? 1.5f : 1.6f;
                sun.ShadowEnabled = true;
                sun.DirectionalShadowMaxDistance = 40f;
            }
            else if (child is WorldEnvironment { Environment: { } env })
            {
                env.TonemapMode = Godot.Environment.ToneMapper.Filmic;
                env.AmbientLightEnergy = evening ? 0.45f : 0.6f;
            }
        var material = HumanMeshBuilder.FigureMaterial();
        for (int i = 0; i < near; i++)
        {
            // ten across, then rows behind, each a little out of line
            int row = i / 10, col = i % 10;
            var figure = new SkinnedFigure
            {
                MaterialOverride = material, Position = new Vector3((col - 4.5f) * 0.82f + (row % 2) * 0.4f, 0f, -row * 7f), Rotation = new Vector3(0f, Mathf.Pi, 0f),
            };
            AddChild(figure);
            var who = StreetPeople.Adult(i % StreetPeople.Adults);
            figure.Scale = Vector3.One * who.Scale;
            figure.Show(StreetPeople.Skin(who));
            _crowdNear.Add((figure, who.Bearing, i * 0.37f % 1f));
        }
        for (int i = 0; i < far; i++)
        {
            var node = new MeshInstance3D
            {
                MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Position = new Vector3((i % 20 - 9.5f) * 1.5f, 0f, -42f - i / 20 * 14f), Rotation = new Vector3(0f, Mathf.Pi, 0f),
            };
            AddChild(node);
            _crowdFar.Add((node, StreetPeople.Adult(i % StreetPeople.Adults), i * 0.37f % 1f));
        }
        var cam = new Camera3D { Fov = 40f, Position = new Vector3(0f, 1.55f, 7.2f), RotationDegrees = new Vector3(-4f, 0f, 0f), Far = 400f };
        AddChild(cam);
        cam.Current = true;
        RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
    }

    private void StepCrowd(float delta)
    {
        if (_crowdNear.Count == 0) return;
        for (int i = 0; i < _crowdNear.Count; i++)
        {
            var (figure, bearing, phase) = _crowdNear[i];
            phase = HumanMeshBuilder.AdvancePhase(phase, CrowdSpeed, delta);
            HumanMeshBuilder.PoseStride(figure, CrowdSpeed, phase, bearing: bearing);
            _crowdNear[i] = (figure, bearing, phase);
        }
        for (int i = 0; i < _crowdFar.Count; i++)
        {
            var (node, who, phase) = _crowdFar[i];
            phase = HumanMeshBuilder.AdvancePhase(phase, CrowdSpeed, delta);
            var mesh = StreetPeople.Frame(who, Math.Min(StreetPeople.Frames - 1, (int)(phase * StreetPeople.Frames)));
            if (node.Mesh != mesh) node.Mesh = mesh;
            _crowdFar[i] = (node, who, phase);
        }
        // the first half fills the caches
        if (_elapsed < _seconds * 0.5) return;
        var port = GetViewport().GetViewportRid();
        _crowdSum += delta * 1000.0;
        _crowdCpu += RenderingServer.ViewportGetMeasuredRenderTimeCpu(port) + RenderingServer.GetFrameSetupTimeCpu();
        _crowdGpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(port);
        _crowdFrames++;
        if (_elapsed >= _seconds)
            GD.Print(FormattableString.Invariant($"[crowd] {_crowdNear.Count} walking near, {_crowdFar.Count} far: frame {_crowdSum / _crowdFrames:F2} ms, drawing cpu {_crowdCpu / _crowdFrames:F2} ms, gpu {_crowdGpu / _crowdFrames:F2} ms over {_crowdFrames} frames, {Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame)} primitives"));
    }
}
