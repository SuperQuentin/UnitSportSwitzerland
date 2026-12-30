using System.Collections.Concurrent;
using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Styles;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Terrain.Leaves;
using UnitSport.World;

namespace UnitSport.Airports.Airfield;

/// <summary>
/// The airfields in the world (#2607): each network's (<see cref="AirportSites"/>) paint, lights, signs and buildings, planned and laid
/// on the ground by a worker as somebody comes near, the node made a little a frame. Every peer makes the same from the same network;
/// nothing is sent. A server's stands only what its bots could walk into. See <c>docs/notes/world/airfield-look.md</c>.
/// </summary>
public partial class AirfieldLook : Node3D, IOriginContainer, IOriginShiftAware
{
    /// <summary>Metres from the airport's edge: a runway's lights are looked for from an approach, a bot needs its masts only near.</summary>
    public const float StandM = 11000, DropM = 13000, SolidM = 1500;
    private const double CheckSeconds = 0.5, AgainSeconds = 12;
    /// <summary>Ground that changed is waited for this long: an airport's terminals come one after the other.</summary>
    private const double ChangedSeconds = 3;
    private const double BudgetSeconds = 0.0012;

    /// <summary>The world's own (a server has one more in every region).</summary>
    public static AirfieldLook? Instance { get; private set; }

    private sealed class Airfield
    {
        public required AirportSite Site { get; init; }
        public required EnuFrame Frame { get; init; }
        /// <summary>The middle in the airport's frame, and how far it reaches from there.</summary>
        public required (double X, double Z) Middle { get; init; }
        public required float Radius { get; init; }
        public Task<AirfieldMeshes?>? Work;
        public AirfieldStanding? Standing, Next;
        public double Again;
        /// <summary>Waiting to be built again, for ground that changed.</summary>
        public bool Changed;
        /// <summary>The ground missing when it was last built: no less the next time, and it is ground nobody has (a data region's edge).</summary>
        public double Missed = 1;
    }

    private readonly IWorldGround? _ground;
    private readonly WorldOrigin _origin;
    private readonly Action<List<Vector3>> _eyes;
    private readonly Func<CubeKey, CubeTile?> _heights;
    private readonly Func<CubeKey, byte[]?>? _covers;
    private readonly LeafChanges _changes;
    private readonly bool _solidOnly;
    private readonly List<Airfield> _known = [];
    private readonly ConcurrentQueue<IReadOnlyList<AirportSite>> _came = new();
    private readonly List<Vector3> _at = [];
    private double _wait;
    private long _day = long.MinValue;

    // the plans, made once for all the frames of this copy of the game
    private static readonly ConcurrentDictionary<AirportSite, Lazy<AirfieldPlan>> Plans = new();

    /// <param name="ground">The world's ground, whose source's networks are read; null in a server's region, which hears of them from the world's own.</param>
    /// <param name="eyes">Adds where the bodies (and the camera) are that need the airfields, in this frame.</param>
    /// <param name="heights">A leaf's heights; asked on workers (<see cref="ILeafSource.HeightsOf"/>).</param>
    /// <param name="covers">A leaf's cover, asked on workers too: only the realistic styles' pavement asks.</param>
    /// <param name="changes">Which of those changed: an airfield on one is built again.</param>
    public AirfieldLook(IWorldGround? ground, WorldOrigin origin, Func<CubeKey, CubeTile?> heights, LeafChanges changes, Action<List<Vector3>> eyes, bool solidOnly, Func<CubeKey, byte[]?>? covers = null)
    {
        Name = "AirfieldLook";
        (_ground, _origin, _heights, _changes, _eyes, _solidOnly, _covers) = (ground, origin, heights, changes, eyes, solidOnly, covers);
    }

    public AirfieldLook() : this(null, null!, _ => null, new(), _ => { }, true) { }

    // every frame of this copy of the game, and the networks it has: a server's region hears of them from the world's own
    private static readonly List<AirfieldLook> Frames = [];
    private static readonly List<AirportSite> Heard = [];

    public override async void _Ready()
    {
        lock (Frames)
        {
            Frames.Add(this);
            if (_ground == null) { _came.Enqueue(Heard.ToArray()); return; }
        }
        Instance = this;
        AirportSites.Came += Learn;   // a client's come from its server, maybe long after
        var source = _ground.Content;
        var sites = await Task.Run(() => AirportSites.LoadAsync(source));
        if (Instance == this) Learn(sites);
    }

