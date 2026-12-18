using System;

namespace UnitSport.Npc.Model;

// Plain C#, no Godot: linked into the unit tests (docs/notes/npc/model-connection.md).

public enum NpcModelMode { Off, Server, Local, Url }

/// <summary>
/// The <c>npcModel</c> setting read (#2344): <c>off</c>, <c>server</c> (the game server's model), <c>local</c> (a llama-server this game
/// starts) or an http(s) URL of an OpenAI-compatible server (tests).
/// </summary>
public readonly record struct NpcModelChoice(NpcModelMode Mode, Uri? Url = null)
{
    /// <summary>Where a dedicated server finds the llama-server beside it; never reachable from outside the machine.</summary>
    public static readonly Uri BesideServer = new("http://127.0.0.1:8080/v1/");

    /// <summary>Reads a setting; false (and <see cref="NpcModelMode.Server"/>) for a text that is none of them.</summary>
    public static bool TryParse(string? text, out NpcModelChoice choice)
    {
        string t = (text ?? "").Trim();
        choice = new(NpcModelMode.Server);
        switch (t.ToLowerInvariant())
        {
            case "" or "server": return true;
            case "off": choice = new(NpcModelMode.Off); return true;
            case "local": choice = new(NpcModelMode.Local); return true;
        }
        if (!Uri.TryCreate(t, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https") || url.Host.Length == 0) return false;
        choice = new(NpcModelMode.Url, Base(url));
        return true;
    }

    /// <summary>The API's root with its closing slash: <c>http://host:8080</c> and <c>http://host:8080/v1</c> are both <c>http://host:8080/v1/</c>.</summary>
    private static Uri Base(Uri url)
    {
        string path = url.AbsolutePath.TrimEnd('/');
        return new UriBuilder(url) { Path = (path.Length == 0 ? "/v1" : path) + "/", Query = "", Fragment = "" }.Uri;
    }
}
