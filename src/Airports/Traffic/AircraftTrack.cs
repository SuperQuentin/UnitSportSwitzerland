using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using UnitSport.Airports.Bridges;
using System.Linq;

namespace UnitSport.Airports.Traffic;

// Plain C# (linked into the unit tests).

/// <summary>An aircraft at a moment of the flights' clock, as the server says it: in the site's plane, metres and radians.</summary>
public readonly record struct AircraftSample(double T, float X, float Y, float H, float Vx, float Vy, float Vz, float Heading, float Pitch, float Bank,
    TrafficLook Look, float Spool, byte Flaps)
{
    public float Speed => MathF.Sqrt(Vx * Vx + Vy * Vy);

    /// <summary>Where the controller has it now; the velocity from the line it follows, so that it is right backwards too.</summary>
    public static AircraftSample Of(TrafficAircraft a, DateTime now, double t)
    {
        var p = a.Pose;
        double vx = 0, vy = 0, vz = 0;
        if (a.Rail is { } rail && a.V > 0.005)
        {
            double s0 = Math.Max(0, a.S - 0.5), s1 = Math.Min(rail.Length, a.S + 0.5), k = a.V / Math.Max(0.01, s1 - s0);
            RailPose q0 = rail.At(s0), q1 = rail.At(s1);
            (vx, vy, vz) = ((q1.X - q0.X) * k, (q1.Y - q0.Y) * k, (q1.H - q0.H) * k);
        }
        var (spool, flaps) = a.Power(now);
        return new AircraftSample(t, (float)p.X, (float)p.Y, (float)p.H, (float)vx, (float)vy, (float)vz, (float)RailBuilder.Wrap(p.Heading), (float)p.Pitch, (float)p.Bank,
            a.Look(now), (float)spool, (byte)flaps);
    }

    /// <summary>It looks the same standing where it stood: nothing to tell.</summary>
    public bool SameAs(in AircraftSample o) => this with { T = o.T } == o;
}

/// <summary>
/// An aircraft's way as every peer draws it (#2606), the server too: the server's samples a little ahead of the clock, joined by curves
/// that keep place and speed. Asked with the same moment, two peers that have the same samples get the same place.
/// </summary>
public sealed class AircraftTrack
{
    /// <summary>With no later sample it goes on as it went for this long, s, then stands: longer in the air and on the runway, where
    /// the way is straight and to stop dead is the worse sight.</summary>
    private const double Coast = 1.5, CoastFast = 5, Fast = 25;
    private const int Most = 256;
    private readonly List<AircraftSample> _s = [];

    public bool Any => _s.Count > 0;
    public AircraftSample Last => _s[^1];
    /// <summary>What it has for later than <paramref name="t"/>.</summary>
    public IEnumerable<AircraftSample> After(double t) => _s.Where(s => s.T > t);

    /// <summary>Counts what was new in the samples: the same said again is not.</summary>
    public int Changes { get; private set; }

    /// <summary>It stands at <paramref name="t"/>, and will until <see cref="Changes"/> says otherwise.</summary>
    public bool Rests(double t)
    {
        if (_s.Count == 0 || t < _s[0].T) return false;
        // the last one said by then: those before it, from when it still moved, may be here yet
        int at = 0;
        while (at + 1 < _s.Count && _s[at + 1].T <= t) at++;
        if (_s[at] is not { Vx: 0, Vy: 0, Vz: 0 }) return false;
        for (int i = at + 1; i < _s.Count; i++)
            if (!_s[i].SameAs(_s[at])) return false;
        return true;
    }

    /// <summary>The first sample of where it last came to rest: its time is when. Null before it did.</summary>
    public AircraftSample? Rest { get; private set; }
    /// <summary>When it left there; infinite while it has not.</summary>
    public double Left { get; private set; } = double.PositiveInfinity;

    /// <summary>Since when it stands where it stands at <paramref name="t"/>; null: it is on the move.</summary>
    public double? StoodSince(double t) => Rest is { } r && t >= r.T && t < Left ? r.T : null;

    private void Rested(in AircraftSample s)
    {
        if (s is not { Vx: 0, Vy: 0, Vz: 0 })
        {
            if (Rest is { } from && s.T > from.T && s.T < Left) Left = s.T;
            return;
        }
        if (Rest is not { } r) { Rest = s; return; }
        bool same = Math.Abs(r.X - s.X) < 0.05f && Math.Abs(r.Y - s.Y) < 0.05f;
        // (they come out of order: one from before it left is no new stop)
        if (same && s.T < Left) { if (s.T < r.T) Rest = s; }
        else if (s.T > r.T && s.T > Left || !same && s.T > r.T) (Rest, Left) = (s, double.PositiveInfinity);
    }

