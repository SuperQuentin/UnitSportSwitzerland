using System.Threading.Tasks;
using Godot;
using UnitSport.Core;

namespace UnitSport.Avatar;

/// <summary>
/// <c>--figurelampcheck[,dir] --world flat --style ps1</c> (#2501), windowed: a PS1 figure's meshes carry no normals, so
/// <c>shaders/body/avatar.gdshaderinc</c> derives a flat one from the screen derivatives. Every scene is its own world in a
/// <see cref="SubViewport"/> (a night, one spot lamp), shot head on: a lamp on the camera's side lights a figure's front, a lamp
/// behind the figure leaves it in the ambient, and a box seen at a corner is lit on the face that looks at the lamp and dark on
/// the other. The same scenes in the main viewport's own world (the daylight of the style) are only shot, for a before and after.
/// Run it under each renderer (<c>--rendering-method forward_plus|mobile</c>).
/// </summary>
public partial class FigureLampCheck : Node
{
    public static bool Requested => CmdArgs.FlagWithShot("--figurelampcheck").Requested;

    private readonly string? _dir = CmdArgs.FlagWithShot("--figurelampcheck").Shot;
    private int _failed;

    public override void _Ready() => _ = Run();

    private static void Log(string s) => GD.Print("[figurelamp] " + s);

    private void Check(bool ok, string what)
    {
        Log($"{(ok ? "ok" : "FAIL")}: {what}");
        if (!ok) _failed++;
    }

    private async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private static float Luma(Color c) => 0.2126f * c.R + 0.7152f * c.G + 0.0722f * c.B;

    /// <summary>Mean luma of a square of the picture round <paramref name="p"/>.</summary>
    private static float Around(Image img, Vector2 p, int half = 6)
    {
        double sum = 0;
        int n = 0;
        for (int y = Math.Max(0, (int)p.Y - half); y <= Math.Min(img.GetHeight() - 1, (int)p.Y + half); y++)
            for (int x = Math.Max(0, (int)p.X - half); x <= Math.Min(img.GetWidth() - 1, (int)p.X + half); x++) { sum += Luma(img.GetPixel(x, y)); n++; }
        return n == 0 ? 0f : (float)(sum / n);
    }

    private enum Lamp { None, Front, Behind }

