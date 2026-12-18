using System;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.World.Rules;

// Plain C# (linked into the unit tests).

/// <summary>
/// Whose rules hold at a place (#2216): the rules profile of the leaf under it, as the build stored it
/// (<see cref="CubeLeaf.Profile"/>), never a map lookup at runtime. The world in play hands its leaves' lookup over
/// (<see cref="Leaves"/>, set by <c>EarthWorld</c> on a client and on the server); a place on a leaf not read yet, on the
/// generated fill or in a flat world has none known (<see cref="KnownAt"/> null), and <see cref="At"/> is Switzerland's
/// there, the rules everything had before profiles. Read per frame: never touches the disk.
///
/// <para>
/// Readers ask for a column of the row (<c>PlaceRules.At(p).Zone</c>, <c>.RightTurnOnRed</c>), never "is this Ontario":
/// <c>docs/notes/world/rules-profile.md</c>.
/// </para>
/// </summary>
public static class PlaceRules
{
    /// <summary>The leaf level profiles are stored at: the Earth's leaves.</summary>
    public const int LeafLevel = CelestialBody.EarthLeafLevel;

    /// <summary>The world in play's profile per leaf, null where it knows none; null with no leaf world.</summary>
    public static Func<CubeKey, RulesProfileId?>? Leaves { get; set; }

    /// <summary>One profile everywhere (<c>--rules ontario</c>: a check or a fixture course laid out under another profile).</summary>
    public static RulesProfileId? Override { get; set; }

    /// <summary>
    /// Sets <see cref="Override"/> from <c>--rules NAME</c> (<paramref name="name"/>) (#2228: in either frame, the flat world's checks too); false with the
    /// error when the name is not a profile. No <c>--rules</c>: nothing changes.
    /// </summary>
    public static bool Apply(string? name, out string? error)
    {
        error = null;
        if (name is null) return true;
        if (RulesProfile.TryParse(name, out var id)) { Override = id; return true; }
        error = $"--rules {name}: not a profile ({string.Join(", ", System.Linq.Enumerable.Select(RulesProfile.All, p => p.Name))})";
        return false;
    }

    /// <summary>The profile stored for the leaf under <paramref name="at"/>; null where none is known.</summary>
    public static RulesProfileId? KnownAt(GlobalPos at)
    {
        if (Override is { } o) return o;
        if (Leaves is not { } lookup) return null;
        return lookup(CubeKey.FromEcef(at.ToEcef(), LeafLevel));
    }

    /// <summary>The rules at <paramref name="at"/>: the leaf's profile, Switzerland where none is known.</summary>
    public static RulesProfile At(GlobalPos at) => RulesProfile.Of(KnownAt(at) ?? RulesProfileId.Switzerland);

    /// <summary>
    /// The language street writing and venue radio speak at <paramref name="at"/> (#2367, #2403): the place's profile says how
    /// (<see cref="RulesProfile.Speech"/>), Switzerland by its language regions at the place's true LV95, so a leaf's stand-in
    /// names are never read as a Swiss position.
    /// </summary>
    public static StreetLanguage LanguageAt(GlobalPos at)
    {
        var (e, n, _) = SwissGeodesy.FromWgs84(at.Geodetic);
        return At(at).Speech.At(e, n);
    }
}
