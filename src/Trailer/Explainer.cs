using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Avatar;
using UnitSport.Avatar.Face;
using UnitSport.Cinema;
using UnitSport.Items;

namespace UnitSport.Trailer;

/// <summary>Moves what a shot's set holds on the film clock: the director calls it each frame, beside the lips.</summary>
public sealed partial class SetDriver : Node
{
    public const string NodeName = "Driver";
    private Action<double> _drive = static _ => { };

    public static SetDriver Of(Action<double> drive) => new() { Name = NodeName, _drive = drive };

    /// <summary>The set at <paramref name="t"/> seconds of the film of the shot: from that time alone, so a re-render is the same.</summary>
    public void Drive(double t) => _drive(t);
}

/// <summary>
/// A beat of an explainer: its sentences (<c>|</c> splits one into captions; the voice reads it whole) and what happens
/// during them. <paramref name="Hold"/> more seconds after the last, for what it shows to land.
/// </summary>
public sealed record Beat(string Name, string[] Sentences, Func<IReadOnlyList<TimedLine>, Staging> Stage, double Hold = 0);

/// <summary>What happens in a beat, all on the beat's clock.</summary>
public sealed record Staging((double T, FaceExpression Face, string? Emote)[] Moods, Take[] Takes, (double T, string Name)[] Sounds);

/// <summary>A view from the sentence <paramref name="Sentence"/> on, as its own shot.</summary>
public sealed record Take(int Sentence, Func<Slate, Shot> Shot);

/// <summary>What a take's shot is cut as: its place in the film, the beat time it starts at, its host's cues and lines, its captions.</summary>
public sealed record Slate(Song Song, int Number, string Name, int FromBar, int Bars, double From,
    IReadOnlyList<ActorCue> Cues, IReadOnlyList<SpokenLine> Lines, IReadOnlyList<Caption> Captions);

/// <summary>What the explainer films (#3123, docs/trailer/workshop.md) share: the host, the shot, the laying of beats and the board.</summary>
public static class Explainer
{
    public static readonly Character Murmel = new("Murmel", new Color(0.98f, 0.72f, 0.10f), Appearance.ForSeed(1),
        [ItemId.RoundGlasses, ItemId.GletscherScarf]) { Suit = Fursuits.Murmel };

    /// <summary>The place the set stands for (Bern): any place with real ground.</summary>
    private static readonly Spot Place = new(2600000, 1200000);

    public static Cast Host(Vector3 at, FaceExpression face, string? emote) => Host(at, [new ActorCue(0, face, emote)]);

    public static Cast Host(Vector3 at, IReadOnlyList<ActorCue> cues) => new()
    {
        Who = Murmel,
        At = default,
        InSet = at,
        Heading = 180,   // facing the camera
        Cues = cues,
    };

    public static Shot Shot(Song song, int number, string name, int fromBar, int bars, CameraSetup camera, float push,
        Cast host, IReadOnlyList<Caption> captions, Func<Node3D> set) => new()
    {
        Number = number,
        Name = name,
        FromBar = fromBar,
        Bars = bars,
        Song = song,
        Hour = 23,   // the sun and the sky out: the set's own lamps light it, day or night
        Style = "cartoon",
        Set = set,
        SetAt = Place,
        Cast = [host],
        Keys = camera.Keys(song.Bar(fromBar + bars) - song.Bar(fromBar), push),
        Captions = captions,
    };

    /// <summary>
    /// The film of <paramref name="beats"/>: each as long as its sentences (their recordings' lengths in
    /// <paramref name="voice"/>, a reading pace without), cut into its takes, a caption a part of a sentence.
    /// </summary>
    public static IReadOnlyList<Shot> Lay(IReadOnlyList<Beat> beats, VoiceTrack? voice)
    {
        var laid = beats.Select(b => SpeechTiming.Lay(b.Sentences.Select(FilmScript.Spoken).ToList(),
            text => voice?.Find(text) is { } clip ? (clip.Seconds, clip.Speech) : null))
            .Select((l, i) => (l.Lines, Steps: l.Steps + (int)Math.Round(beats[i].Hold / SpeechTiming.Step))).ToList();
        // a bar of the silent clock is one step, so a shot is cut to its own length
        var song = new Song("Workshop silence", 240.0 / SpeechTiming.Step, 0.0, laid.Sum(l => l.Steps) * SpeechTiming.Step, "", "");
        var shots = new List<Shot>();
        int bar = 1;
        for (int b = 0; b < beats.Count; b++)
        {
            var (lines, steps) = laid[b];
            var plan = beats[b].Stage(lines);
            var captions = beats[b].Sentences.SelectMany((s, i) => Chunks(s, lines[i])).ToList();
            // a view is cut in just before its sentence, on a step of the clock
            int[] from = plan.Takes.Select(v => v.Sentence == 0 ? 0 : (int)Math.Floor((lines[v.Sentence].T - 0.15) / SpeechTiming.Step)).ToArray();
            for (int v = 0; v < plan.Takes.Length; v++)
            {
                int length = (v + 1 < from.Length ? from[v + 1] : steps) - from[v];
                double start = from[v] * SpeechTiming.Step, end = start + length * SpeechTiming.Step;
                bool Within(double t) => t >= start - 1e-6 && t < end - 1e-6;
                var shot = plan.Takes[v].Shot(new Slate(song, shots.Count + 1, plan.Takes.Length > 1 ? $"{beats[b].Name} {v + 1}" : beats[b].Name,
                    bar, length, start, Cues(plan.Moods, start, end),
                    lines.Where(l => Within(l.T)).Select(l => new SpokenLine(l.T - start, l.Seconds, l.Text)).ToList(),
                    captions.Where(c => Within(c.T + 0.05)).Select(c => c with { T = c.T - start }).ToList()));
                shots.Add(shot with { Sounds = plan.Sounds.Where(s => Within(s.T)).Select(s => (s.T - start, s.Name)).ToList() });
                bar += length;
            }
        }
        return shots;
    }

