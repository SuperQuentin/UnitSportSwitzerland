using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The protocol number follows the RPCs (#2677). Godot numbers a node's RPCs by their names, so one added, renamed or
/// given other arguments makes two versions call each other's methods by mistake; only <c>Handshake.Protocol</c> keeps
/// them apart, and it is bumped by hand. So the set of <c>[Rpc]</c> signatures under <c>src/</c> is hashed into
/// <c>Handshake.RpcFingerprint</c>, with the protocol it belongs to: this fails when the set changes and the number does
/// not. Not seen: a change of what an argument means, of a replicated property or of a dictionary's keys, which still
/// need a bump. Pure source scan, no Godot.
/// </summary>
public class RpcFingerprintTests
{
    // an attribute's arguments nest no deeper than one call; more attributes may stand between it and the method
    private static readonly Regex Rpc = new(
        @"\[Rpc(?:\((?<how>(?:[^()]|\([^()]*\))*)\))?\]\s*(?:\[[^\]]*\]\s*)*(?:(?:public|private|protected|internal|async|static|partial|override|virtual|new)\s+)*[\w.<>?]+\s+(?<name>\w+)\s*\((?<args>(?:[^()]|\([^()]*\))*)\)",
        RegexOptions.Compiled);
    private static readonly Regex Attribute = new(@"\[Rpc\b", RegexOptions.Compiled);
    private static readonly Regex Class = new(@"\bclass\s+(\w+)", RegexOptions.Compiled);
    // strings are matched first, so that a // inside one is no comment
    private static readonly Regex CommentOrString = new(@"@""(?:[^""]|"""")*""|""(?:[^""\\\n]|\\.)*""|//[^\n]*|/\*.*?\*/", RegexOptions.Compiled | RegexOptions.Singleline);

    private static string Code(string source) => CommentOrString.Replace(source.Replace("\r\n", "\n"), m => m.Value[0] == '/' ? "" : "\"\"");

    /// <summary>One line per RPC of a file: its class, name, argument types and how it is sent.</summary>
    private static List<string> SignaturesOf(string source)
    {
        string code = Code(source);
        var classes = Class.Matches(code);
        var found = new List<string>();
        foreach (Match m in Rpc.Matches(code))
        {
            string owner = classes.LastOrDefault(c => c.Index < m.Index)?.Groups[1].Value ?? "";
            var types = Arguments(m.Groups["args"].Value).Select(TypeOf);
            // the order the attribute's settings are written in is nothing
            var how = Arguments(m.Groups["how"].Value).Select(a => Regex.Replace(a, @"\s+", "")).Order(StringComparer.Ordinal);
            found.Add($"{owner}.{m.Groups["name"].Value}({string.Join(",", types)}) {string.Join(",", how)}");
        }
        Assert.True(found.Count == Attribute.Matches(code).Count, $"{Attribute.Matches(code).Count} [Rpc] attributes, {found.Count} read: this test's pattern misses one");
        return found;
    }

    /// <summary>"Dictionary&lt;int, long&gt; a, int b = 3" at its top-level commas.</summary>
    private static IEnumerable<string> Arguments(string list)
    {
        int depth = 0, from = 0;
        for (int i = 0; i <= list.Length; i++)
        {
            if (i < list.Length && list[i] is '<' or '(' or '[') depth++;
            else if (i < list.Length && list[i] is '>' or ')' or ']') depth--;
            if (i < list.Length && (list[i] != ',' || depth > 0)) continue;
            if (list[from..i].Trim() is { Length: > 0 } one) yield return one;
            from = i + 1;
        }
    }

    /// <summary>An argument's type: its name and its default are the caller's business, not the wire's.</summary>
    private static string TypeOf(string argument)
    {
        string declared = argument.Split('=')[0].Trim();
        return Regex.Replace(declared[..declared.LastIndexOfAny([' ', '\n', '\t'])], @"\s+", "");
    }

    private static string Hash(IEnumerable<string> signatures) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", signatures.Order(StringComparer.Ordinal)))))[..16].ToLowerInvariant();

    [Fact]
    [Trait("Reads", "Repo")]
    public void A_change_of_the_RPCs_bumps_the_protocol()
    {
        string src = Path.Combine(Root(), "src");
        var all = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories).SelectMany(f => SignaturesOf(File.ReadAllText(f))).ToList();
        Assert.True(all.Count > 500, $"only {all.Count} RPCs found: this test reads the wrong place");

        string handshake = File.ReadAllText(Path.Combine(src, "Net", "Handshake.cs"));
        int protocol = int.Parse(Regex.Match(handshake, @"const int Protocol = (\d+);").Groups[1].Value);
        var written = Regex.Match(handshake, @"const string RpcFingerprint = ""(\d+):([0-9a-f]+)"";");
        Assert.True(written.Success, "Handshake.RpcFingerprint is gone");
        int of = int.Parse(written.Groups[1].Value);
        string now = Hash(all);

        if (written.Groups[2].Value != now)
            Assert.Fail(protocol == of
                ? $"The [Rpc] signatures changed and Handshake.Protocol is still {protocol}: an older peer would call the wrong methods. "
                    + $"Bump it to {protocol + 1} with a line on what changed, and set RpcFingerprint = \"{protocol + 1}:{now}\"."
                : $"Handshake.Protocol was bumped to {protocol}: set RpcFingerprint = \"{protocol}:{now}\".");
        Assert.True(protocol == of, $"Handshake.Protocol is {protocol}, its RpcFingerprint is of {of}: set it to \"{protocol}:{now}\".");
    }

    private const string Sample = """
        public partial class Shop : Node
        {
            // [Rpc] private void Old(int a) { }
            [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false,
                TransferChannel = 6)]
            private async void Buy(string shop, Godot.Collections.Dictionary<int, long> basket, int count = 1) { }
            [Rpc] public void Sold() { }
        }
        """;

    [Fact]
    public void A_signature_is_read_with_its_class_types_and_sending() => Assert.Equal(
    [
        "Shop.Buy(string,Godot.Collections.Dictionary<int,long>,int) CallLocal=false,MultiplayerApi.RpcMode.AnyPeer,TransferChannel=6",
        "Shop.Sold() ",
    ], SignaturesOf(Sample));

    [Theory]
    [InlineData("Buy(", "Purchase(")]
    [InlineData("string shop", "int shop")]
    [InlineData("int count = 1", "int count = 1, bool card = false")]
    [InlineData("AnyPeer", "Authority")]
    [InlineData("[Rpc] public void Sold() { }", "")]
    public void What_an_older_peer_would_misread_changes_the_hash(string old, string with) =>
        Assert.NotEqual(Hash(SignaturesOf(Sample)), Hash(SignaturesOf(Sample.Replace(old, with))));

    [Theory]
    [InlineData("string shop", "string where")]
    [InlineData("int count = 1", "int count = 2")]
    [InlineData("// [Rpc] private void Old(int a) { }", "")]
    public void What_never_goes_over_the_wire_does_not(string old, string with) =>
        Assert.Equal(Hash(SignaturesOf(Sample)), Hash(SignaturesOf(Sample.Replace(old, with))));

    private static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "project.godot"))) return d.FullName;
        throw new InvalidOperationException("no project.godot above the tests");
    }
}
