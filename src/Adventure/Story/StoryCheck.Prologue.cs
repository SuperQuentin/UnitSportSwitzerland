using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Phone;
using UnitSport.Player;

namespace UnitSport.Adventure.Story;

/// <summary>
/// <c>--prologuecheck [keep|forget]</c> (#2659): the main story from its first step to its end, on the real region (the terrain
/// given), offline, step by step as the server asks for them: it goes to each place, plays each talk, sees every cutscene to its
/// end, walks Sepp down to the ice at a run with the time told, takes the photo, answers <c>keep</c> or <c>forget</c>. Every
/// cast member must stand on open ground. Windowed: a picture of each shot and talk (<c>test_output/story_*.png</c>).
/// <c>--prologue-from p2|p3</c> starts at a later mission. <c>--prologue-quick</c> skips the cutscenes and the walk.
/// <c>--prologue-again</c>: after "forget", the story started anyway and played to its other end.
/// </summary>
public partial class StoryCheck
{
    public static bool Prologue => CmdArgs.Has("--prologuecheck");

    private readonly HashSet<string> _looked = new(StringComparer.Ordinal);
    private FootPlayer? _walker;

    private async Task PlayPrologue()
    {
        string tin = CmdArgs.Value("--prologuecheck") == "forget" ? "forget" : "keep";
        bool quick = CmdArgs.Has("--prologue-quick");
        var chain = StoryCatalog.Main;
        if (CmdArgs.Value("--prologue-from") is { } from)
        {
            foreach (var m in chain.Missions)
            {
                if (m.Id == "story-" + from) break;
                Q.Done[m.Id] = 1;
            }
            Svc.Progress(Local)?.Touch(QuestsProgress.Section);
            await Seconds(1);
        }
        Story.Overheard += l => GD.Print($"{Log} said on the way: {l.Text}");
        double began = RealClock.Now;
        await PlayOn(tin, quick);
        var line = chain.Journal(Q)?.Line;
        if (tin == "forget")
        {
            Expect(chain.Ended(Q)?.Id == "forgotten" && line == "The story is over. You handed it in.", $"the walk-away ending ({line})");
            if (CmdArgs.Has("--prologue-again"))
            {
                long cash = Bank.Instance?.Balance ?? 0;
                Expect(Story.Resume(Local, chain.Id) == null, "started again from the Journal");
                await Seconds(1);
                await PlayOn("keep", quick);
                Expect(chain.Ended(Q) == null && chain.Journal(Q)?.Line == chain.DoneLine, "its other end reached");
                Expect((Bank.Instance?.Balance ?? 0) == cash, $"and not paid twice ({cash} -> {Bank.Instance?.Balance})");
            }
        }
        else Expect(chain.Ended(Q) == null && line == chain.DoneLine, $"the way on is told ({line})");
        Expect(Story.Next == null, $"no marker is left ({Story.Next?.Line})");
        GD.Print(FormattableString.Invariant($"{Log} the prologue took {(RealClock.Now - began) / 60:F1} min"));
    }

    private async Task PlayOn(string tin, bool quick)
    {
        var chain = StoryCatalog.Main;
        while (chain.Next(Q) is { } mission && _failures < 12)
        {
            GD.Print($"{Log} ---- {mission.Id} {mission.Title}");
            await Until(() => Story.Next != null, 5);
            var start = (AreaTarget)mission.Story!.StartAt;
            await Go(start);
            if (!await Until(() => Q.Active.ContainsKey(mission.Id), 15)) { Fail($"{mission.Id} does not start at {start.Name}"); return; }
            double from = RealClock.Now;
            while (Q.Active.TryGetValue(mission.Id, out var state) && _failures < 12)
            {
                int at = state.Step;
                var step = mission.Steps[at];
                GD.Print(FormattableString.Invariant($"{Log} {mission.Id} step {at}: {step.Line} ({RealClock.Now - from:F0} s in)"));
                await PlayStep(mission, step, tin, quick);
                if (!await Until(() => !Q.Active.TryGetValue(mission.Id, out var now) || now.Step != at, 20))
                {
                    Fail($"{mission.Id} step {at} does not end ({step.Line})");
                    return;
                }
            }
            Expect(Q.Done.ContainsKey(mission.Id), $"{mission.Id} is done after {(RealClock.Now - from) / 60:F1} min");
        }
    }

