using System.Globalization;

namespace UnitSport.Airports.People;

public partial class TerminalPeopleCheck
{
    /// <summary>
    /// A step's cost over many frames (#3196): on the wall clock, and in the thread's own CPU time, which is what is judged. The wall clock also
    /// counts what the thread waited for a core on a loaded PC. The slow frames say what they were: collections since the frame before, the parts of the step.
    /// </summary>
    private sealed class StepCost
    {
        /// <summary>What the people of an airport may take of the main thread's own time, ms: a usual frame (the middle one and the 95 %), and any single one.</summary>
        public const double UsualMs = 3, SingleMs = 8;

        private readonly List<(double Wall, double Own, (double Plan, double Select, double Draw) Parts, (double Place, double Pose, double Fill) Drawing, int Collections, int Frame)> _all = [];
        private int _collected = GC.CollectionCount(0);

        public void Add(double wall, double own, (double, double, double) parts, (double, double, double) drawing = default)
        {
            int now = GC.CollectionCount(0);
            _all.Add((wall, own, parts, drawing, now - _collected, _all.Count));
            _collected = now;
        }

        private static (double Middle, double Most, double Worst) Of(IEnumerable<double> ms)
        {
            double[] s = [.. ms.Order()];
            return (s[s.Length / 2], s[s.Length * 95 / 100], s[^1]);
        }

        public (double Middle, double Most, double Worst) Own => Of(_all.Select(a => a.Own));
        public (double Middle, double Most, double Worst) Wall => Of(_all.Select(a => a.Wall));
        public int Count => _all.Count;
        public bool Good => Own is var o && o.Middle <= UsualMs && o.Most <= UsualMs && o.Worst <= SingleMs;

        /// <summary>The slowest frames of either clock, over <paramref name="ms"/>.</summary>
        public IEnumerable<string> Slow(double ms, int most) => _all.Where(a => Math.Max(a.Wall, a.Own) > ms).OrderByDescending(a => Math.Max(a.Wall, a.Own)).Take(most)
            .Select(a => string.Create(CultureInfo.InvariantCulture, $"frame {a.Frame}: wall {a.Wall:F2} ms, own {a.Own:F2} (plan {a.Parts.Plan:F2}, look {a.Parts.Select:F2}, draw {a.Parts.Draw:F2}: {a.Drawing.Place:F2} place, {a.Drawing.Pose:F2} pose, {a.Drawing.Fill:F2} fill), {a.Collections} collections"));
        public int Over(double ms) => _all.Count(a => a.Wall > ms);
    }

    private void Judge(string what, StepCost cost)
    {
        var (own, wall) = (cost.Own, cost.Wall);
        Expect(cost.Good, string.Create(CultureInfo.InvariantCulture, $"{what}: own time {own.Middle:F2} ms a frame, 95 % {own.Most:F2} (at most {StepCost.UsualMs:F0}), worst {own.Worst:F2} (at most {StepCost.SingleMs:F0}); on the wall clock {wall.Middle:F2}, {wall.Most:F2}, {wall.Worst:F2}; {cost.Count} frames, {cost.Over(StepCost.UsualMs)} over {StepCost.UsualMs:F0} ms by the wall"));
        foreach (string s in cost.Slow(1.5, 6)) Say("     " + s);
    }
}