    public override void _ExitTree()
    {
        lock (Frames)
        {
            Frames.Remove(this);
            if (Instance == this) Heard.Clear();
        }
        if (Instance != this) return;
        AirportSites.Came -= Learn;
        Instance = null;
        Plans.Clear();
    }

    /// <summary>Networks this copy of the game has got, at any time and from any thread. An airport already known is left as it is.</summary>
    public static void Learn(IReadOnlyList<AirportSite> sites)
    {
        lock (Frames)
        {
            Heard.AddRange(sites);
            foreach (var f in Frames) f._came.Enqueue(sites);
        }
    }

    private void Take()
    {
        while (_came.TryDequeue(out var sites))
            foreach (var site in sites)
            {
                if (site.Runways.Count == 0 || _known.Any(k => k.Site.Code == site.Code)) continue;
                var ends = site.Runways.SelectMany(r => new[] { r.A.At, r.B.At }).ToList();
                double x0 = ends.Min(p => p.X), x1 = ends.Max(p => p.X), y0 = ends.Min(p => p.Y), y1 = ends.Max(p => p.Y);
                _known.Add(new() { Site = site, Frame = site.Frame(), Middle = ((x0 + x1) / 2, -(y0 + y1) / 2), Radius = (float)Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0)) / 2 });
            }
    }

    // ---- where it stands ----

    public void OnOriginShifted(OriginShift shift)
    {
        foreach (var a in _known)
        {
            if (a.Standing != null) a.Standing.GlobalTransform = Transform(a.Frame);
            if (a.Next != null) a.Next.GlobalTransform = Transform(a.Frame);
        }
    }

    /// <summary>An airport's frame in this world, by three points: it may turn against the world's, or tip a little a few km off.</summary>
    private Transform3D Transform(EnuFrame f)
    {
        const double arm = 100;
        Vector3 At(double x, double y, double z) => _origin.ToWorld(GlobalPos.FromEcef(f.ToEcef(x, y, z)));
        var o = At(0, 0, 0);
        return new(new Basis((At(arm, 0, 0) - o) / (float)arm, (At(0, arm, 0) - o) / (float)arm, (At(0, 0, arm) - o) / (float)arm).Orthonormalized(), o);
    }

    public override void _Process(double delta)
    {
        if (!_came.IsEmpty) Take();
        foreach (var a in _known) (a.Next ?? a.Standing)?.Go(BudgetSeconds);
        if (!_solidOnly && GetViewport()?.GetCamera3D() is { } camera)
            foreach (var a in _known) a.Standing?.Within(camera.GlobalPosition);
        if ((_wait -= delta) > 0 || _known.Count == 0) return;
        _wait = CheckSeconds;
        _at.Clear();
        _eyes(_at);
        foreach (var a in _known) Review(a);
        if (!_solidOnly) Weather();
    }

    private void Review(Airfield a)
    {
        var middle = _origin.ToWorld(GlobalPos.FromEcef(a.Frame.ToEcef(a.Middle.X, 0, a.Middle.Z)));
        float d = float.MaxValue;
        foreach (var e in _at) d = Math.Min(d, e.DistanceTo(middle) - a.Radius);
        float near = _solidOnly ? SolidM : StandM, far = _solidOnly ? SolidM * 1.5f : DropM;
        if (d > far)
        {
            a.Standing?.QueueFree();
            a.Next?.QueueFree();
            (a.Standing, a.Next, a.Work, a.Again, a.Missed, a.Changed) = (null, null, null, 0, 1, false);
            return;
        }
        if (a.Next is { Complete: true })
        {
            // the better ground's takes the place of the first
            a.Standing?.QueueFree();
            (a.Standing, a.Next) = (a.Next, null);
            a.Standing.Visible = true;
        }
        if (a.Work is { IsCompleted: true } work)
        {
            a.Work = null;
            if (work.Result is { } made)
            {
                var node = new AirfieldStanding(made, _solidOnly) { Visible = a.Standing == null };
                AddChild(node);
                node.GlobalTransform = Transform(a.Frame);
                if (a.Standing == null) a.Standing = node; else a.Next = node;
                a.Again = made.Missing > 0 && made.Missing < a.Missed ? AgainSeconds : 0;
                a.Missed = made.Missing;
                GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"[airfield] {a.Site.Code}: {made.Plan.Paint.Count} lines in {made.Paint.Count} cells, {made.PaintTriangles} triangles, {(made.Surface is { } s ? $"{s.Slabs.Sum(d => d.Indices.Length) / 3} of concrete, {s.Wear.Sum(d => d.Indices.Length) / 3} of wear, {made.Asphalt.Sum(d => d.Indices.Length) / 3} of asphalt, {made.Floods.Count} floodlights, " : "")}{made.Plan.Lights.Count} lights, {made.Signs.Count} signs, {made.Masts.Count} masts, {made.Missing:P1} of its ground missing{(_solidOnly ? ", solid only" : "")}"));
            }
            _day = long.MinValue;
        }
        if (a.Work != null || a.Next != null || d > near) return;
        if (a.Standing != null)
        {
            // over ground that has changed since (#3062): again, once no more is likely to; the ground missing then says nothing of now's
            bool bare = !_solidOnly && StyleKit.Realistic && a.Standing.Made.Surface == null;   // made in a style without the concrete
            if (!a.Changed && (bare || a.Standing.Made.Read is { Outdated: true })) (a.Changed, a.Again, a.Missed) = (true, ChangedSeconds, 1);
            // built over ground that was not all there: again, now and then, until it is
            if (a.Again <= 0 || (a.Again -= CheckSeconds) > 0) return;
        }
        a.Changed = false;
        var (site, heights, changes, solid, surface, covers) = (a.Site, _heights, _changes, _solidOnly, StyleKit.Realistic, StyleKit.Realistic ? _covers : null);
        a.Work = Task.Run(() =>
        {
            try { return AirfieldMeshes.Build(site, Plans.GetOrAdd(site, s => new(() => AirfieldPlan.Of(s))).Value, new AirfieldSurvey(site, heights, changes, covers), solid, surface); }
            catch (Exception e) { GD.PushError($"[airfield] {site.Code}: {e}"); return null; }
        });
    }

    // ---- the wind, the night ----

    private void Weather()
    {
        long day = AirLiftField.DayNow;
        bool blow = day != _day;
        _day = day;
        var eye = GetViewport()?.GetCamera3D()?.GlobalPosition;
        float night = DayNight.Instance?.Night ?? 0;
        foreach (var a in _known)
        {
            if (a.Standing is not { } s) continue;
            if (blow)
            {
                var wind = AirLiftField.WindNow;
                s.Blow(wind.FromBearingDeg, wind.Speed);
                a.Next?.Blow(wind.FromBearingDeg, wind.Speed);
            }
            if (eye is { } e) s.Flood(e, night);
        }
    }

    // ---- for the others ----

    /// <summary>An airport's plan, once it is made; its holding positions, stop bars and PAPIs.</summary>
    public static AirfieldPlan? PlanOf(AirportSite site) => Plans.TryGetValue(site, out var p) && p.IsValueCreated ? p.Value : null;

    /// <summary>Every airfield near stands as whole as its ground lets it.</summary>
    public bool Settled => _known.Count > 0 && _known.All(a => a.Work == null && a.Next == null && a.Again <= 0 && a.Standing is null or { Complete: true, Made.Read: null or { Outdated: false } });

    /// <summary>For the checks: the ground as it is now under an airfield's plan.</summary>
    internal AirfieldSurvey SurveyOf(AirportSite site) => new(site, _heights, _changes);

    /// <summary>The airfields that stand in a body's own world: a server has one node for each of its regions.</summary>
    public static IEnumerable<(AirportSite Site, AirfieldStanding Standing)> Round(Node3D body)
    {
        AirfieldLook? its = null;
        lock (Frames)
            foreach (var f in Frames)
                if (IsInstanceValid(f) && f.IsInsideTree() && f.GetWorld3D() == body.GetWorld3D()) its = f;
        if (its == null) yield break;
        foreach (var a in its._known) if (a.Standing is { Complete: true } s) yield return (a.Site, s);
    }

    /// <summary>The site, and the airfield standing, for a code: for the checks.</summary>
    public AirportSite? SiteOf(string code) => _known.FirstOrDefault(k => k.Site.Code == code)?.Site;
    public AirfieldStanding? For(string code) => _known.FirstOrDefault(k => k.Site.Code == code)?.Standing;

    /// <summary>
    /// Switches the stop bar at a holding position (its node in the airport's taxi graph): off while an aircraft has leave to pass.
    /// They all stand lit until told. Nothing where the airport is not standing or the position has no bar.
    /// </summary>
    public void SetStopBar(string code, int node, bool lit)
    {
        if (For(code) is not { } s) return;
        var bars = s.Made.Plan.StopBars;
        for (int i = 0; i < bars.Count; i++) if (bars[i].Node == node) s.SetStopBar(i, lit);
    }
}
