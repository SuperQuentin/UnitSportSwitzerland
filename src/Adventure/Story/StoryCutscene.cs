using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Cinema;
using Key = UnitSport.Cinema.Key;

namespace UnitSport.Adventure.Story;

// Data and timing only (Godot's maths, no nodes): linked into the unit tests (docs/notes/adventure/story-cutscenes.md).

/// <summary>What a figure of a cutscene does with its body while it stands.</summary>
public enum CutPose
{
    Stand,
    /// <summary>The right hand forward at the waist: showing or handing over something.</summary>
    Show,
    /// <summary>Both hands at the eyes: binoculars, a camera.</summary>
    Look,
    /// <summary>The hand low and forward: taking something from the ground.</summary>
    Reach,
    /// <summary>The hand at the mouth: a sip, a held breath.</summary>
    Drink,
    /// <summary>Reading something held in both hands: a phone, a letter.</summary>
    Read,
    /// <summary>Sitting (on a chair or a wall the place has: the figure alone, at a chair's height).</summary>
    Sit,
}

/// <summary>
/// Where a cutscene is staged. Its points are metres on this stage: right, up (over the stage's own ground), back (behind its
/// middle, so ahead is negative), the same three as <see cref="Pt.On(string, float, float, float)"/>.
/// At a place, ahead along a true compass bearing; or at a cast member's place as the mission put it, ahead the way it faces.
/// </summary>
public sealed record CutStage
{
    public TargetRef? At { get; private init; }
    public string? Cast { get; private init; }
    /// <summary>Ahead's bearing from true north, degrees; with <see cref="Cast"/>, from the way the cast member faces.</summary>
    public float Heading { get; private init; }

    public static CutStage Place(TargetRef at, float heading = 0) => new() { At = at, Heading = heading };
    /// <summary>At the place of <paramref name="cast"/>, an actor of the mission on this step.</summary>
    public static CutStage Of(string cast, float turned = 0) => new() { Cast = cast, Heading = turned };
}

/// <summary>Where someone stands when the cutscene begins: metres right and back on the stage, facing <paramref name="Heading"/> degrees from the stage's ahead (90: its right).</summary>
public sealed record CutMark(string Who, float Right, float Back, float Heading = 0)
{
    /// <summary>Metres over the stage's own ground, in the air (a cabin on its cable); null: on the ground there.</summary>
    public float? Up { get; init; }
}

/// <summary>
/// Something a figure does, <paramref name="T"/> seconds into its shot: made with <see cref="Put"/>, <see cref="Walk"/>,
/// <see cref="Turn"/>, <see cref="Face"/>, <see cref="Pose"/>, <see cref="Hide"/>, <see cref="Show"/>. It holds until the next
/// one of its kind, across the cuts.
/// </summary>
public sealed record CutAct(double T, string Who)
{
    public (float Right, float Back)? To { get; private init; }
    /// <summary>The height it has there (<see cref="CutMark.Up"/>); null: as before.</summary>
    public float? Up { get; init; }
    /// <summary>Metres a second to <see cref="To"/>; 0: there at once.</summary>
    public float Speed { get; private init; }
    public float? Heading { get; private init; }
    public string? Toward { get; private init; }
    public CutPose? Holds { get; private init; }
    public bool? Seen { get; private init; }
    public bool Startles { get; private init; }

    /// <summary>There at once, facing a way: a new place for a new shot.</summary>
    public static CutAct Put(double t, string who, float right, float back, float heading) => new(t, who) { To = (right, back), Heading = heading };
    public static CutAct Walk(double t, string who, float right, float back, float speed = 1.4f) => new(t, who) { To = (right, back), Speed = speed };
    public static CutAct Turn(double t, string who, float heading) => new(t, who) { Heading = heading };
    /// <summary>Turns to someone with a place on the stage, and keeps facing them.</summary>
    public static CutAct Face(double t, string who, string toward) => new(t, who) { Toward = toward };
    public static CutAct Pose(double t, string who, CutPose pose) => new(t, who) { Holds = pose };
    /// <summary>The choughs at their feet go up, all at once (Anna's, and the empty bench's). No mark needed.</summary>
    public static CutAct Startle(double t, string who) => new(t, who) { Startles = true };
    public static CutAct Hide(double t, string who) => new(t, who) { Seen = false };
    public static CutAct Show(double t, string who) => new(t, who) { Seen = true };
}

