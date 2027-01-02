using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using UnitSport.Playtest;
using UnitSport.Trailer;
using UnitSport.Trailer.Studio;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The film studio (#3571): who may film, where files may go, what a client may pass, one job at a time.</summary>
public sealed class StudioTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "unitsport-studio-" + Guid.NewGuid().ToString("N"));
    private readonly TaskCompletionSource<int> _process = new();
    private readonly List<JobSpec> _ran = [];
    private readonly StudioService _studio;

    private static readonly FilmCatalogue Catalogue = new(["Happy"], ["Wave"], [new CatalogueProp("lamp", "a lamp", [1, 1, 1])]);

    public StudioTests()
    {
        var jobs = new JobRunner((spec, _, token) =>
        {
            _ran.Add(spec);
            return _process.Task.WaitAsync(token);
        });
        var config = new StudioConfig
        {
            Root = _root, Films = Path.Combine(_root, "films"), Chunks = "C:\\chunks", Godot = "godot", Bash = "bash",
        };
        _studio = new StudioService(config, Catalogue, jobs, (_, _) => null);
    }

    public void Dispose()
    {
        _process.TrySetResult(1);
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private static string Script(string say = "Why is this lamp on?", string name = "my-film", string extra = "") =>
        $$"""{"name":"{{name}}","title":"A lamp","scenes":[{"say":["{{say}}"]{{extra}}}]}""";

    private McpToolResult Call(string tool, object? args = null) => _studio.Tools().Single(t => t.Name == tool)
        .Run(JsonSerializer.SerializeToElement(args ?? new { }), default).GetAwaiter().GetResult();

    private static string Said(McpToolResult r) => r.Content[0]!["text"]!.GetValue<string>();

    private void Saved(string say = "Why is this lamp on?")
    {
        var r = Call("save_script", new { script = Script(say) });
        Assert.False(r.IsError, Said(r));
    }

    // ---- approval ----

    [Fact]
    public void Render_needs_an_approval_of_exactly_these_bytes()
    {
        Saved();
        var refused = Call("render", new { name = "my-film" });
        Assert.True(refused.IsError);
        Assert.Contains("not approved", Said(refused));

        Assert.False(Call("request_approval", new { name = "my-film" }).IsError);
        var pending = _studio.Approvals.Pending!;
        Assert.True(Call("render", new { name = "my-film" }).IsError);              // still only asked
        Assert.False(_studio.Approvals.Approve(new string('0', 64)));               // another hash than the one shown
        Assert.True(Call("render", new { name = "my-film" }).IsError);
        Assert.Empty(_ran);

        Assert.True(_studio.Approvals.Approve(pending.Hash));
        var started = Call("render", new { name = "my-film" });
        Assert.False(started.IsError, Said(started));
    }

    [Fact]
    public void An_edit_after_approval_is_refused_and_the_render_takes_the_approved_copy()
    {
        Saved();
        Call("request_approval", new { name = "my-film" });
        byte[] shown = _studio.Approvals.Pending!.Bytes;
        _studio.Approvals.Approve(_studio.Approvals.Pending!.Hash);

        Saved("Something else entirely.");
        var refused = Call("render", new { name = "my-film" });
        Assert.True(refused.IsError);
        Assert.Contains("changed after it was approved", Said(refused));
        Assert.Empty(_ran);

        File.WriteAllBytes(_studio.Scripts.PathOf("my-film")!, shown);
        Assert.False(Call("render", new { name = "my-film" }).IsError);
        SpinWait.SpinUntil(() => _ran.Count == 1, 5000);
        string copy = _ran[0].Env["SCRIPT"]!;
        Assert.NotEqual(_studio.Scripts.PathOf("my-film")!.Replace('\\', '/'), copy);
        Assert.Equal(shown, File.ReadAllBytes(copy));
        Assert.Equal(["tools/trailer.sh", "render"], _ran[0].Args);
    }

    [Fact]
    public void A_rejection_carries_its_reason_and_one_request_waits_at_a_time()
    {
        Saved();
        Call("save_script", new { script = Script(name: "other-film") });
        Call("request_approval", new { name = "my-film" });
        Assert.True(Call("request_approval", new { name = "other-film" }).IsError);   // never swapped on screen
        Assert.Equal("my-film", _studio.Approvals.Pending!.Name);
        _studio.Approvals.Reject(_studio.Approvals.Pending!.Hash, "too dull");
        Assert.Contains("too dull", Said(Call("request_approval", new { name = "my-film" })));
        Assert.Null(_studio.Approvals.Pending);
        Assert.Contains("too dull", Said(Call("render", new { name = "my-film" })));
    }

    [Fact]
    public void No_tool_approves()
    {
        Saved();
        Call("request_approval", new { name = "my-film" });
        byte[] bytes = _studio.Scripts.Read("my-film")!;
        foreach (var tool in _studio.Tools())
        {
            Call(tool.Name, new { name = "my-film", approve = true, approved = true, hash = ScriptStore.Hash(bytes) });
            if (tool.Name != "cancel_job") Call(tool.Name, new { name = "my-film" });
        }
        Assert.Null(_studio.Approvals.ApprovedCopy(bytes));
    }

    // ---- paths ----

    [Theory]
    [InlineData("../evil")]
    [InlineData("..\\evil")]
    [InlineData("a/b")]
    [InlineData("C:\\x")]
    [InlineData("con")]
    [InlineData("story")]
    [InlineData("A")]
    [InlineData("-x")]
    [InlineData("a.json")]
    [InlineData("")]
    public void A_name_that_is_not_a_slug_reaches_no_file(string name)
    {
        Assert.Null(_studio.Scripts.PathOf(name));
        Assert.True(Call("read_script", new { name }).IsError);
        Assert.True(Call("render", new { name }).IsError);
        if (name.Length > 0) Assert.True(Call("save_script", new { script = Script(name: name.Replace("\\", "\\\\")) }).IsError);
    }

    [Fact]
    public void A_bad_script_lists_its_problems_and_is_not_saved()
    {
        var r = Call("save_script", new { script = Script(extra: ",\"props\":[{\"prop\":\"tank\",\"at\":\"sky\"}]") });
        Assert.True(r.IsError);
        Assert.Contains("no prop \"tank\"", Said(r));
        Assert.Contains("scenes[0].props[0].at", Said(r));
        Assert.Empty(_studio.Scripts.Names());
    }

    // ---- arguments ----

    [Theory]
    [InlineData("make_stills", """{"name":"my-film","shots":["1"]}""")]
    [InlineData("make_stills", """{"name":"my-film","shots":[999]}""")]
    [InlineData("make_stills", """{"name":"my-film","shots":[2]}""")]
    [InlineData("make_stills", """{"name":"my-film","scenes":[1]}""")]
    [InlineData("make_stills", """{"name":"my-film","args":"--x"}""")]
    [InlineData("render", """{}""")]
    [InlineData("render", """{"name":7}""")]
    [InlineData("find_place", """{"query":"a","limit":1000}""")]
    [InlineData("find_place", """{"query":"a","limit":1.5}""")]
    [InlineData("see_stills", """{"name":"my-film","page":0}""")]
    public void Wrong_or_unknown_arguments_are_errors(string tool, string args)
    {
        Saved();
        var r = _studio.Tools().Single(t => t.Name == tool).Run(JsonDocument.Parse(args).RootElement, default).GetAwaiter().GetResult();
        Assert.True(r.IsError, Said(r));
        Assert.Empty(_ran);
    }

    // ---- jobs ----

    [Fact]
    public void One_job_at_a_time_and_cancel_ends_it()
    {
        Saved();
        Assert.False(Call("make_stills", new { name = "my-film", shots = new[] { 1 } }).IsError);
        SpinWait.SpinUntil(() => _ran.Count == 1, 5000);
        Assert.Equal(["tools/trailer.sh", "stills", "1"], _ran[0].Args);
        var second = Call("record_voice", new { name = "my-film" });
        Assert.True(second.IsError);
        Assert.Contains("one at a time", Said(second));

        Assert.False(Call("cancel_job").IsError);
        Assert.True(_studio.Jobs.Current!.Task.Wait(5000));
        Assert.Equal(JobState.Cancelled, _studio.Jobs.Current.State);
        Assert.True(Call("cancel_job").IsError);
    }

    [Fact]
    public void A_job_that_makes_nothing_fails()
    {
        Saved();
        Call("make_stills", new { name = "my-film" });
        _process.SetResult(0);
        Assert.True(_studio.Jobs.Current!.Task.Wait(5000));
        Assert.Equal(JobState.Failed, _studio.Jobs.Current.State);
        Assert.False(_studio.HasStillsOf("my-film", ScriptStore.Hash(_studio.Scripts.Read("my-film")!)));
    }

    [Fact]
    public void An_outdoor_script_without_map_data_is_refused_before_starting()
    {
        var r = Call("save_script", new { script = Script(extra: ",\"where\":{\"at\":[2600000,1200000],\"heading\":0}") });
        Assert.Contains("without map data", Said(r));
        var stills = Call("make_stills", new { name = "my-film" });
        Assert.True(stills.IsError);
        Assert.Contains("map data", Said(stills));
        Assert.Empty(_ran);
    }

    [Fact]
    public void Bash_is_gits_never_the_wsl_launcher()
    {
        var there = new HashSet<string>(new[]
        {
            @"C:\Windows\System32\bash.exe", @"C:\Windows\System32\git.exe", @"D:\Git\cmd\git.exe", @"D:\Git\bin\bash.exe",
        }.Select(Norm));
        bool Exists(string p) => there.Contains(Norm(Path.GetFullPath(p)));
        static string Norm(string p) => p.Replace('\\', '/');
        if (!OperatingSystem.IsWindows()) return;
        Assert.Equal(@"D:\Git\bin\bash.exe", JobRunner.FindBash(true, [@"C:\Windows\System32", @"D:\Git\cmd"], [], Exists));
        Assert.Null(JobRunner.FindBash(true, [@"C:\Windows\System32"], [], Exists));
    }

    // ---- the transport ----

    [Fact]
    public async Task The_studio_refuses_web_pages_and_anything_but_json()
    {
        using var server = new LoopbackHttp(0, (_, _) => Task.FromResult<string?>("{}"), strict: true);
        using var client = new HttpClient();
        async Task<HttpStatusCode> Post(string? origin, string type)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{server.Port}/mcp")
            {
                Content = new StringContent("{}", Encoding.UTF8, type),
            };
            if (origin != null) request.Headers.TryAddWithoutValidation("Origin", origin);
            return (await client.SendAsync(request)).StatusCode;
        }
        Assert.Equal(HttpStatusCode.OK, await Post(null, "application/json"));
        Assert.Equal(HttpStatusCode.OK, await Post("http://localhost:6274", "application/json"));
        Assert.Equal(HttpStatusCode.Forbidden, await Post("null", "application/json"));
        Assert.Equal(HttpStatusCode.Forbidden, await Post("https://example.com", "application/json"));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, await Post(null, "text/plain"));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, await Post(null, "application/x-www-form-urlencoded"));
    }

    [Fact]
    public void Shots_number_through_the_film()
    {
        var (film, problems) = FilmScript.Read("""
            {"name":"x","title":"t","scenes":[
              {"say":["One.","And more."],"views":[{"sentence":0,"camera":"close"},{"sentence":1,"camera":"wide"}]},
              {"say":["Last."]}]}
            """.Replace("One.", "Hello."), Catalogue);
        Assert.Empty(problems);
        Assert.Equal([[1, 2], [3]], ScriptOutline.Shots(film!));
    }
}
