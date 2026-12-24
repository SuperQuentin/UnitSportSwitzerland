using Godot;
using UnitSport.Adventure.Rewards;
using UnitSport.Core;
using UnitSport.Ui;

namespace UnitSport.Phone;

/// <summary>
/// Then and now (#2639): an old photo and the one taken again from the same place, one print on the phone with a line to
/// slide between them (<see cref="Page.Pair"/>). Fresh from the shutter it plays once by itself: the old picture whole, then
/// today comes in slowly over it (<see cref="PairReveal"/>). Kept with the shot in the album (<c>PhotoMeta.Spot</c>), it opens
/// again from that photo's "Then and now".
/// </summary>
public partial class PhoneScreens
{
    /// <summary>The ghost over the viewfinder; the controller drives it.</summary>
    internal RephotoGhost Ghost { get; private set; } = null!;
    /// <summary>The camera page's "Old photo" button: holds the old photo up whole, again lets it go (touch, VR).</summary>
    public event Action? ComparePressed;

    private static readonly StringName ThenTex = "then_tex", NowTex = "now_tex", InnerShare = "inner", NowScale = "now_scale", Split = "split";
    private Button _compareButton = null!, _photoPair = null!;
    private Label _compareHint = null!;
    private Control _pair = null!, _pairPrint = null!;
    private ShaderMaterial _pairMat = null!;
    private Label _pairTitle = null!, _pairThen = null!, _pairNow = null!, _pairCaption = null!;
    /// <summary>The share of the picture that shows the old one, and where it glides to.</summary>
    private float _split = 1f, _splitWant = 0.5f, _splitSet = -1f;
    /// <summary>Seconds into the reveal; under 0: over, or never started.</summary>
    private float _reveal = -1f;

    /// <summary>The old photo and the album photo of the pair on show, for the checks and the way back.</summary>
    internal (OldPhoto Then, string Now)? PairShown { get; private set; }
    /// <summary>The pair came straight from the shutter: back goes to the camera, not the album.</summary>
    internal bool PairFresh { get; private set; }
    internal float PairSplit => _split;
    internal bool Revealing => _reveal >= 0f;

    private void BuildGhost(Control page)
    {
        Ghost = new RephotoGhost();
        Ghost.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        page.AddChild(Ghost);
    }

    /// <summary>The compare button (touch and VR, whose cameras have no free key) and the key's line for the others.</summary>
    private void BuildCompare(Control page)
    {
        _compareButton = Small("Old photo", new Color(0.42f, 0.33f, 0.22f, 0.92f), () => ComparePressed?.Invoke());
        _compareButton.Position = new Vector2(124, 69);
        _compareButton.TooltipText = "Look at the old photo";
        _compareButton.FocusMode = Control.FocusModeEnum.None;
        _compareButton.Visible = false;
        page.AddChild(_compareButton);
        _compareHint = KeyLine(() => _vr || _touch ? "" : InputHints.Pad ? "hold LT  the old photo" : "hold right click  the old photo");
        _compareHint.HorizontalAlignment = HorizontalAlignment.Left;
        _compareHint.Position = new Vector2(124, 78);
        _compareHint.Visible = false;
        page.AddChild(_compareHint);
    }

    /// <summary>The compare control shows with the ghost, and only then.</summary>
    internal void ShowCompare(bool on)
    {
        bool glass = _vr || _touch;
        if (_compareButton.Visible != (on && glass)) _compareButton.Visible = on && glass;
        if (_compareHint.Visible != (on && !glass))
        {
            _compareHint.Visible = on && !glass;
            if (on) foreach (var (label, text) in _keyLines) if (label == _compareHint) label.Text = text();
        }
    }

    /// <summary>The middle of the compare button, 0..1, for the checks.</summary>
    internal Vector2 CompareUv() => UvOf(_compareButton);

