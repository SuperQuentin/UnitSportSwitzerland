using Godot;
using UnitSport.Combat;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;

namespace UnitSport.Player;

/// <summary>
/// Schwingen (#1269, <see cref="SchwingManager"/>): the local wrestler stands on its mark in the grip, facing the rival; the move stick
/// leans, the guard key braces, the punch and kick keys throw (the stick picks which) and, on the ground, mash the tug.
/// The server works out the pose of each wrestler and this body replicates it as <see cref="FootPlayer.SchwingPose"/>, which every peer draws
/// (<c>Avatar/HumanMeshBuilder.Schwing.cs</c>).
/// <list type="bullet">
/// <item>Keyboard and pad: stick right is towards the rival on the side-on screen, up and down lean round it. VR keeps the head's view:
/// the stick's forward is towards the rival, sideways leans round, B braces, the triggers throw. Gripping the belt for real is a
/// later target.</item>
/// <item>The walk is locked: both stand <see cref="SchwingRules.GripGap"/> apart on the bout's line.</item>
/// </list>
/// </summary>
public sealed class PlayerSchwing(FootPlayer body) : PlayerDuel(body)
{
    private SchwingManager? _hooked;
    private bool _punchHeld, _kickHeld;
    private int _lean = -1;
    private bool _brace;
    private double _sentAt = double.NegativeInfinity;
    private float _camSide;
    private Vector3 _camRight = Vector3.Right;

    /// <summary>The local wrestler's body, in place of the walk. False when not wrestling (and on the way out, once: pose cleared, view handed back).</summary>
    internal bool Physics(float dt, bool onFloor)
    {
        if (Body.Npc || !Body.HasCamera || SchwingManager.Client is not { } bouts) return false;
        if (bouts.Current is not { } v)
        {
            if (Body.SchwingPose != 0) Leave();
            return false;
        }
        if (v.Id != Id) Enter(bouts, v);
        FindRival(v.Opponent);
        if (Body.Origin is not { } origin) return false;

        var centre = origin.ToWorld(v.Centre);
        var axis = new Basis(Vector3.Up, v.Yaw) * Vector3.Forward;   // A to B
        float mySide = v.IsA ? -1f : 1f;
        var toRival = axis * -mySide;
        var mark = centre + axis * (mySide * SchwingRules.GripGap * 0.5f);
        var face = Rival is { } rival ? rival.GlobalPosition - Body.GlobalPosition : toRival;
        face.Y = 0;
        if (face.LengthSquared() < 0.01f) face = toRival;
        face = face.Normalized();

        // ---- input: lean, brace, throw, tug ---------------------------------------------------
        bool live = v.Phase == SchwingPhase.Live;
        bool ground = v.Phase == SchwingPhase.Ground;
        var stick = PlayerInput.Move;
        float toward = XR.XrSession.Active ? -stick.Y
            : stick.X * Mathf.Sign(_camRight.Dot(face) == 0 ? 1f : _camRight.Dot(face));
        float round = XR.XrSession.Active ? -stick.X : -stick.Y;
        var lean = live ? SchwingRules.LeanOf(toward, round) : SchwingLean.None;
        bool brace = live && (XR.XrSession.Active ? XR.XrPad.RightB : PlayerInput.Held(PlayerInput.FightBlock));
        bool punch = PlayerInput.Held(PlayerInput.FightPunch), kick = PlayerInput.Held(PlayerInput.FightKick);
        bool punchEdge = punch && !_punchHeld, kickEdge = kick && !_kickHeld;
        _punchHeld = punch;
        _kickHeld = kick;
        double now = GameClock.Now;
        int throwId = 0;
        if (live && (punchEdge || kickEdge) && v.Pending == SchwingThrow.None)
            throwId = (int)SchwingRules.Choose(kickEdge && !punchEdge, lean);
        if (ground && (punchEdge || kickEdge)) bouts.SendTug();
        if (live && (throwId != 0 || (((int)lean != _lean || brace != _brace) && now - _sentAt >= 0.06)))
        {
            _lean = (int)lean;
            _brace = brace;
            _sentAt = now;
            bouts.SendAct((int)lean, brace, throwId);
        }
        if (!live && !ground) _lean = -1;

        // ---- the body: on its mark, facing the rival ------------------------------------------
        var rel = mark - Body.GlobalPosition;
        rel.Y = 0;
        var vel = Body.Velocity;
        vel.X = rel.X * 8f;
        vel.Z = rel.Z * 8f;
        vel.Y = onFloor ? Mathf.Min(vel.Y, 0f) : vel.Y - Body.Gravity * dt;
        // far off the mark (the start, a teleport): set down on it
        if (rel.Length() > 2.5f)
        {
            float y = Body.Terrain != null && Body.Terrain.TryGetSurface(mark, out float g) ? g + 0.05f : Body.GlobalPosition.Y;
            Body.GlobalPosition = new Vector3(mark.X, Mathf.Max(y, mark.Y - 3f), mark.Z);
            vel = Vector3.Zero;
        }
        Body.Velocity = vel;
        Body.MoveAndSlide();
        if (!XR.XrSession.Active) Body.Rotation = new Vector3(0, Mathf.Atan2(-face.X, -face.Z), 0);

        Body.SchwingPose = v.MyPose;
        return true;
    }

    /// <summary>The floating origin moved: the camera's place and its right with it.</summary>
    internal override void OnOriginShifted(OriginShift shift)
    {
        base.OnOriginShifted(shift);
        _camRight = shift.Direction(_camRight);
    }