    public void Add(in AircraftSample s)
    {
        Rested(s);
        if (_s.Count == 0 || !s.SameAs(_s[^1])) Changes++;
        int i = _s.Count;
        while (i > 0 && _s[i - 1].T > s.T) i--;
        if (i > 0 && _s[i - 1].T == s.T) { _s[i - 1] = s; return; }
        _s.Insert(i, s);
        if (_s.Count > Most) _s.RemoveAt(0);
    }

    /// <summary>Where it is at <paramref name="t"/>. What lies before is forgotten.</summary>
    public AircraftSample At(double t)
    {
        while (_s.Count > 2 && _s[1].T <= t) _s.RemoveAt(0);
        var a = _s[0];
        if (t <= a.T) return a with { T = t };
        if (_s.Count == 1 || _s[1].T <= t)
        {
            if (_s.Count > 1) a = _s[1];
            float dt = (float)Math.Min(t - a.T, a.Speed > Fast ? CoastFast : Coast);
            return a with { T = t, X = a.X + a.Vx * dt, Y = a.Y + a.Vy * dt, H = Math.Max(0, a.H + a.Vz * dt) };
        }
        var b = _s[1];
        float h = (float)(b.T - a.T), u = (float)((t - a.T) / h);
        // one that stood still, and is told of again only as it moves off: it stands until just before
        if (h > 2 && a is { Vx: 0, Vy: 0, Vz: 0 } && t < b.T - 0.5) return a with { T = t, Look = a.Look };
        if (h > 2 && a is { Vx: 0, Vy: 0, Vz: 0 }) { h = 0.5f; u = (float)((t - (b.T - 0.5)) / 0.5); }
        var (x, vx) = Curve(a.X, a.Vx, b.X, b.Vx, h, u);
        var (y, vy) = Curve(a.Y, a.Vy, b.Y, b.Vy, h, u);
        var (z, vz) = Curve(a.H, a.Vz, b.H, b.Vz, h, u);
        return a with
        {
            T = t, X = x, Y = y, H = Math.Max(0, z), Vx = vx, Vy = vy, Vz = vz,
            Heading = a.Heading + (float)RailBuilder.Wrap(b.Heading - a.Heading) * u, Pitch = a.Pitch + (b.Pitch - a.Pitch) * u, Bank = a.Bank + (b.Bank - a.Bank) * u,
            Spool = a.Spool + (b.Spool - a.Spool) * u,
        };
    }

    private static (float P, float V) Curve(float p0, float v0, float p1, float v1, float h, float u)
    {
        float u2 = u * u, u3 = u2 * u, m0 = v0 * h, m1 = v1 * h;
        return ((2 * u3 - 3 * u2 + 1) * p0 + (u3 - 2 * u2 + u) * m0 + (3 * u2 - 2 * u3) * p1 + (u3 - u2) * m1,
            ((6 * u2 - 6 * u) * p0 + (3 * u2 - 4 * u + 1) * m0 + (6 * u - 6 * u2) * p1 + (3 * u2 - 2 * u) * m1) / h);
    }
}

/// <summary>
/// What an aircraft is, told once: its number at the airport, the type that flies, whose colours it has, its flight. And what its stand's
/// jet bridge was last told (#424), for which the card is told again: with the clock that is where the bridge is, also for who comes in the
/// middle of it.
/// </summary>
/// <param name="Type">ICAO designator; <c>AircraftTypes.For</c> says what it is drawn as.</param>
/// <param name="Body">The body it came in from another airport (#2935), empty for one that has none yet.</param>
/// <param name="Airline"><c>AirlineSchemes.CodeOf</c>: empty for one with no colours of its own here.</param>
public readonly record struct AircraftCard(ushort Number, string Type, string Airline, string Callsign, BridgeOrder? Bridge = null, string Body = "");

/// <summary>The bytes of <c>World/AirTraffic</c> (#2606). Little endian; positions in the site's plane, times on the flights' clock.</summary>
public static class AircraftWire
{
    /// <summary>One aircraft at one moment.</summary>
    public const int SampleBytes = 32;
    private const int Header = 1 + 1 + 8 + 1;
    /// <summary>What still goes in one unreliable packet.</summary>
    public const int MostInPacket = (1200 - Header) / SampleBytes;

    /// <summary>How many of the samples go in one packet: as many as fit, and whose times are within what it can say after its first.</summary>
    public static int Together(IReadOnlyList<(ushort Number, AircraftSample S)> samples, int from)
    {
        int n = 1;
        while (n < MostInPacket && from + n < samples.Count && samples[from + n].S.T - samples[from].S.T is >= 0 and < 1000) n++;
        return n;
    }

