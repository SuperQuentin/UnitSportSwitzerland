using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Core;

/// <summary>
/// Headless-ish verification helper: places the camera, waits for streaming to settle,
/// writes a PNG and quits. Lets screenshots be captured from the command line without
/// an editor attached.
///
///   godot --path . -- --shot x,y,z,pitchDeg,yawDeg,seconds,out.png
///   godot --path . -- --shot-queue shots.txt [--nohud]
///
/// The queue form stays up and takes one shot per line appended to the file (same seven
/// fields as --shot; blank lines and # comments skipped, "quit" exits). On macOS every
/// launch brings Godot to the front, so a series of pictures should cost one launch.
/// A queued shot's y may be "g1.7": that high above the ground, once it has streamed in. Or
/// "i1.6", inside a house (#320): x, z is a point in front of a front door (within 30 m, on its
/// outer side); that door is opened, and once its interior is built the camera goes as far
/// behind the doorway as the point stands in front of it, 1.6 m above the sill, turned as asked,
/// carried into the rooms (<see cref="Interiors.DoorLink.ToInside"/>): stand in front of a house
/// looking at it, and the picture is from that far inside, looking on. Offline only, and best
/// last in a queue: the door is left open.
/// "l1.6" (#1306) is a point of the interior the last "i" line went into, in its plan's own frame (x, z across
/// the building, y over the ground floor's level; pitch and yaw in that frame too): stills and glides inside,
/// one take through the rooms. The camera stays in until a line that is not "l".
/// A line starting with '/' is typed into the chat between two shots (<c>/style cartoon</c>,
/// <c>/time set 19:30</c>), so one launch can picture a live change.
/// A line whose path is "~ease", "~lin", "~in" or "~out" is a glide: the camera moves there from the last line's pose over
/// its seconds, no picture taken (camera moves for a clip, <see cref="IsGlide"/>). "~exp" (#1430 H4, the street-to-Earth
/// pull-back) eases like "~ease" but grows the height geometrically (the same zoom every second, 2 m to 12,000 km),
/// above the ground for a "g" line.
/// "fov 6.87" sets the camera's vertical field of view, degrees, for the shots after it (#1433: a lens's
/// zoom, 6.87 is the camera item's 200 mm; the level of detail follows <see cref="Styles.LodScale"/>); below 1° it is a
/// frustum of that angle (<see cref="CameraLens"/>, the telescope's, #1440).
/// "puppet a320 E,N,alt,heading,speed[,climb]" (#1430) sends a machine across the shots after it, in a straight
/// line (<see cref="SpawnPuppet"/>: <c>Movie/FilmPuppet</c>, the street-to-Earth film's airliner and saucer).
/// "at E,N" puts the lines after it at that LV95 place, as a game started there (#2716).
/// "shift dE,dN" moves the floating origin by that many metres with the camera still (#185), then
/// logs the CPU and GPU time of the frames after it against the frames before: what a shift costs
/// the renderer (SDFGI relights, <c>docs/notes/core/floating-origin.md</c>). Shots before and
/// after it with a settle of 0 picture the very next frames.
/// "measure 5 grass off" (#2791) logs the main view's GPU time and the frame time averaged over 5 s with the camera where the
/// last shot left it, a second after it began, and how much its five parts differ: what one "/graphics" line before it costs.
/// Its draw calls and triangles too. "hide VenueSigns,VenueTerraces/Label3D" (#3236) hides every node of that name, or of that
/// class under a parent of that name (a trailing * for any ending), after showing what the last one hid; "hide none" only shows
/// it again: what one part of a scene costs, "measure" lines in turns with and without it in one launch.
/// Each shot logs the frame time averaged over its last second of settling.
/// A shot's seconds are its least settle (#924): after them it waits, as the trailer director does,
/// until <see cref="TilesComplete"/> has held for <see cref="CompleteHold"/> s (every tile within 3
/// rings at its wanted detail, with its roads, buildings and collision), at most
/// <see cref="CompleteTimeout"/> wall seconds (then it is taken as it is, with a warning). A shot with
/// a settle of 0 is taken at once, as before (the "shift" measurements).
/// Where an airport's terminal is within the distance its rooms are drawn at, it waits for those too (#3072, <see cref="RoomsMissing"/>),
/// at most <see cref="RoomsTimeout"/> wall seconds after the ground, and logs how many it waited for.
/// </summary>
public partial class ShotRunner : Node
{
    private readonly record struct Shot(Vector3 Position, float PitchDeg, float YawDeg, double SettleSeconds, string OutPath,
        float? AboveGround = null, string? Command = null, float? Inside = null, Vector2? ShiftBy = null, string? Door = null,
        bool Local = false, float? Fov = null, string? Puppet = null, (double E, double N)? Place = null,
        string? Measure = null, string? Hide = null, Vector2? Ray = null);

    /// <summary>How far from an "i" shot's point its door may be, m: a building farther off is never built (<see cref="Interiors.InteriorManager.BuildRange"/>).</summary>
    private const float InsideDoorReach = Interiors.InteriorManager.BuildRange;

    /// <summary>
    /// A door this near an "i" shot's point is the one meant, m, whatever its level: only without one is a door farther off
    /// looked for. The wide search alone takes any door at the point's level before a nearer one a few steps up or down (#3236).
    /// </summary>
    private const float InsideDoorNear = 8f;

    /// <summary>How long an "i" shot waits for its door and its interior before it fails, s.</summary>
    private const double InsideTimeout = 40;

    // an "i" shot: the door it goes in by, and whether the camera is through it yet
    private string? _door;
    private bool _through;
    private double _waited;

    /// <summary>The plan the camera is in, from an "i" shot on, for the "l" lines that follow it (#1306); null outside.</summary>
    private string? _plan;

    /// <summary>How long an "l" line has waited for <c>--enter</c> to put the camera in, s; -1 when none waits (#1244).</summary>
    private double _awaitEnter = -1;
    private string? _enteredSeen;

    /// <summary>Runs a queued chat line ("/style cartoon"); the client world sends it to its chat.</summary>
    public System.Action<string>? RunCommand { get; set; }

    /// <summary>Sends a queued "puppet" line's machine across the shots (<c>Movie/FilmPuppet</c>); the client world spawns it.</summary>
    public System.Action<string>? SpawnPuppet { get; set; }

    /// <summary>
    /// Whether the ground round a point is complete (the director's <c>ChunkManager.CompleteNear</c>,
    /// 3 rings); null: settle on the seconds alone (no terrain).
    /// </summary>
    public System.Func<Vector3, bool>? TilesComplete { get; set; }

