using System.Threading.Tasks;
using Godot;
using UnitSport.Player;
using UnitSport.Terrain.Format;
using UnitSport.Vehicles;

namespace UnitSport.Bots;

/// <summary>A bot's drive under way (<see cref="BotDriving"/>): the route being planned, the pilot, where to.</summary>
public sealed class BotDrive
{
    public Task<RaceRoute?>? Planning;
    public AutoPilot? Pilot;
    public Vector3 Goal;
    /// <summary>The route's point nearest <see cref="Goal"/> (its index): where it stops when the goal is off the road.</summary>
    public int Nearest;
    /// <summary>How far along the route it is: the index of the point it is nearest.</summary>
    public int At;
    /// <summary>Why it stopped driving, for the log.</summary>
    public string Why = "";
    /// <summary>Braking to get out: the pilot's <c>Finished</c>, then out once slow.</summary>
    public bool Stopping;
    /// <summary>Since when it has made no headway (a car on its nose, in a hedge): it gets out and walks.</summary>
    public double StillSince;
    /// <summary>
    /// A drive straight across open ground (<see cref="BotDriving.Across"/>, #1976: the Moon has no roads): the point it
    /// steers for, in the body's frame, set again every thought (the world is re-anchored now and then); null on a road.
    /// </summary>
    public Vector3? Direct;
    /// <summary>The top speed of a drive across, m/s.</summary>
    public float DirectSpeed = 4f;
    /// <summary>A drive across's nearest yet to its point, and when: no nearer in 20 s and it gives up (circling it).</summary>
    public float DirectBest = float.MaxValue;
    public double DirectBestAt;
    /// <summary>
    /// A drive across caught on something it cannot see (a boulder round a fresh crater, a jamb): backing out, the wheel
    /// turned, until this clock; the side alternates each time.
    /// </summary>
    public double UnstickUntil;
    public float UnstickSteer = 1f;
    public Vector3 HeadwayFrom;
    public double HeadwayAt;
    /// <summary>The traffic whose junction rules it drives under, and its guest there (#2248, <see cref="BotJunctions"/>); null none.</summary>
    public World.Traffic? Rules;
    public World.Traffic.Guest? Guest;
    /// <summary>When its route ahead was last written to its guest.</summary>
    public double AheadAt = double.NegativeInfinity;
}

/// <summary>
/// Driving (#837 phase 3), a skill every mode's brain can use: spot a parked car or bike in sight, walk to
/// it, get in through the server's claim (<see cref="VehicleManager.ServerClaim"/>, the checks a player's
/// request has), plan a road route there off the main thread (<see cref="RaceRoute.BuildAsync"/>, minor roads
/// and up, no stairs or tunnels), drive it with the race NPCs' pilot (<see cref="AutoPilot"/>, through
/// <c>RideControls</c>), and brake and get out (<see cref="FootPlayer.ExitVehicle"/>, parked again for anyone,
/// under its own name). The bot is a passenger of none of this: it reads where cars are as a player sees them.
/// </summary>
public static class BotDriving
{
    /// <summary>
    /// The earth world's roads by leaf (#2239), set by the world that runs the bots (server or offline) when it is on the leaves:
    /// a bot's route is then planned on them, as a race's (<c>RaceManager.LeafRoads</c>), never on LV95 tiles that are not
    /// there (London, Ontario). Null on the flat world.
    /// </summary>
    public static System.Func<CubeKey, RoadTile?>? LeafRoads { get; set; }

    /// <summary>How close it gets in from (a player's reach, about).</summary>
    public const float Reach = 3.2f;
    /// <summary>Within this of where it was going, or of the route's end, it stops and gets out.</summary>
    public const float Arrive = 45f;
    /// <summary>Slower than this for <see cref="StuckSeconds"/> while it means to drive: stuck, out it gets.</summary>
    private const float StuckSpeed = 1f;
    private const double StuckSeconds = 6;

    /// <summary>Whether it sits in (or on) a vehicle it could drive.</summary>
    public static bool Mounted(Bot bot) => bot.Body.Vehicle is { IsVehicle: true };

