using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Avatar.Face;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.World.Energy;

namespace UnitSport.Trailer;

/// <summary>
/// <c>FILM=solar</c> (#3123, docs/trailer/workshop.md): episode 1, "Solar panels, and you still pay for power?", nine beats
/// of one usable fact each. A beat is as long as its sentences take (their recordings' lengths with <c>--trailer-voice</c>,
/// a reading pace without) and is filmed in one or two views, each a shot cut on a sentence. What moves (the sun cubes,
/// the flows, the board, the host) is a function of the beat's time, placed on those sentences.
/// </summary>
public static class SolarScript
{
    /// <summary>
    /// A beat's sentences; <c>|</c> splits a sentence into captions (the voice reads it whole). <paramref name="Hold"/> more
    /// seconds after the last, for what it shows to land.
    /// </summary>
    private sealed record Beat(string Name, string[] Sentences, Func<IReadOnlyList<TimedLine>, Plan> Stage, double Hold = 0);

    /// <summary>What happens in a beat, all on the beat's clock.</summary>
    private sealed record Plan((double T, FaceExpression Face, string? Emote)[] Moods, View[] Views, (double T, string Name)[] Sounds);

    /// <summary>A view from the sentence <paramref name="Sentence"/> on; <paramref name="Set"/> takes the beat time its shot starts at.</summary>
    private sealed record View(int Sentence, CameraSetup Camera, float Push, Vector3 Host, Func<double, Node3D> Set);

    // the cameras: the table's things above the captions, the board's lettering over the host's head
    private static readonly CameraSetup OnTable = new(new Vector3(0f, 1.62f, 4.25f), new Vector3(0f, 1.05f, 0f), 44f);
    private static readonly CameraSetup Near = new(new Vector3(0f, 1.58f, 4.15f), new Vector3(0f, 1.03f, 0f), 42f);
    private static readonly CameraSetup AtBoard = new(new Vector3(0.09f, 3.0f, 4.9f), new Vector3(0.09f, 1.75f, -2.4f), 38f);
    private static readonly CameraSetup Recap = new(new Vector3(0f, 2.0f, 4.9f), new Vector3(0f, 1.15f, -0.4f), 46f);

    /// <summary>Where the house stands on the table (its centre from the table's), and the host beside it and beside the board.</summary>
    private static readonly Vector3 HouseAt = new(-0.2f, 0f, -0.05f), Beside = new(0.6f, 0f, -0.4f), ByBoard = new(0.76f, 0f, -0.6f);

    private static readonly Beat[] Beats =
    [
        new("Hook", ["Solar panels on the roof,| and you still pay for power?", "Here is why, and how to pay less."], Hook),
        new("Mismatch", ["The roof peaks at noon.| You need power in the evening.",
            "So a typical home uses| only about 30 percent| of its own solar."], Mismatch, 0.8),
        new("Money", ["The rest goes to the grid,| often for less than half| the price you pay.", "Sell cheap, buy back dear."], Money, 0.9),
        new("Battery", ["A battery carries| noon into the night.", "Now up to 70 percent| stays at home."], Battery, 0.8),
        new("Free trick", ["No battery?| Run the washing machine at noon.", "With the dishwasher,| that is up to 30 percent| of your power."], FreeTrick),
        new("Power cut", ["But in a power cut,| a normal solar home goes dark too,| even in full sun.",
            "Want backup?| Ask for it before you buy."], PowerCut, 0.6),
        new("Winter", ["And winter? October to March| brings only about a quarter| of the year's solar.", "So you keep the grid."], Winter),
        new("Size", ["What size battery?| Divide your yearly use by 730.", "4,500 kilowatt hours| makes about six.",
            "Ten to fifteen costs about| 6,000 to 10,000 francs,| installed."], Size, 0.6),
        new("Recap", ["Use it at noon, store it for night,| ask for backup.", "Which one surprised you?"], Again, 1.0),
    ];

    private static IReadOnlyList<Shot>? _shots;

    public static IReadOnlyList<Shot> Shots => _shots ??= Build();

