using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using UnitSport.Playtest;

namespace UnitSport.Trailer.Studio;

// Plain C#, no Godot: linked into the unit tests (StudioTests). The film studio's MCP tools (#3571). No tool approves:
// that is the panel's button, and render takes only the bytes it approved.

/// <summary>What the studio was started with: none of it comes from a client.</summary>
public sealed record StudioConfig
{
    /// <summary>The checkout, whose tools/trailer.sh is run and whose test_output holds the scripts and stills.</summary>
    public required string Root { get; init; }
    /// <summary>Where the versions of the films go (TRAILERS).</summary>
    public required string Films { get; init; }
    public required string Chunks { get; init; }
    public string? Leaves { get; init; }
    public string? Bash { get; init; }
    public required string Godot { get; init; }
    /// <summary>The Earth's leaves are there, so an outdoor scene has ground to stand on.</summary>
    public bool OutdoorGround { get; init; }
}

/// <summary>A page of the stills' contact sheet.</summary>
public sealed record SheetPage(byte[] Png, string Caption, int Pages);

public sealed class StudioService(StudioConfig config, FilmCatalogue catalogue, JobRunner jobs, Func<string, int, SheetPage?> sheet)
{
    public const string Instructions =
        "The film studio of UnitSportSwitzerland: write a short explainer film as a script, check it, look at stills, and have " +
        "it filmed. Call guide first. Filming needs the person at the PC to approve that exact script in the game window; no tool can approve.";

    public StudioConfig Config { get; } = config;
    public ScriptStore Scripts { get; } = new(Path.Combine(config.Root, "test_output", "studio", "scripts"));
    public Approvals Approvals { get; } = new();
    public JobRunner Jobs { get; } = jobs;

    /// <summary>The script version the stills on disk show, by film name: this run's stills jobs only.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _stills = new();

    public string StillsDir(string name) => Path.Combine(Config.Root, "test_output", "trailer", name, "stills");

    public bool HasStillsOf(string name, string hash) => _stills.GetValueOrDefault(name) == hash;

    public bool HasVoice(string name) => File.Exists(Path.Combine(Config.Films, name, "voice", "manifest.json"));

    /// <summary>The finished films of the studio's scripts: name, version folder, its trailer.mp4.</summary>
    public IReadOnlyList<(string Name, int Version, string Path)> Films() => Scripts.Names()
        .SelectMany(name => Versions(name).Select(v => (name, v.Version, v.Path))).ToList();

    private IEnumerable<(int Version, string Path)> Versions(string name)
    {
        string dir = Path.Combine(Config.Films, name);
        if (!Directory.Exists(dir)) return [];
        return Directory.EnumerateDirectories(dir, "v*")
            .Select(d => (Version: int.TryParse(Path.GetFileName(d)[1..], NumberStyles.None, CultureInfo.InvariantCulture, out int v) ? v : -1,
                Path: Path.Combine(d, "trailer.mp4")))
            .Where(v => v.Version > 0 && File.Exists(v.Path)).OrderBy(v => v.Version);
    }

    // ---- the tools ---------------------------------------------------------------------------------

