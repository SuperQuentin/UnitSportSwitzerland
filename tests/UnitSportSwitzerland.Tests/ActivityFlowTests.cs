using System.Text.RegularExpressions;
using UnitSport.Core;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The one start flow of every activity (#2562, src/Core/ActivityFlow.cs, linked in): what yields, what is blocked, and the two ratchets.</summary>
[Collection("Rounds")]
public class ActivityFlowTests
{
    private sealed class Panel : IYieldsToActivity
    {
        public readonly List<bool> Yields = new();
        public void Yield(bool instantly) { Yields.Add(instantly); UiFocus.Set(this, false); }
    }

    [Fact]
    public void A_start_closes_softly_and_a_takeover_at_once_and_both_are_safe_to_repeat()
    {
        UiFocus.Clear();
        ActivityFlow.Reset();
        var held = new Panel();
        var always = new Panel();
        var field = new object();
        var others = new List<object>();
        UiFocus.Set(held, true);
        UiFocus.Set(field, true);
        ActivityFlow.Register(always);
        ActivityFlow.YieldOther = o => { others.Add(o); UiFocus.Set(o, false); };
        int resumed = 0;
        Action count = () => resumed++;
        ActivityFlow.Resumed += count;

        Assert.True(ActivityFlow.Starting(ActivityFlow.Race));
        Assert.Null(ActivityFlow.Current);
        Assert.Equal(new[] { false }, held.Yields);
        Assert.Equal(new[] { false }, always.Yields);
        Assert.Equal(new[] { field }, others);
        Assert.False(UiFocus.TextEntryActive);

        Assert.True(ActivityFlow.Takeover(ActivityFlow.Race));
        Assert.True(ActivityFlow.Takeover(ActivityFlow.Race));
        Assert.Equal(new[] { false, true, true }, always.Yields);
        Assert.Equal(new[] { false }, held.Yields);   // nothing open any more: left alone
        Assert.Equal(2, resumed);
        Assert.Equal("Race", ActivityFlow.Current!.Name);

        ActivityFlow.End(ActivityFlow.Fight);         // another activity's end changes nothing
        Assert.NotNull(ActivityFlow.Current);
        ActivityFlow.End(ActivityFlow.Race);
        ActivityFlow.End(ActivityFlow.Race);
        Assert.Null(ActivityFlow.Current);

        Assert.False(ActivityFlow.Takeover("no such activity"));
        ActivityFlow.Resumed -= count;
        ActivityFlow.Unregister(always);
        ActivityFlow.YieldOther = null;
    }

    [Fact]
    public void Doors_shut_only_while_the_activity_that_blocks_them_runs()
    {
        ActivityFlow.Reset();
        Assert.True(ActivityFlow.Allows(ActivityDoor.Phone));
        foreach (var rule in ActivityFlow.Rules)
        {
            ActivityFlow.Takeover(rule.Key);
            Assert.Equal((rule.Blocks & ActivityDoor.Phone) == 0, ActivityFlow.Allows(ActivityDoor.Phone));
            Assert.Equal((rule.Blocks & ActivityDoor.Map) == 0, ActivityFlow.Allows(ActivityDoor.Map));
            ActivityFlow.End(rule.Key);
        }
        Assert.True(ActivityFlow.Allows(ActivityDoor.Map));
        Assert.Equal(ActivityFlow.Rules.Count, ActivityFlow.Rules.Select(r => r.Key).Distinct().Count());
    }

    [Fact]
    public void Every_registered_round_mode_has_a_row()
    {
        var sources = Sources();
        var constants = new Dictionary<string, string>();
        var modes = new List<string>();
        foreach (var (file, text) in sources)
            foreach (Match m in Regex.Matches(text, @"new Rounds\.Mode\(\s*(""[^""]*""|\w+)"))
            {
                string name = m.Groups[1].Value;
                if (name[0] != '"')
                {
                    var c = sources.Where(s => s.File.StartsWith(Path.ChangeExtension(file, null).Split('.')[0]))
                        .Select(s => Regex.Match(s.Text, $@"const string {name} = ""([^""]*)""")).FirstOrDefault(x => x.Success);
                    Assert.True(c != null, $"{file}: the constant {name} of a Rounds.Mode was not found");
                    name = c!.Groups[1].Value;
                }
                modes.Add(name.Trim('"'));
            }
        Assert.NotEmpty(modes);
        var missing = modes.Where(n => ActivityFlow.Find(n) == null).ToList();
        Assert.True(missing.Count == 0, "no row in ActivityFlow.Rules (docs/notes/ui/activity-flow.md) for: " + string.Join(", ", missing));
    }

    [Fact]
    public void Every_panel_that_holds_the_keys_yields_to_an_activity()
    {
        // dev tools and the menu's own text fields: a focused field is released by ActivityFlow.YieldOther
        string[] exempt = { "PlaytestPanel.cs", "NoteTaker.cs" };
        var held = Sources().Where(s => Regex.IsMatch(s.Text, @"UiFocus\.Set\((this|_wheel), (true|show|open|capturing|_stage)")
            && !exempt.Contains(Path.GetFileName(s.File))).ToList();
        Assert.True(held.Count > 30, $"the scan found only {held.Count} panels");
        var all = Sources();
        var missing = held.Where(h =>
        {
            // a partial class may say it in its other file
            string stem = Path.Combine(Path.GetDirectoryName(h.File)!, Path.GetFileName(h.File).Split('.')[0]);
            return !all.Any(s => (s.File == stem + ".cs" || s.File.StartsWith(stem + ".")) && s.Text.Contains("IYieldsToActivity"));
        }).Select(h => Path.GetFileName(h.File)).ToList();
        Assert.True(missing.Count == 0, "holds UiFocus but does not close for an activity (IYieldsToActivity): " + string.Join(", ", missing));
    }

    private static List<(string File, string Text)> Sources() =>
        Directory.EnumerateFiles(Path.Combine(Root(), "src"), "*.cs", SearchOption.AllDirectories)
            .Select(f => (f, File.ReadAllText(f))).ToList();

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "project.godot"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("project.godot not found above the tests");
    }
}