    /// <summary>How long the ground must have stayed complete, s; how long to wait for it at most, wall s.</summary>
    public const double CompleteHold = 1.0;
    /// <summary>150 s, or <c>--shot-wait</c>: a loaded machine needs longer for a real town.</summary>
    public static readonly double CompleteTimeout = CmdArgs.Int("--shot-wait") ?? 150;
    private double _completeFor, _settleWall = -1;
    private string? _waitedOn;

    /// <summary>What the ground is still busy with, for the log when <see cref="TilesComplete"/> never held.</summary>
    public System.Func<string?>? TilesStatus { get; set; }

    /// <summary>How many rooms of a terminal round the camera are not drawn yet; null: none is near, and nothing waits.</summary>
    public System.Func<Vector3, int?>? RoomsMissing { get; set; }

    /// <summary>What <see cref="RoomsMissing"/> counts, for the log.</summary>
    public System.Func<Vector3, string>? RoomsStatus { get; set; }

    /// <summary>How long a shot waits for a terminal's rooms at most once its ground is there, wall s; <c>--shot-wait</c> as for the ground.</summary>
    public static readonly double RoomsTimeout = CmdArgs.Int("--shot-wait") ?? 60;
    private readonly ShotRooms _rooms = new(RoomsTimeout);
    private bool _groundOver, _groundAgain;
    private string? _roomsFirst;

    /// <summary>The ground height under a point, once loaded; for the "g" heights of queued shots.</summary>
    public System.Func<Vector3, float?>? GroundHeight { get; set; }

    private readonly Camera3D _camera;

    /// <summary>
    /// An eye-level street shot's near plane (#2387): a player's camera's, Godot's default. The spectator's 1 m cut the wall
    /// beside an eye 0.75 m off a facade out of the picture, and the next street showed through the building (the audit's
    /// "Flon passage"). A "g" line up to <see cref="StreetNearUpTo"/> m over the ground takes it; a higher one, or a line
    /// with no "g", the camera's own back.
    /// </summary>
    private const float StreetNear = 0.05f, StreetNearUpTo = 10f;
    private float _streetBase = float.NaN;

    private void StreetNearFor(Shot shot)
    {
        bool street = shot.AboveGround is { } above && above <= StreetNearUpTo;
        if (street && float.IsNaN(_streetBase))
        {
            _streetBase = _camera.Near;
            _camera.Near = StreetNear;
        }
        else if (!street && !float.IsNaN(_streetBase))
        {
            _camera.Near = _streetBase;
            _streetBase = float.NaN;
        }
    }

    /// <summary>The near plane inside, m, and the camera's own, given back on the way out.</summary>
    private const float InsideNear = 0.05f;
    private float _outsideNear = 1f;

    /// <summary>
    /// Shot positions are world space as the game started (the manifest's origin), as they always
    /// were; the origin moves since (#185), so each is mapped from that first frame when it is aimed.
    /// </summary>
    public WorldOrigin? Origin
    {
        get => _origin;
        init { _origin = value; _start = value?.Frame; }
    }
    private readonly WorldOrigin? _origin;
    private OriginFrame? _start; // the frame the lines are in: the game's first one, then each "at" line's (#2716)
    private readonly bool _hideHud = HideHudRequested();
    private List<CanvasLayer>? _hudLayers;
    private Shot? _shot;
    private double _elapsed;
    private bool _done;

    // queue mode only
    private readonly string? _queuePath;
    private readonly Queue<Shot?> _pending = new(); // null = quit
    private int _consumedLines;
    private double _sincePoll = double.MaxValue;
    private bool _failed;

    // frame time over the last second of a shot's settle
    private double _frameMs;
    /// <summary>The least the graphics card needed for one of those frames, ms: other games running beside only ever add to it.</summary>
    private double _gpuMs;
    // since the last picture (glides included): the worst frame, and when the globe first went idle (#2878)
    private double _worstMs, _sinceShot, _globeIdleAt = -1;
    private int _frames;

    // "shift" lines: CPU and GPU frame times, a ring of the frames before and a log of those after
    private const int ShiftRing = 30, ShiftLog = 120;
    private readonly double[] _cpuBefore = new double[ShiftRing], _gpuBefore = new double[ShiftRing];
    private readonly double[] _cpuAfter = new double[ShiftLog], _gpuAfter = new double[ShiftLog];
    private bool _measuring;
    private int _ringFrames;
    private int _afterFrames = -1;
    private Vector2 _shiftedBy;

    public ShotRunner(Camera3D camera, Vector3 position, float pitchDeg, float yawDeg,
        double settleSeconds, string outPath)
    {
        _camera = camera;
        Aim(new Shot(position, pitchDeg, yawDeg, settleSeconds, outPath));
    }

    private ShotRunner(Camera3D camera, string queuePath)
    {
        _camera = camera;
        _queuePath = queuePath;
    }

    public static ShotRunner ForQueue(Camera3D camera, string queuePath, WorldOrigin? origin = null)
    {
        GD.Print($"[shot-queue] watching {queuePath}");
        return new ShotRunner(camera, queuePath) { Origin = origin };
    }

    /// <summary>Parses "--shot x,y,z,pitch,yaw,seconds,path" from the command line.</summary>
    public static string[]? ParseArgs() => CmdArgs.Value("--shot")?.Split(',') is { Length: 7 } parts ? parts : null;

    /// <summary>Parses "--shot-queue path" from the command line.</summary>
    public static string? ParseQueueArg() => CmdArgs.Value("--shot-queue");

    private static bool HideHudRequested() => CmdArgs.Has("--nohud");

    /// <summary>A canvas layer in this group is part of the picture (a film's overlay, <c>World/Globe/AltitudeReadout</c>): <c>--nohud</c> leaves it.</summary>
    public static readonly StringName FilmOverlay = "film_overlay";

    /// <summary>
    /// Hides every CanvasLayer but the film's overlays. The tree is walked once, then followed through
    /// <c>NodeAdded</c>: a whole-tree <c>FindChildren</c> every frame visited each tile node and
    /// was 90 % of the main thread at 40 rings, the very cost the shots were measuring (#221).
    /// </summary>
    private void HideHud()
    {
        if (_hudLayers == null)
        {
            _hudLayers = new List<CanvasLayer>();
            foreach (var node in GetTree().Root.FindChildren("*", "CanvasLayer", true, false))
                _hudLayers.Add((CanvasLayer)node);
            GetTree().NodeAdded += OnNodeAdded;
        }
        _hudLayers.RemoveAll(layer => !IsInstanceValid(layer));
        foreach (var layer in _hudLayers)
            if (!layer.IsInGroup(FilmOverlay)) layer.Visible = false;
    }

