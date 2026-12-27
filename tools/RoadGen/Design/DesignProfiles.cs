namespace UnitSport.Tools.RoadGen.Design;

using System.Globalization;
using UnitSport.Terrain.Format;

/// <summary>
/// Explicit cross sections (#2113): a design's <see cref="DesignStrip"/> lists checked against the Swiss bounds the rules use and
/// turned into the stage's <see cref="ExplicitSection"/>. Bounds per kind (metres, least to most):
/// a car lane 2.75 (VSS 40 201's least lane at urban speeds; <c>MouthPlanner.LaneMin</c>) to 4.5; a painted bike lane 1.25
/// (<c>BikePlanner.MinLane</c>, GR Anhang A §2.6) to 2.5; a sidewalk 1.5 (<c>StreetPlanner.MinSidewalk</c>, VSS 40 201) to 10; a
/// bike path 1.5 (one way) to 4 (ASTRA asks 2.0 one way, 3.0 both); a parking lane 1.8 (VSS 40 291 parallel bays 2.0, a small car's
/// 1.8) to 6 (angled bays); a bus lane 2.75 (<c>BusLanePlanner.MinBusLane</c>, the rules' narrowest) to 4.5 (#2181); a tram strip 2.8 (a single metre-gauge track's kinematic envelope) to 7 (two standard tracks); a striped
/// median 0.5 to 10; a raised island 1.0 (VSS 40 241's least median; a walkers' refuge wants 2.0) to 10; a verge 0.3 to 10 and a
/// buffer 0.3 to 5.
/// </summary>
public static class DesignProfiles
{
    public sealed record Bounds(StripKind Kind, double Least, double Most, string Name);

    public static readonly IReadOnlyDictionary<string, Bounds> Kinds = new Dictionary<string, Bounds>(StringComparer.Ordinal)
    {
        ["sidewalk"] = new(StripKind.Sidewalk, 1.5, 10, "a sidewalk"),
        ["verge"] = new(StripKind.Verge, 0.3, 10, "a verge"),
        ["bikePath"] = new(StripKind.Path, 1.5, 4, "a bike path"),
        ["buffer"] = new(StripKind.Buffer, 0.3, 5, "a buffer"),
        ["parking"] = new(StripKind.Parking, 1.8, 6, "a parking lane"),
        ["bikeLane"] = new(StripKind.BikeLane, 1.25, 2.5, "a bike lane"),
        ["lane"] = new(StripKind.CarLane, 2.75, 4.5, "a car lane"),
        ["busLane"] = new(StripKind.BusLane, 2.75, 4.5, "a bus lane"),
        ["tram"] = new(StripKind.Tram, 2.8, 7, "a tram strip"),
        ["median"] = new(StripKind.Hatch, 0.5, 10, "a striped median"),
        ["island"] = new(StripKind.Island, 1.0, 10, "a raised island"),
        ["turnLane"] = new(StripKind.TurnLane, 3.0, 5, "a two-way left-turn lane"),
    };

    /// <summary>The design kind of a strip kind (the inverse of <see cref="Kinds"/>).</summary>
    public static string KindName(StripKind k) => Kinds.First(x => x.Value.Kind == k).Key;

    private static readonly HashSet<string> Turns =
        ["left", "slight_left", "sharp_left", "through", "right", "slight_right", "sharp_right", "reverse", "merge_to_left", "merge_to_right", "none"];

    /// <summary>The profile that holds over a stretch of a road: its own, else the road's; null for none.</summary>
    public static List<DesignStrip>? Of(DesignRoad road, DesignStretch? stretch) => stretch?.Profile ?? road.Profile;

    /// <summary>Whether any road of the design has an explicit profile.</summary>
    public static bool Any(RoadDesign d) => d.Roads.Any(r => r.Profile is not null || r.Stretches?.Any(s => s.Profile is not null) == true);

    /// <summary>The moves an OSM <c>turn:lanes</c> arrow list makes.</summary>
    public static SignalMoves Moves(IEnumerable<string>? arrows)
    {
        var m = SignalMoves.None;
        foreach (var a in arrows ?? [])
            m |= a switch
            {
                "left" or "slight_left" or "sharp_left" or "reverse" => SignalMoves.Left,
                "through" or "merge_to_left" or "merge_to_right" => SignalMoves.Through,
                "right" or "slight_right" or "sharp_right" => SignalMoves.Right,
                _ => SignalMoves.None,
            };
        return m;
    }

