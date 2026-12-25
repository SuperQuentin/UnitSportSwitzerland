using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The tests that read the repository's own files carry <c>[Trait("Reads", "Repo")]</c> (#2848). <c>tools/test.sh</c> skips the
/// others while the built test program is the one that passed: a change to game code it does not contain cannot move them, and
/// a test that reads a file of the repository without saying so would be skipped with them. Reaching for the repository is any
/// walk up from the test program's folder but its own <c>fixtures</c>, <see cref="GameSources"/>, the caller's path, the
/// current directory and the owner's D: drive, in the test itself or in a member it uses.
/// </summary>
public class RepoReadersTests
{
    private static readonly Regex Reaches = new(
        @"project\.godot|\bGameSources\b|\bCallerFilePath\b|\bGetCurrentDirectory\b|""D:/|\bBaseDirectory\b(?!, ""fixtures"")", RegexOptions.Compiled);
    private static readonly Regex Comment = new(@"//.*?$|/\*.*?\*/", RegexOptions.Compiled | RegexOptions.Multiline | RegexOptions.Singleline);
    // at the line's start: a nested type's members, and those after it, count as the outer one's
    private static readonly Regex Type = new(@"^(?:[a-z]+ )*(?:class|record struct|record|struct) (\w+)", RegexOptions.Compiled | RegexOptions.Multiline);
    // a member of a top-level type of a file with a file-scoped namespace: four spaces in
    private static readonly Regex Member = new(
        @"^    (?:public|private|internal|protected)\b[^\n(=]*?\b(\w+)\s*(?:<\w+>)?\s*(?:\(|=>|=|\{)", RegexOptions.Compiled | RegexOptions.Multiline);

    private sealed record Part(string File, string Class, string Name, string Code, string Attributes, string ClassAttributes)
    {
        public bool IsTest => Regex.IsMatch(Attributes, @"\[\w*(Fact|Theory)\b");
        public bool Says => (Attributes + ClassAttributes).Contains("Trait(\"Reads\", \"Repo\")", StringComparison.Ordinal);
    }

    private static IEnumerable<Part> Parts(string file, string text)
    {
        string bare = Comment.Replace(text.Replace("\r\n", "\n"), m => Regex.Replace(m.Value, @"[^\n]", " "));
        var types = Type.Matches(bare);
        var members = Member.Matches(bare);
        for (int i = 0; i < members.Count; i++)
        {
            int at = members[i].Index;
            if (types.LastOrDefault(t => t.Index < at) is not { } type) continue;
            yield return new Part(file, type.Groups[1].Value, members[i].Groups[1].Value,
                bare[at..(i + 1 < members.Count ? members[i + 1].Index : bare.Length)], Above(bare, at), Above(bare, type.Index));
        }
    }

    /// <summary>The attribute lines right above a place (comments are blank there already).</summary>
    private static string Above(string text, int at)
    {
        var lines = new StringBuilder();
        for (int end = at - 1; end > 0;)
        {
            int start = text.LastIndexOf('\n', end - 1) + 1;
            string line = text[start..end].Trim();
            if (line.Length > 0 && line[0] != '[') break;
            lines.Append(line).Append('\n');
            end = start - 1;
        }
        return lines.ToString();
    }

    private static List<string> Silent(IEnumerable<(string File, string Text)> files)
    {
        var parts = files.SelectMany(f => Parts(f.File, f.Text)).ToList();
        var reach = parts.Where(p => Reaches.IsMatch(p.Code)).ToHashSet();
        for (int before = 0; before != reach.Count;)
        {
            before = reach.Count;
            // inside its class by its name, from another by Class.Name
            var own = reach.GroupBy(p => p.Class).ToDictionary(g => g.Key, g => new Regex(@"(?<![\w.])(?:" + string.Join('|', g.Select(p => p.Name).Distinct()) + @")\b"));
            var other = new Regex(string.Join('|', reach.GroupBy(p => p.Class).Select(g => $@"\b{g.Key}\.(?:{string.Join('|', g.Select(p => p.Name).Distinct())})\b")) is { Length: > 0 } r ? r : "(?!)");
            foreach (var p in parts)
                if (!reach.Contains(p) && (other.IsMatch(p.Code) || own.TryGetValue(p.Class, out var names) && names.IsMatch(AfterName(p)))) reach.Add(p);
        }
        return reach.Where(p => p.IsTest && !p.Says).Select(p => $"{p.File}: {p.Name}").Order(StringComparer.Ordinal).ToList();
    }

    private static string AfterName(Part p)
    {
        int at = Regex.Match(p.Code, $@"\b{p.Name}\b").Index + p.Name.Length;
        return p.Code[at..];
    }

    [Fact]
    [Trait("Reads", "Repo")]
    public void Every_test_that_reads_the_repository_says_so()
    {
        string dir = Path.Combine(GameSources.Root, "tests", "UnitSportSwitzerland.Tests");
        var files = Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
            .Select(f => (File: Path.GetRelativePath(dir, f).Replace('\\', '/'), Text: ""))
            .Where(f => !f.File.StartsWith("obj/", StringComparison.Ordinal) && !f.File.StartsWith("bin/", StringComparison.Ordinal))
            .Select(f => (f.File, File.ReadAllText(Path.Combine(dir, f.File)))).ToList();
        var silent = Silent(files);
        Assert.True(silent.Count == 0, "These tests read files of the repository: put [Trait(\"Reads\", \"Repo\")] on them, or tools/test.sh skips "
            + "them when only such a file changed (docs/notes/general/testing.md).\n  " + string.Join("\n  ", silent));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void A_reader_is_found_directly_through_a_helper_and_through_another_class()
    {
        const string helper = "namespace A;\npublic class One\n{\n    private static string Root() => Up(\"project.go\" + \"dot\", AppContext.BaseDirectory);\n"
            + "    internal static string Text() => Root();\n    [Fact]\n    public void Uses_the_helper()\n    {\n        Root();\n    }\n"
            + "    [Fact]\n    [Trait(\"Reads\", \"Repo\")]\n    public void Says_so() => Text();\n"
            + "    private sealed record Nested(int N);\n    [Fact]\n    public void After_a_nested_type() => Text();\n"
            + "    // Root() in a comment\n    [Fact]\n    public void Reads_nothing() => Assert.True(true);\n}\n";
        const string other = "namespace A;\npublic class Two\n{\n    [Theory]\n    [InlineData(1)]\n    public void Through_another_class(int n) => One.Text();\n"
            + "    [Fact]\n    public void Its_own_fixture() => Read(Path.Combine(AppContext.BaseDirectory, \"fixtures\", \"x\"));\n}\n";
        Assert.Equal(["One.cs: After_a_nested_type", "One.cs: Uses_the_helper", "Two.cs: Through_another_class"], Silent([("One.cs", helper), ("Two.cs", other)]));
    }
}
