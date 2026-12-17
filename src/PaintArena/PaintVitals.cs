using System;
using Godot;

namespace UnitSport.PaintArena;

/// <summary>
/// What a player of the paint arena wants this tick, whatever reads it: the keys, a pad, a check or later a bot
/// (docs/notes/general/new-feature-bots). <c>Move</c> is the stick as <c>PlayerInput.Move</c> has it (x right, y back,
/// length up to 1); <c>Yaw</c> and <c>Pitch</c> are the view, so the intent is relative to the camera.
/// </summary>
public readonly record struct PaintIntent(Vector2 Move, float Yaw, float Pitch, bool Jump, bool Dive, bool Fire, bool Charge = false)
{
    /// <summary>The move as a world direction on the ground, length up to 1.</summary>
    public Vector3 Wish
    {
        get
        {
            var w = new Basis(Vector3.Up, Yaw) * new Vector3(Move.X, 0, Move.Y);
            return w.LengthSquared() > 1f ? w.Normalized() : w;
        }
    }

    /// <summary>The direction the view looks along.</summary>
    public Vector3 Look => new Basis(Vector3.Up, Yaw) * new Basis(Vector3.Right, Pitch) * Vector3.Forward;
}

/// <summary>
/// Health, tank and the splat / respawn cycle of the one player (#2408): pure rules, ticked by the player's physics step.
/// Health refills after <see cref="PaintTuning.HealRest"/> unhurt (faster swimming); enemy paint hurts down to a floor; the tank
/// refills fast swimming and slowly otherwise, never while firing; at 0 health the player splats, waits and respawns protected.
/// </summary>
public sealed class PaintVitals
{
    public float Health { get; private set; } = PaintTuning.HealthMax;
    public float Tank { get; private set; } = PaintTuning.TankMax;
    /// <summary>Seconds left of the splat countdown, 0 when alive.</summary>
    public float SplatLeft { get; private set; }
    /// <summary>Seconds of protection left after a respawn (a hit does nothing; firing ends it early).</summary>
    public float Protected { get; private set; }
    private float _overdraft;
    public float SinceHurt { get; private set; } = 99f;
    public float SinceFire { get; private set; } = 99f;
    public bool Alive => SplatLeft <= 0f;
    /// <summary>
    /// A networked player's own copy (#2408 phase 2): the server owns health, protection and the splat / respawn cycle, so <see cref="Tick"/> neither hurts nor heals,
    /// and never brings a splatted player back by itself (<see cref="Down"/> and <see cref="Respawn"/> from the server's events do). The tank is predicted.
    /// </summary>
    public bool Mirrored { get; set; }
    public int Splats { get; private set; }

    public float HealthFraction => Health / PaintTuning.HealthMax;
    public float TankFraction => Tank / PaintTuning.TankMax;

    /// <summary>A shot leaves: false (an empty click) when the tank has less than one shot's worth.</summary>
    public bool TryFire()
    {
        if (!Alive || Tank < PaintTuning.TankPerShot) return false;
        Tank -= PaintTuning.TankPerShot;
        SinceFire = 0f;
        Protected = 0f;
        return true;
    }

    /// <summary>A charged shot leaves: pays <see cref="PaintCharge.TankCost"/> of <paramref name="charge"/>. False (nothing paid) when the tank does not hold the cheapest useful one.</summary>
    public bool TryFireCharged(float charge)
    {
        if (!Alive || charge < PaintTuning.ChargeMin || Tank < PaintCharge.TankCost(PaintTuning.ChargeMin)) return false;
        Tank = MathF.Max(0f, Tank - PaintCharge.TankCost(MathF.Min(charge, PaintCharge.Affordable(Tank))));
        SinceFire = 0f;
        Protected = 0f;
        return true;
    }

    /// <summary>
    /// A shot of <paramref name="cost"/> leaves on the server, whose tank may be a little behind the shooter's: paid when the tank is within
    /// <paramref name="slack"/> of it (the tank then goes to 0 at the least). False, nothing paid, when dead or further short.
    /// </summary>
    public bool TryPay(float cost, float slack)
    {
        float over = MathF.Max(0f, cost - Tank);   // what the tank cannot cover: drawn on the slack, which a refill gives back
        if (!Alive || _overdraft + over > slack) return false;
        _overdraft += over;
        Tank = MathF.Max(0f, Tank - cost);
        SinceFire = 0f;
        Protected = 0f;
        return true;
    }

