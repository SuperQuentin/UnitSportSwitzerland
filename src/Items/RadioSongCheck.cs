using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.Items;

/// <summary>
/// <c>tools/radiosongcheck.sh</c> (#2126): the song a radio's panel shows is the song its speaker
/// plays, over many track changes. A dedicated server burns three short fixture CDs; two windowed
/// clients (a headless one has no speaker).
///
/// <para>
/// <c>--radiosongcheck op</c> throws a radio and works its panel like a player: a CD row, next three
/// times faster than the server answers, previous, then Repeat, Play the list and Shuffle, each over
/// CDs that run out by themselves, and Play once to silence; then it picks the radio up and does all
/// of it again on the radio in the hand. Every frame it compares what the panel shows
/// (<see cref="RadioUi.Showing"/>) with what the radio's <see cref="RadioSpeaker"/> has in the player:
/// the same CD id, a file as long as the shown CD, at the clock's position. It runs with
/// <c>--cdfixture</c> of its own, a song burnt locally before it joined (like an exported game's
/// default CDs at start): that burn must not change the server's list.
/// </para>
///
/// <para>
/// <c>--radiosongcheck watch</c> is the remote peer: the same comparison for the op's radio, the
/// world one from its replicated state, the carried one from <c>FootPlayer.HeldRadio</c>.
/// <c>--radiosongcheck seed</c> (offline, headless) only burns the chess type beat into a fresh
/// user dir, so the op's own fixture is the burn in flight when it joins.
/// </para>
/// </summary>
public partial class RadioSongCheck : Node
{
    public const string Flag = "--radiosongcheck";
    private const string Done = "RSC op done";
    private const double Timeout = 330;

    private readonly string _role;
    private readonly Func<FootPlayer?> _local;
    private readonly Func<Node?> _players;
    private readonly Inventory _inventory;
    private readonly Judge _judge;
    private double _t;
    private bool _finished, _opDone, _listening, _sawOp;

    /// <summary>Op: which speaker the panel is on (null while judging is paused).</summary>
    private Func<RadioSpeaker?>? _speaker;

    private RadioSongCheck(string role, Func<FootPlayer?> local, Func<Node?> players, Inventory inventory)
    {
        Name = "RadioSongCheck";
        _role = role;
        _local = local;
        _players = players;
        _inventory = inventory;
        _judge = new Judge(role);
    }

    public static RadioSongCheck? Create(Func<FootPlayer?> local, Func<Node?> players, Inventory inventory)
    {
        if (!CmdArgs.Has(Flag)) return null;
        string role = CmdArgs.Value(Flag) ?? "watch";
        Log($"role {role}");
        return new RadioSongCheck(role, local, players, inventory);
    }

    private static void Log(string what) => GD.Print($"[radiosong] {what}");

    private ChatManager? Chat => GetParent().GetNodeOrNull<ChatManager>(ChatManager.NodeName);

    public override void _Ready()
    {
        if (_role == "seed") _ = Seed();
        else if (_role == "op") _ = Operate();
    }

    public override void _Process(double delta)
    {
        if (_finished) return;
        _t += delta;
        if (_t > Timeout) { Finish(false, "timed out"); return; }
        if (_role == "seed" || !Connected()) return;
        if (_role == "op")
        {
            if (_speaker != null) _judge.Sample(_t, RadioUi.Instance?.Showing ?? (0, 0), _speaker());
            return;
        }
        // the remote peer: the op's radio, lying in the world or carried; the op's last line ends it
        if (!_listening && Chat is { } chat)
        {
            _listening = true;
            chat.LineReceived += (line, _) => { if (line.Contains(Done, StringComparison.Ordinal)) _opDone = true; };
        }
        if (_local() is not { } me) return;
        var them = Other();
        _sawOp |= them != null;
        if (_sawOp && them == null && !_opDone) { Finish(false, $"the op left without its last line; {_judge.Summary()}"); return; }
        if (RadioManager.Instance?.Nearest(me.GlobalPosition, 80f) is { } r)
            _judge.Sample(_t, r.NowPlaying is { } w ? (w.CdId, w.StartedAt) : (0, 0), r.Speaker);
        else if (them != null)
            _judge.Sample(_t, RadioPlay.Decode(them.HeldRadio) is { } h && h.Sounding(ClockSync.ServerNow) ? (h.CdId, h.StartedAt) : (0, 0),
                them.GetNodeOrNull<RadioSpeaker>(RadioManager.HeldSpeakerName));
        if (_opDone) Finish(_judge.Mismatches == 0 && _judge.HeardSeconds > 30, _judge.Summary());
    }

