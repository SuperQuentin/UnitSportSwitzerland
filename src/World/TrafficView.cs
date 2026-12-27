using System.Collections.Generic;
using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Net;

namespace UnitSport.World;

/// <summary>
/// The server's traffic on a client (#2062 P3): every car <see cref="TrafficNet"/> sends, drawn and solid as the client's own
/// cars are (the same meshes, an <see cref="AnimatableBody3D"/> box), placed by dead reckoning along the path it was sent
/// (<see cref="TrafficPath"/>, <see cref="TrafficMotion.Predict"/>) at the simulation clock's now, a correction eased over
/// <see cref="TrafficMotion.Ease"/>. No lane graph, no simulation of its own. While it holds the server's traffic the client's
/// own cosmetic cars stop (<see cref="Traffic.CarBudget"/> 0).
/// </summary>
public partial class TrafficView : Node3D, Core.IOriginShiftAware
{
    public const string NodeName = "TrafficView";
    private readonly WorldOrigin _origin;
    private Material? _body, _lamps;

    private sealed class Car
    {
        /// <summary>Its units: one for a car, each section of a bus (#2062 P6), the head first.</summary>
        public required Node3D[] Units;
        /// <summary>Each unit's middle behind the head along the path (m): 0 for a car.</summary>
        public float[] Offsets = [0f];
        /// <summary>A bus's model (doors, signs, poles), on its head unit.</summary>
        public Avatar.Transit.TransitVehicle? Model;
        public bool Doors;
        /// <summary>A car's drawing (#2746): its level, wheels and lamps; null for a bus or a tram.</summary>
        public TrafficCar? Drawn;
        public uint Id;
        /// <summary>Its last motion's flags: holding, yielding (#2208: a race pilot reads them).</summary>
        public TrafficWire.Flags Flags;
        /// <summary>Where it goes over the next <see cref="Traffic.PathSteps"/> half seconds, as at <see cref="AheadAt"/> (reused).</summary>
        public Vector3[]? Ahead;
        public double AheadAt = double.NaN;
        public TrafficPath? Path, Before;
        public TrafficMotion.Motion Motion;
        /// <summary>The epoch of <see cref="Motion"/>: the path it runs along.</summary>
        public byte Epoch;
        /// <summary>A motion along a path not here yet (motions come unreliably, paths reliably: either may come first).</summary>
        public (TrafficWire.Motion M, double T)? Pending;
        public bool Moving;
        public float OffS, OffLat;
        public double OffAt;
    }

    private readonly Dictionary<uint, Car> _cars = new();
    /// <summary>Each unit's body to its car (#2208: the readers ask by body).</summary>
    private readonly Dictionary<ulong, Car> _byBody = new();
    private readonly Dictionary<uint, (TrafficWire.Path Path, OriginShift Map)> _early = new();
    private bool _quietedLocal;

    public TrafficView(WorldOrigin origin)
    {
        Name = NodeName;
        _origin = origin;
    }

    public override void _Ready()
    {
        _body = HumanMeshBuilder.VehicleMaterial(plain: true);
        _lamps = TrafficMeshBuilder.LampMaterial();
    }

    public int Count => _cars.Count;
    public WorldOrigin Origin => _origin;

    /// <summary>For checks: the ids drawn, and where car <paramref name="id"/> is drawn at simulation time <paramref name="t"/> (world).</summary>
    public IEnumerable<uint> Ids => _cars.Keys;
    public Vector3? DrawnAt(uint id, double t) => _cars.TryGetValue(id, out var c) ? Place(c, t, 0)?.Pos : null;

    /// <summary>For checks: what car <paramref name="id"/> looks like (<see cref="TrafficCars.Look"/>); null for a bus or a tram.</summary>
    public ushort? LookOf(uint id) => _cars.TryGetValue(id, out var c) ? c.Drawn?.Look : null;

    /// <summary>For checks: car <paramref name="id"/> is a bus or a tram (several units).</summary>
    public bool Transit(uint id) => _cars.TryGetValue(id, out var c) && c.Offsets.Length > 1;

    /// <summary>For checks: whether car <paramref name="id"/> is a bus with its doors open now.</summary>
    public bool DoorsOpen(uint id) => _cars.TryGetValue(id, out var c) && c.Doors;