    /// <summary>Damage from a shot. True when it splatted the player (health reached 0). Nothing while protected or already splatted.</summary>
    public bool Hit(float damage)
    {
        if (!Alive || Protected > 0f) return false;
        Health = MathF.Max(0f, Health - damage);
        SinceHurt = 0f;
        if (Health > 0f) return false;
        SplatLeft = PaintTuning.RespawnSeconds;
        Splats++;
        return true;
    }

    /// <summary>
    /// One step. <paramref name="onEnemyPaint"/>: standing in the other team's paint; <paramref name="swimming"/>: diving in own paint;
    /// <paramref name="firing"/>: the trigger is held. Returns true on the tick the player respawns.
    /// </summary>
    public bool Tick(float dt, bool onEnemyPaint, bool swimming, bool firing)
    {
        SinceFire += dt;
        SinceHurt += dt;
        if (Mirrored) return MirrorTick(dt, swimming, firing);
        if (!Alive)
        {
            SplatLeft = MathF.Max(0f, SplatLeft - dt);
            if (SplatLeft > 0f) return false;
            Respawn();
            return true;
        }
        if (Protected > 0f) Protected = MathF.Max(0f, Protected - dt);
        if (onEnemyPaint && Health > PaintTuning.HealthFloorInEnemyPaint)
        {
            Health = MathF.Max(PaintTuning.HealthFloorInEnemyPaint, Health - PaintTuning.EnemyPaintDamage * dt);
            SinceHurt = 0f;
        }
        else if (onEnemyPaint) SinceHurt = 0f;   // standing in it keeps the wound open
        if (SinceHurt >= PaintTuning.HealRest && Health < PaintTuning.HealthMax)
            Health = MathF.Min(PaintTuning.HealthMax, Health + (swimming ? PaintTuning.HealSwim : PaintTuning.HealStand) * dt);
        if (!firing && SinceFire >= PaintTuning.TankRefillAfterFire && Tank < PaintTuning.TankMax)
        {
            float seconds = swimming ? PaintTuning.TankRefillSwimSeconds : PaintTuning.TankRefillStandSeconds;
            Tank = MathF.Min(PaintTuning.TankMax, Tank + PaintTuning.TankMax / seconds * dt);
            _overdraft = 0f;
        }
        return false;
    }

    private bool MirrorTick(float dt, bool swimming, bool firing)
    {
        if (!Alive) { SplatLeft = MathF.Max(SplatLeft - dt, 0.001f); return false; }   // the countdown is shown, but only the server's Up ends it
        if (Protected > 0f) Protected = MathF.Max(0f, Protected - dt);
        if (!firing && SinceFire >= PaintTuning.TankRefillAfterFire && Tank < PaintTuning.TankMax)
        {
            float seconds = swimming ? PaintTuning.TankRefillSwimSeconds : PaintTuning.TankRefillStandSeconds;
            Tank = MathF.Min(PaintTuning.TankMax, Tank + PaintTuning.TankMax / seconds * dt);
        }
        return false;
    }

    /// <summary>The server's word on this player: its health and protection (seconds), and the tank when it differs from the prediction.</summary>
    public void Take(float health, float protectedSeconds, float? tank)
    {
        if (!Alive) return;
        Health = Math.Clamp(health, 0f, PaintTuning.HealthMax);
        Protected = MathF.Max(0f, protectedSeconds);
        if (tank is float t) Tank = Math.Clamp(t, 0f, PaintTuning.TankMax);
    }

    /// <summary>The server splatted this player: health gone, the countdown shown (the server's <c>Up</c> ends it).</summary>
    public void Down()
    {
        if (!Alive) return;
        Health = 0f;
        SplatLeft = PaintTuning.RespawnSeconds;
        Splats++;
    }

    /// <summary>Back with full health and tank and the protection of <see cref="PaintTuning.ProtectSeconds"/>.</summary>
    public void Respawn()
    {
        SplatLeft = 0f;
        Health = PaintTuning.HealthMax;
        Tank = PaintTuning.TankMax;
        _overdraft = 0f;
        Protected = PaintTuning.ProtectSeconds;
        SinceHurt = 99f;
    }

    /// <summary>Takes paint out of the tank (a check's way to an empty tank without firing).</summary>
    public void Drain(float amount) => Tank = MathF.Max(0f, Tank - amount);

    /// <summary>Everything as at the start (the arena's reset key).</summary>
    public void Reset()
    {
        Respawn();
        Protected = 0f;
        SinceFire = 99f;
    }
}
