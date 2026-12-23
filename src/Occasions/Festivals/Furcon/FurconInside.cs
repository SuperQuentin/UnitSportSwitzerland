using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The local player's side of the convention's insides (#2342, phase 2): E at the con desk registers (<c>FurconService.Desk</c>); E at the bar talks to the barman
/// (<see cref="FurconHost"/>), who greets and shows his menu beside the view (<see cref="SidePicker"/>, the alcohol-free three first): wheel, D-pad or VR stick
/// pick, E again orders, Esc or walking away leaves; the suit's heat as one floating line top left for a suit wearer on site (text rebuilt only when the tenth changes); and, while
/// the suit is cool, a few sparkles round it (a particle node made once, switched on and off). Everything the server decides: the order is a request.
/// </summary>
public partial class FurconInside : CanvasLayer
{
    public const string NodeName = "FurconInside";

    /// <summary>How far from the counter's front E reaches, m (the server's <see cref="DrinkRules.Reach"/> is more).</summary>
    private const float Reach = 1.8f;

    private const double LookEvery = 0.4;

    public static FurconInside? Instance { get; private set; }

    private readonly Func<FootPlayer?> _player;
    private readonly SidePicker _menu = new();
    private readonly HandsTaken _hands = new();
    private Control _heatRoot = null!;
    private Label _heat = null!;
    private int _sel;
    private bool _sparkleOn;
    private int _shownTenths = -1;
    private double _since = LookEvery;
    private CpuParticles3D? _sparkle;

    private static readonly PickRow[] Rows = [.. DrinkRules.Menu.Select(d => new PickRow(d.Name, DrinkRules.Strength(d), d.Blurb))];

    /// <summary>The menu has Use while it is open (the item controller lets go of it).</summary>
    public static bool TakesUse => Instance is { _menu.IsOpen: true };

    /// <summary>The menu as drawn (checks), "" when shut.</summary>
    public string MenuText => _menu.Text;

    /// <summary>The menu's panel (checks: where it is on the screen).</summary>
    public SidePicker Menu => _menu;

    /// <summary>The heat line as drawn (checks), "" when hidden.</summary>
    public string HeatText => _heatRoot is { Visible: true } ? _heat.Text : "";

    /// <summary>The drink the picker is on (checks).</summary>
    public int Selected => _sel;

    /// <summary>Whether the cool suit's sparkles are on (checks).</summary>
    public bool Sparkling => _sparkle is { Emitting: true };

    public FurconInside(Func<FootPlayer?> player)
    {
        _player = player;
        Name = NodeName;
        Layer = 5;
    }

    public FurconInside() : this(() => null) { }

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
        if (_sparkle != null && IsInstanceValid(_sparkle)) _sparkle.QueueFree();
    }

    public override void _Ready()
    {
        var theme = UiTheme.Get();
        AddChild(_menu);
        _menu.Moved += () => { _sel = _menu.Selected; InteriorManager.Instance?.RefreshPrompt(); };
        _menu.Left += () => InteriorManager.Instance?.RefreshPrompt();
        _menu.Accepted += () => FurconService.Instance?.AskDrink(_sel);
        // the heat: top left under the programme's two lines
        _heatRoot = new VBoxContainer { Position = new Vector2(24, 196), Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore, Theme = theme };
        _heat = Floating(UiTheme.FontSmall, UiTheme.Text);
        _heatRoot.AddChild(_heat);
        AddChild(_heatRoot);
        if (FurconService.Instance is { } svc) { svc.HeatChanged += OnHeat; svc.BarAnswered += OnBar; }
    }

    private static Label Floating(int size, Color color)
    {
        var l = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", color);
        l.AddThemeConstantOverride("outline_size", 4);
        l.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.55f));
        l.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.45f));
        l.AddThemeConstantOverride("shadow_offset_x", 1);
        l.AddThemeConstantOverride("shadow_offset_y", 2);
        l.AddThemeConstantOverride("shadow_outline_size", 6);
        return l;
    }

    // ---- the bar ----------------------------------------------------------------------------------

    private static int BarAt(FootPlayer p)
    {
        if (!p.Indoors || InteriorManager.Instance is not { Current: { } layout, CurrentNode: { } node } || !InteriorGenerator.IsCon(layout.Type)) return -1;
        return Loot.LootService.NearestOf(p, layout, node, t => t == FurnitureType.BarCounter, Reach);
    }

    /// <summary>The lobby's con desk in reach (#2342: registration), an index into the plan's furniture, or -1. A dealer's stall is the same piece: not this one's.</summary>
    private static int DeskAt(FootPlayer p)
    {
        if (!p.Indoors || InteriorManager.Instance is not { Current: { } layout, CurrentNode: { } node } || !InteriorGenerator.IsCon(layout.Type)) return -1;
        return Loot.LootService.NearestOf(p, layout, node, t => t == FurnitureType.ConDesk, Reach, skip: i =>
        {
            var f = layout.Furniture[i];
            int room = InteriorNav.RoomAt(layout.Floors[f.Floor], new Vector2(f.X, f.Z));
            return room < 0 || layout.Floors[f.Floor].Rooms[room].Type != RoomType.Lobby;
        });
    }

    public static Interaction? InteractionFor(FootPlayer p)
    {
        if (Instance == null || FurconService.Instance is not { State.On: true }) return null;
        int i = BarAt(p);
        if (i < 0) return DeskAt(p) is >= 0 and var desk
            ? new Interaction(InputHints.Prompt(PlayerInput.InteractMount, FurconService.Instance.MyBadge ? "Con desk: you are registered, ask what is on" : "Register at the con desk"),
                Outline.Piece(InteriorManager.Instance!.CurrentNode!, desk)) : null;
        var node = InteriorManager.Instance!.CurrentNode!;
        string text = Instance._menu.IsOpen ? $"Order: {DrinkRules.Menu[Instance._sel].Name}" : "Talk to the barman";
        return new Interaction(InputHints.Prompt(PlayerInput.InteractMount, text), Outline.Piece(node, i));
    }

    public static bool TryUse(FootPlayer p)
    {
        if (Instance == null || FurconService.Instance is not { } svc) return false;
        if (svc.State.On && BarAt(p) >= 0)
        {
            if (Instance._menu.IsOpen) svc.AskDrink(Instance._sel);
            else Instance.TalkToBarman(svc, p);
        }
        else if (svc.State.On && DeskAt(p) >= 0) svc.AskRegister();
        else return false;
        return true;
    }

    /// <summary>The barman greets and the menu opens on the drink picked last.</summary>
    private void TalkToBarman(FurconService svc, FootPlayer p)
    {
        bool open = svc.State.Now.Any(i => i.Activity == FurconActivity.Bar);
        string hello = DrinkRules.Greeting(open, svc.MyDrinkWait, !string.IsNullOrEmpty(p.FursuitCode));
        FurconHost.Barman?.Say(hello);
        _menu.Open("The bar", hello, Rows, _sel, "order");
        ShowWait(svc);
        InteriorManager.Instance?.RefreshPrompt();
    }

    private void ShowWait(FurconService svc) => _menu.Status(DrinkRules.WaitLine(svc.MyDrinkWait), svc.MyDrinkWait > 0 ? UiTheme.Warn : UiTheme.Good);

    private void OnBar(long peer, int kind, string line)
    {
        if (!_menu.IsOpen || FurconService.Instance is not { } svc || peer != svc.LocalPeerId) return;
        // served: the menu makes room for the barman handing it over; refused: he says why, the menu stays
        if (kind >= 0) { _menu.Close(); InteriorManager.Instance?.RefreshPrompt(); return; }
        _menu.Says(line);
        ShowWait(svc);
    }

    // ---- the suit's heat --------------------------------------------------------------------------

    private void OnHeat() => _shownTenths = -1;

    private void ShowHeat(int tenths, bool suit)
    {
        _heatRoot.Visible = suit;
        if (!suit || tenths == _shownTenths) return;
        _shownTenths = tenths;
        _heat.Text = $"Suit: {SuitHeatRules.Word(tenths)}  {new string('|', tenths)}{new string('.', 10 - tenths)}";
        _heat.AddThemeColorOverride("font_color", tenths <= 2 ? UiTheme.Good : tenths <= 6 ? UiTheme.Text : UiTheme.Bad);
    }

    private void Sparkle(FootPlayer me, bool on)
    {
        if (on && _sparkle == null)
        {
            _sparkle = new CpuParticles3D
            {
                Name = "FurconSparkle", Emitting = false, Amount = 6, Lifetime = 1.4f, Direction = Vector3.Up, Spread = 40f,
                InitialVelocityMin = 0.2f, InitialVelocityMax = 0.5f, Gravity = Vector3.Zero, ScaleAmountMin = 0.6f, ScaleAmountMax = 1f,
                Mesh = new QuadMesh { Size = new Vector2(0.06f, 0.06f), Material = new StandardMaterial3D
                {
                    AlbedoColor = new Color(0.75f, 0.95f, 1f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
                } },
                EmissionShape = CpuParticles3D.EmissionShapeEnum.Sphere, EmissionSphereRadius = 0.5f,
                Position = new Vector3(0, 1.0f, 0), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            me.AddChild(_sparkle);
        }
        if (_sparkle != null && _sparkle.Emitting != on) _sparkle.Emitting = on;
        _sparkleOn = on;
    }

    // ---- looking ----------------------------------------------------------------------------------

    public override void _Process(double delta)
    {
        _hands.Step(_player(), _menu.IsOpen);
        _since += delta;
        if (_since < LookEvery) return;
        _since = 0;
        Look();
    }

    private void Look()
    {
        var svc = FurconService.Instance;
        if (svc == null || _player() is not { } me || !IsInstanceValid(me) || !svc.State.On)
        {
            _menu.Close();
            _heatRoot.Visible = false;
            if (_sparkleOn && _player() is { } m2 && IsInstanceValid(m2)) Sparkle(m2, false);
            return;
        }
        bool onSite = svc.Site is { } site && site.DistanceTo(me.Global) <= site.RadiusM;
        if (_menu.IsOpen)
        {
            if (BarAt(me) < 0) _menu.Close();
            else ShowWait(svc);
        }
        bool suit = onSite && !string.IsNullOrEmpty(me.FursuitCode);
        ShowHeat(svc.MyTenths, suit);
        Sparkle(me, suit && SuitHeatRules.IsCool(svc.MyTenths) && svc.MyTenths < 3);
    }
}
