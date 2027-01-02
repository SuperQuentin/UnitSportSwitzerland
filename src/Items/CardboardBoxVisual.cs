using System.Collections.Generic;
using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Items;

/// <summary>
/// What every peer draws of a player under a cardboard box (#3294), from its replicated state alone
/// (<see cref="FootPlayer.InBox"/>): the box, two shoes stepping under it, and, over a player who sees a box
/// move, a "!" with its sting. A child of every player but on a dedicated server; its meshes are built once.
/// </summary>
public partial class CardboardBoxVisual : Node3D
{
    /// <summary>Every player's visual here: the players a box looks for watchers and sharers among, with no group walk per frame.</summary>
    private static readonly List<CardboardBoxVisual> All = new();

    private const float FootSide = 0.14f, Stride = 0.13f, FootLift = 0.04f, SharerBack = 0.24f, LookEvery = 0.2f;

    private readonly FootPlayer _body;
    private readonly RayQuery _ray = new();
    private MeshInstance3D? _box, _left, _right;
    private Label3D? _mark;
    private AudioStreamPlayer3D? _sting;
    private double _markUntil, _lastAlert = -1000, _look;
    private long _id;
    private float _shared = -1f;

    /// <summary>How often this player has been shown a "!", for probes.</summary>
    public int Alerts { get; private set; }
    public bool MarkShowing => _mark is { Visible: true };
    public bool BoxShowing => IsInstanceValid(_box) && _box!.IsVisibleInTree();
    public bool FeetShowing => IsInstanceValid(_left) && _left!.IsVisibleInTree();

    public CardboardBoxVisual(FootPlayer body)
    {
        _body = body;
        Name = "CardboardBox";
    }

    public override void _Ready()
    {
        _id = FootPlayer.NetId(_body.Name) ?? 0;
        ProcessPriority = 20;   // after the body's own pose, and a sharer's after its host's
    }

    public override void _EnterTree() => All.Add(this);
    public override void _ExitTree() => All.Remove(this);

    public override void _Process(double delta)
    {
        double now = GameClock.Now;
        if (_mark is { Visible: true })
        {
            if (now >= _markUntil) _mark.Visible = false;
            else PlaceMark();
        }

        bool on = _body.InBox && _body.Ride == RideKind.OnFoot && _body.Visible;
        if (!on)
        {
            if (_box != null) _box.Visible = _left!.Visible = _right!.Visible = false;
            return;
        }
        if (_box == null) Build();
        bool sharer = _body.RidingWith != 0;   // under somebody else's box: only its feet
        _box!.Visible = !sharer;
        _left!.Visible = _right!.Visible = true;
        float speed = _body.Anim.X;
        bool moving = CardboardBoxRules.Moving(speed);
        float phase = moving ? _body.BoxStepPhase : 0f;
        float back = sharer ? SharerBack : 0f;
        float swing = moving ? Mathf.Sin(phase * Mathf.Tau) * Stride : 0f;
        // body forward is -Z; the foot swinging forward is lifted
        _left.Position = new Vector3(-FootSide, Mathf.Max(0f, moving ? Mathf.Cos(phase * Mathf.Tau) : 0f) * FootLift, -swing + back);
        _right!.Position = new Vector3(FootSide, Mathf.Max(0f, moving ? -Mathf.Cos(phase * Mathf.Tau) : 0f) * FootLift, swing + back);
        if (sharer) return;

        // a little wobble with the steps, and longer for two under it: the node moves, the mesh never changes
        float longer = Sharer() != null ? 1f : 0f;
        if (longer != _shared)
        {
            _shared = longer;
            _box.Scale = new Vector3(1f, 1f, 1f + 0.4f * longer);
        }
        _box.Position = new Vector3(0, moving ? Mathf.Abs(Mathf.Sin(phase * Mathf.Tau)) * 0.025f : 0f, 0.14f * longer);
        _box.Rotation = new Vector3(0, 0, moving ? Mathf.Sin(phase * Mathf.Tau) * 0.035f : 0f);

        _look -= delta;
        if (moving && _look <= 0)
        {
            _look = LookEvery;
            LookForWatchers(now);
        }
    }

    private CardboardBoxVisual? Sharer()
    {
        if (_id == 0) return null;
        foreach (var v in All)
            if (v != this && v._body.RidingWith == _id && v._body.InBox) return v;
        return null;
    }

    private void Build()
    {
        var material = HumanMeshBuilder.Material();
        _box = new MeshInstance3D { Name = "Box", Mesh = CardboardBoxMesh.Box, MaterialOverride = material };
        _left = new MeshInstance3D { Name = "LeftFoot", Mesh = CardboardBoxMesh.Foot, MaterialOverride = material };
        _right = new MeshInstance3D { Name = "RightFoot", Mesh = CardboardBoxMesh.Foot, MaterialOverride = material };
        AddChild(_box);
        AddChild(_left);
        AddChild(_right);
    }

    // ---- "!" ---------------------------------------------------------------------------------

    /// <summary>Each viewer works out who sees this box move, from where the players it has stand and face.</summary>
    private void LookForWatchers(double now)
    {
        var centre = _body.GlobalPosition + Vector3.Up * 0.65f;
        var space = _body.GetWorld3D().DirectSpaceState;
        foreach (var v in All)
        {
            var w = v._body;
            if (v == this || w.InBox || (w.Npc && !w.Bot) || w.Down != 0 || w.Eliminated || !w.Visible
                || !CardboardBoxRules.MayAlert(v._lastAlert, now)) continue;
            var eye = w.EyePosition;
            var to = centre - eye;
            var forward = -w.GlobalBasis.Z;
            if (!CardboardBoxRules.InView(to.X, to.Y, to.Z, forward.X, forward.Z)) continue;
            var hit = _ray.Cast(space, eye, centre, w.CollisionMask, w.SelfExclude);
            if (hit.Count > 0 && hit["collider"].AsGodotObject() != _body) continue;
            v.Alert(now);
        }
    }

    private void Alert(double now)
    {
        _lastAlert = now;
        _markUntil = now + CardboardBoxRules.AlertShown;
        Alerts++;
        if (_mark == null)
        {
            _mark = new Label3D
            {
                Name = "Alert", Text = "!", FontSize = 128, PixelSize = 0.0045f, OutlineSize = 28,
                Modulate = new Color(1f, 0.82f, 0.1f), OutlineModulate = new Color(0.12f, 0.06f, 0f),
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, Shaded = false, TopLevel = true,
                NoDepthTest = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(_mark);
            _sting = new AudioStreamPlayer3D { Name = "Sting", Stream = CardboardBoxSounds.Spotted, UnitSize = 6f, MaxDistance = 40f };
            AddChild(_sting);
        }
        _mark.Visible = true;
        PlaceMark();
        _sting!.GlobalPosition = _body.GlobalPosition + Vector3.Up * 1.7f;
        _sting.Play();
    }

    /// <summary>Over the watcher's head; in one's own first person, up in the view where one can read it.</summary>
    private void PlaceMark()
    {
        if (_mark == null) return;
        if (_body.IsLocalFirstPerson && GetViewport().GetCamera3D() is { } camera)
        {
            var frame = camera.GlobalTransform;
            _mark.GlobalPosition = frame.Origin - frame.Basis.Z * 1.4f + frame.Basis.Y * 0.38f;
            _mark.Scale = Vector3.One * 0.5f;
        }
        else
        {
            _mark.GlobalPosition = _body.HeadTop + Vector3.Up * 0.55f;
            _mark.Scale = Vector3.One;
        }
    }
}
