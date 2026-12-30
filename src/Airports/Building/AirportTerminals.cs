using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Player;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Terrain.Leaves;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// The airports' terminals in the world (#2579): each of the networks' (<see cref="World.AirportSites"/>, #2580) planned on a
/// worker as somebody comes within <see cref="NearM"/> and stood in place on the ground laid for it
/// (<see cref="TerminalGround"/>). One node a frame: the world's, and on a server one more in every region, which build only what
/// their bots can touch. No terminal is sent: every peer plans the same one from the same network, its own or, before that, its
/// server's (<see cref="World.AirportSites.Came"/>). See <c>docs/notes/world/airport-terminals.md</c>.
/// </summary>
public partial class AirportTerminals : Node3D, IOriginContainer, IOriginShiftAware
{
    /// <summary>A terminal stands while an eye is within the first of it and goes past the second; it is planned from the third, metres.</summary>
    public const float NearM = 4000, DropM = 4800, PlanM = 6000;
    private const double CheckSeconds = 0.5;

    private static readonly List<AirportTerminals> Frames = [];

    /// <summary>The terminals as they stand in one of this copy's frames (a server's regions have one each).</summary>
    public static AirportTerminals? For(WorldOrigin? frame)
    {
        foreach (var f in Frames) if (f._origin == frame) return f;
        return null;
    }

    /// <summary>The world's own: what the checks and the bots ask.</summary>
    public static AirportTerminals? Instance { get; private set; }

    // planned once for all the frames of this copy of the game
    private static readonly ConcurrentDictionary<TerminalPlace, Task<(TerminalShape Shape, InteriorMeshBuilder.TerminalShellMesh Shell)?>> Plans = new();
    private static readonly ConditionalWeakTable<TerminalPlan, Lazy<TerminalWalk>> Walks = new();

    private readonly IWorldGround? _ground;
    private readonly WorldOrigin _origin;
    private readonly Action<List<Vector3>> _eyes;
    private readonly Action<IReadOnlyCollection<CubeKey>>? _changed;
    private readonly bool _solidOnly;
    // by key, and which network's terminal each is: a newer network's takes its place
    private readonly Dictionary<string, TerminalBuilding> _standing = [];
    private readonly Dictionary<string, TerminalPlace> _stood = [];
    private readonly HashSet<TerminalPlace> _laid = [];
    private readonly List<Vector3> _at = [];
    private double _wait;
    private HallLight? _hallLight;

    /// <param name="ground">The world's ground, whose source's networks this node reads; null in a region, which uses what was read.</param>
    /// <param name="eyes">Adds where the bodies (and the camera) are that need the buildings, in this frame.</param>
    /// <param name="changed">Told the leaves whose ground and buildings changed with the networks read.</param>
    public AirportTerminals(IWorldGround? ground, WorldOrigin origin, Action<List<Vector3>> eyes, bool solidOnly, Action<IReadOnlyCollection<CubeKey>>? changed = null)
    {
        Name = "AirportTerminals";
        (_ground, _origin, _eyes, _solidOnly, _changed) = (ground, origin, eyes, solidOnly, changed);
    }

    public AirportTerminals() : this(null, null!, _ => { }, true) { }

    /// <summary>What this world's ground is drawn with: the slabs at the walls are a piece of it. A client's.</summary>
    public Func<Material>? GroundMaterial { get; init; }

    /// <summary>Whether the networks were read.</summary>
    public static bool Loaded { get; private set; }
    /// <summary>Every terminal of the networks, planned or not.</summary>
    public static IReadOnlyList<TerminalPlace> Known { get; private set; } = [];
    public IReadOnlyDictionary<string, TerminalBuilding> Standing => _standing;

    /// <summary>How the passengers of a stand get to its aircraft (#3102); through a bridge where nothing is known of it.</summary>
    public UnitSport.Airports.People.GateWay WayTo(string airport, string stand)
    {
        foreach (var (key, b) in _standing) if (_stood[key].Site.Code == airport && b.Shape.Ways.TryGetValue(stand, out var way)) return way;
        return UnitSport.Airports.People.GateWay.Bridged;
    }
    /// <summary>For the checks: every terminal of an airport stands, but for those no plan fits.</summary>
    internal bool Whole(string code)
    {
        if (!Loaded) return false;
        foreach (var p in Known)
            if (p.Site.Code == code && !_standing.ContainsKey(p.Key) && !(Plans.TryGetValue(p, out var plan) && plan.IsCompletedSuccessfully && plan.Result == null)) return false;
        return true;
    }

