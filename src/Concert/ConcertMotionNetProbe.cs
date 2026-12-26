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

    /// <summary>The song's file here, fetched from the server and read.</summary>
    private async Task HasFile(string who)
    {
        Audio.Cd.Motion.MotionTrack? track = null;
        await Until(() => (track = ConcertMotion.For(Song)) != null, 40);
        Expect(track is { Frames: > 500, DanceShare: > 0.8f } && Song?.Motion is { } m && MathF.Abs(m.Dance - track.DanceShare) < 0.001f,
            $"{who} has the song's track from the server ({track?.Frames ?? 0} frames, listed as {Song?.Motion?.Describe() ?? "none"})");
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
        Chat?.Send(command);
        Expect(await Until(() => _heard.Any(l => l.Contains(answer)), 10), $"'{command}' is refused: \"{answer}\"");
    }

    private async Task RunA()
    {
        if (!await LogIn("test")) return;
        Say("hello");
        if (!await Heard("B", "ready", 60)) { Fail("B never got ready"); return; }
        Chat?.Send("/concert host 7");
        Expect(await Until(() => ConcertService.Instance?.SeedFor(0) == 7, 10), "set 7 hosted");
        // the bundled beat may be in the set too: the song is the fixture's
        Expect(await Until(() => CdLibrary.Instance?.All.Values.Any(c => c.Motion != null) == true, 120), "the server lists a CD with a track");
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
        Say("late");
        Expect(await Heard("C", "late ok", 150), "C, joining late, has what is on and the file");
        await Refused("/concert track https://example.com/video.mp4", "Only YouTube links can be tracked.");
        int refusals = _heard.Count(l => l.Contains("Only YouTube links can be tracked."));
        Chat?.Send("/concert track \"C:/Windows/win.ini\"");
        Expect(await Until(() => _heard.Count(l => l.Contains("Only YouTube links can be tracked.")) > refusals, 10), "a file of the server's machine is refused over the network");
        Chat?.Send("/concert track off");
        Expect(await Until(() => Song is { Motion: null }, 10), "'/concert track off' takes the track off the CD");
        Say("gone");
        Expect(await Heard("B", "gone ok", 20), "and on B");
        Chat?.Send("/concert release");
        Expect(await Until(() => ConcertMotion.UseAt(0) == MotionUse.None, 10), "released: the switches go with the show");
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
        if (!await Heard("A", "gone", 240)) { Fail("A never took it off"); return; }
        bool gone = await Until(() => Song is { Motion: null } && ConcertMotion.For(Song) == null, 10);
        Expect(gone, "the track is gone here too");
        if (gone) Say("gone ok");
    }

    private async Task RunC()
    {
        bool on = await Until(() => ConcertMotion.UseAt(0) == (MotionUse.Lips | MotionUse.Stage | MotionUse.Extend), 20);
        Expect(on, $"joining late, the show uses {ConcertMotion.UseAt(0)}");
        await HasFile("C");
        if (on) Say("late ok");
    }
}
