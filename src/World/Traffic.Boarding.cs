using Godot;

namespace UnitSport.World;

/// <summary>
/// The timetabled buses on the boarding contract (#2105 B1b, <c>docs/plans/transit-boarding.md</c>): on the server the bus driver
/// (<see cref="TransitLimit"/>) tells <see cref="Boarding"/> when a bus stands at a stop and leaves it, waits for its
/// <see cref="IBoarding.MayLeave"/> (the doors are the service's: <see cref="SetBusDoors"/>), and never snaps, drops or ends the trip
/// of a bus with riders aboard (<see cref="IBoarding.Boarded"/>). <see cref="TrafficTransit"/> is the one implementation.
/// </summary>
public partial class Traffic
{
    /// <summary>What the bus driver asks of the boarding service, by the bus's id (the one the server sends it by).</summary>
    public interface IBoarding
    {
        /// <summary>
        /// Standing at stop <paramref name="stop"/>, due to leave at <paramref name="departAt"/> (the simulation clock),
        /// <paramref name="late"/> s behind its timetable (ahead if negative; #2105 B3: the displays' delay).
        /// </summary>
        void Arrived(uint id, int stop, double departAt, double late);
        /// <summary>Its dwell is over and its doors shut: it may go (true for a bus the service does not know).</summary>
        bool MayLeave(uint id);
        /// <summary>Leaving for stop <paramref name="next"/>, <paramref name="late"/> s behind its timetable.</summary>
        void Departing(uint id, int next, double late);
        /// <summary>Anyone aboard: never snapped, dropped or ended.</summary>
        bool Boarded(uint id);
        /// <summary>
        /// Whether it stands at stop <paramref name="stop"/> (#2105 B2, <see cref="StopRules"/>): its ends always, else only when a rider
        /// asked or someone waits there; otherwise it goes through.
        /// </summary>
        bool Serves(uint id, int stop);
    }

    /// <summary>The server's boarding service, null where nobody boards (a client, offline, a probe).</summary>
    public IBoarding? Boarding { get; set; }

    /// <summary>The ids this sim hands out from now on start past <paramref name="first"/> (a server region's own range, #2105 B1b).</summary>
    public void StartIdsAt(uint first)
    {
        if (_nextId < first) _nextId = first;
    }

    /// <summary>The index of the bus with id <paramref name="id"/> in <see cref="BusAt"/>, or -1.</summary>
    public int BusIndexOf(uint id)
    {
        for (int i = 0; i < _buses.Count; i++)
            if (_buses[i].Id == id) return i;
        return -1;
    }

    /// <summary>A bus's next stop and whether it stands there now (the boarding service's view of its pilot).</summary>
    public (int Next, bool Standing) BusStopState(int i) => (_buses[i].Bus!.Next, !double.IsNaN(_buses[i].Bus!.StandSince));

    /// <summary>
    /// The boarding service sets a bus's doors (#2105): what <see cref="BusAt"/> sends from now on and the model shows, instead of
    /// "open while it stands".
    /// </summary>
    public void SetBusDoors(uint id, bool open)
    {
        int i = BusIndexOf(id);
        if (i < 0) return;
        var b = _buses[i];
        var ride = b.Bus!;
        if (ride.ServiceDoors == open) return;
        ride.ServiceDoors = open;
        b.Model?.SetDoors(open);
    }

    private bool BoardedBus(Vehicle b) => Boarding != null && b.Bus is { Tram: false, Train: false } && Boarding.Boarded(b.Id);
}