/// <summary>A line of a shot, by a cast member, the player (<see cref="StoryScene.You"/>) or nobody (empty: a narrator). It follows the one before it.</summary>
public sealed record CutLine(string Speaker, string Text)
{
    /// <summary>Seconds into the shot; NaN: right after the line before (the first: at once).</summary>
    public double At { get; init; } = double.NaN;
    /// <summary>A silence before it, seconds.</summary>
    public double Wait { get; init; }
}

/// <summary>One shot: how the camera moves, who says and does what. It lasts <see cref="Seconds"/>, or as long as its lines.</summary>
public sealed record CutShot : ICameraMove
{
    /// <summary>0: until its last line has been read, and <see cref="CutTiming.TailSeconds"/> more.</summary>
    public double Seconds { get; init; }
    public required IReadOnlyList<Key> Keys { get; init; }
    public double KeysFrom { get; init; }
    public float Smooth { get; init; }
    public float Shake { get; init; }
    public CutLine[] Lines { get; init; } = [];
    public CutAct[] Acts { get; init; } = [];
    /// <summary>A card over the picture: a place and time, a title (<see cref="CardTitle"/>: large, in the middle).</summary>
    public string? Card { get; init; }
    public string? CardSub { get; init; }
    public bool CardTitle { get; init; }
    /// <summary>An old photo's id: its print is the whole picture of this shot (#2662), black round it.</summary>
    public string? Picture { get; init; }
    /// <summary>Seconds from black at its start, to black at its end.</summary>
    public double FadeIn { get; init; }
    public double FadeOut { get; init; }
}

/// <summary>
/// A cutscene of the story (#2622), what a <c>CutsceneStep(id)</c> plays: a stage, who stands where, its shots. The people are the
/// mission's actors on that step by their cast ids, and the players: <see cref="You"/> (the attempt's host) and
/// <see cref="Friends"/> (whoever helps; not there when nobody does, so no camera counts on them). An actor without a mark or an
/// act stays as the mission has it. Written like the talks: <c>docs/notes/adventure/story-cutscenes.md</c>.
/// </summary>
public sealed record StoryCutscene(string Id, CutStage Stage, CutShot[] Shots)
{
    public const string You = StoryScene.You;
    public static readonly string[] Friends = ["friend1", "friend2", "friend3"];

    public CutMark[] Marks { get; init; } = [];
    /// <summary>Where the players are put down when it is over, seen or skipped (#2659): a stretch of the way the story leaves out. Null: where they were.</summary>
    public AreaTarget? EndsAt { get; init; }
    /// <summary>Which way they look there, degrees from true north.</summary>
    public float EndsHeading { get; init; }

    private CutTiming? _timing;
    /// <summary>When each shot, line and act comes: the same on every peer.</summary>
    public CutTiming Timing => _timing ??= new CutTiming(this);
    public double Seconds => Timing.Seconds;

    public static bool IsPlayer(string who) => who == You || Array.IndexOf(Friends, who) >= 0;

