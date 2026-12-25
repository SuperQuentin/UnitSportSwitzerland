using Godot;
using UnitSport.Avatar;
using UnitSport.Cinema;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.Adventure.Story;

/// <summary>
/// Plays the story's cutscenes on this client (#2622, <c>docs/notes/adventure/story-cutscenes.md</c>): the runtime's
/// <see cref="StoryHooks.Cutscene"/>. A cue goes through <see cref="Phase.Waiting"/> (a free moment: no menu open, on one's feet
/// again), <see cref="Phase.Loading"/> (black, the ground round the stage streams in, never longer than
/// <see cref="CutStart.LoadMost"/>, then this client says it is ready), <see cref="Phase.Playing"/> (from the server's start, on the shared
/// clock) and back. Everything it takes is given back in one place, <see cref="GiveBack"/>, whatever ended it: the end, a skip, a
/// failure, a match, a knock-out, the world closing.
///
/// <para>
/// <b>What it takes</b>: the view (a camera of its own, an anchor for the streamer), the controls (<see cref="UiFocus"/>), the HUD
/// (moved off the screen; menus and an open chat stay), the player's own body (held still and hidden, unhurt meanwhile) and the
/// other players' of the attempt here, for whom figures of their own stand on the stage. In VR the view stays the player's: the
/// picture is a framed screen on the UI panel, the head is never moved. Its look: <see cref="CutsceneScreen"/>.
/// </para>
/// </summary>
public sealed partial class StoryCutscenePlayer : Node3D, IOriginContainer, IOriginShiftAware
{
    public static StoryCutscenePlayer? Instance { get; private set; }

    public enum Phase { Idle, Waiting, Loading, Playing }

    /// <summary>Real seconds the stage has to be found, and simulated ones the server has to start it (loading: <see cref="CutStart.LoadMost"/>).</summary>
    private const double LoadSeconds = CutStart.HorizonSeconds, StartSeconds = CutStart.LoadSeconds + 8;
    public const float HoldSeconds = 0.8f;
    private const double AgainSeconds = 2.5;

    /// <summary>What the world gives it.</summary>
    public sealed class World
    {
        public required Func<FootPlayer?> Me { get; init; }
        public required Func<long, FootPlayer?> Body { get; init; }
        public required Func<WorldOrigin?> Origin { get; init; }
        public required Func<Vector3, float?> Ground { get; init; }
        /// <summary>The ground and what stands on it are there round a point.</summary>
        public required Func<Vector3, bool> Loaded { get; init; }
        /// <summary>The same without the horizon: what a shot shows close by.</summary>
        public required Func<Vector3, bool> Here { get; init; }
        /// <summary>What is still loading, for the log.</summary>
        public Func<string>? Status { get; init; }
        public required Action<Node3D> AddAnchor { get; init; }
        public required Action<Node3D> RemoveAnchor { get; init; }
        /// <summary>The camera the player looks through now that the cutscene is over (the body's, or the fly camera).</summary>
        public required Func<Camera3D?> Home { get; init; }
        public Action<string>? Toast { get; init; }
    }

    private readonly World _world = null!;
    private CutsceneScreen _screen = null!;

    private StoryCue? _cue;
    private StoryCutscene? _scene;
    private Phase _phase;
    private double _since, _askedAt, _startAt;
    private long[] _players = [];
    private int _shot = -1, _line = -1;
    private bool _asked, _captioned;
    private double _startledTo;

    // the view
    private Camera3D? _camera, _own;
    private bool _ownWasHome, _anchored;
    private ShotCamera[] _moves = [];
    // the stage
    private GlobalPos _stage;
    private float _heading;
    private bool _level, _found;
    private Vector3 _at, _right, _ahead;
    // who is on it
    private readonly List<Figure> _figures = new();
    private readonly List<string> _cast = new(), _pinned = new();
    private readonly List<FootPlayer> _offStage = new();
    // the body
    private FootPlayer? _me;
    private bool _froze, _hid;
    private ProcessModeEnum _mode;
    // the skip
    private float _held;
    private bool _released;
    private double _againUntil;

    private sealed class Figure
    {
        public required string Who;
        public required Node3D? Node;
        public SkinnedFigure? Body;
        public bool Mine;
        public float Yaw = float.NaN, Scale = 1;
        public CutPose Pose = (CutPose)(-1);
    }

    public StoryCutscenePlayer(World world)
    {
        _world = world;
        Name = "StoryCutscenes";
        ProcessPriority = 50;   // after the actors' drawer, before the ears
    }