    private async Task PlayStep(QuestDef mission, Step step, string tin, bool quick)
    {
        switch (step)
        {
            case ReachStep { At: AreaTarget at }: await Go(at); break;
            case EscortNpcStep escort:
                if (quick) await Lead(escort.At);
                else await WalkDown(escort.At);
                break;
            case TalkStep talk:
                await Beside(mission, talk.Cast, talk.Scene);
                Expect(await Until(() => StoryDialogue.Instance!.Leads, 15), $"the talk with {talk.Cast} begins");
                await Seconds(0.8);
                Picture($"{talk.Scene}");
                await Talk(talk.Scene);
                break;
            case ChoiceStep choice:
                await Beside(mission, choice.Cast ?? "", "choice");
                Expect(await StoryTalkDriver.ToQuestion(this, 30), "the choice is asked");
                await Seconds(1.5);
                Picture("choice");
                Expect(StoryDialogue.Instance!.PickRow(Array.IndexOf(choice.Options, tin)), $"the answer is {tin}");
                break;
            case CutsceneStep cut: await Watch(cut.Cutscene, quick); break;
            case RephotoStep photo:
                await TakeRealPhoto(photo.Photo);
                PhoneController.Instance?.PutAway();
                await Seconds(1);
                break;
            default: Fail($"nobody plays {step}"); break;
        }
    }

    /// <summary>Goes on through a talk; a question gets the first answer the first time, so every line path is short.</summary>
    private async Task Talk(string scene)
    {
        int asked = 0;
        while (await StoryTalkDriver.ToQuestion(this, 30))
        {
            if (asked++ == 0) Picture($"{scene}_q");
            StoryDialogue.Instance!.PickRow(0);
            await Seconds(0.1);
            if (!StoryDialogue.Instance.Leads) break;
        }
        Expect(!StoryDialogue.Instance!.Leads, $"{scene} comes to its end");
    }

    private async Task Watch(string id, bool quick)
    {
        var film = StoryCutscenePlayer.Instance!;
        var scene = StoryCutscenes.Get(id)!;
        if (!await Until(() => film.Scene == id && film.Now == StoryCutscenePlayer.Phase.Playing && film.At > 0, 60)) { Fail($"{id} does not play ({film.Scene}, {film.Now})"); return; }
        for (int i = 0; i < scene.Shots.Length; i++)
        {
            double at = scene.Timing.StartOf(i) + scene.Timing.LengthOf(i) * 0.55;
            if (!await Until(() => film.At >= at || film.Scene != id, scene.Seconds + 10) || film.Scene != id) { Fail($"{id} stops before shot {i + 1}"); return; }
            Picture($"{id}_{i + 1}");
            if (scene.Marks.Length > 0) Standing(id, scene, film);
            if (quick) break;
        }
        if (quick) { film.SkipAsked(); film.SkipAsked(); }
        Expect(await Until(() => film.Scene != id, scene.Seconds + 10), $"{id} ends");
        if (scene.EndsAt is { } end)
        {
            Expect(await Until(() => Me is { } me && me.IsOnFloor() && me.Global.HorizontalDistanceTo(GlobalPos.FromLv95(end.E, end.N, me.Global.Alt)) < 25, 60), $"put down at {end.Name} ({Me?.Global})");
            await Seconds(1.5);
            Picture($"{id}_after");
        }
    }

    /// <summary>The cutscene's figures stand clear of walls.</summary>
    private void Standing(string id, StoryCutscene scene, StoryCutscenePlayer film)
    {
        foreach (var m in scene.Marks)
            if (StoryCast.Get(m.Who) is not { IsProp: true } && film.On(m.Who) is { Visible: true } node && _looked.Add($"{id}/{m.Who}"))
                Clear(node.GlobalPosition, $"{id}: {m.Who}");
    }

    private void Clear(Vector3 feet, string who)
    {
        var space = GetViewport().World3D.DirectSpaceState;
        var query = new PhysicsShapeQueryParameters3D
        {
            Shape = new CapsuleShape3D { Radius = 0.25f, Height = 1.2f }, Transform = new Transform3D(Basis.Identity, feet + Vector3.Up * 1.25f),
            Exclude = Me is { } me ? [me.GetRid()] : [],
        };
        var hits = space.IntersectShape(query, 4);
        Expect(hits.Count == 0, $"{who} stands clear ({string.Join(", ", hits.Select(h => (h["collider"].AsGodotObject() as Node)?.Name.ToString() ?? "?"))})");
    }

    /// <summary>In front of a cast member, facing them, two metres off.</summary>
    private async Task Beside(QuestDef mission, string cast, string scene)
    {
        if (cast.Length == 0) return;
        var actor = mission.Story!.Actors.First(a => a.Cast == cast && a.On(Q.Active[mission.Id].Step));
        if (!await Until(() => Story.ShownMissionCast(cast) != null, 10)) { Fail($"{cast} is not shown"); return; }
        var at = Story.ShownMissionCast(cast)!.At.Lv95;
        double turn = Mathf.DegToRad(actor.Heading);
        await Go(new AreaTarget(cast, at.E + 2 * Math.Sin(turn), at.N + 2 * Math.Cos(turn), 1));
        if (!await Until(() => StoryActors.Instance?.Undirected(cast) != null, 20)) { Fail($"{cast} is not drawn"); return; }
        var node = StoryActors.Instance!.Undirected(cast)!;
        Clear(node.GlobalPosition, $"{mission.Id}/{scene}: {cast}");
        var to = node.GlobalPosition - Me!.GlobalPosition;
        Me.LookYaw = Mathf.Atan2(-to.X, -to.Z);
    }

