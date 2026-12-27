using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace UnitSport.Npc.Talk;

// Plain C#, no Godot: linked into the unit tests (docs/notes/npc/conversations.md).

/// <summary>
/// A number the model was not given (#2345): a line, question or answer with digits or number words ("fifty-two", "twelve") whose value is
/// nowhere in the facts of the request (<see cref="TalkPrompt.Facts"/>). "one" alone is not counted (as often a pronoun as a number); it
/// counts inside "twenty-one".
/// </summary>
public static class TalkNumbers
{
    private static readonly string[] Units = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"];
    private static readonly string[] Tens = ["twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];
    private static readonly Regex Token = new(
        @"\b(?:\d+|(?:(?:twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety)(?:[- ](?:one|two|three|four|five|six|seven|eight|nine))?)|zero|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|hundred|thousand|million|dozen)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex One = new(@"\bone\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static long? Value(string token)
    {
        token = token.ToLowerInvariant();
        if (long.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out long n)) return n;
        switch (token) { case "hundred": return 100; case "thousand": return 1000; case "million": return 1_000_000; case "dozen": return 12; }
        long sum = 0;
        foreach (string part in token.Split('-', ' '))
        {
            int u = Array.IndexOf(Units, part), t = Array.IndexOf(Tens, part);
            if (u >= 0) sum += u; else if (t >= 0) sum += (t + 2) * 10; else return null;
        }
        return sum;
    }

    /// <summary>Null when every number of the turn is in <paramref name="facts"/>, else why not.</summary>
    public static string? Problem(TalkTurn turn, string facts)
    {
        var allowed = new HashSet<long>();
        foreach (Match m in Token.Matches(facts)) if (Value(m.Value) is { } v) allowed.Add(v);
        if (One.IsMatch(facts)) allowed.Add(1);
        foreach (string text in new[] { turn.Line, turn.Question }.Concat(turn.Options))
            foreach (Match m in Token.Matches(text))
                if (Value(m.Value) is { } v && !allowed.Contains(v)) return "an invented number";
        return null;
    }
}
