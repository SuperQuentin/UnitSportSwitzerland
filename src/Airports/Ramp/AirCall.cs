using System;
using System.Linq;
using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Traffic;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>What calls somebody out onto the airfield (#3006): somebody stands on a taxiway or a runway, a vehicle is wrecked, an aircraft comes in with something wrong.</summary>
public enum AirCallKind : byte { Blocked, Crash, Trouble }

/// <summary>
/// One call: the server's word for what players cause and what only its controller knows. From it and the clock every peer plans who comes, so that no more
/// is sent than this, once as it begins and once as it is over.
/// </summary>
/// <param name="At">Where, in the airport's plane; for <see cref="AirCallKind.Trouble"/> the end of the runway it lands at.</param>
/// <param name="Begins">On the flights' clock, s.</param>
/// <param name="Over">When there was no more reason for it; NaN: there still is.</param>
public readonly record struct AirCall(int Id, AirCallKind Kind, Vector2 At, double Begins, double Over = double.NaN)
{
    public bool Open => double.IsNaN(Over);
    /// <summary>Whoever came has left by then, however long it took: it is forgotten, s.</summary>
    public const double Kept = 1500;

    /// <summary>Whether something there is the airport's own business: on a runway, a taxiway, a stand, or a little beside them.</summary>
    public static bool OnField(AirportSite site, SitePoint p)
    {
        foreach (var r in site.Runways) if (SiteGeometry.Project(p, r.A.At, r.B.At).At.DistanceTo(p) < 110) return true;
        foreach (var s in site.Stands) if (s.At.DistanceTo(p) < 60) return true;
        foreach (var e in site.Taxi.Edges)
        {
            var from = site.Taxi.Nodes[e.A].At;
            foreach (var to in e.Via.Append(site.Taxi.Nodes[e.B].At))
            {
                if (SiteGeometry.Project(p, from, to).At.DistanceTo(p) < 50) return true;
                from = to;
            }
        }
        return false;
    }
}

/// <summary>An aircraft that is led to its stand or saluted on its way there: the server's, which alone knows its way.</summary>
/// <param name="Craft">Its number at the airport.</param>
/// <param name="Line">Where its nose wheel will roll, from the runway to its stand.</param>
/// <param name="From">When it is expected at the beginning of that, s on the flights' clock; it may be late.</param>
/// <param name="Takes">How long it is expected to need, s.</param>
public sealed record TaxiCall(ushort Craft, bool Salute, float Span, Vector2[] Line, double From, double Takes)
{
    /// <summary>One that comes in and is to be led or saluted, as its way is now; null: it finds its stand by itself.</summary>
    public static TaxiCall? For(TrafficAircraft a, double now)
    {
        if (a.Leaving || a.Aside || a.Arrival is not { } f || a.Rail is not { } rail || a.S > rail.Vacated + 5 || a.Phase is not (TrafficPhase.Approach or TrafficPhase.Rollout or TrafficPhase.TaxiIn)) return null;
        bool salute = FireService.Salutes(f.Id, !f.Cargo, (AircraftCode)(int)Fleet.AircraftTypes.For(f.Aircraft).Size);
        if (!salute && !AirfieldPatrol.Follows(f.Id, a.Stand.Use)) return null;
        return rail.Length - rail.Vacated < 200 ? null : Of(a, now, salute);
    }

    internal static TaxiCall Of(TrafficAircraft a, double now, bool salute)
    {
        var rail = a.Rail!;
        double all = rail.Length - rail.Vacated;
        var line = new Vector2[(int)(all / 10) + 2];
        for (int i = 0; i < line.Length; i++) { var p = rail.NoseWheel(Math.Min(rail.Length, rail.Vacated + i * all / (line.Length - 1))); line[i] = new Vector2((float)p.X, (float)p.Y); }
        return new TaxiCall((ushort)a.Number, salute, (float)a.Frame.Span, line, now + rail.TimeBetween(a.S, rail.Vacated), rail.TimeBetween(rail.Vacated, rail.Length));
    }

    /// <summary>Whether another is of the same way: nothing to be told again.</summary>
    public bool SameWay(TaxiCall o) => Salute == o.Salute && Line.Length == o.Line.Length && Line.Zip(o.Line).All(x => x.First.DistanceSquaredTo(x.Second) < 1);

    /// <summary>A quarter of a metre is near enough: four bytes a place.</summary>
    private const float Grain = 4;

    public byte[] Write()
    {
        var b = new byte[2 + 1 + 4 + 8 + 4 + Line.Length * 4];
        BitConverter.TryWriteBytes(b.AsSpan(0), Craft);
        b[2] = Salute ? (byte)1 : (byte)0;
        BitConverter.TryWriteBytes(b.AsSpan(3), Span);
        BitConverter.TryWriteBytes(b.AsSpan(7), From);
        BitConverter.TryWriteBytes(b.AsSpan(15), (float)Takes);
        for (int i = 0; i < Line.Length; i++)
        {
            BitConverter.TryWriteBytes(b.AsSpan(19 + i * 4), (short)Math.Clamp(MathF.Round(Line[i].X * Grain), short.MinValue, short.MaxValue));
            BitConverter.TryWriteBytes(b.AsSpan(21 + i * 4), (short)Math.Clamp(MathF.Round(Line[i].Y * Grain), short.MinValue, short.MaxValue));
        }
        return b;
    }

    /// <summary>Null: no such thing.</summary>
    public static TaxiCall? Read(byte[] b)
    {
        if (b.Length < 19 + 8 || (b.Length - 19) % 4 != 0 || b.Length > 19 + 4 * 4000) return null;
        var line = new Vector2[(b.Length - 19) / 4];
        for (int i = 0; i < line.Length; i++) line[i] = new Vector2(BitConverter.ToInt16(b, 19 + i * 4) / Grain, BitConverter.ToInt16(b, 21 + i * 4) / Grain);
        var c = new TaxiCall(BitConverter.ToUInt16(b, 0), b[2] != 0, BitConverter.ToSingle(b, 3), line, BitConverter.ToDouble(b, 7), BitConverter.ToSingle(b, 15));
        return float.IsFinite(c.Span) && double.IsFinite(c.From) && double.IsFinite(c.Takes) && c.Takes > 0 ? c : null;
    }

    /// <summary>The line with the times if it keeps an even speed.</summary>
    public TaxiTrack Track()
    {
        float all = 0;
        for (int i = 1; i < Line.Length; i++) all += Line[i].DistanceTo(Line[i - 1]);
        return TaxiTrack.Even(Line, From, MathF.Max(1, all / (float)Takes));
    }
}
