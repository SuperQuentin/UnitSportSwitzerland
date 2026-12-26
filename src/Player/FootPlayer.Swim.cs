using Godot;
using UnitSport.Avatar;
using UnitSport.Core;

namespace UnitSport.Player;

/// <summary>What <see cref="PlayerSwim"/>, the body in the water, needs of the body, and the swimming figure as everyone sees it.</summary>
public partial class FootPlayer
{
    /// <summary>On foot, in the water: <see cref="Anim"/> = (stroke speed, stroke phase, <see cref="SwimStyle"/>, 0).</summary>
    public const int PoseSwim = 4;

    /// <summary>The body in the water: swimming, diving, the air, wading.</summary>
    public PlayerSwim Swim => _swim ??= new PlayerSwim(this);
    private PlayerSwim? _swim;

    /// <summary>Spray and foam round a wader's legs (every peer).</summary>
    private WadeFx WadeLook => _wadeLook ??= new WadeFx(this);
    private WadeFx? _wadeLook;

    /// <summary>
    /// In the water, swimming (on every peer: a remote copy reads it from the replicated pose).
    /// Items are holstered while it lasts.
    /// </summary>
    public bool IsSwimming => !Net.NetLink.Dropped(this) && IsMultiplayerAuthority()
        ? Swim.Active
        : PoseKind == PoseSwim && RideKindId == (int)RideKind.OnFoot;

    /// <summary>The body hit the ground at this speed, m/s.</summary>
    internal void SayLanded(float speed) => Landed?.Invoke(speed);

    /// <summary>Probes and screenshots: third or first person for this run (V's switch, never saved to the settings).</summary>
    internal void DebugThirdPerson(bool third)
    {
        if (_thirdPerson == third || XR.XrSession.Active) return;
        _thirdPerson = third;
        if (!third && _camera != null) _camera.Transform = new Transform3D(Basis.Identity, new Vector3(0, EyeHeight, 0));
        _pivotY = float.NaN;
        _armBlend = 1f;
        RefreshVisual(force: true);
    }

    /// <summary>
    /// Draws the swimming figure from the published pose, owner and remote alike (from
    /// <see cref="ApplyFootPose"/>). The stroke is <see cref="PlayerSwim.DrawnPhase"/>.
    /// </summary>
    private void ApplySwimFigure()
    {
        if (_walker == null) return;
        float dt = (float)GetProcessDeltaTime();
        var style = (SwimStyle)Mathf.Clamp(Mathf.RoundToInt(Anim.Z), 0, 2);
        float phase = Swim.DrawnPhase(style, dt);
        _poseWait += dt;
        var key = new FootPoseKey(_walker, PoseSwim, 1000f * (int)style + Mathf.Round(Anim.X * 10f), phase,
            ItemArmPose.None, 0f, null, Hat, _walkPalette, HumanMeshBuilder.SmoothFigures);
        if (key != _poseKey && !HoldRemoteFigure())
        {
            _poseKey = key;
            _mountsKey = key;
            _poseWait = 0f;
            _walker.Show(new FigureLook(_walkPalette, Hat: Hat));
            HumanMeshBuilder.PoseSwim(_walker, style, phase);
            _poseMounts = HumanMeshBuilder.MountsForSwim(style, phase);
        }
        _walker.Transform = BodyPose * FlinchPose(dt);
        // holstered: nothing in the hands while swimming
        HandLocal = null;
        PlaceBack(_poseMounts);
    }
}