    private bool Connected() => Multiplayer.HasMultiplayerPeer() && Multiplayer.MultiplayerPeer is not OfflineMultiplayerPeer
        && Multiplayer.MultiplayerPeer.GetConnectionStatus() == MultiplayerPeer.ConnectionStatus.Connected;

    private FootPlayer? Other()
    {
        var own = Multiplayer.GetUniqueId().ToString();
        foreach (var child in _players()?.GetChildren() ?? new Godot.Collections.Array<Node>())
            if (child is FootPlayer p && p.Name != own) return p;
        return null;
    }

    // ---- seed -----------------------------------------------------------------------------------

    private async Task Seed()
    {
        bool ok = await Until(() => CdLibrary.Instance is { RatBeatId: >= 0 }, 120);
        Finish(ok, ok ? $"the chess type beat is CD {CdLibrary.Instance!.RatBeatId} here" : "the chess type beat was never burnt");
    }

    // ---- op -------------------------------------------------------------------------------------

    private async Task Operate()
    {
        if (!await Until(() => Connected() && _local() is { } p && p.IsOnFloor() && Other() != null, 120)) { Finish(false, "no watcher or no ground"); return; }
        // the server's three fixtures: short CDs, in play order
        if (!await Until(() => Fixtures().Count >= 3, 90)) { Finish(false, $"the server's fixture CDs never came ({Fixtures().Count})"); return; }
        await Wait(1);   // a local burn in flight lands now, if it lands at all
        var cds = Fixtures();
        Log($"fixtures: {string.Join(", ", cds.Select(c => $"{c.Id} '{c.Title}' {c.Duration:F1} s"))}; library {string.Join(", ", CdLibrary.Instance!.All.Values.Select(c => $"{c.Id} '{c.Title}'"))}");
        var me = _local()!;

        // ---- a radio in the world, whose play state is the server's
        var forward = -me.GlobalTransform.Basis.Z with { Y = 0 };
        forward = forward.LengthSquared() > 1e-6f ? forward.Normalized() : Vector3.Forward;
        var radios = RadioManager.Instance!;
        radios.Throw(new RadioState("", 0, radios.Origin.ToGlobal(me.GlobalPosition + Vector3.Up * 1.2f + forward * 0.6f), me.Rotation.Y, forward * 1.2f + Vector3.Up * 1f));
        RadioBody? radio = null;
        if (!await Until(() => (radio = radios.Nearest(me.GlobalPosition, 6f)) is { Settled: true }, 20)) { Finish(false, "the thrown radio never settled"); return; }
        RadioUi.Instance!.Open(radio!);
        var world = radio!;
        _speaker = () => IsInstanceValid(world) ? world.Speaker : null;
        Log("world radio: the panel is open");
        if (!await Run("world", cds)) return;

        // ---- picked up: the radio in the hand plays on what it played, the holder owns the list
        await SetMode(RadioMode.All);
        await PressSoon(cds[1].Title);
        await Until(() => RadioUi.Instance!.Showing.Cd == cds[1].Id, 5);
        await Wait(2);
        _speaker = null;
        RadioUi.Instance!.Close();
        string? carried = world.CarriedData;
        bool granted = false;
        radios.PickUp(world, () =>
        {
            _inventory.Add(new ItemStack(ItemId.Radio, 1, carried));
            for (int i = 0; i < Inventory.Size; i++)
                if (_inventory[i].Id == ItemId.Radio && _inventory[i].Data == carried)
                {
                    if (i >= Inventory.HotbarSize) _inventory.Move(i, _inventory.Selected);
                    else _inventory.Select(i);
                    break;
                }
            granted = true;
        });
        if (!await Until(() => granted && _inventory.HeldId == ItemId.Radio, 10)) { Finish(false, "the pick-up was not granted"); return; }
        RadioUi.Instance!.OpenHeld(_inventory.Selected);
        _speaker = () => _local()?.GetNodeOrNull<RadioSpeaker>(RadioManager.HeldSpeakerName);
        Log($"held radio: the panel is open ({_inventory.Held.Data})");
        await Wait(3);
        if (!await Run("held", cds)) return;

        _speaker = null;
        Chat!.Send(Done);
        Finish(_judge.Mismatches == 0 && _judge.HeardSeconds > 30, _judge.Summary());
    }

