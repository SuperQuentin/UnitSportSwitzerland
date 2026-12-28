using Godot;
using UnitSport.Core;
using UnitSport.Ui;

namespace UnitSport.Adventure.Story;

/// <summary>
/// What a cutscene draws over its picture (#2622): black for the way in, the cuts' fades and the way out, film bars, a card (a
/// place, a title), how to skip; and in VR the picture itself, framed on the UI panel in front of the player, whose view it never
/// moves. The subtitles are the talk panel's (<see cref="StoryDialogue.Caption"/>), lifted over this meanwhile. While it is open
/// the HUD's layers are moved off the screen: their own <c>Visible</c> is theirs, so what opened or closed meanwhile is right
/// when they come back.
/// </summary>
public sealed partial class CutsceneScreen : CanvasLayer
{
    // over every HUD layer, under the menus (40); the talk panel between
    private const int Over = 38, Subtitles = Over + 1, UnderChat = 14, MenusFrom = 40;
    private const float InSeconds = 0.25f, OutSeconds = 0.4f, BarShare = 0.07f, CardSeconds = 3.5f, CardFade = 0.4f, TitleShare = 0.8f;
    private static readonly Vector2 Away = new(0, 100_000);

    private Control _root = null!, _bars = null!, _corner = null!;
    private ColorRect _black = null!, _back = null!, _top = null!, _bottom = null!;
    private TextureRect _picture = null!, _print = null!;
    private ColorRect _printBack = null!;
    private SubViewport? _view;
    private VBoxContainer _place = null!, _title = null!;
    private Label _placeText = null!, _placeSub = null!, _titleText = null!, _titleSub = null!, _hint = null!;
    private ProgressBar _hold = null!;
    private Button _skip = null!;

    private readonly Dictionary<CanvasLayer, Vector2> _away = new();
    private bool _open, _framed, _again, _chat, _dirty = true;
    private float _veil, _stay;
    private int _panelLayer;

    public CutsceneScreen()
    {
        Name = "CutsceneScreen";
        Layer = Over;
    }

    /// <summary>The skip button of a touch screen.</summary>
    public event Action? SkipPressed;

    /// <summary>It has been all black since it opened: the view behind may change.</summary>
    public bool Covered { get; private set; }
    /// <summary>How black it is now, 0..1.</summary>
    public float Black => _black.Visible ? _black.Color.A : 0;
    public string HintText => _hint.Text;
    /// <summary>The card on the picture now, or empty.</summary>
    public string CardText => _place.Visible ? _placeText.Text : _title.Visible ? _titleText.Text : "";
    /// <summary>Where the card is, as a share of the screen: its middle, and whether all of it is on the screen.</summary>
    public (Vector2 Middle, bool Whole) CardPlace
    {
        get
        {
            var r = (_title.Visible ? _title : _place).GetRect();
            return (r.GetCenter() / _root.Size, new Rect2(Vector2.Zero, _root.Size).Encloses(r));
        }
    }
    /// <summary>The old photo that is the picture now, or empty.</summary>
    public string PrintShown => _printBack.Visible ? _printId : "";
    private string _printId = "";
    /// <summary>The HUD layers off the screen now.</summary>
    public int HudAway => _away.Count;
    /// <summary>The VR picture, or null on a flat screen.</summary>
    public SubViewport? Picture => _view;

    public override void _Ready()
    {
        _root = new Control { Theme = UiTheme.Get(), MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);
        _back = Rect(_root);
        _picture = new TextureRect
        {
            MouseFilter = Control.MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, Visible = false,
        };
        _picture.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(_picture);
        _printBack = Rect(_root);
        _print = new TextureRect
        {
            MouseFilter = Control.MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        };
        _print.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _print.AnchorTop = BarShare + 0.02f;
        _print.AnchorBottom = 1 - BarShare - 0.02f;
        _printBack.AddChild(_print);
        _printBack.Visible = false;
        _black = Rect(_root);
        _bars = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        _bars.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(_bars);
        _top = Rect(_bars);
        _top.AnchorBottom = BarShare;
        _bottom = Rect(_bars);
        _bottom.AnchorTop = 1 - BarShare;

        (_place, _placeText, _placeSub) = CardOf(UiTheme.FontHeading, HorizontalAlignment.Left);
        _place.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
        _place.AnchorTop = _place.AnchorBottom = BarShare;
        _place.OffsetLeft = 48;
        _place.OffsetTop = 28;
        (_title, _titleText, _titleSub) = CardOf(UiTheme.FontTitle, HorizontalAlignment.Center);
        _title.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center);   // the anchors alone would keep it where it is, in the corner
        _title.GrowHorizontal = Control.GrowDirection.Both;
        _title.GrowVertical = Control.GrowDirection.Both;
        _titleText.AutowrapMode = TextServer.AutowrapMode.WordSmart;

