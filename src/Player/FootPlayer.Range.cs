using Godot;
using UnitSport.Core;

namespace UnitSport.Player;

/// <summary>
/// The posture at a held lane of a shooting range (#2407, <c>docs/notes/terrain/shooting-ranges.md</c>): lying on the mat behind a rifle
/// (<see cref="PoseProne"/>) or standing at the table with a pistol. As for a seat (<c>FootPlayer.Sit.cs</c>) the owner decides and nothing new is on
/// the wire: the place is the body's position and turn, the pose its kind, the arms' aim <see cref="ItemAction"/>. <c>ShootingRange.RangeSession</c>
/// takes and leaves it for the player, <c>RangeService</c> for a bot; the body itself leaves it when anything takes it, or when it wishes to walk.
/// </summary>
public partial class FootPlayer
{
    /// <summary>Lying on the belly behind a rifle: the figure's rig is <c>HumanMeshBuilder.PoseProne</c>, <see cref="BodyPose"/> lays it down.</summary>
    public const int PoseProne = 11;

    /// <summary>The eye over the pad at a held lane, m: what the ranges' lines of sight are worked out for (<c>RangeRayCheck</c>).</summary>
    public const float ProneEye = 0.35f, RangeStandEye = 1.55f;

    /// <summary>The figure laid down: its head's eye over the body's origin, its feet 1.5 m behind.</summary>
    private static readonly Transform3D PronePose = new(new Basis(Vector3.Right, -Mathf.Pi / 2f), new Vector3(0f, 0.12f, 1.58f));

    /// <summary>In a held lane's posture (the owner's body, or a bot's here).</summary>
    public bool AtRange { get; private set; }
    private bool _rangeProne, _rangeArmed;

    /// <summary>A line under the name on this player's <see cref="NameTag"/> (a range's score), set by the peer that draws it, never replicated.</summary>
    public string TagNote { get; set; } = "";

    /// <summary>The eye's height over the feet now.</summary>
    private float EyeLevel => AtRange ? _rangeProne ? ProneEye : RangeStandEye : InBox ? Items.CardboardBoxRules.EyeHeight : EyeHeight;

    /// <summary>Puts the body at a lane: its eye over <paramref name="feet"/>, facing <paramref name="yaw"/>, still until it leaves.</summary>
    public void TakeRangePose(Vector3 feet, float yaw, bool prone)
    {
        GlobalPosition = feet;
        Velocity = Vector3.Zero;
        _viewYaw = yaw;
        _pitch = 0f;
        Rotation = new Vector3(0, yaw, 0);
        _landingDip = 0f;
        _body.Disabled = true;
        DanceId = 0;
        _rangeProne = prone;
        _rangeArmed = false;
        AtRange = true;
        PublishRangePose();
    }

    /// <summary>Gets up where it lies.</summary>
    public void LeaveRangePose()
    {
        if (!AtRange) return;
        AtRange = false;
        Velocity = Vector3.Zero;
        _body.Disabled = false;
        PoseKind = PoseStride;
        Anim = Vector4.Zero;
        BodyPose = Transform3D.Identity;
    }

    private void PublishRangePose()
    {
        PoseKind = _rangeProne ? PoseProne : PoseStride;
        Anim = Vector4.Zero;
        BodyPose = _rangeProne ? PronePose : Transform3D.Identity;
    }

    /// <summary>A physics step at the lane: the body stays put; what takes it (a knock-out, a fight, a vehicle) or a wish to walk gets it up. True while still there.</summary>
    private bool RangePhysics(float dt)
    {
        if (!AtRange) return false;
        // the wish that brought it here must be let go of once before it counts as walking off (as for a seat)
        float wish = WalkControls?.Invoke() is { } w ? w.Wish.Length() : Npc ? 0f : PlayerInput.Move.Length();
        if (wish < 0.1f) _rangeArmed = true;
        if (!CanEmote || _ride != null || RidingWith != 0 || Eliminated || _rangeArmed && wish > SitStandWish)
        {
            LeaveRangePose();
            return false;
        }
        Velocity = Vector3.Zero;
        if (_camera != null) _camera.Fov = Mathf.Lerp(_camera.Fov, FovOverride ?? BaseFov, MathX.Damp(14f, dt));
        return true;
    }
}
