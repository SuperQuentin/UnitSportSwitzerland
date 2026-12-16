using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// Walkers as people (#2253, street life S2): each walker is one person or two (two grown-ups, a grown-up and a child) drawn as
/// <see cref="SkinnedFigure"/>s near the view, posed by their bones at their own pace (<see cref="HumanMeshBuilder.PoseStride"/>,
/// never a mesh rebuilt), and as a flipbook of baked stride frames further off (<see cref="StreetPeople.Frame"/>: a plain mesh, no
/// skinning, no shadow). Their looks come from <see cref="StreetPeople"/>; how many and where from <see cref="WalkerPlaces"/>
/// (busy by place, by hour). Cosmetic and per client as the walkers always were. Docs: <c>docs/notes/world/traffic-walkers.md</c>.
/// </summary>
public partial class Traffic
{
    /// <summary>Within this (m) a person is a skinned figure, posed by its bones; past it a baked frame. Shrinks while too many are near.</summary>
    private const float SkinnedRange = 40f;
    /// <summary>At most this many skinned walker figures at once: past it the near range shrinks (<see cref="_skinnedRange"/>).</summary>
    private const int SkinnedMost = 28;
    /// <summary>Within this (m) a skinned figure is posed every tick; past it at <see cref="MidPoseHz"/>.</summary>
    private const float SmoothRange = 15f;
    private const float MidPoseHz = 12f;
    /// <summary>People are drawn to this (m); bags to <see cref="BagRange"/>.</summary>
    private const float PeopleDrawn = 180f, BagRange = 70f;

    /// <summary>The near range now (m): <see cref="SkinnedRange"/>, less while more than <see cref="SkinnedMost"/> are within it.</summary>
    private float _skinnedRange = SkinnedRange;
    private int _skinnedCount;

    /// <summary>The frame a new look's skin or frames were last built in: at most one a frame (a crowd filling never stalls a frame).</summary>
    private static ulong _builtFrame = ulong.MaxValue;

    /// <summary>One person of a walker: its node (scaled to its height, set beside its partner), its skinned figure, its far mesh, its bag.</summary>
    private sealed class Person
    {
        public readonly Node3D Root = new() { Name = "Person" };
        public readonly SkinnedFigure Figure;
        public readonly MeshInstance3D Far;
        public readonly MeshInstance3D Bag;
        public StreetPerson Look;
        public float Phase;
        /// <summary>The far frame shown, -1 none; whether the skinned figure is shown; when it was last posed (the traffic's clock).</summary>
        public int Frame = -1;
        public bool Skinned;
        public double PosedAt = double.NegativeInfinity;
        public bool StoodPosed;