    public override void _EnterTree()
    {
        // (before the own networks are read, so what the server sends meanwhile is not missed)
        if (_ground != null) World.AirportSites.Came += Learn;
    }

    public override async void _Ready()
    {
        Frames.Add(this);
        // (a region's ground was made with what is laid by now)
        foreach (var p in TerminalGround.Places) _laid.Add(p);
        if (_ground == null) return;
        Instance = this;
        if (!_solidOnly) AddChild(_hallLight = new HallLight());
        var source = _ground.Content;
        int era = _era;
        var sites = await Task.Run(() => World.AirportSites.LoadAsync(source));
        // (a check's: this copy's own networks come this many seconds into the world)
        if (CmdArgs.Int("--terminallate") is int late) await ToSignal(GetTree().CreateTimer(late), SceneTreeTimer.SignalName.Timeout);
        if (era != _era) return;
        Learn(sites);
        Loaded = true;
    }

    /// <summary>An airport's network as it came in: for the world of that number, with its terminals.</summary>
    private sealed record Arrival(int Era, int Order, string Code, string Content, bool Served, List<TerminalPlace> Places);

    private static readonly ConcurrentQueue<Arrival> Came = new();
    // the network each airport's terminals are of (main thread)
    private static readonly Dictionary<string, Arrival> Learnt = [];
    private static volatile int _era;
    private static int _order;