        var corner = UiKit.VBox(4);
        corner.MouseFilter = Control.MouseFilterEnum.Ignore;
        corner.SetAnchorsPreset(Control.LayoutPreset.BottomRight);
        corner.GrowHorizontal = Control.GrowDirection.Begin;
        corner.GrowVertical = Control.GrowDirection.Begin;
        corner.OffsetRight = -28;
        corner.OffsetBottom = -14;
        _hint = UiKit.Text("", UiTheme.FontSmall, UiTheme.Text, align: HorizontalAlignment.Right);
        Outlined(_hint);
        corner.AddChild(_hint);
        _hold = new ProgressBar { ShowPercentage = false, MaxValue = 1, Step = 0, CustomMinimumSize = new Vector2(150, 5), MouseFilter = Control.MouseFilterEnum.Ignore };
        corner.AddChild(_hold);
        _skip = UiKit.Button("Skip", minWidth: 110);
        _skip.FocusMode = Control.FocusModeEnum.None;
        _skip.Pressed += () => SkipPressed?.Invoke();
        corner.AddChild(_skip);
        _root.AddChild(_corner = corner);
        PlayerInput.DeviceChanged += Redo;
        SetProcess(false);
    }

    public override void _ExitTree()
    {
        PlayerInput.DeviceChanged -= Redo;
        HudBack();
    }

    private void Redo() => _dirty = true;

    private static ColorRect Rect(Control into)
    {
        var r = new ColorRect { Color = Colors.Black, MouseFilter = Control.MouseFilterEnum.Ignore };
        r.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        into.AddChild(r);
        return r;
    }

    private static void Outlined(Label l)
    {
        l.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.75f));
        l.AddThemeConstantOverride("outline_size", 6);
    }

    private (VBoxContainer, Label, Label) CardOf(int size, HorizontalAlignment align)
    {
        var box = UiKit.VBox(2);
        box.MouseFilter = Control.MouseFilterEnum.Ignore;
        box.Visible = false;
        var text = UiKit.Text("", size, UiTheme.Text, bold: true, align: align);
        var sub = UiKit.Text("", UiTheme.FontSpeech, UiTheme.Text, align: align);
        Outlined(text);
        Outlined(sub);
        box.AddChild(text);
        box.AddChild(sub);
        _root.AddChild(box);
        return (box, text, sub);
    }

    // ---- open and shut --------------------------------------------------------------------------------------------

    /// <summary>To black, the HUD off the screen. <paramref name="framed"/>: in VR, on the panel, at once.</summary>
    public void Open(bool framed)
    {
        _open = true;
        _framed = framed;
        Covered = framed;
        _veil = framed ? 1 : _root.Visible ? _black.Color.A : 0;
        _again = false;
        _dirty = true;
        _back.Visible = framed;
        _black.Visible = true;
        _black.Color = Colors.Black with { A = _veil };
        _bars.Visible = !framed && _veil > 0;
        _place.Visible = _title.Visible = _corner.Visible = false;
        _root.Visible = true;
        Layer = Over;
        if (StoryDialogue.Instance is { } panel && _panelLayer == 0)
        {
            _panelLayer = panel.Layer;
            panel.Layer = Subtitles;
        }
        _chat = false;
        HudAwayNow();
        SetProcess(true);
    }

    /// <summary>VR: what this camera sees, as the framed picture. The camera is moved into its view.</summary>
    public void Frame(Camera3D camera)
    {
        _view?.QueueFree();
        AddChild(_view = new SubViewport
        {
            Name = "Picture", Size = new Vector2I(1280, 720), RenderTargetUpdateMode = SubViewport.UpdateMode.Always, HandleInputLocally = false,
        });
        camera.Reparent(_view);
        camera.MakeCurrent();
        _picture.Texture = _view.GetTexture();
        _picture.Visible = true;
    }

    /// <summary>The cutscene is over: the game's view is back behind the black, which opens on it; the HUD with it.</summary>
    /// <param name="hold">Seconds it may stay black: another cutscene comes next, or the players are being put down elsewhere.</param>
    public void Close(float hold = 0)
    {
        if (!_open) return;
        _open = false;
        Covered = false;
        HudBack();
        if (StoryDialogue.Instance is { } panel && _panelLayer != 0) panel.Layer = _panelLayer;
        _panelLayer = 0;
        _picture.Visible = false;
        _picture.Texture = null;
        _printBack.Visible = false;
        _view?.QueueFree();
        _view = null;
        _bars.Visible = _back.Visible = _place.Visible = _title.Visible = _corner.Visible = false;
        _veil = _framed ? 0 : 1;
        _stay = _framed ? 0 : hold;
        Fade();
    }

    /// <summary>The black it held after a cutscene (<see cref="Close"/>) may open now.</summary>
    public void Release() => _stay = Mathf.Min(_stay, 0.3f);

    private void Fade()
    {
        _black.Color = Colors.Black with { A = _veil };
        if (_open || _veil > 0) return;
        _root.Visible = false;
        SetProcess(false);
    }

    public override void _Process(double delta)
    {
        float dt = (float)(delta / Math.Max(1e-3, Engine.TimeScale));
        if (!_open)
        {
            _stay -= dt;
            if (_stay > 0) return;
            _veil = Mathf.MoveToward(_veil, 0, dt / OutSeconds);
            Fade();
            return;
        }
        if (!Covered)
        {
            _veil = Mathf.MoveToward(_veil, 1, dt / InSeconds);
            _black.Color = Colors.Black with { A = _veil };
            Covered = _veil >= 1;
            _bars.Visible = Covered;
        }
        bool chat = ChatUi.Instance is { IsTyping: true };
        if (chat == _chat) return;
        // the chat opened over it: its layers come back, on the VR panel over the picture
        _chat = chat;
        Layer = chat ? UnderChat : Over;
        HudAwayNow();
    }

    // ---- the HUD ----------------------------------------------------------------------------------------------------

    private bool Stays(CanvasLayer l) => l == this || l.Layer >= MenusFrom || l is StoryDialogue
        || _chat && ChatUi.Instance is { } chat && (l == chat || chat.IsAncestorOf(l));

    private void HudAwayNow()
    {
        if (_away.Count == 0) GetTree().NodeAdded += OnNodeAdded;
        foreach (var node in GetTree().Root.FindChildren("*", nameof(CanvasLayer), true, false))
            if (node is CanvasLayer l) Send(l);
        if (_away.Count == 0) GetTree().NodeAdded -= OnNodeAdded;
    }

    private void Send(CanvasLayer l)
    {
        bool stays = Stays(l);
        if (stays == !_away.ContainsKey(l)) return;
        if (stays)
        {
            l.Offset = _away[l];
            _away.Remove(l);
            return;
        }
        _away[l] = l.Offset;
        l.Offset += Away;
    }

    private void OnNodeAdded(Node node)
    {
        if (_open && node is CanvasLayer l) Send(l);
    }

    private void HudBack()
    {
        if (_away.Count == 0) return;
        if (IsInsideTree()) GetTree().NodeAdded -= OnNodeAdded;
        foreach (var (l, was) in _away) if (IsInstanceValid(l)) l.Offset = was;
        _away.Clear();
    }

    // ---- each frame of the film ----------------------------------------------------------------------------------------

    /// <summary>A new shot: its card, and the print that takes the picture's place.</summary>
    public void Card(CutShot shot)
    {
        var print = shot.Picture is { } id ? Rewards.OldPhotos.Resolve(id) : null;
        _printBack.Visible = print != null;
        if (print != null) (_printId, _print.Texture) = (print.Id, Phone.OldPhotoPictures.Of(print));
        _place.Visible = _title.Visible = false;
        if (shot.Card is not { Length: > 0 } card) return;
        var (box, text, sub) = shot.CardTitle ? (_title, _titleText, _titleSub) : (_place, _placeText, _placeSub);
        text.Text = card;
        if (shot.CardTitle)
        {
            // as wide as its words, and over two lines when they would run off the picture
            float words = text.GetThemeFont("font").GetStringSize(card, fontSize: text.GetThemeFontSize("font_size")).X + 12;
            text.CustomMinimumSize = new Vector2(Mathf.Min(Mathf.Ceil(words), _root.Size.X * TitleShare), 0);
        }
        sub.Text = shot.CardSub ?? "";
        sub.Visible = sub.Text.Length > 0;
        box.Modulate = Colors.Transparent;
        box.Visible = true;
    }

    /// <summary>How black the picture is, and how far into its shot: the card fades in and out by itself.</summary>
    public void Show(float black, double into, double length, bool open)
    {
        if (!Covered) return;
        _black.Color = Colors.Black with { A = black };
        _corner.Visible = open;
        var box = _place.Visible ? _place : _title.Visible ? _title : null;
        if (box == null) return;
        // a title stands as long as its shot, a place a few seconds
        double stays = box == _title ? length : Math.Min(length, CardSeconds);
        box.Modulate = new Color(1, 1, 1, (float)Math.Clamp(Math.Min(into, stays - into) / CardFade, 0, 1));
    }

    /// <summary>What to press to skip on the device in hand, and how far a hold is; the words are set on a change only.</summary>
    public void Hint(float held, bool again)
    {
        _hold.Value = Math.Clamp(held, 0, 1);
        if (again != _again) _dirty = true;
        if (!_dirty) return;
        _dirty = false;
        _again = again;
        bool touch = InputHints.Touch;
        _skip.Visible = touch;
        _skip.Text = again ? "Skip?" : "Skip";
        _hint.Visible = _hold.Visible = !touch;
        string back = InputHints.Pad ? InputHints.Button(JoyButton.B) : InputHints.Keyboard(Key.Escape);
        _hint.Text = again ? $"[{back}] again to skip" : InputHints.Prompt(PlayerInput.InteractMount, "Hold to skip");
    }
}
