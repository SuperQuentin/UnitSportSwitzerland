using Godot;
using UnitSport.Bots;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// A convention bot's mind (#2342, phase 6, <c>docs/notes/occasions/festival-furcon.md</c> "Bots"): it follows the programme through the server's own seams,
/// never an input and never a teleport. Every minute or so it picks an errand (<see cref="FurconBotRules.ErrandFor"/>: a meal, the bar, the dance floor, a
/// lounge seat, the stage, a stall, a visitor's meet, the campfire, the group walk, a stroll), walks there by <see cref="BotSkills.MoveTo"/> on the open
/// ground or, for a room of the hotel or the hostel, by <see cref="BotVisit"/> (the street door, the server's interior for bots, the walkable surface),
/// and does it with the same server methods a visitor's request ends in: <c>Eat</c>, <c>ServeDrink</c>, <c>ServeContestSignUp</c> and <c>ServeContestCheer</c>,
/// <c>ServeBrowse</c>, <c>ServeJoinMeet</c>, <c>ServeJoinWalk</c>. Sitting is a seat read off the plan (<see cref="ChairSeats.Of(FurniturePlan)"/>), taken once
/// (<see cref="FurconService.ClaimSeat"/>), and the body's own <see cref="FootPlayer.SitOnSpot"/>; dancing is an emote on its <c>DanceId</c>.
/// A bot is never paid, never placed in the contest and never opens a meet or a table: those are refused by the rules, not by this brain's good manners.
/// The pool is never an errand (a bot cannot climb out of the tub): the pool's hours send it to the terrace.
/// </summary>
public sealed class FurconBrain : IBotBrain
{
    private readonly FurconService _svc;
    private readonly Bot _bot;
    private readonly int _n;   // the bot's number (one read of it: the LV95 ratchet counts every `.N`)
    private readonly bool _suit;
    private readonly Random _rng;
    private readonly HashSet<string> _done = new(StringComparer.Ordinal);
    private readonly HashSet<string> _tried = new(StringComparer.Ordinal);
    /// <summary>The street doors it could not get to, and until when it leaves them alone.</summary>
    private readonly Dictionary<string, double> _badDoors = new(StringComparer.Ordinal);
    private const double BadDoorSeconds = 600;

    private int _round;
    private BotErrand _errand = BotErrand.None;
    private double _startedAt, _arrivedAt = double.NaN, _stageAt;
    private int _stage;
    private Dest? _dest;
    private BotVisit? _visit;
    private BuildingType _visitType;
    private double _reenterAt;   // out of a building, it keeps off the doors until then (#2342: the ones just out turned round in the doorway)
    private Vector3 _offDoor;
    private string _visitDest = "";
    private Seat? _seat;
    private string? _seatKey;
    private double _nextEmote, _emoteOff, _cheerAt = double.NaN;
    private int _cheerTurn = -1;
    private long _meetId;
    private double _lastAte, _lookAt = double.PositiveInfinity;
    private string _status = "";

    /// <summary>Longest a bot walks to an errand before it gives up and picks another, s.</summary>
    private const double TravelLimit = 170;

    public FurconBrain(FurconService svc, Bot bot, bool suit)
    {
        _svc = svc;
        _bot = bot;
        _suit = suit;
        _n = bot.Number;
        _rng = new Random(_n * 7349 + 11);
    }

    /// <summary>The errand it is on (for the checks and the log).</summary>
    public BotErrand Errand => _errand;

    /// <summary>Whether it is seated now.</summary>
    public bool Seated => _bot.Body.Sitting;

    public string Status => _status;

    private BotErrand? _given;

    /// <summary>Checks: its next errand, begun at once (the rare ones would be waited for).</summary>
    internal void Give(BotErrand errand) => _given = errand;

    /// <summary>The door its visit goes in by (logs).</summary>
    public string? VisitDoor => _visit?.Door;

    /// <summary>Inside and standing where its errand is, or with no visit under way (a soak: not one on its way).</summary>
    public bool VisitAtGoal => _visit is null or { Arrived: true };

    /// <summary>Walking home to be freed out of sight (the crowd is to shrink): no errand any more.</summary>
    public bool Leaving { get; private set; }

    public void SendHome()
    {
        Leaving = true;
        EndErrand();
        _dest = null;
    }

    /// <summary>An admin started or ended an event (#2342): it looks at what is on again within a few seconds, not all at once. On the walk, at a meal or in a contest round it finishes first.</summary>
    internal void LookAgain(double now)
    {
        _done.RemoveWhere(k => k.StartsWith("contest|", StringComparison.Ordinal));   // a round thrown away or an extra one: it may enter again
        if (Leaving || _errand.Kind is BotErrandKind.Walk or BotErrandKind.Meal or BotErrandKind.Contest) return;
        _lookAt = now + 1 + _rng.NextDouble() * 7;
    }

    /// <summary>The crowd is to grow again: it stays.</summary>
    public void Stay()
    {
        Leaving = false;
        _errand = BotErrand.None;
        _arrivedAt = double.NaN;
    }

    /// <summary>The bot is being freed: a seat it holds is given back, a dance stopped.</summary>
    public void Release() => EndErrand();

    // ---- the thought --------------------------------------------------------------------------------

    public double Think(Bot bot, double now)
    {
        var body = bot.Body;
        if (!_bot.Alive || body.Eliminated || body.KnockedOut) { bot.Intent = BotIntent.Stand; return 1; }
        if (Leaving) return GoHome(bot, now, bot.World.Space);
        if (_errand.Place.Length == 0 && _errand.Kind != BotErrandKind.Meet || now - _startedAt > _errand.Seconds + TravelLimit || ErrandOver(now) || _given != null)
            NewErrand(now);
        if (!body.Sitting) bot.Intent = BotIntent.Stand;
        double wait = Run(bot, now, bot.World.Space);
        _status = $"{_errand.Kind} {_errand.Place} stage {_stage}{(_visit != null ? $" visit {_visit.PhaseName}" : "")}{(body.Sitting ? " seated" : "")}{(body.DanceId != 0 ? " dancing" : "")}";
        return wait;
    }

