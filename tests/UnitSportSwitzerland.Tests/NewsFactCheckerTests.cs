using System;
using System.Globalization;
using UnitSport.Npc.News;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The news fact checker (src/Npc/News/FactChecker.cs, linked in, #2347): the cases of tools/npc-eval/factcheck.py plus the English ones.</summary>
public class NewsFactCheckerTests
{
    const string Suffix = " SRF says.";

    static NewsFact Fact(string[] numbers, string[][] names, string what = "", string where = "", string when = "", string source = "SRF") => new()
    {
        Id = "t:1", What = what, Where = where, When = when, Numbers = numbers, Names = names, Source = source,
    };

    static NewsFact RoadFact => Fact(["19.12", "14:30", "3.5", "1200", "4.5"],
        [["Zürich"], ["Gotthard", "Gottardo"], ["St. Gallen"]], "Road closed", "Meiringen", "19 December, 08:00 to 16:00");

    static FactChecker.Result Run(string line, NewsFact f) => FactChecker.Check(line + Suffix, f);

    static NewsFact Nums(params string[] n) => Fact(n, []);

    public static TheoryData<string, string, string[], string[][], bool> PythonCases => new()
    {
        { "full line ok", "Am 19. Dezember um 14.30 Uhr, 3,5 km, 1'200 Leute, 4,5 % mehr, Zuerich, Gottardo und Sankt Gallen.", RoadFact.Numbers, RoadFact.Names, true },
        { "14.30 Uhr vs 14:30", "Um 14.30 Uhr am 19.12. in Zürich, Gotthard, St. Gallen: 3,5 km, 1200, 4.5", RoadFact.Numbers, RoadFact.Names, true },
        { "decimal comma vs point", "3,5 km", ["3.5"], [], true },
        { "thousand space", "1 200 Personen", ["1200"], [], true },
        { "thousand dot", "1.200 Personen", ["1200"], [], true },
        { "thousand narrow nbsp", "1 200 Personen", ["1200"], [], true },
        { "thousand nbsp", "1 200 Personen", ["1200"], [], true },
        { "14h30 french", "à 14h30", ["14:30"], [], true },
        { "ore 14 vs 14:00", "alle ore 14", ["14:00"], [], true },
        { "14 Uhr vs 14:00", "ab 14 Uhr", ["14:00"], [], true },
        { "date words fr", "le 19 décembre", ["19.12"], [], true },
        { "date words it", "il 1° gennaio", ["1.1"], [], true },
        { "accent name", "à Genève", [], [["Geneve", "Genf"]], true },
        { "missing time", "Am 19. Dezember in Zürich", ["19.12", "14:30"], [["Zürich"]], false },
        { "wrong number", "3,6 km", ["3.5"], [], false },
        { "missing name", "Alles gut", [], [["Chur"]], false },
        { "invented number", "3,5 km und 40 Leute", ["3.5"], [], false },
        { "invented date", "am 21. Dezember", ["19.12"], [], false },
        { "time parts not invented", "ab 14 Uhr", ["14:30"], [], false },
        { "name digits (A2) allowed", "Stau auf der A2, 12 km", ["12"], [["A2"]], true },
    };

    [Theory]
    [MemberData(nameof(PythonCases))]
    public void Python_selftest_cases(string label, string line, string[] numbers, string[][] names, bool ok)
    {
        var r = Run(line, Fact(numbers, names, "Road closed", "Meiringen", "19 December, 08:00 to 16:00"));
        Assert.True(ok == r.Ok, $"{label}: {r}");
    }

    [Fact]
    public void The_invented_and_missing_lists_name_the_culprits()
    {
        Assert.Equal(["40"], Run("3,5 km und 40 Leute", Nums("3.5")).Invented);
        Assert.Equal(["14:30"], Run("Um 14 Uhr", Nums("14:30")).Missing);
    }

    [Fact]
    public void The_source_must_be_named()
    {
        var r = FactChecker.Check("Es gibt ein Beben.", Fact([], [], source: "SRF"));
        Assert.Equal(["SRF"], r.Missing);
        Assert.False(r.Ok);
        Assert.True(FactChecker.Check("Laut srf gibt es ein Beben.", Fact([], [])).Ok);
    }

    [Fact]
    public void A_number_in_the_source_is_not_invented_and_a_leading_the_is_optional()
    {
        var f = Fact([], [], source: "the Swiss Seismological Service 24");
        Assert.True(FactChecker.Check("The Swiss Seismological Service 24 says so.", f).Ok);
        Assert.True(FactChecker.Check("Swiss Seismological Service 24 says so.", f).Ok);
    }

    [Theory]
    [InlineData("at 2:30 pm", "14:30")]
    [InlineData("at 2 pm", "14:00")]
    [InlineData("around 6 p.m.", "18:00")]
    [InlineData("from 8 am", "08:00")]
    [InlineData("at 12 am", "00:00")]
    [InlineData("at 12 pm", "12:00")]
    [InlineData("at 12:15 a.m.", "00:15")]
    [InlineData("at 2.30 PM", "14:30")]
    public void English_clock_times_are_times(string line, string time) =>
        Assert.True(Run(line, Nums(time)).Ok, Run(line, Nums(time)).ToString());

    [Fact]
    public void A_wrong_pm_time_is_both_missing_and_invented()
    {
        var r = Run("at 3 pm", Nums("14:00"));
        Assert.Equal(["14:00"], r.Missing);
        Assert.Equal(["3 pm"], r.Invented);
    }

    [Theory]
    [InlineData("two people were hurt", "2")]
    [InlineData("Twelve people were hurt", "12")]
    [InlineData("zero people were hurt", "0")]
    [InlineData("one person was hurt", "1")]
    public void A_number_word_satisfies_a_plain_number(string line, string n) =>
        Assert.True(Run(line, Nums(n)).Ok);

    [Fact]
    public void A_number_word_matching_no_fact_number_is_invented()
    {
        Assert.Equal(["five"], Run("five people were hurt", Nums()).Invented);
        var r = Run("three people were hurt", Nums("2"));
        Assert.Equal(["2"], r.Missing);
        Assert.Equal(["three"], r.Invented);
    }

    [Fact]
    public void One_is_a_pronoun_and_never_invented() =>
        Assert.True(Run("one can see the smoke from far away", Nums()).Ok);

    [Fact]
    public void Number_words_inside_other_words_are_not_numbers() =>
        Assert.True(Run("someone phoned the tension line", Nums()).Ok);

    [Theory]
    [InlineData("In Sankt Gallen")]
    [InlineData("in Saint Gallen")]
    [InlineData("in St. Gallen")]
    [InlineData("in St Gallen")]
    [InlineData("in ST. GALLEN")]
    public void St_Gallen_is_spelled_any_way(string line)
    {
        Assert.True(Run(line, Fact([], [["St. Gallen"]])).Ok);
        Assert.True(Run(line, Fact([], [["Sankt Gallen"]])).Ok);
    }

    [Fact]
    public void A_name_matches_whole_words_only() =>
        Assert.Equal(["Bern"], Run("in Bernex", Fact([], [["Bern"]])).Missing);

    [Fact]
    public void An_empty_line_misses_everything_and_invents_nothing()
    {
        var r = FactChecker.Check("", RoadFact);
        Assert.Equal(["19.12", "14:30", "3.5", "1200", "4.5", "Zürich", "Gotthard", "St. Gallen", "SRF"], r.Missing);
        Assert.Empty(r.Invented);
    }

    [Fact]
    public void A_french_swiss_machine_reads_the_same()
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("fr-CH");
            Assert.True(Run("Am 19. Dezember um 14.30 Uhr, 3,5 km, 1'200 Leute, 4,5 % mehr, Zuerich, Gottardo und Sankt Gallen.", RoadFact).Ok);
            Assert.True(Run("at 2:30 pm, two people", Nums("14:30", "2")).Ok);
            Assert.True(Run("I IS", Nums()).Ok);
        }
        finally { CultureInfo.CurrentCulture = old; }
    }

    [Fact]
    public void A_hostile_line_returns_quickly()
    {
        var line = new string('1', 50_000) + string.Concat(System.Linq.Enumerable.Repeat("1 ", 20_000)) + new string('9', 100_000);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = Run(line, Nums());
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(20));
        Assert.False(r.Ok);
    }

    [Theory]
    [InlineData("It will be between -3 and 4 degrees", true)]
    [InlineData("It will be between minus three and four degrees", true)]
    [InlineData("It will be between \u22123 and 4 degrees", true)]
    [InlineData("From 3 degrees below zero up to 4", true)]
    [InlineData("It will be between 3 and 4 degrees", false)]
    [InlineData("It will be between -3 and -4 degrees", false)]
    public void A_frost_keeps_its_minus_sign(string line, bool ok)
    {
        var r = Run(line, Fact(["-3", "4"], [], what: "it will be between -3 and 4 degrees"));
        Assert.True(ok == r.Ok, r.ToString());
    }

    [Fact]
    public void A_dash_in_a_range_is_no_minus_sign()
    {
        Assert.True(Run("8 - 10 people, or 8-10", Nums("8", "10")).Ok);
        Assert.True(Run("the Aigle-Leysin road, 8 km", Nums("8")).Ok);
    }

    [Fact]
    public void An_impossible_time_is_invented() => Assert.Equal(["13 pm"], Run("at 13 pm", Nums()).Invented);
}