    private void OnNodeAdded(Node node)
    {
        if (node is CanvasLayer layer) _hudLayers!.Add(layer);
    }

    public override void _ExitTree()
    {
        if (_hudLayers != null) GetTree().NodeAdded -= OnNodeAdded;
        _hudLayers = null;
    }

    /// <summary>After a shot's seconds: whether its ground has been complete long enough (or waited for too long).</summary>
    private bool GroundComplete(double delta)
    {
        // inside, the rooms are built whole: the tiles round a camera 3 km under them never come in (#1306)
        if (TilesComplete == null || _shot!.Value.SettleSeconds <= 0 || _plan != null) return true;
        bool complete = TilesComplete(_camera.GlobalPosition);
        if (_settleWall < 0)
        {
            _settleWall = RealClock.Now;
            // what the wait is for, logged once it is over (#1679: the earth world's near and far leaves)
            _waitedOn = complete ? null : TilesStatus?.Invoke();
        }
        _completeFor = complete ? _completeFor + delta : 0;
        if (_completeFor >= CompleteHold)
        {
            if (_waitedOn != null)
                GD.Print(FormattableString.Invariant($"[shot] {_shot.Value.OutPath}: waited {RealClock.Now - _settleWall:F1} s for the ground (at first: {_waitedOn})"));
            return true;
        }
        if (RealClock.Now - _settleWall < CompleteTimeout) return false;
        GD.PrintErr($"[shot] {_shot.Value.OutPath}: the ground round the camera was not complete after {CompleteTimeout:F0} s; taken as it is"
            + (TilesStatus?.Invoke() is { } status ? $" ({status})" : ""));
        return true;
    }

    /// <summary>After a shot's seconds: whether its ground is there, and the rooms of a terminal the camera is in or near.</summary>
    private bool Complete(double delta)
    {
        // (once over it stays so, and is logged once, while the rooms are still waited for)
        bool ground = _groundOver || GroundComplete(delta);
        var shot = _shot!.Value;
        int? missing = shot.SettleSeconds <= 0 || _plan != null ? null : RoomsMissing?.Invoke(_camera.GlobalPosition);
        bool over = _rooms.Over(missing, ground, RealClock.Now);
        if (ground && !_groundOver)
        {
            _groundOver = true;
            if (_rooms.First > 0) _roomsFirst = RoomsStatus?.Invoke(_camera.GlobalPosition);
        }
        if (!over) return false;
        if (_rooms.GaveUp)
            GD.PrintErr($"[shot] {shot.OutPath}: rooms round the camera were not there after {RoomsTimeout:F0} s; taken as it is ({RoomsStatus?.Invoke(_camera.GlobalPosition)})");
        else if (_rooms.First > 0)
            GD.Print(FormattableString.Invariant($"[shot] {shot.OutPath}: waited {_rooms.Waited:F1} s more for rooms round the camera (at first: {_roomsFirst})"));
        if (_rooms.First == 0 || _rooms.GaveUp || _groundAgain) return true;
        // a terminal that came to stand meanwhile has laid its ground anew: that is waited for once more
        (_groundOver, _groundAgain) = (false, true);
        (_completeFor, _settleWall) = (0, -1);
        _rooms.Reset();
        return false;
    }

    // a glide (a queued line whose path is "~ease", "~lin", "~in" or "~out"): from the last pose aimed
    private Vector3 _lastPos, _glideFrom;
    private float _lastPitch, _lastYaw, _lastAbove = 30f, _glideFromPitch, _glideFromYaw, _glideFromAbove;

    /// <summary>
    /// A glide moves the camera from the last queued pose to this one over its seconds (eased as its path names), writing
    /// no picture and waiting for no tiles: camera moves for a clip filmed with <c>--clip</c>. Its "g" height is lerped above
    /// the ground under the camera, so a glide over a slope follows it.
    /// </summary>
    private static bool IsGlide(Shot s) => s.OutPath.StartsWith('~');

    private void Aim(Shot shot)
    {
        if (!shot.Local && _plan != null) LeaveInterior();
        if (!shot.Local) StreetNearFor(shot);
        bool glide = IsGlide(shot);
        if (glide) (_glideFrom, _glideFromPitch, _glideFromYaw, _glideFromAbove) = (_lastPos, _lastPitch, _lastYaw, _lastAbove);
        (_lastPos, _lastPitch, _lastYaw) = (shot.Position, shot.PitchDeg, shot.YawDeg);
        if (shot.AboveGround is { } above) _lastAbove = above;
        if (glide)
        {
            _shot = shot;
            _elapsed = 0;
            // the real time, so a clip's log can be matched to its frames (ClipRecorder logs its start the same way)
            GD.Print($"[glide] t={(long)(RealClock.Now * 1000)} {shot.OutPath} to {shot.Position.X:F0},{shot.Position.Z:F0} in {shot.SettleSeconds:F1} s");
            return;
        }
        _shot = shot;
        _elapsed = 0;
        _completeFor = 0;
        _settleWall = -1;
        (_groundOver, _groundAgain) = (false, false);
        _rooms.Reset();
        if (shot.Local)
        {
            // --enter still on its way in (#1244): the line waits for it
            if (Interiors.InteriorManager.Instance is { } going && (going.Entering || _plan == null && Interiors.InteriorManager.EnterTarget != null && going.Entered == null))
            {
                _awaitEnter = 0;
                return;
            }
            if (!PlaceInside(shot.Position, shot.PitchDeg, shot.YawDeg)) _shot = null;
            return;
        }
        _camera.Position = _origin != null && _start != null ? _origin.Since(_start).Point(shot.Position) : shot.Position;
        Aim(shot.PitchDeg, shot.YawDeg);
    }

    /// <summary>
    /// The camera turned as a line asks, in the first frame's axes: after a turning shift (the earth world's
    /// ground, #1512) the world turned under the camera, and the view turns with it, so a shot either side of a
    /// re-anchor looks the same way. A flat world's shifts never turn: the Euler angles as they are.
    /// </summary>
    private void Aim(float pitchDeg, float yawDeg)
    {
        var euler = new Vector3(Mathf.DegToRad(pitchDeg), Mathf.DegToRad(yawDeg), 0);
        if (_origin != null && _start != null && _origin.Since(_start) is { Turns: true } since)
            _camera.Basis = since.Transform.Basis * Basis.FromEuler(euler);
        else _camera.Rotation = euler;
    }

