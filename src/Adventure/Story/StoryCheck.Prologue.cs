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
/// <c>--prologue-from p2|p3</c> starts at a later mission, the ones before it done (online the server is given it too, and hands
/// it to whoever is new in its <c>--adventure-dir</c>); <c>--prologue-to p1|p2</c> ends after an earlier one. <c>--prologue-quick</c> skips the cutscenes and the walk.
/// <c>--prologue-scout &lt;file&gt;</c>: orders read from a file while the game runs (<see cref="Scout"/>), to stage the scenes.
/// Online with a helper: <c>tools/prologuenetcheck.sh</c>.
/// <c>--prologue-places &lt;leaves&gt;</c>: only whether each place of the cast is clear on the built map (<see cref="StandAll"/>).
/// <c>--prologue-again</c>: after "forget", the story started anyway and played to its other end.
/// </summary>
public partial class StoryCheck
{
    public static bool Prologue => CmdArgs.Has("--prologuecheck");

    private readonly HashSet<string> _looked = new(StringComparer.Ordinal);

    /// <summary>The missions this run plays: all, or those <c>--prologue-from</c> and <c>--prologue-to</c> leave.</summary>
    private static List<QuestDef> Played()
    {
        var all = StoryCatalog.Main.Missions.ToList();
        int from = CmdArgs.Value("--prologue-from") is { } f ? all.FindIndex(m => m.Id == "story-" + f) : 0;
        int to = CmdArgs.Value("--prologue-to") is { } t ? all.FindIndex(m => m.Id == "story-" + t) : all.Count - 1;
        if (from < 0 || to < from) throw new ArgumentException("--prologue-from and --prologue-to take p1, p2 or p3, in that order");
        return all.GetRange(from, to - from + 1);
    }

    /// <summary>With <c>--prologue-from</c>: the missions before it are done.</summary>
    public static void StartFrom(QuestsProgress quests)
    {
        if (CmdArgs.Value("--prologue-from") is null) return;
        string first = Played()[0].Id;
        foreach (var m in StoryCatalog.Main.Missions.TakeWhile(m => m.Id != first)) quests.Done[m.Id] = 1;
    }

