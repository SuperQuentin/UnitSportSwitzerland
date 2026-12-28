using System.Text.RegularExpressions;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Nothing that moves rebuilds its mesh (#1202, docs/notes/general/no-mesh-rebuild-per-frame.md).
/// Every human figure used to be rebuilt and re-uploaded for every pose; 24 walking bots cost a
/// client 131 ms a frame, skinned 18 ms. A rebuild in a per-frame path looks harmless with one
/// thing moving and only shows with many.
///
/// <para>
/// So the per-frame methods under <c>src/</c> (<c>_Process</c>, <c>_PhysicsProcess</c>, <c>Step…</c>,
/// <c>Animate…</c>, <c>Apply…Pose</c>, <c>Steer…</c>), and every method of the same class they call
/// (partial files together, a few calls deep), must not build a mesh: no <c>new MeshScratch</c>,
/// <c>BuildInto</c>, <c>new ArrayMesh</c>, <c>ClearSurfaces</c>, <c>SurfaceBegin</c>,
/// <c>AddSurfaceFromArrays</c>, <c>SurfaceTool</c>, no <c>HumanMeshBuilder.Build…</c>/<c>Append…</c>
/// or other <c>…MeshBuilder.Build…</c>, no builder's mesh put on a node's <c>Mesh</c>. A method that
/// does on purpose is listed below (<c>file:Method</c>) with a reason. A build behind a call into
/// another class, or in a property set every frame, is not seen: the note's rule still holds there.
/// Pure source scan, no Godot.
/// </para>
/// </summary>
public class MeshRebuildDisciplineTests
{
    private static readonly Regex Builds = new(
        @"new\s+MeshScratch\b|\.BuildInto\(|new\s+ArrayMesh\b|\.ClearSurfaces\(|\.SurfaceBegin\(|AddSurfaceFromArrays\(|\bSurfaceTool\b"
        + @"|\bHumanMeshBuilder\.(Build|Append|DriverBody|DriverHead)\w*\(|\b\w+MeshBuilder\.Build\w*\("
        // a builder's mesh put on a node (a helm's driver per wheel turn, a ghost per frame)
        + @"|\.Mesh\s*=\s*[A-Z]\w*(MeshBuilder|Meshes)\.\w+\(",
        RegexOptions.Compiled);

    /// <summary>The methods a frame runs.</summary>
    private static readonly Regex PerFrame = new(@"^(_Process|_PhysicsProcess|Step\w*|Animate\w*|Apply\w*Pose|Steer\w*)$", RegexOptions.Compiled);


    // a method: its name, its parameter list, then a body or an arrow
    private static readonly Regex Method = new(
        @"(?<![\w.])(?<name>[A-Za-z_]\w*)\s*(<[^<>()]*>)?\s*\((?<args>[^()]*(\([^()]*\)[^()]*)*)\)\s*(where[^{;]*)?(?<open>\{|=>)",
        RegexOptions.Compiled);

    private static readonly Regex Call = new(@"(?<![\w.])(?<name>[A-Za-z_]\w*)\s*\(", RegexOptions.Compiled);

    private static readonly HashSet<string> Keywords = new()
    {
        "if", "for", "foreach", "while", "switch", "catch", "using", "lock", "return", "new", "nameof", "typeof",
        "sizeof", "default", "when", "fixed", "checked", "unchecked", "base", "this", "stackalloc",
    };

    /// <summary>
    /// Why each file may build a mesh on a per-frame path. Kinds: <b>on change:</b> built only when
    /// what it is changes, behind a key; <b>cache:</b> a few steps, each built once and kept;
    /// <b>tool:</b> a developer tool or debug view, not the game; <b>live:</b> a line of a few
    /// vertices redrawn only while it is shown (tracked for a shader in #1203).
    /// </summary>
    private static readonly Dictionary<string, string> Allowed = new()
    {
        // ---- built when what it is changes ----
        ["src/Trailer/SevenGates/StepLights.cs:Ring"] = "on change: the ring mesh once, from the constructor (the class name reads as a Step method); each frame only moves its instances (#3150)",
        ["src/World/Moon/ColonyLights.cs:Build"] = "on change: the colonies' lights once, the first frame the Moon's ground has its heights; the shader places and fades every point, never rebuilt (#1946)",
        ["src/Terrain/CubeHarness.cs:Commit"] = "on change: a streamed cube tile when it loads or its LOD step changes, one commit a frame at most (#1443 G1 harness)",
        ["src/Terrain/Earth/EarthWorld.Furnish.cs:Furnish"] = "on change: a leaf's roads, buildings, trees and water once, on the worker that loads it; never rebuilt, a shift only places its node again (#1510)",
        ["src/Terrain/Earth/EarthWorld.cs:Add"] = "on change: a leaf's ground once, when its worker has meshed it (under the commit budget); never rebuilt, a shift only places it again (#1510)",
        ["src/World/Globe/Globe.FarLeaves.cs:PlanBuildings"] = "on change: a far leaf's building boxes once, on a worker, when it comes within the building rings; dropped past them, never rebuilt (#1629)",
        ["src/World/Bodies/BodyGround.cs:Commit"] = "on change: the near ground's square once its worker has built it, when the camera is 96 m from the last one's centre; never rebuilt in place, a shift only moves it (#1850)",
        ["src/World/Moon/MoonSurface.cs:AddTraces"] = "on change: a Moon site's footpaths and tracks once, when its worker has laid them on the ground; never rebuilt, a shift only places the site again (#1939)",
        ["src/World/Bodies/BodyGlobe.cs:Commit"] = "on change: another body's globe tile once, when its worker has built it (at most eight a frame); never rebuilt, a shift or the frame tree only moves it (#1848)",
        ["src/World/Globe/Globe.cs:Patch"] = "on change: a globe tile once, when its worker has built it (at most four a frame); never rebuilt, a shift only moves it (#1430 H4)",
        ["src/Farming/FarmField.Draw.cs:Commit"] = "on change: a field chunk when its version, LOD, month or growth step changes, one commit a frame at most",
        ["src/Interiors/Bowling/BowlingAim.cs:UpdateCurve"] = "on change: the ball's curve on the lane when the spot, line or hook changes (#1323)",
        ["src/Gpx/TrackRibbon.cs:Rebuild"] = "on change: the ribbon when its resolved sample count changes",
        ["src/Interiors/InteriorManager.cs:BuildInterior"] = "on change: an interior when it is entered",
        ["src/Occasions/OccasionCreatures.cs:Mesh"] = "on change: a flock's mesh when it spawns",
        ["src/Terrain/ChunkManager.cs:StartBuild"] = "on change: a tile when it streams in, on a worker",
        ["src/Terrain/HorizonLayer.cs:Evaluate"] = "on change: a horizon block when the camera moves into new ground",
        ["src/Avatar/Cyclist.cs:DressBike"] = "on change: the bike when the visual style changes; riding turns and moves its nodes (#2864)",
        ["src/Avatar/Cyclist.cs:DressCranks"] = "on change: the realistic crankset and pedals when the visual style changes; pedalling turns them as nodes (#2864)",
        ["src/Avatar/MotorbikeMeshBuilder.cs:Assemble"] = "on change: the motorbike when the visual style changes to, from or between the realistic ones (#2864)",
        // ---- a few steps, each built once ----
        ["src/Avatar/Cyclist.cs:UpdateLegs"] = "cache: a crank step (128 a turn), built once per bike look and shared",
        ["src/Build/BuildTool.cs:Step"] = "cache: the placing ghost shows a piece's mesh, built once per piece and material (StructureMeshes)",
        ["src/World/Snow/SlopeMarkers.cs:MeshOf"] = "cache: a marker per difficulty and side, built once",
        // ---- tools and debug views ----
        ["src/Avatar/AvatarPreview.cs:_Process"] = "tool: the avatar preview",
        ["src/Avatar/AvatarPreview.cs:UpdateDance"] = "tool: the avatar preview's dance sheet",
        ["src/Core/DebugOverlay.cs:Upload"] = "tool: the debug overlay, once a second while on",
        ["src/Terrain/LanePlanDebug.cs:Upload"] = "tool: the lane plan debug view",
        ["src/World/RailDebug.cs:Build"] = "tool: the rail tracks debug view, rebuilt on a new graph, 300 m of travel or an origin shift (#2063)",
        ["src/Avatar/TrafficCar.cs:Step"] = "cache: a traffic driver, built once per person and model, a part a frame (TrafficDrivers)",
        ["src/World/Traffic.Debug.cs:StepDebugDraw"] = "tool: the traffic debug lines",
        ["src/World/Traffic.Buses.Debug.cs:StepBusDebug"] = "tool: the timetabled buses' debug lines (#2064), four times a second while a view is on",
        // ---- small lines while they show ----
        ["src/Items/Fishing/FishingVisuals.cs:_Process"] = "live: the fishing line (10 segments) while one is out, following the rod tip",
        ["src/Items/ThrowAim.cs:Step"] = "live: the throw's arc cleared when aiming stops (#1203)",
        ["src/Items/ThrowAim.cs:Draw"] = "live: the throw's arc while aiming (#1203)",
        ["src/Items/ThrowAim.cs:Ring"] = "live: the throw's landing ring while aiming (#1203)",
        ["src/Items/TrafficTool.cs:Draw"] = "live: the admin traffic tool's ghost while held (#1203)",
    };

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "project.godot"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static bool IsHarness(string relative) =>
        relative.EndsWith("Probe.cs", StringComparison.Ordinal) || relative.EndsWith("Check.cs", StringComparison.Ordinal);

    /// <summary>A class's files: <c>Dir/Name.cs</c> and its partials <c>Dir/Name.Part.cs</c>.</summary>
    private static string ClassOf(string relative)
    {
        string dir = Path.GetDirectoryName(relative)!.Replace('\\', '/');
        string name = Path.GetFileName(relative);
        return dir + "/" + name[..name.IndexOf('.')];
    }

    /// <summary>Every method body of a source, by name (overloads merged), comments and strings out.</summary>
    private static Dictionary<string, List<string>> Bodies(string text)
    {
        var bodies = new Dictionary<string, List<string>>();
        foreach (Match m in Method.Matches(text))
        {
            string name = m.Groups["name"].Value;
            if (Keywords.Contains(name)) continue;
            int at = m.Groups["open"].Index;
            string body;
            if (text[at] == '{')
            {
                int depth = 0, i = at;
                for (; i < text.Length; i++)
                {
                    if (text[i] == '{') depth++;
                    else if (text[i] == '}' && --depth == 0) break;
                }
                body = text[at..Math.Min(i + 1, text.Length)];
            }
            else
            {
                int end = text.IndexOf(';', at);
                body = text[at..(end < 0 ? text.Length : end + 1)];
            }
            if (!bodies.TryGetValue(name, out var list)) bodies[name] = list = new List<string>();
            list.Add(body);
        }
        return bodies;
    }

    /// <summary>
    /// Every method (<c>file:Method</c>) that builds a mesh on a per-frame path (a per-frame method or
    /// a same-class callee of one), with the path and the build.
    /// </summary>
    private static Dictionary<string, string> Offenders() => Found.Value;
    private static readonly Lazy<Dictionary<string, string>> Found = new(FindOffenders);

    private static Dictionary<string, string> FindOffenders()
    {
        var byClass = new Dictionary<string, List<string>>();
        foreach (var file in GameSources.Files)
        {
            string relative = file.Path;
            if (IsHarness(relative)) continue;
            string key = ClassOf(relative);
            if (!byClass.TryGetValue(key, out var files)) byClass[key] = files = new List<string>();
            files.Add(relative);
        }

        var found = new Dictionary<string, string>();
        foreach (var (_, files) in byClass)
        {
            var bodies = new Dictionary<string, List<string>>();
            var fileOf = new Dictionary<string, string>();
            foreach (string relative in files)
            {
                string text = GameSources.Find(relative)!.Bare;
                foreach (var (name, list) in Bodies(text))
                {
                    if (!bodies.TryGetValue(name, out var all)) bodies[name] = all = new List<string>();
                    all.AddRange(list);
                    fileOf.TryAdd(name, relative);
                }
            }
            foreach (string start in bodies.Keys.Where(n => PerFrame.IsMatch(n)).ToList())
            {
                // the per-frame method and what it calls in its own class, four calls deep
                var seen = new HashSet<string> { start };
                var frontier = new List<string> { start };
                for (int depth = 0; depth < 5 && frontier.Count > 0; depth++)
                {
                    var next = new List<string>();
                    foreach (string name in frontier)
                        foreach (string body in bodies[name])
                        {
                            var build = Builds.Match(body);
                            if (build.Success)
                            {
                                found.TryAdd($"{fileOf[name]}:{name}", $"{start}{(name == start ? "" : " -> " + name)}: {build.Value.Trim()}");
                            }
                            foreach (Match c in Call.Matches(body))
                            {
                                string callee = c.Groups["name"].Value;
                                if (bodies.ContainsKey(callee) && seen.Add(callee)) next.Add(callee);
                            }
                        }
                    frontier = next;
                }
            }
        }
        return found;
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void No_per_frame_path_builds_a_mesh_without_a_stated_reason()
    {
        var offenders = Offenders().Where(e => !Allowed.ContainsKey(e.Key)).Select(e => $"{e.Key}: {e.Value}").OrderBy(s => s).ToList();
        Assert.True(offenders.Count == 0,
            "These per-frame paths build a mesh. Nothing that moves rebuilds its mesh: a figure is a\n"
            + "SkinnedFigure posed by its bones, a moving rigid part is a node (turned, scaled, sheared), cloth\n"
            + "and patterns go in a shader (docs/notes/general/no-mesh-rebuild-per-frame.md). A build that only\n"
            + "runs on change or fills a small cache: list file:Method in MeshRebuildDisciplineTests.Allowed with why.\n  "
            + string.Join("\n  ", offenders));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void The_allow_list_has_no_stale_entries()
    {
        string root = Root();
        var offenders = Offenders();
        var stale = Allowed.Keys.Where(k => !offenders.ContainsKey(k))
            .Select(k => File.Exists(Path.Combine(root, k[..k.LastIndexOf(':')])) ? $"{k}: no per-frame build there any more, drop the entry" : $"{k}: no such file")
            .ToList();
        Assert.True(stale.Count == 0, "Stale MeshRebuildDisciplineTests.Allowed entries:\n  " + string.Join("\n  ", stale));
    }

    [Fact]
    public void Every_reason_names_its_kind()
    {
        var bad = Allowed.Where(e => !new[] { "on change:", "cache:", "tool:", "live:" }.Any(k => e.Value.StartsWith(k, StringComparison.Ordinal)))
            .Select(e => $"{e.Key}: \"{e.Value}\"").ToList();
        Assert.True(bad.Count == 0, "A reason starts with \"on change:\", \"cache:\", \"tool:\" or \"live:\":\n  " + string.Join("\n  ", bad));
    }
}
