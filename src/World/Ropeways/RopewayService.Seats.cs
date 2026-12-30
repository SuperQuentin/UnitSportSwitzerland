using System.Runtime.CompilerServices;
using Godot;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.World.Ropeways;

/// <summary>
/// The seats of chairs and drag lifts (#3383): a body about to be picked up asks the deciding peer (the server, or offline)
/// for the place it stands at and gets it, the nearest free one, or none (<see cref="LiftSeats"/>). Asked for before the
/// chair comes, so the answer is there in time.
/// </summary>
public partial class RopewayService
{
    /// <summary>A rider further than this from the bottom station is refused, m.</summary>
    private const float ClaimReach = 25f;

    private readonly LiftSeats _seats = new();

    private static readonly ConditionalWeakTable<LiftProfile, LiftPeopleCrowd> Crowds = new();

    /// <summary>The people of a lift (#3383), the same on every peer; kept with the line.</summary>
    public static LiftPeopleCrowd CrowdOf(RopewayLine line)
    {
        if (!Crowds.TryGetValue(line.Profile, out var crowd)) Crowds.AddOrUpdate(line.Profile, crowd = new LiftPeopleCrowd(line));
        return crowd;
    }

    private static readonly ConditionalWeakTable<LiftProfile, System.Threading.Tasks.Task<LiftPeopleCrowd>> Finding = new();

    /// <summary>
    /// The same without making anybody wait: null while a worker still finds their ways through the stations (some ms, tens at a large one).
    /// </summary>
    public static LiftPeopleCrowd? CrowdSoon(RopewayLine line)
    {
        var profile = line.Profile;
        if (Crowds.TryGetValue(profile, out var crowd)) return crowd;
        if (!Finding.TryGetValue(profile, out var on))
        {
            // (what the line works out once is there before the worker reads it)
            LiftStationPlan.Of(line, false);
            LiftStationPlan.Of(line, true);
            Finding.Add(profile, Airports.Ramp.AirRamp.AtOnce(() => new LiftPeopleCrowd(line)));
            return null;
        }
        if (!on.IsCompleted) return null;
        Finding.Remove(profile);
        // (one that failed is made here, where the error is seen)
        if (!on.IsCompletedSuccessfully) return CrowdOf(line);
        Crowds.AddOrUpdate(profile, on.Result);
        return on.Result;
    }

    /// <summary>Which hour it was at a lift's own times, seen from now.</summary>
    public static LiftHours HoursOf(RopewayLine line) => new(CourseOf(line), Sim, WorldClock.CurrentHour, WorldClock.DayFactor / 3600);

    /// <summary>
    /// The places the lift's own people have on a carrier's next trip, a bit each. A player is given another (some stay free on every carrier, or on
    /// every other one with a single place), so nobody of theirs ever has to give theirs up.
    /// </summary>
    public static uint CrowdOn(RopewayLine line, int carrier) => CrowdOf(line).TakenOn(carrier, HoursOf(line));

    /// <summary>Asks for a place for a body simulated here; the answer comes to <see cref="FootPlayer.OnLiftSeat"/>, at once on the deciding peer.</summary>
    public void AskSeat(FootPlayer rider, RopewayLine line, int carrier, int place)
    {
        if (Deciding) rider.OnLiftSeat(line.Id, carrier, Decide(rider, line, carrier, place));
        else RpcId(1, MethodName.ClaimSeat, rider.Name.ToString(), line.Id, carrier, place);
    }

    /// <summary>A body simulated here is off its lift, or no longer waits for one.</summary>
    public void LeaveSeat(FootPlayer rider)
    {
        if (Deciding) _seats.Leave(rider.Name.ToString());
        else RpcId(1, MethodName.GiveBackSeat, rider.Name.ToString());
    }

    private int Decide(FootPlayer rider, RopewayLine line, int carrier, int place)
    {
        int places = LiftBoarding.Places(line);
        if (!IsOpen(line) || !LiftBoarding.Loads(line) || carrier < 0 || carrier >= RopewayMotion.Count(line) || place < 0 || place >= places) return -1;
        var at = LiftLoading.Of(line);
        var p = line.Profile;
        double now = TimeOf(line), wait = RopewayMotion.NextAt(line, at.Load + LiftBoarding.Missed, now).Wait;
        // until this carrier's next arrival at the top at the latest
        double until = now + wait + p.Interval + p.TimeAt(at.Unload);
        return _seats.Claim(rider.Name.ToString(), line.Id, carrier, place, places, now, until, (int)CrowdOn(line, carrier));
    }

    /// <summary>The body of that name, if <paramref name="peer"/> is who simulates it.</summary>
    private static FootPlayer? BodyOf(string name, long peer)
    {
        foreach (var p in FootPlayer.InTree)
            if (IsInstanceValid(p) && p.Name == name) return p.GetMultiplayerAuthority() == peer ? p : null;
        return null;
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ClaimSeat(string rider, int line, int carrier, int place)
    {
        if (!Multiplayer.IsServer()) return;
        long peer = Multiplayer.GetRemoteSenderId();
        if (BodyOf(rider, peer) is not { } body || _ground?.Origin is not { } origin) return;
        var (e, n) = origin.ToLv95(body.GlobalPosition);
        int given = -1;
        // a line still loading here is asked for again by the rider
        if (Find(line, e, n) is { } lift)
        {
            var (le, ln) = lift.Point(0);
            if (Core.GlobalPos.HorizontalDistance(le, ln, e, n) < ClaimReach) given = Decide(body, lift, carrier, place);
        }
        if (given < 0)
            GD.Print($"[lifts] no seat for {rider} on carrier {carrier} of {line}: {(Find(line, e, n) is not { } known ? "the line is not loaded" : IsOpen(known) ? "full, or too far away" : "closed")}");
        RpcId(peer, MethodName.SeatGiven, rider, line, carrier, given);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void GiveBackSeat(string rider)
    {
        if (Multiplayer.IsServer() && BodyOf(rider, Multiplayer.GetRemoteSenderId()) != null) _seats.Leave(rider);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void SeatGiven(string rider, int line, int carrier, int place)
    {
        if (BodyOf(rider, Multiplayer.GetUniqueId()) is { } body) body.OnLiftSeat(line, carrier, place);
    }
}
