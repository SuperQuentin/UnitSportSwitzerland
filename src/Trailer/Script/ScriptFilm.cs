using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using UnitSport.Avatar;
using UnitSport.Avatar.Face;
using UnitSport.Cinema;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Terrain.Format;
using Key = UnitSport.Cinema.Key;
using Environment = System.Environment;

namespace UnitSport.Trailer;

/// <summary>
/// The film of a script (<see cref="FilmScript"/>, <c>--trailer-script file</c>, #3571, docs/notes/trailer/film-scripts.md):
/// its scenes laid as the explainers' beats (<see cref="Explainer.Lay"/>), in the Workshop or at a real place. Also what a
/// script may use (<see cref="Catalogue"/>) and <c>--trailer-script-check file</c>, which prints its problems as JSON.
/// </summary>
public static class ScriptFilm
{
    private static FilmCatalogue? _catalogue;
    private static IReadOnlyList<Shot>? _shots;

    /// <summary>The script this run films, null: none.</summary>
    public static FilmScript? Loaded { get; private set; }

    public static IReadOnlyList<Shot> Shots => _shots ??= Build(Loaded!,
        CmdArgs.Value("--trailer-voice") is { } dir ? VoiceTrack.Load(dir) : null);

    /// <summary>The faces, gestures, props and places a script may name.</summary>
    public static FilmCatalogue Catalogue => _catalogue ??= new FilmCatalogue(
        Enum.GetNames<FaceExpression>(),
        Enumerable.Range(0, HumanMeshBuilder.EmoteCount).Select(HumanMeshBuilder.EmoteName).ToList(),
        ScriptProps.Catalogue,
        Places());

    private static PlaceIndex? Places()
    {
        try
        {
            var index = PlaceIndex.Gather(TerrainPaths.FindChunkDir(), TerrainPaths.FindRegionDirs(), out _);
            return index is { Places.Count: > 0 } ? index : null;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            GD.PrintErr($"[script] no place index: {e.Message}");
            return null;
        }
    }

    /// <summary>A script file read and checked.</summary>
    public static (FilmScript? Film, IReadOnlyList<ScriptProblem> Problems) Read(string path)
    {
        try
        {
            if (new FileInfo(path).Length > FilmScript.MaxBytes)
                return (null, [new ScriptProblem("script", $"larger than {FilmScript.MaxBytes} bytes")]);
            return FilmScript.Read(File.ReadAllText(path), Catalogue);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return (null, [new ScriptProblem("script", $"cannot be read: {e.Message}")]);
        }
    }

    /// <summary>The problems as JSON: <c>{"ok":false,"name":null,"problems":[{"where","message"}]}</c>.</summary>
    public static string Report(FilmScript? film, IReadOnlyList<ScriptProblem> problems) => JsonSerializer.Serialize(new
    {
        ok = film != null,
        name = film?.Name,
        problems = problems.Select(p => new { where = p.Where, message = p.Message }),
    });

    /// <summary>
    /// The script of the command line, before any world is built: loads <c>--trailer-script</c>, or only checks
    /// <c>--trailer-script-check</c>. Returns the exit code when the run ends here.
    /// </summary>
    public static int? FromCommandLine()
    {
        if (CmdArgs.Value("--trailer-script-check") is { } check)
        {
            var (checkedFilm, found) = Read(check);
            GD.Print(Report(checkedFilm, found));
            GD.Print($"[script] RESULT: {(checkedFilm != null ? "ok" : "FAILED")}");
            return checkedFilm != null ? 0 : 1;
        }
        if (CmdArgs.Value("--trailer-script") is not { } path) return null;
        var (film, problems) = Read(path);
        if (film == null)
        {
            foreach (var p in problems) GD.PrintErr($"[script] {p}");
            GD.Print($"[script] RESULT: FAILED ({problems.Count} problems in the script)");
            return 1;
        }
        Use(film);
        return null;
    }

    /// <summary>Films <paramref name="film"/> from here on.</summary>
    public static void Use(FilmScript film) => (Loaded, _shots) = (film, null);

    /// <summary>The script's shots, its lengths from the recordings in <paramref name="voice"/>.</summary>
    public static IReadOnlyList<Shot> Build(FilmScript film, VoiceTrack? voice) => Explainer.Lay(
        film.Scenes.Select(scene => new Beat(scene.Name, scene.Say.ToArray(), lines => Stage(scene, lines), scene.Hold)).ToList(), voice);

    // ---- a scene ---------------------------------------------------------------------------------

