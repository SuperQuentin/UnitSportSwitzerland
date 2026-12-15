using System;
using System.Collections.Generic;
using UnitSport.Adventure.Errands;
using UnitSport.Adventure.Places;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Npc;

// Plain C#, no Godot: linked into the unit tests (docs/notes/npc/sheets.md).

/// <summary>A neighbourhood as the area data describes it (#2346): its tags without their prefix ("old-town"), and a sentence or two for the prompt.</summary>
public sealed record NpcArea(string Name, string Description, IReadOnlyList<string> Tags);

/// <summary>Where neighbourhoods come from: the area data (#2346) implements it; until then there is none.</summary>
public interface INpcAreas
{
    /// <summary>The neighbourhood of a point, or null. The same answer on every peer that draws sheets.</summary>
    NpcArea? At(GlobalPos at);
}

/// <summary>
/// What the character tables know of a place (#2344): its <see cref="Tags"/> and the names around it, by the word a text holds in
/// braces ("peak" for <c>{peak}</c>). Made from what every peer has alike: the POI catalogue, the canton, the height, the area data.
/// The cover is the exception (it needs the tile): whoever passes it draws a sheet a peer without that tile cannot draw again.
/// Tags: <c>canton:BE</c>, <c>lang:de|fr|it|rm</c>, <c>near:hut</c> (and <c>station ship bus cablecar church castle lake peak pass dam
/// waterfall tower bridge</c>), <c>alt:low|mid|high</c>, <c>settled:town|village|remote</c>, <c>cover:forest|water|rock|ice|vines|paved|open</c>,
/// <c>area:...</c>.
/// </summary>
public sealed class NpcPlace
{
    private const float FarM = 12_000, RoundM = 4000, NearM = 1500, CentreM = 1000;

    public string Canton { get; init; } = "";
    /// <summary>The language spoken here: de, fr, it or rm.</summary>
    public string Language { get; init; } = "de";
    /// <summary>The nearest village, else the nearest named place, else "".</summary>
    public string Name => Names.GetValueOrDefault("place", "");
    public IReadOnlySet<string> Tags { get; init; } = new HashSet<string>();
    public IReadOnlyDictionary<string, string> Names { get; init; } = new Dictionary<string, string>();
    public NpcArea? Area { get; init; }

    /// <summary>The place round a point; <paramref name="language"/> is what is spoken there (<see cref="LanguageOf"/>).</summary>
    public static NpcPlace At(GlobalPos at, string canton, string language, PoiCatalogue pois, INpcAreas? areas = null, CoverClass? cover = null)
    {
        var tags = new HashSet<string>(StringComparer.Ordinal) { "lang:" + language };
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        if (canton.Length > 0) tags.Add("canton:" + canton);
        double alt = at.Alt;
        tags.Add(alt < 700 ? "alt:low" : alt < 1400 ? "alt:mid" : "alt:high");

        var found = new List<Poi>();
        pois.Near(at, CentreM, found, PoiKind.BusStop);
        tags.Add(found.Count >= 6 ? "settled:town" : found.Count > 0 ? "settled:village" : "settled:remote");

        // the nearest of each kind: its name fills the texts, its kind is a tag when it is close (a lake by its shore's box)
        foreach (var (kind, tag, radius) in Kinds)
        {
            pois.Near(at, radius, found, kind);
            if (Nearest(found, at, out double squared) is not { } best) continue;
            if (kind == PoiKind.Lake || squared <= NearM * NearM) tags.Add("near:" + tag);
            if (Named(best)) names[tag] = best.Name;
        }

        // "Meiringen, Bahnhof" is the village Meiringen
        pois.Near(at, RoundM, found, PoiKind.BusStop);
        found.RemoveAll(p => !Named(p));
        if (found.Exists(p => p.Is(PoiFlags.VillageStop))) found.RemoveAll(p => !p.Is(PoiFlags.VillageStop));
        if (Nearest(found, at, out _) is { } village) names["place"] = village.Name.Split(',')[0].Trim();
        else foreach (string word in InsteadOfAVillage) if (names.TryGetValue(word, out var name)) { names["place"] = name; break; }

        var area = areas?.At(at);
        if (area != null) foreach (string t in area.Tags) tags.Add("area:" + t);
        if (cover is { } c) tags.Add("cover:" + CoverTag(c));
        return new NpcPlace { Canton = canton, Language = language, Tags = tags, Names = names, Area = area };
    }

