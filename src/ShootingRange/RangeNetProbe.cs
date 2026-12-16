using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.ShootingRange;

/// <summary>
/// <c>--rangenet A|B|C</c> with <c>--connect</c> and <c>--rangefixture</c> (driven by <c>tools/rangecheck.sh</c>, #2407): a lane of a shooting range between real
/// clients. A, its pack full, takes a lane and is lent a rifle; B is refused that lane and its forged shots; A shoots a series of known hits, one on its
/// neighbour's target; B sees the posture, the gun, the marks and the same total; C joins after the series and sees the same; A's connection drops and
/// the lane is free; B takes it with its own rifle, shoots its one round, is lent a rifle, and gets up with its own still there.
/// </summary>
public partial class RangeNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--rangenet");

    private const int Lane = 3;

    /// <summary>B's own gun: every Fass 90 shoots at a range, and its colour is what replicates.</summary>
    private const ItemId Own = ItemId.Fass90PrecisionBlue;
    private static readonly LaneKey Key = new(RangeFixture.Row100, Lane);

    private RangeSession _session = null!;
    private RangeService _service = null!;

    public RangeNetProbe(ItemController items) : base(items, "rangenet", "RN") { }
    public RangeNetProbe() : this(null!) { }

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (!await Joined(150, () => RangeSession.Instance != null && RangePlacement.FaceOf(Key.Row, Lane) != null)) return;
        (_session, _service) = (RangeSession.Instance!, RangeService.Instance!);
        try
        {
            if (_role == "A") await RunA(Me!);
            else if (_role == "B") await RunB(Me!);
            else await RunC(Me!);
        }
        catch (Exception e) { Expect(false, $"threw: {e}"); }
        // A goes without a word to the range: its lane must free itself
        await Finish(_role == "A" ? 0.5 : 2);
    }

    /// <summary>Stands behind a lane's firing point, <paramref name="aside"/> m to the right of it.</summary>
    private async Task StandAt(FootPlayer me, int lane, float aside = 0)
    {
        var row = RangePlacement.Source(me.Global.Ecef, 400).First(r => r.Id == Key.Row);
        var l = _service.LayoutOf(row);
        var pad = _session.PadOf(l, l.Lanes[lane - 1]);
        me.GlobalPosition = pad.Origin + pad.Basis.X * aside + pad.Basis.Z * 0.6f + Vector3.Up * 0.3f;
        me.Velocity = Vector3.Zero;
        await Until(() => me.IsOnFloor(), 3);
        await Seconds(0.6);   // the server's copy of our position
    }

    private static string Pack(Inventory pack) => string.Join(",", Enumerable.Range(0, Inventory.Size).Select(i => $"{(int)pack[i].Id}x{pack[i].Count}"));

    /// <summary>One shot at a place on the target, m right and up of its middle (lanes to the right for a neighbour's), seen back from the server.</summary>
    private async Task<bool> ShootAt(FootPlayer me, float right, float up)
    {
        var before = _session.State;
        _session.Point(right, up);
        bool shot = false;
        await Until(() => shot || (shot = _session.Fire()), 5);
        return shot && await Until(() => !ReferenceEquals(_session.State, before), 5);
    }

    /// <summary>Tells the server of a hit on somebody, as a modified client could.</summary>
    private static void Hit(FootPlayer me, FootPlayer victim) =>
        ItemEvents.Instance!.Send(ItemEventKind.Hit, victim.GlobalPosition + Vector3.Up * 0.3f, (victim.GlobalPosition - me.GlobalPosition).Normalized(),
            new PlayerHits.Hit(FootPlayer.NetId(victim.Name) ?? 0, 10f, ItemId.HuntingRifle, Head: false).Pack());

    private async Task RunA(FootPlayer me)
    {
        var pack = _items.Inventory;
        for (int i = 0; i < Inventory.Size && pack.Add(new ItemStack(ItemId.Telescope, 1, $"rn{i}")) == 0; i++) { }
        string full = Pack(pack);
        Expect(pack.Add(new ItemStack(ItemId.Telescope, 1, "one more")) > 0, "the pack is full");
        await StandAt(me, Lane);
        Expect(await Until(() => _session.Offered == Key, 5), $"lane {Lane} is offered ({_session.Offered})");
        Expect(RangeSession.InteractionFor(me) is { Text: var t } && t.Contains("range rifle"), $"the prompt: {RangeSession.InteractionFor(me)?.Text}");
        _session.Rested = true;
        Expect(me.TryInteract(), "E takes it");
        if (!await Until(() => _session.State != null, 5)) { Fail("the lane was never given"); return; }
        Expect(_session.State is { Borrowed: true, Gun: ItemId.Rifle, Phase: RangePhase.Sighting }, "lent the army's Fass 90 at 100 m, sighting shots first");
        Expect(await Until(() => me is { AtRange: true, PoseKind: FootPlayer.PoseProne, HeldItemId: (int)ItemId.Rifle }, 2), "lying behind the rifle");
        Expect(Pack(pack) == full, "the full pack is as it was");
        // the drop key with the lent gun in hand drops nothing
        Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.DropItem, Pressed = true });
        await Seconds(0.3);
        Expect(Pack(pack) == full && me.HeldItemId == (int)ItemId.Rifle, "the lent rifle cannot be dropped");
        Say("lying");
        Expect(await Heard("B", "refused", 60), "B was refused the lane");
        // PvP is on: B, with no lane, can hurt us; we, with the range's gun, cannot hurt B whatever we send
        Expect(await Until(() => me.Health < 99f, 10), $"B's hit counts ({me.Health:F0})");
        if (GetNodeOrNull<FootPlayer>("../Players/" + PlayerReplication.NodeName(long.Parse((await HeardStarting("B", "refused", 1))!.Split(' ')[1]))) is { } b) Hit(me, b);
        else Expect(false, "B is here");
        Say("hit");

        _session.ForceAim = true;
        await Seconds(0.3);
        var face = _service.LayoutOf(RangePlacement.Source(me.Global.Ecef, 40).First(r => r.Id == Key.Row)).Face;
        Expect(await ShootAt(me, 0.1f, 0f) && _session.State!.Marks.Count == 1, $"a sighting shot: {_session.State!.Marks.Count} mark");
        _session.Next();
        Expect(await Until(() => _session.State is { Phase: RangePhase.Series, Marks.Count: 0 }, 3), "the series starts from nothing");
        // out to the right, up, left and down by ring middles, and one on the neighbour's card
        float step = (float)RangeAim.Ring(face);
        int want = 0;
        for (int i = 0; i < RangeSeries.Shots; i++)
        {
            bool neighbour = i == 6;
            float out_ = (i + 0.3f) * step, a = i * Mathf.Pi / 2;
            var at = neighbour ? new Vector2(_session.LaneStep(1), 0) : new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * out_;
            if (!await ShootAt(me, at.X, at.Y)) { Expect(false, $"shot {i + 1} came back"); continue; }
            int rings = neighbour ? 0 : face.Score(at.X, at.Y, RangeBook.Calibre(100));
            want += rings;
            var mark = _session.State!.Marks[^1];
            Expect(mark.Rings == rings && mark.OnCard != neighbour, $"shot {i + 1}: {mark.Rings} rings (want {rings}), at {mark.Right:F3}/{mark.Up:F3} (aimed {at.X:F3}/{at.Y:F3}){(neighbour ? $", on lane {_session.LastTrace.Target}'s card" : "")}");
        }
        Expect(_session.State is { Phase: RangePhase.Done } s && s.Total == want, $"a finished series of {_session.State!.Total} (want {want})");
        Expect(!_session.Fire(), "no eleventh shot");
        Expect(_session.MonitorText.Contains($"{want} of 100"), $"the monitor: {_session.MonitorText}");
        Expect(Pack(pack) == full, "the pack is still as it was: no gun, no round");
        Say($"total {want}");
        Expect(await Heard("B", "agrees", 30), "B sees the same");
        GD.Print($"{Log} the third may come");
        Expect(await Heard("C", "agrees", 240), "C, who came later, sees the same");
        Expect(_session.State != null, "still mine");
        Say("going");
    }

    /// <summary>What another peer sees of A at its lane after the series.</summary>
    private async Task SeesA(int total)
    {
        Expect(await Until(() => _service.Lanes.TryGetValue(Key, out var s) && s is { Phase: RangePhase.Done }, 20), "A's series is known here");
        if (!_service.Lanes.TryGetValue(Key, out var lane)) return;
        Expect(lane.Total == total && lane.Marks.Count == RangeSeries.Shots, $"the same total: {lane.Total} of {lane.Marks.Count} shots (A said {total})");
        var a = GetNodeOrNull<FootPlayer>("../Players/" + PlayerReplication.NodeName(lane.Holder));
        Expect(a != null && await Until(() => a is { PoseKind: FootPlayer.PoseProne, HeldItemId: (int)ItemId.Rifle }, 10), $"A lies there with a rifle (pose {a?.PoseKind}, item {a?.HeldItemId})");
        int cards = lane.Marks.Count(m => m.OnCard);
        Expect(await Until(() => _session.MarksShown(Key) == cards, 10), $"{_session.MarksShown(Key)} marks on the real target (want {cards})");
        Expect(await Until(() => _session.TagOf(Key).Contains($"{total} of 100"), 5), $"A's tag: {_session.TagOf(Key)}");
    }

    private async Task RunB(FootPlayer me)
    {
        await StandAt(me, Lane, aside: 0.9f);
        Expect(await Heard("A", "lying", 150), "A lies at its lane");
        Expect(await Until(() => _service.Lanes.ContainsKey(Key), 10), "the lane is known to be held");
        long a = _service.Lanes[Key].Holder;
        await Until(() => _session.Offered != Key, 2);
        Expect(_session.Offered != Key, $"the taken lane is not offered ({_session.Offered})");
        RangeTake? no = null;
        void Refused(RangeTake why) => no = why;
        _service.Refused += Refused;
        _service.SendTake(Key, own: false);
        Expect(await Until(() => no != null, 5) && no == RangeTake.Taken && _session.State == null, $"asking for it all the same is refused ({no})");
        no = null;
        await Seconds(0.5);
        _service.SendTake(new LaneKey("{no such range}", 1), own: false);
        Expect(await Until(() => no != null, 5) && no == RangeTake.NoLane, $"a lane that is not there is refused ({no})");
        _service.Refused -= Refused;
        // shots without a lane: nothing of A's lane may move
        var before = _service.Lanes[Key];
        for (int i = 0; i < 5; i++) _service.SendShot(0, 0, Lane);
        _service.SendNext();
        _service.SendLeave();
        await Seconds(1);
        Expect(ReferenceEquals(_service.Lanes.GetValueOrDefault(Key), before), "shots, a start and a leave from somebody without the lane change nothing");
        if (GetNodeOrNull<FootPlayer>("../Players/" + PlayerReplication.NodeName(a)) is { } shooter) Hit(me, shooter);
        Say($"refused {_service.MyPeer}");
        Expect(await Heard("A", "hit", 30), "A, lent a gun, says it hit me");
        await Seconds(1.5);
        Expect(me.Health >= 99f, $"and it does not count ({me.Health:F0})");

        if (await HeardStarting("A", "total", 120) is not { } said) { Fail("A never finished its series"); return; }
        await SeesA(int.Parse(said.Split(' ')[1]));
        Say("agrees");
        Expect(await Heard("A", "going", 300), "A goes");
        Expect(await Until(() => !_service.Lanes.ContainsKey(Key), 20), "A's connection drops: the lane is free");
        Expect(await Until(() => _session.MarksShown(Key) == 0, 5), "its marks are gone");

        // the own gun, a blue precision Fass 90 (the range takes every colour and version): one round, then a lent one
        var pack = _items.Inventory;
        pack.Add(Own, 1);
        pack.Add(Weapons.Get(Own)!.Ammo, 1);
        pack.SetHolstered(false);
        if (SlotOf(Own) is > 0 and var slot) pack.Move(slot, 0);
        pack.Select(0);
        Expect(await Until(() => me.HeldItemId == (int)Own, 5), $"my own rifle in hand ({me.HeldItemId})");
        await StandAt(me, Lane);
        Expect(await Until(() => _session.Offered == Key, 10), $"the lane is offered again ({_session.Offered})");
        _session.Rested = _session.ForceAim = true;
        me.TryInteract();
        if (!await Until(() => _session.State != null, 5)) { Fail("the freed lane was not given"); return; }
        Expect(_session.State is { Borrowed: false, Gun: Own }, "with my own rifle");
        await Seconds(0.3);
        Expect(await ShootAt(me, 0, 0) && _session.State!.Marks[^1].Rings == 10, "a ten with it");
        Expect(CountOf(Weapons.Get(Own)!.Ammo) == 0, "for my one round");
        await Until(() => _session.Fire() || _session.State is { Borrowed: true }, 8);
        Expect(await Until(() => _session.State is { Borrowed: true }, 5), "no round left: the range lends one");
        Expect(CountOf(Own) == 1, $"one rifle in the pack, mine ({CountOf(Own)})");
        // too fast, off the card, nonsense: of a flood the server counts no more than the rifle could have shot
        await Seconds(Weapons.Get(Own)!.Interval * 4);
        int marks = _session.State!.Marks.Count;
        for (int i = 0; i < 12; i++) _service.SendShot(0, 0, Lane);
        _service.SendShot(float.NaN, 0, Lane);
        _service.SendShot(99, 0, Lane);
        _service.SendShot(0, 0, 77);
        Expect(_session.State is { Borrowed: true, Gun: ItemId.Rifle }, "with the lent rifle");
        await Seconds(1);
        int added = _session.State!.Marks.Count - marks;
        Expect(added is >= 1 and <= HitBurst, $"a flood of 15 shots counts {added}");
        Expect(me.TryInteract() && _session.State == null && !me.AtRange, "E gets me up");
        Expect(await Until(() => !_service.Lanes.ContainsKey(Key), 5), "and the lane is free");
        Expect(await Until(() => me.HeldItemId == (int)Own, 3) && CountOf(Own) == 1, "my own rifle in hand, the lent one gone");
    }

    /// <summary>The most shots <c>HitGuard</c> lets through at once.</summary>
    private const int HitBurst = 3;

    private async Task RunC(FootPlayer me)
    {
        // A said its total before we came: the server's state is all there is to go by
        await StandAt(me, 1, aside: 0.3f);
        Expect(await Until(() => _service.Lanes.ContainsKey(Key), 10), "the held lane is known on arrival");
        if (_service.Lanes.TryGetValue(Key, out var s)) await SeesA(Total(s));
        Say("agrees");

        static int Total(LaneState s) => CmdArgs.Value("--rangetotal") is { } t ? int.Parse(t) : s.Total;
    }
}