    public StoryCutscenePlayer() : this(null!) { }

    // ---- what the world and the checks read ----------------------------------------------------------------------

    public Phase Now => _phase;
    /// <summary>The player looks at a cutscene (or at the black before it): its view and controls are taken.</summary>
    public bool Active => _phase is Phase.Loading or Phase.Playing;
    /// <summary>The ears go with the camera: on a flat screen, while it plays.</summary>
    public static bool Hears => Instance is { _phase: Phase.Playing } && !XR.XrSession.Active;
    public string Scene => _scene?.Id ?? "";
    /// <summary>Seconds into the cutscene, by the shared clock; negative before its start.</summary>
    public double At => _phase == Phase.Playing ? ClockSync.SimNow - _startAt : double.NaN;
    public double StartedAt => _startAt;
    /// <summary>Checks: the cutscene stands still at this second.</summary>
    public double? HeldAt { get; set; }
    /// <summary>Checks: how long it has stood still so, which the server's time for it leaves out.</summary>
    public double HeldFor { get; private set; }
    /// <summary>Checks: a shot tried in place of the one on now.</summary>
    public CutShot? Tried { get => _tried; set => (_tried, _triedMove) = (value, value == null ? null : MoveOf(value)); }
    /// <summary>Checks: where and how a figure stands, in place of its mark.</summary>
    public Dictionary<string, CutState> TriedAt { get; } = new(StringComparer.Ordinal);
    private CutShot? _tried;
    private ShotCamera? _triedMove;
    /// <summary>
    /// Alone, a stuck frame (a slow computer, a district coming in) holds the cutscene instead of eating a shot: at most this long
    /// in all, inside what the server waits (<see cref="CutStart.GraceSeconds"/>). With others in it the shared clock rules.
    /// </summary>
    private const double StuckFrame = 0.25, StuckMost = 5;
    private double _rolledAt, _stuck;
    public int Shot => _shot;
    /// <summary>When the shot on now began, seconds into the cutscene.</summary>
    public double StartShot => _scene != null && _shot >= 0 ? _scene.Timing.StartOf(_shot) : 0;
    public Camera3D? Camera => _camera;
    /// <summary>The middle of the stage.</summary>
    public GlobalPos Stage => _stage;
    /// <summary>How far the stage is over the ground of the moment under it (checks): 0, or NaN while there is none.</summary>
    internal float StageOver => _world.Ground(_at) is { } y ? _at.Y - y : float.NaN;
    public CutsceneScreen Screen => _screen;
    /// <summary>The players in it, the host first.</summary>
    public IReadOnlyList<long> Players => _players;
    /// <summary>A figure of the stage (<c>you</c>, a cast id), or null.</summary>
    public Node3D? On(string who)
    {
        foreach (var f in _figures) if (f.Who == who && f.Node != null && IsInstanceValid(f.Node)) return f.Node;
        return null;
    }

    // ---- life ----------------------------------------------------------------------------------------------------

    public override void _EnterTree()
    {
        Instance = this;
        Teleporter.Arrived += OnArrived;
    }

    public override void _Ready()
    {
        AddChild(_screen = new CutsceneScreen());
        _screen.SkipPressed += SkipAsked;
        StoryHooks.Cutscene = Play;
        if (StoryService.Instance is { } story) story.CutGoes += OnGo;
        if (StoryDialogue.Instance is { } panel) panel.StageYou = StageYou;
    }

    public override void _ExitTree()
    {
        Teleporter.Arrived -= OnArrived;
        GiveBack();
        DropNext();
        if (Instance == this) Instance = null;
        if (StoryHooks.Cutscene == Play) StoryHooks.Cutscene = null;
        if (StoryService.Instance is { } story) story.CutGoes -= OnGo;
        if (StoryDialogue.Instance is { } panel && panel.StageYou == StageYou) panel.StageYou = null;
    }

    private Node3D? StageYou() => On(StoryCutscene.You);

    /// <summary>The runtime's cue: played at the next free moment.</summary>
    public void Play(StoryCue cue)
    {
        string id = ((CutsceneStep)cue.Step).Cutscene;
        GiveBack();
        if (StoryCutscenes.Get(id) is not { } scene)
        {
            GD.Print($"[cutscene] '{id}' is not written: done");
            StoryService.Instance?.AskCutReady(cue);
            cue.Done();
            return;
        }
        _cue = cue;
        _scene = scene;
        _toldToGetOut = false;
        Enter(Phase.Waiting);
    }

