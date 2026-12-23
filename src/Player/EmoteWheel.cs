using Godot;
using UnitSport.Avatar.Face;
using UnitSport.Core;
using UnitSport.Ui;

namespace UnitSport.Player;

/// <summary>
/// The emote wheel (#404): hold B (D-pad up on a pad) on foot, aim at an emote with the mouse or
/// the right stick, let go to play it. Pages of ten: the mouse wheel, Q / E or the D-pad / left
/// stick left and right turn them. A quick tap with nothing aimed stops the emote being played, or
/// plays the last one again. What is picked is only <see cref="FootPlayer.DanceId"/>, already
/// replicated; every peer draws the move off the shared clock. After the emotes come the Faces pages
/// (#2168, <see cref="HeldFaces.Pages"/>): a face picked there is held (<see cref="FootPlayer.SetHeldFace"/>)
/// and leaves the dance as it is. With the phone's camera up (#2342) the emotes one hand can do play round it and the others are greyed; with the phone
/// folded or open every emote is, the faces never. Each slot shows that face on the big-eyed anime preset, in the player's skin and eye colour.
/// </summary>
public partial class EmoteWheel : CanvasLayer
{
    private const float TapSeconds = 0.25f;
    private static readonly StringName NLookLeft = PlayerInput.LookLeft, NLookRight = PlayerInput.LookRight,
        NLookUp = PlayerInput.LookUp, NLookDown = PlayerInput.LookDown;

    private readonly Func<FootPlayer?> _player;
    private WheelDrawing _view = null!;
    private Vector2 _aim;
    private double _openedAt;
    private int _lastEmote = -1;
    /// <summary>Opened from the quick menu (#840): no key is held, so it stays open until a pick (click, A) or Esc.</summary>
    private bool _latched;

    public EmoteWheel(Func<FootPlayer?> player) => _player = player;
    public EmoteWheel() : this(() => null) { }

    public bool IsOpen => _view.Visible;

    /// <summary>The page shown, for the checks.</summary>
    internal int Page => _view.Page;

    /// <summary>The player's wheel is up: the phone leaves it the keys.</summary>
    public static bool AnyOpen { get; private set; }

    public override void _Ready()
    {
        Layer = 6;
        _view = new WheelDrawing { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        _view.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_view);
    }

    public override void _ExitTree()
    {
        if (IsOpen) UiFocus.Set(this, AnyOpen = false);
    }

    /// <summary>The local body if it may emote now: on foot, upright, not holding the hammer (its D-pad up turns the piece).</summary>
    private FootPlayer? Emoter =>
        _player() is { IsViewing: true } p && p.CanEmote && p.HeldItemId != (int)Items.ItemId.Hammer ? p : null;

    /// <summary>Whether the body may emote now (the quick menu greys its wedge otherwise, #840).</summary>
    public bool CanOpen => Emoter != null;

    public override void _UnhandledInput(InputEvent e)
    {
        if (IsOpen || UiFocus.TextEntryActive || !e.IsActionPressed(PlayerInput.EmoteWheel) || e.IsEcho() || ShootingRange.RangeSession.Held) return;
        if (Open(latched: false)) GetViewport().SetInputAsHandled();
    }

    /// <summary>
    /// Opens the wheel. <paramref name="latched"/>: from the quick menu (#840), where no key is held, so
    /// it stays open until a pick. False when the body may not emote now.
    /// </summary>
    public bool Open(bool latched)
    {
        if (IsOpen || Emoter is not { } p) return false;
        _latched = latched;
        _aim = Vector2.Zero;
        _view.Highlight = -1;
        _view.Playing = p.Emote;
        _view.Held = p.HeldExpression;
        _view.Player = p;
        // back on the Faces page last used, else the emote being played
        if (!_view.FacePage && p.Emote >= 0) _view.Page = Avatar.HumanMeshBuilder.EmotePageOf(p.Emote);
        _view.Look(p.WalkPalette.Appearance);
        _view.Visible = true;
        _view.QueueRedraw();
        _openedAt = GameClock.Now;
        // in VR the right hand aims, from where it is now (#437)
        if (XR.XrSession.Active) XR.XrSession.ZeroHandAim();
        UiFocus.Set(this, AnyOpen = true);
        return true;
    }

