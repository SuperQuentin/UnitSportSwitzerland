using System;
using System.Collections.Generic;

namespace UnitSport.Avatar;

// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, DanceTempoTests).

/// <summary>
/// The tempo each dance move is authored for (#2501, the "Tempo range" lines of
/// <c>docs/notes/avatar/dance-moves.md</c>) and the clock that keeps a move inside it: a move whose range
/// the song's tempo is outside of runs at half or double time, still on the beat and on the bar. Pure
/// functions of the tempo, so every peer dances the same step. The table is by move name; the move
/// builder lines it up with its own tables (<c>HumanMeshBuilder.MoveTempo</c>).
/// </summary>
public static class DanceTempo
{
    /// <summary>A move's bpm range, both ends inclusive.</summary>
    public readonly record struct Range(short Min, short Max)
    {
        public bool Has(float bpm) => bpm >= Min && bpm <= Max;
    }

    /// <summary>No range: moves that are not tempo-bound (fights, floor sets, emotes) always run at x1.</summary>
    public static readonly Range Any = new(0, short.MaxValue);

    /// <summary>Fewest moves that fit at x1 for the pick to stay on them; with fewer it takes the ones that fit at half or double time too.</summary>
    public const int MinAtOne = 3;

    /// <summary>The ranges: the note's own lines first, then the #728 and #404 moves (sensible ranges, same rule).</summary>
    private static readonly Dictionary<string, Range> Table = new()
    {
        ["Twerk"] = new(70, 120), ["Dab"] = new(70, 130), ["Floss"] = new(100, 140), ["Carlton"] = new(90, 130),
        ["GangnamStyle"] = new(110, 145), ["Macarena"] = new(70, 115), ["OrangeJustice"] = new(100, 140),
        ["SideStepClap"] = new(90, 140), ["HipSway"] = new(60, 110), ["ClapBackbeat"] = new(70, 140),
        ["DiscoPoint"] = new(100, 130), ["Headbang"] = new(90, 200), ["AirGuitar"] = new(80, 170),
        ["FistPump"] = new(110, 200), ["Bounce"] = new(70, 200), ["ArmWave"] = new(60, 130), ["Robot"] = new(80, 140),
        ["RunningMan"] = new(100, 170), ["TStep"] = new(120, 160), ["Sprinkler"] = new(80, 140),
        ["ShoulderLean"] = new(70, 110), ["Griddy"] = new(100, 140), ["Moonwalk"] = new(90, 130), ["Sway"] = new(60, 100),
        ["FolkClap"] = new(80, 140), ["HandsOnHipsSkip"] = new(100, 160),
        // #404 and #728 (no line in the note): the dance's own song or feel, within the same family of ranges
        ["Ymca"] = new(100, 140), ["ChickenDance"] = new(100, 140), ["CabbagePatch"] = new(80, 130),
        ["SwimDance"] = new(70, 120), ["Toprock"] = new(85, 130), ["BodyRoll"] = new(70, 115),
        ["Charleston"] = new(100, 170), ["Skank"] = new(120, 200), ["AirDrums"] = new(100, 200),
        ["Shuffle"] = new(120, 160), ["Wop"] = new(80, 120), ["Pogo"] = new(80, 200),
    };

    /// <summary>The range of the move named <paramref name="move"/>; <see cref="Any"/> when it has none.</summary>
    public static Range Of(string move) => Table.TryGetValue(move, out var r) ? r : Any;

    /// <summary>The move names the table knows, for the checks.</summary>
    public static IEnumerable<string> Names => Table.Keys;

    public static bool Has(string move) => Table.ContainsKey(move);

    /// <summary>Whether the move runs inside its range at x1.</summary>
    public static bool FitsAtOne(float bpm, in Range r) => bpm <= 0f || r.Has(bpm);

    /// <summary>Whether the move can be inside its range at x0.5, x1 or x2.</summary>
    public static bool Fits(float bpm, in Range r) => bpm <= 0f || r.Has(bpm) || r.Has(bpm * 2f) || r.Has(bpm * 0.5f);

    /// <summary>
    /// The multiplier for the move's clock, 1, 0.5 or 2: x1 when it is inside the range, else the one that
    /// lands inside (the one nearest the range, in octaves, when none does).
    /// </summary>
    public static float Scale(float bpm, in Range r)
    {
        if (bpm <= 0f || r.Has(bpm)) return 1f;
        if (r.Has(bpm * 2f)) return 2f;
        if (r.Has(bpm * 0.5f)) return 0.5f;
        float one = Octaves(bpm, r), half = Octaves(bpm * 0.5f, r), twice = Octaves(bpm * 2f, r);
        return one <= half && one <= twice ? 1f : twice <= half ? 2f : 0.5f;
    }

    private static float Octaves(float bpm, in Range r) =>
        bpm < r.Min ? MathF.Log2(r.Min / bpm) : bpm > r.Max ? MathF.Log2(bpm / r.Max) : 0f;
}

/// <summary>The move's own clock from the song's grid (#2501): the beat counted at x0.5, x1 or x2.</summary>
public static class DanceClock
{
    /// <summary>
    /// <paramref name="gridBeats"/> is the beat count from the song's real bar one (<c>RadioBody.BeatOf</c>'s
    /// beat index plus its phase), <paramref name="scale"/> the move's clock (<see cref="DanceTempo.Scale"/>, times
    /// two on a hard drop whose grid is at half the real tempo). The count is kept from the song's start, not
    /// from the slot's, so at x1 it is exactly the old one, a half-time move's two bars of the two-bar move
    /// alternate (the bar's parity) and nothing jumps while a move stays; a new move flows in over its blend.
    /// </summary>
    public static void At(double gridBeats, float scale, out float beatPhase, out float barPhase, out int bar)
    {
        double e = gridBeats * scale;
        double beat = Math.Floor(e);
        beatPhase = (float)(e - beat);
        double bars = Math.Floor(e / 4.0);
        bar = (int)bars;
        barPhase = (float)((e - bars * 4.0) / 4.0);
    }
}

/// <summary>
/// The song as this listener hears it (#2501): the PA is late by its distance (343 m/s), the pogo judge
/// reads the song's clock less that delay, and so do the dancers. One place for the maths.
/// </summary>
public static class HeardClock
{
    /// <summary>The fastest the heard delay may change, s per s: the loudest hang switching never makes a pose jump.</summary>
    public const double MaxSlew = 0.1;

    /// <summary>The shared clock as heard through <paramref name="delay"/> seconds of PA delay.</summary>
    public static double Time(double serverNow, double delay) => serverNow - delay;

    /// <summary>The delay one step on from <paramref name="current"/> towards <paramref name="target"/>.</summary>
    public static double Ease(double current, double target, double dt) =>
        current + Math.Clamp(target - current, -MaxSlew * dt, MaxSlew * dt);
}