    /// <summary>One night scene in its own world: the figure (or a box), the camera, a lamp; the picture and where the torso is on it.</summary>
    private async Task<(Image Picture, Vector2 Torso, Vector2 Left, Vector2 Right)> Scene(Lamp lamp, bool box)
    {
        var port = new SubViewport
        {
            Size = new Vector2I(480, 480), OwnWorld3D = true, TransparentBg = false, RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = Colors.Black,
            AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.30f, 0.30f, 0.34f), AmbientLightEnergy = 0.5f,
        };
        port.AddChild(new WorldEnvironment { Environment = env });
        // head on: the figure faces -Z, the camera is 3 m in front of it (at -Z) looking back
        Node3D subject;
        if (box)
        {
            // a corner view: turned 45 degrees, so two faces look at the camera, one towards the lamp's side and one away
            subject = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.8f, 0.8f, 0.8f) }, MaterialOverride = HumanMeshBuilder.FigureMaterial(), Position = new Vector3(0, 0.4f, 0) };
            subject.Rotation = new Vector3(0, Mathf.DegToRad(45f), 0);
        }
        else
        {
            var fig = new SkinnedFigure { MaterialOverride = HumanMeshBuilder.FigureMaterial() };
            fig.Show(new FigureLook(HumanPalette.ForRider(5)));
            HumanMeshBuilder.PoseStride(fig, 0f, 0f);
            subject = fig;
        }
        port.AddChild(subject);
        var cam = new Camera3D { Fov = 40f, Current = true };
        cam.Position = new Vector3(0f, 1.3f, -3.2f);
        port.AddChild(cam);
        SpotLight3D? lampAt = null;
        if (lamp != Lamp.None)
        {
            var spot = new SpotLight3D { SpotRange = 14f, SpotAngle = 35f, LightEnergy = 6f, ShadowEnabled = false };
            // beside the camera (the camera's right is world -X here) and a little up, or behind the figure on the same side
            float z = lamp == Lamp.Front ? -3.0f : 3.0f;
            port.AddChild(spot);
            lampAt = spot;
            // the box's lamp is out at the side, so the one face looks at it and the other turns away
            spot.Position = box ? new Vector3(-2.5f, 2.0f, -1.5f) : new Vector3(-0.5f, 2.2f, z);
        }
        AddChild(port);
        cam.LookAt(new Vector3(0f, box ? 0.5f : 1.1f, 0f), Vector3.Up);
        lampAt?.LookAt(new Vector3(0f, 1.0f, 0f), Vector3.Up);
        await Frames(8);
        var img = port.GetTexture().GetImage();
        var torso = cam.UnprojectPosition(new Vector3(0f, box ? 0.4f : 1.15f, 0f));
        // the two faces of the box at the corner: left and right of the nearest edge
        var left = cam.UnprojectPosition(new Vector3(0.28f, 0.4f, -0.28f));
        var right = cam.UnprojectPosition(new Vector3(-0.28f, 0.4f, -0.28f));
        port.QueueFree();
        return (img, torso, left, right);
    }

    private void Save(Image img, string name)
    {
        if (_dir == null || DisplayServer.GetName() == "headless") return;
        DirAccess.MakeDirRecursiveAbsolute(_dir);
        img.SavePng($"{_dir}/{name}.png");
    }

    private async Task Run()
    {
        await Frames(10);
        string renderer = RenderingServer.GetCurrentRenderingMethod();
        string style = GameSettings.Current.VisualStyle.ToString();
        Log($"renderer {renderer} style {style}");
        foreach (var lamp in new[] { Lamp.None, Lamp.Front, Lamp.Behind })
        {
            var (img, torso, _, _) = await Scene(lamp, false);
            Save(img, $"{style}_{renderer}_figure_{lamp}");
            Log($"figure, lamp {lamp}: torso luma {Around(img, torso):F3}");
            _figure[lamp] = Around(img, torso);
        }
        // a lamp on the camera's side lights the figure's front; one behind them does not
        Check(_figure[Lamp.Front] > _figure[Lamp.None] * 1.8f + 0.02f, $"the figure is lit on the side facing the lamp ({_figure[Lamp.Front]:F3} against {_figure[Lamp.None]:F3} in the ambient)");
        Check(_figure[Lamp.Behind] < _figure[Lamp.None] * 1.25f + 0.02f, $"a lamp behind the figure leaves its front in the ambient ({_figure[Lamp.Behind]:F3} against {_figure[Lamp.None]:F3})");
        // the corner of a box: the face towards the lamp's side (the camera's right, world -X) is lit, the other is not
        var (box, _, l, r) = await Scene(Lamp.Front, true);
        Save(box, $"{style}_{renderer}_box_corner");
        float lit = Around(box, r), dark = Around(box, l);
        Log($"box corner, lamp at the camera's right: right face {lit:F3}, left face {dark:F3}");
        Check(lit > dark * 1.5f + 0.02f, $"the box's face looking at the lamp is lit, the other is not ({lit:F3} against {dark:F3})");
        await Daylight();
        Finish();
    }

    private readonly System.Collections.Generic.Dictionary<Lamp, float> _figure = new();

    /// <summary>The style's own daylight, in the main viewport's world: four figures turned to the four sides, only shot, for a before and after of the shader.</summary>
    private async Task Daylight()
    {
        var root = new Node3D { Name = "FigureLampDaylight", Position = new Vector3(0f, 0.02f, 0f) };
        AddChild(root);
        for (int i = 0; i < 4; i++)
        {
            var fig = new SkinnedFigure { MaterialOverride = HumanMeshBuilder.FigureMaterial(), Position = new Vector3(-1.5f + i, 0f, 0f), Rotation = new Vector3(0, Mathf.DegToRad(90f * i), 0) };
            fig.Show(new FigureLook(HumanPalette.ForRider(5 + i)));
            HumanMeshBuilder.PoseStride(fig, 0f, 0f);
            root.AddChild(fig);
        }
        var cam = new Camera3D { Fov = 40f, Current = true, Position = new Vector3(0f, 1.4f, -5f) };
        root.AddChild(cam);
        cam.LookAt(new Vector3(0f, 1.0f, 0f), Vector3.Up);
        await Frames(20);
        // the style's own light: PS1 has no sun (StyleKit Looks), the flat world's DirectionalLight is the test world's own
        var testSun = GetTree().Root.FindChild("Sun", true, false) as DirectionalLight3D;
        string tag = $"{GameSettings.Current.VisualStyle}_{RenderingServer.GetCurrentRenderingMethod()}";
        if (testSun != null) testSun.Visible = false;
        await Frames(10);
        Save(GetViewport().GetTexture().GetImage(), tag + "_daylight");
        if (testSun != null)
        {
            testSun.Visible = true;
            await Frames(10);
            Save(GetViewport().GetTexture().GetImage(), tag + "_testsun");
        }
        root.QueueFree();
    }

    private void Finish()
    {
        Log(_failed == 0 ? "RESULT: ok" : $"RESULT: FAILED ({_failed})");
        GetTree().Quit(_failed == 0 ? 0 : 1);
    }
}
