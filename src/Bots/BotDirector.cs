using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.Bots;

/// <summary>
/// The server's bots (#837), at <c>World/Bots</c>: spawns and frees their bodies, runs their
/// brains, and tells the mode what happens to them. Nothing here knows a mode: Battle Royale
/// (<c>BrBots</c>) and later modes pick a bot's brain and listen to <see cref="Died"/> / <see cref="Downed"/>.
///
/// <para>
/// A bot's body is a <see cref="FootPlayer"/> the server runs itself (authority 1, spawn data
/// <c>PlayerReplication.BotData</c>, node <c>npc_1_n</c>, id -(1000 + n)): it walks with physics on
/// the server's collision, which the terrain builds only round such bodies
/// (<c>Terrain/CollisionReach</c>), and replicates through the server relays like any player.
/// Brains think less often far from every human (<see cref="FarThink"/>); the body itself always
/// moves at the physics rate.
/// </para>
/// </summary>
public partial class BotDirector : Node
{
    public const string NodeName = "Bots";
    /// <summary>At most this many bots at once on a server (a 100-player match is the aim).</summary>
    public const int MaxBots = 128;
    /// <summary>A human within this sees a bot act: its brain runs at its own rate. Further, at most <see cref="FarThink"/>.</summary>
    public const float WatchedRange = 300f;
    /// <summary>Seconds between thoughts for a bot no human is near.</summary>
    public const double FarThink = 0.5;

    public static BotDirector? Instance { get; private set; }

    private MultiplayerSpawner _spawner = null!;
    private Node3D _players = null!;
    private readonly Dictionary<long, Bot> _bots = new();
    private double _watchAt;

    /// <summary>A bot fell for good or was knocked out: (bot, killer id or 0, cause). Raised on the server.</summary>
    public event Action<Bot, long, DamageCause>? Died;
    /// <summary>A bot went down, not out (squads, #475): (bot, attacker id).</summary>
    public event Action<Bot, long>? Downed;

    public static BotDirector CreateServer(MultiplayerSpawner spawner, Node3D players) =>
        new() { Name = NodeName, _spawner = spawner, _players = players };

    /// <summary>
    /// Offline (single-player), the same director the server has: bodies spawned through this world's own spawner into
    /// its <c>Players</c> container, run here, as on a dedicated server; the offline player (<paramref name="local"/>,
    /// outside that container) is the human the bots watch and see.
    /// </summary>
    public static BotDirector CreateOffline(MultiplayerSpawner spawner, Node3D players, Func<FootPlayer?> local) =>
        new() { Name = NodeName, _spawner = spawner, _players = players, Local = local };

    /// <summary>Offline: the one player, who is not in the <c>Players</c> container (null on a server).</summary>
    public Func<FootPlayer?>? Local { get; private init; }

    /// <summary>The humans' bodies here: the players' proxies, and offline the player.</summary>
    public IEnumerable<FootPlayer> Humans()
    {
        foreach (var node in _players.GetChildren())
            if (node is FootPlayer { Npc: false } human) yield return human;
        if (Local?.Invoke() is { } me && GodotObject.IsInstanceValid(me)) yield return me;
    }

    public override void _EnterTree()
    {
        Instance = this;
        Items.ItemEvents.ServerHeard += OnHeard;
    }

    /// <summary>A shot somewhere: every bot within its earshot hears it (<see cref="BotSenses.Hear"/>).</summary>
    private void OnHeard(long who, Items.ItemEventKind kind, GlobalPos at)
    {
        if (kind != Items.ItemEventKind.Shot || _bots.Count == 0) return;
        double now = Now;
        // the relay passes the kind, not the gun: a rifle's earshot for every shot
        float earshot = BotSenses.HearShot(Items.ItemId.Rifle);
        // in each bot's own frame: on a server with regions (#1456) they are not all the same
        foreach (var bot in _bots.Values)
            if (bot.Alive && bot.Body.Origin is { } frame) bot.Senses.Hear(bot, frame.ToWorld(at), who, earshot, now);
    }