    public override void _Input(InputEvent e)
    {
        if (!IsOpen) return;
        switch (e)
        {
            case InputEventMouseMotion m:
                // the pointer stays captured; its motion pushes a virtual stick, as the quick wheel's
                _aim = (_aim + m.Relative / 90f).LimitLength(1.2f);
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp }:
                TurnPage(-1);
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelDown }:
                TurnPage(1);
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }:
                Close(choose: true);
                break;
            case InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Q }:
                TurnPage(-1);
                break;
            case InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.E }:
                TurnPage(1);
                break;
            default:
                if (e.IsActionReleased(PlayerInput.EmoteWheel) && !_latched) Close(choose: true);
                else if (_latched && e.IsActionPressed("ui_accept") && !e.IsEcho()) Close(choose: true);
                else if (e.IsActionPressed("ui_left") && !e.IsEcho()) TurnPage(-1);
                else if (e.IsActionPressed("ui_right") && !e.IsEcho()) TurnPage(1);
                else if (e.IsActionPressed(PlayerInput.Menu) || e.IsActionPressed("ui_cancel")) Close(choose: false);
                else return;
                break;
        }
        GetViewport().SetInputAsHandled();
    }

    private void TurnPage(int by)
    {
        _view.Page = Mathf.PosMod(_view.Page + by, WheelDrawing.PageCount);
        _view.Highlight = -1;
        _aim = Vector2.Zero;
        _view.QueueRedraw();
    }

    private void Close(bool choose)
    {
        if (!IsOpen) return;
        _view.Visible = false;
        UiFocus.Set(this, AnyOpen = false);
        if (!choose || Emoter is not { } p) return;
        if (_view.Highlight >= 0 && _view.FacePage)
        {
            // a face: held, and whatever dance is on goes on
            p.SetHeldFace(HeldFaces.Pages[_view.FacePageIndex][_view.Highlight]);
        }
        else if (_view.Highlight >= 0)
        {
            int emote = Avatar.HumanMeshBuilder.EmoteAt(_view.Page, _view.Highlight);
            if (emote < 0 || !p.DanceFitsPhone(FootPlayer.EmoteDanceBase + emote)) return;
            p.DanceId = FootPlayer.EmoteDanceBase + emote;
            _lastEmote = emote;
        }
        else if (GameClock.Now - _openedAt < TapSeconds && !_latched)
        {
            // a tap: stop whatever dance is on, else the last emote again
            if (p.DanceId != 0) p.DanceId = 0;
            else if (_lastEmote >= 0 && p.DanceFitsPhone(FootPlayer.EmoteDanceBase + _lastEmote)) p.DanceId = FootPlayer.EmoteDanceBase + _lastEmote;
        }
    }

    public override void _Process(double delta)
    {
        if (!IsOpen) return;
        if (Emoter == null) { Close(choose: false); return; }
        // the right stick aims directly; it has no captured-pointer drift to accumulate
        var stick = Input.GetVector(NLookLeft, NLookRight, NLookUp, NLookDown);
        if (stick.Length() > 0.5f) _aim = stick;
        // in VR the right hand points at a slot, as a stick would (#437)
        else if (XR.XrSession.Active) _aim = XR.XrSession.HandAim.LimitLength(1.2f);
        int count = _view.SlotsOnPage;
        int before = _view.Highlight;
        _view.Highlight = Radial.Aimed(_aim, count);
        if (_view.Highlight != before) _view.QueueRedraw();
    }

    /// <summary>
    /// The ring: one sector per emote of the page, the first at the top, clockwise; the name of the aimed
    /// one in the middle. On a Faces page each sector has the face over its name, drawn by the face shader
    /// itself (<c>shaders/body/face_icon.gdshader</c>, one material per slot, set when the page turns).
    /// </summary>
    private partial class WheelDrawing : Control
    {
        private const float Inner = 70f, Outer = 210f, IconSize = 46f;
        /// <summary>The face preset the icons wear: 0, anime, the big-eyed one.</summary>
        private const int IconFace = 0;
        public int Highlight = -1, Page, Playing = -1;
        public FaceExpression Held;
        /// <summary>Whose wheel it is: what its phone leaves of the emotes.</summary>
        public FootPlayer? Player;

        private static int EmotePageCount => Avatar.HumanMeshBuilder.EmotePages.Length;
        public static int PageCount => EmotePageCount + HeldFaces.Pages.Length;
        public bool FacePage => Page >= EmotePageCount;
        public int FacePageIndex => Page - EmotePageCount;

        private static readonly StringName UEyes = "face_eyes", UMouth = "face_mouth", UMood = "face_mood", UExtra = "face_extra",
            UCode = "face_code", UIris = "iris", USkin = "skin";
        private readonly ColorRect[] _icons = new ColorRect[Avatar.HumanMeshBuilder.EmotesPerPage];
        private int _iconsPage = -1;
        private Avatar.Appearance? _look;

        public int SlotsOnPage => FacePage ? HeldFaces.Pages[FacePageIndex].Length : Avatar.HumanMeshBuilder.EmoteSlots(Page);

        public override void _Ready()
        {
            var shader = GD.Load<Shader>("res://shaders/body/face_icon.gdshader");
            for (int i = 0; i < _icons.Length; i++)
            {
                _icons[i] = new ColorRect
                {
                    Size = new Vector2(IconSize, IconSize),
                    MouseFilter = MouseFilterEnum.Ignore,
                    Material = new ShaderMaterial { Shader = shader },
                    Visible = false,
                };
                AddChild(_icons[i]);
            }
        }

        /// <summary>The player's skin and eye colour for the icons; they are set again with the page.</summary>
        public void Look(Avatar.Appearance look)
        {
            if (_look == look) return;
            _look = look;
            _iconsPage = -1;
        }

        private Vector2 Centre => Size * 0.5f - new Vector2(0f, Mathf.Min(70f, Size.Y * 0.5f - Outer - 16f));

        private string SlotName(int i) => FacePage ? HeldFaces.Name(HeldFaces.Pages[FacePageIndex][i])
            : Avatar.HumanMeshBuilder.EmoteName(Avatar.HumanMeshBuilder.EmoteAt(Page, i));

        /// <summary>The slot cannot be picked with the phone as it is held (<see cref="FootPlayer.DanceFitsPhone"/>).</summary>
        private bool SlotOff(int i) => !FacePage && Player?.DanceFitsPhone(FootPlayer.EmoteDanceBase + Avatar.HumanMeshBuilder.EmoteAt(Page, i)) == false;

        private bool SlotOn(int i) => FacePage ? HeldFaces.Pages[FacePageIndex][i] == Held
            : Avatar.HumanMeshBuilder.EmoteAt(Page, i) == Playing;

        // the icons: placed in their sectors and given their faces when the page (or the look) changes, hidden off the Faces pages
        private void PlaceIcons()
        {
            int n = FacePage ? SlotsOnPage : 0;
            float step = Mathf.Tau / Mathf.Max(n, 1);
            for (int i = 0; i < _icons.Length; i++)
            {
                var icon = _icons[i];
                icon.Visible = i < n;
                if (i >= n) continue;
                float a = i * step - Mathf.Pi * 0.5f;
                icon.Position = Centre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (Inner + Outer) * 0.5f
                    - new Vector2(IconSize * 0.5f, IconSize * 0.5f + 12f);
            }
            if (!FacePage || _iconsPage == Page) return;
            _iconsPage = Page;
            var look = _look ?? Avatar.Appearance.Default;
            // the big-eyed anime preset (--bodies expressions3), whatever the player's own: on small eyes
            // Happy, Proud and Excited read alike; the player's skin and iris stay
            var (low, high) = FaceGenome.Preset(IconFace).Code;
            var iris = look.EyeColour.SrgbToLinear();
            for (int i = 0; i < n; i++)
            {
                var m = (ShaderMaterial)_icons[i].Material;
                var f = FaceExpressions.Of(HeldFaces.Pages[FacePageIndex][i]);
                var (a, b, c, d) = f.Eyes;
                m.SetShaderParameter(UEyes, new Vector4(a, b, c, d));
                (a, b, c, d) = f.Mouth;
                m.SetShaderParameter(UMouth, new Vector4(a, b, c, d));
                (a, b, c, d) = f.Mood;
                // each its own blink: one face, ten heads blinking at once looked asleep
                m.SetShaderParameter(UMood, new Vector4(a, b, c, i * 0.137f));
                (a, b, c, d) = f.Extra;
                m.SetShaderParameter(UExtra, new Vector4(a, b, c, d));
                m.SetShaderParameter(UCode, new Vector2(low, high));
                m.SetShaderParameter(UIris, new Vector3(iris.R, iris.G, iris.B));
                m.SetShaderParameter(USkin, new Vector3(look.SkinColour.R, look.SkinColour.G, look.SkinColour.B));
            }
        }

        public override void _Draw()
        {
            PlaceIcons();
            var centre = Centre;
            int n = SlotsOnPage;
            var font = UiTheme.Font;
            Radial.Draw(this, centre, Inner, Outer, n, Highlight, SlotName,
                i => SlotOff(i) ? UiTheme.TextFaint : i == Highlight || SlotOn(i) ? UiTheme.Amber : UiTheme.Text, labelDrop: FacePage ? 26f : 0f);

            // the middle: what letting go does
            bool off = Highlight >= 0 && SlotOff(Highlight);
            string middle = off ? Player!.PhoneState >= FootPlayer.PhoneCameraState ? "Needs both hands" : "Phone in hand"
                : Highlight >= 0 ? SlotName(Highlight)
                : Playing >= 0 ? "Tap: stop" : "Aim, let go";
            DrawString(UiTheme.Bold, centre + new Vector2(-Inner, 6f), middle, HorizontalAlignment.Center, Inner * 2f,
                UiTheme.FontBody, Highlight >= 0 && !off ? UiTheme.Amber : UiTheme.TextDim);

            // the page under the ring: its name and a dot per page
            string page = FacePage ? HeldFaces.PageNames[FacePageIndex] : Avatar.HumanMeshBuilder.EmotePages[Page];
            DrawString(UiTheme.Bold, centre + new Vector2(-150f, Outer + 34f), page, HorizontalAlignment.Center, 300,
                UiTheme.FontBody, UiTheme.Text);
            int pages = PageCount;
            for (int p = 0; p < pages; p++)
            {
                var at = centre + new Vector2((p - (pages - 1) * 0.5f) * 16f, Outer + 48f);
                var colour = p == Page ? UiTheme.Amber : UiTheme.TextFaint;
                // the Faces pages' dots are rings: a second kind of page
                if (p >= EmotePageCount) DrawArc(at, 3.5f, 0f, Mathf.Tau, 16, colour, 2f, true);
                else DrawCircle(at, 4f, colour);
            }
            string hint = InputHints.Pad ? InputHints.Format("{ui_left} {ui_right} : page")
                : $"Wheel or {InputHints.Keyboard(Key.Q)} / {InputHints.Keyboard(Key.E)} : page";
            DrawString(font, centre + new Vector2(-150f, Outer + 72f), hint, HorizontalAlignment.Center, 300,
                UiTheme.FontTiny, UiTheme.TextFaint);
        }

        public override void _Notification(int what)
        {
            if (what == NotificationResized) QueueRedraw();
        }
    }
}
