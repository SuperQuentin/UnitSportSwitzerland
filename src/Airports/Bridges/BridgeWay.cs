using System.Collections.Generic;
using Godot;

namespace UnitSport.Airports.Bridges;

// Plain C# (linked into the unit tests).

/// <summary>The way on foot through a bridge as it stands, for who walks by itself: from the gate's door to the aircraft's.</summary>
public static class BridgeWay
{
    /// <summary>Points on its floors, in the building's frame, from half a metre outside the wall to the flap.</summary>
    public static List<Vector3> Points(BridgePlan p, in BridgePose at)
    {
        var way = p.LinkOut;
        var l = new List<Vector3> { BridgeParts.At(p.DoorAt + p.DoorOut * 0.5f, p.DoorY) };
        if (p.Turn != 0) l.Add(BridgeParts.At(p.DoorAt + p.DoorOut * p.Off, p.DoorY));
        l.Add(BridgeParts.At(p.FlightAt, p.DoorY));
        l.Add(BridgeParts.At(p.FlightAt + way * p.Run, p.RotundaY));
        l.Add(BridgeParts.At(p.Rotunda, p.RotundaY));
        l.Add(BridgeParts.At(p.Rotunda + at.Along * BridgeSize.Hinge, p.RotundaY));
        l.Add(BridgeParts.At(BridgeParts.CabAt(p, at) - at.Along * BridgeSize.Hinge, at.Y));
        var cab = BridgeParts.Cab(p, at);
        l.Add(cab.Origin);
        l.Add(cab * new Vector3(0, 0, BridgeSize.Front));
        return l;
    }
}