    /// <summary>The panel's moves on one radio, every way its CD changes.</summary>
    private async Task<bool> Run(string what, List<CdInfo> cds)
    {
        var ui = RadioUi.Instance!;
        await SetMode(RadioMode.Once);
        if (!await PressSoon(cds[0].Title)) { Finish(false, $"{what}: no row for '{cds[0].Title}'"); return false; }
        if (!await Until(() => ui.Showing.Cd == cds[0].Id, 6)) { Finish(false, $"{what}: CD {cds[0].Id} never showed"); return false; }
        await Wait(2.5);
        Log($"{what}: next three times, faster than the server answers");
        for (int i = 0; i < 3; i++) { Press("▶▶"); await Wait(0.35); }
        await Wait(2.5);
        Press("◀◀");
        await Wait(2.5);

        foreach (var (mode, changes) in new[] { (RadioMode.Repeat, 1), (RadioMode.All, 2), (RadioMode.Shuffle, 3) })
        {
            await SetMode(mode);
            if (mode == RadioMode.Repeat) { await PressSoon(cds[0].Title); await Wait(0.5); }
            Log($"{what}: {RadioQueue.Label(mode)}, {changes} CD(s) running out");
            for (int n = 0; n < changes; n++)
                if (!await NextChange(what)) return false;
            await Wait(1.5);
        }
        await SetMode(RadioMode.Once);
        Log($"{what}: Play once, to silence");
        if (!await Until(() => { SkipLong(); return ui.Showing.Cd == 0; }, 40)) { Finish(false, $"{what}: Play once never fell silent"); return false; }
        await Wait(2);
        Log($"{what}: done, {_judge.Summary()}");
        return true;
    }

    /// <summary>Waits for the shown CD to change by itself (it ran out); a long CD (the chess type beat) is skipped with next.</summary>
    private async Task<bool> NextChange(string what)
    {
        var ui = RadioUi.Instance!;
        var from = ui.Showing;
        if (!await Until(() => { SkipLong(); return ui.Showing is var s && s.Cd != 0 && s != from; }, 40))
        {
            Finish(false, $"{what}: the CD never changed by itself (showing {ui.Showing})");
            return false;
        }
        Log($"{what}: CD {from.Cd} -> {ui.Showing.Cd}");
        return true;
    }

    private double _skipAt = -1;

    /// <summary>A CD that is not one of the short fixtures plays: next, after a moment of it (judged too).</summary>
    private void SkipLong()
    {
        var shown = RadioUi.Instance!.Showing;
        if (shown.Cd == 0 || CdLibrary.Instance?.Find(shown.Cd) is not { Duration: > 20 }) { _skipAt = -1; return; }
        if (_skipAt < 0) _skipAt = _t + 2.5;
        else if (_t > _skipAt) { _skipAt = -1; Press("▶▶"); }
    }

    private async Task SetMode(RadioMode mode)
    {
        for (int i = 0; i < 4 && PanelButton(RadioQueue.Label(mode)) == null; i++)
        {
            var any = Enum.GetValues<RadioMode>().Select(m => PanelButton(RadioQueue.Label(m))).FirstOrDefault(b => b != null);
            if (any == null) { Press(RadioUi.PlayerLabel); continue; }
            any.EmitSignal(BaseButton.SignalName.Pressed);
            await Wait(0.4);   // a world radio's mode comes back from the server
        }
    }

    private static List<CdInfo> Fixtures() => RadioQueue.Order(CdLibrary.Instance, withPersonal: false)
        .Select(id => CdLibrary.Instance!.Find(id)!).Where(c => c.Title.StartsWith("radiosong", StringComparison.Ordinal) && c.Duration < 20).ToList();

    private static Button? PanelButton(string text) => RadioUi.Instance?.FindChildren("*", nameof(Button), true, false)
        .OfType<Button>().FirstOrDefault(b => b.IsVisibleInTree() && b.Text == text);

