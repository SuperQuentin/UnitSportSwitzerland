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
    private static INpcModel? _current;
    private static (string, string, string, string) _made;

    public static INpcModel Current
    {
        get
        {
            var s = GameSettings.Current;
            var key = (s.NpcModel, s.NpcModelName, s.NpcLlamaServer, s.NpcModelFile);
            if (_current != null && key == _made) return _current;
            Shutdown();
            _made = key;
            _current = Make(s, dedicated: Net.NetworkManager.DedicatedServer);
            GD.Print($"[npc] model: {s.NpcModel}{(_current is NoNpcModel none ? $" (none: {none.Why})" : "")}");
            return _current;
        }
    }

    private static INpcModel Make(GameSettings s, bool dedicated)
    {
        if (!NpcModelChoice.TryParse(s.NpcModel, out var choice))
            GD.PushWarning($"[npc] npcModel '{s.NpcModel}' is not off, server, local or an http(s) URL: server is used");
        return choice.Mode switch
        {
            NpcModelMode.Off => new NoNpcModel("off"),
            NpcModelMode.Url => new HttpNpcModel(choice.Url!, s.NpcModelName),
            // the program: the setting, else the copy shipped beside the game (bin/llama)
            NpcModelMode.Local => LocalNpcModel.Create(
                string.IsNullOrWhiteSpace(s.NpcLlamaServer) ? BundledTools.InFolder("llama", "llama-server") : s.NpcLlamaServer, s.NpcModelFile,
                static (line, warning) => { if (warning) GD.PushWarning(line); else GD.Print(line); }, Adapter()),
            // a client never talks to the server's model itself: the game server asks it and sends the lines (#2345)
            _ => dedicated ? new HttpNpcModel(NpcModelChoice.BesideServer, s.NpcModelName) : new NoNpcModel("the game server's"),
        };
    }

    /// <summary>The GPU this game renders on, so the model never runs on an integrated one (<see cref="LlamaDevices.Allowed"/>); headless it has no name.</summary>
    private static GpuAdapter Adapter() => new(RenderingServer.GetVideoAdapterName() ?? "", RenderingServer.GetVideoAdapterType() switch
    {
        RenderingDevice.DeviceType.DiscreteGpu => AdapterKind.Discrete,
        RenderingDevice.DeviceType.IntegratedGpu => AdapterKind.Integrated,
        _ => AdapterKind.Unknown,
    });

    /// <summary>Stops a local llama-server with the game (<c>Main._ExitTree</c>).</summary>
    public static void Shutdown()
    {
        _current?.Dispose();
        _current = null;
    }
}
