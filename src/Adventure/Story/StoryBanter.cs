using System;

namespace UnitSport.Adventure.Story;

// Plain C#, no Godot nodes: linked into the unit tests (docs/notes/adventure/story-banter.md).

/// <summary>
/// A line said on the way (#2662): it takes no controls and waits for nobody. Said by a cast member near the host, or by
/// nobody (<see cref="Speaker"/> empty: a loudspeaker). A mission's lines (<see cref="StoryMission.Banter"/>) come in their order.
/// </summary>
public sealed record BanterLine(string Speaker, string Text)
{
    /// <summary>The steps it may be said on.</summary>
    public int FromStep { get; init; }
    public int ToStep { get; init; } = int.MaxValue;
    /// <summary>Seconds of silence before it: since its step began, or the line before it ended.</summary>
    public double After { get; init; } = StoryBanter.QuietSeconds;
    /// <summary>Said once the host is here. Reached before the lines in front of it were said, it passes over them.</summary>
    public AreaTarget? At { get; init; }
    /// <summary>Only on this ride, as <see cref="RideStep.Kind"/> names it ("cablecar"): a loudspeaker talks to its passengers.</summary>
    public string? Ride { get; init; }
    public FlagCond? When { get; init; }

    public bool On(int step) => step >= FromStep && step <= ToStep;
}

/// <summary>What the banter asks about the host now (the service's, and the unit tests').</summary>
public interface IBanterWorld
{
    /// <summary>The cast member stands or walks near enough to the host to be heard.</summary>
    bool Hears(string cast);
    bool Reached(AreaTarget at);
    bool Rides(string kind);
    bool Holds(FlagCond condition);
}

/// <summary>
/// Which line of a mission is said next, and when (#2662): the server's, one per attempt. A line is said once per attempt, also
/// after a failure. Those whose steps are over, or that a place reached further on has passed, are never said.
/// </summary>
public sealed class StoryBanter(BanterLine[] lines)
{
    /// <summary>The silence before a line that asks for none itself, and the least between two.</summary>
    public const double QuietSeconds = 4;
    /// <summary>How near the host a speaker must be.</summary>
    public const double HearM = 25;

    private int _next;
    private int _step = -1;
    private double _quietSince;

    public static double SecondsOf(BanterLine l) => CutTiming.SecondsOf(new CutLine(l.Speaker, l.Text));

    /// <summary>The line to say now, or -1. Asked while the host is free to listen (no talk, no cutscene); <see cref="Busy"/> otherwise.</summary>
    public int Next(int step, double now, IBanterWorld world)
    {
        if (step != _step)
        {
            _step = step;
            _quietSince = Math.Max(_quietSince, now);
        }
        while (_next < lines.Length && lines[_next].ToStep < step) _next++;
        bool first = true;
        for (int i = _next; i < lines.Length; i++)
        {
            var l = lines[i];
            if (!l.On(step) || l.When is { } when && !world.Holds(when)) continue;
            // the first line in turn, or one further on whose place the host has come to
            bool inTurn = first;
            first = false;
            if (!inTurn && l.At == null) continue;
            if (l.At is { } at && !world.Reached(at)) continue;
            if (now - _quietSince < Math.Max(l.After, QuietSeconds)) continue;
            if (l.Ride is { } ride && !world.Rides(ride)) continue;
            if (l.Speaker.Length > 0 && l.Speaker != StoryScene.You && !world.Hears(l.Speaker)) continue;
            _next = i + 1;
            _quietSince = now + SecondsOf(l);
            return i;
        }
        return -1;
    }

    /// <summary>The host talks or watches: the silence is counted from its end.</summary>
    public void Busy(double now) => _quietSince = Math.Max(_quietSince, now);
}
