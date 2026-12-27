using Godot;
using UnitSport.Adventure;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.ShootingRange;

/// <summary>
/// The second half of <c>tools/rangecheck.sh</c> (#2499), roles D, E and F on the 300 m fixture row with <c>--rangeclock</c>: D, refused a programme with its hunting rifle and one of another
/// distance, is lent the Fass 90 and shoots the Feldschiessen with known hits, one string cut off by the clock; its forged shots before "Feuer", between two strings and after the end change
/// nothing. E watches from the start: a rapid string's hits come to it only when the string is over. F joins in the middle and sees the same card, marks and points. D begins another and gets up:
/// no result.
/// </summary>
public partial class RangeNetProbe
{
    private static readonly LaneKey Key300 = new(RangeFixture.Row300, 3);

    private RunState? Run300 => _service.Lanes.GetValueOrDefault(Key300)?.Run;
    private RangePhase? Phase300 => _service.Lanes.GetValueOrDefault(Key300)?.Phase;

    /// <summary>A place on the B4 whose value is sure: the 4, the bust, the 2, the 1, the card outside.</summary>
    private static Vector2 PlaceOf(int value) => value switch { 4 => new(0.02f, -0.03f), 3 => new(-0.17f, 0.05f), 2 => new(0.31f, 0.02f), 1 => new(0f, -0.45f), _ => new(0.55f, 0.52f) };

    /// <summary>One shot of a programme: gone, and counted by the server (its hit may stay hidden).</summary>
    private async Task Shot(int value)
    {
        var before = _session.State;
        var at = PlaceOf(value);
        bool shot = false;
        await Until(() =>
        {
            _session.Point(at.X, at.Y);
            return shot || (shot = _session.Fire());
        }, 5);
        Expect(shot && await Until(() => !ReferenceEquals(_session.State, before), 5), $"a shot worth {value} (traced to lane {_session.LastTrace.Target}, {_session.LastTrace.Right:F3}/{_session.LastTrace.Up:F3})");
    }

    private async Task<bool> Fires(string what)
    {
        bool on = await Until(() => Phase300 == RangePhase.Fire, 10);
        Expect(on, what);
        return on;
    }

    /// <summary>Shots a modified client would tell the server of, all on the 4; after them the lane is as it was.</summary>
    private async Task Forged(string when, int total, int fired)
    {
        for (int i = 0; i < 3; i++) _service.SendShot(0, 0, Key300.Lane);
        await Seconds(0.15);
        Expect(_session.State?.Total == total && _session.State.Run?.Fired == fired, $"forged shots {when} change nothing ({_session.State?.Total} points, {_session.State?.Run?.Fired} fired)");
    }

