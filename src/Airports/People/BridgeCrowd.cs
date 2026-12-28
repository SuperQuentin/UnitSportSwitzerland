using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Airports.People;

// Plain C# (linked into the unit tests).

/// <summary>A passenger at the gate's door (#3049): out of it to the aircraft, or in from there. The same person as in the terminal.</summary>
/// <param name="Gate">Index of the plan's gate.</param>
/// <param name="At">When they are at the door, ms of the crowd's day.</param>
public readonly record struct BridgeWalker(ulong Id, int Look, string Flight, int Gate, int At, bool Boards, CrowdCarry Carry)
{
    /// <summary>How much slower they take the first steps out of the hall, ms: they fall in behind who came to the door with them.</summary>
    public int Lag { get; init; }
}

/// <summary>
/// The way of the crowd through a jet bridge, between the gate's door and the aircraft's. Where somebody is follows from when they are at the
/// gate and from where the bridge stands, so it is the same on every peer.
/// </summary>
public sealed class BridgeCrowd
{
    /// <summary>All at one speed, m/s: nobody overtakes in a corridor one and a half metres wide.</summary>
    public const float Speed = 1.15f;
    /// <summary>The most one walks off the middle, and is moved off their line for somebody who plays, m.</summary>
    public const float OffMiddle = 0.18f, Aside = 0.32f;
    /// <summary>Between two who go through one after the other, ms.</summary>
    public const int Apart = 1000;
    /// <summary>The longest any way takes, ms.</summary>
    public const int Longest = 180_000;

    private readonly Vector3[] _way;
    private readonly int[] _ms;
    /// <summary>From the gate's door to the aircraft's, ms.</summary>
    public int Takes => _ms[^1];

    /// <param name="way">From the gate's door to the aircraft's (<see cref="Bridges.BridgeWay.Aboard"/> without the end, or over the apron and up the stairs).</param>
    public BridgeCrowd(IReadOnlyList<Vector3> way)
    {
        var l = new List<Vector3> { way[0] };
        for (int i = 1; i < way.Count; i++) if (Flat(way[i] - l[^1]) > 0.05f) l.Add(way[i]);
        _way = [.. l];
        _ms = new int[_way.Length];
        for (int i = 1; i < _way.Length; i++)
        {
            float flat = Flat(_way[i] - _way[i - 1]);
            // (no bridge nor ground is as steep as stairs)
            bool climbs = MathF.Abs(_way[i].Y - _way[i - 1].Y) > flat * 0.33f;
            _ms[i] = _ms[i - 1] + Math.Max(1, (int)(flat / (climbs ? StairsWay.Speed : Speed) * 1000));
        }
    }

    private static float Flat(Vector3 v) => MathF.Sqrt(v.X * v.X + v.Z * v.Z);

    /// <summary>Whether somebody is on this way at a moment.</summary>
    public bool Has(in BridgeWalker w, int t) => w.Boards ? t >= w.At && t < w.At + Takes + w.Lag : t >= w.At - Takes && t < w.At;

    /// <summary>Their way as a track, in the building's frame.</summary>
    public CrowdPerson Walk(in BridgeWalker w)
    {
        float off = (new CrowdDice(w.Id ^ 3049).Next(100) / 99f * 2 - 1) * OffMiddle;
        int n = _way.Length;
        var keys = new CrowdKey[n];
        for (int k = 0; k < n; k++)
        {
            int i = w.Boards ? k : n - 1 - k;
            var p = _way[i];
            // on the line through both doors at the ends, a little to one side between them
            if (i > 0 && i < n - 1)
            {
                var a = p - _way[i - 1];
                var b = _way[i + 1] - p;
                var along = new Vector2(a.X, a.Z).Normalized() + new Vector2(b.X, b.Z).Normalized();
                if (along.LengthSquared() > 0.01f) { along = along.Normalized(); p += new Vector3(-along.Y, 0, along.X) * off; }
            }
            keys[k] = new CrowdKey { T = w.Boards ? w.At + _ms[i] + (i > 0 ? w.Lag : 0) : w.At - _ms[i], X = p.X, Y = p.Y, Z = p.Z, Yaw = float.NaN, Act = CrowdAct.Walk, Carry = w.Carry };
        }
        return new CrowdPerson(w.Boards ? CrowdRole.Departs : CrowdRole.Arrives, new CrowdTrack { Id = w.Id, Keys = keys }, w.Flight) { Done = true, Until = keys[^1].T, Look = w.Look };
    }
}