        public Person(Material figure, Material plain)
        {
            Figure = new SkinnedFigure { Name = "Figure", MaterialOverride = figure, Visible = false };
            Far = new MeshInstance3D { Name = "Far", MaterialOverride = figure, Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            Bag = new MeshInstance3D { Name = "Bag", MaterialOverride = plain, Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            Root.AddChild(Figure);
            Root.AddChild(Far);
            Root.AddChild(Bag);
        }
    }

    /// <summary>A walker's people (one or two), kept with its pooled body.</summary>
    private sealed class WalkerGroup
    {
        public readonly Person[] People = new Person[2];
        public int Count;
        /// <summary>The edge its two people were last laid out for (side by side or one behind), and where each is going.</summary>
        public LaneEdge? LaidOn;
        public Vector3 Want0, Want1;
    }

    /// <summary>A single walker's collision box and a pair's (both people in it, side by side or one behind).</summary>
    private static readonly Vector3 PairBox = new(1.0f, 1.7f, 1.2f);

    private Material? _peopleMaterial;

    /// <summary>A walker's body's people, made once with its body (drawn traffic only).</summary>
    private WalkerGroup NewWalkerGroup(Node3D body)
    {
        _peopleMaterial ??= HumanMeshBuilder.FigureMaterial();
        var g = new WalkerGroup();
        for (int i = 0; i < g.People.Length; i++)
        {
            g.People[i] = new Person(_peopleMaterial, HumanMeshBuilder.Material());
            g.People[i].Root.Visible = false;
            body.AddChild(g.People[i].Root);
        }
        return g;
    }

    /// <summary>
    /// Who a walker just spawned is (from its habit, the same walker the same people): one grown-up mostly; in busier places more
    /// often two walking together, side by side where the walkway is wide enough, else one behind the other; now and then a
    /// grown-up with a child. Its pace is the slower one's.
    /// </summary>
    private void DressWalker(SlowMover m, float busy)
    {
        if (m.Visual is not WalkerGroup g) return;
        uint h = m.Habit * 2654435761u;
        int Roll(int n) { h = h * 1103515245u + 12345u; return (int)((h >> 16) % (uint)n); }
        int firstAt = PickLook(Roll(StreetPeople.Adults), adult: true, avoid: -1);
        var first = StreetPeople.Adult(firstAt);
        int roll = Roll(100);
        int pairs = 10 + (int)(15 * busy);   // 10 % in a village, a quarter in a centre
        // two grown-ups never share a look (#2331): the partner's is any other, and stands in by any other
        StreetPerson? second = roll < pairs
                ? StreetPeople.Adult(PickLook(WalkerPairs.Partner(firstAt, Roll(StreetPeople.Adults - 1), StreetPeople.Adults), adult: true, avoid: firstAt))
            : roll < pairs + 7 ? StreetPeople.Child(PickLook(Roll(StreetPeople.Children), adult: false, avoid: -1)) : null;
        g.Count = second is null ? 1 : 2;
        float pace = first.Pace;
        Place(g.People[0], first);
        if (second is { } s)
        {
            Place(g.People[1], s);
            pace = Mathf.Min(pace, s.Child ? 0.85f : s.Pace);
        }
        else g.People[1].Root.Visible = false;
        m.Cruise *= pace;
        m.Speed = m.Cruise;
        if (m.Shape.Shape is BoxShape3D box) box.Size = g.Count == 2 ? PairBox : WalkerLook.Size;
        g.LaidOn = null;
        LayOut(m, g);
        g.People[0].Root.Position = g.Want0;
        g.People[1].Root.Position = g.Want1;
    }

    /// <summary>
    /// Look <paramref name="want"/> (an index of its kind) if its skin is built, or built now if no other look was built this frame;
    /// else a built one of its kind standing in, never <paramref name="avoid"/> (the partner's, #2331), or <paramref name="want"/>
    /// built after all when no other is built yet. Returns the index taken.
    /// </summary>
    private int PickLook(int want, bool adult, int avoid)
    {
        StreetPerson Look(int i) => adult ? StreetPeople.Adult(i) : StreetPeople.Child(i);
        if (StreetPeople.HasSkin(Look(want))) return want;
        ulong frame = Engine.GetProcessFrames();
        if (_builtFrame != frame)
        {
            _builtFrame = frame;
            StreetPeople.Skin(Look(want));
            return want;
        }
        // another of its kind already built (the first few spawns of a session build their looks one a frame)
        int n = adult ? StreetPeople.Adults : StreetPeople.Children;
        int stand = WalkerPairs.StandIn(_rng.Next(n), n, i => StreetPeople.HasSkin(Look(i)), avoid);
        if (stand >= 0) return stand;
        StreetPeople.Skin(Look(want));
        return want;
    }

    private void Place(Person p, in StreetPerson look)
    {
        p.Look = look;
        p.Root.Scale = Vector3.One * look.Scale;
        p.Figure.Show(StreetPeople.Skin(look));
        p.Bag.Mesh = StreetPeople.Bag(look.Bag, look.BagColour);
        p.Frame = -1;
        p.Skinned = false;
        p.Figure.Visible = p.Far.Visible = p.Bag.Visible = false;
        p.PosedAt = double.NegativeInfinity;
        p.StoodPosed = false;
        p.Phase = (float)_rng.NextDouble();
        p.Root.Visible = true;
    }

    /// <summary>
    /// Where its people go about the walker's line: one on it; two side by side (0.6 m apart, a child 0.45) on a walkway 1.8 m
    /// wide or a crossing, else one behind the other. Set when its edge changes; the people ease there (<see cref="DrawWalkers"/>).
    /// </summary>
    private static void LayOut(SlowMover m, WalkerGroup g)
    {
        if (g.LaidOn == m.Route.Edge) return;
        g.LaidOn = m.Route.Edge;
        if (g.Count == 1)
        {
            g.Want0 = g.Want1 = Vector3.Zero;
            return;
        }
        float apart = g.People[1].Look.Child ? 0.45f : 0.6f;
        if (m.Route.Edge.Width >= 1.8f || LaneGraph.CrossingOf(m.Route.Edge) is not null)
        {
            g.Want0 = new Vector3(-apart * 0.5f, 0f, 0f);
            g.Want1 = new Vector3(apart * 0.5f, 0f, 0f);
        }
        else
        {
            // one behind the other (+Z is behind: the body faces -Z), the second a little to the side
            g.Want0 = new Vector3(0f, 0f, -0.45f);
            g.Want1 = new Vector3(0.15f, 0f, 0.45f);
        }
    }

    /// <summary>
    /// The walkers' people for this tick: each person's level of detail by its distance from the camera (skinned and posed near,
    /// a baked frame far, nothing past <see cref="PeopleDrawn"/>), their stride advanced at their own pace. Bones are set only when
    /// the pose changed and at most at <see cref="MidPoseHz"/> past <see cref="SmoothRange"/>; far frames swap only on a new frame.
    /// </summary>
    private void DrawWalkers(float dt)
    {
        if (!Drawn || _walkers.Count == 0) return;
        if (GetViewport()?.GetCamera3D() is not { } camera) return;
        var eye = camera.GlobalPosition;
        // the near range follows how many it holds: a crowd at the camera keeps at most SkinnedMost figures skinned
        if (_skinnedCount > SkinnedMost) _skinnedRange = Mathf.Max(12f, _skinnedRange * 0.9f);
        else if (_skinnedCount < SkinnedMost * 3 / 4) _skinnedRange = Mathf.Min(SkinnedRange, _skinnedRange + 1f);
        int skinned = 0;
        foreach (var m in _walkers)
        {
            if (m.Visual is not WalkerGroup g) continue;
            float d = m.Head.DistanceTo(eye);
            if (g.Count == 2)
            {
                LayOut(m, g);
                Ease(g.People[0].Root, g.Want0, dt);
                Ease(g.People[1].Root, g.Want1, dt);
            }
            for (int i = 0; i < g.Count; i++)
                if (DrawPerson(g.People[i], m.Speed, d, dt)) skinned++;
        }
        _skinnedCount = skinned;
        if (WalkerLog && _now - _walkerLogAt > 5.0) LogWalkers(eye, camera);
    }

    /// <summary><c>--walkerlog</c>: every 5 s how many walkers there are, how many people are drawn near and far, and the nearest.</summary>
    private static readonly bool WalkerLog = CmdArgs.Has("--walkerlog");
    private double _walkerLogAt = double.NegativeInfinity;

    private void LogWalkers(Vector3 eye, Camera3D camera)
    {
        _walkerLogAt = _now;
        int people = 0, near = 0, far = 0, within50 = 0, close = 0, closeSeen = 0;
        float nearest = float.MaxValue;
        foreach (var m in _walkers)
        {
            if (m.Visual is not WalkerGroup g) continue;
            float d = MathX.FlatDistance(m.Head, eye);
            nearest = Mathf.Min(nearest, d);
            if (d < 50f) within50++;
            for (int i = 0; i < g.Count; i++)
            {
                people++;
                if (!g.People[i].Root.Visible) continue;
                // (#2458) the audit's measure: people within 40 m of the eye, and those in the camera's view
                if (d < 40f)
                {
                    close++;
                    if (camera.IsPositionInFrustum(g.People[i].Root.GlobalPosition + new Vector3(0f, 1f, 0f))) closeSeen++;
                }
                if (g.People[i].Skinned) near++;
                else if (g.People[i].Far.Visible) far++;
            }
        }
        var (dwell, dwellSeen) = StreetDwellers.Within(eye, 40f, camera);
        GD.Print(FormattableString.Invariant($"[walkers] {_walkers.Count} walkers ({people} people), {within50} within 50 m, nearest {nearest:0} m; drawn {near} skinned, {far} far; busy {_wantBusy:0.00}, near range {_skinnedRange:0} m"));
        GD.Print(FormattableString.Invariant($"[crowd] within 40 m: {close} walking ({closeSeen} in view), {dwell} staying ({dwellSeen} in view); {close + dwell} people, {closeSeen + dwellSeen} in view"));
    }

    /// <summary>A person stepping over to its place in the pair (0.7 m/s), its node set only while it moves.</summary>
    private static void Ease(Node3D person, Vector3 want, float dt)
    {
        var at = person.Position;
        if (at.IsEqualApprox(want)) return;
        person.Position = at.MoveToward(want, 0.7f * dt);
    }

    /// <summary>One person this tick (see <see cref="DrawWalkers"/>): true when it is skinned.</summary>
    private bool DrawPerson(Person p, float speed, float d, float dt)
    {
        var look = p.Look;
        // its own legs' speed: a small figure's stride is shorter (no-slip at the walker's pace)
        float legs = speed / look.Scale;
        p.Phase = HumanMeshBuilder.AdvancePhase(p.Phase, legs, dt);
        bool shown = d < PeopleDrawn;
        if (p.Root.Visible != shown) p.Root.Visible = shown;
        if (!shown) return false;
        bool bag = look.Bag != StreetBag.None && d < BagRange;
        if (p.Bag.Visible != bag) p.Bag.Visible = bag;
        // near (with a margin either way, so one at the edge does not flicker), or far with no frames baked yet
        bool near = d < (p.Skinned ? _skinnedRange + 3f : _skinnedRange);
        if (!near && !StreetPeople.HasFrames(look))
        {
            ulong frame = Engine.GetProcessFrames();
            if (_builtFrame != frame)
            {
                _builtFrame = frame;
                StreetPeople.Frame(look, 0);
            }
            else near = true;
        }
        if (near)
        {
            if (!p.Skinned)
            {
                p.Skinned = true;
                p.Figure.Visible = true;
                p.Far.Visible = false;
                p.Frame = -1;
                p.PosedAt = double.NegativeInfinity;
                p.StoodPosed = false;
            }
            bool standing = legs < HumanMeshBuilder.StandingSpeed;
            if (standing)
            {
                if (!p.StoodPosed)
                {
                    HumanMeshBuilder.PoseStride(p.Figure, 0f, 0f);
                    p.StoodPosed = true;
                }
                return true;
            }
            p.StoodPosed = false;
            // within SmoothRange every tick; further a few times a second
            if (d > SmoothRange && _now - p.PosedAt < 1.0 / MidPoseHz) return true;
            p.PosedAt = _now;
            HumanMeshBuilder.PoseStride(p.Figure, legs, p.Phase);
            return true;
        }
        if (p.Skinned)
        {
            p.Skinned = false;
            p.Figure.Visible = false;
            p.Far.Visible = true;
        }
        int f = legs < HumanMeshBuilder.StandingSpeed ? StreetPeople.Frames : Math.Min(StreetPeople.Frames - 1, (int)(p.Phase * StreetPeople.Frames));
        if (f != p.Frame)
        {
            p.Frame = f;
            p.Far.Mesh = StreetPeople.Frame(look, f);
            if (!p.Far.Visible) p.Far.Visible = true;
        }
        return false;
    }

    /// <summary>A walker gone back to the pool: its people hidden.</summary>
    private static void UndressWalker(SlowMover m)
    {
        if (m.Visual is not WalkerGroup g) return;
        foreach (var p in g.People) p.Root.Visible = false;
        g.Count = 0;
    }

    // ---- density by place and hour (#2253) -----------------------------------------------------------------------------

    /// <summary>
    /// How many walkers the view wants now: the setting (a city centre's count at its busiest hour) times how busy the place round
    /// the view is (<see cref="WalkerPlaces.BusyAround"/>, 300 m) and the hour (<see cref="WalkerPlaces.AtHour"/>). With no places
    /// (a graph built without them) the setting as it was, fewer at night.
    /// </summary>
    private int WantWalkers(Vector3 focus, float night)
    {
        int setting = GameSettings.Current.TrafficWalkers;
        if (WalkerPlaces.For(_walks) is not { } places) return Want(MoverKind.Walker, night);
        if (setting <= 0) return 0;
        if ((focus - _wantAt).LengthSquared() > 25f * 25f || _now - _wantTime > 2.0)
        {
            _wantAt = focus;
            _wantTime = _now;
            _wantBusy = places.BusyAround(focus, 160f);
        }
        float hour = WalkerPlaces.AtHour(WorldClock.LocalHour);
        return Mathf.RoundToInt(setting * _wantBusy * hour);
    }

    private Vector3 _wantAt = new(float.MaxValue, 0f, 0f);
    private double _wantTime = double.NegativeInfinity;
    private float _wantBusy;

    // where walkers spawn: the walkways near the view, weighed by class and place, picked by length (rebuilt as the view moves)
    private readonly List<LaneEdge> _spawnEdges = new();
    private readonly List<float> _spawnCum = new();
    private Vector3 _spawnAt = new(float.MaxValue, 0f, 0f);
    private LaneGraph? _spawnGraph;

    /// <summary>
    /// A spot for a new walker <paramref name="minDist"/>-<paramref name="maxDist"/> m from <paramref name="focus"/>: an edge near
    /// the view picked by its length times its class's weight (<see cref="WalkerWeight"/>) and how busy its place is (a quiet
    /// one keeps a little), then a point on it in range. Null when none is found in a few tries.
    /// </summary>
    private (LaneEdge Edge, float Arc)? PickWalkerSpot(LaneGraph graph, WalkerPlaces places, Vector3 focus, float minDist, float maxDist)
    {
        if (_spawnGraph != graph || (focus - _spawnAt).LengthSquared() > 40f * 40f)
        {
            _spawnGraph = graph;
            _spawnAt = focus;
            _spawnEdges.Clear();
            _spawnCum.Clear();
            float reach = maxDist + 60f, total = 0f;
            foreach (var e in graph.Edges)
            {
                float w = WalkerWeight(e);
                if (w <= 0f) continue;
                if (MathX.FlatDistance(e.Points[0], focus) > reach && MathX.FlatDistance(e.Points[^1], focus) > reach) continue;
                w *= e.Length * (0.03f + places.Busy(e.Points[e.Points.Length / 2]));
                if (w <= 0f) continue;
                total += w;
                _spawnEdges.Add(e);
                _spawnCum.Add(total);
            }
        }
        if (_spawnEdges.Count == 0) return null;
        float all = _spawnCum[^1];
        for (int attempt = 0; attempt < 12; attempt++)
        {
            int i = _spawnCum.BinarySearch((float)_rng.NextDouble() * all);
            if (i < 0) i = ~i;
            var e = _spawnEdges[Math.Min(i, _spawnEdges.Count - 1)];
            float arc = (float)_rng.NextDouble() * e.Length;
            var (p, _) = e.Sample(arc);
            float d = MathX.FlatDistance(p, focus);
            if (d >= minDist && d <= maxDist) return (e, arc);
        }
        return null;
    }
}