    private static Staging Stage(ScriptScene scene, IReadOnlyList<TimedLine> lines)
    {
        var moods = scene.Host.Select(h => (T: h.On.At(lines), Face: Enum.Parse<FaceExpression>(h.Face), Emote: h.Gesture)).ToList();
        if (moods.Count == 0 || moods[0].T > 0.01) moods.Insert(0, (0, FaceExpression.Happy, null));
        var views = scene.Views.Count > 0 ? scene.Views : [new ScriptView(0, scene.Where != null ? "medium" : Default(scene), scene.Where != null ? 0.4 : 0.2)];
        var takes = views.Select(view => new Take(view.Sentence, slate =>
            scene.Where is { } where ? Outdoors(scene, lines, view, where, slate) : Studio(scene, lines, view, slate))).ToArray();
        return new(moods.ToArray(), takes, scene.Sounds.Select(s => (s.On.At(lines), s.Name)).ToArray());
    }

    private static bool OnTable(string slot) => slot.StartsWith("table", StringComparison.Ordinal);

    private static bool UsesTable(ScriptScene scene) =>
        scene.Props.Any(p => OnTable(p.At) || (p.To != null && OnTable(p.To))) || scene.Flows.Any(f => OnTable(f.From) || OnTable(f.To));

    private static string Default(ScriptScene scene) => UsesTable(scene) ? "near" : scene.Board.Count > 0 ? "board" : "close";

    // ---- the Workshop ----------------------------------------------------------------------------

    private static Vector3 StudioSlot(string slot) => slot switch
    {
        "table-left" => WorkshopSet.Table + new Vector3(-0.45f, 0f, 0.05f),
        "table-centre" => WorkshopSet.Table + new Vector3(-0.08f, 0f, 0.12f),
        "table-right" => WorkshopSet.Table + new Vector3(0.34f, 0f, 0.15f),
        "table-front" => WorkshopSet.Table + new Vector3(-0.05f, 0f, 0.5f),
        "table-above" => WorkshopSet.Table + new Vector3(-0.4f, 0.72f, 0f),
        "floor-left" => new Vector3(-1.05f, 0f, 0.35f),
        "floor-right" => new Vector3(1.15f, 0f, 0.2f),
        _ => new Vector3(-1.15f, 0f, -1.85f),   // board-left
    };

    private static Shot Studio(ScriptScene scene, IReadOnlyList<TimedLine> lines, ScriptView view, Slate slate)
    {
        bool table = UsesTable(scene);
        var host = view.Camera switch
        {
            "board" => new Vector3(0.66f, 0f, -0.6f),
            _ when table => new Vector3(0.5f, 0f, -0.45f),
            _ => WorkshopSet.Mark,
        };
        var camera = view.Camera switch
        {
            "table" => SolarScript.OnTable,
            "near" => SolarScript.Near,
            "board" => SolarScript.AtBoard,
            "wide" => SolarScript.Recap,
            _ => WorkshopSet.Close with
            {
                Eye = WorkshopSet.Close.Eye + host - WorkshopSet.Mark,
                Look = WorkshopSet.Close.Look + host - WorkshopSet.Mark,
            },
        };
        // table cameras crop the board's top and the host covers its right: the lettering left of the middle, low
        bool whole = view.Camera is "board" or "wide";
        var area = whole ? new Rect2(150, 170, 1000, 560) : new Rect2(60, 370, 760, 400);
        double from = slate.From;
        Node3D Set()
        {
            Action<double>? show = null;
            var board = scene.Board.Count > 0 ? ScriptBoards.Make(scene.Board, lines, area, out show) : null;
            var root = WorkshopSet.Build(scene.Night, table, null, board, nightLight: 0.5f);
            var move = Things(root, scene, lines, StudioSlot, outdoors: false);
            root.AddChild(SetDriver.Of(t =>
            {
                show?.Invoke(t + from);
                move(t + from);
            }));
            return root;
        }
        return Explainer.Shot(slate.Song, slate.Number, slate.Name, slate.FromBar, slate.Bars, camera, (float)view.Push,
            Explainer.Host(host, slate.Cues) with { Lines = slate.Lines }, slate.Captions, Set);
    }

    // ---- outdoors --------------------------------------------------------------------------------

    /// <summary>A slot beside the host: x to the right of the picture, y above the ground, z toward the camera.</summary>
    private static Vector3 OutdoorSlot(string slot) => slot switch
    {
        "left" => new(-0.95f, 0f, 0f),
        "right" => new(0.95f, 0f, 0f),
        "front-left" => new(-0.65f, 0f, 0.4f),
        "front-right" => new(0.65f, 0f, 0.4f),
        "back-left" => new(-1.6f, 0f, -1.8f),
        "back-right" => new(1.6f, 0f, -1.8f),
        "above-left" => new(-0.9f, 2.05f, 0f),
        _ => new(0.9f, 2.05f, 0f),   // above-right
    };

