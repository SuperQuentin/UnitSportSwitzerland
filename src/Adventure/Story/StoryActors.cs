using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Adventure.Story;

/// <summary>
/// The story actors this player sees (#2483, phasing), as figures and props: what <see cref="StoryService.Shown"/> holds (the
/// server sent it to this player only), within <see cref="ShowM"/> of the player (freed past <see cref="FreeM"/>). A plain
/// child of the world, so the origin shifter moves it. A person is its cast look (<see cref="StoryCastLooks"/>), standing on the
/// ground at its place and turning to the player within <see cref="TurnM"/> (10 Hz, a transform), or sitting on its bench; the
/// escorted cast member eases to each place the server walks it to, posed mid-stride by its bones at 15 Hz; a circling prop
/// flies its circle on the server's clock (every peer of the phase sees it at the same point), its rotor turned. No collision
/// on any peer. Steps 3 and 4 reach the cast through <see cref="NodeOf"/> and <see cref="FigureOf"/>.
/// </summary>
public partial class StoryActors : Node3D
{
    public const float ShowM = 400, FreeM = 550, TurnM = 8;
    private const double RefreshEvery = 1.0, TurnEvery = 0.1, PoseEvery = 1.0 / 15, EaseSeconds = StoryService.WatchSeconds;

    public static StoryActors? Instance { get; private set; }

    private sealed class Entry
    {
        public required StoryService.ShownActor Actor;
        public required Node3D Holder;
        public SkinnedFigure? Figure;
        public Node3D? Rotor;
        public CastIdle Idle;
        public bool Grounded;
        public int Moves = -1, Looks;
        public float Yaw;
        // a follower's ease, in this node's space (the origin shifter moves the node, not these)
        public Vector3 From, To;
        public double MovedAt;
        public float Speed, Phase;
        public bool Posed;
        /// <summary>The story has moved on without it here, but the player still looks at it (<see cref="Lingers"/>).</summary>
        public bool Gone;
    }

    private readonly Func<FootPlayer?> _me;
    private readonly Func<WorldOrigin?> _origin;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly List<string> _drop = new();
    private readonly HashSet<string> _pinned = new(StringComparer.Ordinal);
    private double _next, _nextTurn, _nextPose;
    private bool _dirty = true;
    private ShaderMaterial? _material;
    private StoryService? _story;

    public StoryActors(Func<FootPlayer?> me, Func<WorldOrigin?> origin, Func<Vector3, float?> ground)
    {
        _me = me;
        _origin = origin;
        Ground = ground;
        Name = "StoryActors";
    }

