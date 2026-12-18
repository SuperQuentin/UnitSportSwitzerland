// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, SingAlongTests).

using System;

namespace UnitSport.Concert;

/// <summary>
/// When the lead sings, read from the CD's vocal lane (#2501): a 20 Hz level lane turned into sung parts. A voice below the
/// <see cref="Gate"/> is silence; a gap shorter than <see cref="Bridge"/> inside a part (a breath, a held rest between two phrases)
/// does not end it, so the director and the spotlights see "the lead is singing", not every syllable. Built once per CD.
/// </summary>
public sealed class VocalMap
{
    /// <summary>The lane's frames a second (<c>CdAnalysis.EnvRate</c>).</summary>
    public const double Rate = 20.0;
    /// <summary>A level (0..1 of the vocal's own loudest) the voice must reach to count as sung.</summary>
    public const float Gate = 0.10f;
    /// <summary>A silence this short, s, between two sung frames is part of the same part.</summary>
    public const double Bridge = 1.2;
    /// <summary>A part shorter than this, s, is a blip (an ad lib, separation noise), not a sung part.</summary>
    public const double MinPart = 0.4;

    /// <summary>No vocal at all: nothing is ever sung.</summary>
    public static readonly VocalMap None = new(ReadOnlySpan<byte>.Empty, 1);

    private readonly bool[] _sung;
    private readonly int[] _sungBefore;

    /// <summary>The share of the song, 0..1, that is sung: 0 for a song with no vocal.</summary>
    public float SongShare { get; }

    /// <summary>The map of a lane: <paramref name="frames"/> of <paramref name="stride"/> bytes, the first of each the level.</summary>
    public VocalMap(ReadOnlySpan<byte> frames, int stride)
    {
        int n = stride <= 0 ? 0 : frames.Length / stride;
        _sung = new bool[n];
        int gate = (int)MathF.Round(Gate * 255f);
        for (int i = 0; i < n; i++) _sung[i] = frames[i * stride] >= gate;
        // close the short gaps, then drop the blips
        int bridge = (int)(Bridge * Rate), minPart = (int)(MinPart * Rate);
        int last = -1;
        for (int i = 0; i < n; i++)
        {
            if (!_sung[i]) continue;
            if (last >= 0 && i - last - 1 > 0 && i - last - 1 <= bridge)
                for (int k = last + 1; k < i; k++) _sung[k] = true;
            last = i;
        }
        for (int i = 0; i < n;)
        {
            if (!_sung[i]) { i++; continue; }
            int j = i;
            while (j < n && _sung[j]) j++;
            if (j - i < minPart) for (int k = i; k < j; k++) _sung[k] = false;
            i = j;
        }
        _sungBefore = new int[n + 1];
        for (int i = 0; i < n; i++) _sungBefore[i + 1] = _sungBefore[i] + (_sung[i] ? 1 : 0);
        SongShare = n == 0 ? 0f : _sungBefore[n] / (float)n;
    }

    /// <summary>Whether the lead is singing at <paramref name="t"/> seconds into the song.</summary>
    public bool SungAt(double t)
    {
        int i = (int)Math.Floor(t * Rate);
        return i >= 0 && i < _sung.Length && _sung[i];
    }

    /// <summary>The share, 0..1, of <paramref name="from"/>..<paramref name="to"/> (seconds into the song) that is sung.</summary>
    public float Share(double from, double to)
    {
        if (to <= from || _sung.Length == 0) return 0f;
        int a = Math.Clamp((int)Math.Floor(from * Rate), 0, _sung.Length), b = Math.Clamp((int)Math.Ceiling(to * Rate), 0, _sung.Length);
        if (b <= a) return 0f;
        // the whole window counts, also what lies past the song's end: a window half off the song is half sung at most
        double whole = (to - from) * Rate;
        return (float)Math.Min(1.0, (_sungBefore[b] - _sungBefore[a]) / whole);
    }
}