    public IReadOnlyList<McpTool> Tools() =>
    [
        Tool("guide", "How to make a good short here: the workflow, the script's format, the style rules, the limits, outdoor advice. Read it first.",
            Schema(), _ => McpToolResult.Text(File.ReadAllText(Path.Combine(Config.Root, "docs", "trailer", "studio-guide.md")))),
        Tool("list_catalogue", "Everything a script may name: faces, gestures, props (with description and size), cameras, slots, board drawings, sounds and limits.",
            Schema(), _ => Json(Catalogue())),
        Tool("find_place", "Finds a Swiss place by name and gives its LV95 coordinates, for a scene's \"where\".",
            Schema((["query"]), ("query", Text(60, "Part of a place's name, e.g. \"zerm\"")), ("limit", Whole(1, 10, "How many (default 6)"))), FindPlace),
        Tool("save_script", "Checks a script and saves it under its \"name\" only when it has no problem; else returns every problem. Returns the saved version's hash.",
            Schema((["script"]), ("script", new JsonObject
            {
                ["type"] = new JsonArray("object", "string"),
                ["maxLength"] = FilmScript.MaxBytes,
                ["description"] = "The film script (see guide), as a JSON object or its text",
            })), Save),
        Tool("check_script", "Checks a saved script again and says its length, shots, whether it needs the map, and its approval.",
            Schema(["name"], Name), a => With(a, (name, bytes, film) => Json(Summary(name, bytes, film)))),
        Tool("read_script", "The text of a saved script.",
            Schema(["name"], Name), a => Read(a) is var (_, bytes) && bytes != null
                ? McpToolResult.Text(Encoding.UTF8.GetString(bytes)) : NoScript()),
        Tool("list_scripts", "The saved scripts.", Schema(), _ => Json(new JsonObject
        {
            ["scripts"] = new JsonArray(Scripts.Names().Select(n => (JsonNode)n).ToArray()),
        })),
        Tool("record_voice", "Records the script's spoken lines with the game's voice (a job, a few minutes). Needs no approval. Do it before stills and render: timing and lips follow the recording.",
            Schema(["name"], Name), a => With(a, (name, bytes, _) => Start("voice", name, bytes, null))),
        Tool("make_stills", "Films the first, middle and last frame of the shots as pictures (a job, minutes). Needs no approval. All shots unless scenes or shots are given.",
            Schema((["name"]), Name, ("scenes", Numbers(0, FilmScript.MaxScenes - 1, "Scene indices from 0")),
                ("shots", Numbers(1, FilmScript.MaxScenes * FilmScript.MaxSentences, "Shot numbers from 1 (check_script lists them by scene)"))), Stills),
        Tool("see_stills", "The stills as a contact sheet image: one row a shot (first, middle, last frame). Paged.",
            Schema((["name"]), Name, ("page", Whole(1, 100, "Page from 1"))), See),
        Tool("request_approval", "Shows this exact saved script (lines, places, sources, stills) to the person in the game window, with Approve and Reject. Returns at once; poll job_status for the answer. One request waits at a time.",
            Schema(["name"], Name), a => With(a, (name, bytes, _) => Request(name, bytes))),
        Tool("render", "Films the script (a job, many minutes). Refused unless the person approved exactly these bytes in the game window.",
            Schema(["name"], Name), a => With(a, (name, bytes, _) => Render(name, bytes))),
        Tool("job_status", "The running or last job (state, stage, last log lines, result) and the approval requests' answers.",
            Schema(), _ => Json(Status())),
        Tool("cancel_job", "Stops the running job.", Schema(),
            _ => Jobs.Cancel() ? McpToolResult.Text("cancelling") : McpToolResult.Error("no job is running")),
        Tool("list_films", "The finished films of the saved scripts, with their paths on this PC.", Schema(), _ => Json(new JsonObject
        {
            ["films"] = new JsonArray(Films().Select(f => (JsonNode)new JsonObject { ["name"] = f.Name, ["version"] = f.Version, ["path"] = f.Path }).ToArray()),
        })),
    ];

    private static McpTool Tool(string name, string description, JsonObject schema, Func<JsonElement, McpToolResult> run) =>
        new(name, description, schema, (args, _) => Task.FromResult(
            StudioArgs.Problem(args, schema) is { } problem ? McpToolResult.Error(problem) : run(args)));

    private static (string, JsonObject) Name => ("name", Text(40, "The script's name"));

    private static JsonObject Schema(params (string Name, JsonObject Rule)[] properties) => Schema([], properties);