    /// <summary>
    /// <c>--bots N [--botsat E,N]</c>: N bots round that point (the default spawn) a second after the
    /// server starts, or with <c>--botsafter text</c> once a chat line holds that text (a check whose player must
    /// be watching first), for the checks and for a quick look; <c>--botlog</c> prints where each one is
    /// every 5 s (<c>[bots] status</c>).
    /// </summary>
    public override void _Ready()
    {
        if (CmdArgs.Int("--bots") is int n && n > 0)
            GetTree().CreateTimer(1.0).Timeout += () =>
            {
                void Add() => AddAround(SpawnPoint.ParseLv95("--botsat") ?? (SpawnPoint.DefaultLv95E, SpawnPoint.DefaultLv95N), n);
                if (CmdArgs.Value("--botsafter") is not { } word) { Add(); return; }
                void Heard(string line)
                {
                    if (!line.Contains(word, StringComparison.Ordinal) || !IsInstanceValid(this)) return;
                    ChatManager.Told -= Heard;
                    Add();
                }
                ChatManager.Told += Heard;
            };
        _log = CmdArgs.Has("--botlog");
        if (!BodyProfiler.Main) return;
        AddChild(new BodyProfiler.PhaseMark(true));
        AddChild(new BodyProfiler.PhaseMark(false));
    }

    private bool _log;
    private double _logAt;

    /// <summary>
    /// <paramref name="count"/> bots scattered 5-20 m round an LV95 point, normal difficulty. They are
    /// put at sea level: a body drops onto the ground once its collision is built (never below it).
    /// </summary>
    public int AddAround((double E, double N) at, int count, BotDifficulty difficulty = BotDifficulty.Normal)
    {
        var rng = new Random(_seed++);
        var taken = _bots.Values.Select(b => b.Profile.Name).ToHashSet();
        int added = 0;
        for (int i = 0; i < count; i++)
        {
            double a = rng.NextDouble() * Math.Tau, r = 5 + rng.NextDouble() * 15;
            var pos = GlobalPos.FromLv95(at.E + Math.Cos(a) * r, at.N + Math.Sin(a) * r, 0);
            if (Add(pos, (float)(rng.NextDouble() * Math.Tau), BotProfile.For(_seed, i, difficulty, taken)) != null) added++;
        }
        return added;
    }

    private void Log(double now)
    {
        if (!_log || now < _logAt) return;
        _logAt = now + 5;
        foreach (var bot in _bots.Values)
            if (GodotObject.IsInstanceValid(bot.Body))
                GD.Print($"[bots] status {bot.Body.Name} at {bot.Body.Global} v {bot.Body.Velocity.Length():F1} "
                    + $"floor {bot.Body.IsOnFloor()} {bot.Body.WalkState} hp {bot.Body.Health:F0}{(bot.Watched ? " watched" : "")} {bot.Brain.Status}");
    }
    public override void _ExitTree()
    {
        Items.ItemEvents.ServerHeard -= OnHeard;
        if (Instance == this) Instance = null;
    }

    public IReadOnlyCollection<Bot> All => _bots.Values;
    public int Count => _bots.Count;
    public Bot? Get(long id) => _bots.GetValueOrDefault(id);

    /// <summary>
    /// The bots' clock: the physics the server has actually run, in simulated seconds (the sum of each physics
    /// step, which <c>/speed</c> scales). So a brain's timers (a revive's hold, a bandage, a reaction, a car
    /// stuck for 6 s) keep pace with the bodies they time.
    /// <list type="bullet">
    /// <item><c>GameClock.Now</c> counts physics frames, which <c>/speed</c> lengthens rather than multiplies: at x4 a
    /// 5 s revive hold took 20 simulated seconds, and every downed mate bled out first.</item>
    /// <item><c>ClockSync.SimNow</c> runs on the wall clock: on a server dropping frames it ran ahead of the physics,
    /// and a bot's car was "stuck for 6 s" before it had had 6 s to move (botcheck: drove 18 m).</item>
    /// </list>
    /// </summary>
    public static double Clock { get; private set; }

    /// <summary>The sword's service (#1371): what a bot's hands call for the moves and hits.</summary>
    public Combat.SwordService? Swords => GetParent()?.GetNodeOrNull<Combat.SwordService>(Combat.SwordService.NodeName);
    private static double Now => Clock;
    private InterestService? Interest => GetParent()?.GetNodeOrNull<InterestService>(InterestService.NodeName);

