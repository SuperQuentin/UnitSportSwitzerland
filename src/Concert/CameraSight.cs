using System.Numerics;

namespace UnitSport.Concert;

/// <summary>
/// Whether something the picture shows stands between a camera's lens and its subject (#2597): the things with no collider
/// (the moving heads on the deck, the other artists, the other cameras and their operators) as balls. A moving head a metre
/// in front of a long lens filled its whole picture, black. Pure (tier 0): no engine types.
/// </summary>
public static class CameraSight
{
    /// <summary>A thing in the way: a ball.</summary>
    public readonly record struct Ball(Vector3 At, float Radius);

    /// <summary>The feeds' near plane, m: nearer than this nothing is in the picture.</summary>
    public const float Near = 0.7f;

    /// <summary>Whether any ball, past the near plane, is on the line from the lens to a point.</summary>
    public static bool Hides(Vector3 lens, Vector3 point, IReadOnlyList<Ball> balls)
    {
        var line = point - lens;
        float len = line.Length();
        if (len < 1e-3f) return false;
        var dir = line / len;
        for (int i = 0; i < balls.Count; i++)
        {
            var b = balls[i];
            float along = Vector3.Dot(b.At - lens, dir);
            // behind the lens or clipped away, or past the subject
            if (along + b.Radius <= Near || along >= len - b.Radius) continue;
            if ((b.At - lens - dir * along).LengthSquared() < b.Radius * b.Radius) return true;
        }
        return false;
    }

    /// <summary>
    /// Whether a ball fills the middle of the view (half its height or more): what blocks a picture with no one subject, a
    /// wide or the crowd's.
    /// </summary>
    public static bool Fills(Vector3 lens, Vector3 forward, float fovDeg, IReadOnlyList<Ball> balls)
    {
        float half = 0.5f * MathF.Tan(fovDeg * MathF.PI / 360f);
        for (int i = 0; i < balls.Count; i++)
        {
            var b = balls[i];
            float along = Vector3.Dot(b.At - lens, forward);
            if (along + b.Radius <= Near) continue;
            along = MathF.Max(along, Near);
            if ((b.At - lens - forward * along).Length() < b.Radius && b.Radius >= along * half) return true;
        }
        return false;
    }
}
