using Godot;

namespace UnitSport.Player;

/// <summary>The curvature of a driven line, which every AI driver's corner speed comes from (<see cref="RaceLine"/>).</summary>
public static class LineCurvature
{
    /// <summary>
    /// Signed curvature at <paramref name="b"/>, 1/m, + turning left, from the points <paramref name="half"/> m along the line
    /// before and after it: the turn between the two chords over the distance between their midpoints, which is
    /// <paramref name="half"/> and not twice it (#3401: every bend was read at half its curvature, a R 60 m one as R 120 m).
    /// 0 where the line doubles back or stops short.
    /// </summary>
    public static float At(Vector3 a, Vector3 b, Vector3 c, float half)
    {
        float ux = b.X - a.X, uz = b.Z - a.Z, vx = c.X - b.X, vz = c.Z - b.Z;
        float least = half * half * 0.25f;
        if (ux * ux + uz * uz < least || vx * vx + vz * vz < least) return 0f;
        return Mathf.Atan2(uz * vx - ux * vz, ux * vx + uz * vz) / half;
    }
}