    private static IReadOnlyList<Shot> Build()
    {
        var voice = CmdArgs.Value("--trailer-voice") is { } dir ? VoiceTrack.Load(dir) : null;
        var laid = Beats.Select(b => SpeechTiming.Lay(b.Sentences.Select(Spoken).ToList(),
            text => voice?.Find(text) is { } clip ? (clip.Seconds, clip.Speech) : null))
            .Select((l, i) => (l.Lines, Steps: l.Steps + (int)Math.Round(Beats[i].Hold / SpeechTiming.Step))).ToList();
        // a bar of the silent clock is one step, so a shot is cut to its own length
        var song = new Song("Workshop silence", 240.0 / SpeechTiming.Step, 0.0, laid.Sum(l => l.Steps) * SpeechTiming.Step, "", "");
        var shots = new List<Shot>();
        int bar = 1;
        for (int b = 0; b < Beats.Length; b++)
        {
            var (lines, steps) = laid[b];
            var plan = Beats[b].Stage(lines);
            var captions = Beats[b].Sentences.SelectMany((s, i) => Chunks(s, lines[i])).ToList();
            // a view is cut in just before its sentence, on a step of the clock
            int[] from = plan.Views.Select(v => v.Sentence == 0 ? 0 : (int)Math.Floor((lines[v.Sentence].T - 0.15) / SpeechTiming.Step)).ToArray();
            for (int v = 0; v < plan.Views.Length; v++)
            {
                var view = plan.Views[v];
                int length = (v + 1 < from.Length ? from[v + 1] : steps) - from[v];
                double start = from[v] * SpeechTiming.Step, end = start + length * SpeechTiming.Step;
                bool Within(double t) => t >= start - 1e-6 && t < end - 1e-6;
                var host = Explainer.Host(view.Host, Cues(plan.Moods, start, end)) with
                {
                    Lines = lines.Where(l => Within(l.T)).Select(l => new SpokenLine(l.T - start, l.Seconds, l.Text)).ToList(),
                };
                var shot = Explainer.Shot(song, shots.Count + 1, plan.Views.Length > 1 ? $"{Beats[b].Name} {v + 1}" : Beats[b].Name, bar, length,
                    view.Camera, view.Push, host,
                    captions.Where(c => Within(c.T + 0.05)).Select(c => c with { T = c.T - start }).ToList(), () => view.Set(start));
                shots.Add(shot with { Sounds = plan.Sounds.Where(s => Within(s.T)).Select(s => (s.T - start, s.Name)).ToList() });
                bar += length;
            }
        }
        return shots;
    }

    private static string Spoken(string sentence) => sentence.Replace("|", "");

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

    // ---- the host -------------------------------------------------------------------------------

    /// <summary>The beat's faces and emotes as the shot's actor cues: the one held at <paramref name="start"/>, then those before <paramref name="end"/>.</summary>
    private static List<ActorCue> Cues((double T, FaceExpression Face, string? Emote)[] moods, double start, double end)
    {
        const double preroll = 2.0;   // Shot.Preroll: an actor's cues are on its own clock, which starts that much earlier
        var held = moods.LastOrDefault(m => m.T <= start + 0.2, moods[0]);
        return moods.Where(m => m.T > start + 0.2 && m.T < end)
            .Select(m => new ActorCue(preroll + m.T - start, m.Face, m.Emote))
            .Prepend(new ActorCue(0, held.Face, held.Emote)).ToList();
    }

    // ---- the sets -------------------------------------------------------------------------------

    /// <summary>0 before <paramref name="from"/>, 1 after <paramref name="seconds"/> more.</summary>
    private static float Ramp(double t, double from, double seconds) => (float)Math.Clamp((t - from) / seconds, 0, 1);

    /// <summary>A thing arriving at <paramref name="from"/>: 0, then up past its size and back to 1.</summary>
    private static float Pop(double t, double from, double seconds = 0.35)
    {
        float x = Ramp(t, from, seconds) - 1f;
        return t < from ? 0f : 1f + 2.70158f * x * x * x + 1.70158f * x * x;
    }

    private static void PopTo(Node3D node, double t, double from, float scale = 1f)
    {
        float s = Pop(t, from) * scale;
        node.Visible = s > 0.001f;
        if (node.Visible) node.Scale = Vector3.One * s;
    }

    /// <summary>A view's set: <paramref name="fill"/> stands things on the table and returns how they move on the beat's clock.</summary>
    private static Func<double, Node3D> Stand(bool night, Action<Control, int> draw, Func<double, int> step, Func<Node3D, Action<double>>? fill,
        Func<double, float>? light = null) => from =>
    {
        var board = Explainer.Board(draw, out var show);
        var table = fill != null ? new Node3D() : null;
        var move = table != null ? fill!(table) : null;
        // the night's lamps lower than the studio's, so the lit house is the brightest thing
        var root = WorkshopSet.Build(night, table != null, table != null ? () => table : null, board, nightLight: 0.5f);
        var lamps = root.GetChildren().OfType<OmniLight3D>().Select(l => (Lamp: l, Energy: l.LightEnergy)).ToArray();
        root.AddChild(SetDriver.Of(t =>
        {
            double beat = t + from;
            show(step(beat));
            move?.Invoke(beat);
            if (light == null) return;
            foreach (var (lamp, energy) in lamps) lamp.LightEnergy = energy * light(beat);
        }));
        return root;
    };

