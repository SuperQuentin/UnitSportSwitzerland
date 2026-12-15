// Plain C# (Godot maths only): linked into the unit tests (docs/notes/occasions/festival-furcon.md).

using Godot;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The convention's own look (#2342): its name, its three colours and the id the code uses. The name is a placeholder the owner
/// has not settled: every player-visible mention of it reads <see cref="Name"/>, so a rename is this one line (and the logo, drawn
/// by <see cref="FurconLogo"/>). The real convention, its people and the real hotel and hostel are never named in the game.
/// </summary>
public static class FurconBrand
{
    /// <summary>The festival's and the occasion's id: code, saves, <c>occasions.json</c>. Never shown.</summary>
    public const string Id = "furcon";

    /// <summary>The name players read: titles, the Journal, the HUD, the flags' line. Working name ("paw" + "alp").</summary>
    public const string Name = "Pfotenalp";

    /// <summary>A meadow at dusk: teal, rose and cream (never autumn gold).</summary>
    public static readonly Color Teal = new(0.11f, 0.52f, 0.53f);

    public static readonly Color Rose = new(0.91f, 0.47f, 0.60f);

    public static readonly Color Cream = new(0.98f, 0.94f, 0.85f);

    /// <summary>The darker teal of the edelweiss' eye and the logo's ring line.</summary>
    public static readonly Color DeepTeal = new(0.05f, 0.30f, 0.33f);
}
