using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.Playtest;
using Environment = System.Environment;

namespace UnitSport.Trailer.Studio;

/// <summary>
/// The film studio (#3571, docs/notes/trailer/studio-mcp.md): <c>--studio [port]</c>, a window with the studio panel
/// and no world, and the MCP server an outside AI writes films through, on 127.0.0.1 only. Started by tools/studio.sh,
/// which also says where the map data is (<c>--chunks</c>, <c>--leaves</c>) and where the films go
/// (<c>--studio-films</c>). Closing it stops the running job.
/// </summary>
public partial class StudioDirector : Node
{
    public const int DefaultPort = 7802;
    private const int MaxBody = 512 << 10;

    private LoopbackHttp? _server;

    public StudioService Service { get; private set; } = null!;
    public string Address { get; private set; } = "";
    /// <summary>Who called last, and a count that changes with it.</summary>
    public string Client { get; private set; } = "";
    public int ClientVersion { get; private set; }

    public override void _Ready()
    {
        // a panel that mostly waits, beside a second Godot that films
        OS.LowProcessorUsageMode = true;
        PlayerInput.Install(this);   // the pad's A and B and the stick on the panel

        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ProjectSettings.GlobalizePath("res://")));
        string chunks = Path.GetFullPath(TerrainPaths.FindChunkDir());
        string? leaves = CmdArgs.Value("--leaves") is { } l ? Path.GetFullPath(l) : null;
        var config = new StudioConfig
        {
            Root = root,
            Films = Path.GetFullPath(CmdArgs.Value("--studio-films") ?? Path.Combine(root, "test_output", "trailer")),
            Chunks = chunks,
            Leaves = leaves,
            OutdoorGround = leaves != null ? File.Exists(Path.Combine(leaves, Terrain.Format.CubeManifest.FileName))
                : Directory.Exists(chunks.TrimEnd('/', '\\') + "_cube"),
            Bash = JobRunner.FindBash(OS.GetName() == "Windows",
                (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator),
                [
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
                ], File.Exists),
            Godot = Godot(),
        };
        Service = new StudioService(config, ScriptFilm.Catalogue, new JobRunner(), Sheet);

        var protocol = new McpProtocol("unitsport-studio", "1", StudioService.Instructions, Service.Tools());
        protocol.Initialized += name => Called(name);
        protocol.ToolCalled += _ => Called(null);

        int port = int.TryParse(CmdArgs.Value("--studio", notFlag: true), out int p) && p is >= 0 and <= 65535 ? p : DefaultPort;
        try
        {
            _server = new LoopbackHttp(port, protocol.Handle, strict: true, maxBody: MaxBody);
            Address = $"http://127.0.0.1:{_server.Port}/mcp";
            GD.Print($"[studio] listening on {Address}; map data {chunks}, outdoor ground {config.OutdoorGround}, bash {config.Bash ?? "not found"}");
        }
        catch (System.Net.Sockets.SocketException e)
        {
            Address = $"not listening: port {port} is taken";
            GD.PrintErr($"[studio] port {port}: {e.Message}");
        }

        GetWindow().Mode = Window.ModeEnum.Windowed;
        GetWindow().Size = new Vector2I(1280, 800);
        GetWindow().MoveToCenter();
        AddChild(new StudioPanel(this) { Name = "StudioPanel" });
    }

    /// <summary>The engine the films run on: GODOT, else this one (its console build beside it, whose output a pipe gets).</summary>
    private static string Godot()
    {
        if (Environment.GetEnvironmentVariable("GODOT") is { Length: > 0 } set) return set;
        string exe = OS.GetExecutablePath();
        string console = exe.EndsWith("_console.exe", StringComparison.OrdinalIgnoreCase) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? exe : exe[..^4] + "_console.exe";
        return File.Exists(console) ? console : exe;
    }

    private void Called(string? name) => Callable.From(() =>
    {
        if (name != null) Client = name;
        else if (Client.Length == 0) Client = "a client";
        ClientVersion++;
    }).CallDeferred();

    // ---- the stills' contact sheet ---------------------------------------------------------------

    private const int TileWidth = 240, TileHeight = 427, RowsAPage = 3;

    /// <summary>One row a shot: its first, middle and last frame, made small. Any thread: images only.</summary>
    public SheetPage? Sheet(string name, int page)
    {
        string dir = Service.StillsDir(name);
        if (!Directory.Exists(dir)) return null;
        var shots = Directory.GetFiles(dir, "shot*.png").OrderBy(f => f, StringComparer.Ordinal)
            .GroupBy(f => Path.GetFileNameWithoutExtension(f)[..^1]).ToList();
        int pages = (shots.Count + RowsAPage - 1) / RowsAPage;
        if (page < 1 || page > pages) return null;
        var rows = shots.Skip((page - 1) * RowsAPage).Take(RowsAPage).ToList();
        var sheet = Image.CreateEmpty(TileWidth * 3, TileHeight * rows.Count, false, Image.Format.Rgb8);
        for (int row = 0; row < rows.Count; row++)
        {
            int column = 0;
            foreach (string file in rows[row].Take(3))
            {
                var still = new Image();
                if (still.LoadPngFromBuffer(File.ReadAllBytes(file)) != Error.Ok) continue;
                still.Convert(Image.Format.Rgb8);
                // whole and undistorted in its tile
                float fit = Math.Min((float)TileWidth / still.GetWidth(), (float)TileHeight / still.GetHeight());
                still.Resize(Math.Max(1, (int)(still.GetWidth() * fit)), Math.Max(1, (int)(still.GetHeight() * fit)), Image.Interpolation.Lanczos);
                sheet.BlitRect(still, new Rect2I(Vector2I.Zero, still.GetSize()),
                    new Vector2I(column++ * TileWidth + (TileWidth - still.GetWidth()) / 2, row * TileHeight));
            }
        }
        string caption = $"Page {page} of {pages}. Rows, top to bottom: {string.Join(", ", rows.Select(r => r.Key))}. Columns: first, middle, last frame.";
        return new SheetPage(sheet.SavePngToBuffer(), caption, pages);
    }

    public override void _ExitTree()
    {
        // the studio closes: nothing of it keeps filming
        if (Service.Jobs.Cancel()) Service.Jobs.Current?.Task.Wait(15_000);
        _server?.Dispose();
    }
}