    /// <summary>
    /// The stage's section of a valid profile: widths to the centimetre; a bike lane's travel where it names none is the car lanes' on a
    /// one-way road, else its side's (keep right: left of the carriageway's middle against the drawing).
    /// </summary>
    public static ExplicitSection ToSection(IReadOnlyList<DesignStrip> profile)
    {
        int Cm(double w) => (int)Math.Round(w * 100, MidpointRounding.AwayFromZero);
        var kinds = profile.Select(s => Kinds[s.Kind].Kind).ToList();
        int fwd = profile.Count(s => s.Kind == "lane" && s.Travel == "forward"), bwd = profile.Count(s => s.Kind == "lane" && s.Travel == "backward");
        sbyte oneWay = fwd > 0 && bwd == 0 ? (sbyte)1 : bwd > 0 && fwd == 0 ? (sbyte)-1 : (sbyte)0;
        // the carriageway's middle, by width
        int first = kinds.FindIndex(StripKinds.InCarriageway), last = kinds.FindLastIndex(StripKinds.InCarriageway);
        double total = 0;
        for (int k = first; k >= 0 && k <= last; k++) total += Cm(profile[k].Width);
        var strips = new List<ExplicitSection.Strip>(profile.Count);
        double at = 0;
        for (int k = 0; k < profile.Count; k++)
        {
            var s = profile[k];
            int cm = Cm(s.Width);
            sbyte travel = s.Travel switch { "forward" => 1, "backward" => -1, _ => 0 };
            if (s.Kind == "busLane" && s.Travel is null) travel = at + cm * 0.5 < total * 0.5 ? (sbyte)-1 : (sbyte)1;   // (Check asks for it)
            if (s.Kind == "bikeLane" && s.Travel is null)
                travel = oneWay != 0 ? oneWay : at + cm * 0.5 < total * 0.5 ? (sbyte)-1 : (sbyte)1;
            if (k >= first && k <= last) at += cm;
            strips.Add(new ExplicitSection.Strip(kinds[k], cm, travel, s.Kind == "lane" ? Moves(s.Turn) : SignalMoves.None));
        }
        return new ExplicitSection(strips);
    }

    /// <summary>
    /// Checks a profile at <paramref name="path"/> (<c>roads[R].profile</c>, <c>roads[R].stretches[0].profile</c>): kinds and widths in
    /// their bounds, a lane's travel and arrows, the carriageway's strips side by side with a car lane among them, the lanes keeping
    /// right (every one going against the drawing left of every one going along it), and the stretch's own counts agreeing with it.
    /// </summary>
    public static void Check(DesignRoad road, DesignStretch? stretch, List<DesignStrip> profile, string path,
        Action<string, string> error, Action<string, string> warn)
    {
        if (profile.Count == 0) { error($"{path}", "at least one strip (or leave the profile out: the rules lay it out)"); return; }
        bool ok = true;
        for (int k = 0; k < profile.Count; k++)
        {
            var s = profile[k];
            string at = $"{path}[{k}]";
            if (!Kinds.TryGetValue(s.Kind ?? "", out var b))
            {
                error($"{at}.kind", $"\"{s.Kind}\": {string.Join(", ", Kinds.Keys)}");
                ok = false;
                continue;
            }
            if (!double.IsFinite(s.Width) || s.Width < b.Least - 1e-9 || s.Width > b.Most + 1e-9)
                error($"{at}.width", $"{F(s.Width)} m: {b.Name} is {F(b.Least)} to {F(b.Most)} m");
            if (s.Kind == "lane")
            {
                if (s.Travel is not ("forward" or "backward")) { error($"{at}.travel", $"\"{s.Travel}\": a lane goes forward (the drawing direction) or backward"); ok = false; }
                foreach (var a in s.Turn ?? [])
                    if (!Turns.Contains(a)) error($"{at}.turn", $"\"{a}\": {string.Join(", ", Turns)}");
            }
            else if (s.Kind == "busLane")
            {
                // #2181: a bus lane's buses go one way, as a lane's cars (a one-way street's contraflow lane against it)
                if (s.Travel is not ("forward" or "backward")) { error($"{at}.travel", $"\"{s.Travel}\": a bus lane goes forward (the drawing direction) or backward"); ok = false; }
                if (s.Turn is not null) error($"{at}.turn", "a bus lane has no arrows: only a lane does");
            }
            else
            {
                if (s.Travel is not null && (s.Kind != "bikeLane" || s.Travel is not ("forward" or "backward")))
                    error($"{at}.travel", s.Kind == "bikeLane" ? $"\"{s.Travel}\": forward or backward (or leave it out: the side's)" : $"{b.Name} has no travel");
                if (s.Turn is not null) error($"{at}.turn", $"{b.Name} has no arrows: only a lane does");
            }
        }
        if (!ok) return;
        var kinds = profile.Select(s => Kinds[s.Kind].Kind).ToList();
        int first = kinds.FindIndex(StripKinds.InCarriageway), last = kinds.FindLastIndex(StripKinds.InCarriageway);
        if (first < 0) { error(path, "no carriageway: at least one lane between the kerbs"); return; }
        for (int k = first + 1; k < last; k++)
            if (!StripKinds.InCarriageway(kinds[k]))
                error($"{path}[{k}].kind", $"{Kinds[profile[k].Kind].Name} between the kerbs: the bands (sidewalk, verge, bike path, buffer) lie outside the carriageway");
        if (!profile.Any(s => s.Kind == "lane")) error(path, "no car lane: a road carries at least one");
        int lastBack = profile.FindLastIndex(s => s.Kind == "lane" && s.Travel == "backward");
        int firstFwd = profile.FindIndex(s => s.Kind == "lane" && s.Travel == "forward");
        if (lastBack >= 0 && firstFwd >= 0 && firstFwd < lastBack)
            error($"{path}[{firstFwd}].travel", "traffic keeps right: every lane going backward lies left of every lane going forward");
        // a bus lane at its traffic's kerb (#2181): no car lane between it and the kerb on its buses' right (the left one for a lane going backward)
        for (int k = 0; k < profile.Count; k++)
        {
            if (profile[k].Kind != "busLane") continue;
            bool fwdBus = profile[k].Travel == "forward";
            bool carBeyond = fwdBus ? profile.Skip(k + 1).Any(s => s.Kind == "lane") : profile.Take(k).Any(s => s.Kind == "lane");
            if (carBeyond) error($"{path}[{k}]", $"a bus lane going {profile[k].Travel} lies at its kerb: no car lane on its {(fwdBus ? "right" : "left")}");
        }
        if (profile.Sum(s => s.Width) > 60) error(path, $"{F(profile.Sum(s => s.Width))} m across: at most 60 m");

        Counts(road, stretch, stretch is null ? null : path[..path.LastIndexOf('.')], profile, path, error, warn);
    }

