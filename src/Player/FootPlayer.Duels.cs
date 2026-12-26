using Godot;
using UnitSport.Combat;

namespace UnitSport.Player;

/// <summary>
/// The duels a player can be in: a fist fight (#495, <see cref="PlayerFight"/>), an aura battle (#907, <see cref="PlayerAura"/>)
/// and Schwingen (#1269, <see cref="PlayerSchwing"/>). Here are the replicated poses (they stay on the body: a property's path is
/// part of the protocol) and what the three need of the body's view.
/// </summary>
public partial class FootPlayer
{
    /// <summary>A fist fight's local fighter, and its pose on every peer.</summary>
    public PlayerFight Fight => _fight ??= new PlayerFight(this);
    private PlayerFight? _fight;

    /// <summary>A Schwingen bout's local wrestler, and its pose on every peer.</summary>
    public PlayerSchwing Schwing => _schwing ??= new PlayerSchwing(this);
    private PlayerSchwing? _schwing;

    /// <summary>An aura battle's local battler, and its pose on every peer.</summary>
    public PlayerAura Aura => _aura ??= new PlayerAura(this);
    private PlayerAura? _aura;

    /// <summary>
    /// What the fighter is doing (<see cref="FightStance"/>, or a move at <see cref="FightStance.MoveBase"/>);
    /// 0 when not fighting. The owner writes it; the server reads its copy for the guard.
    /// </summary>
    [Export] public int FightPose { get; set; }

    /// <summary>
    /// What the wrestler is doing (<see cref="SchwingStance"/>, or a throw at <see cref="SchwingStance.ThrowBase"/>); 0 when not wrestling.
    /// The owner writes the pose the server sent; nothing scores from it.
    /// </summary>
    [Export] public int SchwingPose { get; set; }

    /// <summary>
    /// What the battler is doing (<see cref="AuraStance"/>, or a move at <see cref="AuraStance.MoveBase"/>);
    /// 0 when not in a battle. The owner writes it; nothing scores from it.
    /// </summary>
    [Export] public int AuraPose { get; set; }

    /// <summary>In a fist fight (on every peer): no items, emotes or interactions.</summary>
    public bool Fighting => FightPose != 0;

    /// <summary>Wrestling (on every peer).</summary>
    public bool InSchwing => SchwingPose != 0;

    /// <summary>In an aura battle (on every peer).</summary>
    public bool InAura => AuraPose != 0;

    /// <summary>In a fist fight, an aura battle or a Schwingen bout (on every peer): no items, emotes or interactions.</summary>
    public bool InDuel => FightPose != 0 || AuraPose != 0 || SchwingPose != 0;

    /// <summary>This body's camera (the local player's), or null.</summary>
    internal Camera3D? Lens => _camera;
    internal bool HasCamera => _camera != null;

    /// <summary>The walking figure is shown (true when there is none yet).</summary>
    internal bool FigureVisible => _walker?.Visible ?? true;

    /// <summary>
    /// A duel owns the view this frame: the figure posed, seen from its own eye in VR (which keeps the head's view) and from
    /// outside otherwise. True when the duel has a camera to place.
    /// </summary>
    internal bool ShowDuelBody()
    {
        if (XR.XrSession.Active)
        {
            Rotation = new Vector3(0, _viewYaw, 0);
            ApplyFootPose();
            SeeBodyFromEye(true);
            return false;
        }
        if (_walker != null) _walker.Visible = true;
        ApplyFootPose();
        SeeBodyFromEye(false);
        return _camera != null;
    }

    /// <summary>A duel is over: the figure as it was, and the chase camera picks up from behind the body as it now faces.</summary>
    internal void LeaveDuelView(bool figureVisible)
    {
        if (_walker != null) _walker.Visible = figureVisible;
        _viewYaw = Rotation.Y;
        _pivotY = float.NaN;
    }

    /// <summary>How far a duel's camera gets from <paramref name="target"/> to <paramref name="wanted"/> (0-1), as the chase camera's arm.</summary>
    internal float DuelReach(Vector3 target, Vector3 wanted, out float through, out Transform3D lensAcross) =>
        ArmReach(target, wanted, SelfExclude, 0.25f, 1f, 0.15f, out through, out lensAcross);
}
