using Godot;
using UnitSport.Core;
using UnitSport.Styles;

namespace UnitSport.World;

/// <summary>
/// What stands round the camera as real water mirrors it where the picture does not show it (#2957): the scene's four sides
/// in one small picture, its sky left out, one side drawn at a time and now and then. The shader looks a thing up where <see cref="ShoreMap"/>'s
/// map says it stands (<c>shaders/common/shore_map.gdshaderinc</c>), so the picture holds while the camera moves on; a new one
/// fades in over the last.
/// </summary>
public partial class ShorePanorama : Node
{
    /// <summary>A side's picture; its slopes run from -0.2 to 1.4 (the shader's <c>PANO_LOW</c>, <c>PANO_HIGH</c>, <c>PANO_CELL</c>).</summary>
    private const int W = 320, H = 256;

    private const float Low = -0.2f, High = 1.4f, Near = 6f, Far = 40000f;

    /// <summary>A new one this far from the last one's place, or this long after it (the light moves, far land streams in); never sooner than <see cref="SoonestS"/>.</summary>
    private const float MoveAt = 15f, OldestS = 20f, SoonestS = 2f, FadeS = 1f;

    /// <summary>A place just come to is still loading: a new one after this long, then twice that, up to <see cref="OldestS"/>. A jump this far is another place.</summary>
    private const float FirstS = 3f, JumpAt = 200f;

    /// <summary>Frames between two sides, so no frame has two.</summary>
    private const int Every = 6;

    private const uint Seen = 0xFFFFFu & ~Items.HeldItemVisual.ViewmodelLayer & ~Interiors.DoorPortals.AllQuadLayers & ~Avatar.OwnBody.Layer;

    /// <summary>For this camera alone: past the 20 layers a camera sees by itself (24 and 25 are the phone's eyes).</summary>
    private const uint OnlyHere = 1u << 26;

    private static readonly StringName GPano = "world_shore_pano", GA = "world_shore_pano_a", GB = "world_shore_pano_b", GShown = "world_shore_pano_shown";

    private readonly WorldOrigin _origin;
    private SubViewport? _atlas, _port;
    private Camera3D? _camera;
    private TextureRect? _cell;
    private readonly Vector3[] _at = new Vector3[2];
    private readonly OriginFrame?[] _frames = new OriginFrame?[2];
    private readonly bool[] _held = new bool[2];
    private int _row, _side = -1, _wait;
    private double _clock, _taken = double.NegativeInfinity;
    private float _mix, _again = FirstS / 2f;
    private Vector4 _written = new(-1f, 0f, 0f, 0f);
    private OriginFrame? _placed;

    public ShorePanorama(WorldOrigin origin)
    {
        Name = "ShorePanorama";
        _origin = origin;
    }

    public ShorePanorama() : this(null!) { }

    public override void _Ready() => ProcessPriority = 11;

    public override void _ExitTree() => RenderingServer.GlobalShaderParameterSet(GShown, Vector4.Zero);

    public override void _Process(double delta)
    {
        _clock += delta;
        var cam = ShoreMap.Shown ? GetViewport()?.GetCamera3D() : null;
        if (cam == null)
        {
            if (_atlas != null) Drop();
            return;
        }
        if (_atlas == null) Build();
        var eye = cam.GlobalPosition;
        if (_side >= 0) Film();
        else if (_clock - _taken > SoonestS && _mix >= 1f && Due(eye)) Begin(eye);
        if (_held[_row] && _side < 0) _mix = Mathf.MoveToward(_mix, 1f, (float)delta / FadeS);
        if (!ReferenceEquals(_placed, _origin.Frame)) Place();
        float now = Mathf.SmoothStep(0f, 1f, _mix);
        // the first one rises over the map's colours; later ones over the last picture
        float old = _held[1 - _row] ? 1f - now : 0f;
        var shown = _row == 0 ? new Vector4(now, old, 0f, 0f) : new Vector4(old, now, 0f, 0f);
        if (shown == _written) return;
        _written = shown;
        RenderingServer.GlobalShaderParameterSet(GShown, shown);
    }

    private bool Due(Vector3 eye)
    {
        if (!_held[_row]) return true;
        float far = Here(_at[_row], _frames[_row]!).DistanceSquaredTo(eye);
        if (far > JumpAt * JumpAt) _again = FirstS / 2f;
        return _clock - _taken > _again || far > MoveAt * MoveAt;
    }

    /// <summary>A point of another frame's world in this one's.</summary>
    private Vector3 Here(Vector3 at, OriginFrame of) => ReferenceEquals(of, _origin.Frame) ? at : _origin.Frame.ToWorld(of.ToGlobal(at));

