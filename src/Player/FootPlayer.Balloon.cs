using Godot;
using UnitSport.Core;
using UnitSport.Items;

namespace UnitSport.Player;

/// <summary>
/// The sky balloon (#3293) on a body: the flight is the owner's (the player's machine, a bot's server), held as any
/// <see cref="Carrier"/> holds it; everyone draws the balloon from the replicated <see cref="BalloonState"/>
/// (<see cref="BalloonRig"/>), so who joins mid-flight sees it. Rules and curve: <see cref="BalloonRules"/>.
/// </summary>
public partial class FootPlayer
{
    public const int BalloonNone = 0, BalloonFilling = 1, BalloonRising = 2;

    private int _balloonState, _balloonSeen;

    /// <summary>Replicated: nothing, filling, or carrying this body up.</summary>
    [Export]
    public int BalloonState
    {
        get => _balloonState;
        set
        {
            _balloonState = value;
            if (value != BalloonNone && !Net.NetworkManager.DedicatedServer) BalloonRig.Ensure(this);
        }
    }

    /// <summary>Replicated: whether others may tie a balloon to this player (the setting): 0 not said yet, then <see cref="BalloonRules.ConsentYes"/> / No.</summary>
    [Export] public int BalloonConsent { get; set; }

    /// <summary><c>--balloontop m</c>: how high it pops, for checks that need a long flight.</summary>
    private static readonly float BalloonTop = CmdArgs.Float("--balloontop") ?? BalloonRules.TopM;

    private Func<(Vector3 At, float Yaw, Vector3 Velocity)?>? _balloonCarry;
    private float _balloonT, _balloonHeight, _balloonYaw;
    private GlobalPos _balloonAt;
    private bool _balloonJump;

    /// <summary>Why this body cannot be taken up now, as only its own machine knows it.</summary>
    public BalloonRefusal BalloonBlocked()
    {
        if (BalloonState != BalloonNone) return BalloonRefusal.AlreadyUp;
        if (KnockedOut || Downed || Eliminated) return BalloonRefusal.Downed;
        if (Indoors) return BalloonRefusal.Indoors;
        if (_ride != null) return BalloonRefusal.InVehicle;
        if (RidingWith != 0 || Aboard) return BalloonRefusal.Aboard;
        if (Sitting || AtRange) return BalloonRefusal.Seated;
        if (Swim.Active) return BalloonRefusal.Swimming;
        if (Carrier != null || InDuel || _climbing || Walk.Mantling || _ragdoll != null) return BalloonRefusal.Busy;
        var up = new PhysicsRayQueryParameters3D
        {
            From = GlobalPosition + Vector3.Up * 2f, To = GlobalPosition + Vector3.Up * 60f, Exclude = SelfExclude, CollideWithAreas = false,
        };
        return GetWorld3D().DirectSpaceState.IntersectRay(up).Count > 0 ? BalloonRefusal.Roof : BalloonRefusal.None;
    }

    /// <summary>Tied: it fills, then up. Only on the peer that moves this body, after <see cref="BalloonBlocked"/> said none.</summary>
    public void StartBalloon()
    {
        if (Origin is not { } origin) return;
        _balloonT = 0f;
        _balloonHeight = 0f;
        _balloonYaw = Rotation.Y;
        _balloonAt = origin.ToGlobal(GlobalPosition);
        _balloonJump = true;   // a jump already held does not cut it
        ShowWhileCarried = true;
        CarriedPose = 1;   // hanging
        DanceId = 0;
        BalloonState = BalloonFilling;
        Carrier = _balloonCarry ??= BalloonCarry;
    }

    /// <summary>Lets go of the line: the body falls free, and the landing that follows does not hurt. A bot's brain calls it too.</summary>
    public void CutBalloon()
    {
        if (BalloonState == BalloonNone) return;
        EndBalloon(new Vector3(0, Mathf.Min(Velocity.Y, 3f), 0));
        Announced?.Invoke("CUT!", true);
    }

    private void EndBalloon(Vector3 velocity)
    {
        BalloonState = BalloonNone;
        if (Carrier != _balloonCarry) return;
        Release(GlobalPosition, velocity);
        SoftLanding = true;
        Walk.JumpHeld = true;   // the press that cut it is not also the base jump's
    }

    private (Vector3 At, float Yaw, Vector3 Velocity)? BalloonCarry()
    {
        if (Origin is not { } origin) return null;
        // died, or moved by something else (a teleport, a respawn): the line is gone
        if (KnockedOut || Downed || Eliminated || origin.ToGlobal(GlobalPosition).DistanceTo(_balloonAt) > 25)
        {
            EndBalloon(Vector3.Zero);
            return null;
        }
        bool jump = !Npc && PlayerInput.Held(PlayerInput.Jump);
        if (jump && !_balloonJump)
        {
            CutBalloon();
            return null;
        }
        _balloonJump = jump;

        float dt = (float)GetPhysicsProcessDeltaTime();
        _balloonT += dt;
        float height = BalloonRules.Height(_balloonT);
        float climb = height - _balloonHeight;
        _balloonHeight = height;
        if (BalloonState == BalloonFilling && _balloonT >= BalloonRules.InflateSeconds)
        {
            BalloonState = BalloonRising;
            if (!Npc) PlayerInput.Rumble(0.5f, 0.8f, 0.25f);
        }
        var wind = World.AirLiftField.WindNow;
        float from = Mathf.DegToRad((float)wind.FromBearingDeg);
        // blowing from a bearing (0 north, -Z; 90 east, +X) toward the other side
        var drift = new Vector3(-Mathf.Sin(from), 0, Mathf.Cos(from)) * (float)wind.Speed * BalloonRules.Drift(_balloonT);
        var at = GlobalPosition + drift * dt + Vector3.Up * climb;
        // a slope steeper than the climb does not swallow the body
        if (BalloonState == BalloonRising && Terrain != null && Terrain.TryGetSurface(at, out float ground) && at.Y < ground + 1f) at.Y = ground + 1f;
        var velocity = drift + Vector3.Up * (dt > 0 ? climb / dt : 0f);

        if (height >= BalloonTop)
        {
            var burst = at + Vector3.Up * BalloonRig.BalloonAt;
            EndBalloon(drift + Vector3.Up * 4f);
            Balloons.SayPop(this, burst);
            Announced?.Invoke("POP!", true);
            return null;
        }
        _balloonAt = origin.ToGlobal(at);
        return (at, _balloonYaw, velocity);
    }

    /// <summary>Every physics step of the owner: the consent it publishes, and a line something else took over.</summary>
    private void TickBalloon()
    {
        BalloonConsent = Npc || GameSettings.Current.BalloonOk ? BalloonRules.ConsentYes : BalloonRules.ConsentNo;
        if (BalloonState != BalloonNone && Carrier != _balloonCarry) BalloonState = BalloonNone;
    }
}