    private void Enter(Phase phase)
    {
        _phase = phase;
        _since = RealClock.Now;
    }

    /// <summary>
    /// Nothing else has the player's hands, and they are on foot: a menu, the chat, a talk's panel, a knock-out, a ride (also
    /// someone else's) are waited for.
    /// </summary>
    private bool IsFree()
    {
        if (UiFocus.TextEntryActive || GameShell.Instance?.Top != null) return false;
        if (_world.Me() is not { } me || !IsInstanceValid(me)) return true;
        if (Out(me)) return false;
        if (StoryRides.Of(me, _world.Body) == null) return true;
        if (!_toldToGetOut) _world.Toast?.Invoke("Get off to go on with the story.");
        _toldToGetOut = true;
        return false;
    }

    private bool _toldToGetOut;

    private static bool Out(FootPlayer? me) => me != null && IsInstanceValid(me) && (me.KnockedOut || me.Downed);

    public override void _Process(double delta)
    {
        if (_phase == Phase.Idle) return;
        if (_cue is not { Live: true })
        {
            Close("the story moved on");
            return;
        }
        if (Permissions.InMatch)
        {
            // asked for again, so that a match over before the story's 2 Hz look at it leaves no step without its cutscene
            var cue = _cue;
            Close("a match began");
            cue.Retry();
            return;
        }
        if (_phase == Phase.Waiting)
        {
            if (!IsFree()) return;
            Take();
            Enter(Phase.Loading);
        }
        // knocked out all the same (it was already falling into it): the story cues it again once the body stands
        if (Out(_me))
        {
            var cue = _cue;
            Close("knocked out");
            cue.Retry();
            return;
        }
        Hold();
        if (_phase == Phase.Loading) Load(delta);
        if (_phase == Phase.Playing) Roll(delta);
    }

    // ---- taking and giving back --------------------------------------------------------------------------------------

    private void Take()
    {
        UiFocus.Set(this, true);
        StoryDialogue.Instance?.EndCaptions();   // a line said on the way (#2662) ends here
        _screen.Open(framed: XR.XrSession.Active);
        _released = false;
        _held = 0;
        _againUntil = 0;
        _asked = false;
        _shot = _line = -1;
        _startledTo = -1;
        HeldFor = 0;

        // the body: held where it is, a ride and its speed with it. A passenger, someone aboard or carried goes on with what
        // carries it, which is not this player's to stop
        _me = _world.Me();
        if (_me != null && IsInstanceValid(_me))
        {
            _me.Spared = true;
            _hid = _me.Visible;
            _me.Visible = false;
            _froze = _me is { RidingAlong: false, Aboard: false, Carrier: null } && _me.ProcessMode != ProcessModeEnum.Disabled;
            if (_froze)
            {
                _mode = _me.ProcessMode;
                _me.ProcessMode = ProcessModeEnum.Disabled;
            }
        }

        // the view: a camera like the player's, on the stage once that is known
        _own = XR.XrSession.Active ? null : GetViewport().GetCamera3D();
        _ownWasHome = _own != null && _own == _world.Home();
        var like = _own ?? XR.XrSession.Anchor;
        _camera = new Camera3D { Name = "CutsceneCamera", Near = 0.1f, Far = like?.Far ?? 20000 };
        if (like != null)
        {
            _camera.Environment = like.Environment;
            _camera.Attributes = like.Attributes;
            _camera.CullMask = like.CullMask;
        }
        AddChild(_camera);
        if (like != null) _camera.GlobalTransform = like.GlobalTransform.Orthonormalized();
        if (XR.XrSession.Active) _screen.Frame(_camera);
        _moves = new ShotCamera[_scene!.Shots.Length];
        for (int i = 0; i < _moves.Length; i++)
            _moves[i] = MoveOf(_scene.Shots[i]);
        FindStage();
    }

    private ShotCamera MoveOf(CutShot shot) => new(shot)
    {
        Place = PlaceOf, Actor = _ => null, Named = FrameOf, SetPoint = p => _at + _right * p.X + Vector3.Up * p.Y - _ahead * p.Z,
        Surface = _world.Ground, North = NorthAt, Clearance = 0.3f,
    };

