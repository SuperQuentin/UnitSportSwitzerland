using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// The mobile airstairs truck (#417): a low forward-control cab on a short chassis, the stair flight
/// running up from the ground behind it to a platform over the cab, raised to a door's sill. One set
/// of numbers for the drawn model, its hull and the walkable deck. AUTHORED frame like every avatar
/// mesh: +Z forward, +X the left side, origin on the ground in the middle of the wheelbase. Metres,
/// after the common self-propelled stairs (TLD/Mallaghan class: 2.4-5.6 m platform, ~9 m long).
/// </summary>
public static class AirstairsLayout
{
    /// <summary>Chassis: rear end, front bumper, half width; frame rails between these heights.</summary>
    public const float ChassisRear = -4.4f, Bumper = 3.4f, HalfWidth = 1.15f, FrameLow = 0.55f, FrameTop = 0.85f;
    /// <summary>Wheels: radius, width, axles, half track. The front axle is under the cab's back (forward control).</summary>
    public const float WheelRadius = 0.45f, TyreWidth = 0.3f, FrontAxle = 1.35f, RearAxle = -2.4f, Track = 0.92f;
    public const float Wheelbase = FrontAxle - RearAxle;
    /// <summary>
    /// The cab, hollow (#417 review): from its back wall to the bumper, its floor, roof and windows.
    /// Low enough for the platform to pass over it (<see cref="MinHeight"/> − the slab), so the floor
    /// sits low, ahead of the front axle.
    /// </summary>
    public const float CabRear = 1.8f, CabTop = 2.2f, CabFloor = 0.7f, CabWall = 0.06f, WinLow = 1.38f, WinHigh = 2.04f;

    /// <summary>The platform: from the flight's top to its front edge; its half width; its slab.</summary>
    public const float PlatformRear = 2.0f, PlatformFront = 4.0f, PlatformHalfWidth = 0.75f, PlatformThick = 0.15f;
    /// <summary>
    /// The bridge plate in front of the platform, sloping down onto a sill: its lip and how far it
    /// drops. Docked, the lip lies <see cref="SillOverlap"/> inside the sill's outer edge, and the
    /// platform <see cref="DockAbove"/> over the sill: the plate's slope then crosses the sill's top
    /// just inside its edge, so neither way has a lip to stop the walk (the walk has no step-up).
    /// </summary>
    public const float LipZ = 4.35f, PlateDrop = 0.07f, SillOverlap = 0.2f, DockAbove = 0.04f;
    /// <summary>The flight: its foot on the ground behind the chassis, its inner half width, the rails' height.</summary>
    public const float FootZ = -4.7f, FlightHalfWidth = 0.6f, RailX = 0.66f, RailHeight = 1.0f;
    /// <summary>The ramp's slab, under its walking face.</summary>
    public const float RampThick = 0.1f;
    /// <summary>The platform's range (its underside clears the cab), and where it rides when driven.</summary>
    public const float MinHeight = 2.4f, MaxHeight = 5.6f, TravelHeight = 2.5f;
    /// <summary>Lift columns either side of the cab, outside its walls.</summary>
    public const float ColumnZ = 2.1f, ColumnX = 1.24f;
    /// <summary>The canopy over the platform: its underside over the platform floor.</summary>
    public const float CanopyOver = 2.2f;

    /// <summary>The cab's door (left, a left-hand-drive cab), where E gets in.</summary>
    public static readonly Vector3 CabDoor = new(HalfWidth + 0.15f, 0f, 2.5f);

    public static float Clamp(float h) => Mathf.Clamp(h, MinHeight, MaxHeight);

    /// <summary>
    /// The walking surface at authored station <paramref name="z"/> with the platform at
    /// <paramref name="h"/>: the flight's ramp behind the platform, the platform over it. What a
    /// walker standing there rises or sinks by when the platform moves.
    /// </summary>
    public static float FloorAt(float h, float z)
    {
        h = Clamp(h);
        if (z >= PlatformRear) return h;
        float t = Mathf.Clamp((z - FootZ) / (PlatformRear - FootZ), 0f, 1f);
        return -0.04f + (h + 0.04f) * t;
    }
}