    private void Enter(SchwingManager bouts, SchwingManager.View v)
    {
        Begin(v.Id);
        _camSide = 0f;
        _lean = -1;
        _brace = false;
        _punchHeld = PlayerInput.Held(PlayerInput.FightPunch);
        _kickHeld = PlayerInput.Held(PlayerInput.FightKick);
        if (_hooked != bouts)
        {
            if (_hooked != null) _hooked.ThrownEvent -= OnThrown;
            bouts.ThrownEvent += OnThrown;
            _hooked = bouts;
        }
    }

    private void Leave()
    {
        Body.SchwingPose = 0;
        End();
    }

    /// <summary>A throw wound up or answered: the whoosh as it starts, the thump (or the tick of a brace) and the rumble as it ends.</summary>
    private void OnThrown(long by, SchwingThrow t, SchwingAnswer answer)
    {
        if (SchwingManager.Client?.Current is not { } v) return;
        bool mine = by == v.Me;
        var at = Body.GlobalPosition + Vector3.Up * 1.2f;
        if (answer == SchwingAnswer.None)
        {
            Body.PlayAt(at, SchwingSounds.Grunt, -6f);
            if (!mine) PlayerInput.Rumble(0.25f, 0.1f, 0.12f);
            return;
        }
        switch (answer)
        {
            case SchwingAnswer.Braced:
                Body.PlayAt(at, SchwingSounds.Slap, -2f);
                PlayerInput.Rumble(0.3f, 0.2f, 0.1f);
                break;
            case SchwingAnswer.Countered:
                Body.PlayAt(at, SchwingSounds.Slap, 1f);
                PlayerInput.Rumble(0.4f, 0.3f, 0.15f);
                break;
            default:
                Body.PlayAt(at, SchwingSounds.Thud, answer == SchwingAnswer.Down ? 3f : 0f);
                Body.CameraShake = answer == SchwingAnswer.Down ? 0.03f : 0.015f;
                PlayerInput.Rumble(mine ? 0.5f : 0.7f, answer == SchwingAnswer.Down ? 0.8f : 0.4f, 0.2f);
                break;
        }
    }

    /// <summary>
    /// The bout's view, from <c>_Process</c>: side-on, both wrestlers framed, the local one on the left as in the fist fight; in VR
    /// the head keeps its own view. True while it owns the camera.
    /// </summary>
    internal bool View(float dt)
    {
        if (!Body.InSchwing || SchwingManager.Client?.Current is not { } v) return false;
        Body.CameraShake = Mathf.MoveToward(Body.CameraShake, 0f, dt * 0.12f);
        if (!Body.ShowDuelBody()) return true;

        var other = Rival?.GlobalPosition ?? Body.GlobalPosition - Body.Basis.Z * 2f;
        var mid = (Body.GlobalPosition + other) * 0.5f;
        var perp = new Basis(Vector3.Up, v.Yaw) * Vector3.Right;
        if (_camSide == 0f) _camSide = v.IsA ? 1f : -1f;
        const float distance = 4.2f;
        var target = mid + Vector3.Up * 0.95f;
        var wanted = target + perp * (_camSide * distance) + Vector3.Up * 0.5f;
        var lens = PlaceCamera(target, wanted, 6f, MathX.Damp(6f, dt), (float)GameClock.Now);
        _camRight = new Vector3(lens.Basis.X.X, 0, lens.Basis.X.Z).Normalized();
        return true;
    }

    /// <summary>
    /// The wrestling pose to draw (every peer), or null: the replicated <see cref="FootPlayer.SchwingPose"/> through the dance layer. A throw plays
    /// from when this copy saw it start, over a second; a stance loops; a change flows over 120 ms.
    /// </summary>
    internal Avatar.DanceParams? StepPose(float dt)
    {
        if (!StepDrawn(Body.SchwingPose, dt, out float el)) return null;
        float phase = SchwingRules.ThrowOf(Drawn) != SchwingThrow.None ? Mathf.Clamp(el / 1.0f, 0f, 0.999f)
            : (SchwingStance)Drawn is SchwingStance.Down or SchwingStance.Stumble
                ? Mathf.Clamp(el / 0.6f, 0f, 0.999f)
                : (el / 1.5f) % 1f;
        float blend = Mathf.Clamp(el / 0.12f, 0f, 1f);
        int prev = Prev > 0 ? Avatar.HumanMeshBuilder.SchwingMoves + Prev : -1;
        return new Avatar.DanceParams(Audio.Cd.MusicStyle.Pop, Avatar.HumanMeshBuilder.SchwingMoves + Drawn,
            0f, phase, 0, Weight, prev, blend);
    }

    /// <summary>E at the sawdust ring while the Schwingen is open (#1269): join the queue, or give the place up. Online only.</summary>
    public Interaction? RingInteraction()
    {
        if (SchwingManager.Client is not { } bouts || !NetLink.Online(Body) || bouts.Current != null || Body.Ride != RideKind.OnFoot || Body.InDuel || Body.Downed
            || !SchwingRing.At(Body)) return null;
        return new(bouts.Queued ? "Leave the queue" : "Wrestle: Schwingen", default, InBar: true);
    }

    internal bool TryJoinRing()
    {
        if (RingInteraction() == null) return false;
        SchwingManager.Client!.EngageRing();
        return true;
    }
}
