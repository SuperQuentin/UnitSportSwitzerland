using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.World;

namespace UnitSport.Player;

/// <summary>
/// <c>--trainservicecheck [stops]</c> (#76 T3) in the game's own world on the real tiles with the train lines (<c>--transit-dir</c>):
/// <list type="bullet">
/// <item>waits for the lines to be mapped, picks the stop board nearest <c>--at</c> whose piece holds <c>stops</c> (3) mapped
/// stops from it on and a trip leaving within 15 minutes, and puts the local player's train there facing the line's way;</item>
/// <item>the cab lists the trips; the soonest is taken through <see cref="PlayerTrainTrips.Take"/>, the server grants it and the
/// trip's AI copy is gone and never spawned while taken;</item>
/// <item><see cref="TrainDriver.Service"/> drives it (the route the trip's through every switch) for <c>stops</c> stops: each
/// stop rated (arrival on time, the head within 2 m of the board, doors opened and shut), the sheet kept by the server.</item>
/// </list>
/// Two-client: <c>tools/trainservicenetcheck.sh</c> runs it on A while B watches (<see cref="TrainServiceNetCheck"/>).
/// RESULT ok when every stop was reached and rated with its head within 2 m and its arrival within the on-time band.
/// <para>
/// <c>--relief</c> (#2394, with the <c>adventure</c> system, offline): the trip is a relief card's. The nearest station master
/// with a relief card whose stop has a mapped board hands it over (the body at the giver), the trip is held for the player, the
/// cab offers it first, it is driven to the card's stop, and the card is done and paid by the rating.
/// </para>
/// </summary>
public partial class TrainServiceCheck : Node
{
    public static bool Requested => CmdArgs.Has("--trainservicecheck");
    private static int StopsWanted => Relief ? 2 : int.TryParse(CmdArgs.Value("--trainservicecheck"), out int n) && n > 1 ? n : 3;
    /// <summary><c>--relief</c>: drive a relief card's held trip (#2394).</summary>
    private static bool Relief => CmdArgs.Has("--relief");
    private Adventure.Errands.Offer? _card;

    private readonly System.Func<FootPlayer?> _player;
    /// <summary>The world loaded and the start's seat taken: before it, a <c>--seat</c> start would put the body back on foot.</summary>
    private readonly System.Func<bool> _ready;
    private int _failures;
    /// <summary>How far from <c>--at</c> a board may be picked (m).</summary>
    private const float PickWithin = 3000f;

    public TrainServiceCheck(System.Func<FootPlayer?> player, System.Func<bool> ready) => (_player, _ready) = (player, ready);

