using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.Items;

namespace UnitSport.Audio.Cd.Lyrics;

/// <summary>
/// <c>--lyricnetcheck A|B|C</c> (tools/lyricnetcheck.sh, #2552): a CD's lyric timeline on the clients. A is in before
/// the server scores (it writes <c>--lyricgo</c>, what the server's <c>--lyricfake</c> waits for), then asks for a rescore;
/// B joins after it, C after a server restart. Each prints the events and the runtime's samples for the script to compare,
/// and checks that what arrived is the four arrays and no word.
/// </summary>
public partial class LyricNetProbe : ChatProbe
{
    public const string Flag = "--lyricnetcheck";
    private const string Title = "lyricfixture";

    public static string? Role => RoleArg(Flag);

    private readonly List<Godot.Collections.Dictionary> _raw = new();

    public LyricNetProbe(ItemController items) : base(items, "lyricnet", "LY", "lyricnet_") { }
    public LyricNetProbe() : this(null!) { }

    public override void _EnterTree() => CdLibrary.Received += Got;
    public override void _ExitTree() => CdLibrary.Received -= Got;

    private void Got(Godot.Collections.Dictionary cd)
    {
        if (cd["title"].AsString() == Title && cd.ContainsKey("lyrics")) _raw.Add(cd);
    }

    private static CdInfo? Fixture() => CdLibrary.Instance?.All.Values.FirstOrDefault(c => c.Title == Title);

    public override async void _Ready()
    {
        _role = Role ?? "";
        if (!await Joined(150)) return;
        if (_role == "A") await RunA();
        else
        {
            if (!await Until(() => Fixture()?.Lyrics != null, 60)) { Fail("no lyrics for a late joiner"); return; }
            Check(Fixture()!);
            if (_role == "B") Say("checked");
        }
        await Finish(2.0);
    }

    private async System.Threading.Tasks.Task RunA()
    {
        if (!await Until(() => Fixture()?.Analysis is { VocalSource.Length: > 0 }, 150)) { Fail("the fixture CD never got its vocal analysis"); return; }
        Expect(Fixture()!.Lyrics == null, "in before the result: the CD has no lyrics yet");
        File.WriteAllText(CmdArgs.Value("--lyricgo")!, "go");
        if (!await Until(() => Fixture()?.Lyrics != null, 60)) { Fail("the lyrics never came"); return; }
        string events = Check(Fixture()!);
        if (!await LogIn("test")) return;
        Chat!.Send("/cd analysis");
        Expect(await Until(() => _heard.Any(l => l.Contains("Lyrics: 1 of ")), 10), "/cd analysis counts the CD with lyrics");
        int before = _raw.Count;
        Chat.Send("/cd lyrics all");
        Expect(await Until(() => _raw.Count > before, 60), "/cd lyrics all sends the CD again");
        Expect(Events(Fixture()!) == events, "rescored from the cached words: the same events");
        Say("scored");
        Expect(await Heard("B", "checked", 150), "B, joining after the result, checked it");
    }

    private static string Events(CdInfo cd) => string.Join(";", (cd.Lyrics?.Events ?? Array.Empty<LyricEvent>()).Select(e =>
        string.Create(CultureInfo.InvariantCulture, $"{e.Axis}{(e.Positive ? '+' : '-')}{e.Intensity}@{e.T0:R}-{e.T1:R}")));

    private string Check(CdInfo cd)
    {
        var events = cd.Lyrics!.Events;
        string line = Events(cd);
        GD.Print($"{Log} events {line}");
        var samples = new List<string>();
        Span<float> axes = stackalloc float[4];
        bool sounding = false;
        for (int i = 0; i < 160; i++)
        {
            LyricMoodRuntime.Sample(cd, i * 0.33, axes);
            foreach (float v in axes)
            {
                sounding |= v != 0f;
                samples.Add(v.ToString("R", CultureInfo.InvariantCulture));
            }
        }
        GD.Print($"{Log} samples {string.Join(",", samples)}");
        Expect(sounding, "the runtime reads the events");
        Expect(new[] { 0, 1, 3 }.All(a => events.Any(e => e.Axis == a)) && events.Count(e => e.Axis != LyricGate.Axis) == 4,
            $"the four events of the other axes are there ({events.Length} in all)");
        // the made-up song has one level throughout: it cannot agree with both "excited" and "calm"
        var energy = LyricMoodRuntime.MusicEnergy(cd);
        var excitement = events.Where(e => e.Axis == LyricGate.Axis).ToList();
        Expect(excitement.Count <= 1 && excitement.All(e => e.Positive ? energy(e.T0, e.T1) >= 0.55f : energy(e.T0, e.T1) <= 0.45f),
            $"the music gate kept {excitement.Count} of the 2 excitement events, as the music says");

        var raw = _raw.LastOrDefault();
        var lyrics = raw?["lyrics"].AsGodotDictionary();
        string keys = lyrics == null ? "" : string.Join(",", lyrics.Keys.Select(k => k.AsString()).Order(StringComparer.Ordinal));
        Expect(keys == "kind,level,t0,t1,v", $"what arrived is the four arrays and the version ({keys})");
        Expect(cd.Lyrics?.Version == LyricGate.Current, $"with the server's version ({cd.Lyrics?.Version})");
        Expect(raw != null && !Json.Stringify(raw).Contains(LyricCheck.Marker + "0"), "and no word");
        return line;
    }
}
