using UnitSport.Airports.Flights;
using static UnitSport.Airports.Flights.StandSize;

namespace UnitSport.Airports.Fleet;

// Plain C# (linked into the unit tests).

/// <summary>
/// The aircraft the game draws at airports (#2637), chosen by what the recorded weeks at YXU, GVA and ZRH fly. A type is a row: what each
/// number is and which documents they come from is in <c>docs/notes/world/airport-fleet.md</c>. Doors: L1, R1, L2, R2...
/// </summary>
internal static class FleetTable
{
    private static TypeDoor[] Pairs(params float[] fromNose)
    {
        var d = new TypeDoor[fromNose.Length * 2];
        for (int i = 0; i < d.Length; i++) d[i] = new(fromNose[i / 2], i % 2 == 0 ? 1 : -1);
        return d;
    }

    public static readonly AircraftType[] All =
    [
        // ---- propellers ----
        new()
        {
            Code = "SF34", Name = "Saab 340", Size = B, Length = 19.73f, Span = 21.44f, Height = 6.97f, Width = 2.31f, Depth = 2.31f,
            NoseGear = 1.99f, Wheelbase = 7.14f, Track = 6.71f, WheelRadius = 0.32f, Sill = 1.64f, Doors = [new(4.4f, 1), new(4.9f, -1)], DoorWidth = 0.69f, DoorHeight = 1.6f,
            Windows = (5.6f, 14.2f), WindowPitch = 0.76f, Window = (0.24f, 0.34f), FloorDrop = 0.12f,
            Mount = EngineMount.PropLowWing, Engines = [new(3.35f, 2.19f, 5.7f, 0.95f, 5.5f)], Propeller = 3.35f, Blades = 4,
            WingAt = 8.0f, RootChord = 2.9f, TipChord = 1.1f, Sweep = 4f, Dihedral = 7f, TailSpan = 9.25f,
        },
        new()
        {
            Code = "DH8D", Name = "Dash 8-400", Size = C, Length = 32.83f, Span = 28.42f, Height = 8.26f, Width = 2.69f, Depth = 2.69f,
            NoseGear = 1.81f, Wheelbase = 13.99f, Track = 8.80f, WheelRadius = 0.5f, Sill = 1.32f, SillAft = 1.56f, Doors = Pairs(4.95f, 21.88f), DoorWidth = 0.74f, DoorHeight = 1.65f,
            WindowPitch = 0.79f, Window = (0.26f, 0.38f), FloorDrop = 0.15f,
            Mount = EngineMount.PropHighWing, Engines = [new(4.40f, 3.14f, 11.22f, 1.25f, 6.6f)], Propeller = 4.11f, Blades = 6,
            WingAt = 13.3f, RootChord = 3.1f, TipChord = 1.6f, Sweep = 3f, Dihedral = 2.5f, TailSpan = 9.27f, TTail = true, TailOverhang = 1.1f,
        },
        // ---- regional jets ----
        new()
        {
            Code = "CRJ2", Name = "CRJ200", Size = B, Length = 26.77f, Span = 21.23f, Height = 6.26f, Width = 2.69f, Depth = 2.69f,
            NoseGear = 2.06f, Wheelbase = 11.40f, Track = 3.14f, WheelRadius = 0.37f, Sill = 1.63f, Doors = [new(4.70f, 1), new(4.7f, -1)], DoorWidth = 0.91f, DoorHeight = 1.78f,
            Windows = (6.0f, 16.0f), WindowPitch = 0.79f, Window = (0.26f, 0.38f), FloorDrop = 0.15f,
            Mount = EngineMount.Tail, Engines = [new(2.22f, 2.1f, 17.0f, 1.45f, 3.83f)],
            WingAt = 10.6f, RootChord = 4.4f, TipChord = 1.25f, Sweep = 28f, Dihedral = 3f, Tip = WingTip.Winglet, TipHeight = 1.1f, TailSpan = 6.20f, TTail = true, TailOverhang = 1.9f,
        },
        new()
        {
            Code = "CRJ9", Name = "CRJ900", Size = C, Length = 36.24f, Span = 24.85f, Height = 7.35f, Width = 2.69f, Depth = 2.69f,
            NoseGear = 2.24f, Wheelbase = 17.30f, Track = 4.07f, WheelRadius = 0.46f, Sill = 1.73f, Doors = [new(4.68f, 1), new(4.78f, -1)], DoorWidth = 0.91f, DoorHeight = 1.78f,
            Windows = (6.0f, 24.6f), WindowPitch = 0.79f, Window = (0.26f, 0.38f), FloorDrop = 0.15f,
            Mount = EngineMount.Tail, Engines = [new(2.29f, 2.5f, 25.51f, 1.55f, 3.90f)],
            WingAt = 16.2f, RootChord = 5.0f, TipChord = 1.25f, Sweep = 28f, Dihedral = 3f, Tip = WingTip.Winglet, TipHeight = 1.2f, TailSpan = 8.54f, TTail = true, TailOverhang = 2.0f,
        },
        new()
        {
            Code = "E75S", Name = "Embraer 175", Size = C, Length = 31.68f, Span = 28.65f, Height = 9.86f, Width = 3.01f, Depth = 3.35f,
            NoseGear = 4.13f, Wheelbase = 11.40f, Track = 5.20f, WheelRadius = 0.5f, Sill = 2.50f,
            Doors = [new(5.14f, 1), new(4.65f, -1), new(23.42f, 1), new(23.42f, -1)], DoorWidth = 0.81f, DoorHeight = 1.85f, WindowPitch = 0.79f, Window = (0.29f, 0.42f),
            Mount = EngineMount.UnderWing, Engines = [new(4.02f, 0.48f, 10.58f, 1.6f, 3.9f)],
            WingAt = 12.9f, RootChord = 5.0f, TipChord = 1.4f, Sweep = 27f, Tip = WingTip.Winglet, TipHeight = 1.7f, TailSpan = 10.0f,
            Walkable = true, Abreast = (2, 2),
        },
        new()
        {
            // the 195s stand 0.37 m nose down; drawn level, at the middle of the two sills, because one walks in them
            Code = "E195", Name = "Embraer 195", Size = C, Length = 38.67f, Span = 28.72f, Height = 10.55f, Width = 3.01f, Depth = 3.35f,
            NoseGear = 4.13f, Wheelbase = 14.64f, Track = 5.94f, WheelRadius = 0.52f, Sill = 2.815f,
            Doors = [new(5.14f, 1), new(4.65f, -1), new(30.40f, 1), new(30.40f, -1)], DoorWidth = 0.81f, DoorHeight = 1.85f, WindowPitch = 0.79f, Window = (0.29f, 0.42f),
            Mount = EngineMount.UnderWing, Engines = [new(4.52f, 0.5f, 12.9f, 1.95f, 4.1f)],
            WingAt = 15.1f, RootChord = 5.6f, TipChord = 1.4f, Sweep = 27f, Tip = WingTip.Winglet, TipHeight = 1.7f, TailSpan = 12.09f,
            Walkable = true, Abreast = (2, 2),
        },
        new()
        {
            Code = "E295", Name = "Embraer 195-E2", Size = C, Length = 41.60f, Span = 35.12f, Height = 10.55f, Width = 3.01f, Depth = 3.35f,
            NoseGear = 4.55f, Wheelbase = 15.71f, Track = 6.73f, WheelRadius = 0.52f, Sill = 2.815f,
            Doors = [new(5.14f, 1), new(4.65f, -1), new(33.26f, 1), new(33.26f, -1)], DoorWidth = 0.81f, DoorHeight = 1.85f, WindowPitch = 0.79f, Window = (0.29f, 0.42f),
            Mount = EngineMount.UnderWing, Engines = [new(5.0f, 0.46f, 13.7f, 2.2f, 4.3f)],
            WingAt = 16.4f, RootChord = 5.9f, TipChord = 1.1f, Sweep = 28f, TailSpan = 10.0f,
            Walkable = true, Abreast = (2, 2),
        },
        // ---- single aisle ----
        new()
        {
            // stands 0.18 m nose down, drawn level like all one walks in
            Code = "BCS3", Name = "Airbus A220-300", Size = C, Length = 38.69f, Span = 35.00f, Height = 11.65f, Width = 3.51f, Depth = 3.72f,
            NoseGear = 3.40f, Wheelbase = 15.23f, Track = 6.73f, WheelRadius = 0.53f, Sill = 3.23f, Doors = Pairs(5.23f, 29.85f), DoorWidth = 0.80f, DoorHeight = 1.88f,
            WindowPitch = 0.533f, Window = (0.28f, 0.41f),
            Mount = EngineMount.UnderWing, Engines = [new(5.44f, 0.62f, 12.17f, 2.3f, 4.1f)],
            WingAt = 14.1f, RootChord = 6.6f, TipChord = 1.4f, Sweep = 28f, Tip = WingTip.Winglet, TipHeight = 1.3f, TailSpan = 12.26f,
            Walkable = true, Abreast = (2, 3),
        },
        new()
        {
            // stands 0.20 m nose down, drawn level
            Code = "A319", Name = "Airbus A319", Size = C, Length = 33.84f, Span = 35.80f, Height = 12.0f, Width = 3.95f, Depth = 4.14f,
            NoseGear = 5.07f, Wheelbase = 11.04f, Track = 7.59f, Sill = 3.53f, Doors = Pairs(5.04f, 25.81f),
            Mount = EngineMount.UnderWing, Engines = [new(5.75f, 0.70f, 9.59f, 2.1f, 4.2f)],
            WingAt = 12.0f, RootChord = 7.2f, TipChord = 1.5f, Sweep = 27f, Tip = WingTip.Winglet, TipHeight = 2.4f, TailSpan = 12.45f, Walkable = true,
        },
        new()
        {
            // the same aircraft as the one players fly (A320Layout), to its numbers
            Code = "A320", Name = "Airbus A320", Size = C, Length = 37.57f, Span = 35.80f, Height = 11.76f, Width = 3.95f, Depth = 4.14f,
            NoseGear = 4.96f, Wheelbase = 12.64f, Track = 7.59f, Sill = 3.30f, Doors = Pairs(4.40f, 29.20f),
            Mount = EngineMount.UnderWing, Engines = [new(5.75f, 0.57f, 9.9f, 2.1f, 4.5f)],
            WingAt = 12.4f, RootChord = 7.2f, TipChord = 1.5f, Sweep = 27.2f, Tip = WingTip.Winglet, TipHeight = 2.4f, TailSpan = 12.44f, Walkable = true,
        },
        new()
        {
            // stands 0.19 m nose down, drawn level; its two middle pairs of doors stay shut
            Code = "A321", Name = "Airbus A321", Size = C, Length = 44.51f, Span = 35.80f, Height = 12.0f, Width = 3.95f, Depth = 4.14f,
            NoseGear = 5.07f, Wheelbase = 16.90f, Track = 7.59f, Sill = 3.545f, Doors = Pairs(5.02f, 36.58f), Exits = [13.84f, 24.79f],
            Mount = EngineMount.UnderWing, Engines = [new(5.75f, 0.52f, 15.40f, 2.4f, 4.5f)],
            WingAt = 17.85f, RootChord = 7.2f, TipChord = 1.5f, Sweep = 27f, Tip = WingTip.Winglet, TipHeight = 2.4f, TailSpan = 12.45f, Walkable = true,
        },
        new()
        {
            // stands 0.38 m nose down; drawn level, at the middle of its two sills, because one walks in it
            Code = "B738", Name = "Boeing 737-800", Size = C, Length = 39.47f, Span = 35.79f, Height = 12.5f, Width = 3.76f, Depth = 4.02f,
            NoseGear = 4.09f, Wheelbase = 15.60f, Track = 5.72f, Sill = 2.86f, Doors = [new(5.03f, 1), new(4.76f, -1), new(31.88f, 1), new(31.88f, -1)], DoorWidth = 0.82f, DoorHeight = 1.83f,
            Mount = EngineMount.UnderWing, Engines = [new(4.83f, 0.52f, 13.36f, 2.1f, 4.1f) { Flat = 0.1f }],
            WingAt = 15.35f, RootChord = 7.0f, TipChord = 1.5f, Sweep = 28f, Dihedral = 6f, Tip = WingTip.Winglet, TipHeight = 2.5f, TailSpan = 14.35f, Walkable = true,
        },
        // ---- wide bodies ----
        new()
        {
            Code = "B763", Name = "Boeing 767-300ER", Size = D, Length = 54.94f, Span = 47.57f, Height = 15.7f, Width = 5.03f, Depth = 5.41f,
            NoseGear = 4.55f, Wheelbase = 22.76f, Track = 9.30f, Wheels = 4, WheelRadius = 0.58f, Sill = 4.32f, SillAft = 4.19f, FloorDrop = 0.11f, Doors = Pairs(5.70f, 15.96f, 42.55f),
            DoorWidth = 1.07f, DoorHeight = 1.88f, Mount = EngineMount.UnderWing, Engines = [new(7.92f, 0.84f, 18.6f, 2.75f, 5.0f)],
            WingAt = 19.5f, RootChord = 10.5f, TipChord = 2.3f, Sweep = 34f, Dihedral = 6f, TailSpan = 18.62f,
        },
        new()
        {
            // the aft sill 4 cm under the document's 5.59 m: the airport's stairs end there
            Code = "A333", Name = "Airbus A330-300", Size = E, Length = 63.67f, Span = 60.30f, Height = 16.95f, Width = 5.64f, Depth = 5.64f,
            NoseGear = 6.67f, Wheelbase = 25.38f, Track = 10.68f, Wheels = 4, WheelRadius = 0.69f, Sill = 4.48f, SillAft = 5.55f, FloorDrop = 0.11f, Doors = Pairs(5.85f, 17.74f, 35.96f, 50.96f),
            DoorWidth = 1.07f, DoorHeight = 1.93f, Mount = EngineMount.UnderWing, Engines = [new(9.37f, 0.80f, 21.28f, 3.0f, 6.0f)],
            WingAt = 22.6f, RootChord = 12.0f, TipChord = 2.6f, Sweep = 32f, Dihedral = 6f, Tip = WingTip.Winglet, TipHeight = 1.7f, TailSpan = 19.40f,
        },
        new()
        {
            Code = "A343", Name = "Airbus A340-300", Size = E, Length = 63.66f, Span = 60.30f, Height = 16.85f, Width = 5.64f, Depth = 5.64f,
            NoseGear = 6.67f, Wheelbase = 25.38f, Track = 10.68f, Wheels = 4, BellyWheels = 2, WheelRadius = 0.69f, Sill = 4.53f, SillAft = 5.53f, FloorDrop = 0.11f, Doors = Pairs(5.85f, 17.74f, 35.96f, 50.96f),
            DoorWidth = 1.07f, DoorHeight = 1.93f, Mount = EngineMount.UnderWing, Engines = [new(9.37f, 1.33f, 22.39f, 2.4f, 4.8f), new(19.27f, 2.47f, 28.96f, 2.4f, 4.8f)],
            WingAt = 22.6f, RootChord = 12.0f, TipChord = 2.6f, Sweep = 32f, Dihedral = 6f, Tip = WingTip.Winglet, TipHeight = 1.7f, TailSpan = 19.40f,
        },
        new()
        {
            Code = "A359", Name = "Airbus A350-900", Size = E, Length = 66.80f, Span = 64.75f, Height = 17.3f, Width = 5.96f, Depth = 6.09f,
            NoseGear = 4.63f, Wheelbase = 28.66f, Track = 10.60f, Wheels = 4, WheelRadius = 0.69f, Sill = 5.20f, SillAft = 5.35f, FloorDrop = 0.11f, Doors = Pairs(6.82f, 18.86f, 37.93f, 52.55f),
            DoorWidth = 1.07f, DoorHeight = 1.93f, Window = (0.29f, 0.43f), Mount = EngineMount.UnderWing, Engines = [new(10.50f, 0.85f, 21.97f, 3.7f, 6.6f)],
            WingAt = 23.2f, RootChord = 13.5f, TipChord = 2.0f, Sweep = 34f, Dihedral = 6f, WingUp = 0.3f, Tip = WingTip.Winglet, TipHeight = 2.2f, TailSpan = 18.79f,
        },
        new()
        {
            Code = "B77W", Name = "Boeing 777-300ER", Size = E, Length = 73.86f, Span = 64.80f, Height = 18.55f, Width = 6.20f, Depth = 6.20f,
            NoseGear = 5.89f, Wheelbase = 31.22f, Track = 10.97f, Wheels = 6, WheelRadius = 0.67f, Sill = 4.97f, SillAft = 5.43f, FloorDrop = 0.11f, Doors = Pairs(6.74f, 17.07f, 32.92f, 46.46f, 59.67f),
            DoorWidth = 1.07f, DoorHeight = 1.88f, Mount = EngineMount.UnderWing, Engines = [new(9.61f, 0.86f, 25.76f, 3.9f, 6.8f)],
            WingAt = 27.5f, RootChord = 13.3f, TipChord = 1.9f, Sweep = 34f, Dihedral = 6f, WingUp = 0.4f, TailSpan = 21.53f,
        },
        new()
        {
            Code = "A388", Name = "Airbus A380-800", Size = F, Length = 72.73f, Span = 79.75f, Height = 24.2f, Width = 7.14f, Depth = 8.41f,
            NoseGear = 4.97f, Wheelbase = 28.61f, Track = 12.46f, Wheels = 4, BellyWheels = 6, WheelRadius = 0.7f, Sill = 5.23f, SillAft = 5.29f, FloorDrop = 0.107f, UpperDeck = 2.72f,
            Doors = Pairs(6.32f, 16.50f, 32.68f, 44.74f, 53.63f), DoorWidth = 1.07f, DoorHeight = 1.90f, Window = (0.28f, 0.42f),
            Mount = EngineMount.UnderWing, Engines = [new(14.80f, 1.17f, 22.23f, 3.6f, 6.2f), new(25.70f, 2.08f, 29.94f, 3.6f, 6.2f)],
            WingAt = 19.9f, RootChord = 17.7f, TipChord = 3.6f, Sweep = 36f, Dihedral = 6f, WingUp = 0.8f, TailSpan = 30.37f,
        },
    ];
}
