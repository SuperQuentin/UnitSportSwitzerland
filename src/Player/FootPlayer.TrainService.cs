using System.Collections.Generic;
using Godot;
using UnitSport.Core;
using UnitSport.World;
using UnitSport.World.Rail;

namespace UnitSport.Player;

/// <summary>
/// Driving a timetabled trip (#76 T3, plan <c>docs/plans/timetabled-trains.md</c> §3). Standing at a platform a train line
/// stops at, the cab lists the trips leaving within 15 minutes; the engine switch (Z, pad D-pad up, VR the desk's service
/// button) takes the soonest: the server grants it (<see cref="TrainService"/>), every peer drops its AI copy, and the train
/// follows the trip's mapped route through the switches (<see cref="TrackPath.Follow"/>). Each stop is rated on arrival and
/// departure (<see cref="TrainServiceRating"/>): punctuality, the head's distance from the board (past the platform: missed),
/// the peak braking coming in; a stop counts only once the doors opened and shut. At the last stop the sheet goes to the
/// server and shows; the engine switch twice ends the trip early, as leaving the cab does. A bot drives one through the same
/// methods (<see cref="TakeService"/>, <see cref="TrainDoors"/>) with <see cref="TrainDriver.Service"/>.
/// </summary>
public partial class FootPlayer
{
    /// <summary>A trip being driven: the plan, where it is, what was rated.</summary>
    public sealed class ServiceRun
    {
        public required TrainServicePlan Plan;
        /// <summary>The stop it heads for (or stands at).</summary>
        public int Next;
        /// <summary>When it came to a stand at <see cref="Next"/> (sim s; NaN moving), and how it stood there.</summary>
        public double StoodAt = double.NaN;
        public float StoodOff = float.NaN;
        public bool StoodOverrun;
        /// <summary>The doors opened at this stop, and shut after.</summary>
        public bool DoorsOpened, DoorsShut;
        /// <summary>When a scripted driver opened them (sim s).</summary>
        public double OpenedAt = double.NaN;
        /// <summary>The peak service deceleration since it left the last stop (m/s²).</summary>
        public float Peak;
        /// <summary>The head along the plan (m), NaN off it; the board of <see cref="Next"/> ahead (m, + ahead).</summary>
        public float Along = float.NaN, ToBoard = float.NaN;
        public readonly List<RatedStop> Rated = new();
        public bool Finished;
    }

    /// <summary>The train's doors asked open (a scripted driver reads it, #76 T3).</summary>
    public bool TrainDoorsOpen => _ride is Train { DoorsWanted: true };
    /// <summary>The doors still moving or open (the traction waits for them).</summary>
    public bool TrainDoorsMoving => _ride is Train { Doors: > 0f };

    /// <summary>The trip this driver drives (#76 T3), or null.</summary>
    public ServiceRun? Service { get; private set; }

    /// <summary>The trips this train could take where it stands (refreshed each second while standing at a platform).</summary>
    public readonly List<TrainServiceOffer> ServiceOffers = new();

    /// <summary>The last finished trip's sheet (shown at the terminus; a check reads it).</summary>
    public ServiceSheet? LastSheet { get; private set; }

    private double _offersAt, _endAskedAt = double.NegativeInfinity;
    private float _lastSpeed;
    private (int Line, long Trip)? _asking;
    private bool _serviceHooked;

    /// <summary>The engine switch in a train (Z, D-pad up, VR the desk's service button): take the soonest trip, or end it (twice).</summary>
    private void ServicePressed()
    {
        if (Service is { } run)
        {
            double now = Traffic.BusClock();
            if (now - _endAskedAt > 3.0)
            {
                _endAskedAt = now;
                Announce("Press again to end the service", false);
                return;
            }
            EndService(completed: false);
            return;
        }
        if (ServiceOffers.Count == 0)
        {
            Announce(_ride is Train { Dynamics.Speed: var v } && Mathf.Abs(v) >= 0.1f ? "Stop at a platform to take a service" : "No service leaves this platform soon", false);
            return;
        }
        TakeService(ServiceOffers[0]);
    }

    /// <summary>Asks the server for <paramref name="offer"/>'s trip; on its yes the trip is this train's (a bot's way too).</summary>
    public void TakeService(TrainServiceOffer offer)
    {
        if (TrainService.Instance is not { } svc || _ride is not Train) return;
        if (!_serviceHooked) { svc.Answered += ServiceAnswered; _serviceHooked = true; }
        _asking = (offer.Line, offer.Trip);
        _offerStop = offer.Stop;
        svc.Ask(offer.Line, offer.Trip);
    }

    private int _offerStop;