    /// <summary>
    /// The one way out: everything taken is the player's again. The picture cuts to black and opens on the game. Nothing is done
    /// when nothing was taken.
    /// </summary>
    /// <param name="hold">Seconds the picture may stay black after it.</param>
    private void GiveBack(float hold = 0)
    {
        bool had = Active;
        _phase = Phase.Idle;
        _cue = null;
        if (had)
        {
            StoryDialogue.Instance?.EndCaptions();
            foreach (var f in _figures) if (f.Mine && f.Node != null && IsInstanceValid(f.Node)) f.Node.QueueFree();
            foreach (string cast in _cast) StoryActors.Instance?.GiveBack(cast);
            foreach (string cast in _pinned) StoryActors.Instance?.Release(cast);
            foreach (var p in _offStage) if (IsInstanceValid(p)) p.OffStage = false;
            if (_me != null && IsInstanceValid(_me))
            {
                _me.Spared = false;
                _me.Visible = _hid;
                if (_froze) _me.ProcessMode = _mode;
            }
            if (_camera != null)
            {
                if (_anchored) _world.RemoveAnchor(_camera);
                if (_camera.Current && !XR.XrSession.Active)
                {
                    // the camera from before, unless it was the player's own and that is another one now
                    var back = !_ownWasHome && _own != null && IsInstanceValid(_own) && _own.IsInsideTree() ? _own : _world.Home();
                    if (back != null && IsInstanceValid(back) && back.IsInsideTree()) back.MakeCurrent();
                }
                _camera.QueueFree();
            }
            _screen.Close(hold);
            UiFocus.Set(this, false);
            // the press that skipped it is still down: it must not talk, jump or mount
            PlayerInput.HoldOff();
            // a menu or the chat opened over it keeps the mouse
            if (IsInsideTree() && GameShell.Instance?.Top == null && !UiFocus.TextEntryActive) MouseCapture.Capture();
        }
        _figures.Clear();
        _cast.Clear();
        _pinned.Clear();
        _offStage.Clear();
        _players = [];
        _me = null;
        _camera = _own = null;
        _anchored = _froze = _captioned = _level = _found = false;
        _moves = [];
        _scene = null;
    }

    private void Close(string why)
    {
        GD.Print($"[cutscene] {Scene} closed: {why}");
        DropNext();
        GiveBack();
    }

    /// <summary>Seen to its end or skipped: this player is done, the mission goes on when the others are too.</summary>
    private void Finish(bool skipped)
    {
        var cue = _cue;
        bool others = _players.Length > 1;
        GD.Print($"[cutscene] {Scene} {(skipped ? $"skipped at {At:F1} s" : "seen")}");
        // black until the next cutscene has its stage, or until the ground is under the players where this one leaves them
        var (ends, heading) = (_scene?.EndsAt, _scene?.EndsHeading ?? 0);
        if (!NextIsCutscene(cue)) DropNext();
        GiveBack(ends != null ? ArriveSeconds : NextIsCutscene(cue) ? NextSeconds : 0);
        if (ends != null && cue is { Live: true }) PutDown(ends, heading);
        if (skipped && others) _world.Toast?.Invoke("Skipped. The mission goes on when the others have seen it.");
        cue?.Done();
    }

    /// <summary>The longest the picture stays black for a next cutscene to begin, and for the ground to be there after <see cref="StoryCutscene.EndsAt"/>.</summary>
    private const float NextSeconds = 3, ArriveSeconds = 12;

    /// <summary>The step after this one is a cutscene too, on the same branch.</summary>
    private static bool NextIsCutscene(StoryCue? cue) =>
        cue is { Live: true } c && c.StepIndex + 1 < c.Mission.Steps.Length && c.Mission.Steps[c.StepIndex + 1] is CutsceneStep next && Equals(next.When, c.Mission.Steps[c.StepIndex].When);

    /// <summary>The stage of the cutscene right after this one, streamed in while this one plays, so that the black between them is short.</summary>
    private Node3D? _next;
    private GlobalPos _nextAt;

    private void LoadNext()
    {
        DropNext();
        if (!NextIsCutscene(_cue)) return;
        var (mission, step) = (_cue!.Mission, _cue.StepIndex + 1);
        if (StoryCutscenes.Get(((CutsceneStep)mission.Steps[step]).Cutscene)?.Stage is not { } stage) return;
        var target = stage.At;
        if (stage.Cast is { } cast)
            foreach (var a in mission.Story?.Actors ?? [])
                if (a.Cast == cast && a.On(step)) target = a.At;
        if (target == null || AdventureService.Instance?.Quests.Locate(target) is not (var e, var n, _) || _world.Origin() is not { } origin) return;
        _nextAt = GlobalPos.FromLv95(e, n, _stage.Alt);
        AddChild(_next = new Node3D { Name = "NextStage" });
        _next.GlobalPosition = origin.Frame.ToWorld(_nextAt);
        _world.AddAnchor(_next);
    }

