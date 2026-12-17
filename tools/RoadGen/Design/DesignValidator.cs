namespace UnitSport.Tools.RoadGen.Design;

using System.Globalization;
using UnitSport.Terrain.Format;

public enum DesignSeverity { Error, Warning }

/// <summary>
/// One thing wrong with a design, for an editor to show beside what it names: <see cref="Id"/> the element's id (a road's, a
/// signal's, ...; empty for the design as a whole), <see cref="Path"/> the field (<c>roads[J1S].stretches[0].lanes</c>). An error
/// stops the build, a warning does not.
/// </summary>
public sealed record DesignError(DesignSeverity Severity, string Id, string Path, string Message)
{
    public override string ToString() => $"{(Severity == DesignSeverity.Error ? "error" : "warning")} {Path}: {Message}";
}

/// <summary>A design that cannot be read or built, with every error found.</summary>
public sealed class DesignException(IReadOnlyList<DesignError> errors)
    : Exception(string.Join("\n", errors.Select(e => e.ToString())))
{
    public IReadOnlyList<DesignError> Errors { get; } = errors;
}

/// <summary>
/// The checks a design passes before it is built (#2069): ids unique, points in the area and roads long enough, the TLM and
/// OSM values ones the pipeline knows, stretches in order inside their road, signal nodes on road ends, crossings on roads,
/// the area outside Switzerland. Everything is checked; nothing stops at the first error.
/// </summary>
public static class DesignValidator
{
    /// <summary>Switzerland's LV95 km tiles (with a margin): a design's area may not touch them, so no real tile shares an id.</summary>
    public const int SwissMinE = 2480, SwissMaxE = 2840, SwissMinN = 1070, SwissMaxN = 1300;

    /// <summary>A signal node within this of a road end is on it (m).</summary>
    public const double NodeSnap = 0.01;

    private static readonly HashSet<string> OneWays = ["yes", "1", "-1", "no", "true", "reversible"];
    private static readonly HashSet<string> Sidewalks = ["yes", "both", "left", "right", "no", "none", "separate"];
    private static readonly HashSet<string> Cycleways =
        ["lane", "track", "shared_lane", "share_busway", "no", "separate", "opposite", "opposite_lane", "opposite_track", "shoulder"];
    private static readonly HashSet<string> Turns =
        ["left", "slight_left", "sharp_left", "through", "right", "slight_right", "sharp_right", "reverse", "merge_to_left", "merge_to_right", "none"];
    private static readonly HashSet<string> CrossingKinds = ["zebra", "marked", "unmarked", "traffic_signals", "uncontrolled", "no", "informal"];
    private static readonly HashSet<string> Arms = ["W", "E", "S", "N"];