    private static JsonObject Schema(string[] required, params (string Name, JsonObject Rule)[] properties) => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject(properties.Select(p => KeyValuePair.Create(p.Name, (JsonNode?)p.Rule))),
        ["required"] = new JsonArray(required.Select(r => (JsonNode)r).ToArray()),
        ["additionalProperties"] = false,
    };

    private static JsonObject Text(int max, string description) => new() { ["type"] = "string", ["maxLength"] = max, ["description"] = description };

    private static JsonObject Whole(int min, int max, string description) =>
        new() { ["type"] = "integer", ["minimum"] = min, ["maximum"] = max, ["description"] = description };

    private static JsonObject Numbers(int min, int max, string description) => new()
    {
        ["type"] = "array",
        ["maxItems"] = 56,
        ["items"] = new JsonObject { ["type"] = "integer", ["minimum"] = min, ["maximum"] = max },
        ["description"] = description,
    };

    private static McpToolResult Json(JsonNode node) => McpToolResult.Text(node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

    private static JsonArray List(IEnumerable<string> items) => new(items.Select(i => (JsonNode)i).ToArray());

    private static McpToolResult NoScript() => McpToolResult.Error("no saved script of that name (list_scripts)");

    private static McpToolResult Problems(IReadOnlyList<ScriptProblem> problems) => McpToolResult.Error(
        $"{problems.Count} problem(s), nothing done:\n" + string.Join("\n", problems.Take(60).Select(p => p.ToString())));

    private (string Name, byte[]? Bytes) Read(JsonElement args)
    {
        string name = args.Str("name") ?? "";
        return (name, Scripts.Read(name));
    }

    /// <summary>The saved script of <c>name</c>, read once and checked: what a tool then acts on is these bytes.</summary>
    private McpToolResult With(JsonElement args, Func<string, byte[], FilmScript, McpToolResult> run)
    {
        var (name, bytes) = Read(args);
        if (bytes == null) return NoScript();
        var (film, problems) = ScriptStore.Parse(bytes, catalogue);
        if (film == null) return Problems(problems);
        if (film.Name != name) return Problems([new ScriptProblem("name", $"is \"{film.Name}\", but the file is {name}.json")]);
        return run(name, bytes, film);
    }

    private McpToolResult Save(JsonElement args)
    {
        var given = args.Raw("script")!.Value;
        byte[] bytes = Encoding.UTF8.GetBytes(given.ValueKind == JsonValueKind.String ? given.GetString()!
            : JsonSerializer.Serialize(given,
                new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        var (film, problems) = ScriptStore.Parse(bytes, catalogue);
        if (film == null) return Problems(problems);
        return Scripts.Write(film.Name, bytes) ? Json(Summary(film.Name, bytes, film))
            : McpToolResult.Error($"the scripts folder is full ({ScriptStore.MaxScripts}): save over one of list_scripts");
    }

    private JsonObject Summary(string name, byte[] bytes, FilmScript film)
    {
        var shots = ScriptOutline.Shots(film);
        bool outdoors = ScriptOutline.Outdoors(film);
        var summary = new JsonObject
        {
            ["name"] = name,
            ["hash"] = ScriptStore.Hash(bytes),
            ["seconds"] = Math.Round(ScriptOutline.Seconds(film)),
            ["scenes"] = new JsonArray(film.Scenes.Select((s, i) => (JsonNode)new JsonObject
            {
                ["scene"] = i,
                ["name"] = s.Name,
                ["place"] = ScriptOutline.Place(s),
                ["shots"] = new JsonArray(shots[i].Select(n => (JsonNode)n).ToArray()),
            }).ToArray()),
            ["outdoors"] = outdoors,
            ["voice_recorded"] = HasVoice(name),
            ["approval"] = Approvals.DecisionOf(bytes) is { } d ? (d.Approved ? "approved" : "rejected")
                : Approvals.Pending?.Hash == ScriptStore.Hash(bytes) ? "waiting for the person" : "not asked",
        };
        if (outdoors && !Config.OutdoorGround) summary["warning"] = NoGround;
        return summary;
    }

    private const string NoGround = "this script has outdoor scenes and the studio was started without map data: stills and render " +
        "are refused until the person restarts it with LEAVES=<the Earth's cube leaves> (tools/studio.sh), or the scenes move to the Workshop";

    private JsonObject Catalogue() => new()
    {
        ["faces"] = List(catalogue.Faces),
        ["gestures"] = List(catalogue.Gestures.Prepend("none")),
        ["props"] = new JsonArray(catalogue.Props.Select(p => (JsonNode)new JsonObject
        {
            ["prop"] = p.Name,
            ["description"] = p.Description,
            ["size_m"] = new JsonArray(p.Size.Select(s => (JsonNode)s).ToArray()),
            ["outdoors_only"] = p.OutdoorsOnly,
        }).ToArray()),
        ["workshop"] = new JsonObject { ["cameras"] = List(FilmScript.StudioCameras), ["slots"] = List(FilmScript.StudioSlots) },
        ["outdoors"] = new JsonObject { ["cameras"] = List(FilmScript.OutdoorCameras), ["slots"] = List(FilmScript.OutdoorSlots), ["weather"] = List(FilmScript.Weathers) },
        ["motions"] = List(FilmScript.Motions),
        ["flow_colours"] = List(FilmScript.Colours),
        ["board_draws"] = List(FilmScript.Draws),
        ["board_inks"] = List(FilmScript.Inks),
        ["sounds"] = List(FilmScript.Sounds),
        ["limits"] = new JsonObject
        {
            ["bytes"] = FilmScript.MaxBytes, ["seconds"] = FilmScript.MaxSeconds, ["scenes"] = FilmScript.MaxScenes,
            ["sentences_a_scene"] = FilmScript.MaxSentences, ["sentence_characters"] = FilmScript.MaxSentence,
            ["caption_characters"] = FilmScript.MaxCaption, ["word_characters"] = FilmScript.MaxWord,
        },
    };

    private McpToolResult FindPlace(JsonElement args)
    {
        if (catalogue.Places == null) return McpToolResult.Error("this studio has no place index: give \"where\" as \"at\": [E, N] in LV95");
        var found = catalogue.Places.Search(args.Str("query") ?? "", (int)(args.Num("limit") ?? 6));
        return Json(new JsonObject
        {
            ["places"] = new JsonArray(found.Select(p => (JsonNode)new JsonObject
            {
                ["place"] = p.Name, ["canton"] = p.Canton, ["kind"] = p.Kind.ToString(),
                ["at"] = new JsonArray(Math.Round(p.Lv95.E), Math.Round(p.Lv95.N)),
            }).ToArray()),
        });
    }

    private McpToolResult Stills(JsonElement args) => With(args, (name, bytes, film) =>
    {
        var byScene = ScriptOutline.Shots(film);
        var shots = new SortedSet<int>();
        int Int(JsonElement e) => e.GetInt32();
        foreach (int scene in args.Raw("scenes")?.EnumerateArray().Select(Int) ?? [])
        {
            if (scene >= byScene.Count) return McpToolResult.Error($"no scene {scene}: the scenes are 0 to {byScene.Count - 1}");
            shots.UnionWith(byScene[scene]);
        }
        foreach (int shot in args.Raw("shots")?.EnumerateArray().Select(Int) ?? [])
        {
            if (shot > byScene[^1][^1]) return McpToolResult.Error($"no shot {shot}: the shots are 1 to {byScene[^1][^1]}");
            shots.Add(shot);
        }
        return Start("stills", name, bytes, shots.Count == 0 ? null : string.Join(",", shots));
    });

    private McpToolResult See(JsonElement args)
    {
        var (name, bytes) = Read(args);
        if (bytes == null) return NoScript();
        if (!_stills.TryGetValue(name, out var of)) return McpToolResult.Error("no stills of this script yet in this run: make_stills, then wait for job_status to say done");
        if (sheet(name, (int)(args.Num("page") ?? 1)) is not { } page) return McpToolResult.Error("no such page");
        string stale = of == ScriptStore.Hash(bytes) ? "" : " These show an EARLIER version of the script: make_stills again.";
        return McpToolResult.Image(page.Png, page.Caption + stale);
    }

    private McpToolResult Request(string name, byte[] bytes) => Approvals.Request(name, bytes) switch
    {
        ApprovalState.Approved => McpToolResult.Text("approved: render may film exactly this version"),
        ApprovalState.Rejected => McpToolResult.Text($"rejected by the person: \"{Approvals.DecisionOf(bytes)!.Reason}\". Change the script before asking again."),
        ApprovalState.Busy => McpToolResult.Error($"another script (\"{Approvals.Pending?.Name}\") is waiting for the person's answer: one at a time"),
        _ => McpToolResult.Text("the script is on the person's screen. Tell them to look at the film studio window; poll job_status for the answer."),
    };

    private McpToolResult Render(string name, byte[] current)
    {
        if (Approvals.ApprovedCopy(current) is not { } approved)
            return McpToolResult.Error(Approvals.DecisionOf(current) is { Approved: false } d
                ? $"the person rejected this version: \"{d.Reason}\""
                : Approvals.Decisions().Any(x => x.Approved && x.Name == name)
                    ? "the script changed after it was approved: request_approval again"
                    : "not approved: request_approval, and the person approves in the game window");
        return Start("render", name, approved, null);
    }

    /// <summary>Starts tools/trailer.sh on a copy of exactly <paramref name="bytes"/>.</summary>
    private McpToolResult Start(string mode, string name, byte[] bytes, string? shots)
    {
        var (film, problems) = ScriptStore.Parse(bytes, catalogue);
        if (film == null) return Problems(problems);
        if (mode != "voice" && ScriptOutline.Outdoors(film) && !Config.OutdoorGround) return McpToolResult.Error(NoGround);
        if (Config.Bash == null) return McpToolResult.Error("no Git Bash on this PC: install Git for Windows, or start the studio with tools/studio.sh");
        if (Jobs.Busy) return BusyJob();

        string hash = ScriptStore.Hash(bytes);
        string copy = Path.Combine(Config.Root, "test_output", "studio", "run", $"{name}-{hash[..12]}.json");
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        File.WriteAllBytes(copy, bytes);

        var env = new Dictionary<string, string?>
        {
            ["SCRIPT"] = Slashes(copy),
            ["CHUNKS"] = Slashes(Config.Chunks),
            ["ARGS"] = Config.Leaves == null ? null : "--leaves " + Slashes(Config.Leaves),
            ["GODOT"] = Slashes(Config.Godot),
            ["TRAILERS"] = Slashes(Config.Films),
        };
        // none of these comes along from the studio's own environment: they change what trailer.sh does
        foreach (string key in new[] { "FILM", "GODOT_ARGS", "TRACKS", "VERSION", "PINS", "LOG", "SIZE", "RENDER", "TEST_FRAME", "LEAVES" })
            env[key] = null;
        string[] run = shots == null ? ["tools/trailer.sh", mode] : ["tools/trailer.sh", mode, shots];

        if (mode == "stills") _stills.TryRemove(name, out _);
        var started = DateTime.UtcNow.AddSeconds(-2);
        var job = Jobs.TryStart(mode, name, new JobSpec(Config.Bash, run, env, Config.Root), _ =>
        {
            switch (mode)
            {
                case "voice":
                    return HasVoice(name) ? Path.Combine(Config.Films, name, "voice") : null;
                case "stills":
                    string dir = StillsDir(name);
                    if (!Directory.Exists(dir) || !Directory.EnumerateFiles(dir, "*.png").Any()) return null;
                    _stills[name] = hash;
                    return dir;
                default:
                    return Versions(name).Where(v => File.GetLastWriteTimeUtc(v.Path) >= started).Select(v => v.Path).LastOrDefault();
            }
        });
        if (job == null) return BusyJob();
        string note = mode == "render" && !HasVoice(name) ? " No voice is recorded: the film will be silent (record_voice first)." : "";
        return McpToolResult.Text($"job {job.Id} ({mode} of {name}) started: poll job_status.{note}");
    }

    private McpToolResult BusyJob() => McpToolResult.Error($"a job is running ({Jobs.Current?.Mode} of {Jobs.Current?.Name}): one at a time; wait, or cancel_job");

    private static string Slashes(string path) => path.Replace('\\', '/');

    private JsonObject Status()
    {
        var status = new JsonObject();
        if (Jobs.Current is { } job)
            status["job"] = new JsonObject
            {
                ["id"] = job.Id,
                ["mode"] = job.Mode,
                ["name"] = job.Name,
                ["state"] = job.State.ToString().ToLowerInvariant(),
                ["stage"] = job.Stage,
                ["seconds"] = Math.Round(job.Seconds),
                ["result"] = job.Result,
                ["log"] = List(job.Tail(25)),
            };
        status["waiting_for_approval"] = Approvals.Pending?.Name;
        status["approvals"] = new JsonArray(Approvals.Decisions().Select(d => (JsonNode)new JsonObject
        {
            ["name"] = d.Name,
            ["hash"] = d.Hash,
            ["approved"] = d.Approved,
            ["reason"] = d.Reason,
        }).ToArray());
        return status;
    }
}
