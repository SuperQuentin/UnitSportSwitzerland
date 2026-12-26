// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, TrackedBlockingTests).

using System;

namespace UnitSport.Concert;

/// <summary>
/// A tracked foot kept where it stands: a video's ankles tremble and drift by centimetres, a foot on the ground does not. Down and slow it
/// is held at the place it came down; carried off (<see cref="Reach"/>), lifted or really sliding it goes with the track again, the
/// difference given back over a moment. Places are on the deck, not under the body, so it holds while the body moves over it.
/// </summary>
public struct FootHold
{
    /// <summary>How far the track may be from a held foot before it lets go, m.</summary>
    public const float Reach = 0.1f;
    /// <summary>Lower than this over the ground it is down, higher than twice it is up, m; slower than this it stands, m/s.</summary>
    private const float Down = 0.03f, Still = 0.25f;
    private const float Back = 10f;

    private float _x, _z, _offX, _offZ, _lastX, _lastZ;
    private bool _held, _on;

    /// <summary>Nothing held: the next place is taken as it is.</summary>
    public void Clear() => _on = false;

    /// <summary>One frame: where the track has the foot and how high over standing on it; answers where to draw it.</summary>
    public (float X, float Z) Step(float x, float z, float height, float dt)
    {
        if (!_on) (_on, _held, _offX, _offZ, _lastX, _lastZ) = (true, false, 0f, 0f, x, z);
        float speed = dt > 1e-4f ? Length(x - _lastX, z - _lastZ) / dt : 0f;
        (_lastX, _lastZ) = (x, z);
        float keep = MathF.Exp(-Back * Math.Clamp(dt, 0f, 0.25f));
        if (_held)
        {
            if (height < Down * 2f && Length(_x - x, _z - z) < Reach) return (_x, _z);
            _held = false;
            (_offX, _offZ) = (_x - x, _z - z);
        }
        _offX *= keep; _offZ *= keep;
        if (height < Down && speed < Still)
        {
            _held = true;
            (_x, _z) = (x + _offX, z + _offZ);
            return (_x, _z);
        }
        return (x + _offX, z + _offZ);
    }

    private static float Length(float x, float z) => MathF.Sqrt(x * x + z * z);
}