    public static List<DesignError> Validate(RoadDesign d)
    {
        var errors = new List<DesignError>();
        void Error(string id, string path, string message) => errors.Add(new DesignError(DesignSeverity.Error, id, path, message));
        void Warn(string id, string path, string message) => errors.Add(new DesignError(DesignSeverity.Warning, id, path, message));

        if (d.Schema != RoadDesign.CurrentSchema) Error("", "schema", $"schema {d.Schema}: this RoadGen builds {RoadDesign.CurrentSchema}");
        if (d.Name.Any(char.IsWhiteSpace) || d.Name.Length == 0) Error("", "name", "a name without spaces");

        // ---- the area
        var a = d.Area;
        double width = a.TilesE * 1000.0, height = a.TilesN * 1000.0;
        if (a.TilesE < 1 || a.TilesN < 1 || a.TilesE > 64 || a.TilesN > 64) Error("", "area", "1 to 64 tiles each way");
        if (a.CellM is { } cell && (cell < 125 || cell > 1000 || Math.Abs(1000 / cell - Math.Round(1000 / cell)) > 1e-9))
            Error("", "area.cellM", $"{F(cell)} m: a divisor of 1000 from 125 (250 keeps an edit to its neighbourhood)");
        if (a.Origin.E % 1000 != 0 || a.Origin.N % 1000 != 0) Error("", "area.origin", "the origin on a km corner (LV95 metres divisible by 1000)");
        int e0 = (int)Math.Floor(a.Origin.E / 1000), n0 = (int)Math.Floor(a.Origin.N / 1000);
        if (e0 < SwissMaxE && e0 + a.TilesE > SwissMinE && n0 < SwissMaxN && n0 + a.TilesN > SwissMinN)
            Error("", "area.origin", $"the area overlaps Switzerland's tiles (E {SwissMinE}-{SwissMaxE}, N {SwissMinN}-{SwissMaxN} km): put it outside, so no real tile shares an id");
        if (e0 < 2000 || e0 + a.TilesE > 3000 || n0 < 1000 || n0 + a.TilesN > 2000) Error("", "area.origin", "inside LV95's range (E 2000-3000, N 1000-2000 km)");
        if (!double.IsFinite(a.Ground) || a.Ground < 0 || a.Ground > 4000) Error("", "area.ground", "the ground between 0 and 4000 m");
        if (a.Spawn is { } spawn && !Inside(spawn)) Error("", "area.spawn", "inside the area");
        bool Inside(DesignPoint p) => double.IsFinite(p.E) && double.IsFinite(p.N) && p.E >= 0 && p.N >= 0 && p.E <= width && p.N <= height;

        if (string.IsNullOrEmpty(d.Ids.UuidPrefix) || d.Ids.UuidPrefix.Any(c => c is '{' or '}' || char.IsWhiteSpace(c)))
            Error("", "ids.uuidPrefix", "no braces or spaces");

        // ---- ids
        void Ids<T>(string list, IEnumerable<T> items, Func<T, string> id)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            int i = 0;
            foreach (var item in items)
            {
                string s = id(item);
                if (!ValidId(s)) Error(s, $"{list}[{i}].id", $"\"{s}\": an id of letters, digits, '-', '_' or '.'");
                else if (!seen.Add(s)) Error(s, $"{list}[{s}].id", $"\"{s}\" twice");
                i++;
            }
        }
        Ids("roads", d.Roads, r => r.Id);
        Ids("signals", d.Signals, s => s.Id);
        Ids("crossings", d.Crossings, c => c.Id);
        Ids("restrictions", d.Restrictions ?? [], r => r.Id);
        Ids("tramStops", d.TramStops, t => t.Id);
        Ids("buildings", d.Buildings, b => b.Id);
        Ids("hills", d.Hills ?? [], h => h.Id);
        Ids("places", d.Places ?? [], p => p.Id);