    private bool ErrandOver(double now) => GaveUp(now) || now >= _lookAt
        || !double.IsNaN(_arrivedAt) && now - _arrivedAt >= _errand.Seconds * (0.75 + 0.5 * ((_round * 37 + _n) % 10) / 10.0) && _errand.Kind is not (BotErrandKind.Walk or BotErrandKind.Contest);

    /// <summary>Home is the hidden spot the crowd arrives at: the terrace or the station square, by the bot's number.</summary>
    private double GoHome(Bot bot, double now, PhysicsDirectSpaceState3D space)
    {
        string home = _n % 3 == 0 ? FurconPlace.StationSquare : FurconPlace.Terrace;
        Travel(bot, new Dest { Id = "home|" + home, World = b => GroundSpot(b, home, 6f, 11), Arrive = 3f }, now, space);
        _status = "leaving";
        return 0.5;
    }

    private void NewErrand(double now)
    {
        EndErrand();
        _tried.Clear();   // a door that failed once is tried again by the next errand, one it never reached after a while
        foreach (var (door, until) in _badDoors) if (until > now) _tried.Add(door);
        _round++;
        var ctx = new ErrandContext(_svc.NowItems(), _svc.State.Halloween, _svc.HourNow, _n, _round, _suit, _svc.HeatOf(_bot.Id), _done,
            _svc.OpenMeetIds(_bot.Id), _svc.BotContestEntries(), _svc.MusicStopped);
        _errand = _given ?? FurconBotRules.ErrandFor(ctx);
        _given = null;
        if (_errand.Key.Length > 0) _done.Add(_errand.Key);
        _startedAt = now;
        _lookAt = double.PositiveInfinity;
        _arrivedAt = double.NaN;
        _stage = 0;
        _dest = null;
        _meetId = 0;
        _cheerTurn = -1;
        GD.Print($"[furcon] bot {_bot.Profile.Name}: {_errand.Kind} at {(_errand.Place.Length > 0 ? _errand.Place : "a meet")}");
    }

    private void EndErrand()
    {
        var body = _bot.Body;
        if (!GodotObject.IsInstanceValid(body)) return;
        if (body.Sitting) body.StandUpFromSeat();
        if (body.DanceId != 0) body.DanceId = 0;
        if (_seatKey != null) { _svc.ReleaseSeat(_seatKey); _seatKey = null; }
        _seat = null;
    }

    private double Run(Bot bot, double now, PhysicsDirectSpaceState3D space)
    {
        switch (_errand.Kind)
        {
            case BotErrandKind.Stroll: return Stand(bot, now, space, _errand.Place, 5f, _errand.Index == 1);
            case BotErrandKind.Rest when _errand.Place is FurconPlace.Conference or FurconPlace.HostelConference: return Sit(bot, now, space, RoomType.Conference, false, _ => false);
            case BotErrandKind.Rest: return Stand(bot, now, space, _errand.Place, 3.5f, false);
            case BotErrandKind.Dance: return Dance(bot, now, space);
            case BotErrandKind.Drink: return Drink(bot, now, space);
            case BotErrandKind.Song: return AskSong(bot, now, space);
            case BotErrandKind.Browse: return Browse(bot, now, space);
            case BotErrandKind.Meet: return Meet(bot, now, space);
            case BotErrandKind.Lounge: return Sit(bot, now, space, RoomType.FurLounge, true, e => _svc.HeatOf(bot.Id) < 0.08f);
            case BotErrandKind.Meal: return Meal(bot, now, space);
            case BotErrandKind.Campfire: return Campfire(bot, now, space);
            case BotErrandKind.Audience: return Audience(bot, now, space, false);
            case BotErrandKind.Contest: return Contest(bot, now, space);
            case BotErrandKind.Walk: return Walk(bot, now, space);
            default: return 1;
        }
    }

    // ---- where to ------------------------------------------------------------------------------------

    /// <summary>One place to walk to: in a building of the convention (through its door, to a point of the plan) or on the open ground.</summary>
    private sealed class Dest
    {
        public string Id = "";
        public BuildingType Building;
        public Func<InteriorLayout, (int Floor, float X, float Z)?>? Plan;
        public Func<Bot, Vector3?> World = _ => null;
        public float Arrive = 1.2f;
        public Vector3? Cached;
    }

    private static BuildingType BuildingOf(string place) =>
        Array.IndexOf(FurconPlace.InHotel, place) >= 0 ? BuildingType.ConHotel : Array.IndexOf(FurconPlace.InHostel, place) >= 0 ? BuildingType.ConHostel : BuildingType.None;

    /// <summary>The rooms are reached through the building's door when the server has an interior manager and the room is a real one (not a check's synthetic plan).</summary>
    private static bool DoorsMode() => FurconBots.Synthetic == null && FurconInteriors.Override == null && InteriorManager.Instance != null;

    /// <summary>A spot of a place on the open ground (world), with this bot's own offset round it.</summary>
    private Vector3? GroundSpot(Bot bot, string place, float spread, int salt = 0)
    {
        if (_svc.PlaceOf(place) is not { } spot || bot.Body.Origin is not { } origin) return null;
        var at = origin.ToWorld(spot.At);
        var (dx, dz) = Offset(spread, salt);
        return new Vector3(at.X + dx, at.Y, at.Z + dz);
    }