    private void DropNext()
    {
        if (_next == null) return;
        _world.RemoveAnchor(_next);
        _next.QueueFree();
        _next = null;
    }

    private void PutDown(AreaTarget at, float heading)
    {
        var body = _world.Me();
        var (_, e, n, _) = at;
        if (Teleporter.Instance is not { } jump || !jump.TeleportTo(GlobalPos.FromLv95(e, n, 0), at.Name) || body == null || _world.Origin() is not { } origin)
        {
            _screen.Release();
            return;
        }
        body.LookYaw = origin.Frame.WorldYaw(body.GlobalPosition, -Mathf.DegToRad(heading));
    }

    private void OnArrived() => _screen.Release();

    /// <summary>Each frame: what others may have taken meanwhile is taken back.</summary>
    private void Hold()
    {
        if (!XR.XrSession.Active && _screen.Covered && _camera is { Current: false }) _camera.MakeCurrent();
        if (_me == null || !IsInstanceValid(_me)) return;
        if (_me.Visible)
        {
            // shown meanwhile (its cabin arrived, the fly camera let go of it): it is on show again afterwards
            _hid = true;
            _me.Visible = false;
        }
        if (_froze) _me.PublishStill();
    }

    // ---- loading --------------------------------------------------------------------------------------------------

    /// <summary>
    /// Where it plays. A cast member's place comes from the server up to half a second after the step (a talk or a choice before
    /// the cutscene), so it is looked for until <see cref="_found"/>; meanwhile, and if it never comes, the player's own place.
    /// </summary>
    private void FindStage()
    {
        var stage = _scene!.Stage;
        _found = true;
        _heading = stage.Heading;
        double alt = _me?.Global.Alt ?? _world.Origin()?.ToGlobal(_camera!.GlobalPosition).Alt ?? 0;
        if (stage.Cast is { } cast && StepActor(cast) is { } actor)
        {
            _stage = actor.At;
            _heading += actor.Heading;
        }
        else if (stage.At is { } at && AdventureService.Instance?.Quests.Locate(at) is (var e, var n, _)) _stage = GlobalPos.FromLv95(e, n, alt);
        else
        {
            _found = false;
            if (_me != null) _stage = _me.Global;   // nowhere to be found: where the player is, never nowhere
            else if (_world.Origin() is { } o) _stage = o.ToGlobal(_camera!.GlobalPosition);
        }
        _level = false;
    }

    /// <summary>
    /// The actor the mission has for a cast member on this cutscene's step, once this client was sent it. Not the one of the step
    /// before, elsewhere, which is still shown for a moment.
    /// </summary>
    private StoryService.ShownActor? StepActor(string cast)
    {
        if (StoryService.Instance is not { } story || _cue is not { } cue) return null;
        return StoryPhasing.KeyOn(cue.Mission, cue.StepIndex, cast) is { } key ? story.Shown.GetValueOrDefault(key) : story.ShownMissionCast(cast);
    }

    /// <summary>The stage in this frame's world: its middle on its own ground, its right and its ahead.</summary>
    private void Lay()
    {
        if (_world.Origin() is not { } origin) return;
        var frame = origin.Frame;
        var w = frame.ToWorld(_stage);
        // every time, not once: the ground sharpens as finer tiles arrive, and the actors on it follow (StoryActors.Settle), so a
        // stage kept at its first height left the camera a metre under them
        if (_world.Ground(w) is { } y)
        {
            w.Y = y;
            if (!_level || Mathf.Abs(frame.AltitudeOf(w) - _stage.Alt) > 0.005) _stage = _stage.WithAlt(frame.AltitudeOf(w));
            _level = true;
        }
        _at = w;
        float h = Mathf.DegToRad(_heading);
        _right = frame.WorldOfEnu(w, new Vector3(Mathf.Cos(h), 0, Mathf.Sin(h)));
        _ahead = frame.WorldOfEnu(w, new Vector3(Mathf.Sin(h), 0, -Mathf.Cos(h)));
    }