    /// <summary>Spawns a bot at <paramref name="at"/> (it drops onto the ground once its collision is built); null when full.</summary>
    public Bot? Add(GlobalPos at, float yaw, BotProfile profile)
    {
        if (_bots.Count >= MaxBots) return null;
        int n = 1;
        while (n <= 999 && _bots.ContainsKey(PlayerReplication.BotId(n))) n++;
        if (n > 999) return null;
        long id = PlayerReplication.BotId(n);
        if (_spawner.Spawn(PlayerReplication.BotData(n, at, yaw, profile.Name)) is not FootPlayer body) return null;

        // #880: the odd bot is an alien (by its number, so the same bot always is); the rest wear their id's seeded figure
        if (Avatar.Aliens.IsAlienBot(n))
        {
            var alien = Avatar.Aliens.ForSeed(n);
            body.AppearanceBits = alien.Looks.Pack();
            body.OutfitBits = alien.Outfit.Bits;
        }
        // #2178: about one in ten wears a seeded fursuit; the server sets it and it replicates like the figure
        else if (Avatar.Fursuits.IsFursuitBot(n)) body.FursuitCode = Avatar.Fursuits.ForSeed(n).Encode();
        var bot = new Bot(id, n, body, profile) { NextThink = Now, World = new BotWorld(_players, body, Local) };
        // the body reads no keys: its walk, jump, crouch come from the brain's intent
        body.WalkControls = () => (bot.Intent.Wish, bot.Intent.Run);
        body.FootActions = () => (bot.Intent.Jump, bot.Intent.Crouch, bot.Intent.Climb);
        // in a car or on a bike: the pilot, else the handbrake (never the keys: a null RideControls reads them)
        body.RideControls = () => BotDriving.Controls(bot, (float)body.GetPhysicsProcessDeltaTime());
        // in the air: the wingsuit follows where it faces (LookYaw/LookPitch), the canopy its stick; the
        // deploy or cut-away press only while the ride is not the one wanted (a held press toggles every step)
        body.FlyControls = () => new Player.FlightInput(bot.Intent.Steer, 0f, 0f, 0f, 0f,
            Action: bot.Intent.Canopy ? body.Ride == RideKind.Wingsuit : body.Ride == RideKind.Parachute,
            Effort: false, ViewYaw: body.LookYaw, ViewPitch: body.LookPitch);
        body.Died += (killer, cause) =>
        {
            GD.Print($"[bots] {body.Name} \"{profile.Name}\" {(body.Eliminated ? "eliminated" : "knocked out")} by {killer} ({cause})");
            Died?.Invoke(bot, killer, cause);
        };
        body.WentDown += attacker => Downed?.Invoke(bot, attacker);
        _bots[id] = bot;
        GD.Print($"[bots] spawned {body.Name} \"{profile.Name}\" ({profile.Difficulty}) at {at}");
        return bot;
    }

    /// <summary>Frees a bot's body for everyone.</summary>
    public void Remove(long id)
    {
        if (!_bots.Remove(id, out var bot)) return;
        BotUfo.Forget(bot);
        BotBirthday.Forget(bot);
        if (GodotObject.IsInstanceValid(bot.Body)) bot.Body.QueueFree();
        Interest?.ForgetPeer(id);
        GD.Print($"[bots] removed {PlayerReplication.NodeName(id)} \"{bot.Profile.Name}\"");
    }

    public void Clear()
    {
        foreach (long id in _bots.Keys.ToList()) Remove(id);
    }

    public override void _PhysicsProcess(double delta)
    {
        Clock += delta;
        BodyProfiler.Report(Now);
        if (_bots.Count == 0) return;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        using (BodyProfiler.Time(BodyProfiler.Slot.Brains, true)) RunBots();
        ServerStats.Ran("bots", t0);
    }

