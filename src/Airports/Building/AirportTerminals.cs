using System.Collections.Concurrent;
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
/// their bots can touch. Nothing is sent: every peer plans the same terminal from the same network. A peer without the network
/// keeps the data's own solid. See <c>docs/notes/world/airport-terminals.md</c>.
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
    private static readonly ConcurrentDictionary<string, Task<(TerminalShape Shape, InteriorMeshBuilder.TerminalShellMesh Shell)?>> Plans = new();
    private static readonly ConcurrentDictionary<string, Lazy<TerminalWalk>> Walks = new();

    private readonly IWorldGround? _ground;
    private readonly WorldOrigin _origin;
    private readonly Action<List<Vector3>> _eyes;
    private readonly Action<IReadOnlyCollection<CubeKey>>? _changed;
    private readonly bool _solidOnly;
    private readonly Dictionary<string, TerminalBuilding> _standing = [];
    private readonly HashSet<string> _laid = [];
    private readonly List<Vector3> _at = [];
    private double _wait;

    /// <param name="ground">The world's ground, whose source's networks this node reads; null in a region, which uses what was read.</param>
    /// <param name="eyes">Adds where the bodies (and the camera) are that need the buildings, in this frame.</param>
    /// <param name="changed">Told the leaves whose ground and buildings changed with the networks read.</param>
    public AirportTerminals(IWorldGround? ground, WorldOrigin origin, Action<List<Vector3>> eyes, bool solidOnly, Action<IReadOnlyCollection<CubeKey>>? changed = null)
    {
        Name = "AirportTerminals";
        (_ground, _origin, _eyes, _solidOnly, _changed) = (ground, origin, eyes, solidOnly, changed);
    }

    public AirportTerminals() : this(null, null!, _ => { }, true) { }

    /// <summary>Whether the networks were read.</summary>
    public static bool Loaded { get; private set; }
    /// <summary>Every terminal of the networks, planned or not.</summary>
    public static IReadOnlyList<TerminalPlace> Known { get; private set; } = [];
    public IReadOnlyDictionary<string, TerminalBuilding> Standing => _standing;

    public override async void _Ready()
    {
        Frames.Add(this);
        // (a region's ground was made with what is laid by now)
        foreach (var p in TerminalGround.Places) _laid.Add(p.Key);
        if (_ground == null) return;
        Instance = this;
        var source = _ground.Content;
        int era = _era;
        var sites = await Task.Run(() => World.AirportSites.LoadAsync(source));
        // (a check's: the networks come as if sent, this many seconds into the world)
        if (CmdArgs.Int("--terminallate") is int late) await ToSignal(GetTree().CreateTimer(late), SceneTreeTimer.SignalName.Timeout);
        if (era != _era) return;
        Learn(sites);
        Loaded = true;
    }

    // terminals of networks that came in, for the world of that number
    private static readonly ConcurrentQueue<(int Era, List<TerminalPlace> Places)> Came = new();
    private static volatile int _era;

    /// <summary>
    /// Networks this copy of the game has just got, at any time and from any thread: their terminals are planned and stood as
    /// those known from the start. An airport already known is left as it is.
    /// </summary>
    public static void Learn(IEnumerable<AirportSite> sites)
    {
        int era = _era;
        Task.Run(() =>
        {
            try { Came.Enqueue((era, sites.SelectMany(TerminalPlace.Of).ToList())); }
            catch (Exception e) { GD.PushError($"[terminals] a network that came in: {e}"); }
        });
    }

    private static void Take()
    {
        while (Came.TryDequeue(out var came))
        {
            if (came.Era != _era) continue;
            var fresh = came.Places.Where(p => !Known.Any(k => k.Key == p.Key)).ToList();
            if (fresh.Count == 0) continue;
            Known = [.. Known, .. fresh];
            GD.Print($"[terminals] {fresh.Count} terminal(s): {string.Join(", ", fresh.Select(p => p.Key))}");
        }
    }

    public override void _ExitTree()
    {
        Frames.Remove(this);
        if (Instance != this) return;
        // (another world has other airports)
        Instance = null;
        _era++;
        (Known, Loaded) = ([], false);
        TerminalGround.Clear();
        Plans.Clear();
        Walks.Clear();
    }

    public void OnOriginShifted(OriginShift shift) => Place();

    private void Place()
    {
        foreach (var p in Known)
            if (_standing.TryGetValue(p.Key, out var b)) b.GlobalTransform = Transform(p, b.Shape.Plan);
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
        if ((_wait -= delta) > 0 || Known.Count == 0) return;
        _wait = CheckSeconds;
        _at.Clear();
        _eyes(_at);
        foreach (var p in Known)
        {
            var middle = _origin.ToWorld(GlobalPos.FromEcef(p.Frame.Origin));
            float d = float.MaxValue;
            foreach (var e in _at) d = Math.Min(d, e.DistanceTo(middle) - p.Radius);
            // ground another frame had laid: this one reads it again too
            if (TerminalGround.Has(p) && _laid.Add(p.Key)) _changed?.Invoke(TerminalGround.Leaves(p, LeafFrames.LeafLevel));
            bool stands = _standing.TryGetValue(p.Key, out var building);
            if (stands && d > DropM) { building!.QueueFree(); _standing.Remove(p.Key); }
            if (stands || d > PlanM) continue;
            var plan = Plans.GetOrAdd(p.Key, _ => TerminalBuilding.Aside(() => Planned(p)));
            if (!plan.IsCompleted || d > NearM || plan.Result is not { } made) continue;
            // the data's own building goes as this one comes
            TerminalGround.Add(p);
            if (_laid.Add(p.Key)) _changed?.Invoke(TerminalGround.Leaves(p, LeafFrames.LeafLevel));
            building = TerminalBuilding.Create(made.Shape, made.Shell, _solidOnly);
            building.Name = p.Key;
            building.Eyes = _eyes;
            AddChild(building);
            building.GlobalTransform = Transform(p, made.Shape.Plan);
            _standing[p.Key] = building;
            GD.Print($"[terminals] {p.Key} stands: {made.Shape.Plan.Outline.Area:F0} m2, {made.Shape.Plan.Gates.Count} gates, plan {made.Shape.Plan.Fingerprint():x16}{(_solidOnly ? ", solid only" : "")}");
        }
    }

    /// <summary>Null, said once, for an outline no terminal fits: the data's own building stays.</summary>
    private static (TerminalShape Shape, InteriorMeshBuilder.TerminalShellMesh Shell)? Planned(TerminalPlace p)
    {
        try
        {
            if (TerminalPlanner.Plan(p.Input, out string why) is { } plan) return TerminalBuilding.Prepare(plan);
            GD.Print($"[terminals] {p.Key} keeps its own building: {why}");
        }
        catch (Exception e) { GD.PushError($"[terminals] {p.Key}: {e}"); }
        return null;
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

    /// <summary>Whether a point of this world is inside a terminal, under its roof.</summary>
    public static bool Inside(Vector3 at) => Instance?.At(at) != null;

    // ---- ways, for who walks by itself -----------------------------------------------------------------------------------------

    /// <summary>The terminal a point (this world's) is in or within some metres of; null when none stands there.</summary>
    public (TerminalPlace Place, TerminalBuilding Building)? At(Vector3 world, float within = 0)
    {
        foreach (var p in Known)
            if (_standing.TryGetValue(p.Key, out var b))
            {
                var q = b.ToLocal(world);
                if (q.Y < -3 || q.Y > b.Shape.Plan.Height + 3) continue;
                var at = new Vector2(q.X, q.Z);
                var outline = b.Shape.Plan.Outline;
                if (outline.Contains(at) || within > 0 && outline.EdgeDistance(at) <= within) return (p, b);
            }
        return null;
    }

    /// <summary>
    /// The way on foot from one place of a terminal to another, points of the plan (<see cref="At3"/>), by escalators, stairs and
    /// travelators as anybody goes; empty when there is none. Some milliseconds to a tenth of a second: for a worker thread.
    /// </summary>
    public static List<(int Level, Vector2 At)> Way(TerminalPlan plan, int fromLevel, Vector2 from, int toLevel, Vector2 to) =>
        Walks.GetOrAdd(plan.Key, _ => new Lazy<TerminalWalk>(() => new TerminalWalk(plan, lifts: false))).Value.From(fromLevel, from).Path(toLevel, to);

    /// <summary>A way from the street to a gate and one from there to the street, points of the building's frame.</summary>
    public sealed record GateTrip(string Gate, List<Vector3> In, List<Vector3> Out);

    /// <summary>
    /// In by the entrance nearest to a point of the plan, to one of the gates (<paramref name="pick"/> of them, round and round),
    /// and out again by the way a passenger who changes their mind has. Null when there is none. For a worker thread.
    /// </summary>
    public static GateTrip? TripToGate(TerminalPlan plan, Vector2 from, int pick)
    {
        var street = plan.Doors.Where(d => d.Kind == DoorKind.Entrance).OrderBy(d => d.At.DistanceTo(from)).ToList();
        if (street.Count == 0 || plan.Gates.Count == 0) return null;
        var gate = plan.Gates[pick % plan.Gates.Count];
        var door = plan.Doors[gate.Door];
        static Vector2 Inside(TerminalDoor d) => d.At - d.Out * 1.1f;
        List<Vector3> Points(List<(int Level, Vector2 At)> way) => way.Select(p => At3(plan, p.Level, p.At)).ToList();
        foreach (var e in street)
        {
            var there = Way(plan, e.Level, Inside(e), door.Level, Inside(door));
            if (there.Count < 2) continue;
            foreach (var x in street)
            {
                var back = Way(plan, door.Level, Inside(door), x.Level, Inside(x));
                if (back.Count < 2) continue;
                return new GateTrip(gate.Ref, [At3(plan, e.Level, e.At + e.Out * 2), .. Points(there)], [.. Points(back), At3(plan, x.Level, x.At + x.Out * 2)]);
            }
        }
        return null;
    }

    /// <summary>A plan point in the building's frame.</summary>
    public static Vector3 At3(TerminalPlan plan, int level, Vector2 at) => new(at.X, plan.Levels[level].Y, at.Y);

    /// <summary>The level a height over the ground floor is on.</summary>
    public static int LevelAt(TerminalPlan plan, float y) => plan.Levels.Where(l => l.Y <= y + 0.6f).DefaultIfEmpty(plan.Levels[0]).MaxBy(l => l.Y)!.Index;
}
