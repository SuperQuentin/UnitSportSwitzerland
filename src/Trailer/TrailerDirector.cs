using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using UnitSport.Cinema;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Terrain;
using Key = UnitSport.Cinema.Key;

namespace UnitSport.Trailer;

/// <summary>
/// The trailer director (#706): stages and films the shots of <see cref="TrailerScript"/> one after
/// the other, in the real world with the game's own machines.
///
/// <para>
/// <c>godot --path . -- --trailer all|N|A-B|N,M [--trailer-record DIR] [--trailer-stills DIR]
/// [--trailer-song FILE] [--trailer-size 1920x1080]</c>
/// </para>
///
/// <para>
/// Per shot: the style and the hour are set, the origin moves to the place and the camera waits
/// there until the ground round it has settled; the actors are put down (on their road, mounted,
/// launched) and moved for the shot's pre-roll; then the camera rolls along its keys for the shot's
/// length, the captions on top. <c>--trailer-record</c> writes each shot as <c>shotNN.mp4</c>
/// (run with <c>--fixed-fps 30</c>: one frame is one 30th of game time however slowly it renders);
/// <c>--trailer-stills</c> saves the first, middle and last frame of each as PNGs instead, to frame
/// them; without either it plays in the window, with the song's part of each shot when given one.
/// The picture is <c>--trailer-size</c> (1920x1080) whatever the window's size.
/// </para>
/// </summary>
public partial class TrailerDirector : Node
{
    public static bool Requested => CmdArgs.Has("--trailer") || CmdArgs.Has("--trailer-scout");

    /// <summary>
    /// <c>--trailer-unpinned</c>: a render as before #924, for a baseline: no seeds pinned per shot,
    /// the calendar's real date, the herds' clock left as it runs. Never for a film to keep.
    /// </summary>
    public static readonly bool Unpinned = CmdArgs.Has("--trailer-unpinned");

    /// <summary>Runs a chat line (<c>/style cartoon</c>); the client world sends it to its chat.</summary>
    public System.Action<string>? RunCommand { get; set; }

    private enum Phase { Next, Stage, Place, Preroll, Roll, Finished }

    private readonly Camera3D _camera;
    private readonly ChunkManager _chunks;
    private readonly WorldOrigin _origin;
    private readonly List<Shot> _shots;
    private readonly string? _recordDir = CmdArgs.Value("--trailer-record");
    private readonly string? _stillsDir = CmdArgs.Value("--trailer-stills");
    private readonly int _fps = CmdArgs.Int("--trailer-fps") ?? 30;
    /// <summary><c>--trailer-tracks DIR</c>: every actor and staged object each frame of the roll (#924, <see cref="TrackDump"/>).</summary>
    private readonly string? _tracksDir = CmdArgs.Value("--trailer-tracks");
    private TrackDump? _tracks;
    private readonly Vector2I _size;
    private Captions _captions = null!;
    private AudioStreamPlayer? _song;

    private Phase _phase = Phase.Next;
    private int _index = -1;
    private Shot? _shot;
    private ShotCamera? _shotCamera;
    private readonly List<Actor> _actors = new();
    private RouteBook _routes = new(0);
    private readonly List<Node3D> _props = new();
    /// <summary>The shot's film set (<see cref="Shot.Set"/>), freed with the props.</summary>
    private Node3D? _set;
    /// <summary>What moves in the set on the film clock, if it has any.</summary>
    private SetDriver? _driver;
    /// <summary>
    /// How high a set is put, above the sea, m: under every Swiss ground (the lowest, Lake Maggiore,
    /// is at 193 m) and far above the interiors' floor (<c>InteriorBaseY</c>, −3000).
    /// </summary>
    private const float SetAltitude = -400f;
    private double _t, _waitWall, _settledFor, _drawnFor, _preroll;
    private double _phaseStart;
    private string _style = "";
    private Texture2D? _photo;
    private bool _photoAsked;
    private float _sea = float.NaN;
    private string? _weather;
    /// <summary>The occasions the shots asked for (<see cref="Shot.Occasion"/>), null while the calendar's run.</summary>
    private string? _occasion;
    /// <summary>The shot's item cues already played (<see cref="Shot.ItemCues"/>), by index.</summary>
    private readonly HashSet<int> _cued = new();
    /// <summary>The shot's UFO props (<see cref="Shot.Craft"/>), by index.</summary>
    private readonly List<CraftProp> _craft = new();
    /// <summary>Seconds since the actors were let go (the pre-roll included): the clock of their scripts and the craft's switches.</summary>
    private double _moving = -1;
    /// <summary>The game screen shown on cue (<see cref="Shot.Screens"/>), its layer, and which cue it is.</summary>
    private CanvasLayer? _screenLayer;
    private int _screenShown = -1;
    private FrameRecorder? _recorder;
    private int _framesWanted;
    private readonly Queue<(double T, string Path)> _stills = new();
    private int _failures;
    /// <summary>The film's recorded voice (#3123), with <c>--trailer-voice DIR</c>.</summary>
    private VoiceTrack? _voice;
    private readonly int _defaultTraffic = GameSettings.Current.TrafficCars;
    private List<CanvasLayer>? _hud;