    private void Load(double delta)
    {
        double waited = RealClock.Now - _since;
        if (!_found)
        {
            FindStage();
            if (!_found && waited < LoadSeconds) return;   // black meanwhile
        }
        Lay();
        // black first, then the camera goes there and the streamer with it
        if (_screen.Covered) _camera!.GlobalPosition = _at + Vector3.Up * 3;
        if (_screen.Covered && !_anchored)
        {
            _world.AddAnchor(_camera!);
            _anchored = true;
        }
        if (!_asked)
        {
            bool actors = Actors(), there = _anchored && _level && _world.Loaded(_at) && actors;
            if (!there && waited < CutStart.LoadMost(_cue!.Host, _anchored && _level && _world.Here(_at))) return;
            _asked = true;
            _askedAt = ClockSync.SimNow;
            GD.Print($"[cutscene] {Scene}: {(there ? "loaded" : "not all loaded, on as it is")} after {waited:F1} s{(there ? "" : $" (actors {(actors ? "there" : "without their ground: " + string.Join(", ", _missing))}; {_world.Status?.Invoke()})")}");
            StoryService.Instance?.AskCutReady(_cue!);   // offline the start comes back within this call
        }
        else if (ClockSync.SimNow - _askedAt > StartSeconds)
        {
            GD.Print($"[cutscene] {Scene}: the server never started it");
            Finish(skipped: false);
        }
    }

    /// <summary>Whom <see cref="Actors"/> last waited for (the log).</summary>
    private readonly List<string> _missing = new();

    /// <summary>
    /// The mission's actors on this step are asked for (and so made and kept, however far from the player), and those it moves
    /// have come and stand on their ground.
    /// </summary>
    private bool Actors()
    {
        _missing.Clear();
        if (StoryActors.Instance is not { } actors) return true;
        bool all = true;
        foreach (var a in _cue!.Mission.Story?.Actors ?? [])
        {
            if (!a.On(_cue.StepIndex) || StepActor(a.Cast) == null) continue;
            if (!_pinned.Contains(a.Cast)) _pinned.Add(a.Cast);
            actors.NodeOf(a.Cast);
        }
        foreach (var m in _scene!.Marks)
            if (!StoryCutscene.IsPlayer(m.Who) && !(StepActor(m.Who) != null && actors.Grounded(m.Who)))
            {
                all = false;
                _missing.Add(m.Who);
            }
        return all;
    }

    private void OnGo(string mission, int step, int tries, double at, long[] players)
    {
        if (_phase != Phase.Loading || _cue is not { Live: true } cue || cue.Mission.Id != mission || cue.StepIndex != step || cue.Tries != tries) return;
        _startAt = at;
        _players = players;
        if (ClockSync.SimNow - at > _scene!.Seconds - CutStart.WorthSeconds)
        {
            Finish(skipped: false);
            return;
        }
        SetStage();
        LoadNext();
        (_rolledAt, _stuck) = (ClockSync.SimNow, 0);
        GD.Print($"[cutscene] {Scene} plays for {players.Length}, {ClockSync.SimNow - at:F1} s in");
        Enter(Phase.Playing);
    }

    // ---- the stage ---------------------------------------------------------------------------------------------------

    /// <summary>The cast is taken from the story, and the players get a figure each; their bodies here are off the stage.</summary>
    private void SetStage()
    {
        foreach (long peer in _players)
            if (_world.Body(peer) is { } body && body != _me)
            {
                body.OffStage = true;
                _offStage.Add(body);
            }
        ShaderMaterial? material = null;
        foreach (var m in _scene!.Marks)
        {
            if (!StoryCutscene.IsPlayer(m.Who))
            {
                _cast.Add(m.Who);
                var node = StoryActors.Instance?.Take(m.Who);
                _figures.Add(new Figure { Who = m.Who, Node = node, Body = node?.GetNodeOrNull<SkinnedFigure>("Figure"), Scale = StoryCastLooks.LookOf(m.Who).Scale });
                continue;
            }
            int seat = m.Who == StoryCutscene.You ? 0 : 1 + Array.IndexOf(StoryCutscene.Friends, m.Who);
            if (seat >= _players.Length) continue;
            var who = BodyOf(_players[seat]);
            material ??= HumanMeshBuilder.FigureMaterial();
            var figure = new SkinnedFigure { Name = "Figure", MaterialOverride = material };
            // a player this client has never met (just arrived, a region away) still has a figure on the stage
            figure.Show(who?.StageLook ?? new FigureLook(HumanPalette.ForRider((int)(_players[seat] & 0xffff))));
            HumanMeshBuilder.PosePosed(figure, HumanPose.Standing);
            var holder = new Node3D { Name = "Stage_" + m.Who };
            holder.AddChild(figure);
            AddChild(holder);
            _figures.Add(new Figure { Who = m.Who, Node = holder, Body = figure, Mine = true });
        }
    }

