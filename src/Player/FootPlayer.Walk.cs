using Godot;

namespace UnitSport.Player;

/// <summary>What <see cref="PlayerWalk"/>, the walk on foot, needs of the body beyond what everyone sees.</summary>
public partial class FootPlayer
{
    /// <summary>The walk, run, jump, slide, wall jump and mantle of a body on foot.</summary>
    public PlayerWalk Walk => _walk ??= new PlayerWalk(this);
    private PlayerWalk? _walk;

    /// <summary>Seconds left of being dazed: no movement input.</summary>
    internal float StunTimer { get => _stunTimer; set => _stunTimer = value; }

    /// <summary>The fastest this fall has been, m/s: what the landing costs.</summary>
    internal float FallSpeed { get => _fallSpeed; set => _fallSpeed = value; }

    /// <summary>The capsule's height now: <see cref="StandHeight"/>, or shorter in a slide.</summary>
    internal float BodyHeight => _capsule.Height;

    /// <summary>A standing body for "is there room" tests, 3 cm slimmer so a wall it leans on does not count.</summary>
    internal CapsuleShape3D StandProbe => _standProbe ??= new CapsuleShape3D { Radius = BodyRadius - 0.03f, Height = StandHeight };

    /// <summary>A jump was made on foot, whichever way of moving made it.</summary>
    internal void SayJumped() => Jumped?.Invoke();

    /// <summary>The base jump: the wingsuit opens in the fall.</summary>
    internal void OpenWingsuit(Vector3 velocity)
    {
        ApplyRide(RideKind.Wingsuit, velocity);
        Announced?.Invoke("WINGSUIT", true);
    }
}
