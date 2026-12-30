using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.World.Ropeways;

/// <summary>
/// The supports of a line (#3383, R3): where the map's cable bends high enough above the ground, a mast between the two ways
/// with its crossarm, the wheels the cable runs over on both sides, a ladder and catwalks; a lattice portal where it is a
/// cable car's or very tall. Pure: Godot maths only.
/// </summary>
public static class LiftPylon
{
    /// <summary>Less than this under the cable, m, and there is no pylon.</summary>
    public const float Least = 2.5f;
    private const float Under = 1f;

    /// <summary>
    /// One pylon's parts, in the frame of <paramref name="frame"/>'s point: x to the right of the way up, -z up the line, y from
    /// the cable down to the ground at <paramref name="drop"/> m under it.
    /// </summary>
    public static List<LiftPart> Build(RopewayLine line, float drop)
    {
        var p = new LiftParts();
        float side = line.Side, mid = -side / 2, foot = -drop - Under;
        switch (line.Kind)
        {
            case RopewayKind.CableCar: Lattice(p, line, drop); break;
            case RopewayKind.TBar or RopewayKind.RopeTow:
            {
                float radius = 0.13f + drop * 0.004f;
                p.Post(new Vector3(mid, foot, 0), -foot + 0.5f, radius, LiftSurface.Galvanised, LiftParts.Steel, top: radius * 0.75f);
                p.Bar(new Vector3(0.15f, 0.35f, 0), new Vector3(-side - 0.15f, 0.35f, 0), 0.05f, LiftSurface.Galvanised, LiftParts.Steel);
                foreach (float x in new[] { 0f, -side }) Sheaves(p, x, 0.8f, 2, 0.13f);
                break;
            }
            default:
            {
                if (drop > 32) { Lattice(p, line, drop); break; }
                float radius = 0.3f + drop * 0.012f, reach = side / 2 + 0.7f;
                p.Post(new Vector3(mid, foot, 0), -foot + 0.75f, radius, LiftSurface.Galvanised, LiftParts.Steel, top: radius * 0.62f);
                p.Box(new Vector3(mid, -drop - 0.2f, 0), new Vector3(radius * 4, 1f, radius * 4), LiftSurface.Concrete, LiftParts.Concrete);
                // the flange on its concrete, bolted
                p.Post(new Vector3(mid, -drop + 0.3f, 0), 0.05f, radius * 1.45f, LiftSurface.Galvanised, LiftParts.Steel, false);
                for (int i = 0; i < 12; i++)
                    p.Post(new Vector3(mid + Mathf.Cos(Mathf.Tau * i / 12) * radius * 1.25f, -drop + 0.35f, Mathf.Sin(Mathf.Tau * i / 12) * radius * 1.25f), 0.06f, 0.025f, LiftSurface.Galvanised, LiftParts.Dark, false);
                p.Box(new Vector3(mid, 0.85f, 0), new Vector3(reach * 2, 0.34f, 0.3f), LiftSurface.Galvanised, LiftParts.Steel, false);
                int wheels = line.Kind == RopewayKind.Gondola ? 8 : 6;
                foreach (float x in new[] { 0f, -side })
                {
                    float outer = x == 0 ? 1 : -1, length = wheels * 0.45f;
                    Sheaves(p, x, length, wheels, 0.2f);
                    p.Bar(new Vector3(x + outer * 0.3f, 0.8f, 0), new Vector3(x + outer * 0.3f, 0.25f, 0), 0.06f, LiftSurface.Galvanised, LiftParts.Steel);
                    // the catwalk beside the wheels, with its rail
                    float w = x + outer * 0.72f;
                    p.Box(new Vector3(w, -0.05f, 0), new Vector3(0.45f, 0.05f, length + 0.4f), LiftSurface.Grating, LiftParts.Dark, false);
                    p.Bar(new Vector3(w + outer * 0.2f, 0.9f, -length / 2 - 0.2f), new Vector3(w + outer * 0.2f, 0.9f, length / 2 + 0.2f), 0.025f, LiftSurface.Galvanised, LiftParts.Steel);
                    foreach (float z in new[] { -length / 2 - 0.2f, 0f, length / 2 + 0.2f })
                        p.Bar(new Vector3(w + outer * 0.2f, -0.05f, z), new Vector3(w + outer * 0.2f, 0.9f, z), 0.02f, LiftSurface.Galvanised, LiftParts.Steel);
                }
                Ladder(p, new Vector3(mid, 0, radius + 0.14f), drop - 2.2f);
                break;
            }
        }
        return p.All;
    }

