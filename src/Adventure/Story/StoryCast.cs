using System;
using System.Collections.Generic;

namespace UnitSport.Adventure.Story;

// Plain C#, no Godot: linked into the unit tests (docs/notes/adventure/story-cast.md).

/// <summary>What a cast entry is: a person (a skinned figure) or a prop (a model: the RUPPEN helicopter, the tin).</summary>
public enum CastKind
{
    Person,
    Prop,
}

/// <summary>
/// How a cast member or prop stands about when nothing moves it (#2483): a person stands (turning to a player within a few
/// metres) or sits on a bench; a prop lies still or circles its place (a helicopter over the village). A follower (the
/// escort's cast) walks: that is the server's, not an idle.
/// </summary>
public enum CastIdle
{
    Stand,
    /// <summary>On a bench of its own (drawn with it), the hands in the lap.</summary>
    Sit,
    /// <summary>A prop at rest on the ground.</summary>
    Still,
    /// <summary>A prop circling its place, <see cref="StoryCast.CircleRadiusM"/> round and <see cref="StoryCast.CircleHeightM"/> up, on the shared clock.</summary>
    Circle,
}

/// <summary>
/// One row of the story cast (#2483, main story plan 2 "Present-day cast"): the id missions and talks use (<c>TalkStep("anna",
/// ...)</c>, <c>StoryActor(..., "anna", ...)</c>), the name a line says, what it is, its age when it shows, its home (a place
/// for the Journal and the notes; where it stands is <see cref="StoryCast.Places"/>), the voice slot the babble voices of
/// step 3 fill, its idle, and a short line on its look (the look itself is <c>StoryCastLooks</c>: the same on every peer).
/// Every person is fictional (plan 8); real institutions keep their names.
/// </summary>
public sealed record CastMember(string Id, string Name, CastKind Kind, string Role, string Home, CastIdle Idle)
{
    /// <summary>Years, 0 when it does not matter (a prop, an age the plan leaves open).</summary>
    public int Age { get; init; }
    /// <summary>The babble voice (step 3 of #2393 fills it): the cast's own id until then.</summary>
    public string Voice { get; init; } = "";
    /// <summary>What the look is, in words (the model viewer's and the notes' line).</summary>
    public string Look { get; init; } = "";

    /// <summary>What the story calls them before it tells their name (#2662), as inside a sentence ("the old woman"). Empty: the name is no secret.</summary>
    public string Unknown { get; init; } = "";
    /// <summary>The player's story flag that tells the name (a later chapter sets it).</summary>
    public string KnownBy { get; init; } = "";

    public bool Known(Func<string, string?>? flag) => Unknown.Length == 0 || flag?.Invoke(KnownBy) != null;

    /// <summary>The name over a line they say: whole, or what they are called until it is told.</summary>
    public string Shown(Func<string, string?>? flag) => Known(flag) ? Name : char.ToUpperInvariant(Unknown[0]) + Unknown[1..];

    public string VoiceId => Voice.Length > 0 ? Voice : Id;
    public bool IsProp => Kind == CastKind.Prop;
    /// <summary>Seen only where a cutscene shows it, never standing at its place.</summary>
    public bool FilmOnly { get; init; }
}

/// <summary>
/// Where a cast member is when no mission places it (#2483): at a place, from an hour to an hour, in a stretch of the owner's
/// story (after a mission is done, before another one is). The first row of a cast member that holds wins; none: not in the
/// world for that player (Lina is in Cologne). LV95 as the notation the map gives (<c>AreaTarget</c>), the radius 1 m.
/// </summary>
public sealed record CastPlace(string Cast, AreaTarget At, float Heading = 0)
{
    /// <summary>Shown only once this mission is done (null: from the story's start).</summary>
    public string? After { get; init; }
    /// <summary>Shown only while this mission is not done (null: for ever).</summary>
    public string? Before { get; init; }
    /// <summary>Shown in these local hours only (null: all day).</summary>
    public HourWindow? Hours { get; init; }
    /// <summary>Flag conditions on the owner's story (a branch, the walk-away ending).</summary>
    public FlagCond[] When { get; init; } = [];
    /// <summary>The idle here (null: the cast member's own).</summary>
    public CastIdle? Idle { get; init; }

