using System.Globalization;

namespace UnitSport.Map.Engines;

/// <summary>Where a build's sources are; only read. <see cref="Buildings"/> are the sheets (or the one GeoPackage) of the region.</summary>
public sealed record Sources(string Tlm, string Gwr, string OsmPbf, string Alti, IReadOnlyList<string> Buildings,
    string? RouteKeys = null, string? Bathy = null, string? Lwb = null, string? Surface = null, string? Cadastre = null, string? Canton = null);

/// <summary>What a pass's arguments are made of: our own paths, numbers and the sources.</summary>
public sealed record PassContext(string Region, string Temp, string Cache, (int E0, int N0, int E1, int N1) Box, int Jobs, Sources Sources, IReadOnlyDictionary<string, string> Options)
{
    public string BoxText => string.Create(CultureInfo.InvariantCulture, $"{Box.E0},{Box.N0},{Box.E1},{Box.N1}");
    public string JobsText => Jobs.ToString(CultureInfo.InvariantCulture);
    public string AltiCache => Path.Combine(Cache, "alti");
}

/// <param name="Needs">Passes that have to run before this one.</param>
/// <param name="Before">Passes this one has to come before.</param>
/// <param name="Keep">Whether its result is kept as a snapshot: after the passes worth not repeating.</param>
/// <param name="Args">The preprocessor's arguments, as a list: each is one argument whatever it holds.</param>
/// <param name="Reads">The sources whose change makes its result stale.</param>
public sealed record Pass(string Id, string Help, string[] Needs, string[] Before, bool Keep, PassOption[] Options,
    Func<PassContext, List<string>> Args, Func<Sources, IEnumerable<string?>> Reads);

/// <summary>Every pass an engine can name. The classic ones are <c>tools/build-swiss-region.sh</c>'s, argument for argument.</summary>
public static class Passes
{
    private static PassOption Number(string name, double value, double min, double max, string help) => new(name, value.ToString(CultureInfo.InvariantCulture), min, max, help);

    private static List<string> Base(PassContext c, string flag, bool box = true, bool jobs = true)
    {
        var a = new List<string> { flag, "--cube-out", c.Region };
        if (box) a.AddRange(["--cube-box", c.BoxText]);
        if (jobs) a.AddRange(["--jobs", c.JobsText]);
        return a;
    }

    private static List<string> And(this List<string> a, params string?[] more)
    {
        // pairs: an absent source leaves its option out
        for (int i = 0; i + 1 < more.Length; i += 2)
            if (more[i + 1] is { } v) a.AddRange([more[i]!, v]);
        return a;
    }

    private static readonly PassOption Strength = Number("strength", 1, 0, 1, "how much of the change is made, 0 to 1");