    /// <summary>What is wrong with it (unit tests); <paramref name="cast"/>: the actors its step declares, null when it is not known.</summary>
    public List<string> Problems(IReadOnlyCollection<string>? cast = null)
    {
        var bad = new List<string>();
        void Bad(string what) => bad.Add($"{Id}: {what}");
        void Known(string who, string where)
        {
            if (IsPlayer(who)) { if (!Marked(who)) Bad($"{where}: {who} has no mark"); return; }
            if (StoryCast.Get(who) == null) Bad($"{where}: nobody is called '{who}'");
            else if (cast != null && !Has(cast, who)) Bad($"{where}: {who} is not an actor of the mission on this step");
        }
        if (Shots.Length == 0) Bad("no shot");
        if (Stage.Cast is { } on) Known(on, "the stage");
        else if (Stage.At == null) Bad("no stage");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in Marks)
        {
            if (!seen.Add(m.Who)) Bad($"{m.Who} has two marks");
            Known(m.Who, "a mark");
        }
        for (int i = 0; i < Shots.Length; i++)
        {
            var s = Shots[i];
            string at = $"shot {i + 1}";
            double length = Timing.LengthOf(i);
            if (length <= 0) Bad($"{at} has no length: seconds or a line");
            if (s.Keys.Count == 0) Bad($"{at} has no camera key");
            for (int k = 0; k < s.Keys.Count; k++)
            {
                if (k > 0 && s.Keys[k].T <= s.Keys[k - 1].T) Bad($"{at}: key {k + 1} is not after key {k}");
                if (s.Keys[k].Eye.IsDirection) Bad($"{at}: key {k + 1}'s eye is a direction");
                foreach (var p in new[] { s.Keys[k].Eye, s.Keys[k].Look })
                {
                    if (p.Who is { } who)
                    {
                        Known(who, at);
                        if (Array.IndexOf(Friends, who) >= 0) Bad($"{at}: the camera follows {who}, who may not be there");
                    }
                    else if (p.Actor >= 0 || p.Route != null || p.Seat) Bad($"{at}: key {k + 1} is a trailer's point (an actor's number, a road, a cockpit)");
                }
            }
            foreach (var l in s.Lines)
            {
                if (l.Text.Length == 0) Bad($"{at}: an empty line");
                if (l.Speaker.Length > 0 && l.Speaker != You && StoryCast.Get(l.Speaker) is not { IsProp: false }) Bad($"{at}: '{l.Speaker}' cannot speak");
            }
            foreach (var l in Timing.Lines)
                if (l.Shot == i && l.To > Timing.StartOf(i) + length + 1e-6) Bad($"{at} ends before its line is read: \"{l.Line.Text}\"");
            foreach (var a in s.Acts)
            {
                Known(a.Who, at);
                if (a.T < 0 || a.T > length) Bad($"{at}: {a.Who} acts at {a.T}, outside it");
                if (a.To != null && !Marked(a.Who)) Bad($"{at}: {a.Who} walks without a mark to start from");
                if (a.Toward is { } to)
                {
                    Known(to, at);
                    if (!Marked(to) || !Marked(a.Who)) Bad($"{at}: {a.Who} turns to {to}: both need a mark");
                }
            }
            if (s.Picture is { } photo && Rewards.OldPhotos.Resolve(photo) == null) Bad($"{at}: no old photo '{photo}'");
            if (s.FadeIn + s.FadeOut > length) Bad($"{at} is all fade");
        }
        for (int i = 1; i < Timing.Lines.Length; i++)
            if (Timing.Lines[i].From < Timing.Lines[i - 1].To - 1e-6) Bad($"\"{Timing.Lines[i].Line.Text}\" comes over the line before it");
        return bad;
    }

    public bool Marked(string who)
    {
        foreach (var m in Marks) if (m.Who == who) return true;
        return false;
    }

    private static bool Has(IReadOnlyCollection<string> all, string one)
    {
        foreach (string s in all) if (s == one) return true;
        return false;
    }
}

/// <summary>Where a figure is and what it does at a moment of the cutscene, on the stage (right, back; the heading from its ahead, degrees).</summary>
public readonly record struct CutState(float Right, float Back, float Heading, float Speed, float Walked, CutPose Pose, bool Seen)
{
    /// <summary>Metres over the stage's ground; null: on the ground under it.</summary>
    public float? Up { get; init; }
}

/// <summary>
/// A cutscene laid out in time: the shots end to end, the lines by how long they take to say and read, the acts on the
/// cutscene's own clock. A pure function of the data, so the server, every player and someone who joins late agree.
/// </summary>
public sealed class CutTiming
{
    public const double TailSeconds = 0.8, LineGap = 0.35, ReadHold = 0.9;
    /// <summary>The length a player's name counts for, whoever plays: the same time on every peer.</summary>
    private const string AnyName = "Newcomer";

    public readonly record struct TimedLine(CutLine Line, int Shot, double From, double To);

    private readonly double[] _starts;
    private readonly (double T, CutAct Act)[] _acts;
    private readonly StoryCutscene _scene;

    public double Seconds { get; }
    public TimedLine[] Lines { get; }

    public CutTiming(StoryCutscene scene)
    {
        _scene = scene;
        _starts = new double[scene.Shots.Length + 1];
        var lines = new List<TimedLine>();
        var acts = new List<(double, CutAct)>();
        double t = 0;
        for (int i = 0; i < scene.Shots.Length; i++)
        {
            var shot = scene.Shots[i];
            _starts[i] = t;
            double at = 0, end = 0;
            foreach (var l in shot.Lines)
            {
                double from = (double.IsNaN(l.At) ? at : l.At) + l.Wait;
                double to = from + SecondsOf(l);
                lines.Add(new TimedLine(l, i, t + from, t + to));
                at = to + LineGap;
                end = Math.Max(end, to);
            }
            foreach (var a in shot.Acts) acts.Add((t + a.T, a));
            t += shot.Seconds > 0 ? shot.Seconds : end > 0 ? end + TailSeconds : 0;
        }
        _starts[^1] = t;
        Seconds = t;
        Lines = lines.ToArray();
        _acts = acts.ToArray();
        // in order of time, those at one moment as written
        var order = new int[_acts.Length];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        var was = (ValueTuple<double, CutAct>[])_acts.Clone();
        Array.Sort(order, (a, b) => was[a].Item1 != was[b].Item1 ? was[a].Item1.CompareTo(was[b].Item1) : a.CompareTo(b));
        for (int i = 0; i < order.Length; i++) _acts[i] = was[order[i]];
    }