    private (float, float) Offset(float spread, int salt) => Offset(_n, _round, spread, salt);

    private static (float, float) Offset(int n, int round, float spread, int salt)
    {
        var r = new Random(n * 104729 + round * 31 + salt);
        double a = r.NextDouble() * Math.Tau, d = spread * Math.Sqrt(r.NextDouble());
        return ((float)(Math.Cos(a) * d), (float)(Math.Sin(a) * d));
    }

    /// <summary>
    /// The plan point of a place with an offset that stays in the place's room and off its furniture (the place's own point when no offset fits). The bots' way goes to the
    /// walkable point nearest to it: from a spot on the reception desk that was across the wall, in the washroom (#2342).
    /// </summary>
    private (int Floor, float X, float Z)? PlanSpot(InteriorLayout l, string place, float spread, int salt = 0) => PlanSpot(l, place, _n, _round, spread, salt);

    internal static (int Floor, float X, float Z)? PlanSpot(InteriorLayout l, string place, int n, int round, float spread, int salt = 0)
    {
        foreach (var spot in ConPlaces.Of(l))
        {
            if (spot.Place != place) continue;
            var s = ConPlaces.FrontOf(l, spot);   // a stall's customer side
            var floor = l.Floors[s.Floor];
            int room = InteriorNav.RoomAt(floor, new Vector2(s.X, s.Z));
            for (int k = 0; k < 24 && spread > 0.01f; k++)
            {
                var (dx, dz) = Offset(n, round, spread, salt + k * 17);
                float x = s.X + dx, z = s.Z + dz;
                if (room >= 0 && InteriorNav.RoomAt(floor, new Vector2(x, z)) == room && OffWalls(floor.Rooms[room], x, z) && !Furnished(l, s.Floor, x, z)) return (s.Floor, x, z);
            }
            return (s.Floor, s.X, s.Z);
        }
        return null;
    }

    /// <summary>A body's width inside the room on every side.</summary>
    private static bool OffWalls(RoomPlan r, float x, float z)
    {
        const float b = Player.FootPlayer.BodyRadius + 0.1f;
        return r.Holds(x - b, z - b) && r.Holds(x + b, z - b) && r.Holds(x - b, z + b) && r.Holds(x + b, z + b);
    }

    /// <summary>Whether a piece too high to stand on takes the point, or the body's width round it.</summary>
    private static bool Furnished(InteriorLayout l, int floor, float x, float z)
    {
        foreach (var p in l.Furniture)
        {
            if (p.Floor != floor || p.Lift + p.H < 0.15f || p.Lift > 1.9f) continue;
            float hw = (p.Turns % 2 == 0 ? p.W : p.D) / 2 + Player.FootPlayer.BodyRadius, hd = (p.Turns % 2 == 0 ? p.D : p.W) / 2 + Player.FootPlayer.BodyRadius;
            if (Math.Abs(x - p.X) < hw && Math.Abs(z - p.Z) < hd) return true;
        }
        return false;
    }

    private Dest PlaceDest(string place, float spread, int salt = 0) => new()
    {
        Id = $"{place}|{spread}|{salt}|{_round}",
        Building = BuildingOf(place),
        Plan = l => PlanSpot(l, place, spread, salt),
        World = b => BuildingOf(place) != BuildingType.None && Frame(b) is { } f && PlanSpot(f.Layout, place, spread, salt) is { } p ? f.World(p.Floor, p.X, p.Z) : GroundSpot(b, place, spread, salt),
        Arrive = place == FurconPlace.Village ? 14f : 1.2f,   // the shop's point can lie inside a building: near it will do
    };

    /// <summary>Walks toward <paramref name="d"/> as far as it can this thought. True once there.</summary>
    private bool Travel(Bot bot, Dest d, double now, PhysicsDirectSpaceState3D space)
    {
        if (_dest?.Id != d.Id) { _dest = d; _stageAt = now; }
        if (d.Building != BuildingType.None && DoorsMode())
        {
            var im = InteriorManager.Instance!;
            // in another building (or out of the one it holds): leave it first
            if (_visit != null && _visit.Active && _visitType != d.Building)
            {
                if (!LeaveVisit(bot, now, space)) return false;
            }
            if (_visit == null || _visit.Finished)
            {
                if (now < _reenterAt) { BotSkills.MoveTo(bot, _offDoor, run: false, 2f, space, now); return false; }
                _visit = new BotVisit(_rng, _tried, (m, body) => PickDoor(m, body, d.Building, _tried)) { Goal = d.Plan };
                _visitType = d.Building;
                _visitDest = d.Id;
            }
            else if (_visitDest != d.Id)
            {
                _visit.Retarget(d.Plan!, now);
                _visitDest = d.Id;
            }
            if (_visit.Think(bot, now, space))
            {
                // over: it gave up (no door, a locked one, a stuck walk), or it is out again
                string? door = _visit.Door;
                bool was = _visit.Entered;
                VisitOver(bot, now);
                // a door it never got to is left alone for a while, by the next errands too, and another one tried in this errand (#2342: the nearest
                // side door, over a bank it cannot climb, was picked by every errand and no bot ever got in)
                if (!was && door != null) _badDoors[door] = now + BadDoorSeconds;
                else _arrivedAt = now - 1e6;   // this errand is done with
                return false;
            }
            return _visit.Arrived;
        }
        // open ground, or the check's synthetic plan standing on it
        if (_visit is { Active: true } && !LeaveVisit(bot, now, space)) return false;
        d.Cached ??= d.World(bot);
        if (d.Cached is not { } w) return false;
        return BotSkills.MoveTo(bot, w, run: false, d.Arrive, space, now);
    }