    /// <summary>
    /// Wall seconds a shot may take to stage or place before it is filmed as it is. Staging's is
    /// <c>--trailer-stage-timeout S</c> (150 by default): a film abroad's first shot builds its whole
    /// region's traffic and trees first (#2294: London's shot 8 took 154 s and was filmed with its far
    /// stand-in trees and an unsettled sky).
    /// </summary>
    private static readonly double StageTimeout =
        double.TryParse(CmdArgs.Value("--trailer-stage-timeout"), NumberStyles.Float, CultureInfo.InvariantCulture, out double st) && st > 0 ? st : 150;
    private const double PlaceTimeout = 60;
    /// <summary>
    /// Tile rings round the camera that must be complete (<see cref="ChunkManager.CompleteNear"/>: each
    /// tile at its wanted detail, with its roads, buildings and collision), and for how long, before
    /// the actors come. A world merely drawn (some mesh on every tile) for <see cref="CompleteGrace"/>
    /// s without completing is filmed as it is, with a warning.
    /// </summary>
    /// <remarks><c>--trailer-settle-rings N</c> and <c>--trailer-settle-hold S</c> ask for more (#2294: a high shot whose
    /// far rings showed bare ground).</remarks>
    private static readonly int SettleRings =
        int.TryParse(CmdArgs.Value("--trailer-settle-rings"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int sr) && sr > 0 ? sr : 3;
    private static readonly double SettleHold =
        double.TryParse(CmdArgs.Value("--trailer-settle-hold"), NumberStyles.Float, CultureInfo.InvariantCulture, out double sh) && sh > 0 ? sh : 3.0;
    private const double CompleteGrace = 45;

    public TrailerDirector(Camera3D camera, ChunkManager chunks, WorldOrigin origin)
    {
        Name = "TrailerDirector";
        _camera = camera;
        _chunks = chunks;
        _origin = origin;
        _shots = (CmdArgs.Value("--trailer-scout") is { } scout ? Scout(scout) : Select(CmdArgs.Value("--trailer") ?? "all"))
            .Select(TrueNorthOf).ToList();
        _size = CmdArgs.Value("--trailer-size")?.Split('x') is [var w, var h] && int.TryParse(w, out int sw) && int.TryParse(h, out int sh)
            ? new Vector2I(sw, sh) : new Vector2I(1920, 1080);
        // the trailer drives itself: no tutorial cards, no hints
        ProcessPriority = 100;
    }

    /// <summary>
    /// "--trailer-scout E,N,H;E,N,H": a still looking straight down from H m over each spot, north
    /// up, through a 24 mm lens (H/1080 m a pixel at 1920x1080), to read a place's layout off.
    /// </summary>
    private static List<Shot> Scout(string arg) =>
        arg.Split(';').Select((spot, i) =>
        {
            var p = spot.Split(',').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            return new Shot
            {
                Number = 100 + i, Name = $"scout {p[0]:F0},{p[1]:F0}", FromBar = 1, Bars = 1, Hour = 12, Preroll = 0,
                Keys = [new Key(0, Pt.At(p[0], p[1], (float)p[2]), Pt.At(p[0], p[1], 0), 24)],
            };
        }).ToList();

    /// <summary>
    /// Which film: <c>--trailer-film story</c> (the default, "Meet You at the Top",
    /// <see cref="StoryScript"/>), <c>showcase</c> (the first cut, <see cref="TrailerScript"/>) or
    /// <c>drognens</c> (the music clip at the barracks, <see cref="DrognensScript"/>, #717),
    /// <c>fondue</c> ("The Stolen Fondue", <see cref="FondueScript"/>, #864) or
    /// <c>tourist</c> ("The Alien Tourist", <see cref="TouristScript"/>, #865) or
    /// <c>london</c> (London, Ontario on cube leaves, <see cref="LondonScript"/>, #2294).
    /// </summary>
    public static IReadOnlyList<Shot> Film => ScriptFilm.Loaded != null ? ScriptFilm.Shots : CmdArgs.Value("--trailer-film") switch
    {
        "showcase" => TrailerScript.Shots,
        "drognens" => DrognensScript.Shots,
        "bubbles" => BubbleDemoScript.Shots,
        "ufo" => UfoDemoScript.Shots,
        "invasion" => InvasionScript.Shots,
        "doors" => UfoDemoScript.Doors,
        "fondue" => FondueScript.Shots,
        "tourist" => TouristScript.Shots,
        "london" => LondonScript.Shots,
        "workshop" => WorkshopScript.Shots,
        "solar" => SolarScript.Shots,
        _ => StoryScript.Shots,
    };

    /// <summary>The film's name: its script's (<c>--trailer-script</c>), else as <c>--trailer-film</c> gives it (story by default).</summary>
    public static string FilmName => ScriptFilm.Loaded?.Name ?? CmdArgs.Value("--trailer-film") ?? "story";

    /// <summary>
    /// The date a film is set on (#924): the calendar reads it for the whole render
    /// (<see cref="Core.Calendar"/>: a shot with no <see cref="Shot.Occasion"/> gets that day's, the
    /// birds and crops of that month), never the day it is rendered on. Mid-July by default: no
    /// occasion runs (Halloween is September-October, Christmas November-December, the UFO nights
    /// the first Friday of a month and the morning after), and the Alps are green.
    /// </summary>
    public static DateOnly FilmDate => FilmName switch
    {
        "london" => LondonScript.Date,
        _ => new DateOnly(2026, 7, 15),
    };

    /// <summary>"all", "5", "5-9" or "5,7,12" (shot numbers).</summary>
    private static List<Shot> Select(string arg)
    {
        var all = Film;
        if (arg == "all" || arg.Length == 0) return all.Where(s => !s.Take).ToList();
        var want = new HashSet<int>();
        foreach (var part in arg.Split(','))
        {
            var range = part.Split('-');
            if (range.Length == 2 && int.TryParse(range[0], out int a) && int.TryParse(range[1], out int b))
                for (int k = a; k <= b; k++) want.Add(k);
            else if (int.TryParse(part, out int n)) want.Add(n);
        }
        return all.Where(s => want.Contains(s.Number)).ToList();
    }

    public override void _Ready()
    {
        // the film's frame size, whatever the window: the root renders at it and is scaled to fit
        var root = GetTree().Root;
        root.ContentScaleMode = Window.ContentScaleModeEnum.Viewport;
        root.ContentScaleAspect = Window.ContentScaleAspectEnum.Keep;
        root.ContentScaleSize = _size;
        AddChild(_captions = new Captions());
        _captions.Clear(black: true);
        if (_recordDir != null && !GameClock.Fixed)
            GD.PrintErr("[trailer] --trailer-record without --fixed-fps: frames follow the wall clock, the film will stutter");
        if (_recordDir == null && _stillsDir == null && CmdArgs.Value("--trailer-song") is { } songPath) LoadSong(songPath);
        RenderingServer.FramePostDraw += OnFrameDrawn;
        Player.TractorBeams.Scripted += AddCraftBeams;
        // the cut as a whole, whichever shots this run films: no gap, no overlap, the song's length
        var problems = (Film.Count > 0 ? Film[0].Song : Song.VoxelRevolution).CutProblems(Film.Where(s => !s.Take).Select(s => (s.Number, s.FromBar, s.Bars)).ToList())
            .Concat(Film.Where(s => s.Keys.Count == 0).Select(s => $"shot {s.Number} has no camera key"));
        foreach (var problem in problems)
        {
            GD.PrintErr($"[trailer] cut: {problem}");
            _failures++;
        }
        if (CmdArgs.Value("--trailer-voice") is { } voice && !LoadVoice(voice))
        {
            _phase = Phase.Finished;
            GD.Print("[trailer] RESULT: FAILED (the recorded voice, above)");
            GetTree().Quit(1);
            return;
        }
        GD.Print($"[trailer] {_shots.Count} shot(s): {string.Join(" ", _shots.Select(s => s.Number))}; "
            + (_recordDir != null ? $"recording to {_recordDir} at {_fps} fps, {_size.X}x{_size.Y}" : _stillsDir != null ? $"stills to {_stillsDir}" : "preview"));
    }

    /// <summary>Every spoken line of the run's shots has its recording, or the run stops: a reworded line is never filmed silent.</summary>
    private bool LoadVoice(string dir)
    {
        _voice = VoiceTrack.Load(dir);
        bool ok = true;
        foreach (var shot in _shots)
            foreach (var line in shot.Cast.SelectMany(c => c.Lines ?? []))
            {
                if (_voice.Find(line.Text) is not { } clip)
                {
                    GD.PrintErr($"[trailer] shot {shot.Number}: no recording of \"{line.Text}\" in {dir}: run tools/trailer.sh voice");
                    ok = false;
                    continue;
                }
                bool anchored = new Avatar.Face.LipLine(line.Text, clip.Seconds, clip.Speech).Anchored;
                GD.Print(string.Create(CultureInfo.InvariantCulture,
                    $"[trailer] shot {shot.Number}: voice {line.T:F2}-{line.T + clip.Seconds:F2} s of {shot.Length:F2} s, {clip.Speech.Count} span(s), {(anchored ? "lips on its pauses" : "lips spread over it")}"));
                if (line.T + clip.Seconds > shot.Length)
                    GD.PrintErr($"[trailer] shot {shot.Number}: \"{line.Text}\" is longer than its shot");
            }
        return ok;
    }

    /// <summary>
    /// Each line's clip beside the filmed shot (<c>shotNN.voice&lt;k&gt;_&lt;ms into the shot&gt;.wav</c>), for
    /// <c>tools/trailer.sh</c> to lay under the cut; a version keeps the voice its lips were drawn from.
    /// </summary>
    private void WriteVoice(Shot shot)
    {
        foreach (var old in Directory.GetFiles(_recordDir!, $"{shot.FileStem}.voice*.wav")) File.Delete(old);
        if (_voice == null) return;
        int k = 0;
        foreach (var line in shot.Cast.SelectMany(c => c.Lines ?? []))
            if (_voice.Find(line.Text) is { } clip)
                File.Copy(clip.Path, Path.Combine(_recordDir!, $"{shot.FileStem}.voice{k++}_{(int)System.Math.Round(line.T * 1000)}.wav"));
        foreach (var (t, name) in shot.Sounds)
            File.Copy(Path.Combine(_voice.Dir, $"sfx_{name}.wav"), Path.Combine(_recordDir!, $"{shot.FileStem}.voice{k++}_{(int)System.Math.Round(t * 1000)}.wav"));
    }

    public override void _ExitTree()
    {
        RenderingServer.FramePostDraw -= OnFrameDrawn;
        Player.TractorBeams.Scripted -= AddCraftBeams;
        _recorder?.Dispose();
        _recorder = null;
        _tracks?.Dispose();
        _tracks = null;
        RunSeeds.End();
        if (_hud != null) GetTree().NodeAdded -= OnNodeAdded;
        GameSettings.Current.TrafficCars = _defaultTraffic;
    }

    private void LoadSong(string path)
    {
        if (!File.Exists(path)) { GD.PrintErr($"[trailer] no song at {path}"); return; }
        AudioStream stream = path.EndsWith(".ogg", System.StringComparison.OrdinalIgnoreCase)
            ? AudioStreamOggVorbis.LoadFromFile(path)
            : new AudioStreamMP3 { Data = File.ReadAllBytes(path) };
        _song = new AudioStreamPlayer { Stream = stream, Name = "TrailerSong" };
        AddChild(_song);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_moving >= 0) _moving += delta;
        foreach (var a in _actors) a.Step(delta, _shot?.Number ?? 0);
        // unpinned, as before #924: the go on whichever physics step of a frame found everyone ready
        if (_phase == Phase.Place && Unpinned) Place();
    }

    public override void _Process(double delta)
    {
        HideHud();
        _camera.Current = true;
        if (_moving >= 0)
            foreach (var c in _craft) c.Show(_moving, (float)delta);
        switch (_phase)
        {
            case Phase.Next: Next(); break;
            case Phase.Stage: Stage(delta); break;
            case Phase.Place:
                // pinned (#924): the go on a frame, never between two of its physics steps (two a
                // frame at 30 fps): which of them found everyone ready shifted the actors by a step
                // against the camera, render to render (28 cm on the Tremola, a saucer by 36 cm)
                if (!Unpinned) Place();
                if (_phase == Phase.Place && Wall() > PlaceTimeout) StartPreroll("placing timed out");
                break;
            case Phase.Preroll: Preroll(delta); break;
            case Phase.Roll: Roll(delta); break;
        }
    }

    /// <summary>Real seconds in this phase: tiles stream on threads, which no fixed frame rate speeds up.</summary>
    private double Wall() => RealClock.Now - _phaseStart;

    private void Enter(Phase phase)
    {
        _phase = phase;
        _phaseStart = RealClock.Now;
    }

    // --- one shot ----------------------------------------------------------------------------

    private void Next()
    {
        if (!_terrainChecked && !CheckTerrain()) return;
        foreach (var a in _actors) a.Free();
        _actors.Clear();
        foreach (var p in _props) p.QueueFree();
        _props.Clear();
        _craft.Clear();
        _moving = -1;
        ShowScreen(-1);
        Unstage();
        _index++;
        if (_index >= _shots.Count)
        {
            // the calendar's occasions back, as the game runs
            if (_occasion != null) RunCommand?.Invoke("/occasion auto");
            RunSeeds.End();
            Enter(Phase.Finished);
            GD.Print(_failures == 0 ? "[trailer] RESULT: ok" : $"[trailer] RESULT: FAILED ({_failures} problem(s), above)");
            GetTree().Quit(_failures == 0 ? 0 : 1);
            return;
        }
        var shot = _shot = _shots[_index];
        Pin(shot, "");
        _routes = new RouteBook(shot.Number);
        GD.Print(string.Create(CultureInfo.InvariantCulture,
            $"[trailer] shot {shot.Number} \"{shot.Name}\" (bars {shot.FromBar}-{shot.FromBar + shot.Bars - 1}, {shot.Start:F2}-{shot.End:F2} s, {shot.Length:F2} s): staging"));
        _captions.Clear(black: _recordDir == null && _stillsDir == null);

        if (shot.Style != _style)
        {
            RunCommand?.Invoke($"/style {shot.Style}");
            _style = shot.Style;
        }
        // every shot its own sea: a storm must not carry over into the next lake
        float sea = shot.Sea ?? Shot.CalmSea;
        if (sea != _sea) RunCommand?.Invoke(string.Create(CultureInfo.InvariantCulture, $"/seastate {sea:F2}"));
        _sea = sea;
        SetOccasions(shot.Occasion);
        if (shot.Weather is { } weather && weather != _weather)
        {
            // from the calendar's day again: what the last words set stays otherwise
            RunCommand?.Invoke("/weather auto");
            RunCommand?.Invoke($"/weather {weather}");
            _weather = weather;
        }
        GameSettings.Current.TrafficCars = shot.Traffic ?? _defaultTraffic;
        World.Traffic.Current?.Forget();
        HoldClock(shot.Hour);

        // the origin to the place first, so it is near the camera rather than 100 km off
        var focus = Focus(shot);
        OriginShifter.Instance?.ShiftTo(focus.E, focus.N);
        _camera.GlobalPosition = _origin.ToWorld(focus.E, focus.N, 0) with { Y = 3000f };
        _set = null;
        _driver = null;
        if (shot.Set != null)
        {
            _set = shot.Set();
            AddChild(_set);
            // as at its first frame from now on: the board is drawn before the roll
            _driver = _set.GetNodeOrNull<SetDriver>(SetDriver.NodeName);
            _driver?.Drive(0);
            _set.GlobalPosition = _origin.ToWorld(shot.SetAt.E, shot.SetAt.N, SetAltitude);
            _props.Add(_set);
        }
        if (shot.Moon > 0f)
        {
            var moon = new DirectionalLight3D
            {
                Name = "Moon",
                LightColor = new Color(0.62f, 0.72f, 1f),
                LightEnergy = shot.Moon,
                ShadowEnabled = false,
                // high in the south-east, pointing down and north-west
                Rotation = new Vector3(Mathf.DegToRad(-55f), Mathf.DegToRad(150f), 0f),
            };
            AddChild(moon);
            _props.Add(moon);
        }
        _shotCamera = CameraFor(shot);
        _settledFor = 0;
        _drawnFor = 0;
        _waitWall = 0;
        Enter(Phase.Stage);
    }

