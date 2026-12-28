using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Avatar.Face;
using UnitSport.Core;
using UnitSport.World.Energy;

namespace UnitSport.Trailer;

/// <summary>
/// <c>FILM=solar</c> (#3123, docs/trailer/workshop.md): episode 1, "How does a solar home work at night?", one shot a beat.
/// A shot is as long as its sentences take: their recordings' lengths with <c>--trailer-voice</c>, a reading pace
/// without. What happens in it (the parts, the flows, the board, the host) is placed on those sentences.
/// </summary>
public static class SolarScript
{
    private sealed record Beat(string Name, string[] Sentences, CameraSetup Camera, float Push,
        Func<IReadOnlyList<TimedLine>, (Cast Host, Func<Node3D> Set)> Stage);

    // the cameras: the thing on the table above the captions, the board's lettering over the host's head
    private static readonly CameraSetup OnTable = new(new Vector3(0f, 1.5f, 4.15f), new Vector3(0f, 1.02f, 0f), 46f);
    private static readonly CameraSetup AtBoard = new(new Vector3(0.09f, 2.0f, 4.9f), new Vector3(0.09f, 1.65f, -2.4f), 42f);
    private static readonly CameraSetup Recap = new(new Vector3(0f, 2.0f, 4.9f), new Vector3(0f, 1.15f, -0.4f), 47f);

    /// <summary>Where the house stands on the table (its centre from the table's), and the host beside it.</summary>
    private static readonly Vector3 HouseAt = new(-0.2f, 0f, -0.05f), Beside = new(0.56f, 0f, -0.5f);

    private static readonly Beat[] Beats =
    [
        new("Hook", ["This house runs on sunshine.", "So how is the light still on at midnight?"], WorkshopSet.TableClose, 0.1f, Midnight),
        new("Parts", ["Four parts.", "The panel makes power.", "The inverter turns it into the kind your plugs use.",
            "The battery keeps some.", "The meter counts."], OnTable, 0.1f, FourParts),
        new("Noon", ["At noon the roof makes more than the house needs.", "The house takes its share first.",
            "The rest fills the battery."], WorkshopSet.TableClose, 0.1f, Noon),
        new("After sunset", ["After sunset the roof stops.", "The battery takes over: lamp, fridge, TV.",
            "When it is empty, the grid steps in."], WorkshopSet.TableClose, 0.1f, Night),
        new("One number", ["How big a battery?", "About half a day of use.",
            "For 6,000 kilowatt hours a year, that is around eight."], AtBoard, 0.15f, OneNumber),
        new("Recap", ["Noon power, night light.", "What should I open up next?"], Recap, 0.15f, Again),
    ];

    private static IReadOnlyList<Shot>? _shots;

    public static IReadOnlyList<Shot> Shots => _shots ??= Build();

    private static IReadOnlyList<Shot> Build()
    {
        var voice = CmdArgs.Value("--trailer-voice") is { } dir ? VoiceTrack.Load(dir) : null;
        var laid = Beats.Select(b => SpeechTiming.Lay(b.Sentences,
            text => voice?.Find(text) is { } clip ? (clip.Seconds, clip.Speech) : null)).ToList();
        // a bar of the silent clock is one step, so a shot is cut to its own length
        var song = new Song("Workshop silence", 240.0 / SpeechTiming.Step, 0.0, laid.Sum(l => l.Steps) * SpeechTiming.Step, "", "");
        var shots = new List<Shot>(Beats.Length);
        int bar = 1;
        for (int i = 0; i < Beats.Length; i++)
        {
            var (beat, (lines, steps)) = (Beats[i], laid[i]);
            var (host, set) = beat.Stage(lines);
            shots.Add(Explainer.Shot(song, i + 1, beat.Name, bar, steps, beat.Camera, beat.Push,
                host with { Lines = lines.Select(l => new SpokenLine(l.T, l.Seconds, l.Text)).ToList() },
                lines.Select(l => new Caption(l.T - 0.05, l.Seconds + 0.2, l.Text)).ToList(), set));
            bar += steps;
        }
        return shots;
    }