    private static Shot Outdoors(ScriptScene scene, IReadOnlyList<TimedLine> lines, ScriptView view, ScriptWhere where, Slate slate)
    {
        var spot = new Spot(where.East, where.North);
        float heading = (float)where.Heading;
        double from = slate.From;
        var parked = scene.Props.Where(p => ScriptProps.VehicleOf(p.Prop) != RideKind.OnFoot).Select(p =>
        {
            // twice as far as a small thing in the same slot: a car is 4 m long
            var offset = OutdoorSlot(p.At) * 2.2f;
            var at = spot.TowardTrue(heading - 90f, offset.X).TowardTrue(heading, offset.Z);
            return new Prop(at, heading + 90f + (float)p.Turn, Vector3.One, Colors.White) { Vehicle = ScriptProps.VehicleOf(p.Prop) };
        }).ToList();
        Node3D Scenery(Func<Vector3, float> ground)
        {
            var root = new Node3D { Name = "ScriptScenery" };
            Action<double>? draw = null;
            if (scene.Board.Count > 0)
            {
                var board = ScriptBoards.Make(scene.Board, lines, new Rect2(150, 170, 1000, 560), out draw);
                var at = new Vector3(-0.3f, 0f, -1.5f);
                // at the host's height, or higher up a slope: never sunk out of sight over an edge
                var stand = new Node3D { Position = at with { Y = Mathf.Max(0f, ground(at)) }, Scale = Vector3.One * 0.72f };
                root.AddChild(stand);
                Easel(stand, board);
            }
            var move = Things(root, scene, lines, slot => OutdoorSlot(slot) with { Y = OutdoorSlot(slot).Y + ground(OutdoorSlot(slot)) }, outdoors: true);
            root.AddChild(SetDriver.Of(t =>
            {
                draw?.Invoke(t + from);
                move(t + from);
            }));
            return root;
        }
        double length = slate.Song.Bar(slate.FromBar + slate.Bars) - slate.Song.Bar(slate.FromBar);
        return new Shot
        {
            Number = slate.Number,
            Name = slate.Name,
            FromBar = slate.FromBar,
            Bars = slate.Bars,
            Song = slate.Song,
            Hour = (float)where.Hour,
            Weather = where.Weather,
            Style = "cartoon",
            TrueNorth = true,
            Cast = [Explainer.Host(default, slate.Cues) with { InSet = null, At = spot, Heading = heading, Lines = slate.Lines }],
            Props = parked,
            Keys = Camera(view, length),
            Captions = slate.Captions,
            Scenery = Scenery,
            SceneryAt = spot,
            SceneryBearing = heading,
            CheckSight = true,
        };
    }

    /// <summary>The outdoor cameras, round the host: <c>push</c> metres toward it over the shot.</summary>
    private static List<Key> Camera(ScriptView view, double length)
    {
        const float lens = 29.7f;   // 44 degrees high
        // the eye at an angle round the host (0: in front), a distance and a height, less the push already made
        Key At(double t, float degrees, float distance, float height, float look)
        {
            float d = distance - (float)(view.Push * t / Math.Max(length, 0.01)), a = Mathf.DegToRad(degrees);
            return new Key(t, Pt.On(0, -d * Mathf.Sin(a), height, -d * Mathf.Cos(a)), Pt.On(0, 0f, look, 0f), lens);
        }
        return view.Camera switch
        {
            "close" => [At(0, 0, 2.7f, 1.65f, 1.35f), At(length, 0, 2.7f, 1.65f, 1.35f)],
            "wide" => [At(0, 12, 11f, 2.6f, 1.5f), At(length, 12, 11f, 2.6f, 1.5f)],
            "orbit" => [At(0, -22, 6f, 1.8f, 1.25f), At(length / 2, 0, 6f, 1.8f, 1.25f), At(length, 22, 6f, 1.8f, 1.25f)],
            "rise" => [At(0, 0, 5.5f, 1.4f, 1.25f), At(length, 0, 9f, 5f, 1.25f)],
            _ => [At(0, 0, 5.6f, 1.75f, 1.25f), At(length, 0, 5.6f, 1.75f, 1.25f)],   // medium
        };
    }

    [Showcase("Trailer", "Script board easel")]
    private static Node3D EaselShowcase()
    {
        var root = new Node3D();
        Easel(root, ScriptBoards.Make([], [], default, out _));
        return root;
    }

