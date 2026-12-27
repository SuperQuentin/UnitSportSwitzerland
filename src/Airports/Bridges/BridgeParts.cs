using System;
using Godot;

namespace UnitSport.Airports.Bridges;

// Plain C# (linked into the unit tests).

/// <summary>A part of a bridge somebody can stand on. A tunnel's number is <see cref="Tunnel"/> and up, the innermost first.</summary>
public enum BridgePart { None, Link, Rotunda, Cab, Doorway, Tunnel }

/// <summary>
/// Where a bridge's parts are for a pose, in the building's frame: what the model, the floors one walks on and the carrying of whoever
/// stands there all go by, so that they never part. Each frame's z runs outward along the part, its y is up from the floor.
/// </summary>
public static class BridgeParts
{
    /// <summary>A place on the plan at a height.</summary>
    public static Vector3 At(Vector2 at, float y) => new(at.X, y, at.Y);

    /// <summary>A frame on the plan facing along a direction.</summary>
    public static Transform3D Level(Vector2 at, float y, Vector2 along) =>
        new(new Basis(new Vector3(along.Y, 0, -along.X), Vector3.Up, new Vector3(along.X, 0, along.Y)), At(at, y));

    /// <summary>The rotunda, facing as its tunnel does: its floor stays, its wall turns.</summary>
    public static Transform3D Rotunda(BridgePlan p, in BridgePose at) => Level(p.Rotunda, p.RotundaY, at.Along);

    /// <summary>The cab, its front to the aircraft.</summary>
    public static Transform3D Cab(BridgePlan p, in BridgePose at) => Level(CabAt(p, at), at.Y, new BridgePose(at.CabYaw, 0, 0, 0).Along);

    /// <summary>The cab's end of the tunnel, level, facing as the tunnel does.</summary>
    public static Transform3D TunnelEnd(BridgePlan p, in BridgePose at) => Level(CabAt(p, at), at.Y, at.Along);

    public static Vector2 CabAt(BridgePlan p, in BridgePose at) => p.Rotunda + at.Along * at.Length;

    /// <summary>A tunnel: its start on the walking line, z along it, sloped with it. <paramref name="i"/> 0 is the one at the rotunda.</summary>
    public static Transform3D Tunnel(BridgePlan p, in BridgePose at, int i)
    {
        float run = at.Length - 2 * BridgeSize.Hinge, rise = at.Y - p.RotundaY, length = MathF.Sqrt(run * run + rise * rise);
        var a = at.Along;
        var (c, s) = (run / length, rise / length);
        var z = new Vector3(a.X * c, s, a.Y * c);
        var y = new Vector3(-a.X * s, c, -a.Y * s);
        float from = p.Tunnels > 1 ? i * (length - p.Tunnel) / (p.Tunnels - 1) : 0;
        return new Transform3D(new Basis(new Vector3(a.Y, 0, -a.X), y, z), At(p.Rotunda + a * BridgeSize.Hinge, p.RotundaY) + z * from);
    }

    /// <summary>The frame of a part that moves; the building's own for one that does not.</summary>
    public static Transform3D Of(BridgePlan p, in BridgePose at, BridgePart part) => part switch
    {
        BridgePart.Cab or BridgePart.Doorway => Cab(p, at),
        >= BridgePart.Tunnel => Tunnel(p, at, part - BridgePart.Tunnel),
        _ => Transform3D.Identity,
    };

    /// <summary>
    /// How a bridge going from one pose to another takes along what stands at <paramref name="q"/>: with the part under it, and in the
    /// opening between a round room and the tunnel with that opening, whose sides would otherwise come round at it.
    /// </summary>
    public static Transform3D Carry(BridgePlan p, in BridgePose was, in BridgePose now, Vector3 q)
    {
        var part = Where(p, was, q);
        if (part is BridgePart.None or BridgePart.Link) return Transform3D.Identity;
        bool Opening(Transform3D frame, float side)
        {
            var at = frame.AffineInverse() * q;
            return at.Z * side > 0.8f && MathF.Abs(at.X) < BridgeSize.Walk + 0.1f;
        }
        if (part == BridgePart.Rotunda) return Opening(Rotunda(p, was), 1) ? Rotunda(p, now) * Rotunda(p, was).AffineInverse() : Transform3D.Identity;
        if (part == BridgePart.Cab && Opening(TunnelEnd(p, was), -1)) return TunnelEnd(p, now) * TunnelEnd(p, was).AffineInverse();
        return Of(p, now, part) * Of(p, was, part).AffineInverse();
    }

    /// <summary>The link's floor at a distance behind the flight's beginning.</summary>
    public static float FlightY(BridgePlan p, float along) => p.DoorY + p.Rise * (p.Run > 0.01f ? Math.Clamp(along / p.Run, 0, 1) : 1);

    /// <summary>
    /// What somebody at a point stands on, feet at <paramref name="q"/>. The doorway is where the cab's door comes down and before it:
    /// the flap, and the aircraft's sill.
    /// </summary>
    public static BridgePart Where(BridgePlan p, in BridgePose at, Vector3 q)
    {
        static bool Floor(float y) => y is > -0.6f and < 1.6f;
        var cab = Cab(p, at).AffineInverse() * q;
        if (Floor(cab.Y))
        {
            if (MathF.Abs(cab.X) < BridgeSize.Walk + 0.25f && cab.Z is > BridgeSize.Front - 0.35f and < BridgeSize.Front + 0.7f) return BridgePart.Doorway;
            if (cab.X * cab.X + cab.Z * cab.Z < BridgeSize.Hinge * BridgeSize.Hinge) return BridgePart.Cab;
        }
        var d = new Vector2(q.X, q.Z) - p.Rotunda;
        if (d.LengthSquared() < BridgeSize.Hinge * BridgeSize.Hinge && Floor(q.Y - p.RotundaY)) return BridgePart.Rotunda;
        // on the innermost there is: its floor lies on the next one's
        for (int i = 0; i < p.Tunnels; i++)
        {
            var t = Tunnel(p, at, i).AffineInverse() * q;
            if (Floor(t.Y) && MathF.Abs(t.X) < BridgeSize.Walk + 0.15f && t.Z >= (i == 0 ? -0.3f : 0) && t.Z <= p.Tunnel + (i == p.Tunnels - 1 ? 0.3f : 0)) return BridgePart.Tunnel + i;
        }
        if (Floor(cab.Y) && MathF.Abs(cab.X) < BridgeSize.Walk + 0.1f && cab.Z is > 0 and < BridgeSize.Front) return BridgePart.Cab;
        if (d.LengthSquared() < BridgeSize.Drum * BridgeSize.Drum && Floor(q.Y - p.RotundaY)) return BridgePart.Rotunda;
        var way = p.LinkOut;
        var f = new Vector2(q.X, q.Z) - p.FlightAt;
        float along = f.Dot(way), aside = MathF.Abs(f.Dot(new Vector2(-way.Y, way.X)));
        if (aside < BridgeSize.Walk + 0.1f && along > -2 * BridgeSize.Walk && d.Dot(way) < 0 && Floor(q.Y - FlightY(p, along))) return BridgePart.Link;
        var w = new Vector2(q.X, q.Z) - p.DoorAt;
        float outward = w.Dot(p.DoorOut);
        return MathF.Abs(w.Dot(new Vector2(-p.DoorOut.Y, p.DoorOut.X))) < BridgeSize.Walk + 0.1f && outward > 0.2f && outward < MathF.Max(BridgeSize.Landing, p.Off + BridgeSize.Walk) && Floor(q.Y - p.DoorY)
            ? BridgePart.Link : BridgePart.None;
    }
}
