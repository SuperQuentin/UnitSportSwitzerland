namespace UnitSport.Tools.RoadGen;

using System.Diagnostics;

/// <summary>
/// How far a build is (#2760), for a page that waits for one: the stage of the block being built and the share of the whole build
/// done, handed to whoever watches on this thread. It reads nothing and changes nothing of the build; unwatched, a mark costs a
/// null check. The share never goes back, so a stage run twice (a merged core planned again) holds the bar where it was.
/// </summary>
public static class BuildProgress
{
    /// <summary>The stages of a block in their order, then the export; what a person reads of each is the watcher's.</summary>
    public enum Stage : byte { Roads, Streets, Plan, Merge, Junctions, Paint, Lights, Corners, Tiles, Export }

    /// <summary>
    /// Where each stage starts in a block, of 1: the mean of the Sion OSM fixture's and the signal test region's, which differ a lot
    /// (the plans take 60% of a block of Sion, 20% of the region's: <c>docs/notes/tools/roadgen-design-model.md</c>), so the share is
    /// an estimate; the last is the end of the blocks' part, the export follows it.
    /// </summary>
    private static readonly double[] Start = [0, 0.14, 0.22, 0.62, 0.68, 0.685, 0.69, 0.88, 0.97, 1];

    /// <summary>The blocks' part of the whole; the export takes the rest.</summary>
    private const double BlocksShare = 0.9;

    private sealed class Watcher(Action<Stage, double> to)
    {
        /// <summary>The block's part of all of them: a block is weighed by its tiles.</summary>
        public double From, Part = 1;
        public Stage At;
        private double _done = -1;
        private long _told;

        public void Tell(double within, bool now)
        {
            double done = At == Stage.Export ? BlocksShare + (1 - BlocksShare) * within
                : BlocksShare * (From + Part * (Start[(int)At] + (Start[(int)At + 1] - Start[(int)At]) * within));
            if (done > _done) _done = done; else if (!now) return;
            // a mark per junction is thousands on a large area: ten a second are told
            long t = Stopwatch.GetTimestamp();
            if (!now && Stopwatch.GetElapsedTime(_told, t).TotalMilliseconds < 100) return;
            _told = t;
            to(At, Math.Clamp(_done, 0, 1));
        }
    }

    [ThreadStatic] private static Watcher? _watcher;

    /// <summary>Tells <paramref name="to"/> each stage and the share of the build done (0 to 1) until disposed; on this thread.</summary>
    public static IDisposable Watch(Action<Stage, double> to)
    {
        var before = _watcher;
        _watcher = new Watcher(to);
        _watcher.Tell(0, now: true);   // at once: the design is compiled before the first block
        return new Unwatch(before);
    }

    private sealed class Unwatch(Watcher? before) : IDisposable
    {
        public void Dispose() => _watcher = before;
    }

    /// <summary>A block begins, after <paramref name="before"/> of the build's <paramref name="all"/> tiles; it holds <paramref name="tiles"/>.</summary>
    internal static void Block(int before, int tiles, int all)
    {
        if (_watcher is not { } w) return;
        (w.From, w.Part) = ((double)before / Math.Max(1, all), (double)tiles / Math.Max(1, all));
        Enter(Stage.Roads);
    }

    internal static void Enter(Stage stage)
    {
        if (_watcher is not { } w) return;
        w.At = stage;
        w.Tell(0, now: true);
    }

    /// <summary><paramref name="i"/> of <paramref name="n"/> done of the stage's part from <paramref name="from"/> to <paramref name="to"/>.</summary>
    internal static void Within(int i, int n, double from = 0, double to = 1)
    {
        if (_watcher is { } w && n > 0) w.Tell(from + (to - from) * i / n, now: false);
    }
}