    // ---- the host -------------------------------------------------------------------------------

    /// <summary>His face and emote from each sentence on, in order; the first holds from the pre-roll.</summary>
    private static Cast Host(Vector3 at, IReadOnlyList<TimedLine> lines, params (FaceExpression Face, string? Emote)[] moods)
    {
        const double preroll = 2.0;   // Shot.Preroll: an actor's cues are on its own clock, which starts that much earlier
        return Explainer.Host(at, moods.Select((m, i) => new ActorCue(i == 0 ? 0 : preroll + lines[i].T, m.Face, m.Emote)).ToList());
    }

    // ---- the sets -------------------------------------------------------------------------------

    /// <summary>The set of a shot, with what moves in it on the film clock.</summary>
    private static Node3D Set(bool night, Func<Node3D>? onTable, Control board, Action<double> drive)
    {
        // the night's lamps lower than the studio's, so the lit house is the brightest thing
        var root = WorkshopSet.Build(night, onTable != null, onTable, board, nightLight: 0.5f);
        root.AddChild(SetDriver.Of(drive));
        return root;
    }

    /// <summary>0 before <paramref name="from"/>, 1 after <paramref name="seconds"/> more.</summary>
    private static float Ramp(double t, double from, double seconds) => (float)Math.Clamp((t - from) / seconds, 0, 1);

    /// <summary>A set with the cutaway house on the table, showing <paramref name="state"/> over time.</summary>
    private static Func<Node3D> House(bool night, Control board, Func<double, EnergyState> state, Action<double>? also = null, float scale = 1f) => () =>
    {
        var house = SolarHouse.Build();
        house.Position = scale < 1f ? Vector3.Zero : HouseAt;
        house.Scale = Vector3.One * scale;
        return Set(night, () =>
        {
            var table = new Node3D();
            table.AddChild(house);
            return table;
        }, board, t =>
        {
            house.Show(state(t), t);
            also?.Invoke(t);
        });
    };

    private static (Cast, Func<Node3D>) Midnight(IReadOnlyList<TimedLine> lines) => (
        Host(Beside, lines, (FaceExpression.Happy, "Present"), (FaceExpression.Surprised, "Shrug")),
        House(true, Explainer.Board(SolarBoards.Title, out _),
            _ => new EnergyState(0, 0, 0, 0, 0, 0.7f, 1, 0)));

    private static (Cast, Func<Node3D>) FourParts(IReadOnlyList<TimedLine> lines)
    {
        // each part from its name on
        double[] named = [lines[1].At("panel"), lines[2].At("inverter"), lines[3].At("battery"), lines[4].At("meter")];
        var board = Explainer.Board(SolarBoards.Parts, out var show);
        Node3D Set4()
        {
            // in a row, each scaled to read beside the others: the module, the inverter, the battery, the meter
            (Node3D Part, float Scale, Vector3 At)[] parts =
            [
                (SolarMeshes.Module(), 0.34f, new(-0.52f, 0f, 0.0f)),
                (SolarMeshes.Inverter(), 0.68f, new(-0.11f, 0f, 0.1f)),
                (SolarMeshes.Battery(), 0.46f, new(0.27f, 0f, 0.05f)),
                (SolarMeshes.Meter(), 0.82f, new(0.56f, 0f, 0.09f)),
            ];
            return Set(false, () =>
            {
                var table = new Node3D();
                foreach (var (part, scale, at) in parts)
                {
                    part.Position = at;
                    part.Scale = Vector3.One * scale;
                    table.AddChild(part);
                }
                return table;
            }, board, t =>
            {
                int on = 0;
                for (int i = 0; i < parts.Length; i++)
                {
                    if (t >= named[i]) on = i + 1;
                    // up and larger while it is the one named
                    float up = Ramp(t, named[i], 0.2) - (i + 1 < named.Length ? Ramp(t, named[i + 1], 0.2) : 0f);
                    parts[i].Part.Scale = Vector3.One * (parts[i].Scale * (1f + 0.15f * up));
                    parts[i].Part.Position = parts[i].At + new Vector3(0, 0.09f * up, 0.05f * up);
                }
                show(on);
            });
        }
        return (Host(Beside + new Vector3(0, 0, -0.05f), lines, (FaceExpression.Excited, "Present"), (FaceExpression.Happy, "Present"),
            (FaceExpression.Proud, null), (FaceExpression.Happy, "Present"), (FaceExpression.Wink, "Shrug")), Set4);
    }

