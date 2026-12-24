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
    /// <summary>Said once the host has been here on one of its steps, also when something else was being said just then. It goes before the lines without a place.</summary>
    public AreaTarget? At { get; init; }
    /// <summary>An answer to the line before it: said right after that one or not at all.</summary>
    public bool Follows { get; init; }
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
/// Which line of a mission is said next, and when (#2662): the server's, one per attempt. In this order: the answer to the line
/// just said, a line whose place the host has come to, the next of the others. A line that cannot be said now (its speaker too
/// far, no ride) holds nobody up and keeps its turn, until its steps are over. Each is said once per attempt, also after a failure.
/// </summary>
public sealed class StoryBanter(BanterLine[] lines)
{
    /// <summary>The silence before a line that asks for none itself, and the least between two.</summary>
    public const double QuietSeconds = 4;
    /// <summary>How near the host a speaker must be.</summary>
    public const double HearM = 25;

    private readonly bool[] _said = new bool[lines.Length], _reached = new bool[lines.Length];
    private int _last = -1;
    private int _step = -1;
    private double _quietSince;

    public static double SecondsOf(BanterLine l) => CutTiming.SecondsOf(new CutLine(l.Speaker, l.Text));

    /// <summary>The line to say now, or -1. Asked while the host is free to listen (no talk, no cutscene); <see cref="Busy"/> otherwise.</summary>
    public int Next(int step, double now, IBanterWorld world)
    {
        Look(step, now, world);
        int next = _last + 1 < lines.Length && lines[_last + 1].Follows && _last >= 0 && Can(_last + 1, step, world) ? _last + 1 : -1;
        for (int i = 0; next < 0 && i < lines.Length; i++)
            if (lines[i].At != null && !lines[i].Follows && Can(i, step, world)) next = i;
        for (int i = 0; next < 0 && i < lines.Length; i++)
            if (lines[i].At == null && !lines[i].Follows && Can(i, step, world)) next = i;
        if (next < 0 || now - _quietSince < Math.Max(lines[next].After, QuietSeconds)) return -1;
        _said[next] = true;
        _last = next;
        _quietSince = now + SecondsOf(lines[next]);
        return next;
    }

    /// <summary>The host talks or watches: the silence is counted from its end, and the places passed meanwhile count.</summary>
    public void Busy(int step, double now, IBanterWorld world)
    {
        Look(step, now, world);
        _quietSince = Math.Max(_quietSince, now);
    }

    private void Look(int step, double now, IBanterWorld world)
    {
        if (step != _step)
        {
            _step = step;
            _quietSince = Math.Max(_quietSince, now);
        }
        for (int i = 0; i < lines.Length; i++)
            if (!_reached[i] && !_said[i] && lines[i].At is { } at && lines[i].On(step) && world.Reached(at)) _reached[i] = true;
    }

    private bool Can(int i, int step, IBanterWorld world)
    {
        var l = lines[i];
        return !_said[i] && l.On(step) && (l.At == null || _reached[i]) && (l.When is not { } when || world.Holds(when))
            && (l.Ride is not { } ride || world.Rides(ride)) && (l.Speaker.Length == 0 || l.Speaker == StoryScene.You || world.Hears(l.Speaker));
    }
}