    private bool LeaveVisit(Bot bot, double now, PhysicsDirectSpaceState3D space)
    {
        if (_visit == null) return true;
        _visit.Leave(now);
        if (!_visit.Think(bot, now, space)) return false;
        VisitOver(bot, now);
        return true;
    }

    /// <summary>A visit ended: from its door to a spot off it, and no door for a while.</summary>
    private void VisitOver(Bot bot, double now)
    {
        if (_visit is { Entered: true, Door: { } door } && !bot.Body.Indoors && InteriorManager.Instance?.BotDoor(bot.Body, door) is { } link)
        {
            _reenterAt = now + 15 + _rng.NextDouble() * 15;
            _offDoor = link.Outside * new Vector3((float)(_rng.NextDouble() - 0.5) * 12f, 0, 6f + (float)_rng.NextDouble() * 5f);
        }
        _visit = null;
    }

    private static (string Door, Vector3 At, Vector3 Out)? PickDoor(InteriorManager im, FootPlayer body, BuildingType type, HashSet<string> tried)
    {
        (string, Vector3, Vector3)? best = null;
        float bestD = float.MaxValue;
        foreach (var d in im.BotDoorsNear(body, 260f))
        {
            if (tried.Contains(d.Door) || im.BotDoorType(d.Door) != type) continue;
            float dist = body.GlobalPosition.DistanceTo(d.At);
            if (dist < bestD) (best, bestD) = ((d.Door, d.At, d.Outward), dist);
        }
        return best;
    }

    private void Arrived(double now)
    {
        if (double.IsNaN(_arrivedAt)) { _arrivedAt = now; _stage = Math.Max(_stage, 1); }
    }

    private bool GaveUp(double now) => !double.IsNaN(_arrivedAt) && _arrivedAt < now - 1e5;

    // ---- the frame of a room it is in ------------------------------------------------------------------

    private sealed class RoomFrame(InteriorLayout layout, Transform3D? placement, float refX, float refZ, float feetY)
    {
        public InteriorLayout Layout => layout;
        public Vector3 World(int floor, float x, float z) => placement is { } p ? p * new Vector3(x, layout.FloorY(floor), z) : new Vector3(x - refX, feetY, z - refZ);
        public int Floor(Vector3 w) => placement is { } p ? InteriorManager.FloorAt(layout, (p.AffineInverse() * w).Y) : layout.Below;
        public Vector2 Plan(Vector3 w)
        {
            if (placement is { } p) { var l = p.AffineInverse() * w; return new Vector2(l.X, l.Z); }
            return new Vector2(w.X + refX, w.Z + refZ);
        }
        public Vector3 Dir(Vector2 d) => placement is { } p ? p.Basis * new Vector3(d.X, 0, d.Y) : new Vector3(d.X, 0, d.Y);
    }

    private RoomFrame? Frame(Bot bot)
    {
        if (FurconBots.Synthetic is { } s) return new RoomFrame(s.Layout, null, s.RefX, s.RefZ, bot.Body.GlobalPosition.Y);
        if (InteriorManager.Instance?.BotInterior(bot.Body) is var (layout, placement) && InteriorGenerator.IsCon(layout.Type)) return new RoomFrame(layout, placement, 0, 0, 0);
        return null;
    }

    private static float YawOf(Vector3 dir) => Mathf.Atan2(-dir.X, -dir.Z);

    // ---- standing about ------------------------------------------------------------------------------------

    private double Stand(Bot bot, double now, PhysicsDirectSpaceState3D space, string place, float spread, bool pose)
    {
        if (double.IsNaN(_arrivedAt))
        {
            if (!Travel(bot, PlaceDest(place, spread), now, space)) return GaveUp(now) ? 0.2 : 0.25;
            Arrived(now);
        }
        // a group faces its middle, now and then a wave (a pose for the photo)
        FaceGroup(bot, place);
        if (pose && now >= _nextEmote)
        {
            bot.Body.DanceId = FootPlayer.EmoteDanceBase + FurconBotRules.PoseEmotes[_rng.Next(FurconBotRules.PoseEmotes.Length)];
            _emoteOff = now + 3.5;
            _nextEmote = now + 8 + _rng.NextDouble() * 6;
        }
        else if (bot.Body.DanceId != 0 && now >= _emoteOff) bot.Body.DanceId = 0;   // a wave lasts a few seconds
        return 0.8;
    }

    private void FaceGroup(Bot bot, string place)
    {
        if (DoorsMode() && FurconPlace.Indoor(place)) { bot.Intent.FaceYaw = (float)(_rng.NextDouble() * Math.Tau); return; }
        if (_svc.PlaceOf(place) is { } spot && bot.Body.Origin is { } origin)
        {
            var mid = origin.ToWorld(spot.At);
            var to = mid - bot.Body.GlobalPosition;
            to.Y = 0;
            if (to.LengthSquared() > 0.5f) bot.Intent.FaceYaw = YawOf(to);
        }
    }

    // ---- the dance floor -----------------------------------------------------------------------------------

    /// <summary>This bot's spot on the ballroom's dance floor, or one about the room when its plan has none.</summary>
    private (int Floor, float X, float Z)? DancePoint(InteriorLayout l)
    {
        if (ConPlaces.DanceFloorOf(l) is not { } p) return PlanSpot(l, FurconPlace.Ballroom, 7f);
        var (x, z) = FurconBotRules.DanceSpot(_n, p.X, p.Z, p.W, p.D, p.Turns);
        return (p.Floor, x, z);
    }

    /// <summary>The plan point a dancer faces: the stage's middle, else the dance floor's, else none.</summary>
    private static (float X, float Z)? DanceFacing(InteriorLayout l)
    {
        if (ConPlaces.StageOf(l) is { } st) return st.Geo.ToPlan(0, 0);
        if (ConPlaces.DanceFloorOf(l) is { } p) return (p.X, p.Z);
        return null;
    }

