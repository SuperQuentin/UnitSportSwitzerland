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
    /// <summary>People are drawn to this (m).</summary>
    private const float PeopleDrawn = 180f;

    /// <summary>The near range now (m): <see cref="SkinnedRange"/>, less while more than <see cref="SkinnedMost"/> are within it.</summary>
    private float _skinnedRange = SkinnedRange;
    private int _skinnedCount;

    /// <summary>The frame a new look's skin or frames were last built in: at most one a frame (a crowd filling never stalls a frame).</summary>
    private static ulong _builtFrame = ulong.MaxValue;

    /// <summary>One person of a walker: its node (scaled to its height, set beside its partner), its skinned figure, its far mesh (a bag is in both).</summary>
    private sealed class Person
    {
        public readonly Node3D Root = new() { Name = "Person" };
        public readonly SkinnedFigure Figure;
        public readonly MeshInstance3D Far;
        public StreetPerson Look;
        /// <summary>Its look's index among <see cref="StreetPeople.Adult"/> or <see cref="StreetPeople.Child"/> (#2665: neighbours differ).</summary>
        public int LookIndex = -1;
        public bool LookChild;
        public float Phase;
        /// <summary>The far frame shown, -1 none; whether the skinned figure is shown; when it was last posed (the traffic's clock).</summary>
        public int Frame = -1;
        public bool Skinned;
        public double PosedAt = double.NegativeInfinity;
        public bool StoodPosed;

        public Person(Material figure)
        {
            Figure = new SkinnedFigure { Name = "Figure", MaterialOverride = figure, Visible = false };
            Far = new MeshInstance3D { Name = "Far", MaterialOverride = figure, Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            Root.AddChild(Figure);
            Root.AddChild(Far);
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
            g.People[i] = new Person(_peopleMaterial);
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
        LooksAround(m);
        int firstAt = PickLook(Roll(StreetPeople.Adults), adult: true, avoid: -1);
        var first = StreetPeople.Adult(firstAt);
        WalkerPairs.Wears(_adultNear, firstAt, 0f);
        int roll = Roll(100);
        int pairs = 10 + (int)(15 * busy);   // 10 % in a village, a quarter in a centre
        // two grown-ups never share a look (#2331): the partner's is any other, and stands in by any other
        StreetPerson? second = roll < pairs
                ? StreetPeople.Adult(_secondAt = PickLook(WalkerPairs.Partner(firstAt, Roll(StreetPeople.Adults - 1), StreetPeople.Adults), adult: true, avoid: firstAt))
            : roll < pairs + 7 ? StreetPeople.Child(_secondAt = PickLook(Roll(StreetPeople.Children), adult: false, avoid: -1)) : null;
        g.Count = second is null ? 1 : 2;
        float pace = first.Pace;
        Place(g.People[0], first, firstAt);
        if (second is { } s)
        {
            Place(g.People[1], s, _secondAt);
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
        int n = adult ? StreetPeople.Adults : StreetPeople.Children;
        var near = adult ? _adultNear : _childNear;
        // (#2665) none worn round here, else the one worn farthest away
        want = WalkerPairs.Spread(want, near, n, LookClear, avoid);
        var look = adult ? StreetPeople.Adult(want) : StreetPeople.Child(want);
        if (StreetPeople.HasSkin(look)) return want;
        ulong frame = Engine.GetProcessFrames();
        if (_builtFrame != frame)
        {
            _builtFrame = frame;
            StreetPeople.Skin(look);
            return want;
        }
        // another of its kind already built (the first few spawns of a session build their looks one a frame), by the same rule
        int stand = WalkerPairs.Spread(want, near, n, LookClear, avoid, adult ? AdultBuilt : ChildBuilt);
        if (stand >= 0) return stand;
        StreetPeople.Skin(look);
        return want;
    }

    /// <summary>(#2665) How far a look must be worn from a new walker for it to take that look (m): about a street's view.</summary>
    private const float LookClear = 40f;

    /// <summary>Each look's nearest wearer round the walker being dressed (m), filled by <see cref="LooksAround"/>: kept, never per spawn.</summary>
    private readonly float[] _adultNear = new float[StreetPeople.Adults], _childNear = new float[StreetPeople.Children];
    private int _secondAt;

    private static readonly System.Func<int, bool> AdultBuilt = i => StreetPeople.HasSkin(StreetPeople.Adult(i));
    private static readonly System.Func<int, bool> ChildBuilt = i => StreetPeople.HasSkin(StreetPeople.Child(i));

    /// <summary>
    /// (#2665) The looks worn within <see cref="LookClear"/> of <paramref name="m"/>, by the other walkers (both of a pair) and the street
    /// dwellers: once a spawn, over the walkers and the dwellers shown, nothing kept per frame.
    /// </summary>
    private void LooksAround(SlowMover m)
    {
        System.Array.Fill(_adultNear, float.MaxValue);
        System.Array.Fill(_childNear, float.MaxValue);
        foreach (var o in _walkers)
        {
            if (o == m || o.Visual is not WalkerGroup g) continue;
            float d = MathX.FlatDistance(o.Head, m.Head);
            if (d >= LookClear) continue;
            for (int i = 0; i < g.Count; i++)
            {
                var p = g.People[i];
                WalkerPairs.Wears(p.LookChild ? _childNear : _adultNear, p.LookIndex, d);
            }
        }
        StreetDwellers.LooksWithin(m.Head, LookClear, _adultNear);
    }

    private void Place(Person p, in StreetPerson look, int index)
    {
        p.Look = look;
        p.LookIndex = index;
        p.LookChild = look.Child;
        p.Root.Scale = Vector3.One * look.Scale;
        p.Figure.Show(StreetPeople.Skin(look));
        p.Frame = -1;
        p.Skinned = false;
        p.Figure.Visible = p.Far.Visible = false;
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
                if (DrawPerson(g.People[i], m.Speed, d, dt, m.Holding && Aurora.Stargazers.Watching(m.Habit, _now))) skinned++;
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
        GD.Print(FormattableString.Invariant($"[walkers] {_walkers.Count} walkers ({people} people), {within50} within 50 m, nearest {nearest:0} m; drawn {near} skinned, {far} far; busy {_wantBusy:0.00}, near range {_skinnedRange:0} m; want {_wantNear} near (staying {_dwellersNear}), {CrowdRecycled} recycled"));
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
    private bool DrawPerson(Person p, float speed, float d, float dt, bool gazing = false)
    {
        // dressed under another style (its mesh is that style's): the same person again in this one's
        if (p.Look.Detail != HumanMeshBuilder.FigureDetail) Place(p, p.Look.InStyle(), p.LookIndex);
        var look = p.Look;
        // its own legs' speed: a small figure's stride is shorter (no-slip at the walker's pace)
        float legs = speed / look.Scale;
        p.Phase = HumanMeshBuilder.AdvancePhase(p.Phase, legs, dt);
        bool shown = d < PeopleDrawn;
        if (p.Root.Visible != shown) p.Root.Visible = shown;
        if (!shown) return false;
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
            // a walker that stopped for the northern lights looks up at them (#2945); its head comes down as it walks on
            Aurora.Stargazers.LookUp(p.Figure, gazing ? 1f - legs / 0.8f : 0f, dt);
            if (standing)
            {
                if (!p.StoodPosed)
                {
                    HumanMeshBuilder.PoseStride(p.Figure, 0f, 0f, bearing: look.Bearing);
                    p.StoodPosed = true;
                }
                return true;
            }
            p.StoodPosed = false;
            // within SmoothRange every tick; further a few times a second
            if (d > SmoothRange && _now - p.PosedAt < 1.0 / MidPoseHz) return true;
            p.PosedAt = _now;
            HumanMeshBuilder.PoseStride(p.Figure, legs, p.Phase, bearing: look.Bearing);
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

    // ---- the crowd: density by place and hour, kept where the view is (#2253, #2458) -------------------------------------

    /// <summary>
    /// A walkway's walkers at full busy-ness (a city centre or an old town at its busiest hour, the default setting): one per this
    /// many metres within <see cref="CrowdNear"/> m of the view (#2458: about 30 people in a centre's 40 m, as on a Swiss street at
    /// noon; 18 m gave 11-15 at Nyon Grand-Rue and Pâquis, a third of main's flat 120). Each walker is one person or two.
    /// </summary>
    private const float MetresPerWalker = 5f;
    /// <summary>The ring where the crowd is full (m); past it, to <see cref="CrowdFar"/>, it thins to <see cref="FarShare"/>.</summary>
    private const float CrowdNear = 60f, CrowdFar = 130f, FarShare = 0.3f;
    /// <summary>A walker never appears or vanishes in the camera's view closer than this (m), once the place has filled.</summary>
    private const float PopInView = 70f;
    /// <summary>For this long (s) after a new walk graph or a jump of the view, walkers may appear anywhere: the place is loading.</summary>
    private const double FillWindow = 8.0;
    /// <summary>The density's crowd falls off with distance from the view (1 near, <see cref="FarShare"/> in the far ring, none past it).</summary>
    private static float CrowdFalloff(float d) => d <= CrowdNear ? 1f : d <= CrowdFar ? FarShare : 0f;

    /// <summary>
    /// How many walkers the view wants now (#2458): the walkways round it, each metre weighed by how busy its place is (S1's class,
    /// <see cref="WalkerPlaces"/>) and by distance (<see cref="CrowdFalloff"/>), at one walker per <see cref="MetresPerWalker"/> m,
    /// times the hour (<see cref="WalkerPlaces.AtHour"/>) and the setting (120: the default), less the street's staying people
    /// near (S13's dwellers count toward the crowd). At most the setting. With no places (a graph built without them) the setting
    /// as it was, fewer at night.
    /// </summary>
    private int WantWalkers(Vector3 focus, float night)
    {
        int setting = GameSettings.Current.TrafficWalkers;
        if (WalkerPlaces.For(_walks) is not { } places) return Want(MoverKind.Walker, night);
        if (setting <= 0 || _walks is null) return 0;
        Crowd(_walks, places, focus);
        if (_now - _wantTime > 2.0)
        {
            _wantTime = _now;
            _dwellersNear = StreetDwellers.Within(focus, CrowdNear, null).Near;
        }
        float scale = setting / (float)GameSettings.DefaultWalkers * WalkerPlaces.AtHour(WorldClock.LocalHour);
        // a walker is 1.4 people on average: the staying people near stand in for some of the near ring's walkers (at most half)
        float near = _crowdNear * scale, stay = Mathf.Min(near * 0.5f, _dwellersNear / 1.4f);
        _wantNear = Mathf.RoundToInt(near - stay);
        return Math.Min(setting, Mathf.RoundToInt(near - stay + _crowdFar * scale));
    }

    private double _wantTime = double.NegativeInfinity;
    private int _dwellersNear, _wantNear;
    /// <summary>For the log: the near ring's mean busy-ness (0..1).</summary>
    private float _wantBusy;

    // the crowd's walkways near the view: edges weighed by class, place and distance, picked by that weight (rebuilt as the view
    // moves), and the walkers they want near and far (at the setting's full count, the busiest hour)
    private readonly List<LaneEdge> _spawnEdges = new();
    private readonly List<float> _spawnCum = new();
    private Vector3 _spawnAt = new(float.MaxValue, 0f, 0f);
    private LaneGraph? _spawnGraph;
    private float _crowdNear, _crowdFar;
    private double _fillUntil;

    /// <summary>The crowd's walkways and numbers about <paramref name="focus"/>, rebuilt when the view has moved 25 m or the graph changed.</summary>
    private void Crowd(LaneGraph graph, WalkerPlaces places, Vector3 focus)
    {
        if (_spawnGraph == graph && (focus - _spawnAt).LengthSquared() < 25f * 25f) return;
        // a new graph or a jump (a teleport, a fast drive): the place is (re)loading, walkers may fill it anywhere for a moment
        if (_spawnGraph != graph || (focus - _spawnAt).LengthSquared() > 150f * 150f) _fillUntil = _now + FillWindow;
        _spawnGraph = graph;
        _spawnAt = focus;
        _spawnEdges.Clear();
        _spawnCum.Clear();
        float total = 0f, near = 0f, far = 0f, nearLen = 0f, nearBusy = 0f;
        float reach = CrowdFar + 40f;
        foreach (var e in graph.Edges)
        {
            float w = WalkerWeight(e);
            if (w <= 0f) continue;
            var pts = e.Points;
            if (MathX.FlatDistance(pts[0], focus) > reach && MathX.FlatDistance(pts[^1], focus) > reach
                && MathX.FlatDistance(pts[pts.Length / 2], focus) > reach) continue;
            float busy = places.Busy(pts[pts.Length / 2]);
            if (busy <= 0f) continue;
            // its metres near and far, segment by segment
            float n = 0f, f = 0f;
            for (int i = 1; i < pts.Length; i++)
            {
                float len = MathX.FlatDistance(pts[i - 1], pts[i]);
                float d = MathX.FlatDistance((pts[i - 1] + pts[i]) * 0.5f, focus);
                if (d <= CrowdNear) n += len;
                else if (d <= CrowdFar) f += len;
            }
            if (n + f <= 0f) continue;
            float weight = w * busy;
            near += n * weight / MetresPerWalker;
            far += f * FarShare * weight / MetresPerWalker;
            nearLen += n * w;
            nearBusy += n * w * busy;
            total += (n + f * FarShare) * weight;
            _spawnEdges.Add(e);
            _spawnCum.Add(total);
        }
        _crowdNear = near;
        _crowdFar = far;
        _wantBusy = nearLen > 0f ? nearBusy / nearLen : 0f;
    }

    /// <summary>
    /// A spot for a new walker <paramref name="minDist"/>-<paramref name="maxDist"/> m from <paramref name="focus"/> (#2458): an edge
    /// of the crowd's (<see cref="Crowd"/>) picked by its weight, then a point on it weighed by distance the same way; never in the
    /// camera's view nearer than <see cref="PopInView"/> once the place has filled. Null when none is found in a few tries.
    /// </summary>
    private (LaneEdge Edge, float Arc)? PickWalkerSpot(LaneGraph graph, WalkerPlaces places, Vector3 focus, float minDist, float maxDist)
    {
        Crowd(graph, places, focus);
        if (_spawnEdges.Count == 0) return null;
        var camera = _now < _fillUntil ? null : GetViewport()?.GetCamera3D();
        float all = _spawnCum[^1];
        for (int attempt = 0; attempt < 16; attempt++)
        {
            int i = _spawnCum.BinarySearch((float)_rng.NextDouble() * all);
            if (i < 0) i = ~i;
            var e = _spawnEdges[Math.Min(i, _spawnEdges.Count - 1)];
            float arc = (float)_rng.NextDouble() * e.Length;
            var (p, _) = e.Sample(arc);
            float d = MathX.FlatDistance(p, focus);
            if (d < minDist || d > maxDist) continue;
            if (camera != null && d < PopInView && InView(camera, p)) continue;
            return (e, arc);
        }
        return null;
    }

    /// <summary>Whether a person standing at <paramref name="p"/> is in <paramref name="camera"/>'s view (its frustum, its middle).</summary>
    private static bool InView(Camera3D camera, Vector3 p) => camera.IsPositionInFrustum(p + new Vector3(0f, 1f, 0f));

    /// <summary>
    /// (#2458) Keeps the crowd at the view: the walkers drift off along the walkways and spread over the whole ring, so while the
    /// near ring holds fewer than it wants and the count is full, one far walker out of view (past <see cref="CrowdNear"/> + 30 m)
    /// is dropped a tick, and the spawns put one back near (out of view). Four times a second at most.
    /// </summary>
    private void KeepCrowdNear(Vector3 focus, int want)
    {
        if (_walkers.Count < want || _now - _crowdTrimAt < 0.25) return;
        _crowdTrimAt = _now;
        int near = 0;
        foreach (var m in _walkers)
            if (MathX.FlatDistance(m.Head, focus) <= CrowdNear) near++;
        if (near >= _wantNear * 0.85f) return;
        var camera = GetViewport()?.GetCamera3D();
        SlowMover? drop = null;
        float farthest = CrowdNear + 30f;
        foreach (var m in _walkers)
        {
            float d = MathX.FlatDistance(m.Head, focus);
            if (d <= farthest || (camera != null && d < PopInView * 2f && InView(camera, m.Head))) continue;
            (drop, farthest) = (m, d);
        }
        if (drop is null) return;
        _walkers.Remove(drop);
        DropMover(drop);
        CrowdRecycled++;
    }

    private double _crowdTrimAt = double.NegativeInfinity;
    /// <summary>Far walkers dropped so a near one could spawn (#2458, for the log).</summary>
    public int CrowdRecycled;
}
