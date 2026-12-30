using System;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Which windows are lit at night (#3284, docs/notes/terrain/night-windows.md): a building's use and a seed of its own ride to the
/// facade shader in the mesh's CUSTOM3 (<see cref="Code"/>); the shader's <c>night_share</c> (shaders/body/building.gdshaderinc)
/// gives the share of its windows lit at full night by the hour on the world clock (<c>world_clock</c>, the same on every peer).
/// <see cref="Share"/> is its twin on the CPU, for the tests and the skyline's average: keep the two alike.
/// </summary>
public static class NightWindows
{
    /// <summary>What a building's windows light by: 0 the old rule (a fixed share all night), else its use.</summary>
    public enum Use : byte { Unknown = 0, Home = 1, Office = 2, Shop = 3, Works = 4, Public = 5 }

    /// <summary>The old rule's share at full night: every building, all night (1 - 0.35).</summary>
    public const float OldShare = 0.65f;

    /// <summary>
    /// A building's use from its kind: a commercial building is a shop on the ground floor (its storeys above homes or offices by
    /// its seed), unless it is dressed as a large office block. The register folds hotels into commercial and hospitals into civic,
    /// so neither is told apart. A church keeps the old rule (its own windows' rule, castle_facade).
    /// </summary>
    public static Use Of(BuildingKind kind, LargeLook large) => large is LargeLook.Offices or LargeLook.GlassOffices ? Use.Office : kind switch
    {
        BuildingKind.House or BuildingKind.Apartment or BuildingKind.Other => Use.Home,
        BuildingKind.Commercial => Use.Shop,
        BuildingKind.Industrial or BuildingKind.Agricultural or BuildingKind.Annex or BuildingKind.Garage
            or BuildingKind.UnderConstruction => Use.Works,
        BuildingKind.Civic => Use.Public,
        _ => Use.Unknown,
    };

    /// <summary>The use and the building's seed (0..1) as one float: the use whole, the seed in the fraction.</summary>
    public static float Code(Use use, uint seed) => use == Use.Unknown ? 0f : (int)use + (seed % 997u) / 1000f;

    /// <summary>A building's seed: its register id where it has one, else where it stands.</summary>
    public static uint Seed(Building b)
    {
        uint h = b.Egid != 0 ? b.Egid : (uint)BitConverter.SingleToInt32Bits(b.Triangles.Length > 2 ? b.Triangles[0] * 7.31f + b.Triangles[2] : b.MinY);
        h ^= h >> 16; h *= 0x7feb352dU; h ^= h >> 15; h *= 0x846ca68bU; h ^= h >> 16;
        return h;
    }

    // ---- the shader's night_share, on the CPU -----------------------------------------------------------------------

    private static float SmoothStep(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>A home's share by the hour, t from 12 to 36 (noon to the next noon).</summary>
    public static float HomeShare(float t)
    {
        float late = SmoothStep(21.5f, 25f, t);
        float morning = 0.25f * SmoothStep(29.5f, 30.5f, t) * (1f - SmoothStep(31f, 33f, t));
        return 0.10f + 0.60f * SmoothStep(15.5f, 19.5f, t) * (1f - late) + 0.02f * late + morning;
    }

    /// <summary>An office's share by the hour (t from 12 to 36), before its stairwells, cleaners and lobby.</summary>
    public static float OfficeShare(float t, bool weekend)
    {
        float working = (1f - SmoothStep(17.5f, 19.5f, t)) + SmoothStep(30.5f, 32f, t);
        float evening = 1f - SmoothStep(20.5f, 21.5f, t);
        float busy = weekend ? 0.15f : 1f;
        return 0.03f + busy * (0.55f * working + 0.12f * evening);
    }

    /// <summary>The hour as the schedules read it: noon to the next noon, shifted by the building's own habit (up to 3/4 h either way).</summary>
    public static float Hours(float hour, float seed)
    {
        float h = (hour + (seed - 0.5f) * 1.5f + 48f) % 24f;
        return h < 12f ? h + 24f : h;
    }

    /// <summary>
    /// The share of a use's windows lit at full night, by the local <paramref name="hour"/>, in storey <paramref name="storey"/>
    /// (0 the ground floor). The shader's stairwells and cleaners' floors are averaged in, as the far stand-in does.
    /// </summary>
    public static float Share(Use use, float seed, float hour, bool weekend, int storey)
    {
        if (use == Use.Unknown) return OldShare;
        float t = Hours(hour, seed);
        bool ground = storey < 1;
        switch (use)
        {
            case Use.Home: return HomeShare(t);
            case Use.Shop:
                if (ground) return ShopShare(t);
                return seed < 0.5f ? HomeShare(t) : Office(t, weekend, false);
            case Use.Office: return Office(t, weekend, ground);
            case Use.Works: return 0.03f + (weekend ? 0.15f : 1f) * 0.25f * ((1f - SmoothStep(17.5f, 19.5f, t)) + SmoothStep(30.5f, 32f, t));
            case Use.Public: return MathF.Max(0.10f, OfficeShare(t, weekend) * 0.8f) + (ground ? 0.15f : 0f);
        }
        return OldShare;
    }

    /// <summary>A shop's window: lit while it is open and in the evening, then one in three keeps its display lit.</summary>
    public static float ShopShare(float t) => 0.33f + 0.55f * ((1f - SmoothStep(21.5f, 22.5f, t)) + SmoothStep(30.5f, 31.5f, t));

    // an office storey's average: its stairwell column (one in fourteen), a cleaners' floor (one in five, 18:30-21:30), the lobby
    private static float Office(float t, bool weekend, bool ground)
    {
        float s = OfficeShare(t, weekend);
        if (ground) s = MathF.Max(s, 0.25f + 0.20f * (1f - SmoothStep(21.5f, 22.5f, t)));
        float cleaners = SmoothStep(18.5f, 19f, t) * (1f - SmoothStep(21f, 21.5f, t));
        s = s + (0.9f - s) * 0.2f * cleaners;
        return s + (0.95f - s) * StairShare;
    }

    /// <summary>The share of an office's window columns that are its stairwell, lit all night.</summary>
    public const float StairShare = 0.07f;
}
