using System.Linq;
using UnitSport.Terrain.Format;
using UnitSport.Trailer;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The film scripts of #3571: an outside AI writes them, so every mistake is found and says how to mend it.</summary>
public class FilmScriptTests
{
    private static readonly FilmCatalogue Catalogue = new(["Happy", "Wink"], ["Wave", "Clap"],
        [new("battery", "a battery", [0.3, 0.55, 0.15]), new("car", "a car", [4.2], OutdoorsOnly: true)],
        new PlaceIndex { Places = [new Place { Name = "Zermatt", Canton = "VS", E = 2624000, N = 1096500 }] });

    private static string Film(string scene, string name = "test-film", string sources = "[]") =>
        $$"""{"name":"{{name}}","title":"A test","sources":{{sources}},"scenes":[{{scene}}]}""";

    private static string Said(string text, string more = "") => $$"""{"say":["{{text}}"]{{(more.Length > 0 ? "," + more : "")}}}""";

    private static string[] Problems(string json) => FilmScript.Read(json, Catalogue).Problems.Select(p => p.ToString()).ToArray();

    private static void Only(string json, string where, string mention)
    {
        var (film, problems) = FilmScript.Read(json, Catalogue);
        Assert.Null(film);
        var p = Assert.Single(problems);
        Assert.Equal(where, p.Where);
        Assert.Contains(mention, p.Message);
    }

    [Fact]
    public void A_full_scene_is_read()
    {
        var (film, problems) = FilmScript.Read(Film("""
            {"say":["A battery carries| noon into the night.","Now 70 percent stays at home."],"hold":1,"night":true,
             "views":[{"sentence":0,"camera":"near","push":0.2},{"sentence":1,"camera":"board"}],
             "host":[{"on":"0","face":"Happy","gesture":"Wave"},{"on":"1:stays +0.2","face":"Wink"}],
             "props":[{"prop":"battery","at":"table-left","enter":"0:battery","motion":"slide","to":"table-right","move":"1"}],
             "flows":[{"from":"table-left","to":"table-right","colour":"green","on":"0:noon"}],
             "board":[{"on":"1:70","draw":"number","value":"70 %","label":"at home","colour":"green"}],
             "sounds":[{"on":"1","name":"ping"}],"sources":["s"]}
            """, sources: """[{"id":"s","text":"A source","url":"https://example.org/a"}]"""), Catalogue);
        Assert.Empty(problems);
        var scene = Assert.Single(film!.Scenes);
        Assert.Equal("test-film", film.Name);
        Assert.Equal(new ScriptCue(1, "stays", 0.2), scene.Host[1].On);
        Assert.Equal("table-right", scene.Props[0].To);
    }

    [Fact]
    public void A_place_is_found_by_name()
    {
        var (film, problems) = FilmScript.Read(Film(Said("Hello there.", "\"where\":{\"place\":\"zermatt\",\"heading\":180}")), Catalogue);
        Assert.Empty(problems);
        var where = film!.Scenes[0].Where!;
        Assert.Equal(("Zermatt", 2624000d, 1096500d, "clear"), (where.Place, where.East, where.North, where.Weather));
    }

    [Fact]
    public void Every_problem_is_reported_at_once()
    {
        var problems = Problems("""{"name":"Bad Name","scenes":[{"say":["Hi."],"host":[{"on":"3","face":"Smile"}],"colour":1}]}""");
        Assert.Equal(5, problems.Length);
        Assert.Contains(problems, p => p.StartsWith("name:") && p.Contains("slug"));
        Assert.Contains(problems, p => p.StartsWith("title:") && p.Contains("missing"));
        Assert.Contains(problems, p => p.StartsWith("scenes[0].host[0].on:") && p.Contains("sentence 3"));
        Assert.Contains(problems, p => p.StartsWith("scenes[0].host[0].face:") && p.Contains("Happy, Wink"));
        Assert.Contains(problems, p => p.StartsWith("scenes[0].colour:") && p.Contains("unknown member"));
    }

