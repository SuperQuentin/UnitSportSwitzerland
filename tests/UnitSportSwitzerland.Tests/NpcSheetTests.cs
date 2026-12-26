using UnitSport.Adventure.Errands;
using UnitSport.Adventure.Places;
using UnitSport.Core;
using UnitSport.Npc;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>Character and group sheets (#2344): the same seed and place give the same person, and a group shares what it must.</summary>
public class NpcSheetTests
{
    private static readonly NpcTables Tables = NpcTables.Parse(File.ReadAllText(Path.Combine(Root(), "assets", "npc", "people.json")));
    private static readonly PoiCatalogue Pois = PoiCatalogue.Fixture();
    private static readonly GlobalPos Start = GlobalPos.FromLv95(PoiCatalogue.FixtureE, PoiCatalogue.FixtureN, 900);
    private static readonly NpcPlace Village = NpcPlace.At(Start, "VS", "fr", Pois);
    private static readonly NpcMoment Morning = new(new DateOnly(2026, 6, 17), 9);

    private static string Root()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "UnitSportSwitzerland.csproj"))) dir = Path.GetDirectoryName(dir);
        return dir!;
    }

    /// <summary>A sheet as text: records compare their lists by reference.</summary>
    private static string Text(NpcSheet s) => $"{s.ForPrompt()}|{s.Seed}|{s.Role}|{s.Status}|{s.Home}";

    private static string Person(NpcSheet s) => Text(s).Split('\n')[0];

    /// <summary>Places unlike each other, so the rules below meet every table.</summary>
    private static IEnumerable<NpcPlace> Places()
    {
        yield return Village;
        yield return NpcPlace.At(Start, "BE", "de", PoiCatalogue.Empty);
        yield return NpcPlace.At(GlobalPos.FromLv95(PoiCatalogue.FixtureE, PoiCatalogue.FixtureN, 2400), "GR", "rm", Pois);
        yield return NpcPlace.At(GlobalPos.FromLv95(PoiCatalogue.FixtureE, PoiCatalogue.FixtureN, 300), "TI", "it", Pois);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void TheShippedTablesHaveNoProblems() => Assert.Empty(Tables.Problems());

    [Trait("Reads", "Repo")]
    [Fact]
    public void ProblemsNamesWhatIsWrong()
    {
        var bad = Tables with
        {
            Jobs = [new() { Text = "ice cream seller", If = ["season:summer"] }, new() { Text = "guard of {volcano}" }, new() { Text = "x", If = ["weather:rain"] }],
        };
        var problems = bad.Problems();
        Assert.Contains(problems, p => p.Contains("season:summer") && p.Contains("with the clock"));
        Assert.Contains(problems, p => p.Contains("volcano"));
        Assert.Contains(problems, p => p.Contains("weather:rain"));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void TheSameSeedAndPlaceGiveTheSameSheet()
    {
        for (ulong seed = 1; seed <= 200; seed++)
            Assert.Equal(Text(NpcSheet.Draw(seed, Village, Morning, Tables)),
                Text(NpcSheet.Draw(seed, NpcPlace.At(Start, "VS", "fr", PoiCatalogue.Fixture()), Morning, Tables)));
    }

    [Fact]
    public void ADrawIsTheSameInEveryBuild()
    {
        // pinned: a peer on another machine or runtime draws exactly this roll
        Assert.Equal(0.7524824746254747, NpcTables.Roll(42, "age"));
        Assert.NotEqual(NpcTables.Roll(42, "age"), NpcTables.Roll(42, "job"));
        Assert.NotEqual(NpcTables.Roll(42, "age"), NpcTables.Roll(43, "age"));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void SeedsGiveDifferentPeople() =>
        Assert.True(Enumerable.Range(1, 500).Select(i => Person(NpcSheet.Draw((ulong)i, Village, Morning, Tables))).Distinct().Count() > 495);

    [Trait("Reads", "Repo")]
    [Fact]
    public void TheClockMovesTheDayNeverThePerson()
    {
        var christmas = new NpcMoment(new DateOnly(2026, 12, 19), 23, ["christmas", "christmasmarket"]);
        int moved = 0;
        for (ulong seed = 1; seed <= 200; seed++)
        {
            var summer = NpcSheet.Draw(seed, Village, Morning, Tables);
            var winter = NpcSheet.Draw(seed, Village, christmas, Tables);
            Assert.Equal(summer.Traits, winter.Traits);
            Assert.Equal((summer.Name, summer.Age, summer.Job, summer.Home, summer.Opinion), (winter.Name, winter.Age, winter.Job, winter.Home, winter.Opinion));
            if (summer.Activity != winter.Activity) moved++;
        }
        Assert.True(moved > 150, $"{moved} of 200 do something else on a winter night");
        Assert.Contains(Enumerable.Range(1, 200), i => NpcSheet.Draw((ulong)i, Village, christmas, Tables).Topics.Contains("the Christmas market"));
        Assert.DoesNotContain(Enumerable.Range(1, 200), i => NpcSheet.Draw((ulong)i, Village, Morning, Tables).Topics.Contains("the Christmas market"));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void WithinAPartOfTheDayNothingChanges() =>
        Assert.Equal(Text(NpcSheet.Draw(7, Village, Morning, Tables)), Text(NpcSheet.Draw(7, Village, Morning with { Hour = 10.9 }, Tables)));

    [Trait("Reads", "Repo")]
    [Fact]
    public void EverySheetIsFilledAndFitsItself()
    {
        foreach (var place in Places())
            for (ulong seed = 1; seed <= 400; seed++)
            {
                var s = NpcSheet.Draw(seed, place, Morning, Tables);
                foreach (string field in new[] { s.FirstName, s.Surname, s.Language, s.Greeting, s.Status, s.Job, s.Opinion, s.Mood, s.Goal, s.Activity })
                    Assert.False(string.IsNullOrWhiteSpace(field), s.ForPrompt());
                Assert.InRange(s.Traits.Count, 2, 3);
                Assert.Equal(s.Traits.Count, s.Traits.Distinct().Count());
                Assert.InRange(s.Topics.Count, 1, 2);
                Assert.DoesNotContain("{", s.ForPrompt());
                Assert.InRange(s.Age, 18, 85);
                if (s.Job.StartsWith("retired")) Assert.True(s.Age >= 65);
                Assert.False(s.Traits.Contains("chatty") && s.Traits.Contains("a person of few words"));
                // whoever lives here greets as the region does
                if (s.Status != "tourist") Assert.Equal(Tables.Names[place.Language].Greeting, s.Greeting);
            }
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void APromptKeepsTheNpcInEnglish()
    {
        // measured on Raon-1 nano: a sheet that names the NPC's own language gets its answers in it
        var sheet = NpcSheet.Draw(1, Village, Morning, Tables) with { Language = "French", Greeting = "Bonjour" };
        Assert.Contains("only English", sheet.ForPrompt());
        Assert.Contains("\"Bonjour\"", sheet.ForPrompt());
        Assert.DoesNotContain("French", sheet.ForPrompt());
    }

    [Fact]
    public void AWeightIsAShare()
    {
        NpcRow[] rows = [new() { Text = "rare", Weight = 1 }, new() { Text = "common", Weight = 9 }, new() { Text = "elsewhere", Weight = 90, If = ["near:lake"] }];
        var none = new HashSet<string>();
        var names = new Dictionary<string, string>();
        int rare = 0;
        for (ulong seed = 0; seed < 10_000; seed++)
        {
            var row = NpcTables.Pick(rows, NpcTables.Roll(seed, "x"), none, 30, names)!;
            Assert.NotEqual("elsewhere", row.Text);
            if (row.Text == "rare") rare++;
        }
        Assert.InRange(rare, 850, 1150);
    }

    [Fact]
    public void ConditionsAreAllOfTheListAndAnyOfABar()
    {
        var tags = new HashSet<string> { "lang:de", "near:lake" };
        Assert.True(NpcTables.Fits(["lang:de", "near:hut|near:lake"], ["alt:high"], tags));
        Assert.False(NpcTables.Fits(["lang:de", "near:hut"], [], tags));
        Assert.False(NpcTables.Fits([], ["near:hut|near:lake"], tags));
        Assert.Equal("up to Rigi", NpcTables.Fill("up to {peak}", new Dictionary<string, string> { ["peak"] = "Rigi" }));
        Assert.Null(NpcTables.Fill("up to {peak}", new Dictionary<string, string>()));
    }

    [Fact]
    public void APlaceIsItsSurroundings()
    {
        Assert.Contains("canton:VS", Village.Tags);
        Assert.Contains("lang:fr", Village.Tags);
        Assert.Contains("alt:mid", Village.Tags);
        Assert.Contains("near:peak", Village.Tags);
        Assert.Contains("near:lake", Village.Tags);
        Assert.Contains("settled:village", Village.Tags);
        Assert.Equal("Fixture Peak", Village.Names["peak"]);
        Assert.Equal("Fixture Bus Stop", Village.Name);
        Assert.DoesNotContain(Village.Tags, t => t.StartsWith("cover:"));
        var empty = NpcPlace.At(Start, "", "de", PoiCatalogue.Empty, cover: CoverClass.Vineyard);
        Assert.Equal(["alt:mid", "cover:vines", "lang:de", "settled:remote"], empty.Tags.Order());
        Assert.Equal("", empty.Name);
    }

    private sealed class OldTown : INpcAreas
    {
        public NpcArea? At(GlobalPos at) => new("Altstadt", "Narrow lanes.", ["old-town"]);
    }

    [Fact]
    public void TheAreaDataAddsItsTags()
    {
        var place = NpcPlace.At(Start, "VS", "fr", Pois, new OldTown());
        Assert.Contains("area:old-town", place.Tags);
        Assert.Equal("Altstadt", place.Area!.Name);
    }

    [Theory]
    [InlineData(2026, 12, 1, 4.9, "winter", "night")]
    [InlineData(2026, 3, 1, 5, "spring", "morning")]
    [InlineData(2026, 8, 31, 13.9, "summer", "midday")]
    [InlineData(2026, 9, 1, 18, "autumn", "evening")]
    public void AMomentHasASeasonAndAPartOfTheDay(int y, int m, int d, double hour, string season, string part)
    {
        var moment = new NpcMoment(new DateOnly(y, m, d), hour);
        Assert.Equal((season, part), (moment.Season, moment.DayPart));
    }

    // ---- givers ---------------------------------------------------------------------------------------

    [Trait("Reads", "Repo")]
    [Fact]
    public void AGiverIsThePersonItsDialogueNames()
    {
        foreach (var giver in GiverCatalogue.Fixture().All)
        {
            var sheet = NpcSheet.ForGiver(giver, Pois, Morning, Tables);
            string shown = GiverNames.For(giver.Id, giver.Kind, giver.Canton);
            Assert.Contains(sheet.Surname, shown);
            Assert.Equal(sheet.Female, shown.StartsWith("Mme") || shown.StartsWith("Frau") || shown.StartsWith("Sig.ra"));
            Assert.Equal(GiverNames.Greeting(giver.Canton, giver.Id), sheet.Greeting);
            Assert.Equal(GiverNames.Role(giver.Kind, "de"), sheet.Job);
            Assert.Equal("local", sheet.Status);
        }
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void EveryPeerDrawsTheSameGiver()
    {
        // two peers, each with a catalogue of its own
        var here = GiverCatalogue.Fixture();
        var there = GiverCatalogue.Fixture();
        foreach (var giver in here.All)
            Assert.Equal(Text(NpcSheet.ForGiver(giver, Pois, Morning, Tables)),
                Text(NpcSheet.ForGiver(there.Resolve(giver.Id)!, PoiCatalogue.Fixture(), Morning, NpcTables.Parse(File.ReadAllText(Path.Combine(Root(), "assets", "npc", "people.json"))))));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void EveryGiverKindWorksAtItsTrade()
    {
        foreach (var giver in GiverCatalogue.Fixture().All)
            for (int day = 0; day < 60; day++)
                Assert.NotEqual("on the way to work", NpcSheet.ForGiver(giver, Pois, new NpcMoment(new DateOnly(2026, 1, 1).AddDays(day), 8), Tables).Activity);
    }

    // ---- groups ---------------------------------------------------------------------------------------

    [Trait("Reads", "Repo")]
    [Fact]
    public void AGroupSharesWhatItMust()
    {
        var kinds = new HashSet<string>();
        foreach (var place in Places())
            for (ulong seed = 1; seed <= 300; seed++)
            {
                int size = 2 + (int)(seed % 4);
                var g = NpcGroup.Draw(seed, place, Morning, size, Tables);
                kinds.Add(g.Kind);
                Assert.Equal(size, g.Members.Count);
                Assert.Equal(size, g.Members.Select(m => m.Seed).Distinct().Count());
                Assert.Equal(size, g.Members.Select(m => m.FirstName).Distinct().Count());
                Assert.DoesNotContain("{", g.Label + g.Topic);
                foreach (var m in g.Members)
                {
                    Assert.Equal((g.Home, g.Language, g.Status), (m.Home, m.Language, m.Status));
                    Assert.Equal(g.Topic, m.Topics[0]);
                    Assert.Equal(g.Members[0].Activity, m.Activity);
                    Assert.NotEqual("", m.Role);
                }
                if (g.Kind == "family") Assert.Single(g.Members.Select(m => m.Surname).Distinct());
                if (g.Kind == "colleagues") Assert.Single(g.Members.Select(m => m.Job).Distinct());
                else Assert.True(g.Members.Select(m => m.Traits[0] + m.Opinion + m.Age).Distinct().Count() > 1, "each member varies");
            }
        Assert.Equal(Tables.Groups.Select(g => g.Text).Order(), kinds.Order());
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void AFamilysAgesFit()
    {
        for (ulong seed = 1; seed <= 600; seed++)
        {
            var g = NpcGroup.Draw(seed, Village, Morning, 5, Tables);
            if (g.Kind != "family") continue;
            int Age(string role) => g.Members.Single(m => m.Role == role).Age;
            Assert.InRange(Age("mother") - Math.Max(Age("daughter"), Age("son")), 20, 45);
            Assert.True(Age("grandmother") - Math.Max(Age("mother"), Age("father")) >= 18);
        }
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void TheSameSeedGivesTheSameGroup()
    {
        for (ulong seed = 1; seed <= 100; seed++)
        {
            var a = NpcGroup.Draw(seed, Village, Morning, 3, Tables);
            var b = NpcGroup.Draw(seed, Village, Morning, 3, Tables);
            Assert.Equal((a.Label, a.Topic), (b.Label, b.Topic));
            Assert.Equal(a.Members.Select(Text), b.Members.Select(Text));
            Assert.Equal(a.ForPrompt(a.Members[0]), b.ForPrompt(b.Members[0]));
            Assert.DoesNotContain(a.Members[0].FirstName, a.ForPrompt(a.Members[0]));
        }
    }

    [Fact]
    public void WithoutTablesThereIsStillSomebody()
    {
        var none = new NpcTables();
        Assert.NotEqual("", NpcSheet.Draw(1, Village, Morning, none).FirstName);
        Assert.Equal(3, NpcGroup.Draw(1, Village, Morning, 3, none).Members.Count);
    }
}