    private void ServiceAnswered(int line, long trip, bool ok)
    {
        if (_asking != (line, trip)) return;
        _asking = null;
        if (!ok) { Announce("Someone else drives that train", false); return; }
        if (_ride is not Train { Path: { } path } || World.Traffic.Current?.TrainServicePlanOf(line, trip, _offerStop) is not { } plan)
        {
            TrainService.Instance?.Release(line, trip);
            Announce("That service's route is not loaded here", false);
            return;
        }
        // a relief card's trip (#2394) is handed back at the card's stop: the trip ends there
        if (TrainService.ReservationOf(line, trip) is { } hold && hold.Until > plan.From && hold.Until < plan.Last)
        {
            int last = hold.Until;
            while (last > plan.From && float.IsNaN(plan.Board[last])) last--;
            if (last > plan.From) plan.Last = last;
        }
        // the route loaded here stops short of the card's stop: driven, it is handed back early, and the card pays nothing
        if (TrainService.ReservationOf(line, trip) is { } short_ && short_.Until > plan.Last)
            Announce($"This route ends before {(short_.Until < plan.Names.Length ? plan.Names[short_.Until] : "the card's stop")} here: the relief card will not pay", false);
        Service = new ServiceRun { Plan = plan, Next = plan.From, StoodAt = Traffic.BusClock(), DoorsOpened = false };
        path.SetFollow(plan.Follow);
        _lastSpeed = 0f;
        Announce($"In service: {plan.Number} to {plan.Destination}, dep. {plan.Names[plan.From]} in {Countdown(plan.Depart[plan.From] - Traffic.BusClock())}", true);
    }

    /// <summary>Ends the trip: its sheet to the server (and on screen), the trip free again, the route the driver's own.</summary>
    public void EndService(bool completed)
    {
        if (Service is not { } run) return;
        Service = null;
        var plan = run.Plan;
        var sheet = new ServiceSheet
        {
            Line = plan.Number, Destination = plan.Destination, Trip = plan.Trip, LineIndex = plan.Line, Driver = Name, EndedAt = Traffic.BusClock(),
            Completed = completed, EndStop = completed ? plan.Last : -1, Stops = run.Rated,
        };
        LastSheet = sheet;
        if (_ride is Train { Path: { } path }) path.SetFollow(null);
        if (TrainService.Instance is { } svc)
        {
            if (run.Rated.Count > 0) svc.Submit(sheet);
            svc.Release(plan.Line, plan.Trip);
        }
        Announce(sheet.Text(), true);
    }

    /// <summary>
    /// The trip's step, after the train moved (from <see cref="TrainPhysics"/>): the offers while standing with none, the head
    /// along the plan, arrival, the dwell, departure and the terminus.
    /// </summary>
    private void ServiceStep(float dt, Train train, TrackPath path)
    {
        var dyn = train.Dynamics;
        float speed = Mathf.Abs(dyn.Speed);
        double now = Traffic.BusClock();
        if (Service is not { } run)
        {
            // the offers, once a second while standing
            if (speed < 0.1f && now - _offersAt > 1.0 && World.Traffic.Current is { } traffic)
            {
                _offersAt = now;
                traffic.TrainServiceOffers(path.At(0).Pos, now, ServiceOffers);
            }
            else if (speed >= 0.1f) ServiceOffers.Clear();
            return;
        }
        var plan = run.Plan;
        // braking coming in (the emergency brake not counted)
        float decel = dt > 0f ? (_lastSpeed - speed) / dt : 0f;
        _lastSpeed = speed;
        if (!dyn.Emergency && decel > run.Peak && speed > 0.3f) run.Peak = decel;
        run.Along = plan.Along(path.Piece.Id, path.Forward, path.Arc);
        int s = run.Next;
        run.ToBoard = float.IsNaN(run.Along) ? float.NaN : plan.Board[s] - run.Along;
        bool standing = speed < 0.1f;
        if (double.IsNaN(run.StoodAt))
        {
            if (float.IsNaN(run.ToBoard)) return;
            // past the platform's end moving: the stop is missed
            if (-run.ToBoard > plan.Beyond[s] + 1f)
            {
                Rate(run, s, double.NaN, double.NaN, float.NaN, overrun: true);
                NextStop(run);
                return;
            }
            // at a stand by the platform: arrived
            if (standing && run.ToBoard < 120f)
            {
                run.StoodAt = now;
                run.StoodOff = -run.ToBoard;
                run.StoodOverrun = -run.ToBoard > plan.Beyond[s];
                run.DoorsOpened = run.DoorsShut = false;
            }
            return;
        }
        // a trip taken standing at its first stop: where the head stands, once it is known along the plan
        if (float.IsNaN(run.StoodOff) && standing && !float.IsNaN(run.ToBoard))
        {
            run.StoodOff = -run.ToBoard;
            run.StoodOverrun = -run.ToBoard > plan.Beyond[s];
        }
        // standing at the stop: the doors open, then shut
        if (train.DoorsWanted) run.DoorsOpened = true;
        else if (run.DoorsOpened) run.DoorsShut = true;
        if (s == plan.Last && run.DoorsOpened)
        {
            Rate(run, s, run.StoodAt - plan.Arrive[s], double.NaN, run.StoodOff, run.StoodOverrun);
            run.Finished = true;
            EndService(completed: true);
            return;
        }
        // the doors worked: the stop is done, the way on is to the next stop's board
        bool leaving = run.DoorsOpened && run.DoorsShut && s != plan.Last;
        if (leaving && !float.IsNaN(run.Along))
        {
            int n = s + 1;
            while (n <= plan.Last && float.IsNaN(plan.Board[n])) n++;
            if (n <= plan.Last) run.ToBoard = plan.Board[n] - run.Along;
        }
        // it moved off again: departed (re-placed short of the board before the doors worked, it is still coming in)
        if (!standing && speed > 0.5f)
        {
            if (!leaving && run.ToBoard > 3f) { run.StoodAt = double.NaN; return; }
            bool worked = run.DoorsOpened && run.DoorsShut;
            double arrive = s == plan.From ? double.NaN : run.StoodAt - plan.Arrive[s];
            Rate(run, s, arrive, now - plan.Depart[s], worked ? run.StoodOff : float.NaN, run.StoodOverrun);
            NextStop(run);
        }
    }

    private void Rate(ServiceRun run, int s, double arriveLate, double departLate, float off, bool overrun)
    {
        var stop = new RatedStop(run.Plan.Names[s], arriveLate, departLate, off, overrun, run.Peak > 0f ? run.Peak : float.NaN);
        run.Rated.Add(stop);
        GD.Print($"[trainservice] {Name} {run.Plan.Number} at {stop.Name}: arr {TrainServiceRating.Lateness(arriveLate)}, dep {TrainServiceRating.Lateness(departLate)}, "
            + $"board {(float.IsNaN(off) ? "-" : off.ToString("+0.00;-0.00", System.Globalization.CultureInfo.InvariantCulture))} m{(overrun ? " overrun" : "")}, peak {run.Peak:0.00} m/s², score {TrainServiceRating.Score(stop)}");
    }

    private static void NextStop(ServiceRun run)
    {
        run.StoodAt = double.NaN;
        run.Peak = 0f;
        run.DoorsOpened = run.DoorsShut = false;
        // the next stop this piece holds
        int n = run.Next + 1;
        while (n < run.Plan.Board.Length && float.IsNaN(run.Plan.Board[n])) n++;
        run.Next = n;
        if (n > run.Plan.Last) run.Finished = true;
    }

    /// <summary>"4 min", "1:20", "now": a time to come as the cab shows it (relative only: the user's rule).</summary>
    private static string Countdown(double s)
    {
        if (s <= 0) return "now";
        int t = (int)System.Math.Round(s);
        return t >= 600 ? $"{t / 60} min" : $"{t / 60}:{t % 60:00}";
    }

    /// <summary>The service's lines on the cab's HUD: the offer to take, or the next stop, its time and the board's distance.</summary>
    private void ServiceHud(System.Text.StringBuilder into)
    {
        // rebuilt four times a second (the times it shows change by the second), appended from the cache otherwise
        double now = Traffic.BusClock();
        if (now - _serviceHudAt < 0.25 && now >= _serviceHudAt) { into.Append(_serviceHudText); return; }
        _serviceHudAt = now;
        var t = _serviceHudBuild.Clear();
        ServiceHudText(t, now);
        if (!t.Equals(_serviceHudText)) _serviceHudText = t.ToString();
        into.Append(_serviceHudText);
    }

    private double _serviceHudAt = double.NegativeInfinity;
    private string _serviceHudText = "";
    private readonly System.Text.StringBuilder _serviceHudBuild = new();

    private void ServiceHudText(System.Text.StringBuilder t, double now)
    {
        if (Service is { } run)
        {
            var p = run.Plan;
            int s = System.Math.Min(run.Next, p.Last);
            t.AppendLine().Append(p.Number).Append(' ').Append(p.Destination).Append(":   ").Append(p.Names[s]);
            if (p.Tracks[s].Length > 0) t.Append(" track ").Append(p.Tracks[s]);
            if (!double.IsNaN(run.StoodAt))
            {
                double late = now - p.Depart[s];
                t.Append(s == p.Last ? "   open the doors" : late < 0 ? $"   dep. in {Countdown(-late)}" : $"   dep. {TrainServiceRating.Lateness(late)} late");
                if (s != p.Last && !(run.DoorsOpened && run.DoorsShut)) t.Append(run.DoorsOpened ? "   shut the doors" : "   open the doors");
            }
            else
            {
                double late = now - p.Arrive[s];
                t.Append(late < 0 ? $"   arr. in {Countdown(-late)}" : $"   arr. {TrainServiceRating.Lateness(late)} late");
                t.Append(float.IsNaN(run.ToBoard) ? "   off the route" : $"   board {Mathf.RoundToInt(run.ToBoard)} m");
            }
            return;
        }
        if (ServiceOffers.Count == 0) return;
        var o = ServiceOffers[0];
        t.AppendLine().Append(InputHints.Format("{engine_toggle} take ")).Append(o.Number).Append(' ').Append(o.Destination)
            .Append(" (dep. in ").Append(Countdown(o.DepartAt - now)).Append(')');
        if (ServiceOffers.Count > 1) t.Append("   then ").Append(ServiceOffers[1].Number).Append(' ').Append(ServiceOffers[1].Destination);
    }
}
