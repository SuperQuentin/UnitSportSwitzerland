using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using UnitSport.Net;

namespace UnitSport.World.Ropeways;

/// <summary>
/// How the lifts run (#3383): every one on the shared clock (<see cref="LiftRun.Normal"/>, nothing sent) until the deciding
/// peer (the server, or offline) opens, closes, slows or stops it: a player's order, or the server's opening hours and wind
/// (<see cref="LiftRules"/>), one <see cref="LiftDesk"/> per lift. A change is sent once, dated
/// <see cref="LiftDesk.Ahead"/> s ahead, and the ones in force go to who joins.
/// </summary>
public partial class RopewayService
{
    private const int RunBytes = 4 + 8 + 8 + 4 + 4 + 1;
    private const double JudgeSeconds = 2;
    /// <summary>For so long after the rules changed, a lift they close may have somebody aboard: it empties first, s.</summary>
    private const double Settling = 20;

    private readonly Dictionary<int, LiftCourse> _runs = new();
    /// <summary>Deciding peer: the lifts somebody ordered about, or that the rules judge.</summary>
    private readonly Dictionary<int, LiftDesk> _desks = new();
    private readonly List<int> _unsent = new();
    private LiftRules _rules = new(Core.CmdArgs.Has("--lift-hours"), Core.CmdArgs.Has("--lift-weather"),
        Core.CmdArgs.Value("--lift-control")?.ToLowerInvariant() == "admins");
    private double _sinceJudged = JudgeSeconds;
    private double _rulesChanged = double.NegativeInfinity;

    private bool Deciding => !NetLink.Online(this) || Multiplayer.IsServer();

    /// <summary>The rules in force: the server's, or offline this player's settings.</summary>
    public LiftRules Rules => NetLink.Online(this) ? _rules : _rules with
    {
        Hours = _rules.Hours || Core.GameSettings.Current.LiftHours,
        Weather = _rules.Weather || Core.GameSettings.Current.LiftWeather,
    };

    /// <summary>How a lift runs since its last change, which may begin only in a moment: its time and rate are <see cref="TimeOf"/> and <see cref="RateOf"/>.</summary>
    public LiftRun RunOf(RopewayLine line) => _runs.TryGetValue(line.Id, out var known) ? known.Run : LiftRun.Normal;

    /// <summary>Why nobody may board it; <see cref="LiftWhy.None"/> while it is open.</summary>
    public static LiftWhy WhyClosed(RopewayLine line) =>
        Instance is { } s && s._runs.TryGetValue(line.Id, out var known) && !known.Run.Open ? known.Why : LiftWhy.None;

    /// <summary>A lift's own time now, what <see cref="RopewayMotion"/> takes.</summary>
    public static double TimeOf(RopewayLine line) => Instance is { } s ? s._runs.TryGetValue(line.Id, out var known) ? known.TimeAt(Sim) : Sim : Sim;

    /// <summary>Its rate now, 1 at normal speed, 0 stopped.</summary>
    public static float RateOf(RopewayLine line) => Instance is { } s ? s._runs.TryGetValue(line.Id, out var known) ? known.RateAt(Sim) : 1 : 1;

    private static readonly LiftCourse Untouched = new(LiftRun.Normal, LiftWhy.None);
    /// <summary>How it ran of late, which who rides it follows from.</summary>
    public static LiftCourse CourseOf(RopewayLine line) => Instance is { } s && s._runs.TryGetValue(line.Id, out var known) ? known : Untouched;

    /// <summary>Whether anybody may board it.</summary>
    public static bool IsOpen(RopewayLine line) => Instance?.RunOf(line).Open ?? true;

    /// <summary>Deciding peer: does <paramref name="order"/> to a lift (<see cref="LiftDesk.Order"/>).</summary>
    public void Do(RopewayLine line, LiftOrder order)
    {
        if (!Deciding) return;
        if (Desk(line).Order(order, Sim)) _unsent.Add(line.Id);
        Flush();
    }

    /// <summary>
    /// A player runs the lift whose station they stand at: decided here, or asked of the server. A bot's body on the server
    /// calls it too.
    /// </summary>
    public void Ask(RopewayLine line, LiftOrder order)
    {
        if (Deciding) Do(line, order);
        else RpcId(1, MethodName.Asked, line.Id, (byte)order);
    }

