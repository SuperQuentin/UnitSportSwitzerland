using System;
using System.Collections.Generic;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>What drives about on an apron to serve an aircraft (#2818).</summary>
public enum RampVehicle : byte { Tug, Gpu, BeltLoader, ContainerLoader, BagTrain, ContainerTrain, Catering, Dispenser, Refueller, Water, Lavatory, CrewVan,
    // the airport's own (#2818, part 2): they serve no stand but the whole of it
    Bus, FireEngine, FollowMe, BirdCar, Deicer, Plough,
    /// <summary>The security car (#3264): the server drives it.</summary>
    SecurityCar }

/// <summary>
/// A vehicle's size and the way it drives, metres and m/s. Its place is always its rear axle's middle on the ground. Where the
/// numbers come from: <c>docs/notes/world/airport-ramp.md</c>.
/// </summary>
/// <param name="Rear">From the rear axle to the rear end.</param>
/// <param name="Height">Driving, its lift down.</param>
/// <param name="Turn">The tightest circle its rear axle's middle drives.</param>
/// <param name="Carts">What it pulls: how many, how long each is with its bar, how long and wide its box is.</param>
public sealed record RampSize(RampVehicle Kind, float Length, float Width, float Height, float Rear, float Turn, float Speed,
    int Carts = 0, float Pitch = 0, float CartLength = 0, float CartWidth = 0)
{
    public float Front => Length - Rear;
    /// <summary>From the rear axle back to the middle of a cart; to the end of the last.</summary>
    public float CartAt(int i) => Rear + (i + 0.5f) * Pitch;
    public float Tail => Rear + Carts * Pitch;
    public float WidthMost => MathF.Max(Width, CartWidth);
}

public static class RampKit
{
    private static readonly Dictionary<RampVehicle, RampSize> All = new()
    {
        // measured in the A320 manual's ramp drawing
        [RampVehicle.Tug] = new(RampVehicle.Tug, 7.6f, 2.6f, 1.75f, 1.9f, 6.5f, 5f),
        [RampVehicle.Gpu] = new(RampVehicle.Gpu, 5.7f, 2.2f, 2.4f, 1.3f, 5.5f, 6f),
        [RampVehicle.BagTrain] = new(RampVehicle.BagTrain, 3.0f, 1.6f, 1.9f, 0.7f, 4f, 6f, 3, 3.2f, 2.5f, 1.5f),
        // makers' figures
        [RampVehicle.BeltLoader] = new(RampVehicle.BeltLoader, 8.2f, 2.06f, 1.3f, 2.4f, 5.5f, 5f),
        [RampVehicle.Catering] = new(RampVehicle.Catering, 9.0f, 2.55f, 3.8f, 2.4f, 7f, 6f),
        [RampVehicle.Dispenser] = new(RampVehicle.Dispenser, 7.9f, 2.5f, 2.3f, 2.2f, 6.5f, 6f),
        [RampVehicle.Water] = new(RampVehicle.Water, 6.86f, 2.21f, 2.54f, 1.6f, 6f, 6f),
        [RampVehicle.Lavatory] = new(RampVehicle.Lavatory, 6.86f, 2.21f, 2.54f, 1.6f, 6f, 6f),
        // by rule: a deck for a 3.18 m pallet, a dolly for one LD3 (2.01 x 1.53 x 1.63 m), a rigid three-axle tanker, a panel van
        [RampVehicle.ContainerLoader] = new(RampVehicle.ContainerLoader, 8.4f, 3.7f, 2.9f, 2.0f, 6f, 3.5f),
        [RampVehicle.ContainerTrain] = new(RampVehicle.ContainerTrain, 3.0f, 1.6f, 1.9f, 0.7f, 4f, 6f, 4, 3.3f, 2.5f, 1.75f),
        [RampVehicle.Refueller] = new(RampVehicle.Refueller, 9.6f, 2.5f, 3.2f, 2.6f, 8f, 6f),
        [RampVehicle.CrewVan] = new(RampVehicle.CrewVan, 5.4f, 2.0f, 2.4f, 1.1f, 5.5f, 7f),
        // published figures: an apron bus for 110, a three-axle airport fire engine (120 km/h)
        [RampVehicle.Bus] = new(RampVehicle.Bus, 13.8f, 3.0f, 3.1f, 3.2f, 9f, 8.3f),
        [RampVehicle.FireEngine] = new(RampVehicle.FireEngine, 11.8f, 3.0f, 3.75f, 2.9f, 10f, 33f),
        // by rule: a pick-up, a tanker with a boom, a lorry with a 6.4 m plough (4.6 m across when it stands askew) and a brush behind its cab
        [RampVehicle.FollowMe] = new(RampVehicle.FollowMe, 5.2f, 1.9f, 2.2f, 1.2f, 5.5f, 14f),
        [RampVehicle.BirdCar] = new(RampVehicle.BirdCar, 5.2f, 1.9f, 2.2f, 1.2f, 5.5f, 17f),
        [RampVehicle.SecurityCar] = new(RampVehicle.SecurityCar, 5.2f, 1.9f, 2.2f, 1.2f, 5.5f, 22f),
        [RampVehicle.Deicer] = new(RampVehicle.Deicer, 9.4f, 2.5f, 3.9f, 2.5f, 7.5f, 6f),
        [RampVehicle.Plough] = new(RampVehicle.Plough, 11.4f, 5.6f, 3.5f, 2.8f, 10f, 11f),
    };

    public static RampSize Of(RampVehicle v) => All[v];
}
