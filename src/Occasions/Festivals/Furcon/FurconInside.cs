using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The local player's side of the convention's insides (#2342, phase 2): E at the con desk registers (<c>FurconService.Desk</c>); E at the bar counter orders the drink picked (Use steps to the next one,
/// the alcohol-free three first; a pad's Y and Use, a VR hand reaching the counter, like every interaction), with a small list of the menu while
/// at the counter; the suit's heat as one floating line top left for a suit wearer on site (text rebuilt only when the tenth changes); and, while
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
    private Control _menu = null!, _heatRoot = null!;
    private readonly Label[] _lines = new Label[DrinkRules.Menu.Length];
    private Label _head = null!, _heat = null!;
    private int _sel;
    private bool _near, _useWas, _suitOn, _sparkleOn;
    private int _shownTenths = -1;
    private double _since = LookEvery;
    private CpuParticles3D? _sparkle;

    /// <summary>The picker has Use while the local player is at the counter (the item controller lets go of it).</summary>
    public static bool TakesUse => Instance is { _near: true };

    /// <summary>The menu lines as drawn (checks), "" when hidden.</summary>
    public string MenuText => _menu is { Visible: true } ? string.Join("\n", _lines.Select(l => l.Text)) : "";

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
        // the menu: bottom centre, a list of floating lines (no box), the picked one lit
        _menu = new VBoxContainer { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore, Theme = theme };
        _menu.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _menu.GrowHorizontal = Control.GrowDirection.Both;
        _menu.GrowVertical = Control.GrowDirection.Begin;
        _menu.OffsetBottom = -150;
        _menu.AddThemeConstantOverride("separation", 2);
        _head = Floating(UiTheme.FontSmall, UiTheme.TextDim);
        _head.HorizontalAlignment = HorizontalAlignment.Center;
        _menu.AddChild(_head);
        for (int i = 0; i < _lines.Length; i++)
        {
            _lines[i] = Floating(UiTheme.FontBody, UiTheme.Text);
            _lines[i].HorizontalAlignment = HorizontalAlignment.Center;
            _menu.AddChild(_lines[i]);
        }
        AddChild(_menu);
        // the heat: top left under the programme's two lines
        _heatRoot = new VBoxContainer { Position = new Vector2(24, 196), Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore, Theme = theme };
        _heat = Floating(UiTheme.FontSmall, UiTheme.Text);
        _heatRoot.AddChild(_heat);
        AddChild(_heatRoot);
        RedrawMenu();
        if (FurconService.Instance is { } svc) svc.HeatChanged += OnHeat;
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
        var drink = DrinkRules.Menu[Instance._sel];
        string text = InputHints.Prompt(PlayerInput.InteractMount, $"Order {drink.Name}") + $"   {InputHints.Tag(PlayerInput.UseItem)} next drink";
        return new Interaction(text, Outline.Piece(node, i));
    }

    public static bool TryUse(FootPlayer p)
    {
        if (Instance == null || FurconService.Instance is not { } svc) return false;
        if (BarAt(p) >= 0) svc.AskDrink(Instance._sel);
        else if (svc.State.On && DeskAt(p) >= 0) svc.AskRegister();
        else return false;
        return true;
    }

    private void RedrawMenu()
    {
        _head.Text = "The bar: free, one every 20 minutes, alcohol-free first";
        for (int i = 0; i < _lines.Length; i++)
        {
            var d = DrinkRules.Menu[i];
            _lines[i].Text = $"{(i == _sel ? "> " : "  ")}{d.Name}{(d.Alcoholic ? $"  ({d.Abv:P0})" : "")}";
            _lines[i].AddThemeColorOverride("font_color", i == _sel ? UiTheme.Amber : d.Alcoholic ? UiTheme.TextDim : UiTheme.Text);
        }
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
        if (_near)
        {
            // Use steps to the next drink, on the press
            bool use = PlayerInput.Held(PlayerInput.UseItem);
            if (use && !_useWas) { _sel = DrinkRules.Next(_sel); RedrawMenu(); }
            _useWas = use;
        }
        else _useWas = true;   // a press that began away from the bar is not a step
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
            _near = false;
            _menu.Visible = false;
            _heatRoot.Visible = false;
            if (_sparkleOn && _player() is { } m2 && IsInstanceValid(m2)) Sparkle(m2, false);
            return;
        }
        bool onSite = svc.Site is { } site && site.DistanceTo(me.Global) <= site.RadiusM;
        bool bar = onSite && BarAt(me) >= 0;
        _near = bar;
        _menu.Visible = bar;
        bool suit = onSite && !string.IsNullOrEmpty(me.FursuitCode);
        ShowHeat(svc.MyTenths, suit);
        Sparkle(me, suit && SuitHeatRules.IsCool(svc.MyTenths) && svc.MyTenths < 3);
    }
}