    public static readonly Pass[] All =
    [
        new("heights", "swissALTI3D on the leaves", [], [], false, [],
            c => Base(c, "--cube").And("--in", c.Sources.Alti, "--cube-cache", c.Cache), s => [s.Alti]),
        new("heightcheck", "the heights against swissALTI3D, to 1 cm, before anything moves the ground", ["heights"], ["pads", "townground", "water"], false, [],
            c => Base(c, "--cube").Then(1, "--cube-check-only").And("--in", c.Sources.Alti, "--cube-cache", c.Cache), s => [s.Alti]),
        new("buildings", "swissBUILDINGS3D with the register of buildings", ["heights"], ["network"], true, [],
            c =>
            {
                var a = Base(c, "--cube-buildings").And("--gwr", c.Sources.Gwr);
                foreach (var b in c.Sources.Buildings) a.AddRange([b.EndsWith(".gpkg", StringComparison.OrdinalIgnoreCase) ? "--buildings" : "--buildings-gdb", b]);
                return a;
            }, s => [s.Gwr, .. s.Buildings]),
        new("pads", "each building seated on level ground", ["buildings"], ["roads"], false,
            [Strength, Number("maxChange", 1.5, 0.1, 5, "metres the ground moves at most")],
            c => Base(c, "--cube-grade").Then(1, "pads").And("--strength", c.Options["strength"], "--max-change", c.Options["maxChange"]), _ => []),
        new("roads", "swissTLM3D roads, tunnels and car parks", ["heights"], ["network"], false, [],
            c => Base(c, "--cube-roads").And("--tlm", c.Sources.Tlm, "--route-keys", c.Sources.RouteKeys), s => [s.Tlm, s.RouteKeys]),
        new("sources", "the OpenStreetMap overlay, tram stops and street names", ["roads"], ["network"], false, [],
            c => Base(c, "--cube-sources", box: false).And("--tlm", c.Sources.Tlm, "--osm-pbf", c.Sources.OsmPbf), s => [s.Tlm, s.OsmPbf]),
        new("places", "towns, summits and passes", ["heights"], [], false, [],
            c => Base(c, "--cube-places", box: false).And("--gwr", c.Sources.Gwr, "--tlm", c.Sources.Tlm), s => [s.Gwr, s.Tlm]),
        new("network", "the road network", ["roads", "buildings", "sources"], ["cover"], true,
            [Number("blocks", 1, 1, 4, "blocks side by side, about 3 GB each")],
            c => Base(c, "--cube-network").And("--blocks-parallel", ((int)double.Parse(c.Options["blocks"], CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture)), _ => []),
        new("townground", "the ground between streets and facades smoothed", ["network", "cover"], ["water"], false,
            [Strength, Number("maxChange", 2, 0.1, 5, "metres the ground moves at most")],
            c => Base(c, "--cube-grade").Then(1, "town").And("--strength", c.Options["strength"], "--max-change", c.Options["maxChange"]), _ => []),
        new("cover", "swissTLM3D land cover", ["heights"], ["water"], false, [],
            c => Base(c, "--cube-cover").And("--tlm", c.Sources.Tlm), s => [s.Tlm]),
        new("water", "lakes and rivers, their beds and levels", ["cover"], ["covernet"], false, [],
            c => Base(c, "--cube-water", box: false).And("--bathy", c.Sources.Bathy), s => [s.Bathy]),
        new("covernet", "street paving, tunnel roofs and car parks", ["water", "network"], ["trees"], true, [],
            c => Base(c, "--cube-cover-network"), _ => []),
        new("surfacecover", "wood edges, clearings and rock from the surface model", ["covernet"], ["trees"], false,
            [Number("edge", 15, 2, 30, "metres from a mapped edge that may change"), Number("rockSlope", 50, 35, 80, "degrees from which bare ground at a rock is rock")],
            c => Base(c, "--cube-surface-cover").And("--surface-dsm", c.Sources.Surface, "--alti", c.Sources.Alti, "--alti-cache", c.AltiCache,
                "--edge", c.Options["edge"], "--rock-slope", c.Options["rockSlope"], "--cadastre", c.Sources.Cadastre, "--canton", c.Sources.Canton),
            s => [s.Surface, s.Alti, s.Cadastre]),
        new("trees", "trees: scattered by class, or one at every measured crown", ["covernet"], [], true,
            [
                new("source", "scatter", 0, 0, "scatter (by land cover class) or canopy (where the surface model shows a crown)", ["scatter", "canopy"]),
                Number("minHeight", 4, 2, 15, "canopy: metres of the lowest tree"), Number("maxHeight", 45, 10, 60, "canopy: metres of the highest"),
                Number("crownRadius", 3.5, 1.5, 8, "canopy: metres between two tops"), Number("maxPerHa", 0, 0, 2000, "canopy: trees a hectare at most, 0 for all"),
            ],
            c =>
            {
                var a = Base(c, "--cube-trees").And("--tlm", c.Sources.Tlm);
                return c.Options["source"] == "scatter" ? a : a.And("--surface-dsm", c.Sources.Surface, "--alti", c.Sources.Alti, "--alti-cache", c.AltiCache,
                    "--tree-min-height", c.Options["minHeight"], "--tree-max-height", c.Options["maxHeight"], "--tree-crown-radius", c.Options["crownRadius"],
                    "--tree-max-per-ha", c.Options["maxPerHa"]);
            }, s => [s.Tlm, s.Surface, s.Alti]),
        new("fields", "farm fields", ["heights"], [], false, [],
            c => Base(c, "--cube-fields").And("--fields", c.Sources.Lwb, "--osm-pbf", c.Sources.OsmPbf, "--gwr", c.Sources.Gwr), s => [s.Lwb, s.OsmPbf, s.Gwr]),
        new("addresses", "street names and house numbers", ["buildings"], [], false, [],
            c => Base(c, "--cube-addresses", jobs: false).And("--gwr", c.Sources.Gwr), s => [s.Gwr]),
        new("pistes", "ski slopes", ["heights"], [], false, [],
            c => Base(c, "--cube-pistes").And("--osm-pbf", c.Sources.OsmPbf), s => [s.OsmPbf]),
        new("files", "points of interest, landings, airports, lifts", ["buildings", "network", "water"], [], true, [],
            c => Base(c, "--cube-region-files", box: false).And("--tlm", c.Sources.Tlm, "--osm-pbf", c.Sources.OsmPbf, "--gwr", c.Sources.Gwr), s => [s.Tlm, s.OsmPbf, s.Gwr]),
        new("check", "the finished leaves read back and compared with swissALTI3D", ["heights"], [], false, [],
            c => Base(c, "--cube").Then(1, "--cube-check-only").And("--in", c.Sources.Alti, "--cube-cache", c.Cache), s => [s.Alti]),
    ];

    private static List<string> Then(this List<string> a, int at, string value)
    {
        a.Insert(at, value);
        return a;
    }

    public static Pass Find(string id) => All.FirstOrDefault(p => p.Id == id)
        ?? throw new BadArgumentException($"no pass \"{SafePaths.Clean(id)}\": {string.Join(", ", All.Select(p => p.Id))}");
}