    /// <summary>A sentence's captions, each from its first word to the next one's.</summary>
    private static IEnumerable<Caption> Chunks(string sentence, TimedLine line)
    {
        var parts = sentence.Split('|').Select(p => p.Trim()).ToArray();
        var starts = parts.Select((p, i) => i == 0 ? line.T : line.At(p)).ToArray();
        for (int i = 0; i < parts.Length; i++)
        {
            // gone a frame before the next one: two captions never share a frame
            double from = starts[i] - 0.05, until = i + 1 < parts.Length ? starts[i + 1] - 0.09 : line.T + line.Seconds + 0.15;
            yield return new Caption(from, until - from, parts[i]);
        }
    }

    /// <summary>The beat's faces and emotes as the shot's actor cues: the one held at <paramref name="start"/>, then those before <paramref name="end"/>.</summary>
    private static List<ActorCue> Cues((double T, FaceExpression Face, string? Emote)[] moods, double start, double end)
    {
        const double preroll = 2.0;   // Shot.Preroll: an actor's cues are on its own clock, which starts that much earlier
        var held = moods.LastOrDefault(m => m.T <= start + 0.2, moods[0]);
        return moods.Where(m => m.T > start + 0.2 && m.T < end)
            .Select(m => new ActorCue(preroll + m.T - start, m.Face, m.Emote))
            .Prepend(new ActorCue(0, held.Face, held.Emote)).ToList();
    }

    public static readonly Color Ink = new("f4f1ea"), Paper = new("14262e"), Amber = new(0.98f, 0.72f, 0.10f),
        Stored = new("3ddc74"), GridBlue = new("8fb4e0");

    /// <summary>The explainers' lettering, on the board and on the table.</summary>
    public static readonly Font Font = new SystemFont { FontNames = ["Montserrat Black", "Arial Black", "Segoe UI Black", "Arial"], FontWeight = 900 };

    /// <summary>A board drawn in <paramref name="step"/>s; <paramref name="show"/> redraws it only when the step changes.</summary>
    public static Control Board(Action<Control, int> draw, out Action<int> show)
    {
        var board = new Control();
        int shown = 0;
        board.Draw += () =>
        {
            board.DrawRect(new Rect2(Vector2.Zero, board.Size), Paper);
            draw(board, shown);
        };
        show = step =>
        {
            if (step == shown) return;
            shown = step;
            board.QueueRedraw();
        };
        return board;
    }

    /// <summary>A line of board lettering centred on <paramref name="x"/>.</summary>
    public static void Text(Control c, string text, float x, float baseline, int size, Color colour) =>
        c.DrawString(Font, new Vector2(x - c.Size.X * 0.5f, baseline), text, HorizontalAlignment.Center, c.Size.X, size, colour);

    public static void Sun(Control c, Vector2 at, float radius)
    {
        c.DrawCircle(at, radius, Amber);
        for (int i = 0; i < 8; i++)
        {
            var dir = Vector2.Right.Rotated(i * Mathf.Tau / 8);
            c.DrawLine(at + dir * radius * 1.3f, at + dir * radius * 1.8f, Amber, radius * 0.23f, true);
        }
    }

    public static void Moon(Control c, Vector2 at, float radius)
    {
        c.DrawCircle(at, radius, Ink);
        c.DrawCircle(at + new Vector2(0.45f, -0.27f) * radius, radius * 0.82f, Paper);
    }

    public static void Arrow(Control c, Vector2 from, Vector2 to)
    {
        var dir = (to - from).Normalized();
        var side = dir.Orthogonal() * 29f;
        c.DrawLine(from, to - dir * 30f, Ink, 13, true);
        c.DrawColoredPolygon([to, to - dir * 45f + side, to - dir * 45f - side], Ink);
    }
}
