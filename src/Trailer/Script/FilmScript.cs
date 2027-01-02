using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using UnitSport.Terrain.Format;

namespace UnitSport.Trailer;

// Plain C#, no Godot: linked into the unit tests (FilmScriptTests). The script is untrusted input
// (an outside AI writes it, #3571): everything read is typed, bounded and checked, and every problem is reported.

/// <summary>One thing wrong with a script: where (<c>scenes[1].props[0].at</c>) and what, with what is allowed.</summary>
public sealed record ScriptProblem(string Where, string Message)
{
    public override string ToString() => $"{Where}: {Message}";
}

/// <summary>A prop a script can ask for; <paramref name="Size"/> is width, height, depth in metres at scale 1.</summary>
public sealed record CatalogueProp(string Name, string Description, double[] Size, bool OutdoorsOnly = false);

/// <summary>What the game offers a script, handed to the validator as data. <paramref name="Places"/> null: no place index.</summary>
public sealed record FilmCatalogue(IReadOnlyList<string> Faces, IReadOnlyList<string> Gestures, IReadOnlyList<CatalogueProp> Props,
    PlaceIndex? Places = null);

public sealed record ScriptSource(string Id, string Text, string Url);

/// <summary>
/// A moment of a scene: <c>"1"</c> the start of sentence 1 (from 0), <c>"1:evening"</c> when that word of it is said,
/// either with an offset in seconds (<c>"1:evening +0.5"</c>).
/// </summary>
public sealed record ScriptCue(int Sentence, string? Word, double Offset)
{
    /// <summary>The moment on the scene's clock, from its laid sentences.</summary>
    public double At(IReadOnlyList<TimedLine> lines)
    {
        var line = lines[Sentence];
        return Math.Max(0, (Word == null ? line.T : line.At(Word)) + Offset);
    }
}

public sealed record ScriptWhere(string? Place, double East, double North, double Heading, double Hour, string Weather);
public sealed record ScriptView(int Sentence, string Camera, double Push);
public sealed record ScriptHostCue(ScriptCue On, string Face, string? Gesture);
public sealed record ScriptProp(string Prop, string At, double Scale, double Turn, ScriptCue? Enter, ScriptCue? Leave,
    string Motion, string? To, ScriptCue? Move);
public sealed record ScriptFlow(string From, string To, string Colour, ScriptCue? On, ScriptCue? Off);
public sealed record ScriptBar(string Label, double Value, string Colour);
public sealed record ScriptBoard(ScriptCue On, string Draw, string Value, string Label, string From, string To, string Text,
    string Colour, IReadOnlyList<ScriptBar> Bars, IReadOnlyList<string> Items);
public sealed record ScriptSound(ScriptCue On, string Name);

public sealed record ScriptScene(string Name, IReadOnlyList<string> Say, double Hold, ScriptWhere? Where, bool Night,
    IReadOnlyList<ScriptView> Views, IReadOnlyList<ScriptHostCue> Host, IReadOnlyList<ScriptProp> Props,
    IReadOnlyList<ScriptFlow> Flows, IReadOnlyList<ScriptBoard> Board, IReadOnlyList<ScriptSound> Sounds,
    IReadOnlyList<string> Sources);

/// <summary>An explainer short as data (docs/notes/trailer/film-scripts.md): no C# per film.</summary>
public sealed record FilmScript(string Name, string Title, IReadOnlyList<ScriptSource> Sources, IReadOnlyList<ScriptScene> Scenes)
{
    public const int MaxBytes = 64 * 1024, MaxDepth = 8, MaxScenes = 14, MaxSentences = 4, MaxSentence = 160;
    /// <summary>A caption (a sentence, or a part of it between <c>|</c>) that still reads in the tall frame.</summary>
    public const int MaxCaption = 42, MaxWord = 18;
    public const double MaxSeconds = 70;