    /// <summary>
    /// The nearest parked vehicle it could drive and can see, within <paramref name="range"/> m: not burnt
    /// out, not being claimed, a kind the pilot drives (cars, motorbikes, bicycles).
    /// </summary>
    public static VehicleBody? Spot(Bot bot, float range)
    {
        if (VehicleManager.Instance is not { } vehicles) return null;
        var eye = bot.Body.EyePosition;
        VehicleBody? best = null;
        float bestD = range;
        foreach (var node in vehicles.GetChildren())
        {
            // the cheap test first: most of a match's vehicles are far off
            if (node is not VehicleBody v) continue;
            // in the bot's frame: parked vehicles stand in the server's main one, the bot may be in a region's (#1456)
            var at = bot.Body.WhereIs(v);
            float d = at.DistanceTo(bot.Body.GlobalPosition);
            if (d >= bestD || v.Kind == RideKind.OnFoot || !vehicles.Enterable(v) || !AutoPilot.Drives(v.Kind)) continue;
            // in sight, or close enough to know it is there
            if (d > 25f && !BotRays.Clear(bot.World.Space, eye, at + Vector3.Up * 0.8f, bot.Body.GetRid())) continue;
            best = v;
            bestD = d;
        }
        return best;
    }

    /// <summary>Walks to <paramref name="car"/> and gets in. True once in it (or false while still walking, or when someone was quicker).</summary>
    public static bool GetIn(Bot bot, VehicleBody car, PhysicsDirectSpaceState3D space, double now)
    {
        if (!GodotObject.IsInstanceValid(car)) return false;
        // a vehicle off the Earth (#2000: a Moon colony's rover, parked in the server's main frame) is where its exact place
        // says, in the bot's frame (its main-frame position means nothing there): its middle, not its door
        var entry = car.Global.Body != Core.BodyId.Earth ? bot.Body.WhereIs(car)
            : bot.Body.FromFrame(car.Origin, car.Ride.EntryPoint != Vector3.Zero ? car.ToGlobal(car.Ride.EntryPoint) : car.GlobalPosition);
        if (entry.DistanceTo(bot.Body.GlobalPosition) > Reach + car.Ride.ParkedBox.Size.X * 0.5f)
        {
            BotSkills.MoveTo(bot, entry, run: true, 1.5f, space, now);
            return false;
        }
        bot.Intent.Wish = Vector3.Zero;
        if (VehicleManager.Instance?.ServerClaim(car) is not { } state) return false;
        bot.Body.TakeVehicle(state, 0);
        bot.Drive.Pilot = null;
        bot.Drive.Planning = null;
        bot.Drive.Stopping = false;
        bot.Drive.StillSince = now;
        GD.Print($"[bots] {bot.Body.Name} \"{bot.Profile.Name}\" got into {state.Name} ({state.Kind})");
        return true;
    }

    public enum Progress { Planning, Driving, Arrived, Failed }