        // ---- roads
        var roads = new Dictionary<string, DesignRoad>(StringComparer.Ordinal);
        foreach (var r in d.Roads)
        {
            roads.TryAdd(r.Id, r);
            string at = $"roads[{r.Id}]";
            if (r.Points.Count < 2) { Error(r.Id, $"{at}.points", "at least two points"); continue; }
            for (int i = 0; i < r.Points.Count; i++)
            {
                if (!Inside(r.Points[i])) Error(r.Id, $"{at}.points[{i}]", $"({F(r.Points[i].E)}, {F(r.Points[i].N)}) is outside the area (0-{F(width)}, 0-{F(height)})");
                if (i > 0 && Dist(r.Points[i - 1], r.Points[i]) < 0.05) Error(r.Id, $"{at}.points[{i}]", "the same point as the one before it (5 cm)");
            }
            double length = Length(r.Points);
            // #2324: a bridge or tunnel, and heights over the ground per point
            if (r.Structure is { } st && st is not ("Bruecke" or "Tunnel")) Error(r.Id, $"{at}.structure", $"\"{st}\": Bruecke or Tunnel");
            if (r.Rise is { } rise)
            {
                if (rise.Count != r.Points.Count) Error(r.Id, $"{at}.rise", $"{rise.Count} heights for {r.Points.Count} points: one per point");
                else if (rise.Any(h => !double.IsFinite(h) || h < -60 || h > 120)) Error(r.Id, $"{at}.rise", "heights from -60 to 120 m");
            }
            if (r.Structure == "Bruecke" && r.Rise is null) Warn(r.Id, $"{at}.rise", "a bridge with no rise lies on the ground");
            if (a.Omit is { Count: > 0 } omit)
                for (int i = 0; i < r.Points.Count; i++)
                {
                    int te = (int)Math.Floor(r.Points[i].E / 1000), tn = (int)Math.Floor(r.Points[i].N / 1000);
                    if (omit.Any(o => o.TileE == te && o.TileN == tn)) { Error(r.Id, $"{at}.points[{i}]", $"in the left-out tile {te},{tn}"); break; }
                }
            if (r.Kind == DesignRoadKind.Road)
            {
                if (RoadFormat.ParseClass(r.Class) == RoadClass.Unknown) Error(r.Id, $"{at}.class", $"\"{r.Class}\" is no TLM road class (10m Strasse, 8m Strasse, 6m Strasse, 4m Strasse, 3m Strasse, 2m Weg, Autobahn, Einfahrt, Ausfahrt, Verbindung, ...)");
                if (r.Importance is not ("Hochleistungsstrasse" or "Durchgangsstrasse" or "Verbindungsstrasse" or "k_W" or "Nebenstrasse"))
                    Error(r.Id, $"{at}.importance", $"\"{r.Importance}\": Hochleistungsstrasse, Durchgangsstrasse, Verbindungsstrasse or k_W");
                if (string.IsNullOrEmpty(r.Owner)) Error(r.Id, $"{at}.owner", "a TLM owner (Bund, Kanton, Gemeinde, ...)");
                if (string.IsNullOrEmpty(r.Highway) || r.Highway.Any(c => c is '\t' or '\n' || char.IsWhiteSpace(c))) Error(r.Id, $"{at}.highway", "an OSM highway value (primary, secondary, ...)");
                if (r.OneWay is { } ow && !OneWays.Contains(ow)) Error(r.Id, $"{at}.oneWay", $"\"{ow}\": yes, 1, -1 or no");
                if (r.Sidewalk is { } sw && !Sidewalks.Contains(sw)) Error(r.Id, $"{at}.sidewalk", $"\"{sw}\": {string.Join(", ", Sidewalks)}");
                if (r.Cycleway is { } cw && !Cycleways.Contains(cw)) Error(r.Id, $"{at}.cycleway", $"\"{cw}\": {string.Join(", ", Cycleways)}");
                if (r.Tracks is not null || r.NarrowGauge || r.OnStreet) Warn(r.Id, at, "tracks, narrowGauge and onStreet are for tram and rail lines: ignored on a road");
                if (r.Ring && r.Divided) Error(r.Id, at, "a ring piece is not a divided carriageway");
                double from = 0;
                for (int k = 0; k < (r.Stretches?.Count ?? 0); k++)
                {
                    var s = r.Stretches![k];
                    string sat = $"{at}.stretches[{k}]";
                    if (!(s.To > s.From)) Error(r.Id, sat, $"from {F(s.From)} to {F(s.To)}: to after from");
                    if (s.From < from - 0.05) Error(r.Id, $"{sat}.from", k == 0 ? $"{F(s.From)}: on the road (0 or more)" : $"starts at {F(s.From)}, before the one before ends ({F(from)})");
                    if (s.To > length + 0.5) Error(r.Id, $"{sat}.to", $"{F(s.To)}: past the road's end, {F(length)} m");
                    from = s.To;
                    if (s.Lanes is < 1 or > 12) Error(r.Id, $"{sat}.lanes", "1 to 12 lanes");
                    if (s.LanesForward is < 0 or > 8) Error(r.Id, $"{sat}.lanesForward", "0 to 8 lanes");
                    if (s.LanesBackward is < 0 or > 8) Error(r.Id, $"{sat}.lanesBackward", "0 to 8 lanes");
                    if (s.Lanes is { } all && s.LanesForward is { } fwd && s.LanesBackward is { } bwd && fwd + bwd > all)
                        Warn(r.Id, $"{sat}.lanes", $"lanes {all} but {fwd} forward and {bwd} backward");
                    TurnList(s.TurnForward, s.LanesForward, $"{sat}.turnForward");
                    TurnList(s.TurnBackward, s.LanesBackward, $"{sat}.turnBackward");
                    if (s.Sidewalk is { } ssw && !Sidewalks.Contains(ssw)) Error(r.Id, $"{sat}.sidewalk", $"\"{ssw}\": {string.Join(", ", Sidewalks)}");
                    if (s.Cycleway is { } scw && !Cycleways.Contains(scw)) Error(r.Id, $"{sat}.cycleway", $"\"{scw}\": {string.Join(", ", Cycleways)}");
                    foreach (var (v, name) in new[] { (s.SidewalkLeft, "sidewalkLeft"), (s.SidewalkRight, "sidewalkRight") })
                        if (v is not null && v is not ("yes" or "no" or "separate")) Error(r.Id, $"{sat}.{name}", $"\"{v}\": yes, no or separate");
                    foreach (var (v, name) in new[] { (s.CyclewayLeft, "cyclewayLeft"), (s.CyclewayRight, "cyclewayRight") })
                        if (v is not null && !Cycleways.Contains(v)) Error(r.Id, $"{sat}.{name}", $"\"{v}\": {string.Join(", ", Cycleways)}");
                    if (s.Width is { } sw2 && !(sw2 is >= 1 and <= 40)) Error(r.Id, $"{sat}.width", $"{F(sw2)} m: 1 to 40 m");
                    foreach (var (v, name) in new[] { (s.BusLeft, "busLeft"), (s.BusRight, "busRight") })
                        if (v is not null && v is not ("+" or "-")) Error(r.Id, $"{sat}.{name}", $"\"{v}\": + (its buses with the drawing) or - (against it)");
                    // an explicit cross section (#2113): its strips are the street, a bus lane among them (#2181)
                    if ((s.BusLeft ?? s.BusRight) is not null && (s.Profile ?? r.Profile) is not null)
                        Warn(r.Id, $"{sat}.{(s.BusLeft is not null ? "busLeft" : "busRight")}", "ignored: an explicit profile's strips are the street (a busLane strip is its bus lane)");
                    foreach (var (list, name) in new[] { (s.BikeForward, "bikeForward"), (s.BikeBackward, "bikeBackward"), (s.DestinationForward, "destinationForward"), (s.DestinationBackward, "destinationBackward") })
                        if (list?.Any(BadTag) == true) Error(r.Id, $"{sat}.{name}", "no '|', ';', tab or line break in a value");
                    foreach (var (list, name) in new[] { (s.DestinationLanesForward, "destinationLanesForward"), (s.DestinationLanesBackward, "destinationLanesBackward") })
                        if (list?.Any(l => l.Any(BadTag)) == true) Error(r.Id, $"{sat}.{name}", "no '|', ';', tab or line break in a value");
                    if (s.Profile is { } sp) DesignProfiles.Check(r, s, sp, $"{sat}.profile", (p, m) => Error(r.Id, p, m), (p, m) => Warn(r.Id, p, m));
                    else if (r.Profile is { Count: > 0 } rp0) DesignProfiles.Counts(r, s, sat, rp0, $"{at}.profile", (p, m) => Error(r.Id, p, m), (p, m) => Warn(r.Id, p, m));
                }
                // an explicit cross section (#2113) over the road
                if (r.Profile is { } rp)
                {
                    DesignProfiles.Check(r, null, rp, $"{at}.profile", (p, m) => Error(r.Id, p, m), (p, m) => Warn(r.Id, p, m));
                    // a road with a profile holds it wherever a stretch has none: its own sidewalk and cycleway tags hold nowhere
                    if (r.Sidewalk is not null) Warn(r.Id, $"{at}.sidewalk", "ignored: the profile's strips are the sidewalks");
                    if (r.Cycleway is not null) Warn(r.Id, $"{at}.cycleway", "ignored: the profile's strips are the bike lanes");
                }

                void TurnList(List<List<string>>? turns, int? lanes, string path)
                {
                    if (turns is null) return;
                    if (turns.Count == 0) { Error(r.Id, path, "at least one lane (or leave it out)"); return; }
                    foreach (var arrow in turns.SelectMany(t => t))
                        if (!Turns.Contains(arrow)) Error(r.Id, path, $"\"{arrow}\": {string.Join(", ", Turns)}");
                    if (lanes is { } n && n != turns.Count) Warn(r.Id, path, $"{turns.Count} lanes of arrows on {n} lanes");
                }
            }
            else
            {
                if (r.Tracks is not (null or 1 or 2)) Error(r.Id, $"{at}.tracks", "1 or 2 tracks");
                if (r.Stretches is { Count: > 0 }) Warn(r.Id, $"{at}.stretches", "a track has no OSM rows: ignored");
                if (r.Profile is not null) Warn(r.Id, $"{at}.profile", "a track has no cross section: ignored (a road drawn along it carries a tram strip)");
                if (r.Kind == DesignRoadKind.Rail && r.OnStreet) Warn(r.Id, $"{at}.onStreet", "a main line in a street: only trams run on the street");
            }
        }

