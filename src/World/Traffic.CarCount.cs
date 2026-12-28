using Godot;
using UnitSport.Core;

namespace UnitSport.World;

// --carcount (#2717): every 10 s, the cars round the view, to compare a street's traffic before and after a change
public partial class Traffic
{
    private static readonly bool CarCountOn = CmdArgs.Has("--carcount");
    private double _carCountAt;

    /// <summary>Town cars placed, or taken away, where a focus could see them (#2717: both should stay 0).</summary>
    private int AppearedInView, VanishedInView;

    /// <summary>The longest spawn step (ms) since the last count (#2717: a town's burst must not make a tick jump).</summary>
    private double SpawnStepMs;

    private void PrintCarCount(Vector3 focus)
    {
        if (!CarCountOn || GameClock.Now < _carCountAt) return;
        _carCountAt = GameClock.Now + 10.0;
        int near = 0, near150 = 0, moving150 = 0, mid = 0;
        foreach (var v in _cars)
        {
            float d = MathX.Flat(v.Route.At(0).Pos - focus).Length();
            if (d <= 100f) near++;
            if (d <= 150f) { near150++; if (v.Speed > 1f) moving150++; }
            if (d <= 300f) mid++;
        }
        GD.Print($"[traffic] cars round the view at {GameClock.Now:F0} s: {near} within 100 m, {near150} within 150 m ({moving150} moving), {mid} within 300 m, {_cars.Count} in all, x{PlaceFactor:F2}{(InTown ? $", town, {TownCulled} taken away round a corner, {AppearedInView} appeared and {VanishedInView} vanished in view" : "")}, longest spawn step {SpawnStepMs:F2} ms"); SpawnStepMs = 0;
    }
}