    private void RunBots()
    {
        double now = Now;
        Log(now);
        if (now >= _watchAt)
        {
            _watchAt = now + 0.5;
            UpdateWatched();
        }
        foreach (var bot in _bots.Values)
        {
            if (!GodotObject.IsInstanceValid(bot.Body)) continue;
            if (!bot.Body.Eliminated) BotSkills.Unembed(bot, bot.World.Space, now);
            if (now >= bot.NextThink)
            {
                double wait;
                using (World.WaterField.In(bot.Body.RegionTerrain)) wait = bot.Brain.Think(bot, now);
                bot.NextThink = now + (bot.Watched ? wait : Math.Max(wait, FarThink));
            }
            // the facing: where it aims or looks, else where it walks (third person's FaceTravel)
            if (bot.Intent.FaceYaw is { } yaw)
            {
                bot.Body.LookYaw = yaw;
                bot.Body.LookPitch = bot.Intent.Pitch;
                bot.Body.SquareToView = true;
            }
            else bot.Body.SquareToView = false;
            // the hands: a shot when the brain asks for one and the weapon is ready; a use runs its time
            BotHands.Tick(bot, now);
            if (bot.Intent.DodgeFrom is { } away) BotHands.Dodge(bot, away);
            if (bot.Intent.SwordAt is { } swing) BotHands.Swing(bot, swing);
            else if (bot.Intent.FireAt is { } target) BotHands.Fire(bot, target);
            else if (bot.Body.ItemAction == 1 && now >= bot.NextShotAt + 1.5) bot.Body.ItemAction = 0;   // arms down after a while
        }
        // a body freed under us (a teardown, a kick of the node): forget it
        foreach (var gone in _bots.Where(kv => !GodotObject.IsInstanceValid(kv.Value.Body)).Select(kv => kv.Key).ToList())
            _bots.Remove(gone);
    }

    /// <summary>
    /// Whether no human can see <paramref name="bot"/> where it stands nor a body at <paramref name="to"/> (its frame): nothing but walls between either and
    /// any human's eyes, so it may be moved there at once (#2342). Through <paramref name="door"/>, a human on the other side of it looks as from where they would stand on this one.
    /// </summary>
    public bool Unseen(Bot bot, Vector3 to, string? door = null)
    {
        const float sight = 150f;
        var body = bot.Body;
        bool inside = Interiors.InteriorManager.InInteriorSpace(to);
        foreach (var human in Humans())
        {
            var at = body.WhereIs(human);
            if (Interiors.InteriorManager.InInteriorSpace(at) != inside)
            {
                if (door == null || Interiors.InteriorManager.Instance?.BotDoor(body, door) is not { } link) continue;
                at = (inside ? link.ToInside : link.ToOutside) * at;
            }
            var eye = at + Vector3.Up * 1.6f;
            foreach (var spot in (ReadOnlySpan<Vector3>)[body.GlobalPosition, to])
                if (eye.DistanceTo(spot) < sight && (BotRays.Clear(bot.World.Space, eye, spot + Vector3.Up * 1.5f, body.GetRid())
                    || BotRays.Clear(bot.World.Space, eye, spot + Vector3.Up * 0.7f, body.GetRid()))) return false;
        }
        return true;
    }

    /// <summary>Which bots a human is near (players' proxies, never other bots or race NPCs).</summary>
    private void UpdateWatched()
    {
        foreach (var bot in _bots.Values) bot.Watched = false;
        foreach (var human in Humans())
        {
            // in Earth positions: a human and a bot can be in two server regions' frames (#1456)
            var at = human.Global;
            foreach (var bot in _bots.Values)
                if (!bot.Watched && GodotObject.IsInstanceValid(bot.Body)
                    && bot.Body.Global.DistanceTo(at) < WatchedRange)
                    bot.Watched = true;
        }
    }

    /// <summary>
    /// The bot called <paramref name="name"/>, case, accents and spaces ignored ("mar" finds Märta): the whole name, else a unique start of one. Its id and name, for a command naming it
    /// (<c>/movespeed</c>, #1485; <c>/tp</c>, #2342).
    /// </summary>
    public (long Id, string Name)? Named(string name) => BotProfile.Pick(_bots.Values.Select(b => (b.Id, b.Profile.Name)), name);

    // ---- /bot (admin): bots in free roam, for trying them out and for the checks ----

    /// <summary>A point of <paramref name="from"/>'s frame in <paramref name="bot"/>'s (the same unless a server region parts them, #1456).</summary>
    private static Vector3 InFrameOf(Bot bot, FootPlayer from, Vector3 p) =>
        bot.Body.Origin is { } to && from.Origin is { } frame && to != frame ? to.ToWorld(frame.ToGlobal(p)) : p;

