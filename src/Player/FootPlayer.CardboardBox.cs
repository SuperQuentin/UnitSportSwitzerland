using Godot;
using UnitSport.Core;
using UnitSport.Items;

namespace UnitSport.Player;

/// <summary>
/// Under a cardboard box (#3294, <c>docs/notes/items/cardboard-box.md</c>). Nothing new on the wire: the owner decides
/// and publishes <see cref="PoseBox"/> in <see cref="PoseKind"/> (speed and step phase in <see cref="Anim"/>, as the
/// stride), and every peer draws the box from that (<see cref="CardboardBoxVisual"/>). <see cref="ToggleBox"/> and
/// <see cref="EnterBox"/> are the intent: the item's Use calls them for a person, a bot's code may for a bot.
/// </summary>
public partial class FootPlayer
{
    public const int PoseBox = 12;

    /// <summary>Under a box, on any peer.</summary>
    public bool InBox => PoseKind == PoseBox;
    /// <summary>A box that is walking: what gives it away.</summary>
    public bool BoxMoving => InBox && CardboardBoxRules.Moving(Anim.X);
    /// <summary>The owner's (or the server's, for a bot) own say: under its own box.</summary>
    public bool Boxed { get; private set; }
    /// <summary>Where the step is, for the feet under a box.</summary>
    internal float BoxStepPhase => _stridePhase;
    /// <summary>This peer's own body, seen from its eyes.</summary>
    internal bool IsLocalFirstPerson => !Npc && !Puppet && IsMultiplayerAuthority() && !_thirdPerson;

    /// <summary>A check's own view switch: first or third person, saving nothing.</summary>
    internal void ShowThirdPerson(bool on)
    {
        _thirdPerson = on;
        _pivotY = float.NaN;
        RefreshVisual(force: true);
    }

    /// <summary>Under or out. Null when done, else why not.</summary>
    public string? ToggleBox() => Boxed ? LeaveBox() : EnterBox();

    /// <summary>Gets under a box, standing on the ground with nothing else going on. Null when done, else why not.</summary>
    public string? EnterBox()
    {
        if (Boxed) return null;
        if (!CanEmote || _ride != null || RidingWith != 0 || Aboard || Sitting || AtRange || !IsOnFloor() || PhoneState != 0 || Eliminated)
            return "Not here: stand on the ground, hands free.";
        Boxed = true;
        DanceId = 0;
        SetBodyHeight(CardboardBoxRules.BodyHeight);
        PoseKind = PoseBox;
        Anim = new Vector4(0f, _stridePhase, 0f, 0f);
        return null;
    }

    /// <summary>Out of one's own box, if there is room to stand up. Null when done, else why not.</summary>
    public string? LeaveBox()
    {
        if (!Boxed) return null;
        if (!Walk.HasHeadroom()) return "No room to stand up here.";
        DropBox();
        return null;
    }

    /// <summary>The box comes off whatever the room: something else has taken the body.</summary>
    private void DropBox()
    {
        if (!Boxed) return;
        Boxed = false;
        if (_ride == null)
        {
            SetBodyHeight(StandHeight);
            if (PoseKind == PoseBox) PoseKind = PoseStride;
        }
    }

    /// <summary>E beside a standing box with somebody under it: in too (#3294). The server answers (<c>PassengerService</c>).</summary>
    private bool TryShareBox()
    {
        if (RidingWith != 0 || InBox || _ride != null || !CanEmote || UnitSport.Vehicles.PassengerService.Instance is not { Online: true } seats) return false;
        foreach (var node in GetTree().GetNodesInGroup(Group))
        {
            if (node is not FootPlayer p || p == this || !p.InBox || p.RidingWith != 0 || p.BoxMoving
                || p.GlobalPosition.DistanceTo(GlobalPosition) > CardboardBoxRules.ShareReach) continue;
            seats.AskSeat(p);
            return true;
        }
        return false;
    }

    private bool _shareJumpHeld = true;

    /// <summary>
    /// The sharer's physics: with its host, whose steps its shoes take. False once the box is gone or Jump was
    /// pressed, and this body is out.
    /// </summary>
    private bool RideSharedBox()
    {
        bool jump = Npc ? FootActions?.Invoke().Jump == true : PlayerInput.Held(PlayerInput.Jump);
        bool pressed = jump && !_shareJumpHeld;
        _shareJumpHeld = jump;
        var host = Host;
        if (host is { InBox: true } && !pressed)
        {
            Anim = host.Anim;
            GlobalPosition = host.GlobalPosition;
            Velocity = host.WorldVelocity;
            if (_thirdPerson) Rotation = new Vector3(0, host.GlobalRotation.Y, 0);
            return true;
        }
        _shareJumpHeld = true;
        UnitSport.Vehicles.PassengerService.Instance?.LeaveSeat();
        StepOut(host?.WorldVelocity ?? Vector3.Zero);
        return true;
    }

    /// <summary>The view under a friend's box: one's own look, from the slot or from behind.</summary>
    private void UpdateBoxCamera(float dt)
    {
        if (_camera == null) return;
        if (_thirdPerson) { UpdateThirdPersonCamera(dt); return; }
        Rotation = new Vector3(0, _viewYaw, 0);
        _camera.Transform = new Transform3D(new Basis(Vector3.Right, _pitch), new Vector3(0, CardboardBoxRules.EyeHeight, 0));
    }

    /// <summary>The owner's frame under a box: kept while nothing else has the body, and published.</summary>
    private bool PublishBoxPose(float dt)
    {
        if (!Boxed) return false;
        if (_ride != null || RidingWith != 0 || Sitting || AtRange || Swim.Active || Downed || KnockedOut || InDuel || Ragdolled
            || _climbing || _carried || CreativeFlying || Floating || _deadTimer > 0 || Eliminated)
        {
            DropBox();
            return false;
        }
        float speed = MathX.FlatLength(Velocity);
        if (CardboardBoxRules.Moving(speed)) _stridePhase = Avatar.HumanMeshBuilder.AdvancePhase(_stridePhase, speed, dt);
        DanceId = 0;
        PoseKind = PoseBox;
        Anim = new Vector4(speed, _stridePhase, 0f, 0f);
        BodyPose = Transform3D.Identity;
        _airTime = 0f;
        return true;
    }
}
