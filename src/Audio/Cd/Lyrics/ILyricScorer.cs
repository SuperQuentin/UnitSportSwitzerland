using System;
using System.Collections.Generic;
using System.Threading;

namespace UnitSport.Audio.Cd.Lyrics;

/// <summary>Scores windows of lyrics on the axes of <see cref="LyricConfig.AxisNames"/>. Pure.</summary>
public interface ILyricScorer : IDisposable
{
    string Name { get; }

    /// <summary>Per window, one score in [-1, 1] per axis.</summary>
    float[][] Score(IReadOnlyList<string> windows, CancellationToken ct);
}
