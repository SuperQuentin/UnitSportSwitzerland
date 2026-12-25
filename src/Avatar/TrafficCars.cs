using System;
using System.Linq;
using Godot;
using UnitSport.Player;
using UnitSport.Terrain.Format;

namespace UnitSport.Avatar;

/// <summary>The paints a traffic model is seen in: any car's, or a work vehicle's.</summary>
public enum TrafficPaints : byte { Everyday, Bright, Work }

/// <summary>
/// One of the player's vehicles as the AI traffic drives it (#2746): which, how common in each country, and its measures about the
/// middle of its wheelbase, taken from the vehicle's own data, so its box and its gaps fit what is drawn.
/// </summary>
/// <param name="Swiss">Its share of the cars on a Swiss road, out of the sum of the column; <paramref name="Ontario"/> on an Ontarian one.</param>
/// <param name="Rural">What its share is multiplied by on a small or country road.</param>
public sealed record TrafficModel(string Name, RideKind Kind, float Swiss, float Ontario, TrafficPaints Paints, float Rural = 1f)
{
    public CarSpec? Car { get; } = CarCatalog.For(Kind);
    public HeavySpec? Heavy { get; } = HeavyCatalog.For(Kind);

    public float Length => Car?.Body.Length ?? Heavy!.Sections[0].Length;
    public float Width => Car?.Body.Width ?? Heavy!.Sections[0].Width;
    public float Height => Car?.Body.Height ?? Heavy!.Sections[0].Height;
    /// <summary>Half the wheelbase (m).</summary>
    public float HalfBase => Car is { } c ? (c.FrontAxle + c.RearAxle) * 0.5f : (Heavy!.Sections[0].Axles[^1].At - Heavy.Sections[0].Axles[0].At) * 0.5f;
    /// <summary>From the middle of the wheelbase to the front bumper and to the rear one (m).</summary>
    public float Front => Car is { } c ? c.Body.Length * 0.5f : Heavy!.Sections[0].Axles[0].At + HalfBase;
    public float Back => Length - Front;
}

/// <summary>
/// The cars of the AI traffic (#2746): the player's own models (<see cref="CarCatalog"/>, the pickup and the G-Class of
/// <see cref="HeavyCatalog"/>), a mix by country and road, each with its paint. A car's look is one number, chosen where it is
/// simulated and sent as it is (<see cref="Net.TrafficWire"/>'s spawn), so every client draws the same car.
/// <para><b>Append-only</b>: the index in <see cref="Models"/> goes over the wire.</para>
/// </summary>
public static class TrafficCars
{
    public static readonly TrafficModel[] Models =
    {
        new("Yaris", (RideKind)34, 24f, 9f, TrafficPaints.Everyday),
        new("Prius II", (RideKind)35, 8f, 7f, TrafficPaints.Everyday),
        new("Prius III", (RideKind)37, 9f, 9f, TrafficPaints.Everyday),
        new("Civic EG", (RideKind)13, 9f, 6f, TrafficPaints.Everyday),
        new("Civic EK", (RideKind)23, 11f, 8f, TrafficPaints.Everyday),
        new("Impreza", (RideKind)10, 8f, 9f, TrafficPaints.Everyday, 1.8f),
        new("Lancer CE", (RideKind)19, 7f, 8f, TrafficPaints.Everyday),
        new("Lancer CT", (RideKind)21, 9f, 11f, TrafficPaints.Everyday),
        new("Integra", (RideKind)24, 3f, 3f, TrafficPaints.Everyday),
        new("Corolla coupe", (RideKind)17, 1.5f, 1f, TrafficPaints.Everyday),
        new("Silvia", (RideKind)14, 1.5f, 1f, TrafficPaints.Bright),
        new("Skyline", (RideKind)30, 1.5f, 1f, TrafficPaints.Bright),
        new("GT86", (RideKind)33, 1.5f, 1.5f, TrafficPaints.Bright),
        new("350Z", (RideKind)32, 1f, 1.5f, TrafficPaints.Bright),
        new("Roadster", (RideKind)29, 2f, 1f, TrafficPaints.Bright),
        new("MR2", (RideKind)25, 0.5f, 0.3f, TrafficPaints.Bright),
        new("RX-7", (RideKind)9, 0.4f, 0.3f, TrafficPaints.Bright),
        new("Supra", (RideKind)27, 0.4f, 0.4f, TrafficPaints.Bright),
        new("F-150", (RideKind)101, 0.3f, 19f, TrafficPaints.Work, 1.5f),
        new("G-Class", (RideKind)107, 1.7f, 1f, TrafficPaints.Work, 2.5f),
    };

    /// <summary>Paint colours in the proportions a car park has (mostly grey): the look's second byte.</summary>
    public static readonly Color[] Colours =
    {
        new(0.82f, 0.83f, 0.85f), new(0.55f, 0.57f, 0.6f), new(0.15f, 0.16f, 0.18f), new(0.92f, 0.92f, 0.9f),
        new(0.3f, 0.32f, 0.36f), new(0.62f, 0.1f, 0.1f), new(0.12f, 0.22f, 0.45f), new(0.7f, 0.66f, 0.55f),
        new(0.86f, 0.68f, 0.1f), new(0.16f, 0.3f, 0.2f),
    };

    private static readonly byte[] EverydayPaints = { 0, 0, 1, 1, 2, 2, 3, 3, 4, 5, 6, 7 };
    private static readonly byte[] BrightPaints = { 0, 2, 3, 5, 5, 6, 8 };
    private static readonly byte[] WorkPaints = { 1, 2, 3, 3, 4, 5, 9 };

    /// <summary>The paints a model comes in, the commoner ones more than once.</summary>
    public static byte[] PaintsOf(TrafficModel m) => m.Paints switch
    {
        TrafficPaints.Bright => BrightPaints, TrafficPaints.Work => WorkPaints, _ => EverydayPaints,
    };

    public static ushort Look(int model, int paint) => (ushort)(model | paint << 8);

    /// <summary>A look's model (an unknown one, from a newer server: the first).</summary>
    public static int ModelOf(ushort look) => (look & 0xFF) < Models.Length ? look & 0xFF : 0;
    public static int PaintOf(ushort look) => (look >> 8) < Colours.Length ? look >> 8 : 0;

    /// <summary>
    /// The look of a car met on a <paramref name="road"/> under <paramref name="rules"/>: <paramref name="roll"/> (0..1) picks the
    /// model by its share there, <paramref name="paint"/> (any number) one of its paints.
    /// </summary>
    public static ushort Pick(RulesProfileId rules, RoadClass road, double roll, int paint)
    {
        bool rural = road is not (RoadClass.Motorway or RoadClass.Expressway or RoadClass.Major or RoadClass.Ramp or RoadClass.Road);
        float sum = 0f;
        foreach (var m in Models) sum += Share(m, rules, rural);
        double left = roll * sum;
        int at = 0;
        for (int i = 0; i < Models.Length; i++)
        {
            at = i;
            left -= Share(Models[i], rules, rural);
            if (left < 0) break;
        }
        var paints = PaintsOf(Models[at]);
        return Look(at, paints[(int)((uint)paint % paints.Length)]);
    }

    private static float Share(TrafficModel m, RulesProfileId rules, bool rural) =>
        (rules == RulesProfileId.Ontario ? m.Ontario : m.Swiss) * (rural ? m.Rural : 1f);
}
