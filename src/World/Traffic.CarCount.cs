using Godot;
using UnitSport.Core;

namespace UnitSport.World;

// --carcount (#2717): every 10 s, the cars round the view, to compare a street's traffic before and after a change
public partial class Traffic
{
    private static readonly bool CarCountOn = CmdArgs.Has("--carcount");
    private double _carCountAt;

    private void PrintCarCount(Vector3 focus)
    {
        if (!CarCountOn || GameClock.Now < _carCountAt) return;
        _carCountAt = GameClock.Now + 10.0;
        int near = 0, mid = 0;
        foreach (var v in _cars)
        {
            float d = MathX.Flat(v.Route.At(0).Pos - focus).Length();
            if (d <= 100f) near++;
            if (d <= 300f) mid++;
        }
        GD.Print($"[traffic] cars round the view at {GameClock.Now:F0} s: {near} within 100 m, {mid} within 300 m, {_cars.Count} in all");
    }
}
