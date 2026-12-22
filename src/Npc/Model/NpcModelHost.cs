using System;
using Godot;
using UnitSport.Core;

namespace UnitSport.Npc.Model;

/// <summary>
/// The session's <see cref="INpcModel"/> (#2344, docs/notes/npc/model-connection.md), made from the settings the first time it is asked
/// for and again when they change. Nothing is contacted or started before the first request. Main thread.
/// </summary>
public static class NpcModelHost
{
    /// <summary>
    /// Whether the settings offer the language model download (#2377). On since #2345: the errand givers talk through the model, so the download is worth offering. <c>--npc-model-row</c> shows the row anyway, for checks and screenshots.
    /// </summary>
    public const bool Offered = true;

    private static INpcModel? _current;
    private static NpcModelDownload? _download;
    private static (string, string, string, string) _made;

    public static INpcModel Current
    {
        get
        {
            var s = GameSettings.Current;
            var key = (s.NpcModel, s.NpcModelName, s.NpcLlamaServer, s.NpcModelFile);
            if (_current != null && key == _made) return _current;
            StopModel();
            _made = key;
            _current = Make(s, dedicated: Net.NetworkManager.DedicatedServer);
            GD.Print($"[npc] model: {s.NpcModel}{(_current is NoNpcModel none ? $" (none: {none.Why})" : "")}");
            return _current;
        }
    }

    private static INpcModel Make(GameSettings s, bool dedicated)
    {
        // the checks' model that is not one (#2345)
        if (CmdArgs.Has("--npc-fake-model"))
        {
            FakeNpcModel.Hostile = CmdArgs.Value("--npc-fake-model", notFlag: true) == "hostile";
            return new FakeNpcModel();
        }
        if (!NpcModelChoice.TryParse(s.NpcModel, out var choice))
            GD.PushWarning($"[npc] npcModel '{s.NpcModel}' is not off, server, local or an http(s) URL: server is used");
        return choice.Mode switch
        {
            NpcModelMode.Off => new NoNpcModel("off"),
            NpcModelMode.Url => Talking(new HttpNpcModel(choice.Url!, s.NpcModelName)),
            // the program: the setting, else the copy shipped beside the game (bin/llama)
            NpcModelMode.Local => Talking(LocalNpcModel.Create(Program(s), NpcModelFile.Current.Resolve(s.NpcModelFile, ModelDir),
                static (line, warning) => { if (warning) GD.PushWarning(line); else GD.Print(line); }, Adapter())),
            // a client never talks to the server's model itself: the game server asks it and sends the lines (#2345)
            _ => dedicated ? Talking(new HttpNpcModel(NpcModelChoice.BesideServer, s.NpcModelName)) : new NoNpcModel("the game server's"),
        };
    }

    /// <summary>A real model writes a conversation turn in two requests, here where it runs (#2345).</summary>
    private static INpcModel Talking(INpcModel model) => model is NoNpcModel ? model : new Talk.TwoStepNpcModel(model);

    /// <summary>Where the downloaded model lives: <c>user://models/npc</c>.</summary>
    public static string ModelDir => ProjectSettings.GlobalizePath("user://models/npc");

    /// <summary>The llama-server: the setting, else the copy shipped in <c>bin/llama</c> for this system, else null.</summary>
    private static string? Program(GameSettings s) =>
        string.IsNullOrWhiteSpace(s.NpcLlamaServer) ? BundledTools.InFolder("llama", "llama-server") : s.NpcLlamaServer;

    /// <summary>The settings row is shown: offered (or asked for), not a phone, no Intel Mac, and a server program exists here.</summary>
    public static bool RowShown => (Offered || CmdArgs.Has("--npc-model-row")) && !Platform.IsMobile && Platform.CanSpawnProcesses
        && !(HostInfo.Current is { Mac: true, Arm64: false })
        && (CmdArgs.Value("--npc-model-row", notFlag: true) != null || Program(GameSettings.Current) is { } p && System.IO.File.Exists(p));

    /// <summary>The download, one for the session so it goes on when the settings close. A finished download turns <c>npcModel</c> to <c>local</c>.</summary>
    public static NpcModelDownload Download
    {
        get
        {
            if (_download != null) return _download;
            _download = new NpcModelDownload(NpcModelFile.Current, ModelDir);
            _download.Finished += state => Callable.From(() =>
            {
                GD.Print($"[npc] model download: {state} {_download?.Error}");
                if (state != NpcDownloadState.Ready) return;
                StopModel();   // 'local' may be on already, without its file: the next request looks again
                GameSettings.Current.NpcModel = "local";
                GameSettings.Current.Commit();
            }).CallDeferred();
            return _download;
        }
    }

    /// <summary>The player turns the model off or deletes the file: the server's lines again, and the llama-server stops (it holds the file).</summary>
    public static void UseServer()
    {
        GameSettings.Current.NpcModel = "server";
        GameSettings.Current.Commit();
        StopModel();
    }

    /// <summary>The GPU this game renders on, so the model never runs on an integrated one (<see cref="LlamaDevices.Allowed"/>); headless it has no name.</summary>
    private static GpuAdapter Adapter() => new(RenderingServer.GetVideoAdapterName() ?? "", RenderingServer.GetVideoAdapterType() switch
    {
        RenderingDevice.DeviceType.DiscreteGpu => AdapterKind.Discrete,
        RenderingDevice.DeviceType.IntegratedGpu => AdapterKind.Integrated,
        _ => AdapterKind.Unknown,
    });

    private static void StopModel()
    {
        _current?.Dispose();
        _current = null;
    }

    /// <summary>Stops a local llama-server with the game (<c>Main._ExitTree</c>).</summary>
    public static void Shutdown()
    {
        StopModel();
        _download?.Stop();   // the part stays: asking again resumes
    }
}