    private FootPlayer? BodyOf(long peer) => _world.Body(peer) ?? (_players.Length == 1 || Multiplayer.MultiplayerPeer != null && peer == Multiplayer.GetUniqueId() ? _me : null);

    private void Move(double t, float dt, bool cut)
    {
        var frame = _world.Origin()?.Frame;
        if (frame == null) return;
        foreach (var f in _figures)
        {
            // the drawer may have made it again (another idle), or the story dropped it
            if (!f.Mine && (f.Node == null || !IsInstanceValid(f.Node)))
            {
                f.Node = StoryActors.Instance?.Take(f.Who);
                f.Body = f.Node?.GetNodeOrNull<SkinnedFigure>("Figure");
                f.Pose = (CutPose)(-1);
            }
            if (f.Node == null || !IsInstanceValid(f.Node) || _scene!.Timing.At(f.Who, t) is not { } s) continue;
            if (TriedAt.Count > 0 && TriedAt.TryGetValue(f.Who, out var tried)) s = tried;
            var p = _at + _right * s.Right - _ahead * s.Back;
            if (s.Up is { } up) p.Y = _at.Y + up;
            else if (_world.Ground(p) is { } y) p.Y = y;
            float yaw = frame.WorldYaw(_at, -Mathf.DegToRad(_heading + s.Heading));
            f.Yaw = cut || float.IsNaN(f.Yaw) ? yaw : Mathf.LerpAngle(f.Yaw, yaw, 1f - Mathf.Exp(-9f * dt));
            f.Node.GlobalPosition = p;
            f.Node.GlobalRotation = new Vector3(0, f.Yaw, 0);   // the drawer's node may be turned (an origin shift in the earth frame)
            f.Node.Visible = s.Seen;
            if (f.Body == null) continue;
            if (s.Speed > 0)
            {
                f.Body.Position = Vector3.Zero;
                HumanMeshBuilder.PoseStride(f.Body, s.Speed, s.Walked / 1.5f % 1f);
                f.Pose = (CutPose)(-1);
            }
            else if (f.Pose != s.Pose)
            {
                f.Pose = s.Pose;
                Strike(f.Body, s.Pose, f.Scale);
            }
        }
    }

    private static void Strike(SkinnedFigure body, CutPose pose, float scale)
    {
        body.Position = Vector3.Zero;
        if (pose == CutPose.Sit)
        {
            StoryCastLooks.PoseSeated(body, scale);
            return;
        }
        var arm = pose switch
        {
            CutPose.Show => ItemArmPose.Hold,
            CutPose.Look => ItemArmPose.TwoHandEye,
            CutPose.Reach => ItemArmPose.Plant,
            CutPose.Drink => ItemArmPose.Mouth,
            CutPose.Read => ItemArmPose.PhoneOpen,
            _ => ItemArmPose.None,
        };
        HumanMeshBuilder.PosePosed(body, HumanPose.Standing, arm, arm == ItemArmPose.None ? 0f : 1f);
    }

    // ---- playing -----------------------------------------------------------------------------------------------------

    private void Roll(double delta)
    {
        double now = ClockSync.SimNow, late = now - _rolledAt - StuckFrame;
        _rolledAt = now;
        if (_players.Length == 1 && late > 0 && _stuck < StuckMost)
        {
            late = Math.Min(late, StuckMost - _stuck);
            _stuck += late;
            _startAt += late;
        }
        if (HeldAt is { } held)
        {
            HeldFor += Math.Max(0, now - held - _startAt);
            _startAt = now - held;
        }
        if (_next != null && _world.Origin() is { } o) _next.GlobalPosition = o.Frame.ToWorld(_nextAt);
        double t = now - _startAt;
        var timing = _scene!.Timing;
        if (t >= timing.Seconds)
        {
            Finish(skipped: false);
            return;
        }
        Lay();
        double at = Math.Max(0, t);
        if (timing.StartledIn(_startledTo, at) is { } flock)
            StoryActors.Instance?.Undirected(flock)?.FindChild("Choughs", owned: false)?.Call(StoryChoughs.MethodName.Startle);
        _startledTo = at;
        int shot = timing.ShotAt(at);
        bool cut = shot != _shot;
        if (cut)
        {
            _shot = shot;
            _moves[shot].Reset();
            _screen.Card(_scene.Shots[shot]);
        }
        Move(at, (float)delta, cut);
        bool seen = _screen.Covered || _camera!.Current || XR.XrSession.Active;
        if (seen) (_triedMove ?? _moves[shot]).Apply(_camera!, at - timing.StartOf(shot), delta);
        _screen.Show(t < 0 ? 1f : timing.BlackAt(at), at - timing.StartOf(shot), timing.LengthOf(shot), open: t >= 0);
        Say(timing.LineAt(at));
        Skipping((float)delta);
    }