    /// <summary>A row of grooved wheels under the cable, on the beam that holds them.</summary>
    private static void Sheaves(LiftParts p, float x, float length, int wheels, float radius)
    {
        p.Box(new Vector3(x + 0.11f, -radius, 0), new Vector3(0.05f, 0.16f, length), LiftSurface.Galvanised, LiftParts.Dark, false);
        for (int i = 0; i < wheels; i++)
        {
            float z = ((i + 0.5f) / wheels - 0.5f) * length;
            p.Bar(new Vector3(x - 0.05f, -radius - 0.02f, z), new Vector3(x + 0.07f, -radius - 0.02f, z), radius * 0.95f, LiftSurface.Rubber, LiftParts.Rubber);
        }
    }

    private static void Ladder(LiftParts p, Vector3 top, float down)
    {
        if (down < 1) return;
        foreach (float x in new[] { -0.2f, 0.2f })
            p.Bar(top + new Vector3(x, 0, 0), top + new Vector3(x, -down, 0), 0.02f, LiftSurface.Galvanised, LiftParts.Steel);
        for (float y = 0.3f; y < down; y += 0.6f)
            p.Bar(top + new Vector3(-0.2f, -y, 0), top + new Vector3(0.2f, -y, 0), 0.014f, LiftSurface.Galvanised, LiftParts.Steel);
    }

    /// <summary>Four legs drawing together to a head beam wide enough for both tracks, braced crosswise.</summary>
    private static void Lattice(LiftParts p, RopewayLine line, float drop)
    {
        float side = line.Side, mid = -side / 2, foot = -drop - Under;
        // the legs stand between the two ways where there is room, else outside both, with nothing across where carriers pass
        bool between = side / 2 - LiftStationPlan.Of(line, false).HalfWidth >= 1.25f;
        float headX = between ? 0.7f : side / 2 + 3f, headZ = 0.9f, spread = drop * 0.07f;
        float beam = side / 2 + 1.2f;
        p.Box(new Vector3(mid, 0.95f, 0), new Vector3(Math.Max(beam, headX + 0.4f) * 2, 0.6f, 1.2f), LiftSurface.Galvanised, LiftParts.Steel, false);
        foreach (float x in new[] { 0f, -side })
        {
            // the saddle the track cable lies in
            p.Box(new Vector3(x, 0.3f, 0), new Vector3(0.5f, 0.75f, 4.2f), LiftSurface.Galvanised, LiftParts.Dark, false);
            p.Box(new Vector3(x, -0.12f, 0), new Vector3(0.3f, 0.12f, 5f), LiftSurface.WornSteel, LiftParts.Worn, false);
        }
        Vector3 Leg(int sx, int sz, float t) => new(mid + sx * (headX + spread * t), Mathf.Lerp(0.7f, foot, t), sz * (headZ + spread * t));
        int panels = Math.Max(2, (int)Math.Round(drop / 5f));
        float thick = 0.09f + drop * 0.0016f;
        (int X, int Z)[] round = [(1, 1), (1, -1), (-1, -1), (-1, 1)];
        foreach (var (x, z) in round)
        {
            p.Bar(Leg(x, z, 0), Leg(x, z, 1), thick, LiftSurface.Galvanised, LiftParts.Steel, true);
            var at = Leg(x, z, drop / (drop + Under + 0.7f));
            p.Box(at, new Vector3(1.4f, 1.2f, 1.4f), LiftSurface.Concrete, LiftParts.Concrete);
        }
        for (int i = 0; i < panels; i++)
        {
            float t0 = i / (float)panels * 0.96f, t1 = (i + 1) / (float)panels * 0.96f;
            for (int k = 0; k < 4; k++)
            {
                var (a, b) = (round[k], round[(k + 1) % 4]);
                if (!between && a.X != b.X && -Leg(a.X, a.Z, t0).Y < 7) continue;
                p.Bar(Leg(a.X, a.Z, t1), Leg(b.X, b.Z, t1), thick * 0.5f, LiftSurface.Galvanised, LiftParts.Steel);
                p.Bar(Leg(a.X, a.Z, t0), Leg(b.X, b.Z, t1), thick * 0.45f, LiftSurface.Galvanised, LiftParts.Steel);
                p.Bar(Leg(b.X, b.Z, t0), Leg(a.X, a.Z, t1), thick * 0.45f, LiftSurface.Galvanised, LiftParts.Steel);
            }
        }
    }
}
