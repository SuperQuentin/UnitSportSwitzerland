using System;

namespace UnitSport.Airports.Traffic;

// Plain C# (linked into the unit tests).

/// <summary>What a runway is lent for (#3006).</summary>
public enum RunwayTask : byte { Plough, Birds }

/// <summary>
/// A runway lent to the airport's own vehicles for a while: nobody lands on it, leaves from it or crosses it from <paramref name="From"/> to
/// <paramref name="Until"/>. Said by the controller some minutes before; every peer plans from it who drives where, as much as there is time for.
/// Times in seconds on the flights' clock.
/// </summary>
/// <param name="Runway">Its place in the site's runways.</param>
/// <param name="Turn">Which piece of it, or which round.</param>
public readonly record struct RunwayWork(int Id, RunwayTask Task, int Runway, int Turn, double Said, double From, double Until)
{
    /// <summary>Between the word and the runway, s: they have to get there. And how long they have it.</summary>
    public static double Lead(RunwayTask t) => t == RunwayTask.Plough ? 240 : 150;
    public static double Takes(RunwayTask t) => t == RunwayTask.Plough ? 540 : 240;

    /// <summary>In how many pieces a runway is ploughed, so that each is done in the time there is.</summary>
    public static int Pieces(double length) => Math.Max(1, (int)Math.Ceiling(length / 2200));
}
