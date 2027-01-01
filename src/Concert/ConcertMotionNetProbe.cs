using System.Threading.Tasks;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Core;
using UnitSport.Items;

namespace UnitSport.Concert;

/// <summary>
/// <c>--concertmotionnet A|B|C</c> with <c>--connect</c> (<c>tools/concertmotioncheck.sh</c>): a show's switches for the tracked performance of its CD, and
/// the file, on the other peers. A, an admin, hosts a set whose fixture CDs have a made-up track (<c>--motionfixture</c>) and turns parts on; B must have
/// the same parts and read the file the server sent, and may not touch the switches; C, joining late, gets both. A file of the server's own
/// machine and a link to anywhere else are refused over the network; taken off, the track is gone everywhere.
/// <para>Tracking (#3126), with a stand-in for the tracker (<c>--trackscript tools/concerttrack_standin.py</c>): B sees a job run with its percent and
/// another wait, may stop or replace neither; stopped and failed songs keep their performance; a success stores its videos, on B and on the late C.</para>
/// </summary>
public partial class ConcertMotionNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--concertmotionnet");

    public ConcertMotionNetProbe(ItemController items) : base(items, "concertmotionnet", "CM", "concertmotionnet_") { }
    public ConcertMotionNetProbe() : this(null!) { }

    protected override void Fail(string why) => Expect(false, why);

    private static CdInfo? Song => ConcertService.Instance?.SetOf(0) is { Count: > 0 } s ? CdLibrary.Instance?.Find(s.Ids[s.Now(Net.ClockSync.ServerNow).Index]) : null;

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (!await Joined(150)) { await Finish(0); return; }
        await (_role switch { "A" => RunA(), "B" => RunB(), _ => RunC() });
        await Finish(2.0);
    }

    /// <summary>A song's file here, fetched from the server and read; without <paramref name="of"/>, the one playing.</summary>
    private async Task HasFile(string who, Func<CdInfo?>? of = null)
    {
        of ??= () => Song;
        Audio.Cd.Motion.MotionTrack? track = null;
        await Until(() => (track = ConcertMotion.For(of())) != null, 40);
        Expect(track is { Frames: > 500, DanceShare: > 0.8f } && of()?.Motion is { } m && MathF.Abs(m.Dance - track.DanceShare) < 0.001f,
            $"{who} has the song's track from the server ({track?.Frames ?? 0} frames, listed as {of()?.Motion?.Describe() ?? "none"})");
        int hands = track == null ? 0 : Enumerable.Range(0, 60).Count(t => track.SampleHands(t, false) is var h && (h.L >= 0f || h.R >= 0f));
        Expect(hands > 0, $"{who} has how open the hands are ({hands} of 60 s)");
    }

    private async Task Use(string cue, MotionUse want)
    {
        Chat?.Send($"/concert cue {cue}");
        Expect(await Until(() => ConcertMotion.UseAt(0) == want, 10), $"'/concert cue {cue}': the show uses {want} (here {ConcertMotion.UseAt(0)})");
    }

    private async Task Refused(string command, string answer)
    {
        int before = _heard.Count(l => l.Contains(answer));
        Chat?.Send(command);
        Expect(await Until(() => _heard.Count(l => l.Contains(answer)) > before, 10), $"'{command}' is refused: \"{answer}\"");
    }

    private async Task RunA()
    {
        if (!await LogIn("test")) return;
        Say("hello");
        if (!await Heard("B", "ready", 60)) { Fail("B never got ready"); return; }
        if (!await ServerHasUsAt(Terrain.Stadiums.StadiumCatalog.Geneva.Name)) return;
        Chat?.Send("/concert host 7");
        Expect(await Until(() => ConcertService.Instance?.SeedFor(0) == 7, 10), "set 7 hosted");
        // the bundled beat may be in the set too: the song is the fixture's
        // both songs, or the set is made without one of them
        Expect(await Until(() => CdLibrary.Instance?.All.Values.Count(c => c.Motion != null) >= 2, 180), "the server lists its two CDs with a track");
        Chat?.Send("/concert song 1");
        await Until(() => ConcertService.Instance?.SetOf(0) is { Count: > 0 }, 10);
        int at = ConcertService.Instance?.SetOf(0) is { } set ? Array.FindIndex(set.Ids.ToArray(), id => CdLibrary.Instance?.Find(id)?.Motion != null) : -1;
        Chat?.Send($"/concert song {at + 1}");
        Expect(await Until(() => Song?.Motion != null, 20), $"the song's CD is listed with a track ({Song?.Title})");
        Expect(ConcertMotion.UseAt(0) == MotionUse.None, "a show starts with the game's own moves, lips and place");
        await Use("dance tracked", MotionUse.Dance);
        ConcertMotion.Ask(0, MotionUse.Stage | MotionUse.Lips | MotionUse.Extend, true);
        Expect(await Until(() => ConcertMotion.UseAt(0) == ConcertMotion.All, 10), $"the desk's switch turns the place, the lips and the made up moves on too (here {ConcertMotion.UseAt(0)})");
        await HasFile("A");
        Say("all on");
        Expect(await Heard("B", "all on ok", 60), "B has every switch and the file");
        Expect(ConcertMotion.UseAt(0) == ConcertMotion.All, "B's try at the switch changed nothing");
        await Use("dance default", MotionUse.Lips | MotionUse.Stage | MotionUse.Extend);
        await Tracking();
        Say("late");
        Expect(await Heard("C", "late ok", 150), "C, joining late, has what is on and the file");
        await Refused("/concert track https://example.com/video.mp4", "Only YouTube links can be tracked.");
        int refusals = _heard.Count(l => l.Contains("Only YouTube links can be tracked."));
        Chat?.Send("/concert track \"C:/Windows/win.ini\"");
        Expect(await Until(() => _heard.Count(l => l.Contains("Only YouTube links can be tracked.")) > refusals, 10), "a file of the server's machine is refused over the network");
        await Command($"/concert track off {NumberOf(_p)}", () => CdLibrary.Instance?.Find(_p) is { Motion: null }, "takes the track off the CD");
        Say("gone");
        Expect(await Heard("B", "gone ok", 20), "and on B");
        Chat?.Send("/concert release");
        Expect(await Until(() => ConcertMotion.UseAt(0) == MotionUse.None, 10), "released: the switches go with the show");
    }

    private static TrackJob? Job(int cd) => ConcertService.Instance?.TrackOf(cd);
    private static string HashOf(int cd) => CdLibrary.Instance?.Find(cd)?.Motion?.Hash ?? "";

    /// <summary>The set's two songs, by CD id: the one the tracked show is on, and the other.</summary>
    private int _p, _q;

    private static int NumberOf(int cd) => ConcertService.Instance?.SetOf(0) is { } s ? Array.IndexOf(s.Ids, cd) + 1 : 0;

    private async Task Play(int cd)
    {
        Chat?.Send($"/concert song {NumberOf(cd)}");
        Expect(await Until(() => Song?.Id == cd, 10), $"CD {cd} plays");
    }

    /// <summary>Sends a command and waits for what it does.</summary>
    private async Task Command(string command, Func<bool> done, string what, double seconds = 20)
    {
        Chat?.Send(command);
        Expect(await Until(done, seconds), $"'{command}': {what}");
    }

    private const string Slow = "https://youtu.be/standin-slow", Good = "https://youtu.be/standin-good yt:standinmore";   // the second in the short form, stored in full

    private async Task Tracking()
    {
        var ids = ConcertService.Instance!.SetOf(0)!.Ids;
        _p = Song!.Id;
        _q = ids.FirstOrDefault(id => id != _p && CdLibrary.Instance?.Find(id)?.Motion != null);
        Expect(_q != 0, $"the set has a second song with a track ({string.Join(", ", ids)})");
        string kept = HashOf(_p), other = HashOf(_q);
        await Play(_p);
        await Command($"/concert track {Slow}", () => Job(_p) is { State: TrackState.Tracking, Percent: > 0, Mine: true }, "the song playing is being tracked, with a percent", 240);
        await Command($"/concert track {NumberOf(_q)} {Good}", () => Job(_q) is { State: TrackState.Waiting, Ahead: 1 }, "another song waits its turn");
        await Refused($"/concert track {NumberOf(_p)} {Good}", "is being tracked or waits for it already");
        await Refused($"/concert track {NumberOf(_q)} {Good}", "it waits its turn to be tracked (1 before it)");   // the waiting one gives its place
        Expect(Job(_q) is { State: TrackState.Waiting, Ahead: 1 }, "asked again while it waits, it keeps its place");
        Say($"tracking {_p} {_q}");
        Expect(await Heard("B", "tracking ok", 60), "B sees both jobs and may touch neither");
        await Command($"/concert track stop {NumberOf(_q)}", () => Job(_q) is { State: TrackState.Stopped }, "the waiting one leaves the line");
        await Command($"/concert track {NumberOf(_q)} {Good}", () => Job(_q) is { State: TrackState.Waiting }, "asked again, it waits again");
        await Play(_p);   // "stop" alone is the job of the song playing
        await Command("/concert track stop", () => Job(_p) is { State: TrackState.Stopped }, "the running job stops");
        Expect(HashOf(_p) == kept, "a stopped song keeps the performance it had");
        Expect(await Until(() => Job(_q) == null && HashOf(_q) != other && HashOf(_q).Length > 0, 60), "the next in line runs and its performance replaces the old one");
        Expect(Videos(_q), $"the song keeps its videos ({Listed(_q)})");
        await Command($"/concert track {NumberOf(_p)} https://youtu.be/standin-fail",
            () => Job(_p) is { State: TrackState.Failed, Why: "the sound is not this song" }, "a failed run says why", 60);
        Expect(HashOf(_p) == kept && CdLibrary.Instance?.Find(_p)?.Videos == null, "a failed song keeps the performance it had, and no videos");
        Say("tracked");
        Expect(await Heard("B", "tracked ok", 30), "B has the videos and how the runs ended");
    }

    private static string Listed(int cd) => string.Join("; ", CdLibrary.Instance?.Find(cd)?.Videos?.Select(v => v.ToString()) ?? []);

    private static bool Videos(int cd) => CdLibrary.Instance?.Find(cd)?.Videos is
    [
        { Url: "https://youtu.be/standin-good", Title: "Stand-in \"0\" é", Used: true, Why: "" },
        { Url: "https://youtu.be/standinmore", Used: false, Why: "the singer was not found in it" },
    ];

    private async Task TrackingB()
    {
        if (await HeardStarting("A", "tracking ", 300) is not { } said) { Fail("A never tracked"); return; }
        var words = said.Split(' ');
        int p = (int)Float(words[^2]), q = (int)Float(words[^1]);
        Expect(await Until(() => Job(p) is { State: TrackState.Tracking, Percent: > 0, Mine: false, Step.Length: > 0 }, 10), $"B sees the job run ({Job(p)})");
        Expect(Job(q) is { State: TrackState.Waiting, Ahead: 1, Mine: false }, $"B sees the other wait ({Job(q)})");
        await Refused($"/concert track stop {NumberOf(p)}", "Only who asked for it");
        await Refused($"/concert track {NumberOf(q)} {Good}", "Only the show's operator or an admin");
        await Refused($"/concert track off {NumberOf(q)}", "Only the show's operator or an admin");
        _p = p;
        Say("tracking ok");
        if (!await Heard("A", "tracked", 150)) { Fail("A never finished"); return; }
        Expect(await Until(() => Videos(q) && Job(q) == null && Job(p) is { State: TrackState.Failed }, 10), $"B has the videos ({Listed(q)}) and the failure ({Job(p)})");
        Say("tracked ok");
    }

    private async Task RunB()
    {
        if (!await Heard("A", "hello", 90)) { Fail("A never said hello"); return; }
        Say("ready");
        if (!await Heard("A", "all on", 180)) { Fail("A never turned them on"); return; }
        bool on = await Until(() => ConcertMotion.UseAt(0) == ConcertMotion.All, 10);
        Expect(on, $"this peer's show uses {ConcertMotion.UseAt(0)}");
        await HasFile("B");
        ConcertMotion.Ask(0, MotionUse.Dance, false);   // not the operator: the server drops it
        Chat?.Send("/concert cue lips default");
        await Seconds(1.0);
        Expect(ConcertMotion.UseAt(0) == ConcertMotion.All, "a player who does not run the show cannot switch it");
        Say("all on ok");
        await TrackingB();
        if (!await Heard("A", "gone", 240)) { Fail("A never took it off"); return; }
        var off = () => CdLibrary.Instance?.Find(_p);
        bool gone = await Until(() => off() is { Motion: null } && ConcertMotion.For(off()) == null, 10);
        Expect(gone, "the track is gone here too");
        if (gone) Say("gone ok");
    }

    private async Task RunC()
    {
        bool on = await Until(() => ConcertMotion.UseAt(0) == (MotionUse.Lips | MotionUse.Stage | MotionUse.Extend), 20);
        Expect(on, $"joining late, the show uses {ConcertMotion.UseAt(0)}");
        var cds = CdLibrary.Instance!.All.Values;
        // the fixture's own file, not the stand-in's: the song no run succeeded on
        await HasFile("C", () => cds.FirstOrDefault(c => c.Motion != null && c.Videos == null));
        Expect(await Until(() => cds.Any(c => c.Videos != null && Videos(c.Id)), 10), "joining late, the videos of the tracked song are there");
        Expect(await Until(() => cds.Any(c => Job(c.Id) is { State: TrackState.Failed, Why: "the sound is not this song", Mine: false }), 10), "and how the last run of the other ended");
        if (on) Say("late ok");
    }
}