    private Dest DanceDest() => new()
    {
        Id = $"dance|{_round}",
        Building = BuildingType.ConHotel,
        Plan = DancePoint,
        World = b => Frame(b) is { } f && DancePoint(f.Layout) is { } p ? f.World(p.Floor, p.X, p.Z) : GroundSpot(b, FurconPlace.Ballroom, 7f),
        Arrive = FurconBotRules.DanceArrive,
    };

    private double Dance(Bot bot, double now, PhysicsDirectSpaceState3D space)
    {
        if (!PartyRules.PartyOn(_svc.State.Now)) return EndNow(now);   // the party is over: it finds something else to do
        if (double.IsNaN(_arrivedAt))
        {
            if (!Travel(bot, DanceDest(), now, space)) return GaveUp(now) ? 0.2 : 0.25;
            Arrived(now);
            _nextEmote = 0;
        }
        // a dancer faces the stage, where the lights and the music are (the floor's middle in a plan without one), not the way it walked in (playtest of 18 Dec 2026)
        if (Frame(bot) is { } fr && DanceFacing(fr.Layout) is var (tx, tz))
        {
            var to = fr.Dir(new Vector2(tx, tz) - fr.Plan(bot.Body.GlobalPosition));
            if (to.LengthSquared() > 0.25f) bot.Intent.FaceYaw = YawOf(to) + FurconBotRules.DanceTurn(_n);
        }
        // it dances to a song and to nothing else (playtest of 22 Dec 2026, note 6): in a silent room it stands and waits
        if (_svc.SongId < 0)
        {
            if (bot.Body.DanceId != 0) bot.Body.DanceId = 0;
            _nextEmote = now + _rng.NextDouble() * 2;
            return 0.5;
        }
        if (now >= _nextEmote)
        {
            int pick = FurconBotRules.DanceEmotes[(_n + _round + (int)(now / 20)) % FurconBotRules.DanceEmotes.Length];
            bot.Body.DanceId = FootPlayer.EmoteDanceBase + pick;
            _nextEmote = now + 14 + _rng.NextDouble() * 12;
        }
        return 1;
    }

    // ---- a song from the DJ ---------------------------------------------------------------------------------

    private Dest BoothDest() => new()
    {
        Id = $"dj|{_round}",
        Building = BuildingType.ConHotel,
        Plan = ConPlaces.BoothFront,
        World = b => Frame(b) is { } f && ConPlaces.BoothFront(f.Layout) is { } p ? f.World(p.Floor, p.X, p.Z) : GroundSpot(b, FurconPlace.Ballroom, 2f),
        Arrive = 0.8f,
    };

    private double _songAt;

    /// <summary>Asks for a song as a visitor does: the DJ's yes to try, the paws, the taps sent when the song is through.</summary>
    private double AskSong(Bot bot, double now, PhysicsDirectSpaceState3D space)
    {
        if (double.IsNaN(_arrivedAt))
        {
            if (!Travel(bot, BoothDest(), now, space)) return GaveUp(now) ? 0.2 : 0.25;
            Arrived(now);
        }
        if (_stage == 1 && _svc.MusicStopped) _stage = 3;   // an admin turned the music off on its way here: nothing to ask
        else if (_stage == 1)
        {
            string? why = _svc.ServeSongAsk(bot.Id, _svc.BotSong(_n));
            GD.Print($"[furcon] bot {bot.Profile.Name} asks the DJ for a song: {why ?? "may play"}");
            _songAt = now;
            _stage = why == null ? 2 : 3;
        }
        else if (_stage == 2 && (_svc.AuditionOf(bot.Id) is not { } song || now - _songAt > song.Seconds + SongRules.Handover + 0.5))
        {
            if (_svc.AuditionOf(bot.Id) is { } done && _svc.ServeSongTaps(bot.Id, Fasnacht.GuggenWire.Encode(SongRules.BotTaps(done, _rng)))) _svc.Acted("song");
            _stage = 3;
        }
        return 1;
    }

    // ---- the bar, the stalls, a meet ----------------------------------------------------------------------

    private double Drink(Bot bot, double now, PhysicsDirectSpaceState3D space)
    {
        if (double.IsNaN(_arrivedAt))
        {
            if (!Travel(bot, PlaceDest(FurconPlace.Bar, 0.2f), now, space)) return GaveUp(now) ? 0.2 : 0.25;
            Arrived(now);
        }
        if (_stage == 1)
        {
            string? why = _svc.ServeDrink(bot.Id, _errand.Index);
            GD.Print($"[furcon] bot {bot.Profile.Name} orders drink {_errand.Index}: {why ?? "served"}");
            if (why == null) _svc.Acted("drink");
            _stage = 2;
        }
        return 1;
    }

    private double Browse(Bot bot, double now, PhysicsDirectSpaceState3D space)
    {
        if (double.IsNaN(_arrivedAt))
        {
            if (!Travel(bot, PlaceDest(_errand.Place, 0.4f), now, space)) return GaveUp(now) ? 0.2 : 0.25;
            Arrived(now);
        }
        if (_stage == 1)
        {
            bool ok = _svc.ServeBrowse(bot.Id, _errand.Index);
            GD.Print($"[furcon] bot {bot.Profile.Name} browses stall {_errand.Index + 1}: {(ok ? "looking" : "not there")}");
            if (ok) _svc.Acted("browse");
            _stage = 2;
        }
        // it looks at the desk, not about the room
        if (Frame(bot) is { } f)
            foreach (var s in ConPlaces.Of(f.Layout))
                if (s.Place == _errand.Place) bot.Intent.FaceYaw = YawOf(f.Dir(new Vector2(s.X, s.Z) - f.Plan(bot.Body.GlobalPosition)));
        return 1;
    }

