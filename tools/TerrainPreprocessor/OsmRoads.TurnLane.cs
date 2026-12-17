using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design.Osm;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Two-way left-turn lanes (#2516): Ontario's arterials ("stroads") carry a centre lane down their length where drivers of both
/// directions wait to turn left (OTM Book 11 Fig. 34), except where a median parts them. A way gets one as an explicit section
/// (#2113, the overlay's <c>profile</c> column, like #2439's merged medians): its backward lanes, a <see cref="StripKind.TurnLane"/>, its
/// forward lanes, each side's kerb bands. Where OSM tags it (<c>lanes:both_ways</c>, <c>turn:lanes:both_ways=left</c>, the older
/// <c>centre_turn_lane=yes</c>) it is read; on an untagged primary, secondary or tertiary road whose lane count leaves one lane over
/// (an odd <c>lanes</c> split evenly, or <c>lanes</c> = forward + backward + 1) it is inferred. Ontario streets only.
/// </summary>
public static partial class OsmRoads
{
    /// <summary>Ways given a two-way left-turn lane: read from OSM's tags, inferred from the lane count; their length (m).</summary>
    public sealed class TurnLaneStats
    {
        public int Tagged, Inferred;
        public double TaggedM, InferredM;

        public string Format() => string.Create(CultureInfo.InvariantCulture,
            $"  two-way left-turn lanes (#2516): {Tagged:N0} ways tagged ({TaggedM / 1000:N1} km), {Inferred:N0} inferred from their lane count ({InferredM / 1000:N1} km)\n");
    }

    /// <summary>The road classes a two-way left-turn lane is inferred on (a tagged one is read on any two-way car road).</summary>
    private static readonly HashSet<string> TurnLaneInferredOn = ["primary", "secondary", "tertiary"];

    /// <summary>
    /// A way's lanes with a two-way left-turn lane: each direction's through lanes, and whether OSM tagged the centre lane (false:
    /// inferred); null where it has none: not an Ontario street, a one-way, a divided carriageway, a merged dual carriageway,
    /// a bus lane (its lanes count otherwise), or a lane count that leaves none over.
    /// </summary>
    internal static (int Forward, int Backward, bool Tagged)? TurnLaneLanes(Dictionary<string, string> t, sbyte oneWay, RoadFlags flags, RulesProfile rules)
    {
        if (rules.Street != StreetLook.Ontario || oneWay != 0 || (flags & RoadFlags.Divided) != 0) return null;
        if (t.GetValueOrDefault("oneway") is "yes" or "1" or "-1" || t.ContainsKey("junction")) return null;
        string highway = t.GetValueOrDefault("highway", "");
        if (highway is not ("primary" or "secondary" or "tertiary" or "trunk" or "unclassified" or "residential")) return null;
        if (OsmBusLanes.Keys.Any(t.ContainsKey)) return null;
        int lanes = OsmClasses.Int(t.GetValueOrDefault("lanes")) ?? 0;
        int? fwd = OsmClasses.Int(t.GetValueOrDefault("lanes:forward")), bwd = OsmClasses.Int(t.GetValueOrDefault("lanes:backward"));
        bool tagged = (OsmClasses.Int(t.GetValueOrDefault("lanes:both_ways")) ?? 0) >= 1
            || t.GetValueOrDefault("turn:lanes:both_ways", "").Split(';').Contains("left")
            || t.GetValueOrDefault("centre_turn_lane") is "yes" || t.GetValueOrDefault("center_turn_lane") is "yes";
        if (!tagged && t.ContainsKey("lanes:both_ways")) return null;   // lanes:both_ways=0: OSM says there is none
        if (fwd is null && bwd is null)
        {
            if (lanes < 3 || lanes % 2 == 0) return tagged && lanes == 0 ? (1, 1, true) : null;
            fwd = bwd = (lanes - 1) / 2;
        }
        else
        {
            if (lanes > 0) { fwd ??= lanes - 1 - bwd; bwd ??= lanes - 1 - fwd; }
            if (fwd is null || bwd is null) return null;
            // untagged: only where the lanes leave exactly one over for the centre
            if (!tagged && (lanes != fwd + bwd + 1 || lanes < 3)) return null;
        }
        if (fwd is not (>= 1 and <= 4) || bwd is not (>= 1 and <= 4)) return null;
        if (!tagged && !TurnLaneInferredOn.Contains(highway)) return null;
        return (fwd.Value, bwd.Value, tagged);
    }

    /// <summary>
    /// The way's cross section with its two-way left-turn lane (left to right along the drawing): the left kerb side, its backward
    /// lanes, the centre lane (a lane's width), its forward lanes, the right kerb side; null where <see cref="TurnLaneLanes"/> gives none.
    /// </summary>
    internal static ExplicitSection? TurnLaneSection(Part p, RulesProfile rules)
    {
        if (p.Merged is not null || TurnLaneLanes(p.Tags, p.Attr.OneWay, p.Flags, rules) is not var (nf, nb, _)) return null;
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
