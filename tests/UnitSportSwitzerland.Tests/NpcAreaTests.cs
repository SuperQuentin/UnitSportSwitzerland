using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using UnitSport.Adventure.Places;
using UnitSport.Core;
using UnitSport.Npc.Areas;
using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The NPC areas (#2346): the file, the tag rules at their thresholds, the figures, the assignment, the checker, the stage run twice, the catalogue.</summary>
public class NpcAreaTests
{
    // ---- the file ---------------------------------------------------------------------------------------------

    private static NpcAreaFile Sample() => new("gwr=2026 test",
        new[] { new NpcSource("b", "Second", 2024, "OPEN-BY", "https://b"), new NpcSource("a", "First", 2023, "terms_open", "https://a") },
        new[]
        {
            new NpcAreaRecord("q:2", NpcAreaKind.Quarter, "Hang", "Stadt", 1, "ZH", 47.376912, 8.541234, new[] { "lively", "city" }, new[] { "Bahnhof", "Zürichsee" },
                "A lively quarter.", new[] { new NpcFigure("population", 5012.5, 2024, "a", NpcFigureLevel.Area), new NpcFigure("jobs", 7, 2023, "b", NpcFigureLevel.Municipality) },
                new[] { new NpcCellRun(47376, 5694, 3), new NpcCellRun(47375, 5690, 2) }),
            new NpcAreaRecord("l:2:dorf", NpcAreaKind.Locality, "Dorf", "Dorf", 2, "BE", 46.5, 7.5, new[] { "village" }, Array.Empty<string>(), "",
                new[] { new NpcFigure("population", 300, 2024, "a", NpcFigureLevel.Area) }, new[] { new NpcCellRun(46500, 5000, 1) }),
        });

    private static byte[] Bytes(NpcAreaFile f)
    {
        using var ms = new MemoryStream();
        NpcAreaFormat.Write(ms, f);
        return ms.ToArray();
    }

    [Fact]
    public void FileRoundTripsAndShuffledRowsGiveTheSameBytes()
    {
        var file = Sample();
        var back = NpcAreaFormat.Read(new MemoryStream(Bytes(file)));
        Assert.Equal(2, back.Areas.Length);
        Assert.Equal("l:2:dorf", back.Areas[0].Id);                 // sorted by id
        var hang = back.Areas[1];
        Assert.Equal(NpcAreaKind.Quarter, hang.Kind);
        Assert.Equal(new[] { "city", "lively" }, hang.Tags);
        Assert.Equal(new[] { "Bahnhof", "Zürichsee" }, hang.Places);
        Assert.Equal(47.376912, hang.Lat, 6);
        Assert.Equal(5012.5, hang.Figures.First(f => f.Key == "population").Value);
        Assert.Equal(NpcFigureLevel.Municipality, hang.Figures.First(f => f.Key == "jobs").Level);
        Assert.Equal(new NpcCellRun(47375, 5690, 2), hang.Cells[0]);   // sorted by row
        Assert.Equal(new[] { "a", "b" }, back.Sources.Select(s => s.Id));

        var shuffled = new NpcAreaFile(file.Source, file.Sources.Reverse().ToArray(), file.Areas.Reverse()
            .Select(a => a with { Figures = a.Figures.Reverse().ToArray(), Cells = a.Cells.Reverse().ToArray(), Tags = a.Tags.Reverse().ToArray() }).ToArray());
        Assert.Equal(Bytes(file), Bytes(shuffled));
    }

    [Fact]
    public void FileBytesDoNotDependOnTheCulture()
    {
        var keep = CultureInfo.CurrentCulture;
        try
        {
            var inv = Bytes(Sample());
            CultureInfo.CurrentCulture = new CultureInfo("fr-FR");
            Assert.Equal(inv, Bytes(Sample()));
            Assert.Equal(5012.5, NpcAreaFormat.Read(new MemoryStream(inv)).Areas[1].Figures.First(f => f.Key == "population").Value);
        }
        finally { CultureInfo.CurrentCulture = keep; }
    }

    private static byte[] Gz(string text)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true)) gz.Write(Encoding.UTF8.GetBytes(text));
        return ms.ToArray();
    }

    [Fact]
    public void ReadRefusesAnotherVersionAndShortRowsAndSkipsUnknownRows()
    {
        Assert.Throws<InvalidDataException>(() => NpcAreaFormat.Read(new MemoryStream(Gz("# npc_areas v2 x\n"))));
        Assert.Throws<InvalidDataException>(() => NpcAreaFormat.Read(new MemoryStream(Gz("# npc_areas v10\n"))));
        Assert.Throws<InvalidDataException>(() => NpcAreaFormat.Read(new MemoryStream(Gz("# npc_areas v1 x\nS\ta\tTitle\n"))));
        Assert.Throws<InvalidDataException>(() => NpcAreaFormat.Read(new MemoryStream(Gz("# npc_areas v1 x\nF\t4\tpopulation\t3\t2024\ta\tArea\n"))));
        var f = NpcAreaFormat.Read(new MemoryStream(Gz("# npc_areas v1 x\nZ\twhatever\nS\ta\tTitle\t2024\tL\tu\n")));
        Assert.Single(f.Sources);
        Assert.Empty(f.Areas);
    }

    // ---- the tag rules ----------------------------------------------------------------------------------------

    private static readonly NpcAreaFacts Base = new(NpcAreaKind.Locality, "Dorf", "Dorf", 500, 20, 0, 0, 0, 0, false, false,
        new Dictionary<string, NpcFigure>(), new Dictionary<string, double>(), Array.Empty<string>());

    private static NpcFigure F(string key, double v, NpcFigureLevel level = NpcFigureLevel.Area) => new(key, v, 2024, "s", level);

    private static string[] TagsOf(NpcAreaFacts f, params NpcFigure[] figures) =>
        NpcAreaRules.Tags(f with { Figures = figures.ToDictionary(x => x.Key, StringComparer.Ordinal) });

    [Fact]
    public void SimpleRulesHoldAtTheirThreshold()
    {
        var atLeast = new (string Tag, string Key, double Min)[]
        {
            ("elderly", "share_65_plus", NpcAreaRules.ElderlyOver65), ("families", "share_under_20", NpcAreaRules.FamiliesUnder20),
            ("student", "share_20_29", NpcAreaRules.StudentYoung), ("single_households", "share_single_households", NpcAreaRules.SingleHouseholdShare),
            ("settled", "share_long_stay", NpcAreaRules.SettledLongStay), ("newcomers", "share_new_stay", NpcAreaRules.NewcomersNewStay),
            ("farming", "share_jobs_farming", NpcAreaRules.FarmingJobs), ("tourism", "share_jobs_hospitality", NpcAreaRules.TourismHospitality),
            ("industrial", "share_jobs_industry", NpcAreaRules.IndustrialJobs), ("old_houses", "share_before_1919", NpcAreaRules.OldHouses),
            ("new_homes", "share_since_2000", NpcAreaRules.NewHomes), ("houses", "share_single_family", NpcAreaRules.HousesSingleFamily),
        };
        foreach (var (tag, key, min) in atLeast)
        {
            Assert.Contains(tag, TagsOf(Base, F(key, min)));
            Assert.DoesNotContain(tag, TagsOf(Base, F(key, min - 0.001)));
        }
        var atMost = new (string Tag, string Key, double Max)[]
        {
            ("homes_scarce", "vacancy_rate", NpcAreaRules.HomesScarceVacancy), ("apartments", "share_single_family", NpcAreaRules.ApartmentsSingleFamily),
        };
        foreach (var (tag, key, max) in atMost)
        {
            Assert.Contains(tag, TagsOf(Base, F(key, max)));
            Assert.DoesNotContain(tag, TagsOf(Base, F(key, max + 0.001)));
        }
        // the GWR shares say nothing about a handful of buildings
        var few = Base with { ResidentialBuildings = NpcAreaRules.MinResidentialBuildings - 1 };
        Assert.DoesNotContain("old_houses", TagsOf(few, F("share_before_1919", 0.9)));
        Assert.Contains("old_houses", TagsOf(Base with { ResidentialBuildings = NpcAreaRules.MinResidentialBuildings }, F("share_before_1919", 0.9)));
    }

    [Fact]
    public void SettlementRules()
    {
        Assert.Contains("city", NpcAreaRules.Tags(Base with { Population = NpcAreaRules.CityPopulation }));
        Assert.DoesNotContain("city", NpcAreaRules.Tags(Base with { Population = NpcAreaRules.CityPopulation - 1 }));
        Assert.Contains("city", NpcAreaRules.Tags(Base with { Kind = NpcAreaKind.Quarter, Population = 500 }));
        Assert.Contains("hamlet", NpcAreaRules.Tags(Base with { Population = NpcAreaRules.HamletResidents - 1 }));
        Assert.Contains("village", NpcAreaRules.Tags(Base with { Population = NpcAreaRules.HamletResidents }));
        Assert.DoesNotContain("village", NpcAreaRules.Tags(Base with { Population = NpcAreaRules.HamletResidents - 1 }));
        Assert.DoesNotContain("village", NpcAreaRules.Tags(Base with { Population = null }));
        Assert.DoesNotContain("village", NpcAreaRules.Tags(Base with { Population = 20000 }));

        Assert.Contains("lively", TagsOf(Base, F("density_per_ha", NpcAreaRules.LivelyDensity), F("share_20_29", NpcAreaRules.LivelyYoung)));
        Assert.Contains("lively", TagsOf(Base, F("density_per_ha", NpcAreaRules.LivelyDensity), F("share_jobs_hospitality", NpcAreaRules.LivelyHospitality)));
        Assert.DoesNotContain("lively", TagsOf(Base, F("density_per_ha", NpcAreaRules.LivelyDensity - 1), F("share_20_29", 0.5)));
        Assert.DoesNotContain("lively", TagsOf(Base, F("density_per_ha", NpcAreaRules.LivelyDensity)));
        Assert.Contains("quiet", TagsOf(Base, F("density_per_ha", NpcAreaRules.QuietDensity)));
        Assert.DoesNotContain("quiet", TagsOf(Base, F("density_per_ha", NpcAreaRules.QuietDensity + 1)));
        Assert.DoesNotContain("quiet", TagsOf(Base, F("density_per_ha", 10), F("jobs_per_resident", NpcAreaRules.QuietJobsPerResident + 0.1)));

        Assert.Contains("old_town", NpcAreaRules.Tags(Base with { Name = "Altstadt" }));
        Assert.Contains("old_town", TagsOf(Base, F("share_before_1919", NpcAreaRules.OldTownBefore1919), F("density_per_ha", NpcAreaRules.OldTownDensity)));
        Assert.DoesNotContain("old_town", TagsOf(Base, F("share_before_1919", NpcAreaRules.OldTownBefore1919), F("density_per_ha", NpcAreaRules.OldTownDensity - 1)));

        Assert.Contains("tourism", NpcAreaRules.Tags(Base with { Hotels = NpcAreaRules.TourismHotels }));
        Assert.DoesNotContain("tourism", NpcAreaRules.Tags(Base with { Hotels = NpcAreaRules.TourismHotels - 1 }));
        Assert.DoesNotContain("tourism", NpcAreaRules.Tags(Base with { Hotels = NpcAreaRules.TourismHotels, ResidentialBuildings = 1000 }));
        Assert.Contains("farming", NpcAreaRules.Tags(Base with { Farms = NpcAreaRules.FarmBuildings, ResidentialBuildings = 20 }));
        Assert.DoesNotContain("farming", NpcAreaRules.Tags(Base with { Farms = NpcAreaRules.FarmBuildings - 1, ResidentialBuildings = 20 }));
        Assert.Contains("offices", TagsOf(Base, F("jobs_per_resident", NpcAreaRules.OfficesJobsPerResident), F("jobs", NpcAreaRules.OfficesJobs)));
        Assert.DoesNotContain("offices", TagsOf(Base, F("jobs_per_resident", NpcAreaRules.OfficesJobsPerResident), F("jobs", NpcAreaRules.OfficesJobs - 1)));
        Assert.DoesNotContain("offices", TagsOf(Base, F("jobs_per_resident", 3), F("jobs", 900), F("share_jobs_industry", 0.5)));
        Assert.Contains("lakeside", NpcAreaRules.Tags(Base with { HasLake = true }));
        Assert.Contains("station", NpcAreaRules.Tags(Base with { HasStation = true }));
    }

    [Fact]
    public void RentsRisingOnlyFromTheAreasOwnRents()
    {
        double before = 1000, now = before * (1 + NpcAreaRules.RentsRisingGrowth);
        Assert.Contains("rents_rising", TagsOf(Base, F("rent_median", now), F("rent_median_before", before)));
        Assert.DoesNotContain("rents_rising", TagsOf(Base, F("rent_median", now - 1), F("rent_median_before", before)));
        Assert.DoesNotContain("rents_rising", TagsOf(Base, F("rent_median", now)));
        Assert.DoesNotContain("rents_rising", TagsOf(Base, F("rent_median_before", before)));
        Assert.DoesNotContain("rents_rising", TagsOf(Base));
        Assert.DoesNotContain("rents_rising", TagsOf(Base, F("rent_median", 2000, NpcFigureLevel.Municipality), F("rent_median_before", 1000, NpcFigureLevel.Municipality)));
    }

    [Fact]
    public void CostlySafeAndSafetyTopicFollowTheirFigures()
    {
        var country = new Dictionary<string, double> { ["net_income_mean"] = 80000, ["offences_per_1000"] = 50 };
        var f = Base with { Country = country };
        Assert.Contains("costly", NpcAreaRules.Tags(f with { Figures = new Dictionary<string, NpcFigure> { ["net_income_mean"] = F("net_income_mean", 80000 * NpcAreaRules.CostlyIncomeRatio, NpcFigureLevel.Municipality) } }));
        Assert.DoesNotContain("costly", NpcAreaRules.Tags(f with { Figures = new Dictionary<string, NpcFigure> { ["net_income_mean"] = F("net_income_mean", 80000 * NpcAreaRules.CostlyIncomeRatio - 1) } }));
        Assert.Contains("costly", TagsOf(Base, F("rent_median", NpcAreaRules.CostlyRent)));
        Assert.DoesNotContain("costly", TagsOf(Base, F("rent_median", NpcAreaRules.CostlyRent - 1)));
        foreach (var low in new[] { F("net_income_mean", 1000), F("tertiary_share", 3), F("vacancy_rate", 5) })
            Assert.DoesNotContain(NpcAreaRules.Tags(f with { Figures = new Dictionary<string, NpcFigure> { [low.Key] = low } }), t => t is "poor" or "uneducated" or "foreign");

        NpcAreaFacts Offences(double v, NpcFigureLevel level) => f with { Figures = new Dictionary<string, NpcFigure> { ["offences_per_1000"] = F("offences_per_1000", v, level) } };
        Assert.Contains("safe", NpcAreaRules.Tags(Offences(50 * NpcAreaRules.SafeRatio, NpcFigureLevel.Municipality)));
        Assert.Contains("safe", NpcAreaRules.Tags(Offences(1, NpcFigureLevel.District)));
        Assert.DoesNotContain("safe", NpcAreaRules.Tags(Offences(50 * NpcAreaRules.SafeRatio + 1, NpcFigureLevel.Municipality)));
        Assert.DoesNotContain("safe", NpcAreaRules.Tags(Offences(1, NpcFigureLevel.Canton)));
        Assert.Contains("safety_topic", NpcAreaRules.Tags(Offences(50 * NpcAreaRules.SafetyTopicRatio, NpcFigureLevel.Municipality)));
        Assert.DoesNotContain("safety_topic", NpcAreaRules.Tags(Offences(50 * NpcAreaRules.SafetyTopicRatio, NpcFigureLevel.Canton)));
        Assert.DoesNotContain("safety_topic", NpcAreaRules.Tags(Offences(50 * NpcAreaRules.SafetyTopicRatio - 1, NpcFigureLevel.Municipality)));
        Assert.DoesNotContain("safe", NpcAreaRules.Tags(Base with { Figures = Offences(1, NpcFigureLevel.Municipality).Figures }));   // no country figure
    }

    [Fact]
    public void ACentreFullOfVisitorsGetsNeitherSafeNorSafetyTopic()
    {
        var country = new Dictionary<string, double> { ["offences_per_1000"] = 50 };
        NpcAreaFacts With(double offences, double jobsPerResident) => Base with { Country = country, Figures = new Dictionary<string, NpcFigure>
            { ["offences_per_1000"] = F("offences_per_1000", offences, NpcFigureLevel.District), ["jobs_per_resident"] = F("jobs_per_resident", jobsPerResident) } };
        Assert.Contains("safety_topic", NpcAreaRules.Tags(With(1454, NpcAreaRules.SafetyMaxJobsPerResident)));
        Assert.Contains("safe", NpcAreaRules.Tags(With(1, NpcAreaRules.SafetyMaxJobsPerResident)));
        var centre = NpcAreaRules.Tags(With(1454, NpcAreaRules.SafetyMaxJobsPerResident + 0.01));
        Assert.DoesNotContain("safety_topic", centre);
        Assert.DoesNotContain("safe", NpcAreaRules.Tags(With(1, NpcAreaRules.SafetyMaxJobsPerResident + 0.01)));
    }

    [Fact]
    public void TheFinestFigureWinsAndNothingIsAveraged()
    {
        var best = NpcAreaRules.Finest(new[]
        {
            F("offences_per_1000", 40, NpcFigureLevel.Country), F("offences_per_1000", 30, NpcFigureLevel.Canton), F("offences_per_1000", 20, NpcFigureLevel.Municipality),
            F("rent_median", 1500, NpcFigureLevel.Area), F("rent_median", 900, NpcFigureLevel.Country), F("vacancy_rate", 1.1, NpcFigureLevel.Country),
        });
        Assert.Equal(20, best["offences_per_1000"].Value);
        Assert.Equal(NpcFigureLevel.Municipality, best["offences_per_1000"].Level);
        Assert.Equal(1500, best["rent_median"].Value);
        Assert.Equal(NpcFigureLevel.Country, best["vacancy_rate"].Level);
        Assert.False(best.ContainsKey("income"));
    }

    // ---- hectares and assignment ------------------------------------------------------------------------------

    private static long[] Sums(params NpcHectare[] hs)
    {
        var s = new long[NpcAreaFigures.Slots];
        foreach (var h in hs) NpcAreaFigures.Add(s, h);
        return s;
    }

    private static NpcHectare Hect(int pop, int age20 = 0, int jobs = 0, int farming = 0, int age65 = 0) => new(0, 0, pop, 0, age20, age65, 0, 0, pop / 2, pop / 4, jobs, farming, 0, 0, 0);

    private static NpcMunicipality Pub(long pop, long age20, long jobs, long age65 = 0) =>
        new(1, "M", "ZH", new long[] { pop, 0, age20, age65, 0, 0, pop / 2, pop / 4, jobs, 0, 0, 0, 0 });

    [Fact]
    public void EveryColumnIsCalibratedAloneAndASmallAreaTakesTheMunicipalitysPublishedShares()
    {
        // the inflated hectare sums say 25 % aged 20-29 here, the municipality's own values say 14.3 / 8.7 of every 100 residents
        var published = Pub(1000, age20: 200, jobs: 500);
        var area = Sums(Hect(300, age20: 90, jobs: 100, farming: 50), Hect(100, age20: 10, jobs: 50));
        var muni = Sums(Hect(300, age20: 90, jobs: 100, farming: 50), Hect(100, age20: 10, jobs: 50), Hect(60, age20: 6, jobs: 10));
        var f = NpcAreaFigures.FromHectares(area, muni, published, 2024, 2023).ToDictionary(x => x.Key);
        double pop = 400 * (1000.0 / 460), age20 = 100 * (200.0 / 106);
        Assert.Equal(Math.Round(pop), f["population"].Value);
        Assert.Equal(Math.Round(age20 / pop, 4), f["share_20_29"].Value);
        Assert.NotEqual(0.25, f["share_20_29"].Value);
        Assert.Equal(NpcFigureLevel.Area, f["share_20_29"].Level);
        Assert.Equal(Math.Round(Math.Round(150 * (500.0 / 160)), 0), f["jobs"].Value);
        Assert.Equal(2023, f["jobs"].Year);
        Assert.Equal(NpcFigureLevel.Area, f["share_jobs_farming"].Level);
        Assert.False(f.ContainsKey("share_65_plus") && f["share_65_plus"].Value > 1);

        // a column the municipality publishes more of than its hectares sum to: the share is clamped to 1
        var clamp = NpcAreaFigures.FromHectares(Sums(Hect(400, age65: 10)), Sums(Hect(400, age65: 10)), Pub(1000, 0, 0, age65: 1500), 1, 1).ToDictionary(x => x.Key);
        Assert.Equal(1.0, clamp["share_65_plus"].Value);

        // under 100 residents: the published shares of the municipality, level Municipality
        var tiny = NpcAreaFigures.FromHectares(Sums(Hect(10, age20: 10, jobs: 1)), muni, published, 2024, 2023).ToDictionary(x => x.Key);   // 22 residents, 3 jobs
        Assert.Equal(NpcFigureLevel.Municipality, tiny["share_20_29"].Level);
        Assert.Equal(0.2, tiny["share_20_29"].Value);
        Assert.Equal(NpcFigureLevel.Municipality, tiny["share_jobs_farming"].Level);
        Assert.Equal(NpcFigureLevel.Municipality, tiny["jobs_per_resident"].Level);
        Assert.Equal(0.5, tiny["jobs_per_resident"].Value);
        Assert.Equal(NpcFigureLevel.Area, tiny["population"].Level);
        // factor 1 where the municipality publishes nothing
        var none = NpcAreaFigures.FromHectares(Sums(Hect(400)), Sums(Hect(400)), Pub(0, 0, 0), 1, 1).ToDictionary(x => x.Key);
        Assert.Equal(400, none["population"].Value);
        Assert.Empty(NpcAreaFigures.FromHectares(new long[NpcAreaFigures.Slots], new long[NpcAreaFigures.Slots], null, 1, 1));
    }

    [Fact]
    public void HectaresTakeTheAreaWithMostBuildingsElseTheNearestWithin500Metres()
    {
        long K(int e, int n) => NpcAreaCells.Key(e, n);
        var keys = new[] { K(10, 10), K(10, 10), K(10, 10), K(20, 20), K(20, 20), K(30, 30) };
        var best = NpcAreaAssign.BestPerKey(keys, new[] { 2, 1, 1, 3, 4, 5 });
        Assert.Equal(1, best[K(10, 10)]);
        Assert.Equal(3, best[K(20, 20)]);           // a tie: the lower area
        Assert.Equal(5, best[K(30, 30)]);

        Assert.Equal(1, NpcAreaAssign.HectareArea(best, 1000, 1000));
        Assert.Equal(1, NpcAreaAssign.HectareArea(best, 1000 + 500, 1000));                     // 5 hectares away
        Assert.Equal(-1, NpcAreaAssign.HectareArea(best, 1000 + 600, 1000));                    // dropped
        Assert.Equal(3, NpcAreaAssign.HectareArea(best, 2000, 2000 + 300));
        Assert.Equal(-1, NpcAreaAssign.HectareArea(best, 1000 + 400, 1000 + 400));              // 4 + 4 hectares: beyond 500 m
    }

    private static NpcQuarter Square(int number, string name, double e0, double n0, double size) =>
        MakeQuarter(number, name, 100, new[] { e0, n0, e0 + size, n0, e0 + size, n0 + size, e0, n0 + size, e0, n0 });

    private static NpcQuarter MakeQuarter(int number, string name, int bfs, double[] ring)
    {
        var q = new NpcQuarter { Number = number, Name = name, Bfs = bfs };
        q.Polygons.Add(new List<double[]> { ring });
        q.Measure();
        return q;
    }

    [Fact]
    public void BuildingsTakeTheirQuarterPolygonElseTheNearestAndSmallLocalitiesJoinTheLargest()
    {
        var quarters = new Dictionary<int, List<NpcQuarter>> { [100] = new() { Square(1, "West", 0, 0, 100), Square(2, "East", 100, 0, 100) } };
        var buildings = new List<NpcBuilding>
        {
            new(1, 100, 1110, 0, 0, 1, 50, 50), new(2, 100, 1110, 0, 0, 1, 150, 50), new(3, 100, 1110, 0, 0, 1, 300, 50),     // west, east, outside (nearest east)
        };
        var locality = new Dictionary<int, string>();
        int egid = 10;
        void Add(int count, string place, bool residential = true)
        {
            for (int i = 0; i < count; i++) { buildings.Add(new NpcBuilding(egid, 200, residential ? 1121 : 1271, 0, 0, 1, 1000 + egid, 1000)); if (place.Length > 0) locality[egid] = place; egid++; }
        }
        Add(NpcAreaAssign.SmallLocality, "Dorf");                      // exactly the line: stays
        Add(NpcAreaAssign.SmallLocality - 1, "Weiler");                 // under it: joins the largest
        Add(3, "Hof", residential: false);                              // no residents: joins
        Add(2, "");                                                     // no locality: joins
        var arr = buildings.ToArray();
        var ids = NpcAreaAssign.AreaIds(arr, locality, quarters, bfs => bfs == 200 ? "Gemeinde" : "Stadt", out var infos);
        Assert.Equal(new[] { "q:1", "q:2", "q:2" }, ids.Take(3));
        Assert.Equal(new[] { "l:200:dorf" }, ids.Skip(3).Distinct());
        Assert.Equal(NpcAreaKind.Quarter, infos["q:1"].Kind);
        Assert.Equal("Dorf", infos["l:200:dorf"].Name);
        Assert.Equal(3, infos.Count);

        // two localities over the line stay two; a municipality with none gets one area named after itself
        var two = new List<NpcBuilding>();
        var loc2 = new Dictionary<int, string>();
        for (int i = 0; i < 2 * NpcAreaAssign.SmallLocality; i++) { two.Add(new NpcBuilding(i + 1, 300, 1121, 0, 0, 1, 0, 0)); loc2[i + 1] = i % 2 == 0 ? "Öst" : "West"; }
        two.Add(new NpcBuilding(9999, 400, 1121, 0, 0, 1, 0, 0));
        NpcAreaAssign.AreaIds(two.ToArray(), loc2, quarters, bfs => "Ort" + bfs, out var infos2);
        Assert.Equal(new[] { "l:300:ost", "l:300:west", "l:400:ort400" }, infos2.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal("Öst", infos2["l:300:ost"].Name);
    }

    // ---- the checker ------------------------------------------------------------------------------------------

    [Fact]
    public void TheCheckerRefusesWhatItShould()
    {
        const string prompt = "Write about Hang in Zürich, Switzerland. Places there: Bahnhof.";
        Assert.Null(NpcAreaRules.Refusal("An old quarter near the Bahnhof.", prompt));
        Assert.Null(NpcAreaRules.Refusal("An old quarter. People walk to Zürich.", prompt));
        Assert.Contains("digit", NpcAreaRules.Refusal("About 5000 live here.", prompt));
        Assert.Contains("number word", NpcAreaRules.Refusal("Three cafes line the street.", prompt));
        Assert.Contains("number word", NpcAreaRules.Refusal("Thousands pass by.", prompt));
        Assert.Contains("unknown name", NpcAreaRules.Refusal("It is close to Bern.", prompt));
        Assert.Contains("judging", NpcAreaRules.Refusal("A rich quarter.", prompt));
        Assert.Contains("judging", NpcAreaRules.Refusal("Many immigrants live here.", prompt));
        Assert.Contains("judging", NpcAreaRules.Refusal("The Poor stay.", prompt));
        Assert.Equal("too long", NpcAreaRules.Refusal(new string('a', 301), prompt));
        Assert.Null(NpcAreaRules.Refusal(new string('a', 300), prompt));
        Assert.Equal("more than three sentences", NpcAreaRules.Refusal("An old quarter. People walk. Cafes open. Dogs bark.", prompt));
        Assert.Null(NpcAreaRules.Refusal("An old quarter! People walk?", prompt));
        Assert.Equal("empty", NpcAreaRules.Refusal("  ", prompt));
    }

    [Fact]
    public void ThePromptHasNoNumberIncomeCrimeOrEducation()
    {
        var facts = Base with { Name = "Hang", Municipality = "Stadt", Churches = 2, Hotels = 1, Places = new[] { "Bahnhof" } };
        string prompt = NpcAreaRules.Prompt(facts, new[] { "costly", "safe", "safety_topic", "quiet", "families", "station" });
        Assert.Contains("it is quiet", prompt);
        Assert.Contains("Bahnhof", prompt);
        Assert.DoesNotContain("costly", prompt);
        Assert.DoesNotContain("safe", prompt);
        Assert.False(prompt.Any(char.IsDigit));
    }

    [Fact]
    public void AClaimTheFactsDoNotMakeIsRefused()
    {
        string prompt = NpcAreaRules.Prompt(Base, new[] { "lakeside" });
        Assert.Null(NpcAreaRules.Refusal("Dorf lies by a lake.", prompt));
        Assert.Equal("nothing says quiet", NpcAreaRules.Refusal("Dorf is a quiet place.", prompt));
        Assert.Equal("nothing says school", NpcAreaRules.Refusal("There is a school.", prompt));
    }

    [Fact]
    public void ThePostsCantonIsNoPartOfTheName()
    {
        Assert.Equal("Kilchberg", NpcAreaAssign.WithoutCanton("Kilchberg ZH"));
        Assert.Equal("Le Châble", NpcAreaAssign.WithoutCanton("Le Châble"));
    }

    // ---- the model --------------------------------------------------------------------------------------------

    /// <summary>A model server on a free local port: answers the chat completions with the text for the request's seed.</summary>
    private sealed class FakeModel : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly Func<string, string> _text;
        private int _posts;

        public int Posts => _posts;
        public string Url => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

        public FakeModel(Func<string, string> text)
        {
            _text = text;
            _listener.Start();
            _ = Task.Run(async () =>
            {
                try { while (true) { var c = await _listener.AcceptTcpClientAsync(); _ = Task.Run(() => Serve(c)); } }
                catch (Exception) { /* stopped */ }
            });
        }

        private void Serve(TcpClient client)
        {
            using (client)
            {
                var s = client.GetStream();
                var head = new StringBuilder();
                while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal)) { int b = s.ReadByte(); if (b < 0) return; head.Append((char)b); }
                string first = head.ToString().Split("\r\n")[0];
                string json;
                if (first.StartsWith("POST", StringComparison.Ordinal))
                {
                    int length = int.Parse(head.ToString().Split("\r\n").First(l => l.StartsWith("Content-Length", StringComparison.OrdinalIgnoreCase)).Split(':')[1].Trim());
                    var body = new byte[length];
                    s.ReadExactly(body);
                    string prompt = JsonDocument.Parse(body).RootElement.GetProperty("messages")[0].GetProperty("content").GetString()!;
                    Interlocked.Increment(ref _posts);
                    string message = JsonSerializer.Serialize(new { description = _text(prompt) });
                    json = JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = message } } } });
                }
                else json = """{"data":[{"id":"fake-model"}]}""";
                var payload = Encoding.UTF8.GetBytes(json);
                var header = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {payload.Length}\r\nConnection: close\r\n\r\n");
                s.Write(header);
                s.Write(payload);
            }
        }

        public void Dispose() => _listener.Stop();
    }

    private static string TempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "npc-areas-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void RefusedTextsAreRetriedWithTheReasonAndRerunsAskNothing()
    {
        string dir = TempDir();
        try
        {
            string cache = Path.Combine(dir, "texts.tsv");
            const string prompt = "Write about Hang.";
            using var server = new FakeModel(p => !p.Contains("refused") ? "It has 5 parks." : p.Contains("(digit)") ? "It is near Bern." : "An old quarter.");
            using var model = new NpcAreaModel(server.Url, null);
            Assert.Equal("fake-model", model.Name);
            var texts = new NpcAreaTexts(model, cache);
            Assert.Equal("An old quarter.", texts.Describe(prompt));
            texts.Save();
            Assert.Equal((3, 1, 2), (server.Posts, texts.Accepted, texts.Refused));
            Assert.Equal(prompt + "\nYour last text was refused (digit): It has 5 parks.\nWrite it again without that.", NpcAreaTexts.Retry(prompt, "digit", "It has 5 parks."));

            var again = new NpcAreaTexts(model, cache);
            Assert.Equal("An old quarter.", again.Describe(prompt));
            Assert.Equal(3, server.Posts);
            Assert.Equal(0, again.Asked);

            string other = Path.Combine(dir, "other.tsv");
            using var stubborn = new FakeModel(_ => "Seven parks.");
            using var model2 = new NpcAreaModel(stubborn.Url, "m");
            var none = new NpcAreaTexts(model2, other);
            Assert.Equal("", none.Describe(prompt));
            Assert.Equal(2, stubborn.Posts);          // the third prompt equals the second: a model repeating itself is answered from the cache
            none.Save();
            Assert.Equal("", new NpcAreaTexts(model2, other).Describe(prompt));
            Assert.Equal(2, stubborn.Posts);          // the refusals are kept too
        }
        finally { SqliteConnection.ClearAllPools(); Directory.Delete(dir, true); }
    }

    [Fact]
    public void AnUnreachableModelGivesEmptyTexts()
    {
        var closed = new TcpListener(IPAddress.Loopback, 0);
        closed.Start();
        string url = $"http://127.0.0.1:{((IPEndPoint)closed.LocalEndpoint).Port}";
        closed.Stop();
        using var model = new NpcAreaModel(url, "m");
        var texts = new NpcAreaTexts(model, null);
        Assert.Equal("", texts.Describe("Write."));
        Assert.Equal("", texts.Describe("Write more."));
        Assert.True(texts.Down);
    }

    // ---- the stage --------------------------------------------------------------------------------------------

    private const string QuarterGeoJson = """
        {"type":"FeatureCollection","features":[
        {"type":"Feature","properties":{"GMDEQNR":100010,"NR":10,"NAME":"Altstadt","GMDE":100,"FLAECHE":16},"geometry":{"type":"Polygon","coordinates":[[[2600000,1200000],[2600400,1200000],[2600400,1200400],[2600000,1200400],[2600000,1200000]]]}},
        {"type":"Feature","properties":{"GMDEQNR":100020,"NR":20,"NAME":"Hang","GMDE":100,"FLAECHE":16},"geometry":{"type":"MultiPolygon","coordinates":[[[[2600400,1200000],[2600800,1200000],[2600800,1200400],[2600400,1200400],[2600400,1200000]]]]}}
        ]}
        """;

    /// <summary>Quartierstadt (100) with two quarters and a house beside them; Doerfli (200) with a village, a hamlet that joins it and a lake shore.</summary>
    private static (string Data, string Gwr) MakeInputs(string dir)
    {
        string data = Path.Combine(dir, "data");
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "sources.tsv"),
            "id\ttitle\tyear\tlicence\turl\nestv\tTax\t2022\tn/a\thttps://e\npks\tCrime\t2024\tn/a\thttps://p\nstatent\tSTATENT\t2023\tOPEN-BY\thttps://s\nstatpop\tSTATPOP\t2024\tOPEN-BY\thttps://p\n");
        File.WriteAllText(Path.Combine(data, "hectares.tsv"),
            "e\tn\tpop\tage0_19\tage20_29\tage65\tlong_stay\tnew_stay\thouseholds\tsingle_households\tjobs\tjobs_farming\tjobs_industry\tjobs_hospitality\tjobs_education\n" +
            "2600000\t1200000\t300\t60\t90\t30\t150\t30\t140\t70\t100\t0\t10\t20\t5\n" +
            "2600000\t1200300\t10\t1\t1\t1\t5\t1\t4\t2\t0\t0\t0\t0\t0\n" +
            "2600400\t1200000\t50\t10\t5\t10\t25\t5\t20\t5\t20\t0\t5\t5\t0\n" +
            "2602000\t1205000\t7\t1\t1\t1\t3\t1\t3\t1\t0\t0\t0\t0\t0\n" +
            "2605000\t1210000\t400\t100\t40\t80\t300\t30\t150\t30\t60\t30\t10\t10\t0\n" +
            "2606000\t1210000\t20\t4\t2\t5\t14\t2\t9\t2\t4\t2\t0\t0\t0\n" +
            "2650000\t1250000\t5\t1\t1\t1\t1\t1\t1\t1\t0\t0\t0\t0\t0\n");
        File.WriteAllText(Path.Combine(data, "municipalities.tsv"), "bfs\tname\tcanton\tpop\tage0_19\tage20_29\tage65\tlong_stay\tnew_stay\thouseholds\tsingle_households\tjobs\tjobs_farming\tjobs_industry\tjobs_hospitality\tjobs_education\n" +
            "100\tQuartierstadt\tZH\t20000\t4000\t3000\t3000\t12000\t2000\t9000\t4000\t9000\t100\t1000\t800\t500\n" +
            "200\tDoerfli\tBE\t1500\t300\t150\t300\t1000\t100\t600\t150\t400\t80\t60\t40\t20\n");
        File.WriteAllText(Path.Combine(data, "figures.tsv"),
            "level\tcode\tkey\tvalue\tyear\tsource\n" +
            "country\tCH\toffences_per_1000\t50\t2024\tpks\ncountry\tCH\tnet_income_mean\t80000\t2022\testv\n" +
            "district\t100:2\toffences_per_1000\t20\t2024\tpks\nmunicipality\t100\toffences_per_1000\t30\t2024\tpks\nmunicipality\t200\tnet_income_mean\t70000\t2022\testv\n" +
            "quarter\t100010\tnet_income_mean\t120000\t2022\testv\ncanton\tZH\toffences_per_1000\t45\t2024\tpks\n");
        File.WriteAllText(Path.Combine(data, "quarter_district.tsv"), "gmdeqnr\tdistrict_code\n100010\t100:1\n100020\t100:2\n");
        File.WriteAllText(Path.Combine(data, "quarters.geojson"), QuarterGeoJson);

        string gwr = Path.Combine(dir, "gwr.sqlite");
        using (var conn = new SqliteConnection($"Data Source={gwr}"))
        {
            conn.Open();
            void Exec(string sql) { using var c = conn.CreateCommand(); c.CommandText = sql; c.ExecuteNonQuery(); }
            Exec("create table building(EGID integer primary key, GGDENR integer, GGDENAME text, GDEKT text, GKODE real, GKODN real, GSTAT integer, GKLAS integer, GBAUJ integer, GBAUP integer, GANZWHG integer, GEXPDAT text)");
            Exec("create table entrance(EGID integer, EDID integer, STRSP integer, DPLZNAME text, primary key(EGID, EDID, STRSP))");
            var sb = new StringBuilder();
            int egid = 1;
            void B(int bfs, string name, string canton, double e, double n, int klas, int bauj, string? place, int status = 1004)
            {
                sb.Append(string.Create(CultureInfo.InvariantCulture, $"insert into building values({egid},{bfs},'{name}','{canton}',{e},{n},{status},{klas},{bauj},NULL,2,'2026-11-30');"));
                if (place != null) sb.Append($"insert into entrance values({egid},2,0,'Zweit');insert into entrance values({egid},1,0,'{place}');");
                egid++;
            }
            for (int i = 0; i < 12; i++) B(100, "Quartierstadt", "ZH", 2600050 + 25 * i, 1200100, 1121, 1900, null);
            for (int i = 0; i < 8; i++) B(100, "Quartierstadt", "ZH", 2600450 + 25 * i, 1200100, 1110, 2010, null);
            B(100, "Quartierstadt", "ZH", 2600900, 1200100, 1110, 2010, null);                // beside the quarters
            B(100, "Quartierstadt", "ZH", 2600100, 1200100, 1110, 2010, null, status: 1001);   // planned: not counted
            for (int i = 0; i < 70; i++) B(200, "Doerfli", "BE", 2605000 + 10 * i, 1210000, 1110, 1950, "Doerfli");
            for (int i = 0; i < 5; i++) B(200, "Doerfli", "BE", 2606000 + 10 * i, 1210000, 1121, 1960, "Weiler");
            Exec(sb.ToString());
        }
        SqliteConnection.ClearAllPools();
        return (data, gwr);
    }

    private static byte[] RunStage(string dir, string data, string gwr, string name, (double, double, double, double)? box = null, string? model = null, string? texts = null, StringBuilder? log = null, int exit = 0)
    {
        string outFile = Path.Combine(dir, name);
        var sink = new StringWriter();
        Assert.Equal(exit, NpcAreaStage.Run(new NpcAreaStage.Options(outFile, data, gwr, box, null, model, null, texts, sink)));
        log?.Append(sink);
        return File.ReadAllBytes(outFile);
    }

    [Fact]
    public void TheStageRunTwiceGivesTheSameBytes()
    {
        string dir = TempDir();
        try
        {
            var (data, gwr) = MakeInputs(dir);
            var log = new StringBuilder();
            var first = RunStage(dir, data, gwr, "a.tsv.gz", log: log);
            Assert.Equal(first, RunStage(dir, data, gwr, "b.tsv.gz"));
            Assert.Contains("2 hectares with 12 residents", log.ToString());
            Assert.Contains("3 areas (2 quarters, 1 localities)", log.ToString());

            var file = NpcAreaFormat.Read(new MemoryStream(first));
            Assert.Equal(new[] { "l:200:doerfli", "q:100010", "q:100020" }, file.Areas.Select(a => a.Id));
            Assert.All(file.Areas, a => Assert.Equal("", a.Description));
            Assert.Equal("gwr=2026", file.Source);
            Assert.Contains(file.Sources, s => s.Id == "gwr");                 // the stage names it itself when the folder does not

            var altstadt = file.Areas.Single(a => a.Id == "q:100010");
            var hang = file.Areas.Single(a => a.Id == "q:100020");
            var dorf = file.Areas.Single(a => a.Id == "l:200:doerfli");
            Assert.Contains("old_town", altstadt.Tags);                        // by its name
            Assert.Contains("city", altstadt.Tags);
            Assert.Contains("safe", altstadt.Tags);                            // 30 offences against 50: the municipality's own figure
            Assert.Contains("costly", altstadt.Tags);                          // its own income, 1.5 times the country's
            Assert.Equal(NpcFigureLevel.Area, altstadt.Figures.Single(f => f.Key == "net_income_mean").Level);
            Assert.Equal(NpcFigureLevel.District, hang.Figures.Single(f => f.Key == "offences_per_1000").Level);       // 100:2 beats the municipality's
            Assert.Equal(NpcFigureLevel.Municipality, altstadt.Figures.Single(f => f.Key == "offences_per_1000").Level);
            Assert.Equal(NpcFigureLevel.Country, hang.Figures.Single(f => f.Key == "net_income_mean").Level);
            Assert.Equal(1.0, altstadt.Figures.Single(f => f.Key == "share_before_1919").Value);
            Assert.Equal(1.0, hang.Figures.Single(f => f.Key == "share_since_2000").Value);
            Assert.Equal(8 + 1, hang.Figures.Single(f => f.Key == "buildings").Value);          // the house beside the quarters is Hang's
            Assert.Equal(75, dorf.Figures.Single(f => f.Key == "buildings").Value);              // Weiler joined: under 60 residential buildings
            Assert.Equal(150, dorf.Figures.Single(f => f.Key == "dwellings").Value);
            double pops = file.Areas.Where(a => a.Bfs == 100).Sum(a => a.Figures.Single(f => f.Key == "population").Value);
            Assert.InRange(pops, 19999, 20001);                                                  // rescaled to the municipality's published total
            Assert.Equal(1500, dorf.Figures.Single(f => f.Key == "population").Value, 1);

            // cells: every building's cell is its area's, and the lookup finds them
            var catalogue = new NpcAreaCatalogue(file);
            Assert.Equal("q:100010", catalogue.At(GlobalPos.FromLv95(2600050, 1200100, 500))?.Id);
            Assert.Equal("q:100020", catalogue.At(GlobalPos.FromLv95(2600900, 1200100, 500))?.Id);
            Assert.Equal("l:200:doerfli", catalogue.At(GlobalPos.FromLv95(2606010, 1210000, 500))?.Id);
            Assert.Null(catalogue.At(GlobalPos.FromLv95(2640000, 1240000, 500)));

            // a box keeps the municipalities with a building in it, whole
            var boxed = NpcAreaFormat.Read(new MemoryStream(RunStage(dir, data, gwr, "c.tsv.gz", box: (2600000, 1200000, 2600200, 1200200))));
            Assert.Equal(new[] { "q:100010", "q:100020" }, boxed.Areas.Select(a => a.Id));
            Assert.Equal("gwr=2026 box=2600000,1200000,2600200,1200200", boxed.Source);

            // an area's record is the same from a box run and a whole run, cells and figures included
            var whole = NpcAreaFormat.Read(new MemoryStream(first));
            foreach (var a in boxed.Areas)
                Assert.Equal(Bytes(new NpcAreaFile("", Array.Empty<NpcSource>(), new[] { whole.Areas.Single(w => w.Id == a.Id) })),
                    Bytes(new NpcAreaFile("", Array.Empty<NpcSource>(), new[] { a })));

            // the model going away: the file is still written, the exit code says the texts are incomplete
            var closed = new TcpListener(IPAddress.Loopback, 0);
            closed.Start();
            string gone = $"http://127.0.0.1:{((IPEndPoint)closed.LocalEndpoint).Port}";
            closed.Stop();
            var incomplete = NpcAreaFormat.Read(new MemoryStream(RunStage(dir, data, gwr, "d.tsv.gz", model: gone, exit: 3)));
            Assert.All(incomplete.Areas, a => Assert.Equal("", a.Description));
        }
        finally { SqliteConnection.ClearAllPools(); Directory.Delete(dir, true); }
    }

    [Fact]
    public void TheStageWithAFakeModelFillsTextsAndARerunAsksNothing()
    {
        string dir = TempDir();
        try
        {
            var (data, gwr) = MakeInputs(dir);
            string cache = Path.Combine(dir, "texts.tsv");
            using var server = new FakeModel(_ => "A place with old houses.");
            var withModel = RunStage(dir, data, gwr, "m1.tsv.gz", model: server.Url, texts: cache);
            Assert.Equal(3, server.Posts);
            var file = NpcAreaFormat.Read(new MemoryStream(withModel));
            Assert.All(file.Areas, a => Assert.Equal("A place with old houses.", a.Description));

            Assert.Equal(withModel, RunStage(dir, data, gwr, "m2.tsv.gz", model: server.Url, texts: cache));
            Assert.Equal(3, server.Posts);
            var without = NpcAreaFormat.Read(new MemoryStream(RunStage(dir, data, gwr, "none.tsv.gz")));
            Assert.All(without.Areas, a => Assert.Equal("", a.Description));
        }
        finally { SqliteConnection.ClearAllPools(); Directory.Delete(dir, true); }
    }

    // ---- the catalogue ----------------------------------------------------------------------------------------

    [Fact]
    public void TheCatalogueFindsTheAreaOfTheCellElseTheNearestWithinAKilometreElseNull()
    {
        var c = NpcAreaCatalogue.Fixture();
        Assert.Equal(3, c.Count);
        var here = c.At(GlobalPos.FromLv95(PoiCatalogue.FixtureE, PoiCatalogue.FixtureN, 500));
        Assert.Equal("l:0:fixture-meadows", here?.Id);
        Assert.Same(here, c.Resolve("l:0:fixture-meadows"));
        Assert.Null(c.Resolve("nowhere"));
        Assert.Equal("q:0001", c.At(GlobalPos.FromLv95(PoiCatalogue.FixtureE - 250, PoiCatalogue.FixtureN, 500))?.Id);   // three cells west
        Assert.Equal("l:0:fixture-meadows", c.At(GlobalPos.FromLv95(PoiCatalogue.FixtureE, PoiCatalogue.FixtureN + 450, 500))?.Id);   // beside the block: the nearest cell
        Assert.Null(c.At(GlobalPos.FromLv95(PoiCatalogue.FixtureE, PoiCatalogue.FixtureN + 2500, 500)));
        Assert.Null(NpcAreaCatalogue.Empty.At(GlobalPos.FromLv95(PoiCatalogue.FixtureE, PoiCatalogue.FixtureN, 500)));

        Assert.True(here!.Has("farming"));
        Assert.False(here.Has("city"));
        Assert.Equal(640, here.Figure("population")?.Value);
        Assert.Equal(NpcFigureLevel.Municipality, here.Figure("share_65_plus")?.Level);
        Assert.Null(here.Figure("rent_median"));
        Assert.Equal("A quiet village among farms.", here.Description);
        Assert.Equal(new[] { "Fixture Church" }, here.Places);
        Assert.Equal(0, NpcAreaCatalogue.FromEmbedded(typeof(NpcAreaTests).Assembly).Count);                       // this test build embeds none
    }
}