    private double Meet(Bot bot, double now, PhysicsDirectSpaceState3D space)
    {
        if (_meetId == 0)
        {
            int id = _errand.Index;
            string? why = _svc.ServeJoinMeet(bot.Id, id);
            GD.Print($"[furcon] bot {bot.Profile.Name} joins meet #{id}: {why ?? "joined"}");
            if (why != null) { _arrivedAt = now - 1e6; return 0.5; }
            _svc.Acted("meet");
            _meetId = id;
        }
        var meet = _svc.Board.Find((int)_meetId);
        if (meet == null) { _arrivedAt = now - 1e6; return 0.5; }
        string place = MeetRules.Places[meet.Place];
        if (place == FurconPlace.Pool) place = FurconPlace.Terrace;   // never the pool
        return Stand(bot, now, space, place, 3f, false);
    }

    // ---- sitting: the lounges, the dining hall's tables, the campfire -------------------------------------------

    private readonly record struct Seat(string Key, int Floor, Vector2 Hip, float Height, Vector2 Face, Vector2 Approach, bool NearFan);

    /// <summary>The seats of the room it stands in, on its own floor.</summary>
    private List<Seat> SeatsNear(RoomFrame f, Vector3 world, RoomType roomType)
    {
        var l = f.Layout;
        var list = new List<Seat>();
        var at = f.Plan(world);
        int fl = f.Floor(world);
        if (fl >= 0 && fl < l.Floors.Count)
        {
            var floor = l.Floors[fl];
            int ri = InteriorNav.RoomAt(floor, at);
            if (ri < 0 || floor.Rooms[ri].Type != roomType) return list;
            var room = floor.Rooms[ri];
            var fans = ConPlaces.Fans(l).Where(p => p.Floor == fl).ToList();
            for (int i = 0; i < l.Furniture.Count; i++)
            {
                var p = l.Furniture[i];
                if (p.Floor != fl || !room.Holds(p.X, p.Z)) continue;
                float a = p.Turns * MathF.PI / 2, c = MathF.Cos(a), sn = MathF.Sin(a);
                int k = 0;
                foreach (var s in ChairSeats.Of(p))
                {
                    var hip = new Vector2(p.X + s.X * c + s.Z * sn, p.Z - s.X * sn + s.Z * c);
                    var face = new Vector2(s.Fx * c + s.Fz * sn, -s.Fx * sn + s.Fz * c);
                    if (face.LengthSquared() < 1e-4f) face = new Vector2(0, 1);
                    face = face.Normalized();
                    // a settee, sofa or bench is reached from its front; a chair at a table from behind
                    bool fromFront = p.Type is FurnitureType.Sofa or FurnitureType.Bench or FurnitureType.Settee or FurnitureType.Pew or FurnitureType.FrontPew or FurnitureType.Armchair;
                    var approach = fromFront ? hip + face * 0.85f : hip - face * 0.75f;
                    bool nearFan = fans.Any(q => new Vector2(q.X - hip.X, q.Z - hip.Y).LengthSquared() <= 4.5f * 4.5f);
                    list.Add(new Seat($"{l.Key}|{i}|{k++}", fl, hip, s.Y, face, approach, nearFan));
                }
            }
        }
        return list;
    }

    private double Sit(Bot bot, double now, PhysicsDirectSpaceState3D space, RoomType roomType, bool preferFan, Func<BotErrand, bool> done)
    {
        var body = bot.Body;
        if (body.Sitting)
        {
            Arrived(now);
            return done(_errand) && now - _arrivedAt > 15 ? EndNow(now) : 1.5;
        }
        // 1. to the room
        if (_seat == null)
        {
            if (!Travel(bot, PlaceDest(_errand.Place, 2.5f), now, space)) return GaveUp(now) ? 0.2 : 0.25;
            if (Frame(bot) is not { } frame) { Arrived(now); return Fallback(bot, now, space, 1); }   // no plan to read seats from: it stands about
            var seats = SeatsNear(frame, body.GlobalPosition, roomType)
                .Where(s => !_svc.SeatTaken(s.Key)).OrderBy(s => preferFan && s.NearFan ? 0 : 1)
                .ThenBy(s => (s.Hip - frame.Plan(body.GlobalPosition)).LengthSquared()).ToList();
            if (seats.Count == 0) { Arrived(now); return Fallback(bot, now, space, 1); }
            // a hot suit wants a fan's seat, else the nearest free one
            var pick = seats[0];
            if (!_svc.ClaimSeat(pick.Key)) return 0.25;
            (_seat, _seatKey) = (pick, pick.Key);
            _stageAt = now;
            _dest = null;
        }
        // 2. to the seat, then down on it
        var f = Frame(bot);
        if (f == null) { ReleaseSeatNow(); return 0.5; }
        var seat = _seat!.Value;
        var dest = new Dest
        {
            Id = "seat|" + seat.Key,
            Building = BuildingOf(_errand.Place),
            Plan = l => (seat.Floor, seat.Approach.X, seat.Approach.Y),
            World = b => f.World(seat.Floor, seat.Approach.X, seat.Approach.Y),
            Arrive = 0.5f,
        };
        var me = f.Plan(body.GlobalPosition);
        if ((me - seat.Hip).Length() <= 1.15f || Travel(bot, dest, now, space))
        {
            var feet = body.GlobalPosition;
            var hip = f.World(seat.Floor, seat.Hip.X, seat.Hip.Y);
            hip.Y = feet.Y + seat.Height;
            hip = new Vector3(hip.X, hip.Y, hip.Z);
            var dir = f.Dir(seat.Face);
            body.SitOnSpot(new FootPlayer.SitSpot(hip, seat.Height, YawOf(dir), feet + Vector3.Up * 0.05f));
            bot.Intent = BotIntent.Stand;
            Arrived(now);
            return 1;
        }
        if (now - _stageAt > 40) { ReleaseSeatNow(); _dest = null; return 0.5; }   // no way to it: another seat
        return 0.25;
    }