    /// <summary>
    /// In a vehicle, towards <paramref name="goal"/>: plans the route the first time (off the main thread),
    /// then lets the pilot drive. <see cref="Progress.Arrived"/> near the goal or the route's end,
    /// <see cref="Progress.Failed"/> with no route or stuck: either way the caller gets out (<see cref="GetOut"/>).
    /// </summary>
    public static Progress Towards(Bot bot, Vector3 goal, double now)
    {
        var body = bot.Body;
        var drive = bot.Drive;
        if (drive.Pilot == null)
        {
            if (drive.Planning == null)
            {
                if (body.Terrain?.Content is not { } source || body.Origin is not { } origin) return Stop(drive, Progress.Failed, "no terrain");
                drive.Goal = goal;
                drive.Planning = RaceRoute.BuildAsync(source, origin.Frame, body.GlobalPosition, default, RoadClass.Minor, goal, LeafRoads);
                return Progress.Planning;
            }
            if (!drive.Planning.IsCompleted) return Progress.Planning;
            if (!drive.Planning.IsCompletedSuccessfully || drive.Planning.Result is not { } route || AutoPilot.For(route, body) is not { } pilot)
                return Stop(drive, Progress.Failed, "no route");
            drive.Pilot = pilot;
            drive.StillSince = now;
            // the route runs on past the goal (a run-out of up to 8 km): a goal more than Arrive off the
            // road was never reached, and the bot drove the whole run-out (#1006). It stops at the route's
            // point nearest the goal; when no point is nearer than the bot already is, it walks. (The
            // route starts on the nearest road it may take, which can be far: a village's streets are
            // below Minor, and Riddes' route started 456 m off)
            int nearest = 0;
            for (int i = 1; i < route.Centre.Count; i++)
                if (Flat(route.Centre[i] - goal) < Flat(route.Centre[nearest] - goal)) nearest = i;
            drive.Nearest = nearest;
            drive.At = 0;
            GD.Print($"[bots] {body.Name} \"{bot.Profile.Name}\" drives {route.Centre.Count} points towards {goal}, from {Flat(route.Centre[0] - body.GlobalPosition):F0} m off, stopping at point {nearest}, {Flat(route.Centre[nearest] - goal):F0} m from it");
            if (Flat(route.Centre[nearest] - goal) >= Flat(goal - body.GlobalPosition)) return Stop(drive, Progress.Arrived, "no road leads nearer the goal");
        }
        var pos = body.GlobalPosition;
        var centre = drive.Pilot.Route.Centre;
        for (int k = drive.At + 1; k < Mathf.Min(drive.At + 30, centre.Count); k++)
            if (Flat(centre[k] - pos) < Flat(centre[drive.At] - pos)) drive.At = k;
        if (Flat(goal - pos) < Arrive) return Stop(drive, Progress.Arrived, "at the goal");
        if (drive.At >= drive.Nearest && Flat(centre[drive.At] - pos) < Arrive * 0.5f) return Stop(drive, Progress.Arrived, "at the road's nearest point to the goal");
        if (Flat(centre[^1] - pos) < Arrive * 0.5f) return Stop(drive, Progress.Arrived, "at the route's end");
        // (standing at a junction for the rules, a red or its turn, is not stuck: #2248)
        if (body.RideSpeed > StuckSpeed || drive.Pilot.JunctionCap < StuckSpeed) drive.StillSince = now;
        else if (now - drive.StillSince > StuckSeconds) return Stop(drive, Progress.Failed, "stuck");
        return Progress.Driving;
    }

    private static Progress Stop(BotDrive drive, Progress how, string why)
    {
        drive.Why = why;
        return how;
    }

    /// <summary>Within this of the point a drive across steers for, it has arrived, metres.</summary>
    public const float AcrossArrive = 6f;

    /// <summary>
    /// In a vehicle, straight across open ground to <paramref name="goal"/> (#1976): no roads to plan along (the Moon's
    /// colonies), the wheel turned at the point and the speed eased as it nears it, at most <paramref name="speed"/> m/s.
    /// Call it every thought with the goal in the body's frame now. <see cref="Progress.Arrived"/> within
    /// <see cref="AcrossArrive"/>, <see cref="Progress.Failed"/> stuck under 1 m/s for 6 s; either way the caller gets out
    /// (<see cref="GetOut"/>). Nothing on its way is steered round: what the brain asks for is a clear line.
    /// </summary>
    public static Progress Across(Bot bot, Vector3 goal, float speed, double now)
    {
        var body = bot.Body;
        var drive = bot.Drive;
        if (drive.Direct == null)
        {
            drive.StillSince = now;
            drive.DirectBest = float.MaxValue;
            drive.DirectBestAt = now;
        }
        drive.Direct = goal;
        drive.DirectSpeed = speed;
        float dist = Flat(goal - body.GlobalPosition);
        var fwd = -body.GlobalBasis.Z;
        var to = goal - body.GlobalPosition;
        bool behind = new Vector2(fwd.X, fwd.Z).Dot(new Vector2(to.X, to.Z)) < 0;
        // there, or close by with it behind (a turn round it would circle it)
        if (dist < AcrossArrive || dist < AcrossArrive * 2.5f && behind)
        {
            drive.Direct = null;
            return Stop(drive, Progress.Arrived, "at the goal");
        }
        if (dist < drive.DirectBest - 1f)
        {
            drive.DirectBest = dist;
            drive.DirectBestAt = now;
        }
        // 20 s: a 6 t rover facing away turns round before it gains a metre (10 s gave up mid-turn)
        else if (now - drive.DirectBestAt > 20)
        {
            drive.Direct = null;
            return Stop(drive, Progress.Failed, $"no nearer in 20 s ({dist:F0} m off)");
        }
        // caught (the wheels turning, the body not moving: a boulder, a jamb): back out with the wheel turned, then on
        if (now >= drive.UnstickUntil)
        {
            if ((body.GlobalPosition - drive.HeadwayFrom).Length() > 0.5f || drive.HeadwayAt == 0)
            {
                drive.HeadwayFrom = body.GlobalPosition;
                drive.HeadwayAt = now;
            }
            else if (now - drive.HeadwayAt > 3)
            {
                drive.UnstickUntil = now + 2.5;
                drive.UnstickSteer = -drive.UnstickSteer;
                drive.HeadwayAt = now + 2.5;
                var hits = new System.Text.StringBuilder();
                for (int i = 0; i < body.GetSlideCollisionCount(); i++)
                {
                    var c = body.GetSlideCollision(i);
                    if (c.GetNormal().Y > 0.7f) continue;
                    hits.Append($" {(c.GetCollider() as Node)?.GetPath()} n{c.GetNormal()}");
                }
                GD.Print($"[bots] {body.Name} \"{bot.Profile.Name}\" caught {dist:F0} m short: backing out;{hits}");
            }
        }
        if (body.RideSpeed > StuckSpeed) drive.StillSince = now;
        else if (now - drive.StillSince > StuckSeconds && now >= drive.UnstickUntil)
        {
            drive.Direct = null;
            return Stop(drive, Progress.Failed, "stuck");
        }
        return Progress.Driving;
    }