    private async Task PlayPrologue()
    {
        string tin = CmdArgs.Value("--prologuecheck") == "forget" ? "forget" : "keep";
        bool quick = CmdArgs.Has("--prologue-quick");
        var chain = StoryCatalog.Main;
        var played = Played();
        if (!Permissions.Online)
        {
            StartFrom(Q);
            Svc.Progress(Local)?.Touch(QuestsProgress.Section);
            await Seconds(1);
        }
        else Expect(await Until(() => chain.Next(Q)?.Id == played[0].Id, 60), $"the server has this player at {played[0].Id} ({chain.Next(Q)?.Id})");
        if (CmdArgs.Value("--prologue-places") is { } leaves) { await StandAll(leaves); return; }
        Story.Overheard += l => GD.Print($"{Log} said on the way: {l.Text}");
        double began = RealClock.Now;
        if (CmdArgs.Has("--prologue-help"))
        {
            await Help();
            return;
        }
        if (Permissions.Online)
        {
            Expect(await Until(() => Other() != null, 300), "the helper is on the server");
            await Seconds(3);
            // the helper answers once they stand: a player without a map waits for the server's ground first, longer than an invite lasts
            bool together = false;
            for (int i = 0; i < 6 && !together; i++)
            {
                Chat!.Send("/party invite Tom");
                together = await Until(() => Net.Parties.Client?.InParty == true, 70);
            }
            if (!together) { Fail("in a party"); return; }
        }
        if (CmdArgs.Value("--prologue-scout") is { } orders)
        {
            await Scout(orders);
            return;
        }
        await PlayOn(tin, quick);
        if (played[^1].Id != chain.Missions[^1].Id)
        {
            GD.Print(FormattableString.Invariant($"{Log} {played[0].Id} to {played[^1].Id} took {(RealClock.Now - began) / 60:F1} min"));
            return;
        }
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

    private FootPlayer? Other() => Me?.GetParent().GetChildren().OfType<FootPlayer>().FirstOrDefault(p => p != Me);

    /// <summary>
    /// <c>--prologue-help</c>, beside a <c>--prologuecheck keep</c> on the same server (<c>tools/prologuenetcheck.sh</c>): in the host's party, never
    /// far from them, this player joins every mission, sees every cutscene, is put down where it leaves them and gets each mission done.
    /// </summary>
    private async Task Help()
    {
        _helps = true;
        var film = StoryCutscenePlayer.Instance!;
        var seen = new List<string>();
        var joined = new HashSet<string>(StringComparer.Ordinal);
        var stood = new HashSet<string>(StringComparer.Ordinal);
        string? now = null;
        double end = RealClock.Now + 2400, lost = 0;
        var played = Played();
        string? ground = null;
        (string Label, double E, double N, float RadiusM)? last = null;   // where the mission led when the host was last with them
        while (RealClock.Now < end && !Q.Done.ContainsKey(played[^1].Id))
        {
            await Seconds(0.25);
            if (Net.InviteService.Client?.Incoming.FirstOrDefault(v => v.Kind == "party") is { } invite) Net.InviteService.Client.Accept(invite.Id);
            if (Q.Joined is { } j && joined.Add(j.Mission)) GD.Print($"{Log} helps on {j.Mission}, step {j.Step}");
            if (Q.Joined == null && played.FirstOrDefault(m => Q.Active.ContainsKey(m.Id)) is { } own) { Fail($"began {own.Id} as its host: it helps nobody"); return; }
            if (film.Now == StoryCutscenePlayer.Phase.Playing && film.Scene != now) seen.Add(now = film.Scene ?? "");
            if (Q.Joined != null && Svc.TrackedIsStory && Svc.TrackedTarget is { } led) last = led;
            if (film.Active || Net.Parties.Client?.InParty != true) continue;
            if (Other() is not { } host)
            {
                // left behind and the host out of view: after them, to where the mission led
                if (joined.Count == 0 || last is not { } way || (lost += 0.25) < 2) continue;
                lost = 0;
                await Go(new AreaTarget(way.Label, way.E, way.N, way.RadiusM));
                continue;
            }
            // beside them on a mission; between two, near enough to join and not in the start's circle, which would make this one the host
            double far = Me!.Global.HorizontalDistanceTo(host.Global.WithAlt(Me.Global.Alt));
            // without a map of their own: what they stand on is the server's ground, level with the host's
            if (Q.Joined is { } on && on.Mission != ground && far < 8 && Me.IsOnFloor() && Math.Abs(Me.Global.Alt - host.Global.Alt) < 6)
            {
                ground = on.Mission;
                stood.Add(ground);
                GD.Print(FormattableString.Invariant($"{Log} stands beside the host on {ground}: {Me.Global.Alt:F1} m, the host {host.Global.Alt:F1} m"));
            }
            if (Q.Joined != null ? far < 25 : far is > 28 and < 50) { lost = 0; continue; }
            if ((lost += 0.25) < 1) continue;   // the host is on the way
            lost = 0;
            var to = host.Global.Moved(Q.Joined != null ? 3 : 35, 0);
            if (far < 60) await StepTo(to);
            else await Go(to, "the host");
        }
        Expect(joined.SetEquals(played.Select(m => m.Id)), $"helped on every mission ({string.Join(", ", joined)})");
        Expect(stood.SetEquals(joined), $"stood on the server's ground beside the host on each ({string.Join(", ", stood)})");
        var all = played.SelectMany(m => m.Steps).Where(s => s is CutsceneStep && s.When is not { Is: "forget" }).Select(s => ((CutsceneStep)s).Cutscene).ToList();
        Expect(seen.SequenceEqual(all), $"saw every cutscene ({string.Join(", ", seen)})");
        Expect(played.All(m => Q.Done.ContainsKey(m.Id)), $"each counts for the helper too ({string.Join(", ", Q.Done.Keys)})");
    }

    private async Task PlayOn(string tin, bool quick)
    {
        var chain = StoryCatalog.Main;
        var played = Played();
        while (chain.Next(Q) is { } mission && played.Contains(mission) && _failures < 12)
        {
            GD.Print($"{Log} ---- {mission.Id} {mission.Title}");
            await Until(() => Story.Next != null, 5);
            var start = (AreaTarget)mission.Story!.StartAt;
            // the arrival plays as soon as the place is reached: held at its first picture while the ground comes in
            if (Windowed && !Permissions.Online && mission.Steps[0] is CutsceneStep) StoryCutscenePlayer.Instance!.HeldAt = 0.05;
            await Go(start);
            if (!await Until(() => Q.Active.ContainsKey(mission.Id), 15)) { Fail($"{mission.Id} does not start at {start.Name}"); return; }
            double from = RealClock.Now;
            while (Q.Active.TryGetValue(mission.Id, out var state) && _failures < 12)
            {
                int at = state.Step;
                var step = mission.Steps[at];
                GD.Print(FormattableString.Invariant($"{Log} {mission.Id} step {at}: {step.Line} ({RealClock.Now - from:F0} s in)"));
                if (mission.Id == StoryCast.P2 && at == 6 && !_cameBack && !Permissions.Online)
                {
                    await ComeBack();
                    continue;
                }
                // whoever plays is told where to go, also to a person; the glint a little later
                if (step is not (CutsceneStep or ChoiceStep))
                    Expect(await Until(() => Svc.TrackedIsStory && Svc.TrackedTarget != null, 15), $"{mission.Id} step {at} is marked ({Svc.TrackedTarget})");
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

    private bool _cameBack, _helps;

    /// <summary>Quits on the ice and comes back: the mission goes on at the rope, and Sepp is there although nobody walked him down this time.</summary>
    private async Task ComeBack()
    {
        _cameBack = true;
        Story.ComeBack(Local);
        Expect(await Until(() => Q.Active.TryGetValue(StoryCast.P2, out var s) && s.Step == 5, 10), "back after a quit on the ice: at the rope again");
        double Far() => Story.ShownMissionCast("sepp") is { } sepp && Me is { } me ? me.Global.HorizontalDistanceTo(sepp.At.WithAlt(me.Global.Alt)) : double.NaN;
        Expect(await Until(() => Far() < 10, 10), $"and Sepp is beside the player ({Far():F0} m)");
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
                await Talk(mission, talk.Scene);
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
    private async Task Talk(QuestDef mission, string scene)
    {
        int asked = 0, at = Q.Active[mission.Id].Step;
        // the next step's panel opens at once (Corinne's choice after her talk): that one is not this talk's to answer
        bool Over() => !Q.Active.TryGetValue(mission.Id, out var now) || now.Step != at;
        while (await StoryTalkDriver.ToQuestion(this, 30) && !Over())
        {
            if (asked++ == 0) Picture($"{scene}_q");
            StoryDialogue.Instance!.PickRow(0);
            await Seconds(0.1);
            if (!StoryDialogue.Instance.Leads) break;
        }
        Expect(Over() || !StoryDialogue.Instance!.Leads, $"{scene} comes to its end");
    }

    private async Task Watch(string id, bool quick)
    {
        var film = StoryCutscenePlayer.Instance!;
        var scene = StoryCutscenes.Get(id)!;
        if (!await Until(() => film.Scene == id && film.Now == StoryCutscenePlayer.Phase.Playing && film.At > 0, 60)) { Fail($"{id} does not play ({film.Scene}, {film.Now})"); return; }
        film.HeldAt = null;
        for (int i = 0; i < scene.Shots.Length; i++)
        {
            double at = scene.Timing.StartOf(i) + scene.Timing.LengthOf(i) * 0.55;
            if (!await Until(() => film.At >= at || film.Scene != id, scene.Seconds + 10) || film.Scene != id) { Fail($"{id} stops before shot {i + 1}"); return; }
            // still for the picture, or a slow computer shows the frame before
            if (Windowed && !Permissions.Online)
            {
                film.HeldAt = at;
                await Seconds(0.5);
            }
            Picture($"{id}_{i + 1}");
            film.HeldAt = null;
            Expect(Mathf.Abs(film.StageOver) < 0.1f, $"{id}: shot {i + 1} is on the ground ({film.StageOver:F2} m)");
            if (film.Screen.CardText is { Length: > 0 } card)
                Expect(film.Screen.CardPlace.Whole, $"{id}: \"{card}\" is whole on the screen ({film.Screen.CardPlace.Middle})");
            if (scene.Marks.Length > 0) Standing(id, scene, film);
            if (quick) break;
        }
        if (quick) { film.SkipAsked(); film.SkipAsked(); }
        Expect(await Until(() => film.Scene != id, scene.Seconds + 10), $"{id} ends");
        if (scene.EndsAt is { } end)
        {
            Expect(await Until(() => Me is { } me && me.IsOnFloor() && me.Global.HorizontalDistanceTo(Pos(end).WithAlt(me.Global.Alt)) < 25, 60), $"put down at {end.Name} ({Me?.Global})");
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
        // what it is: its place in the tree, the shape and where
        foreach (var h in hits)
            if (h["collider"].AsGodotObject() is CollisionObject3D body)
            {
                uint owner = body.ShapeFindOwner(h["shape"].AsInt32());
                var shape = body.ShapeOwnerGetShape(owner, 0);
                GD.Print($"{Log}   {body.GetPath()} layer {body.CollisionLayer}, {body.GetParent()?.GetType().Name}, {shape?.GetClass()} {(shape is BoxShape3D b ? b.Size.ToString() : "")} at {(body.GlobalTransform * body.ShapeOwnerGetTransform(owner)).Origin - feet} from the feet");
            }
    }

    /// <summary>In front of a cast member, facing them, two metres off.</summary>
    private async Task Beside(QuestDef mission, string cast, string scene)
    {
        if (cast.Length == 0) return;
        var actor = mission.Story!.Actors.First(a => a.Cast == cast && a.On(Q.Active[mission.Id].Step));
        if (!await Until(() => Story.ShownMissionCast(cast) != null, 10)) { Fail($"{cast} is not shown"); return; }
        double turn = Mathf.DegToRad(actor.Heading);
        await Go(Story.ShownMissionCast(cast)!.At.Moved(2 * Math.Sin(turn), 2 * Math.Cos(turn)), cast);
        if (!await Until(() => StoryActors.Instance?.Undirected(cast) != null, 20)) { Fail($"{cast} is not drawn"); return; }
        var node = StoryActors.Instance!.Undirected(cast)!;
        Clear(node.GlobalPosition, $"{mission.Id}/{scene}: {cast}");
        float Over() => StoryActors.Instance.Ground(node.GlobalPosition) is { } y ? node.GlobalPosition.Y - y : float.NaN;
        Expect(await Until(() => Mathf.Abs(Over()) < 0.1f, 5), $"{mission.Id}/{scene}: {cast} stands on the ground ({Over():F2} m)");
        var to = node.GlobalPosition - Me!.GlobalPosition;
        Me.LookYaw = Mathf.Atan2(-to.X, -to.Z);
    }

    private static GlobalPos Pos(AreaTarget at)
    {
        var (_, e, n, _) = at;
        return GlobalPos.FromLv95(e, n, 0);
    }

    private Task Go(AreaTarget at) => Go(Pos(at), at.Name);

    /// <summary>To a place: a step when it is near, else a jump, and the ground there waited for.</summary>
    private async Task Go(GlobalPos at, string name)
    {
        if (Me!.Global.HorizontalDistanceTo(at.WithAlt(Me.Global.Alt)) < 60) { await StepTo(at); return; }
        bool landed = false;
        void Landed() => landed = true;
        Teleporter.Arrived += Landed;
        Teleporter.Instance!.TeleportTo(at, name);
        await Until(() => landed && Me!.IsOnFloor(), 120);
        Teleporter.Arrived -= Landed;
        if (Windowed) await Settled();
        // with a friend one does not run off: they catch up, and help again (the server looks twice a second)
        if (!Permissions.Online || _helps) return;
        Expect(await Until(() => Other() is { } o && o.Global.HorizontalDistanceTo(Me!.Global.WithAlt(o.Global.Alt)) < 55, 150), $"the friend catches up at {name}");
        await Seconds(1.5);
    }

    /// <summary>A place near by, set down on its ground.</summary>
    private async Task StepTo(GlobalPos at)
    {
        var me = Me!;
        var to = me.Origin!.ToWorld(at.WithAlt(me.Global.Alt));
        var ray = PhysicsRayQueryParameters3D.Create(to + Vector3.Up * 60, to + Vector3.Down * 200);
        ray.Exclude = [me.GetRid()];
        if (GetViewport().World3D.DirectSpaceState.IntersectRay(ray) is { Count: > 0 } hit) to = hit["position"].AsVector3();
        me.GlobalPosition = to + Vector3.Up * 0.3f;
        me.Velocity = Vector3.Zero;
        await Seconds(0.6);
        await Until(() => Me!.IsOnFloor(), 10);
    }

    /// <summary>Follower and all in steps of 25 m.</summary>
    private async Task Lead(AreaTarget to)
    {
        for (int i = 0; i < 200; i++)
        {
            var (east, north, _) = Me!.Global.OffsetTo(Pos(to).WithAlt(Me.Global.Alt));
            double far = Me.Global.HorizontalDistanceTo(Pos(to).WithAlt(Me.Global.Alt)), k = Math.Min(1, 25 / Math.Max(1, far));
            await StepTo(Me.Global.Moved(east * k, north * k));
            if (far < 25) break;
        }
        // the one who follows has caught up
        await Seconds(4);
    }

    /// <summary>The way down as a player runs it: from where the cutscene ends, by the easy side, to the last rock before the ice.</summary>
    private static readonly AreaTarget[] Way = [new("way 1", 2648810, 1141090, 20), new("way 2", 2648670, 1141300, 20), new("way 3", 2648580, 1141630, 20)];

    private static readonly AreaTarget[] RoundTheStation = [new("the station's east end", 2649120, 1140092, 4), new("the terrace", 2649090, 1140114, 4)];

    private async Task WalkDown(AreaTarget to)
    {
        bool down = to == StoryPrologue.LastRock;
        // a jump that finds the terrace not loaded yet is put down behind the station: from there a player walks round its east wing
        bool round = !down && Me!.Global.HorizontalDistanceTo(Pos(StoryPrologue.Station).WithAlt(Me.Global.Alt)) > 20;
        var way = down ? Way : round ? RoundTheStation : [];
        if (round) GD.Print($"{Log} from behind the station, at {Me!.Global}");
        double from = GameClock.Now;
        int point = 0, stuck = 0, hops = 0, picture = 0;
        string walk = down ? "way" : "edge";
        double best = double.MaxValue, since = from, walked = 0;
        var last = Me!.Global;
        float steepest = 0;
        int hop = 0;
        Input.ActionPress(PlayerInput.MoveForward);
        Input.ActionPress(PlayerInput.Sprint);
        while (GameClock.Now - from < 900)
        {
            var me = Me!;
            var here = me.Global;
            var next = point < way.Length ? way[point] : to with { RadiusM = to.RadiusM - 1 };
            var goal = Pos(next).WithAlt(here.Alt);
            double d = here.HorizontalDistanceTo(goal);
            if (d < next.RadiusM)
            {
                if (point++ >= way.Length) break;
                (best, since) = (double.MaxValue, GameClock.Now);
                continue;
            }
            var dir = me.Origin!.ToWorld(goal) - me.GlobalPosition;
            if (d < best - 1) (best, since) = (d, GameClock.Now);
            // held up by a step in the rock, a person hops and goes round it: to one side, then further to the other
            double held = GameClock.Now - since;
            int aside = held < 1.5 ? 0 : 1 + (int)((held - 1.5) / 1.5);
            me.LookYaw = Mathf.Atan2(-dir.X, -dir.Z) + (aside == 0 ? 0 : Mathf.DegToRad(aside % 2 == 1 ? 25 + 20 * aside : -25 - 20 * aside));
            if (aside > hop)
            {
                hops++;
                Input.ActionPress(PlayerInput.Jump);
            }
            else Input.ActionRelease(PlayerInput.Jump);
            hop = aside;
            if (held > 9)
            {
                stuck++;
                GD.Print($"{Log} stuck at {here}, on the way to {next.Name}");
                Picture($"{walk}_stuck_{stuck}");
                var (east, north, _) = here.OffsetTo(goal);
                await StepTo(here.Moved(east / d * 8, north / d * 8));
                (best, since) = (double.MaxValue, GameClock.Now);
            }
            double step = here.HorizontalDistanceTo(last.WithAlt(here.Alt));
            if (step > 5)
            {
                steepest = Mathf.Max(steepest, (float)Mathf.RadToDeg(Math.Atan2(Math.Abs(here.Alt - last.Alt), step)));
                walked += step;
                last = here;
            }
            if (GameClock.Now - from > picture * 45) Picture($"{walk}_{++picture}");
            await Seconds(0.1);
        }
        Input.ActionRelease(PlayerInput.MoveForward);
        Input.ActionRelease(PlayerInput.Sprint);
        Input.ActionRelease(PlayerInput.Jump);
        double took = GameClock.Now - from;
        GD.Print(FormattableString.Invariant($"{Log} the way to {to.Name}: {walked:F0} m in {took:F0} s, steepest {steepest:F0} degrees, {hops} hops, stuck {stuck} times"));
        if (!down) Expect(took < (round ? 100 : 60) && stuck == 0, FormattableString.Invariant($"a short walk ({took:F0} s, stuck {stuck})"));
        else Expect(took is > 100 and < 330 && stuck == 0, FormattableString.Invariant($"the way down is a run of two to five and a half minutes, never stuck ({took:F0} s, {stuck})"));
    }

    private void Picture(string name)
    {
        if (Windowed) GD.Print($"{Log} shot {Shot("prologue_" + name.Replace('.', '_'))}");
    }
}
