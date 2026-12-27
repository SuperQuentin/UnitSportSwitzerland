using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.ShootingRange;

/// <summary>
/// <c>--rangefixture</c> (#2407): four made-up ranges by the start of a fixture course, for the checks (<see cref="RangeNetProbe"/>) that need one without the
/// real tiles: 100 m (4 lanes, the 300 m face), 50 m and 25 m side by side, inside the flat course's leaves, firing south from 10 m north of the start, and 300 m (4 lanes) for the programmes (#2499), from 150 m north between the field and the paved strip east of it. Given to the server and every client alike:
/// the server finds the lanes in the same list.
/// </summary>
public static class RangeFixture
{
    public const string Row100 = "{rangefixture-100}", Row50 = "{rangefixture-50}", Row25 = "{rangefixture-25}", Row300 = "{rangefixture-300}";

    private static bool _used;

    /// <summary>Puts the made-up rows in <see cref="RangePlacement.Source"/>, once, when the flag is there.</summary>
    public static void Use()
    {
        if (_used || !CmdArgs.Has("--rangefixture")) return;
        _used = true;
        var (e, n) = SpawnPoint.ParseTarget();
        ShootingRangeRecord[] rows = [Row(Row100, e - 8, e + 4, n, 100), Row(Row50, e + 7, e + 13, n, 50), Row(Row25, e + 16, e + 21, n, 25), Row(Row300, e + 107, e + 119, n + 140, 300)];
        var real = RangePlacement.Source;
        RangePlacement.Source = (p, r) =>
        {
            var near = rows.Where(x => ShootingRanges.Distance(p, x.TargetA, x.TargetB) <= r || ShootingRanges.Distance(p, x.FiringA!.Value, x.FiringB!.Value) <= r).ToList();
            return near.Count == 0 ? real(p, r) : near.Concat(real(p, r)).ToList();
        };
    }

    private static ShootingRangeRecord Row(string id, double west, double east, double n, int distance)
    {
        // the flat course's ground (FixtureCourse.FlatHeight)
        const double h = Terrain.Fixture.FixtureCourse.FlatHeight;
        double firing = n + 10, target = firing - distance;
        return new ShootingRangeRecord(id, ShootingPoint.FromLv95(west, target, h), ShootingPoint.FromLv95(east, target, h), distance, ShootingSide.Right,
            ShootingPoint.FromLv95(west, firing, h), ShootingPoint.FromLv95(east, firing, h), id, ShootingConfidence.Mapped, "", "");
    }
}