    /// <summary>A camera path through <paramref name="shot"/>'s keys, its points placed in this shot's world.</summary>
    private ShotCamera CameraFor(Shot shot) => new(shot)
    {
        Place = PlaceSpot,
        Distant = DistantSpot,
        Actor = i => i >= 0 && i < _actors.Count ? _actors[i].Frame : null,
        // in a set, far under the ground, the camera's floor is the set's own
        Surface = p => shot.Set == null && Ground.TryGetSurface(p, out float g) ? g : null,
        SetPoint = SetPoint,
        Road = (key, at) => _routes.Point(key, at, _chunks),
        Seat = i => i >= 0 && i < _actors.Count ? _actors[i].Seat : null,
        North = p => _cameraNorth.World(_origin.Frame, p),
    };

    private TrueNorth.Near _cameraNorth;

    /// <summary>A point of the shot's set in this frame's world space (null: no set).</summary>
    private Vector3? SetPoint(Vector3 local) => _set != null && IsInstanceValid(_set) ? _set.GlobalTransform * local : null;

    /// <summary>Where a shot happens: the place its set stands for, its first world key's spot, else its first actor's.</summary>
    private static Spot Focus(Shot shot)
    {
        if (shot.Set != null) return shot.SetAt;
        foreach (var k in shot.Keys) if (k.Eye.World is { } s) return s;
        if (shot.Cast.Count > 0) return shot.Cast[0].At;
        foreach (var k in shot.Keys) if (k.Look.World is { } s) return s;
        return new Spot(2600000, 1200000, 500);
    }

    /// <summary>
    /// A script's shot with its bearings turned to true north at their spot (#1504): the scripts write them from grid
    /// north, as their LV95 spots; everything after this reads true north and sets it down through the frame. A
    /// bearing relative to something (aboard a machine, in a set, along a road or an actor) stays as it is.
    /// </summary>
    private static Shot TrueNorthOf(Shot shot)
    {
        if (shot.TrueNorth) return shot;
        static float Conv(Spot at) => at.ConvergenceDeg;
        float focus = Conv(Focus(shot));
        return shot with
        {
            Cast = shot.Cast.Select(c => c.Aboard >= 0 || c.InSet != null ? c : c with { Heading = c.Heading - Conv(c.At) }).ToList(),
            Props = shot.Props.Select(p => p.Actor >= 0 || p.Route != null || p.InSet != null ? p : p with { Bearing = p.Bearing - Conv(p.At) }).ToList(),
            Ufos = shot.Ufos.Select(u => u with { Heading = u.Heading - Conv(u.At) }).ToList(),
            Craft = shot.Craft.Select(c => c with { Heading = c.Heading - Conv(c.At) }).ToList(),
            Keys = shot.Keys.Select(k => k with { Eye = k.Eye.TurnedBy(focus), Look = k.Look.TurnedBy(focus) }).ToList(),
        };
    }

    /// <summary>A bearing from true north at a world point as a world bearing in this frame, degrees (#1504).</summary>
    private float WorldBearing(Vector3 at, float trueBearing) =>
        -Mathf.RadToDeg(TrueNorth.WorldYaw(_origin.Frame, at, -Mathf.DegToRad(trueBearing)));

    // ---- UFO sightings and herds (#863) ------------------------------------------------------

    private readonly List<int> _stagedUfos = new(), _stagedHerds = new();

    /// <summary>A shot's herd, grazing round its spot until the next shot.</summary>
    private void StageHerd(Cows c)
    {
        if (Farming.Herds.Instance is not { } herds) { GD.PrintErr("[trailer] no herds in this world: the cows are left out"); return; }
        // its cows from the shot's seed, not the run's staging count (#924)
        _stagedHerds.Add(herds.Stage(c.At.E, c.At.N, c.Count, c.Breed, c.Radius,
            Unpinned ? null : (uint)RunSeeds.Of($"herd/{_stagedHerds.Count}")));
    }

    /// <summary>A shot's sighting, its clock at <see cref="Saucers.From"/> as the camera rolls.</summary>
    private void StageUfo(Saucers u)
    {
        if (Occasions.UfoSightings.Instance is not { } sightings) { GD.PrintErr("[trailer] no UFO sightings in this world: left out"); return; }
        var where = _origin.ToWorld(u.At.E, u.At.N, 0);
        float ground = Ground.TryGetSurface(where, out float g) ? g : 0f;
        float anchor = u.At.Agl ? ground + u.At.H : u.At.H;
        // a sighting's heading is a world bearing: the shot's true one set down at its anchor (#1504)
        _stagedUfos.Add(sightings.Stage(u.Kind, u.At.E, u.At.N, anchor, Mathf.DegToRad(WorldBearing(where, u.Heading)), u.Count, -u.From, u.Seed));
    }

    private void Unstage()
    {
        foreach (int id in _stagedUfos) Occasions.UfoSightings.Instance?.Unstage(id);
        foreach (int h in _stagedHerds) Farming.Herds.Instance?.Unstage(h);
        _stagedUfos.Clear();
        _stagedHerds.Clear();
    }

    /// <summary>
    /// A look point past the loaded ground (#2294): its place at the height of the ground under
    /// <paramref name="eye"/>, in an anchor frame tangent at the shot, where a few km of curve are a few metres.
    /// </summary>
    private Vector3? DistantSpot(Spot s, Vector3 eye)
    {
        var at = SpotAt(s);
        if (!s.Agl) return at;
        return Ground.TryGetSurface(eye, out float g) ? at with { Y = g + s.H } : null;
    }

    /// <summary>A spot in this frame: at its height, or at the sea's when it stands on the ground (<see cref="Spot.Agl"/>).</summary>
    private Vector3 SpotAt(Spot s) => _origin.ToWorld(s.E, s.N, s.Agl ? 0 : s.H);

    private Vector3? PlaceSpot(Spot s)
    {
        var at = SpotAt(s);
        if (!s.Agl) return at;
        if (!Ground.TryGetSurface(at, out float g)) return null;
        return at with { Y = g + s.H };
    }

    /// <summary>A prop: a solid box on the ground, its face to <see cref="Prop.Bearing"/> (or what <see cref="Prop"/> asks for instead).</summary>
    private void Build(Prop prop)
    {
        int before = _props.Count;
        BuildOne(prop);
        // a beam over it lifts it (#882): the seam of #861 over what was just built
        if (prop.Beamable && _props.Count > before && _props[^1] is { } built and not Vehicles.VehicleBody)
        {
            var lift = new BeamableProp(built);
            AddChild(lift);
            _props.Add(lift);
        }
    }