    /// <summary>How long a line stands: said at its speaker's pace, never under a reading pace of 17 letters a second, and a moment more.</summary>
    public static double SecondsOf(CutLine l)
    {
        string text = l.Text.Replace(StoryScene.PlayerName, AnyName);
        return Math.Max(BabbleLine.Plan(text, StoryVoices.Of(l.Speaker)).Seconds, text.Length / 17.0) + ReadHold;
    }

    public double StartOf(int shot) => _starts[shot];
    public double LengthOf(int shot) => _starts[shot + 1] - _starts[shot];

    /// <summary>The first startle after one moment and up to another: who it is for, or null.</summary>
    public string? StartledIn(double after, double upTo)
    {
        foreach (var (at, a) in _acts) if (a.Startles && at > after && at <= upTo) return a.Who;
        return null;
    }

    /// <summary>The shot on at a time (the last one past the end).</summary>
    public int ShotAt(double t)
    {
        for (int i = _starts.Length - 2; i > 0; i--) if (t >= _starts[i]) return i;
        return 0;
    }

    /// <summary>The line on at a time, or -1.</summary>
    public int LineAt(double t)
    {
        for (int i = 0; i < Lines.Length; i++) if (t >= Lines[i].From && t < Lines[i].To) return i;
        return -1;
    }

    /// <summary>How black the picture is, 0..1.</summary>
    public float BlackAt(double t)
    {
        int i = ShotAt(t);
        var shot = _scene.Shots[i];
        double into = t - _starts[i], left = _starts[i + 1] - t, black = 0;
        if (shot.FadeIn > 0) black = Math.Max(black, 1 - into / shot.FadeIn);
        if (shot.FadeOut > 0) black = Math.Max(black, 1 - left / shot.FadeOut);
        return (float)Math.Clamp(black, 0, 1);
    }

    /// <summary>The cutscene moves this one: it has a mark, or an act (a pose, hidden).</summary>
    public bool Directs(string who)
    {
        if (_scene.Marked(who)) return true;
        foreach (var (_, a) in _acts) if (a.Who == who) return true;
        return false;
    }

    /// <summary>What a figure with a mark does at a time; null without one.</summary>
    public CutState? At(string who, double t) => At(who, t, face: true);

    private CutState? At(string who, double t, bool face)
    {
        CutMark? mark = null;
        foreach (var m in _scene.Marks) if (m.Who == who) mark = m;
        if (mark == null) return null;
        float right = mark.Right, back = mark.Back, heading = mark.Heading, speed = 0, walked = 0;
        float? up = mark.Up, upTo = mark.Up;
        (float Right, float Back)? to = null;
        double since = 0;
        float pace = 0;
        string? toward = null;
        var pose = CutPose.Stand;
        bool seen = true;
        foreach (var (at, a) in _acts)
        {
            if (at > t) break;
            if (a.Who != who) continue;
            Along(at);   // where the walk before it has come: one that ended leaves the heading to this order
            if (a.To is { } go)
            {
                upTo = a.Up ?? up;
                if (a.Speed <= 0) { (right, back) = go; up = upTo; to = null; }
                else { to = go; since = at; pace = a.Speed; toward = null; }
            }
            if (a.Heading is { } h) { heading = h; toward = null; }
            if (a.Toward is { } them) toward = them;
            if (a.Holds is { } p) pose = p;
            if (a.Seen is { } s) seen = s;
        }
        Along(t);
        if (face && toward != null && speed <= 0 && At(toward, t, face: false) is { } they)
        {
            float dr = they.Right - right, db = they.Back - back;
            if (dr * dr + db * db > 0.01f) heading = Mathf.RadToDeg(Mathf.Atan2(dr, -db));
        }
        return new CutState(right, back, heading, speed, walked, pose, seen) { Up = up };

        // moves the figure along the walk it is on, as far as it has come at a moment
        void Along(double now)
        {
            speed = 0;
            if (to is not { } end) return;
            float dr = end.Right - right, db = end.Back - back, far = Mathf.Sqrt(dr * dr + db * db);
            float gone = (float)(now - since) * pace;
            if (far > 0.01f) heading = Mathf.RadToDeg(Mathf.Atan2(dr, -db));
            if (gone >= far)
            {
                (right, back) = end;
                up = upTo;
                walked += far;
                to = null;
                return;
            }
            right += dr * gone / far;
            back += db * gone / far;
            if (up is { } u && upTo is { } v) up = u + (v - u) * gone / far;
            walked += gone;
            speed = pace;
            since = now;
        }
    }
}