    public static readonly string[] StudioCameras = ["close", "table", "near", "board", "wide"];
    public static readonly string[] OutdoorCameras = ["close", "medium", "wide", "orbit", "rise"];
    public static readonly string[] StudioSlots =
        ["table-left", "table-centre", "table-right", "table-front", "table-above", "floor-left", "floor-right", "board-left"];
    public static readonly string[] OutdoorSlots =
        ["left", "right", "front-left", "front-right", "back-left", "back-right", "above-left", "above-right"];
    public static readonly string[] Motions = ["none", "spin", "bob", "pulse", "slide"];
    public static readonly string[] Colours = ["amber", "green", "grid"];
    public static readonly string[] Inks = ["white", "amber", "green", "grid"];
    public static readonly string[] Draws = ["number", "bars", "arrow", "list", "text"];
    public static readonly string[] Sounds = ["pop", "ding", "down", "ping"];
    public static readonly string[] Weathers = ["clear", "cloudy", "snow"];

    /// <summary>Names that are another film's, or no folder's: a script's name is its folder.</summary>
    private static readonly HashSet<string> Reserved = new(
        "story showcase drognens bubbles ufo invasion doors fondue tourist london workshop solar con prn aux nul".Split(' ')
            .Concat(Enumerable.Range(0, 10).SelectMany(i => new[] { $"com{i}", $"lpt{i}" })), StringComparer.Ordinal);

    private static readonly Regex Slug = new(@"^[a-z0-9][a-z0-9-]{0,39}\z");
    private static readonly Regex CueText = new(@"^(?<i>\d{1,2})(?::(?<w>.*?))?(?:\s+(?<o>[+-]\d{1,2}(?:\.\d{1,3})?))?\z");

    private static readonly Regex Figure = new(
        @"\d|%|\b(percent|half|halves|quarter|third|twice|double|triple|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|" +
        @"fifteen|twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety|hundred|thousand|million|billion|dozen)s?\b",
        RegexOptions.IgnoreCase);

    /// <summary>A name a script may have: a slug, not another film's. Safe as a file and folder name.</summary>
    public static bool IsName(string name) => Slug.IsMatch(name) && !Reserved.Contains(name);

    /// <summary>The sentences as spoken: without the caption marks.</summary>
    public static string Spoken(string sentence) => sentence.Replace("|", "");

