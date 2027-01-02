using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.PaintArena;

/// <summary>
/// The end of a networked match as the player sees it (#2408 phase 2, step 15): the <b>reveal</b> (8 s: a camera high above the arena with the paint frozen on the final
/// snapshot, a bar that fills from both sides to each team's share of the ground, then the winner named) and the <b>results</b> (20 s: the ground and the splats as left,
/// a table of every player with the ground painted and the times down, and Again and Leave). It is one object whose life is exactly those two phases: <see cref="Dispose"/>
/// (the phase moving on, a leave, a dropped link) gives the camera, the pointer and the HUD back, whichever way it ends. Built and driven by <c>PaintManager</c>.
/// </summary>
public sealed partial class PaintMatchScreen : CanvasLayer
{
    private PaintManager _pm = null!;
    private ArenaNode _arena = null!;
    private PaintTeam _mine;
    private long _me;
    private Camera3D _cam = null!;
    private Camera3D? _before;
    private MeshInstance3D? _backdrop;
    private FootPlayer? _player;
    private Input.MouseModeEnum _mouse;
    private bool _hudWas, _hudHidden;
    private Bar _bar = null!;
    private Label _winner = null!, _shares = null!, _again = null!;
    private Control _panel = null!;
    private Button _againButton = null!, _leaveButton = null!;
    private bool _named, _filled, _resultsBuilt, _stay;
    private int _shownShare = -1;
    private PaintPhase _phase;
    private float _t;

    /// <summary>What a probe asks: the screen is up and which part of it.</summary>
    public bool ResultsShown => _panel.Visible;
    public bool WinnerNamed => _named;
    public string WinnerText => _winner.Text;
    public Button AgainButton => _againButton;
    public Button LeaveButton => _leaveButton;
    public bool Staying => _stay;
    public float BarFill => _bar.Fill;

    public static PaintMatchScreen Begin(PaintManager pm, ArenaNode arena, PaintTeam mine, long me, FootPlayer? player)
    {
        var s = new PaintMatchScreen { Name = "PaintMatchScreen", Layer = 9, _pm = pm, _arena = arena, _mine = mine, _me = me, _player = player };
        pm.AddChild(s);
        return s;
    }

    public override void _Ready()
    {
        // the camera: high over the middle of the arena, looking down at it from the south side
        _before = GetViewport().GetCamera3D();
        var b = _arena.Layout.Bounds;
        var centre = b.GetCenter() with { Y = b.Position.Y };
        float reach = Math.Max(b.Size.X, b.Size.Z);
        var at = centre + new Vector3(0f, Math.Max(b.Size.Y, 4f) + reach * 0.75f, reach * 0.55f);
        // in VR nothing moves the camera (a view that is taken away is sickness): the player stays where the head is and the reveal is the panel in front of it
        if (XR.XrSession.Active) { _before = null; _cam = null!; }
        else
        {
        _cam = new Camera3D { Name = "RevealCamera", Fov = 62f, Far = 600f, Environment = ArenaNode.Sky() };
        _arena.AddChild(_cam);
        // a pale floor a little under the arena: from above, the valley 6000 m below would be the backdrop
        _backdrop = new MeshInstance3D
        {
            Name = "RevealBackdrop", Mesh = new PlaneMesh { Size = new Vector2(1200f, 1200f) }, Position = new Vector3(0f, b.Position.Y - 3f, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.66f, 0.72f, 0.82f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
        };
        _arena.AddChild(_backdrop);
        _cam.Position = at;   // in the arena's frame; the look-at is in the world's, whatever the arena's height and turn
        _cam.LookAt(_arena.ToGlobal(centre), _arena.GlobalBasis * Vector3.Up);
        _cam.MakeCurrent();
        }
        // the player's own HUD (cross-hair, clock, seats) is not for this
        if (_pm.Play?.Hud is { } hud) { _hudWas = hud.Visible; hud.Visible = false; _hudHidden = true; }
        _mouse = MouseCapture.Mode;

        var root = new Control { Name = "Root", MouseFilter = Control.MouseFilterEnum.Ignore, Theme = UiTheme.Get() };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(root);
        _bar = new Bar { Name = "Bar", MouseFilter = Control.MouseFilterEnum.Ignore };
        _bar.AnchorLeft = 0.2f; _bar.AnchorRight = 0.8f; _bar.AnchorTop = _bar.AnchorBottom = 0.08f; _bar.OffsetTop = 0f; _bar.OffsetBottom = 34f;
        _bar.Mine = PaintMeshes.TeamColour(_mine);
        _bar.Theirs = PaintMeshes.TeamColour(_mine == PaintTeam.A ? PaintTeam.B : PaintTeam.A);
        root.AddChild(_bar);
        _shares = UiKit.Text("", UiTheme.FontHeading, null, true, HorizontalAlignment.Center);
        _winner = UiKit.Text("", UiTheme.FontTitle, UiTheme.Amber, true, HorizontalAlignment.Center);
        foreach (var l in new[] { _shares, _winner })
        {
            l.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.7f));
            l.AddThemeConstantOverride("outline_size", 6);
            l.AnchorLeft = 0f; l.AnchorRight = 1f;
            l.MouseFilter = Control.MouseFilterEnum.Ignore;
            root.AddChild(l);
        }
        _shares.AnchorTop = _shares.AnchorBottom = 0.08f; _shares.OffsetTop = 40f; _shares.OffsetBottom = 76f;
        _winner.AnchorTop = _winner.AnchorBottom = 0.2f; _winner.OffsetTop = 0f; _winner.OffsetBottom = 60f;
        _shares.Visible = _winner.Visible = false;