    private async Task RunD(FootPlayer me)
    {
        RangeStart? no = null;
        _service.NotStarted += why => no = why;
        // my own hunting rifle fits the distance and no programme
        var pack = _items.Inventory;
        pack.Add(ItemId.HuntingRifle, 1);
        pack.Add(Weapons.Get(ItemId.HuntingRifle)!.Ammo, 10);
        pack.SetHolstered(false);
        if (SlotOf(ItemId.HuntingRifle) is > 0 and var slot) pack.Move(slot, 0);
        pack.Select(0);
        Expect(await Until(() => me.HeldItemId == (int)ItemId.HuntingRifle, 5), "my hunting rifle in hand");
        await StandAt(me, Key300.Lane, row: Key300.Row);
        Expect(await Until(() => _session.Offered == Key300, 10), $"the 300 m lane is offered ({_session.Offered})");
        _session.Rested = _session.ForceAim = true;
        me.TryInteract();
        if (!await Until(() => _session.State != null, 5)) { Fail("the 300 m lane was not given"); return; }
        Expect(_session.State is { Gun: ItemId.HuntingRifle, Run: null }, "held with my hunting rifle, nothing running");
        Expect(_session.GunNumber == pack.Held.Data, $"its own number ({_session.GunNumber}, in the pack {pack.Held.Id} {pack.Held.Data})");
        _service.SendStart(ProgrammeId.Field300);
        Expect(await Until(() => no != null, 5) && no == RangeStart.WrongGun, $"no programme with a hunting rifle ({no})");
        no = null;
        await Seconds(0.4);
        _service.SendStart(ProgrammeId.Field25);
        Expect(await Until(() => no != null, 5) && no == RangeStart.NotHere, $"nor the pistol's at 300 m ({no})");

        Expect(_session.ChooseProgramme() && _session.Chosen == ProgrammeId.Compulsory300 && _session.ChooseProgramme() && _session.Chosen == ProgrammeId.Field300, "chosen: the second of the two");
        Expect(_session.MonitorText.Contains("Chosen: "), _session.MonitorText);
        _session.Next();
        Expect(await Until(() => _session.State is { Borrowed: true, Gun: ItemId.Rifle }, 5) && _session.State!.Run == null, "the range lends its Fass 90 first");
        Expect(await Until(() => _session.MonitorText.Contains("not sighted in"), 5), "the monitor warns of a gun never sighted in: " + _session.MonitorText);
        Expect(await Until(() => me.HeldItemId == (int)ItemId.Rifle, 3), "the Fass 90 in hand");
        Say("lying");
        Expect(await Heard("E", "refused", 120), "E cannot start anything here");
        await Seconds(0.6);

        int want = 0, zeros = 0;
        _session.Next();
        string called = "";
        Expect(await Until(() => Phase300 == RangePhase.Command && !_session.Fire() && (called = _session.CallText).Length > 0, 5), $"the first command, my gun waits for the next: {called}");
        for (int i = 0; i < 3; i++) _service.SendShot(0, 0, Key300.Lane);   // before "Feuer"
        if (!await Fires("\"Feuer\"")) return;
        Expect(_session.State is { Total: 0, Run.Fired: 0 }, $"shots before it are refused ({_session.State!.Run!.Fired} fired)");
        Expect(_session.CardOn(Key300) == TargetType.B4, $"the field target hangs on my lane ({_session.CardOn(Key300)})");
        foreach (int value in new[] { 4, 3, 2, 1, 0, 4 })
        {
            await Shot(value);
            want += value;
            if (value == 0) zeros++;
            Expect(_session.State!.Marks.Count > 0 && _session.State.Marks[^1].Rings == value, $"shown at once: {_session.State.Marks[^1].Rings} (want {value})");
        }
        Expect(_session.State is { Phase: RangePhase.Ready, Run: { StageOver: true } } && _session.State.Total == want, $"stage 1: {_session.State!.Total} (want {want})");
        await Forged("between two stages", want, 6);
        Say($"stage {want}");
        GD.Print($"{Log} the late one may come");
        Expect(await Heard("E", "stage agrees", 60), "E sees the same");
        // what was said before it came it has not heard: said again
        Expect(await Heard("F", "here", 170), "the late one is here");
        Say($"stage {want}");
        Expect(await Heard("F", "stage agrees", 90), "F, who came in the middle, sees the same");

        // stage 2: three shots, hidden until the third; then a string the clock cuts off
        _session.Next();
        if (!await Fires("the rapid string")) return;
        await Shot(4);
        await Shot(3);
        Expect(_session.State is { Marks.Count: 0, Run.Fired: 2 } && _session.State.Total == want, $"two gone, none shown ({_session.State!.Marks.Count} marks, {_session.State.Total} points)");
        await Shot(2);
        want += 9;
        Expect(_session.State is { Phase: RangePhase.Ready, Marks.Count: 3 } && _session.State.Total == want, $"the string is over: 3 marks, {_session.State!.Total} points (want {want})");
        await Seconds(0.4);
        await Forged("between two strings", want, 3);
        _session.Next();
        if (!await Fires("the second string")) return;
        await Shot(4);
        want += 4;
        zeros += 2;
        Expect(await Until(() => _session.State!.Run!.Elapsed > _session.State.Run.Now.Seconds, 20), "the time runs out");
        Expect(!_session.Fire(), "my gun stops with my own clock");
        Expect(await Until(() => Phase300 == RangePhase.Ready, 5) && _session.State!.Total == want && _session.State.Run!.Zeros == zeros, $"two never fired: {_session.State!.Run!.Zeros} zeros (want {zeros}), {_session.State.Total} points (want {want})");
        await Forged("after the time", want, 1);
        await Seconds(0.4);

        _session.Next();
        if (!await Fires("the last stage")) return;
        foreach (int value in new[] { 4, 4, 3, 4, 4, 3 })
        {
            await Shot(value);
            want += value;
        }
        Expect(await Until(() => Phase300 == RangePhase.Done, 5) && _session.State!.Total == want && _session.State.Run!.Zeros == zeros, $"finished: {_session.State!.Total} points (want {want}), {_session.State.Run!.Zeros} zeros");
        Expect(!_session.Fire(), "no shot after the end");
        _session.ForceAim = false;
        Expect(await Until(() => _session.SheetText.Length > 0, 3) && _session.SheetText.Contains($"Total: {want} of 72") && _session.SheetText.Contains("not an official result"), "the result sheet: " + _session.SheetText);
        Expect(await Until(() => AdventureService.Instance?.Mine.Get(RangeService.Bests).Programmes.GetValueOrDefault("field300") == want, 10), "kept as my best");
        Say($"result {want} {zeros}");
        Expect(await Heard("E", "result agrees", 60), "E sees the same result");
        Expect(await Heard("F", "result agrees", 60), "F too");

        // another one, left in the middle: nothing comes of it
        _session.ForceAim = true;
        await Seconds(1);
        _session.Next();
        if (!await Fires("the same programme again")) return;
        await Shot(4);
        Expect(me.TryInteract() && _session.State == null, "up from the lane in the middle of it");
        Expect(await Until(() => !_service.Lanes.ContainsKey(Key300), 5) && _session.CardOn(Key300) == null, "the lane is free, its own card again");
        await Seconds(1);
        Expect(AdventureService.Instance?.Mine.Get(RangeService.Bests).Programmes.GetValueOrDefault("field300") == want, "no result, the best as it was");
        Say("left");
        await Heard("E", "bye", 30);
    }