    /// <summary>
    /// Networks this copy of the game has just got, at any time and from any thread: their terminals are planned and stood as
    /// those known from the start. One known with the same content is left as it is. One that differs takes the known one's
    /// place, except that this copy's own never takes the server's (<see cref="World.AirportSites.Served"/>).
    /// </summary>
    public static void Learn(IEnumerable<AirportSite> sites)
    {
        int era = _era, order = Interlocked.Increment(ref _order);
        var served = World.AirportSites.Served;
        Task.Run(() =>
        {
            foreach (var site in sites)
                try
                {
                    string content = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(site.ToJson())));
                    Came.Enqueue(new Arrival(era, order, site.Code, content, served.Contains(site), TerminalPlace.Of(site)));
                }
                catch (Exception e) { GD.PushError($"[terminals] the network of {site.Code}: {e}"); }
        });
    }

    private static void Take()
    {
        while (Came.TryDequeue(out var came))
        {
            if (came.Era != _era) continue;
            bool known = Learnt.TryGetValue(came.Code, out var had);
            if (known && had!.Content == came.Content)
            {
                Learnt[came.Code] = had with { Served = had.Served || came.Served, Order = Math.Max(had.Order, came.Order) };
                continue;
            }
            if (known && !TerminalPlace.Replaces(came.Served, came.Order, had!.Served, had.Order)) continue;
            Learnt[came.Code] = came;
            if (known) foreach (var p in had!.Places) Plans.TryRemove(p, out _);
            if (came.Places.Count == 0 && !(known && had!.Places.Count > 0)) continue;
            Known = [.. Known.Where(p => p.Site.Code != came.Code), .. came.Places];
            GD.Print($"[terminals] {came.Places.Count} terminal(s){(came.Served ? " from the server" : "")}: {string.Join(", ", came.Places.Select(p => p.Key))}{(known ? ", in place of those of another network" : "")}");
        }
    }

    private static bool IsKnown(string key)
    {
        foreach (var p in Known) if (p.Key == key) return true;
        return false;
    }

    public override void _ExitTree()
    {
        Frames.Remove(this);
        if (_ground != null) World.AirportSites.Came -= Learn;
        if (Instance != this) return;
        // (another world has other airports)
        Instance = null;
        _era++;
        (Known, Loaded) = ([], false);
        Learnt.Clear();
        TerminalGround.Clear();
        Plans.Clear();
        Walks.Clear();
    }

    public void OnOriginShifted(OriginShift shift) => Place();

    private void Place()
    {
        foreach (var (key, b) in _standing) b.GlobalTransform = Transform(_stood[key], b.Shape.Plan);
    }

    /// <summary>A plan's frame, the building's, in this world.</summary>
    public Transform3D Transform(TerminalPlace p, TerminalPlan plan) => Transform(p) * TerminalPlace.Stand(plan);

    /// <summary>A terminal's frame in this world.</summary>
    public Transform3D Transform(TerminalPlace p)
    {
        // (three points: the frame may turn against the world's, as LV95's does, or tip a little a few km off)
        const double arm = 100;
        Vector3 At(double x, double y, double z) => _origin.ToWorld(GlobalPos.FromEcef(p.Frame.ToEcef(x, y, z)));
        var o = At(0, 0, 0);
        return new Transform3D(new Basis((At(arm, 0, 0) - o) / (float)arm, (At(0, arm, 0) - o) / (float)arm, (At(0, 0, arm) - o) / (float)arm).Orthonormalized(), o);
    }

    public override void _Process(double delta)
    {
        if (Instance == this && !Came.IsEmpty) Take();
        if ((_wait -= delta) > 0 || Known.Count == 0 && _stood.Count == 0 && _laid.Count == 0) return;
        _wait = CheckSeconds;
        _hallLight?.Follow(this, GetViewport().GetCamera3D()?.GlobalPosition);
        _at.Clear();
        _eyes(_at);
        foreach (var p in Known)
        {
            var middle = _origin.ToWorld(GlobalPos.FromEcef(p.Frame.Origin));
            float d = float.MaxValue;
            foreach (var e in _at) d = Math.Min(d, e.DistanceTo(middle) - p.Radius);
            // ground another frame had laid: this one reads it again too
            if (TerminalGround.Has(p) && _laid.Add(p)) _changed?.Invoke(TerminalGround.Leaves(p, LeafFrames.LeafLevel));
            bool stands = _stood.TryGetValue(p.Key, out var stood);
            if (stands && d > DropM) { Leave(p.Key); continue; }
            if (stood == p || d > PlanM) continue;
            var plan = Plans.GetOrAdd(p, _ => TerminalBuilding.Aside(() => Planned(p)));
            if (!plan.IsCompleted || d > NearM) continue;
            // an older network's stands until this one's is ready
            if (stands) Leave(p.Key);
            if (plan.Result is not { } made) { TerminalGround.Remove(p.Key); continue; }
            // the data's own building goes as this one comes
            TerminalGround.Add(p, made.Shape.Plan);
            if (_laid.Add(p)) _changed?.Invoke(TerminalGround.Leaves(p, LeafFrames.LeafLevel));
            var building = TerminalBuilding.Create(made.Shape, made.Shell, _solidOnly, GroundMaterial?.Invoke());
            building.Name = p.Key;
            building.Floor = HallFloor.Of(p.Site.Code);
            building.Eyes = EyesAcross;
            building.Bridges.Frame = _origin;
            foreach (var g in building.BusGates) g.Place = p;
            foreach (var l in building.Bridges.Landings) l.Place = p;
            AddChild(building);
            building.GlobalTransform = Transform(p, made.Shape.Plan);
            (_standing[p.Key], _stood[p.Key]) = (building, p);
            Changes++;
            GD.Print($"[terminals] {p.Key} stands: {made.Shape.Plan.Outline.Area:F0} m2, {made.Shape.Plan.Gates.Count} gates, {made.Shape.Bridges.Count} jet bridges, plan {made.Shape.Plan.Fingerprint():x16}{(_solidOnly ? ", solid only" : "")}");
        }
        // what a newer network no longer has, and the ground it had laid
        foreach (var key in _stood.Keys) if (!IsKnown(key)) Leave(key);
        foreach (var p in TerminalGround.Places) if (!IsKnown(p.Key)) TerminalGround.Remove(p.Key);
        foreach (var p in _laid)
            if (!TerminalGround.Has(p) && _laid.Remove(p)) _changed?.Invoke(TerminalGround.Leaves(p, LeafFrames.LeafLevel));
    }

    private void Leave(string key)
    {
        if (_standing.Remove(key, out var building))
        {
            // (out of the tree at once: another of its name may come in this frame)
            RemoveChild(building);
            building.QueueFree();
            Changes++;
        }
        _stood.Remove(key);
        _roofs.Remove(key);
    }

    /// <summary>Null, said once, for an outline no terminal fits: the data's own building stays.</summary>
    private static (TerminalShape Shape, InteriorMeshBuilder.TerminalShellMesh Shell)? Planned(TerminalPlace p)
    {
        try
        {
            if (TerminalPlanner.Plan(p.Input, out string why) is { } plan) return TerminalBuilding.Prepare(plan, p, UnitSport.Airports.Bridges.SiteBridges.Of(p, plan));
            GD.Print($"[terminals] {p.Key} keeps its own building: {why}");
        }
        catch (Exception e) { GD.PushError($"[terminals] {p.Key}: {e}"); }
        return null;
    }

    /// <summary>
    /// A terminal's plan whether it stands or not (a server stands them only round its bots), planned aside when first asked:
    /// null until then. <paramref name="none"/>: no terminal fits its outline, there will never be one.
    /// </summary>
    public static TerminalPlan? PlanOf(TerminalPlace p, out bool none)
    {
        var plan = Plans.GetOrAdd(p, _ => TerminalBuilding.Aside(() => Planned(p)));
        none = plan.IsCompleted && plan.Result == null;
        return plan.IsCompleted ? plan.Result?.Shape.Plan : null;
    }

    // ---- pictures ----------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// How many rooms are still to be drawn round a camera (this world's): sections of the terminals within the distance they are
    /// drawn at, and one for a terminal there that does not stand yet. Null when none is that near: a look at each airport's distance.
    /// </summary>
    public static int? RoomsMissing(Vector3 camera) => Instance?.Rooms(camera, null);

    /// <summary>The same in words, for a log.</summary>
    public static string RoomsStatus(Vector3 camera)
    {
        var words = new List<string>();
        Instance?.Rooms(camera, words);
        return string.Join(", ", words);
    }

    private int? Rooms(Vector3 camera, List<string>? words)
    {
        int? all = null;
        foreach (var p in Known)
        {
            if (camera.DistanceTo(_origin.ToWorld(GlobalPos.FromEcef(p.Frame.Origin))) - p.Radius > TerminalBuilding.DrawM) continue;
            int n;
            if (_standing.TryGetValue(p.Key, out var building)) n = building.Undrawn(building.ToLocal(camera), TerminalBuilding.DrawM);
            // (no terminal fits its outline: the data's own building stays)
            else if (Plans.TryGetValue(p, out var plan) && plan.IsCompleted && plan.Result == null) continue;
            else n = 1;
            all = (all ?? 0) + n;
            if (n > 0) words?.Add(building != null ? $"{p.Key} {n} sections to draw" : $"{p.Key} does not stand yet");
        }
        return all;
    }

    // ---- weather and sound -----------------------------------------------------------------------------------------------------

    private readonly Dictionary<string, TerminalRoof> _roofs = [];

    /// <summary>The roof of the terminal standing within 60 m of a point (this world's), null when none does. Client only.</summary>
    public TerminalRoof? RoofNear(Vector3 at)
    {
        if (At(at, 60) is not var (p, building)) return null;
        if (!_roofs.TryGetValue(p.Key, out var roof)) _roofs[p.Key] = roof = new TerminalRoof(building.Shape.Plan);
        roof.Building = building;
        return roof;
    }

    /// <summary>Another number whenever a terminal came or went: who asked <see cref="Inside"/> once asks again.</summary>
    public static int Changes { get; private set; }

    /// <summary>Whether a point of this world is inside a terminal, under its roof.</summary>
    public static bool Inside(Vector3 at) => Instance?.At(at) != null;

    // ---- ways, for who walks by itself -----------------------------------------------------------------------------------------

    /// <summary>The terminal a point (this world's) is in, else the nearest within some metres of it; null when none stands there.</summary>
    public (TerminalPlace Place, TerminalBuilding Building)? At(Vector3 world, float within = 0)
    {
        string? best = null;
        float near = float.MaxValue;
        foreach (var (key, b) in _standing)
        {
            var q = b.ToLocal(world);
            if (q.Y < -3 || q.Y > b.Shape.Plan.Height + 3) continue;
            var at = new Vector2(q.X, q.Z);
            var outline = b.Shape.Plan.Outline;
            if (outline.Contains(at)) return (_stood[key], b);
            if (within > 0 && outline.EdgeDistance(at) is var d && d <= within && d < near) (best, near) = (key, d);
        }
        return best == null ? null : (_stood[best], _standing[best]);
    }

    /// <summary>
    /// The way on foot from one place of a terminal to another, points of the plan (<see cref="At3"/>), by escalators, stairs and
    /// travelators as anybody goes; empty when there is none. Some milliseconds to a tenth of a second: for a worker thread.
    /// </summary>
    public static List<(int Level, Vector2 At)> Way(TerminalPlan plan, int fromLevel, Vector2 from, int toLevel, Vector2 to) =>
        WalkOf(plan).From(fromLevel, from).Path(toLevel, to);

    /// <summary>Where people walk in a plan, made once: a tenth of a second the first time, for a worker thread.</summary>
    public static TerminalWalk WalkOf(TerminalPlan plan) => Walks.GetValue(plan, p => new Lazy<TerminalWalk>(() => new TerminalWalk(p, lifts: false))).Value;

    /// <summary>A way from the street to a gate and one from there to the street, points of the building's frame.</summary>
    /// <param name="Board">On from there to the bridge's door, over the landing where it ends on one (#3327); null without one.</param>
    /// <param name="Ashore">From the bridge's door to the street: down the landing's own stairs; as <paramref name="Out"/> without one.</param>
    public sealed record GateTrip(string Gate, int Door, List<Vector3> In, List<Vector3> Out, List<Vector3>? Board, List<Vector3> Ashore);

    /// <summary>
    /// In by the entrance nearest to a point of the plan, to one of the gates (<paramref name="pick"/> of them, round and round),
    /// and out again by the way a passenger who changes their mind has. Null when there is none. For a worker thread.
    /// </summary>
    public static GateTrip? TripToGate(TerminalPlan plan, Vector2 from, int pick)
    {
        if (plan.Gates.Count == 0) return null;
        var gate = plan.Gates[pick % plan.Gates.Count];
        return Trip(plan, plan.Doors.Where(d => d.Kind == DoorKind.Entrance), from, gate.Ref, gate.Door);
    }

    private static GateTrip? Trip(TerminalPlan plan, IEnumerable<TerminalDoor> entrances, Vector2 from, string name, int to)
    {
        var street = entrances.OrderBy(d => d.At.DistanceTo(from)).ToList();
        // (the way there ends in the lounge: the landing behind it is shut until its flight boards)
        var (door, bridge) = (plan.WayTo(to), plan.Doors[to]);
        static Vector2 Inside(TerminalDoor d) => d.At - d.Out * 1.1f;
        List<Vector3> Points(List<(int Level, Vector2 At)> way) => AirportTerminals.Points(plan, way);
        foreach (var e in street)
        {
            var there = Way(plan, e.Level, Inside(e), door.Level, Inside(door));
            if (there.Count < 2) continue;
            foreach (var x in street)
            {
                var back = Way(plan, door.Level, Inside(door), x.Level, Inside(x));
                if (back.Count < 2) continue;
                var street1 = At3(plan, x.Level, x.At + x.Out * 2);
                List<Vector3> into = [At3(plan, e.Level, e.At + e.Out * 2), .. Points(there)], home = [.. Points(back), street1];
                if (door == bridge) return new GateTrip(name, to, into, home, null, home);
                var ashore = Way(plan, bridge.Level, Inside(bridge), x.Level, Inside(x));
                return new GateTrip(name, to, into, home, Points(Way(plan, door.Level, Inside(door), bridge.Level, Inside(bridge))), ashore.Count < 2 ? home : [.. Points(ashore), street1]);
            }
        }
        return null;
    }

    /// <summary>A way of the plan as points of the building's frame; round the turn of stairs that have one (#3327), where the way itself knows only their two ends.</summary>
    public static List<Vector3> Points(TerminalPlan plan, IReadOnlyList<(int Level, Vector2 At)> way)
    {
        var l = new List<Vector3>(way.Count);
        for (int i = 0; i < way.Count; i++)
        {
            if (i > 0 && way[i - 1] is var a && way[i] is var b && a.Level != b.Level)
            {
                bool up = plan.Levels[b.Level].Y > plan.Levels[a.Level].Y;
                var (low, high) = up ? (a, b) : (b, a);
                if (plan.Links.Find(k => k.Turned != 0 && k.LowerLevel == low.Level && k.UpperLevel == high.Level && k.Lower.DistanceTo(low.At) < 1.2f && k.Upper.DistanceTo(high.At) < 1.2f) is { } link)
                    foreach (var c in up ? link.Climb() : link.Climb().Reverse())
                        l.Add(At3(plan, link.LowerLevel, link.Frame.Out(new Vector2(c.X, c.Z))) + Vector3.Up * c.Y);
            }
            l.Add(At3(plan, way[i].Level, way[i].At));
        }
        return l;
    }

    /// <summary>A plan point in the building's frame.</summary>
    public static Vector3 At3(TerminalPlan plan, int level, Vector2 at) => new(at.X, plan.Levels[level].Y, at.Y);

    /// <summary>The level a height over the ground floor is on.</summary>
    public static int LevelAt(TerminalPlan plan, float y) => plan.Levels.Where(l => l.Y <= y + 0.6f).DefaultIfEmpty(plan.Levels[0]).MaxBy(l => l.Y)!.Index;
}
