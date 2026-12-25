using System.Collections.Concurrent;
using System.IO.Compression;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Tests;

/// <summary>
/// The fixtures' airports and terminals, planned once a run and shared by every test that only reads them (#2804): a plan is
/// seconds of work and never changes once made. A test of the planning itself calls <see cref="TerminalPlanner"/>.
/// </summary>
internal static class PlannedTerminals
{
    private static readonly ConcurrentDictionary<string, Lazy<(AirportSite, IReadOnlyList<(TerminalPlace, TerminalPlan?)>)>> Airports = new();
    private static readonly ConcurrentDictionary<string, Lazy<TerminalPlan>> Samples = new();

    private static string Fixture(string file) => Path.Combine(AppContext.BaseDirectory, "fixtures", "airports", file);

    /// <summary>An airport's network with its ground (<c>airport_ground_ICAO.json.gz</c>), and each terminal's plan (null: too small for one).</summary>
    public static (AirportSite Site, IReadOnlyList<(TerminalPlace Place, TerminalPlan? Plan)> Terminals) Airport(string icao) =>
        Airports.GetOrAdd(icao, i => new(() =>
        {
            using var file = File.OpenRead(Fixture($"airport_ground_{i}.json.gz"));
            using var text = new StreamReader(new GZipStream(file, CompressionMode.Decompress));
            var site = AirportSite.FromJson(text.ReadToEnd());
            return (site, [.. TerminalPlace.Of(site).Select(p => (p, TerminalPlanner.Plan(p.Input, out _)))]);
        })).Value;

    /// <summary>A recorded outline's plan (<c>NAME.txt</c>).</summary>
    public static TerminalPlan Sample(string name) => Samples.GetOrAdd(name, n => new(() =>
        TerminalPlanner.Plan(TerminalSamples.Read(Fixture(n + ".txt")), out string why) ?? throw new InvalidOperationException($"{n}: {why}"))).Value;
}