    private void Say(int line)
    {
        if (line == _line) return;
        _line = line;
        if (StoryDialogue.Instance is not { } panel) return;
        if (line < 0)
        {
            if (_captioned) panel.EndCaptions();
            _captioned = false;
            return;
        }
        var l = _scene!.Timing.Lines[line].Line;
        panel.Caption(l.Speaker, l.Text);
        _captioned = true;
    }

    // ---- the camera's questions ----------------------------------------------------------------------------------------

    private Vector3? PlaceOf(Spot s)
    {
        if (_world.Origin() is not { } origin) return null;
        // over the ground there; while that is not in, over the stage's (a far view comes in with its tiles)
        var w = origin.ToWorld(s.Global(_stage.Alt));
        if (s.Agl) w.Y = (_world.Ground(w) ?? w.Y) + s.H;
        return w;
    }

    private (Vector3, Vector3)? FrameOf(string who)
    {
        var node = On(who) ?? (StoryCutscene.IsPlayer(who) ? null : StoryActors.Instance?.Undirected(who));
        // not there (the story dropped it, a figure without a body): the stage's middle, so the picture goes on
        return node == null ? (_at, _ahead) : (node.GlobalPosition, -node.GlobalBasis.Z);
    }

    private float NorthAt(Vector3 at) => _world.Origin() is { } o ? -o.Frame.WorldYaw(at, 0) : 0;

    public void OnOriginShifted(OriginShift shift)
    {
        foreach (var m in _moves) m.Reset();   // its damped eye was in the old frame
        foreach (var f in _figures) f.Yaw = float.NaN;
    }

    // ---- skipping --------------------------------------------------------------------------------------------------------

    /// <summary>The cutscene has the player's hands: no menu and no chat over it.</summary>
    private bool Mine => UiFocus.HeldOnlyBy(this) && GameShell.Instance?.Top == null;

    /// <summary>Hold the interact key (E, the pad's Y, the left hand's Y): a press from before it, or from under a menu, does not count.</summary>
    private void Skipping(float dt)
    {
        bool down = Input.IsActionPressed(Skip);
        // let go while the cutscene has the keys; one pressed under a menu or the chat starts no hold when that closes
        _released = Mine && (_released || !down);
        // in real time: /speed does not shorten a hold
        _held = down && _released ? _held + dt / (float)Math.Max(1e-3, Engine.TimeScale) : 0;
        if (_againUntil > 0 && RealClock.Now > _againUntil) _againUntil = 0;
        _screen.Hint(_held / HoldSeconds, _againUntil > 0);
        if (_held >= HoldSeconds) Finish(skipped: true);
    }

    private static readonly StringName Skip = PlayerInput.InteractMount;

    /// <summary>The way without a hold: Esc, the pad's B, or the button on a touch screen, twice.</summary>
    public void SkipAsked()
    {
        if (_phase != Phase.Playing) return;
        if (_againUntil > 0 && RealClock.Now <= _againUntil)
        {
            Finish(skipped: true);
            return;
        }
        _againUntil = RealClock.Now + AgainSeconds;
    }

    /// <summary>
    /// The keys stay with the cutscene: only the pad's menu button, the chat (Enter, /) and the function keys pass. Everything
    /// else would act on the world behind, take the fly camera or open a panel nobody sees.
    /// </summary>
    public override void _Input(InputEvent e)
    {
        if (!Active || !Mine || !e.IsPressed()) return;
        if (e is InputEventMouse or InputEventScreenTouch or InputEventScreenDrag) return;
        if (e.IsActionPressed("ui_cancel")) SkipAsked();
        else if (e.IsAction(PlayerInput.Menu)) return;
        else if (e is InputEventKey { PhysicalKeycode: Godot.Key.Enter or Godot.Key.KpEnter or Godot.Key.Slash or (>= Godot.Key.F1 and <= Godot.Key.F12) }) return;
        GetViewport().SetInputAsHandled();
    }
}
