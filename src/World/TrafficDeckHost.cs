using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Avatar.Transit;
using UnitSport.Player;

namespace UnitSport.World;

/// <summary>
/// A server traffic bus as a deck host on a client (#2105 B1b, <c>docs/plans/transit-boarding.md</c>): walked as the catalog
/// bus it is built from (<see cref="TransitBuses.Walked"/>: its decks, seats and door buttons), each section's deck frame a node
/// in that section of the drawn model (<see cref="TransitBuses.DeckOffset"/>), so the deck goes where <see cref="TrafficView"/>
/// draws the bus, dead reckoned at the simulation clock's now. A child of its head unit; its key is <c>t:</c> + the traffic id,
/// as the server registers it with <see cref="TransitService"/>.
/// </summary>
public partial class TrafficDeckHost : Node3D, IDeckHost
{
    private static readonly Dictionary<TransitVehicleKind, Rideable?> _rides = new();

    /// <summary>The walked bus of a kind, shared (only its seats, decks and box are read).</summary>
    public static Rideable? RideOf(TransitVehicleKind kind)
    {
        if (_rides.TryGetValue(kind, out var known)) return known;
        return _rides[kind] = Rideable.Create(TransitBuses.Walked(kind).Kind);
    }

    public static string KeyOf(uint id) => DeckHosts.Prefix + id;

    private readonly Node3D[] _frames;
    private readonly Node3D[] _units;
    private readonly System.Func<bool> _doors;
    private readonly TransitVehicle _model;
    private TransitService? _service;
    private TransitRecord? _was;
    private AudioStreamPlayer3D? _speaker;
    private readonly BusLine? _line;
    private readonly int _trip;
    private double _displayCheck;
    private double[]? _arrive;

    /// <summary>A display is fed within this distance of the camera (#2105 B3): riders and those at the stop read it.</summary>
    private const float DisplayRange = 40f;

    // the other lines at each line's terminus, worked out once per line
    private static readonly Dictionary<BusLine, World.Stops.LineBadge[]> _connections = new();

    public string DeckKey { get; }
    public Rideable? DeckRide { get; }

    public TrafficDeckHost(uint id, TransitVehicleKind kind, TransitVehicle model, Node3D[] units, System.Func<bool> doors,
        BusLine? line = null, int trip = 0)
    {
        _line = line;
        _trip = trip;
        DeckKey = KeyOf(id);
        Name = "DeckHost";
        DeckRide = RideOf(kind);
        _units = units;
        _doors = doors;
        _model = model;
        _frames = new Node3D[model.Sections.Length];
        for (int k = 0; k < _frames.Length; k++)
        {
            _frames[k] = new Node3D { Name = "DeckFrame", Position = TransitBuses.DeckOffset(kind, k) };
            model.Sections[k].AddChild(_frames[k]);
        }
    }

    public override void _EnterTree()
    {
        DeckHosts.Add(this);
        _service = TransitService.Instance;
        if (_service != null)
        {
            _service.RecordChanged += OnRecord;
            OnRecord(DeckKey);
        }
    }

    public override void _ExitTree()
    {
        DeckHosts.Remove(this);
        if (_service != null) _service.RecordChanged -= OnRecord;
        _service = null;
    }

    /// <summary>
    /// The vehicle's transit record changed (#2105 B2): it kneels while its doors are open at a stop, the closing chime as they start
    /// to shut, the stop lamp and its ding when a rider asks for the next stop. On every peer, from the same record.
    /// </summary>
    private void OnRecord(string key)
    {
        if (key != DeckKey || _service?.RecordOf(key) is not { } r) return;
        bool atStop = r.Doors is TransitDwell.Phase.Opening or TransitDwell.Phase.Open or TransitDwell.Phase.Closing;
        _model.SetKneel(atStop);
        _model.SetStopLamp(r.StopRequested);
        if (_was is { } was)
        {
            if (r.Doors == TransitDwell.Phase.Closing && was.Doors != TransitDwell.Phase.Closing) Play(TransitSounds.Closing);
            if (r.StopRequested && !was.StopRequested) Play(TransitSounds.StopAsked);
            // standing at a stop (#2105 B3): the arrival chime, the display on that stop
            if (r.Doors == TransitDwell.Phase.Opening && was.Doors == TransitDwell.Phase.Driving) Play(TransitSounds.Arrival);
        }
        _was = r;
        _displayCheck = 0;
    }

