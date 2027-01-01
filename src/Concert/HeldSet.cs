using System;
using System.Collections.Generic;
using System.Linq;

namespace UnitSport.Concert;

// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, HeldSetTests).

/// <summary>
/// The setlist moved by hand (#994, <c>/concert song</c>): song <see cref="Index"/> of the setlist started
/// at <see cref="At"/> on the shared clock and the set runs on from it; <see cref="Off"/> the PA is silent
/// (the desk then makes its songs up).
/// </summary>
public readonly record struct SongCue(int Index, double At, bool Off);

/// <summary>
/// A venue's setlist as the server holds it (#2127, the desk's Songs tab and <c>/concert song</c>): the CDs
/// in their order (<see cref="Ids"/>, with the server's <see cref="Lengths"/> so every peer times the set
/// alike whatever its copy of the library holds yet), the song cue on the shared clock and the PA's level
/// (<see cref="Pa"/>, 0..1, everyone's). Sent to every peer and late joiner. Null on a <see cref="ConcertMusic"/>:
/// the set is tonight's, chosen by the seed and run on the clock alone.
/// </summary>
public sealed record HeldSet(int[] Ids, float[] Lengths, SongCue Cue, float Pa = 1f)
{
    public int Count => Ids.Length;

    /// <summary>The song playing at <paramref name="now"/> (or whose gap it is), seconds into it; (-1, 0, true) for an empty set.</summary>
    public (int Index, double Into, bool InGap) Now(double now) =>
        Count == 0 ? (-1, 0, true) : ConcertMusic.At(Lengths, ConcertMusic.Position(Lengths, now, Cue));

    /// <summary>
    /// The set after an edit (<paramref name="ids"/>, <paramref name="lengths"/>): the song playing now plays on at its
    /// new place and second; when it left the set, the song that took its place starts now.
    /// </summary>
    public HeldSet With(int[] ids, float[] lengths, double now)
    {
        var (i, into, _) = Now(now);
        if (ids.Length == 0 || i < 0) return this with { Ids = ids, Lengths = lengths, Cue = new SongCue(0, now, Cue.Off) };
        int j = Array.IndexOf(ids, Ids[i]);
        return this with { Ids = ids, Lengths = lengths, Cue = j >= 0 ? new SongCue(j, now - into, Cue.Off) : new SongCue(Math.Min(i, ids.Length - 1), now, Cue.Off) };
    }

    /// <summary>Songs <paramref name="a"/> and <paramref name="b"/> change places; the one playing plays on.</summary>
    public HeldSet Swap(int a, int b, double now)
    {
        var ids = (int[])Ids.Clone();
        var lengths = (float[])Lengths.Clone();
        (ids[a], ids[b]) = (ids[b], ids[a]);
        (lengths[a], lengths[b]) = (lengths[b], lengths[a]);
        return With(ids, lengths, now);
    }

    public HeldSet Remove(int at, double now) =>
        With(Ids.Where((_, k) => k != at).ToArray(), Lengths.Where((_, k) => k != at).ToArray(), now);

    /// <summary>A CD at the end of the set; the one playing plays on.</summary>
    public HeldSet Add(int id, float length, double now) => With([.. Ids, id], [.. Lengths, length], now);

    /// <summary>
    /// CD <paramref name="id"/> straight after the one playing (#3126, <c>/concert song after</c>): moved there when the set has it, added when not.
    /// The one playing plays on; asked for itself, nothing moves.
    /// </summary>
    public HeldSet PlayNext(int id, float length, double now)
    {
        var (playing, _, _) = Now(now);
        int at = Array.IndexOf(Ids, id);
        if (at >= 0 && at == playing) return this;
        var ids = Ids.ToList();
        var lengths = Lengths.ToList();
        if (at >= 0)
        {
            length = lengths[at];
            ids.RemoveAt(at);
            lengths.RemoveAt(at);
        }
        int to = playing < 0 ? 0 : (at >= 0 && at < playing ? playing - 1 : playing) + 1;
        ids.Insert(to, id);
        lengths.Insert(to, length);
        return With(ids.ToArray(), lengths.ToArray(), now);
    }

    /// <summary>A new order from <paramref name="rng"/>; the one playing plays on.</summary>
    public HeldSet Shuffle(Random rng, double now)
    {
        var order = Enumerable.Range(0, Count).OrderBy(_ => rng.Next()).ToArray();
        return With(order.Select(k => Ids[k]).ToArray(), order.Select(k => Lengths[k]).ToArray(), now);
    }
}

/// <summary>Where a set of songs of these lengths is at a moment of the shared clock: the part of <c>ConcertMusic</c> with no sound in it.</summary>
public partial class ConcertMusic
{
    /// <summary>Silence between two songs, s.</summary>
    public const double Gap = 6.0;

    /// <summary>Where the set is at this moment of the shared clock, s into its loop: on the clock alone, or from the song a cue started. Pure: the server and every peer find the same song (#994).</summary>
    public static double Position(IReadOnlyList<float> lengths, double serverNow, SongCue? cue)
    {
        double cycle = 0, offset = 0;
        for (int i = 0; i < lengths.Count; i++)
        {
            if (cue is { } c && i < c.Index) offset += lengths[i] + Gap;
            cycle += lengths[i] + Gap;
        }
        if (cycle <= 0) return 0;
        double t = cue is { } k ? serverNow - k.At + offset : serverNow;
        return ((t % cycle) + cycle) % cycle;
    }

    /// <summary>The song playing at a position of the set, or the one whose gap it is in; and seconds into it.</summary>
    public static (int Index, double Into, bool InGap) At(IReadOnlyList<float> lengths, double pos)
    {
        for (int i = 0; i < lengths.Count; i++)
        {
            double len = lengths[i];
            if (pos < len) return (i, pos, false);
            if (pos < len + Gap) return (i, pos, true);
            pos -= len + Gap;
        }
        return (Math.Max(0, lengths.Count - 1), 0, true);
    }
}
