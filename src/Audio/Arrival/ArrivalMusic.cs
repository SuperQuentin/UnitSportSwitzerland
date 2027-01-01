using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Adventure.Places;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Terrain.Format;
using UnitSport.Terrain;
using UnitSport.Ui;

namespace UnitSport.Audio.Arrival;

/// <summary>
/// Music on arrival (#3295): after a real effort, at a pass, a summit or wherever the view opens, a
/// piece fades in on the Music bus with a small title. The client's own affair, nothing is sent.
/// Samples the body once a second; the pieces are rendered on a worker and cached.
/// </summary>
public partial class ArrivalMusic : Node
{
    private const double SampleS = 1, TitleS = 7, TitleWaitS = 20, FadeInS = 2, FadeOutS = 3;
    private const float BaseDb = -3f;

    private static readonly Dictionary<ArrivalPiece, Task<byte[]>> Cache = new();

    private readonly Func<FootPlayer?> _player;
    private readonly Func<IWorldGround?> _ground;
    private readonly List<Poi> _near = new();
    private AudioStreamPlayer _speaker = null!;
    private Control _title = null!;
    private Label _name = null!, _height = null!;
    private ArrivalPiece? _pending;
    private (string Name, string Height) _words;
    private double _next, _titleFor = double.NegativeInfinity, _titleUntil;
    private float _level;
    private bool _stopping;
    private readonly Func<double, double, double?> _sampler;
    private readonly Func<double, double, bool> _wall;
    /// <summary>How far ahead a tree or a wall hides the view, m.</summary>
    private const float SightM = 80f;
    private Vector3 _feet;
    private GlobalPos _at;
    private FootPlayer? _sampled;

    public ArrivalTrigger Trigger { get; } = new();
    /// <summary>The piece rendering or playing, null in silence (checks).</summary>
    public ArrivalPiece? Current { get; private set; }
    public bool Sounding => _speaker.Playing && !_stopping;
    /// <summary>How many pieces were started (checks).</summary>
    public int Started { get; private set; }
    public string TitleText => $"{_words.Name}|{_words.Height}";

    /// <summary>Where the title's name is drawn, for the check.</summary>
    public Rect2 NameRect => _name.GetGlobalRect();

    public static ArrivalMusic? Instance { get; private set; }

    public ArrivalMusic(Func<FootPlayer?> player, Func<IWorldGround?> ground)
    {
        _player = player;
        _ground = ground;
        _sampler = Height;
        _wall = Blocked;
        Name = "ArrivalMusic";
    }

    public override void _EnterTree() => Instance = this;
    public override void _ExitTree() { if (Instance == this) Instance = null; }

