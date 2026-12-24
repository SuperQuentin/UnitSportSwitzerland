using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace UnitSport.Npc.Talk;

/// <summary>What <see cref="TalkValidator"/> made of a text: the turn, or why not.</summary>
public readonly record struct TalkParse(TalkTurn? Turn, string Why)
{
    public bool Ok => Turn != null;
}

/// <summary>
/// Reads a turn from the JSON a model or a player's PC wrote (#2345): <c>{"line":"...","question":"...","options":["...","...","..."]}</c>. A text
/// from a client is untrusted, so this is strict: a bounded size and depth, exactly the shape, text of letters, digits and plain
/// punctuation only, so no markup (a bracket, an angle bracket, a brace, a backslash), no control or invisible character, no link, no
/// reordering. Anything else is refused whole (one repair: a stage direction at the end of an answer is cut off). The UI never interprets the text either (a plain label), this is the
/// second lock. Quality problems (a generic question, a repeated one) are <see cref="TalkQuality"/>'s.
/// </summary>
public static class TalkValidator
{
    private const string Punctuation = ".,!?'\"-–—…:;()%+/&’‘“”«»€°~=";

    // "Just make it. (quickly)": a model sometimes tells how an answer is said. The one thing repaired: the aside goes, the answer stays.
    private static readonly Regex StageDirection = new(@"\s*\([^()]*\)(?=[.!?]?\s*$)", RegexOptions.CultureInvariant);

    public static TalkParse Parse(string? json) => Parse(json, lineOnly: false);

    /// <summary>
    /// The <c>{"line":"..."}</c> of a turn whose question and answers are written by hand, held to the same rules; anything else in the object
    /// is not read. The turn has no question and no answers.
    /// </summary>
    public static TalkParse ParseLine(string? json) => Parse(json, lineOnly: true);

    private static TalkParse Parse(string? json, bool lineOnly)
    {
        if (string.IsNullOrWhiteSpace(json)) return Bad("empty");
        if (json.Length > TalkLimits.ReplyChars) return Bad("too long");
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 4, AllowTrailingCommas = false });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Bad("not an object");
            if (!root.TryGetProperty("line", out var l) || l.ValueKind != JsonValueKind.String) return Bad("no line");
            string why;
            if (lineOnly)
            {
                if (!root.TryGetProperty("line", out var only) || only.ValueKind != JsonValueKind.String) return Bad("no line");
                return Clean(only.GetString(), TalkLimits.LineChars, TalkLimits.LineWords, out why) is { } text
                    ? new TalkParse(new TalkTurn(text, "", []), "") : Bad("line: " + why);
            }
            if (!root.TryGetProperty("question", out var q) || q.ValueKind != JsonValueKind.String) return Bad("no question");
            if (!root.TryGetProperty("options", out var o) || o.ValueKind != JsonValueKind.Array || o.GetArrayLength() != TalkLimits.Options) return Bad("not three options");
            string? line = Clean(l.GetString(), TalkLimits.LineChars, TalkLimits.LineWords, out why);
            if (line == null) return Bad("line: " + why);
            string? question = Clean(q.GetString(), TalkLimits.QuestionChars, TalkLimits.QuestionWords, out why);
            if (question == null) return Bad("question: " + why);
            var options = new List<string>(TalkLimits.Options);
            foreach (var item in o.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String) return Bad("an option is not text");
                string? text = Clean(StageDirection.Replace(item.GetString()!, ""), TalkLimits.OptionChars, TalkLimits.OptionWords, out why);
                if (text != null && !text.Any(char.IsLetterOrDigit)) (text, why) = (null, "empty");
                if (text == null) return Bad("option: " + why);
                options.Add(text);
            }
            for (int i = 0; i < options.Count; i++)
                for (int j = i + 1; j < options.Count; j++)
                    if (string.Equals(options[i], options[j], StringComparison.OrdinalIgnoreCase)) return Bad("two options alike");
            if (string.Equals(line, question, StringComparison.OrdinalIgnoreCase)) return Bad("line and question alike");
            return new TalkParse(new TalkTurn(line, question, options), "");
        }
        catch (JsonException) { return Bad("not JSON"); }
    }

    /// <summary>The text with its spaces tidied, or null and why. Newlines and tabs count as spaces; any other control character refuses.</summary>
    public static string? Clean(string? text, int maxChars, int maxWords, out string why)
    {
        why = "";
        if (text == null) { why = "none"; return null; }
        var sb = new StringBuilder(text.Length);
        bool space = true;
        int words = 0;
        foreach (char c in text)
        {
            if (c is '\n' or '\r' or '\t' || char.GetUnicodeCategory(c) == UnicodeCategory.SpaceSeparator)
            {
                if (!space) sb.Append(' ');
                space = true;
                continue;
            }
            if (!Allowed(c)) { why = $"character U+{(int)c:X4}"; return null; }
            if (space) words++;
            space = false;
            sb.Append(c);
            if (sb.Length > maxChars) { why = "too long"; return null; }
        }
        if (sb.Length > 0 && sb[^1] == ' ') sb.Length--;
        string result = sb.ToString();
        if (result.Length == 0) { why = "empty"; return null; }
        if (words > maxWords) { why = "too many words"; return null; }
        if (result.Contains("://", StringComparison.Ordinal) || result.Contains("www.", StringComparison.OrdinalIgnoreCase)) { why = "a link"; return null; }
        // a run of one punctuation mark is noise at best, an attempt to fill the panel at worst
        int run = 1;
        for (int i = 1; i < result.Length; i++)
        {
            run = result[i] == result[i - 1] && !char.IsLetterOrDigit(result[i]) ? run + 1 : 1;
            if (run > 3) { why = "a run of marks"; return null; }
        }
        return result;
    }

    private static bool Allowed(char c)
    {
        if (c < 0x80) return c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') || Punctuation.Contains(c);
        // Latin letters with their accents; the Latin-1 punctuation and the typographic marks of the list above
        if (c <= 0x024F || c is >= (char)0x1E00 and <= (char)0x1EFF) return char.IsLetter(c) || Punctuation.Contains(c);
        return Punctuation.Contains(c);
    }

    private static TalkParse Bad(string why) => new(null, why);
}