/// <summary>
/// Every written cutscene by id (#2622): <see cref="Main"/> is the main story's (step 6 of #2393 writes the prologue's), beside
/// the checks' (<see cref="StoryTestChain.Cutscenes"/>).
/// </summary>
public static class StoryCutscenes
{
    /// <summary>The main story's: ids <c>p2-tin</c>, ... (mission first). See <see cref="StoryPrologue"/>.</summary>
    public static readonly StoryCutscene[] Main = StoryPrologue.Cutscenes;

    private static readonly Dictionary<string, StoryCutscene> ById = Index();

    private static Dictionary<string, StoryCutscene> Index()
    {
        var d = new Dictionary<string, StoryCutscene>(StringComparer.Ordinal);
        foreach (var s in Main) d[s.Id] = s;
        foreach (var s in StoryTestChain.Cutscenes) d[s.Id] = s;
        return d;
    }

    public static StoryCutscene? Get(string id) => ById.GetValueOrDefault(id);

    /// <summary>The cutscenes' errors, each with the actors its step declares, and the steps of <paramref name="chains"/> with none written: for the unit tests.</summary>
    public static List<string> Problems(params StoryChain[] chains)
    {
        var bad = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var set in new[] { Main, StoryTestChain.Cutscenes })
            foreach (var s in set)
            {
                if (!seen.Add(s.Id)) bad.Add($"{s.Id}: twice");
                bad.AddRange(s.Problems());
            }
        foreach (var chain in chains)
            foreach (var m in chain.Missions)
                for (int i = 0; i < m.Steps.Length; i++)
                {
                    if (m.Steps[i] is not CutsceneStep cut) continue;
                    if (Get(cut.Cutscene) is not { } scene) { bad.Add($"{m.Id}: no cutscene '{cut.Cutscene}'"); continue; }
                    var cast = new List<string>();
                    foreach (var a in StoryRules.ActorsAt(m, i)) cast.Add(a.Cast);
                    foreach (string p in scene.Problems(cast)) if (!bad.Contains(p)) bad.Add($"{m.Id}: {p}");
                }
        return bad;
    }
}

/// <summary>
/// The rules of a cutscene's shared start (#2622), the server's: everyone in the attempt says when its place is loaded; it goes
/// when all have, or <see cref="LoadSeconds"/> after the first one, and ends for everybody <see cref="GraceSeconds"/> after its
/// length at the latest. Whoever comes later joins it where it is. No terrain, menu or lost peer can hold a mission.
/// </summary>
public static class CutStart
{
    public const double LoadSeconds = 12, LeadSeconds = 0.4, GraceSeconds = 12;
    /// <summary>Real seconds a client loads at most, horizon and all, and while what stands close by is still coming.</summary>
    public const double HorizonSeconds = 15, HereSeconds = 30;

    /// <summary>
    /// How long a client keeps it black at most before it plays as it is. The long wait (a cold start: the forest is not there yet)
    /// is only for the host, so for whoever is alone: a helper is ready after <see cref="HorizonSeconds"/>, and with it the server
    /// starts at most <see cref="LoadSeconds"/> later, so that nobody comes more than 3 s late into a scene begun without them.
    /// </summary>
    public static double LoadMost(bool host, bool here) => host && !here ? HereSeconds : HorizonSeconds;

    /// <summary>With less than this left, someone who comes late does not begin it.</summary>
    public const double WorthSeconds = 2;

    /// <summary>Time to go: all <paramref name="waiting"/> ready, or the first ready one has waited long enough.</summary>
    public static bool Goes(int ready, int waiting, double firstReadyAt, double now) =>
        ready > 0 && (ready >= waiting || now - firstReadyAt >= LoadSeconds);

    public static bool Over(double wentAt, double seconds, double now) => now - wentAt > LeadSeconds + seconds + GraceSeconds;
}