    [Theory]
    [InlineData("../../x")]
    [InlineData("a b")]
    [InlineData("-x")]
    [InlineData("a\\nb")]
    [InlineData("solar")]
    [InlineData("nul")]
    public void A_name_that_is_no_folder_of_its_own_is_refused(string name) =>
        Assert.Contains(Problems(Film(Said("Hi."), name)), p => p.StartsWith("name:"));

    [Theory]
    [InlineData("\"colour\":1", "scenes[0].colour", "unknown member")]
    [InlineData("\"props\":[{\"prop\":\"rocket\",\"at\":\"table-left\"}]", "scenes[0].props[0].prop", "battery")]
    [InlineData("\"props\":[{\"prop\":\"car\",\"at\":\"table-left\"}]", "scenes[0].props[0].prop", "outdoors")]
    [InlineData("\"props\":[{\"prop\":\"battery\",\"at\":\"left\"}]", "scenes[0].props[0].at", "table-left")]
    [InlineData("\"props\":[{\"prop\":\"battery\",\"at\":\"table-left\"},{\"prop\":\"battery\",\"at\":\"table-left\"}]", "scenes[0].props[1].at", "already holds")]
    [InlineData("\"host\":[{\"on\":\"0:moon\"}]", "scenes[0].host[0].on", "not in sentence 0")]
    [InlineData("\"views\":[{\"sentence\":0,\"camera\":\"orbit\"}]", "scenes[0].views[0].camera", "close, table")]
    [InlineData("\"hold\":1e400", "scenes[0].hold", "number")]
    [InlineData("\"hold\":\"2\"", "scenes[0].hold", "number")]
    [InlineData("\"sounds\":[{\"on\":\"0\",\"name\":\"boom\"}]", "scenes[0].sounds[0].name", "pop, ding")]
    [InlineData("\"board\":[{\"on\":\"0\",\"draw\":\"text\",\"text\":\"one more very long board line\"}]", "scenes[0].board[0].text", "five words")]
    [InlineData("\"sources\":[\"nope\"]", "scenes[0].sources", "no source")]
    [InlineData("\"where\":{\"at\":[2600000,2000000],\"heading\":0}", "scenes[0].where.at", "outside Switzerland")]
    [InlineData("\"where\":{\"place\":\"Zerm\",\"heading\":0}", "scenes[0].where.place", "Did you mean: Zermatt")]
    public void A_mistake_says_where_and_what_is_allowed(string member, string where, string mention) =>
        Only(Film(Said("The sun is out.", member)), where, mention);

    [Theory]
    [InlineData("It gives 30 percent.")]
    [InlineData("It saves half your power.")]
    [InlineData("Thousands do this.")]
    public void A_figure_needs_a_source(string said) => Only(Film(Said(said)), "scenes[0].sources", "source");

    [Fact]
    public void A_caption_must_fit_the_tall_frame()
    {
        Only(Film(Said("This caption goes on and on and never stops for breath at all.")), "scenes[0].say[0]", "split it");
        Assert.Empty(Problems(Film(Said("This caption goes on and on| and never stops for breath at all."))));
        Only(Film(Said("Go.| Go.")), "scenes[0].say[0]", "repeat");
        Only(Film(Said("One roof|and the next.")), "scenes[0].say[0]", "space");
    }

    [Fact]
    public void A_film_has_a_length_and_a_size()
    {
        string long_ = Said("This sentence is there to take up its time.");
        var film = Film(string.Join(",", Enumerable.Repeat(long_.Replace("\"]}", "\"],\"hold\":5}"), 14)));
        Assert.Contains(Problems(film), p => p.Contains("at most 70"));
        Assert.Contains(Problems(Film(string.Join(",", Enumerable.Repeat(long_, 15)))), p => p.StartsWith("scenes:") && p.Contains("at most 14"));
        Assert.Contains(Problems(new string(' ', FilmScript.MaxBytes + 1)), p => p.Contains("larger"));
        Assert.Contains(Problems("{" + new string('[', 40)), p => p.Contains("not valid JSON"));
        Assert.Contains(Problems("[]"), p => p.Contains("must be an object"));
    }
}
