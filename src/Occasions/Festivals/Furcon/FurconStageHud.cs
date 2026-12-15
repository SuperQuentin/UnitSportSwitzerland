using Godot;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The ballroom's contest and show text on screen (#2342, phase 4), only while the local player stands in the ballroom (<c>ui/style-guide</c> 6: floating
/// outlined text, no box, except the results card, a glass panel): top centre the contest's line (sign-ups and their countdown, the dancer on with the
/// time left and the room's cheers, "your turn" for the dancer), the results card after a round (the places, the cheers, the spookiest suit), and at the
/// bottom the puppets' subtitle while the show plays. Text is rebuilt four times a second and assigned only when it differs
/// (<c>perf-no-per-frame-allocations</c>); nothing is shown anywhere else.
/// </summary>
public partial class FurconStageHud : CanvasLayer
{
    public const string NodeName = "FurconStageHud";

    public static FurconStageHud? Instance { get; private set; }

    private readonly Func<FootPlayer?> _player;
    private Label _line = null!, _subtitle = null!, _card = null!;
    private PanelContainer _cardPanel = null!;
    private double _since = 1;

    /// <summary>The contest line as drawn (checks), "" when hidden.</summary>
    public string LineText => _line is { Visible: true } ? _line.Text : "";

    /// <summary>The results card as drawn (checks), "" when hidden.</summary>
    public string CardText => _cardPanel is { Visible: true } ? _card.Text : "";

    /// <summary>The subtitle as drawn (checks), "" when hidden.</summary>
    public string SubtitleText => _subtitle is { Visible: true } ? _subtitle.Text : "";

    public FurconStageHud(Func<FootPlayer?> player)
    {
        _player = player;
        Name = NodeName;
        Layer = 5;
    }

    public FurconStageHud() : this(() => null) { }

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    public override void _Ready()
    {
        var theme = UiTheme.Get();
        _line = Floating(UiTheme.FontBody, UiTheme.Text, theme);
        _line.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _line.Position = new Vector2(-300, 64);
        _line.Size = new Vector2(600, 32);
        _line.HorizontalAlignment = HorizontalAlignment.Center;
        AddChild(_line);
        _subtitle = Floating(UiTheme.FontBody, UiTheme.Text, theme);
        _subtitle.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _subtitle.Position = new Vector2(-420, -250);
        _subtitle.Size = new Vector2(840, 40);
        _subtitle.HorizontalAlignment = HorizontalAlignment.Center;
        _subtitle.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        AddChild(_subtitle);
        _cardPanel = new PanelContainer { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore, Theme = theme };
        _cardPanel.AddThemeStyleboxOverride("panel", UiTheme.GlassPanel());
        _cardPanel.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _cardPanel.Position = new Vector2(-170, 110);
        _card = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
        _card.AddThemeFontSizeOverride("font_size", UiTheme.FontBody);
        _cardPanel.AddChild(_card);
        AddChild(_cardPanel);
    }

    private static Label Floating(int size, Color color, Theme theme)
    {
        var l = new Label { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false, Theme = theme };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", color);
        l.AddThemeConstantOverride("outline_size", 6);
        l.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.7f));
        return l;
    }

    public override void _Process(double delta)
    {
        _since += delta;
        if (_since < 0.25) return;
        _since = 0;
        Look();
    }

    private void Look()
    {
        var svc = FurconService.Instance;
        var stage = FurconStage.Instance;
        bool here = svc != null && svc.State.On && stage != null && _player() is { } me && IsInstanceValid(me) && stage.InRoom(me);
        if (!here)
        {
            Set(_line, "");
            Set(_subtitle, "");
            _cardPanel.Visible = false;
            return;
        }
        double now = FurconService.SharedNow();
        var c = svc!.Contest;
        string line = c.Phase switch
        {
            ContestPhase.SignUp => $"Dance contest: {c.Peers.Length} entered, sign-ups close in {Math.Max(0, (int)(c.SignUpEnds - now))} s{(c.SignedUp ? " (you are on the list)" : " (sign up at the stand)")}",
            ContestPhase.Turn when c.DancerPeer == svc.LocalPeerId => $"Your turn: dance on the stage or the floor before it! {Math.Max(0, (int)c.TurnLeft(now))} s left, {ContestRules.Cheers(c.DancerCheers)} cheers",
            ContestPhase.Turn => c.Cheering(now)
                ? $"Dancing: {c.DancerName} ({c.Turn + 1}/{c.Peers.Length}), {Math.Max(0, (int)c.TurnLeft(now))} s left, {ContestRules.Cheers(c.DancerCheers)} cheers{(c.Cheered ? " (you cheered)" : "")}"
                : $"Next dancer: {c.DancerName}",
            _ => "",
        };
        Set(_line, line);
        string sub = stage!.Subtitle;
        Set(_subtitle, sub);
        string card = c.Phase == ContestPhase.Results ? Results(c) : "";
        if (card != _card.Text) _card.Text = card;
        _cardPanel.Visible = card.Length > 0;
    }

    private static void Set(Label l, string text)
    {
        if (l.Text != text) l.Text = text;
        l.Visible = text.Length > 0;
    }

    /// <summary>The results card: places first, then the rest, with the cheers; the spookiest suit under the Halloween edition.</summary>
    public static string Results(ContestView c)
    {
        var order = Enumerable.Range(0, c.Peers.Length).OrderBy(i => c.Places[i] == 0 ? 9 : c.Places[i]).ThenByDescending(i => c.Cheers[i]).ToArray();
        var sb = new System.Text.StringBuilder("Dance contest: results\n");
        foreach (int i in order)
        {
            string place = c.Places[i] > 0 ? $"{c.Places[i]}." : "-";
            sb.Append(place).Append(' ').Append(c.Names[i]).Append(": ").Append(ContestRules.Cheers(c.Cheers[i])).Append(" cheers");
            if (c.Spooky && i == c.Spookiest) sb.Append(" (spookiest suit)");
            sb.Append('\n');
        }
        return sb.ToString().TrimEnd();
    }
}
