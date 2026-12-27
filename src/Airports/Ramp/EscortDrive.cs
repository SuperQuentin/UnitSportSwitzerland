using System;
using Godot;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>
/// The follow-me car before its aircraft (#3006): it goes by where the aircraft is now, not by a plan, for only the tower knows how fast that comes. Every
/// peer has the aircraft in the same place, so the car too.
/// </summary>
public sealed class EscortDrive(Escort e)
{
    private const float Gains = 2.2f, Most = 13, Draws = 34;
    public Escort Escort => e;
    /// <summary>How far along its line the aircraft's nose is, m; negative: not on it yet.</summary>
    public float Nose { get; private set; } = -1;
    /// <summary>Along the car's own way, m, and its speed.</summary>
    public float S { get; private set; }
    public float V { get; private set; }
    /// <summary>It has set out before the aircraft; it has let it go.</summary>
    public bool Leads { get; private set; }
    public bool Over { get; private set; }
    /// <summary>The aircraft was past before the car could wait for it.</summary>
    public bool Late => !Leads && Nose > e.Join - 12;

    public ServiceState State => new(e.Along.At(S), V, e.Along.BendAt(S), e.Out.Length + S, ServiceAct.Lead, 0);

    /// <param name="blocked">Somebody stands before the car.</param>
    public void Step(double dt, Vector2 nose, bool blocked)
    {
        if (Over) return;
        Nose = Along(nose);
        if (Nose < 0) return;
        float scale = e.Along.Length / MathF.Max(1, e.Ends - e.Join), want = (Nose + AirfieldPatrol.Ahead - e.Join) * scale;
        if (!Leads)
        {
            // a little before the aircraft has come up to it
            if (want < -25 || Late) return;
            Leads = true;
        }
        // looked at for the first time while it is under way, or after the clock has jumped
        if (want - S > 60) (S, V) = (MathF.Min(want, e.Along.Length), 6);
        float stop = e.Along.Length - S;
        // towards the end it draws ahead: it has to stop there and turn off while the aircraft still rolls
        float far = MathF.Max(0, want + 8 + Draws * Math.Clamp(1 - stop / 110, 0, 1) - S);
        float v = blocked ? 0 : MathF.Min(MathF.Min(Most, far * 0.55f), MathF.Sqrt(2 * Gains * 0.6f * MathF.Max(0, stop)) + 0.3f);
        // not faster than it takes a bend
        float bend = MathF.Abs(e.Along.BendAt(MathF.Min(e.Along.Length, S + 4)));
        if (bend > 1e-4f) v = MathF.Min(v, MathF.Sqrt(2.4f / bend));
        V = Mathf.MoveToward(V, v, Gains * (v < V ? 2 : 1) * (float)dt);
        S = MathF.Min(e.Along.Length, S + V * (float)dt);
        if (S >= e.Along.Length - 0.05f) Over = true;
    }

    private float Along(Vector2 nose)
    {
        var t = e.Track;
        // all of it the first time, then what it can have rolled since
        float from = Nose < 0 ? 0 : Nose - 2, to = Nose < 0 ? t.Length : MathF.Min(t.Length, Nose + 60), best = -1, near = 14 * 14;
        for (float s = from; s <= to; s += Nose < 0 ? 5 : 1)
            if (t.At(s).At.DistanceSquaredTo(nose) is var d && d < near) (best, near) = (s, d);
        return best < 0 ? Nose : MathF.Max(best, Nose);
    }
}
