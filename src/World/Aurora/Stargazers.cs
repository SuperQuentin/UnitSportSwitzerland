using Godot;
using UnitSport.Avatar;

namespace UnitSport.World.Aurora;

/// <summary>
/// People looking up at the northern lights (#2945): some passers-by stop for a while, the street's standing people look up
/// now and then. Each screen's own, as the walkers are; a pure function of the person and the time, nothing kept.
/// </summary>
public static class Stargazers
{
    /// <summary>Under this they are too faint to stop anybody.</summary>
    private const float Worth = 0.25f;

    /// <summary>Whether this person is looking now: one walker in three, for a third of each minute or so; <paramref name="often"/>, everybody by turns.</summary>
    public static bool Watching(long who, double now, bool often = false)
    {
        if (AuroraSky.Now.Showing < Worth) return false;
        uint h = (uint)(who * 2654435761L) >> 8;
        if (!often && h % 3 != 0) return false;
        double round = 40 + h % 23;
        return (now + h % 61) % round < round * (often ? 0.5 : 0.35);
    }

    /// <summary>Turns a figure's head toward them by <paramref name="share"/> (0: back to its pose), at a person's pace. After its pose.</summary>
    public static void LookUp(SkinnedFigure f, float share, float dt)
    {
        share = Mathf.Clamp(share, 0f, 1f);
        if (share <= 0f && f.Gaze == 0f && f.Lift == 0f) return;
        float yaw = 0f, lift = 0f;
        if (share > 0f)
        {
            var way = f.GlobalBasis.Orthonormalized().Inverse() * AuroraSky.Now.Toward;
            // no further round than a neck goes: who has them at the back looks up all the same
            yaw = Mathf.Clamp(Mathf.Atan2(-way.X, -way.Z), -1.0f, 1.0f) * share;
            lift = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(way.Y, -1f, 1f)), 0.2f, 0.65f) * share;
        }
        f.SetGaze(Mathf.MoveToward(f.Gaze, yaw, 1.6f * dt), Mathf.MoveToward(f.Lift, lift, 1.1f * dt));
    }
}
