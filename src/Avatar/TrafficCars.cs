using System;
using System.Linq;
using Godot;
using UnitSport.Player;
using UnitSport.Terrain.Format;

namespace UnitSport.Avatar;

/// <summary>The paints a traffic model is seen in: any car's, or a work vehicle's.</summary>
public enum TrafficPaints : byte { Everyday, Bright, Work }

/// <summary>
/// One of the player's vehicles as the AI traffic drives it (#2746): which, how common in each country (its sizes: TrafficModel.cs).
/// </summary>
/// <param name="Swiss">Its share of the cars on a Swiss road, out of the sum of the column; <paramref name="Ontario"/> on an Ontarian one.</param>
/// <param name="Rural">What its share is multiplied by on a small or country road.</param>
public sealed partial record TrafficModel(string Name, RideKind Kind, float Swiss, float Ontario, TrafficPaints Paints, float Rural = 1f);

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
        new(0.17f, 0.33f, 0.31f), new(0.62f, 0.1f, 0.1f), new(0.12f, 0.22f, 0.45f), new(0.7f, 0.66f, 0.55f),
        new(0.86f, 0.68f, 0.1f), new(0.16f, 0.3f, 0.2f),
    };

    // (#3546) each model's paints by weight, the Swiss mix: about half silver, grey, black or white (Colours 0-3), the rest colours.
    // The list of 12 was three quarters grey, black or white (index 4 a dark grey too), and a queue all white or silver. Index 4 is a
    // dark green now; still eight paints a model, so no more meshes (a paint is baked into a look's vertices)
    private static readonly (byte Paint, float Weight)[] EverydayMix =
        { (0, 14f), (1, 12f), (2, 13f), (3, 11f), (4, 12f), (5, 14f), (6, 16f), (7, 8f) };
    private static readonly (byte Paint, float Weight)[] BrightMix = { (0, 1f), (2, 1f), (3, 1f), (5, 2f), (6, 1f), (8, 1f) };
    private static readonly (byte Paint, float Weight)[] WorkMix = { (1, 2f), (2, 1f), (3, 2f), (5, 1f), (9, 1f) };
    private static readonly byte[] EverydayPaints = EverydayMix.Select(p => p.Paint).ToArray();
    private static readonly byte[] BrightPaints = BrightMix.Select(p => p.Paint).ToArray();
    private static readonly byte[] WorkPaints = WorkMix.Select(p => p.Paint).ToArray();

    /// <summary>(#3546) The paints of the Swiss mix's grey, silver, black and white.</summary>
    public static bool Neutral(int paint) => paint <= 3;

    /// <summary>A model's paints with their weights.</summary>
    public static (byte Paint, float Weight)[] MixOf(TrafficModel m) => m.Paints switch
    {
        TrafficPaints.Bright => BrightMix, TrafficPaints.Work => WorkMix, _ => EverydayMix,
    };

    /// <summary>The paints a model comes in, each once (<see cref="MixOf"/> for how often).</summary>
    public static byte[] PaintsOf(TrafficModel m) => m.Paints switch
    {
        TrafficPaints.Bright => BrightPaints, TrafficPaints.Work => WorkPaints, _ => EverydayPaints,
    };

    /// <summary>
    /// A look: the model in the low byte, the paint in the next four bits, and (#3546) which of the model's <see cref="Drivers"/>
    /// is at the wheel in the top two, so every peer draws the driver the server chose.
    /// </summary>
    public static ushort Look(int model, int paint, int driver = 0) => (ushort)(model | (paint & 0xF) << 8 | (driver & 3) << 12);

    /// <summary>A look's model (an unknown one, from a newer server: the first).</summary>
    public static int ModelOf(ushort look) => (look & 0xFF) < Models.Length ? look & 0xFF : 0;
    public static int PaintOf(ushort look) => (look >> 8 & 0xF) < Colours.Length ? look >> 8 & 0xF : 0;

    /// <summary>(#3546) Which of its model's drivers a look has.</summary>
    public static int DriverOf(ushort look) => look >> 12 & 3;

    /// <summary>The model and paint without the driver: what the car's meshes are made for.</summary>
    public static ushort Body(ushort look) => Look(ModelOf(look), PaintOf(look));

    /// <summary>
    /// (#3546) The drivers a model has: each a person of its own among <see cref="StreetPeople.Adults"/> (they were 4 of 8 people a
    /// model, so two cars in a row had one driver in four), a pair of meshes each, as many as before.
    /// </summary>
    public const int Drivers = 4;

    /// <summary>The street person at the wheel of <paramref name="model"/> with driver <paramref name="driver"/>.</summary>
    public static int PersonOf(int model, int driver) => (model * Drivers + (driver & 3)) * 7 % People;

    /// <summary>The street adults there are (<see cref="StreetPeople.Adults"/> is this), here so the plain tests have it.</summary>
    public const int People = 40;

    /// <summary>
    /// The look of a car met on a <paramref name="road"/> under <paramref name="rules"/>: <paramref name="roll"/> (0..1) picks the
    /// model by its share there, <paramref name="paint"/> (any number) one of its paints.
    /// </summary>
    public static ushort Pick(RulesProfileId rules, RoadClass road, double roll, int paint) => Pick(rules, road, roll, paint, default);

    /// <summary>
    /// As above, never one of <paramref name="avoid"/> (#3546: the looks of the cars it will stand with in a queue): the next paint
    /// of its model's mix instead, and if every paint is taken the next model.
    /// </summary>
    public static ushort Pick(RulesProfileId rules, RoadClass road, double roll, int paint, ReadOnlySpan<ushort> avoid)
    {
        ushort first = PickOne(rules, road, roll, paint);
        int start = (int)((uint)paint >> 16 & 3);
        if (avoid.IsEmpty) return Look(ModelOf(first), PaintOf(first), start);
        if (Free(first, start, avoid) is { } look) return look;
        // the next paint of its model's mix, then the next model's, till a body and a driver no neighbour has
        for (int m = 0; m < Models.Length; m++)
        {
            int model = (ModelOf(first) + m) % Models.Length;
            var mix = MixOf(Models[model]);
            int from = Math.Max(0, Array.FindIndex(mix, p => p.Paint == PaintOf(first)));
            for (int k = 1; k <= mix.Length; k++)
                if (Free(Look(model, mix[(from + k) % mix.Length].Paint), start, avoid) is { } other) return other;
        }
        return Look(ModelOf(first), PaintOf(first), start);
    }

    /// <summary>This body with the first driver from <paramref name="start"/> whose person no neighbour has; null when the body is taken or no driver is free.</summary>
    private static ushort? Free(ushort body, int start, ReadOnlySpan<ushort> avoid)
    {
        if (Taken(body, avoid)) return null;
        for (int k = 0; k < Drivers; k++)
        {
            int driver = (start + k) & 3, person = PersonOf(ModelOf(body), driver);
            bool seen = false;
            foreach (var a in avoid) seen |= PersonOf(ModelOf(a), DriverOf(a)) == person;
            if (!seen) return Look(ModelOf(body), PaintOf(body), driver);
        }
        return null;
    }

    /// <summary>Whether one of <paramref name="avoid"/> has this model in this paint.</summary>
    private static bool Taken(ushort body, ReadOnlySpan<ushort> avoid)
    {
        foreach (var a in avoid) if (Body(a) == body) return true;
        return false;
    }

    private static ushort PickOne(RulesProfileId rules, RoadClass road, double roll, int paint)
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
        // the paint by weight: the number taken as a roll over the mix
        var mix = MixOf(Models[at]);
        float total = 0f;
        foreach (var p in mix) total += p.Weight;
        float pick = (uint)paint % 65536u / 65536f * total;
        foreach (var p in mix)
            if ((pick -= p.Weight) < 0f) return Look(at, p.Paint);
        return Look(at, mix[^1].Paint);
    }

    private static float Share(TrafficModel m, RulesProfileId rules, bool rural) =>
        (rules == RulesProfileId.Ontario ? m.Ontario : m.Swiss) * (rural ? m.Rural : 1f);
}