    /// <summary>The Workshop's board out in the world, on two legs.</summary>
    private static void Easel(Node3D root, Control drawing)
    {
        // high enough for its drawing to clear the host's head
        const float middle = 3.6f;
        var s = new MeshScratch();
        foreach (float x in new[] { -1.15f, 1.15f })
            s.Box(new Vector3(x, (middle - 3.5f) * 0.5f, -0.06f), new Vector3(0.09f, middle + 2.5f, 0.09f), new Color("8a6a42"));   // down past a drop
        s.Box(new Vector3(0, middle, -0.04f), new Vector3(2.74f, 1.84f, 0.05f), new Color("23282c"));
        s.Box(new Vector3(0, middle - 0.94f, 0.02f), new Vector3(2.74f, 0.05f, 0.12f), new Color("d9ad76"));
        root.AddChild(new MeshInstance3D
        {
            Mesh = s.Build(),
            MaterialOverride = HumanMeshBuilder.Material(),
            Rotation = new Vector3(0, Mathf.Pi, 0),   // MeshScratch bakes a half turn
        });
        WorkshopSet.AddBoard(root, drawing, new Vector3(0, middle, 0));
    }

    // ---- props and flows -------------------------------------------------------------------------

    /// <summary>Stands the scene's props and flows under <paramref name="root"/> and returns how they move on the beat's clock.</summary>
    private static Action<double> Things(Node3D root, ScriptScene scene, IReadOnlyList<TimedLine> lines, Func<string, Vector3> slot, bool outdoors)
    {
        var moves = new List<Action<double>>();
        foreach (var p in scene.Props)
        {
            if (ScriptProps.VehicleOf(p.Prop) != RideKind.OnFoot) continue;
            var node = ScriptProps.Make(p.Prop);
            root.AddChild(node);
            Vector3 home = slot(p.At), away = p.To != null ? slot(p.To) : home;
            double enter = p.Enter?.At(lines) ?? -1, leave = p.Leave?.At(lines) ?? double.MaxValue, move = p.Move?.At(lines) ?? Math.Max(0, enter + 0.4);
            float turn = Mathf.DegToRad((float)p.Turn), scale = (float)p.Scale;
            string motion = p.Motion;
            moves.Add(t =>
            {
                float size = (enter < 0 ? 1f : SolarScript.Pop(t, enter)) * (1f - SolarScript.Ramp(t, leave, 0.25)) * scale;
                node.Visible = size > 0.001f;
                if (!node.Visible) return;
                var at = home;
                float yaw = turn;
                switch (motion)
                {
                    case "spin": yaw += (float)t * 1.6f; break;
                    case "bob": at.Y += 0.04f + 0.04f * Mathf.Sin((float)t * 3.2f); break;
                    case "pulse": size *= 1f + 0.09f * Mathf.Sin((float)t * 5.5f); break;
                    case "slide":
                        float k = SolarScript.Ramp(t, move, 0.8);
                        at = home.Lerp(away, k * k * (3f - 2f * k)) + new Vector3(0, 0.22f * Mathf.Sin(k * Mathf.Pi), 0);
                        break;
                }
                node.Position = at;
                node.Rotation = new Vector3(0, yaw, 0);
                node.Scale = Vector3.One * size;
            });
        }
        foreach (var f in scene.Flows) moves.Add(Flow(root, f, lines, slot, outdoors ? 2f : 1f));
        return t => moves.ForEach(m => m(t));
    }

    /// <summary>Beads along an arc from one slot to another, from the flow's cue to its end.</summary>
    private static Action<double> Flow(Node3D root, ScriptFlow flow, IReadOnlyList<TimedLine> lines, Func<string, Vector3> slot, float size)
    {
        var colour = flow.Colour switch { "green" => Explainer.Stored, "grid" => Explainer.GridBlue, _ => Explainer.Amber };
        var mesh = new SphereMesh
        {
            Radius = 0.024f * size,
            Height = 0.048f * size,
            RadialSegments = 10,
            Rings = 5,
            Material = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = colour },
        };
        // from the middle of a small thing on that slot
        Vector3 a = slot(flow.From) + new Vector3(0, 0.25f, 0), b = slot(flow.To) + new Vector3(0, 0.25f, 0);
        var beads = Enumerable.Range(0, 7).Select(_ => new MeshInstance3D { Mesh = mesh }).ToArray();
        foreach (var bead in beads) root.AddChild(bead);
        double on = flow.On?.At(lines) ?? 0, off = flow.Off?.At(lines) ?? double.MaxValue;
        return t =>
        {
            for (int i = 0; i < beads.Length; i++)
            {
                double way = (t - on) * 0.9 - i / (double)beads.Length;
                float k = (float)(way - Math.Floor(way));
                beads[i].Visible = t >= on && t < off && way >= 0;
                beads[i].Position = a.Lerp(b, k) + new Vector3(0, 0.28f * size * Mathf.Sin(k * Mathf.Pi), 0);
            }
        };
    }
}