    /// <summary>What somebody else sees of D's lane: the card, the marks on it, the points, the tag.</summary>
    private async Task SeesD(int total, int marks, string what)
    {
        Expect(await Until(() => _service.Lanes.GetValueOrDefault(Key300) is { Run: not null } s && s.Total == total && s.Marks.Count == marks, 20),
            $"{what}: {_service.Lanes.GetValueOrDefault(Key300)?.Total} points (D said {total}), {_service.Lanes.GetValueOrDefault(Key300)?.Marks.Count} shots shown (want {marks})");
        if (_service.Lanes.GetValueOrDefault(Key300) is not { Run: { } run } lane) return;
        Expect(run.Programme.Id == ProgrammeId.Field300 && run.Points.Sum() == total, $"{what}: the Feldschiessen, {string.Join("+", run.Points)}");
        Expect(await Until(() => _session.CardOn(Key300) == TargetType.B4, 60), $"{what}: the field target hangs there ({_session.CardOn(Key300)})");
        int cards = lane.Marks.Count(m => m.OnCard);
        Expect(await Until(() => _session.MarksShown(Key300) == cards, 10), $"{what}: {_session.MarksShown(Key300)} marks on it (want {cards})");
        Expect(await Until(() => _session.TagOf(Key300).Contains($"{total} of 72"), 10), $"{what}: D's tag: {_session.TagOf(Key300)}");
        Expect(_session.CardOn(Key300 with { Lane = 2 }) == null, "the next lane keeps its own card");
    }

    /// <summary>E, there from the start (and F, from the middle): every state told of a rapid string under way has no hit of it.</summary>
    private async Task Watches(bool late)
    {
        int hidden = 0, leaked = 0;
        int before = -1;
        void Changed(LaneState s)
        {
            if (s.Key != Key300 || s.Run is not { } run) return;
            if (s.Phase != RangePhase.Fire || !run.Exercise.Rapid) { before = s.Marks.Count; return; }
            if (run.Fired == 0) return;
            hidden++;
            // what is shown is what was shown when the string began: the strings before it
            if (s.Marks.Count != run.Exercise.Strings.Take(run.Round).Sum(x => x.Shots)) leaked++;
        }
        _service.Changed += Changed;
        if (await HeardStarting("D", "stage", 200) is not { } said) { Fail("D never finished its first stage"); return; }
        await SeesD(int.Parse(said.Split(' ')[1]), 6, late ? "joined in the middle" : "stage 1");
        Say("stage agrees");
        if (await HeardStarting("D", "result", 200) is not { } end) { Fail("D never finished"); return; }
        Expect(hidden >= 7 && leaked == 0, $"{hidden} rapid shots heard of as they went, {leaked} with their hits");
        await SeesD(int.Parse(end.Split(' ')[1]), 6, "result");
        Expect(_service.Lanes[Key300].Run!.Zeros == int.Parse(end.Split(' ')[2]) && _service.Lanes[Key300].Phase == RangePhase.Done, "the same zeros, finished");
        Say("result agrees");
    }

    private async Task RunE(FootPlayer me)
    {
        RangeStart? no = null;
        _service.NotStarted += why => no = why;
        await StandAt(me, 1, aside: 0.3f, row: Key300.Row);
        Expect(await Heard("D", "lying", 200), "D lies at its lane");
        Expect(await Until(() => _service.Lanes.ContainsKey(Key300), 10), "and holds it");
        var before = _service.Lanes.GetValueOrDefault(Key300);
        _service.SendStart(ProgrammeId.Field300);
        Expect(await Until(() => no != null, 5) && no == RangeStart.NoLane, $"a programme without a lane is refused ({no})");
        for (int i = 0; i < 3; i++) _service.SendShot(0, 0, Key300.Lane);
        await Seconds(0.5);
        Expect(ReferenceEquals(before, _service.Lanes.GetValueOrDefault(Key300)), "and D's lane is as it was");
        Say("refused");
        await Watches(late: false);
        Expect(await Heard("D", "left", 120), "D got up in the middle of another one");
        Expect(await Until(() => !_service.Lanes.ContainsKey(Key300) && _session.CardOn(Key300) == null, 10), "its lane is free, the lane's own card hangs there again");
        Say("bye");
    }

    private async Task RunF(FootPlayer me)
    {
        await StandAt(me, 1, aside: -0.3f, row: Key300.Row);
        Say("here");
        await Watches(late: true);
    }
}