    public StoryActors() : this(() => null, () => null, _ => null) { }

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
        if (_story != null && IsInstanceValid(_story)) _story.ActorsChanged -= OnChanged;
    }

    /// <summary>The ground's height under a world point, null while its tile is not there. Checks put a coarse one in its place.</summary>
    internal Func<Vector3, float?> Ground { get; set; }

    /// <summary>Checks: every figure built and placed again, as when the player arrives.</summary>
    internal void Again()
    {
        Clear();
        _dirty = true;
    }

    private void OnChanged() => _dirty = true;

    /// <summary>The figures and props drawn now (checks): the shown actors' keys.</summary>
    public IEnumerable<string> Drawn => _entries.Where(e => !e.Value.Gone).Select(e => e.Key);

    /// <summary>
    /// The node of a cast member or prop this player sees (its root: turn it, hide it, put a camera on it), made now if it was
    /// too far to be drawn (a cutscene's or a talk's way in, steps 3 and 4), and pinned: kept however far the player is until
    /// <see cref="Release"/>. It goes when this player's story stops showing it (its step range is over), pinned or not. Null
    /// when this player's story does not show it. A far one stays hidden until its tile's ground is there (<see cref="Grounded"/>).
    /// </summary>
    public Node3D? NodeOf(string cast)
    {
        _pinned.Add(cast);
        foreach (var e in _entries.Values) if (!e.Gone && e.Actor.Cast == cast) return e.Holder;
        if (_story?.ShownCast(cast) is not { } a || _origin() is not { } origin) return null;
        return Add(a, origin).Holder;
    }

    /// <summary>Unpins a cast member <see cref="NodeOf"/> pinned: drawn by distance again (freed past <see cref="FreeM"/>).</summary>
    public void Release(string cast) => _pinned.Remove(cast);

    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);

    /// <summary>
    /// As <see cref="NodeOf"/>, for a cutscene that moves it (#2622): the node stays where its director puts it (its place, its
    /// turn, its pose, whether it shows) until <see cref="GiveBack"/>. Null when this player's story does not show it.
    /// </summary>
    public Node3D? Take(string cast)
    {
        _taken.Add(cast);
        foreach (var e in _entries.Values) if (!e.Gone && e.Actor.Cast == cast) return e.Holder;
        if (_story?.ShownCast(cast) is not { } a || _origin() is not { } origin) return null;
        return Add(a, origin).Holder;
    }

    /// <summary>The node of a cast member as it is drawn now, neither made nor kept: a camera follows it while it is there.</summary>
    public Node3D? Undirected(string cast)
    {
        foreach (var e in _entries.Values) if (!e.Gone && e.Actor.Cast == cast && e.Grounded) return e.Holder;
        return null;
    }

    /// <summary>The story check's: this one was walking until now, as after a follower's move.</summary>
    public void Walking(string cast)
    {
        foreach (var e in _entries.Values) if (!e.Gone && e.Actor.Cast == cast) e.Speed = (float)StoryPhasing.WalkMps;
    }

    /// <summary>The cutscene is over for a cast member: back at its place in the story, posed as it was, drawn by distance again.</summary>
    public void GiveBack(string cast)
    {
        if (!_taken.Remove(cast)) return;
        foreach (var e in _entries.Values)
        {
            if (e.Gone || e.Actor.Cast != cast) continue;
            if (e.Figure != null)
            {
                if (e.Idle == CastIdle.Sit) StoryCastLooks.PoseSeated(e.Figure, cast);
                else HumanMeshBuilder.PosePosed(e.Figure, HumanPose.Standing);
            }
            e.Posed = false;
            if (_origin() is { } origin) Place(e, origin);
        }
    }

    /// <summary>Kept however far the player is: a talk's or a cutscene's.</summary>
    private bool Kept(string cast) => _pinned.Contains(cast) || _taken.Contains(cast);

    /// <summary>Whether a cast member's node stands on the ground (its tile is loaded); until then a far pinned one is hidden.</summary>
    public bool Grounded(string cast)
    {
        foreach (var e in _entries.Values) if (!e.Gone && e.Actor.Cast == cast) return e.Grounded;
        return false;
    }

    /// <summary>A person's skinned figure (its face's uniforms, its bones for a talk's gestures), or null.</summary>
    public SkinnedFigure? FigureOf(string cast) => NodeOf(cast) is { } n ? n.GetNodeOrNull<SkinnedFigure>("Figure") : null;

    public override void _Process(double delta)
    {
        if (_story == null && StoryService.Instance is { } s)
        {
            _story = s;
            s.ActorsChanged += OnChanged;
        }
        double now = GameClock.Now;
        if (now >= _next || _dirty)
        {
            _next = now + RefreshEvery;
            _dirty = false;
            Refresh();
        }
        if (_entries.Count == 0) return;
        Animate(now, (float)delta);
        if (now >= _nextTurn)
        {
            _nextTurn = now + TurnEvery;
            Turn();
        }
    }

    private void Refresh()
    {
        var me = _me();
        if (_story == null || me == null || !IsInstanceValid(me) || _origin() is not { } origin)
        {
            Clear();
            return;
        }
        var at = me.Global;
        // gone from the set, too far (unless a cutscene or talk pinned it), or another idle (built again below)
        _drop.Clear();
        foreach (var (key, e) in _entries)
            if (e.Gone = !_story.Shown.ContainsKey(key) && Lingers(e, me)) continue;
            else if (!_story.Shown.TryGetValue(key, out var a) || a != e.Actor || e.Looks != a.Looks
                || (!Kept(a.Cast) && a.At.HorizontalDistanceSquaredTo(at) > FreeM * FreeM)) _drop.Add(key);
        foreach (var key in _drop)
        {
            _entries[key].Holder.QueueFree();
            _entries.Remove(key);
        }
        foreach (var a in _story.Shown.Values)
        {
            if (_entries.ContainsKey(a.Key)) continue;
            if (Kept(a.Cast) || a.At.HorizontalDistanceSquaredTo(at) <= ShowM * ShowM) Add(a, origin);
        }
        foreach (var e in _entries.Values)
        {
            // waiting for its ground, or the same key at a new place (a home place by the hour); a follower eases instead
            if (e.Gone || _taken.Contains(e.Actor.Cast)) continue;
            if (!e.Grounded || (e.Moves != e.Actor.Moves && !Follows(e))) Place(e, origin);
            else if (e.Moves == e.Actor.Moves) Settle(e, origin);
        }
    }

    /// <summary>
    /// Nobody vanishes under the player's eyes: a person at rest whose steps are over stays while the player is near and has them in
    /// view, unless the story has them somewhere else near by, or a cutscene plays. Seen only: no talk, no rule reads them.
    /// </summary>
    private bool Lingers(Entry e, FootPlayer me)
    {
        const float NearM = 40;
        if (e.Figure == null || !e.Grounded || Follows(e) || Kept(e.Actor.Cast) || StoryCutscenePlayer.Instance is { Active: true }) return false;
        if (me.Global.HorizontalDistanceSquaredTo(e.Actor.At) > NearM * NearM) return false;
        if (_story!.ShownCast(e.Actor.Cast) is { } now && now.At.HorizontalDistanceSquaredTo(me.Global) < ShowM * ShowM) return false;
        return GetViewport().GetCamera3D() is { } eye && eye.IsPositionInFrustum(e.Holder.GlobalPosition + Vector3.Up);
    }

    private void Clear()
    {
        foreach (var e in _entries.Values) e.Holder.QueueFree();
        _entries.Clear();
    }

    private Entry Add(StoryService.ShownActor a, WorldOrigin origin)
    {
        _material ??= HumanMeshBuilder.FigureMaterial();
        var holder = StoryCastLooks.Build(a.Cast, a.Idle, _material);
        holder.Name = a.Key.Replace('/', '_');
        AddChild(holder);
        var e = new Entry
        {
            Actor = a, Holder = holder, Idle = a.Idle, Looks = a.Looks,
            Figure = holder.GetNodeOrNull<SkinnedFigure>("Figure"),
            Rotor = holder.GetNodeOrNull<Node3D>("Heli/Body/Rotor"),
        };
        _entries[a.Key] = e;
        Place(e, origin);
        return e;
    }

    /// <summary>The actor's place in this node's space, on the ground when the ground is there (it arrives with its tile).</summary>
    private Vector3 Spot(StoryService.ShownActor a, WorldOrigin origin, out bool grounded)
    {
        var frame = origin.Frame;
        var w = frame.ToWorld(a.At);
        grounded = false;
        if (Ground(w) is { } y)
        {
            // up along the plumb line there, not the world's Y: the server sends altitude 0, and 2 km up the two are metres apart
            w = frame.ToWorld(a.At.WithAlt(frame.AltitudeOf(w with { Y = y })));
            if (Ground(w) is { } z) w.Y = z;
            grounded = true;
        }
        // an origin shift turns this node by a hundredth of a degree: at 2.4 km from it, taking the difference put everyone 0.93 m
        // too high (#2659)
        return ToLocal(w);
    }

    private void Place(Entry e, WorldOrigin origin)
    {
        var a = e.Actor;
        var p = Spot(a, origin, out e.Grounded);
        // no ground yet (a far pinned one): hidden rather than drawn at the ellipsoid
        e.Holder.Visible = e.Grounded && StoryCast.Get(a.Cast) is not { FilmOnly: true };
        e.From = e.To = p;
        e.Moves = a.Moves;
        e.MovedAt = GameClock.Now;
        e.Holder.Position = p;
        e.Yaw = TrueNorth.WorldYaw(origin.Frame, ToGlobal(p), -Mathf.DegToRad(a.Heading));
        e.Holder.Rotation = new Vector3(0, e.Yaw, 0);
    }

    /// <summary>
    /// The ground under somebody at rest sharpens as finer tiles arrive: up to metres on a steep slope, and they stood in the air
    /// or in the rock. Their height follows it.
    /// </summary>
    private void Settle(Entry e, WorldOrigin origin)
    {
        if (GameClock.Now - e.MovedAt < EaseSeconds) return;
        var p = Spot(e.Actor, origin, out bool grounded);
        if (!grounded || p.DistanceSquaredTo(e.To) < 0.02f * 0.02f) return;
        e.From = e.To = p;
        if (e.Idle != CastIdle.Circle) e.Holder.Position = p;   // a circling one flies round To
    }

    private void Animate(double now, float delta)
    {
        bool pose = now >= _nextPose;
        if (pose) _nextPose = now + PoseEvery;
        var origin = _origin();
        foreach (var e in _entries.Values)
        {
            var a = e.Actor;
            if (_taken.Count > 0 && _taken.Contains(a.Cast)) continue;
            switch (e.Idle)
            {
                case CastIdle.Circle:
                    Circle(e, origin);
                    break;
                case CastIdle.Stand when Follows(e):
                    Follow(e, now, delta, pose, origin);
                    break;
            }
        }
    }

    /// <summary>
    /// A follower (the escort's cast, walked by the server) eases to each move; everyone else is put at its place. It is one until
    /// its last ease is over: the stop that came with the end of the escort left it where it was, part way and off the ground (#2659).
    /// </summary>
    private static bool Follows(Entry e) => e.Idle == CastIdle.Stand && (e.Actor.Follows || e.Actor.Speed > 0 || e.Speed > 0 || e.From != e.To);

    /// <summary>The escorted cast member: eases from where it was to where the server walked it, mid-stride while it moves.</summary>
    private void Follow(Entry e, double now, float delta, bool pose, WorldOrigin? origin)
    {
        var a = e.Actor;
        if (e.Moves != a.Moves && origin != null)
        {
            e.Moves = a.Moves;
            e.From = e.Holder.Position;
            e.To = Spot(a, origin, out bool grounded);
            if (!grounded) e.To.Y = e.From.Y;
            e.MovedAt = now;
            e.Speed = a.Speed;
            var d = e.To - e.From;
            if (d.X * d.X + d.Z * d.Z > 0.01f) e.Yaw = Mathf.Atan2(-d.X, -d.Z);
            e.Holder.Rotation = new Vector3(0, e.Yaw, 0);
            // a snap (a ride, a trip): no walk across
            if (d.LengthSquared() > StoryPhasing.SnapM * StoryPhasing.SnapM) e.From = e.To;
        }
        float t = Mathf.Clamp((float)((now - e.MovedAt) / EaseSeconds), 0f, 1f);
        e.Holder.Position = e.From.Lerp(e.To, t);
        if (t >= 1f) e.From = e.To;
        if (e.Figure == null) return;
        bool moving = e.Speed > 0.05f && t < 1f;
        if (moving)
        {
            e.Phase = (e.Phase + delta * e.Speed / 1.5f) % 1f;
            if (pose) HumanMeshBuilder.PoseStride(e.Figure, e.Speed, e.Phase);
            e.Posed = false;
        }
        else if (!e.Posed)
        {
            HumanMeshBuilder.PosePosed(e.Figure, HumanPose.Standing);
            e.Posed = true;
        }
    }

    /// <summary>A circling prop (the RUPPEN helicopter): its circle round its place on the simulated clock, nose along it, rotor turning.</summary>
    private void Circle(Entry e, WorldOrigin? origin)
    {
        if (!e.Grounded) return;   // its height waits for the ground under its place
        // simulated time (#2542): the circle slows with /speed, as the rest of the world, and is the same on every peer
        double t = Net.ClockSync.SimNow;
        float th = (float)(t / StoryCast.CircleSeconds % 1.0 * Mathf.Tau);
        var centre = e.To;
        e.Holder.Position = centre + new Vector3(Mathf.Cos(th) * StoryCast.CircleRadiusM, StoryCast.CircleHeightM, -Mathf.Sin(th) * StoryCast.CircleRadiusM);
        // counter-clockwise from above: the nose (−Z) along the tangent (−sin, 0, −cos), banked into the turn
        e.Holder.Rotation = new Vector3(0, Mathf.Atan2(Mathf.Sin(th), Mathf.Cos(th)), 0.18f);
        if (e.Rotor != null) e.Rotor.Rotation = new Vector3(0, (float)(t * 40 % Mathf.Tau), 0);
    }

    /// <summary>A standing person turns to the player within <see cref="TurnM"/> (a transform, 10 Hz).</summary>
    private void Turn()
    {
        var me = _me();
        if (me == null || !IsInstanceValid(me)) return;
        var p = me.GlobalPosition;
        foreach (var e in _entries.Values)
        {
            if (e.Idle != CastIdle.Stand || e.Figure == null || e.Speed > 0 || _taken.Count > 0 && _taken.Contains(e.Actor.Cast)) continue;
            var d = p - e.Holder.GlobalPosition;
            if (d.X * d.X + d.Z * d.Z > TurnM * TurnM) continue;
            e.Yaw = Mathf.LerpAngle(e.Yaw, Mathf.Atan2(-d.X, -d.Z), 0.35f);
            e.Holder.Rotation = new Vector3(0, e.Yaw, 0);
        }
    }
}