    private void ReleaseSeatNow()
    {
        if (_seatKey != null) _svc.ReleaseSeat(_seatKey);
        _seatKey = null;
        _seat = null;
    }

    private double EndNow(double now)
    {
        _arrivedAt = now - 1e6;
        return 0.3;
    }

    /// <summary>No seat to take: it stands in the room (a lounge with no free seat, a plan not read yet).</summary>
    private double Fallback(Bot bot, double now, PhysicsDirectSpaceState3D space, double wait) => wait;

    private double Meal(Bot bot, double now, PhysicsDirectSpaceState3D space)
    {
        var body = bot.Body;
        double wait = Sit(bot, now, space, RoomType.ConDining, false, _ => false);
        if (body.Sitting && _stage < 2 && now - _arrivedAt >= FurconService.SitForMeal + 1)
        {
            string? why = _svc.Eat(bot.Id);
            GD.Print($"[furcon] bot {bot.Profile.Name} eats: {why ?? "the meal of the window"}");
            if (why == null) _svc.Acted("eat");
            _lastAte = now;
            _stage = 2;
        }
        return wait;
    }

    private double Campfire(Bot bot, double now, PhysicsDirectSpaceState3D space)
    {
        var body = bot.Body;
        if (body.Sitting) { Arrived(now); return 1.5; }
        if (_svc.PlaceOf(FurconPlace.Campfire) is not { } fire || body.Origin is not { } origin) return Stand(bot, now, space, FurconPlace.Campfire, 3f, false);
        // the four log seats round the fire, the others stand at the ring
        if (_seat == null)
        {
            for (int k = 0; k < 4 && _seat == null; k++)
            {
                string key = $"fire|{(_n + k) % 4}";
                if (!_svc.ClaimSeat(key)) continue;
                double a = Math.PI / 4 + ((_n + k) % 4) * Math.PI / 2;
                var (e, n) = TerraceLayout.ToOffset(TerraceLayout.FireX + TerraceLayout.SeatRadius * Math.Cos(a), TerraceLayout.FireY + TerraceLayout.SeatRadius * Math.Sin(a));
                var (e0, n0) = TerraceLayout.ToOffset(TerraceLayout.FireX, TerraceLayout.FireY);
                var at = origin.ToWorld(fire.At.Moved(e - e0, n - n0));
                var mid = origin.ToWorld(fire.At);
                _seat = new Seat(key, 0, new Vector2(at.X, at.Z), 0.45f, new Vector2(mid.X - at.X, mid.Z - at.Z).Normalized(), new Vector2(at.X, at.Z), false);
                _seatKey = key;
            }
            if (_seat == null) return Stand(bot, now, space, FurconPlace.Campfire, 3.5f, false);
        }
        var seat = _seat!.Value;
        var dest = new Dest { Id = "log|" + seat.Key, Arrive = 0.7f, World = b => new Vector3(seat.Hip.X, b.Body.GlobalPosition.Y, seat.Hip.Y) };
        if (!Travel(bot, dest, now, space)) { if (now - _stageAt > 60) ReleaseSeatNow(); return 0.25; }
        var feet = body.GlobalPosition;
        var dir = new Vector3(seat.Face.X, 0, seat.Face.Y);
        body.SitOnSpot(new FootPlayer.SitSpot(new Vector3(seat.Hip.X, feet.Y + seat.Height, seat.Hip.Y), seat.Height, YawOf(dir), feet + Vector3.Up * 0.05f));
        Arrived(now);
        return 1;
    }

    // ---- the stage: the audience and the contest -------------------------------------------------------------

    private double Audience(Bot bot, double now, PhysicsDirectSpaceState3D space, bool entrant)
    {
        if (double.IsNaN(_arrivedAt))
        {
            var dest = new Dest
            {
                Id = $"audience|{_round}",
                Building = BuildingType.ConHotel,
                Plan = l => AudiencePoint(l),
                World = b => Frame(b) is { } f && AudiencePoint(f.Layout) is { } p ? f.World(p.Floor, p.X, p.Z) : GroundSpot(b, FurconPlace.Stage, 5f, 3),
            };
            if (!Travel(bot, dest, now, space)) return GaveUp(now) ? 0.2 : 0.25;
            Arrived(now);
        }
        if (Frame(bot) is { } fr && ConPlaces.StageOf(fr.Layout) is { } st)
        {
            var (cx, cz) = st.Geo.ToPlan(0, 0);
            var to = fr.Dir(new Vector2(cx, cz) - fr.Plan(bot.Body.GlobalPosition));
            if (to.LengthSquared() > 0.25f) bot.Intent.FaceYaw = YawOf(to);
        }
        // the contest: a seeded liking decides whom it cheers, a few seconds into the turn
        var run = _svc.ContestNow;
        if (run is { Phase: ContestPhase.Turn, Current: { } dancer } && dancer.Peer != bot.Id)
        {
            if (_cheerTurn != run.Turn)
            {
                _cheerTurn = run.Turn;
                _cheerAt = FurconBotRules.Likes(_n, run.Turn) ? FurconService.SharedNow() + 3 + _rng.NextDouble() * 20 : double.NaN;
            }
            if (!double.IsNaN(_cheerAt) && FurconService.SharedNow() >= _cheerAt && run.Cheering(FurconService.SharedNow()))
            {
                _cheerAt = double.NaN;
                string? why = _svc.ServeContestCheer(bot.Id);
                GD.Print($"[furcon] bot {bot.Profile.Name} cheers: {why ?? "counted"}");
                if (why == null) _svc.Acted("cheer");
                if (why == null) { bot.Body.DanceId = FootPlayer.EmoteDanceBase + 1; _nextEmote = now + 3; }
            }
        }
        if (bot.Body.DanceId != 0 && now >= _nextEmote && !entrant && !bot.Body.Sitting) bot.Body.DanceId = 0;
        return 0.8;
    }

