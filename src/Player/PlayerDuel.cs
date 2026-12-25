using Godot;
using UnitSport.Core;
using UnitSport.Net;

namespace UnitSport.Player;

/// <summary>
/// What a fist fight (<see cref="PlayerFight"/>), a Schwingen bout (<see cref="PlayerSchwing"/>) and an aura battle
/// (<see cref="PlayerAura"/>) share on a player: the match and the rival's body, the view taken over and handed back, the
/// camera eased to its place, and the replicated pose drawn through the dance layer on every peer. The replicated poses
/// themselves stay on <see cref="FootPlayer"/> (<c>FootPlayer.Duels.cs</c>).
/// </summary>
public abstract class PlayerDuel(FootPlayer body)
{
    protected FootPlayer Body { get; } = body;

    /// <summary>The match the local player is in as last entered, 0 for none, and the rival's body here once it is found.</summary>
    protected int Id { get; private set; }
    protected FootPlayer? Rival { get; private set; }

    private bool _figureWasVisible;
    private Vector3 _camPos;
    private bool _camSet;

    /// <summary>The pose drawn now and the one before it (-1: none), and how much of it shows (0-1).</summary>
    protected int Drawn { get; private set; } = -1;
    protected int Prev { get; private set; } = -1;
    protected float Weight { get; private set; }
    private double _since;

    /// <summary>The floating origin moved: the camera's place with it.</summary>
    internal virtual void OnOriginShifted(OriginShift shift) => _camPos = shift.Point(_camPos);

    /// <summary>Into match <paramref name="id"/>: no rival found yet, the camera to be placed anew, no dance.</summary>
    protected void Begin(int id)
    {
        Id = id;
        Rival = null;
        _camSet = false;
        _figureWasVisible = Body.FigureVisible;
        Body.DanceId = 0;
    }

    /// <summary>Out of the match: the player's own view back.</summary>
    protected void End()
    {
        Id = 0;
        Rival = null;
        Body.LeaveDuelView(_figureWasVisible);
    }

    protected void FindRival(long peer)
    {
        if (Rival != null && !GodotObject.IsInstanceValid(Rival)) Rival = null;
        Rival ??= Body.GetParent()?.GetNodeOrNull<FootPlayer>(PlayerReplication.NodeName(peer));
    }

    /// <summary>
    /// The camera eased towards <paramref name="wanted"/>, short of walls and trees, looking at <paramref name="target"/>; at once
    /// when it is more than <paramref name="jump"/> m off. <paramref name="shakeAt"/> (s) runs the body's camera shake, if any.
    /// Returns the lens.
    /// </summary>
    protected Transform3D PlaceCamera(Vector3 target, Vector3 wanted, float jump, float ease, float? shakeAt = null)
    {
        // walls and trees: the same pull-in as the chase camera
        float reach = Body.DuelReach(target, wanted, out float through, out var lensAcross);
        var at = target.Lerp(wanted, reach);
        _camPos = !_camSet || _camPos.DistanceTo(at) > jump ? at : _camPos.Lerp(at, ease);
        _camSet = true;
        var lens = Transform3D.Identity.Translated(_camPos).LookingAt(target, Vector3.Up);
        if (shakeAt is { } t && Body.CameraShake > 0f)
        {
            lens = lens.Rotated(lens.Basis.Z, Body.CameraShake * Mathf.Sin(t * 61f));
            lens.Origin = _camPos;
        }
        Body.Lens!.GlobalTransform = reach > through ? lensAcross * lens : lens;
        return lens;
    }

    /// <summary>
    /// The replicated <paramref name="pose"/> as this peer draws it: eased in and out, <paramref name="since"/> seconds after this
    /// copy saw it start. False when nothing is drawn.
    /// </summary>
    protected bool StepDrawn(int pose, float dt, out float since)
    {
        Weight = Mathf.MoveToward(Weight, pose != 0 ? 1f : 0f, dt * 5f);
        double now = GameClock.Now;
        if (pose != 0 && pose != Drawn)
        {
            Prev = Drawn;
            Drawn = pose;
            _since = now;
        }
        since = (float)(now - _since);
        if (Weight > 0.001f && Drawn >= 0) return true;
        Drawn = Prev = -1;
        Weight = 0f;
        return false;
    }
}
