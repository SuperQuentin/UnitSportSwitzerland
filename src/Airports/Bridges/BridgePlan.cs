using Godot;

namespace UnitSport.Airports.Bridges;

// Plain C# (linked into the unit tests).

/// <summary>
/// The sizes every jet bridge is built and moved by (#424), metres. One set for the rule, the motion, the model and what one walks on.
/// Heights are of the floor one walks on; the corridor one walks in is <see cref="Walk"/> to either side all the way, so that no part
/// sliding into another ever has an edge that could catch somebody.
/// </summary>
public static class BridgeSize
{
    /// <summary>Half the corridor, wall to wall; its headroom.</summary>
    public const float Walk = 0.78f, Room = 2.3f;
    /// <summary>The round rooms at the tunnel's two ends: the wall's radius, and where the tunnel's floor begins (the chord the corridor cuts).</summary>
    public const float Drum = 1.9f, Hinge = 1.7f;
    /// <summary>From the cab's middle to its front edge; the flap before it, and how far its tip lies over the sill and under the floor.</summary>
    public const float Front = 2.4f, Flap = 0.35f, FlapOver = 0.2f, FlapDrop = 0.07f, AboveSill = 0.04f;
    /// <summary>The level piece at the gate's door, a flight's rise to its run with steps, and without.</summary>
    public const float Landing = 1.4f, Steps = 0.5f, Ramp = 0.1f;
    /// <summary>The highest rise taken without steps; the steepest the tunnel stands when docked.</summary>
    public const float RampRise = 0.45f, Slope = 0.1f;
    /// <summary>The rotunda's floor at least this far over the apron: what is under a tunnel's floor turns clear of the ground.</summary>
    public const float OverApron = 1;
    /// <summary>How far tunnels stay in one another, stretched out and pushed together.</summary>
    public const float Overlap = 1.2f, Left = 0.3f;
    /// <summary>How far the tunnel turns either way from the link's direction, and the cab from the tunnel's, radians.</summary>
    public const float Swing = 2.2f, CabSwing = 2.1f;
    /// <summary>Half the widest tunnel's outside; how far the cab backs off before it turns away.</summary>
    public const float Outside = 1.35f, BackOff = 1.3f;

    /// <summary>From the sill's outer edge to the cab's middle, straight out.</summary>
    public const float CabOut = Front + Flap - FlapOver;
}

/// <summary>An aircraft's front door in the building's frame: the middle of the sill's outer edge, the level way out, and its height.</summary>
public readonly record struct BridgeSill(Vector2 Edge, Vector2 Out, float Y);

/// <summary>
/// Where the parts stand: the tunnel's direction (<c>Turn.Facing</c>), the length from the rotunda's middle to the cab's, the cab's
/// floor and front; how far its flap is down, its hood out and its door open, 0..1.
/// </summary>
public readonly record struct BridgePose(float Yaw, float Length, float Y, float CabYaw, float Flap = 0, float Hood = 0, float Door = 0)
{
    public Vector2 Along => new(Terminal.PlanMath.Sin(Yaw), Terminal.PlanMath.Cos(Yaw));
}

/// <summary>
/// One gate's jet bridge: a fixed link from the gate's door (a landing, a flight, a level stretch), and the rotunda its tunnel turns
/// about. In the building's frame (<c>TerminalPlan.Frame</c>, y over the ground floor). Made by <see cref="BridgeRule"/>.
/// </summary>
public sealed record BridgePlan
{
    public required string Stand { get; init; }
    /// <summary>The gate and its door in the terminal's plan.</summary>
    public required int Gate { get; init; }
    public required int Door { get; init; }
    public required Vector2 DoorAt { get; init; }
    public required Vector2 DoorOut { get; init; }
    /// <summary>The gate's floor.</summary>
    public required float DoorY { get; init; }

    /// <summary>−1 or 1: the link turns that way along the wall behind its landing; 0: straight out.</summary>
    public required int Turn { get; init; }
    /// <summary>A link that turns: how far out its middle runs along the wall.</summary>
    public required float Off { get; init; }
    /// <summary>The flight's run and the level stretch behind it.</summary>
    public required float Run { get; init; }
    public required float Level { get; init; }

    /// <summary>The rotunda's middle and floor.</summary>
    public required Vector2 Rotunda { get; init; }
    public required float RotundaY { get; init; }
    /// <summary>The apron there, for what stands on it.</summary>
    public required float Ground { get; init; }

    /// <summary>How many tunnels slide in one another, and how long each is.</summary>
    public required int Tunnels { get; init; }
    public required float Tunnel { get; init; }

    /// <summary>Where it waits, and where it serves the largest usual aircraft of the stand.</summary>
    public required BridgePose Parked { get; init; }
    public required BridgeDock Usual { get; init; }

    /// <summary>The way the link leads into the rotunda.</summary>
    public Vector2 LinkOut => Turn == 0 ? DoorOut : new Vector2(-DoorOut.Y, DoorOut.X) * Turn;
    /// <summary>Where the flight begins: behind the landing, round the corner when there is one.</summary>
    public Vector2 FlightAt => Turn == 0 ? DoorAt + DoorOut * BridgeSize.Landing : DoorAt + DoorOut * Off + LinkOut * BridgeSize.Walk;
    public float Rise => RotundaY - DoorY;
    /// <summary>Only stairs from the gate down to the apron (<see cref="BridgeRule.Stairs"/>): the link and nothing behind it.</summary>
    public bool Ends => Tunnels == 0;
    public bool HasSteps => Rise is > BridgeSize.RampRise or < -BridgeSize.RampRise;

    public float Shortest => ShortestOf(Tunnel);
    public float Longest => LongestOf(Tunnels, Tunnel);
    internal static float ShortestOf(float tunnel) => 2 * BridgeSize.Hinge + tunnel + BridgeSize.Left;
    internal static float LongestOf(int n, float tunnel) => 2 * BridgeSize.Hinge + n * tunnel - (n - 1) * BridgeSize.Overlap;
}

/// <summary>A bridge at an aircraft's door: a little off it, where it comes straight in from, and at it.</summary>
public readonly record struct BridgeDock(BridgePose Off, BridgePose At);
