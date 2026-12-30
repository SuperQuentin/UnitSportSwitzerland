using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Terrain;

namespace UnitSport.World.Ropeways;

/// <summary>A cabin as something one walks into: its deck is all it has.</summary>
public sealed class CabinRide : Rideable
{
    private static readonly Dictionary<CabinShape, CabinRide> Made = new();
    private readonly VehicleDeck[] _decks;
    private readonly CabinShape _shape;

    private CabinRide(CabinShape shape) => (_shape, _decks) = (shape, [shape.Deck()]);

    public static CabinRide Of(CabinShape shape) => Made.TryGetValue(shape, out var had) ? had : Made[shape] = new CabinRide(shape);

    public override RideKind Kind => RideKind.OnFoot;
    public override string Label => _shape.Bench > 0 ? "Gondola" : "Cable car";
    public override string Blurb => "";
    public override VehicleDeck[] Decks => _decks;
    public override Node3D BuildVisual(int riderIndex, Outfit outfit = default) => CabinModel.Create(_shape);
    public override void Step(in RideInput input, in RideGround ground, float dt, ref RideMotion motion) { }
}

/// <summary>One carrier near by as a cabin to walk into: where the clock has it, its doors by the clock, on every peer.</summary>
public partial class CabinHost : Node3D, IDeckHost
{
    /// <summary>How every cabin's key begins; then the line's id and the carrier.</summary>
    public const string KeyPrefix = DeckHosts.Prefix + "lift_";

    public static string KeyOf(int line, int carrier) => FormattableString.Invariant($"{KeyPrefix}{line}_{carrier}");