    /// <summary>The cutaway house on the table, showing <paramref name="state"/>; most of the story is a home without a battery.</summary>
    private static SolarHouse House(Node3D table, Vector3 at, Func<double, EnergyState> state, out Action<double> show, bool battery = false)
    {
        var house = SolarHouse.Build();
        house.SetBattery(battery ? 1f : 0f);
        house.Position = at;
        table.AddChild(house);
        show = t => house.Show(state(t), t);
        return house;
    }

    private static T Add<T>(Node3D to, T node, Vector3 at) where T : Node3D
    {
        node.Position = at;
        to.AddChild(node);
        return node;
    }

    // ---- the sun cubes --------------------------------------------------------------------------

    /// <summary>A cube's place in the row of ten in front of the house: one cube is a tenth of a day's solar.</summary>
    private static Vector3 Row(int i) => new(-0.47f + i * 0.104f, 0.07f, 0.5f);

    private static readonly Vector3 RoofPoint = HouseAt + new Vector3(-0.08f, 0.62f, 0.1f), Living = HouseAt + new Vector3(-0.12f, 0.36f, 0f),
        PoleTop = HouseAt + new Vector3(0.425f, 0.76f, 0.02f);

    private static MeshInstance3D[] Cubes(Node3D table) => Enumerable.Range(0, 10).Select(i => Add(table, SolarProps.Cube(), Row(i))).ToArray();

    /// <summary>A cube on its way from <paramref name="a"/> to <paramref name="b"/> along an arc, <paramref name="k"/> 0..1.</summary>
    private static Vector3 Arc(Vector3 a, Vector3 b, float k, float lift) =>
        a.Lerp(b, k * k * (3f - 2f * k)) + new Vector3(0, lift * Mathf.Sin(k * Mathf.Pi), 0);

    /// <summary>A cube hanging in the row: a slow bob and turn.</summary>
    private static void Hang(MeshInstance3D cube, int i, Vector3 at, double t, float scale = 1f)
    {
        cube.Visible = scale > 0.001f;
        cube.Position = at + new Vector3(0, 0.012f * Mathf.Sin((float)t * 3.4f + i * 0.7f), 0);
        cube.Rotation = new Vector3(0, 0.25f * Mathf.Sin((float)t * 2.1f + i), 0);
        if (cube.Visible) cube.Scale = Vector3.One * scale;
    }

    /// <summary>A cube flying off to the grid: by the pole and away, shrinking.</summary>
    private static void Sold(MeshInstance3D cube, Vector3 from, float k)
    {
        var away = PoleTop + new Vector3(0.75f, 0.35f, -0.4f);
        cube.Position = k < 0.55f ? Arc(from, PoleTop, k / 0.55f, 0.15f) : PoleTop.Lerp(away, (k - 0.55f) / 0.45f);
        cube.Rotation = new Vector3(k * 5f, k * 7f, 0);
        float s = 1f - 0.9f * Ramp(k, 0.55, 0.45);
        cube.Visible = k < 0.999f;
        cube.Scale = Vector3.One * s;
    }

    // ---- the beats ------------------------------------------------------------------------------

    private static Plan Hook(IReadOnlyList<TimedLine> l)
    {
        double still = l[0].At("and you"), less = l[1].At("pay less");
        var paying = Stand(true, SolarBoards.Hook, _ => 0, table =>
        {
            House(table, HouseAt, _ => new EnergyState(0, 0, 0, 1, 1, 0, 1, 0), out var show);
            // francs leaving the house for the pole, one after another: the bill
            var coins = Enumerable.Range(0, 6).Select(_ => Add(table, SolarProps.Coin(), Vector3.Zero)).ToArray();
            var door = HouseAt + new Vector3(-0.3f, 0.2f, 0.34f);
            return t =>
            {
                show(t);
                for (int i = 0; i < coins.Length; i++)
                {
                    float k = (float)((t * 0.55 + i / (double)coins.Length) % 1.0);
                    coins[i].Position = Arc(door, PoleTop + new Vector3(0.08f, -0.05f, 0.15f), k, 0.12f);
                    coins[i].Rotation = new Vector3(0, (float)t * 6f + i, 0);
                    coins[i].Scale = Vector3.One * (1.3f * Mathf.Min(1f, Mathf.Min(k * 8f, (1f - k) * 5f)));
                }
            };
        });
        var answer = Stand(false, SolarBoards.PayLess, t => t >= less ? 1 : 0, null);
        return new(
            [(0, FaceExpression.Surprised, "Shrug"), (l[1].T - 0.1, FaceExpression.Wink, "Point up"), (less, FaceExpression.Excited, "Point up")],
            [new(0, Near, 0.25f, Beside, paying), new(1, AtBoard, 0.5f, ByBoard, answer)],
            [(0.15, "ding"), (still, "ding"), (less, "ping")]);
    }

