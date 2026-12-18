using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using UnitSport.Npc.News;
using UnitSport.Terrain.Format;

namespace UnitSport.NewsService;

/// <summary>
/// A cantonal police's press-release feed (RSS 2.0). Off unless NEWS_ALLOW lists it: no police has agreed to the reuse yet
/// (docs/notes/npc/news-sources.md). A fact keeps a kind, a place, a day and at most a count of dead and injured, in our words;
/// never a name, an age, a nationality or an address, because none of them is ever read.
/// </summary>
public sealed partial class PoliceSource(string name, string url, string canton, string source) : ISource
{
    public string Name => name;
    public TimeSpan Every => TimeSpan.FromMinutes(15);
    public bool Snapshot => true;

    public async Task<IReadOnlyList<NewsFact>> Fetch(Intake ctx, CancellationToken ct) =>
        Parse(Encoding.UTF8.GetString(await ctx.Http.Get(url, null, ct)), name, canton, source, ctx);

    // First match wins, so the specific kinds come before "accident", and "witnesses" (which most reports of any kind end with) last.
    // Matched on the headline folded to lower case without accents: "Brûlé" is "brule", "Überfall" is "uberfall".
    static readonly (Regex Re, NewsKind Kind, string Clause)[] Kinds = Table(
        (@"avalanche|lawine|valanga", NewsKind.Avalanche, "there was an avalanche"),
        (@"noy[ea]|noyade|ertrunk|ertrink|badeunfall|annegat", NewsKind.Accident, "there was a drowning"),
        (@"disparu|disparition|vermisst|scompars", NewsKind.Police, "a person is missing"),
        (@"montagne|alpin|randonn|bergunfall|bergwander|wander|absturz|abgesturzt|escursion|crevasse|gletscher|glacier|via ferrata|klettersteig|parapente|gleitschirm|parapendio|skifahr|skieur|sciatore", NewsKind.Accident, "there was a mountain accident"),
        (@"incendie|\bfeu\b|\bfeux\b|brand|feuer|incendio|flamme|fiamme", NewsKind.Fire, "there was a fire"),
        (@"cambriol|\bvols?\b|brigand|braquage|einbruch|diebstahl|\braub|uberfall|furto|rapina|scasso|\bvoleurs?\b|\bdieb", NewsKind.Police, "there was a burglary or robbery"),
        (@"arrest|interpell|festnahme|festgenommen|verhaft|fermat|ammanett", NewsKind.Police, "someone was arrested"),
        (@"accident|collision|carambolage|unfall|auffahr|kollision|incident[ei] stradal|scontro|tamponamento|sortie de route|renvers|uberschlag|embouti", NewsKind.Accident, "there was an accident"),
        (@"temoin|zeugen|testimoni", NewsKind.Police, "the police are looking for witnesses"));

    // a person found again, a drill, a campaign or the year's figures: the kind's clause would be false, so the item is left unread
    static readonly Regex NotNews = new(@"retrouve|aufgefunden|gefunden|ritrovat|localise|exercice|\bubung|ubung\b|esercitazione|prevention|pravention|prevenzione|campagne|kampagne|campagna|statisti|bilan\b|bilanz|bilancio",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    static (Regex, NewsKind, string)[] Table(params (string, NewsKind, string)[] rows) =>
        rows.Select(r => (new Regex(r.Item1, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)), r.Item2, r.Item3)).ToArray();

