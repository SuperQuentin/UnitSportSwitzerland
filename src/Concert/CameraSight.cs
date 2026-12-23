using System;
using System.Collections.Generic;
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

    /// <summary>How far behind its lens and to its left a Steadicam's operator stands, m (<c>SteadicamOperator</c>).</summary>
    public const float OperatorBack = 0.55f, OperatorAside = 0.16f;

    /// <summary>
    /// A Steadicam as a thing in another camera's way (#2597): the camera at <paramref name="lens"/> turned <paramref name="yaw"/> with its hood,
    /// the sled under it, and the operator behind, from the deck at <paramref name="deck"/> to their head.
    /// </summary>
    public static void Steadicam(Vector3 lens, float yaw, float deck, List<Ball> into)
    {
        var ahead = new Vector3(-MathF.Sin(yaw), 0f, -MathF.Cos(yaw));
        var right = new Vector3(MathF.Cos(yaw), 0f, -MathF.Sin(yaw));
        into.Add(new(lens, 0.35f));
        into.Add(new(lens + ahead * 0.4f, 0.2f));
        into.Add(new(lens - Vector3.UnitY * 0.75f, 0.18f));
        var feet = (lens - ahead * OperatorBack - right * OperatorAside) with { Y = deck };
        foreach (float y in Heights) into.Add(new(feet + Vector3.UnitY * y, 0.28f));
    }

    private static readonly float[] Heights = { 0.3f, 0.75f, 1.2f, 1.62f };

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
