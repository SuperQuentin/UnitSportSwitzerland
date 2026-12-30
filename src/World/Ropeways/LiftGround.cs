using System;
using System.Collections.Generic;

namespace UnitSport.World.Ropeways;

/// <summary>
/// The terrain round a station for a thread that may not ask it (#3383): a height not known yet is noted in
/// <see cref="Asked"/> and guessed from the nearest one known. The main thread answers what was asked and the station is worked out
/// again, until it asks nothing: it then stands on true heights alone, as if it had asked the terrain itself. One thread at a time.
/// </summary>
public sealed class LiftGround
{
    private readonly Dictionary<(float Right, float Up), float> _known = new();
    private readonly HashSet<(float Right, float Up)> _asked = new();

    /// <summary>The places asked for and not answered yet.</summary>
    public IReadOnlyCollection<(float Right, float Up)> Asked => _asked;

    public float At(float right, float up)
    {
        if (_known.TryGetValue((right, up), out float h)) return h;
        _asked.Add((right, up));
        float best = float.MaxValue;
        foreach (var ((r, u), y) in _known)
        {
            float d = (r - right) * (r - right) + (u - up) * (u - up);
            if (d < best) (best, h) = (d, y);
        }
        return h;
    }

    /// <summary>Answers one of the places asked for; false when there is none left.</summary>
    public bool Answer(Func<float, float, float> terrain)
    {
        using var next = _asked.GetEnumerator();
        if (!next.MoveNext()) return false;
        var at = next.Current;
        _known[at] = terrain(at.Right, at.Up);
        _asked.Remove(at);
        return true;
    }
}
