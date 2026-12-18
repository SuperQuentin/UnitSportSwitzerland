using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Terrain;
using UnitSport.Ui;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The group walk's lead on every client (#2342, phase 3): a flag on a pole carried along the route (the server's walk, <see cref="FurconService.Walk"/>;
/// the place is read off the local clock from the last message, nothing arrives per frame), a floating line saying who walks and what is next, and
/// E near the flag to join (pad Y, VR grip, as every interaction). The marker is one rigid node moved by its transform and set on the ground; its
/// meshes are made once. Child of <see cref="FurconSite"/>, which owns the origin and the ground.
/// </summary>
public partial class FurconWalkLead : Node3D
{
    public const string NodeName = "FurconWalkLead";

    /// <summary>How near the flag E reaches, m (the server's <see cref="WalkRules.JoinReach"/> is more).</summary>
    public const float Reach = 7f;

    public static FurconWalkLead? Instance { get; private set; }

    private readonly IWorldGround? _ground;
    private readonly WorldOrigin _origin;
    private Node3D? _flag;
    private Label3D? _label;
    private Label _line = null!;
    private CanvasLayer _layer = null!;
    private string _shownText = "";
    private string _prompt = "";
    private (InputDevice, bool, bool) _promptKey;

    /// <summary>The marker stands in the world (checks).</summary>
    public bool Standing => _flag is { Visible: true };

    /// <summary>The floating line as drawn (checks), "" when hidden.</summary>
    public string LineText => _line is { Visible: true } ? _line.Text : "";

    /// <summary>The marker's world place (checks).</summary>
    public Vector3 MarkerAt => _flag?.GlobalPosition ?? Vector3.Zero;

    public FurconWalkLead(IWorldGround? ground, WorldOrigin origin)
    {
        Name = NodeName;
        _ground = ground;
        _origin = origin;
    }

    public FurconWalkLead() : this(null, WorldOrigin.SwissDefault()) { }

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    public override void _Ready()
    {
        _flag = FurconModels.LogoFlag();
        _flag.Name = "Lead";
        _flag.Visible = false;
        _label = new Label3D
        {
            Name = "LeadLabel", Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FontSize = 48, PixelSize = 0.006f, OutlineSize = 8,
            Modulate = new Color(1f, 1f, 1f), Position = new Vector3(0, 7.0f, 0), NoDepthTest = true,
        };
        _flag.AddChild(_label);
        AddChild(_flag);
        _layer = new CanvasLayer { Layer = 5 };
        _line = new Label { Position = new Vector2(24, 236), Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore, Theme = UiTheme.Get() };
        _line.AddThemeFontSizeOverride("font_size", UiTheme.FontSmall);
        _line.AddThemeColorOverride("font_color", UiTheme.Text);
        _line.AddThemeConstantOverride("outline_size", 4);
        _line.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.55f));
        _layer.AddChild(_line);
        AddChild(_layer);
        if (FurconService.Instance is { } svc) svc.WalkChanged += OnChanged;
    }

    private void OnChanged() => _shownText = "\u0000";

    public override void _Process(double delta)
    {
        var svc = FurconService.Instance;
        if (_flag == null || svc == null || svc.LeadAt() is not { } at || !svc.State.On)
        {
            if (_flag is { Visible: true }) _flag.Visible = false;
            if (_line.Visible) _line.Visible = false;
            return;
        }
        var w = _origin.ToWorld(at);
        if (_ground != null && _ground.TryGetHeight(w, out float h)) w.Y = h;
        _flag.GlobalPosition = w;
        _flag.Visible = true;
        string text = Describe(svc.Walk);
        if (text != _shownText)
        {
            _shownText = text;
            _line.Text = text;
            _line.Visible = text.Length > 0;
            if (_label != null) _label.Text = svc.Walk.Night ? "Night walk: E to join" : "Group walk: E to join";
        }
    }

    private static string Describe(FurconService.WalkView v)
    {
        if (!v.Open) return "";
        string what = v.Night ? "Night walk" : "Group walk";
        string who = v.Members <= 0 ? "waiting at the start for someone to join" : $"{v.Members} walking";
        string at = v.AtStop >= 0 ? " · photo stop: take a group photo" : "";
        return $"{what}: {who}{(v.Mine ? " (you)" : "")}{at}";
    }

    // ---- E to join ----------------------------------------------------------------------------------

    private bool Reachable(FootPlayer p) =>
        _flag is { Visible: true } && !p.Indoors && p.GlobalPosition.DistanceTo(_flag.GlobalPosition) <= Reach
        && FurconService.Instance is { Walk: { Open: true, Mine: false } };

    public static Interaction? InteractionFor(FootPlayer p)
    {
        if (Instance is not { } lead || !lead.Reachable(p)) return null;
        bool night = FurconService.Instance!.Walk.Night;
        var key = (PlayerInput.HintDevice, night, true);
        if (key != lead._promptKey || lead._prompt.Length == 0)
        {
            lead._promptKey = key;
            lead._prompt = InputHints.Prompt(PlayerInput.InteractMount, night ? "Join the night walk" : "Join the group walk");
        }
        return new Interaction(lead._prompt, default);
    }

    /// <summary>E / Y / a VR grip near the flag: asks to join. False when the lead is not at hand.</summary>
    public static bool TryInteract(FootPlayer p)
    {
        if (Instance is not { } lead || !lead.Reachable(p)) return false;
        FurconService.Instance!.AskJoinWalk();
        return true;
    }

    // ---- a photo near the walk -------------------------------------------------------------------------

    /// <summary>A photo was just taken (the camera's aim as <see cref="Adventure.Rewards.RewardPhotos.Aim"/> gives it: a grid bearing): a group photo at a stop goes to the server (true bearing).</summary>
    public static void OnPhoto(FootPlayer player, float gridBearingDeg, float pitchDeg, float fovDeg)
    {
        if (FurconService.Instance is not { Walk: { Open: true, Mine: true, AtStop: >= 0 } } svc) return;
        float trueDeg = -Mathf.RadToDeg(Lv95Grid.TrueYaw(player.Global, -Mathf.DegToRad(gridBearingDeg)));
        svc.ReportGroupPhoto(trueDeg, pitchDeg, fovDeg);
    }
}
