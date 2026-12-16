using Godot;

namespace UnitSport.PaintArena;

/// <summary>
/// What a <see cref="PaintPlay"/> is attached to (#2408 phase 2): where its team, its health and tank, its permission to act and the leaving of a shot come from.
/// <see cref="OfflinePaintSource"/> is the sandbox and the check, exactly as phase 1 played; the networked one is the server's match, which owns the real
/// vitals and judges every shot. The body, the camera, the marker and the pictures stay <c>PaintPlay</c>'s whichever source it has.
/// </summary>
public interface IPaintSource
{
    /// <summary>The team this body plays for: its colour, its paint, its spawn.</summary>
    PaintTeam Team { get; }

    /// <summary>The body's health, tank and splat countdown (the offline source owns them; a networked one mirrors the server's).</summary>
    PaintVitals Vitals { get; }

    /// <summary>The practice arena: dummies, the reset key and the timer exist only here.</summary>
    bool Offline { get; }

    /// <summary>The body takes input (false after the match ends: it stands still).</summary>
    bool CanControl { get; }

    /// <summary>The trigger works (false during a match's countdown).</summary>
    bool CanFire { get; }

    /// <summary>The team of another body, by its peer id (the colour its view draws in); None when not in this match.</summary>
    PaintTeam TeamOf(long peer);

    /// <summary>Where the <paramref name="turn"/>th respawn puts the body (the first is its place on entering).</summary>
    ArenaSpawn SpawnFor(ArenaLayout layout, int turn);

    /// <summary>A shot leaves the muzzle (arena-local): <paramref name="charge"/> 0 is the marker, 0.25 to 1 a charged shot.</summary>
    void Fire(PaintPlay play, Vector3 muzzle, Vector3 dir, float charge);
}

/// <summary>The sandbox's source (<c>--paintarena</c>, <c>--paintcheck</c>): team A alone against the dummies, its own vitals, every shot drawn and applied locally.</summary>
public sealed class OfflinePaintSource : IPaintSource
{
    public PaintTeam Team => PaintTeam.A;
    public PaintVitals Vitals { get; } = new();
    public bool Offline => true;
    public bool CanControl => true;
    public bool CanFire => true;
    public PaintTeam TeamOf(long peer) => PaintTeam.A;
    public ArenaSpawn SpawnFor(ArenaLayout layout, int turn) => layout.SpawnsA[turn % layout.SpawnsA.Count];

    public void Fire(PaintPlay play, Vector3 muzzle, Vector3 dir, float charge)
    {
        if (charge > 0f)
            play.Shots.Fire(muzzle, dir, Team, PaintCharge.Speed(charge), PaintTuning.ChargeSpreadMax, floatTime: PaintCharge.FloatTime(charge), charge: charge);
        else
            play.Shots.Fire(muzzle, dir, Team, PaintTuning.ShotSpeed, PaintTuning.Spread);
    }
}
