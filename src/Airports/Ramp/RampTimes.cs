using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Airports.Flights;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>A vehicle at its place: from when it stands there to when it leaves, seconds after on blocks (before off blocks, when it is a lone departure's).</summary>
/// <param name="Work">When its work begins and ends; it gets ready before and packs up after.</param>
/// <param name="Full">A train: loaded when it comes, and when it goes.</param>
public readonly record struct RampJob(RampTask Task, double From, double To, double Work, double Done, (bool Comes, bool Goes) Full = default);

/// <summary>What is known of a stay on a stand.</summary>
/// <param name="Seats">Of the aircraft.</param>
/// <param name="Off">Seconds from on to off blocks; null: it stays.</param>
/// <param name="In">It came in with people or cargo to unload; false: it stood there already.</param>
/// <param name="Ways">Doors people use at once.</param>
/// <param name="Ice">Seconds it is de-iced before it goes, when all else is done; 0: not (<see cref="WinterNeeds"/>).</param>
public readonly record struct RampStay(int Seats, bool Wide, bool Cargo, bool In, double? Off, int Ways, double Ice = 0)
{
    /// <summary>A type's usual one: seats by its cabin's floor (an A320 has 156), <paramref name="minutes"/> from on to off blocks.</summary>
    public static RampStay Of(Fleet.AircraftType t, double? minutes, bool arrives = true, bool cargo = false) =>
        new((int)(t.Length * t.Width * (t.Size > StandSize.C ? 0.95 : 1.05)), t.Size > StandSize.C, cargo, arrives, minutes * 60, 1);
}

/// <summary>
/// The turnaround's times (#2818): what is done when, worked out from the flight. The rates and set-up times are the A320 manual's
/// (section 5-2, a full turnaround of 44 minutes); with less time than all that needs, everything goes as much quicker; with more, what
/// is for the arrival is done after it and what is for the departure before that.
/// </summary>
public static class RampTimes
{
    /// <summary>People a minute through a door, out and in; bags: kilos a minute out and in, a bag; minutes a container.</summary>
    private const double Out = 20, In = 12, BagOut = 150, BagIn = 120, Bag = 15, Container = 1.5, PerContainer = 28;
    /// <summary>Minutes: a vehicle or a door made ready, and packed up; the last people seated; a trolley changed.</summary>
    private const double Ready = 2, Pack = 1.5, Seated = 2, Trolley = 1.2;
    /// <summary>Litres a minute, one hose; a seat.</summary>
    private const double Flow = 1250;
    /// <summary>With this much time between unloading and loading the loaders do not wait there, minutes.</summary>
    private const double Long = 35;

    public static double Deplaning(in RampStay s) => s.Cargo ? 0 : s.Seats / Out / s.Ways;
    public static double Boarding(in RampStay s) => s.Cargo ? 0 : s.Seats / In / s.Ways + Seated;
    private static double Bags(in RampStay s, bool load) => s.Cargo ? 25 : s.Wide ? Math.Max(4, Math.Ceiling(s.Seats / PerContainer / 2) * Container)
        : Math.Clamp(s.Seats * 0.8 * Bag / (load ? BagIn : BagOut) / (s.Seats < 100 ? 1 : 2), 3, 14);
    private static double Fuelling(in RampStay s) => Math.Clamp(s.Seats * (s.Wide ? 260 : 120) / (Flow * (s.Wide ? 2 : 1)), 5, 35);

    /// <summary>Minutes from on to off blocks that nothing has to be hurried in.</summary>
    public static double Needed(in RampStay s)
    {
        double services = Math.Max(Math.Max(Ready + Fuelling(s), Cleaning(s)), Catering(s));
        return Math.Max(3 + Deplaning(s) + services + Boarding(s) + 5, 3 + Bags(s, false) + Bags(s, true) + 11);
    }
    private static double Cleaning(in RampStay s) => s.Cargo ? 0 : Math.Clamp(s.Seats / 15.0, 3, 25);
    private static double Front(in RampStay s) => Ready + Pack + Trolley * Math.Max(1, Math.Round(s.Seats * (s.Wide ? 0.05 : 0.027)));
    private static double Rear(in RampStay s) => Ready + Pack + Trolley * Math.Max(1, Math.Round(s.Seats * (s.Wide ? 0.06 : 0.047)));
    private static double Catering(in RampStay s) => s.Cargo ? 0 : s.Wide ? Math.Max(Front(s), Rear(s)) : Front(s) + 2 + (s.Seats > 60 ? Rear(s) : 0);

    /// <summary>How much quicker than without hurry everything goes, 0.35 to 1.</summary>
    public static double Hurry(in RampStay s) => s.In && s.Off is { } off && off / 60 < Needed(s) ? Math.Max(0.35, off / 60 / Needed(s)) : 1;

    /// <summary>The jobs in the order they begin; for a lone departure all times are before off blocks (negative).</summary>
    public static List<RampJob> Of(RampStay s, RampLayout l)
    {
        // de-icing takes the last minutes: all else is done so much sooner
        double ice = s.Off != null ? s.Ice / 60 : 0;
        if (ice > 0) s = s with { Off = s.In ? s.Off - s.Ice : s.Off };
        double need = Needed(s), have = s.Off is { } o ? o / 60 : double.PositiveInfinity;
        double k = Hurry(s);
        bool leaves = s.Off != null, late = leaves && (!s.In || have > need + 40);
        double off = s.In ? have : -ice;
        var jobs = new List<RampJob>();
        // after on blocks, before off blocks: minutes to seconds, hurried
        double A(double m) => m * k * 60;
        double D(double m) => leaves ? off * 60 - m * k * 60 : double.PositiveInfinity;
        void Add(RampTask t, double from, double to, double work, double done, (bool, bool) full = default)
        {
            if (l.For(t) != null && to > from) jobs.Add(new(t, from, to, work, done, full));
        }

        double bagsIn = Bags(s, false), bagsOut = Bags(s, true), empty = 3 + Deplaning(s), board = 4 + Boarding(s);
        // power until the engines or its own take over
        if (s.In) Add(RampTask.Power, A(1), leaves && have < 180 ? D(4.5) : A(45), A(1.5), leaves && have < 180 ? D(5) : A(44.5));
        if (leaves && (!s.In || have >= 180)) Add(RampTask.Power, D(50), D(4.5), D(49.5), D(5));

        foreach (var h in l.Holds)
        {
            var train = h.Task == RampTask.HoldForward ? RampTask.TrainForward : RampTask.TrainAft;
            double unloaded = 3.2 + bagsIn, loading = 6.5 + bagsOut;
            bool stays = s.In && leaves && have * 60 - A(unloaded) - (have * 60 - D(loading)) < Long * 60;
            if (stays) Add(h.Task, A(1.6), D(5.2), A(3), D(6));
            else
            {
                if (s.In) Add(h.Task, A(1.6), A(unloaded + 1.4), A(3), A(unloaded));
                if (leaves) Add(h.Task, D(loading + 3), D(5.2), D(loading + 1), D(6));
            }
            // empty carts come for what is unloaded; full ones with what goes
            if (s.In) Add(train, A(2.4), A(unloaded + 0.3), A(3), A(unloaded), (false, true));
            if (leaves) Add(train, D(loading + 0.6), D(6), D(loading), D(6.4), (true, false));
        }

        // between the last one out and the first one in
        double from = late ? 0 : empty;
        double T(double after, double length) => late ? D(board + Math.Max(length, 0) - after + from) : A(after);
        if (!s.Cargo && (s.In || leaves))
        {
            double all = Catering(s), a = from - 1, front = Front(s), rear = Rear(s);
            if (late) a = from;
            double End(double m) => T(m, all);
            if (s.In && !leaves) { }   // what stays is supplied before it goes
            else if (s.Wide)
            {
                Add(RampTask.CaterFront, End(a), End(a + front), End(a + Ready), End(a + front - Pack));
                Add(RampTask.CaterRear, End(a + 1), End(a + 1 + rear), End(a + 1 + Ready), End(a + 1 + rear - Pack));
            }
            else
            {
                Add(RampTask.CaterFront, End(a), End(a + front), End(a + Ready), End(a + front - Pack));
                if (s.Seats > 60) Add(RampTask.CaterRear, End(a + front + 2), End(a + front + 2 + rear), End(a + front + 2 + Ready), End(a + front + 2 + rear - Pack));
            }
            double clean = Cleaning(s);
            if (s.In) Add(RampTask.Clean, A(empty - 1.5), A(empty + clean + 1), A(empty), A(empty + clean));
        }
        if (leaves)
        {
            double fuel = Ready + Fuelling(s) + Pack, at = late ? from : from - 1;
            Add(RampTask.Fuel, T(at, fuel), T(at + fuel, fuel), T(at + Ready, fuel), T(at + fuel - Pack, fuel));
            // the tug is there while it is sprayed, and pushes at the end
            Add(RampTask.Push, D(9), D(0) + ice * 60, D(4) + ice * 60, D(0) + ice * 60);
            if (ice > 0)
                foreach (var stop in l.Ice) Add(stop.Task, D(3), D(0) + ice * 60 - 150, D(2.2), D(0) + ice * 60 - 170);
        }
        if (!s.Cargo && s.In)
        {
            Add(RampTask.Waste, A(1.8), A(9.3), A(3.8), A(7.8));
            Add(RampTask.Water, A(11), A(18), A(13), A(17));
        }
        jobs.Sort((a, b) => a.From != b.From ? a.From.CompareTo(b.From) : a.Task.CompareTo(b.Task));
        return jobs;
    }
}
