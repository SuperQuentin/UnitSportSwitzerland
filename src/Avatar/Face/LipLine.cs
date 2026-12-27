using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnitSport.Audio.Cd.Motion;

namespace UnitSport.Avatar.Face;

// Plain C#, no Godot: linked into the unit tests (LipLineTests).

/// <summary>
/// The mouth of a spoken line (#3123), from its text and how long it takes to say (a recorded voice's length, or a reading
/// pace): letters give <see cref="LipShape"/>s, vowels longer than consonants, punctuation a closed pause. Built once per line;
/// <see cref="Sample"/> allocates nothing. Smile and Brow stay 0: they are the speaker's mood's (<see cref="Over"/>).
/// </summary>
public sealed class LipLine
{
    /// <summary>The shortest a shape is held, s (two film frames): shorter ones flap.</summary>
    public const float MinShape = 0.067f;
    /// <summary>The shortest a closure is held, s (three film frames): the eased face reaches shut.</summary>
    public const float MinClosed = 0.1f;
    /// <summary>The longest blend from one shape to the next, s.</summary>
    private const float Ramp = 0.05f;

    private enum Kind { Vowel, Consonant, Closed }

    private readonly record struct Unit(LipShape Shape, float Weight, Kind Kind)
    {
        public float Min => Kind == Kind.Closed ? MinClosed : MinShape;
    }

    private static readonly LipShape A = Mouth(0.9f, 0.25f), E = Mouth(0.45f, 0.7f), I = Mouth(0.25f, 1f), O = Mouth(0.75f, round: 0.6f),
        U = Mouth(0.34f, round: 0.75f), Press = Mouth(0f, press: 1f), Teeth = Mouth(0.06f, 0.3f), Small = Mouth(0.2f, 0.2f),
        Hush = Mouth(0.2f, round: 0.5f), Breath = Mouth(0.35f);

    private static LipShape Mouth(float open, float wide = 0f, float round = 0f, float press = 0f) => new(open, wide, round, press, 0f, 0f);

    private readonly float[] _end;
    private readonly LipShape[] _shapes;
    private readonly bool[] _closed;

    /// <summary>How long the line takes, s.</summary>
    public float Seconds { get; }

    public LipLine(string text, double seconds)
    {
        Seconds = (float)Math.Max(0.0, seconds);
        var units = Parse(text);
        if (Seconds <= 0f) units.Clear();
        // too fast to show everything: the plain consonants go, the last first
        float least = 0f;
        foreach (var u in units) least += u.Min;
        for (int i = units.Count - 1; i >= 0 && least > Seconds; i--)
        {
            if (units[i].Kind != Kind.Consonant) continue;
            least -= units[i].Min;
            units.RemoveAt(i);
        }

        int n = units.Count;
        var length = new float[n];
        if (least >= Seconds)
            for (int i = 0; i < n; i++) length[i] = units[i].Min * Seconds / least;
        else
        {
            // by weight; those that would be too short are held at their least and the rest shared again
            for (bool again = true; again;)
            {
                again = false;
                float left = Seconds, weight = 0f;
                for (int i = 0; i < n; i++)
                    if (length[i] > 0f) left -= length[i];
                    else weight += units[i].Weight;
                for (int i = 0; i < n && !again; i++)
                    if (length[i] == 0f && units[i].Weight * left / weight < units[i].Min) { length[i] = units[i].Min; again = true; }
                if (again) continue;
                for (int i = 0; i < n; i++)
                    if (length[i] == 0f) length[i] = units[i].Weight * left / weight;
            }
        }

        _end = new float[n];
        _shapes = new LipShape[n];
        _closed = new bool[n];
        float t = 0f;
        for (int i = 0; i < n; i++)
        {
            _end[i] = t += length[i];
            _shapes[i] = units[i].Shape;
            _closed[i] = units[i].Kind == Kind.Closed;
        }
    }

    /// <summary>The mouth <paramref name="t"/> seconds into the line: shut before it, after it and in its pauses.</summary>
    public LipShape Sample(double t)
    {
        float at = (float)t;
        if (_end.Length == 0 || at <= 0f || at >= Seconds) return default;
        int i = 0;
        while (i < _end.Length - 1 && at >= _end[i]) i++;
        float from = i == 0 ? 0f : _end[i - 1], to = _end[i];
        var shape = _shapes[i];
        // a closure is held whole: the blend into and out of it is its open neighbour's
        if (_closed[i]) return shape;
        float half = (to - from) * 0.5f;
        // to or from a closure the whole blend is here; between two open shapes it straddles the boundary, half each
        bool shutBefore = i == 0 || _closed[i - 1], shutAfter = i == _end.Length - 1 || _closed[i + 1];
        float ramp = Math.Min(shutBefore ? Ramp : Ramp * 0.5f, half);
        if (at - from < ramp)
        {
            float k = (at - from) / ramp;
            return Blend(i == 0 ? default : _shapes[i - 1], shape, shutBefore ? k : 0.5f + 0.5f * k);
        }
        ramp = Math.Min(shutAfter ? Ramp : Ramp * 0.5f, half);
        if (to - at < ramp)
        {
            float k = (to - at) / ramp;
            return Blend(i == _end.Length - 1 ? default : _shapes[i + 1], shape, shutAfter ? k : 0.5f + 0.5f * k);
        }
        return shape;
    }

