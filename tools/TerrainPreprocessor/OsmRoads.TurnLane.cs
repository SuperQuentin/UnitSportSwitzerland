using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design.Osm;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Two-way left-turn lanes (#2516): some of Ontario's arterials carry a centre lane where drivers of both directions wait to turn left
/// (OTM Book 11 Fig. 34). A way OSM tags with one (<c>lanes:both_ways</c> ≥ 1, <c>turn:lanes:both_ways</c> with <c>left</c>, the
/// older <c>centre_turn_lane=yes</c>) gets an explicit section (#2113, the overlay's <c>profile</c> column, like #2439's merged medians):
/// its backward lanes, a <see cref="StripKind.TurnLane"/>, its forward lanes, each side's kerb bands. Ontario streets only.
/// Nothing is inferred: in a sample of 23 aerial views of London's arterials, an odd untagged lane count was a centre lane at 1 point in
/// 10 (a double yellow or a left pocket OSM counts as a lane at the other 9), an even one at none in 10, a tagged way at 2 in 2.
/// </summary>
public static partial class OsmRoads
{
    /// <summary>Ways given a two-way left-turn lane from OSM's tags, and their length (m).</summary>
    public sealed class TurnLaneStats
    {
        public int Ways;
        public double Metres;

        public string Format() => string.Create(CultureInfo.InvariantCulture,
            $"  two-way left-turn lanes (#2516): {Ways:N0} tagged ways ({Metres / 1000:N1} km)\n");
    }

    /// <summary>
    /// A tagged two-way left-turn lane's way: each direction's through lanes (<c>lanes:forward</c> / <c>:backward</c>, else what
    /// <c>lanes</c> leaves beside the centre lane, the odd one forward); null where it has none: not an Ontario street, untagged, a one-way,
    /// a divided carriageway, a bus lane (its lanes count otherwise), or lane counts that leave no lane each way.
    /// </summary>
    internal static (int Forward, int Backward)? TurnLaneLanes(Dictionary<string, string> t, sbyte oneWay, RoadFlags flags, RulesProfile rules)
    {
        if (rules.Street != StreetLook.Ontario || oneWay != 0 || (flags & RoadFlags.Divided) != 0) return null;
        bool tagged = (OsmClasses.Int(t.GetValueOrDefault("lanes:both_ways")) ?? 0) >= 1
            || t.GetValueOrDefault("turn:lanes:both_ways", "").Split(';').Contains("left")
            || t.GetValueOrDefault("centre_turn_lane") is "yes" || t.GetValueOrDefault("center_turn_lane") is "yes";
        if (!tagged || t.GetValueOrDefault("oneway") is "yes" or "1" or "-1" || t.ContainsKey("junction")) return null;
        if (t.GetValueOrDefault("highway") is not ("trunk" or "primary" or "secondary" or "tertiary" or "unclassified" or "residential")) return null;
        if (OsmBusLanes.Keys.Any(t.ContainsKey)) return null;
        int lanes = OsmClasses.Int(t.GetValueOrDefault("lanes")) ?? 0;
        int? fwd = OsmClasses.Int(t.GetValueOrDefault("lanes:forward")), bwd = OsmClasses.Int(t.GetValueOrDefault("lanes:backward"));
        if (fwd is null && bwd is null)
        {
            if (lanes == 0) return (1, 1);
            (fwd, bwd) = (lanes - 1 - (lanes - 1) / 2, (lanes - 1) / 2);
        }
        else if (lanes > 0) { fwd ??= lanes - 1 - bwd; bwd ??= lanes - 1 - fwd; }
        if (fwd is not (>= 1 and <= 4) || bwd is not (>= 1 and <= 4)) return null;
        return (fwd.Value, bwd.Value);
    }

    /// <summary>
    /// The way's cross section with its two-way left-turn lane (left to right along the drawing): the left kerb side, its backward
    /// lanes, the centre lane (a lane's width), its forward lanes, the right kerb side; null where <see cref="TurnLaneLanes"/> gives none.
    /// </summary>
    internal static ExplicitSection? TurnLaneSection(Part p, RulesProfile rules)
    {
        if (p.Merged is not null || TurnLaneLanes(p.Tags, p.Attr.OneWay, p.Flags, rules) is not var (nf, nb)) return null;
        var t = p.Tags;
        static int Cm(double m) => (int)Math.Round(m * 100, MidpointRounding.AwayFromZero);
        int lanes = nf + nb + 1;
        double w = OsmClasses.Metres(t.GetValueOrDefault("width")) is { } width and > 2 and < 40
            ? Math.Clamp(width / lanes, 2.75, 4.5)
            : rules.Lanes is { } widths ? widths.At(int.TryParse(OsmSpeed.Kmh(t.GetValueOrDefault("maxspeed")), NumberStyles.None, CultureInfo.InvariantCulture, out int k) ? k : 50) : 3.3;
        Kerb Side(string side) => new(TagSide(t, "sidewalk", side) is var walk && (walk is "yes" or "separate" || (walk == "" && (side == "right" ? p.WalkRight : p.WalkLeft))),
            TagSide(t, "cycleway", side), 0);
        var (left, right) = (Side("left"), Side("right"));
        var strips = new List<ExplicitSection.Strip>();
        void Bands(Kerb kerb, bool isRight)
        {
            var bands = new List<ExplicitSection.Strip>();   // outward from the kerb
            if (kerb.Walk) bands.Add(new(StripKind.Verge, BoulevardCm));
            if (kerb.Cycle is "track" or "opposite_track") bands.Add(new(StripKind.Path, BikePathCm));
            if (kerb.Walk) bands.Add(new(StripKind.Sidewalk, SidewalkCm));
            if (!isRight) bands.Reverse();
            strips.AddRange(bands);
        }
        static bool Lane(Kerb kerb) => kerb.Cycle is "lane" or "opposite_lane";
        Bands(left, isRight: false);
        if (Lane(left)) strips.Add(new(StripKind.BikeLane, BikeLaneCm, -1));
        for (int i = 0; i < nb; i++) strips.Add(new(StripKind.CarLane, Cm(w), -1));
        strips.Add(new(StripKind.TurnLane, Cm(w)));
        for (int i = 0; i < nf; i++) strips.Add(new(StripKind.CarLane, Cm(w), 1));
        if (Lane(right)) strips.Add(new(StripKind.BikeLane, BikeLaneCm, 1));
        Bands(right, isRight: true);
        return new ExplicitSection(strips);
    }
}