    /// <summary>To a place: a step when it is near, else a jump, and the ground there waited for.</summary>
    private async Task Go(AreaTarget at)
    {
        var here = Me!.Global;
        if (here.HorizontalDistanceTo(GlobalPos.FromLv95(at.E, at.N, here.Alt)) < 60) { await GoTo(at); await Until(() => Me!.IsOnFloor(), 10); return; }
        bool landed = false;
        void Landed() => landed = true;
        Teleporter.Arrived += Landed;
        Teleporter.Instance!.TeleportTo(at.E, at.N, at.Name);
        await Until(() => landed && Me!.IsOnFloor(), 120);
        Teleporter.Arrived -= Landed;
        if (Windowed) await Settled();
    }

    /// <summary>Follower and all in steps of 25 m.</summary>
    private async Task Lead(AreaTarget to)
    {
        for (int i = 0; i < 200; i++)
        {
            var (e, n, _) = Me!.Global.Lv95;
            double de = to.E - e, dn = to.N - n, d = Math.Sqrt(de * de + dn * dn);
            double k = Math.Min(1, 25 / Math.Max(1, d));
            await GoTo(new AreaTarget("on", e + de * k, n + dn * k, 1));
            if (d < 25) break;
        }
    }

    /// <summary>The way down as a player runs it: from where the cutscene ends, by the easy side, to the last rock before the ice.</summary>
    private static readonly (double E, double N)[] Way = [(2648810, 1141090), (2648670, 1141300), (2648580, 1141630)];

    private async Task WalkDown(AreaTarget to)
    {
        double from = GameClock.Now;
        int point = 0, stuck = 0, picture = 0;
        double best = double.MaxValue, since = from, walked = 0;
        var last = Me!.Global;
        float steepest = 0;
        Input.ActionPress(PlayerInput.MoveForward);
        Input.ActionPress(PlayerInput.Sprint);
        while (GameClock.Now - from < 900)
        {
            _walker = Me!;
            var (e, n, alt) = _walker.Global.Lv95;
            var (toE, toN) = point < Way.Length ? Way[point] : (to.E, to.N);
            double d = Math.Sqrt((toE - e) * (toE - e) + (toN - n) * (toN - n));
            if (d < (point < Way.Length ? 20 : 5)) { if (point++ >= Way.Length) break; best = double.MaxValue; continue; }
            var goal = _walker.GlobalPosition + _walker.Origin!.Frame.WorldOfEnu(_walker.Global, new Vector3((float)(toE - e), 0, -(float)(toN - n)));
            var dir = goal - _walker.GlobalPosition;
            _walker.LookYaw = Mathf.Atan2(-dir.X, -dir.Z);
            if (d < best - 1) (best, since) = (d, GameClock.Now);
            if (GameClock.Now - since > 6)
            {
                stuck++;
                GD.Print(FormattableString.Invariant($"{Log} stuck at {e:F0}/{n:F0}, {alt:F0} m, on the way to point {point}"));
                await GoTo(new AreaTarget("past", e + (toE - e) / d * 8, n + (toN - n) / d * 8, 1));
                (best, since) = (double.MaxValue, GameClock.Now);
            }
            double step = _walker.Global.HorizontalDistanceTo(last.WithAlt(_walker.Global.Alt));
            if (step > 5)
            {
                steepest = Mathf.Max(steepest, (float)Mathf.RadToDeg(Math.Atan2(Math.Abs(_walker.Global.Alt - last.Alt), step)));
                walked += step;
                last = _walker.Global;
            }
            if (GameClock.Now - from > picture * 45) Picture($"way_{++picture}");
            await Seconds(0.1);
        }
        Input.ActionRelease(PlayerInput.MoveForward);
        Input.ActionRelease(PlayerInput.Sprint);
        double took = GameClock.Now - from;
        GD.Print(FormattableString.Invariant($"{Log} the way down: {walked:F0} m in {took:F0} s, steepest {steepest:F0}°, stuck {stuck} times"));
        Expect(took is > 100 and < 330 && stuck == 0, $"the way down is a walk of two to five and a half minutes, never stuck ({took:F0} s, {stuck})");
    }

    private void Picture(string name)
    {
        if (Windowed) GD.Print($"{Log} shot {Shot("prologue_" + name.Replace('.', '_'))}");
    }
}
