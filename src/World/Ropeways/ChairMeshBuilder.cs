using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Core;
using UnitSport.World.Coasters;

namespace UnitSport.World.Ropeways;

/// <summary>
/// A chairlift's chair (#3383), built for its number of seats: the grip on the cable, an arm bent back behind the riders, a
/// cross-beam over their heads, a hoop of tube round the bench, a slatted cushion and backrest for each seat. Nothing goes
/// through a rider or the safety bar, which is <see cref="LiftBoardingMeshes.Bar"/>, on a node of its own.
/// The origin is at the cable, -Z the way it goes; the riders sit where <c>FootPlayer.LiftPose</c> puts them.
/// </summary>
public static class ChairMeshBuilder
{
    /// <summary>The bench's line below the cable, m: <see cref="RopewayLine.Hang"/> of a chair.</summary>
    public const float Hang = 2.3f;

    private static readonly Color Steel = new(0.55f, 0.57f, 0.60f), Dull = new(0.40f, 0.42f, 0.45f), Pad = new(0.10f, 0.16f, 0.30f), Black = new(0.11f, 0.11f, 0.12f);
    /// <summary>The pads of heated seats: dark red, as many of the real ones are.</summary>
    private static readonly Color Warm = new(0.34f, 0.07f, 0.06f);
    private static readonly Dictionary<(int, bool), ArrayMesh> Cache = new();

    /// <summary>One chair of <paramref name="seats"/>, shared by every lift that has it.</summary>
    public static ArrayMesh Mesh(int seats, bool heated = false)
    {
        seats = Math.Clamp(seats, 1, 8);
        if (!Cache.TryGetValue((seats, heated), out var mesh)) Cache[(seats, heated)] = mesh = Build(seats, heated ? Warm : Pad);
        return mesh;
    }

    private static ArrayMesh Build(int seats, Color pad)
    {
        var m = new CoasterMesh();
        var hip = LiftBoardingMeshes.Hip(Hang, 0);
        // the seat's top is under the thighs, the backrest behind the back, the hoop behind that
        float top = hip.Y - 0.10f, back = hip.Z + 0.17f, frame = back + 0.09f;
        float half = seats * LiftBoarding.SeatPitch / 2 + 0.05f, beam = -0.92f, low = top - 0.09f;

        // the grip: its jaws round the cable, the spring's housing, the two rollers that open it in a station
        m.Box(new Vector3(0, 0, 0), new Vector3(0.12f, 0.12f, 0.34f), Dull);
        m.Box(new Vector3(0.02f, 0.12f, 0.02f), new Vector3(0.10f, 0.14f, 0.24f), Black, new Basis(Vector3.Right, 0.25f));
        foreach (float z in new[] { -0.15f, 0.17f })
            m.Tube(new Vector3(0.06f, 0.05f, z), new Vector3(0.12f, 0.05f, z), 0.045f, Steel, 10, caps: true);

        // the arm: straight down, then back to the beam
        Bent(m, [new(0, -0.04f, 0), new(0, beam, 0), new(0, beam, frame)], 0.16f, 0.042f, Steel, Vector3.Right);
        m.Box(new Vector3(0, beam, frame - 0.03f), new Vector3(0.20f, 0.12f, 0.16f), Dull);

        // the hoop: over the riders, down both sides, forward under the bench as its armrests
        Bent(m, [new(-half, low, frame), new(-half, beam, frame), new(half, beam, frame), new(half, low, frame)], 0.22f, 0.030f, Steel, Vector3.Back);
        foreach (float s in new[] { -1f, 1f })
        {
            float x = s * half;
            Bent(m, [new(x, low + 0.02f, frame), new(x, low + 0.02f, hip.Z - 0.40f), new(x, low + 0.24f, hip.Z - 0.40f), new(x, low + 0.24f, frame)],
                0.07f, 0.018f, Steel, Vector3.Right);
        }
        // what the pads are screwed on
        foreach (float z in new[] { hip.Z - 0.22f, hip.Z + 0.12f })
            m.Tube(new Vector3(-half, low, z), new Vector3(half, low, z), 0.022f, Dull, 8);
        m.Tube(new Vector3(-half, top + 0.34f, frame), new Vector3(half, top + 0.34f, frame), 0.020f, Dull, 8);

        for (int seat = 0; seat < seats; seat++)
        {
            float x = (seat - (seats - 1) * 0.5f) * LiftBoarding.SeatPitch;
            const float wide = LiftBoarding.SeatPitch - 0.04f;
            // the cushion, its front edge rounded down behind the knees
            m.Box(new Vector3(x, top - 0.035f, hip.Z - 0.08f), new Vector3(wide, 0.07f, 0.46f), pad);
            m.Box(new Vector3(x, top - 0.055f, hip.Z - 0.32f), new Vector3(wide, 0.06f, 0.06f), pad, new Basis(Vector3.Right, -0.6f));
            // the backrest, in two slats with a gap
            var lean = new Basis(Vector3.Right, 0.10f);
            m.Box(new Vector3(x, top + 0.17f, back), new Vector3(wide, 0.18f, 0.05f), pad, lean);
            m.Box(new Vector3(x, top + 0.41f, back + 0.025f), new Vector3(wide, 0.18f, 0.05f), pad, lean);
            m.Box(new Vector3(x, top + 0.29f, back + 0.045f), new Vector3(0.06f, 0.42f, 0.03f), Black, lean);
        }
        ShowcaseTrace.Mark();
        return m.Build();
    }

    /// <summary>A tube through some corners, each rounded by <paramref name="bend"/> m; all in the plane across <paramref name="normal"/>.</summary>
    private static void Bent(CoasterMesh m, ReadOnlySpan<Vector3> corners, float bend, float radius, Color colour, Vector3 normal)
    {
        const int steps = 5;
        var path = new List<Vector3> { corners[0] };
        for (int i = 1; i < corners.Length - 1; i++)
        {
            Vector3 from = corners[i] + (corners[i - 1] - corners[i]).Normalized() * bend, to = corners[i] + (corners[i + 1] - corners[i]).Normalized() * bend;
            for (int k = 0; k <= steps; k++)
            {
                float t = k / (float)steps;
                path.Add(from.Lerp(corners[i], t).Lerp(corners[i].Lerp(to, t), t));
            }
        }
        path.Add(corners[^1]);
        var side = new Vector3[path.Count];
        var up = new Vector3[path.Count];
        for (int i = 0; i < path.Count; i++)
        {
            var along = (path[Math.Min(i + 1, path.Count - 1)] - path[Math.Max(i - 1, 0)]).Normalized();
            side[i] = normal;
            up[i] = along.Cross(normal);
        }
        m.Sweep(path, side, up, radius, 10, colour);
    }
}
