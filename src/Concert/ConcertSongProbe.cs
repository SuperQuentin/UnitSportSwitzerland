using System.Globalization;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;

namespace UnitSport.Concert;

/// <summary>
/// <c>--concertsongcheck</c> (#2126, #2127): the song the desk shows against what the PA plays, over many song changes.
/// <list type="bullet">
/// <item><b>Alone</b> (offline, on the real tiles at Stade de Genève with a show on: <c>--chunks &lt;tiles&gt; --at
/// 2498751,1114890 --concert 11 --time 22</c>): every song of the set is played by hand (<see cref="ConcertService.ServeSong"/>,
/// the bot's path), one runs out into the next on its own, next and previous; each time the desk's song (the
/// artist/song line, <see cref="ConcertMusic.Song"/>) must be the CD every PA hang plays, its audio must last what the
/// song says (the CD's file is that song, not another's), and each hang must be where the song's clock is less its
/// sound's delay (and, windowed, heard there). Then the set is edited (moved, a CD out and in, shuffled, the PA level)
/// and the song playing must play on unbroken.</item>
/// <item><b>Online</b> (<c>tools/concertsongcheck.sh</c>, roles A B C): A, an admin, hosts a set and edits it through
/// the chat; after each change B must hold the same set (CDs, order, cue, PA level) and find the same song at the same
/// second; C joins late and must get the set as it is, then follow one more change. Peers with a rig check their PA
/// as alone.</item>
/// </list>
/// </summary>
public partial class ConcertSongProbe : ChatProbe
{
    public static bool Requested => CmdArgs.Has("--concertsongcheck");
    public static string? Role => RoleArg("--concertsongs");

    private readonly Func<FootPlayer?> _local;

    public ConcertSongProbe(ItemController items, Func<FootPlayer?> local) : base(items, "concertsong", "CS", "concertsong_") => _local = local;
    public ConcertSongProbe() : this(null!, () => null) { }

    protected override void Fail(string why) => Expect(false, why);

    private static ConcertService? Svc => ConcertService.Instance;

    public override async void _Ready()
    {
        _role = Role ?? "";
        if (_role.Length == 0) await Alone();
        else
        {
            if (!await Joined(150)) { await Finish(0); return; }
            if (_role == "A") await RunA();
            else if (_role == "B") await RunB();
            else await RunC();
        }
        await Finish(2.0);
    }

    // ---- the PA against the desk -------------------------------------------------------------------

    /// <summary>
    /// What is wrong between the desk's song and the PA right now, or null: every hang on the desk's CD, that CD's
    /// audio in it and as long as the song, where the song's clock is less the hang's delay (and heard there when
    /// the audio mixes). Null as well between songs.
    /// </summary>
    private static string? PaAgainstDesk(ConcertRig rig, bool audible)
    {
        var m = rig.Music;
        if (m.Song is not { } song) return null;
        foreach (var sp in m.Speakers)
        {
            if (sp.CdId != song.Id) return $"{sp.Name} is on CD {sp.CdId}, the desk shows {song.Id} \"{song.Title}\"";
            if (sp.LoadedCd != song.Id)
            {
                // silent while the new CD's file comes is right; sounding the old one is not
                if (sp.Playing) return $"{sp.Name} sounds CD {sp.LoadedCd}, the desk shows {song.Id} \"{song.Title}\"";
                continue;
            }
            if (Math.Abs(sp.LoadedLength - song.Duration) > 0.5)
                return FormattableString.Invariant($"{sp.Name}'s audio for CD {song.Id} lasts {sp.LoadedLength:F1} s, \"{song.Title}\" {song.Duration:F1} s: another song's file under its id");
            // the same instant on both sides (a long frame, loading a file, lies between the desk's step and this read)
            double want = Net.ClockSync.ServerNow - m.SongStartedAt - sp.Heard.Delay;
            if (Math.Abs(sp.WantedPosition - want) > 0.05)
                return FormattableString.Invariant($"{sp.Name} plays at {sp.WantedPosition:F2} s, the desk's song is at {want + sp.Heard.Delay:F2} s less {sp.Heard.Delay:F2} s of sound");
            if (audible && sp.Playing && !double.IsNaN(sp.HeardPosition) && Math.Abs(sp.HeardPosition - sp.WantedPosition) > 0.3)
                return FormattableString.Invariant($"{sp.Name} is heard at {sp.HeardPosition:F2} s, the clock wants {sp.WantedPosition:F2} s");
        }
        return null;
    }