    /// <summary>The language of a point: its canton's; the cantons with two are split by 5 km cell, so that a village speaks one.</summary>
    public static string LanguageOf(string canton, GlobalPos at)
    {
        var (e, n) = Postkarte.CellOf(at.Lv95.E, at.Lv95.N);
        return GiverNames.Language(canton, ErrandHash.Of(e, n));
    }

    private static readonly string[] InsteadOfAVillage = ["station", "church", "hut", "ship", "castle", "pass", "peak"];

    private static readonly (PoiKind Kind, string Tag, float Radius)[] Kinds =
    [
        (PoiKind.Hut, "hut", NearM), (PoiKind.RailStation, "station", RoundM), (PoiKind.ShipLanding, "ship", NearM), (PoiKind.BusStop, "bus", NearM),
        (PoiKind.CableCarStation, "cablecar", NearM), (PoiKind.Church, "church", NearM), (PoiKind.Castle, "castle", RoundM), (PoiKind.Lake, "lake", RoundM),
        (PoiKind.Peak, "peak", FarM), (PoiKind.Pass, "pass", FarM), (PoiKind.Dam, "dam", RoundM), (PoiKind.Waterfall, "waterfall", RoundM),
        (PoiKind.LookoutTower, "tower", RoundM), (PoiKind.Bridge, "bridge", NearM),
    ];

    private static bool Named(Poi p) => p.Is(PoiFlags.Named) && p.Name.Length > 0;

    /// <summary>The nearest of a list, the smaller id of two as near: the same on every peer.</summary>
    private static Poi? Nearest(List<Poi> list, GlobalPos at, out double squared)
    {
        Poi? best = null;
        squared = double.MaxValue;
        foreach (var p in list)
        {
            double d = p.Pos.HorizontalDistanceSquaredTo(at);
            if (best == null || d < squared || d == squared && string.CompareOrdinal(p.Id, best.Id) < 0) (best, squared) = (p, d);
        }
        return best;
    }

    private static string CoverTag(CoverClass c) => c switch
    {
        CoverClass.Forest or CoverClass.OpenForest or CoverClass.Woodland or CoverClass.Shrub => "forest",
        CoverClass.Water or CoverClass.Wetland => "water",
        CoverClass.Rock or CoverClass.LooseRock or CoverClass.Scree or CoverClass.LooseScree or CoverClass.Boulders => "rock",
        CoverClass.Glacier or CoverClass.Snowfield => "ice",
        CoverClass.Vineyard => "vines",
        CoverClass.ParkingPublic or CoverClass.ParkingPrivate or CoverClass.RestArea or CoverClass.PavedArea => "paved",
        _ => "open",
    };
}

/// <summary>
/// When a sheet is drawn (#2344): the calendar's day (<c>Core.Calendar</c>), the world's hour and the festivals running. It moves mood,
/// activity, goal and topics, never who somebody is. Tags: <c>season:winter|spring|summer|autumn</c>,
/// <c>time:morning|midday|afternoon|evening|night</c>, <c>day:weekday|weekend</c>, <c>festival:any</c> and <c>festival:&lt;occasion id&gt;</c>.
/// </summary>
public readonly record struct NpcMoment(DateOnly Date, double Hour, IReadOnlyList<string>? Festivals = null)
{
    public string Season => Date.Month switch { 12 or 1 or 2 => "winter", <= 5 => "spring", <= 8 => "summer", _ => "autumn" };

    public string DayPart => Hour switch { >= 5 and < 11 => "morning", >= 11 and < 14 => "midday", >= 14 and < 18 => "afternoon", >= 18 and < 22 => "evening", _ => "night" };

    public IEnumerable<string> Tags()
    {
        yield return "season:" + Season;
        yield return "time:" + DayPart;
        yield return Date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? "day:weekend" : "day:weekday";
        if (Festivals is not { Count: > 0 } running) yield break;
        yield return "festival:any";
        foreach (string id in running) yield return "festival:" + id;
    }
}