    private static (Cast, Func<Node3D>) Noon(IReadOnlyList<TimedLine> lines)
    {
        double roof = lines[0].At("the roof"), house = lines[1].At("The house"), rest = lines[2].At("The rest");
        return (Host(Beside, lines, (FaceExpression.Excited, null), (FaceExpression.Happy, "Present"), (FaceExpression.Joy, "Present")),
            House(false, Explainer.Board(SolarBoards.Noon, out _), t => new EnergyState(
                Solar: Ramp(t, roof, 0.3),
                ToBattery: Ramp(t, rest, 0.3),
                FromBattery: 0,
                House: Ramp(t, house, 0.3),
                Grid: 0,
                Charge: 0.2f + 0.75f * Ramp(t, rest + 0.2, lines[2].T + lines[2].Seconds - rest),
                Lights: 0.35f + 0.65f * Ramp(t, house, 0.3),
                Sun: 1)));
    }

    private static (Cast, Func<Node3D>) Night(IReadOnlyList<TimedLine> lines)
    {
        // the battery takes over from the roof as "stops" is said, and gives out as "the grid" steps in: never without a source
        double cross = lines[0].At("stops"), takes = lines[1].At("The battery"), empty = lines[2].At("When"), grid = lines[2].At("the grid");
        const double crossing = 0.2;
        var board = Explainer.Board(SolarBoards.Night, out var show);
        return (Host(Beside, lines, (FaceExpression.Sleepy, null), (FaceExpression.Excited, "Present"), (FaceExpression.Happy, "Present")),
            House(true, board, t =>
            {
                float over = Ramp(t, cross, crossing), solar = 0.4f * (1f - over);
                bool mains = t >= grid;
                return new EnergyState(
                    Solar: solar,
                    ToBattery: 0,
                    FromBattery: mains ? 0 : over,
                    House: 1,
                    Grid: mains ? 1 : 0,
                    // down to its last bar by "When it is empty", which goes out as the grid comes on
                    Charge: mains ? 0 : 0.95f - 0.8f * Ramp(t, cross, empty - cross),
                    Lights: 1,
                    Sun: solar);
            }, t => show(t >= takes ? 2 : t >= cross + crossing ? 1 : 0)));
    }

    private static (Cast, Func<Node3D>) OneNumber(IReadOnlyList<TimedLine> lines)
    {
        double rule = lines[1].At("half"), number = lines[2].At("6,000");
        var board = Explainer.Board(SolarBoards.Size, out var show);
        return (Host(new Vector3(0.9f, 0f, -0.9f), lines, (FaceExpression.Surprised, "Shrug"), (FaceExpression.Happy, "Point up"),
            (FaceExpression.Proud, "Present")),
            () => Set(false, null, board, t => show(t >= number ? 2 : t >= rule ? 1 : 0)));
    }

    private static (Cast, Func<Node3D>) Again(IReadOnlyList<TimedLine> lines)
    {
        double night = lines[0].At("night");
        // the house a little smaller here, so the host shows behind it and his wave is seen
        var board = Explainer.Board(SolarBoards.Recap, out var show);
        return (Host(WorkshopSet.TableHost with { X = 0 }, lines, (FaceExpression.Joy, "Present"), (FaceExpression.Happy, "Wave")),
            House(false, board, t =>
            {
                float dark = Ramp(t, night, 0.4);
                return new EnergyState(1 - dark, 0, dark, 1, 0, 0.9f, 0.35f + 0.65f * dark, 1 - dark);
            }, t => show(t >= night ? 1 : 0), 0.88f));
    }
}
