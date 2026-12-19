using System.Net;
using System.Text;
using System.Text.Json;
using UnitSport.Terrain.Format;

namespace UnitSport.LayoutService;

/// <summary>
/// The local editor mode (<c>LAYOUTS_LOCAL=1</c>, #2486, docs/notes/tools/custom-interiors.md): no login, so it must be
/// impossible to reach from anywhere but this machine. It refuses to start with the deployed service's settings or on a
/// non-loopback address, and refuses every request that is not plainly from a local browser.
/// </summary>
public static class LocalMode
{
    public const string UserEmail = "local@localhost";

    /// <summary>Why this process must not run in local mode; empty when it may. <paramref name="env"/>: the environment, <paramref name="urls"/>: where it would listen.</summary>
    public static List<string> Refusals(IReadOnlyDictionary<string, string> env, string urls)
    {
        var why = new List<string>();
        foreach (var (k, v) in env)
        {
            if (v.Length == 0) continue;
            if (k.StartsWith("SMTP_", StringComparison.OrdinalIgnoreCase) || k.StartsWith("NAKAMA_", StringComparison.OrdinalIgnoreCase)
                || k.Equals("ADMIN_EMAILS", StringComparison.OrdinalIgnoreCase) || k.Equals("LAYOUTS_DB", StringComparison.OrdinalIgnoreCase)
                || k.StartsWith("Kestrel__", StringComparison.OrdinalIgnoreCase) || k.EndsWith("_HTTP_PORTS", StringComparison.OrdinalIgnoreCase) || k.EndsWith("_HTTPS_PORTS", StringComparison.OrdinalIgnoreCase))
                why.Add($"{k} is set: that is the deployed service's setting, unset it for the local editor");
            else if (k.Equals("PUBLIC_URL", StringComparison.OrdinalIgnoreCase) && !IsLoopbackUrl(v))
                why.Add($"PUBLIC_URL {v} is not a localhost address");
            else if ((k.Equals("ASPNETCORE_URLS", StringComparison.OrdinalIgnoreCase) || k.Equals("DOTNET_URLS", StringComparison.OrdinalIgnoreCase)) && !AllLoopback(v))
                why.Add($"{k} {v} is not a loopback address");
        }
        if (!AllLoopback(urls)) why.Add($"LAYOUTS_URLS {urls} is not a loopback address (127.0.0.1, localhost or [::1] only)");
        return why;
    }

    private static bool IsLoopbackUrl(string url) => Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) && (u.Scheme is "http" or "https") && u.IsLoopback;

    private static bool AllLoopback(string urls)
    {
        var list = urls.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return list.Length > 0 && list.All(IsLoopbackUrl);
    }

    private static readonly string[] Forwarded = ["X-Forwarded-For", "Forwarded", "X-Forwarded-Host", "X-Forwarded-Proto", "X-Real-IP"];
    private static readonly string[] Hosts = ["localhost", "127.0.0.1", "[::1]"];

    /// <summary>The first middleware: before the forwarded headers could rewrite the remote address, it answers 403 to anything not from this machine.</summary>
    public static async Task Guard(HttpContext ctx, RequestDelegate next)
    {
        if (Refuse(ctx) is { } why)
        {
            ctx.Response.StatusCode = 403;
            await ctx.Response.WriteAsJsonAsync(new { error = why });
            return;
        }
        var path = ctx.Request.Path;
        // no accounts here: the login, the review and the submit of the public service do not exist
        if (path.StartsWithSegments("/api/login") || path.StartsWithSegments("/api/logout") || path.StartsWithSegments("/api/password")
            || path.StartsWithSegments("/api/admin") || path.Value?.EndsWith("/submit") == true)
        {
            ctx.Response.StatusCode = 404;
            return;
        }
        await next(ctx);
    }

    private static string? Refuse(HttpContext ctx)
    {
        var ip = ctx.Connection.RemoteIpAddress;
        if (ip is { IsIPv4MappedToIPv6: true }) ip = ip.MapToIPv4();
        if (ip == null || !IPAddress.IsLoopback(ip))
            return "local editor: this machine only";
        var h = ctx.Request.Headers;
        if (Forwarded.Any(h.ContainsKey)) return "local editor: not behind a proxy";
        if (!Hosts.Contains(ctx.Request.Host.Host.ToLowerInvariant())) return "local editor: reach it as localhost";
        if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method) && !HttpMethods.IsOptions(ctx.Request.Method)
            && h.TryGetValue("Origin", out var origin) && !string.Equals(origin.ToString(), $"{ctx.Request.Scheme}://{ctx.Request.Host}", StringComparison.OrdinalIgnoreCase))
            return "local editor: foreign origin";
        return null;
    }

    /// <summary>True when the frame the file keeps is not the outline's (a move, or a turn of half a degree).</summary>
    public static bool FrameDiffers(HouseLayout l, BuildingOutline o)
    {
        double yaw = Math.Abs(((l.YawDeg - o.YawDeg) % 360 + 540) % 360 - 180);
        return Math.Abs(l.E - o.CenterE) > 0.05 || Math.Abs(l.N - o.CenterN) > 0.05 || yaw > 0.5;
    }
}

/// <summary>The folder of custom interiors (<c>assets/custom_interiors</c>): one <c>&lt;egid&gt;.json</c> each, named from a number only.</summary>
public sealed class CustomFolder(string dir)
{
    public string Dir { get; } = dir;

    public string PathOf(uint egid) => Path.Combine(Dir, egid.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".json");

    public bool Exists(uint egid) => File.Exists(PathOf(egid));

    /// <summary>The file's layout, null when there is none; a <see cref="JsonException"/> when it is not a layout.</summary>
    public HouseLayout? Read(uint egid) => Exists(egid) ? HouseLayout.FromJson(File.ReadAllText(PathOf(egid))) : null;

    public long Stamp(uint egid) => new DateTimeOffset(File.GetLastWriteTimeUtc(PathOf(egid))).ToUnixTimeSeconds();

    /// <summary>Writes the file whole or not at all.</summary>
    public void Write(uint egid, HouseLayout l)
    {
        Directory.CreateDirectory(Dir);
        var path = PathOf(egid);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, l.ToIndentedJson(), new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }

    public void Delete(uint egid) => File.Delete(PathOf(egid));
}
