using System.Collections.Generic;
using Godot;
using UnitSport.Avatar.Transit;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.World;

/// <summary>
/// The server's timetabled buses on the boarding contract (#2105 B1b, <c>docs/plans/transit-boarding.md</c>): one per region's
/// sim (<see cref="Attach"/>), the sim's <see cref="Traffic.Boarding"/>. A bus is registered with <see cref="TransitService"/> the
/// first time it stands at a stop (key <c>t:</c> + its id, as clients draw it: <see cref="TrafficDeckHost"/>); from then on its
/// doors and its dwell are the service's, and its driver waits for <see cref="TransitService.Vehicle.MayLeave"/>. Gone from the
/// sim, it is unregistered by the service (no longer <see cref="ITransitVehicle.Valid"/>).
/// </summary>
public sealed class TrafficTransit : Traffic.IBoarding
{
    private readonly Traffic _sim;
    private readonly WorldOrigin _origin;

    private TrafficTransit(Traffic sim, WorldOrigin origin)
    {
        _sim = sim;
        _origin = origin;
    }

    /// <summary>
    /// The server: a region's sim boards (its buses' ids start at the region's own base, so a key names one bus on the whole
    /// server: two regions' sims count from their own).
    /// </summary>
    public static void Attach(Traffic sim, int region, WorldOrigin origin)
    {
        sim.StartIdsAt((uint)(region & 0x3FF) << 22);
        sim.Boarding = new TrafficTransit(sim, origin);
    }

    private static TransitService.Vehicle? Of(uint id) => TransitService.Instance?.OfKey(TrafficDeckHost.KeyOf(id));

    public void Arrived(uint id, int stop, double departAt, double late)
    {
        if (TransitService.Instance is not { } service) return;
        var v = Of(id);
        if (v == null)
        {
            int i = _sim.BusIndexOf(id);
            if (i < 0) return;
            var bus = _sim.BusAt(i);
            if (bus.Line < 0 || bus.Line >= Traffic.BusLines.Count) return;
            v = service.Register(new Bus(_sim, _origin, id, bus.Trolleybus ? TransitVehicleKind.Trolleybus18 : TransitVehicleKind.Bus12),
                LineOf(Traffic.BusLines[bus.Line]));
        }
        v.Arrived(stop, departAt);
        v.SetDelay(late);
    }

    public bool MayLeave(uint id) => Of(id)?.MayLeave ?? true;

    public void Departing(uint id, int next, double late)
    {
        if (Of(id) is not { } v) return;
        v.Departing(next);
        v.SetDelay(late);
    }

    public bool Boarded(uint id) => Of(id)?.Boarded ?? false;

    public bool Serves(uint id, int stop)
    {
        var v = Of(id);
        ServiceLine? line = v?.Line;
        if (line == null)
        {
            int i = _sim.BusIndexOf(id);
            if (i < 0) return true;
            int index = _sim.BusAt(i).Line;
            if (index < 0 || index >= Traffic.BusLines.Count) return true;
            line = LineOf(Traffic.BusLines[index]);
        }
        int last = line.Stops.Length - 1;
        bool requested = v is { StopRequested: true } && v.NextStop == stop;
        return StopRules.Serves(stop, last, requested, stop >= 0 && stop <= last && Waiting(line.Stops[stop]));
    }

    /// <summary>Anyone on foot waiting at a stop (players and bots, #837): near its pole and not walking off (<see cref="StopRules.Waiting"/>).</summary>
    private bool Waiting(ServiceStop stop)
    {
        if (TransitService.Instance is not { } service) return false;
        var pole = _origin.ToWorld(stop.At);
        foreach (var p in service.Players)
        {
            if (!GodotObject.IsInstanceValid(p) || p.Aboard || p.Ride != RideKind.OnFoot || p.RidingWith != 0) continue;
            var at = _origin.ToWorld(p.Global);
            if (Mathf.Abs(at.Y - pole.Y) > 6f) continue;
            var v = p.WorldVelocity;
            if (StopRules.Waiting(at.X - pole.X, at.Z - pole.Z, v.X, v.Z)) return true;
        }
        return false;
    }

    private static readonly Dictionary<BusLine, ServiceLine> _lines = new();

    /// <summary>A bus line as the contract sees it: its stops' names and where they are on its route.</summary>
    private static ServiceLine LineOf(BusLine line)
    {
        if (_lines.TryGetValue(line, out var known)) return known;
        var stops = new ServiceStop[line.Timetable.StopAt.Length];
        for (int s = 0; s < stops.Length; s++)
        {
            string name = s < line.StopNames.Length ? line.StopNames[s] : $"{line.Name} {s + 1}";
            GlobalPos at = s < line.StopPoints.Length ? line.StopPoints[s] : Nearest(line, line.Timetable.StopAt[s]);
            stops[s] = new ServiceStop(name, at);
        }
        return _lines[line] = new ServiceLine(TransitKind.Bus, line.Number.Length > 0 ? line.Number : line.Name, stops);
    }

    /// <summary>The point <paramref name="along"/> m along the line's route (its stop's pole where the data gives none).</summary>
    private static GlobalPos Nearest(BusLine line, double along)
    {
        int n = System.Math.Min(line.RouteAt.Length, line.Route.Length);
        if (n == 0) return default;
        for (int k = 1; k < n; k++)
        {
            if (line.RouteAt[k] < along) continue;
            double span = line.RouteAt[k] - line.RouteAt[k - 1];
            double u = span < 1e-6 ? 0 : (along - line.RouteAt[k - 1]) / span;
            var a = line.Route[k - 1];
            var b = line.Route[k];
            var (ea, eb) = (a.Ecef, b.Ecef);
            return GlobalPos.On(a.Body, new Terrain.Format.EcefPos(ea.X + (eb.X - ea.X) * u, ea.Y + (eb.Y - ea.Y) * u, ea.Z + (eb.Z - ea.Z) * u));
        }
        return line.Route[n - 1];
    }

    /// <summary>A sim's bus as a transit vehicle: where its middle is, the walked bus it is, its doors (the sim's, set by the service).</summary>
    private sealed class Bus(Traffic sim, WorldOrigin origin, uint id, TransitVehicleKind kind) : ITransitVehicle
    {
        public string DeckKey { get; } = TrafficDeckHost.KeyOf(id);

        public GlobalPos Global
        {
            get
            {
                int i = sim.BusIndexOf(id);
                if (i < 0) return default;
                var b = sim.BusAt(i);
                // its head is its first section's middle: back to the middle of the whole bus
                float back = b.Length * 0.5f - TransitBuses.Spec(kind).SectionLengths[0] * 0.5f;
                return origin.ToGlobal(b.Car.Head - b.Car.Forward.Normalized() * back);
            }
        }

        public Rideable Ride => TrafficDeckHost.RideOf(kind)!;

        public byte Doors
        {
            get
            {
                int i = sim.BusIndexOf(id);
                return i >= 0 && sim.BusAt(i).Doors ? (byte)0xFF : (byte)0;
            }
            set => sim.SetBusDoors(id, value != 0);
        }

        public float Speed
        {
            get
            {
                int i = sim.BusIndexOf(id);
                return i >= 0 ? sim.BusAt(i).Car.Speed : 0f;
            }
        }

        public bool Valid => GodotObject.IsInstanceValid(sim) && sim.IsInsideTree() && sim.BusIndexOf(id) >= 0 && TrafficDeckHost.RideOf(kind) != null;
    }
}