    /// <param name="airport">Its index in the server's list.</param>
    /// <param name="epoch">Counts the times the airport started anew: numbers of another epoch are other aircraft.</param>
    public static byte[] Write(byte airport, byte epoch, IReadOnlyList<(ushort Number, AircraftSample S)> samples, int from, int count)
    {
        var b = new byte[Header + count * SampleBytes];
        double t0 = samples[from].S.T;
        b[0] = airport;
        b[1] = epoch;
        BinaryPrimitives.WriteDoubleLittleEndian(b.AsSpan(2), t0);
        b[10] = (byte)count;
        for (int i = 0; i < count; i++)
        {
            var (n, s) = samples[from + i];
            var o = b.AsSpan(Header + i * SampleBytes, SampleBytes);
            BinaryPrimitives.WriteUInt16LittleEndian(o, n);
            // the time from the packet's first, in 1/64 s: 17 minutes
            BinaryPrimitives.WriteUInt16LittleEndian(o[2..], (ushort)Math.Clamp(Math.Round((s.T - t0) * 64), 0, 65535));
            BinaryPrimitives.WriteSingleLittleEndian(o[4..], s.X);
            BinaryPrimitives.WriteSingleLittleEndian(o[8..], s.Y);
            BinaryPrimitives.WriteSingleLittleEndian(o[12..], s.H);
            Short(o[16..], s.Vx * 200); Short(o[18..], s.Vy * 200); Short(o[20..], s.Vz * 200);
            Short(o[22..], s.Heading / MathF.PI * 32767); Short(o[24..], s.Pitch * 20000); Short(o[26..], s.Bank * 20000);
            BinaryPrimitives.WriteUInt16LittleEndian(o[28..], (ushort)s.Look);
            o[30] = (byte)Math.Clamp((int)MathF.Round(s.Spool * 255), 0, 255);
            o[31] = s.Flaps;
        }
        return b;
        static void Short(Span<byte> o, float v) => BinaryPrimitives.WriteInt16LittleEndian(o, (short)Math.Clamp(MathF.Round(v), -32767, 32767));
    }

    /// <summary>False when the bytes are not that.</summary>
    public static bool Read(ReadOnlySpan<byte> b, out byte airport, out byte epoch, List<(ushort Number, AircraftSample S)> into)
    {
        into.Clear();
        airport = epoch = 0;
        if (b.Length < Header || b.Length != Header + b[10] * SampleBytes) return false;
        (airport, epoch) = (b[0], b[1]);
        double t0 = BinaryPrimitives.ReadDoubleLittleEndian(b[2..]);
        if (!double.IsFinite(t0)) return false;
        for (int i = 0; i < b[10]; i++)
        {
            var o = b.Slice(Header + i * SampleBytes, SampleBytes);
            var s = new AircraftSample(t0 + BinaryPrimitives.ReadUInt16LittleEndian(o[2..]) / 64.0,
                BinaryPrimitives.ReadSingleLittleEndian(o[4..]), BinaryPrimitives.ReadSingleLittleEndian(o[8..]), BinaryPrimitives.ReadSingleLittleEndian(o[12..]),
                Short(o[16..]) / 200f, Short(o[18..]) / 200f, Short(o[20..]) / 200f,
                Short(o[22..]) / 32767f * MathF.PI, Short(o[24..]) / 20000f, Short(o[26..]) / 20000f,
                (TrafficLook)BinaryPrimitives.ReadUInt16LittleEndian(o[28..]), o[30] / 255f, o[31]);
            if (!float.IsFinite(s.X) || !float.IsFinite(s.Y) || !float.IsFinite(s.H)) { into.Clear(); return false; }
            into.Add((BinaryPrimitives.ReadUInt16LittleEndian(o), s));
        }
        return true;
        static short Short(ReadOnlySpan<byte> o) => BinaryPrimitives.ReadInt16LittleEndian(o);
    }

    /// <summary>The sample as the others get it: the server draws and checks with the same.</summary>
    public static AircraftSample Rounded(in AircraftSample s)
    {
        var l = new List<(ushort, AircraftSample S)>(1);
        Read(Write(0, 0, [(0, s)], 0, 1), out _, out _, l);
        return l[0].S;
    }

    public static string WriteCards(IEnumerable<AircraftCard> cards)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var c in cards)
            sb.Append(FormattableString.Invariant($"{c.Number}\t{Plain(c.Type)}\t{Plain(c.Airline)}\t{Plain(c.Callsign)}\t{(c.Bridge is { } b ? FormattableString.Invariant($"{(b.Out ? '+' : '-')}{b.At:R}") : "")}\t{Plain(c.Body)}\n"));
        return sb.ToString();
        static string Plain(string s) => s.Replace('\t', ' ').Replace('\n', ' ');
    }

    public static List<AircraftCard> ReadCards(string text)
    {
        var l = new List<AircraftCard>();
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            if (line.Split('\t') is { Length: 6 } c && ushort.TryParse(c[0], System.Globalization.NumberStyles.None, inv, out var n))
                l.Add(new AircraftCard(n, c[1], c[2], c[3],
                    c[4].Length > 1 && double.TryParse(c[4].AsSpan(1), System.Globalization.NumberStyles.Float, inv, out double at) && double.IsFinite(at) ? new BridgeOrder(at, c[4][0] == '+') : null, c[5]));
        return l;
    }
}