    /// <summary>For checks: car <paramref name="id"/> has run past the end of the path it holds at <paramref name="t"/> (held there: its next path is late).</summary>
    public bool PastPath(uint id, double t) => _cars.TryGetValue(id, out var c) && c.Moving && c.Path is { } p
        && TrafficMotion.Predict(c.Motion, t).S > p.End;

    /// <summary>A packet from <see cref="TrafficNet"/>.</summary>
    public void Receive(byte[] packet)
    {
        if (TrafficWire.ReadHeader(packet) is not { } h) return;
        QuietLocal();
        switch (h.Block)
        {
            case TrafficWire.Block.Spawns:
                for (int k = 0; k < h.Count; k++) Spawn(TrafficWire.ReadSpawn(packet, k));
                break;
            case TrafficWire.Block.Despawns:
                for (int k = 0; k < h.Count; k++)
                    if (_cars.Remove(TrafficWire.ReadDespawn(packet, k), out var gone))
                        foreach (var u in gone.Units) { _byBody.Remove(u.GetInstanceId()); u.QueueFree(); }
                break;
            case TrafficWire.Block.Paths:
                var map = _origin.SinceAnchor(new Terrain.Format.EcefPos(h.X, h.Y, h.Z));
                foreach (var p in TrafficWire.ReadPaths(packet, h.Count)) TakePath(p, map);
                break;
            case TrafficWire.Block.Motions:
                for (int k = 0; k < h.Count; k++) Move(TrafficWire.ReadMotion(packet, k), h.Time);
                break;
        }
    }

    /// <summary>The first packet: the client's own cosmetic cars give way to the server's.</summary>
    private void QuietLocal()
    {
        if (_quietedLocal || Traffic.Current is not { } local) return;
        _quietedLocal = true;
        local.CarBudget = () => 0;
        local.BusesFromServer = true;
        local.TramsFromServer = true;
        local.ClearAround(local.Focus?.Invoke() ?? Vector3.Zero, 100_000f);
    }

    private void Spawn(TrafficWire.Spawn s)
    {
        if (_cars.ContainsKey(s.Id)) return;
        if (s.Kind is TrafficWire.Kind.Bus or TrafficWire.Kind.Trolleybus) { SpawnBus(s); return; }
        if (s.Kind == TrafficWire.Kind.Tram) { SpawnTram(s); return; }
        // the server's choice of model and paint (#2746): the same car on every client; its driver and its blink by its id
        var drawn = TrafficCar.Create(s.Look, 600f, s.Id * 2654435761u);
        var node = drawn.Node;
        (node.Name, node.Visible) = ($"Car{s.Id}", false);
        AddChild(node);
        Took(s.Id, new Car { Units = [node], Drawn = drawn });
    }

    private void Took(uint id, Car car)
    {
        car.Id = id;
        _cars[id] = car;
        foreach (var u in car.Units) _byBody[u.GetInstanceId()] = car;
        if (_early.Remove(id, out var early)) TakePath(early.Path, early.Map);
    }