    private void Begin(Vector3 eye)
    {
        var env = GetViewport().GetCamera3D()?.Environment ?? GetViewport().FindWorld3D()?.Environment;
        if (env?.Duplicate() is not Godot.Environment flat) return;
        // over the row no longer shown
        _row = 1 - _row;
        _held[_row] = false;
        _mix = 0f;
        _at[_row] = eye;
        _frames[_row] = _origin.Frame;
        // the sky lights it and is not in it; linear, and none of the costly effects
        flat.BackgroundMode = Godot.Environment.BGMode.ClearColor;
        flat.TonemapMode = Godot.Environment.ToneMapper.Linear;
        flat.TonemapExposure = flat.TonemapWhite = 1f;
        flat.GlowEnabled = flat.AdjustmentEnabled = flat.SsaoEnabled = flat.SsilEnabled = flat.SsrEnabled = flat.SdfgiEnabled = flat.VolumetricFogEnabled = false;
        _camera!.Environment = flat;
        _side = 0;
        _wait = 0;
    }

    private void Film()
    {
        if (_wait-- > 0) return;
        if (_side == 4)
        {
            _side = -1;
            _held[_row] = true;
            _again = Mathf.Min(_again * 2f, OldestS);
            _taken = _clock;
            _placed = null;
            return;
        }
        // each side from the same place, whatever moved since
        var at = Here(_at[_row], _frames[_row]!);
        if (!ReferenceEquals(_frames[_row], _origin.Frame)) { _side = -1; _held[_row] = false; _row = 1 - _row; _mix = 1f; return; }
        _camera!.GlobalTransform = new Transform3D(new Basis(Vector3.Up, -_side * Mathf.Pi / 2f), at);
        _cell!.Position = new Vector2(_side * W, _row * H);
        _port!.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        _atlas!.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        _side++;
        _wait = Every;
    }

    private void Place()
    {
        _placed = _origin.Frame;
        for (int r = 0; r < 2; r++)
        {
            if (_frames[r] is not { } f || r == _row && _side >= 0) continue;
            var t = new Transform3D(Basis.Identity, -_at[r]);
            if (!ReferenceEquals(f, _placed))
            {
                const float arm = 1000f;
                Vector3 To(Vector3 w) => f.ToWorld(_placed.ToGlobal(w)) - _at[r];
                var middle = Here(_at[r], f);
                var o = To(middle);
                var turn = new Basis((To(middle + Vector3.Right * arm) - o) / arm, (To(middle + Vector3.Up * arm) - o) / arm, (To(middle + Vector3.Back * arm) - o) / arm).Orthonormalized();
                t = new Transform3D(turn, o - turn * middle);
            }
            RenderingServer.GlobalShaderParameterSet(r == 0 ? GA : GB, new Projection(t));
        }
    }

    private void Build()
    {
        _atlas = new SubViewport
        {
            Name = "Atlas", Size = new Vector2I(W * 4, H * 2), Disable3D = true, UseHdr2D = true, TransparentBg = true, HandleInputLocally = false, GuiDisableInput = true,
            RenderTargetClearMode = SubViewport.ClearMode.Never, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
        };
        // inside it: a viewport is drawn after those in it
        _port = new SubViewport
        {
            Name = "Side", Size = new Vector2I(W, H), UseHdr2D = true, TransparentBg = true, HandleInputLocally = false, GuiDisableInput = true, World3D = GetViewport().FindWorld3D(),
            PositionalShadowAtlasSize = 0, MeshLodThreshold = 4f, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
        };
        _camera = new Camera3D { Name = "Camera", CullMask = Seen | OnlyHere };
        _camera.SetFrustum((High - Low) * Near, new Vector2(0f, (High + Low) * 0.5f * Near), Near, Far);
        _camera.AddChild(new MeshInstance3D
        {
            Name = "NoSky", Mesh = new QuadMesh(), Layers = OnlyHere, Position = Vector3.Forward * Near * 2f, ExtraCullMargin = 100f, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/shore_panorama_sky.gdshader"), RenderPriority = (int)Material.RenderPriorityMax },
        });
        _port.AddChild(_camera);
        _atlas.AddChild(_port);
        _cell = new TextureRect
        {
            Texture = _port.GetTexture(), Size = new Vector2(W, H),
            Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/shore_panorama_copy.gdshader") },
        };
        _atlas.AddChild(_cell);
        AddChild(_atlas);
        _camera.MakeCurrent();
        RenderingServer.GlobalShaderParameterSet(GPano, _atlas.GetTexture().GetRid());
        _mix = 1f;
    }

    private void Drop()
    {
        RenderingServer.GlobalShaderParameterSet(GShown, Vector4.Zero);
        _written = new(-1f, 0f, 0f, 0f);
        _atlas!.QueueFree();
        (_atlas, _port, _camera, _cell) = (null, null, null, null);
        _held[0] = _held[1] = false;
        _side = -1;
        _taken = double.NegativeInfinity;
        _again = FirstS / 2f;
    }

    /// <summary>The picture, for a check (<c>null</c> while there is none).</summary>
    public Image? Picture() => _atlas?.GetTexture().GetImage();
}