    private Control BuildPair()
    {
        var col = UiKit.VBox(8);
        var top = UiKit.HBox(16);
        top.AddChild(BackChevron());
        _pairTitle = Big("", 34);
        _pairTitle.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _pairTitle.ClipText = true;
        _pairTitle.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        top.AddChild(_pairTitle);
        col.AddChild(top);

        var frame = new AspectRatioContainer { Ratio = OldPhoto.PrintAspect, SizeFlagsVertical = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        _pairMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://src/Phone/old_photo_pair.gdshader") };
        _pairMat.SetShaderParameter(InnerShare, OldPhotoPictures.Inner);
        var print = new ColorRect { Material = _pairMat, TooltipText = "Tap to move the line", MouseDefaultCursorShape = Control.CursorShape.Hsize };
        _pairPrint = print;
        // the years, on the picture's own corners
        _pairThen = Big("", 34);
        _pairThen.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        _pairThen.OffsetLeft = 44; _pairThen.OffsetTop = -88;
        _pairNow = Big("", 34);
        _pairNow.SetAnchorsPreset(Control.LayoutPreset.BottomRight);
        _pairNow.GrowHorizontal = Control.GrowDirection.Begin;
        _pairNow.OffsetRight = -44; _pairNow.OffsetLeft = -44; _pairNow.OffsetTop = -88;
        print.AddChild(_pairThen);
        print.AddChild(_pairNow);
        frame.AddChild(print);
        col.AddChild(frame);

        _pairCaption = Big("", 24, InkDim);
        _pairCaption.HorizontalAlignment = HorizontalAlignment.Center;
        _pairCaption.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        col.AddChild(_pairCaption);
        col.AddChild(KeyLine(() => _vr || _touch ? "tap the picture  move the line" : InputHints.Pad ? "D-pad  move the line      A  then / now      B  back" : "Left Right  move the line      Enter  then / now      Esc  back"));
        return col;
    }

    /// <summary>Opens the pair of an album photo; <paramref name="reveal"/>: it was taken just now, and plays once. False when it is no pair.</summary>
    internal bool ShowPair(string id, bool reveal)
    {
        if (Items.PhotoStore.Meta(id) is not { } meta || !meta.Spot.StartsWith(OldPhoto.Prefix, StringComparison.Ordinal)
            || OldPhotos.Resolve(meta.Spot) is not { } then || PhoneWallpaper.FullOf(id) is not { } now) return false;
        PairShown = (then, id);
        PairFresh = reveal;
        _pairMat.SetShaderParameter(ThenTex, OldPhotoPictures.Of(then));
        _pairMat.SetShaderParameter(NowTex, now);
        var size = now.GetSize();
        float shape = size.X / Mathf.Max(size.Y, 1f);
        _pairMat.SetShaderParameter(NowScale, shape > OldPhoto.Aspect ? new Vector2(OldPhoto.Aspect / shape, 1f) : new Vector2(1f, shape / OldPhoto.Aspect));
        SetText(_pairTitle, then.Title);
        SetText(_pairThen, then.Year.ToString(System.Globalization.CultureInfo.InvariantCulture));
        SetText(_pairNow, meta.Taken.Length >= 4 ? meta.Taken[..4] : "Now");
        SetText(_pairCaption, then.Caption);
        _reveal = reveal ? 0f : -1f;
        _split = reveal ? 1f : 0.5f;
        _splitWant = _split;
        ShowPage(Page.Pair);
        TickPair(0f);
        return true;
    }

    /// <summary>
    /// A finger, the mouse or a VR fingertip on the picture, in the inner screen's pixels: the line goes under it. A press must
    /// be on the picture (false: it is not, or this is another page); a drag holds the line to its edges.
    /// </summary>
    internal bool DragPair(Vector2 at, bool press)
    {
        if (Shown != Page.Pair) return false;
        var place = _pairPrint.GetGlobalTransformWithCanvas().AffineInverse() * at;
        if (_pairPrint.Size.X <= 0f || press && !new Rect2(Vector2.Zero, _pairPrint.Size).HasPoint(place)) return false;
        _reveal = -1f;
        _splitWant = Mathf.Clamp((place.X / _pairPrint.Size.X - 0.5f) / OldPhotoPictures.Inner.X + 0.5f, 0f, 1f);
        return true;
    }

    /// <summary>A point of the picture on the inner screen, 0..1 (<paramref name="share"/> across it), for the checks.</summary>
    internal Vector2 PairUv(float share) =>
        _pairPrint.GetGlobalTransformWithCanvas() * new Vector2(((share - 0.5f) * OldPhotoPictures.Inner.X + 0.5f) * _pairPrint.Size.X, _pairPrint.Size.Y / 2) / (Vector2)Inner.Size;

    /// <summary>The line moves by a share of the picture.</summary>
    internal void MovePair(float by)
    {
        _reveal = -1f;
        _splitWant = Mathf.Clamp(_splitWant + by, 0f, 1f);
    }

    /// <summary>All of the old one, or all of today's.</summary>
    internal void FlipPair()
    {
        _reveal = -1f;
        _splitWant = _splitWant > 0.5f ? 0f : 1f;
    }

    private void TickPair(float dt)
    {
        if (_reveal >= 0f)
        {
            _reveal += dt;
            _split = _splitWant = PairReveal.SplitAt(_reveal);
            if (_reveal >= PairReveal.Seconds) _reveal = -1f;
        }
        else
        {
            _split = Mathf.Lerp(_split, _splitWant, MathX.Damp(9f, dt));
            if (Mathf.Abs(_split - _splitWant) < 0.001f) _split = _splitWant;
        }
        if (_split == _splitSet) return;
        _splitSet = _split;
        _pairMat.SetShaderParameter(Split, _split);
        // each year fades as its picture goes
        _pairThen.Modulate = new Color(1, 1, 1, Mathf.Clamp(_split / 0.15f, 0f, 1f));
        _pairNow.Modulate = new Color(1, 1, 1, Mathf.Clamp((1f - _split) / 0.15f, 0f, 1f));
    }

    /// <summary>The photo viewer's "Then and now" shows on a photo that matched an old one.</summary>
    private void OfferPair(string id) =>
        _photoPair.Visible = Items.PhotoStore.Meta(id) is { } m && m.Spot.StartsWith(OldPhoto.Prefix, StringComparison.Ordinal) && OldPhotos.Resolve(m.Spot) != null;
}