    /// <summary>Whether this client's player may run lifts.</summary>
    public bool MayRun => !NetLink.Online(this) || !Rules.AdminsOnly || Core.Permissions.IsAdmin;

    /// <summary>Server: whether a peer is an admin (<c>ChatManager.IsAdminPeer</c>).</summary>
    public Func<long, bool>? IsAdmin { get; set; }

    /// <summary>How near a station whoever runs the lift must be, m.</summary>
    private const float AskReach = 60;

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Asked(int id, byte order)
    {
        if (!Multiplayer.IsServer() || !Enum.IsDefined((LiftOrder)order)) return;
        long peer = Multiplayer.GetRemoteSenderId();
        if (_rules.AdminsOnly && IsAdmin?.Invoke(peer) != true) return;
        foreach (var node in GetTree().GetNodesInGroup(Player.FootPlayer.Group))
        {
            if (node is not Player.FootPlayer p || p.GetMultiplayerAuthority() != peer || p.Name != PlayerReplication.NodeName(peer)) continue;
            var (e, n, _) = p.Global.Lv95;
            if (Find(id, e, n) is not { } line || Math.Min(ToStation(line, false, e, n), ToStation(line, true, e, n)) > AskReach) return;
            Do(line, (LiftOrder)order);
            GD.Print($"[ropeways] {peer} ran {Called(line)}: {(LiftOrder)order}");
            return;
        }
    }

    /// <summary>How far a place is from the end of a line's cable, flat, m.</summary>
    internal static double ToStation(RopewayLine line, bool top, double e, double n)
    {
        var (le, ln, _, _, _) = line.At(top ? line.Length : 0);
        return Core.GlobalPos.HorizontalDistance(le, ln, e, n);
    }

    private LiftDesk Desk(RopewayLine line)
    {
        if (!_desks.TryGetValue(line.Id, out var desk)) _desks[line.Id] = desk = new LiftDesk(line);
        desk.Line = line;
        return desk;
    }

    public override void _Process(double delta)
    {
        if (!Deciding) return;
        _sinceJudged += delta;
        if (_sinceJudged >= JudgeSeconds)
        {
            _sinceJudged = 0;
            var rules = Rules;
            if (rules.Any || _desks.Count > 0) Judge(rules);
        }
        if (_desks.Count == 0) return;
        double sim = Sim;
        foreach (var (id, desk) in _desks)
        {
            var (aboard, shutIn) = desk.Run.Open ? default : InCabins(desk.Line);
            if (desk.Tick(sim, aboard, shutIn)) _unsent.Add(id);
        }
        Flush();
    }

    /// <summary>What the hours and the wind say of the lifts round every player, and of those that have a desk already.</summary>
    private void Judge(in LiftRules rules)
    {
        double sim = Sim;
        bool settled = sim - _rulesChanged > Settling;
        if (rules.Any)
            foreach (var node in GetTree().GetNodesInGroup(Player.FootPlayer.Group))
            {
                if (node is not Player.FootPlayer p) continue;
                var (e, n, _) = p.Global.Lv95;
                foreach (var line in Near(e, n))
                    if (!_desks.ContainsKey(line.Id) && Desk(line).Judge(rules, WorldClock.CurrentHour, GustOver(line), sim, settled && !Ridden(line.Id)))
                        _unsent.Add(line.Id);
            }
        foreach (var (id, desk) in _desks)
            if (desk.Judge(rules, WorldClock.CurrentHour, GustOver(desk.Line), sim)) _unsent.Add(id);
    }

    private bool Ridden(int id)
    {
        foreach (var node in GetTree().GetNodesInGroup(Player.FootPlayer.Group))
            if (node is Player.FootPlayer p && (p.LiftLine == id || CabinHost.Parse(p.DeckOn)?.Line == id)) return true;
        return false;
    }

    /// <summary>Whether somebody is in one of a lift's cabins (#2341), and whether one of those cabins has its doors shut.</summary>
    private static (bool Aboard, bool ShutIn) InCabins(RopewayLine line)
    {
        bool aboard = false;
        if (!line.Cabin) return default;
        foreach (var p in Player.FootPlayer.InTree)
        {
            if (!IsInstanceValid(p) || CabinHost.Parse(p.DeckOn) is not { } on || on.Line != line.Id) continue;
            aboard = true;
            if (RopewayMotion.Doors(line, on.Carrier, TimeOf(line)) <= CabinShape.Passable) return (true, true);
        }
        return (aboard, false);
    }