    /// <summary>A button of the panel by its text, switching between the player and the library view to find it.</summary>
    private static bool Press(string text)
    {
        if (PanelButton(text) == null && PanelButton(RadioUi.LibraryLabel) is { } library) library.EmitSignal(BaseButton.SignalName.Pressed);
        if (PanelButton(text) == null && PanelButton(RadioUi.PlayerLabel) is { } player) player.EmitSignal(BaseButton.SignalName.Pressed);
        if (PanelButton(text) is not { } b) { Log($"no button \"{text}\" on the panel"); return false; }
        b.EmitSignal(BaseButton.SignalName.Pressed);
        return true;
    }

    /// <summary><see cref="Press"/>, a few frames later again while the view it switched to is still being laid out.</summary>
    private async Task<bool> PressSoon(string text)
    {
        for (int i = 0; i < 20; i++)
        {
            if (PanelButton(text) is { } b) { b.EmitSignal(BaseButton.SignalName.Pressed); return true; }
            if (i % 5 == 0 && PanelButton(RadioUi.LibraryLabel) is { } library) library.EmitSignal(BaseButton.SignalName.Pressed);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        return Press(text);
    }

    private async Task Wait(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);

    private async Task<bool> Until(Func<bool> condition, double seconds)
    {
        double end = _t + seconds;
        while (!_finished)
        {
            if (condition()) return true;
            if (_t > end) return false;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        return false;
    }

    private void Finish(bool ok, string why)
    {
        if (_finished) return;
        _finished = true;
        Log($"RESULT: {(ok ? "ok" : "FAILED")} ({_role}: {why})");
        GetTree().CreateTimer(0.5, true, false, true).Timeout += () => GetTree().Quit(ok ? 0 : 1);
    }

    /// <summary>
    /// What is shown against what is heard, every frame. Wrong for more than 0.3 s (another CD, a
    /// file of another length, sound while nothing is shown), silent for more than 3 s while a CD
    /// shows (the fetch), or more than 0.25 s off the clock for more than 1.5 s: one mismatch each.
    /// </summary>
    private sealed class Judge
    {
        private readonly string _who;
        private double _since = -1, _last;
        private string _kind = "", _detail = "";
        private bool _counted;
        public int Mismatches;
        public double HeardSeconds;

        public Judge(string who) => _who = who;

        public string Summary() => FormattableString.Invariant($"{Mismatches} mismatch(es), {HeardSeconds:F0} s heard as shown");

        public void Sample(double t, (int Cd, double StartedAt) shown, RadioSpeaker? spk)
        {
            double dt = _last > 0 ? t - _last : 0;
            _last = t;
            bool playing = spk is { Playing: true } && !double.IsNaN(spk.HeardPosition);
            string kind = "", detail = "";
            if (shown.Cd == 0)
            {
                if (playing) (kind, detail) = ("wrong", $"shows nothing, plays CD {spk!.LoadedCd}");
            }
            else if (!playing) (kind, detail) = ("silent", $"shows CD {shown.Cd}, the speaker is silent (loaded {spk?.LoadedCd ?? 0})");
            else
            {
                var cd = CdLibrary.Instance?.Find(shown.Cd);
                double want = ClockSync.ServerNow - shown.StartedAt;
                if (spk!.LoadedCd != shown.Cd) (kind, detail) = ("wrong", $"shows CD {shown.Cd} '{cd?.Title}', plays CD {spk.LoadedCd}");
                else if (cd == null || Math.Abs(spk.LoadedLength - cd.Duration) > 0.5)
                    (kind, detail) = ("wrong", FormattableString.Invariant($"shows CD {shown.Cd} '{cd?.Title}' ({cd?.Duration ?? 0:F1} s), plays a {spk.LoadedLength:F1} s file"));
                else if (Math.Abs(spk.HeardPosition - want) > 0.25)
                    (kind, detail) = ("off", FormattableString.Invariant($"CD {shown.Cd} heard at {spk.HeardPosition:F2} s, the clock says {want:F2} s"));
                else HeardSeconds += dt;
            }
            if (kind != _kind) { _kind = kind; _since = t; _counted = false; }
            _detail = detail;
            if (kind.Length == 0 || _counted) return;
            double limit = kind switch { "silent" => 3.0, "off" => 1.5, _ => 0.3 };
            if (t - _since < limit) return;
            _counted = true;
            Mismatches++;
            GD.Print($"[radiosong] {_who}: MISMATCH {kind} for {t - _since:F1} s: {_detail}");
        }
    }
}