    public override void _Process(double delta)
    {
        if ((_displayCheck -= delta) > 0) return;
        _displayCheck = 1.0;
        if (_model.Display is not { } display || _line == null || !display.IsVisibleInTree()) return;
        if (GetViewport()?.GetCamera3D() is not { } cam || cam.GlobalPosition.DistanceSquaredTo(display.GlobalPosition) > DisplayRange * DisplayRange)
            return;
        display.Show(LiveView(_line, _trip, _service?.RecordOf(DeckKey), Traffic.BusClock()));
    }

    /// <summary>
    /// What its display shows now (#2105 B3): this run's next stops and terminus with the record's delay; before the bus is on the
    /// contract (it registers at its first stop) its trip from the start, on time.
    /// </summary>
    private World.Stops.NextStopsView LiveView(BusLine line, int trip, TransitRecord? record, double now)
    {
        var tt = line.Timetable;
        int t = System.Math.Clamp(trip, 0, tt.Trips.Count - 1);
        var times = tt.Trips[t].Arrive;
        int next = record?.NextStop ?? 0;
        double delay = record?.DelaySeconds ?? 0;
        long repeat = World.Stops.LiveTrip.Repeat(times, next, delay, now, tt.Period);
        _arrive ??= new double[times.Length];
        for (int k = 0; k < times.Length; k++) _arrive[k] = times[k] + repeat * tt.Period;
        var badge = new World.Stops.LineBadge(line.Number.Length > 0 ? line.Number : line.Name, line.Colour, line.TextColour);
        return World.Stops.LiveTrip.View(badge, line.Destination(trip), line.StopNames, _arrive, next, delay, now, ConnectionsOf(line),
            World.Stops.StopTimes.HourClock(Traffic.BusLocalHourAt(now, line)));
    }

    private static World.Stops.LineBadge[] ConnectionsOf(BusLine line)
    {
        if (_connections.TryGetValue(line, out var known)) return known;
        var last = line.StopNames.Length > 0 ? line.StopNames[^1] : "";
        return _connections[line] = World.Stops.LiveTrip.Connections(last, line.Number,
            Traffic.BusLines.Concat(Traffic.TramLines).Where(l => l != line).Select(l => (l.Number, l.Colour, l.TextColour, l.StopNames)));
    }

    private void Play(AudioStream sound)
    {
        if (DisplayServer.GetName() == "headless") return;
        if (_speaker == null)
        {
            _speaker = new AudioStreamPlayer3D { Name = "Chimes", Bus = Audio.SfxBus.Name, UnitSize = 4f, MaxDistance = 40f, Position = new Vector3(0f, 2.2f, 0f) };
            AddChild(_speaker);
        }
        _speaker.Stream = sound;
        _speaker.Play();
    }

    /// <summary>Its next-stops display (#2105 B3), null on a model without one.</summary>
    public World.Stops.NextStopsDisplay? Display => _model.Display;

    public Node3D? DeckFrame(int section) =>
        section >= 0 && section < _frames.Length && IsInstanceValid(_frames[section]) && _frames[section].IsInsideTree() ? _frames[section] : null;

    // every door together, as the bus's doors open (a deck's door index is a bit)
    public byte DeckDoors => _doors() ? (byte)0xFF : (byte)0;

    public bool DeckReady => _units.Length > 0 && IsInstanceValid(_units[0]) && _units[0].Visible;

    public IEnumerable<CollisionObject3D> DeckHulls
    {
        get
        {
            foreach (var u in _units)
                if (u is CollisionObject3D c && IsInstanceValid(c)) yield return c;
        }
    }
}