    private void BuildOne(Prop prop)
    {
        var at = _origin.ToWorld(prop.At.E, prop.At.N, 0);
        float bearing = prop.Bearing;
        if (prop.Actor >= 0)
        {
            if (prop.Actor >= _actors.Count || _actors[prop.Actor].Body is not { } who) return;
            var ahead = (-who.GlobalBasis.Z with { Y = 0 }).Normalized();
            at = who.GlobalPosition + ahead * prop.Ahead;
            bearing = Mathf.RadToDeg(Mathf.Atan2(ahead.X, -ahead.Z));
        }
        else if (prop.Route != null)
        {
            if (_routes.Point(prop.Route, new Vector3(0f, 0f, prop.Arc), _chunks) is not { } on
                || _routes.Point(prop.Route, new Vector3(0f, 0f, prop.Arc + 3f), _chunks) is not { } next) return;
            at = on;
            var along = (next - on) with { Y = 0 };
            bearing = Mathf.RadToDeg(Mathf.Atan2(along.X, -along.Z));
        }
        else if (prop.InSet is { } local)
        {
            if (SetPoint(local) is not { } inSet) return;
            at = inSet;
        }
        // a spot on the ground: what the props below stand on (a set's point and an actor's are placed already)
        bool onGround = prop.Actor < 0 && prop.Route == null && prop.InSet == null;
        // its bearing from true north (the shot was loaded so) set down in this frame
        if (onGround) bearing = WorldBearing(at, bearing);
        if (prop.Seated is { } sitter)
        {
            // on the ground under its spot, its hip H over it (the figure's origin was left at sea level, #882)
            if (onGround) at.Y = (FloorAt(at) ?? at.Y) + prop.At.H;
            // someone sitting there, the hip at the spot: the passengers' figure, in the character's looks and clothes
            var palette = (Avatar.HumanPalette.Default with { Outfit = Avatar.Outfit.Of(sitter.Wears) }).With(sitter.Looks);
            var figure = new MeshInstance3D
            {
                Name = $"Prop{_props.Count}",
                Mesh = Avatar.SeatedFigure.Build(palette, new Avatar.SeatAnchor(0, new Vector3(0, 0.46f, 0), 0.05f, 0f)),
                MaterialOverride = Avatar.HumanMeshBuilder.FigureMaterial(),
            };
            AddChild(figure);
            figure.GlobalTransform = new Transform3D(new Basis(Vector3.Up, Mathf.DegToRad(-bearing)), at);
            _props.Add(figure);
            return;
        }
        if (prop.Placed != Items.PlacedKind.None)
        {
            // a placed object's look only (a burning fire, a workbench, a camo net): never placed, so nothing is saved
            float ground = FloorAt(at, terrain: prop.InSet == null) ?? at.Y;
            var payload = prop.Placed == Items.PlacedKind.Campfire ? Crafting.CampfireClock.Lit(World.WorldClock.EnvNow) : "";
            if (Items.PlacedObjects.VisualOf(new Items.PlacedObject(0, prop.Placed, "", Core.GlobalPos.FromLv95(0, 0, 0), Quaternion.Identity, payload)) is not { } look)
            {
                GD.PrintErr($"[trailer] no look for placed {prop.Placed}");
                return;
            }
            look.Name = $"Prop{_props.Count}";
            AddChild(look);
            look.GlobalTransform = new Transform3D(new Basis(Vector3.Up, Mathf.DegToRad(-bearing)), at with { Y = ground + prop.At.H });
            _props.Add(look);
            return;
        }
        if (prop.Piece is { } piece)
        {
            // a hammer's piece: its mesh and its collision, standing on the ground, its face to the bearing
            float pg = FloorAt(at, terrain: prop.InSet == null) ?? at.Y;
            var built = new StaticBody3D { Name = $"Prop{_props.Count}" };
            built.AddChild(new MeshInstance3D { Mesh = UnitSport.Build.StructureMeshes.Mesh(piece, prop.Material), MaterialOverride = Items.ItemDefs.Material });
            foreach (var (shape, shapeAt) in UnitSport.Build.StructureMeshes.Colliders(piece, prop.Material))
                built.AddChild(new CollisionShape3D { Shape = shape, Transform = shapeAt });
            AddChild(built);
            built.GlobalTransform = new Transform3D(new Basis(Vector3.Up, Mathf.DegToRad(-bearing)), at with { Y = pg + prop.At.H });
            _props.Add(built);
            return;
        }
        if (prop.Vehicle != RideKind.OnFoot)
        {
            // a real parked vehicle (a beam lifts it), dropped onto the ground at its spot, taken away after the shot
            if (Vehicles.VehicleManager.Instance is not { } vehicles || Rideable.Create(prop.Vehicle) is not { } ride) return;
            var lv95 = _origin.ToGlobal(at with { Y = (FloorAt(at) ?? at.Y) + 0.6f });
            string name = $"film_{_shot?.Number ?? 0}_{_props.Count}";
            // the state keeps its yaw in GlobalPos's offset axes
            float stateYaw = TrueNorth.OffsetYaw(lv95, TrueNorth.TrueYaw(_origin.Frame, at, Mathf.DegToRad(-bearing)));
            var state = new Vehicles.VehicleState(prop.Vehicle, lv95, stateYaw, Vector3.Zero, ride.MaxHealth,
                EngineOn: false, Wrecked: false, Throttle: 0f, SpawnedAt: 0, Setup: prop.Setup);
            if (vehicles.Place(state, name) == null || vehicles.GetNodeOrNull<Node3D>(name) is not { } parked)
            {
                GD.PrintErr($"[trailer] the parked {prop.Vehicle} was refused");
                return;
            }
            _props.Add(parked);
            return;
        }
        if (prop.Item != Items.ItemId.None)
        {
            // an item set down: its own mesh, its lowest point on the floor (a path's, a road's: the
            // pot put on the bare ground was under the Gornergrat's path; in a set, the table), no collision
            float floor = FloorAt(at, terrain: prop.InSet == null) ?? at.Y;
            var item = new MeshInstance3D
            {
                Name = $"Prop{_props.Count}",
                Mesh = Items.ItemDefs.HandMesh(prop.Item),
                MaterialOverride = Items.ItemDefs.Material,
            };
            AddChild(item);
            float yaw = Mathf.DegToRad(-bearing);
            float bottom = item.Mesh.GetAabb().Position.Y * prop.Scale;
            item.GlobalTransform = new Transform3D(new Basis(Vector3.Up, yaw).Scaled(Vector3.One * prop.Scale),
                at with { Y = floor - bottom + prop.At.H });
            _props.Add(item);
            return;
        }
        float g = Ground.TryGetHeight(at, out float h) ? h : 0f;
        var body = new StaticBody3D { Name = $"Prop{_props.Count}" };
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = prop.Size } });
        body.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = prop.Size },
            MaterialOverride = Styles.StyleKit.Figure(new StandardMaterial3D { AlbedoColor = prop.Colour, Roughness = 0.9f }),
        });
        AddChild(body);
        float b = Mathf.DegToRad(bearing);
        var face = new Vector3(Mathf.Sin(b), 0f, -Mathf.Cos(b));
        body.GlobalTransform = new Transform3D(Basis.LookingAt(face, Vector3.Up), at with { Y = g + prop.Size.Y * 0.5f - 0.3f });
        _props.Add(body);
    }

    /// <summary>
    /// The top of what is underfoot at <paramref name="at"/>: the collision there (a path, a road, a
    /// pavement drawn over the ground) or the ground's own surface, whichever is higher; null when
    /// neither is in yet. In a set, far under the ground, only the collision (<paramref name="terrain"/> false).
    /// </summary>
    private float? FloorAt(Vector3 at, bool terrain = true)
    {
        float? floor = terrain && Ground.TryGetSurface(at, out float g) ? g : null;
        var from = at with { Y = (floor ?? at.Y) + 3f };
        var hit = _camera.GetWorld3D().DirectSpaceState.IntersectRay(PhysicsRayQueryParameters3D.Create(from, from + Vector3.Down * 8f));
        if (hit.Count > 0)
        {
            float y = hit["position"].AsVector3().Y;
            floor = floor is { } f ? Mathf.Max(f, y) : y;
        }
        return floor;
    }

    /// <summary>A shot's <see cref="Shot.Scenery"/> on the ground at its spot, each thing at the height of what is under it.</summary>
    private void BuildScenery(Shot shot)
    {
        var at = _origin.ToWorld(shot.SceneryAt.Global(0));
        // the surface, not FloorAt: the host already stands there
        at.Y = Ground.TryGetSurface(at, out float g) ? g : 0f;
        var frame = new Transform3D(new Basis(Vector3.Up, Mathf.Pi - Mathf.DegToRad(WorldBearing(at, shot.SceneryBearing))), at);
        var scenery = shot.Scenery!(local => FloorAt(frame * local) is { } y ? y - at.Y : 0f);
        AddChild(scenery);
        scenery.GlobalTransform = frame;
        _props.Add(scenery);
        _driver = scenery.GetNodeOrNull<SetDriver>(SetDriver.NodeName);
        _driver?.Drive(0);
    }

    /// <summary>A warning when the camera does not see the first actor's head: a wall, a house or a slope in the way.</summary>
    private void CheckSight(Shot shot)
    {
        if (_actors.Count == 0 || _actors[0].Body is not { } body || !IsInstanceValid(body)) return;
        var query = PhysicsRayQueryParameters3D.Create(_camera.GlobalPosition, body.HeadTop);
        query.Exclude = [body.GetRid()];
        if (_camera.GetWorld3D().DirectSpaceState.IntersectRay(query).Count > 0)
            GD.PrintErr($"[trailer] shot {shot.Number}: something stands between the camera and the host: try another heading, camera or spot");
    }

    /// <summary>The clock at <paramref name="hour"/>, standing still (a day of a thousand hours).</summary>
    private static void HoldClock(double hour)
    {
        if (World.DayNight.Instance is not { } clock) return;
        clock.Hour = hour;
        clock.DayLengthOverride = 60000f;
    }

    private void Stage(double delta)
    {
        var shot = _shot!;
        // the camera at its first key while the ground streams in (an actor's key: high over the place)
        var eye = shot.Keys[0].Eye.World is { } s ? PlaceSpot(s) : null;
        if (eye is { } e) _camera.GlobalPosition = e;
        else
        {
            var f = Focus(shot);
            var over = _origin.ToWorld(f.E, f.N, 0);
            _camera.GlobalPosition = over with { Y = (Ground.TryGetSurface(over, out float g) ? g : 500f) + 40f };
        }
        if (shot.Keys[0].Look.World is { } look && (PlaceSpot(look) ?? (eye is { } from ? DistantSpot(look, from) : null)) is { } lp
            && lp != _camera.GlobalPosition)
            _camera.LookAt(lp, Vector3.Up);
        else
        {
            // level, whatever the last shot or an origin shift's turn left it at (#2294: a 60° roll after the move abroad)
            var ahead = -_camera.GlobalBasis.Z with { Y = 0 };
            _camera.GlobalBasis = Basis.LookingAt(ahead.LengthSquared() > 1e-6f ? ahead.Normalized() : Vector3.Forward, Vector3.Up);
        }

        bool placed = eye != null || shot.Keys[0].Eye.World == null;
        bool drawn = placed && (GroundIdle is { } idle ? idle() : _chunks.SettledNear(_camera.GlobalPosition, SettleRings));
        bool settled = drawn && (GroundIdle != null || _chunks.CompleteNear(_camera.GlobalPosition, SettleRings));
        _settledFor = settled ? _settledFor + delta : 0;
        _drawnFor = drawn ? _drawnFor + delta : 0;
        if (_settledFor < SettleHold && _drawnFor < CompleteGrace && Wall() < StageTimeout) return;
        if (_settledFor < SettleHold && _drawnFor >= CompleteGrace)
            GD.PrintErr($"[trailer] shot {shot.Number}: the ground was drawn but never complete in {CompleteGrace:F0} s; filming it as it is");
        else if (_settledFor < SettleHold)
        {
            GD.PrintErr($"[trailer] shot {shot.Number}: the ground never settled in {StageTimeout:F0} s; filming it as it is"
                + (GroundStatus?.Invoke() is { } status ? $" (still loading: {status})" : ""));
            _failures++;
        }
        GD.Print($"[trailer] shot {shot.Number}: ground in after {Wall():F1} s, placing {shot.Cast.Count} actor(s)");
        for (int i = 0; i < shot.Cast.Count; i++)
            _actors.Add(new Actor(shot.Cast[i], i, this, _chunks, _origin, _routes, k => k >= 0 && k < _actors.Count ? _actors[k] : null)
            {
                SetPoint = SetPoint,
                RampTop = RampTop,
                Voice = _voice,
            });
        foreach (var craft in shot.Craft) BuildCraft(craft);
        foreach (var prop in shot.Props.Where(p => p.Actor < 0 && p.Route == null)) Build(prop);
        foreach (var herd in shot.Herds) StageHerd(herd);
        if (shot.Zone is { } zone && PlaceSpot(zone.Centre) is { } centre)
        {
            // the Battle Royale's wall standing on its circle, no match needed (its middle at the ground)
            var wall = new BattleRoyale.ZoneWall { Name = "Zone" };
            AddChild(wall);
            wall.Place(centre, zone.Radius);
            _props.Add(wall);
        }
        Enter(Phase.Place);
    }

    private void Place()
    {
        // the craft as they stand at the start (a ramp an actor comes down is open before it is placed)
        foreach (var c in _craft) c.Show(0, 0f);
        foreach (var a in _actors) a.Prepare();
        if (_actors.Any(a => !a.Ready && a.Failed == null)) return;
        StartPreroll(null);
    }

    private void StartPreroll(string? why)
    {
        var shot = _shot!;
        foreach (var a in _actors.Where(a => !a.Ready))
        {
            GD.PrintErr($"[trailer] shot {shot.Number}: actor {a.Index} ({a.Spec.Ride}) left out: {a.Failed ?? why}");
            _failures++;
        }
        foreach (var prop in shot.Props.Where(p => p.Actor >= 0 || p.Route != null)) Build(prop);
        if (shot.Scenery != null) BuildScenery(shot);
        // from the go on, what moves by chance moves the same every render (#924): the birds and the
        // traffic start again from the shot's seed, the herds' walk from its start
        Pin(shot, "/go");
        if (!Unpinned)
            foreach (int h in _stagedHerds) Farming.Herds.Instance?.Rewind(h);
        // the dump from the go: the pre-roll's frames are negative (where a drift starts)
        _tracks?.Dispose();
        _tracks = _tracksDir != null ? TrackDump.Start(_tracksDir, shot.Number) : null;
        foreach (var a in _actors) a.Go(Others);
        StartCoaches(shot);
        PinLights(shot);
        _moving = 0;
        _preroll = 0;
        _shotCamera!.Reset();
        GD.Print($"[trailer] shot {shot.Number}: actors moving, {shot.Preroll:F1} s of pre-roll");
        Enter(Phase.Preroll);
    }

    /// <summary>Every other actor with an autopilot, for one's racecraft.</summary>
    private IEnumerable<AutoPilot.Other> Others(Actor me)
    {
        foreach (var a in _actors)
            if (a != me && a.Body is { } b && GodotObject.IsInstanceValid(b))
                yield return new AutoPilot.Other(b.GlobalPosition, b.WorldVelocity, false);
    }

    private void Preroll(double delta)
    {
        var shot = _shot!;
        _preroll += delta;
        MoveCoaches(_preroll);
        if (_tracks != null) DumpTracks(_preroll - shot.Preroll);
        _shotCamera!.Apply(_camera, 0, delta);
        if (_preroll < shot.Preroll) return;
        // the camera has to be placeable (its actors there) before the film starts
        if (!_shotCamera.Apply(_camera, 0, delta) && _preroll < shot.Preroll + 10) return;
        StartRoll();
    }

    private void StartRoll()
    {
        var shot = _shot!;
        _t = 0;
        _rollFrom = _preroll;
        foreach (var ufo in shot.Ufos) StageUfo(ufo);
        _shotCamera!.Reset();
        if (World.DayNight.Instance is { } clock)
        {
            clock.Hour = shot.Hour;
            clock.DayLengthOverride = shot.MinutesPerDay ?? 60000f;
        }
        // from the song's clock, not the shot's length: every cut stays within a frame of its bar line
        _framesWanted = (int)System.Math.Round(shot.End * _fps) - (int)System.Math.Round(shot.Start * _fps);
        if (_recordDir != null)
        {
            string path = Path.Combine(_recordDir, $"{shot.FileStem}.mp4");
            _recorder = FrameRecorder.Start(path, _size.X, _size.Y, _fps);
            if (_recorder == null) { _failures++; GD.PrintErr($"[trailer] shot {shot.Number}: no recorder, not filmed"); }
            else
            {
                // where in the song it starts, for tools/trailer.sh to lay the music under a cut of any shots
                File.WriteAllText(Path.ChangeExtension(path, ".start"), shot.Start.ToString("F3", CultureInfo.InvariantCulture));
                // its English lines and the frames they show on, for the cut's subtitle tracks (#862)
                File.WriteAllText(Path.ChangeExtension(path, ".cues.json"), System.Text.Json.JsonSerializer.Serialize(
                    new CueFile(shot.Number, _fps, _framesWanted, ShotCues.Of(shot, _fps)), SubtitleTrack.Json));
                WriteVoice(shot);
            }
        }
        WritePins(shot);
        _stills.Clear();
        if (_stillsDir != null)
        {
            Directory.CreateDirectory(_stillsDir);
            foreach (var (f, tag) in new[] { (0.0, "a"), (0.5, "b"), (1.0, "c") })
                _stills.Enqueue((System.Math.Min(f * shot.Length, shot.Length - 1.0 / _fps), Path.Combine(_stillsDir, $"{shot.FileStem}{tag}.png")));
        }
        if (_song != null)
        {
            _song.Play((float)shot.Start);
        }
        _captions.SetChat(shot.Chat);
        _cued.Clear();
        _captions.SetBubbles(shot.Bubbles, i => i >= 0 && i < shot.Cast.Count ? shot.Cast[i].Who?.Colour : null);
        _photo = null;
        _photoAsked = false;
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"[trailer] shot {shot.Number}: rolling, {shot.Length:F2} s ({_framesWanted} frames)"));
        Enter(Phase.Roll);
        Frame(0);
        if (shot.CheckSight) CheckSight(shot);
        if (_set != null)
        {
            // where the camera starts in the set's own metres: a key outside its walls films the world beyond them
            var inSet = _set.GlobalTransform.AffineInverse() * _camera.GlobalPosition;
            GD.Print(string.Create(CultureInfo.InvariantCulture, $"[trailer] shot {shot.Number}: camera at ({inSet.X:F2}, {inSet.Y:F2}, {inSet.Z:F2}) in the set"));
        }
    }

    private void Roll(double delta)
    {
        var shot = _shot!;
        // recording: time is frames written (exact); otherwise it is the clock
        _t = _recorder != null ? _recorder.Frames / (double)_fps : _t + delta;
        if (_recorder == null && _t >= shot.Length)
        {
            EndShot();
            return;
        }
        MoveCoaches(_rollFrom + _t);
        Frame(delta);
    }

    /// <summary>The pre-roll's length as it ran, s: the go's clock at the roll's first frame.</summary>
    private double _rollFrom;

    private int _levelWarned = -1;

    /// <summary>
    /// A warning, once a shot, when the camera's horizon is more than 2° off the local level beyond the keys' own roll
    /// (#2294: under <c>--frame earth</c> a camera left on the old axes rolled 45°). The local up is the ellipsoid's.
    /// </summary>
    private void CheckLevel(Shot shot)
    {
        if (_levelWarned == shot.Number) return;
        var up = _origin.UpAt(_camera.GlobalPosition);
        float roll = Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(Mathf.Abs(_camera.GlobalBasis.X.Normalized().Dot(up)), 0f, 1f)));
        float keyed = 0f;
        foreach (var k in shot.Keys) keyed = Mathf.Max(keyed, Mathf.Abs(k.Roll));
        if (roll <= keyed + 2f) return;
        _levelWarned = shot.Number;
        GD.PrintErr(string.Create(CultureInfo.InvariantCulture,
            $"[trailer] shot {shot.Number}: the horizon is {roll:F1}° off level at {_t:F2} s (keys roll {keyed:F1}°)"));
    }

    /// <summary>The camera and the captions for this frame of the roll.</summary>
    private void Frame(double delta)
    {
        var shot = _shot!;
        _shotCamera!.Apply(_camera, _t, delta);
        CheckLevel(shot);
        if (_tracks != null) DumpTracks(_t);
        // the photo's picture is rendered a few frames before its flash, from the camera alone
        // (PhotoCapture: no captions, no flash in it)
        if (shot.Photo is { } at && !_photoAsked && _t >= at - 0.15)
        {
            _photoAsked = true;
            _ = TakePhoto();
        }
        _captions.Show(shot, _t, _photo);
        _captions.ShowBubbles(_t, shot.Length, _headOnScreen ??= HeadOnScreen);
        PlayCues(shot);
        foreach (var a in _actors) a.Speak(_t);
        _driver?.Drive(_t);
        int screen = -1;
        for (int i = 0; i < shot.Screens.Count; i++)
            if (_t >= shot.Screens[i].T && _t < shot.Screens[i].T + shot.Screens[i].Seconds) screen = i;
        ShowScreen(screen);
    }

    private System.Func<int, Vector2?>? _headOnScreen;

    /// <summary>
    /// Actor <paramref name="i"/>'s head on the frame, through the film's camera; behind the camera
    /// it is mirrored to under the frame, so the tail points down and out toward the speaker.
    /// </summary>
    private Vector2? HeadOnScreen(int i)
    {
        if (i < 0 || i >= _actors.Count || _actors[i].Body is not { } body || !IsInstanceValid(body)) return null;
        var head = body.HeadTop;
        var at = _camera.UnprojectPosition(head);
        if (!_camera.IsPositionBehind(head)) return at;
        var size = GetViewport().GetVisibleRect().Size;
        return new Vector2(size.X - at.X, size.Y * 2f);
    }

    private async System.Threading.Tasks.Task TakePhoto()
    {
        var eye = _camera;
        if (_shot!.PhotoFrom is { } view)
        {
            // the photographer's view: a camera of its own, the film's left where it is
            eye = new Camera3D { Name = "PhotoEye" };
            AddChild(eye);
            CameraFor(_shot with { Keys = [view with { T = 0 }], KeysFrom = 0, Smooth = 0, Shake = 0 }).Apply(eye, 0, 0);
        }
        // a screenshot of one of the game's own screens instead of a render (the map, the studio)
        var image = _shot.PhotoFile is { } file && File.Exists(file) ? Image.LoadFromFile(file) : await Items.PhotoCapture.Render(this, eye, eye.Fov);
        if (eye != _camera) eye.QueueFree();
        _photo = ImageTexture.CreateFromImage(image);
    }

    /// <summary>After the renderer has drawn: the frame into the film, or a still when one is due.</summary>
    private void OnFrameDrawn()
    {
        if (_phase != Phase.Roll) return;
        if (_recorder != null)
        {
            _recorder.Write(GetViewport());
            if (_recorder.Frames >= _framesWanted) EndShot();
            return;
        }
        if (_stills.Count > 0 && _t >= _stills.Peek().T)
        {
            var (_, path) = _stills.Dequeue();
            var image = GetViewport().GetTexture().GetImage();
            image.SavePng(path);
            GD.Print($"[trailer] still {path}");
            // where each actor stands from the camera (a still's framing checked without guessing at the picture)
            var eye = _camera.GlobalTransform;
            foreach (var a in _actors)
            {
                if (a.Frame is not { } f) continue;
                var d = f.At - eye.Origin;
                GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"[trailer]   actor {a.Index} ({a.Spec.Ride}): {d.Dot(-eye.Basis.Z):F1} m ahead, {d.Dot(eye.Basis.X):F1} m right, {d.Dot(eye.Basis.Y):F1} m up"));
            }
        }
    }

    private void EndShot()
    {
        var shot = _shot!;
        if (_recorder != null)
        {
            int frames = _recorder.Frames;
            string path = _recorder.Path;
            bool broken = _recorder.Error != null;
            _recorder.Dispose();
            _recorder = null;
            GD.Print($"[trailer] shot {shot.Number}: wrote {path}, {frames} frames");
            if (broken) _failures++;
        }
        _song?.Stop();
        if (_tracks != null)
        {
            _tracks.Dispose();
            GD.Print($"[trailer] shot {shot.Number}: tracks in {_tracks.Path}");
            _tracks = null;
        }
        GD.Print($"[trailer] shot {shot.Number}: done");
        Enter(Phase.Next);
    }

    // --- real terrain only (#882) --------------------------------------------------------------

    private bool _terrainChecked;
    private double _terrainWait;
    private readonly bool _scouting = CmdArgs.Has("--trailer-scout");
    private static readonly bool AllowGenerated = CmdArgs.Has("--trailer-allow-generated");

    /// <summary>A run of film sets alone shows no ground: it films without real terrain (#3123).</summary>
    private bool OnlySets => _shots.All(s => s.Set != null);

    /// <summary>
    /// Before the first shot, once the terrain's manifest is in: how many real tiles this run has
    /// (none: the terrain drive is not there, and every shot would be the generated fill: the run
    /// stops), then every shot's ground (<see cref="FilmCoverage"/>): each tile within 5 km of a
    /// camera key's eye and of an actor's spot (8 km for an eye over 2,200 m) must be a real one,
    /// unless it is abroad (no swissALTI3D tile: nothing to build from), which is allowed and counted.
    /// A shot that is not is a failure of the run, its missing tiles listed and written to
    /// <c>test_output/trailer/&lt;film&gt;/missing_tiles.txt</c> for <c>MapSetup --tiles-file</c>.
    /// <c>--trailer-allow-generated</c> lets a deliberate test on generated or fixture ground pass.
    /// False while the manifest is not in yet.
    /// </summary>
    private bool CheckTerrain()
    {
        _terrainWait += GetProcessDeltaTime();
        if (Leaves != null) return CheckLeaves(Leaves);
        if (_chunks.Source == null && _terrainWait < 60) return false;
        _terrainChecked = true;
        int real = _chunks.AvailableTileCount;
        GD.Print($"[trailer] real tiles: {real} (chunks {CmdArgs.Value("--chunks") ?? TerrainPaths.FindChunkDir()})");
        if (_scouting) return true;
        if (real == 0 && !AllowGenerated && !OnlySets)
        {
            GD.PrintErr("[trailer] no real tiles: the terrain is not there (is its drive mounted? terrain_location.json, CHUNKS); "
                + "every shot would be the generated fill. --trailer-allow-generated to film it anyway");
            Enter(Phase.Finished);
            GD.Print("[trailer] RESULT: FAILED (no real terrain)");
            GetTree().Quit(3);
            return false;
        }
        var peaks = RenderPins.Manifest.Peaks;
        PrintFilmPins(FilmCoverage.Tiles(_shots.SelectMany(s => Needs(s, peaks))));
        var all = new SortedSet<(int, int)>();
        var abroad = new SortedSet<(int, int)>();
        // a tile with no Swiss survey (abroad) cannot be built: allowed, only counted
        var country = Country();
        Func<int, int, bool>? swiss = country == null ? null : (e, n) => country.Covered(new Terrain.Format.TileId(e, n));
        foreach (var shot in _shots)
        {
            var missing = FilmCoverage.Missing(Needs(shot, peaks), (e, n) => _chunks.AvailableTiles.Contains(new Terrain.Format.TileId(e, n)),
                swiss, out var outside);
            foreach (var t in outside) abroad.Add(t);
            if (missing.Count == 0) continue;
            foreach (var t in missing) all.Add(t);
            GD.PrintErr($"[trailer] shot {shot.Number}: {missing.Count} tile(s) round its cameras and actors are not real "
                + $"(the generated fill would show): {string.Join(" ", missing.Select(t => $"{t.E}-{t.N}"))}");
            if (!AllowGenerated) _failures++;
        }
        if (all.Count > 0)
        {
            string film = FilmName;
            string dir = ProjectSettings.GlobalizePath($"res://test_output/trailer/{film}");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "missing_tiles.txt");
            File.WriteAllText(file, FilmCoverage.TilesFile(all));
            GD.PrintErr($"[trailer] {all.Count} missing tile(s) in {file} (MapSetup --tiles-file)"
                + (AllowGenerated ? "; --trailer-allow-generated: filmed anyway" : ""));
        }
        else GD.Print("[trailer] every shot's ground is real");
        if (abroad.Count > 0) GD.Print($"[trailer] {abroad.Count} tile(s) in view are abroad (no Swiss survey): the generated fill shows there, allowed");
        return true;
    }

    /// <summary>
    /// Under <c>--frame earth</c>, the real ground is the leaf store's (#2294): the region folder of a film abroad
    /// (London, Ontario: <c>--leaves</c>) has no LV95 tiles. Null in the flat world.
    /// </summary>
    public Terrain.Leaves.LeafStore? Leaves { get; init; }

    /// <summary>
    /// The ground the shots stand on (#2294): under <c>--frame earth</c> the earth world's leaves, which the flat
    /// streamer's <see cref="ChunkManager.Ground"/> knows nothing of. Null in the flat world: the streamer's.
    /// </summary>
    public IWorldGround? WorldGround { get; init; }

    /// <summary>True once the earth world has nothing left to load (#2294); null in the flat world, which settles by its rings.</summary>
    public Func<bool>? GroundIdle { get; init; }

    /// <summary>What the earth world is still loading, for the timeout's warning; null in the flat world.</summary>
    public Func<string?>? GroundStatus { get; init; }

    internal IWorldGround Ground => WorldGround ?? _chunks.Ground;

    /// <summary>
    /// <see cref="CheckTerrain"/> on cube leaves (#2294): every leaf within <see cref="FilmCoverage.RegionRadius"/> of a
    /// shot's eyes and actors must be a built one (<see cref="FilmCoverage.MissingLeaves"/>); past it a region's
    /// generated fill may show on the horizon. No real leaf at all stops the run, as no real tile does.
    /// </summary>
    private bool CheckLeaves(Terrain.Leaves.LeafStore leaves)
    {
        _terrainChecked = true;
        GD.Print($"[trailer] real leaves: {leaves.Count} (leaves {CmdArgs.Value("--leaves") ?? "the chunk folder's _cube"})");
        if (_scouting) return true;
        if (leaves.Count == 0 && !AllowGenerated && !OnlySets)
        {
            GD.PrintErr("[trailer] no real leaves: every shot would be the generated fill (--leaves?). --trailer-allow-generated to film it anyway");
            Enter(Phase.Finished);
            GD.Print("[trailer] RESULT: FAILED (no real terrain)");
            GetTree().Quit(3);
            return false;
        }
        var none = new Dictionary<(int, int), float>();
        int bad = 0;
        foreach (var shot in _shots)
        {
            var missing = FilmCoverage.MissingLeaves(Needs(shot, none), leaves.Has, radius: FilmCoverage.RegionRadius);
            if (missing.Count == 0) continue;
            bad++;
            GD.PrintErr($"[trailer] shot {shot.Number}: {missing.Count} leaf(s) round its cameras and actors are not built "
                + $"(the generated fill would show), e.g. {string.Join(" ", missing.Take(4).Select(k => k.ToString()))}");
            if (!AllowGenerated) _failures++;
        }
        if (bad == 0) GD.Print("[trailer] every shot's ground is real leaves");
        return true;
    }

    /// <summary>The embedded Swiss country map (which tiles swissALTI3D covers), read once; null if unreadable.</summary>
    private static UnitSport.Map.CountryData? Country()
    {
        if (_countryTried) return _country;
        _countryTried = true;
        try { _country = UnitSport.Map.CountryData.LoadEmbedded(); }
        catch (System.Exception e) { GD.PrintErr($"[trailer] no country map, every missing tile counts as Swiss: {e.Message}"); }
        return _country;
    }
    private static UnitSport.Map.CountryData? _country;
    private static bool _countryTried;

    /// <summary>The points a shot needs real ground round: its world camera eyes and looks, its actors' spots, its craft, saucers and herds.</summary>
    private static IEnumerable<FilmCoverage.Need> Needs(Shot shot, Dictionary<(int, int), float> peaks)
    {
        // a set is far under the ground: its film shows no terrain
        if (shot.Set != null) yield break;
        FilmCoverage.Need At(Spot s, bool eye)
        {
            double alt = !s.Agl ? s.H
                : peaks.TryGetValue(((int)System.Math.Floor(s.E / 1000), (int)System.Math.Floor(s.N / 1000)), out float top) ? top + s.H : double.NaN;
            return new FilmCoverage.Need(s.E, s.N, alt, eye);
        }
        foreach (var k in shot.Keys)
        {
            if (k.Eye.World is { } eye) yield return At(eye, true);
            else if (k.Eye.Actor >= 0 && k.Eye.Actor < shot.Cast.Count) yield return At(shot.Cast[k.Eye.Actor].At, true);
        }
        foreach (var c in shot.Cast)
        {
            yield return At(c.At, false);
            if (c.Board is { } board) yield return At(board, false);
        }
        foreach (var c in shot.Craft) yield return At(c.At, false);
        foreach (var u in shot.Ufos) yield return At(u.At, false);
        foreach (var h in shot.Herds) yield return At(h.At, false);
    }

    // --- the film kit (#882) ------------------------------------------------------------------

    /// <summary>
    /// The occasions a shot asks for (<see cref="Shot.Occasion"/>): the calendar's back first, then
    /// every known one not asked for stopped and those asked for started, so nothing carries over from
    /// the shot before (Christmas's snow did, #881). Null leaves the calendar's.
    /// </summary>
    private void SetOccasions(string? wanted)
    {
        if (wanted == _occasion) return;
        RunCommand?.Invoke("/occasion auto");
        _occasion = wanted;
        if (wanted == null || Occasions.OccasionManager.Instance is not { } occasions) return;
        var ids = wanted == "none" ? new HashSet<string>()
            : wanted.Split(',', System.StringSplitOptions.RemoveEmptyEntries | System.StringSplitOptions.TrimEntries).ToHashSet();
        foreach (var e in occasions.Known)
            RunCommand?.Invoke(ids.Contains(e.Id) ? $"/occasion start {e.Id}" : $"/occasion stop {e.Id}");
    }

    /// <summary>A UFO prop at its spot (<see cref="Shot.Craft"/>), on the ground under it or above.</summary>
    private void BuildCraft(Craft craft)
    {
        var prop = new CraftProp(craft) { Name = $"Craft{_craft.Count}" };
        AddChild(prop);
        var at = _origin.ToWorld(craft.At.E, craft.At.N, 0);
        float ground = Ground.TryGetSurface(at, out float g) ? g : 0f;
        prop.Put(at, ground, WorldBearing(at, craft.Heading));
        _craft.Add(prop);
        _props.Add(prop);
    }

    /// <summary>The craft's beams that are on, as real ones (<see cref="Player.TractorBeams.Scripted"/>): what is under them rises.</summary>
    private void AddCraftBeams(List<Player.TractorBeams.Beam> beams)
    {
        foreach (var c in _craft)
            if (IsInstanceValid(c) && c.BeamApex is { } apex) beams.Add(new Player.TractorBeams.Beam(null, apex, Vector3.Zero));
    }

    /// <summary>The boards under the ramps walked down this shot, by ramp.</summary>
    private readonly Dictionary<RampOf, StaticBody3D> _ramps = new();

    /// <summary>
    /// The top of a landed saucer's open ramp (<see cref="Cast.DownRamp"/>), its board made solid
    /// the first time: feet, compass bearing down it, the saucer's body when it is an actor's. Null
    /// until the ramp is down.
    /// </summary>
    private (Vector3 Feet, float Bearing, PhysicsBody3D? Host)? RampTop(RampOf ramp)
    {
        Node3D frame;
        PhysicsBody3D? host = null;
        if (ramp.OfCraft)
        {
            if (ramp.Index < 0 || ramp.Index >= _craft.Count || !_craft[ramp.Index].RampDown) return null;
            frame = _craft[ramp.Index];
        }
        else
        {
            if (ramp.Index < 0 || ramp.Index >= _actors.Count || _actors[ramp.Index] is not { Ready: true, Body: { } body }
                || body.Saucer is not { } ufo || ufo.State.Ramp < 0.95f) return null;
            frame = body.Visual as Node3D ?? body;
            host = body;
        }
        if (!_ramps.TryGetValue(ramp, out var board) || !IsInstanceValid(board))
        {
            board = SaucerRamp.Board();
            frame.AddChild(board);
            _ramps[ramp] = board;
            if (host != null) board.AddCollisionExceptionWith(host);
        }
        var xf = frame.GlobalTransform;
        var down = xf.Basis * SaucerRamp.Down;
        return (xf * SaucerRamp.At(0.5f), Mathf.RadToDeg(Mathf.Atan2(down.X, -down.Z)), host);
    }

    /// <summary>The shot's item cues due by now (<see cref="Shot.ItemCues"/>), each once, from its actor's hand.</summary>
    private void PlayCues(Shot shot)
    {
        for (int i = 0; i < shot.ItemCues.Count; i++)
        {
            var cue = shot.ItemCues[i];
            if (_t < cue.T || !_cued.Add(i)) continue;
            if (cue.Actor < 0 || cue.Actor >= _actors.Count || _actors[cue.Actor].Body is not { } who || !IsInstanceValid(who)
                || Items.ItemEvents.Instance is not { } events)
            {
                GD.PrintErr($"[trailer] shot {shot.Number}: cue {i} ({cue.Kind}) has no actor {cue.Actor}");
                continue;
            }
            var ahead = (-who.GlobalBasis.Z with { Y = 0 }).Normalized();
            var at = cue.At is { } spot ? PlaceSpot(spot) ?? _origin.ToWorld(spot.E, spot.N, who.GlobalPosition.Y)
                : Items.ItemEvents.MuzzleOf(who, ahead) + Vector3.Up * cue.Up;
            // a fishing line keeps no direction (a remote angler's float stays where it landed)
            var dir = cue.Kind is Items.ItemEventKind.FishCast or Items.ItemEventKind.FishEnd ? Vector3.Zero : ahead;
            events.PlayAs(who, cue.Kind, at, dir, cue.Extra);
        }
    }

    /// <summary>Shows the shot's game screen <paramref name="index"/> over the frame (-1: none), under the captions.</summary>
    private void ShowScreen(int index)
    {
        if (index == _screenShown) return;
        _screenShown = index;
        if (_screenLayer != null && IsInstanceValid(_screenLayer)) _screenLayer.QueueFree();
        _screenLayer = null;
        if (index < 0 || _shot == null || index >= _shot.Screens.Count) return;
        var cue = _shot.Screens[index];
        Control? page = cue.Kind switch
        {
            GameScreen.Map => Ui.MapScreen.Create(),
            GameScreen.Landing => Ui.MapScreen.CreateLanding(cue.At is { } a ? (a.E, a.N) : (Core.SpawnPoint.DefaultLv95E, Core.SpawnPoint.DefaultLv95N), _ => { }),
            GameScreen.Png when cue.Png != null && File.Exists(cue.Png) => new TextureRect
            {
                Texture = ImageTexture.CreateFromImage(Image.LoadFromFile(cue.Png)),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            },
            _ => null,
        };
        if (page == null)
        {
            GD.PrintErr($"[trailer] shot {_shot.Number}: screen {index} ({cue.Kind}) could not be shown");
            return;
        }
        // its own layer, under the captions (120) and the bubbles; a dark backdrop, as behind the menus
        _screenLayer = new CanvasLayer { Name = "FilmScreen", Layer = 90 };
        var back = new ColorRect { Color = new Color(0.05f, 0.06f, 0.08f) };
        back.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _screenLayer.AddChild(back);
        page.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _screenLayer.AddChild(page);
        AddChild(_screenLayer);
        if (page is Ui.Screen screen) screen.OnShown();
    }

    // --- reproducible renders (#924) ----------------------------------------------------------

    /// <summary>
    /// Pins the seeds of <paramref name="shot"/> (<see cref="RunSeeds"/>): at its start (<c>""</c>) and
    /// at its actors' go (<c>"/go"</c>), each from (film, shot) only, and Godot's own generator with them
    /// (<c>GD.Randf</c>: the occasions' creatures, droppings). Not with <c>--trailer-unpinned</c>.
    /// </summary>
    private static void Pin(Shot shot, string phase)
    {
        if (Unpinned) return;
        RunSeeds.Begin($"{FilmName}/{shot.Number}{phase}");
        GD.Seed((ulong)(uint)RunSeeds.Of("gd"));
    }

    /// <summary>
    /// A particle system that enters the tree while a shot is pinned draws from a fixed seed: its
    /// parent's and its own name (the numbers of an engine-made name dropped), so the same smoke
    /// column puffs the same way every render, whatever order the tiles brought their own in.
    /// </summary>
    private static void SeedParticles(Node node)
    {
        static string Stable(string name) => name.StartsWith('@') ? name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '@') : name;
        uint seed = (uint)RunSeeds.Of($"particles/{Stable(node.GetParent()?.Name ?? "")}/{Stable(node.Name)}");
        if (node is GpuParticles3D gpu) { gpu.UseFixedSeed = true; gpu.Seed = seed; }
        else if (node is CpuParticles3D cpu) { cpu.UseFixedSeed = true; cpu.Seed = seed; }
    }

    private bool _filmPinned;

    /// <summary>
    /// What the whole run is made with, as <c>[trailer] pin:</c> lines (once, after the terrain check):
    /// <c>tools/trailer.sh</c> copies them into the version's <c>version.txt</c>.
    /// </summary>
    private void PrintFilmPins(SortedSet<(int, int)> tiles)
    {
        if (_filmPinned) return;
        _filmPinned = true;
        var m = RenderPins.Manifest;
        string fp = RenderPins.Fingerprint(tiles, out int unhashed);
        var machine = RenderPins.Machine();
        void Pin(string key, string value) => GD.Print($"[trailer] pin: {key}: {value}");
        Pin("commit", RenderPins.Commit);
        Pin("godot", machine["godot"]!.ToString());
        Pin("gpu", $"{machine["adapter"]} ({machine["vendor"]}, {machine["renderer"]}, {machine["api"]})");
        Pin("os", $"{machine["os"]}, {machine["cpu"]}");
        Pin("terrain", $"{fp} ({tiles.Count} tiles round the shots, {unhashed} without a hash; manifest v{m.Version} {m.Algorithm ?? "unhashed"}, {m.Dir})");
        if (m.Shared != null) Pin("terrain shared", string.Join(" ", m.Shared.Select(kv => $"{kv.Key}={kv.Value}")));
        Pin("date", $"{Core.Calendar.Today:yyyy-MM-dd} ({(Core.Calendar.Pinned != null ? "pinned" : "the real date: --trailer-unpinned")})");
        Pin("occasions", string.Join(" ", _shots.Select(s => $"{s.Number}={s.Occasion ?? "calendar"}")));
        Pin("styles", string.Join(" ", _shots.Select(s => s.Style).Distinct()));
        string? song = CmdArgs.Value("--trailer-song");
        Pin("song", song == null ? "none given" : $"{Path.GetFileName(song)} sha256 {RenderPins.Sha256(song) ?? "missing"}");
        var s = GameSettings.Current;
        Pin("settings", string.Create(CultureInfo.InvariantCulture,
            $"rings {s.RenderDistanceRings}, detail {s.Detail}, horizon {s.HorizonKm} km, fog {s.Fog}, generated fill {s.GeneratedFill}, traffic {s.TrafficCars}, vsync {s.VSync}"));
        Pin("user", OS.GetUserDataDir());
        Pin("seeds", Unpinned ? "unpinned (--trailer-unpinned)" : $"per shot: {FilmName}/<shot>, then {FilmName}/<shot>/go");
    }

    /// <summary>
    /// <c>shotNN.pins.json</c> beside the shot's film (or stills, or track dump) as it starts rolling:
    /// everything the shot was made with, its own terrain fingerprint included.
    /// </summary>
    private void WritePins(Shot shot)
    {
        string? dir = _recordDir ?? _stillsDir ?? _tracksDir;
        if (dir == null) return;
        try
        {
            Directory.CreateDirectory(dir);
            var tiles = FilmCoverage.Tiles(Needs(shot, RenderPins.Manifest.Peaks));
            string fp = RenderPins.Fingerprint(tiles, out int unhashed);
            var pins = new System.Text.Json.Nodes.JsonObject
            {
                ["film"] = FilmName,
                ["shot"] = shot.Number,
                ["name"] = shot.Name,
                ["commit"] = RenderPins.Commit,
                ["machine"] = RenderPins.Machine(),
                ["terrain"] = new System.Text.Json.Nodes.JsonObject
                {
                    ["fingerprint"] = fp,
                    ["tiles"] = tiles.Count,
                    ["unhashed"] = unhashed,
                    ["manifestVersion"] = RenderPins.Manifest.Version,
                    ["chunks"] = RenderPins.Manifest.Dir,
                },
                ["date"] = Core.Calendar.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["datePinned"] = Core.Calendar.Pinned != null,
                ["occasion"] = shot.Occasion ?? "calendar",
                ["occasionsRunning"] = new System.Text.Json.Nodes.JsonArray((Occasions.OccasionManager.Instance?.Active ?? [])
                    .Select(a => (System.Text.Json.Nodes.JsonNode?)a.Id).ToArray()),
                ["style"] = shot.Style,
                ["hour"] = shot.Hour,
                ["sea"] = shot.Sea ?? Shot.CalmSea,
                ["fps"] = _fps,
                ["frames"] = _framesWanted,
                ["size"] = $"{_size.X}x{_size.Y}",
                ["song"] = RenderPins.Sha256(CmdArgs.Value("--trailer-song")),
                ["seeds"] = Unpinned ? null : $"{FilmName}/{shot.Number}/go",
                ["user"] = OS.GetUserDataDir(),
                ["settings"] = RenderPins.Settings(),
            };
            File.WriteAllText(Path.Combine(dir, $"{shot.FileStem}.pins.json"), pins.ToJsonString(RenderPins.Json));
        }
        catch (System.Exception e)
        {
            GD.PrintErr($"[trailer] shot {shot.Number}: pins not written: {e.Message}");
        }
    }

    /// <summary>
    /// This frame into the track dump, at film time <paramref name="t"/> (negative in the pre-roll): the
    /// camera, every actor, prop, craft, staged cow and saucer, and the vehicles near.
    /// </summary>
    private void DumpTracks(double t)
    {
        var dump = _tracks!;
        int frame = (int)System.Math.Round(t * _fps);
        void Row(string id, string kind, Vector3 at, Basis basis, float speed, string pose, string ride, bool beam)
        {
            var g = _origin.ToGlobal(at);
            var fwd = -basis.Z;
            double yaw = Mathf.RadToDeg(Mathf.Atan2(fwd.X, -fwd.Z));
            dump.Row(frame, t, id, kind, g.Lv95.E, g.Lv95.N, g.Alt, yaw, speed, pose, ride, beam);
        }
        Row("camera", "camera", _camera.GlobalPosition, _camera.GlobalBasis, 0f, "-", "-", false);
        for (int i = 0; i < _actors.Count; i++)
        {
            if (_actors[i].Body is not { } b || !IsInstanceValid(b)) continue;
            var v = b.IsFlying ? b.Flight.Velocity : b.Ride == RideKind.OnFoot ? b.Velocity : b.WorldVelocity;
            string pose = b.Ragdolled ? "ragdoll" : b.IsSwimming ? "swim" : b.IsFlying ? "fly" : $"p{b.PoseKind}";
            if (b.FightPose != 0) pose += $"f{b.FightPose}";
            bool beam = (b.Saucer?.State.Beam ?? false) || b.InBeam;
            Row($"a{i}", "actor", b.GlobalPosition, b.GlobalBasis, v.Length(), pose, b.Ride.ToString(), beam);
            if (b.Ragdolled && b.RagdollPelvis is { } pelvis) Row($"a{i}.pelvis", "ragdoll", pelvis, b.GlobalBasis, 0f, "ragdoll", "-", false);
        }
        for (int k = 0; k < _props.Count; k++)
        {
            if (_props[k] is not { } p || !IsInstanceValid(p) || p is BeamableProp or Light3D or BattleRoyale.ZoneWall || p == _set) continue;
            float speed = p is RigidBody3D rb ? rb.LinearVelocity.Length() : p is Vehicles.VehicleBody vb ? vb.Velocity.Length() : 0f;
            Row($"p{k}", p.GetType().Name, p.GlobalPosition, p.GlobalBasis, speed, "-", "-", p is CraftProp c && c.BeamApex != null);
        }
        if (Vehicles.VehicleManager.Instance is { } vehicles)
            foreach (var child in vehicles.GetChildren())
                if (child is Vehicles.VehicleBody vb && !_props.Contains(vb) && vb.GlobalPosition.DistanceSquaredTo(_camera.GlobalPosition) < 600f * 600f)
                    Row($"v:{vb.Name}", "vehicle", vb.GlobalPosition, vb.GlobalBasis, vb.Velocity.Length(), "-", "-", false);
        if (Farming.Herds.Instance is { } herds)
            for (int k = 0; k < _stagedHerds.Count; k++)
            {
                int c = 0;
                foreach (var (e, n, alt, yaw) in herds.StagedCows(_stagedHerds[k]))
                {
                    // a cow on its ground has no altitude of its own (its ground's); one with one is beamed or set down by a beam
                    bool moved = !float.IsNaN(alt);
                    float y = moved ? alt : Ground.TryGetSurface(_origin.ToWorld(e, n, 0), out float g) ? g : 0f;
                    dump.Row(frame, t, $"h{k}.{c++}", "cow", e, n, y, Mathf.RadToDeg(yaw), 0, "-", "-", moved);
                }
            }
        if (Occasions.UfoSightings.Instance is { } sightings && _shot is { } shot)
            for (int k = 0; k < _stagedUfos.Count && k < shot.Ufos.Count; k++)
                for (int c = 0; c < System.Math.Max(1, shot.Ufos[k].Count); c++)
                    if (sightings.GetNodeOrNull<Node3D>($"Sighting{_stagedUfos[k]}_{c}") is { } rig)
                        Row($"u{k}.{c}", "saucer", rig.GlobalPosition, rig.GlobalBasis, 0f, "-", "-", false);
    }

    // --- the game's own layers off the picture ------------------------------------------------

    /// <summary>Every CanvasLayer but the captions hidden: walked once, then followed through NodeAdded.</summary>
    private void HideHud()
    {
        if (_hud == null)
        {
            _hud = new List<CanvasLayer>();
            foreach (var node in GetTree().Root.FindChildren("*", "CanvasLayer", true, false))
                if (node is CanvasLayer layer && layer != _captions && layer != _screenLayer) _hud.Add(layer);
            GetTree().NodeAdded += OnNodeAdded;
        }
        _hud.RemoveAll(l => !IsInstanceValid(l));
        foreach (var layer in _hud) layer.Visible = false;
    }

    private void OnNodeAdded(Node node)
    {
        if (node is CanvasLayer layer && layer != _captions && layer != _screenLayer && !IsAncestorOf(layer)) _hud!.Add(layer);
        else if (RunSeeds.Pinned && node is GpuParticles3D or CpuParticles3D) SeedParticles(node);
    }
}