    /// <summary>The counts and tags a profile decides, on the stretch it holds over (<paramref name="sat"/> its path) and the road.</summary>
    public static void Counts(DesignRoad road, DesignStretch? stretch, string? sat, List<DesignStrip> profile, string path,
        Action<string, string> error, Action<string, string> warn)
    {
        int fwd = profile.Count(s => s.Kind == "lane" && s.Travel == "forward"), bwd = profile.Count(s => s.Kind == "lane" && s.Travel == "backward");
        if (stretch is not null)
        {
            if (stretch.LanesForward is { } f && f != fwd) error($"{sat}.lanesForward", $"{f} lanes forward, the profile has {fwd}");
            if (stretch.LanesBackward is { } bk && bk != bwd) error($"{sat}.lanesBackward", $"{bk} lanes backward, the profile has {bwd}");
            if (stretch.Lanes is { } all && all != fwd + bwd) error($"{sat}.lanes", $"{all} lanes, the profile has {fwd + bwd}");
            // (#2930) but for more lanes than the profile has that way: OSM's turn:lanes on a merged dual carriageway, whose section
            // holds the through lanes and a median with room for the pockets the extra lanes are
            if (stretch.TurnForward is { } tf && tf.Count <= fwd || stretch.TurnBackward is { } tb && tb.Count <= bwd)
                error($"{sat}.turnForward", "the profile's lanes carry the arrows (turn), not turnForward and turnBackward (but for more lanes than it has: its pockets)");
            foreach (var (v, name) in new[] { (stretch.Sidewalk, "sidewalk"), (stretch.SidewalkLeft, "sidewalkLeft"), (stretch.SidewalkRight, "sidewalkRight"),
                         (stretch.Cycleway, "cycleway"), (stretch.CyclewayLeft, "cyclewayLeft"), (stretch.CyclewayRight, "cyclewayRight") })
                if (v is not null) warn($"{sat}.{name}", "ignored here: the profile's strips are the sidewalks and bike lanes");
            if (stretch.Width is not null) warn($"{sat}.width", "ignored here: the profile's strips make the width");
        }
        // the road's own tags: checked once per profile, not again for each stretch the road's profile holds over
        if (stretch is not null && stretch.Profile is null) return;
        bool oneWayYes = road.OneWay is "yes" or "1" or "true", oneWayBack = road.OneWay == "-1", twoWay = road.OneWay == "no";
        string rat = path.StartsWith("roads[", StringComparison.Ordinal) ? path[..(path.IndexOf(']') + 1)] : path;
        if (oneWayYes && bwd > 0) error($"{rat}.oneWay", $"one-way forward, but {path} has {bwd} lane{(bwd == 1 ? "" : "s")} going backward");
        if (oneWayBack && fwd > 0) error($"{rat}.oneWay", $"one-way backward, but {path} has {fwd} lane{(fwd == 1 ? "" : "s")} going forward");
        if (twoWay && (fwd == 0 || bwd == 0)) error($"{rat}.oneWay", $"two-way, but {path}'s lanes all go {(fwd == 0 ? "backward" : "forward")}");
        if (road.Divided && fwd > 0 && bwd > 0) error(path, "a divided carriageway's lanes all go its traffic's way");
    }

    private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
}