    /// <summary>
    /// A timetabled bus (#2062 P6) as the client's own were drawn (<see cref="Traffic.ModelUnits"/>: #2071's model, each section its
    /// own solid unit, the model's doors, signs and poles on the head): its line's number and colours and its trip's destination
    /// from the lines every peer loads (<see cref="Spawn"/>'s look is the line, its seed the trip); the old blocky bus where the
    /// model cannot be made.
    /// </summary>
    private void SpawnBus(TrafficWire.Spawn s)
    {
        BusProbe.UseFixtureLineIfAsked();
        var kind = s.Kind == TrafficWire.Kind.Trolleybus ? Avatar.Transit.TransitVehicleKind.Trolleybus18 : Avatar.Transit.TransitVehicleKind.Bus12;
        var line = s.Look < Traffic.BusLines.Count ? Traffic.BusLines[s.Look] : null;
        var units = Traffic.ModelUnits(kind, 1000f, $"Bus{s.Id}_", out var model);
        float[] offsets = [0f];
        if (units != null && model != null)
        {
            offsets = Traffic.SectionOffsets(model.Spec, model.Spec.SectionLengths[0] * 0.5f);
            if (line != null) model.SetDestination(line.Number, line.Colour, line.TextColour, line.Destination((int)s.Seed));
            if (kind == Avatar.Transit.TransitVehicleKind.Trolleybus18) model.SetPoles(true);
        }
        else
        {
            var (body, lamps) = TrafficBusMeshBuilder.Bus(s.Look);
            var node = new AnimatableBody3D { SyncToPhysics = false, Name = $"Bus{s.Id}" };
            node.AddChild(Styles.ZoomRanges.Track(new MeshInstance3D { Mesh = body, MaterialOverride = _body, VisibilityRangeEnd = 1000f }));
            node.AddChild(Styles.ZoomRanges.Track(new MeshInstance3D { Mesh = lamps, MaterialOverride = _lamps, VisibilityRangeEnd = 1000f }));
            var box = TrafficBusMeshBuilder.Solid(lamps: false);
            node.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = box.Size }, Position = box.GetCenter() });
            if (line != null) TrafficBusMeshBuilder.Signs(node, line.Number, line.Destination((int)s.Seed));
            (units, model) = ([node], null);
        }
        foreach (var u in units)
        {
            u.Visible = false;
            AddChild(u);
        }
        var car = new Car { Units = units, Offsets = offsets, Model = model };
        // walkable aboard (#2105 B1b): its decks follow the drawn model, its key the server's registration
        if (model != null) units[0].AddChild(new TrafficDeckHost(s.Id, kind, model, units, () => car.Doors, line, (int)s.Seed));
        Took(s.Id, car);
    }

    /// <summary>
    /// A tram (#2062 P4): a timetabled one's line (the spawn's look, an index into the lines every peer loads) and trip (its seed) on
    /// its signs, a random one's livery (its seed); its build from the spawn's section (<see cref="Traffic.TramConsist"/>).
    /// </summary>
    private void SpawnTram(TrafficWire.Spawn s)
    {
        bool timed = s.Look != TrafficNet.NoLine;
        var line = timed && s.Look < Traffic.TramLines.Count ? Traffic.TramLines[s.Look] : null;
        var units = Traffic.NetTramUnits((Traffic.TramConsist)s.Section, timed ? 0u : s.Seed, line, (int)s.Seed, $"Tram{s.Id}_",
            _body!, _lamps!, out var offsets, out var model);
        foreach (var u in units)
        {
            u.Visible = false;
            AddChild(u);
        }
        Took(s.Id, new Car { Units = units, Offsets = offsets, Model = model });
    }

    private void TakePath(TrafficWire.Path p, OriginShift map)
    {
        if (!_cars.TryGetValue(p.Id, out var c)) { _early[p.Id] = (p, map); return; }
        var points = new Vector3[p.Points.Length];
        for (int i = 0; i < points.Length; i++) points[i] = map.Point(p.Points[i]);
        (c.Before, c.Path) = (c.Path, new TrafficPath(p.S0, p.Epoch, points));
        if (c.Pending is { } pending && pending.M.Epoch == p.Epoch)
        {
            c.Pending = null;
            Move(pending.M, pending.T);
        }
    }

    /// <summary>Epoch <paramref name="a"/> after <paramref name="b"/> (a byte that wraps).</summary>
    private static bool Newer(byte a, byte b) => (sbyte)(a - b) > 0;

    private void Move(TrafficWire.Motion m, double t)
    {
        if (!_cars.TryGetValue(m.Id, out var c)) return;
        // only along the path it was sent for: a newer one waits for its path, an older one (late) is dropped
        if (c.Path is not { } path || m.Epoch != path.Epoch)
        {
            if (c.Path == null || Newer(m.Epoch, c.Path.Epoch))
                if (c.Pending is not { } held || !Newer(held.M.Epoch, m.Epoch) && t >= held.T) c.Pending = (m, t);
            return;
        }
        var fresh = m.At(t);
        if (c.Moving && t <= c.Motion.T) return;
        if (c.Moving)
        {
            // ease from what is drawn now to the fresh prediction: the gap goes into the offset and decays
            double now = ClockSync.SimNow;
            var (os, _, olat) = TrafficMotion.Predict(c.Motion, now);
            var (ns, _, nlat) = TrafficMotion.Predict(fresh, now);
            float decay = Decay(c, now);
            float dS = os + c.OffS * decay - ns, dLat = olat + c.OffLat * decay - nlat;
            if (Mathf.Abs(dS) > TrafficMotion.SnapMetres) dS = dLat = 0f;
            (c.OffS, c.OffLat, c.OffAt) = (dS, dLat, now);
        }
        bool first = !c.Moving;
        (c.Motion, c.Epoch, c.Moving) = (fresh, m.Epoch, true);
        // a bus's doors (#2062 P6): opened as it stands at its stop, shut as it leaves
        bool doors = (m.Flags & TrafficWire.Flags.Doors) != 0;
        if (c.Model != null && (first || doors != c.Doors))
        {
            if (first) c.Model.SnapDoors(doors);
            else c.Model.SetDoors(doors);
        }
        c.Doors = doors;
        c.Flags = m.Flags;
    }

    // ---- what the rest of the game asks the traffic (#2208, P5): Traffic's readers add these answers online ----

    /// <summary>
    /// The cars drawn within <paramref name="range"/> (flat) of <paramref name="at"/> as a race pilot sees them (<see cref="Traffic.CarsNear"/>):
    /// where each is, how it moves, where its path takes it over the next <see cref="Traffic.PathSteps"/> × 0.5 s by its motion, and
    /// whether it is holding (then its path is not where it goes). Each car's path ahead is built once a frame and reused.
    /// </summary>
    public IEnumerable<Traffic.CarView> CarsNear(Vector3 at, float range)
    {
        double now = ClockSync.SimNow;
        float r2 = range * range;
        foreach (var c in _cars.Values)
        {
            if (Place(c, now, 0) is not var (pos, forward)) continue;
            if (new Vector2(pos.X - at.X, pos.Z - at.Z).LengthSquared() >= r2) continue;
            var ahead = c.Ahead ??= new Vector3[Traffic.PathSteps];
            if (c.AheadAt != now)
            {
                c.AheadAt = now;
                for (int k = 0; k < ahead.Length; k++) ahead[k] = Place(c, now + 0.5 * (k + 1), 0)?.Pos ?? pos;
            }
            float speed = TrafficMotion.Predict(c.Motion, now).Speed;
            var vel = forward.LengthSquared() > 1e-6f ? forward.Normalized() * speed : Vector3.Zero;
            yield return new Traffic.CarView(pos, vel, ahead, (c.Flags & TrafficWire.Flags.Holding) != 0);
        }
    }

    /// <summary>
    /// A drawn car within <paramref name="look"/> m of <paramref name="at"/> heading for it, or beside it until its tail is past, or
    /// standing within 8 m pointed at it (#2620: a client's own walker on a village lane steps aside for the server's cars as for
    /// its own). No allocation: asked per lane walker per tick.
    /// </summary>
    public bool CarComingAt(Vector3 at, float look)
    {
        double now = ClockSync.SimNow;
        foreach (var c in _cars.Values)
        {
            if (Place(c, now, 0) is not var (pos, forward) || forward.LengthSquared() < 1e-6f) continue;
            var d = at - pos;
            if (Mathf.Abs(d.Y) > 3f || Mathf.Abs(d.X) > look + 6f || Mathf.Abs(d.Z) > look + 6f) continue;
            var dir = new Vector3(forward.X, 0f, forward.Z).Normalized();
            float along = d.Dot(dir);
            if (along < -6f || along > look || Mathf.Abs(d.Dot(new Vector3(-dir.Z, 0f, dir.X))) > 3.5f) continue;
            if (TrafficMotion.Predict(c.Motion, now).Speed > 0.3f || along < 8f) return true;
        }
        return false;
    }

    /// <summary>Adds every drawn unit within <paramref name="range"/> (flat) of <paramref name="at"/> to <paramref name="into"/> (<see cref="Traffic.MovingBodiesNear"/>).</summary>
    public void MovingBodiesNear(Vector3 at, float range, List<PhysicsBody3D> into)
    {
        float r2 = range * range;
        foreach (var c in _cars.Values)
            foreach (var u in c.Units)
                if (u is PhysicsBody3D body && IsInstanceValid(body) && body.Visible
                    && new Vector2(body.GlobalPosition.X - at.X, body.GlobalPosition.Z - at.Z).LengthSquared() < r2)
                    into.Add(body);
    }

    /// <summary>How the car with this body moves as drawn now (world, m/s): along its path at its motion's speed.</summary>
    public Vector3? VelocityOf(ulong body)
    {
        if (!_byBody.TryGetValue(body, out var c)) return null;
        double now = ClockSync.SimNow;
        if (Place(c, now, 0) is not var (_, forward) || forward.LengthSquared() < 1e-6f) return Vector3.Zero;
        return forward.Normalized() * TrafficMotion.Predict(c.Motion, now).Speed;
    }

    /// <summary>Whether a drawn unit is within <paramref name="range"/> (flat) of <paramref name="at"/>.</summary>
    public bool VehicleNear(Vector3 at, float range)
    {
        float r2 = range * range;
        foreach (var c in _cars.Values)
            foreach (var u in c.Units)
                if (u.Visible && new Vector2(u.GlobalPosition.X - at.X, u.GlobalPosition.Z - at.Z).LengthSquared() < r2) return true;
        return false;
    }

    /// <summary>Whether the car with this body is making way for a racer (<see cref="Traffic.Yielding"/>).</summary>
    public bool Yielding(ulong body) => _byBody.TryGetValue(body, out var c) && (c.Flags & TrafficWire.Flags.Yielding) != 0;

    /// <summary>The server's car with this body in a few words (crash logs).</summary>
    public string? Describe(ulong body) => _byBody.TryGetValue(body, out var c)
        ? $"server car {c.Id}, {TrafficMotion.Predict(c.Motion, ClockSync.SimNow).Speed * 3.6f:F0} km/h, flags {c.Flags}, {c.Units.Length} units"
        : null;

    private static float Decay(Car c, double now) => Mathf.Clamp(1f - (float)(now - c.OffAt) / TrafficMotion.Ease, 0f, 1f);

    /// <summary>Where a car is drawn at time <paramref name="t"/>: along its path (the newest covering it), turned along the line there.</summary>
    private static (Vector3 Pos, Vector3 Forward)? Place(Car c, double t, int unit)
    {
        if (!c.Moving || c.Path is not { } path) return null;
        // the path its motion runs along: a new path whose first motion is not here yet leaves the car on the one before
        if (path.Epoch != c.Epoch && c.Before is { } before && before.Epoch == c.Epoch) path = before;
        var (s, _, lat) = TrafficMotion.Predict(c.Motion, t);
        float decay = Decay(c, t);
        float along = s + c.OffS * decay - c.Offsets[unit];
        // past the end of its motion's path while the other one held covers it (both run on the same odometer): that one
        var other = ReferenceEquals(path, c.Path) ? c.Before : c.Path;
        if ((along < path.S0 || along > path.End) && other != null && along >= other.S0 && along <= other.End) path = other;
        // past the end of every path held (the next is late): on straight ahead along its last direction rather than held at the
        // end and jumping on when it comes (a car 12 m behind the server's after a late path, #2211)
        if (along > path.End)
        {
            var (end, dir) = path.At(path.End, lat + c.OffLat * decay);
            return (end + dir * (along - path.End), dir);
        }
        return path.At(along, lat + c.OffLat * decay);
    }

    public override void _Process(double delta)
    {
        double now = ClockSync.SimNow;
        foreach (var c in _cars.Values)
            for (int k = 0; k < c.Units.Length; k++)
            {
                if (Place(c, now, k) is not var (pos, forward)) continue;
                var dir = forward.LengthSquared() > 1e-6f ? forward : Vector3.Forward;
                c.Units[k].GlobalTransform = new Transform3D(Player.Flyer.Orient(dir, Vector3.Up, Vector3.Forward), pos);
                c.Units[k].Visible = true;
                if (c.Drawn is { } car)
                {
                    float speed = TrafficMotion.Predict(c.Motion, now).Speed;
                    car.Drive(pos, (float)delta, speed, speed > 0f ? c.Motion.Accel : 0f,
                        (c.Flags & TrafficWire.Flags.Left) != 0 ? -1 : (c.Flags & TrafficWire.Flags.Right) != 0 ? 1 : 0);
                }
            }
    }

    public void OnOriginShifted(Core.OriginShift shift)
    {
        foreach (var c in _cars.Values)
        {
            c.Path?.Shift(shift.Point);
            c.Before?.Shift(shift.Point);
        }
    }
}