    /// <summary>The line and the carrier somebody is aboard of, from their <c>DeckOn</c>; null when it is no cabin.</summary>
    public static (int Line, int Carrier)? Parse(string deck)
    {
        if (!deck.StartsWith(KeyPrefix, StringComparison.Ordinal)) return null;
        var rest = deck.AsSpan(KeyPrefix.Length);
        int cut = rest.LastIndexOf('_');
        return cut > 0 && int.TryParse(rest[..cut], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int line)
            && int.TryParse(rest[(cut + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int carrier) ? (line, carrier) : null;
    }

    public required RopewayLine Line { get; set; }
    public required int Carrier { get; init; }
    public required CabinShape Shape { get; init; }
    internal CabinModel? Model;
    private bool _placed;

    public string DeckKey { get; init; } = "";
    public Rideable? DeckRide => CabinRide.Of(Shape);
    public Node3D? DeckFrame(int section) => section == 0 && IsInsideTree() ? this : null;
    public byte DeckDoors { get; private set; }
    public bool DeckReady => _placed;
    public IEnumerable<CollisionObject3D> DeckHulls => [];
    private WorldOrigin? _origin;

    /// <summary>By the clock: from its places a moment before and after now, at the pace its lift runs.</summary>
    public Vector3? DeckVelocity
    {
        get
        {
            if (_origin is not { } origin) return null;
            const double Around = 0.05;
            double time = RopewayService.TimeOf(Line);
            Vector3 At(double t)
            {
                var (e, n, alt, _, _, _) = RopewayMotion.Place(Line, Carrier, t);
                return origin.ToWorld(e, n, alt);
            }
            return (At(time + Around) - At(time - Around)) * (float)(RopewayService.RateOf(Line) / (2 * Around));
        }
    }

    /// <summary>Puts it where its lift has it now.</summary>
    internal void Pose(WorldOrigin origin)
    {
        _origin = origin;
        double time = RopewayService.TimeOf(Line);
        var (e, n, alt, de, dn, _) = RopewayMotion.Place(Line, Carrier, time);
        GlobalTransform = new Transform3D(new Basis(Vector3.Up, Mathf.Atan2(-de, dn)), origin.ToWorld(e, n, alt - Shape.Hang));
        float open = RopewayMotion.Doors(Line, Carrier, time);
        byte doors = open > CabinShape.Passable ? (byte)1 : (byte)0;
        if (doors != DeckDoors) DeckDoors = doors;
        Model?.Doors(open);
        _placed = true;
    }

    public override void _EnterTree() => DeckHosts.Add(this);
    public override void _ExitTree() => DeckHosts.Remove(this);
}

/// <summary>
/// The gondolas and cable cars one walks into (#2341, docs/notes/world/ski-lifts.md): every cabin near a player simulated
/// here, or with somebody aboard, is a node of its own with a deck (<see cref="IDeckHost"/>), posed each frame before the
/// decks carry who stands in them. The others are drawn many at a time by <see cref="RopewayLayer"/>. Nothing is sent: a rider
/// replicates its deck's key and its place in it, and every peer has the same cabin in the same place.
/// </summary>
public partial class LiftCabins : Node3D, IOriginShiftAware
{
    /// <summary>A cabin this near is walked into, m; it stays one until it is that much farther.</summary>
    private const float Reach = 70f, Slack = 15f;
    private const double PollEvery = 0.25;

    private readonly RopewayService _service;
    private readonly IWorldGround _ground;
    private readonly bool _draw;
    private readonly Dictionary<(int Line, int Carrier), CabinHost> _cabins = new();
    private readonly HashSet<(int Line, int Carrier)> _want = new();
    private readonly List<(int Line, int Carrier)> _gone = new();
    private double _sincePoll = PollEvery;
    private int _rebuilt;
    private bool _photos = Styles.StyleKit.HasPhotos;

    public static LiftCabins? Instance { get; private set; }

    /// <param name="draw">With their models: not on a server.</param>
    public LiftCabins(RopewayService service, IWorldGround ground, bool draw)
    {
        Name = "LiftCabins";
        (_service, _ground, _draw) = (service, ground, draw);
        ProcessPriority = 5;   // after who moves the world, before the decks carry their riders (10)
    }

    public override void _EnterTree() => Instance = this;
    public override void _ExitTree() { if (Instance == this) Instance = null; }

    /// <summary>Whether this carrier is a cabin of its own now, so that the layer leaves it out.</summary>
    public bool Has(int line, int carrier) => _cabins.ContainsKey((line, carrier));

    /// <summary>For the checks: how many there are now.</summary>
    public int Count => _cabins.Count;

    public override void _Process(double delta)
    {
        if (_ground.Origin is not { } origin) return;
        Position = Vector3.Zero;
        if ((_sincePoll += delta) >= PollEvery)
        {
            _sincePoll = 0;
            Poll(origin);
        }
        foreach (var (_, c) in _cabins) c.Pose(origin);
    }

    private void Poll(WorldOrigin origin)
    {
        _want.Clear();
        if (_photos != Styles.StyleKit.HasPhotos)
        {
            _photos = !_photos;
            foreach (var (_, c) in _cabins) c.Model?.Restyle();
        }
        if (_draw && GetViewport()?.GetCamera3D() is { } camera) Look(origin, camera.GlobalPosition);
        foreach (var p in FootPlayer.InTree)
        {
            if (!IsInstanceValid(p) || !p.IsInsideTree()) continue;
            if (p.IsMultiplayerAuthority()) Look(origin, p.GlobalPosition);
            // somebody's cabin is here however far it is: their copy is placed in it
            if (CabinHost.Parse(p.DeckOn) is not { } on) continue;
            if (_cabins.ContainsKey(on)) { _want.Add(on); continue; }
            var (e, n) = origin.ToLv95(p.GlobalPosition);
            if (_service.Find(on.Line, e, n) is { Cabin: true } line) Want(line, on.Carrier);
        }
        // the lifts' details arrived and the lines were built again: the same cabins on the new lines
        if (_service.Rebuilt != _rebuilt)
        {
            _rebuilt = _service.Rebuilt;
            _gone.Clear();
            foreach (var (key, c) in _cabins)
            {
                var (e, n) = origin.ToLv95(c.GlobalPosition);
                if (_service.Find(key.Line, e, n) is { Cabin: true } now && CabinShape.Of(now, key.Carrier) == c.Shape) c.Line = now;
                else _gone.Add(key);
            }
            Drop();
        }
        _gone.Clear();
        foreach (var (key, _) in _cabins) if (!_want.Contains(key)) _gone.Add(key);
        Drop();
    }

    private void Drop()
    {
        foreach (var key in _gone)
        {
            _cabins[key].QueueFree();
            _cabins.Remove(key);
        }
    }

    private void Look(WorldOrigin origin, Vector3 at)
    {
        var (e, n) = origin.ToLv95(at);
        foreach (var line in _service.Near(e, n))
        {
            if (!line.Cabin || !line.PassesWithin(e, n, Reach + Slack)) continue;
            double time = RopewayService.TimeOf(line);
            for (int i = 0, count = RopewayMotion.Count(line); i < count; i++)
            {
                var (ce, cn, alt, _, _, _) = RopewayMotion.Place(line, i, time);
                float far = origin.ToWorld(ce, cn, alt - line.Hang).DistanceTo(at);
                if (far < Reach || far < Reach + Slack && _cabins.ContainsKey((line.Id, i))) Want(line, i);
            }
        }
    }

    private void Want(RopewayLine line, int carrier)
    {
        var key = (line.Id, carrier);
        if (!_want.Add(key) || _cabins.ContainsKey(key) || carrier >= RopewayMotion.Count(line)) return;
        var shape = CabinShape.Of(line, carrier);
        var host = new CabinHost { Name = FormattableString.Invariant($"Cabin_{line.Id}_{carrier}"), Line = line, Carrier = carrier, Shape = shape, DeckKey = CabinHost.KeyOf(line.Id, carrier) };
        if (_draw) host.AddChild(host.Model = CabinModel.Create(shape));
        AddChild(host);
        _cabins[key] = host;
    }

    public void OnOriginShifted(OriginShift shift)
    {
        Position = Vector3.Zero;
        if (_ground.Origin is { } origin) foreach (var (_, c) in _cabins) c.Pose(origin);
    }
}