    /// <summary>Whether it holds for a story at this hour (the flags read through <paramref name="flag"/>).</summary>
    public bool Holds(IReadOnlyDictionary<string, long> done, Func<string, string?> flag, double hour)
    {
        if (!Opens(done, hour)) return false;
        foreach (var c in When) if (!c.Holds(flag(c.Flag))) return false;
        return true;
    }

    /// <summary>The same for a player's story and its attempt's choices, with no delegate (the server's 2 Hz watch).</summary>
    public bool Holds(QuestsProgress owner, QuestState? state, double hour)
    {
        if (!Opens(owner.Done, hour)) return false;
        foreach (var c in When) if (!c.Holds(QuestEngine.Flag(owner, state, c.Flag))) return false;
        return true;
    }

    private bool Opens(IReadOnlyDictionary<string, long> done, double hour) =>
        (After == null || done.ContainsKey(After)) && (Before == null || !done.ContainsKey(Before)) && (Hours is not { } h || h.Open(hour));
}

/// <summary>
/// The story cast (#2483, step 2 of #2393): the table of who and what, and where each one is between missions. Missions put
/// cast members elsewhere with <see cref="StoryActor"/>s; the phasing (<see cref="StoryPhasing"/>) decides who sees which.
/// Docs: <c>docs/notes/adventure/story-cast.md</c>.
/// </summary>
public static class StoryCast
{
    // ---- the prologue's missions, by the ids step 6 gives them (a place keyed to one not yet written never holds "after")
    public const string P1 = "story-p1", P2 = "story-p2", P3 = "story-p3";

    /// <summary>The flag of the chapter that tells the old woman's name (#2662); nothing sets it yet.</summary>
    public const string AnnaKnown = "story.anna";

    /// <summary>A circling prop's circle: radius and height over its place, metres; one turn in <see cref="CircleSeconds"/>.</summary>
    public const float CircleRadiusM = 220, CircleHeightM = 160, CircleSeconds = 70;

    // the places, from the map (WGS84 → LV95, to be checked in game with the region built; docs/notes/adventure/story-cast.md)
    public static readonly AreaTarget BeizTerrace = new("Beiz Aletschblick, Bettmeralp", 2648058, 1137936, 1);
    public static readonly AreaTarget BeizDoor = new("Beiz Aletschblick door", 2648067.5, 1137942.5, 1);
    public static readonly AreaTarget ErnenSquare = new("Ernen, the village square", 2654378, 1138871, 1);
    /// <summary>Beside the door, at the way in.</summary>
    public static readonly AreaTarget BeizBoard = new("Beiz Aletschblick, the board", 2648066.4, 1137941.0, 1);
    public static readonly AreaTarget ErnenHouse = new("a house in Ernen", 2654348, 1138900, 1);
    public static readonly AreaTarget BettmeralpGuides = new("Bettmeralp, the guides' bench", 2648114, 1138063, 1);
    public static readonly AreaTarget Bettmerhorn = new("Bettmerhorn", 2649322, 1140558, 1);
    public static readonly AreaTarget BrigPolice = new("Kantonspolizei Wallis, Brig", 2642388, 1129860.5, 1);
    public static readonly AreaTarget BrigFilmLab = new("Fotolabor, Brig", 2642320, 1129848, 1);
    public static readonly AreaTarget SionHeliport = new("Ruppen Heli, Sion", 2591887, 1118900, 1);
    public static readonly AreaTarget Jungfraujoch = new("Jungfraujoch research station", 2641927, 1155291, 1);
    public static readonly AreaTarget GotthardFortress = new("Gotthard fortress museum", 2686450, 1156722, 1);
    public static readonly AreaTarget MeltwaterChannel = new("Aletsch glacier's edge, meltwater channel", 2648518, 1141962, 1);

