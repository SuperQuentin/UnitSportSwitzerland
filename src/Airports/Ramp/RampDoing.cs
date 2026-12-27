using System;
using System.Collections.Generic;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>What the moving parts of a vehicle do at a moment of a turnaround.</summary>
/// <param name="Up">How far its belt, deck, box or basket is up, 0 to 1, of <paramref name="Lift"/> metres.</param>
/// <param name="Works">Its belt runs, its deck goes up and down, its fluid is on.</param>
/// <param name="Out">Out of the hold.</param>
/// <param name="Full">How many of its carts are loaded.</param>
public readonly record struct RampDoing(float Up, float Lift, bool Works, bool Out, int Full)
{
    /// <summary>The kinds with a part that goes up or turns for their work. A kind that <c>RampRig</c> gives such a part has to be here.</summary>
    public static bool Moves(RampVehicle v) => Raises(v) || v is RampVehicle.FireEngine or RampVehicle.Plough;

    /// <summary>Those of them that raise it beside an aircraft.</summary>
    public static bool Raises(RampVehicle v) => v is RampVehicle.BeltLoader or RampVehicle.ContainerLoader or RampVehicle.Catering or RampVehicle.Deicer;

    /// <summary>What a vehicle of the airfield has its water, its blade or its brush on for.</summary>
    public static bool WorksAt(ServiceAct a) => a is ServiceAct.Spray or ServiceAct.Salute or ServiceAct.Sweep;

    /// <summary>When something is carried into or out of which hold.</summary>
    public static List<(RampTask Hold, double From, double To, bool Out)> Loads(RampTurn turn)
    {
        var l = new List<(RampTask, double, double, bool)>();
        foreach (var c in turn.Cars)
            foreach (var leg in c.Legs)
                if (leg.Job is { Task: RampTask.TrainForward or RampTask.TrainAft } j)
                    l.Add((j.Task == RampTask.TrainForward ? RampTask.HoldForward : RampTask.HoldAft, Math.Max(j.Work, leg.To + 20), j.Done, j.Full.Goes));
        return l;
    }

    /// <param name="t">Seconds on the vehicle's own clock.</param>
    public static RampDoing Of(RampCar car, double t, List<(RampTask Hold, double From, double To, bool Out)> loads)
    {
        var leg = car.LegAt(t);
        int carts = RampKit.Of(car.Vehicle).Carts, full = 0;
        if (leg?.Job is not { } job)
        {
            if (leg == null || carts == 0) return default;
            int k = car.Legs.IndexOf(leg);
            return new(0, 0, false, false, k > 0 && car.Legs[k - 1].Job is { Full.Goes: true } ? carts : 0);
        }
        // cart after cart is loaded, or emptied
        float done = (float)Math.Clamp((t - job.Work) / Math.Max(1, job.Done - job.Work), 0, 1);
        full = job.Full.Goes ? (int)(done * carts + 0.01f) : job.Full.Comes ? carts - (int)(done * carts + 0.01f) : 0;
        if (t < leg.To || leg.Stop is not { } stop || !Raises(car.Vehicle)) return new(0, 0, false, false, full);
        float up = car.Raised(t);
        bool works = car.Vehicle == RampVehicle.Deicer && up >= 1, outward = false;
        foreach (var r in loads) if (r.Hold == job.Task && up >= 1 && t >= r.From && t < r.To) (works, outward) = (true, r.Out);
        return new(up, stop.Point.Y, works, outward, full);
    }
}