    private static Plan Mismatch(IReadOnlyList<TimedLine> l)
    {
        double roof = l[0].At("peaks"), evening = l[0].At("You need"), only = l[1].At("only"), number = l[1].At("30");
        // ten cubes out of the roof, done by the time the first sentence ends
        double first = roof - 0.4, every = Math.Max(0.12, (l[0].T + l[0].Seconds - first - 0.5) / 10);
        double into = only + 0.15;

        Action<double> Fill(Node3D table, bool sunny)
        {
            House(table, HouseAt, t => new EnergyState(1, 0, 0, 0.3f + 0.7f * Ramp(t, into + 0.5, 0.3), 0, 0, 0.25f + 0.75f * Ramp(t, into + 0.5, 0.3), 1), out var show);
            var cubes = Cubes(table);
            var sun = Add(table, SolarProps.Sun(), new Vector3(-0.6f, 0.78f, 0f));
            sun.Visible = sunny;
            return t =>
            {
                show(t);
                sun.Rotation = new Vector3(0, 0, -(float)t * 0.7f);
                for (int i = 0; i < 10; i++)
                {
                    float out_ = Ramp(t, first + i * every, 0.5);
                    var cube = cubes[i];
                    Hang(cube, i, out_ < 1f ? Arc(RoofPoint, Row(i), out_, 0.16f) : Row(i), t, Pop(t, first + i * every));
                    if (i >= 3) continue;
                    // the three the house uses jump into it
                    float k = Ramp(t, into + i * 0.22, 0.55);
                    if (k > 0f) Hang(cube, i, Arc(Row(i), Living + new Vector3(i * 0.08f, 0, 0), k, 0.3f), t, 1f - Ramp(k, 0.75, 0.25));
                }
            };
        }

        var noon = Stand(false, SolarBoards.Peak, t => t >= evening ? 1 : 0, table => Fill(table, true));
        var thirty = Stand(false, SolarBoards.Thirty, t => t >= number ? 1 : 0, table => Fill(table, false));
        return new(
            [(0, FaceExpression.Happy, "Present"), (evening, FaceExpression.Thinking, "Present"), (l[1].T, FaceExpression.Happy, "Present"),
                (number, FaceExpression.Surprised, "Shrug")],
            [new(0, OnTable, 0.15f, Beside, noon), new(1, Near, 0.2f, Beside, thirty)],
            [.. Enumerable.Range(0, 10).Select(i => (first + i * every, "pop")), (into + 0.5, "ding"), (number, "ping")]);
    }

    private static Plan Money(IReadOnlyList<TimedLine> l)
    {
        double rest = l[0].At("goes"), half = l[0].At("often"), buy = l[1].At("buy");
        var leaving = Stand(false, SolarBoards.Sold, t => t >= half ? 1 : 0, table =>
        {
            House(table, HouseAt, t => new EnergyState(1, 0, 0, 0.5f, 0, 0, 0.6f, 1, Ramp(t, rest, 0.3)), out var show);
            var cubes = Cubes(table);
            return t =>
            {
                show(t);
                for (int i = 0; i < 10; i++)
                {
                    cubes[i].Visible = i >= 3;
                    if (i < 3) continue;
                    float k = Ramp(t, rest + (9 - i) * 0.28, 1.1);
                    if (k > 0f) Sold(cubes[i], Row(i), k);
                    else Hang(cubes[i], i, Row(i), t);
                }
            };
        });
        // the two prices drawn up in turn, in twentieths, so the board is drawn again only while they move
        var prices = Stand(false, SolarBoards.Prices, t => (int)(20 * Ramp(t, l[1].T, 0.5)) * 21 + (int)(20 * Ramp(t, buy - 0.2, 0.6)), null);
        return new(
            [(0, FaceExpression.Sad, "Present"), (half, FaceExpression.Sad, "Shrug"), (l[1].T, FaceExpression.Deadpan, "Present"),
                (buy, FaceExpression.Shocked, "Point up")],
            [new(0, OnTable, 0.2f, Beside, leaving), new(1, AtBoard, 0.35f, ByBoard, prices)],
            [(rest, "ding"), (rest + 0.9, "ding"), (l[1].T, "pop"), (buy, "ping")]);
    }