    public override void _Ready()
    {
        SfxBus.Ensure();
        _speaker = new AudioStreamPlayer { Name = "Speaker", Bus = SfxBus.Music };
        AddChild(_speaker);

        var layer = new CanvasLayer { Name = "ArrivalTitle", Layer = 8 };
        AddChild(layer);
        _title = new CenterContainer { Theme = UiTheme.Get(), MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        // in the stamp toast's place, waiting for it: the compass's marker names reach 112 px, a quest toast 160
        _title.SetAnchorsPreset(Control.LayoutPreset.TopWide);
        _title.OffsetTop = 168f;
        _title.OffsetBottom = 240f;
        layer.AddChild(_title);
        var col = UiKit.VBox(4);
        col.MouseFilter = Control.MouseFilterEnum.Ignore;
        _title.AddChild(col);
        _name = Floating(UiTheme.FontHeading, UiTheme.Text, bold: true);
        _height = Floating(UiTheme.FontBody, UiTheme.Text, bold: false);
        col.AddChild(_name);
        col.AddChild(_height);
    }

    private static Label Floating(int size, Color color, bool bold)
    {
        var l = UiKit.Text("", size, color, bold, HorizontalAlignment.Center);
        l.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.85f));
        l.AddThemeConstantOverride("outline_size", 6);
        return l;
    }

    /// <summary>A teleport: the effort starts again and the music ends.</summary>
    public void Teleported()
    {
        Trigger.Reset();
        Stop();
    }

    private void Stop()
    {
        _pending = null;
        if (_speaker.Playing) _stopping = true;
        else Current = null;
        (_titleFor, _titleUntil) = (double.NegativeInfinity, 0);
    }

    /// <summary>A radio, a concert, a venue or a film is heard, a fight, a match, a roof, a vehicle: not the moment.</summary>
    private static bool Unwanted(FootPlayer me) =>
        !GameSettings.Current.ArrivalMusic || Permissions.InMatch || me.InCombat || me.Indoors || !OnOwnPower(me)
        || MusicFocus.Focus != null || Adventure.Story.StoryCutscenePlayer.Hears;

    /// <summary>On its own legs, skis or bicycle: every vehicle, lift, seat and flight is not.</summary>
    private static bool OnOwnPower(FootPlayer me) =>
        me.RidingWith == 0 && me.DeckOn.Length == 0 && me.LiftLine == 0 && me.CoasterSeat == 0 && me.Carrier == null
        && !me.CreativeFlying && !me.Ragdolled && me.Down == 0
        && (me.Ride is RideKind.OnFoot or RideKind.Skis or RideKind.Snowboard || BicycleCatalog.IsBicycle(me.Ride));

    public override void _Process(double delta)
    {
        double now = GameClock.Now;
        var me = _player();
        if (me != null && !IsInstanceValid(me)) me = null;
        if (Current != null)
        {
            if (!_stopping && (me == null || Unwanted(me))) Stop();
            Play(delta);
        }
        ShowTitle(now, delta);
        if (now < _next) return;
        _next = now + SampleS;
        if (me != null && !me.Indoors) Sample(me, now);
    }

    private void Sample(FootPlayer me, double now)
    {
        var at = me.Global;
        if (!Trigger.Step(new ArrivalSample(now, at, OnOwnPower(me))) || Current != null) return;
        var piece = ArrivalPieces.Choose(World.WorldClock.CurrentHour, at.Alt);
        Rendered(piece);   // ahead of the arrival, so it starts at once
        if (Unwanted(me) || _ground() == null || me.Origin == null) return;

        PoiCatalogueHost.Current.Near(at, ArrivalPlaces.ApproachM, _near);
        bool here = false;
        foreach (var p in _near) here |= ArrivalPlaces.IsArrival(p, at);
        (_sampled, _at, _feet) = (me, at, me.GlobalPosition);
        if (!here && (ArrivalPlaces.StillBelow(_near, at, Trigger.Heading) || !ArrivalView.Opens(_sampler, Trigger.Heading, _wall))) return;

        Trigger.Played(now);
        Started++;
        _words = ArrivalPlaces.Title(ArrivalPlaces.Nearest(_near, at), at.Alt);
        Current = _pending = piece;
        GD.Print($"[arrival] {piece.Title}: {(_words.Name.Length > 0 ? _words.Name + ", " : "")}{_words.Height}");
    }

    /// <summary>A level look from the eyes: the ground's shape says nothing of a forest or a street. Trees not read yet hide it.</summary>
    private bool Blocked(double east, double north)
    {
        var me = _sampled!;
        var eye = _feet + Vector3.Up * 1.6f;
        var way = me.Origin!.Frame.WorldOfEnu(_at, new Vector3((float)east, 0, (float)-north)).Normalized();
        if (World.TreeColliders.Instance is { } trees && trees.Screens(eye, way, SightM) != false) return true;
        var ray = PhysicsRayQueryParameters3D.Create(eye, eye + way * SightM, 1u,
            new Godot.Collections.Array<Rid> { me.GetRid() });
        return me.GetWorld3D().DirectSpaceState.IntersectRay(ray).Count > 0;
    }

    /// <summary>The loaded ground's height over the feet, at metres east and north of them.</summary>
    private double? Height(double east, double north)
    {
        var at = _feet + _sampled!.Origin!.Frame.WorldOfEnu(_at, new Vector3((float)east, 0, (float)-north));
        return _ground()!.TryGetHeight(at, out float h) ? h - _feet.Y : null;
    }

    /// <summary>The piece's samples, rendered once on a worker.</summary>
    public static Task<byte[]> Rendered(ArrivalPiece piece)
    {
        if (!Cache.TryGetValue(piece, out var task))
        {
            task = Task.Run(() =>
            {
                var (left, right) = ArrivalPieces.Render(piece);
                return ArrivalPieces.Pcm(left, right);
            });
            Cache[piece] = task;
        }
        return task;
    }

    private void Play(double delta)
    {
        if (_pending is { } piece)
        {
            var task = Rendered(piece);
            if (!task.IsCompleted) return;
            _pending = null;
            if (task.IsFaulted)
            {
                GD.PushError($"[arrival] {piece.Title} did not render: {task.Exception?.GetBaseException()}");
                Cache.Remove(piece);
                Current = null;
                return;
            }
            _speaker.Stream = new AudioStreamWav
            {
                Data = task.Result, Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = ArrivalPieces.Rate, Stereo = true,
            };
            (_level, _stopping) = (0, false);
            _speaker.VolumeDb = -60f;
            _speaker.Play();
            ShowWords(_words.Name, _words.Height);
            return;
        }
        _level = Mathf.MoveToward(_level, _stopping ? 0 : 1, (float)(delta / (_stopping ? FadeOutS : FadeInS)));
        _speaker.VolumeDb = BaseDb + Mathf.LinearToDb(Mathf.Max(0.001f, _level));
        if (_speaker.Playing && !(_stopping && _level <= 0)) return;
        _speaker.Stop();
        _speaker.Stream = null;
        _stopping = false;
        Current = null;
    }

    /// <summary>The title: a place's name (or none) and its height, for a few seconds.</summary>
    public void ShowWords(string name, string height)
    {
        _name.Text = name;
        _name.Visible = name.Length > 0;
        _height.Text = height;
        (_titleFor, _titleUntil) = (GameClock.Now, double.PositiveInfinity);
    }

    private void ShowTitle(double now, double delta)
    {
        // an arrival is often a new stamp as well: its toast first, then the title; long after, neither
        if (double.IsPositiveInfinity(_titleUntil))
        {
            if (now - _titleFor > TitleWaitS) _titleUntil = 0;
            else if (Adventure.Places.StampToast.Instance is not { Busy: true }) _titleUntil = now + TitleS;
        }
        bool show = now < _titleUntil && !double.IsPositiveInfinity(_titleUntil);
        float alpha = _title.Visible ? _title.Modulate.A : 0;
        if (!show && !_title.Visible) return;
        alpha = Mathf.MoveToward(alpha, show ? 1 : 0, (float)delta * (show ? 0.8f : 1.5f));
        _title.Modulate = new Color(1, 1, 1, alpha);
        _title.Visible = show || alpha > 0;
        // the radio's side panel (#3126): centred in what it leaves free
        _title.OffsetRight = Items.RadioUi.Instance is { IsOpen: true } ? -Items.RadioUi.Taken : 0;
    }

    [SoundShowcase("Arrival music")]
    private static IEnumerable<(string Category, string Name, Func<float[]> Make)> Sounds() =>
        ArrivalPieces.All.Select(p => ("", p.Title, (Func<float[]>)(() =>
        {
            var (left, right) = ArrivalPieces.Render(p);
            for (int i = 0; i < left.Length; i++) left[i] = (left[i] + right[i]) * 0.5f;
            return left;
        })));
}