    public static readonly CastMember[] All =
    {
        new("anna", "Anna Imboden", CastKind.Person, "the old woman with the choughs; the heart of the story", "Ernen", CastIdle.Sit)
            { Age = 92, Look = "92, white hair in a bun, a dark cardigan and a long skirt, sturdy shoes; choughs at her feet", Unknown = "the old woman", KnownBy = AnnaKnown },
        new("edith", "Edith Zumthurm", CastKind.Person, "runs the Beiz Aletschblick, hires the newcomer", "Bettmeralp", CastIdle.Stand)
            { Age = 55, Look = "mid-fifties, auburn bob, the Beiz's edelweiss blouse and a long dark skirt" },
        new("sepp", "Sepp Kalbermatten", CastKind.Person, "the village guide; leads chapter A", "Bettmeralp", CastIdle.Stand)
            { Age = 64, Look = "64, grey crew cut and stubble, the guide's felt hat, breeches and knee socks, boots" },
        new("corinne", "Corinne Bregy", CastKind.Person, "Kantonspolizei Wallis, logs glacier finds", "Brig", CastIdle.Stand)
            { Age = 38, Look = "late thirties, dark hair tied back, the Kantonspolizei's dark blue uniform and cap, boots" },
        new("mirjam", "Dr. Mirjam Lenz", CastKind.Person, "Konrad's grand-niece, physicist at the Jungfraujoch; leads chapter B", "Bern", CastIdle.Stand)
            { Age = 41, Look = "early forties, blonde ponytail, round glasses, a red shell jacket and cargo trousers" },
        new("gisler", "Hans-Ulrich Gisler", CastKind.Person, "retired fortress commander, guide at the Gotthard museum; leads chapter C", "Andermatt", CastIdle.Stand)
            { Age = 78, Look = "78, bald with a grey fringe, a felt hat, an olive field jacket over a shirt, dark trousers" },
        new("remo", "Remo Ruppen", CastKind.Person, "Toni's grandson, heli tours from Sion; the rival who turns", "Sion", CastIdle.Stand)
            { Age = 35, Look = "35, a dark quiff, black shades, a navy polo with the company's colours, cargo trousers" },
        new("lina", "Lina Imboden", CastKind.Person, "Anna's granddaughter, an ESA astronaut in training", "Cologne", CastIdle.Stand)
            { Age = 33, Look = "early thirties, short dark hair, a blue training polo and trousers, white sneakers" },
        new("filmlab", "Bruno Eyer", CastKind.Person, "runs the last film lab in Brig (the prologue's minor part)", "Brig", CastIdle.Stand)
            { Age = 67, Look = "late sixties, grey shaggy hair, round glasses, a grey work coat" },
        // props: missions phase them in like people
        new("ruppen-heli", "The RUPPEN helicopter", CastKind.Prop, "Remo's tour helicopter, RUPPEN on its tail", "Sion", CastIdle.Circle)
            { Look = "a light helicopter in red and white, RUPPEN on the boom" },
        new("tin", "The aluminium tin", CastKind.Prop, "the 1957 tin the ice gives back, \"A.I. · 1957\" on the lid", "the Aletsch glacier", CastIdle.Still)
            { Look = "a dented aluminium tin, a hand long, scratched lid" },
        new("train", "The red train", CastKind.Prop, "the train that brings the newcomer and goes on to Brig", "Betten Talstation", CastIdle.Still)
            { Look = "a red metre-gauge train of two cars" },
        new("stake", "The old measuring stake", CastKind.Prop, "last year's stake on the ice, its red mark at chest height", "the Aletsch glacier", CastIdle.Still)
            { Look = "a pale pole with a red ring, a cairn at its foot" },
        new("bench", "The empty bench", CastKind.Prop, "the terrace without the old woman, her choughs still waiting", "Bettmeralp", CastIdle.Still)
            { Look = "a wooden bench, five choughs before it" },
        new("board", "The Beiz's board", CastKind.Prop, "Edith's chalkboard before the door: whose house it is, and what there is to eat", "Bettmeralp", CastIdle.Still)
            { Look = "a wooden folding board, chalk: Beiz Aletschblick, barley soup" },
        new("cabin", "The cable car's cabin", CastKind.Prop, "the cabin that comes down as the newcomer looks up", "Betten Talstation", CastIdle.Still)
            { Look = "the cable car's red cabin, hanging from its grip", FilmOnly = true },
        new("pigeon", "The pigeon", CastKind.Prop, "walks past the film lab, in no hurry", "Brig", CastIdle.Still)
            { Look = "a grey town pigeon, its head going with its steps", FilmOnly = true },
    };