    private static Plan Battery(IReadOnlyList<TimedLine> l)
    {
        double carries = l[0].At("carries"), into = l[0].At("into"), night = l[1].T, seventy = l[1].At("70");
        var houseAt = HouseAt + new Vector3(-0.07f, 0, 0);
        var cabinetAt = new Vector3(0.38f, 0f, 0.24f);
        const float cabinetScale = 0.42f;
        var mouth = cabinetAt + new Vector3(0, 0.42f, 0.1f);
        var slot = houseAt + SolarHouse.BatteryAt;
        // four cubes in before "into", then the battery flies home
        const double apart = 0.16, flight = 0.4, home = 0.4;
        double first = carries - 0.35, landed = into + home;

        var storing = Stand(false, SolarBoards.Store, t => t >= carries ? 1 : 0, table =>
        {
            var house = House(table, houseAt, t => new EnergyState(1, Ramp(t, landed, 0.2), 0, 0.5f, 0, 0.8f, 0.5f, 1), out var show);
            var battery = Add(table, SolarMeshes.Battery(0f), cabinetAt);
            var cubes = Cubes(table);
            return t =>
            {
                show(t);
                house.SetBattery(Pop(t, landed));
                int in_ = 0;
                for (int i = 0; i < 10; i++)
                {
                    cubes[i].Visible = i >= 3;
                    if (i < 3) continue;
                    if (i < 7)
                    {
                        // four turn green and go in, a bar each
                        double at = first + (6 - i) * apart;
                        float k = Ramp(t, at, flight);
                        cubes[i].Mesh = t >= at ? SolarProps.Green : SolarProps.Amber;
                        Hang(cubes[i], i, Arc(Row(i), mouth, k, 0.3f), t, 1f - 0.8f * Ramp(k, 0.7, 0.3));
                        if (k >= 1f) { cubes[i].Visible = false; in_++; }
                    }
                    else
                    {
                        float k = Ramp(t, first + 0.5 + (9 - i) * 0.15, 0.9);
                        if (k > 0f) Sold(cubes[i], Row(i), k);
                        else Hang(cubes[i], i, Row(i), t);
                    }
                }
                SolarMeshes.SetCharge(battery, in_ * 0.2f);
                // a hop as each one lands, then it shrinks into its place in the house
                float hop = t > first + flight && t < first + flight + 4 * apart ? Mathf.Abs(Mathf.Sin((float)((t - first - flight) / apart) * Mathf.Pi)) : 0f;
                float k2 = Ramp(t, into, home);
                battery.Visible = k2 < 1f;
                battery.Position = Arc(cabinetAt, slot, k2, 0.25f);
                float size = Mathf.Lerp(cabinetScale, SolarHouse.BatterySize, k2 * k2);
                battery.Scale = new Vector3(1f + 0.06f * hop, 1f - 0.04f * hop, 1f) * size;
            };
        });
        var evening = Stand(true, SolarBoards.Seventy, t => t >= seventy ? 1 : 0, table =>
        {
            var house = House(table, houseAt, t => new EnergyState(0, 0, 1, 1, 0, 0.8f - 0.5f * Ramp(t, night, 3), 1, 0), out var show, battery: true);
            var cubes = Cubes(table);
            var cells = slot + new Vector3(0, 0.2f, 0.06f);
            return t =>
            {
                show(t);
                // the row again: three used by day, four given back by the battery, three sold
                for (int i = 0; i < 10; i++)
                {
                    double at = i < 3 ? night + i * 0.1 : i < 7 ? night + 0.45 + (i - 3) * 0.25 : night + 1.5;
                    cubes[i].Mesh = i < 3 ? SolarProps.Amber : i < 7 ? SolarProps.Green : SolarProps.Gone;
                    var spot = i is >= 3 and < 7 ? Arc(cells, Row(i), Ramp(t, at, 0.45), 0.2f) : Row(i);
                    Hang(cubes[i], i, spot, t, Pop(t, at) * (i < 7 ? 1f : 0.65f));
                }
            };
        });
        return new(
            [(0, FaceExpression.Excited, "Present"), (into + home, FaceExpression.Happy, "Clap"), (l[1].T, FaceExpression.Proud, "Present"),
                (seventy, FaceExpression.Joy, "Cheer")],
            [new(0, OnTable, 0.2f, new Vector3(0.72f, 0f, -0.35f), storing), new(1, OnTable, 0.2f, new Vector3(0.7f, 0f, -0.35f), evening)],
            [.. Enumerable.Range(0, 4).Select(i => (first + flight + i * apart, "pop")), (landed, "ding"), (night + 0.5, "ding"), (seventy, "ping")]);
    }