    private static bool Loaded(ConcertRig rig) =>
        rig.Music.Song is { } s && rig.Music.Speakers.Count > 0 && rig.Music.Speakers.All(sp => sp.LoadedCd == s.Id && sp.CdId == s.Id);

    /// <summary>
    /// The PA on the desk's song once its file is here (fetched from the server online), then checked through
    /// <paramref name="seconds"/>; the first fault, or null. Null as well between songs.
    /// </summary>
    private async Task<string?> PaOn(ConcertRig rig, double seconds)
    {
        if (rig.Music.Song == null) return null;
        int id = rig.Music.Song.Id;
        string? early = null;
        await Until(() => (early = PaAgainstDesk(rig, false)) != null || Loaded(rig) || rig.Music.Song?.Id != id, 25);
        if (early != null) return early;
        if (rig.Music.Song?.Id == id && !Loaded(rig)) return $"the PA never loaded CD {id} ({string.Join(",", rig.Music.Speakers.Select(s => s.LoadedCd))})";
        return await Watch(rig, seconds, false);
    }

    /// <summary>The PA checked against the desk through <paramref name="seconds"/>, frame by frame; the first fault, or null.</summary>
    private async Task<string?> Watch(ConcertRig rig, double seconds, bool audible)
    {
        double end = GameClock.Now + seconds;
        while (GameClock.Now < end)
        {
            if (PaAgainstDesk(rig, audible) is { } bad) return bad;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        return null;
    }

    private static string Song(ConcertRig rig) => rig.Music.Song is { } s ? $"{rig.Music.SongIndex + 1}/{rig.Music.Setlist.Count} CD {s.Id} \"{s.Title}\"" : "(no song)";

    /// <summary>A song played by hand: the desk on it, the PA loaded, then watched.</summary>
    private async Task Played(ConcertRig rig, int index, string how, bool audible)
    {
        int id = rig.Music.Setlist[index].Id;
        bool on = await Until(() => rig.Music.Song?.Id == id && Loaded(rig), 25);
        Expect(on, $"{how}: the desk shows {index + 1} (CD {id}) and the PA has it ({Song(rig)}, loaded {string.Join(",", rig.Music.Speakers.Select(s => s.LoadedCd))})");
        if (!on) return;
        await Seconds(0.3);
        var bad = await Watch(rig, 1.5, audible);
        Expect(bad == null, $"{how}: the PA plays the desk's song, {Song(rig)}{(bad == null ? "" : $": {bad}")}");
    }

    // ---- alone ---------------------------------------------------------------------------------------

    /// <summary>A song command through the server method a bot calls (offline: this machine is the server; venue 0, Geneva).</summary>
    private string Cmd(string args)
    {
        string reply = Svc?.Command(1, "song " + args, true, null) ?? "(no service)";
        GD.Print($"{Log} /concert song {args} -> {reply}");
        return reply;
    }

    private async Task Alone()
    {
        FootPlayer? me = null;
        for (int i = 0; i < 1200 && (me == null || !me.IsOnFloor()); i++)
        {
            me = _local();
            if (me == null && i % 50 == 25) Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = true });
            await Seconds(0.1);
        }
        ConcertRig? rig = null;
        await Until(() => (rig = ConcertRig.Live.Values.FirstOrDefault()) != null, 90);
        if (me == null || rig?.Plan is not { } plan) { Fail("no player or no concert"); return; }
        me.GlobalPosition = rig.ToGlobal(plan.Desk) + Vector3.Up;
        me.Velocity = Vector3.Zero;
        bool audible = DisplayServer.GetName() != "headless";
        // the library settles first (a fixture CD burnt at boot joins the set when it is ready)
        int seen = -1;
        double still = GameClock.Now;
        await Until(() =>
        {
            int now = Audio.Cd.CdLibrary.Instance?.All.Values.Count(ConcertService.Playable) ?? 0;
            if (now != seen) { seen = now; still = GameClock.Now; }
            return now > 0 && GameClock.Now - still > 8;
        }, 150);
        if (!await Until(() => rig.Music.ShowOn && rig.Music.Setlist.Count > 0, 30)) { Fail($"no show on with CDs (on {rig.Music.ShowOn}, {rig.Music.Setlist.Count} songs; --time 22, and CDs in the library)"); return; }
        var set = rig.Music.Setlist;
        GD.Print($"{Log} the set: {string.Join("; ", set.Select((c, i) => FormattableString.Invariant($"{i + 1} CD {c.Id} \"{c.Title}\" {c.Duration:F1} s")))}");

        // every song by hand: what the desk shows, what the PA plays
        int n = Math.Min(set.Count, 12);
        for (int i = 0; i < n; i++)
        {
            Cmd((i + 1).ToString(CultureInfo.InvariantCulture));
            await Played(rig, i, $"song {i + 1} by hand", audible);
        }
        set = rig.Music.Setlist;
        if (set.Count >= 2)
        {
            // one song runs out into the next on its own, through the gap
            Cmd("1");
            await Until(() => rig.Music.Song?.Id == set[0].Id, 10);
            Cmd(FormattableString.Invariant($"seek {set[0].Duration - 1.5f:F1}"));
            Expect(await Until(() => rig.Music.Song == null && rig.Music.GapTime >= 0, 6), $"song 1 runs out into its gap ({Song(rig)})");
            await Played(rig, 1, "song 2 after song 1 ran out", audible);
            Cmd("next");
            await Played(rig, 2 % set.Count, "next", audible);
            Cmd("prev");
            await Played(rig, 1, "previous", audible);
        }
        await Edits(rig, (cmd, why) => { Cmd(cmd); return Task.CompletedTask; });
        Cmd("auto");
        Expect(await Until(() => Svc?.SetOf(0) == null && rig.Music.Held == null, 5), "'auto' gives the venue tonight's set back");
    }

    /// <summary>
    /// The set edited while a song plays (#2127): moved down and up, a CD out and back in, shuffled, the PA turned down;
    /// the desk's song and its start must stay, the PA on it.
    /// </summary>
    private async Task Edits(ConcertRig rig, Func<string, string, Task> send)
    {
        if (rig.Music.Setlist.Count < 3) { GD.Print($"{Log} fewer than 3 songs: the edits are skipped"); return; }
        await send("2", "play song 2");
        await Seconds(0.5);
        await Until(() => rig.Music.SongIndex == 1 && rig.Music.Song != null && Loaded(rig), 25);
        await Seconds(0.3);
        int playing = rig.Music.Song?.Id ?? 0;
        double start = rig.Music.SongStartedAt;
        async Task Kept(string cmd, Func<bool> done, string what)
        {
            int before = Svc?.SongsChanged ?? 0;
            await send(cmd, what);
            Expect(await Until(() => (Svc?.SongsChanged ?? 0) > before && done(), 10), $"'{cmd}': {what}");
            await Seconds(0.3);
            Expect(rig.Music.Song?.Id == playing && Math.Abs(rig.Music.SongStartedAt - start) < 0.05,
                $"'{cmd}': the song playing plays on ({Song(rig)}, started {(rig.Music.SongStartedAt - start).ToString("+0.00;-0.00", CultureInfo.InvariantCulture)} s off)");
            var bad = await Watch(rig, 0.8, false);
            Expect(bad == null, $"'{cmd}': the PA still on the desk's song{(bad == null ? "" : $": {bad}")}");
        }
        await Kept("down 2", () => rig.Music.SongIndex == 2, "the song playing moves down to 3");
        await Kept("up 3", () => rig.Music.SongIndex == 1, "and back up to 2");
        int last = rig.Music.Setlist[^1].Id, count = rig.Music.Setlist.Count;
        await Kept($"remove {count}", () => rig.Music.Setlist.Count == count - 1 && rig.Music.Setlist.All(c => c.Id != last), $"the last CD ({last}) leaves the set");
        await Kept($"add {last}", () => rig.Music.Setlist.Count == count && rig.Music.Setlist[^1].Id == last, $"and comes back from the library at the end");
        await Kept("shuffle", () => true, "a new order");
        await Kept("pa 0.5", () => rig.Music.Speakers.All(s => MathF.Abs(s.Level - 0.5f) < 0.01f), "the PA at half for everyone");
        await Kept("pa 1", () => rig.Music.Speakers.All(s => MathF.Abs(s.Level - 1f) < 0.01f), "and back to full");
    }

    // ---- online --------------------------------------------------------------------------------------

    private const int Seed = 7;

    /// <summary>The set this peer holds, as one line: CDs, cue index, cue instant, off, PA.</summary>
    private static string SetLine() => Svc?.SetOf(0) is { } s
        ? FormattableString.Invariant($"{string.Join(",", s.Ids)}|{s.Cue.Index}|{s.Cue.At:F3}|{s.Cue.Off}|{s.Pa:F2}")
        : "none";

    /// <summary>The song this peer finds at a shared-clock instant from the set it holds: index and seconds into it.</summary>
    private static string SongAt(double t) => Svc?.SetOf(0) is { Count: > 0 } s && s.Now(t) is var (i, into, gap)
        ? FormattableString.Invariant($"{s.Ids[i]}@{into:F2}{(gap ? "gap" : "")}")
        : "none";

    private int _step;

    /// <summary>A: a change through the chat, then B (and C once there) must hold the same set and find the same song.</summary>
    private async Task Change(string cmd, Func<HeldSet?, bool> done, string what, params string[] peers)
    {
        int before = Svc?.SongsChanged ?? 0;
        Chat?.Send($"/concert song {cmd}");
        Expect(await Until(() => (Svc?.SongsChanged ?? 0) > before && done(Svc?.SetOf(0)), 10), $"'{cmd}': {what} ({SetLine()})");
        // rounded as it is said: the peers find the song at the very instant written
        double t = Math.Round(Net.ClockSync.ServerNow + 0.5, 3);
        _step++;
        Say($"step {_step} {SetLine()} at {t.ToString("F3", CultureInfo.InvariantCulture)} song {SongAt(t)}");
        foreach (string p in peers)
            Expect(await Heard(p, $"step {_step} ok", 15), $"'{cmd}': {p} holds the same set and finds the same song");
        if (ConcertRig.Live.Values.FirstOrDefault() is { } rig && await PaOn(rig, 0.8) is { } bad)
            Expect(false, $"'{cmd}': A's PA against its desk: {bad}");
    }

    private async Task RunA()
    {
        if (!await LogIn("test")) return;
        Say("hello");
        if (!await Heard("B", "ready", 60)) { Fail("B never got ready"); return; }
        Expect(await Until(() => Audio.Cd.CdLibrary.Instance?.All.Values.Count(ConcertService.Playable) >= 3, 120),
            $"the server's library has the fixture CDs ({Audio.Cd.CdLibrary.Instance?.All.Values.Count(ConcertService.Playable)} playable)");
        if (!await ServerHasUsAt(Terrain.Stadiums.StadiumCatalog.Geneva.Name)) return;
        Chat?.Send($"/concert host {Seed}");
        Expect(await Until(() => Svc?.SeedFor(0) == Seed, 10), $"set {Seed} hosted");
        await Change("1", s => s is { Cue.Index: 0 }, "song 1 now, the set held by the server", "B");
        for (int k = 0; k < 6; k++) await Change("next", s => s != null, $"next ({k + 1} of 6)", "B");
        await Change("prev", s => s != null, "previous", "B");
        await Change("seek 0:20", s => s != null, "into the song", "B");
        await Change("down 1", s => s != null, "song 1 down", "B");
        await Change("up 2", s => s != null, "and up", "B");
        var held = Svc!.SetOf(0)!;
        int later = held.Ids[(held.Now(Net.ClockSync.ServerNow).Index + 2) % held.Count];
        await Change($"after #{later}", s => s != null && s.Ids[(s.Now(Net.ClockSync.ServerNow).Index + 1) % s.Count] == later, "a later song plays next", "B");
        int count = Svc?.SetOf(0)?.Count ?? 0;
        int last = Svc?.SetOf(0)?.Ids[^1] ?? 0;
        await Change($"remove {count}", s => s?.Count == count - 1, "the last CD out", "B");
        await Change($"add {last}", s => s?.Count == count && s.Ids[^1] == last, "and back from the library", "B");
        await NewSong();
        await Change("shuffle", s => s != null, "shuffled", "B");
        await Change("pa 0.4", s => s is { Pa: < 0.41f and > 0.39f }, "the PA at 40 %", "B");
        await Change("stop", s => s is { Cue.Off: true }, "the PA stopped", "B");
        await Change("play", s => s is { Cue.Off: false }, "and playing again", "B");
        // the late joiner: comes now (the script starts it on this line), must get the set as it is and follow the next change
        Say("late");
        if (!await Heard("C", "ready", 150)) { Fail("C never joined"); return; }
        double at = Math.Round(Net.ClockSync.ServerNow + 0.5, 3);
        Say($"now {SetLine()} at {at.ToString("F3", CultureInfo.InvariantCulture)} song {SongAt(at)}");
        Expect(await Heard("C", "joined ok", 20), "C, joining late, holds the set as it is and finds the same song");
        await Change("next", s => s != null, "a change after C joined", "B", "C");
        Chat?.Send("/concert release");
        Expect(await Until(() => Svc?.SeedFor(0) == null && Svc?.SetOf(0) == null, 10), "released: the held set goes with the show");
    }

    /// <summary>A: a song of its own computer uploaded into the library and the set (#3000, <c>--newsong</c>); B must hold that set and play the CD. B, who runs nothing, was refused.</summary>
    private async Task NewSong()
    {
        string file = CmdArgs.Value("--newsong") ?? "";
        var lib = Audio.Cd.CdLibrary.Instance!;
        int count = Svc?.SetOf(0)?.Count ?? 0;
        string last = "";
        lib.BurnStatus += line => { last = line; GD.Print($"{Log} status: {line}"); };
        Chat?.Send("/concert song new upload set");
        Audio.Cd.CdUpload.Instance?.Send(file);
        string title = Path.GetFileNameWithoutExtension(file);
        Expect(await Until(() => Svc?.SetOf(0) is { } s && s.Count == count + 1 && lib.Find(s.Ids[^1])?.Title == title, 90), $"the uploaded song is burnt and at the end of the set ({SetLine()}; {last})");
        await Change("next", s => s?.Count == count + 1, "with the new song in the set", "B");
    }

    /// <summary>B and C: each step A announces must match what this peer holds and computes.</summary>
    private async Task Follow(int from, int to)
    {
        for (int k = from; k <= to; k++)
        {
            string? said = await HeardStarting("A", $"step {k} ", 60);
            if (said == null) { Fail($"A never announced step {k}"); return; }
            // "step k <set> at <t> song <id@into>"
            var parts = said.Split(' ');
            string set = parts[2];
            double t = double.Parse(parts[4], CultureInfo.InvariantCulture);
            string song = parts[6];
            bool same = await Until(() => SetLine() == set, 10);
            string mine = SongAt(t);
            Expect(same && mine == song, $"step {k}: the set {(same ? "matches" : $"differs: {SetLine()} against A's {set}")}, the song at {t:F1}: {mine} (A {song})");
            if (same && mine == song) Say($"step {k} ok");
            if (ConcertRig.Live.Values.FirstOrDefault() is { } rig && await PaOn(rig, 0.8) is { } bad)
                Expect(false, $"step {k}: this peer's PA against its desk: {bad}");
        }
    }

    private async Task RunB()
    {
        if (!await Heard("A", "hello", 60)) { Fail("A never said hello"); return; }
        Say("ready");
        // not the operator: a new song may not join the set
        int refused = _heard.Count;
        Chat?.Send("/concert song new https://youtu.be/EK2w6qA5zz8 set");
        Expect(await Until(() => _heard.Skip(refused).Any(l => l.Contains("Only the show's operator or an admin adds")), 10), "B, who runs nothing, cannot put a new song in the set");
        // A announces 19 steps before the late joiner comes and one after
        await Follow(1, 20);
        Expect(await Until(() => Svc?.SetOf(0) == null, 20), "the release clears the held set here too");
    }

    private async Task RunC()
    {
        Say("ready");
        // the set as it is now, which this peer got on joining (A says it once we are here)
        string? said = await HeardStarting("A", "now ", 30);
        if (said == null) { Fail("A never said the set"); return; }
        var parts = said.Split(' ');
        string set = parts[1], song = parts[5];
        double t = double.Parse(parts[3], CultureInfo.InvariantCulture);
        bool same = await Until(() => SetLine() == set, 15);
        string mine = SongAt(t);
        Expect(same && mine == song, $"joining late, this peer holds A's set ({(same ? "the same" : $"{SetLine()} against {set}")}) and finds its song ({mine}, A {song})");
        if (same && mine == song) Say("joined ok");
        await Follow(20, 20);
    }
}