    private static readonly Dictionary<string, CastMember> ById = Index();

    private static Dictionary<string, CastMember> Index()
    {
        var d = new Dictionary<string, CastMember>(StringComparer.Ordinal);
        foreach (var c in All) d[c.Id] = c;
        return d;
    }

    /// <summary>A cast entry by id, or null (a mission naming an unknown id shows nothing).</summary>
    public static CastMember? Get(string id) => ById.GetValueOrDefault(id);

    /// <summary>
    /// Where the cast is between missions, in order (the first row of a cast member that holds wins). The prologue's: Anna on
    /// the Beiz's terrace in the afternoon until P3 is done (met as "the old woman", her name told by a later chapter), at home in Ernen
    /// otherwise; Edith at her Beiz by day; Sepp on the guides' bench; Corinne at the Brig post by day; the film lab's man in
    /// his shop by day; Remo at his heliport. Mirjam, Gisler and Lina come with their chapters (step 6 and later).
    /// </summary>
    public static readonly CastPlace[] Places =
    {
        new("anna", BeizTerrace, 150) { Before = P3, Hours = new HourWindow(13, 18) },
        new("anna", ErnenHouse, 140) { Hours = new HourWindow(7, 21) },
        new("edith", BeizDoor, 160) { Hours = new HourWindow(7, 23) },
        new("sepp", BettmeralpGuides, 300) { Hours = new HourWindow(6, 20) },
        new("corinne", BrigPolice, 0) { Hours = new HourWindow(7, 18) },
        new("filmlab", BrigFilmLab, 90) { Hours = new HourWindow(8, 18) },
        new("remo", SionHeliport, 270) { Hours = new HourWindow(7, 19) },
    };

    /// <summary>The first place of <paramref name="cast"/> that holds for a story at an hour, or null.</summary>
    public static CastPlace? PlaceOf(string cast, IReadOnlyDictionary<string, long> done, Func<string, string?> flag, double hour)
    {
        foreach (var p in Places)
            if (p.Cast == cast && p.Holds(done, flag, hour)) return p;
        return null;
    }

    /// <summary>The same for a player's story (and its attempt's choices), with no delegate.</summary>
    public static CastPlace? PlaceOf(string cast, QuestsProgress owner, QuestState? state, double hour)
    {
        foreach (var p in Places)
            if (p.Cast == cast && p.Holds(owner, state, hour)) return p;
        return null;
    }

    /// <summary>The table's own errors (ids twice, places of unknown ids, an empty name): the unit tests read it.</summary>
    public static List<string> Problems()
    {
        var bad = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in All)
        {
            if (!seen.Add(c.Id)) bad.Add($"{c.Id}: twice");
            if (string.IsNullOrWhiteSpace(c.Name)) bad.Add($"{c.Id}: no name");
            if (c.Unknown.Length > 0 != c.KnownBy.Length > 0) bad.Add($"{c.Id}: a hidden name and the flag that tells it go together");
            if (c.Id.Contains('/')) bad.Add($"{c.Id}: '/' is the phasing key's separator");
            if (c.IsProp != (c.Idle is CastIdle.Still or CastIdle.Circle)) bad.Add($"{c.Id}: a {c.Kind} idles {c.Idle}");
        }
        foreach (var p in Places)
            if (Get(p.Cast) == null) bad.Add($"a place of unknown cast {p.Cast}");
        return bad;
    }
}