    private static Plan FreeTrick(IReadOnlyList<TimedLine> l)
    {
        double run = l[0].At("Run"), noon = l[0].At("noon"), number = l[1].At("30");
        var at = new Vector3(-0.2f, 0f, 0.16f);
        const float size = 0.75f;

        Action<double> Fill(Node3D table)
        {
            var machine = new Node3D();
            var body = WorkshopSet.Furniture(FurnitureType.WashingMachine, Vector3.Zero, 0.6f, 0.6f, 0.85f);
            machine.AddChild(body);
            var drum = Add(machine, SolarProps.Drum(), new Vector3(0, 0.38f, 0.352f));
            Add(table, machine, at);
            var sun = Add(table, SolarProps.Sun(), new Vector3(-0.6f, 0.6f, 0.15f));
            var cubes = Enumerable.Range(0, 3).Select(_ => Add(table, SolarProps.Cube(), Vector3.Zero)).ToArray();
            var lid = at + new Vector3(0, 0.85f * size, 0.1f);
            return t =>
            {
                float on = Ramp(t, run, 0.3);
                // it hops and rocks while it washes
                machine.Position = at + new Vector3(0, on * 0.02f * Mathf.Abs(Mathf.Sin((float)t * 11f)), 0);
                machine.Rotation = new Vector3(0, -0.12f, on * 0.035f * Mathf.Sin((float)t * 17f));
                machine.Scale = Vector3.One * (size * (0.6f + 0.4f * Pop(t, 0.05)));
                drum.Rotation = new Vector3(0, 0, -on * (float)(t - run) * 5f);
                sun.Rotation = new Vector3(0, 0, -(float)t * 0.7f);
                PopTo(sun, t, noon - 0.3, 1.1f);
                // noon's power going in
                for (int i = 0; i < cubes.Length; i++)
                {
                    float k = (float)((t - noon) * 0.75 + i / 3.0) % 1f;
                    cubes[i].Visible = t >= noon && k >= 0f;
                    cubes[i].Position = Arc(sun.Position, lid, Mathf.Max(0, k), 0.15f);
                    cubes[i].Rotation = new Vector3(k * 4f, k * 3f, 0);
                    cubes[i].Scale = Vector3.One * (1f - 0.7f * Ramp(k, 0.8, 0.2));
                }
            };
        }

        var trick = Stand(false, SolarBoards.Trick, t => t >= noon ? 2 : t >= run ? 1 : 0, Fill);
        var third = Stand(false, SolarBoards.UpTo, t => t >= number ? 1 : 0, Fill);
        return new(
            [(0, FaceExpression.Wink, "Present"), (run, FaceExpression.Excited, "Present"), (l[1].T, FaceExpression.Happy, "Present"),
                (number, FaceExpression.Joy, "Fist pump")],
            [new(0, OnTable, 0.2f, new Vector3(0.48f, 0f, -0.35f), trick), new(1, Near, 0.2f, new Vector3(0.58f, 0f, -0.4f), third)],
            [(0.1, "pop"), (noon, "ding"), (number, "ping")]);
    }