    /// <summary>
    /// The camera at a point of the interior it is in (an "l" line), turned in the plan's frame; false (and the line
    /// failed) when no "i" line has taken it into one.
    /// </summary>
    private bool PlaceInside(Vector3 local, float pitchDeg, float yawDeg)
    {
        // --enter or /enter put the camera in a building (#1244): its plan, as an "i" line's
        if (Interiors.InteriorManager.Instance?.Entered is { } entered && entered != _enteredSeen)
        {
            _enteredSeen = entered;
            if (_plan == null) _outsideNear = _camera.Near;
            _plan = entered;
            _camera.Near = InsideNear;
        }
        if (_plan == null || Interiors.InteriorManager.Instance?.BuiltNode(_plan) is not { } node)
        {
            GD.PrintErr($"[shot] FAILED {_shot?.OutPath}: an \"l\" line with no interior: an \"i\" line goes in first");
            _failed = true;
            return false;
        }
        var turn = Basis.FromEuler(new Vector3(Mathf.DegToRad(pitchDeg), Mathf.DegToRad(yawDeg), 0));
        _camera.GlobalTransform = node.GlobalTransform * new Transform3D(turn, local);
        return true;
    }

    /// <summary>Back out of the interior the camera was in: the building drawn from outside again, the near plane given back.</summary>
    private void LeaveInterior()
    {
        Interiors.InteriorManager.Instance?.CameraInside(null);
        _camera.Near = _outsideNear;
        _plan = null;
    }

    public override void _Process(double delta)
    {
        if (_done) return;
        if (_measuring) RecordFrame(delta);
        if (_measure != null && !Measured(delta)) return;
        if (_queuePath != null && _shot == null && !NextFromQueue(delta)) return;

        // A mode may make its own camera current — GPX playback does, from a deferred call
        // that lands after this node is constructed. The shot asked for one exact
        // transform, so take it back every frame until the picture is written.
        _camera.Current = true;
        // every frame: a panel opened since (the start menu, a toast) would land in the picture
        if (_hideHud) HideHud();
        if (_awaitEnter >= 0)
        {
            _awaitEnter += delta;
            if (Interiors.InteriorManager.Instance is { } going && (going.Entering || going.Entered == null) && _awaitEnter < InsideTimeout * 3) return;
            _awaitEnter = -1;
            var s = _shot!.Value;
            if (!PlaceInside(s.Position, s.PitchDeg, s.YawDeg)) { _shot = null; return; }
        }
        _sinceShot += delta;
        _worstMs = Math.Max(_worstMs, delta * 1000.0);
        if (_globeIdleAt < 0 && World.Globe.Current is { Idle: true }) _globeIdleAt = _sinceShot;
        else if (World.Globe.Current is { Idle: false }) _globeIdleAt = -1;
        if (IsGlide(_shot!.Value))
        {
            Glide(delta);
            return;
        }
        if (_shot!.Value.Inside is { } inside && !_through)
        {
            GoInside(inside, delta);
            return;
        }
        _elapsed += delta;
        if (_elapsed > _shot!.Value.SettleSeconds - 1.0)
        {
            _frameMs += delta * 1000.0;
            var view = GetViewport().GetViewportRid();
            if (_frames == 0) RenderingServer.ViewportSetMeasureRenderTime(view, true);
            else if (RenderingServer.ViewportGetMeasuredRenderTimeGpu(view) is > 0 and var gpu && (_gpuMs == 0 || gpu < _gpuMs)) _gpuMs = gpu;
            _frames++;
        }
        if (_shot.Value.AboveGround is { } above && GroundUnder(_camera.Position, above) is { } ground)
            _camera.Position = _camera.Position with { Y = ground + above };
        if (_elapsed < _shot.Value.SettleSeconds) return;
        if (!Complete(delta)) return;

        bool ok = Save(_shot.Value.OutPath);
        _failed |= !ok;
        // the camera stays in for the "l" lines after it; the next other line takes it out (Aim)
        _through = false;
        _door = null;
        _shot = null;
        if (_queuePath == null)
        {
            _done = true;
            GetTree().Quit(ok ? 0 : 1);
        }
    }

    // a "measure" line: GPU ms, frame ms and frames in each fifth of its time
    private string? _measure;
    private double _measureFor;
    private readonly (double Gpu, double Frame, int Count)[] _parts = new (double, double, int)[5];
    // the other viewports drawn meanwhile (maps, mirrors): the main one's time leaves them out
    private readonly System.Collections.Generic.List<SubViewport> _others = new();
    private double _othersGpu;
    private double _draws, _prims;
    private readonly System.Collections.Generic.List<Node3D> _hidden = new();

    /// <summary>A "hide" line: what the last one hid shown again, then every visible node a pattern names hidden.</summary>
    private void HideOnly(string patterns)
    {
        foreach (var node in _hidden)
            if (IsInstanceValid(node)) node.Visible = true;
        _hidden.Clear();
        if (patterns == "none") return;
        static bool Like(string name, string pattern) => pattern.EndsWith('*')
            ? name.StartsWith(pattern[..^1], System.StringComparison.Ordinal) : name == pattern;
        var wanted = patterns.Split(',', System.StringSplitOptions.RemoveEmptyEntries | System.StringSplitOptions.TrimEntries);
        foreach (var node in GetTree().Root.FindChildren("*", nameof(Node3D), true, false))
        {
            if (node is not Node3D { Visible: true } at) continue;
            string name = at.Name, parent = at.GetParent()?.Name ?? "", kind = at.GetType().Name;
            foreach (string w in wanted)
            {
                int cut = w.IndexOf('/');
                if (cut < 0 ? !Like(name, w) : !Like(parent, w[..cut]) || !(Like(kind, w[(cut + 1)..]) || Like(name, w[(cut + 1)..]))) continue;
                at.Visible = false;
                _hidden.Add(at);
                break;
            }
        }
        GD.Print($"[shot-queue] hidden {patterns}: {_hidden.Count} nodes");
    }