    private static LipShape Blend(in LipShape a, in LipShape b, float t) => new(
        a.Open + (b.Open - a.Open) * t, a.Wide + (b.Wide - a.Wide) * t, a.Round + (b.Round - a.Round) * t,
        a.Press + (b.Press - a.Press) * t, 0f, 0f);

    /// <summary>
    /// The spoken lips over a face: the mouth is the line's, the eyes and brows stay, and the mood's smile bends it except
    /// on a rounded shape.
    /// </summary>
    public static void Over(ref FaceState s, in LipShape lips) =>
        DanceFace.Tracked(ref s, lips with { Smile = s.Smile * (1f - lips.Round) - 0.6f * lips.Round, Brow = s.Brow }, 1f);

    // ---- text to shapes ----

    private static List<Unit> Parse(string text)
    {
        var units = new List<Unit>();
        var word = new StringBuilder();
        bool accentedEnd = false;
        foreach (char c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) { accentedEnd = true; continue; }
            if (char.IsLetterOrDigit(c))
            {
                word.Append(char.ToLowerInvariant(c));
                accentedEnd = false;
                continue;
            }
            if (c is '\'' or '’') continue;   // "I'm" is one word
            Word(units, word, accentedEnd);
            accentedEnd = false;
            float pause = c switch { '.' or '!' or '?' or '…' => 2.5f, ',' or ';' or ':' or '—' or '–' => 1.5f, _ => 0f };
            if (pause > 0f) Add(units, new Unit(default, pause, Kind.Closed));
        }
        Word(units, word, accentedEnd);
        // the line ends on its last sound
        while (units.Count > 0 && units[^1] is { Kind: Kind.Closed, Shape.Press: 0f }) units.RemoveAt(units.Count - 1);
        return units;
    }

    private static void Word(List<Unit> units, StringBuilder word, bool accentedEnd)
    {
        if (word.Length == 0) return;
        string w = word.ToString();
        word.Clear();
        int n = w.Length;
        // a silent final e ("take", "five"): after a consonant, in a word with another vowel; "é" is said
        if (!accentedEnd && n > 2 && w[n - 1] == 'e' && !Vowel(w[n - 2]) && w.AsSpan(0, n - 2).IndexOfAny("aeiouy") >= 0) n--;
        for (int i = 0; i < n; i++)
        {
            char c = w[i], next = i + 1 < n ? w[i + 1] : '\0';
            if (char.IsDigit(c)) { Sound(A); Consonant(Small); Sound(E); continue; }
            if (c == 's' && next == 'c' && i + 2 < n && w[i + 2] == 'h') { Consonant(Hush); i += 2; continue; }
            switch (c, next)
            {
                case ('o', 'o') or ('o', 'u'): Long(U); i++; continue;
                case ('e', 'u'): Long(O); i++; continue;
                case ('e', 'e') or ('e', 'a') or ('i', 'e'): Long(I); i++; continue;
                case ('t', 'h'): Consonant(Small); i++; continue;
                case ('s', 'h') or ('c', 'h'): Consonant(Hush); i++; continue;
                case ('p', 'h'): Consonant(Teeth); i++; continue;
                case ('w', 'h') or ('c', 'k'): continue;   // the other letter says it
            }
            if (c == next && !Vowel(c)) continue;   // a doubled consonant is one
            switch (c)
            {
                case 'a': Sound(A); break;
                case 'e': Sound(E); break;
                case 'i' or 'y': Sound(I); break;
                case 'o' or 'œ': Sound(O); break;
                case 'u': Sound(U); break;
                case 'w': Add(units, new Unit(U, 0.7f, Kind.Vowel)); break;
                case 'm' or 'b' or 'p': Add(units, new Unit(Press, 0.7f, Kind.Closed)); break;
                case 'f' or 'v': Consonant(Teeth); break;
                case 'h': Consonant(Breath); break;
                default: Consonant(Small); break;
            }
        }

        void Sound(LipShape shape) => Add(units, new Unit(shape, 1f, Kind.Vowel));
        void Long(LipShape shape) => Add(units, new Unit(shape, 1.5f, Kind.Vowel));
        void Consonant(LipShape shape) => Add(units, new Unit(shape, 0.5f, Kind.Consonant));
    }

    /// <summary>The same shape twice running is one, held longer ("I'm Murmel": one closure, not two).</summary>
    private static void Add(List<Unit> units, Unit unit)
    {
        if (units.Count > 0 && units[^1].Shape == unit.Shape && units[^1].Kind == unit.Kind)
            units[^1] = unit with { Weight = units[^1].Weight + unit.Weight * 0.5f };
        else units.Add(unit);
    }

    private static bool Vowel(char c) => c is 'a' or 'e' or 'i' or 'o' or 'u' or 'y';
}