    private static Plan PowerCut(IReadOnlyList<TimedLine> l)
    {
        double cut = l[0].At("power cut"), dark = l[0].At("dark"), want = l[1].T, ask = l[1].At("Ask");
        var blackout = Stand(false, SolarBoards.Cut, t => t >= dark ? 2 : t >= cut ? 1 : 0, table =>
        {
            House(table, HouseAt, t => t < dark
                ? new EnergyState(1, 0, 0, 1, 0, 0, 1, 1, t < cut ? 0.6f : 0f)
                : new EnergyState(0, 0, 0, 0, 0, 0, 0, 1), out var show);
            var sun = Add(table, SolarProps.Sun(), new Vector3(-0.65f, 0.72f, 0f));
            var cross = Add(table, SolarProps.Cross(), PoleTop + new Vector3(-0.02f, -0.18f, 0.09f));
            return t =>
            {
                show(t);
                sun.Rotation = new Vector3(0, 0, -(float)t * 0.7f);
                // the sun swells while the house stays dark: it is not what is missing
                sun.Scale = Vector3.One * (0.75f + 0.2f * Ramp(t, dark + 0.5, 0.4) + 0.05f * Mathf.Sin((float)t * 5f));
                PopTo(cross, t, cut, 1.15f);
                table.Position = WorkshopSet.Table + new Vector3(t >= dark && t < dark + 0.35 ? 0.015f * Mathf.Sin((float)t * 90f) : 0f, 0, 0);
            };
        }, t => 1f - 0.75f * Ramp(t, dark, 0.08));
        var backup = Stand(false, SolarBoards.Backup, t => t >= ask + 0.35 ? 1 : 0, null, t => 0.55f + 0.45f * Ramp(t, ask, 0.5));
        return new(
            [(0, FaceExpression.Happy, "Present"), (cut, FaceExpression.Nervous, "Present"), (dark, FaceExpression.Shocked, "Shrug"),
                (want, FaceExpression.Determined, "Point up"), (ask, FaceExpression.Wink, "Point up")],
            [new(0, Near, 0.25f, Beside, blackout), new(1, AtBoard, 0.35f, ByBoard, backup)],
            [(cut, "pop"), (dark, "down"), (ask + 0.35, "ding")]);
    }