    /// <summary>
    /// A "ray px,py" line (#3465): every drawn mesh whose box the ray from the last shot's camera through that pixel (of the
    /// picture's size) crosses, nearest first, with its node path, its box's height and the LV95 place of its centre. What a
    /// picture shows, named without a fly-by.
    /// </summary>
    private void RayAt(Vector2 picture)
    {
        // the line names a pixel of the saved picture (the window's size); the camera projects in the viewport's own size
        var size = GetViewport().GetVisibleRect().Size;
        var window = (Vector2)DisplayServer.WindowGetSize();
        var pixel = window.X > 0 ? picture * size / window : picture;
        var from = _camera.ProjectRayOrigin(pixel);
        var dir = _camera.ProjectRayNormal(pixel);
        var hits = new System.Collections.Generic.List<(float D, string What)>();
        foreach (var node in GetTree().Root.FindChildren("*", nameof(GeometryInstance3D), true, false))
        {
            if (node is not GeometryInstance3D { Visible: true } g || !g.IsVisibleInTree()) continue;
            var box = g.GlobalTransform * g.GetAabb();
            if (box.Size.LengthSquared() > 4e8f) continue;   // ground and sky: boxes over 20 km
            if (Enter(box, from, dir) is not { } d) continue;
            var c = box.GetCenter();
            // a mesh's own triangles: where the ray really meets it, if it does
            string exact = "";
            if (g is MeshInstance3D { Mesh: { } mesh } mi)
            {
                var inv = mi.GlobalTransform.AffineInverse();
                Vector3 lo = inv * from, ld = (inv.Basis * dir).Normalized();
                float best = float.MaxValue;
                var f = mesh.GetFaces();
                for (int t = 0; t + 2 < f.Length; t += 3)
                    if (Triangle(lo, ld, f[t], f[t + 1], f[t + 2]) is { } u && u < best) best = u;
                if (best == float.MaxValue) continue;   // the box, not the mesh
                var at = mi.GlobalTransform * (lo + ld * best);
                d = from.DistanceTo(at);
                string hp = UnitSport.World.WaterField.TryLv95(at, out double he, out double hn)
                    ? string.Create(CultureInfo.InvariantCulture, $"LV95 {he:F0},{hn:F0}") : "no LV95";
                exact = string.Create(CultureInfo.InvariantCulture, $" HIT at y {at.Y:F1}, {hp};");
            }
            string place = UnitSport.World.WaterField.TryLv95(c, out double e, out double n)
                ? string.Create(CultureInfo.InvariantCulture, $"LV95 {e:F0},{n:F0}") : "no LV95";
            hits.Add((d, string.Create(CultureInfo.InvariantCulture,
                $"{d:F0} m:{exact} {g.GetPath()} ({g.GetType().Name}), box y {box.Position.Y:F1}..{box.End.Y:F1}, {box.Size.X:F0}x{box.Size.Z:F0} m, centre {place}")));
        }
        hits.Sort((a, b) => a.D.CompareTo(b.D));
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"[shot-queue] ray at {pixel.X:F0},{pixel.Y:F0} of {size.X:F0}x{size.Y:F0}: {hits.Count} boxes"));
        for (int i = 0; i < System.Math.Min(20, hits.Count); i++) GD.Print($"[shot-queue]   {hits[i].What}");
    }

    /// <summary>Where a ray meets a triangle (its distance along the unit ray), or null (Moller-Trumbore, both faces).</summary>
    private static float? Triangle(Vector3 o, Vector3 d, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 e1 = b - a, e2 = c - a, p = d.Cross(e2);
        float det = e1.Dot(p);
        if (System.Math.Abs(det) < 1e-9f) return null;
        float inv = 1f / det;
        var s = o - a;
        float u = s.Dot(p) * inv;
        if (u < 0 || u > 1) return null;
        var q = s.Cross(e1);
        float v = d.Dot(q) * inv;
        if (v < 0 || u + v > 1) return null;
        float t = e2.Dot(q) * inv;
        return t > 0 ? t : null;
    }

    /// <summary>Where a ray enters a box (its distance, 0 inside it), or null when it misses (the slab test).</summary>
    private static float? Enter(Aabb box, Vector3 from, Vector3 dir)
    {
        float t0 = 0, t1 = float.MaxValue;
        for (int k = 0; k < 3; k++)
        {
            float o = from[k], v = dir[k], lo = box.Position[k], hi = box.End[k];
            if (System.Math.Abs(v) < 1e-9f) { if (o < lo || o > hi) return null; continue; }
            float a = (lo - o) / v, b = (hi - o) / v;
            if (a > b) (a, b) = (b, a);
            t0 = System.Math.Max(t0, a); t1 = System.Math.Min(t1, b);
            if (t0 > t1) return null;
        }
        return t0;
    }

    /// <summary>One frame of a "measure" line; true once it has been logged.</summary>
    private bool Measured(double delta)
    {
        _camera.Current = true;
        if (_hideHud) HideHud();
        _elapsed += delta;
        if (_elapsed < 0) return false;
        if (_elapsed < _measureFor)
        {
            ref var part = ref _parts[System.Math.Min(4, (int)(_elapsed / _measureFor * 5))];
            part = (part.Gpu + RenderingServer.ViewportGetMeasuredRenderTimeGpu(GetViewport().GetViewportRid()), part.Frame + delta * 1000, part.Count + 1);
            _draws += Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
            _prims += Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame);
            foreach (var other in _others)
                if (IsInstanceValid(other) && other.RenderTargetUpdateMode == SubViewport.UpdateMode.Always)
                    _othersGpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(other.GetViewportRid());
            return false;
        }
        double gpu = 0, frame = 0, low = double.MaxValue, high = 0;
        int count = 0;
        foreach (var part in _parts)
        {
            if (part.Count == 0) continue;
            (gpu, frame, count) = (gpu + part.Gpu, frame + part.Frame, count + part.Count);
            (low, high) = (System.Math.Min(low, part.Gpu / part.Count), System.Math.Max(high, part.Gpu / part.Count));
        }
        count = System.Math.Max(count, 1);
        GD.Print(string.Create(CultureInfo.InvariantCulture,
            $"[measure] {_measure}: gpu {gpu / count:F2} ms ({low:F2}..{high:F2}), other viewports {_othersGpu / count:F2} ms, frame {frame / count:F2} ms, {count} frames, draws {_draws / count:F0}, prims {_prims / count:F0}"));
        _measure = null;
        return true;
    }

    /// <summary>One frame of a glide (<see cref="IsGlide"/>).</summary>
    private void Glide(double delta)
    {
        var g = _shot!.Value;
        _elapsed += delta;
        float t = g.SettleSeconds <= 0 ? 1f : Mathf.Clamp((float)(_elapsed / g.SettleSeconds), 0f, 1f);
        bool exp = g.OutPath == "~exp";
        float k = g.OutPath is "~ease" or "~exp" ? t * t * (3f - 2f * t) : g.OutPath == "~in" ? t * t : g.OutPath == "~out" ? 1f - (1f - t) * (1f - t) : t; // "~lin"
        var p = _glideFrom.Lerp(g.Position, k);
        // the height geometrically, from its own easing: each second the same zoom
        if (exp && g.AboveGround == null) p = p with { Y = Geometric(_glideFrom.Y, g.Position.Y, k) };
        float pitch = Mathf.Lerp(_glideFromPitch, g.PitchDeg, k);
        float yaw = _glideFromYaw + Mathf.Wrap(g.YawDeg - _glideFromYaw, -180f, 180f) * k; // the short way round
        if (g.Local)
        {
            if (!PlaceInside(p, pitch, yaw)) _shot = null;
            else if (t >= 1f) (_lastYaw, _shot) = (yaw, null);
            return;
        }
        var world = _origin != null && _start != null ? _origin.Since(_start).Point(p) : p;
        if (g.AboveGround is { } to)
        {
            // above the ground: hold the height until the ground under the camera has streamed in
            float y = _camera.Position.Y;
            float above = exp ? Geometric(_glideFromAbove, to, k) : Mathf.Lerp(_glideFromAbove, to, k);
            if (GroundUnder(world, above) is { } ground) y = ground + above;
            world = world with { Y = y };
        }
        _camera.Position = world;
        Aim(pitch, yaw);
        if (t >= 1f)
        {
            _lastYaw = yaw;
            _shot = null;
        }
    }

    /// <summary>The last ground height a "g" line found, world Y: what a high one stands on where none is streamed.</summary>
    private float? _lastGround;

    /// <summary>
    /// A "g" line's ground under a point: the streamed ground's height, or, for a camera <see cref="HighAboveM"/> or
    /// more over it, the last one found. The earth world streams no leaves under a camera in Space (#1630/#1631), and
    /// leaves under a fast climb come in late: from there a few metres of ground are nothing, and holding the camera
    /// until they load kept a climb to 400 km at 2 km.
    /// </summary>
    private float? GroundUnder(Vector3 world, float above)
    {
        if (GroundHeight?.Invoke(world) is { } ground) return _lastGround = ground;
        return above >= HighAboveM ? _lastGround ?? 0f : null;
    }

    /// <summary>A "g" height from which the ground under it need not be streamed, m.</summary>
    private const float HighAboveM = 2000;

    /// <summary>From <paramref name="a"/> to <paramref name="b"/> by a constant factor (both above a metre), at <paramref name="k"/> 0..1.</summary>
    private static float Geometric(float a, float b, float k) =>
        (float)(Math.Max(a, 1.0) * Math.Pow(Math.Max(b, 1.0) / Math.Max(a, 1.0), k));

    /// <summary>Starts the next queued shot, reading lines appended since the last poll. False while idle.</summary>
    private bool NextFromQueue(double delta)
    {
        _sincePoll += delta;
        if (_pending.Count == 0 && _sincePoll >= 0.5)
        {
            _sincePoll = 0;
            ReadQueue();
        }
        if (_pending.Count == 0) return false;
        // the take before is still being encoded: the next one starts once it is written (#1306)
        if (_pending.Peek() is { Command: { } clip } && clip.StartsWith("/clip start") && ClipRecorder.Busy) return false;

        var next = _pending.Dequeue();
        if (next is { Command: { } command })
        {
            GD.Print($"[shot-queue] {command}");
            RunCommand?.Invoke(command);
            return false;
        }
        if (next is { ShiftBy: { } by })
        {
            ShiftOrigin(by);
            return false;
        }
        if (next is { Place: { } place })
        {
            MoveTo(place.E, place.N);
            return false;
        }
        if (next is { Puppet: { } puppet })
        {
            SpawnPuppet?.Invoke(puppet);
            return false;
        }
        if (next is { Hide: { } hide })
        {
            HideOnly(hide);
            return false;
        }
        if (next is { Ray: { } pixel })
        {
            RayAt(pixel);
            return false;
        }
        if (next is { Measure: { } label } timed)
        {
            RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
            (_measure, _measureFor, _elapsed) = (label, timed.SettleSeconds, -1);
            System.Array.Clear(_parts);
            _others.Clear();
            _othersGpu = _draws = _prims = 0;
            foreach (var node in GetTree().Root.FindChildren("*", nameof(SubViewport), true, false))
                if (node is SubViewport other)
                {
                    RenderingServer.ViewportSetMeasureRenderTime(other.GetViewportRid(), true);
                    _others.Add(other);
                }
            return false;
        }
        if (next is { Fov: { } fov })
        {
            GD.Print(string.Create(CultureInfo.InvariantCulture, $"[shot-queue] fov {fov}"));
            CameraLens.SetFov(_camera, fov);
            return false;
        }
        if (next is { } shot)
        {
            Aim(shot);
            return true;
        }
        GD.Print("[shot-queue] quit");
        _done = true;
        GetTree().Quit(_failed ? 1 : 0);
        return false;
    }

    private void ReadQueue()
    {
        string text;
        try
        {
            text = File.ReadAllText(_queuePath!);
        }
        catch (IOException)
        {
            return; // not written yet, or being replaced
        }
        // only whole lines: the writer may be half-way through the last one
        int end = text.LastIndexOf('\n');
        string[] lines = end < 0 ? [] : text[..end].Split('\n');
        // a file shorter than what was read is a new queue, not more of the old one
        if (lines.Length < _consumedLines) _consumedLines = 0;
        for (int i = _consumedLines; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line == "quit") _pending.Enqueue(null);
            else if (line.StartsWith('/')) _pending.Enqueue(new Shot(default, 0, 0, 0, "", Command: line));
            else if (line.StartsWith("fov ") && float.TryParse(line[4..], NumberStyles.Float, CultureInfo.InvariantCulture, out float fov))
                _pending.Enqueue(new Shot(default, 0, 0, 0, "", Fov: fov));
            else if (line.StartsWith("measure ") && line.Split(' ', 3) is [_, var length, var label]
                && double.TryParse(length, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) && seconds > 0)
                _pending.Enqueue(new Shot(default, 0, 0, seconds, "", Measure: label));
            else if (line.StartsWith("hide ")) _pending.Enqueue(new Shot(default, 0, 0, 0, "", Hide: line[5..].Trim()));
            else if (line.StartsWith("ray ") && line[4..].Split(',') is [var rx, var ry]
                && float.TryParse(rx, NumberStyles.Float, CultureInfo.InvariantCulture, out float px)
                && float.TryParse(ry, NumberStyles.Float, CultureInfo.InvariantCulture, out float py))
                _pending.Enqueue(new Shot(default, 0, 0, 0, "", Ray: new Vector2(px, py)));
            else if (line.StartsWith("puppet ")) _pending.Enqueue(new Shot(default, 0, 0, 0, "", Puppet: line[7..]));
            else if (TryParsePlace(line, out var place)) _pending.Enqueue(new Shot(default, 0, 0, 0, "", Place: place));
            else if (TryParseShift(line, out var by))
            {
                _pending.Enqueue(new Shot(default, 0, 0, 0, "", ShiftBy: by));
                MeasureRenderTime();
            }
            else if (TryParse(line, out var shot)) _pending.Enqueue(shot);
            else
            {
                GD.PrintErr($"[shot-queue] line {i + 1} is not x,y,z,pitch,yaw,seconds,path: {line}");
                _failed = true;
            }
        }
        _consumedLines = lines.Length;
    }

    /// <summary>"at E,N", LV95 metres (#2716).</summary>
    private static bool TryParsePlace(string line, out (double E, double N) place)
    {
        place = default;
        if (!line.StartsWith("at ")) return false;
        var p = line[3..].Split(',');
        var inv = CultureInfo.InvariantCulture;
        if (p.Length != 2
            || !double.TryParse(p[0], NumberStyles.Float, inv, out double e)
            || !double.TryParse(p[1], NumberStyles.Float, inv, out double n))
            return false;
        place = (e, n);
        return true;
    }

    /// <summary>
    /// An "at" line (#2716): the lines after it are placed as in a game started there (<c>--at E,N --origin E,N</c>), so one
    /// launch takes pictures of places far apart. The origin goes first, to the very frame such a start has
    /// (<see cref="ClientWorld"/>: the flat origin, or under the earth world the east-up-south there), and the camera with it
    /// in the same frame, or the shifter would follow the camera back.
    /// </summary>
    private void MoveTo(double e, double n)
    {
        if (_plan != null) LeaveInterior();
        if (_origin == null || OriginShifter.Instance is not { } shifter)
        {
            GD.PrintErr(string.Create(CultureInfo.InvariantCulture, $"[shot-queue] FAILED at {e},{n}: no origin to move"));
            _failed = true;
            return;
        }
        // false when the flat origin is there already: nothing to move
        shifter.ShiftTo(e, n, exact: true, axes: shifter.Earth ? FrameAxes.Enu(SwissGeodesy.ToEcef(e, n, 0)) : null);
        _start = _origin.Frame;
        _lastGround = null;
        _camera.Position = new Vector3(0, PlaceHeight, 0);
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"[shot-queue] at {e},{n}"));
    }

    /// <summary>The camera's height over an "at" line's place until its first shot, m: a "g" line's while its ground streams in.</summary>
    private const float PlaceHeight = 2000f;

    /// <summary>"shift dE,dN", metres.</summary>
    private static bool TryParseShift(string line, out Vector2 by)
    {
        by = default;
        if (!line.StartsWith("shift ")) return false;
        var p = line[6..].Split(',');
        var inv = CultureInfo.InvariantCulture;
        if (p.Length != 2
            || !float.TryParse(p[0], NumberStyles.Float, inv, out float e)
            || !float.TryParse(p[1], NumberStyles.Float, inv, out float n))
            return false;
        by = new Vector2(e, n);
        return true;
    }

    /// <summary>From the first "shift" line read: the viewport times its GPU work, and the ring fills.</summary>
    private void MeasureRenderTime()
    {
        if (_measuring) return;
        RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
        _measuring = true;
    }

    /// <summary>Moves the origin by <paramref name="by"/> (E, N metres), the camera staying where it is in LV95.</summary>
    private void ShiftOrigin(Vector2 by)
    {
        if (_origin == null || OriginShifter.Instance is not { } shifter
            || !shifter.ShiftTo(_origin.E + by.X, _origin.N + by.Y, exact: true))
        {
            GD.PrintErr(string.Create(CultureInfo.InvariantCulture, $"[shot-queue] FAILED shift {by.X},{by.Y}: no shifter, or shifting is off"));
            _failed = true;
            return;
        }
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"[shot-queue] shift {by.X},{by.Y} in {shifter.LastShiftMs:F1} ms"));
        _shiftedBy = by;
        _afterFrames = 0;
    }

    private void RecordFrame(double delta)
    {
        double cpu = delta * 1000.0;
        double gpu = RenderingServer.ViewportGetMeasuredRenderTimeGpu(GetViewport().GetViewportRid());
        if (_afterFrames < 0)
        {
            _cpuBefore[_ringFrames % ShiftRing] = cpu;
            _gpuBefore[_ringFrames % ShiftRing] = gpu;
            _ringFrames++;
            return;
        }
        _cpuAfter[_afterFrames] = cpu;
        _gpuAfter[_afterFrames] = gpu;
        if (++_afterFrames < ShiftLog) return;

        // the frames after the shift, one by one for the first 30, then in blocks of 30
        int before = System.Math.Min(_ringFrames, ShiftRing);
        var text = new System.Text.StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"[shot-queue] shift {_shiftedBy.X},{_shiftedBy.Y}: before cpu {Mean(_cpuBefore, 0, before):F1} ms gpu {Mean(_gpuBefore, 0, before):F1} ms over {before} frames;");
        text.Append(" after, frame by frame (cpu/gpu):");
        for (int i = 0; i < ShiftRing; i++)
            text.Append(CultureInfo.InvariantCulture, $" {_cpuAfter[i]:F0}/{_gpuAfter[i]:F0}");
        for (int i = ShiftRing; i < ShiftLog; i += ShiftRing)
            text.Append(CultureInfo.InvariantCulture, $"; frames {i}-{i + ShiftRing - 1} cpu {Mean(_cpuAfter, i, ShiftRing):F1} gpu {Mean(_gpuAfter, i, ShiftRing):F1}");
        GD.Print(text.ToString());
        _afterFrames = -1;
        _ringFrames = 0;
    }

    private static double Mean(double[] values, int from, int count)
    {
        double sum = 0;
        for (int i = from; i < from + count; i++) sum += values[i];
        return count > 0 ? sum / count : 0;
    }

    private static bool TryParse(string line, out Shot shot)
    {
        shot = default;
        var p = line.Split(',');
        // InvariantCulture: this project is developed on a fr-CH machine (invariant-culture-floats)
        var inv = CultureInfo.InvariantCulture;
        // an 8th field on an "i" shot names its door (a building's key, _slot for another door of it, #1250)
        if (p.Length is not (7 or 8)
            || !float.TryParse(p[0], NumberStyles.Float, inv, out float x)
            || !(float.TryParse(p[1], NumberStyles.Float, inv, out float y)
                || ((p[1].StartsWith('g') || p[1].StartsWith('i') || p[1].StartsWith('l')) && float.TryParse(p[1][1..], NumberStyles.Float, inv, out y)))
            || !float.TryParse(p[2], NumberStyles.Float, inv, out float z)
            || !float.TryParse(p[3], NumberStyles.Float, inv, out float pitch)
            || !float.TryParse(p[4], NumberStyles.Float, inv, out float yaw)
            || !double.TryParse(p[5], NumberStyles.Float, inv, out double seconds)
            || p[6].Trim().Length == 0)
            return false;
        // above the ground: start high, so nothing is clipped while the ground streams in
        bool aboveGround = p[1].StartsWith('g'), inside = p[1].StartsWith('i'), local = p[1].StartsWith('l');
        shot = new Shot(new Vector3(x, aboveGround || inside ? PlaceHeight : y, z), pitch, yaw, seconds, p[6].Trim(),
            aboveGround ? y : null, Inside: inside ? y : null, Door: p.Length == 8 ? p[7].Trim() : null, Local: local);
        return true;
    }

    /// <summary>
    /// An "i" shot before it is through the door: down to the ground, the door opened, the
    /// interior waited for, then the camera carried through. The settle starts inside.
    /// </summary>
    private void GoInside(float height, double delta)
    {
        var interiors = Interiors.InteriorManager.Instance;
        _waited += delta;
        if (interiors == null || _waited > InsideTimeout)
        {
            GD.PrintErr($"[shot] FAILED {_shot!.Value.OutPath}: no door or interior near {_camera.GlobalPosition} after {_waited:F0} s");
            // why, instead of a silent wait: the door it took and where that one is stuck, and the nearest ones with what rules them out
            if (interiors != null)
            {
                if (_door != null) GD.PrintErr($"[shot]   took door {_door}: {interiors.DoorState(_door)}");
                foreach (var (d, away, why) in Interiors.DoorIndex.Candidates(_camera.GlobalPosition with { Y = GroundHeight?.Invoke(_camera.GlobalPosition) ?? _camera.GlobalPosition.Y }, null).Take(6))
                    GD.PrintErr(string.Create(CultureInfo.InvariantCulture, $"[shot]   door {d.Key} ({d.Kind}) at {away:F1} m: {why ?? "usable"}"));
            }
            _failed = true;
            _shot = null;
            _door = null;
            _waited = 0;
            return;
        }
        if (GroundHeight?.Invoke(_camera.GlobalPosition) is not { } ground) return;
        var at = _camera.GlobalPosition with { Y = ground + height };
        _camera.GlobalPosition = at;
        // the door is looked for from a walker's feet, as in play: a camera's own height is over every sill's
        // level band (DoorIndex.LevelBand), and then a neighbour's door on higher ground wins (#3236)
        var feet = at with { Y = ground };
        _door = (_shot!.Value.Door is { } named ? interiors.OpenDoorForCamera(named)
            : interiors.OpenDoorForCamera(feet, InsideDoorNear) ?? interiors.OpenDoorForCamera(feet, InsideDoorReach)) ?? _door;
        if (_door == null || interiors.BuiltLink(_door) is not { } link) return;

        // as far behind the doorway as the point stands in front of it, at the height asked above
        // the sill, turned as asked: then carried into the rooms
        var local = link.Outside.AffineInverse() * at;
        var behind = link.Outside * new Vector3(local.X, height, -local.Z);
        _camera.GlobalTransform = link.ToInside * (_camera.GlobalTransform with { Origin = behind });
        interiors.CameraInside(link.Plan);
        // indoors a cabinet stands a metre off: the spectator's 1 m near plane would cut it (#1250)
        _outsideNear = _camera.Near;
        _camera.Near = InsideNear;
        // the "l" lines after it are in this plan's frame, a glide from here too (#1306)
        _plan = link.Plan;
        if (interiors.BuiltNode(link.Plan) is { } node)
        {
            var there = node.GlobalTransform.AffineInverse() * _camera.GlobalTransform;
            var euler = there.Basis.GetEuler();
            (_lastPos, _lastPitch, _lastYaw) = (there.Origin, Mathf.RadToDeg(euler.X), Mathf.RadToDeg(euler.Y));
        }
        GD.Print($"[shot] inside through door {_door}: door at {link.Outside.Origin}, facing {link.Outside.Basis.Z}");
        _through = true;
        _waited = 0;
        _elapsed = 0;
    }

    /// <summary>
    /// Writes the last drawn frame. Saved under a temporary name and renamed, so a script
    /// polling for the PNG never opens half of it.
    /// </summary>
    private bool Save(string outPath)
    {
        // no frame to read (a --headless run draws none): the shot fails once, it is not retried every frame
        if (GetViewport().GetTexture()?.GetImage() is not { } image)
        {
            GD.PrintErr($"[shot] FAILED {outPath}: no drawn frame (a --headless run takes no pictures)");
            return false;
        }
        string path = ProjectSettings.GlobalizePath(outPath);
        string part = path + ".part";
        var err = image.SavePng(part);
        if (err == Error.Ok)
        {
            try
            {
                File.Move(part, path, overwrite: true);
            }
            catch (IOException e)
            {
                GD.PrintErr($"[shot] FAILED to move {part} to {path}: {e.Message}");
                return false;
            }
        }
        GD.Print(err == Error.Ok
            ? $"[shot] wrote {outPath} ({image.GetWidth()}x{image.GetHeight()}) at {_camera.Position}"
            : $"[shot] FAILED to write {outPath}: {err}");
        GD.Print($"[shot] fps={Engine.GetFramesPerSecond()} " +
                 $"prims={Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame)} " +
                 $"draws={Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame)} " +
                 $"mem={Performance.GetMonitor(Performance.Monitor.MemoryStatic) / 1048576.0:F0}MB" +
                 $" vram={Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / 1048576.0:F0}MB worst={_worstMs:F1}ms" +
                 (World.Globe.Current is { } globe ? $" globe={globe.PatchCount} tiles idle={(_globeIdleAt >= 0 ? $"{_globeIdleAt:F1}s" : "no")}" : "") +
                 (_frames > 0 ? $" frame={_frameMs / _frames:F1}ms" : "") + (_gpuMs > 0 ? $" gpu={_gpuMs:F2}ms" : "") +
                 (Styles.LodScale.StepIndex > 0 ? $" zoomlod=x{Styles.LodScale.Step:F2} ranges={Styles.ZoomRanges.Count} pass={Styles.ZoomRanges.LastPassMs:F2}ms/{Styles.ZoomRanges.LastPassSet}" : ""));
        _frameMs = 0;
        _gpuMs = 0;
        _frames = 0;
        _worstMs = 0;
        _sinceShot = 0;
        _globeIdleAt = -1;
        return err == Error.Ok;
    }
}
