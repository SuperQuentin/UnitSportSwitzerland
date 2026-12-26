using System.Collections.Generic;
using Godot;

namespace UnitSport.Airports.Ramp;

/// <summary>Drawn vehicles that nobody needs now (#2818): the next turnaround one comes near takes them, so that none is made twice.</summary>
public sealed class RampRigs
{
    private const int Most = 6;
    private readonly Dictionary<RampVehicle, Stack<RampRig>> _free = new();

    public int Has(RampVehicle v) => _free.TryGetValue(v, out var free) ? free.Count : 0;

    public RampRig? Take(RampVehicle v)
    {
        if (!_free.TryGetValue(v, out var free) || free.Count == 0) return null;
        var rig = free.Pop();
        rig.Show(default);
        rig.Visible = true;
        return rig;
    }

    public void Give(RampRig rig)
    {
        if (!_free.TryGetValue(rig.Vehicle, out var free)) _free[rig.Vehicle] = free = new Stack<RampRig>();
        if (free.Count < Most) free.Push(rig); else rig.QueueFree();
    }

    public void Clear()
    {
        foreach (var free in _free.Values) foreach (var rig in free) if (GodotObject.IsInstanceValid(rig)) rig.Free();
        _free.Clear();
    }
}
