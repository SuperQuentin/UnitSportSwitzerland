using System.IO.Compression;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSportSwitzerland.Tests.Traffic;

/// <summary>Every jet bridge of the real networks: built, or why not (#3346).</summary>
public class MappedBridgesTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Theory]
    [InlineData("LSGG", 0)]
    [InlineData("LSZH", 3)]
    [InlineData("CYXU", 0)]
    public void Each_is_built_or_has_a_reason(string code, int without)
    {
        using var gz = new GZipStream(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "fixtures", "airports", $"airport_ground_{code}.json.gz")), CompressionMode.Decompress);
        var raw = AirportSite.FromJson(new StreamReader(gz).ReadToEnd());
        var all = raw.JetBridges.Select(b => (b.Stand, b.Id, b.Provenance)).ToList();
        var site = TerminalFit.Settle(raw);
        var built = new Dictionary<string, string>();
        var why = new Dictionary<string, string>();
        var door = new Dictionary<string, string>();
        var served = TerminalPlace.Served(site);
        foreach (var place in TerminalPlace.Of(site))
        {
            if (!place.Input.Stands.Any(s => s.Contact) || TerminalPlanner.Plan(place.Input, out _) is not { } plan) continue;
            foreach (var g in plan.Gates.Where(g => g.Contact))
                if (site.Stands.Find(s => s.Id == g.Stand) is { } s)
                {
                    var nose = plan.Frame.In(place.In(s.At));
                    var (ahead, d) = ((plan.Frame.In(place.In(s.At + SitePoint.Dir(s.Heading) * 100)) - nose).Normalized(), plan.Doors[g.Door].At - nose);
                    door[g.Stand] = $", its door {d.Dot(ahead):F0} m ahead of the nose wheel and {d.Dot(new Godot.Vector2(ahead.Y, -ahead.X)):F0} left, {g.Displaced:F0} m from where it was wanted";
                }
            foreach (var p in BridgeRule.Of(place, plan, s => why[s[(s.IndexOf(" stand ", StringComparison.Ordinal) + 7)..s.IndexOf(": ", StringComparison.Ordinal)]] = s[(s.IndexOf(": ", StringComparison.Ordinal) + 2)..]))
                built[p.Stand] = $"gate {plan.Gates[p.Gate].Ref}, door {p.DoorY - p.Ground:F1} m over the apron, rotunda {p.RotundaY - p.Ground:F1}, {p.Usual.At.Length:F0} m long, turn {p.Turn}";
            foreach (var s in place.Input.Stands.Where(s => s.Contact && !built.ContainsKey(s.Ref) && !why.ContainsKey(s.Ref)))
                why[s.Ref] = plan.Gates.Exists(g => g.Stand == s.Ref) ? $"its gate's door is no gate's ({plan.Doors[plan.Gates.First(g => g.Stand == s.Ref).Door].Kind})" : $"no gate in {place.Key}'s plan";
        }
        var lost = new List<string>();
        foreach (var (stand, id, from) in all.OrderBy(b => b.Stand, StringComparer.Ordinal))
        {
            var s = site.Stands.Find(s => s.Id == stand);
            output.WriteLine($"{code} {id} ({from}) stand {stand} {s?.Size} {s?.Kind} at {s?.Terminal}: {(built.TryGetValue(stand, out string? b) ? "BUILT " + b : "none: " + (s == null ? "the stand is gone" : !site.JetBridges.Exists(j => j.Stand == stand) ? "its building has no room for a plan" : s.Kind != StandKind.Contact ? "its stand is a remote one"
                : !served.Contains(stand) ? $"its stand overlaps {string.Join(" and ", (s.Excludes ?? []).Where(served.Contains))}, which has the gate" : why.GetValueOrDefault(stand, "?")))}{door.GetValueOrDefault(stand)}");
        }
        foreach (var (stand, id, from) in all.Where(b => !built.ContainsKey(b.Stand)))
        {
            // one bridge serves two stands painted over one another, of which one is used at a time; and a building too small for a plan is left by its street door
            bool one = !served.Contains(stand) && site.Stands.Find(s => s.Id == stand) is { Excludes: { } over } && over.Any(served.Contains);
            if (from == Provenance.Mapped || !one && site.JetBridges.Exists(j => j.Stand == stand)) lost.Add($"{id} at {stand}");
        }
        output.WriteLine($"{code}: {all.Count} bridges at {all.Select(b => b.Stand).Distinct().Count()} stands, {built.Count} built; without a good reason: {string.Join(", ", lost)}");
        Assert.True(lost.Count <= without, $"{code}: no bridge at {string.Join(", ", lost)}");
    }
}