    /// <summary>A drive across's controls: the wheel at the point (+ right), gas up to the speed it wants there, else the brake.</summary>
    private static RideInput AcrossControls(Bot bot, Vector3 goal)
    {
        var body = bot.Body;
        // backing out: the brake at a standstill is reverse, the wheel to one side
        if (BotDirector.Clock < bot.Drive.UnstickUntil) return new RideInput(0f, 1f, bot.Drive.UnstickSteer, false);
        var fwd = -body.GlobalBasis.Z;
        fwd.Y = 0;
        var to = goal - body.GlobalPosition;
        to.Y = 0;
        float dist = to.Length();
        if (dist < 0.1f || fwd.LengthSquared() < 1e-4f) return new RideInput(0f, 1f, 0f, false);
        float err = fwd.SignedAngleTo(to, Vector3.Up);   // + the point is to the left
        float steer = Mathf.Clamp(-err * 1.6f, -1f, 1f);
        // slow for a turn and for the stop: a third of the speed with the point abeam, easing to it 2 m short
        float want = Mathf.Min(bot.Drive.DirectSpeed * Mathf.Lerp(1f, 0.35f, Mathf.Min(Mathf.Abs(err) / 1.2f, 1f)), 0.5f + (dist - 2f) * 0.5f);
        float v = body.RideSpeed;
        float throttle = v < want ? Mathf.Clamp((want - v) * 0.6f + 0.3f, 0f, 1f) : 0f;
        float brake = v > want + 0.8f ? Mathf.Clamp((v - want) * 0.4f, 0f, 1f) : 0f;
        return new RideInput(throttle, brake, steer, false);
    }

    /// <summary>Brakes (the pilot's finish), then gets out once slow. True once on foot.</summary>
    public static bool GetOut(Bot bot)
    {
        var body = bot.Body;
        if (!Mounted(bot)) { Forget(bot); return true; }
        bot.Drive.Stopping = true;
        if (bot.Drive.Pilot is { } pilot) pilot.Finished = true;
        if (body.RideSpeed > 1.5f) return false;
        body.ExitVehicle();
        GD.Print($"[bots] {body.Name} \"{bot.Profile.Name}\" got out ({(bot.Drive.Why.Length > 0 ? bot.Drive.Why : "stopped")})");
        Forget(bot);
        return true;
    }

    private static void Forget(Bot bot)
    {
        BotJunctions.Drop(bot);
        bot.Drive.Pilot = null;
        bot.Drive.Planning = null;
        bot.Drive.Stopping = false;
        bot.Drive.Why = "";
        bot.Drive.Direct = null;
    }

    /// <summary>What the body's <c>RideControls</c> read: the pilot when there is one, else the handbrake.</summary>
    public static RideInput Controls(Bot bot, float dt) =>
        bot.Drive.Pilot is { } pilot ? BotJunctions.Drive(bot, pilot, dt)
        : bot.Drive.Direct is { } goal ? AcrossControls(bot, goal)
        : new RideInput(0f, 0f, 0f, false, Handbrake: true);

    private static float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();
}