    static readonly Regex Road = new(@"route|circulation|voiture|moto|auto|vehicule|camion|lkw|velo|fahrrad|strasse|verkehr|stradal|bus\b|train|zug|bahn|treno", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    static readonly Regex Work = new(@"travail|arbeit|lavoro", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    const string Number = @"\d{1,2}|une?|uno|ein|eine|einen|einem|einer|deux|due|zwei|trois|tre|drei|quatre|quattro|vier|cinq|cinque|funf|six|sei|sechs|sept|sette|sieben|huit|otto|acht";
    const string Who = @"(?:(?:personnes?|persone|personen|hommes?|femmes?|enfants?|mann|manner|frau|frauen|kind|kinder|uomo|uomini|donna|donne|bambino|bambini)\s+)?(?:(?:sont|est|ont|a|ist|sind|wurde|wurden|sono|e|ha)\s+)?";
    static readonly Regex Dead = new(@"\b(?<n>" + Number + @")\s+" + Who + @"(?:mort|morts|morte|mortes|decede|decedes|decedee|decedees|deces|tue|tues|tuee|tuees|tot|tote|toter|toten|getotet|morti|morto|morta|deceduto|deceduti|uccis[oi])\b", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    static readonly Regex Hurt = new(@"\b(?<n>" + Number + @")\s+" + Who + @"(?:blesse|blesses|blessee|blessees|verletzt|verletzte|verletzter|verletzten|ferit[oiae])\b", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    static readonly Regex Tags = new("<[^>]*>", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    static readonly string[] Words = ["un", "une", "uno", "ein", "eine", "einen", "einem", "einer", "deux", "due", "zwei", "trois", "tre", "drei", "quatre", "quattro", "vier", "cinq", "cinque", "funf", "six", "sei", "sechs", "sept", "sette", "sieben", "huit", "otto", "acht"];
    static readonly int[] Values = [1, 1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 3, 3, 3, 4, 4, 4, 5, 5, 5, 6, 6, 6, 7, 7, 7, 8, 8, 8];

    /// <summary>The one number the text gives, or 0 when it gives none or two that differ ("the count is only said when it is clear").</summary>
    static int Count(Regex re, string text)
    {
        var found = new HashSet<int>();
        foreach (Match m in re.Matches(text))
        {
            string n = m.Groups["n"].Value;
            int w = Array.IndexOf(Words, n);
            found.Add(w >= 0 ? Values[w] : int.Parse(n, Fmt.Inv));
        }
        return found.Count == 1 && found.First() > 0 ? found.First() : 0;
    }

    /// <summary>The kind and the clause of a headline, with the counts of dead and injured it gives; null when it is none of the known kinds.</summary>
    public static (NewsKind Kind, string Clause, int Dead, int Hurt)? Classify(string title, string description)
    {
        string t = PlaceIndex.Normalize(title);
        if (NotNews.IsMatch(t)) return null;
        foreach (var (re, kind, baseClause) in Kinds)
        {
            if (!re.IsMatch(t)) continue;
            string clause = baseClause;
            if (clause == "there was an accident")
                clause = Work.IsMatch(t) ? "there was a workplace accident" : Road.IsMatch(t) ? "there was a road accident" : clause;
            string all = t + " " + PlaceIndex.Normalize(description.Length > 300 ? description[..300] : description);
            return (kind, clause, Count(Dead, all), Count(Hurt, all));
        }
        return null;
    }

    public static List<NewsFact> Parse(string rss, string feed, string canton, string source, Intake ctx)
    {
        var res = new List<NewsFact>();
        if (SiriSource.Load(rss) is not { Root: { } root }) throw new UnreadableException("not XML");
        foreach (var item in root.Descendants().Where(d => d.Name.LocalName == "item"))
        {
            string? Field(string n) => item.Elements().FirstOrDefault(e => e.Name.LocalName == n)?.Value;
            string title = Fmt.Tidy(WebUtility.HtmlDecode(Tags.Replace(Field("title") ?? "", " ")));
            string desc = Fmt.Tidy(WebUtility.HtmlDecode(Tags.Replace(Field("description") ?? "", " ")));
            string key = Field("guid") ?? Field("link") ?? title;
            string id = feed + ":" + Fmt.Hash(key);
            if (title.Length == 0 || !Fmt.TryUtc(Field("pubDate"), out var pub)) { ctx.Skip(id, "no title or date"); continue; }
            if (pub < ctx.Now.AddHours(-24) || pub > ctx.Now.AddHours(1)) continue;
            if (Classify(title, desc) is not { } k) { ctx.Skip(id, "no known kind"); continue; }
            if (ctx.Places.InHeadline(title, canton) is not { } place) { ctx.Skip(id, "no place in the headline"); continue; }
            var local = Fmt.Local(pub);
            string counts = (k.Dead, k.Hurt) switch
            {
                (> 0, > 0) => $" with {k.Dead.ToString(Fmt.Inv)} dead and {k.Hurt.ToString(Fmt.Inv)} injured",
                (> 0, _) => $" with {k.Dead.ToString(Fmt.Inv)} dead",
                (_, > 0) => $" with {k.Hurt.ToString(Fmt.Inv)} injured",
                _ => "",
            };
            var nums = new List<string>();
            if (k.Dead > 0) nums.Add(k.Dead.ToString(Fmt.Inv));
            if (k.Hurt > 0) nums.Add(k.Hurt.ToString(Fmt.Inv));
            nums.Add(Fmt.DayNum(local));
            string link = Field("link")?.Trim() ?? "";
            var fact = new NewsFact
            {
                Id = id,
                Kind = k.Kind,
                What = k.Clause + counts,
                Where = "in " + place.Name,
                When = "as reported on " + Fmt.Day(local),        // the incident's own day is not known
                Numbers = nums.ToArray(),
                Names = [[place.Name]],
                Source = source,
                Url = link.StartsWith("https://", StringComparison.Ordinal) ? link : "",
                Published = pub,
                Expires = pub.AddHours(24),
                Cantons = [place.Canton],
                Place = place,
            };
            if (ctx.Ok(fact)) res.Add(fact);
        }
        return res;
    }
}
