namespace UnitSport.Core;

/// <summary>
/// Whether a picture still has to wait for the rooms of a building round the camera, a terminal's (#3072), once its ground is
/// complete. Asked every frame of the shot, so rooms that came in beside the ground cost no time after it.
/// </summary>
/// <param name="limit">How long to wait at most after the ground, wall-clock seconds.</param>
public sealed class ShotRooms(double limit)
{
    /// <summary>The rooms must have been there for so many frames: the picture is of a frame drawn with them.</summary>
    public const int Frames = 3;

    private int _there;
    private double _from = -1;

    /// <summary>What was missing as the ground was complete; 0 when nothing was waited for.</summary>
    public int First { get; private set; }
    /// <summary>What is missing now.</summary>
    public int Missing { get; private set; }
    /// <summary>How long the picture waited after its ground, wall-clock seconds.</summary>
    public double Waited { get; private set; }
    /// <summary>The limit is over and some are still missing.</summary>
    public bool GaveUp { get; private set; }

    /// <summary>For the next picture.</summary>
    public void Reset() => (_there, _from, First, Missing, Waited, GaveUp) = (0, -1, 0, 0, 0, false);

    /// <param name="missing">Rooms that are not drawn yet; null: no such building is near, nothing to wait for.</param>
    /// <returns>Whether the picture can be taken.</returns>
    public bool Over(int? missing, bool ground, double wall)
    {
        Missing = missing ?? 0;
        _there = Missing > 0 ? 0 : _there + 1;
        if (!ground) return false;
        if (_from < 0) (_from, First) = (wall, Missing);
        Waited = wall - _from;
        if (missing == null || _there >= Frames) return true;
        return GaveUp = Missing > 0 && Waited >= limit;
    }
}