    private void Expect(bool ok, string what)
    {
        GD.Print($"[trainservice] {(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) _failures++;
    }

    public override void _Ready() => _ = Run();

    private async Task<bool> Until(System.Func<bool> done, double within)
    {
        double end = GameClock.Now + within;
        while (GameClock.Now < end)
        {
            if (done()) return true;
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }
        return done();
    }

    /// <summary>A wait for a thread (the lines' mapping): on the wall clock, as `fast-checks` says.</summary>
    private async Task<bool> UntilWall(System.Func<bool> done, double seconds)
    {
        ulong end = Time.GetTicksMsec() + (ulong)(seconds * 1000);
        while (Time.GetTicksMsec() < end)
        {
            if (done()) return true;
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }
        return done();
    }

    private async Task Run()
    {
        try { await Drive(); }
        catch (System.Exception e) { Expect(false, $"threw: {e}"); }
        GD.Print($"[trainservice] RESULT: {(_failures == 0 ? "ok" : $"FAILED ({_failures})")}");
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }

    private async Task Drive()
    {
        if (!await UntilWall(() => _ready() && _player() is not null && World.Traffic.Current is { TrainLinesMapped: true }, 900))
        {
            Expect(false, $"the train lines are mapped round the player (player {(_player() is null ? "none" : "here")}, traffic {(World.Traffic.Current is null ? "none" : World.Traffic.Current.TrainLinesMapped ? "mapped" : "not mapped")}, {World.Traffic.TrainLines.Count} lines)");
            return;
        }
        var me = _player()!;
        var traffic = World.Traffic.Current!;
        var near = me.GlobalPosition;
        // the nearest board with enough stops ahead and a trip soon
        var offers = new System.Collections.Generic.List<TrainServiceOffer>();
        (Vector3 At, Vector3 Dir, int Line, int Stop, int StopsOn, long Piece, bool Forward, float Arc)? pick = null;
        // the board within PickWithin of --at whose trip leaves soonest: online the timetable's phase is the server's wall
        // clock, so the nearest board's next trip can be most of an hour away
        double soonest = double.PositiveInfinity;
        if (Relief)
        {
            if (await TakeCard(me, traffic) is not { } held) return;
            (pick, soonest) = (held, _card!.Trip!.DepartAt);
        }
        else foreach (var b in traffic.TrainServiceBoards().Where(b => b.StopsOn >= StopsWanted && MathX.Flat(b.At - near).Length() < PickWithin))
        {
            traffic.TrainServiceOffers(b.At, Traffic.BusClock(), offers, window: 3600, reach: 5f);
            foreach (var o in offers)
                if (o.Line == b.Line && o.Stop == b.Stop && o.DepartAt < soonest) { soonest = o.DepartAt; pick = b; }
        }
        if (pick is not { } board)
        {
            Expect(false, $"a stop board within {PickWithin:F0} m with {StopsWanted} mapped stops on and a trip within an hour");
            return;
        }
        // the cab lists the trips leaving within 15 min: wait on the platform until this one is 10 min away
        if (soonest - Traffic.BusClock() > 600)
        {
            GD.Print($"[trainservice] the trip leaves in {soonest - Traffic.BusClock():F0} s: waiting until 10 min before");
            await Until(() => soonest - Traffic.BusClock() <= 600, 3600);
        }
        var line = World.Traffic.TrainLines[board.Line];
        GD.Print($"[trainservice] board: {line.Number} stop {board.Stop} {line.StopNames[board.Stop]}, {board.StopsOn} stops on, {MathX.Flat(board.At - near).Length():F0} m from --at");
        // the body at the board facing the line's way: the train's head is put down there
        var dir = MathX.Flat(board.Dir).Normalized();
        me.GlobalPosition = board.At + Vector3.Up * 1.2f - dir * 1f;
        me.Rotation = new Vector3(0f, Mathf.Atan2(-dir.X, -dir.Z), 0f);
        me.DebugLaunch(me.GlobalPosition, Vector3.Zero);
        if (!await UntilWall(() => me.IsOnFloor(), 180)) Expect(false, "the body stands at the board");
        await Until(() => false, 0.5);
        Train.Requested = TrainTimetable.ConsistOf(line.Number);
        // the head at the board, on the line's own track run its way (the nearest track may be the next platform's)
        FootPlayer.PutNextAt = (board.Piece, board.Forward, board.Arc);
        me.RideControls = () => new RideInput(0f, 1f, 0f, false);
        Expect(me.SetRide(RideKind.Train), "in a train's cab at the platform");
        if (!await Until(() => me.Trips.Offers.Count > 0, 5))
        {
            Expect(false, "the cab lists the trips leaving here");
            return;
        }
        var offer = me.Trips.Offers.FirstOrDefault(o => o.Line == board.Line && o.Stop == board.Stop);
        if (offer.Number is null) offer = me.Trips.Offers[0];
        if (Relief)
        {
            offer = me.Trips.Offers[0];
            Expect(offer.Relief && offer.Line == _card!.Trip!.Line && offer.Trip == _card.Trip.Trip, $"the cab offers the held trip first ({offer.Number} {offer.Destination}, relief {offer.Relief})");
        }
        Expect(true, $"the cab lists {me.Trips.Offers.Count} trips, the soonest {offer.Number} {offer.Destination} in {offer.DepartAt - Traffic.BusClock():F0} s");
        bool aiBefore = traffic.AiRuns(offer.Line, offer.Trip);
        me.Trips.Take(offer);
        if (!await Until(() => me.Trips.Current != null, 10))
        {
            Expect(false, "the server grants the trip");
            return;
        }
        var run = me.Trips.Current!;
        Expect(TrainService.IsTaken(offer.Line, offer.Trip), $"the trip is taken (line {offer.Line} trip {offer.Trip}), {run.Plan.Last - run.Plan.From + 1} stops on its piece");
        await Until(() => false, 2);
        Expect(!traffic.AiRuns(offer.Line, offer.Trip), $"no AI copy of the trip runs ({(aiBefore ? "one ran and was dropped" : "none had spawned")})");
        Expect(me.TrainState is { Path.Follow: not null }, "the train follows the trip's route");
        me.RideControls = TrainDriver.Service(me);
        int want = System.Math.Min(StopsWanted, run.Plan.Last - run.Plan.From + 1);
        if (Relief)
        {
            want = Enumerable.Range(run.Plan.From, run.Plan.Last - run.Plan.From + 1).Count(k => !float.IsNaN(run.Plan.Board[k]));
            Expect(run.Plan.Last == _card!.Trip!.Until, $"the trip ends at the card's stop ({run.Plan.Names[run.Plan.Last]}, the card's {_card.Trip.UntilName})");
        }
        double limit = run.Plan.Arrive[System.Math.Min(run.Plan.Last, run.Plan.From + want - 1)] - Traffic.BusClock() + 600;
        double say = 0;
        bool done = await Until(() =>
        {
            if (GameClock.Now >= say && me.TrainState is { Path: { } pth, Dynamics: var dy })
            {
                say = GameClock.Now + 15;
                GD.Print($"[trainservice] .. stop {run.Next} along {run.Along:F1} to board {run.ToBoard:F1} speed {dy.Speed:F1} stood {!double.IsNaN(run.StoodAt)} doors {run.DoorsOpened}/{run.DoorsShut} piece {pth.Piece.Id} fwd {pth.Forward} arc {pth.Arc:F0} dep in {run.Plan.Depart[System.Math.Min(run.Next, run.Plan.Last)] - Traffic.BusClock():F0}");
            }
            return me.Trips.Current is null || run.Rated.Count >= want;
        }, limit);
        Expect(done, $"{want} stops driven within {limit:F0} s ({run.Rated.Count} rated)");
        if (me.Trips.Current != null) me.Trips.End(completed: run.Finished);
        await Until(() => false, 1);
        Expect(!traffic.AiRuns(offer.Line, offer.Trip) || !TrainService.IsTaken(offer.Line, offer.Trip), "the AI copy stayed away while it was driven");
        foreach (var s in run.Rated)
            Expect(s.Accuracy is ServiceGrade.Good && s.Punctuality is not ServiceGrade.Poor && !float.IsNaN(s.BoardOff),
                $"{s.Name}: head {s.BoardOff:+0.00;-0.00} m from the board ({s.Accuracy}), arr {TrainServiceRating.Lateness(s.ArriveLate)} dep {TrainServiceRating.Lateness(s.DepartLate)} ({s.Punctuality}), braking {s.PeakDecel:0.00} ({s.Smoothness})");
        Expect(me.Trips.LastSheet is { } sheet && sheet.Stops.Count == run.Rated.Count, $"the sheet: {me.Trips.LastSheet?.Text().Replace('\n', '|')}");
        Expect(TrainService.Instance?.Kept.Count > 0 || Multiplayer.MultiplayerPeer is not OfflineMultiplayerPeer, "the server kept the sheet");
        Expect(!TrainService.IsTaken(offer.Line, offer.Trip), "the trip is free again");
        // a watching player (TrainServiceNetCheck) still has to see the train stand at the last board: stay until it left
        await Until(() => !GetTree().GetNodesInGroup(FootPlayer.Group).Any(n => n is FootPlayer { Npc: false } p && !p.IsMultiplayerAuthority()), 15);
        if (Relief && _card is { } card && Adventure.AdventureService.Instance is { } adv)
        {
            var quests = adv.Mine.Get(Adventure.QuestsProgress.Section);
            Expect(await Until(() => quests.Done.ContainsKey(card.Id), 10), $"the relief card is done ({string.Join("; ", _toasts.TakeLast(3))})");
            int score = me.Trips.LastSheet?.Score ?? 0;
            int pay = Adventure.Errands.Relief.Pay(card.Chf, score, true);
            Expect(_toasts.Any(t => t == $"Relief driver: {score} / 100, CHF {pay}"), $"paid the base CHF {card.Chf} times {score} / 100: CHF {pay}");
        }
    }

    private readonly System.Collections.Generic.List<string> _toasts = new();

    /// <summary>
    /// <c>--relief</c>: the nearest station master with a relief card whose stop has a mapped board with the card's own last
    /// stop on its piece (a route loaded short of it would not pay); the body at the giver takes it, and the hold reaches the player. Returns the board to drive from.
    /// </summary>
    private async Task<(Vector3 At, Vector3 Dir, int Line, int Stop, int StopsOn, long Piece, bool Forward, float Arc)?> TakeCard(FootPlayer me, World.Traffic traffic)
    {
        if (!await UntilWall(() => Adventure.Errands.ErrandService.Instance != null && Adventure.Errands.GiverHost.Current.Count > 0, 300))
        {
            Expect(false, "the errands and their givers are up");
            return null;
        }
        var svc = Adventure.Errands.ErrandService.Instance!;
        var was = svc.Toast;
        svc.Toast = t => { was?.Invoke(t); _toasts.Add(t); };
        var boards = traffic.TrainServiceBoards().ToList();
        var near = new System.Collections.Generic.List<Adventure.Errands.Giver>();
        Adventure.Errands.Giver? giver = null;
        (Vector3 At, Vector3 Dir, int Line, int Stop, int StopsOn, long Piece, bool Forward, float Arc)? board = null;
        // a quiet quarter of an hour may have no card with a mapped board: wait for the next
        await Until(() =>
        {
            near.Clear();
            Adventure.Errands.GiverHost.Current.Near(me.Global, PickWithin, near);
            foreach (var g in near.Where(g => g.Kind == Adventure.Errands.GiverKind.StationMaster).OrderBy(g => g.Pos.HorizontalDistanceTo(me.Global)))
                foreach (var c in svc.CardsOf(g))
                {
                    if (c.Trip is not { } t) continue;
                    foreach (var b in boards)
                        if (b.Line == t.Line && b.Stop == t.From && b.StopsOn >= 2 && boards.Any(o => o.Line == t.Line && o.Stop == t.Until)) { (giver, _card, board) = (g, c, b); return true; }
                }
            return false;
        }, 1200);
        if (_card?.Trip is not { } trip || giver is null || board is null)
        {
            Expect(false, $"a station master within {PickWithin:F0} m has a relief card from a mapped board");
            return null;
        }
        GD.Print($"[trainservice] relief card {_card.Id}: {_card.Quest.Title}, {Adventure.Errands.Relief.Platform(trip)} to {trip.UntilName}, dep. in {trip.DepartAt - Traffic.BusClock():F0} s, base CHF {_card.Chf}");
        // the body at the giver: the server checks where it stands
        var (de, dn, _) = me.Global.OffsetTo(giver.Pos);
        me.GlobalPosition += me.Origin!.Frame.WorldOfEnu(me.Global, new Vector3((float)de, 2f, (float)-dn));
        me.DebugLaunch(me.GlobalPosition, Vector3.Zero);
        await UntilWall(() => me.IsOnFloor(), 120);
        string? why = svc.Accept(Adventure.AdventureService.LocalPeer, giver.Id, _card.Id);
        Expect(why == null, $"{giver.Name} hands the card over ({why ?? "taken"})");
        Expect(TrainService.ReservedHere(trip.Line, trip.Trip), $"the trip is held for the player (line {trip.Line} trip {trip.Trip})");
        Expect(TrainService.IsTaken(trip.Line, trip.Trip), "and counts as taken: no AI copy, no other driver");
        return why == null ? board : null;
    }
}