/// <summary>
/// What a turn from a model must also be to be good (not to be safe): a question that is no small talk, a question not asked before, a
/// line that does not announce the news. A turn that fails is asked again once, then the written lines speak.
/// </summary>
public static class TalkQuality
{
    private static readonly string[] Generic =
    [
        "how's your day", "how is your day", "how are you", "how's it going", "how is it going", "what brings you", "how's your morning",
        "how's your afternoon", "how's your evening", "how has your day", "what's your name", "what is your name", "how do you do",
    ];

    /// <summary>Null when the turn is good, else why not. <paramref name="asked"/> are the questions of this conversation so far.</summary>
    public static string? Problem(TalkTurn turn, IEnumerable<string> asked, IEnumerable<string>? said = null, IEnumerable<string>? offered = null)
    {
        if (turn.Options.Any(TalkPrompt.IsEcho)) return "an answer that repeats the instructions";
        if (offered != null && turn.Options.Count(o => offered.Contains(o, StringComparer.OrdinalIgnoreCase)) >= 2) return "the same answers again";
        if (said != null) foreach (string l in said) if (string.Equals(l, turn.Line, StringComparison.OrdinalIgnoreCase)) return "a line said before";
        string q = turn.Question.ToLowerInvariant();
        if (turn.Line.Contains('?')) return "a question inside the line";
        foreach (string g in Generic) if (q.Contains(g, StringComparison.Ordinal)) return "a generic question";
        foreach (string a in asked) if (string.Equals(a, turn.Question, StringComparison.OrdinalIgnoreCase)) return "a question asked before";
        foreach (string o in turn.Options)
        {
            string t = o.ToLowerInvariant();
            // an answer that names the player is the NPC's voice, not the player's
            if (t.StartsWith("as a ", StringComparison.Ordinal) || t.Contains("the player", StringComparison.Ordinal) || t.Contains("visitor", StringComparison.Ordinal)) return "an answer that talks about the player";
        }
        return null;
    }
}