        // ---- signals, crossings, stops, buildings, zones
        foreach (var s in d.Signals)
        {
            string at = $"signals[{s.Id}]";
            if (!Inside(s.At)) Error(s.Id, $"{at}.at", "inside the area");
            var nodes = s.Nodes ?? [s.At];
            for (int i = 0; i < nodes.Count; i++)
                if (!d.Roads.Any(r => r.Kind == DesignRoadKind.Road && r.Points.Count >= 2 && (Dist(r.Points[^1], nodes[i]) < NodeSnap || Dist(r.Points[0], nodes[i]) < NodeSnap)))
                    Error(s.Id, s.Nodes is null ? $"{at}.at" : $"{at}.nodes[{i}]", $"({F(nodes[i].E)}, {F(nodes[i].N)}) is no road's end: a signal node sits where roads meet");
            foreach (var (arm, lanes) in s.Expect ?? [])
            {
                if (!Arms.Contains(arm)) Error(s.Id, $"{at}.expect.{arm}", "arms W, E, S, N");
                if (lanes is not null && (lanes.Length == 0 || lanes.Split('|').Any(l => l.Length == 0 || l.Any(c => c is not ('L' or 'T' or 'R')))))
                    Error(s.Id, $"{at}.expect.{arm}", $"\"{lanes}\": lanes left to right of L, T and R, '|' between (L|T|R)");
            }
        }
        foreach (var c in d.Crossings)
        {
            string at = $"crossings[{c.Id}]";
            if (!roads.TryGetValue(c.Road, out var road)) Error(c.Id, $"{at}.road", $"no road \"{c.Road}\"");
            else if (road.Kind != DesignRoadKind.Road && c.Tags is null)
                Error(c.Id, $"{at}.tags", $"\"{c.Road}\" is a track: a walkers' crossing of it needs its tags (railway=tram_crossing, crossing=...)");
            else if (c.Along < 0 || c.Along > Length(road.Points)) Error(c.Id, $"{at}.along", $"{F(c.Along)} m: on the road, 0 to {F(Length(road.Points))}");
            if (!CrossingKinds.Contains(c.Kind)) Error(c.Id, $"{at}.kind", $"\"{c.Kind}\": {string.Join(", ", CrossingKinds)}");
            foreach (var (k, v) in c.Tags ?? [])
                if (BadTag(k) || BadTag(v) || k.Contains('=') || k.Length == 0) Error(c.Id, $"{at}.tags.{k}", "a tag without '=', ';', '|', tabs or line breaks");
        }
        foreach (var t in d.TramStops)
            if (!Inside(t.At)) Error(t.Id, $"tramStops[{t.Id}].at", "inside the area");
        foreach (var b in d.Buildings)
        {
            string at = $"buildings[{b.Id}]";
            if (!Inside(b.Min) || !Inside(b.Max)) Error(b.Id, at, "inside the area");
            if (!(b.Max.E > b.Min.E) || !(b.Max.N > b.Min.N)) Error(b.Id, $"{at}.max", "north-east of min");
            if (!(b.Height > 0) || b.Height > 300) Error(b.Id, $"{at}.height", "0 to 300 m");
        }
        // hills (#2515): their foot on the area's built tiles (an omitted tile has no ground to raise)
        var omitted = new HashSet<(int, int)>((a.Omit ?? []).Select(o => (o.TileE, o.TileN)));
        foreach (var h in d.Hills ?? [])
        {
            string at = $"hills[{h.Id}]";
            if (h.Ridge.Count == 0) { Error(h.Id, $"{at}.ridge", "at least one point"); continue; }
            if (!(h.Height > 0) || h.Height > 1000) Error(h.Id, $"{at}.height", "0 to 1000 m");
            if (!(h.Crest >= 0) || !double.IsFinite(h.Crest)) Error(h.Id, $"{at}.crest", "0 m or more");
            if (!(h.Flank > 0) || !double.IsFinite(h.Flank)) Error(h.Id, $"{at}.flank", "more than 0 m");
            double reach = h.Reach;
            if (!double.IsFinite(reach)) continue;
            double minE = h.Ridge.Min(p => p.E) - reach, maxE = h.Ridge.Max(p => p.E) + reach;
            double minN = h.Ridge.Min(p => p.N) - reach, maxN = h.Ridge.Max(p => p.N) + reach;
            if (!Inside(new DesignPoint(minE, minN)) || !Inside(new DesignPoint(maxE, maxN))) { Error(h.Id, $"{at}.ridge", "the hill's foot inside the area"); continue; }
            bool onOmitted = false;
            for (int te = (int)Math.Floor(minE / 1000); te <= (int)Math.Floor(maxE / 1000); te++)
                for (int tn = (int)Math.Floor(minN / 1000); tn <= (int)Math.Floor(maxN / 1000); tn++)
                    onOmitted |= omitted.Contains((te, tn));
            if (onOmitted) Error(h.Id, $"{at}.ridge", "the hill's foot on built tiles (it reaches an omitted one)");
        }
        foreach (var p in d.Places ?? [])
            if (!Inside(p.At)) Error(p.Id, $"places[{p.Id}].at", "inside the area");
        if (d.Source is { } src)
        {
            if (src.Kind == "osm" && string.IsNullOrWhiteSpace(src.Attribution)) Error("", "source.attribution", "an OpenStreetMap design shows its attribution (ODbL): \"© OpenStreetMap contributors\"");
            if (src.Bbox is { } bb && (bb.Count != 4 || !(bb[0] < bb[2]) || !(bb[1] < bb[3]))) Error("", "source.bbox", "south, west, north, east");
        }
        var zoned = new HashSet<(int, int)>();
        for (int i = 0; i < d.Zones.Count; i++)
        {
            var z = d.Zones[i];
            if (z.TileE < 0 || z.TileN < 0 || z.TileE >= a.TilesE || z.TileN >= a.TilesN) Error("", $"zones[{i}]", $"tile ({z.TileE}, {z.TileN}) is outside the area");
            if ((z.Canton.Length > 0 || z.Rules is null) && (z.Canton.Length != 2 || !z.Canton.All(char.IsAsciiLetterUpper)))
                Error("", $"zones[{i}].canton", $"\"{z.Canton}\": a canton's two letters (GE, VD, BL, BE, ...)");
            if (z.Rules is { } zr && !RulesProfile.TryParse(zr, out _))
                Error("", $"zones[{i}].rules", $"\"{zr}\": a rules profile ({string.Join(", ", RulesProfile.All.Select(p => p.Name))})");
            if (!zoned.Add((z.TileE, z.TileN))) Error("", $"zones[{i}]", $"tile ({z.TileE}, {z.TileN}) twice");
        }
        return errors;
    }

    /// <summary>Throws <see cref="DesignException"/> when <see cref="Validate"/> finds an error; returns the warnings.</summary>
    public static List<DesignError> Check(RoadDesign design)
    {
        var all = Validate(design);
        if (all.Any(e => e.Severity == DesignSeverity.Error)) throw new DesignException(all.Where(e => e.Severity == DesignSeverity.Error).ToList());
        return all;
    }

    public static bool ValidId(string id) => id.Length is > 0 and <= 64 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    private static bool BadTag(string s) => s.Any(c => c is '|' or ';' or '\t' or '\n' or '\r');

    internal static double Dist(DesignPoint a, DesignPoint b) => Math.Sqrt((b.E - a.E) * (b.E - a.E) + (b.N - a.N) * (b.N - a.N));

    internal static double Length(IReadOnlyList<DesignPoint> pts)
    {
        double total = 0;
        for (int i = 1; i < pts.Count; i++) total += Dist(pts[i - 1], pts[i]);
        return total;
    }

    private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
}
