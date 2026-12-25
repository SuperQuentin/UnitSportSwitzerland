using System;
using System.Collections.Generic;
using UnitSport.Airports.Fleet;
using UnitSport.Avatar.Fleet;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

public enum BodyPart : byte { Fuselage, Wing, Engine, Propeller, Gear, Tail }

/// <summary>A piece of an aircraft on its stand: what it covers of the apron, and the heights between which it is there.</summary>
public readonly record struct BodyBox(BodyPart Part, RampBox Box, float Low, float High);

/// <summary>An aircraft type as boxes over the apron (#2818), worked out of <see cref="FleetShape"/>: what the ramp's vehicles keep clear of.</summary>
public sealed class RampBody
{
    public readonly AircraftType Type;
    public readonly FleetShape Shape;
    public readonly List<BodyBox> Boxes = [];
    private const int Strips = 8;
    /// <summary>A propeller turns when the vehicles are about to come and when they have gone: its disc is wide this way and that, m.</summary>
    private const float PropellerRoom = 1.2f;

    private RampBody(AircraftType t)
    {
        Type = t;
        var s = Shape = new FleetShape(t);
        for (float z = s.NoseZ; z > s.HullEnd; z -= 1.5f)
        {
            float end = MathF.Max(z - 1.5f, s.HullEnd);
            var (a, b) = (s.Section(z), s.Section(end));
            Boxes.Add(new(BodyPart.Fuselage, RampBox.Between(-MathF.Max(a.A, b.A), MathF.Max(a.A, b.A), end, z), MathF.Min(a.Cy - a.B, b.Cy - b.B), MathF.Max(a.Cy + a.B, b.Cy + b.B)));
        }
        Both(BodyPart.Gear, t.Track / 2 - 0.7f, t.Track / 2 + 0.7f, -1.6f, 1.6f, 0, 2);
        Boxes.Add(new(BodyPart.Gear, RampBox.Between(-0.45f, 0.45f, t.Wheelbase - 0.6f, t.Wheelbase + 0.6f), 0, 2));
        for (int i = 0; i < Strips; i++)
        {
            float x0 = s.RootX + (s.TipX - s.RootX) * i / Strips, x1 = s.RootX + (s.TipX - s.RootX) * (i + 1) / Strips;
            float back = MathF.Min(s.Te(x0), s.Te(x1)), low = float.MaxValue, high = 0;
            foreach (float x in new[] { x0, x1 })
                for (int k = 0; k <= 10; k++) { low = MathF.Min(low, s.WingSurface(x, k / 10f, -1)); high = MathF.Max(high, s.WingSurface(x, k / 10f, 1)); }
            Both(BodyPart.Wing, x0, i == Strips - 1 ? t.Span / 2 : x1, back, s.Le(x0), low, high);
        }
        foreach (var e in t.Engines)
        {
            float z = s.Z(e.Inlet), axis = t.Propellers ? e.Clearance : e.Clearance + e.Diameter / 2;
            Both(BodyPart.Engine, e.Out - e.Diameter / 2, e.Out + e.Diameter / 2, z - e.Length, z, axis - e.Diameter / 2, axis + e.Diameter / 2);
            if (t.Propellers) Both(BodyPart.Propeller, e.Out - t.Propeller / 2, e.Out + t.Propeller / 2, z - PropellerRoom, z + PropellerRoom, 0, axis + t.Propeller / 2);
        }
        for (int i = 0; i < 3; i++)
        {
            float x0 = s.StabTipX * i / 3, x1 = s.StabTipX * (i + 1) / 3;
            var (a, b, c, d) = (s.Stab(1, x0, 0, -1), s.Stab(1, x1, 0, -1), s.Stab(1, x0, 1, -1), s.Stab(1, x1, 1, -1));
            Both(BodyPart.Tail, x0, x1, MathF.Min(c.Z, d.Z), MathF.Max(a.Z, b.Z), MathF.Min(MathF.Min(a.Y, b.Y), MathF.Min(c.Y, d.Y)) - 0.1f, t.Height);
        }
    }

    private void Both(BodyPart part, float x0, float x1, float y0, float y1, float low, float high)
    {
        Boxes.Add(new(part, RampBox.Between(x0, x1, y0, y1), low, high));
        Boxes.Add(new(part, RampBox.Between(-x1, -x0, y0, y1), low, high));
    }

    /// <summary>What a box that reaches up to <paramref name="height"/> would come nearer to than <paramref name="gap"/>; null: nothing.</summary>
    public BodyBox? Hit(in RampBox box, float height, float gap, float over = 0.3f, bool fuselage = true)
    {
        foreach (var b in Boxes)
            if (b.Low < height + over && (fuselage || b.Part != BodyPart.Fuselage) && b.Box.Touches(box, gap)) return b;
        return null;
    }

    private static readonly Dictionary<string, RampBody> Made = new(StringComparer.Ordinal);

    /// <summary>Any thread.</summary>
    public static RampBody Of(AircraftType t)
    {
        lock (Made) return Made.TryGetValue(t.Code, out var b) ? b : Made[t.Code] = new RampBody(t);
    }
}