    /// <summary>
    /// Reads and checks a script. Returns every problem found; <c>Film</c> is null when there is any.
    /// </summary>
    public static (FilmScript? Film, IReadOnlyList<ScriptProblem> Problems) Read(string json, FilmCatalogue catalogue)
    {
        var problems = new List<ScriptProblem>();
        void Bad(string where, string message) { if (problems.Count < 200) problems.Add(new(where, message)); }

        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxBytes)
        {
            Bad("script", $"larger than {MaxBytes} bytes");
            return (null, problems);
        }
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = MaxDepth }); }
        catch (JsonException e)
        {
            Bad("script", $"not valid JSON (no comments, no trailing commas, at most {MaxDepth} levels): {e.Message}");
            return (null, problems);
        }
        using (doc)
        {
            var film = ReadFilm(doc.RootElement, catalogue, Bad);
            return (problems.Count == 0 ? film : null, problems);
        }
    }

    private static FilmScript ReadFilm(JsonElement root, FilmCatalogue catalogue, Action<string, string> bad)
    {
        var o = Node.Of(root, "script", bad);
        string name = o.Text("name", 40, required: true) ?? "";
        if (name.Length > 0 && !Slug.IsMatch(name)) o.Bad("name", "must be a slug: a-z, 0-9 and -, at most 40, not starting with -");
        else if (Reserved.Contains(name)) o.Bad("name", $"\"{name}\" is taken by the game: pick another");
        string title = o.Text("title", 100, required: true) ?? "";

        var sources = o.List("sources", 30, (s, _) =>
        {
            var source = new ScriptSource(s.Text("id", 40, required: true) ?? "", s.Text("text", 300, required: true) ?? "",
                s.Text("url", 500, required: true) ?? "");
            if (source.Url.Length > 0 && !(Uri.TryCreate(source.Url, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https")))
                s.Bad("url", "must be a full http or https address");
            s.Done();
            return source;
        });
        foreach (var g in sources.GroupBy(s => s.Id).Where(g => g.Key.Length > 0 && g.Count() > 1))
            o.Bad("sources", $"two sources share the id \"{g.Key}\"");

        var scenes = o.List("scenes", MaxScenes, (s, i) => ReadScene(s, i, catalogue, sources));
        if (scenes.Count == 0) o.Bad("scenes", $"1 to {MaxScenes} scenes are needed");
        double seconds = scenes.Sum(s => s.Say.Count == 0 ? 0 : SpeechTiming.Lay(s.Say.Select(Spoken).ToList()).Steps * SpeechTiming.Step + s.Hold);
        if (seconds > MaxSeconds)
            o.Bad("scenes", string.Create(CultureInfo.InvariantCulture,
                $"the film lasts about {seconds:F0} s at a reading pace, at most {MaxSeconds:F0}: say less (about {SpeechTiming.CharsPerSecond:F0} characters a second)"));
        o.Done();
        return new FilmScript(name, title, sources, scenes);
    }

    private static ScriptScene ReadScene(Node s, int index, FilmCatalogue catalogue, IReadOnlyList<ScriptSource> sources)
    {
        string name = s.Text("name", 24) ?? $"Scene {index + 1}";

        // ---- what is said
        var say = s.Strings("say", MaxSentences, MaxSentence);
        if (say.Count == 0) s.Bad("say", $"1 to {MaxSentences} sentences are needed");
        for (int i = 0; i < say.Count; i++) CheckSentence(s, i, say[i]);
        var spoken = say.Select(Spoken).ToList();
        var lines = SpeechTiming.Lay(spoken).Lines;

        double hold = s.Number("hold", 0, 5) ?? 0;

        // ---- where
        ScriptWhere? where = s.Child("where") is { } w ? ReadWhere(w, catalogue) : null;
        bool outdoors = where != null;
        bool night = s.Flag("night") ?? false;
        if (night && outdoors) s.Bad("night", "is the Workshop's blue light: outdoors set where.hour instead");

        ScriptCue? Cue(Node n, string field, bool required = false)
        {
            string? text = n.Text(field, 60, required);
            if (text == null) return null;
            var m = CueText.Match(text);
            if (!m.Success)
            {
                n.Bad(field, $"\"{text}\" is not a cue: \"1\" (start of sentence 1, from 0), \"1:word\", or either with \" +0.5\"");
                return null;
            }
            int sentence = int.Parse(m.Groups["i"].Value, CultureInfo.InvariantCulture);
            if (sentence >= spoken.Count)
            {
                n.Bad(field, $"sentence {sentence} does not exist: this scene has sentences 0 to {spoken.Count - 1}");
                return null;
            }
            string? word = m.Groups["w"].Success ? m.Groups["w"].Value.Trim() : null;
            if (word != null && (word.Length == 0 || !spoken[sentence].Contains(word, StringComparison.OrdinalIgnoreCase)))
            {
                n.Bad(field, $"\"{word}\" is not in sentence {sentence}: \"{spoken[sentence]}\"");
                return null;
            }
            double offset = m.Groups["o"].Success ? double.Parse(m.Groups["o"].Value, CultureInfo.InvariantCulture) : 0;
            return new ScriptCue(sentence, word, offset);
        }
        // a cue's time at the reading pace, to check the order of things
        double Time(ScriptCue? cue, double none) => cue == null ? none : cue.At(lines);

        // ---- cameras
        var cameras = outdoors ? OutdoorCameras : StudioCameras;
        double maxPush = outdoors ? 3 : 1;
        var views = s.List("views", MaxSentences, (v, _) =>
        {
            var view = new ScriptView((int)(v.Number("sentence", 0, MaxSentences - 1, required: true, whole: true) ?? 0),
                v.Choice("camera", cameras, required: true) ?? cameras[0], v.Number("push", -maxPush, maxPush) ?? (outdoors ? 0.4 : 0.2));
            if (view.Sentence >= Math.Max(1, say.Count)) v.Bad("sentence", $"this scene has sentences 0 to {say.Count - 1}");
            v.Done();
            return view;
        });
        if (views.Count > 0 && views[0].Sentence != 0) s.Bad("views[0].sentence", "the first view starts at sentence 0");
        for (int i = 1; i < views.Count; i++)
            if (views[i].Sentence <= views[i - 1].Sentence) s.Bad($"views[{i}].sentence", "each view starts at a later sentence than the one before");

        // ---- the host
        var host = s.List("host", 10, (h, _) =>
        {
            var on = Cue(h, "on", required: true);
            string face = h.Choice("face", catalogue.Faces) ?? "Happy";
            string? gesture = h.Choice("gesture", catalogue.Gestures.Prepend("none").ToList());
            h.Done();
            return new ScriptHostCue(on ?? new(0, null, 0), face, gesture == "none" ? null : gesture);
        });
        for (int i = 1; i < host.Count; i++)
            if (Time(host[i].On, 0) < Time(host[i - 1].On, 0)) s.Bad($"host[{i}].on", "is before the cue above it: list them in the order they happen");

        // ---- props and flows
        var slots = outdoors ? OutdoorSlots : StudioSlots;
        string propNames = string.Join(", ", catalogue.Props.Where(p => outdoors || !p.OutdoorsOnly).Select(p => p.Name));
        var props = s.List("props", 12, (p, _) =>
        {
            string prop = p.Text("prop", 40, required: true) ?? "";
            var entry = catalogue.Props.FirstOrDefault(c => c.Name == prop);
            if (prop.Length > 0 && entry == null) p.Bad("prop", $"no prop \"{prop}\". Allowed: {propNames}");
            else if (entry is { OutdoorsOnly: true } && !outdoors) p.Bad("prop", $"\"{prop}\" only stands outdoors. Allowed here: {propNames}");
            string at = p.Choice("at", slots, required: true) ?? "";
            double scale = p.Number("scale", 0.2, 5) ?? 1, turn = p.Number("turn", -360, 360) ?? 0;
            var enter = Cue(p, "enter");
            var leave = Cue(p, "leave");
            string motion = p.Choice("motion", Motions) ?? "none";
            string? to = p.Choice("to", slots);
            var move = Cue(p, "move");
            if (motion == "slide" && to == null) p.Bad("to", "a slide needs the slot it slides to");
            if (motion != "slide" && (to != null || move != null)) p.Bad("motion", "\"to\" and \"move\" are only for motion \"slide\"");
            if (leave != null && Time(leave, 0) <= Time(enter, 0)) p.Bad("leave", "is not after \"enter\"");
            if (entry is { OutdoorsOnly: true } && (motion != "none" || enter != null || leave != null || scale != 1))
                p.Bad("prop", $"\"{prop}\" is parked for the whole scene: no scale, motion, enter or leave");
            p.Done();
            return new ScriptProp(prop, at, scale, turn, enter, leave, motion, to, move);
        });
        for (int i = 0; i < props.Count; i++)
            for (int j = 0; j < i; j++)
                if (props[i].At.Length > 0 && props[i].At == props[j].At
                    && Time(props[i].Enter, 0) < Time(props[j].Leave, 1e9) && Time(props[j].Enter, 0) < Time(props[i].Leave, 1e9))
                    s.Bad($"props[{i}].at", $"\"{props[i].At}\" already holds props[{j}] at that moment: use another slot, or make one leave first");

        var flows = s.List("flows", 6, (f, _) =>
        {
            var flow = new ScriptFlow(f.Choice("from", slots, required: true) ?? "", f.Choice("to", slots, required: true) ?? "",
                f.Choice("colour", Colours, required: true) ?? "amber", Cue(f, "on"), Cue(f, "off"));
            if (flow.From.Length > 0 && flow.From == flow.To) f.Bad("to", "is the slot it comes from");
            f.Done();
            return flow;
        });

        // ---- the board
        var board = s.List("board", 8, (b, _) =>
        {
            var on = Cue(b, "on", required: true) ?? new(0, null, 0);
            string draw = b.Choice("draw", Draws, required: true) ?? "text";
            string value = "", label = "", from = "", to = "", text = "";
            IReadOnlyList<ScriptBar> bars = [];
            IReadOnlyList<string> items = [];
            switch (draw)
            {
                case "number":
                    value = b.Text("value", 8, required: true) ?? "";
                    label = b.Text("label", 22) ?? "";
                    break;
                case "bars":
                    bars = b.List("bars", 3, (bar, _) =>
                    {
                        var one = new ScriptBar(bar.Text("label", 10, required: true) ?? "", bar.Number("value", 0, 1e9, required: true) ?? 0,
                            bar.Choice("colour", Colours) ?? "amber");
                        bar.Done();
                        return one;
                    });
                    if (bars.Count < 2) b.Bad("bars", "2 or 3 bars are needed");
                    break;
                case "arrow":
                    from = b.Text("from", 10, required: true) ?? "";
                    to = b.Text("to", 10, required: true) ?? "";
                    break;
                case "list":
                    items = b.Strings("items", 3, 16);
                    if (items.Count == 0) b.Bad("items", "1 to 3 items are needed");
                    break;
                case "text":
                    text = b.Text("text", 32, required: true) ?? "";
                    if (text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > 5) b.Bad("text", "five words at most on the board");
                    break;
            }
            string colour = b.Choice("colour", Inks) ?? "white";
            b.Done();
            return new ScriptBoard(on, draw, value, label, from, to, text, colour, bars, items);
        });
        for (int i = 1; i < board.Count; i++)
            if (Time(board[i].On, 0) < Time(board[i - 1].On, 0)) s.Bad($"board[{i}].on", "is before the step above it: list them in the order they happen");

        var sounds = s.List("sounds", 12, (n, _) =>
        {
            var sound = new ScriptSound(Cue(n, "on", required: true) ?? new(0, null, 0), n.Choice("name", Sounds, required: true) ?? "pop");
            n.Done();
            return sound;
        });

        // ---- sources: every figure has one
        var cited = s.Strings("sources", 6, 40);
        foreach (string id in cited.Where(id => id.Length > 0 && sources.All(x => x.Id != id)))
            s.Bad("sources", $"no source \"{id}\". Declared: {(sources.Count == 0 ? "none (add them to the script's \"sources\")" : string.Join(", ", sources.Select(x => x.Id)))}");
        if (cited.Count == 0)
        {
            var figure = say.Select((t, i) => (At: $"say[{i}]", Text: t))
                .Concat(board.SelectMany((b, i) => b.Bars.Select(x => x.Label).Concat(b.Items)
                    .Concat([b.Value, b.Label, b.From, b.To, b.Text]).Select(t => (At: $"board[{i}]", Text: t))))
                .FirstOrDefault(x => Figure.IsMatch(x.Text));
            if (figure.Text != null) s.Bad("sources", $"a figure needs a source on its scene ({figure.At}: \"{figure.Text}\")");
            else if (board.Any(b => b.Draw == "bars")) s.Bad("sources", "bars show figures: they need a source on their scene");
        }
        s.Done();
        return new ScriptScene(name, say, hold, where, night, views, host, props, flows, board, sounds, cited);
    }

    private static void CheckSentence(Node s, int i, string sentence)
    {
        string where = $"say[{i}]", said = Spoken(sentence);
        if (said.Trim().Length == 0) { s.Bad(where, "is empty"); return; }
        // the voice reads the sentence without the marks: "roof|and" would be said as one word
        for (int at = sentence.IndexOf('|'); at > 0 && at < sentence.Length - 1; at = sentence.IndexOf('|', at + 1))
            if (!char.IsWhiteSpace(sentence[at - 1]) && !char.IsWhiteSpace(sentence[at + 1]))
            {
                s.Bad(where, "put a space after each \"|\": without one the words beside it are read as one");
                return;
            }
        int from = 0;
        foreach (string raw in sentence.Split('|'))
        {
            string part = raw.Trim();
            if (part.Length == 0) { s.Bad(where, "\"|\" splits a sentence into captions: nothing may be empty between two"); return; }
            if (part.Length > MaxCaption)
                s.Bad(where, $"the caption \"{part}\" has {part.Length} characters, at most {MaxCaption}: split it with \"|\"");
            else if (part.Split(' ').FirstOrDefault(word => word.Length > MaxWord) is { } word)
                s.Bad(where, $"the word \"{word}\" is wider than the frame (at most {MaxWord} characters)");
            // a caption appears when its first letters are said: they must be found where it stands
            int at = said.IndexOf(part, StringComparison.OrdinalIgnoreCase);
            if (at < from) { s.Bad(where, $"put a space after each \"|\", and do not repeat the caption \"{part}\" earlier in the sentence"); return; }
            from = at + part.Length;
        }
    }

    private static ScriptWhere ReadWhere(Node w, FilmCatalogue catalogue)
    {
        string? place = w.Text("place", 60);
        var at = w.Numbers("at");
        double e = 0, n = 0;
        bool found = false;
        if ((place == null) == (at == null)) w.Bad("place", "give either \"place\" (a Swiss town's name) or \"at\" ([E, N] in LV95)");
        else if (at != null)
        {
            if (at.Count == 2) (e, n, found) = (at[0], at[1], true);
            else w.Bad("at", "must be [E, N] in LV95, e.g. [2600000, 1200000]");
        }
        else if (catalogue.Places == null) w.Bad("place", "this copy of the game has no place index: use \"at\" ([E, N] in LV95)");
        else
        {
            var near = catalogue.Places.Search(place!, 6);
            var exact = near.FirstOrDefault(p => PlaceIndex.Normalize(p.Name) == PlaceIndex.Normalize(place!));
            if (exact != null) ((e, n), place, found) = (exact.Lv95, exact.Name, true);
            else
                w.Bad("place", near.Count > 0
                    ? $"no place called \"{place}\". Did you mean: {string.Join(", ", near.Select(p => p.Name))}? Or use \"at\" ([E, N])"
                    : $"no place called \"{place}\": use a town's name as the game lists it, or \"at\" ([E, N])");
        }
        if (found && (e < 2_485_000 || e > 2_834_000 || n < 1_075_000 || n > 1_296_000))
            w.Bad(at != null ? "at" : "place", "is outside Switzerland (LV95: E 2485000 to 2834000, N 1075000 to 1296000)");
        var where = new ScriptWhere(place, e, n, w.Number("heading", 0, 360, required: true) ?? 0, w.Number("hour", 0, 24) ?? 11,
            w.Choice("weather", Weathers) ?? "clear");
        w.Done();
        return where;
    }

    /// <summary>One JSON object being read: every member asked for is typed and bounded; the others are reported.</summary>
    private sealed class Node
    {
        private readonly Dictionary<string, JsonElement> _members = new(StringComparer.Ordinal);
        private readonly List<string> _known = new();
        private readonly string _where;
        private readonly Action<string, string> _bad;
        private readonly bool _object;

        private Node(string where, Action<string, string> bad, bool isObject) => (_where, _bad, _object) = (where, bad, isObject);

        public static Node Of(JsonElement e, string where, Action<string, string> bad)
        {
            var node = new Node(where, bad, e.ValueKind == JsonValueKind.Object);
            if (!node._object) { bad(where, "must be an object"); return node; }
            foreach (var p in e.EnumerateObject())
                if (!node._members.TryAdd(p.Name, p.Value)) bad(where, $"\"{Short(p.Name)}\" is given twice");
            return node;
        }

        private static string Short(string s) => s.Length > 40 ? s[..40] + "..." : s;
        private string Path(string field) => _where == "script" ? field : $"{_where}.{field}";
        public void Bad(string field, string message) => _bad(Path(field), message);

        /// <summary>Reports the members nobody asked for.</summary>
        public void Done()
        {
            foreach (string name in _members.Keys.Except(_known))
                _bad(Path(Short(name)), $"unknown member. Allowed here: {string.Join(", ", _known)}");
        }

        private JsonElement? Take(string name, bool required, JsonValueKind kind, string what)
        {
            _known.Add(name);
            if (!_object) return null;
            if (!_members.TryGetValue(name, out var v) || v.ValueKind == JsonValueKind.Null)
            {
                if (required) Bad(name, $"is missing ({what})");
                return null;
            }
            bool right = kind == JsonValueKind.True ? v.ValueKind is JsonValueKind.True or JsonValueKind.False : v.ValueKind == kind;
            if (right) return v;
            Bad(name, $"must be {what}");
            return null;
        }

        private string? Checked(string field, string text, int max)
        {
            if (text.Length > max) Bad(field, $"has {text.Length} characters, at most {max}");
            else if (text.Any(char.IsControl)) Bad(field, "has a control character (a line break or a tab)");
            else if (text.Trim().Length == 0) Bad(field, "is empty");
            else return text;
            return null;
        }

        public string? Text(string name, int max, bool required = false) =>
            Take(name, required, JsonValueKind.String, "a text") is { } v ? Checked(name, v.GetString()!, max) : null;

        public string? Choice(string name, IReadOnlyList<string> allowed, bool required = false)
        {
            string? text = Take(name, required, JsonValueKind.String, "one of: " + string.Join(", ", allowed)) is { } v ? v.GetString() : null;
            if (text == null || allowed.Contains(text)) return text;
            Bad(name, $"\"{Short(text)}\" is not one of: {string.Join(", ", allowed)}");
            return null;
        }

        public double? Number(string name, double min, double max, bool required = false, bool whole = false)
        {
            string what = string.Create(CultureInfo.InvariantCulture, $"{(whole ? "a whole" : "a")} number from {min} to {max}");
            if (Take(name, required, JsonValueKind.Number, what) is not { } v) return null;
            if (v.TryGetDouble(out double d) && double.IsFinite(d) && d >= min && d <= max && (!whole || d == Math.Floor(d))) return d;
            Bad(name, $"must be {what}");
            return null;
        }

        public bool? Flag(string name) => Take(name, false, JsonValueKind.True, "true or false") is { } v ? v.GetBoolean() : null;

        public IReadOnlyList<double>? Numbers(string name)
        {
            if (Take(name, false, JsonValueKind.Array, "a list of numbers") is not { } v) return null;
            var all = v.EnumerateArray().Take(8)
                .Select(x => x.ValueKind == JsonValueKind.Number && x.TryGetDouble(out double d) && double.IsFinite(d) ? d : double.NaN).ToList();
            if (!all.Any(double.IsNaN)) return all;
            Bad(name, "must be a list of numbers");
            return [];
        }

        private IEnumerable<JsonElement> Items(string name, int max, string what)
        {
            if (Take(name, false, JsonValueKind.Array, $"a list of {what}") is not { } v) return [];
            if (v.GetArrayLength() > max) Bad(name, $"has {v.GetArrayLength()} entries, at most {max}");
            return v.EnumerateArray().Take(max);
        }

        public List<string> Strings(string name, int max, int length) =>
            Items(name, max, "texts").Select((v, i) =>
            {
                if (v.ValueKind == JsonValueKind.String) return Checked($"{name}[{i}]", v.GetString()!, length) ?? "";
                Bad($"{name}[{i}]", "must be a text");
                return "";
            }).ToList();

        public List<T> List<T>(string name, int max, Func<Node, int, T> read) =>
            Items(name, max, "objects").Select((v, i) => read(Of(v, Path($"{name}[{i}]"), _bad), i)).ToList();

        public Node? Child(string name) =>
            Take(name, false, JsonValueKind.Object, "an object") is { } v ? Of(v, Path(name), _bad) : null;
    }
}