    private int _seed = System.Environment.TickCount;

    /// <summary>
    /// <c>/bot add [n] [easy|normal|hard]</c> round the sender, <c>/bot clear</c>, <c>/bot list</c>.
    /// Battle Royale fills its field with <c>/br bots</c> instead.
    /// </summary>
    public string Command(long sender, string rest, bool admin, Func<long, FootPlayer?> bodyOf)
    {
        var args = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string verb = args.Length > 0 ? args[0].ToLowerInvariant() : "list";
        if (verb == "list")
            return _bots.Count == 0 ? "No bots." : $"{_bots.Count} bot(s): " + string.Join(", ", _bots.Values.Select(b =>
                $"{b.Profile.Name} ({PlayerReplication.NodeName(b.Id)}{(b.Alive ? "" : ", out")})"));
        if (!admin) return "Only an admin can add or clear bots.";
        switch (verb)
        {
            case "clear":
                int had = _bots.Count;
                Clear();
                return $"Removed {had} bot(s).";
            case "add":
                int count = 1;
                var difficulty = BotDifficulty.Normal;
                foreach (string a in args.Skip(1))
                {
                    if (int.TryParse(a, out int c)) count = Math.Clamp(c, 1, 16);
                    else if (BotProfile.ParseDifficulty(a) is { } d) difficulty = d;
                    else return "Usage: /bot add [n] [easy|normal|hard]";
                }
                if (bodyOf(sender) is not { } me || me.Origin is not { } origin) return "'/bot add' needs your body in the world.";
                var rng = new Random(_seed++);
                var taken = _bots.Values.Select(b => b.Profile.Name).ToHashSet();
                int added = 0;
                for (int i = 0; i < count; i++)
                {
                    double a = rng.NextDouble() * Math.Tau, r = 6 + rng.NextDouble() * 10;
                    var at = origin.ToGlobal(me.GlobalPosition + new Vector3((float)(Math.Cos(a) * r), 1.5f, (float)(Math.Sin(a) * r)));
                    if (Add(at, (float)(rng.NextDouble() * Math.Tau), BotProfile.For(_seed, i, difficulty, taken)) != null) added++;
                }
                return added == count ? $"Added {added} bot(s)." : $"Added {added} of {count} bot(s) (at most {MaxBots}).";
            case "arm":
            {
                // /bot arm <weapon> [rounds]: every bot takes it (a check, a test of the hands)
                string name = args.Length > 1 ? args[1] : "pistol";
                if (!Enum.TryParse<Items.ItemId>(name, true, out var weapon) || Items.Weapons.Get(weapon) == null && weapon != Items.ItemId.Sword)
                    return $"'{name}' is not a weapon (pistol, rifle, huntingrifle, shotgun, knife, sword).";
                int rounds = args.Length > 2 && int.TryParse(args[2], out int r) ? Math.Clamp(r, 0, 300) : 30;
                foreach (var bot in _bots.Values) BotHands.Arm(bot, weapon, rounds);
                return $"{_bots.Count} bot(s) armed with a {weapon}.";
            }
            case "fire":
            {
                // /bot fire: every bot in reach shoots once at the sender's chest (a check of the hands)
                if (bodyOf(sender) is not { } target) return "'/bot fire' needs your body in the world.";
                int fired = 0;
                foreach (var bot in _bots.Values)
                    if (bot.Alive && BotHands.Pick(bot) is var (_, w)
                        && bot.Body.GlobalPosition.DistanceTo(bot.Body.WhereIs(target)) <= w.Range
                        && BotHands.Fire(bot, bot.Body.WhereIs(target) + Vector3.Up * 1.2f))
                        fired++;
                return $"{fired} bot(s) fired.";
            }
            case "swing":
            {
                // /bot swing: every bot with a sword steps up to the sender's nearest dummy (else the sender) and swings the combo
                // at it: a check of the sword's hands (#1371), the server's own path the way a brain's would take it
                if (bodyOf(sender) is not { } swinger) return "'/bot swing' needs your body in the world.";
                var dummyAt = Swords?.NearestDummy(swinger.GlobalPosition, swinger.Origin);
                var goal = dummyAt ?? swinger.GlobalPosition;
                int swung = 0;
                foreach (var bot in _bots.Values)
                {
                    if (!bot.Alive || !BotHands.HasSword(bot)) continue;
                    var side = (swinger.GlobalPosition - goal) with { Y = 0 };
                    side = side.LengthSquared() > 0.01f ? side.Normalized() : Vector3.Right;
                    bot.Body.GlobalPosition = InFrameOf(bot, swinger, goal + side * 1.15f + Vector3.Up * 0.1f);
                    bot.SwordWantUntil = Clock + 2.5;
                    bot.SwordTarget = InFrameOf(bot, swinger, goal + Vector3.Up * 1.1f);
                    swung++;
                }
                return $"{swung} bot(s) swing at {(dummyAt != null ? "the dummy" : "you")}.";
            }
            case "drive":
            {
                // /bot drive [metres]: every bot to a point that far ahead of the sender, by car or bike if one is in sight (#837)
                if (bodyOf(sender) is not { } driver) return "'/bot drive' needs your body in the world.";
                float metres = args.Length > 1 && float.TryParse(args[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float m) ? Math.Clamp(m, 50f, 3000f) : 400f;
                var ahead = -driver.GlobalTransform.Basis.Z with { Y = 0 };
                var goal = driver.GlobalPosition + (ahead.LengthSquared() > 0.01f ? ahead.Normalized() : Vector3.Forward) * metres;
                foreach (var bot in _bots.Values) bot.Brain = new DriveBrain(InFrameOf(bot, driver, goal));
                return $"{_bots.Count} bot(s) off to a point {metres:F0} m ahead of you.";
            }
            case "shuttle":
            {
                // /bot shuttle [moon] [orbit] [km] [turns] [pad=<id>] (#1498): the nearest bot (a new one beside the sender
                // if none is within 300 m) walks to the nearest parked shuttle and flies its mission
                if (bodyOf(sender) is not { } asker || asker.Origin is not { } at) return "'/bot shuttle' needs your body in the world.";
                bool moon = false, fromOrbit = false;
                double km = 400;
                int turns = 1;
                string? pad = null;
                var numbers = new List<double>();
                foreach (string a in args.Skip(1))
                {
                    string w = a.ToLowerInvariant();
                    if (w == "moon") moon = true;
                    else if (w == "orbit") fromOrbit = true;
                    else if (w.StartsWith("pad=")) pad = a[4..];
                    else if (double.TryParse(a, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)) numbers.Add(v);
                    else return "Usage: /bot shuttle [moon] [orbit] [km] [turns] [pad=<id>]";
                }
                if (numbers.Count > 0) km = Math.Clamp(numbers[0], 150, 2_000);
                if (numbers.Count > 1) turns = (int)Math.Clamp(numbers[1], 1, 10);
                var pilot = _bots.Values.Where(b => b.Alive && b.Brain is not ShuttleBrain { Done: false } && b.Body.Region == asker.Region)
                    .OrderBy(b => b.Body.GlobalPosition.DistanceTo(asker.GlobalPosition)).FirstOrDefault();
                if (pilot == null || pilot.Body.GlobalPosition.DistanceTo(asker.GlobalPosition) > 300f)
                {
                    var names = _bots.Values.Select(b => b.Profile.Name).ToHashSet();
                    pilot = Add(at.ToGlobal(asker.GlobalPosition + new Vector3(4f, 1.5f, 4f)), 0f, BotProfile.For(_seed++, 0, BotDifficulty.Normal, names));
                    if (pilot == null) return $"No room for another bot (at most {MaxBots}).";
                }
                pilot.Brain = new ShuttleBrain(new ShuttleBrain.Ask(moon, km, turns, fromOrbit, pad));
                return $"{pilot.Profile.Name} flies the shuttle: {(moon ? "to the Moon and back" : $"{turns} turn(s) round the Earth")} at {km:F0} km{(fromOrbit ? ", from orbit" : "")}.";
            }
            default:
                return "Usage: /bot add [n] [easy|normal|hard] | arm <weapon> [rounds] | fire | drive [metres] | shuttle [moon] [orbit] [km] [turns] | clear | list";
        }
    }
}