    /// <summary>The gusts now at a lift's top station, m/s.</summary>
    public static float GustOver(RopewayLine line) =>
        Snow.SnowService.Instance is { } snow ? snow.Today.GustAt(snow.Hour, line.Alt[^1]) : 0;

    /// <summary>Takes over the changed desks' runs and sends them, all in one message.</summary>
    private void Flush()
    {
        if (_unsent.Count == 0) return;
        foreach (int id in _unsent) Take(id, _desks[id].Run, _desks[id].Why);
        if (NetLink.Online(this)) Rpc(MethodName.Runs, Pack(_unsent.ConvertAll(id => (id, _runs[id]))));
        _unsent.Clear();
    }

    private void Take(int id, in LiftRun run, LiftWhy why) => _runs[id] = LiftCourse.After(_runs.GetValueOrDefault(id), run, why);

    private static byte[] Pack(List<(int Id, LiftCourse Course)> runs)
    {
        var bytes = new byte[runs.Count * RunBytes];
        int o = 0;
        foreach (var (id, course) in runs)
        {
            Write(bytes.AsSpan(o, RunBytes), id, course.Run, course.Why);
            o += RunBytes;
        }
        return bytes;
    }

    private void SetRules(LiftRules rules)
    {
        _rules = rules;
        _rulesChanged = Sim;
        _sinceJudged = JudgeSeconds;
        if (NetLink.Online(this)) Rpc(MethodName.RulesAre, rules.Wire);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RulesAre(byte wire) => _rules = LiftRules.FromWire(wire);

    /// <summary>Server: tells a newly connected peer how the lifts that were changed run.</summary>
    public void SendTo(long peerId)
    {
        if (!Multiplayer.IsServer()) return;
        RpcId(peerId, MethodName.RulesAre, _rules.Wire);
        // each lift's runs from the oldest somebody may still ride under: taken in turn they make the same course
        var all = new List<(int Id, LiftCourse Course)>();
        foreach (var (id, course) in _runs)
            foreach (var one in course.History())
                if (one.Run != LiftRun.Normal) all.Add((id, one));
        if (all.Count > 0) RpcId(peerId, MethodName.Runs, Pack(all));
    }

    private static void Write(Span<byte> to, int id, in LiftRun run, LiftWhy why)
    {
        BinaryPrimitives.WriteInt32LittleEndian(to, id);
        BinaryPrimitives.WriteDoubleLittleEndian(to[4..], run.At);
        BinaryPrimitives.WriteDoubleLittleEndian(to[12..], run.Lift);
        BinaryPrimitives.WriteSingleLittleEndian(to[20..], run.From);
        BinaryPrimitives.WriteSingleLittleEndian(to[24..], run.To);
        to[28] = (byte)((run.Open ? 1 : 0) | (int)why << 1);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Runs(byte[] bytes)
    {
        for (int o = 0; o + RunBytes <= bytes.Length; o += RunBytes)
        {
            var b = bytes.AsSpan(o, RunBytes);
            Take(BinaryPrimitives.ReadInt32LittleEndian(b), new LiftRun(BinaryPrimitives.ReadDoubleLittleEndian(b[4..]),
                BinaryPrimitives.ReadDoubleLittleEndian(b[12..]), BinaryPrimitives.ReadSingleLittleEndian(b[20..]),
                BinaryPrimitives.ReadSingleLittleEndian(b[24..]), (b[28] & 1) != 0), (LiftWhy)(b[28] >> 1 & 3));
        }
    }

    /// <summary>
    /// <c>/lift</c>: how the nearest lift's station within 100 m of <paramref name="world"/> runs, or, for who may change it,
    /// <c>open</c>, <c>close</c>, <c>stop</c> (it starts again by itself) or <c>slow</c>; <c>hours</c>, <c>weather</c> and
    /// <c>control</c> are every lift's rules (<see cref="LiftRules"/>). Returns the chat reply.
    /// </summary>
    public string Command(string args, Vector3 world, bool mayChange, out bool changed)
    {
        changed = false;
        if (RuleWords(args, mayChange, out changed) is { } said) return said;
        if (Nearest(world, 100) is not { } line) return "No lift within 100 m (or its line is still loading: ask again).";
        string word = args.Trim();
        if (word.Length > 0)
        {
            if (!mayChange) return "Running a lift is an admin command.";
            if (!Enum.TryParse<LiftOrder>(word, true, out var order) || !Enum.IsDefined(order) || char.IsDigit(word[0])) return Usage;
            Do(line, order);
            changed = true;
        }
        var p = line.Profile;
        string name = Called(line);
        return string.Create(CultureInfo.InvariantCulture,
            $"{char.ToUpperInvariant(name[0])}{name[1..]} is {State(line)}: {line.Length:0} m, {p.LineSpeed:0.0} m/s, {p.RideTime / 60:0.0} min, one every {p.Interval:0} s.");
    }

    private const string Usage = "/lift [open | close | stop | slow | hours on/off | weather on/off | control everybody/admins]";

    /// <summary>"closed", and why.</summary>
    public static string Closed(RopewayLine line) => WhyClosed(line) switch
    {
        LiftWhy.Hours => string.Create(CultureInfo.InvariantCulture, $"closed until {Clock(LiftTimes.Hours(line.Kind).From)}"),
        LiftWhy.Wind => "closed for strong wind",
        _ => "closed",
    };

    /// <summary>"open, running", "closed for strong wind, emptying": how it runs, in words.</summary>
    public static string State(RopewayLine line)
    {
        var run = Instance?.RunOf(line) ?? LiftRun.Normal;
        string does = run.To <= 0 ? "stopped" : !run.Open ? "bringing up the last riders" : run.To < 1 ? "running slowly" : "running";
        return $"{(run.Open ? "open" : Closed(line))}, {does}";
    }

    private static string Clock(double hour) => string.Create(CultureInfo.InvariantCulture, $"{(int)hour:00}:{(int)Math.Round(hour % 1 * 60):00}");

    /// <summary><c>/lift hours|weather|control</c>: the reply, or null when the words are not a rule's.</summary>
    private string? RuleWords(string args, bool mayChange, out bool changed)
    {
        changed = false;
        var words = args.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || words[0] is not ("hours" or "weather" or "control")) return null;
        var rules = Rules;
        if (words.Length > 1)
        {
            if (!mayChange) return "The lifts' rules are an admin's.";
            LiftRules? next = (words[0], words[1]) switch
            {
                ("hours", "on" or "off") => rules with { Hours = words[1] == "on" },
                ("weather", "on" or "off") => rules with { Weather = words[1] == "on" },
                ("control", "everybody" or "admins") => rules with { AdminsOnly = words[1] == "admins" },
                _ => null,
            };
            if (next is not { } set) return Usage;
            if (!NetLink.Online(this))
            {
                // offline they are the player's own settings, saved with the rest
                Core.GameSettings.Current.LiftHours = set.Hours;
                Core.GameSettings.Current.LiftWeather = set.Weather;
            }
            SetRules(set);
            rules = set;
            changed = true;
        }
        return words[0] switch
        {
            "hours" => rules.Hours ? "Lifts keep opening hours: ski lifts by day, cable cars into the evening." : "Lifts are open day and night.",
            "weather" => rules.Weather ? "Wind slows the lifts, and a storm closes them." : "Lifts run in any weather.",
            _ => rules.AdminsOnly ? "Only admins run the lifts from their control cabins." : "Anybody may run a lift from its control cabin.",
        };
    }

    /// <summary>The line with a station within <paramref name="reach"/> m of a world point, either end, the nearest such (its block loaded).</summary>
    public RopewayLine? Nearest(Vector3 world, float reach)
    {
        if (_ground?.Origin is not { } origin) return null;
        var (e, n) = origin.ToLv95(world);
        RopewayLine? best = null;
        double bestD = reach;
        foreach (var line in Near(e, n))
            foreach (bool top in new[] { false, true })
            {
                double d = ToStation(line, top, e, n);
                if (d < bestD) { bestD = d; best = line; }
            }
        return best;
    }
}