    private static Plan Winter(IReadOnlyList<TimedLine> l)
    {
        double october = l[0].At("October"), quarter = l[0].At("quarter"), keep = l[1].At("keep");
        var halves = Stand(true, SolarBoards.Winter, t => t >= quarter ? 1 : 0, table =>
        {
            // the year's solar in two halves, as columns: their heights are the shares
            MeshInstance3D Column(float x, Color colour) => Add(table, new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.24f, 1f, 0.2f) },
                MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = colour },
            }, new Vector3(x, 0, 0.35f));
            Label3D Figure(float x, string text, Color colour, int size = 110) => Add(table, new Label3D
            {
                Text = text, Font = Explainer.Font, FontSize = size, PixelSize = 0.00095f, OutlineSize = 24,
                Modulate = colour, OutlineModulate = Explainer.Paper,
            }, new Vector3(x, 0, 0.47f));
            var summer = Column(-0.4f, EnergyFlow.Amber);
            var winter = Column(0.06f, Explainer.GridBlue);
            var summerShare = Figure(-0.4f, "77 %", EnergyFlow.Amber);
            var winterShare = Figure(0.06f, "23 %", Explainer.GridBlue);
            Figure(-0.4f, "Apr-Sep", Explainer.Ink, 72).Position += new Vector3(0, 0.07f, 0.02f);
            Figure(0.06f, "Oct-Mar", Explainer.Ink, 72).Position += new Vector3(0, 0.07f, 0.02f);
            return t =>
            {
                void Rise(MeshInstance3D column, Label3D share, float part, double from)
                {
                    float height = Mathf.Max(0.002f, 0.8f * part * Mathf.Min(1f, Pop(t, from, 0.6)));
                    column.Scale = new Vector3(1, height, 1);
                    column.Position = column.Position with { Y = height * 0.5f };
                    share.Position = share.Position with { Y = 0.8f * part + 0.075f };
                    share.Visible = t >= from;
                }
                Rise(summer, summerShare, 0.77f, 0.2);
                Rise(winter, winterShare, 0.23f, october);
            };
        });
        var grid = Stand(true, SolarBoards.Keep, _ => 0, table =>
        {
            House(table, HouseAt, t => new EnergyState(0.15f, 0, 0, 1, Ramp(t, keep, 0.25), 0, Ramp(t, keep, 0.25), 0.2f), out var show);
            return show;
        });
        return new(
            [(0, FaceExpression.Unsure, "Shrug"), (october, FaceExpression.Thinking, "Present"), (quarter, FaceExpression.Surprised, "Present"),
                (l[1].T, FaceExpression.Happy, "Present"), (keep, FaceExpression.Proud, "Present")],
            [new(0, Near, 0.18f, new Vector3(0.52f, 0f, -0.4f), halves), new(1, OnTable, 0.25f, Beside, grid)],
            [(0.2, "pop"), (october, "pop"), (quarter, "ping"), (keep, "ding")]);
    }

    private static Plan Size(IReadOnlyList<TimedLine> l)
    {
        double divide = l[0].At("Divide"), ten = l[2].T, francs = l[2].At("6,000");
        // the cells count up as the use is said, so the answer stays on the board before the next view
        double count = l[1].T, answered = l[1].At("hours");
        var rule = Stand(false, SolarBoards.Rule, t => t >= divide ? 1 : 0, null);
        var answer = Stand(false, SolarBoards.Answer, t => t >= answered ? 1 : 0, table =>
        {
            var cells = Enumerable.Range(0, 6).Select(i => Add(table, SolarMeshes.Battery(1f), new Vector3(-0.46f + i * 0.165f, 0f, 0.4f))).ToArray();
            return t =>
            {
                for (int i = 0; i < cells.Length; i++)
                {
                    // each drops onto the table and lands with a small bounce
                    PopTo(cells[i], t, count + i * 0.18, 0.22f);
                    cells[i].Position = cells[i].Position with { Y = 0.25f * (1f - Ramp(t, count + i * 0.18, 0.25)) };
                }
            };
        });
        var cost = Stand(false, SolarBoards.Cost, t => t >= francs ? 1 : 0, table =>
        {
            var battery = Add(table, SolarMeshes.Battery(0f), new Vector3(-0.28f, 0f, 0.2f));
            var coins = Enumerable.Range(0, 18).Select(i => Add(table, SolarProps.Coin(), new Vector3(0.08f + i / 6 * 0.12f, 0.019f + i % 6 * 0.037f, 0.34f))).ToArray();
            foreach (var coin in coins) coin.Rotation = new Vector3(Mathf.Pi / 2, 0, 0);
            return t =>
            {
                // a battery of ten to fifteen, bigger than the six of the rule
                battery.Scale = Vector3.One * (0.42f * Pop(t, ten - 0.1) + 0.16f * Pop(t, ten + 0.6));
                battery.Visible = t >= ten - 0.1;
                SolarMeshes.SetCharge(battery, Ramp(t, ten, 1.5));
                for (int i = 0; i < coins.Length; i++) PopTo(coins[i], t, francs + i * 0.07, 1.25f);
            };
        });
        return new(
            [(0, FaceExpression.Thinking, "Shrug"), (divide, FaceExpression.Focused, "Present"), (l[1].T, FaceExpression.Happy, "Present"),
                (answered, FaceExpression.Proud, "Fist pump"), (ten, FaceExpression.Happy, "Present"), (francs, FaceExpression.Shocked, "Shrug")],
            [new(0, AtBoard, 0.4f, ByBoard, rule), new(1, Near, 0.2f, Beside, answer), new(2, OnTable, 0.25f, Beside, cost)],
            [(divide, "pop"), .. Enumerable.Range(0, 6).Select(i => (count + i * 0.18 + 0.2, "pop")), (answered, "ping"), (ten, "pop"), (francs, "ding"), (francs + 0.6, "ding")]);
    }

    private static Plan Again(IReadOnlyList<TimedLine> l)
    {
        double night = l[0].At("night"), backup = l[0].At("ask"), which = l[1].T;
        var three = Stand(false, SolarBoards.Recap, t => t >= backup ? 3 : t >= night ? 2 : t >= 0.15 ? 1 : 0, table =>
        {
            var washer = new Node3D();
            washer.AddChild(WorkshopSet.Furniture(FurnitureType.WashingMachine, Vector3.Zero, 0.6f, 0.6f, 0.85f));
            var drum = Add(washer, SolarProps.Drum(), new Vector3(0, 0.38f, 0.352f));
            Add(table, washer, new Vector3(-0.4f, 0f, 0.2f));
            var battery = Add(table, SolarMeshes.Battery(1f), new Vector3(0f, 0f, 0.28f));
            var inverter = Add(table, SolarMeshes.Inverter(), new Vector3(0.38f, 0f, 0.24f));
            return t =>
            {
                drum.Rotation = new Vector3(0, 0, -(float)t * 5f);
                PopTo(washer, t, 0.15, 0.48f);
                PopTo(battery, t, night, 0.33f);
                PopTo(inverter, t, backup, 0.62f);
            };
        });
        return new(
            [(0, FaceExpression.Happy, "Present"), (night, FaceExpression.Excited, "Point up"), (backup, FaceExpression.Proud, "Clap"),
                (which, FaceExpression.Joy, "Wave")],
            [new(0, Recap, 0.3f, WorkshopSet.TableHost with { X = 0 }, three)],
            [(0.15, "pop"), (night, "pop"), (backup, "pop"), (which, "ding")]);
    }
}