        _panel = BuildPanel();
        _panel.Visible = false;
        root.AddChild(_panel);
        _againButton.FocusNeighborRight = _againButton.GetPathTo(_leaveButton);
        _leaveButton.FocusNeighborLeft = _leaveButton.GetPathTo(_againButton);
        _pm.Play?.Play(PaintSounds.Fill, -4f);
    }

    private Control BuildPanel()
    {
        var box = UiKit.VBox(10);
        box.AddChild(UiKit.Text("Results", UiTheme.FontHeading, UiTheme.Amber, true, HorizontalAlignment.Center));
        var grid = new GridContainer { Columns = 4, Name = "Table" };
        grid.AddThemeConstantOverride("h_separation", 26);
        grid.AddThemeConstantOverride("v_separation", 6);
        box.AddChild(grid);
        _grid = grid;
        _again = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim, false, HorizontalAlignment.Center);
        box.AddChild(_again);
        var row = UiKit.HBox(14);
        row.Alignment = BoxContainer.AlignmentMode.Center;
        // VR: the pad's A and B answer, as well as the pointer (Tick)
        _againButton = UiKit.Button(XR.XrSession.Active ? InputHints.Format("Again  [{jump}]") : "Again", true, 140);
        _leaveButton = UiKit.Button(XR.XrSession.Active ? InputHints.Format("Leave  [{crouch_slide}]") : "Leave", false, 140);
        _againButton.Pressed += OnAgain;
        _leaveButton.Pressed += OnLeave;
        row.AddChild(_againButton);
        row.AddChild(_leaveButton);
        // pad and keyboard: the two buttons are each other's neighbours
        box.AddChild(row);
        var card = UiKit.Card(box, 0.85f, 22);
        card.SetAnchorsPreset(Control.LayoutPreset.Center);
        card.GrowHorizontal = Control.GrowDirection.Both;
        card.GrowVertical = Control.GrowDirection.Both;
        card.AnchorTop = card.AnchorBottom = 0.58f;
        card.MouseFilter = Control.MouseFilterEnum.Stop;
        return card;
    }

    private GridContainer _grid = null!;

    private void FillTable(PaintMatchState g)
    {
        foreach (var c in _grid.GetChildren()) c.QueueFree();
        void Cell(string text, Color? colour = null, HorizontalAlignment a = HorizontalAlignment.Left, bool bold = false)
        {
            var l = UiKit.Text(text, UiTheme.FontBody, colour, bold, a);
            l.CustomMinimumSize = new Vector2(a == HorizontalAlignment.Left ? 200 : 90, 0);
            _grid.AddChild(l);
        }
        Cell("Player", UiTheme.TextDim);
        Cell("Ground", UiTheme.TextDim, HorizontalAlignment.Right);
        Cell("Hits", UiTheme.TextDim, HorizontalAlignment.Right);
        Cell("Splatted", UiTheme.TextDim, HorizontalAlignment.Right);
        foreach (var r in PaintResults.Table(g, _me))
        {
            var col = r.Left ? UiTheme.TextFaint : PaintMeshes.TeamColour(r.Team).Lerp(Colors.White, 0.35f);
            string mark = r.Team == PaintTeam.A ? "▲ " : "● ";
            Cell(mark + r.Name + (r.Me ? " (you)" : r.Left ? " (left)" : r.Bot ? " [bot]" : ""), r.Bot ? UiTheme.TextDim : col, HorizontalAlignment.Left, r.Me);
            Cell(PaintResults.Metres(r.Painted).ToString(CultureInfo.InvariantCulture) + " m²", col, HorizontalAlignment.Right);
            Cell(r.Hits.ToString(CultureInfo.InvariantCulture), col, HorizontalAlignment.Right);
            Cell(r.Downs.ToString(CultureInfo.InvariantCulture), col, HorizontalAlignment.Right);
        }
    }

    private void OnAgain()
    {
        // the rematch is the lobby the server returns the players to once the results are over: staying is all "Again" asks
        _stay = true;
        _again.Text = "Staying for another round: the lobby opens when this ends.";
        _leaveButton.GrabFocus();
    }

    private void OnLeave() => _pm.RunCommand("/paint leave");

    /// <summary>Every frame while the game is in its reveal or results.</summary>
    public void Tick(PaintMatchState g, double now)
    {
        _phase = g.Phase;
        if (g.Phase == PaintPhase.Reveal)
        {
            float t = PaintResults.Progress(g, now);
            float fill = PaintResults.Fill(t);
            int scoring = Math.Max(1, _arena.Grid.ScoringCells);
            float mine = (_mine == PaintTeam.A ? g.CellsA : g.CellsB) / (float)scoring, theirs = (_mine == PaintTeam.A ? g.CellsB : g.CellsA) / (float)scoring;
            _bar.Set(fill, mine, theirs);
            if (!_named && t >= PaintResults.NameAt) Announce(g);
        }
        else if (g.Phase == PaintPhase.Results)
        {
            if (!_named) Announce(g);
            if (!_resultsBuilt)
            {
                _resultsBuilt = true;
                FillTable(g);
                _panel.Visible = true;
                MouseCapture.Mode = Input.MouseModeEnum.Visible;
                _againButton.CallDeferred(Control.MethodName.GrabFocus);
            }
            else if (XR.XrSession.Active)
            {
                // by XrPad: A stays for the rematch, B leaves
                if (Input.IsActionJustPressed(PlayerInput.Jump) && !_stay) OnAgain();
                else if (Input.IsActionJustPressed(PlayerInput.CrouchSlide)) OnLeave();
            }
        }
    }

    private void Announce(PaintMatchState g)
    {
        _named = true;
        int scoring = Math.Max(1, _arena.Grid.ScoringCells);
        float a = (_mine == PaintTeam.A ? g.CellsA : g.CellsB) / (float)scoring, b = (_mine == PaintTeam.A ? g.CellsB : g.CellsA) / (float)scoring;
        _bar.Set(1f, a, b);
        _winner.Text = PaintResults.Winner(g, _mine);
        _winner.Visible = true;
        _winner.AddThemeColorOverride("font_color", g.Winner == PaintTeam.None ? Colors.White : PaintMeshes.TeamColour(g.Winner).Lerp(Colors.White, 0.25f));
        _shares.Text = $"{PaintResults.Percent(PaintResults.Permille(_mine == PaintTeam.A ? g.CellsA : g.CellsB, scoring))}   —   {PaintResults.Percent(PaintResults.Permille(_mine == PaintTeam.A ? g.CellsB : g.CellsA, scoring))}";
        _shares.Visible = true;
        _pm.Play?.Play(g.Winner == PaintTeam.None ? PaintSounds.Draw : PaintSounds.Win, -3f);
    }

    /// <summary>Gives the camera, the pointer and the HUD back (idempotent): the one way out of this screen.</summary>
    public void Close()
    {
        if (!IsInsideTree() && _cam == null) return;
        if (_cam != null && IsInstanceValid(_cam))
        {
            bool wasCurrent = _cam.Current;
            _cam.QueueFree();
            if (_player != null && IsInstanceValid(_player) && _player.CameraOrNull is { } mine) mine.MakeCurrent();
            else if (_before != null && IsInstanceValid(_before)) _before.MakeCurrent();
            _ = wasCurrent;
        }
        if (_backdrop != null && IsInstanceValid(_backdrop)) _backdrop.QueueFree();
        if (_hudHidden && _pm.Play?.Hud is { } hud && IsInstanceValid(hud)) hud.Visible = _hudWas;
        _hudHidden = false;
        if (_resultsBuilt) MouseCapture.Mode = _mouse;
        QueueFree();
    }

    public override void _ExitTree()
    {
        // freed by anything else (the manager going away): the same hand-back
        if (_hudHidden && _pm?.Play?.Hud is { } hud && IsInstanceValid(hud)) hud.Visible = _hudWas;
        if (_resultsBuilt) MouseCapture.Mode = _mouse;
    }

    /// <summary>The bar: both teams' ground growing from the two ends toward the middle, the unpainted ground between them.</summary>
    private sealed partial class Bar : Control
    {
        public Color Mine, Theirs;
        public float Fill;
        private float _a, _b;

        public void Set(float fill, float mine, float theirs)
        {
            if (MathF.Abs(fill - Fill) < 0.002f && mine == _a && theirs == _b) return;
            Fill = fill; _a = mine; _b = theirs;
            QueueRedraw();
        }

        public override void _Draw()
        {
            var r = new Rect2(Vector2.Zero, Size);
            DrawRect(r.Grow(3f), new Color(0, 0, 0, 0.6f));
            DrawRect(r, new Color(0.18f, 0.19f, 0.22f));
            // the two grow toward each other and meet where the ground divides: at the end each holds its share of what was painted
            float total = _a + _b, split = total > 0f ? _a / total : 0.5f;
            float left = Math.Clamp(split * Fill * r.Size.X, 0f, r.Size.X), right = Math.Clamp((1f - split) * Fill * r.Size.X, 0f, r.Size.X);
            DrawRect(new Rect2(0, 0, left, r.Size.Y), Mine);
            DrawRect(new Rect2(r.Size.X - right, 0, right, r.Size.Y), Theirs);
            DrawRect(new Rect2(r.Size.X * 0.5f - 1.5f, -4f, 3f, r.Size.Y + 8f), new Color(1, 1, 1, 0.85f));   // the middle: a team past it holds more than half of all the ground
        }
    }
}