    /// <summary>A place on the floor before the stage, in front of the apron, in the ballroom.</summary>
    private (int Floor, float X, float Z)? AudiencePoint(InteriorLayout l)
    {
        if (ConPlaces.StageOf(l) is not { } st) return PlanSpot(l, FurconPlace.Ballroom, 5f, 5);
        var floor = l.Floors[st.Floor];
        int room = floor.Rooms.IndexOf(st.Room);
        for (int k = 0; k < 10; k++)
        {
            var r = new Random(_n * 31 + k * 7 + _round);
            float lx = (float)((r.NextDouble() - 0.5) * Math.Min(st.Geo.Across + 6, st.Room.Width - 1));
            float lz = st.Geo.Depth / 2 + StageGeo.Apron + 0.8f + (float)(r.NextDouble() * 4.5);
            var (x, z) = st.Geo.ToPlan(lx, lz);
            if (room >= 0 && InteriorNav.RoomAt(floor, new Vector2(x, z)) == room && floor.Rooms[room].Holds(x, z)) return (st.Floor, x, z);
        }
        return PlanSpot(l, FurconPlace.Ballroom, 5f, 5);
    }

    private double Contest(Bot bot, double now, PhysicsDirectSpaceState3D space)
    {
        var body = bot.Body;
        var run = _svc.ContestNow;
        long me = bot.Id;
        // 0: to the stage and onto the list
        if (_stage == 0)
        {
            if (!Travel(bot, PlaceDest(FurconPlace.Stage, 2.2f), now, space)) return GaveUp(now) ? 0.2 : 0.25;
            string? why = _svc.ServeContestSignUp(me);
            GD.Print($"[furcon] bot {bot.Profile.Name} signs up for the contest: {why ?? "on the list"}");
            if (why == null) _svc.Acted("signup");
            Arrived(now);
            _stage = why == null ? 2 : 4;   // refused (the list is full for bots, no contest on): it watches
            return 0.5;
        }
        // 2: waiting for its turn, 3: dancing, 4: watching the rest
        bool myTurn = run is { Phase: ContestPhase.Turn, Current: { } c } && c.Peer == me && run.Cheering(FurconService.SharedNow());
        if (_stage == 2 || _stage == 3)
        {
            if (myTurn)
            {
                _stage = 3;
                if (now >= _nextEmote && _svc.SongId >= 0)
                {
                    // three different moves a turn (the style's variety), always on the stage's apron
                    int pick = FurconBotRules.DanceEmotes[(_n + (int)(now / 12)) % FurconBotRules.DanceEmotes.Length];
                    body.DanceId = FootPlayer.EmoteDanceBase + pick;
                    _nextEmote = now + 11;
                }
                return 0.5;
            }
            if (_stage == 3) { body.DanceId = 0; _stage = 4; return 0.5; }
            if (run == null || run.Phase == ContestPhase.Closed || !run.Contestants.Exists(x => x.Peer == me)) { _stage = 4; return 0.5; }
            if (run.Phase == ContestPhase.Results) { _stage = 4; return 0.5; }
            return Audience(bot, now, space, true);
        }
        // 4: the audience until the round is over
        if (run == null || run.Phase is ContestPhase.Closed or ContestPhase.Results) return EndNow(now);
        return Audience(bot, now, space, false);
    }

    // ---- the group walk ---------------------------------------------------------------------------------------------

    private double Walk(Bot bot, double now, PhysicsDirectSpaceState3D space)
    {
        var run = _svc.WalkRunNow;
        if (run == null || run.Done || _svc.Site is not { } site || bot.Body.Origin is not { } origin) return EndNow(now);
        double along = run.Along;
        // before it sets off: at the start; on the walk: a few metres behind the lead, in a loose column
        double slot = 2.5 + _n % 7 * 1.6;
        double at = Math.Max(0, along - slot);
        var (e, n) = run.Path.At(at);
        var target = origin.ToWorld(site.Pos.Moved(e, n));
        var lead = run.Path.At(along);
        var (me, mn, _) = site.Pos.OffsetTo(bot.Body.Global);
        double toLead = Math.Sqrt((lead.East - me) * (lead.East - me) + (lead.North - mn) * (lead.North - mn));
        if (_stage == 0 && toLead <= WalkRules.JoinReach - 2)
        {
            string? why = _svc.ServeJoinWalk(bot.Id);
            GD.Print($"[furcon] bot {bot.Profile.Name} joins the walk: {why ?? "on the walk"}");
            if (why == null) { _stage = 2; Arrived(now); _svc.Acted("walk"); }
        }
        // a long way behind: it hurries
        bool far = toLead > 9;
        bool stopped = !run.Started || run.AtStop >= 0 || run.Waiting;
        if (BotSkills.MoveTo(bot, target, run: far && !stopped, stopped ? 2.2f : 1.2f, space, now))
        {
            // standing at a stop or the start: a group, facing the lead
            var lw = origin.ToWorld(site.Pos.Moved(lead.East, lead.North)) - bot.Body.GlobalPosition;
            lw.Y = 0;
            if (lw.LengthSquared() > 1f) bot.Intent.FaceYaw = YawOf(lw);
            return 0.8;
        }
        return 0.25;
    }
}
