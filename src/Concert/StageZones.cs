// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, StageZonesTests).

using System;
using System.Collections.Generic;

namespace UnitSport.Concert;

/// <summary>
/// Ground round something standing on the deck that nobody of the show sets foot in (#2597), stage frame: within <see cref="R"/> of the line from
/// (<see cref="X"/>, <see cref="Z"/>) to (<see cref="X1"/>, <see cref="Z1"/>): the fixture and, for a jet or a cannon, as far as it fires at body height.
/// </summary>
public readonly record struct SafeZone(float X, float Z, float X1, float Z1, float R, int Fixture, FixtureKind Kind)
{
    /// <summary>How far a point is outside it, m; negative inside.</summary>
    public float Off(float x, float z)
    {
        float dx = X1 - X, dz = Z1 - Z, len2 = dx * dx + dz * dz;
        float t = len2 < 1e-6f ? 0f : Math.Clamp(((x - X) * dx + (z - Z) * dz) / len2, 0f, 1f);
        float ex = x - (X + dx * t), ez = z - (Z + dz * t);
        return MathF.Sqrt(ex * ex + ez * ez) - R;
    }
}

/// <summary>
/// The safe zones of a stage's patch: fixed, whether or not anything fires. <see cref="SafeZone.R"/> is where no foot comes; a plan keeps a body's
/// middle <see cref="Body"/> further out (flames 2 m from it, gerbs 1.5, jets, cannons and airburst launchers 1.2, lamps and foggers 0.7).
/// </summary>
public static class StageZones
{
    public const float Flame = 1.6f, Gerb = 1.1f, Jet = 0.8f, Lamp = 0.3f;
    /// <summary>From a body's middle to its furthest foot or swung arm, m.</summary>
    public const float Body = 0.4f;
    /// <summary>Over this above the deck a jet is over everybody's head, m.</summary>
    public const float Head = 2f;
    /// <summary>A fixture this far under or over the deck's top is on the deck or the catwalk; else it is flown, or out of reach.</summary>
    public const float Under = 0.9f, Over = 1.2f;
    /// <summary>Half the gap a row leaves at a catwalk's mouth, m: room for a body between the two flames beside it.</summary>
    public const float Mouth = Flame + Body + 0.4f;

    /// <summary>The zone radius of a kind; 0: nothing that stands in anybody's way (a screen, a bar on the deck's front face).</summary>
    public static float RadiusOf(FixtureKind kind) => kind switch
    {
        FixtureKind.Flame => Flame,
        FixtureKind.Gerb => Gerb,
        FixtureKind.Co2 or FixtureKind.Confetti or FixtureKind.Airburst => Jet,
        FixtureKind.Spot or FixtureKind.Beam or FixtureKind.Wash or FixtureKind.Blinder or FixtureKind.Strobe
            or FixtureKind.Hazer or FixtureKind.LowFog => Lamp,
        _ => 0f,
    };

    /// <summary>Whether a fixture <paramref name="up"/> over the deck stands where it can be walked into.</summary>
    public static bool Near(float up) => up >= -Under && up <= Over;

    /// <summary>The zone of one fixture at (x, up, z) firing (dx, dy, dz), stage frame, up over the deck.</summary>
    public static SafeZone? Of(int id, FixtureKind kind, float x, float up, float z, float dx, float dy, float dz)
    {
        float r = RadiusOf(kind);
        if (r <= 0f || !Near(up)) return null;
        float x1 = x, z1 = z;
        float flat = MathF.Sqrt(dx * dx + dz * dz);
        if (kind is FixtureKind.Co2 or FixtureKind.Confetti or FixtureKind.Airburst && flat > 1e-4f)
        {
            // how far out it is when it passes over head height (or 4 m, fired level)
            float far = dy > 0.05f ? MathF.Min(4f, MathF.Max(0f, Head - up) * flat / dy) : 4f;
            x1 += dx / flat * far;
            z1 += dz / flat * far;
        }
        return new SafeZone(x, z, x1, z1, r, id, kind);
    }

    /// <summary>Whether a body's middle at (x, z) is <paramref name="margin"/> clear of every zone.</summary>
    public static bool Free(ReadOnlySpan<SafeZone> zones, float x, float z, float margin = Body)
    {
        foreach (var s in zones)
            if (s.Off(x, z) < margin) return false;
        return true;
    }

    /// <summary>
    /// Where someone meant to stand at (x, z) and roam <paramref name="roam"/> about it stands so that no zone is in reach: there, else the nearest
    /// place with that room, else with less. The same on every peer. A generated stage moves nobody; an imported rig may.
    /// </summary>
    public static (float X, float Z, float Roam) Settle(ReadOnlySpan<SafeZone> zones, float x, float z, float roam)
    {
        foreach (float r in stackalloc[] { roam, roam * 0.5f, 0f })
            for (float far = 0f; far <= 6f; far += 0.5f)
                for (int i = 0; i < (far == 0f ? 1 : 16); i++)
                {
                    float a = MathF.PI + i * MathF.Tau / 16f;   // upstage first
                    float px = x + far * MathF.Sin(a), pz = z + far * MathF.Cos(a);
                    if (Free(zones, px, pz, Body + r)) return (px, pz, r);
                }
        return (x, z, 0f);
    }

    /// <summary>Where a row's fixture at <paramref name="x"/> (of a row reaching <paramref name="half"/> either side) stands to leave a catwalk's mouth open: each side drawn outwards, order kept.</summary>
    public static float Aside(float x, float half)
    {
        float keep = half > Mouth ? (half - Mouth) / half : 0f;
        return (x < 0f ? -1f : 1f) * (Mouth + MathF.Abs(x) * keep);
    }

    /// <summary>
    /// The strip along the deck's front (in the round, every side) that the zones standing at it leave to nobody, as how far in from that edge a body's
    /// middle keeps, m; 0 with nothing there.
    /// </summary>
    public static float Strip(ReadOnlySpan<SafeZone> zones, float width, float depth, bool round)
    {
        float strip = 0f, hw = width / 2f;
        foreach (var s in zones)
        {
            // how far this one stands in from the edge it is at
            float @in = round ? hw - MathF.Max(MathF.Abs(s.X), MathF.Abs(s.Z)) : -s.Z;
            float reach = s.R + Body;
            // no room for a body between it and the edge: the strip goes round behind it
            if (@in < -0.5f || @in - reach > 1f || !round && (MathF.Abs(s.X) > hw + reach || @in > depth / 2f)) continue;
            strip = MathF.Max(strip, @in + reach);
        }
        return strip;
    }
}
